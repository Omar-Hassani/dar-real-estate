using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RealEstate.Application.Common.Exceptions;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Application.Common.Options;
using RealEstate.Application.Features.Listings;
using RealEstate.Domain.Entities.Listings;
using RealEstate.Domain.Enums;

namespace RealEstate.Application.Features.Media;

public sealed record MediaDto(Guid Id, MediaType Type, string Url, string? MediumUrl, string? ThumbnailUrl, int SortOrder, bool IsPrimary, int? Width, int? Height);

public sealed record MediaUploadFailure(string FileName, string Error);

public sealed record DuplicateImageWarning(Guid MediaId, long MatchesListingReference);

public sealed record UploadMediaResult(
    IReadOnlyList<MediaDto> Uploaded,
    IReadOnlyList<MediaUploadFailure> Failed,
    IReadOnlyList<DuplicateImageWarning> DuplicateWarnings,
    bool SentToReview);

public sealed record ReorderMediaRequest(IReadOnlyList<Guid> MediaIds);

public sealed class ReorderMediaRequestValidator : AbstractValidator<ReorderMediaRequest>
{
    public ReorderMediaRequestValidator()
    {
        RuleFor(x => x.MediaIds).NotEmpty().Must(ids => ids.Distinct().Count() == ids.Count);
    }
}

public interface IMediaService
{
    Task<UploadMediaResult> UploadAsync(Guid listingId, IReadOnlyList<FileUpload> files, CancellationToken ct);
    Task<IReadOnlyList<MediaDto>> ReorderAsync(Guid listingId, IReadOnlyList<Guid> mediaIds, CancellationToken ct);
    Task<IReadOnlyList<MediaDto>> SetPrimaryAsync(Guid listingId, Guid mediaId, CancellationToken ct);
    Task DeleteAsync(Guid listingId, Guid mediaId, CancellationToken ct);
}

