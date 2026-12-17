using FluentValidation;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using RealEstate.Application.Common.Options;

namespace RealEstate.Application.Features.Search;

public class SearchListingsQueryValidator : AbstractValidator<SearchListingsQuery>
{
    public SearchListingsQueryValidator(IStringLocalizer<SharedResource> l, IOptions<SearchOptions> options)
    {
        RuleFor(x => x.Currency).Must(c => c is "USD" or "SYP");
        RuleFor(x => x).Must(x => x.MinPrice is null || x.MaxPrice is null || x.MinPrice <= x.MaxPrice)
            .OverridePropertyName("minPrice").WithMessage(_ => l["Validation.RangeOrder"]);
        RuleFor(x => x).Must(x => x.MinArea is null || x.MaxArea is null || x.MinArea <= x.MaxArea)
            .OverridePropertyName("minArea").WithMessage(_ => l["Validation.RangeOrder"]);
        RuleFor(x => x).Must(x => x.MinFloor is null || x.MaxFloor is null || x.MinFloor <= x.MaxFloor)
            .OverridePropertyName("minFloor").WithMessage(_ => l["Validation.RangeOrder"]);
        RuleFor(x => x.MinPrice).GreaterThanOrEqualTo(0).When(x => x.MinPrice.HasValue);
        RuleFor(x => x.PublishedWithinDays).InclusiveBetween(1, 365).When(x => x.PublishedWithinDays.HasValue);
        RuleFor(x => x.MinElectricityHours).InclusiveBetween((byte)0, (byte)24).When(x => x.MinElectricityHours.HasValue);
        RuleFor(x => x.Q).MaximumLength(100);

        RuleFor(x => x).Must(x => x.Lat.HasValue == x.Lng.HasValue)
            .OverridePropertyName("lat").WithMessage(_ => l["Validation.LatLngTogether"]);
        RuleFor(x => x.Lat).InclusiveBetween(-90, 90).When(x => x.Lat.HasValue);
        RuleFor(x => x.Lng).InclusiveBetween(-180, 180).When(x => x.Lng.HasValue);
        RuleFor(x => x.RadiusKm).GreaterThan(0).LessThanOrEqualTo(options.Value.MaxRadiusKm).When(x => x.RadiusKm.HasValue);
        RuleFor(x => x).Must(x => x.HasOrigin).When(x => x.RadiusKm.HasValue || x.Sort == ListingSort.Nearest)
            .OverridePropertyName("lat").WithMessage(_ => l["Validation.NearestNeedsLocation"]);

        RuleFor(x => x).Must(BeValidBoundingBox)
            .When(x => x.MinLat.HasValue || x.MinLng.HasValue || x.MaxLat.HasValue || x.MaxLng.HasValue)
            .OverridePropertyName("minLat").WithMessage(_ => l["Validation.BoundingBox"]);

        RuleFor(x => x.PropertyTypeIds).Must(a => a is null || a.Length <= 20);
        RuleFor(x => x.NeighborhoodIds).Must(a => a is null || a.Length <= 50);
        RuleFor(x => x.AmenityIds).Must(a => a is null || a.Length <= 20);
    }

    protected static bool BeValidBoundingBox(SearchListingsQuery x) =>
        x.HasBoundingBox &&
        x.MinLat is >= -90 and <= 90 && x.MaxLat is >= -90 and <= 90 &&
        x.MinLng is >= -180 and <= 180 && x.MaxLng is >= -180 and <= 180 &&
        x.MinLat < x.MaxLat && x.MinLng < x.MaxLng &&
        x.MaxLat - x.MinLat <= 10 && x.MaxLng - x.MinLng <= 10; // a whole country at most
}

/// <summary>The map endpoint requires the visible bounding box.</summary>
public sealed class MapSearchQuery : SearchListingsQuery;

public sealed class MapSearchQueryValidator : AbstractValidator<MapSearchQuery>
{
    public MapSearchQueryValidator(IStringLocalizer<SharedResource> l, IOptions<SearchOptions> options)
    {
        Include(new SearchListingsQueryValidator(l, options));
        RuleFor(x => x).Must(x => x.HasBoundingBox).OverridePropertyName("minLat").WithMessage(_ => l["Validation.BoundingBox"]);
    }
}
