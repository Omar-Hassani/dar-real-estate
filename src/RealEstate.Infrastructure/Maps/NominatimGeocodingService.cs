using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using RealEstate.Application.Common.Interfaces;

namespace RealEstate.Infrastructure.Maps;

/// <summary>
/// Reverse geocoding via OpenStreetMap Nominatim (free; usage policy: max 1 req/s, identifying User-Agent).
/// For production volume, point MapsOptions.NominatimBaseUrl to a self-hosted instance.
/// </summary>
public sealed class NominatimGeocodingService(HttpClient http, ILogger<NominatimGeocodingService> logger) : IGeocodingService
{
    public async Task<GeocodingResult?> ReverseAsync(double latitude, double longitude, string language, CancellationToken ct)
    {
        try
        {
            var url = string.Create(CultureInfo.InvariantCulture,
                $"reverse?format=jsonv2&lat={latitude}&lon={longitude}&zoom=17&addressdetails=1&accept-language={language}");
            var result = await http.GetFromJsonAsync<NominatimResponse>(url, ct);
            if (result is null) return null;

            return new GeocodingResult(
                result.DisplayName,
                result.Address?.Road,
                result.Address?.Suburb ?? result.Address?.Neighbourhood,
                result.Address?.City ?? result.Address?.Town ?? result.Address?.Village);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            logger.LogWarning(ex, "Reverse geocoding failed");
            return null;
        }
    }

    private sealed record NominatimResponse(
        [property: JsonPropertyName("display_name")] string? DisplayName,
        [property: JsonPropertyName("address")] NominatimAddress? Address);

    private sealed record NominatimAddress(
        [property: JsonPropertyName("road")] string? Road,
        [property: JsonPropertyName("suburb")] string? Suburb,
        [property: JsonPropertyName("neighbourhood")] string? Neighbourhood,
        [property: JsonPropertyName("city")] string? City,
        [property: JsonPropertyName("town")] string? Town,
        [property: JsonPropertyName("village")] string? Village);
}
