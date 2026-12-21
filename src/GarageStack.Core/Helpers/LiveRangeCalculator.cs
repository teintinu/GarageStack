namespace GarageStack.Core.Helpers;

/// <summary>One telemetry row as the live range window needs it.</summary>
public sealed record LiveRangeSample(
    DateTime RecordedAt,
    double? SpeedKmh,
    double? HvPowerKw,
    double? HvSocKwh,
    bool? IsCharging,
    double? EvSocPercent);

/// <summary>
/// The results of the last 15 minutes of driving. Distances are km, consumption is kWh/100 km.
/// </summary>
public sealed record LiveRangeResult(
    bool Available,
    double MovingSeconds,
    double? AverageSpeedKmh,
    double? AverageConsumptionKwhPer100Km,
    double? InstantConsumptionKwhPer100Km,
    double? AggressionKwhPer100Km,
    double? SocPercent,
    double? CurrentSpeedKmh,
    int SampleCount);

/// <summary>
/// Estimates the live range from what the car already reports: speed, battery power, battery
/// energy and state of charge. Only moving intervals count; charging and standing still are left
/// out. Power is used when present, with the battery's kWh reading as the fallback.
/// </summary>
public static class LiveRangeCalculator
{
    public const double WindowMinutes = 15;
    public const double MinimumMovingSeconds = 120;
    public const double MovingSpeedKmh = 3;
    public const double InstantSpeedKmh = 5;
    public const double MaxIntervalSeconds = 180;
    public const double ReservePercent = 5;
    public const double UsableBatteryKwh = 53.9;
    public const double VehicleMassKg = 1584;

    public static LiveRangeResult Calculate(IReadOnlyList<LiveRangeSample> samples, DateTime now)
    {
        var from = now.AddMinutes(-WindowMinutes);
        var window = samples
            .Where(s => s.RecordedAt >= from && s.RecordedAt <= now.AddMinutes(1))
            .OrderBy(s => s.RecordedAt)
            .ToList();

        var movingSeconds = 0.0;
        var distanceKm = 0.0;
        var energyKwh = 0.0;
        var aggressionKwh = 0.0;
        var hasEnergy = false;

        for (var i = 1; i < window.Count; i++)
        {
            var previous = window[i - 1];
            var current = window[i];
            if (previous.IsCharging == true || current.IsCharging == true) continue;
            if (previous.SpeedKmh is not { } speed1 || current.SpeedKmh is not { } speed2) continue;
            if (speed1 < MovingSpeedKmh || speed2 < MovingSpeedKmh) continue;
            if (!double.IsFinite(speed1) || !double.IsFinite(speed2)) continue;
            var seconds = (current.RecordedAt - previous.RecordedAt).TotalSeconds;
            if (seconds <= 0 || seconds > MaxIntervalSeconds) continue;

            var averageSpeed = (speed1 + speed2) / 2;
            var segmentKm = averageSpeed * seconds / 3600;
            if (segmentKm <= 0) continue;
            movingSeconds += seconds;
            distanceKm += segmentKm;

            if (previous.HvPowerKw is { } power1 && current.HvPowerKw is { } power2
                && double.IsFinite(power1) && double.IsFinite(power2))
            {
                energyKwh += (power1 + power2) / 2 * seconds / 3600;
                hasEnergy = true;
            }
            else if (previous.HvSocKwh is { } energy1 && current.HvSocKwh is { } energy2
                && double.IsFinite(energy1) && double.IsFinite(energy2))
            {
                energyKwh += energy1 - energy2;
                hasEnergy = true;
            }

            var metres1 = speed1 / 3.6;
            var metres2 = speed2 / 3.6;
            if (metres2 > metres1)
            {
                aggressionKwh += 0.5 * VehicleMassKg * (metres2 * metres2 - metres1 * metres1) / 3_600_000;
            }
        }

        var available = movingSeconds >= MinimumMovingSeconds && window.Count > 1;
        double? averageSpeedKmh = distanceKm > 0 && movingSeconds > 0
            ? Math.Round(distanceKm / (movingSeconds / 3600), 2)
            : null;
        double? averageConsumption = available && hasEnergy && distanceKm > 0.01 && energyKwh > 0.01
            ? Math.Round(energyKwh / distanceKm * 100, 2)
            : null;
        double? aggression = available && distanceKm > 0.01
            ? Math.Round(aggressionKwh / distanceKm * 100, 2)
            : null;

        var latest = window.LastOrDefault();
        var currentSpeed = window.LastOrDefault(s => s.SpeedKmh is not null)?.SpeedKmh;
        double? instantConsumption = null;
        if (currentSpeed is >= InstantSpeedKmh)
        {
            var recent = window.LastOrDefault(s =>
                s.RecordedAt >= now.AddMinutes(-2)
                && s.SpeedKmh is >= InstantSpeedKmh
                && s.HvPowerKw is not null);
            if (recent is { SpeedKmh: { } instantSpeed, HvPowerKw: { } power }
                && double.IsFinite(instantSpeed) && double.IsFinite(power))
            {
                instantConsumption = Math.Round(power / instantSpeed * 100, 2);
            }
        }

        return new LiveRangeResult(
            available,
            Math.Round(movingSeconds, 1),
            averageSpeedKmh,
            averageConsumption,
            instantConsumption,
            aggression,
            latest?.EvSocPercent,
            currentSpeed,
            window.Count);
    }
}
