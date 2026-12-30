using GarageStack.Core.Models;

namespace GarageStack.Core.Helpers;

/// <summary>
/// The commands behind "refresh the car at maximum": the lowest target temperature the car takes,
/// then normal climate on. The car's own timer switches it off again after its 10 minutes, which
/// is why no longer run is started.
/// </summary>
public static class ClimateRefreshPlan
{
    public const int TemperatureC = ClimateScheduleLimits.TemperatureMinC;
    public const int Minutes = ClimateRunLimits.MinMinutes;

    public static readonly IReadOnlyList<ScheduledCommand> Commands =
    [
        new("climate-temperature", TemperatureC.ToString(System.Globalization.CultureInfo.InvariantCulture)),
        new(ClimateSchedulePlan.ClimateCommand, "on"),
    ];
}
