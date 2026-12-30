using GarageStack.Core.Interfaces;
using GarageStack.Core.Models;

namespace GarageStack.Worker.Services;

/// <summary>
/// Follows up a lock asked for from the app: every pass looks at cars with a waiting lock
/// request, sends the lock again until the car reports itself locked, and quietly gives up only
/// when the user unlocks from the app or starts a new request. This is separate from walk-away
/// locking, because the user asked for this one directly and it must work with that rule off.
/// </summary>
public sealed class LockRequestService(
    ILogger<LockRequestService> logger,
    IServiceScopeFactory scopeFactory,
    AutoLockRunner runner,
    TimeProvider time) : PeriodicBackgroundService(logger)
{
    protected override string Name => "Requested door locking";

    // Fast enough to notice the car locking itself, without hammering the gateway.
    protected override TimeSpan Interval => TimeSpan.FromSeconds(20);

    // Lets the MQTT connection come up first, so the lock's answer is not missed.
    protected override TimeSpan InitialDelay => TimeSpan.FromSeconds(30);

    /// <summary>The wait between two sends for the same request.</summary>
    internal TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(60);

    protected override Task RunOnceAsync(CancellationToken ct) => RunPassAsync(ct);

    internal async Task RunPassAsync(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var rules = scope.ServiceProvider.GetRequiredService<IAutoLockRuleRepository>();
        var telemetry = scope.ServiceProvider.GetRequiredService<ITelemetryRepository>();

        foreach (var vehicle in await rules.GetPendingLocksAsync(ct))
        {
            var rule = vehicle.AutoLock;
            if (rule?.LockRequestedAt is null) continue;

            var snapshot = await telemetry.GetMergedLatestAsync(vehicle.Id, ct);
            if (snapshot?.IsLocked == true)
            {
                await ClearAsync(rules, vehicle.Id, ct);
                continue;
            }

            var now = time.GetUtcNow().UtcDateTime;
            if (rule.LockLastAttemptAt is { } last && now - last < RetryDelay) continue;

            await rules.SaveAsync(vehicle.Id, r =>
            {
                r.LockLastAttemptAt = now;
                r.LockAttempts++;
            }, ct);

            var outcome = await runner.RunRequestAsync(vehicle, locked: true, ct);
            logger.LogInformation("Requested lock of vehicleId={VehicleId}: {Outcome} (attempt {Attempt})",
                vehicle.Id, outcome, rule.LockAttempts + 1);
            if (outcome == AutoLockOutcome.Locked) await ClearAsync(rules, vehicle.Id, ct);
        }
    }

    private static Task ClearAsync(IAutoLockRuleRepository rules, int vehicleId, CancellationToken ct) =>
        rules.SaveAsync(vehicleId, r =>
        {
            r.LockRequestedAt = null;
            r.LockLastAttemptAt = null;
            r.LockAttempts = 0;
        }, ct);
}
