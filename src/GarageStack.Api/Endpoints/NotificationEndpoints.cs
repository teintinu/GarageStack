using GarageStack.Core.Interfaces;

namespace GarageStack.Api.Endpoints;

public static class NotificationEndpoints
{
    public static IEndpointRouteBuilder MapNotificationEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/notifications")
            .WithTags("Notifications")
            .RequireAuthorization();

        group.MapGet("/", async (INotificationRepository notifications, CancellationToken ct, int limit = 100) =>
        {
            if (limit is < 1 or > 500) limit = 100;
            var list = await notifications.ListAsync(limit, ct);
            return Results.Ok(list.Select(n => new NotificationDto(n.Id, n.Title, n.Body, n.CreatedAt, n.IsArchived, n.IsRead, n.Category, n.VehicleId)));
        })
        .Produces<NotificationDto[]>()
        .WithSummary("List non-deleted notifications (most recent first, default limit 100)");

        group.MapPatch("/{id:int}/archive", async (int id, INotificationRepository notifications, CancellationToken ct) =>
            await notifications.ArchiveAsync(id, ct) ? Results.Ok() : Results.NotFound())
        .Produces(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status404NotFound)
        .WithSummary("Archive a notification");

        group.MapDelete("/{id:int}", async (int id, INotificationRepository notifications, CancellationToken ct) =>
            await notifications.DeleteAsync(id, ct) ? Results.Ok() : Results.NotFound())
        .Produces(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status404NotFound)
        .WithSummary("Soft-delete a notification");

        // vehicleId: the bell filtered to one car acts on what it shows, that car's and the
        // account's own; left out, on every notification.
        group.MapPatch("/archive-all", async (INotificationRepository notifications, CancellationToken ct, int? vehicleId) =>
        {
            await notifications.ArchiveAllAsync(ct, vehicleId);
            return Results.Ok();
        })
        .Produces(StatusCodes.Status200OK)
        .WithSummary("Archive all non-archived notifications, or with vehicleId only that car's and those about no car");

        // Opening the app (or the bell) means the user has seen what arrived: the badge and the
        // bell clear, while the active list keeps the notifications for reading at leisure.
        group.MapPatch("/read-all", async (INotificationRepository notifications, CancellationToken ct) =>
        {
            await notifications.MarkAllReadAsync(ct);
            return Results.Ok();
        })
        .Produces(StatusCodes.Status200OK)
        .WithSummary("Mark every notification read, clearing the badge and the bell without archiving");

        group.MapDelete("/", async (INotificationRepository notifications, CancellationToken ct, int? vehicleId) =>
        {
            await notifications.DeleteAllAsync(ct, vehicleId);
            return Results.Ok();
        })
        .Produces(StatusCodes.Status200OK)
        .WithSummary("Soft-delete all notifications, or with vehicleId only that car's and those about no car");

        return app;
    }
}

// VehicleId: the car it is about; null for one about the account or the deployment.
public record NotificationDto(int Id, string Title, string Body, DateTime CreatedAt, bool IsArchived, bool IsRead, string? Category, int? VehicleId);
