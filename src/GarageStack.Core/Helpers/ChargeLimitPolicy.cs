using GarageStack.Core.Models;

namespace GarageStack.Core.Helpers;

/// <summary>
/// When the saved charging limit asks the server to stop a charge. Kept separate from the monitor
/// so the same rule can be checked without a car or a database.
/// </summary>
public static class ChargeLimitPolicy
{
    /// <summary>
    /// The monitor stops just before the next whole percent, so an 80% limit ends near 81%.
    /// The car keeps charging for a moment after the command, so sending it at exactly 80
    /// would stop too early.
    /// </summary>
    public const double NearTargetMarginPercent = 0.9;

    /// <summary>The state of charge at which a stop is sent for a selected target.</summary>
    public static double StopThreshold(double targetSocPercent) =>
        targetSocPercent >= ChargeLimitLimits.MaxTargetSocPercent
            ? targetSocPercent
            : Math.Min(ChargeLimitLimits.MaxTargetSocPercent, targetSocPercent + NearTargetMarginPercent);

    /// <summary>Whether <paramref name="soc"/> reached the limit and AutoStop asks for a stop.</summary>
    public static bool ShouldStop(double? soc, double targetSocPercent, bool autoStop) =>
        autoStop && targetSocPercent < ChargeLimitLimits.MaxTargetSocPercent
        && soc is { } value && value >= StopThreshold(targetSocPercent);

    /// <summary>Whether a stop request is due, or due again after a refused or missed one.</summary>
    public static bool StopDue(DateTime? lastRequestedAt, DateTime now, TimeSpan retryInterval) =>
        lastRequestedAt is null || now - lastRequestedAt >= retryInterval;
}
