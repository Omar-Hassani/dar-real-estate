using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Application.Common.Jobs;
using RealEstate.Application.Common.Localization;
using RealEstate.Application.Common.Options;
using RealEstate.Application.Features.Chat;
using RealEstate.Application.Features.Notifications;
using RealEstate.Application.Features.SavedSearches;
using RealEstate.Application.Features.Search;
using RealEstate.Domain.Enums;

namespace RealEstate.Application.Features.Alerts;

// =====================================================================================
// Saved searches
// =====================================================================================

/// <summary>"New listing matches your search": instant on publication, or a daily / weekly digest.</summary>
public interface ISavedSearchAlertService
{
    Task MatchNewListingAsync(Guid listingId, CancellationToken ct);
    Task SendDigestsAsync(NotificationFrequency frequency, CancellationToken ct);
}

/// <summary>
/// Matching reuses <see cref="ListingFilterBuilder"/> — the exact rules of the search page — so an alert never points to
/// a listing the user would not find with the same filters. The denormalized columns of SavedSearches pre-filter
/// candidates with an index before the full filter runs.
/// </summary>
public sealed class SavedSearchAlertService(
    IApplicationDbContext db,
    INotificationService notifications,
    IExchangeRateService rates,
    IListingTextSearch textSearch,
    IOptions<AlertOptions> options,
    TimeProvider clock,
    ILogger<SavedSearchAlertService> logger) : ISavedSearchAlertService
{
    public async Task MatchNewListingAsync(Guid listingId, CancellationToken ct)
    {
        var listing = await db.Listings.AsNoTracking()
            .Where(x => x.Id == listingId && x.Status == ListingStatus.Published)
            .Select(x => new
            {
                x.Id, x.OwnerId, x.OfferType, x.PropertyTypeId, x.GovernorateId, x.CityId, x.ReferenceNumber, x.Slug,
                x.TitleAr, x.TitleEn, x.Price, Currency = x.Currency.Code
            })
            .FirstOrDefaultAsync(ct);
        if (listing is null) return; // unpublished again before the job ran

        var candidates = await db.SavedSearches.AsNoTracking()
            .Where(s => s.NotificationsEnabled && s.Frequency == NotificationFrequency.Instant && s.UserId != listing.OwnerId &&
                        (s.OfferType == null || s.OfferType == listing.OfferType) &&
                        (s.PropertyTypeId == null || s.PropertyTypeId == listing.PropertyTypeId) &&
                        (s.GovernorateId == null || s.GovernorateId == listing.GovernorateId) &&
                        (s.CityId == null || s.CityId == listing.CityId))
            .OrderBy(s => s.CreatedAt)
            .Take(options.Value.MaxInstantMatchCandidates)
            .Select(s => new { s.Id, s.UserId, s.Name, s.FiltersJson })
            .ToListAsync(ct);
        if (candidates.Count == 0) return;

        var now = Now();
        var rate = await rates.GetUsdToSypRateAsync(ct);
        var title = AlertText.ListingTitle(listing.TitleAr, listing.TitleEn, listing.ReferenceNumber);
        var price = AlertText.Money(listing.Price, listing.Currency);
        var matched = new List<Guid>();
        var notifiedUsers = new HashSet<Guid>();

        // One user with several matching searches gets one notification (the oldest matching search).
        foreach (var search in candidates)
        {
            if (notifiedUsers.Contains(search.UserId)) continue;
            var filters = Deserialize(search.FiltersJson, search.Id);
            if (filters is null) continue;

            var single = db.Listings.AsNoTracking().Where(x => x.Id == listingId);
            if (!await ListingFilterBuilder.Apply(single, filters, now, rate, textSearch).AnyAsync(ct)) continue;

            matched.Add(search.Id);
            notifiedUsers.Add(search.UserId);
            await notifications.NotifyAsync(new NotificationMessage(search.UserId, NotificationType.SavedSearchMatch,
                "Notification.SavedSearchMatch.Title", "Notification.SavedSearchMatch.Body")
            {
                TitleArgs = [search.Name],
                BodyArgs = [title, price],
                GroupKey = $"saved-search:{search.Id:N}",
                GroupedTitleKey = "Notification.SavedSearchMatch.GroupedTitle",
                LinkPath = $"/listings/{listing.ReferenceNumber}-{listing.Slug}",
                Data = new { savedSearchId = search.Id, listingId },
                // The email of a saved search is the digest (daily / weekly searches); instant = in-app + push.
                ExcludedChannels = [NotificationChannel.Email]
            }, ct);
        }

        if (matched.Count > 0)
        {
            await StampNotifiedAsync(matched, now, ct);
            logger.LogInformation("Listing {ListingId} matched {Count} instant saved searches", listingId, matched.Count);
        }
    }

    public async Task SendDigestsAsync(NotificationFrequency frequency, CancellationToken ct)
    {
        if (frequency == NotificationFrequency.Instant) return;

        var now = Now();
        // A little slack so a run a few minutes early (misfire, restart) does not skip a whole period.
        var dueBefore = frequency == NotificationFrequency.Daily ? now.AddHours(-20) : now.AddDays(-6.5);
        var searches = await db.SavedSearches.AsNoTracking()
            .Where(s => s.NotificationsEnabled && s.Frequency == frequency && (s.LastNotifiedAt == null || s.LastNotifiedAt <= dueBefore))
            .Select(s => new { s.Id, s.UserId, s.Name, s.FiltersJson, Since = s.LastNotifiedAt ?? s.CreatedAt })
            .ToListAsync(ct);
        if (searches.Count == 0) return;

        var rate = await rates.GetUsdToSypRateAsync(ct);
        var sent = 0;
        foreach (var search in searches)
        {
            ct.ThrowIfCancellationRequested();
            var filters = Deserialize(search.FiltersJson, search.Id);
            if (filters is null) continue;

            var since = search.Since;
            var userId = search.UserId;
            var fresh = db.Listings.AsNoTracking().Where(x => x.PublishedAt > since && x.PublishedAt <= now && x.OwnerId != userId);
            var count = await ListingFilterBuilder.Apply(fresh, filters, now, rate, textSearch).CountAsync(ct);

            if (count > 0)
            {
                sent++;
                await notifications.NotifyAsync(new NotificationMessage(userId, NotificationType.SavedSearchMatch,
                    "Notification.SavedSearchMatch.GroupedTitle", "Notification.SavedSearchDigest.Body")
                {
                    TitleArgs = [count, search.Name],
                    LinkPath = $"/search?savedSearch={search.Id}",
                    Data = new { savedSearchId = search.Id, count }
                }, ct);
            }

        }

        // The next window starts now for every processed search, with or without results.
        await StampNotifiedAsync(searches.Select(s => s.Id).ToList(), now, ct);
        logger.LogInformation("{Frequency} saved-search digest: {Sent} of {Total} searches had new listings", frequency, sent, searches.Count);
    }

    /// <summary>Sets LastNotifiedAt in batches (tracked update: provider-agnostic, one save per batch).</summary>
    private async Task StampNotifiedAsync(IReadOnlyList<Guid> ids, DateTime now, CancellationToken ct)
    {
        foreach (var chunk in ids.Chunk(500))
        {
            var rows = await db.SavedSearches.Where(s => chunk.Contains(s.Id)).ToListAsync(ct);
            foreach (var row in rows) row.LastNotifiedAt = now;
            await db.SaveChangesAsync(ct);
        }
    }

    private SearchListingsQuery? Deserialize(string json, Guid id)
    {
        try
        {
            return JsonSerializer.Deserialize<SearchListingsQuery>(json, SavedSearchService.Json);
        }
        catch (JsonException ex)
        {
            logger.LogWarning(ex, "Saved search {Id} has unreadable filters", id);
            return null;
        }
    }

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;
}

