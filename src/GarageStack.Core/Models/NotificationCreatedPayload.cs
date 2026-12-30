using System.Text.Json.Serialization;

namespace GarageStack.Core.Models;

/// <summary>
/// The JSON carried on the PostgreSQL notification_created channel: written by the Worker's
/// PushSenderService right after it stores an <see cref="AppNotification"/>, read by the Api's
/// TelemetryNotificationService and forwarded to browsers over SignalR. One type on both ends so
/// the two processes cannot disagree about the shape.
/// </summary>
public sealed record NotificationCreatedPayload(
    int Id,
    string Title,
    string Body,
    DateTime CreatedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Category,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? VehicleId,
    int? UnreadCount,
    // The frontend's notification panel splits the list into active and archived, so the flag
    // has to travel with the payload: without it a live notification matches neither tab.
    bool IsArchived,
    // A live notification starts unseen; the badge and the bell count it until the app is opened.
    bool IsRead)
{
    public static NotificationCreatedPayload From(AppNotification notification, int? unreadCount) => new(
        notification.Id,
        notification.Title,
        notification.Body,
        notification.CreatedAt,
        notification.Category,
        notification.VehicleId,
        unreadCount,
        notification.IsArchived,
        notification.IsRead);

    public string ToJson() => PgNotifyJson.Serialize(this);

    public static NotificationCreatedPayload? FromJson(string json) =>
        PgNotifyJson.Deserialize<NotificationCreatedPayload>(json);
}
