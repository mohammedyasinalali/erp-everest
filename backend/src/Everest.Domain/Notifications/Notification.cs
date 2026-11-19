using Everest.Domain.Common;

namespace Everest.Domain.Notifications;

/// <summary>
/// Something one user should know about. The text isn't stored: the app builds it from
/// <see cref="Type"/> and <see cref="Data"/> in the reader's language.
/// </summary>
public class Notification : Entity
{
    public Guid UserId { get; private set; }

    public NotificationType Type { get; private set; }

    /// <summary>Values for the message, e.g. { "student": "عمر الشامي", "amount": "2100", "currency": "USD" }.</summary>
    public Dictionary<string, string> Data { get; private set; } = [];

    /// <summary>Where clicking it goes, e.g. "/agents/{id}".</summary>
    public string? Link { get; private set; }

    public DateTimeOffset? ReadAt { get; private set; }

    private Notification()
    {
    }

    public Notification(Guid userId, NotificationType type, Dictionary<string, string> data, string? link)
    {
        UserId = userId;
        Type = type;
        Data = data;
        Link = link;
    }

    public bool IsRead => ReadAt is not null;

    public void MarkRead(DateTimeOffset at) => ReadAt ??= at;
}
