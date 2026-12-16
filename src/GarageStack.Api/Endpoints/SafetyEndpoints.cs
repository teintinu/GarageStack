using GarageStack.Api.Services;

namespace GarageStack.Api.Endpoints;

/// <summary>Open safety alerts from <see cref="SafetyMonitor"/> and the user's answer to one.</summary>
internal static class SafetyEndpoints
{
    public static IEndpointRouteBuilder MapSafetyEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/vehicles/{vin}/safety")
            .WithTags("Safety")
            .RequireAuthorization()
            .ResolvesVehicle();

        group.MapGet("/", (HttpContext httpContext, SafetyMonitor monitor) =>
            Results.Ok(monitor.Alerts(httpContext.ResolvedVehicle().Id)))
            .Produces<SafetyAlertDto[]>()
            .WithSummary("List open safety alerts for the iPhone app (heating, unlocked while parked, dipped beam off while driving)");

        group.MapPost("/{alertId}/cancel", (HttpContext httpContext, string alertId, SafetyMonitor monitor) =>
            monitor.Cancel(httpContext.ResolvedVehicle().Id, alertId)
                ? Results.Ok(new { canceled = true })
                : Results.NotFound())
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound)
            .WithSummary("Cancel a pending safety action or dismiss a notice; the rule waits for the condition to clear");

        return app;
    }
}
