using Microsoft.EntityFrameworkCore;
using NSubstitute;
using RealEstate.Application.Common.Exceptions;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Application.Common.Jobs;
using RealEstate.Application.Features.Listings;
using RealEstate.Domain.Entities.Listings;
using RealEstate.Domain.Enums;
using RealEstate.Domain.Exceptions;
using RealEstate.Infrastructure.Persistence;
using RealEstate.UnitTests.Common;

namespace RealEstate.UnitTests.Listings;

public class ListingServiceTests : IDisposable
{
    private readonly ApplicationDbContext _db = TestDb.Create();
    private readonly IViewCounter _views = Substitute.For<IViewCounter>();
    private readonly IFraudDetector _fraud = Substitute.For<IFraudDetector>();
    private readonly IBackgroundJobQueue _jobs = Substitute.For<IBackgroundJobQueue>();

    private ListingService Service(ICurrentUserService user, Action<Application.Common.Options.ListingOptions>? options = null) =>
        new(_db, user, Fakes.Rates(150m), _views, _fraud, _jobs, Microsoft.Extensions.Options.Options.Create(new AlertOptions()),
            Fakes.ListingOptions(options), Fakes.Clock());

    private static ListingUpsertRequest ValidRequest(Action<ListingUpsertRequestBuilder>? configure = null)
    {
        var b = new ListingUpsertRequestBuilder();
        configure?.Invoke(b);
        return b.Build();
    }

