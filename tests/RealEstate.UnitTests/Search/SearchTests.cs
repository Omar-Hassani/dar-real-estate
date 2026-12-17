using System.Globalization;
using NSubstitute;
using RealEstate.Application.Common.Localization;
using RealEstate.Application.Common.Pagination;
using RealEstate.Application.Features.Listings;
using RealEstate.Application.Features.Search;
using RealEstate.Domain.Entities.Listings;
using RealEstate.Domain.Enums;
using RealEstate.Infrastructure.Persistence;
using RealEstate.Infrastructure.Search;
using RealEstate.UnitTests.Common;

namespace RealEstate.UnitTests.Search;

/// <summary>Filter logic tested on plain in-memory lists (LINQ-to-objects): fast and DB-independent.</summary>
public class ListingFilterBuilderTests
{
    private static readonly DateTime Now = Fakes.Now.UtcDateTime;
    private static readonly Guid Owner = Guid.NewGuid();

    private static List<Listing> Data() =>
    [
        ListingFactory.Published(Owner, l => { l.TitleAr = "A"; l.PriceInUsd = 50_000; l.Area = 90; l.Bedrooms = 2; }),
        ListingFactory.Published(Owner, l =>
        {
            l.TitleAr = "B"; l.PriceInUsd = 120_000; l.Area = 200; l.Bedrooms = 4; l.Finishing = FinishingType.Deluxe;
            l.PowerBackup = PowerBackup.Solar | PowerBackup.Amperes; l.WaterSource = WaterSource.Mains | WaterSource.Tank;
            l.Amenities = [new ListingAmenity { AmenityId = 1 }, new ListingAmenity { AmenityId = 4 }];
            l.ElectricityHours = 16;
        }),
        ListingFactory.Published(Owner, l => { l.TitleAr = "C"; l.OfferType = OfferType.Rent; l.RentPeriod = RentPeriod.Monthly; l.PriceInUsd = 300; }),
        ListingFactory.Published(Owner, l => { l.TitleAr = "D-Aleppo"; l.GovernorateId = 3; l.CityId = 301; l.NeighborhoodId = null; }),
        ListingFactory.Published(Owner, l => { l.TitleAr = "E-draft"; l.Status = ListingStatus.Draft; })
    ];

    private static List<string?> Run(SearchListingsQuery q, decimal? rate = 150m) =>
        ListingFilterBuilder.Apply(Data().AsQueryable(), q, Now, rate).Select(x => x.TitleAr).ToList();

    [Fact]
    public void Only_published_listings_are_searchable() =>
        Run(new SearchListingsQuery()).ShouldNotContain("E-draft");

    [Fact]
    public void Filters_by_city_and_offer_type() =>
        Run(new SearchListingsQuery { CityId = 101, OfferType = OfferType.Sale }).ShouldBe(["A", "B"], ignoreOrder: true);

    [Fact]
    public void Usd_price_range()
    {
        Run(new SearchListingsQuery { CityId = 101, OfferType = OfferType.Sale, MinPrice = 60_000, MaxPrice = 150_000 }).ShouldBe(["B"]);
    }

    [Fact]
    public void Syp_price_range_is_converted_with_the_parallel_rate()
    {
        // 7.5M .. 9M SYP at 150 = 50,000 .. 60,000 USD → only A (50,000 USD) and D (100,000 USD) excluded
        var query = new SearchListingsQuery { Currency = "SYP", MinPrice = 7_500_000, MaxPrice = 9_000_000 };
        Run(query, rate: 150m).ShouldBe(["A"]);
    }

    [Fact]
    public void Syp_price_filter_is_ignored_when_no_rate_is_available() =>
        Run(new SearchListingsQuery { Currency = "SYP", MinPrice = 1, MaxPrice = 2 }, rate: null).Count.ShouldBe(4);

    [Fact]
    public void Size_finishing_and_electricity_filters() =>
        Run(new SearchListingsQuery { MinArea = 150, MinBedrooms = 3, MinFinishing = FinishingType.Good, MinElectricityHours = 12 })
            .ShouldBe(["B"]);

    [Fact]
    public void Flags_require_all_selected_values()
    {
        Run(new SearchListingsQuery { PowerBackup = [PowerBackup.Solar, PowerBackup.Amperes] }).ShouldBe(["B"]);
        Run(new SearchListingsQuery { PowerBackup = [PowerBackup.Generator] }).ShouldBeEmpty();
        Run(new SearchListingsQuery { WaterSource = [WaterSource.Tank] }).ShouldBe(["B"]);
    }

