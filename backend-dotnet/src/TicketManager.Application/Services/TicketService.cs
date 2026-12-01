using TicketManager.Application.Abstractions;
using TicketManager.Application.Common;
using TicketManager.Application.Contracts;
using TicketManager.Domain.Tickets;
using TicketManager.Domain.Users;

namespace TicketManager.Application.Services;

public sealed class TicketService(
    ITicketRepository tickets,
    IUserRepository users,
    ITicketTriageProvider triageProvider,
    TicketNotificationService notificationService)
{
    public Task<IReadOnlyList<Ticket>> ListAsync(CancellationToken cancellationToken)
    {
        return tickets.ListAsync(cancellationToken);
    }

    public Task<IReadOnlyList<Ticket>> ListDeletedAsync(CancellationToken cancellationToken)
    {
        return tickets.ListDeletedAsync(cancellationToken);
    }

    public async Task<Ticket> GetByIdAsync(int id, CancellationToken cancellationToken)
    {
        return await tickets.FindByIdAsync(id, cancellationToken)
            ?? throw new AppException(404, "Ticket introuvable");
    }

    public async Task<TicketScreenshot> GetScreenshotAsync(int id, bool isAdmin, CancellationToken cancellationToken)
    {
        var ticket = await tickets.FindByIdAsync(id, cancellationToken);

        if (ticket is null && isAdmin)
        {
            ticket = (await tickets.ListDeletedAsync(cancellationToken)).FirstOrDefault(item => item.Id == id);
        }

        if (ticket?.ScreenshotContentType is null)
        {
            throw new AppException(404, "Capture d'écran introuvable");
        }

        return await tickets.FindScreenshotAsync(id, cancellationToken)
            ?? throw new AppException(404, "Capture d'écran introuvable");
    }

    public async Task<IReadOnlyList<TicketHistoryEntry>> ListHistoryAsync(int id, CancellationToken cancellationToken)
    {
        return await tickets.ListHistoryAsync(id, cancellationToken)
            ?? throw new AppException(404, "Ticket introuvable");
    }

    public async Task<Ticket> CreateAsync(
        CreateTicketCommand command,
        int creatorId,
        UserRole creatorRole,
        CancellationToken cancellationToken)
    {
        ValidateTitle(command.Title);

        if (creatorRole == UserRole.User && (command.AssigneeId is not null || command.Status is not null))
        {
            throw new AppException(403, "Seuls les développeurs et les administrateurs peuvent assigner un ticket ou définir son statut");
        }

        await ValidateAssigneeAsync(command.AssigneeId, cancellationToken);
        Ticket ticket;

        try
        {
            var screenshot = command.Screenshot is null ? null : TicketScreenshot.Create(command.Screenshot);
            ticket = Ticket.Create(
                command.Title!,
                command.Description,
                command.Priority ?? TicketPriority.Medium,
                command.Status ?? TicketStatus.Open,
                command.AssigneeId,
                creatorId,
                screenshot: screenshot);

            ticket = await tickets.AddAsync(ticket, screenshot, creatorId, cancellationToken);
        }
        catch (ArgumentException exception)
        {
            throw new AppException(422, exception.Message, command.Screenshot is not null && exception.ParamName == "data"
                ? new Dictionary<string, string> { ["screenshot"] = exception.Message }
                : null);
        }

        try
        {
            var triage = await triageProvider.ClassifyAsync(ticket.Title, ticket.Description, cancellationToken);

            if (triage is null)
            {
                ticket.MarkTriageUnavailable();
            }
            else
            {
                ticket.ApplyTriage(triage);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (ArgumentException)
        {
            ticket.MarkTriageUnavailable();
        }

        await tickets.SaveChangesAsync(null, cancellationToken);
        await notificationService.NotifyIfCriticalAsync(ticket, cancellationToken);
        return ticket;
    }

    public async Task<Ticket> UpdateAsync(
        int id,
        UpdateTicketCommand command,
        int actorId,
        UserRole actorRole,
        CancellationToken cancellationToken)
    {
        var ticket = await GetByIdAsync(id, cancellationToken);
        var isAdmin = actorRole == UserRole.Admin;
        var isCreator = ticket.CreatedById == actorId;
        var newAssignee = command.UpdateAssignee && command.AssigneeId is not null
            && command.AssigneeId != ticket.AssigneeId;
        var changesWorkflow = (command.Status is not null && command.Status != ticket.Status)
            || (command.UpdateAssignee && command.AssigneeId != ticket.AssigneeId);
        var changesContent = command.Title is not null || command.Description is not null;
        var changesPriority = command.Priority is not null && command.Priority != ticket.Priority;

        if (!isAdmin)
        {
            if (changesWorkflow && actorRole == UserRole.User)
            {
                throw new AppException(403, "Seuls les développeurs et les administrateurs peuvent changer le statut ou l'assignation");
            }

            if ((changesContent && !isCreator)
                || ((changesPriority || command.UpdateScreenshot) && !isCreator && actorRole != UserRole.Dev))
            {
                throw new AppException(403, "Vous ne pouvez pas modifier ces champs sur ce ticket");
            }
        }

        if (!isAdmin && ticket.Status == TicketStatus.Closed)
        {
            throw new AppException(403, "Seul un administrateur peut modifier ou remettre en traitement un ticket fermé");
        }

        if (command.Title is not null)
        {
            ValidateTitle(command.Title);
        }

        if (command.UpdateAssignee && command.AssigneeId != ticket.AssigneeId)
        {
            await ValidateAssigneeAsync(command.AssigneeId, cancellationToken);
        }

        TicketScreenshot? screenshot = null;
        try
        {
            if (command.UpdateScreenshot && command.Screenshot is not null)
            {
                screenshot = TicketScreenshot.Create(command.Screenshot);
            }
            ticket.Update(
                command.Title,
                command.Description,
                command.Priority,
                command.Status,
                command.UpdateAssignee,
                command.AssigneeId);
            if (command.UpdateScreenshot)
            {
                ticket.SetScreenshot(screenshot);
            }
        }
        catch (ArgumentException exception)
        {
            throw new AppException(422, exception.Message, exception.ParamName == "data"
                ? new Dictionary<string, string> { ["screenshot"] = exception.Message }
                : null);
        }

        if (command.UpdateScreenshot)
        {
            await tickets.SetScreenshotAsync(ticket.Id, screenshot, cancellationToken);
        }
        var assignmentNotification = newAssignee
            ? notificationService.CreateAssignmentNotificationIfCritical(ticket)
            : null;
        await tickets.SaveChangesAsync(actorId, cancellationToken, assignmentNotification);
        return ticket;
    }

    public async Task DeleteAsync(
        int id,
        int actorId,
        bool isAdmin,
        CancellationToken cancellationToken)
    {
        var ticket = await GetByIdAsync(id, cancellationToken);

        if (!isAdmin && ticket.CreatedById != actorId)
        {
            throw new AppException(403, "Vous ne pouvez pas supprimer le ticket d'un autre utilisateur");
        }

        if (!isAdmin && ticket.Status == TicketStatus.Closed)
        {
            throw new AppException(403, "Seul un administrateur peut supprimer un ticket fermé");
        }

        if (!await tickets.DeleteAsync(ticket.Id, actorId, isAdmin, cancellationToken))
        {
            throw new AppException(404, "Ticket introuvable");
        }
    }

    private async Task ValidateAssigneeAsync(int? assigneeId, CancellationToken cancellationToken)
    {
        if (assigneeId is null)
        {
            return;
        }

        var user = await users.FindByIdAsync(assigneeId.Value, cancellationToken);
        if (user is null || !user.CanBeAssigned())
        {
            throw new AppException(422, "L'utilisateur n'existe pas ou ne peut pas être assigné (seuls les développeurs et administrateurs le peuvent)", new Dictionary<string, string>
            {
                ["user_id"] = "L'utilisateur n'existe pas ou ne peut pas être assigné",
            });
        }
    }

    private static void ValidateTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            throw new AppException(422, "Un titre de ticket est requis", new Dictionary<string, string>
            {
                ["title"] = "Un titre de ticket est requis",
            });
        }

        if (title.Trim().Length > 120)
        {
            throw new AppException(422, "Le titre du ticket ne doit pas dépasser 120 caractères", new Dictionary<string, string>
            {
                ["title"] = "Le titre du ticket ne doit pas dépasser 120 caractères",
            });
        }
    }
}