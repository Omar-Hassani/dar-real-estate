using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OutputCaching;
using RealEstate.API.Contracts;
using RealEstate.Application.Features.ExchangeRates;
using RealEstate.Application.Features.Locations;
using RealEstate.Application.Features.Lookups;

namespace RealEstate.API.Controllers.V1;

/// <summary>Syrian administrative hierarchy: governorate → city → neighborhood (cached 24h, localized).</summary>
[Route("api/v{version:apiVersion}/locations"), AllowAnonymous]
public sealed class LocationsController(ILocationService locations) : ApiControllerBase
{
    /// <summary>The 14 governorates.</summary>
    [HttpGet("governorates")]
    [ResponseCache(Duration = 3600, VaryByHeader = "Accept-Language")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<GovernorateDto>>>> GetGovernorates(CancellationToken ct) =>
        Success(await locations.GetGovernoratesAsync(ct));

    /// <summary>Cities / districts of a governorate.</summary>
    [HttpGet("governorates/{id:int}/cities")]
    [ResponseCache(Duration = 3600, VaryByHeader = "Accept-Language")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<CityDto>>>> GetCities(int id, CancellationToken ct) =>
        Success(await locations.GetCitiesAsync(id, ct));

    /// <summary>Neighborhoods of a city.</summary>
    [HttpGet("cities/{id:int}/neighborhoods")]
    [ResponseCache(Duration = 3600, VaryByHeader = "Accept-Language")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<NeighborhoodDto>>>> GetNeighborhoods(int id, CancellationToken ct) =>
        Success(await locations.GetNeighborhoodsAsync(id, ct));

    /// <summary>Autocomplete over governorates, cities and neighborhoods (Arabic or English).</summary>
    [HttpGet("search")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<LocationSuggestionDto>>>> Search([FromQuery] string q, CancellationToken ct) =>
        Success(await locations.SearchAsync(q ?? string.Empty, ct));

    /// <summary>"Pick on map": nearest governorate/city/neighborhood + address line for a point.</summary>
    [HttpGet("resolve")]
    public async Task<ActionResult<ApiResponse<ResolvedLocationDto>>> Resolve([FromQuery] double lat, [FromQuery] double lng, CancellationToken ct)
    {
        if (lat is < -90 or > 90 || lng is < -180 or > 180)
            throw new Application.Common.Exceptions.ValidationException("lat", L["Validation.LatLngTogether"]);
        return Success(await locations.ResolveAsync(lat, lng, ct));
    }
}

/// <summary>Bilingual reference lists (cached).</summary>
[Route("api/v{version:apiVersion}/lookups"), AllowAnonymous]
public sealed class LookupsController(ILookupService lookups) : ApiControllerBase
{
    /// <summary>All lists in one call (property types, amenities by category, ownership types, currencies, report reasons).</summary>
    [HttpGet]
    [ResponseCache(Duration = 3600, VaryByHeader = "Accept-Language")]
    public async Task<ActionResult<ApiResponse<LookupsBundleDto>>> GetAll(CancellationToken ct) => Success(await lookups.GetAllAsync(ct));

    /// <summary>Property types (with form hints: supportsRooms / supportsFloors).</summary>
    [HttpGet("property-types")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<PropertyTypeDto>>>> GetPropertyTypes(CancellationToken ct) =>
        Success((await lookups.GetAllAsync(ct)).PropertyTypes);

    /// <summary>Amenities grouped by category.</summary>
    [HttpGet("amenities")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<AmenityGroupDto>>>> GetAmenities(CancellationToken ct) =>
        Success((await lookups.GetAllAsync(ct)).Amenities);

    /// <summary>Ownership types (طابو أخضر، حكم محكمة ...).</summary>
    [HttpGet("ownership-types")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<SimpleLookupDto>>>> GetOwnershipTypes(CancellationToken ct) =>
        Success((await lookups.GetAllAsync(ct)).OwnershipTypes);

    /// <summary>Currencies (USD, SYP = new Syrian pound).</summary>
    [HttpGet("currencies")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<CurrencyDto>>>> GetCurrencies(CancellationToken ct) =>
        Success((await lookups.GetAllAsync(ct)).Currencies);

    /// <summary>Report reasons.</summary>
    [HttpGet("report-reasons")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ReportReasonDto>>>> GetReportReasons(CancellationToken ct) =>
        Success((await lookups.GetAllAsync(ct)).ReportReasons);
}

/// <summary>USD/SYP rates: parallel market (used for conversions) and official Central Bank rate.</summary>
[Route("api/v{version:apiVersion}/exchange-rates"), AllowAnonymous]
public sealed class ExchangeRatesController(IExchangeRateQueryService rates) : ApiControllerBase
{
    /// <summary>Current rates (cached 5 minutes).</summary>
    [HttpGet("current")]
    public async Task<ActionResult<ApiResponse<CurrentRatesDto>>> GetCurrent(CancellationToken ct) => Success(await rates.GetCurrentAsync(ct));

    /// <summary>Daily history for charts (1-365 days).</summary>
    [HttpGet("history")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<RatePointDto>>>> GetHistory([FromQuery] int days = 30, CancellationToken ct = default) =>
        Success(await rates.GetHistoryAsync(days, ct));
}
