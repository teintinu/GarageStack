using GarageStack.Core.Models;

namespace GarageStack.Core.Helpers;

/// <summary>
/// Whether a phone was at the car when an alert went out. The engine-start notice is held back
/// while the phone that would receive it is with the car, and sent when the phone is away.
/// </summary>
public static class PhoneProximity
{
    /// <summary>The car and the phone closer than this are at the same place.</summary>
    public const double EngineStartMaxDistanceMeters = 30;

    /// <summary>A phone fix older than this says nothing about where the phone is now.</summary>
    public static readonly TimeSpan MaxFixAge = TimeSpan.FromMinutes(5);

    /// <summary>A fix less sure of itself than this cannot place the phone at the car.</summary>
    public const double MaxAccuracyMeters = 100;

    public static bool IsAtCar(PhoneFix fix, double carLatitude, double carLongitude, DateTime now)
    {
        if (fix.TrackerId is null) return false;
        if (fix.RecordedAt > now.AddMinutes(1) || now - fix.RecordedAt > MaxFixAge) return false;
        if ((fix.AccuracyM ?? 0) > MaxAccuracyMeters) return false;
        return GeoHelper.Haversine(carLatitude, carLongitude, fix.Latitude, fix.Longitude) * 1000
            <= EngineStartMaxDistanceMeters;
    }
}
