using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using RealEstate.Application.Common.Jobs;
using RealEstate.Application.Features.Alerts;
using RealEstate.Application.Features.Notifications;
using RealEstate.Application.Features.SavedSearches;
using RealEstate.Application.Features.Search;
using RealEstate.Domain.Entities.Interaction;
using RealEstate.Domain.Entities.Listings;
using RealEstate.Domain.Enums;
using RealEstate.Infrastructure.Persistence;
using RealEstate.UnitTests.Common;

namespace RealEstate.UnitTests.Alerts;

/// <summary>"A new listing matches your saved search": instant matching on publication and the daily / weekly digest.</summary>
public class SavedSearchAlertTests : IDisposable
{
    private readonly ApplicationDbContext _db = TestDb.Create();
    private readonly INotificationService _notifications = Substitute.For<INotificationService>();
    private readonly SavedSearchAlertService _service;
    private readonly Guid _owner;
    private readonly Guid _buyer;

    public SavedSearchAlertTests()
    {
        _service = new SavedSearchAlertService(_db, _notifications, Fakes.Rates(150m), Substitute.For<IListingTextSearch>(),
            Options.Create(new AlertOptions()), Fakes.Clock(), NullLogger<SavedSearchAlertService>.Instance);
        _owner = _db.AddUser("+963933000001").Id;
        _buyer = _db.AddUser("+963933000002").Id;
    }

    // ---------- helpers ----------

    private Listing AddListing(Action<Listing>? configure = null)
    {
        var listing = ListingFactory.Published(_owner, configure);
        listing.ReferenceNumber = 100000 + _db.Listings.Count() + 1;
        _db.Listings.Add(listing);
        _db.SaveChanges();
        return listing;
    }

    /// <summary>Stored exactly like SavedSearchService does: JSON filters + the denormalized pre-filter columns.</summary>
    private SavedSearch AddSearch(Guid userId, SearchListingsQuery filters, NotificationFrequency frequency = NotificationFrequency.Instant,
        bool enabled = true, string name = "بحثي", DateTime? lastNotifiedAt = null, DateTime? createdAt = null)
    {
        var search = new SavedSearch
        {
            Id = Guid.NewGuid(), UserId = userId, Name = name,
            FiltersJson = JsonSerializer.Serialize(filters, SavedSearchService.Json),
            OfferType = filters.OfferType,
            PropertyTypeId = filters.PropertyTypeIds is { Length: 1 } ? filters.PropertyTypeIds[0] : null,
            GovernorateId = filters.GovernorateId,
            CityId = filters.CityId,
            NotificationsEnabled = enabled, Frequency = frequency, LastNotifiedAt = lastNotifiedAt,
            CreatedAt = createdAt ?? Fakes.Now.UtcDateTime.AddDays(-10)
        };
        _db.SavedSearches.Add(search);
        _db.SaveChanges();
        return search;
    }

    private List<NotificationMessage> Sent() =>
        _notifications.ReceivedCalls()
            .Where(c => c.GetMethodInfo().Name == nameof(INotificationService.NotifyAsync))
            .Select(c => (NotificationMessage)c.GetArguments()[0]!)
            .ToList();

    // ---------- instant ----------

    [Fact]
    public async Task Matching_instant_search_is_notified_without_email()
    {
        var listing = AddListing();
        var search = AddSearch(_buyer, new SearchListingsQuery { CityId = 101, OfferType = OfferType.Sale, MaxPrice = 150_000 });

        await _service.MatchNewListingAsync(listing.Id, default);

        var message = Sent().ShouldHaveSingleItem();
        message.UserId.ShouldBe(_buyer);
        message.Type.ShouldBe(NotificationType.SavedSearchMatch);
        message.GroupKey.ShouldBe($"saved-search:{search.Id:N}");
        message.ExcludedChannels.ShouldBe([NotificationChannel.Email]);   // email goes out in the digest
        message.LinkPath.ShouldBe($"/listings/{listing.ReferenceNumber}-{listing.Slug}");
        (await _db.SavedSearches.AsNoTracking().SingleAsync()).LastNotifiedAt.ShouldBe(Fakes.Now.UtcDateTime);
    }

    [Theory]
    [MemberData(nameof(NonMatchingFilters))]
    public async Task Full_search_filters_decide_not_only_the_indexed_columns(SearchListingsQuery filters)
    {
        // Same city and offer type (passes the indexed pre-filter), but a JSON-only filter excludes the listing.
        var listing = AddListing();
        AddSearch(_buyer, filters);

        await _service.MatchNewListingAsync(listing.Id, default);

        Sent().ShouldBeEmpty();
    }

    public static TheoryData<SearchListingsQuery> NonMatchingFilters() => new()
    {
        new SearchListingsQuery { CityId = 101, OfferType = OfferType.Sale, MaxPrice = 90_000 },          // listing is 100,000 USD
        new SearchListingsQuery { CityId = 101, OfferType = OfferType.Sale, MinArea = 200 },             // 120 m²
        new SearchListingsQuery { CityId = 101, OfferType = OfferType.Sale, MinBedrooms = 4 },           // 3 bedrooms
        new SearchListingsQuery { CityId = 101, OfferType = OfferType.Sale, NeighborhoodIds = [10199] }, // other neighborhood
        new SearchListingsQuery { CityId = 101, Currency = "SYP", MaxPrice = 9_000_000 }                 // 60,000 USD at 150
    };

