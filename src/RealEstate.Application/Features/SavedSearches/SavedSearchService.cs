using System.Text.Json;
using System.Text.Json.Serialization;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using RealEstate.Application.Common.Exceptions;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Application.Common.Options;
using RealEstate.Application.Features.Listings;
using RealEstate.Application.Features.Search;
using RealEstate.Domain.Entities.Interaction;
using RealEstate.Domain.Enums;

namespace RealEstate.Application.Features.SavedSearches;

public sealed record SavedSearchDto(
    Guid Id, string Name, SearchListingsQuery Filters, bool NotificationsEnabled,
    NotificationFrequency Frequency, DateTime CreatedAt, DateTime? LastNotifiedAt);

public sealed record CreateSavedSearchRequest(
    string Name, SearchListingsQuery Filters, bool NotificationsEnabled = true,
    NotificationFrequency Frequency = NotificationFrequency.Daily);

public sealed record UpdateSavedSearchRequest(string? Name, bool? NotificationsEnabled, NotificationFrequency? Frequency);

public sealed class CreateSavedSearchRequestValidator : AbstractValidator<CreateSavedSearchRequest>
{
    public CreateSavedSearchRequestValidator(IStringLocalizer<SharedResource> l, IOptions<SearchOptions> options)
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(150);
        RuleFor(x => x.Filters).NotNull().SetValidator(new SearchListingsQueryValidator(l, options));
        RuleFor(x => x.Frequency).IsInEnum();
    }
}

public sealed class UpdateSavedSearchRequestValidator : AbstractValidator<UpdateSavedSearchRequest>
{
    public UpdateSavedSearchRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(150).When(x => x.Name is not null);
        RuleFor(x => x.Frequency).IsInEnum().When(x => x.Frequency.HasValue);
    }
}

public interface ISavedSearchService
{
    Task<IReadOnlyList<SavedSearchDto>> GetAsync(CancellationToken ct);
    Task<SavedSearchDto> CreateAsync(CreateSavedSearchRequest request, CancellationToken ct);
    Task<SavedSearchDto> UpdateAsync(Guid id, UpdateSavedSearchRequest request, CancellationToken ct);
    Task DeleteAsync(Guid id, CancellationToken ct);
}

public sealed class SavedSearchService(
    IApplicationDbContext db,
    ICurrentUserService currentUser,
    IOptions<ListingOptions> options) : ISavedSearchService
{
    /// <summary>How FiltersJson is (de)serialized; shared with the saved-search alert jobs.</summary>
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }
    };

    public async Task<IReadOnlyList<SavedSearchDto>> GetAsync(CancellationToken ct)
    {
        var userId = currentUser.RequireUserId();
        var rows = await db.SavedSearches.AsNoTracking().Where(s => s.UserId == userId)
            .OrderByDescending(s => s.CreatedAt).ToListAsync(ct);
        return rows.Select(ToDto).ToList();
    }

    public async Task<SavedSearchDto> CreateAsync(CreateSavedSearchRequest request, CancellationToken ct)
    {
        var userId = currentUser.RequireUserId();
        var limit = options.Value.MaxSavedSearches;
        if (await db.SavedSearches.CountAsync(s => s.UserId == userId, ct) >= limit)
            throw new BusinessRuleException("SavedSearch.Limit", limit);

        var f = request.Filters;
        f.Page = 1; // paging is not part of a saved search

        // The denormalized columns are foreign keys: an unknown id is a client error (422), not a database failure.
        var propertyTypeId = f.PropertyTypeIds is { Length: 1 } ? f.PropertyTypeIds[0] : (int?)null;
        if ((f.CityId is { } cityId && !await db.Cities.AnyAsync(c => c.Id == cityId, ct)) ||
            (f.GovernorateId is { } govId && !await db.Governorates.AnyAsync(g => g.Id == govId, ct)) ||
            (propertyTypeId is { } typeId && !await db.PropertyTypes.AnyAsync(p => p.Id == typeId, ct)))
            throw new BusinessRuleException("SavedSearch.InvalidFilters");

        var entity = new SavedSearch
        {
            UserId = userId,
            Name = request.Name.Trim(),
            FiltersJson = JsonSerializer.Serialize(f, Json),
            // Denormalized for the matcher job's index (IX_SavedSearches_Matcher).
            OfferType = f.OfferType,
            PropertyTypeId = f.PropertyTypeIds is { Length: 1 } ? f.PropertyTypeIds[0] : null,
            GovernorateId = f.GovernorateId,
            CityId = f.CityId,
            NotificationsEnabled = request.NotificationsEnabled,
            Frequency = request.Frequency
        };

        db.SavedSearches.Add(entity);
        await db.SaveChangesAsync(ct);
        return ToDto(entity);
    }

    public async Task<SavedSearchDto> UpdateAsync(Guid id, UpdateSavedSearchRequest request, CancellationToken ct)
    {
        var entity = await GetOwnedAsync(id, ct);
        if (request.Name is not null) entity.Name = request.Name.Trim();
        if (request.NotificationsEnabled is { } enabled) entity.NotificationsEnabled = enabled;
        if (request.Frequency is { } frequency) entity.Frequency = frequency;
        await db.SaveChangesAsync(ct);
        return ToDto(entity);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var entity = await GetOwnedAsync(id, ct);
        db.SavedSearches.Remove(entity);
        await db.SaveChangesAsync(ct);
    }

    private async Task<SavedSearch> GetOwnedAsync(Guid id, CancellationToken ct)
    {
        var userId = currentUser.RequireUserId();
        return await db.SavedSearches.FirstOrDefaultAsync(s => s.Id == id && s.UserId == userId, ct)
               ?? throw new NotFoundException("Entity.SavedSearch", id);
    }

    private static SavedSearchDto ToDto(SavedSearch s) => new(
        s.Id, s.Name, JsonSerializer.Deserialize<SearchListingsQuery>(s.FiltersJson, Json) ?? new SearchListingsQuery(),
        s.NotificationsEnabled, s.Frequency, s.CreatedAt, s.LastNotifiedAt);
}
