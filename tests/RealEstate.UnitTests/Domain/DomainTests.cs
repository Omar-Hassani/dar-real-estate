using RealEstate.Domain.Entities.Listings;
using RealEstate.Domain.Enums;
using RealEstate.Domain.Exceptions;
using RealEstate.Domain.Rules;
using RealEstate.Domain.ValueObjects;

namespace RealEstate.UnitTests.Domain;

public class ListingStateMachineTests
{
    private static readonly DateTime Now = new(2026, 11, 17, 10, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(ListingStatus.Draft, ListingStatus.PendingReview, true)]
    [InlineData(ListingStatus.Draft, ListingStatus.Published, false)]   // cannot skip moderation
    [InlineData(ListingStatus.PendingReview, ListingStatus.Published, true)]
    [InlineData(ListingStatus.Rejected, ListingStatus.PendingReview, true)]
    [InlineData(ListingStatus.Published, ListingStatus.Sold, true)]
    [InlineData(ListingStatus.Sold, ListingStatus.Published, false)]    // sold is final
    [InlineData(ListingStatus.Expired, ListingStatus.Published, true)]
    [InlineData(ListingStatus.Rented, ListingStatus.Published, true)]
    public void CanTransition_follows_the_workflow(ListingStatus from, ListingStatus to, bool expected) =>
        ListingStateMachine.CanTransition(from, to).ShouldBe(expected);

    [Fact]
    public void Approve_publishes_and_sets_expiry_but_keeps_first_publish_date()
    {
        var firstPublished = Now.AddDays(-30);
        var listing = new Listing { Status = ListingStatus.PendingReview, PublishedAt = firstPublished };

        listing.Approve(Now, durationDays: 60);

        listing.Status.ShouldBe(ListingStatus.Published);
        listing.PublishedAt.ShouldBe(firstPublished);
        listing.ExpiresAt.ShouldBe(Now.AddDays(60));
    }

    [Fact]
    public void Submitting_a_published_listing_throws()
    {
        var listing = new Listing { Status = ListingStatus.Published };
        Should.Throw<InvalidListingStateException>(() => listing.SubmitForReview());
    }

    [Fact]
    public void MarkRented_is_only_for_rental_listings()
    {
        var sale = new Listing { Status = ListingStatus.Published, OfferType = OfferType.Sale };
        var ex = Should.Throw<DomainException>(() => sale.MarkRented());
        ex.MessageKey.ShouldBe("Listing.StatusNotAllowedForOffer");

        var rent = new Listing { Status = ListingStatus.Published, OfferType = OfferType.Rent };
        rent.MarkRented();
        rent.Status.ShouldBe(ListingStatus.Rented);
    }

    [Fact]
    public void Renew_published_listing_only_inside_the_window()
    {
        var listing = new Listing { Status = ListingStatus.Published, ExpiresAt = Now.AddDays(30) };
        Should.Throw<DomainException>(() => listing.Renew(Now, 60, renewWindowDays: 7)).MessageKey.ShouldBe("Listing.RenewNotAllowed");

        listing.ExpiresAt = Now.AddDays(5);
        listing.Renew(Now, 60, 7);
        listing.ExpiresAt.ShouldBe(Now.AddDays(60));
    }

    [Fact]
    public void Renew_expired_listing_puts_it_back_online()
    {
        var listing = new Listing { Status = ListingStatus.Expired, ExpiresAt = Now.AddDays(-3) };
        listing.Renew(Now, 60, 7);
        listing.Status.ShouldBe(ListingStatus.Published);
    }
}

public class PhoneNumberTests
{
    [Theory]
    [InlineData("0933123456", "+963933123456")]
    [InlineData("0933 123 456", "+963933123456")]
    [InlineData("933123456", "+963933123456")]
    [InlineData("00963933123456", "+963933123456")]
    [InlineData("963933123456", "+963933123456")]
    [InlineData("+963 933-123-456", "+963933123456")]
    [InlineData("٠٩٣٣١٢٣٤٥٦", "+963933123456")]          // Arabic-Indic digits
    [InlineData("+4915112345678", "+4915112345678")]      // Syrian abroad (Germany)
    public void Normalizes_to_E164(string input, string expected) =>
        PhoneNumber.Normalize(input).ShouldBe(expected);

    [Theory]
    [InlineData("")]
    [InlineData("123")]
    [InlineData("0112233445")]      // Syrian landline, not a mobile
    [InlineData("+9631123456")]
    [InlineData("09331234ab")]
    public void Rejects_invalid_numbers(string input) => PhoneNumber.TryParse(input, out _).ShouldBeFalse();
}

public class SlugAndGeoTests
{
    [Theory]
    [InlineData("Apartment for sale in Mezzeh", "apartment-for-sale-in-mezzeh")]
    [InlineData("شقة للبيع", "shqa-llbya")]
    [InlineData("  !!! ", "listing")]
    [InlineData("فيلا ٣ غرف", "fyla-3-ghrf")]
    public void Slug_transliterates_and_cleans(string input, string expected) => Slug.Generate(input).ShouldBe(expected);

    [Fact]
    public void Fuzz_is_deterministic_and_300_to_500_meters_away()
    {
        var point = new GeoCoordinate(33.5138, 36.2765);
        var seed = Guid.NewGuid();

        var a = point.Fuzz(seed);
        var b = point.Fuzz(seed);
        a.ShouldBe(b);

        var distance = a.ToPoint().ProjectTo(point).Meters;
        distance.ShouldBeInRange(290, 510);
    }

    [Fact]
    public void Damascus_is_inside_Syria_and_Beirut_is_not()
    {
        new GeoCoordinate(33.5138, 36.2765).IsInsideSyria.ShouldBeTrue();
        new GeoCoordinate(33.8938, 35.5018).IsInsideSyria.ShouldBeFalse();
    }
}

internal static class GeoTestExtensions
{
    /// <summary>Haversine distance between two WGS84 points.</summary>
    public static (double Meters, int _) ProjectTo(this NetTopologySuite.Geometries.Point a, GeoCoordinate b)
    {
        const double r = 6_371_000;
        double ToRad(double d) => d * Math.PI / 180;
        var dLat = ToRad(b.Latitude - a.Y);
        var dLng = ToRad(b.Longitude - a.X);
        var h = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                Math.Cos(ToRad(a.Y)) * Math.Cos(ToRad(b.Latitude)) * Math.Sin(dLng / 2) * Math.Sin(dLng / 2);
        return (2 * r * Math.Asin(Math.Sqrt(h)), 0);
    }
}
