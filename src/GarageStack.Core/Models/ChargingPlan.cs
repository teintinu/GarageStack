namespace GarageStack.Core.Models;

/// <summary>
/// A charging plan made from the iPhone app: the target state of charge and the price inputs the
/// app uses to show the cost. The Worker/API also stops the charge at the target when AutoStop is
/// on. Once charging ends the row becomes a small history entry with the energy and cost totals.
/// </summary>
public class ChargingPlan
{
    public long Id { get; set; }
    public int VehicleId { get; set; }
    public Vehicle Vehicle { get; set; } = null!;

    public DateTime StartedAt { get; set; }
    public DateTime? ChargingStartedAt { get; set; }
    public DateTime? EndedAt { get; set; }

    public double StartSocPercent { get; set; }
    public double TargetSocPercent { get; set; } = 80;
    public bool AutoStop { get; set; } = true;
    /// <summary>"fast" (above 11 kW) or "slow".</summary>
    public string ChargerType { get; set; } = "fast";
    public double StartPowerKw { get; set; }

    public double ActivationFee { get; set; }
    public double PricePerKwh { get; set; }
    public double IdlePricePerMinute { get; set; }
    public int IdleGraceMinutes { get; set; } = 15;

    public double? FinalSocPercent { get; set; }
    public double? EnergyKwh { get; set; }
    /// <summary>The energy the charging app or station reported, when it differs from the car's reading.</summary>
    public double? AppEnergyKwh { get; set; }
    public double? TotalCost { get; set; }
    public bool TargetReached { get; set; }
    /// <summary>
    /// When the monitor last asked the car to stop at the target. It keeps asking until charging
    /// reports stopped, so one refused or missed command does not leave the charge running.
    /// </summary>
    public DateTime? StopRequestedAt { get; set; }
    public string? StopReason { get; set; }
    /// <summary>Entered by hand as a past charge, not created from a live session.</summary>
    public bool IsManual { get; set; }
    /// <summary>A live charge the server captured and the user still has to complete and register.</summary>
    public bool IsPending { get; set; }
    /// <summary>A private place: its name and position must not be matched or enriched through map services.</summary>
    public bool IsPrivate { get; set; }
    /// <summary>The car's own GPS position when the charge was captured, kept even if a station location is chosen.</summary>
    public double? GpsLatitude { get; set; }
    public double? GpsLongitude { get; set; }
    /// <summary>The charging station or place where the charge happened.</summary>
    public string? LocationName { get; set; }
    /// <summary>The nearest city for the coordinates, resolved when the charge is saved.</summary>
    public string? City { get; set; }
    /// <summary>The charging app the user started this charge with, entered by hand.</summary>
    public string? AppName { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }

    public DateTime UpdatedAt { get; set; }
}

public static class ChargingPlanLimits
{
    public const double UsableBatteryKwh = 53.9;
    public const double SlowChargingMaxKw = 11;
    public const int MaxHistory = 50;
    public const int StopReasonMaxLength = 24;
    public const int AppNameMaxLength = 100;
    public const int CityMaxLength = 120;
}
