using TicketManager.Domain.Tickets;
using TicketManager.Domain.Notifications;
using TicketManager.Domain.Users;

namespace TicketManager.Application.Abstractions;

public interface ITicketRepository
{
    Task<IReadOnlyList<Ticket>> ListAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<Ticket>> ListDeletedAsync(CancellationToken cancellationToken);

    Task<Ticket?> FindByIdAsync(int id, CancellationToken cancellationToken);

    Task<Ticket> AddAsync(Ticket ticket, TicketScreenshot? screenshot, int actorId, CancellationToken cancellationToken);

    Task<TicketScreenshot?> FindScreenshotAsync(int ticketId, CancellationToken cancellationToken);

    Task SetScreenshotAsync(int ticketId, TicketScreenshot? screenshot, CancellationToken cancellationToken);

    Task SaveChangesAsync(int? actorId, CancellationToken cancellationToken, TicketNotification? assignmentNotification = null);

    Task<bool> DeleteAsync(int ticketId, int actorId, bool isAdmin, CancellationToken cancellationToken);

    Task<IReadOnlyList<TicketHistoryEntry>?> ListHistoryAsync(int ticketId, CancellationToken cancellationToken);
}

// ici on a les ports sortants (les constrat d'interface des abstraction)

public interface IUserRepository
{
    Task<User?> FindByIdAsync(int id, CancellationToken cancellationToken);

    Task<User?> FindByEmailAsync(string email, CancellationToken cancellationToken);

    Task<bool> UsernameOrEmailExistsAsync(string username, string email, CancellationToken cancellationToken);

    Task<User> AddAsync(User user, CancellationToken cancellationToken);

    Task<IReadOnlyList<User>> ListAsync(CancellationToken cancellationToken);

    Task DeleteAsync(int userId, int actorId, CancellationToken cancellationToken);

    Task UpdateRoleAsync(int userId, UserRole role, CancellationToken cancellationToken);
}

public interface INotificationRepository
{
    Task AddAsync(TicketNotification notification, CancellationToken cancellationToken);

    Task<IReadOnlyList<TicketNotification>> ListForUserAsync(int userId, CancellationToken cancellationToken);

    Task<bool> MarkReadAsync(int notificationId, int userId, CancellationToken cancellationToken);
}

public interface IPasswordHasher
{
    string Hash(string password);

    bool Verify(string password, string passwordHash);
}

public interface ITokenGenerator
{
    string Create(User user);
}