// =====================================================================================
// Price drops
// =====================================================================================

public interface IPriceDropAlertService
{
    Task NotifyFavoritesAsync(Guid listingId, decimal previousPriceUsd, CancellationToken ct);
}

/// <summary>
/// Compared in USD (SYP listings move with the exchange rate, which is not a price change by the owner).
/// Each favorite remembers the last price it was alerted for: no repeat for the same or a higher price.
/// </summary>
public sealed class PriceDropAlertService(
    IApplicationDbContext db,
    INotificationService notifications,
    IOptions<AlertOptions> options,
    ILogger<PriceDropAlertService> logger) : IPriceDropAlertService
{
    public async Task NotifyFavoritesAsync(Guid listingId, decimal previousPriceUsd, CancellationToken ct)
    {
        var listing = await db.Listings.AsNoTracking()
            .Where(x => x.Id == listingId && x.Status == ListingStatus.Published)
            .Select(x => new { x.OwnerId, x.PriceInUsd, x.Price, Currency = x.Currency.Code, x.ReferenceNumber, x.Slug, x.TitleAr, x.TitleEn })
            .FirstOrDefaultAsync(ct);
        if (listing is null || listing.PriceInUsd <= 0) return;

        var minRatio = options.Value.PriceDropMinPercent / 100m;
        var favorites = await db.Favorites.Where(f => f.ListingId == listingId && f.UserId != listing.OwnerId).ToListAsync(ct);
        var title = AlertText.ListingTitle(listing.TitleAr, listing.TitleEn, listing.ReferenceNumber);
        var price = AlertText.Money(listing.Price, listing.Currency);
        var notified = 0;

        foreach (var favorite in favorites)
        {
            var reference = favorite.LastNotifiedPriceUsd ?? previousPriceUsd;
            if (reference <= 0 || (reference - listing.PriceInUsd) / reference < minRatio) continue;

            var percent = Math.Round((reference - listing.PriceInUsd) / reference * 100m, 0, MidpointRounding.AwayFromZero);
            favorite.LastNotifiedPriceUsd = listing.PriceInUsd;
            notified++;

            await notifications.NotifyAsync(new NotificationMessage(favorite.UserId, NotificationType.PriceDrop,
                "Notification.PriceDrop.Title", "Notification.PriceDrop.Body")
            {
                BodyArgs = [title, price, percent.ToString(CultureInfo.InvariantCulture)],
                LinkPath = $"/listings/{listing.ReferenceNumber}-{listing.Slug}",
                Data = new { listingId, priceUsd = listing.PriceInUsd }
            }, ct);
        }

        await db.SaveChangesAsync(ct);
        if (notified > 0) logger.LogInformation("Price drop on {ListingId}: {Count} favorites notified", listingId, notified);
    }
}

