using GarageStack.Api.Services;
using GarageStack.Core.Configuration;
using GarageStack.Core.Helpers;
using GarageStack.Data.Services;

namespace GarageStack.Api.Endpoints;

public static class MapEndpoints
{
    // NaN binds from the query string and fails every comparison, so it is refused by name.
    private static IResult? ValidateLatLng(double lat, double lng) =>
        !double.IsFinite(lat) || !double.IsFinite(lng) || lat is < -90 or > 90 || lng is < -180 or > 180
            ? ApiProblems.BadRequest("map.coordinatesOutOfRange", "lat must be between -90 and 90, lng between -180 and 180")
            : null;

    private static IResult? ValidateRadiusKm(double radiusKm, string paramName) =>
        !double.IsFinite(radiusKm) || radiusKm is < 1 or > 200
            ? ApiProblems.BadRequest("map.radiusOutOfRange", $"{paramName} must be between 1 and 200")
            : null;

    private static IResult InvalidPoiType() =>
        ApiProblems.BadRequest("map.unknownPoiType", $"type must be one of '{string.Join("', '", PoiTypePolicy.AllOverpassTypes)}'");

    private static string? FirstTag(Dictionary<string, string> tags, params string[] keys) =>
        keys.Select(key => tags.GetValueOrDefault(key)).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));

    public static IEndpointRouteBuilder MapMapEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/map")
            .WithTags("Map")
            .RequireAuthorization();

        group.MapGet("/charging-stations", async (
            double lat,
            double lng,
            int distanceKm,
            int minPowerKw,
            int maxPowerKw,
            ChargingStationService svc,
            CancellationToken ct) =>
        {
            var error = ValidateLatLng(lat, lng) ?? ValidateRadiusKm(distanceKm, "distanceKm");
            if (error is not null) return error;

            var stations = await svc.GetStationsAsync(lat, lng, distanceKm, minPowerKw, maxPowerKw, ct);
            return Results.Ok(stations);
        })
        .Produces<ChargingStationDto[]>()
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .WithSummary("Get nearby EV charging stations from Open Charge Map");

        group.MapGet("/nearby-places", async (
            double lat,
            double lng,
            double radiusKm,
            OverpassApiClient overpass,
            CancellationToken ct) =>
        {
            var error = ValidateLatLng(lat, lng)
                ?? (!double.IsFinite(radiusKm) || radiusKm is < 1 or > 10
                    ? ApiProblems.BadRequest("map.radiusOutOfRange", "radiusKm must be between 1 and 10")
                    : null);
            if (error is not null) return error;

            var places = await overpass.FetchNearbyPlacesAsync(lat, lng, radiusKm, ct);
            if (places is null) return Results.Ok(Array.Empty<NearbyPlaceDto>());

            var answers = places
                .Select(place =>
                {
                    var tags = SafeJson.TryDeserialize<Dictionary<string, string>>(place.MetaJson)
                        ?? [];
                    var category = FirstTag(tags, "amenity", "shop", "tourism", "leisure", "office", "healthcare", "historic");
                    var street = string.Join(" ", new[]
                    {
                        tags.GetValueOrDefault("addr:street"),
                        tags.GetValueOrDefault("addr:housenumber"),
                    }.Where(part => !string.IsNullOrWhiteSpace(part)));
                    var locality = tags.GetValueOrDefault("addr:suburb")
                        ?? tags.GetValueOrDefault("addr:city");
                    var address = string.Join(", ", new[] { street, locality }
                        .Where(part => !string.IsNullOrWhiteSpace(part)));
                    return new NearbyPlaceDto(
                        place.ExternalId,
                        place.Name!.Trim(),
                        category,
                        string.IsNullOrWhiteSpace(address) ? null : address,
                        place.Latitude,
                        place.Longitude);
                })
                .ToList();
            return Results.Ok(answers);
        })
        .Produces<NearbyPlaceDto[]>()
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .WithSummary("Find named non-charging POIs (shops, hotels, restaurants, parks and other places) around a point, for charging records whose place is not a charging station");

        group.MapGet("/search", async (
            string query,
            string? language,
            int? limit,
            NominatimApiClient nominatim,
            CancellationToken ct) =>
        {
            var trimmed = query.Trim();
            if (trimmed.Length is < 2 or > 100)
                return ApiProblems.BadRequest("map.searchQuery", "query must be between 2 and 100 characters");

            var results = await nominatim.SearchAsync(
                trimmed,
                GeocodeDefaults.NormalizeLanguage(language),
                Math.Clamp(limit ?? 5, 1, 10),
                ct);
            return Results.Ok(results);
        })
        .Produces<NominatimSearchResult[]>()
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .WithSummary("Search places, cities, states and POIs by name via the OSM Nominatim geocoder");

        group.MapGet("/poi/brands", async (
            string type,
            string vehicleType,
            PoiService svc,
            CancellationToken ct) =>
        {
            if (PoiTypePolicy.Normalize(type) is not { } poiType)
                return InvalidPoiType();

            if (!PoiTypePolicy.IsAllowed(poiType, vehicleType))
                return Results.Ok(Array.Empty<string>());

            var brands = await svc.GetBrandsAsync(poiType, ct);
            return Results.Ok(brands);
        })
        .Produces<string[]>()
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .WithSummary("Get distinct brand names from the cached POI dataset");

        group.MapGet("/poi", async (
            string type,
            double lat,
            double lng,
            double radiusKm,
            string vehicleType,
            PoiService svc,
            CancellationToken ct) =>
        {
            var error = ValidateLatLng(lat, lng) ?? ValidateRadiusKm(radiusKm, "radiusKm");
            if (error is not null) return error;

            if (PoiTypePolicy.Normalize(type) is not { } poiType)
                return InvalidPoiType();

            if (!PoiTypePolicy.IsAllowed(poiType, vehicleType))
                return Results.Ok(new PoiResult([], false));

            try
            {
                var result = await svc.GetPoisAsync(poiType, lat, lng, radiusKm, ct);
                return Results.Ok(result);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return Results.Ok(new PoiResult([], false));
            }
        })
        .Produces<PoiResult>()
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .WithSummary("Get nearby POIs (fuel stations, service areas, speed cameras, parking, car washes, air pumps, garages) from OSM Overpass cache");

        // POST rather than GET because a trip list asks about dozens of coordinates at once, and
        // one batched request per list beats one request per trip against the global rate limit.
        group.MapPost("/reverse", async (
            ReverseGeocodeRequest body,
            GeocodeService svc,
            CancellationToken ct) =>
        {
            var points = body.Points;
            if (points is null || points.Count == 0)
                return ApiProblems.BadRequest("map.pointsRequired", "points must contain at least one coordinate");

            if (points.Count > GeocodeDefaults.MaxPointsPerRequest)
                return ApiProblems.BadRequest("map.tooManyPoints", $"points may not exceed {GeocodeDefaults.MaxPointsPerRequest} coordinates");

            foreach (var point in points)
                if (ValidateLatLng(point.Lat, point.Lng) is { } coordError)
                    return coordError;

            if (GeocodePrecisionPolicy.Normalize(body.Precision) is not { } precision)
                return ApiProblems.BadRequest("map.unknownPrecision", $"precision must be '{GeocodePrecisionPolicy.City}' or '{GeocodePrecisionPolicy.Address}'");

            try
            {
                var result = await svc.ResolveAsync(points, precision, GeocodeDefaults.NormalizeLanguage(body.Language), ct);
                return Results.Ok(result);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // The browser navigated away or the panel closed; nothing left to answer to.
                return Results.Ok(new ReverseGeocodeResult(points.Select(_ => (PlaceDto?)null).ToList(), true, true));
            }
        })
        .Produces<ReverseGeocodeResult>()
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .WithSummary("Reverse geocode coordinates to street and city names via the OSM Nominatim cache");

        // POST for the same reason as /reverse, and more so: a trip is hundreds of coordinates,
        // which belong in a body rather than in a URL (and in nothing that gets logged).
        group.MapPost("/match", async (
            MapMatchRequest body,
            MapMatchService svc,
            CancellationToken ct) =>
        {
            var points = body.Points;
            if (points is null || points.Count < MapMatchDefaults.MinPointsPerRequest)
                return ApiProblems.BadRequest("map.tooFewPoints", $"points must contain at least {MapMatchDefaults.MinPointsPerRequest} coordinates");

            if (points.Count > MapMatchDefaults.MaxPointsPerRequest)
                return ApiProblems.BadRequest("map.tooManyPoints", $"points may not exceed {MapMatchDefaults.MaxPointsPerRequest} coordinates");

            foreach (var point in points)
                if (ValidateLatLng(point.Lat, point.Lng) is { } coordError)
                    return coordError;

            try
            {
                var result = await svc.MatchAsync(points, ct);
                return Results.Ok(result);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // The browser navigated away or another trip was selected; nothing left to answer to.
                return Results.Ok(MapMatchResult.Retry);
            }
        })
        .Produces<MapMatchResult>()
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .WithSummary("Snap a trip's GPS fixes onto OSM roads via the map matching cache");

        return app;
    }
}

/// <param name="Points">Coordinates to resolve, at most <see cref="GeocodeDefaults.MaxPointsPerRequest"/> of them.</param>
/// <param name="Precision">"city" for a settlement name (trip list), "address" for street level (parked car).</param>
/// <param name="Language">Language for the place names; anything unsupported falls back to English.</param>
public sealed record ReverseGeocodeRequest(
    IReadOnlyList<GeoPoint>? Points,
    string? Precision,
    string? Language);

/// <param name="Points">
/// The trip's fixes in the order they were recorded, at most
/// <see cref="MapMatchDefaults.MaxPointsPerRequest"/> of them. A client with a denser trip thins
/// it first: the snapped line gains nothing from fixes closer together than the screen can show.
/// </param>
public sealed record MapMatchRequest(IReadOnlyList<GeoPoint>? Points);

public sealed record NearbyPlaceDto(
    string Id,
    string Name,
    string? Category,
    string? Address,
    double Latitude,
    double Longitude);
