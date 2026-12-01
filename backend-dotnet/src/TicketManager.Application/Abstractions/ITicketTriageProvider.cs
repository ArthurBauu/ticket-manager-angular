using TicketManager.Domain.Tickets;

namespace TicketManager.Application.Abstractions;

public interface ITicketTriageProvider
{
    Task<TicketTriageResult?> ClassifyAsync(string title, string description, CancellationToken cancellationToken);
}