// =====================================================================================
// Listing lifecycle (expiry, reminders, featured)
// =====================================================================================

public interface IListingLifecycleService
{
    /// <summary>Published listings past ExpiresAt → Expired, owners notified. Returns the number expired.</summary>
    Task<int> ExpireListingsAsync(CancellationToken ct);
    Task<int> SendExpiryRemindersAsync(CancellationToken ct);
    Task<int> ClearExpiredFeaturedAsync(CancellationToken ct);
}

public sealed class ListingLifecycleService(
    IApplicationDbContext db,
    INotificationService notifications,
    IOptions<AlertOptions> options,
    TimeProvider clock,
    ILogger<ListingLifecycleService> logger) : IListingLifecycleService
{
    private const int Batch = 500;

    public async Task<int> ExpireListingsAsync(CancellationToken ct)
    {
        var total = 0;
        while (true)
        {
            var now = Now();
            var batch = await db.Listings.AsNoTracking()
                .Where(x => x.Status == ListingStatus.Published && x.ExpiresAt != null && x.ExpiresAt <= now)
                .OrderBy(x => x.ExpiresAt)
                .Take(Batch)
                .Select(x => new { x.Id, x.OwnerId, x.ReferenceNumber })
                .ToListAsync(ct);
            if (batch.Count == 0) break;

            var ids = batch.Select(b => b.Id).ToList();
            // Status re-checked in the UPDATE: a listing renewed in between is left alone.
            await db.Listings.Where(x => ids.Contains(x.Id) && x.Status == ListingStatus.Published && x.ExpiresAt <= now)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, ListingStatus.Expired), ct);

            // Only owners whose listing really expired are told (a renewal in between left the listing published).
            var expiredIds = (await db.Listings.AsNoTracking()
                .Where(x => ids.Contains(x.Id) && x.Status == ListingStatus.Expired)
                .Select(x => x.Id).ToListAsync(ct)).ToHashSet();

            foreach (var listing in batch.Where(b => expiredIds.Contains(b.Id)))
                await notifications.NotifyAsync(new NotificationMessage(listing.OwnerId, NotificationType.ListingExpired,
                    "Notification.ListingExpired.Title", "Notification.ListingExpired.Body")
                {
                    BodyArgs = [listing.ReferenceNumber],
                    LinkPath = "/dashboard/listings",
                    Data = new { listingId = listing.Id }
                }, ct);

            total += expiredIds.Count;
            if (batch.Count < Batch) break;
        }

        if (total > 0) logger.LogInformation("Expired {Count} listings", total);
        return total;
    }

    public async Task<int> SendExpiryRemindersAsync(CancellationToken ct)
    {
        var now = Now();
        var until = now.AddDays(options.Value.ExpiryReminderDays);
        var due = await db.Listings.AsNoTracking()
            .Where(x => x.Status == ListingStatus.Published && x.ExpiresAt > now && x.ExpiresAt <= until && x.ExpiryReminderSentAt == null)
            .Select(x => new { x.Id, x.OwnerId, x.ReferenceNumber, ExpiresAt = x.ExpiresAt!.Value })
            .ToListAsync(ct);

        foreach (var listing in due)
        {
            var days = Math.Max(1, (int)Math.Ceiling((listing.ExpiresAt - now).TotalDays));
            await notifications.NotifyAsync(new NotificationMessage(listing.OwnerId, NotificationType.ListingExpiringSoon,
                "Notification.ListingExpiringSoon.Title", "Notification.ListingExpiringSoon.Body")
            {
                BodyArgs = [listing.ReferenceNumber, days],
                LinkPath = "/dashboard/listings",
                Data = new { listingId = listing.Id, expiresAt = listing.ExpiresAt }
            }, ct);
        }

        if (due.Count > 0)
        {
            var ids = due.Select(d => d.Id).ToList();
            await db.Listings.Where(x => ids.Contains(x.Id)).ExecuteUpdateAsync(s => s.SetProperty(x => x.ExpiryReminderSentAt, now), ct);
            logger.LogInformation("Sent {Count} expiry reminders", due.Count);
        }
        return due.Count;
    }

    public async Task<int> ClearExpiredFeaturedAsync(CancellationToken ct)
    {
        var now = Now();
        var cleared = await db.Listings
            .Where(x => x.FeaturedUntil != null && x.FeaturedUntil <= now)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.FeaturedUntil, (DateTime?)null), ct);
        if (cleared > 0) logger.LogInformation("Cleared {Count} expired featured flags", cleared);
        return cleared;
    }

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;
}

