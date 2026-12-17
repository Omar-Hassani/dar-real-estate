using FluentValidation;
using Mapster;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using RealEstate.Application.Common.Exceptions;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Application.Common.Localization;
using RealEstate.Application.Common.Pagination;
using RealEstate.Application.Common.Validation;
using RealEstate.Application.Features.Listings;
using RealEstate.Domain.Entities.Identity;
using RealEstate.Domain.Enums;
using RealEstate.Domain.ValueObjects;

namespace RealEstate.Application.Features.Users;

public sealed class MyProfileDto
{
    public Guid Id { get; init; }
    public string FullName { get; init; } = default!;
    public string? PhoneNumber { get; init; }
    public bool IsPhoneVerified { get; init; }
    public string? Email { get; init; }
    public string? WhatsAppNumber { get; init; }
    public string? AvatarUrl { get; init; }
    public Language PreferredLanguage { get; init; }
    public AccountType AccountType { get; init; }
    public VerificationStatus VerificationStatus { get; init; }
    public string? CountryOfResidence { get; init; }
    public Guid? AgencyId { get; init; }
    public DateTime MemberSince { get; init; }
}

public sealed record UpdateProfileRequest(
    string FullName,
    string? WhatsAppNumber,
    Language PreferredLanguage,
    string? CountryOfResidence,
    string? Email);

public sealed class PublicProfileDto
{
    public Guid Id { get; init; }
    public string FullName { get; init; } = default!;
    public string? AvatarUrl { get; init; }
    public AccountType AccountType { get; init; }
    public bool IsVerified { get; init; }
    public decimal RatingAverage { get; init; }
    public int RatingCount { get; init; }
    public DateTime MemberSince { get; init; }
    public int ActiveListingsCount { get; init; }
    public AgencySummaryDto? Agency { get; init; }
}

public sealed class UpdateProfileRequestValidator : AbstractValidator<UpdateProfileRequest>
{
    public UpdateProfileRequestValidator(IStringLocalizer<SharedResource> l)
    {
        RuleFor(x => x.FullName).NotEmpty().MinimumLength(3).MaximumLength(150);
        RuleFor(x => x.WhatsAppNumber).ValidPhone(l).When(x => !string.IsNullOrEmpty(x.WhatsAppNumber));
        RuleFor(x => x.PreferredLanguage).IsInEnum();
        RuleFor(x => x.CountryOfResidence).Matches("^[A-Za-z]{2}$").When(x => x.CountryOfResidence is not null);
        RuleFor(x => x.Email).EmailAddress().MaximumLength(256).When(x => !string.IsNullOrEmpty(x.Email));
    }
}

public interface IUserService
{
    Task<MyProfileDto> GetMeAsync(CancellationToken ct);
    Task<MyProfileDto> UpdateMeAsync(UpdateProfileRequest request, CancellationToken ct);
    Task<string> UpdateAvatarAsync(FileUpload file, CancellationToken ct);
    Task DeleteAvatarAsync(CancellationToken ct);
    Task<PublicProfileDto> GetPublicProfileAsync(Guid userId, CancellationToken ct);
    Task<PagedResult<ListingCardDto>> GetUserListingsAsync(Guid userId, PaginationParams paging, CancellationToken ct);
}

