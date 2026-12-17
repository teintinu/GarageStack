using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using GarageStack.Core.Configuration;
using GarageStack.Core.Helpers;
using GarageStack.Core.Models;
using Microsoft.Extensions.Logging;

namespace GarageStack.Data.Services;

/// <summary>
/// Reverse geocoding against Nominatim (OpenStreetMap's own geocoder, or a self-hosted instance
/// via <see cref="GeocodingOptions.BaseUrl"/>). The public instance allows at most one request
/// per second and expects answers to be cached, which is why every caller goes through
/// <see cref="GarageStack.Core.Interfaces.IGeocodeRepository"/> first and only reaches this
/// client for a coordinate nothing has asked about yet.
/// </summary>
public sealed class NominatimApiClient(
    IHttpClientFactory httpClientFactory,
    GeocodingOptions options,
    ILogger<NominatimApiClient> logger)
{
    public const string HttpClientName = "nominatim";

    // Singleton-level gate: one request in flight at a time, at most one per MinInterval.
    private readonly UpstreamRateGate _gate = new();

    // The public instance's ceiling is one request per second; the margin keeps a clock that
    // rounds the wrong way from turning into a 429.
    private static readonly TimeSpan MinInterval = TimeSpan.FromMilliseconds(1100);

    // A caller is a browser waiting on a map or a trip list, so it never queues behind more than
    // a couple of other lookups: past that the request returns what it has and the client asks
    // again for the rest.
    private static readonly TimeSpan GateTimeout = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan RetryAfter429 = TimeSpan.FromSeconds(60);

    // One place's address: a few KB.
    private const long MaxResponseBytes = 1024 * 1024;

    /// <summary>Whether this deployment lets coordinates go to a geocoder at all (<see cref="GeocodingOptions.Enabled"/>).</summary>
    public bool IsEnabled => options.Enabled;

    /// <summary>
    /// Searches by place, city, state or POI name. Returns an empty list when disabled,
    /// rate-limited or when upstream fails; the caller can try again later.
    /// </summary>
    public async Task<IReadOnlyList<NominatimSearchResult>> SearchAsync(
        string query, string language, int limit, CancellationToken ct = default)
    {
        if (!IsEnabled || string.IsNullOrWhiteSpace(query)) return [];

        using var entry = await _gate.TryEnterAsync(GateTimeout, failWhenBackingOff: true, ct);
        if (!entry.Entered)
        {
            logger.LogDebug("Nominatim refused search ({Refusal})", entry.Refusal);
            return [];
        }

        try
        {
            var url = $"{BaseUrl}/search?format=jsonv2&addressdetails=1&limit={limit}" +
                      $"&accept-language={language}&q={Uri.EscapeDataString(query)}";
            var client = httpClientFactory.CreateClient(HttpClientName);
            using var answer = await _gate.SendAsync(
                token => client.GetAsync(url, token), MinInterval, honourBackoff: true, RetryAfter429, ct);
            var response = answer.Response;
            if (answer.Backoff is not null)
            {
                logger.LogDebug("Nominatim search {Status}, backing off", (int)response.StatusCode);
                return [];
            }

            response.EnsureSuccessStatusCode();
            var results = await UpstreamJson.ReadAsync<List<NominatimSearchResponse>>(response, MaxResponseBytes, ct);
            if (results is null) return [];
            var parsed = new List<NominatimSearchResult>();
            foreach (var result in results)
            {
                if (!double.TryParse(result.Lat, NumberStyles.Float, CultureInfo.InvariantCulture, out var lat) ||
                    !double.TryParse(result.Lon, NumberStyles.Float, CultureInfo.InvariantCulture, out var lon) ||
                    string.IsNullOrWhiteSpace(result.DisplayName)) continue;
                parsed.Add(new NominatimSearchResult(lat, lon, result.DisplayName!, result.Name, result.Type));
                if (parsed.Count >= limit) break;
            }
            return parsed;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Nominatim search failed");
            return [];
        }
    }

    private string BaseUrl => options.BaseUrl.TrimEnd('/');

    /// <summary>
    /// Looks up one coordinate. Returns <see cref="PlaceAddress.Empty"/> when upstream answered
    /// but knows no place there (a cacheable answer), and null when we could not ask at all -
    /// the gate was held, a backoff window was open, or the request failed - so the caller
    /// leaves the coordinate unresolved rather than caching a blank.
    /// </summary>
    public async Task<PlaceAddress?> ReverseAsync(
        double lat, double lng, string precision, string language, CancellationToken ct = default)
    {
        if (!IsEnabled) return null;

        using var entry = await _gate.TryEnterAsync(GateTimeout, failWhenBackingOff: true, ct);
        if (!entry.Entered)
        {
            logger.LogDebug("Nominatim refused ({Refusal}), leaving {Precision} lookup unresolved", entry.Refusal, precision);
            return null;
        }

        try
        {
            var url = BuildReverseUrl(lat, lng, precision, language);
            var client = httpClientFactory.CreateClient(HttpClientName);
            using var answer = await _gate.SendAsync(
                token => client.GetAsync(url, token), MinInterval, honourBackoff: true, RetryAfter429, ct);
            var response = answer.Response;

            if (answer.Backoff is { } backoff)
            {
                logger.LogDebug("Nominatim {Status}, backing off {Seconds}s",
                    (int)response.StatusCode, (int)backoff.TotalSeconds);
                return null;
            }

            response.EnsureSuccessStatusCode();

            var result = await UpstreamJson.ReadAsync<NominatimReverseResponse>(response, MaxResponseBytes, ct);
            return result is null ? PlaceAddress.Empty : MapResponse(result);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Coordinates stay out of the log: a failing geocoder is worth knowing about, the
            // car's position is not worth writing to disk on every retry.
            logger.LogWarning(ex, "Nominatim reverse lookup failed for a {Precision} coordinate", precision);
            return null;
        }
    }

    // Every value here is either a number formatted invariantly or, for the language, one of the
    // two codes GeocodeDefaults allows, so nothing needs escaping into the query string.
    private string BuildReverseUrl(double lat, double lng, string precision, string language)
    {
        var invariant = CultureInfo.InvariantCulture;
        var zoom = GeocodePrecisionPolicy.ZoomFor(precision).ToString(invariant);
        return $"{BaseUrl}/reverse?format=jsonv2&lat={lat.ToString("G9", invariant)}" +
               $"&lon={lng.ToString("G9", invariant)}" +
               $"&zoom={zoom}&addressdetails=1&accept-language={language}";
    }

    // OSM tags the settlement under whichever of these fits its size, so the first one present
    // is the name a driver would recognise; the administrative fallbacks keep rural coordinates
    // from coming back nameless.
    private static readonly string[] CityKeys =
    [
        "city", "town", "village", "hamlet", "municipality", "suburb", "city_district", "county",
    ];

    private static PlaceAddress MapResponse(NominatimReverseResponse response)
    {
        // Nominatim answers an unmappable coordinate with {"error": ...} and no address, which is
        // a real answer worth caching, not a failure.
        if (response.Error is not null) return PlaceAddress.Empty;

        var address = response.Address;
        return new PlaceAddress(
            Clean(response.DisplayName, GeocodeCacheLimits.DisplayNameMaxLength),
            Clean(Tag(address, "road"), GeocodeCacheLimits.NameMaxLength),
            Clean(Tag(address, "house_number"), GeocodeCacheLimits.NameMaxLength),
            Clean(CityKeys.Select(k => Tag(address, k)).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)),
                GeocodeCacheLimits.NameMaxLength),
            Clean(Tag(address, "postcode"), GeocodeCacheLimits.PostcodeMaxLength),
            Clean(Tag(address, "country_code"), GeocodeCacheLimits.CountryCodeMaxLength));
    }

    private static string? Tag(Dictionary<string, string>? address, string key) =>
        address?.GetValueOrDefault(key);

    private static string? Clean(string? value, int maxLength)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed)) return null;
        return trimmed.Truncate(maxLength);
    }

    private sealed class NominatimReverseResponse
    {
        [JsonPropertyName("display_name")] public string? DisplayName { get; init; }
        [JsonPropertyName("address")] public Dictionary<string, string>? Address { get; init; }

        // Typed as an element because the field is a plain string on some instances and an
        // object on others; we only ever check whether it is there at all.
        [JsonPropertyName("error")] public JsonElement? Error { get; init; }
    }
}

/// <summary>One place found by a name search, with coordinates for a map or a nearby-stations query.</summary>
public sealed record NominatimSearchResult(
    double Latitude,
    double Longitude,
    string DisplayName,
    string? Name,
    string? Type);

internal sealed class NominatimSearchResponse
{
    [JsonPropertyName("lat")] public string? Lat { get; init; }
    [JsonPropertyName("lon")] public string? Lon { get; init; }
    [JsonPropertyName("display_name")] public string? DisplayName { get; init; }
    [JsonPropertyName("name")] public string? Name { get; init; }
    [JsonPropertyName("type")] public string? Type { get; init; }
}
