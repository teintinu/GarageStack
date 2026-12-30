using System.Collections.Concurrent;
using System.Globalization;
using GarageStack.Core.Helpers;
using GarageStack.Core.Interfaces;
using GarageStack.Core.Models;
using GarageStack.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;

namespace GarageStack.Worker.Services;

/// <summary>
/// Keeps the phone informed while a charge runs: a critical notice when it starts, a silent
/// progress update every few minutes, and a critical notice near the limit selected in the app,
/// whether or not AutoStop will stop it there. All three use one tag per session, so each replaces
/// the previous notification instead of stacking, and each happens once per interval or target.
/// </summary>
public sealed class ChargingCompletionService(
    ILogger<ChargingCompletionService> logger,
    IServiceScopeFactory scopeFactory,
    IPushSender pushSender,
    IStringLocalizer<NotificationStrings> strings,
    TimeProvider time) : PeriodicBackgroundService(logger)
{
    // The target each car was last warned about in its current charging session.
    private readonly ConcurrentDictionary<int, double> _notifiedTarget = new();
    private readonly ConcurrentDictionary<int, DateTime> _lastProgressAt = new();
    private readonly ConcurrentDictionary<int, bool> _wasCharging = new();

    /// <summary>The wait between silent progress updates while a charge runs.</summary>
    internal TimeSpan ProgressInterval { get; init; } = TimeSpan.FromMinutes(5);

    protected override string Name => "Charging completion notices";

    protected override TimeSpan Interval => TimeSpan.FromSeconds(30);

    // Lets the first telemetry come in before it looks at the cars.
    protected override TimeSpan InitialDelay => TimeSpan.FromSeconds(30);

    protected override Task RunOnceAsync(CancellationToken ct) => RunPassAsync(ct);

    internal async Task RunPassAsync(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var vehicles = scope.ServiceProvider.GetRequiredService<IVehicleRepository>();
        var telemetry = scope.ServiceProvider.GetRequiredService<ITelemetryRepository>();
        var limits = scope.ServiceProvider.GetRequiredService<IChargeLimitRuleRepository>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        foreach (var vehicle in await vehicles.GetAllAsync(ct))
        {
            var snapshot = await telemetry.GetMergedLatestAsync(vehicle.Id, ct);
            if (snapshot is not { IsCharging: true })
            {
                _notifiedTarget.TryRemove(vehicle.Id, out _);
                _lastProgressAt.TryRemove(vehicle.Id, out _);
                _wasCharging.TryRemove(vehicle.Id, out _);
                continue;
            }
            if (snapshot.EvSocPercent is null) continue;

            var target = await TargetAsync(db, limits, vehicle.Id, ct);
            var now = time.GetUtcNow().UtcDateTime;
            var tag = $"ev-charge-{vehicle.Id}";
            var body = Body(snapshot, target);

            if (ChargingFinishEstimate.IsNearCompletion(snapshot, target))
            {
                if (_notifiedTarget.TryGetValue(vehicle.Id, out var warnedAbout)
                    && Math.Abs(warnedAbout - target) < 0.001) continue;

                await pushSender.SendToAllAsync(
                    strings["ChargingAlmostCompleteTitle"], body, ct,
                    NotificationCategories.ChargingAlmostComplete, vehicle.Id, tag: tag, renotify: true);
                _notifiedTarget[vehicle.Id] = target;
                _wasCharging[vehicle.Id] = true;
                _lastProgressAt[vehicle.Id] = now;
                logger.LogInformation(
                    "Charging completion warning sent for vehicleId={VehicleId} at {Soc:F1}% toward target {Target:F0}%",
                    vehicle.Id, snapshot.EvSocPercent.Value, target);
                continue;
            }

            if (!_wasCharging.GetValueOrDefault(vehicle.Id))
            {
                await pushSender.SendToAllAsync(
                    strings["ChargingStartedTitle"], body, ct,
                    NotificationCategories.ChargingProgress, vehicle.Id, tag: tag, renotify: true);
                _wasCharging[vehicle.Id] = true;
                _lastProgressAt[vehicle.Id] = now;
                continue;
            }

            if (_lastProgressAt.TryGetValue(vehicle.Id, out var last)
                && now - last < ProgressInterval) continue;

            await pushSender.SendToAllAsync(
                strings["ChargingProgressTitle"], body, ct,
                NotificationCategories.ChargingProgress, vehicle.Id, tag: tag, renotify: false);
            _lastProgressAt[vehicle.Id] = now;
            logger.LogInformation(
                "Charging progress push sent for vehicleId={VehicleId} at {Soc:F1}% toward target {Target:F0}%",
                vehicle.Id, snapshot.EvSocPercent.Value, target);
        }
    }

    private string Body(TelemetrySnapshot snapshot, double target)
    {
        var soc = snapshot.EvSocPercent!.Value;
        var power = ChargingFinishEstimate.ChargingPowerKw(snapshot);
        var minutes = ChargingFinishEstimate.MinutesRemaining(snapshot, target);
        var bar = ChargingFinishEstimate.ProgressBar(soc);
        var socText = soc.ToString("F0", CultureInfo.CurrentUICulture);
        var targetText = target.ToString("F0", CultureInfo.CurrentUICulture);
        return power is { } kw && minutes is { } left
            ? strings["ChargingAlmostCompleteBody", bar, socText,
                kw.ToString("F1", CultureInfo.CurrentUICulture),
                Math.Ceiling(left).ToString("F0", CultureInfo.CurrentUICulture), targetText]
            : strings["ChargingAlmostCompleteBodyNoPower", bar, socText, targetText];
    }

    // The saved charge limit is what the page shows. Until one is saved, the open plan's target
    // describes the charge the user captured, and without that the charge runs to 100%.
    private static async Task<double> TargetAsync(
        AppDbContext db, IChargeLimitRuleRepository limits, int vehicleId, CancellationToken ct)
    {
        if (await limits.GetAsync(vehicleId, ct) is { } rule) return rule.TargetSocPercent;
        var active = await db.ChargingPlans.AsNoTracking()
            .Where(p => p.VehicleId == vehicleId && p.EndedAt == null)
            .OrderByDescending(p => p.Id)
            .Select(p => (double?)p.TargetSocPercent)
            .FirstOrDefaultAsync(ct);
        return active ?? ChargeLimitLimits.DefaultTargetSocPercent;
    }
}
