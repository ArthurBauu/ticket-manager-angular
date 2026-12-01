using TicketManager.Application.Abstractions;
using TicketManager.Application.Common;
using TicketManager.Domain.Notifications;
using TicketManager.Domain.Tickets;
using TicketManager.Domain.Users;
using Microsoft.Extensions.Logging;

namespace TicketManager.Application.Services;

public sealed class TicketNotificationService(
    INotificationRepository notifications,
    IUserRepository users,
    ILogger<TicketNotificationService> logger)
{
    private const decimal CriticalConfidenceThreshold = 0.85m;

    public async Task NotifyIfCriticalAsync(Ticket ticket, CancellationToken cancellationToken)
    {
        if (!IsCritical(ticket))
        {
            return;
        }

        var recipients = (await users.ListAsync(cancellationToken))
            .Where(user => user.Role == UserRole.Admin || user.Id == ticket.AssigneeId)
            .DistinctBy(user => user.Id);

        foreach (var recipient in recipients)
        {
            await NotifyRecipientAsync(ticket, recipient.Id, cancellationToken);
        }
    }

    public TicketNotification? CreateAssignmentNotificationIfCritical(Ticket ticket)
    {
        return IsCritical(ticket) && ticket.AssigneeId is int assigneeId
            ? CreateNotification(ticket, assigneeId)
            : null;
    }

    private static bool IsCritical(Ticket ticket) =>
        ticket.TriageState == TicketTriageState.Completed
        && ticket.Urgency == TicketUrgency.Critical
        && ticket.TriageConfidence >= CriticalConfidenceThreshold;

    private async Task NotifyRecipientAsync(Ticket ticket, int recipientId, CancellationToken cancellationToken)
    {
        var notification = CreateNotification(ticket, recipientId);

        try
        {
            await notifications.AddAsync(notification, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Failed to create a critical ticket notification for user {UserId} and ticket {TicketId}", recipientId, ticket.Id);
        }
    }

    private static TicketNotification CreateNotification(Ticket ticket, int recipientId) =>
        TicketNotification.Create(
            recipientId,
            ticket.Id,
            $"Ticket critique n°{ticket.Id}",
            $"{ticket.Title}: {ticket.TriageRationale}");

    public Task<IReadOnlyList<TicketNotification>> ListForUserAsync(int userId, CancellationToken cancellationToken)
    {
        return notifications.ListForUserAsync(userId, cancellationToken);
    }

    public async Task MarkReadAsync(int notificationId, int userId, CancellationToken cancellationToken)
    {
        if (!await notifications.MarkReadAsync(notificationId, userId, cancellationToken))
        {
            throw new AppException(404, "Notification introuvable");
        }
    }
}