    [Fact]
    public async Task Other_city_or_offer_type_is_excluded_by_the_pre_filter()
    {
        var listing = AddListing();
        AddSearch(_buyer, new SearchListingsQuery { CityId = 301 });
        AddSearch(_buyer, new SearchListingsQuery { OfferType = OfferType.Rent });

        await _service.MatchNewListingAsync(listing.Id, default);

        Sent().ShouldBeEmpty();
    }

    [Fact]
    public async Task Syp_price_range_matches_with_the_live_rate()
    {
        var listing = AddListing(); // 100,000 USD = 15,000,000 SYP at 150
        AddSearch(_buyer, new SearchListingsQuery { CityId = 101, Currency = "SYP", MinPrice = 14_000_000, MaxPrice = 16_000_000 });

        await _service.MatchNewListingAsync(listing.Id, default);

        Sent().ShouldHaveSingleItem();
    }

    [Fact]
    public async Task Owner_disabled_and_non_instant_searches_are_not_notified_now()
    {
        var listing = AddListing();
        var filters = new SearchListingsQuery { CityId = 101 };
        AddSearch(_owner, filters);                                              // own listing
        AddSearch(_buyer, filters, enabled: false);                              // notifications off
        AddSearch(_buyer, filters, frequency: NotificationFrequency.Daily);      // digest only

        await _service.MatchNewListingAsync(listing.Id, default);

        Sent().ShouldBeEmpty();
    }

    [Fact]
    public async Task One_user_with_several_matching_searches_gets_one_notification()
    {
        var listing = AddListing();
        AddSearch(_buyer, new SearchListingsQuery { CityId = 101 }, name: "الأقدم", createdAt: Fakes.Now.UtcDateTime.AddDays(-20));
        AddSearch(_buyer, new SearchListingsQuery { GovernorateId = 1 }, name: "الأحدث", createdAt: Fakes.Now.UtcDateTime.AddDays(-2));

        await _service.MatchNewListingAsync(listing.Id, default);

        Sent().ShouldHaveSingleItem().TitleArgs.ShouldBe(["الأقدم"]);
    }

    [Fact]
    public async Task Listing_unpublished_before_the_job_ran_is_ignored()
    {
        var listing = AddListing(l => l.Status = ListingStatus.Rejected);
        AddSearch(_buyer, new SearchListingsQuery { CityId = 101 });

        await _service.MatchNewListingAsync(listing.Id, default);

        Sent().ShouldBeEmpty();
    }

    // ---------- digest ----------

    [Fact]
    public async Task Daily_digest_counts_listings_published_since_the_last_notification()
    {
        var since = Fakes.Now.UtcDateTime.AddDays(-2);
        AddListing(l => l.PublishedAt = Fakes.Now.UtcDateTime.AddDays(-1));   // new
        AddListing(l => l.PublishedAt = Fakes.Now.UtcDateTime.AddHours(-3));  // new
        AddListing(l => l.PublishedAt = Fakes.Now.UtcDateTime.AddDays(-5));   // before the window
        var search = AddSearch(_buyer, new SearchListingsQuery { CityId = 101 }, NotificationFrequency.Daily, lastNotifiedAt: since);

        await _service.SendDigestsAsync(NotificationFrequency.Daily, default);

        var message = Sent().ShouldHaveSingleItem();
        message.TitleArgs.ShouldBe(new object[] { 2, "بحثي" });
        message.LinkPath.ShouldBe($"/search?savedSearch={search.Id}");
        message.ExcludedChannels.ShouldBeEmpty();   // the digest is where the email goes out
    }

    [Fact]
    public async Task Digest_window_restarts_even_without_results_and_skips_searches_not_due()
    {
        var empty = AddSearch(_buyer, new SearchListingsQuery { CityId = 301 }, NotificationFrequency.Daily,
            lastNotifiedAt: Fakes.Now.UtcDateTime.AddDays(-2));
        var notDue = AddSearch(_buyer, new SearchListingsQuery { CityId = 101 }, NotificationFrequency.Daily,
            lastNotifiedAt: Fakes.Now.UtcDateTime.AddHours(-2));
        AddListing(l => l.PublishedAt = Fakes.Now.UtcDateTime.AddHours(-1));

        await _service.SendDigestsAsync(NotificationFrequency.Daily, default);

        Sent().ShouldBeEmpty();
        var rows = await _db.SavedSearches.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.LastNotifiedAt);
        rows[empty.Id].ShouldBe(Fakes.Now.UtcDateTime);                 // window restarted
        rows[notDue.Id].ShouldBe(Fakes.Now.UtcDateTime.AddHours(-2));   // untouched
    }

    [Fact]
    public async Task Weekly_digest_ignores_daily_searches()
    {
        AddListing(l => l.PublishedAt = Fakes.Now.UtcDateTime.AddDays(-1));
        AddSearch(_buyer, new SearchListingsQuery { CityId = 101 }, NotificationFrequency.Daily, lastNotifiedAt: Fakes.Now.UtcDateTime.AddDays(-3));

        await _service.SendDigestsAsync(NotificationFrequency.Weekly, default);

        Sent().ShouldBeEmpty();
    }

    [Fact]
    public async Task Owner_listings_are_not_counted_in_their_own_digest()
    {
        AddListing(l => l.PublishedAt = Fakes.Now.UtcDateTime.AddDays(-1));
        AddSearch(_owner, new SearchListingsQuery { CityId = 101 }, NotificationFrequency.Daily, lastNotifiedAt: Fakes.Now.UtcDateTime.AddDays(-2));

        await _service.SendDigestsAsync(NotificationFrequency.Daily, default);

        Sent().ShouldBeEmpty();
    }

    public void Dispose() => _db.Dispose();
}
