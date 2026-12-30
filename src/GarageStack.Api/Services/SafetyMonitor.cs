using GarageStack.Core.Helpers;
using GarageStack.Core.Interfaces;
using GarageStack.Core.Models;
using GarageStack.Data;
using Microsoft.EntityFrameworkCore;

namespace GarageStack.Api.Services;

/// <summary>
/// Server-side safety rules for the iPhone app. It reads the latest telemetry every two seconds
/// and either raises an alert with a 30 second countdown or sends a command when the countdown
/// runs out. The phone cannot be relied on for this: iOS suspends apps in the background.
/// </summary>
internal sealed class SafetyMonitor(
    IServiceScopeFactory scopeFactory,
    VehicleCommandSender commands,
    TimeProvider time,
    ILogger<SafetyMonitor> logger) : BackgroundService
{
    private static readonly TimeSpan DecisionWindow = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);
    // A stop the car refused or missed is sent again no sooner than this, so a charge that is
    // slow to report itself stopped does not flood the car with stop commands.
    private static readonly TimeSpan StopRetryInterval = TimeSpan.FromSeconds(30);

    private readonly object _gate = new();
    private readonly Dictionary<int, VehicleState> _states = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await EvaluateAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Safety monitor pass failed");
            }

            try
            {
                await Task.Delay(PollInterval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    /// <summary>Open alerts for one car, for the iPhone app to show.</summary>
    public IReadOnlyList<SafetyAlertDto> Alerts(int vehicleId)
    {
        var now = time.GetUtcNow().UtcDateTime;
        lock (_gate)
        {
            return _states.TryGetValue(vehicleId, out var state)
                ? state.Alerts.Select(a => a.ToDto(now)).ToList()
                : [];
        }
    }

    /// <summary>The user answered the alert. A pending command is dropped and the rule waits for the condition to clear.</summary>
    public bool Cancel(int vehicleId, string alertId)
    {
        lock (_gate)
        {
            if (!_states.TryGetValue(vehicleId, out var state)) return false;
            var alert = state.Alerts.FirstOrDefault(a => a.Id == alertId);
            if (alert is null) return false;
            state.Alerts.Remove(alert);
            switch (alert.Kind)
            {
                case SafetyAlertKind.Heating: state.HeatingSuppressed = true; break;
                case SafetyAlertKind.Unlocked: state.LockSuppressed = true; break;
            }
            return true;
        }
    }

    private async Task EvaluateAsync(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var vehicles = scope.ServiceProvider.GetRequiredService<IVehicleRepository>();
        var telemetry = scope.ServiceProvider.GetRequiredService<ITelemetryRepository>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = time.GetUtcNow().UtcDateTime;
        var dueCommands = new List<(Vehicle Vehicle, List<(string Command, string Value)> Commands, string Reason)>();

        foreach (var vehicle in await vehicles.GetAllAsync(ct))
        {
            var snapshot = await telemetry.GetCurrentStateAsync(vehicle.Id, ct);
            if (snapshot is null) continue;

            var driving = snapshot.EngineRunning == true || (snapshot.Speed ?? 0) > 5;
            var parked = !driving && snapshot.IsCharging != true && (snapshot.Speed ?? 0) < 1;
            var heating = snapshot.InteriorTemperature is > 25
                && ((snapshot.HeatedSeatFrontLeft ?? 0) > 0
                    || (snapshot.HeatedSeatFrontRight ?? 0) > 0
                    || snapshot.SteeringWheelHeating == true);
            var unlocked = parked && snapshot.IsLocked == false;

            lock (_gate)
            {
                var state = StateFor(vehicle.Id);
                UpdateHeating(state, heating, now, dueCommands, vehicle);
                UpdateLock(state, unlocked, now);
            }

            await EvaluateChargingPlanAsync(db, vehicle, snapshot, now, dueCommands, ct);
        }

        await db.SaveChangesAsync(ct);

        foreach (var (vehicle, list, reason) in dueCommands)
        {
            if (vehicle.SaicUser is null) continue;
            foreach (var (command, value) in list)
            {
                try
                {
                    var outcome = await commands.SendAsync(vehicle, command, value, ct);
                    if (outcome.Refusal is { } refusal)
                        logger.LogWarning("Safety command {Command}={Value} refused for vehicleId={VehicleId}: {Reason}",
                            command, value, vehicle.Id, refusal.Message);
                    else
                        logger.LogInformation("Safety command {Command}={Value} sent for vehicleId={VehicleId} ({Reason})",
                            command, value, vehicle.Id, reason);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Safety command {Command}={Value} failed for vehicleId={VehicleId}",
                        command, value, vehicle.Id);
                }
            }
        }
    }

    private VehicleState StateFor(int vehicleId)
    {
        if (!_states.TryGetValue(vehicleId, out var state))
        {
            state = new VehicleState();
            _states[vehicleId] = state;
        }
        return state;
    }

    private void UpdateHeating(
        VehicleState state, bool condition, DateTime now,
        List<(Vehicle Vehicle, List<(string Command, string Value)> Commands, string Reason)> dueCommands, Vehicle vehicle)
    {
        if (!condition)
        {
            state.HeatingSuppressed = false;
            state.Alerts.RemoveAll(a => a.Kind == SafetyAlertKind.Heating);
            return;
        }

        var pending = state.Alerts.FirstOrDefault(a => a.Kind == SafetyAlertKind.Heating);
        if (pending is null)
        {
            if (state.HeatingSuppressed) return;
            pending = new SafetyAlert
            {
                Kind = SafetyAlertKind.Heating,
                Title = "Aquecimento ligado no calor",
                Message = "Temperatura interna acima de 25 °C com banco ou volante aquecido. Vou desligar em 30 segundos.",
                CreatedAt = now,
                DeadlineAt = now + DecisionWindow,
                Commands = [("seat-left", "0"), ("seat-right", "0"), ("steering-wheel-heating", "false")],
                AutoAction = true,
            };
            state.Alerts.Add(pending);
        }

        if (pending.DeadlineAt is { } deadline && deadline <= now)
        {
            state.Alerts.Remove(pending);
            state.HeatingSuppressed = true;
            dueCommands.Add((vehicle, pending.Commands, "aquecimento"));
        }
    }

    private void UpdateLock(VehicleState state, bool condition, DateTime now)
    {
        if (!condition)
        {
            state.LockSuppressed = false;
            state.Alerts.RemoveAll(a => a.Kind == SafetyAlertKind.Unlocked);
            return;
        }

        var pending = state.Alerts.FirstOrDefault(a => a.Kind == SafetyAlertKind.Unlocked);
        if (pending is null)
        {
            if (state.LockSuppressed) return;
            // No automatic lock: the car does not report whether its key is inside, and locking
            // with the key inside can leave it stranded. The alert is dismissed by locking it
            // from the app, or by the car no longer being parked unlocked.
            pending = new SafetyAlert
            {
                Kind = SafetyAlertKind.Unlocked,
                Title = "Carro destrancado",
                Message = "O carro está parado e destrancado. Tranque manualmente pelo app quando quiser.",
                CreatedAt = now,
                AutoAction = false,
            };
            state.Alerts.Add(pending);
        }
    }

    private async Task EvaluateChargingPlanAsync(
        AppDbContext db, Vehicle vehicle, TelemetrySnapshot snapshot, DateTime now,
        List<(Vehicle Vehicle, List<(string Command, string Value)> Commands, string Reason)> dueCommands,
        CancellationToken ct)
    {
        var active = await db.ChargingPlans
            .Where(p => p.VehicleId == vehicle.Id && p.EndedAt == null)
            .OrderByDescending(p => p.Id)
            .FirstOrDefaultAsync(ct);
        var limit = await db.ChargeLimitRules.AsNoTracking()
            .FirstOrDefaultAsync(r => r.VehicleId == vehicle.Id, ct);
        if (active is null)
        {
            if (snapshot.IsCharging != true) return;
            var power = snapshot.HvPower ?? 0;
            active = new ChargingPlan
            {
                VehicleId = vehicle.Id,
                StartedAt = now,
                ChargingStartedAt = now,
                StartSocPercent = snapshot.EvSocPercent ?? 0,
                TargetSocPercent = limit?.TargetSocPercent ?? ChargeLimitLimits.DefaultTargetSocPercent,
                AutoStop = limit?.AutoStop ?? ChargeLimitLimits.DefaultAutoStop,
                ChargerType = power > ChargingPlanLimits.SlowChargingMaxKw ? "fast" : "slow",
                StartPowerKw = power,
                ActivationFee = 0,
                PricePerKwh = 0,
                IdlePricePerMinute = 0,
                IdleGraceMinutes = 15,
                Latitude = snapshot.Latitude,
                Longitude = snapshot.Longitude,
                GpsLatitude = snapshot.Latitude,
                GpsLongitude = snapshot.Longitude,
                IsPending = true,
                UpdatedAt = now,
            };
            await ChargingPlaceHistory.ApplyAsync(db, active, ct);
            db.ChargingPlans.Add(active);
            return;
        }

        // The saved limit is authoritative for every browser. A plan saved before the limit
        // existed remains the fallback when no limit has been saved yet.
        if (limit is not null)
        {
            active.TargetSocPercent = limit.TargetSocPercent;
            active.AutoStop = limit.AutoStop;
        }

        if (snapshot.IsCharging == true)
        {
            active.ChargingStartedAt ??= now;
            active.GpsLatitude ??= snapshot.Latitude;
            active.GpsLongitude ??= snapshot.Longitude;
            active.UpdatedAt = now;
            if (snapshot.EvSocPercent is { } soc && soc >= active.TargetSocPercent)
            {
                active.TargetReached = true;
                // At 100% the charger and the car end the charge themselves; only a lower
                // target (80% in the app) asks the backend to send the stop command.
                if (ChargeLimitPolicy.ShouldStop(soc, active.TargetSocPercent, active.AutoStop))
                {
                    // Keep the plan open until the car reports charging stopped, and retry the
                    // stop on later passes if the car refused or did not act on it.
                    if (ChargeLimitPolicy.StopDue(active.StopRequestedAt, now, StopRetryInterval))
                    {
                        active.StopRequestedAt = now;
                        dueCommands.Add((vehicle, [("charging", "false")], "alvo de carga"));
                    }
                }
            }
            return;
        }

        if (active.ChargingStartedAt is not null)
            Finalize(active, snapshot, now, active.StopRequestedAt is not null ? "target" : "stopped");
    }

    private static void Finalize(ChargingPlan plan, TelemetrySnapshot snapshot, DateTime now, string reason)
    {
        plan.EndedAt = now;
        plan.FinalSocPercent = snapshot.EvSocPercent;
        var gained = Math.Max(0, (plan.FinalSocPercent ?? plan.StartSocPercent) - plan.StartSocPercent);
        plan.EnergyKwh = Math.Round(gained / 100 * ChargingPlanLimits.UsableBatteryKwh, 2);
        plan.TotalCost = Math.Round(plan.ActivationFee + plan.EnergyKwh.Value * plan.PricePerKwh, 2);
        plan.StopReason = reason;
        plan.GpsLatitude ??= snapshot.Latitude;
        plan.GpsLongitude ??= snapshot.Longitude;
        plan.UpdatedAt = now;
    }

    private sealed class VehicleState
    {
        public List<SafetyAlert> Alerts { get; } = [];
        public bool HeatingSuppressed { get; set; }
        public bool LockSuppressed { get; set; }
    }

    private sealed class SafetyAlert
    {
        public string Id { get; } = Guid.NewGuid().ToString("N");
        public SafetyAlertKind Kind { get; init; }
        public string Title { get; init; } = "";
        public string Message { get; init; } = "";
        public DateTime CreatedAt { get; init; }
        public DateTime? DeadlineAt { get; init; }
        public List<(string Command, string Value)> Commands { get; init; } = [];
        public bool AutoAction { get; init; }

        public SafetyAlertDto ToDto(DateTime now) => new(
            Id, Kind switch
            {
                SafetyAlertKind.Heating => "heating",
                SafetyAlertKind.Unlocked => "unlocked",
                _ => "unlocked",
            },
            Title, Message, AutoAction, CreatedAt,
            DeadlineAt,
            DeadlineAt is { } deadline ? Math.Max(0, Math.Round((deadline - now).TotalSeconds)) : null);
    }
}

internal enum SafetyAlertKind
{
    Heating,
    Unlocked,
}

internal sealed record SafetyAlertDto(
    string Id,
    string Kind,
    string Title,
    string Message,
    bool AutoAction,
    DateTime CreatedAt,
    DateTime? DeadlineAt,
    double? SecondsLeft);
