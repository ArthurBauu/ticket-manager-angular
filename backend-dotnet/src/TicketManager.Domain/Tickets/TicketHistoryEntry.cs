namespace TicketManager.Domain.Tickets;

public sealed class TicketHistoryEntry
{
    public long Id { get; private set; }
    public int TicketId { get; private set; }
    public DateTimeOffset OccurredAt { get; private set; }
    public int? ActorId { get; private set; }
    public string? ActorUsername { get; private set; }
    public string Action { get; private set; } = string.Empty;
    public string Changes { get; private set; } = string.Empty;
}
