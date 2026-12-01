using TicketManager.Domain.Tickets;

namespace TicketManager.Application.Contracts;

public sealed record CreateTicketCommand(
    string? Title,
    string? Description,
    TicketStatus? Status,
    TicketPriority? Priority,
    int? AssigneeId,
    byte[]? Screenshot = null);

public sealed record UpdateTicketCommand(
    string? Title,
    string? Description,
    TicketStatus? Status,
    TicketPriority? Priority,
    bool UpdateAssignee,
    int? AssigneeId,
    bool UpdateScreenshot = false,
    byte[]? Screenshot = null);