namespace TicketManager.Domain.Tickets;

public sealed record TicketTriageResult(
    TicketPriority SuggestedPriority,
    TicketUrgency Urgency,
    string Category,
    string Rationale,
    decimal Confidence);