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
/// Warns when a charge is about to reach the limit selected in the app, whether or not AutoStop
/// will stop it there. The check runs often, and each charging session is warned about once per
/// selected target, so a slow charge does not repeat the notice every half minute.
/// </summary>
public sealed class ChargingCompletionService(
    ILogger<ChargingCompletionService> logger,
    IServiceScopeFactory scopeFactory,
    IPushSender pushSender,
    IStringLocalizer<NotificationStrings> strings) : PeriodicBackgroundService(logger)
{
    // The target each car was last warned about in its current charging session.
    private readonly ConcurrentDictionary<int, double> _notifiedTarget = new();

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
                continue;
            }
            if (snapshot.EvSocPercent is null) continue;

            var target = await TargetAsync(db, limits, vehicle.Id, ct);
            if (!ChargingFinishEstimate.IsNearCompletion(snapshot, target)) continue;
            if (_notifiedTarget.TryGetValue(vehicle.Id, out var warnedAbout)
                && Math.Abs(warnedAbout - target) < 0.001) continue;

            var soc = snapshot.EvSocPercent.Value;
            var power = ChargingFinishEstimate.ChargingPowerKw(snapshot);
            var minutes = ChargingFinishEstimate.MinutesRemaining(snapshot, target);
            var bar = ChargingFinishEstimate.ProgressBar(soc);
            var socText = soc.ToString("F0", CultureInfo.CurrentUICulture);
            var targetText = target.ToString("F0", CultureInfo.CurrentUICulture);
            var body = power is { } kw && minutes is { } left
                ? strings["ChargingAlmostCompleteBody", bar, socText,
                    kw.ToString("F1", CultureInfo.CurrentUICulture),
                    Math.Ceiling(left).ToString("F0", CultureInfo.CurrentUICulture), targetText]
                : strings["ChargingAlmostCompleteBodyNoPower", bar, socText, targetText];
            await pushSender.SendToAllAsync(
                strings["ChargingAlmostCompleteTitle"], body, ct,
                NotificationCategories.ChargingAlmostComplete, vehicle.Id);
            _notifiedTarget[vehicle.Id] = target;
            logger.LogInformation(
                "Charging completion warning sent for vehicleId={VehicleId} at {Soc:F1}% toward target {Target:F0}%",
                vehicle.Id, snapshot.EvSocPercent.Value, target);
        }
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
