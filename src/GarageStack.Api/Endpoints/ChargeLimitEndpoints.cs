using GarageStack.Core.Interfaces;
using GarageStack.Core.Models;
using GarageStack.Data;
using Microsoft.EntityFrameworkCore;

namespace GarageStack.Api.Endpoints;

/// <summary>
/// The car's charging limit, shared by every browser. It is saved once, on the server, and the
/// SafetyMonitor stops a charge that reaches it even when no frontend is open.
/// </summary>
internal static class ChargeLimitEndpoints
{
    public static IEndpointRouteBuilder MapChargeLimitEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/vehicles/{vin}/charge-limit")
            .WithTags("Charging limit")
            .RequireAuthorization()
            .ResolvesVehicle();

        group.MapGet("/", async (
            HttpContext httpContext, IChargeLimitRuleRepository rules, AppDbContext db, CancellationToken ct) =>
        {
            var vehicle = httpContext.ResolvedVehicle();
            var rule = await rules.GetAsync(vehicle.Id, ct);
            if (rule is not null) return Results.Ok(ToDto(rule.TargetSocPercent, rule.AutoStop));

            // No separate limit has been saved yet. An active plan from the previous versions of
            // the page still describes what the user asked for, until they save a new limit.
            var active = await db.ChargingPlans.AsNoTracking()
                .Where(p => p.VehicleId == vehicle.Id && p.EndedAt == null)
                .OrderByDescending(p => p.Id)
                .FirstOrDefaultAsync(ct);
            return Results.Ok(active is not null
                ? ToDto(active.TargetSocPercent, active.AutoStop)
                : ToDto(ChargeLimitLimits.DefaultTargetSocPercent, ChargeLimitLimits.DefaultAutoStop));
        })
        .Produces<ChargeLimitDto>()
        .WithSummary("The car's saved charging limit and automatic stop, as every browser sees it");

        group.MapPut("/", async (
            HttpContext httpContext, ChargeLimitRequest req, IChargeLimitRuleRepository rules,
            AppDbContext db, TimeProvider clock, CancellationToken ct) =>
        {
            if (Validate(req) is { } error) return ApiProblems.BadRequest(error);
            var vehicle = httpContext.ResolvedVehicle();
            var autoStop = req.AutoStop && req.TargetSocPercent < 100;
            var rule = await rules.SaveAsync(vehicle.Id, r =>
            {
                r.TargetSocPercent = req.TargetSocPercent;
                r.AutoStop = autoStop;
            }, ct);

            // Keep the open charging plan in step for the history and cost screens too.
            var now = clock.GetUtcNow().UtcDateTime;
            var active = await db.ChargingPlans
                .Where(p => p.VehicleId == vehicle.Id && p.EndedAt == null)
                .OrderByDescending(p => p.Id)
                .FirstOrDefaultAsync(ct);
            if (active is not null)
            {
                active.TargetSocPercent = req.TargetSocPercent;
                active.AutoStop = autoStop;
                active.UpdatedAt = now;
                await db.SaveChangesAsync(ct);
            }

            return Results.Ok(ToDto(rule.TargetSocPercent, rule.AutoStop));
        })
        .Produces<ChargeLimitDto>()
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .WithSummary("Save the charging limit every browser reads; the server enforces it without the page open");

        return app;
    }

    internal static ValidationError? Validate(ChargeLimitRequest req)
    {
        if (!double.IsFinite(req.TargetSocPercent)
            || req.TargetSocPercent is < ChargeLimitLimits.MinTargetSocPercent or > ChargeLimitLimits.MaxTargetSocPercent)
            return new("chargeLimit.target",
                $"targetSocPercent must be between {ChargeLimitLimits.MinTargetSocPercent} and {ChargeLimitLimits.MaxTargetSocPercent}");
        return null;
    }

    internal static ChargeLimitDto ToDto(double targetSocPercent, bool autoStop) =>
        new(targetSocPercent, autoStop && targetSocPercent < 100);
}

/// <summary>The charging limit as both the page and the server see it.</summary>
/// <param name="TargetSocPercent">Stop the charge at this state of charge, 50 to 100.</param>
/// <param name="AutoStop">Whether the server stops the charge at the target; always false at 100%.</param>
public sealed record ChargeLimitDto(double TargetSocPercent, bool AutoStop);

/// <summary>A charging limit to save.</summary>
public sealed record ChargeLimitRequest(double TargetSocPercent, bool AutoStop);
