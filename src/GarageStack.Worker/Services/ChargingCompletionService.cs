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
/// whether or not AutoStop will stop it there. A short dropout in the car's IsCharging reading
/// does not start a new session, and a Worker restart resumes the session recorded in the
/// notification history instead of announcing the same charge again. Each notice is sent once per
/// interval or target, and an unchanged progress text is not repeated.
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
    private readonly ConcurrentDictionary<int, DateTime> _lastChargingAt = new();
    private readonly ConcurrentDictionary<int, string> _lastBody = new();
    private readonly ConcurrentDictionary<int, bool> _sessionEnded = new();

    // A single telemetry message without IsCharging is not the end of a charge. Losing the state
    // for less than this keeps the session alive, so the next charging pass does not announce it.
    private static readonly TimeSpan ChargingGapGrace = TimeSpan.FromMinutes(2);

    // After a restart, a charging notice this recent means the charge is still the same one.
    private static readonly TimeSpan ContinuationWindow = TimeSpan.FromMinutes(30);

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
        var subscriptions = scope.ServiceProvider.GetRequiredService<IPushSubscriptionRepository>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var zone = NotificationZone(await subscriptions.ListAsync(ct));

        foreach (var vehicle in await vehicles.GetAllAsync(ct))
        {
            var snapshot = await telemetry.GetMergedLatestAsync(vehicle.Id, ct);
            var now = time.GetUtcNow().UtcDateTime;
            if (snapshot is not { IsCharging: true })
            {
                if (_lastChargingAt.TryGetValue(vehicle.Id, out var lastCharging)
                    && now - lastCharging < ChargingGapGrace) continue;
                if (_wasCharging.TryRemove(vehicle.Id, out _)) _sessionEnded[vehicle.Id] = true;
                _notifiedTarget.TryRemove(vehicle.Id, out _);
                _lastProgressAt.TryRemove(vehicle.Id, out _);
                _lastChargingAt.TryRemove(vehicle.Id, out _);
                _lastBody.TryRemove(vehicle.Id, out _);
                continue;
            }
            _lastChargingAt[vehicle.Id] = now;
            if (snapshot.EvSocPercent is null) continue;

            var target = await TargetAsync(db, limits, vehicle.Id, ct);
            var tag = $"ev-charge-{vehicle.Id}";
            var body = Body(snapshot, target, zone, now);

            if (!_wasCharging.GetValueOrDefault(vehicle.Id))
            {
                var lastNotice = await LastChargingNoticeAsync(db, vehicle.Id, ct);
                var continuing = !_sessionEnded.GetValueOrDefault(vehicle.Id)
                    && lastNotice is not null
                    && now - lastNotice.CreatedAt <= ContinuationWindow;
                _wasCharging[vehicle.Id] = true;
                _sessionEnded.TryRemove(vehicle.Id, out _);

                if (continuing)
                {
                    // The Worker restarted mid-charge: pick up where the history left the session.
                    _lastProgressAt[vehicle.Id] = lastNotice!.CreatedAt;
                    _lastBody[vehicle.Id] = lastNotice.Body;
                    if (lastNotice.Category == NotificationCategories.ChargingAlmostComplete
                        && lastNotice.Body.Contains(TargetText(target), StringComparison.Ordinal))
                        _notifiedTarget[vehicle.Id] = target;
                    logger.LogInformation(
                        "Charging notices resumed from history for vehicleId={VehicleId}", vehicle.Id);
                }
                else
                {
                    _lastProgressAt[vehicle.Id] = now;
                    _lastBody[vehicle.Id] = body;
                    if (!ChargingFinishEstimate.IsNearCompletion(snapshot, target))
                    {
                        await pushSender.SendToAllAsync(
                            strings["ChargingStartedTitle"], body, ct,
                            NotificationCategories.ChargingProgress, vehicle.Id, tag: tag, renotify: true);
                        logger.LogInformation(
                            "Charging started push sent for vehicleId={VehicleId} at {Soc:F1}% toward target {Target:F0}%",
                            vehicle.Id, snapshot.EvSocPercent.Value, target);
                        continue;
                    }
                }
            }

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
                _lastBody[vehicle.Id] = body;
                logger.LogInformation(
                    "Charging completion warning sent for vehicleId={VehicleId} at {Soc:F1}% toward target {Target:F0}%",
                    vehicle.Id, snapshot.EvSocPercent.Value, target);
                continue;
            }

            if (_lastProgressAt.TryGetValue(vehicle.Id, out var last)
                && now - last < ProgressInterval) continue;

            _lastProgressAt[vehicle.Id] = now;
            if (_lastBody.TryGetValue(vehicle.Id, out var previous) && previous == body)
            {
                logger.LogDebug(
                    "Charging progress unchanged for vehicleId={VehicleId}; push skipped", vehicle.Id);
                continue;
            }

            await pushSender.SendToAllAsync(
                strings["ChargingProgressTitle"], body, ct,
                NotificationCategories.ChargingProgress, vehicle.Id, tag: tag, renotify: false);
            _lastBody[vehicle.Id] = body;
            logger.LogInformation(
                "Charging progress push sent for vehicleId={VehicleId} at {Soc:F1}% toward target {Target:F0}%",
                vehicle.Id, snapshot.EvSocPercent.Value, target);
        }
    }

    private async Task<AppNotification?> LastChargingNoticeAsync(
        AppDbContext db, int vehicleId, CancellationToken ct) =>
        await db.AppNotifications.AsNoTracking()
            .Where(n => n.VehicleId == vehicleId && !n.IsDeleted
                && (n.Category == NotificationCategories.ChargingProgress
                    || n.Category == NotificationCategories.ChargingAlmostComplete))
            .OrderByDescending(n => n.CreatedAt)
            .FirstOrDefaultAsync(ct);

    private static TimeZoneInfo NotificationZone(IReadOnlyList<PushSubscription> subscriptions)
    {
        foreach (var subscription in subscriptions.OrderByDescending(s => s.CreatedAt))
        {
            if (!string.IsNullOrWhiteSpace(subscription.TimeZoneId)
                && TimeZoneInfo.TryFindSystemTimeZoneById(subscription.TimeZoneId, out var zone))
                return zone;
        }
        return TimeZoneInfo.Utc;
    }

    private static string TargetText(double target) =>
        target.ToString("F0", CultureInfo.CurrentUICulture) + "%";

    private string Body(TelemetrySnapshot snapshot, double target, TimeZoneInfo zone, DateTime nowUtc)
    {
        var soc = snapshot.EvSocPercent!.Value;
        var power = ChargingFinishEstimate.ChargingPowerKw(snapshot);
        var minutes = ChargingFinishEstimate.MinutesRemaining(snapshot, target);
        var socText = soc.ToString("F0", CultureInfo.CurrentUICulture);
        var targetText = target.ToString("F0", CultureInfo.CurrentUICulture);
        if (power is not { } kw || minutes is not { } left)
            return strings["ChargingProgressBodyNoPower", socText, targetText];

        var eta = TimeZoneInfo.ConvertTimeFromUtc(nowUtc.AddMinutes(left), zone);
        return strings["ChargingProgressBody", socText, targetText,
            eta.ToString("t", CultureInfo.CurrentUICulture),
            kw.ToString("F1", CultureInfo.CurrentUICulture)];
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
