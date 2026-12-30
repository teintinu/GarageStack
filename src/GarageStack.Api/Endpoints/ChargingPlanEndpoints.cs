using GarageStack.Api.Services;
using GarageStack.Core.Helpers;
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
            IChargeLimitRuleRepository chargeLimits, TimeProvider clock, CancellationToken ct) =>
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
                    Latitude = snapshot?.Latitude,
                    Longitude = snapshot?.Longitude,
                    ChargingStartedAt = snapshot?.IsCharging == true ? now : null,
                    IsPending = true,
                    GpsLatitude = snapshot?.Latitude,
                    GpsLongitude = snapshot?.Longitude,
                };
                await ChargingPlaceHistory.ApplyAsync(db, active, ct);
                db.ChargingPlans.Add(active);
            }

            active.TargetSocPercent = req.TargetSocPercent;
            active.AutoStop = req.AutoStop && req.TargetSocPercent < 100;
            active.ChargerType = req.ChargerType;
            active.ActivationFee = req.ActivationFee;
            active.PricePerKwh = req.PricePerKwh;
            active.IdlePricePerMinute = req.IdlePricePerMinute;
            active.IdleGraceMinutes = req.IdleGraceMinutes;
            active.StartPowerKw = req.StartPowerKw;
            active.GpsLatitude ??= snapshot?.Latitude;
            active.GpsLongitude ??= snapshot?.Longitude;
            active.UpdatedAt = now;
            await db.SaveChangesAsync(ct);

            // The limit is shared by every browser and enforced by the safety monitor, so saving
            // the plan also saves the limit the user just chose.
            await chargeLimits.SaveAsync(vehicle.Id, r =>
            {
                r.TargetSocPercent = req.TargetSocPercent;
                r.AutoStop = active.AutoStop;
            }, ct);
            return Results.Ok(ToDto(active));
        })
        .Produces<ChargingPlanDto>()
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .WithSummary("Create or update the active charging plan with target SoC, auto-stop and tariff");

        group.MapPost("/manual", async (
            HttpContext httpContext, ManualChargingRequest req, AppDbContext db, GeocodeService geocoder,
            TimeProvider clock, CancellationToken ct) =>
        {
            var vehicle = httpContext.ResolvedVehicle();
            var now = clock.GetUtcNow().UtcDateTime;
            if (ValidateManual(req, now) is { } error) return ApiProblems.BadRequest(error);
            var performedAt = AsUtc(req.PerformedAt);
            var appName = await ResolveChargingAppAsync(db, vehicle.Id, req.AppName, now, ct);

            var plan = new ChargingPlan
            {
                VehicleId = vehicle.Id,
                StartedAt = performedAt,
                EndedAt = performedAt,
                StartSocPercent = 0,
                TargetSocPercent = 100,
                AutoStop = false,
                ChargerType = "manual",
                StartPowerKw = 0,
                ActivationFee = 0,
                PricePerKwh = req.TotalCost / req.EnergyKwh,
                IdlePricePerMinute = 0,
                IdleGraceMinutes = 0,
                EnergyKwh = req.EnergyKwh,
                AppEnergyKwh = req.AppEnergyKwh,
                TotalCost = req.TotalCost,
                IsManual = true,
                IsPrivate = req.IsPrivate ?? false,
                LocationName = string.IsNullOrWhiteSpace(req.LocationName) ? null : req.LocationName.Trim(),
                AppName = req.IsPrivate == true ? null : appName,
                Latitude = req.Latitude,
                Longitude = req.Longitude,
                City = req.IsPrivate == true ? null : await ResolveCityAsync(geocoder, req.Latitude, req.Longitude, ct),
                StopReason = "manual",
                UpdatedAt = now,
            };
            db.ChargingPlans.Add(plan);
            await db.SaveChangesAsync(ct);
            await ApplyAppToStationAsync(db, vehicle.Id, plan, now, ct);
            return Results.Ok(ToDto(plan));
        })
        .Produces<ChargingPlanDto>()
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .WithSummary("Record a past charge by hand with its energy and total cost");

        group.MapPut("/{id:long}", async (
            HttpContext httpContext, long id, ManualChargingRequest req, AppDbContext db, GeocodeService geocoder,
            TimeProvider clock, CancellationToken ct) =>
        {
            var vehicle = httpContext.ResolvedVehicle();
            var now = clock.GetUtcNow().UtcDateTime;
            var plan = await db.ChargingPlans.FirstOrDefaultAsync(p => p.Id == id && p.VehicleId == vehicle.Id, ct);
            if (plan is null) return Results.NotFound();
            if (!plan.IsManual && !plan.IsPending)
                return ApiProblems.BadRequest(new("chargingPlan.manualOnly", "Only manually recorded or pending charges can be edited"));
            if (ValidateManual(req, now) is { } error) return ApiProblems.BadRequest(error);
            var performedAt = AsUtc(req.PerformedAt);
            var appName = await ResolveChargingAppAsync(db, vehicle.Id, req.AppName, now, ct);

            if (plan.IsPending)
            {
                // Completing an auto-captured charge keeps its charging times and GPS; only the
                // details the user can fill in come from the form.
                plan.EnergyKwh = req.EnergyKwh;
                plan.AppEnergyKwh = req.AppEnergyKwh;
                plan.TotalCost = req.TotalCost;
                plan.PricePerKwh = req.TotalCost / req.EnergyKwh;
                plan.ActivationFee = 0;
                plan.LocationName = string.IsNullOrWhiteSpace(req.LocationName) ? null : req.LocationName.Trim();
                plan.IsPrivate = req.IsPrivate ?? plan.IsPrivate;
                plan.AppName = plan.IsPrivate ? null : appName;
                plan.Latitude = req.Latitude;
                plan.Longitude = req.Longitude;
                plan.City = plan.IsPrivate ? null : await ResolveCityAsync(geocoder, req.Latitude, req.Longitude, ct);
                plan.IsPending = false;
                plan.UpdatedAt = now;
            }
            else
            {
                plan.StartedAt = performedAt;
                plan.EndedAt = performedAt;
                plan.EnergyKwh = req.EnergyKwh;
                plan.AppEnergyKwh = req.AppEnergyKwh;
                plan.TotalCost = req.TotalCost;
                plan.PricePerKwh = req.TotalCost / req.EnergyKwh;
                plan.LocationName = string.IsNullOrWhiteSpace(req.LocationName) ? null : req.LocationName.Trim();
                plan.IsPrivate = req.IsPrivate ?? plan.IsPrivate;
                plan.AppName = plan.IsPrivate ? null : appName;
                plan.Latitude = req.Latitude;
                plan.Longitude = req.Longitude;
                plan.City = plan.IsPrivate ? null : await ResolveCityAsync(geocoder, req.Latitude, req.Longitude, ct);
                plan.UpdatedAt = now;
            }
            await db.SaveChangesAsync(ct);
            await ApplyAppToStationAsync(db, vehicle.Id, plan, now, ct);
            return Results.Ok(ToDto(plan));
        })
        .Produces<ChargingPlanDto>()
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status404NotFound)
        .WithSummary("Edit a manually recorded entry or complete a pending charge");

        group.MapPut("/{id:long}/details", async (
            HttpContext httpContext, long id, PendingChargingDetailsRequest req, AppDbContext db,
            GeocodeService geocoder, TimeProvider clock, CancellationToken ct) =>
        {
            var vehicle = httpContext.ResolvedVehicle();
            var plan = await db.ChargingPlans.FirstOrDefaultAsync(p => p.Id == id && p.VehicleId == vehicle.Id, ct);
            if (plan is null) return Results.NotFound();
            if (!plan.IsPending)
                return ApiProblems.BadRequest(new("chargingPlan.pendingOnly", "Only pending charges can take station details"));
            if (ValidatePendingDetails(req) is { } error) return ApiProblems.BadRequest(error);

            var now = clock.GetUtcNow().UtcDateTime;
            var appName = await ResolveChargingAppAsync(db, vehicle.Id, req.AppName, now, ct);
            plan.LocationName = string.IsNullOrWhiteSpace(req.LocationName) ? null : req.LocationName.Trim();
            plan.IsPrivate = req.IsPrivate ?? plan.IsPrivate;
            plan.AppName = plan.IsPrivate ? null : appName;
            plan.Latitude = req.Latitude;
            plan.Longitude = req.Longitude;
            plan.City = plan.IsPrivate ? null : await ResolveCityAsync(geocoder, req.Latitude, req.Longitude, ct);
            plan.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            await ApplyAppToStationAsync(db, vehicle.Id, plan, now, ct);
            return Results.Ok(ToDto(plan));
        })
        .Produces<ChargingPlanDto>()
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status404NotFound)
        .WithSummary("Fill in the station and app of a pending charge while it is still charging");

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

    private static async Task<string?> ResolveCityAsync(
        GeocodeService geocoder, double? latitude, double? longitude, CancellationToken ct)
    {
        if (latitude is null || longitude is null) return null;
        var result = await geocoder.ResolveAsync(
            [new GeoPoint(latitude.Value, longitude.Value)],
            GeocodePrecisionPolicy.City,
            "pt",
            ct);
        return result.Results.FirstOrDefault()?.City is { Length: > 0 } city
            ? city.Length > ChargingPlanLimits.CityMaxLength
                ? city[..ChargingPlanLimits.CityMaxLength]
                : city
            : null;
    }

    private static async Task<string?> ResolveChargingAppAsync(
        AppDbContext db, int vehicleId, string? rawName, DateTime now, CancellationToken ct)
    {
        var name = rawName?.Trim();
        if (string.IsNullOrEmpty(name)) return null;
        var lower = name.ToLower();
        var existing = await db.ChargingApps
            .FirstOrDefaultAsync(a => a.VehicleId == vehicleId && a.Name.ToLower() == lower, ct);
        if (existing is not null) return existing.Name;
        db.ChargingApps.Add(new ChargingApp
        {
            VehicleId = vehicleId,
            Name = name,
            Credit = 0,
            CreatedAt = now,
            UpdatedAt = now,
        });
        return name;
    }

    /// <summary>
    /// When a charge at a place gets an app name, other charges at that same place with no app
    /// name inherit it. Charges that already have an app are left alone.
    /// </summary>
    private static async Task ApplyAppToStationAsync(
        AppDbContext db, int vehicleId, ChargingPlan plan, DateTime now, CancellationToken ct)
    {
        if (plan.IsPrivate || string.IsNullOrWhiteSpace(plan.AppName)) return;
        var appName = plan.AppName;
        List<ChargingPlan> matches;
        if (!string.IsNullOrWhiteSpace(plan.LocationName))
        {
            var lower = plan.LocationName.Trim().ToLower();
            matches = await db.ChargingPlans
                .Where(p => p.VehicleId == vehicleId && p.Id != plan.Id
                    && !p.IsPrivate
                    && (p.AppName == null || p.AppName == "")
                    && p.LocationName != null && p.LocationName.ToLower() == lower)
                .ToListAsync(ct);
        }
        else if (plan.Latitude is { } latitude && plan.Longitude is { } longitude)
        {
            matches = await db.ChargingPlans
                .Where(p => p.VehicleId == vehicleId && p.Id != plan.Id
                    && !p.IsPrivate
                    && (p.AppName == null || p.AppName == "")
                    && p.Latitude == latitude && p.Longitude == longitude)
                .ToListAsync(ct);
        }
        else
        {
            return;
        }

        if (matches.Count == 0) return;
        foreach (var match in matches)
        {
            match.AppName = appName;
            match.UpdatedAt = now;
        }
        await db.SaveChangesAsync(ct);
    }

    private static DateTime AsUtc(DateTime value) =>
        value.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(value, DateTimeKind.Utc)
            : value.ToUniversalTime();

    private static ValidationError? ValidatePendingDetails(PendingChargingDetailsRequest req)
    {
        if (req.LocationName is { Length: > 200 })
            return new("chargingPlan.manualLocation", "Location name must be 200 characters or fewer");
        if (req.AppName?.Trim() is { Length: > ChargingPlanLimits.AppNameMaxLength })
            return new("chargingPlan.manualApp", $"App name must be {ChargingPlanLimits.AppNameMaxLength} characters or fewer");
        if (req.AppEnergyKwh is { } appEnergy && (!double.IsFinite(appEnergy) || appEnergy < 0 || appEnergy > 500))
            return new("chargingPlan.manualAppEnergy", "App energy must be between 0 and 500 kWh");
        if ((req.Latitude is null) != (req.Longitude is null))
            return new("chargingPlan.manualLocation", "Set both latitude and longitude, or neither");
        if (req.Latitude is { } lat && (!double.IsFinite(lat) || lat is < -90 or > 90))
            return new("chargingPlan.manualLocation", "Latitude must be between -90 and 90");
        if (req.Longitude is { } lng && (!double.IsFinite(lng) || lng is < -180 or > 180))
            return new("chargingPlan.manualLocation", "Longitude must be between -180 and 180");
        return null;
    }

    private static ValidationError? ValidateManual(ManualChargingRequest req, DateTime now)
    {
        if (AsUtc(req.PerformedAt) > now.AddDays(1))
            return new("chargingPlan.manualDate", "The charge date cannot be in the future");
        if (double.IsNaN(req.EnergyKwh) || double.IsInfinity(req.EnergyKwh) || req.EnergyKwh <= 0 || req.EnergyKwh > 500)
            return new("chargingPlan.manualEnergy", "Energy must be between 0 and 500 kWh");
        if (double.IsNaN(req.TotalCost) || double.IsInfinity(req.TotalCost) || req.TotalCost < 0)
            return new("chargingPlan.manualCost", "Cost cannot be negative");
        if (req.LocationName is { Length: > 200 })
            return new("chargingPlan.manualLocation", "Location name must be 200 characters or fewer");
        if (req.AppName?.Trim() is { Length: > ChargingPlanLimits.AppNameMaxLength })
            return new("chargingPlan.manualApp", $"App name must be {ChargingPlanLimits.AppNameMaxLength} characters or fewer");
        if (req.AppEnergyKwh is { } appEnergy && (!double.IsFinite(appEnergy) || appEnergy < 0 || appEnergy > 500))
            return new("chargingPlan.manualAppEnergy", "App energy must be between 0 and 500 kWh");
        if ((req.Latitude is null) != (req.Longitude is null))
            return new("chargingPlan.manualLocation", "Set both latitude and longitude, or neither");
        if (req.Latitude is { } lat && (!double.IsFinite(lat) || lat is < -90 or > 90))
            return new("chargingPlan.manualLocation", "Latitude must be between -90 and 90");
        if (req.Longitude is { } lng && (!double.IsFinite(lng) || lng is < -180 or > 180))
            return new("chargingPlan.manualLocation", "Longitude must be between -180 and 180");
        return null;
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
        p.AppEnergyKwh, p.TotalCost, p.TargetReached, p.StopReason, p.IsManual, p.IsPending, p.IsPrivate, p.LocationName, p.City, p.AppName, p.Latitude, p.Longitude, p.GpsLatitude, p.GpsLongitude);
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
    double? AppEnergyKwh,
    double? TotalCost,
    bool TargetReached,
    string? StopReason,
    bool IsManual,
    bool IsPending,
    bool IsPrivate,
    string? LocationName,
    string? City,
    string? AppName,
    double? Latitude,
    double? Longitude,
    double? GpsLatitude,
    double? GpsLongitude);

/// <summary>A past charge entered in the Planner: no live session, just the date, energy and cost.</summary>
public sealed record ManualChargingRequest(
    DateTime PerformedAt, double EnergyKwh, double TotalCost,
    string? LocationName = null, double? Latitude = null, double? Longitude = null,
    string? AppName = null, double? AppEnergyKwh = null, bool? IsPrivate = null);

public sealed record PendingChargingDetailsRequest(
    string? LocationName = null, double? Latitude = null, double? Longitude = null,
    string? AppName = null, double? AppEnergyKwh = null, bool? IsPrivate = null);