    [Fact]
    public void Amenities_require_all_selected() =>
        Run(new SearchListingsQuery { AmenityIds = [1, 4] }).ShouldBe(["B"]);

    [Fact]
    public void Bounding_box_keeps_only_points_inside()
    {
        var q = new SearchListingsQuery { MinLat = 33.4, MinLng = 36.1, MaxLat = 33.6, MaxLng = 36.4 };
        Run(q).Count.ShouldBe(4);

        var far = new SearchListingsQuery { MinLat = 36.0, MinLng = 37.0, MaxLat = 36.3, MaxLng = 37.3 };
        Run(far).ShouldBeEmpty();
    }

    [Fact]
    public void Newest_sort_puts_featured_first()
    {
        var data = Data();
        data[0].FeaturedUntil = Now.AddDays(3);          // "A" featured
        data[1].PublishedAt = Now;                        // "B" newest
        var q = new SearchListingsQuery();

        var sorted = ListingFilterBuilder.ApplySort(ListingFilterBuilder.Apply(data.AsQueryable(), q, Now, 150m), q, Now)
            .Select(x => x.TitleAr).ToList();

        sorted[0].ShouldBe("A");
        sorted[1].ShouldBe("B");
    }

    [Fact]
    public void Price_sort_ascending()
    {
        var q = new SearchListingsQuery { OfferType = OfferType.Sale, Sort = ListingSort.PriceAsc };
        ListingFilterBuilder.ApplySort(ListingFilterBuilder.Apply(Data().AsQueryable(), q, Now, 150m), q, Now)
            .Select(x => x.PriceInUsd).ShouldBeInOrder(SortDirection.Ascending);
    }
}

public class FullTextConditionTests
{
    [Theory]
    [InlineData("شقة المزة", "\"شقة*\" AND \"المزة*\"")]
    [InlineData("villa \"pool\" NEAR(x)", "\"villa*\" AND \"pool*\" AND \"NEARx*\"")]   // quotes/parentheses stripped
    [InlineData("a b", null)]                                                        // single letters ignored
    public void Builds_a_safe_contains_condition(string input, string? expected) =>
        SqlServerListingTextSearch.BuildContainsCondition(input).ShouldBe(expected);
}

public class SearchServiceTests : IDisposable
{
    private readonly ApplicationDbContext _db = TestDb.Create();

    [Fact]
    public async Task Search_returns_paged_cards_with_syp_equivalent_and_favorites()
    {
        var owner = _db.AddUser();
        var viewer = _db.AddUser("+963944000002");
        for (var i = 0; i < 25; i++)
            _db.Listings.Add(ListingFactory.Published(owner.Id, l => { l.ReferenceNumber = 100_000 + i; l.PublishedAt = Fakes.Now.UtcDateTime.AddHours(-i); }));
        await _db.SaveChangesAsync();
        var first = _db.Listings.OrderByDescending(l => l.PublishedAt).First();
        _db.Favorites.Add(new RealEstate.Domain.Entities.Interaction.Favorite { UserId = viewer.Id, ListingId = first.Id });
        await _db.SaveChangesAsync();

        var service = new SearchService(_db, Fakes.Rates(150m), Substitute.For<IListingTextSearch>(), Fakes.User(viewer.Id),
            Fakes.ListingOptions(), Fakes.Clock());

        // Names are localized by the request culture: pin it (the machine's own UI language must not decide the result).
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = Lang.ArabicCulture;
        PagedResult<ListingCardDto> page;
        try { page = await service.SearchAsync(new SearchListingsQuery { CityId = 101, PageSize = 10 }, default); }
        finally { CultureInfo.CurrentUICulture = previous; }

        page.TotalCount.ShouldBe(25);
        page.Items.Count.ShouldBe(10);
        page.TotalPages.ShouldBe(3);
        page.Items[0].Id.ShouldBe(first.Id);
        page.Items[0].IsFavorite.ShouldBeTrue();
        page.Items[0].Price.AmountSyp.ShouldBe(15_000_000m);
        page.Items[0].City.ShouldBe("دمشق");
    }

    public void Dispose() => _db.Dispose();
}
