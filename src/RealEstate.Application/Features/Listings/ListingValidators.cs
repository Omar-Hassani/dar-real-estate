using FluentValidation;
using Microsoft.Extensions.Localization;
using RealEstate.Application.Common.Validation;
using RealEstate.Domain.Enums;
using RealEstate.Domain.ValueObjects;

namespace RealEstate.Application.Features.Listings;

public sealed class ListingUpsertRequestValidator : AbstractValidator<ListingUpsertRequest>
{
    public ListingUpsertRequestValidator(IStringLocalizer<SharedResource> l, TimeProvider clock)
    {
        RuleFor(x => x).Must(x => !string.IsNullOrWhiteSpace(x.TitleAr) || !string.IsNullOrWhiteSpace(x.TitleEn))
            .WithName("titleAr").OverridePropertyName("titleAr").WithMessage(_ => l["Validation.TitleRequired"]);
        RuleFor(x => x.TitleAr).MinimumLength(5).MaximumLength(200).When(x => !string.IsNullOrEmpty(x.TitleAr));
        RuleFor(x => x.TitleEn).MinimumLength(5).MaximumLength(200).When(x => !string.IsNullOrEmpty(x.TitleEn));
        RuleFor(x => x.DescriptionAr).MaximumLength(4000);
        RuleFor(x => x.DescriptionEn).MaximumLength(4000);

        RuleFor(x => x.PropertyTypeId).GreaterThan(0);
        RuleFor(x => x.OfferType).IsInEnum();
        RuleFor(x => x.RentPeriod).NotNull().IsInEnum().When(x => x.OfferType == OfferType.Rent)
            .WithMessage(_ => l["Validation.RentPeriodRequired"]);
        RuleFor(x => x.RentPeriod).Null().When(x => x.OfferType == OfferType.Sale)
            .WithMessage(_ => l["Validation.RentPeriodNotAllowed"]);
        RuleFor(x => x.AdvancePaymentMonths).InclusiveBetween((byte)1, (byte)24).When(x => x.AdvancePaymentMonths.HasValue);
        RuleFor(x => x.AdvancePaymentMonths).Null().When(x => x.OfferType == OfferType.Sale);

        RuleFor(x => x.Price).GreaterThan(0).LessThan(1_000_000_000_000m);
        RuleFor(x => x.CurrencyId).GreaterThan(0);

        RuleFor(x => x.Area).GreaterThan(0).LessThan(10_000_000);
        RuleFor(x => x.PlotArea).GreaterThan(0).LessThan(100_000_000).When(x => x.PlotArea.HasValue);
        RuleFor(x => x.Bedrooms).LessThanOrEqualTo((byte)50);
        RuleFor(x => x.Bathrooms).LessThanOrEqualTo((byte)30);
        RuleFor(x => x.LivingRooms).LessThanOrEqualTo((byte)20);
        RuleFor(x => x.Floor).InclusiveBetween((short)-5, (short)200).When(x => x.Floor.HasValue);
        RuleFor(x => x.TotalFloors).InclusiveBetween((byte)1, (byte)200).When(x => x.TotalFloors.HasValue);
        RuleFor(x => x).Must(x => x.Floor is null || x.TotalFloors is null || x.Floor <= x.TotalFloors)
            .OverridePropertyName("floor").WithMessage(_ => l["Validation.RangeOrder"]);
        RuleFor(x => x.BuildYear).InclusiveBetween((short)1800, (short)(clock.GetUtcNow().Year + 5)).When(x => x.BuildYear.HasValue);
        RuleFor(x => x.Finishing).IsInEnum().When(x => x.Finishing.HasValue);
        RuleFor(x => x.Furnishing).IsInEnum();
        RuleFor(x => x.ElectricityHours).InclusiveBetween((byte)0, (byte)24).When(x => x.ElectricityHours.HasValue);

        RuleFor(x => x.GovernorateId).GreaterThan(0);
        RuleFor(x => x.CityId).GreaterThan(0);
        RuleFor(x => x.AddressDetails).MaximumLength(500);
        RuleFor(x => x.Location!).Must(p => new GeoCoordinate(p.Lat, p.Lng).IsInsideSyria)
            .When(x => x.Location is not null && x.Location.Lat is >= -90 and <= 90 && x.Location.Lng is >= -180 and <= 180)
            .WithMessage(_ => l["Validation.LocationOutsideSyria"]);
        RuleFor(x => x.VirtualTourUrl).MaximumLength(500).ValidUrl(l);
        RuleFor(x => x.AmenityIds).Must(a => a.Count <= 50 && a.All(id => id > 0));
    }
}

public sealed class ChangeListingStatusRequestValidator : AbstractValidator<ChangeListingStatusRequest>
{
    public ChangeListingStatusRequestValidator(IStringLocalizer<SharedResource> l)
    {
        RuleFor(x => x.Status).Must(s => s is ListingStatus.Sold or ListingStatus.Rented)
            .WithMessage(_ => l["Validation.InvalidStatus"]);
    }
}
