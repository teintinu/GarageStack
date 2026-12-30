using GarageStack.Core.Models;

namespace GarageStack.Core.Helpers;

/// <summary>
/// When the saved charging limit asks the server to stop a charge. Kept separate from the monitor
/// so the same rule can be checked without a car or a database.
/// </summary>
public static class ChargeLimitPolicy
{
    /// <summary>Whether <paramref name="soc"/> reached the limit and AutoStop asks for a stop.</summary>
    public static bool ShouldStop(double? soc, double targetSocPercent, bool autoStop) =>
        autoStop && targetSocPercent < ChargeLimitLimits.MaxTargetSocPercent
        && soc is { } value && value >= targetSocPercent;

    /// <summary>Whether a stop request is due, or due again after a refused or missed one.</summary>
    public static bool StopDue(DateTime? lastRequestedAt, DateTime now, TimeSpan retryInterval) =>
        lastRequestedAt is null || now - lastRequestedAt >= retryInterval;
}
