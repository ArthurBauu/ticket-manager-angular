using Microsoft.EntityFrameworkCore;
using Npgsql;
using TicketManager.Application.Abstractions;
using TicketManager.Application.Common;
using TicketManager.Domain.Notifications;
using TicketManager.Domain.Tickets;
using TicketManager.Domain.Users;

namespace TicketManager.Infrastructure.Persistence;

public sealed class TicketRepository(TicketManagerDbContext dbContext) : ITicketRepository
{
    public async Task<IReadOnlyList<Ticket>> ListAsync(CancellationToken cancellationToken)
    {
        return await dbContext.Tickets
            .Include(ticket => ticket.Assignee)
            .Include(ticket => ticket.Creator)
            .OrderBy(ticket => ticket.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Ticket>> ListDeletedAsync(CancellationToken cancellationToken)
    {
        return await dbContext.Tickets
            .IgnoreQueryFilters()
            .Where(ticket => ticket.DeletedAt != null)
            .Include(ticket => ticket.Assignee)
            .Include(ticket => ticket.Creator)
            .Include(ticket => ticket.DeletedBy)
            .OrderByDescending(ticket => ticket.DeletedAt)
            .ThenByDescending(ticket => ticket.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<Ticket?> FindByIdAsync(int id, CancellationToken cancellationToken)
    {
        return await dbContext.Tickets
            .Include(ticket => ticket.Assignee)
            .Include(ticket => ticket.Creator)
            .SingleOrDefaultAsync(ticket => ticket.Id == id, cancellationToken);
    }

    public async Task<Ticket> AddAsync(Ticket ticket, TicketScreenshot? screenshot, int actorId, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        await SetAuditActorAsync(dbContext, actorId, cancellationToken);
        dbContext.Tickets.Add(ticket);
        await dbContext.SaveChangesAsync(cancellationToken);

        if (screenshot is not null)
        {
            screenshot.AttachTo(ticket.Id);
            dbContext.TicketScreenshots.Add(screenshot);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);

        return await FindByIdAsync(ticket.Id, cancellationToken) ?? ticket;
    }

    public Task<TicketScreenshot?> FindScreenshotAsync(int ticketId, CancellationToken cancellationToken)
    {
        return dbContext.TicketScreenshots.AsNoTracking()
            .SingleOrDefaultAsync(screenshot => screenshot.TicketId == ticketId, cancellationToken);
    }

    public async Task SetScreenshotAsync(int ticketId, TicketScreenshot? screenshot, CancellationToken cancellationToken)
    {
        var existing = await dbContext.TicketScreenshots.SingleOrDefaultAsync(item => item.TicketId == ticketId, cancellationToken);
        if (existing is not null && screenshot is not null)
        {
            existing.ReplaceWith(screenshot);
        }
        else if (existing is not null)
        {
            dbContext.TicketScreenshots.Remove(existing);
        }
        else if (screenshot is not null)
        {
            screenshot.AttachTo(ticketId);
            dbContext.TicketScreenshots.Add(screenshot);
        }
    }

    public async Task SaveChangesAsync(int? actorId, CancellationToken cancellationToken, TicketNotification? assignmentNotification = null)
    {
        try
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
            if (actorId is not null)
            {
                await SetAuditActorAsync(dbContext, actorId.Value, cancellationToken);
            }
            await dbContext.SaveChangesAsync(cancellationToken);
            if (assignmentNotification is not null)
            {
                await dbContext.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO ticket_notifications (recipient_user_id, ticket_id, title, message, created_at, read_at)
                    VALUES ({assignmentNotification.RecipientId}, {assignmentNotification.TicketId}, {assignmentNotification.Title},
                            {assignmentNotification.Message}, {assignmentNotification.CreatedAt}, NULL)
                    ON CONFLICT (recipient_user_id, ticket_id)
                    DO UPDATE SET title = EXCLUDED.title, message = EXCLUDED.message,
                                  created_at = EXCLUDED.created_at, read_at = NULL
                    """, cancellationToken);
            }
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new AppException(409, "Le ticket a été modifié pendant cette requête ; rechargez et réessayez");
        }
    }

    public async Task<bool> DeleteAsync(int ticketId, int actorId, bool isAdmin, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        await SetAuditActorAsync(dbContext, actorId, cancellationToken);
        var deletedAt = DateTimeOffset.UtcNow;
        var count = await dbContext.Tickets
            .Where(ticket => ticket.Id == ticketId
                && (isAdmin || (ticket.CreatedById == actorId && ticket.Status != TicketStatus.Closed)))
            .ExecuteUpdateAsync(update => update
                .SetProperty(ticket => ticket.DeletedAt, deletedAt)
                .SetProperty(ticket => ticket.DeletedById, actorId), cancellationToken);
        if (count == 0 && await dbContext.Tickets.AsNoTracking().AnyAsync(ticket => ticket.Id == ticketId, cancellationToken))
        {
            throw new AppException(409, "Le ticket a été modifié pendant cette requête ; rechargez et réessayez");
        }
        await transaction.CommitAsync(cancellationToken);
        return count == 1;
    }

    public async Task<IReadOnlyList<TicketHistoryEntry>?> ListHistoryAsync(int ticketId, CancellationToken cancellationToken)
    {
        if (!await dbContext.Tickets.IgnoreQueryFilters().AnyAsync(ticket => ticket.Id == ticketId, cancellationToken))
        {
            return null;
        }

        return await dbContext.TicketHistory.AsNoTracking()
            .Where(entry => entry.TicketId == ticketId)
            .OrderByDescending(entry => entry.Id)
            .ToListAsync(cancellationToken);
    }

    internal static Task<int> SetAuditActorAsync(TicketManagerDbContext dbContext, int actorId, CancellationToken cancellationToken)
    {
        return dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT set_config('ticket_manager.actor_id', {actorId.ToString(System.Globalization.CultureInfo.InvariantCulture)}, true)",
            cancellationToken);
    }
}

// Adaptateur sortant : accès aux utilisateurs en base de données.
public sealed class UserRepository(TicketManagerDbContext dbContext) : IUserRepository
{
    public Task<User?> FindByIdAsync(int id, CancellationToken cancellationToken)
    {
        return dbContext.Users.SingleOrDefaultAsync(user => user.Id == id, cancellationToken);
    }

    public Task<User?> FindByEmailAsync(string email, CancellationToken cancellationToken)
    {
        return dbContext.Users.SingleOrDefaultAsync(user => user.Email == email, cancellationToken);
    }

    public Task<bool> UsernameOrEmailExistsAsync(string username, string email, CancellationToken cancellationToken)
    {
        return dbContext.Users.AnyAsync(user => user.Username == username || user.Email == email, cancellationToken);
    }

    public async Task<User> AddAsync(User user, CancellationToken cancellationToken)
    {
        dbContext.Users.Add(user);

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new AppException(409, "Ce nom d'utilisateur ou cette adresse e-mail existe déjà");
        }

        return user;
    }

    public async Task<IReadOnlyList<User>> ListAsync(CancellationToken cancellationToken)
    {
        return await dbContext.Users.OrderBy(user => user.Username).ToListAsync(cancellationToken);
    }

    public async Task DeleteAsync(int userId, int actorId, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        await TicketRepository.SetAuditActorAsync(dbContext, actorId, cancellationToken);
        var admins = await dbContext.Users
            .FromSqlRaw("SELECT * FROM users WHERE role = 'admin' ORDER BY id FOR UPDATE")
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        if (!admins.Any(user => user.Id == actorId))
        {
            throw new AppException(403, "Les droits d'administrateur sont requis");
        }

        if (userId == actorId)
        {
            throw new AppException(409, "Vous ne pouvez pas supprimer votre propre compte");
        }

        var matches = await dbContext.Users
            .FromSqlInterpolated($"SELECT * FROM users WHERE id = {userId} FOR UPDATE")
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        var user = matches.SingleOrDefault() ?? throw new AppException(404, "Utilisateur introuvable");

        if (user.Role == UserRole.Admin && admins.Count <= 1)
        {
            throw new AppException(409, "Le dernier administrateur ne peut pas être supprimé");
        }

        // Le nom est remplacé par un identifiant : un futur compte du même nom ne sera pas confondu avec celui-ci.
        var deletedName = $"Utilisateur supprimé #{userId}";

        await dbContext.Tickets
            .FromSqlInterpolated($"SELECT * FROM tickets WHERE user_id = {userId} OR created_by = {userId} OR deleted_by = {userId} ORDER BY id FOR UPDATE")
            .IgnoreQueryFilters()
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        await dbContext.Tickets.IgnoreQueryFilters()
            .Where(ticket => ticket.CreatedById == userId)
            .ExecuteUpdateAsync(update => update.SetProperty(ticket => ticket.CreatorUsernameSnapshot, deletedName), cancellationToken);
        await dbContext.Tickets.IgnoreQueryFilters()
            .Where(ticket => ticket.DeletedById == userId)
            .ExecuteUpdateAsync(update => update.SetProperty(ticket => ticket.DeletedByUsernameSnapshot, deletedName), cancellationToken);
        await dbContext.Tickets.IgnoreQueryFilters()
            .Where(ticket => ticket.AssigneeId == userId && (ticket.DeletedAt != null || ticket.Status == TicketStatus.Closed))
            .ExecuteUpdateAsync(update => update.SetProperty(ticket => ticket.AssigneeUsernameSnapshot, deletedName), cancellationToken);
        await dbContext.Tickets
            .Where(ticket => ticket.AssigneeId == userId && ticket.Status != TicketStatus.Closed)
            .ExecuteUpdateAsync(update => update
                .SetProperty(ticket => ticket.AssigneeId, (int?)null)
                .SetProperty(ticket => ticket.AssigneeUsernameSnapshot, (string?)null), cancellationToken);
        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE ticket_history SET actor_username = {deletedName} WHERE actor_id = {userId}",
            cancellationToken);

        await dbContext.Users.Where(item => item.Id == userId).ExecuteDeleteAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public Task UpdateRoleAsync(int userId, UserRole role, CancellationToken cancellationToken)
    {
        return dbContext.Users.Where(user => user.Id == userId)
            .ExecuteUpdateAsync(update => update.SetProperty(user => user.Role, role), cancellationToken);
    }
}

public sealed class NotificationRepository(TicketManagerDbContext dbContext) : INotificationRepository
{
    public async Task AddAsync(TicketNotification notification, CancellationToken cancellationToken)
    {
        dbContext.Notifications.Add(notification);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<TicketNotification>> ListForUserAsync(int userId, CancellationToken cancellationToken)
    {
        return await dbContext.Notifications
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Include(notification => notification.Ticket)
            .Where(notification => notification.RecipientId == userId
                && (notification.Ticket.AssigneeId == userId
                    || dbContext.Users.Any(user => user.Id == userId && user.Role == UserRole.Admin)))
            .OrderByDescending(notification => notification.CreatedAt)
            .ToListAsync(cancellationToken);
    }

    public async Task<bool> MarkReadAsync(int notificationId, int userId, CancellationToken cancellationToken)
    {
        var notification = await dbContext.Notifications.IgnoreQueryFilters().SingleOrDefaultAsync(
            item => item.Id == notificationId && item.RecipientId == userId
                && (item.Ticket.AssigneeId == userId
                    || dbContext.Users.Any(user => user.Id == userId && user.Role == UserRole.Admin)),
            cancellationToken);

        if (notification is null)
        {
            return false;
        }

        notification.MarkRead();
        await dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }
}