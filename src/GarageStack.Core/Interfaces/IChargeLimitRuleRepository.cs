using GarageStack.Core.Models;

namespace GarageStack.Core.Interfaces;

/// <summary>The per-car charging limit, saved by the API and read by the safety monitor.</summary>
public interface IChargeLimitRuleRepository
{
    /// <summary>The car's rule, or null when it was never set.</summary>
    Task<ChargeLimitRule?> GetAsync(int vehicleId, CancellationToken ct = default);

    /// <summary>Creates the rule when missing, applies <paramref name="change"/> and saves it.</summary>
    Task<ChargeLimitRule> SaveAsync(int vehicleId, Action<ChargeLimitRule> change, CancellationToken ct = default);
}