    [Fact]
    public async Task Create_saves_a_draft_with_price_in_usd_and_slug()
    {
        var owner = _db.AddUser();
        var result = await Service(Fakes.User(owner.Id)).CreateAsync(ValidRequest(b => { b.Price = 15_000_000; b.CurrencyId = 2; }), default);

        result.Status.ShouldBe(ListingStatus.Draft);
        result.Slug.ShouldBe("apartment-in-mezzeh");
        var saved = await _db.Listings.SingleAsync();
        saved.OwnerId.ShouldBe(owner.Id);
        saved.PriceInUsd.ShouldBe(100_000m);          // 15,000,000 SYP / 150
        saved.Amenities.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Create_land_drops_room_fields()
    {
        var owner = _db.AddUser();
        await Service(Fakes.User(owner.Id)).CreateAsync(ValidRequest(b => b.PropertyTypeId = 4 /* land */), default);

        var saved = await _db.Listings.SingleAsync();
        saved.Bedrooms.ShouldBeNull();
        saved.Floor.ShouldBeNull();
    }

    [Fact]
    public async Task Create_rejects_city_from_another_governorate()
    {
        var owner = _db.AddUser();
        var ex = await Should.ThrowAsync<BusinessRuleException>(() =>
            Service(Fakes.User(owner.Id)).CreateAsync(ValidRequest(b => b.CityId = 301 /* Aleppo */), default));
        ex.MessageKey.ShouldBe("Listing.InvalidLocation");
    }

    [Fact]
    public async Task Price_only_edit_keeps_listing_published()
    {
        var owner = _db.AddUser();
        var service = Service(Fakes.User(owner.Id));
        var created = await service.CreateAsync(ValidRequest(), default);
        await PublishAsync(created.Id);

        var (listing, sentToReview) = await service.UpdateAsync(created.Id, ValidRequest(b => b.Price = 90_000), default);

        sentToReview.ShouldBeFalse();
        listing.Status.ShouldBe(ListingStatus.Published);
        (await _db.Listings.SingleAsync()).PriceInUsd.ShouldBe(90_000m);
    }

    [Fact]
    public async Task Price_cut_on_a_live_listing_enqueues_the_price_drop_alert()
    {
        var owner = _db.AddUser();
        var service = Service(Fakes.User(owner.Id));
        var created = await service.CreateAsync(ValidRequest(b => b.Price = 100_000), default);
        await PublishAsync(created.Id);

        await service.UpdateAsync(created.Id, ValidRequest(b => b.Price = 99_500), default); // −0.5 %: below the 2 % threshold
        _jobs.DidNotReceiveWithAnyArgs().ListingPriceDropped(default, default);

        await service.UpdateAsync(created.Id, ValidRequest(b => b.Price = 90_000), default); // −9.5 %
        _jobs.Received(1).ListingPriceDropped(created.Id, 99_500m);
    }

    [Fact]
    public async Task Price_increase_or_draft_edit_does_not_alert()
    {
        var owner = _db.AddUser();
        var service = Service(Fakes.User(owner.Id));
        var created = await service.CreateAsync(ValidRequest(b => b.Price = 100_000), default);

        await service.UpdateAsync(created.Id, ValidRequest(b => b.Price = 50_000), default); // draft: nobody can have it in favorites
        await PublishAsync(created.Id);
        await service.UpdateAsync(created.Id, ValidRequest(b => b.Price = 80_000), default); // increase

        _jobs.DidNotReceiveWithAnyArgs().ListingPriceDropped(default, default);
    }

    [Fact]
    public async Task Title_edit_sends_published_listing_back_to_review()
    {
        var owner = _db.AddUser();
        var service = Service(Fakes.User(owner.Id));
        var created = await service.CreateAsync(ValidRequest(), default);
        await PublishAsync(created.Id);

        var (listing, sentToReview) = await service.UpdateAsync(created.Id, ValidRequest(b => b.TitleEn = "Renovated apartment in Mezzeh"), default);

        sentToReview.ShouldBeTrue();
        listing.Status.ShouldBe(ListingStatus.PendingReview);
    }

    [Fact]
    public async Task Non_owner_cannot_edit()
    {
        var owner = _db.AddUser();
        var created = await Service(Fakes.User(owner.Id)).CreateAsync(ValidRequest(), default);

        await Should.ThrowAsync<ForbiddenException>(() =>
            Service(Fakes.User(Guid.NewGuid())).UpdateAsync(created.Id, ValidRequest(), default));
    }

    [Fact]
    public async Task Staff_can_delete_but_not_edit()
    {
        var owner = _db.AddUser();
        var created = await Service(Fakes.User(owner.Id)).CreateAsync(ValidRequest(), default);
        var staff = Service(Fakes.Staff());

        await Should.ThrowAsync<ForbiddenException>(() => staff.UpdateAsync(created.Id, ValidRequest(), default));
        await staff.DeleteAsync(created.Id, default);

        (await _db.Listings.AnyAsync()).ShouldBeFalse(); // hidden by the soft-delete query filter
    }

    [Fact]
    public async Task Submit_without_photos_is_rejected()
    {
        var owner = _db.AddUser();
        var service = Service(Fakes.User(owner.Id));
        var created = await service.CreateAsync(ValidRequest(), default);

        var ex = await Should.ThrowAsync<BusinessRuleException>(() => service.SubmitAsync(created.Id, default));
        ex.MessageKey.ShouldBe("Listing.NoPhotos");
    }

    [Fact]
    public async Task Submit_with_photo_goes_to_review()
    {
        var owner = _db.AddUser();
        var service = Service(Fakes.User(owner.Id));
        var created = await service.CreateAsync(ValidRequest(), default);
        await AddPhotoAsync(created.Id);

        var status = await service.SubmitAsync(created.Id, default);

        status.Status.ShouldBe(ListingStatus.PendingReview);
        await _fraud.Received(1).AnalyzeAsync(created.Id, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Submit_respects_the_free_active_listings_quota()
    {
        var owner = _db.AddUser();
        _db.Listings.Add(ListingFactory.Published(owner.Id));
        await _db.SaveChangesAsync();

        var service = Service(Fakes.User(owner.Id), o => o.FreeActiveListingsLimit = 1);
        var created = await service.CreateAsync(ValidRequest(), default);
        await AddPhotoAsync(created.Id);

        var ex = await Should.ThrowAsync<BusinessRuleException>(() => service.SubmitAsync(created.Id, default));
        ex.MessageKey.ShouldBe("Listing.QuotaExceeded");
    }

    [Fact]
    public async Task Marking_a_sale_listing_as_rented_fails()
    {
        var owner = _db.AddUser();
        var listing = ListingFactory.Published(owner.Id);
        _db.Listings.Add(listing);
        await _db.SaveChangesAsync();

        await Should.ThrowAsync<DomainException>(() =>
            Service(Fakes.User(owner.Id)).ChangeStatusAsync(listing.Id, ListingStatus.Rented, default));
    }

    [Fact]
    public async Task Pending_listing_is_hidden_from_the_public_but_visible_to_owner()
    {
        var owner = _db.AddUser();
        var created = await Service(Fakes.User(owner.Id)).CreateAsync(ValidRequest(), default);

        await Should.ThrowAsync<NotFoundException>(() => Service(Fakes.User(null)).GetByIdAsync(created.Id, default));
        var own = await Service(Fakes.User(owner.Id)).GetByIdAsync(created.Id, default);
        own.IsOwner.ShouldBeTrue();
    }

    [Fact]
    public async Task Public_view_counts_and_fuzzes_hidden_location()
    {
        var owner = _db.AddUser();
        var listing = ListingFactory.Published(owner.Id, l => l.HideExactLocation = true);
        _db.Listings.Add(listing);
        await _db.SaveChangesAsync();

        var dto = await Service(Fakes.User(null)).GetByIdAsync(listing.Id, default);

        dto.IsLocationApproximate.ShouldBeTrue();
        dto.Location!.Lat.ShouldNotBe(33.50);
        dto.Price.AmountSyp.ShouldBe(15_000_000m); // 100,000 USD × 150
        _views.Received(1).RegisterView(listing.Id, Arg.Any<string>());
    }

    // ---------- helpers ----------

    private async Task PublishAsync(Guid id)
    {
        var listing = await _db.Listings.SingleAsync(x => x.Id == id);
        listing.Status = ListingStatus.Published;
        await _db.SaveChangesAsync();
    }

    private async Task AddPhotoAsync(Guid listingId)
    {
        _db.ListingMedia.Add(new ListingMedia
        {
            ListingId = listingId, MediaType = MediaType.Image, StorageKey = "k", Url = "u", IsPrimary = true
        });
        await _db.SaveChangesAsync();
    }

    public void Dispose() => _db.Dispose();
}

/// <summary>Mutable builder because ListingUpsertRequest uses init-only properties.</summary>
public sealed class ListingUpsertRequestBuilder
{
    public string? TitleEn { get; set; } = "Apartment in Mezzeh";
    public int PropertyTypeId { get; set; } = 1;
    public decimal Price { get; set; } = 100_000;
    public int CurrencyId { get; set; } = 1;
    public int CityId { get; set; } = 101;

    public ListingUpsertRequest Build() => new()
    {
        TitleAr = "شقة في المزة",
        TitleEn = TitleEn,
        PropertyTypeId = PropertyTypeId,
        OfferType = OfferType.Sale,
        Price = Price,
        CurrencyId = CurrencyId,
        Area = 150,
        Bedrooms = 3,
        Bathrooms = 2,
        Floor = 4,
        TotalFloors = 8,
        Furnishing = FurnishingStatus.Unfurnished,
        PowerBackup = PowerBackup.Solar | PowerBackup.Amperes,
        WaterSource = WaterSource.Mains,
        GovernorateId = 1,
        CityId = CityId,
        NeighborhoodId = CityId == 101 ? 10101 : null,
        Location = new GeoPointDto(33.50, 36.25),
        AmenityIds = [1, 2]
    };
}