public sealed class MediaService(
    IApplicationDbContext db,
    ICurrentUserService currentUser,
    IImageProcessor imageProcessor,
    IFileStorage storage,
    IOptions<ListingOptions> options,
    IStringLocalizer<SharedResource> l,
    ILogger<MediaService> logger) : IMediaService
{
    private readonly ListingOptions _o = options.Value;

    public async Task<UploadMediaResult> UploadAsync(Guid listingId, IReadOnlyList<FileUpload> files, CancellationToken ct)
    {
        if (files.Count == 0) throw new BusinessRuleException("Media.NoFiles");

        var listing = await LoadListingAsync(listingId, ct);
        var existing = listing.Media.Count(m => m.MediaType == MediaType.Image);
        if (existing + files.Count > _o.MaxImagesPerListing)
            throw new BusinessRuleException("Media.TooMany", _o.MaxImagesPerListing);

        var maxBytes = _o.MaxImageSizeMb * 1024L * 1024L;
        var uploaded = new List<ListingMedia>();
        var failed = new List<MediaUploadFailure>();
        var hasPrimary = listing.Media.Any(m => m.IsPrimary);
        var nextOrder = listing.Media.Count == 0 ? 0 : listing.Media.Max(m => m.SortOrder) + 1;

        foreach (var file in files)
        {
            if (file.Length > maxBytes)
            {
                failed.Add(new MediaUploadFailure(file.FileName, l["Media.FileTooLarge", file.FileName, _o.MaxImageSizeMb]));
                continue;
            }

            ProcessedImage processed;
            try
            {
                processed = await imageProcessor.ProcessListingImageAsync(file.Content, ct);
            }
            catch (InvalidImageException ex)
            {
                logger.LogInformation("Rejected image {File}: {Reason}", file.FileName, ex.Message);
                failed.Add(new MediaUploadFailure(file.FileName, l["Media.InvalidImage", file.FileName]));
                continue;
            }

            var mediaId = Guid.NewGuid();
            var baseKey = $"listings/{listingId:N}/{mediaId:N}";
            string url, mediumUrl, thumbUrl;
            using (var main = new MemoryStream(processed.Main))
                url = await storage.SaveAsync($"{baseKey}.webp", main, "image/webp", StorageVisibility.Public, ct);
            using (var medium = new MemoryStream(processed.Medium))
                mediumUrl = await storage.SaveAsync($"{baseKey}_md.webp", medium, "image/webp", StorageVisibility.Public, ct);
            using (var thumb = new MemoryStream(processed.Thumbnail))
                thumbUrl = await storage.SaveAsync($"{baseKey}_thumb.webp", thumb, "image/webp", StorageVisibility.Public, ct);

            var media = new ListingMedia
            {
                Id = mediaId,
                ListingId = listingId,
                MediaType = MediaType.Image,
                StorageKey = baseKey,
                Url = url,
                ThumbnailUrl = thumbUrl,
                MediumUrl = mediumUrl,
                SortOrder = nextOrder++,
                IsPrimary = !hasPrimary,
                PerceptualHash = processed.PerceptualHash,
                Width = processed.Width,
                Height = processed.Height,
                FileSizeBytes = processed.Main.LongLength
            };
            hasPrimary = true;
            uploaded.Add(media);
            db.ListingMedia.Add(media);
        }

        // New photos on a live listing must be reviewed again.
        var sentToReview = uploaded.Count > 0 && listing.Status == ListingStatus.Published;
        if (sentToReview) listing.SendBackToReview();

        await db.SaveChangesAsync(ct);

        var warnings = await FindDuplicatesAsync(listing, uploaded, ct);
        return new UploadMediaResult(uploaded.Select(ToDto).ToList(), failed, warnings, sentToReview);
    }

    public async Task<IReadOnlyList<MediaDto>> ReorderAsync(Guid listingId, IReadOnlyList<Guid> mediaIds, CancellationToken ct)
    {
        var listing = await LoadListingAsync(listingId, ct);
        var current = listing.Media.Select(m => m.Id).ToHashSet();
        if (current.Count != mediaIds.Count || !mediaIds.All(current.Contains))
            throw new BusinessRuleException("Media.OrderMismatch");

        for (var i = 0; i < mediaIds.Count; i++)
            listing.Media.First(m => m.Id == mediaIds[i]).SortOrder = i;

        await db.SaveChangesAsync(ct);
        return listing.Media.OrderBy(m => m.SortOrder).Select(ToDto).ToList();
    }

    public async Task<IReadOnlyList<MediaDto>> SetPrimaryAsync(Guid listingId, Guid mediaId, CancellationToken ct)
    {
        var listing = await LoadListingAsync(listingId, ct);
        var target = listing.Media.FirstOrDefault(m => m.Id == mediaId) ?? throw new NotFoundException("Entity.Media", mediaId);
        if (target.MediaType != MediaType.Image) throw new BusinessRuleException("Media.InvalidImage", target.Id);

        // Two saves so the filtered unique index (one primary per listing) is never violated mid-update.
        var previous = listing.Media.FirstOrDefault(m => m.IsPrimary);
        if (previous is not null && previous.Id != mediaId)
        {
            previous.IsPrimary = false;
            await db.SaveChangesAsync(ct);
        }
        target.IsPrimary = true;
        await db.SaveChangesAsync(ct);

        return listing.Media.OrderBy(m => m.SortOrder).Select(ToDto).ToList();
    }

    public async Task DeleteAsync(Guid listingId, Guid mediaId, CancellationToken ct)
    {
        var listing = await LoadListingAsync(listingId, ct);
        var media = listing.Media.FirstOrDefault(m => m.Id == mediaId) ?? throw new NotFoundException("Entity.Media", mediaId);

        db.ListingMedia.Remove(media); // soft delete
        await db.SaveChangesAsync(ct);

        if (media.IsPrimary &&
            listing.Media.Where(m => m.Id != mediaId && m.MediaType == MediaType.Image).MinBy(m => m.SortOrder) is { } next)
        {
            next.IsPrimary = true;
            await db.SaveChangesAsync(ct);
        }

        // Files are removed from storage (the soft-deleted row keeps the audit trail).
        await storage.DeleteAsync($"{media.StorageKey}.webp", StorageVisibility.Public, ct);
        await storage.DeleteAsync($"{media.StorageKey}_md.webp", StorageVisibility.Public, ct);
        await storage.DeleteAsync($"{media.StorageKey}_thumb.webp", StorageVisibility.Public, ct);
    }

    public static MediaDto ToDto(ListingMedia m) =>
        new(m.Id, m.MediaType, m.Url, m.MediumUrl, m.ThumbnailUrl, m.SortOrder, m.IsPrimary, m.Width, m.Height);

    private async Task<Listing> LoadListingAsync(Guid listingId, CancellationToken ct)
    {
        var listing = await db.Listings.Include(x => x.Media).FirstOrDefaultAsync(x => x.Id == listingId, ct)
                      ?? throw new NotFoundException("Entity.Listing", listingId);
        currentUser.EnsureCanManage(listing);
        return listing;
    }

    /// <summary>
    /// Exact perceptual-hash matches on OTHER owners' listings (index seek on PerceptualHash).
    /// Typical signal of stolen photos; the fraud engine will add Hamming-distance matching later.
    /// </summary>
    private async Task<IReadOnlyList<DuplicateImageWarning>> FindDuplicatesAsync(Listing listing, List<ListingMedia> uploaded, CancellationToken ct)
    {
        var hashes = uploaded.Where(m => m.PerceptualHash.HasValue).Select(m => m.PerceptualHash!.Value).Distinct().ToList();
        if (hashes.Count == 0) return [];

        var matches = await db.ListingMedia.AsNoTracking()
            .Where(m => m.PerceptualHash != null && hashes.Contains(m.PerceptualHash.Value) &&
                        m.ListingId != listing.Id && m.Listing.OwnerId != listing.OwnerId)
            .Select(m => new { Hash = m.PerceptualHash!.Value, m.Listing.ReferenceNumber })
            .ToListAsync(ct);

        return uploaded
            .SelectMany(u => matches.Where(m => m.Hash == u.PerceptualHash).Select(m => new DuplicateImageWarning(u.Id, m.ReferenceNumber)))
            .DistinctBy(w => w.MediaId)
            .ToList();
    }
}
