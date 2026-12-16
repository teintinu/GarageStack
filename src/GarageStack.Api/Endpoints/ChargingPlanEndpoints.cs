using GarageStack.Core.Interfaces;
using GarageStack.Core.Models;
using GarageStack.Data;
using Microsoft.EntityFrameworkCore;

namespace GarageStack.Api.Endpoints;

/// <summary>
/// Charging plans from the iPhone app: target state of charge, automatic stop, and the tariff the
/// app uses to show the cost. A plan becomes history when charging ends; the latest rows are read
/// back by the app. Only one plan per car is active at a time.
/// </summary>
internal static class ChargingPlanEndpoints
{
    public static IEndpointRouteBuilder MapChargingPlanEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/vehicles/{vin}/charging-plans")
            .WithTags("Charging plans")
            .RequireAuthorization()
            .ResolvesVehicle();

        group.MapGet("/", async (HttpContext httpContext, AppDbContext db, bool? active, int? limit, CancellationToken ct) =>
        {
            var vehicle = httpContext.ResolvedVehicle();
            var query = db.ChargingPlans.Where(p => p.VehicleId == vehicle.Id);
            if (active == true) query = query.Where(p => p.EndedAt == null);
            if (active == false) query = query.Where(p => p.EndedAt != null);
            var take = Math.Clamp(limit ?? 20, 1, ChargingPlanLimits.MaxHistory);
            var plans = await query.OrderByDescending(p => p.Id).Take(take).AsNoTracking().ToListAsync(ct);
            return Results.Ok(plans.Select(ToDto));
        })
        .Produces<ChargingPlanDto[]>()
        .WithSummary("List charging plans, newest first (optional active=true/false and limit)");

        group.MapPost("/", async (
            HttpContext httpContext, ChargingPlanRequest req, AppDbContext db, ITelemetryRepository telemetry,
            TimeProvider clock, CancellationToken ct) =>
        {
            if (Validate(req) is { } error) return ApiProblems.BadRequest(error);
            var vehicle = httpContext.ResolvedVehicle();
            var now = clock.GetUtcNow().UtcDateTime;
            var snapshot = await telemetry.GetCurrentStateAsync(vehicle.Id, ct);
            var active = await db.ChargingPlans
                .Where(p => p.VehicleId == vehicle.Id && p.EndedAt == null)
                .OrderByDescending(p => p.Id)
                .FirstOrDefaultAsync(ct);

            if (active is null)
            {
                active = new ChargingPlan
                {
                    VehicleId = vehicle.Id,
                    StartedAt = now,
                    StartSocPercent = req.StartSocPercent ?? snapshot?.EvSocPercent ?? 0,
                    ChargingStartedAt = snapshot?.IsCharging == true ? now : null,
                };
                db.ChargingPlans.Add(active);
            }

            active.TargetSocPercent = req.TargetSocPercent;
            active.AutoStop = req.AutoStop;
            active.ChargerType = req.ChargerType;
            active.ActivationFee = req.ActivationFee;
            active.PricePerKwh = req.PricePerKwh;
            active.IdlePricePerMinute = req.IdlePricePerMinute;
            active.IdleGraceMinutes = req.IdleGraceMinutes;
            active.StartPowerKw = req.StartPowerKw;
            active.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToDto(active));
        })
        .Produces<ChargingPlanDto>()
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .WithSummary("Create or update the active charging plan with target SoC, auto-stop and tariff");

        group.MapPost("/{id:long}/finish", async (
            HttpContext httpContext, long id, AppDbContext db, ITelemetryRepository telemetry,
            TimeProvider clock, CancellationToken ct) =>
        {
            var vehicle = httpContext.ResolvedVehicle();
            var plan = await db.ChargingPlans.FirstOrDefaultAsync(p => p.Id == id && p.VehicleId == vehicle.Id, ct);
            if (plan is null) return Results.NotFound();
            if (plan.EndedAt is null)
            {
                var now = clock.GetUtcNow().UtcDateTime;
                var snapshot = await telemetry.GetCurrentStateAsync(vehicle.Id, ct);
                plan.EndedAt = now;
                plan.FinalSocPercent = snapshot?.EvSocPercent ?? plan.StartSocPercent;
                var gained = Math.Max(0, plan.FinalSocPercent.Value - plan.StartSocPercent);
                plan.EnergyKwh = Math.Round(gained / 100 * ChargingPlanLimits.UsableBatteryKwh, 2);
                plan.TotalCost = Math.Round(plan.ActivationFee + plan.EnergyKwh.Value * plan.PricePerKwh, 2);
                plan.StopReason = "manual";
                plan.UpdatedAt = now;
                await db.SaveChangesAsync(ct);
            }
            return Results.Ok(ToDto(plan));
        })
        .Produces<ChargingPlanDto>()
        .WithSummary("End the active charging plan and keep the energy and cost totals as history");

        return app;
    }

    private static ValidationError? Validate(ChargingPlanRequest req)
    {
        if (req.TargetSocPercent is < 50 or > 100)
            return new("chargingPlan.target", "targetSocPercent must be between 50 and 100");
        if (req.ChargerType is not ("fast" or "slow"))
            return new("chargingPlan.chargerType", "chargerType must be 'fast' or 'slow'");
        if (req.ActivationFee < 0 || req.PricePerKwh < 0 || req.IdlePricePerMinute < 0)
            return new("chargingPlan.price", "Tariffs cannot be negative");
        if (req.IdleGraceMinutes is < 0 or > 240)
            return new("chargingPlan.grace", "idleGraceMinutes must be between 0 and 240");
        if (req.StartPowerKw < 0 || req.StartPowerKw > 500)
            return new("chargingPlan.power", "startPowerKw must be between 0 and 500");
        if (req.StartSocPercent is < 0 or > 100)
            return new("chargingPlan.startSoc", "startSocPercent must be between 0 and 100");
        return null;
    }

    private static ChargingPlanDto ToDto(ChargingPlan p) => new(
        p.Id, p.StartedAt, p.ChargingStartedAt, p.EndedAt, p.StartSocPercent, p.TargetSocPercent,
        p.AutoStop, p.ChargerType, p.StartPowerKw, p.ActivationFee, p.PricePerKwh,
        p.IdlePricePerMinute, p.IdleGraceMinutes, p.FinalSocPercent, p.EnergyKwh,
        p.TotalCost, p.TargetReached, p.StopReason);
}

public sealed record ChargingPlanRequest(
    double TargetSocPercent,
    bool AutoStop,
    string ChargerType,
    double ActivationFee,
    double PricePerKwh,
    double IdlePricePerMinute,
    int IdleGraceMinutes,
    double StartPowerKw,
    double? StartSocPercent = null);

public sealed record ChargingPlanDto(
    long Id,
    DateTime StartedAt,
    DateTime? ChargingStartedAt,
    DateTime? EndedAt,
    double StartSocPercent,
    double TargetSocPercent,
    bool AutoStop,
    string ChargerType,
    double StartPowerKw,
    double ActivationFee,
    double PricePerKwh,
    double IdlePricePerMinute,
    int IdleGraceMinutes,
    double? FinalSocPercent,
    double? EnergyKwh,
    double? TotalCost,
    bool TargetReached,
    string? StopReason);
