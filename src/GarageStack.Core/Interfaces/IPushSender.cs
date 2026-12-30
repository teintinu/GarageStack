namespace GarageStack.Core.Interfaces;

/// <summary>
/// Delivers a notification to every subscribed browser (Web Push/VAPID) and persists an
/// <c>AppNotification</c> row so it also appears in the in-app bell, regardless of whether
/// push is configured or delivery succeeds. The <c>category</c> argument is used by callers'
/// own cooldown logic (see <c>NotificationCooldownGate</c>) to dedupe repeated alerts for the
/// same condition; <c>vehicleId</c> scopes an alert to one vehicle.
/// </summary>
public interface IPushSender
{
    /// <param name="title">The notification's title.</param>
    /// <param name="body">Its text.</param>
    /// <param name="ct">Cancels the delivery.</param>
    /// <param name="category">Its type (NotificationCategories), which devices can switch off.</param>
    /// <param name="vehicleId">The car it is about, or null for the account.</param>
    /// <param name="timeToLive">
    /// How long a push service may hold the message for a device that is offline; an hour when
    /// left out. A notice that is worthless once its moment passed asks for less.
    /// </param>
    /// <param name="tag">
    /// The notification tag the browser replaces by; left out, the category is the tag. Charging
    /// progress uses one tag per session, so each update replaces the previous notification.
    /// </param>
    /// <param name="renotify">
    /// Whether a replacement should alert again. Left out, it does. Silent progress updates pass
    /// false, while the start and the near-completion notice stay loud.
    /// </param>
    Task SendToAllAsync(
        string title, string body, CancellationToken ct = default, string? category = null, int? vehicleId = null,
        TimeSpan? timeToLive = null, string? tag = null, bool? renotify = null);
}
