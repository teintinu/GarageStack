using GarageStack.Core.Models;
using GarageStack.Data;
using Microsoft.EntityFrameworkCore;

namespace GarageStack.Api.Endpoints;

/// <summary>
/// The user's charging apps and their credit balances. A charge keeps only the app name, so the
/// name is the link; renaming an app updates the charges that already use it.
/// </summary>
internal static class ChargingAppEndpoints
{
    public static IEndpointRouteBuilder MapChargingAppEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/vehicles/{vin}/charging-apps")
            .WithTags("Charging apps")
            .RequireAuthorization()
            .ResolvesVehicle();

        group.MapGet("/", async (HttpContext httpContext, AppDbContext db, CancellationToken ct) =>
        {
            var vehicle = httpContext.ResolvedVehicle();
            var apps = await db.ChargingApps
                .Where(a => a.VehicleId == vehicle.Id)
                .OrderByDescending(a => a.Credit)
                .ThenBy(a => a.Name)
                .AsNoTracking()
                .ToListAsync(ct);
            return Results.Ok(apps.Select(ToDto));
        })
        .Produces<ChargingAppDto[]>()
        .WithSummary("List the registered charging apps and their credit balances");

        group.MapPost("/", async (
            HttpContext httpContext, ChargingAppRequest req, AppDbContext db,
            TimeProvider clock, CancellationToken ct) =>
        {
            var vehicle = httpContext.ResolvedVehicle();
            if (Validate(req) is { } error) return ApiProblems.BadRequest(error);
            var name = req.Name.Trim();
            var lower = name.ToLower();
            if (await db.ChargingApps.AnyAsync(a => a.VehicleId == vehicle.Id && a.Name.ToLower() == lower, ct))
                return ApiProblems.BadRequest(new("chargingApp.duplicate", "An app with that name is already registered"));

            var now = clock.GetUtcNow().UtcDateTime;
            var app = new ChargingApp
            {
                VehicleId = vehicle.Id,
                Name = name,
                Credit = req.Credit,
                CreatedAt = now,
                UpdatedAt = now,
            };
            db.ChargingApps.Add(app);
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToDto(app));
        })
        .Produces<ChargingAppDto>()
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .WithSummary("Register a charging app with its credit balance");

        group.MapPut("/{id:long}", async (
            HttpContext httpContext, long id, ChargingAppRequest req, AppDbContext db,
            TimeProvider clock, CancellationToken ct) =>
        {
            var vehicle = httpContext.ResolvedVehicle();
            var app = await db.ChargingApps.FirstOrDefaultAsync(a => a.Id == id && a.VehicleId == vehicle.Id, ct);
            if (app is null) return Results.NotFound();
            if (Validate(req) is { } error) return ApiProblems.BadRequest(error);
            var name = req.Name.Trim();
            var lower = name.ToLower();
            if (await db.ChargingApps.AnyAsync(
                    a => a.VehicleId == vehicle.Id && a.Id != id && a.Name.ToLower() == lower, ct))
                return ApiProblems.BadRequest(new("chargingApp.duplicate", "An app with that name is already registered"));

            var now = clock.GetUtcNow().UtcDateTime;
            var oldLower = app.Name.ToLower();
            if (!string.Equals(app.Name, name, StringComparison.Ordinal))
            {
                var linkedPlans = await db.ChargingPlans
                    .Where(p => p.VehicleId == vehicle.Id && p.AppName != null && p.AppName.ToLower() == oldLower)
                    .ToListAsync(ct);
                foreach (var plan in linkedPlans)
                {
                    plan.AppName = name;
                    plan.UpdatedAt = now;
                }
            }
            app.Name = name;
            app.Credit = req.Credit;
            app.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToDto(app));
        })
        .Produces<ChargingAppDto>()
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status404NotFound)
        .WithSummary("Update a charging app's name or credit balance");

        group.MapDelete("/{id:long}", async (
            HttpContext httpContext, long id, AppDbContext db, CancellationToken ct) =>
        {
            var vehicle = httpContext.ResolvedVehicle();
            var app = await db.ChargingApps.FirstOrDefaultAsync(a => a.Id == id && a.VehicleId == vehicle.Id, ct);
            if (app is null) return Results.NotFound();
            db.ChargingApps.Remove(app);
            await db.SaveChangesAsync(ct);
            return Results.Ok();
        })
        .Produces(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status404NotFound)
        .WithSummary("Remove a charging app from the registry; existing charges keep its name");

        return app;
    }

    internal static ValidationError? Validate(ChargingAppRequest req)
    {
        var name = req.Name.Trim();
        if (name.Length == 0)
            return new("chargingApp.nameRequired", "Name is required");
        if (name.Length > ChargingAppLimits.NameMaxLength)
            return new("chargingApp.nameTooLong", $"Name must be {ChargingAppLimits.NameMaxLength} characters or fewer");
        if (double.IsNaN(req.Credit) || double.IsInfinity(req.Credit) || req.Credit < 0 || req.Credit > ChargingAppLimits.CreditMax)
            return new("chargingApp.creditOutOfRange", $"Credit must be between 0 and {ChargingAppLimits.CreditMax:N0}");
        return null;
    }

    private static ChargingAppDto ToDto(ChargingApp app) =>
        new(app.Id, app.Name, app.Credit, app.CreatedAt, app.UpdatedAt);
}

public sealed record ChargingAppRequest(string Name, double Credit);

public sealed record ChargingAppDto(long Id, string Name, double Credit, DateTime CreatedAt, DateTime UpdatedAt);