public sealed class UserService(
    IApplicationDbContext db,
    ICurrentUserService currentUser,
    IFileStorage storage,
    IImageProcessor images,
    IExchangeRateService rates,
    TimeProvider clock) : IUserService
{
    private const int AvatarSize = 400;

    public async Task<MyProfileDto> GetMeAsync(CancellationToken ct)
    {
        var id = currentUser.RequireUserId();
        return await db.Users.AsNoTracking().Where(u => u.Id == id && !u.IsDeleted)
                   .ProjectToType<MyProfileDto>()
                   .FirstOrDefaultAsync(ct) ?? throw new UnauthorizedException();
    }

    public async Task<MyProfileDto> UpdateMeAsync(UpdateProfileRequest request, CancellationToken ct)
    {
        var user = await GetCurrentAsync(ct);
        var email = string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim();

        if (email is not null && !string.Equals(email, user.Email, StringComparison.OrdinalIgnoreCase))
        {
            var normalized = email.ToUpperInvariant();
            if (await db.Users.AnyAsync(u => u.NormalizedEmail == normalized && u.Id != user.Id && !u.IsDeleted, ct))
                throw new ConflictException("Auth.EmailAlreadyRegistered");
            user.Email = email;
            user.NormalizedEmail = normalized;
            user.EmailConfirmed = false;
        }
        else if (email is null)
        {
            user.Email = null;
            user.NormalizedEmail = null;
        }

        user.FullName = request.FullName.Trim();
        user.WhatsAppNumber = PhoneNumber.Normalize(request.WhatsAppNumber);
        user.PreferredLanguage = request.PreferredLanguage;
        user.CountryOfResidence = request.CountryOfResidence?.ToUpperInvariant();

        await db.SaveChangesAsync(ct);
        return user.Adapt<MyProfileDto>();
    }

    public async Task<string> UpdateAvatarAsync(FileUpload file, CancellationToken ct)
    {
        var user = await GetCurrentAsync(ct);

        byte[] bytes;
        try { bytes = await images.ProcessSquareImageAsync(file.Content, AvatarSize, ct); }
        catch (InvalidImageException) { throw new BusinessRuleException("Media.InvalidImage", file.FileName); }

        // New key each time => CDN/browser caches never serve the old picture.
        var key = $"avatars/{user.Id:N}/{clock.GetUtcNow().ToUnixTimeSeconds()}.webp";
        using var stream = new MemoryStream(bytes);
        var url = await storage.SaveAsync(key, stream, "image/webp", StorageVisibility.Public, ct);

        await DeleteStoredAvatarAsync(user.ProfileImageUrl, ct);
        user.ProfileImageUrl = url;
        await db.SaveChangesAsync(ct);
        return url;
    }

    public async Task DeleteAvatarAsync(CancellationToken ct)
    {
        var user = await GetCurrentAsync(ct);
        await DeleteStoredAvatarAsync(user.ProfileImageUrl, ct);
        user.ProfileImageUrl = null;
        await db.SaveChangesAsync(ct);
    }

    public async Task<PublicProfileDto> GetPublicProfileAsync(Guid userId, CancellationToken ct)
    {
        var ar = Lang.IsArabic;
        return await db.Users.AsNoTracking()
                   .Where(u => u.Id == userId && !u.IsDeleted)
                   .Select(u => new PublicProfileDto
                   {
                       Id = u.Id,
                       FullName = u.FullName,
                       AvatarUrl = u.ProfileImageUrl,
                       AccountType = u.AccountType,
                       IsVerified = u.VerificationStatus == VerificationStatus.Verified,
                       RatingAverage = u.RatingAverage,
                       RatingCount = u.RatingCount,
                       MemberSince = u.CreatedAt,
                       ActiveListingsCount = u.Listings.Count(l => l.Status == ListingStatus.Published),
                       Agency = u.Agency == null ? null : new AgencySummaryDto(
                           u.Agency.Id, ar ? u.Agency.NameAr : u.Agency.NameEn, u.Agency.Slug, u.Agency.LogoUrl,
                           u.Agency.VerificationStatus == VerificationStatus.Verified)
                   })
                   .FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Entity.User", userId);
    }

    public async Task<PagedResult<ListingCardDto>> GetUserListingsAsync(Guid userId, PaginationParams paging, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var page = await db.Listings.AsNoTracking()
            .Where(x => x.OwnerId == userId && x.Status == ListingStatus.Published)
            .OrderByDescending(x => x.PublishedAt)
            .Select(ListingProjections.Card(Lang.IsArabic, now))
            .ToPagedResultAsync(paging, ct);

        await ListingProjections.FillSypAsync(page.Items.Select(i => i.Price), rates, ct);
        return page;
    }

    private async Task<ApplicationUser> GetCurrentAsync(CancellationToken ct)
    {
        var id = currentUser.RequireUserId();
        return await db.Users.FirstOrDefaultAsync(u => u.Id == id && !u.IsDeleted, ct) ?? throw new UnauthorizedException();
    }

    private async Task DeleteStoredAvatarAsync(string? url, CancellationToken ct)
    {
        var marker = url?.IndexOf("avatars/", StringComparison.Ordinal) ?? -1;
        if (marker >= 0) await storage.DeleteAsync(url![marker..], StorageVisibility.Public, ct);
    }
}
