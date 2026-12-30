using GarageStack.Core.Models;

namespace GarageStack.Core.Helpers;

/// <summary>
/// When a charge is about to reach the target the user selected. The same rule runs in the
/// background, so the warning does not depend on a page being open or on AutoStop being on.
/// </summary>
public static class ChargingFinishEstimate
{
    /// <summary>Warn when the estimate says this many minutes or fewer remain.</summary>
    public const double NearCompletionMinutes = 10;

    /// <summary>Warn within this many percentage points even when no power reading allows an estimate.</summary>
    public const double NearCompletionPercent = 1;

    /// <summary>The power the car reports is charging at, in kW, or null when it reports none.</summary>
    public static double? ChargingPowerKw(TelemetrySnapshot s)
    {
        var onboard = Math.Max(s.ObcPowerThreePhase ?? 0, s.ObcPowerSinglePhase ?? 0);
        if (onboard > 0.05) return onboard;
        var hv = Math.Abs(s.HvPower ?? 0);
        return hv > 0.05 ? hv : null;
    }

    /// <summary>
    /// Minutes left to reach <paramref name="targetSocPercent"/> at the current charging power,
    /// or null when the car reports no power to base an estimate on.
    /// </summary>
    public static double? MinutesRemaining(
        TelemetrySnapshot s, double targetSocPercent, double capacityKwh = ChargingPlanLimits.UsableBatteryKwh)
    {
        if (s.EvSocPercent is not { } soc || ChargingPowerKw(s) is not { } power) return null;
        var current = Math.Clamp(soc, 0, 100);
        var target = Math.Clamp(targetSocPercent, 0, 100);
        if (current >= target) return 0;
        var energyKwh = (target - current) / 100 * Math.Max(capacityKwh, 0.1);
        return energyKwh / power * 60;
    }

    /// <summary>Whether a charging car is close enough to the target to warn about the end.</summary>
    public static bool IsNearCompletion(TelemetrySnapshot s, double targetSocPercent)
    {
        if (s.IsCharging != true || s.EvSocPercent is not { } soc) return false;
        if (soc >= targetSocPercent - NearCompletionPercent) return true;
        return MinutesRemaining(s, targetSocPercent) is { } minutes && minutes <= NearCompletionMinutes;
    }

    /// <summary>A ten-block charge bar, filled to the nearest tenth, for a push notification body.</summary>
    public static string ProgressBar(double socPercent)
    {
        var filled = (int)Math.Round(Math.Clamp(socPercent, 0, 100) / 10, MidpointRounding.AwayFromZero);
        return new string('▰', filled) + new string('▱', 10 - filled);
    }
}
