namespace GarageStack.Core.Models;

/// <summary>
/// The charging limit the user set for a car, shared by every browser and the server. The
/// frontend only switches it on or off; the SafetyMonitor enforces it even when no page is open,
/// stopping a charge that reaches the target while AutoStop is on.
/// </summary>
public class ChargeLimitRule
{
    public int VehicleId { get; set; }

    public double TargetSocPercent { get; set; } = ChargeLimitLimits.DefaultTargetSocPercent;

    /// <summary>Stop the charge when it reaches the target. At 100% the car and charger do so themselves.</summary>
    public bool AutoStop { get; set; }

    /// <summary>
    /// Bumped on every save. The Api saves what the user toggles and the monitor reads it, so a
    /// row is never silently replaced by an older state.
    /// </summary>
    public int Version { get; set; }
}

public static class ChargeLimitLimits
{
    public const double MinTargetSocPercent = 50;
    public const double MaxTargetSocPercent = 100;

    /// <summary>The effective limit before the user ever sets one: let the charge run.</summary>
    public const double DefaultTargetSocPercent = 100;
    public const bool DefaultAutoStop = false;
}