// =====================================================================================
// Weekly email digest
// =====================================================================================

public interface IWeeklyDigestService
{
    Task<int> SendAsync(CancellationToken ct);
}

/// <summary>
/// Friday email for users who turned the weekly digest on (an explicit opt-in, so it is sent directly by email rather
/// than through the per-type channel matrix). Users with nothing to report get nothing.
/// </summary>
public sealed class WeeklyDigestService(
    IApplicationDbContext db,
    IChatService chat,
    IEmailSender email,
    INotificationEmailRenderer renderer,
    IBilingualTextProvider texts,
    IExchangeRateService rates,
    IListingTextSearch textSearch,
    IOptions<AlertOptions> options,
    IOptions<SiteOptions> site,
    TimeProvider clock,
    ILogger<WeeklyDigestService> logger) : IWeeklyDigestService
{
    public async Task<int> SendAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var utcNow = now.UtcDateTime;
        var weekAgo = utcNow.AddDays(-7);
        var rate = await rates.GetUsdToSypRateAsync(ct);
        var batchSize = options.Value.DigestBatchSize;
        var sent = 0;
        var page = 0;

        while (true)
        {
            var users = await db.UserNotificationSettings.AsNoTracking()
                .Where(s => s.WeeklyDigestEnabled && s.User.Email != null && !s.User.IsDeleted &&
                            (s.User.LockoutEnd == null || s.User.LockoutEnd <= now))
                .OrderBy(s => s.UserId)
                .Skip(page * batchSize)
                .Take(batchSize)
                .Select(s => new { s.UserId, s.User.Email, s.User.FullName, Arabic = s.User.PreferredLanguage == Language.Arabic })
                .ToListAsync(ct);
            if (users.Count == 0) break;

            foreach (var user in users)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    if (await SendOneAsync(user.UserId, user.Email!, user.FullName, user.Arabic, utcNow, weekAgo, rate, ct)) sent++;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // One bad address must not stop the digest for everybody else.
                    logger.LogWarning(ex, "Weekly digest for {UserId} failed", user.UserId);
                }
            }

            page++;
            if (users.Count < batchSize) break;
        }

        logger.LogInformation("Weekly digest sent to {Count} users", sent);
        return sent;
    }

    private async Task<bool> SendOneAsync(Guid userId, string to, string name, bool arabic, DateTime now, DateTime weekAgo,
        decimal? rate, CancellationToken ct)
    {
        var listings = await db.Listings.AsNoTracking()
            .Where(x => x.OwnerId == userId && x.Status == ListingStatus.Published)
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Active = g.Count(),
                Views = g.Sum(x => x.ViewCount),
                Favorites = g.Sum(x => x.FavoriteCount),
                Expiring = g.Count(x => x.ExpiresAt != null && x.ExpiresAt <= now.AddDays(7))
            })
            .FirstOrDefaultAsync(ct);

        var unreadMessages = (await chat.GetUnreadAsync(userId, ct)).TotalUnread;

        var newMatches = 0;
        var searches = await db.SavedSearches.AsNoTracking().Where(s => s.UserId == userId).Select(s => s.FiltersJson).ToListAsync(ct);
        foreach (var json in searches)
        {
            SearchListingsQuery? filters;
            try { filters = JsonSerializer.Deserialize<SearchListingsQuery>(json, SavedSearchService.Json); }
            catch (JsonException) { continue; }
            if (filters is null) continue;
            var fresh = db.Listings.AsNoTracking().Where(x => x.PublishedAt > weekAgo && x.OwnerId != userId);
            newMatches += await ListingFilterBuilder.Apply(fresh, filters, now, rate, textSearch).CountAsync(ct);
        }

        if ((listings?.Active ?? 0) == 0 && unreadMessages == 0 && newMatches == 0) return false;

        string T(string key, params object[] args) => texts.Get(arabic, key, args);
        static string N(int value) => value.ToString("N0", CultureInfo.InvariantCulture);

        var body = new StringBuilder();
        if (listings is { Active: > 0 })
        {
            body.AppendLine("• " + T("Digest.ActiveListings", N(listings.Active)));
            body.AppendLine("• " + T("Digest.Views", N(listings.Views)));
            body.AppendLine("• " + T("Digest.Favorites", N(listings.Favorites)));
            if (listings.Expiring > 0) body.AppendLine("• " + T("Digest.Expiring", N(listings.Expiring)));
        }
        if (unreadMessages > 0) body.AppendLine("• " + T("Digest.UnreadMessages", N(unreadMessages)));
        if (newMatches > 0) body.AppendLine("• " + T("Digest.NewMatches", N(newMatches)));

        var lang = arabic ? Lang.Arabic : Lang.English;
        var baseUrl = site.Value.PublicUrl.TrimEnd('/');
        var rendered = renderer.Render(arabic, name, T("Digest.Title"), body.ToString().TrimEnd(),
            $"{baseUrl}/{lang}/dashboard", $"{baseUrl}/{lang}{NotificationDeliveryService.SettingsPath}");
        await email.SendAsync(to, rendered.Subject, rendered.Html, ct);
        return true;
    }
}

// =====================================================================================
// Shared text helpers
// =====================================================================================

internal static class AlertText
{
    /// <summary>Listing title in each language (falls back to the other language, then to "#reference").</summary>
    public static BilingualText ListingTitle(string? ar, string? en, long reference)
    {
        var fallback = $"#{reference}";
        return new BilingualText(ar ?? en ?? fallback, en ?? ar ?? fallback);
    }

    /// <summary>"$120,000" / "450,000,000 SYP" — Latin digits, like the rest of the platform.</summary>
    public static string Money(decimal amount, string currency) =>
        currency == Listings.ListingProjections.Usd
            ? "$" + amount.ToString("N0", CultureInfo.InvariantCulture)
            : $"{amount.ToString("N0", CultureInfo.InvariantCulture)} {currency}";
}
