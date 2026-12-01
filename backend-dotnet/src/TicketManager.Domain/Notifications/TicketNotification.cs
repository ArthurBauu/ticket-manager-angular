using TicketManager.Domain.Tickets;

namespace TicketManager.Domain.Notifications;

public sealed class TicketNotification
{
    private TicketNotification()
    {
        Title = string.Empty;
        Message = string.Empty;
    }

    private TicketNotification(int recipientId, int ticketId, string title, string message, DateTimeOffset createdAt)
    {
        RecipientId = recipientId;
        TicketId = ticketId;
        Title = title;
        Message = message;
        CreatedAt = createdAt;
    }

    public int Id { get; private set; }

    public int RecipientId { get; private set; }

    public int TicketId { get; private set; }

    public Ticket Ticket { get; private set; } = null!;

    public string Title { get; private set; }

    public string Message { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? ReadAt { get; private set; }

    public static TicketNotification Create(
        int recipientId,
        int ticketId,
        string title,
        string message,
        DateTimeOffset? createdAt = null)
    {
        if (recipientId < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(recipientId));
        }

        if (ticketId < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(ticketId));
        }

        var normalizedTitle = title.Trim();
        var normalizedMessage = message.Trim();

        if (string.IsNullOrWhiteSpace(normalizedTitle) || normalizedTitle.Length > 120)
        {
            throw new ArgumentException("Notification title must contain 1 to 120 characters.", nameof(title));
        }

        if (string.IsNullOrWhiteSpace(normalizedMessage) || normalizedMessage.Length > 1000)
        {
            throw new ArgumentException("Notification message must contain 1 to 1000 characters.", nameof(message));
        }

        return new TicketNotification(recipientId, ticketId, normalizedTitle, normalizedMessage, createdAt ?? DateTimeOffset.UtcNow);
    }

    public void MarkRead(DateTimeOffset? readAt = null)
    {
        ReadAt ??= readAt ?? DateTimeOffset.UtcNow;
    }
}