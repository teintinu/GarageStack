using GarageStack.Core.Helpers;
using GarageStack.Core.Models;
using GarageStack.Data;
using Microsoft.EntityFrameworkCore;

namespace GarageStack.Api.Services;

/// <summary>
/// The last registered charge at the same place, used to fill in a newly detected charge. The
/// station, app and private flag are the user's own choice from earlier, so they do not have to
/// be entered again every time the car charges at the same spot.
/// </summary>
internal static class ChargingPlaceHistory
{
    /// <summary>How close, in kilometres, another charge's GPS point has to be to count as the same place.</summary>
    internal const double SamePlaceMaxKm = 0.25;

    internal sealed record Place(string LocationName, string? AppName, bool IsPrivate, string? City, double? Latitude, double? Longitude);

    internal static async Task ApplyAsync(AppDbContext db, ChargingPlan plan, CancellationToken ct)
    {
        var place = await FindAsync(db, plan.VehicleId, plan.GpsLatitude ?? plan.Latitude,
            plan.GpsLongitude ?? plan.Longitude, plan.Id == 0 ? null : plan.Id, ct);
        if (place is null) return;

        plan.LocationName = place.LocationName;
        plan.AppName = place.IsPrivate ? null : place.AppName;
        plan.IsPrivate = place.IsPrivate;
        plan.City = place.IsPrivate ? null : place.City;
        if (place.Latitude is not null && place.Longitude is not null)
        {
            plan.Latitude = place.Latitude;
            plan.Longitude = place.Longitude;
        }
    }

    internal static async Task<Place?> FindAsync(
        AppDbContext db, int vehicleId, double? latitude, double? longitude, long? excludeId, CancellationToken ct)
    {
        if (latitude is not { } lat || longitude is not { } lng) return null;

        // Only charges already registered count: a pending one has not been named yet. A bounded
        // recent window keeps the lookup small; the user's own latest choice at the place wins.
        var candidates = await db.ChargingPlans.AsNoTracking()
            .Where(p => p.VehicleId == vehicleId && p.EndedAt != null && !p.IsPending
                && p.LocationName != null && p.LocationName != "")
            .OrderByDescending(p => p.EndedAt)
            .Take(200)
            .ToListAsync(ct);

        Place? best = null;
        var bestKm = double.PositiveInfinity;
        foreach (var plan in candidates)
        {
            if (excludeId is { } id && plan.Id == id) continue;
            var otherLat = plan.GpsLatitude ?? plan.Latitude;
            var otherLng = plan.GpsLongitude ?? plan.Longitude;
            if (otherLat is not { } otherLatitude || otherLng is not { } otherLongitude) continue;
            var km = GeoHelper.Haversine(lat, lng, otherLatitude, otherLongitude);
            if (km > SamePlaceMaxKm || km >= bestKm) continue;
            best = new Place(plan.LocationName!.Trim(), plan.AppName?.Trim(), plan.IsPrivate, plan.City,
                plan.Latitude, plan.Longitude);
            bestKm = km;
        }

        return best;
    }
}
