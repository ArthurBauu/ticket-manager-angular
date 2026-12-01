using TicketManager.Application.Abstractions;
using TicketManager.Application.Common;
using TicketManager.Application.Contracts;
using TicketManager.Application.Services;
using TicketManager.Domain.Tickets;
using TicketManager.Domain.Notifications;
using TicketManager.Domain.Users;
using Microsoft.Extensions.Logging.Abstractions;

namespace TicketManager.Tests;

public sealed class TicketServiceTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("Court1")]
    [InlineData("sansmajuscule1")]
    [InlineData("SansChiffre")]
    public async Task RegistrationRejectsPasswordsWithoutRequiredCharacters(string? password)
    {
        var service = new AuthService(new MemoryUserRepository(), new UnusedPasswordHasher(), new UnusedTokenGenerator());

        var exception = await Assert.ThrowsAsync<AppException>(() => service.RegisterAsync(
            new RegisterCommand("nouveau", "nouveau@example.test", password), CancellationToken.None));

        Assert.Equal(422, exception.StatusCode);
        Assert.Contains("password", exception.Errors!.Keys);
    }

    [Theory]
    [InlineData("Abcdefg1")]
    [InlineData("élèveÉ١xx")]
    public async Task RegistrationAcceptsPasswordsWithUppercaseAndDigit(string password)
    {
        var service = new AuthService(new MemoryUserRepository(), new TestPasswordHasher(), new TestTokenGenerator());

        var result = await service.RegisterAsync(
            new RegisterCommand("nouveau", "nouveau@example.test", password), CancellationToken.None);

        Assert.Equal("nouveau", result.User.Username);
    }

    [Fact]
    public async Task LoginStillAcceptsExistingPasswordWithoutNewRequirements()
    {
        var service = new AuthService(new MemoryUserRepository(), new TestPasswordHasher(), new TestTokenGenerator());

        var result = await service.LoginAsync(new LoginCommand("creator@example.test", "ancienmdp"), CancellationToken.None);

        Assert.Equal("Creator", result.User.Username);
    }

    // Vérifie la normalisation du titre et les valeurs par défaut lors de la création sans tri IA.
    [Fact]
    public async Task CreateTrimsTitleAndUsesDefaultValues()
    {
        var service = CreateService();

        var ticket = await service.CreateAsync(
            new CreateTicketCommand("  Cannot sign in  ", null, null, null, null),
            7,
            UserRole.User,
            CancellationToken.None);

        Assert.Equal("Cannot sign in", ticket.Title);
        Assert.Equal(string.Empty, ticket.Description);
        Assert.Equal(TicketStatus.Open, ticket.Status);
        Assert.Equal(TicketPriority.Medium, ticket.Priority);
        Assert.Equal(7, ticket.CreatedById);
        Assert.Equal(TicketTriageState.Unavailable, ticket.TriageState);
    }

    // Simule un résultat IA et vérifie que ses suggestions sont enregistrées sans remplacer la priorité choisie.
    [Fact]
    public async Task CreateAppliesAnAvailableTriageSuggestion()
    {
        var triage = new TicketTriageResult(
            TicketPriority.High,
            TicketUrgency.Critical,
            "availability",
            "The service is reported down.",
            0.96m);
        var service = CreateService(triageResult: triage);

        var ticket = await service.CreateAsync(
            new CreateTicketCommand("Service outage", "The application is unavailable", null, null, null),
            7,
            UserRole.User,
            CancellationToken.None);

        Assert.Equal(TicketUrgency.Critical, ticket.Urgency);
        Assert.Equal(TicketPriority.High, ticket.SuggestedPriority);
        Assert.Equal(TicketPriority.Medium, ticket.Priority);
    }

    // Vérifie qu'une assignation à un utilisateur inexistant est rejetée avec une erreur 422.
    [Fact]
    public async Task CreateRejectsAnUnknownAssignee()
    {
        var service = CreateService();

        var exception = await Assert.ThrowsAsync<AppException>(() => service.CreateAsync(
            new CreateTicketCommand("Help", "Details", null, null, 999),
            7,
            UserRole.Dev,
            CancellationToken.None));

        Assert.Equal(422, exception.StatusCode);
        Assert.Contains("user_id", exception.Errors!.Keys);
    }

    // Vérifie que le compte de triage ne peut pas recevoir une nouvelle assignation.
    [Fact]
    public async Task CreateRejectsTriageAccountAsAssignee()
    {
        var exception = await Assert.ThrowsAsync<AppException>(() => CreateService().CreateAsync(
            new CreateTicketCommand("Help", "Details", null, null, 4), 7, UserRole.Dev, CancellationToken.None));

        Assert.Equal(422, exception.StatusCode);
        Assert.Contains("user_id", exception.Errors!.Keys);
    }

    // Vérifie qu'une assignation existante au compte de triage n'empêche pas de modifier le ticket.
    [Fact]
    public async Task ExistingTriageAssignmentCanBeKept()
    {
        var ticket = Ticket.Create("Original", "", TicketPriority.Medium, TicketStatus.Open, 4, 7);
        var updated = await CreateService(ticket).UpdateAsync(
            1, new UpdateTicketCommand("Changed", null, null, null, true, 4), 7, UserRole.User, CancellationToken.None);

        Assert.Equal("Changed", updated.Title);
        Assert.Equal(4, updated.AssigneeId);
    }

    [Fact]
    public async Task AdminCanEditClosedTicketIncludingAssignee()
    {
        var ticket = Ticket.Create("Original", "", TicketPriority.Medium, TicketStatus.Closed, 2, 7);
        await CreateService(ticket).UpdateAsync(
            1, new UpdateTicketCommand("Changed", "Updated", TicketStatus.Closed, TicketPriority.High, true, 1),
            8, UserRole.Admin, CancellationToken.None);
        Assert.Equal("Changed", ticket.Title);
        Assert.Equal("Updated", ticket.Description);
        Assert.Equal(TicketPriority.High, ticket.Priority);
        Assert.Equal(TicketStatus.Closed, ticket.Status);
        Assert.Equal(1, ticket.AssigneeId);
    }

    [Theory]
    [InlineData(TicketStatus.Open)]
    [InlineData(TicketStatus.InProgress)]
    public async Task OwnerCannotReopenClosedTicket(TicketStatus status)
    {
        var ticket = Ticket.Create("Original", "", TicketPriority.Medium, TicketStatus.Closed, null, 7);
        var exception = await Assert.ThrowsAsync<AppException>(() => CreateService(ticket).UpdateAsync(
            1, new UpdateTicketCommand("Changed", null, status, null, false, null), 7, UserRole.User, CancellationToken.None));

        Assert.Equal(403, exception.StatusCode);
        Assert.Equal(TicketStatus.Closed, ticket.Status);
        Assert.Equal("Original", ticket.Title);
    }

    [Theory]
    [InlineData(TicketStatus.Open)]
    [InlineData(TicketStatus.InProgress)]
    public async Task AdminCanReopenClosedTicket(TicketStatus status)
    {
        var ticket = Ticket.Create("Original", "", TicketPriority.Medium, TicketStatus.Closed, null, 7);
        var updated = await CreateService(ticket).UpdateAsync(
            1, new UpdateTicketCommand(null, null, status, null, false, null), 8, UserRole.Admin, CancellationToken.None);

        Assert.Equal(status, updated.Status);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(TicketStatus.Closed)]
    public async Task OwnerCannotEditClosedTicketWithoutReopening(TicketStatus? status)
    {
        var ticket = Ticket.Create("Original", "", TicketPriority.Medium, TicketStatus.Closed, null, 7);
        var exception = await Assert.ThrowsAsync<AppException>(() => CreateService(ticket).UpdateAsync(
            1, new UpdateTicketCommand("Changed", null, status, null, false, null), 7, UserRole.User, CancellationToken.None));

        Assert.Equal(403, exception.StatusCode);
        Assert.Equal("Original", ticket.Title);
        Assert.Equal(TicketStatus.Closed, ticket.Status);
    }

    // Vérifie que le compte de triage est absent de la liste des personnes assignables.
    [Fact]
    public async Task AssignableUsersExcludeTriageAccount()
    {
        var service = new AuthService(new MemoryUserRepository(), new UnusedPasswordHasher(), new UnusedTokenGenerator());

        var users = await service.ListUsersAsync(CancellationToken.None);

        Assert.DoesNotContain(users, user => user.Username.Equals("triage-check", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(users, user => user.Id == 2);
    }

    // Vérifie qu'un administrateur ne peut pas supprimer son propre compte.
    [Fact]
    public async Task AdminCannotDeleteOwnAccount()
    {
        var service = new AuthService(new MemoryUserRepository(), new UnusedPasswordHasher(), new UnusedTokenGenerator());
        var exception = await Assert.ThrowsAsync<AppException>(() => service.DeleteUserAsync(1, 1, CancellationToken.None));
        Assert.Equal(409, exception.StatusCode);
    }

    // Vérifie qu'un utilisateur non administrateur ne peut pas modifier le ticket d'un autre créateur.
    [Fact]
    public async Task OwnerCannotUpdateAnotherUsersTicket()
    {
        var service = CreateService(CreateTicket(createdById: 7));

        var exception = await Assert.ThrowsAsync<AppException>(() => service.UpdateAsync(
            1,
            new UpdateTicketCommand("Changed", null, null, null, false, null),
            8,
            UserRole.User,
            CancellationToken.None));

        Assert.Equal(403, exception.StatusCode);
    }

    [Theory]
    [InlineData(TicketStatus.Open, TicketStatus.InProgress)]
    [InlineData(TicketStatus.InProgress, TicketStatus.Open)]
    [InlineData(TicketStatus.Open, TicketStatus.Closed)]
    public async Task AssigneeCanChangeStatus(TicketStatus original, TicketStatus next)
    {
        var ticket = Ticket.Create("Original", "", TicketPriority.Medium, original, 2, 7);
        var result = await CreateService(ticket).UpdateAsync(
            1, new UpdateTicketCommand(null, null, next, null, false, null), 2, UserRole.Dev, CancellationToken.None);
        Assert.Equal(next, result.Status);
    }

    [Fact]
    public async Task AssigneeCannotReopenClosedTicket()
    {
        var ticket = Ticket.Create("Original", "", TicketPriority.Medium, TicketStatus.Closed, 2, 7);
        var exception = await Assert.ThrowsAsync<AppException>(() => CreateService(ticket).UpdateAsync(
            1, new UpdateTicketCommand(null, null, TicketStatus.Open, null, false, null), 2, UserRole.Dev, CancellationToken.None));
        Assert.Equal(403, exception.StatusCode);
        Assert.Equal(TicketStatus.Closed, ticket.Status);
    }

    [Theory]
    [InlineData("title")]
    [InlineData("description")]
    public async Task DevAssigneeCannotChangeContentAlongsideStatus(string field)
    {
        var ticket = Ticket.Create("Original", "Details", TicketPriority.Medium, TicketStatus.Open, 2, 7);
        var command = new UpdateTicketCommand(
            field == "title" ? "Changed" : null,
            field == "description" ? "Changed" : null,
            TicketStatus.Closed,
            null,
            false,
            null);
        var exception = await Assert.ThrowsAsync<AppException>(() => CreateService(ticket).UpdateAsync(
            1, command, 2, UserRole.Dev, CancellationToken.None));
        Assert.Equal(403, exception.StatusCode);
        Assert.Equal(TicketStatus.Open, ticket.Status);
        Assert.Equal("Original", ticket.Title);
    }

    [Fact]
    public async Task DevCanChangeStatusPriorityAndAssigneeOfAnotherUsersTicket()
    {
        var ticket = CreateTicket(createdById: 7);
        await CreateService(ticket).UpdateAsync(
            1, new UpdateTicketCommand(null, null, TicketStatus.InProgress, TicketPriority.High, true, 2),
            2, UserRole.Dev, CancellationToken.None);
        Assert.Equal(TicketStatus.InProgress, ticket.Status);
        Assert.Equal(TicketPriority.High, ticket.Priority);
        Assert.Equal(2, ticket.AssigneeId);
    }

    [Fact]
    public async Task DevCannotModifyClosedTicket()
    {
        var ticket = Ticket.Create("Original", "", TicketPriority.Medium, TicketStatus.Closed, null, 7);
        var exception = await Assert.ThrowsAsync<AppException>(() => CreateService(ticket).UpdateAsync(
            1, new UpdateTicketCommand(null, null, TicketStatus.Open, null, false, null), 2, UserRole.Dev, CancellationToken.None));
        Assert.Equal(403, exception.StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UserCannotChangeStatusOrAssigneeEvenOnOwnTicket(bool changeStatus)
    {
        var ticket = CreateTicket(createdById: 7);
        var command = changeStatus
            ? new UpdateTicketCommand(null, null, TicketStatus.InProgress, null, false, null)
            : new UpdateTicketCommand(null, null, null, null, true, 2);
        var exception = await Assert.ThrowsAsync<AppException>(() => CreateService(ticket).UpdateAsync(
            1, command, 7, UserRole.User, CancellationToken.None));
        Assert.Equal(403, exception.StatusCode);
        Assert.Equal(TicketStatus.Open, ticket.Status);
        Assert.Null(ticket.AssigneeId);
    }

    [Fact]
    public async Task UserCannotAssignOrSetStatusOnCreation()
    {
        var exception = await Assert.ThrowsAsync<AppException>(() => CreateService().CreateAsync(
            new CreateTicketCommand("Help", "Details", null, null, 2), 7, UserRole.User, CancellationToken.None));
        Assert.Equal(403, exception.StatusCode);
    }

    [Fact]
    public async Task UserCannotBeAssigned()
    {
        var exception = await Assert.ThrowsAsync<AppException>(() => CreateService().CreateAsync(
            new CreateTicketCommand("Help", "Details", null, null, 3), 8, UserRole.Admin, CancellationToken.None));
        Assert.Equal(422, exception.StatusCode);
    }

    [Fact]
    public async Task CreateStoresAScreenshotAndRejectsNonImages()
    {
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0 };
        var ticket = await CreateService().CreateAsync(
            new CreateTicketCommand("Help", null, null, null, null, png), 7, UserRole.User, CancellationToken.None);
        Assert.Equal("image/png", ticket.ScreenshotContentType);

        var exception = await Assert.ThrowsAsync<AppException>(() => CreateService().CreateAsync(
            new CreateTicketCommand("Help", null, null, null, null, "<script>"u8.ToArray()), 7, UserRole.User, CancellationToken.None));
        Assert.Equal(422, exception.StatusCode);
    }

    [Theory]
    [InlineData(UserRole.User, 7)]
    [InlineData(UserRole.Dev, 2)]
    [InlineData(UserRole.Admin, 1)]
    public async Task EditingScreenshotAddsReplacesAndRemovesIt(UserRole role, int actorId)
    {
        var ticket = CreateTicket(createdById: 7);
        var repository = new MemoryTicketRepository(ticket);
        var service = CreateService(ticket, repository: repository);
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        var jpeg = new byte[] { 0xFF, 0xD8, 0xFF, 0x00 };

        await service.UpdateAsync(1, new UpdateTicketCommand(null, null, null, null, false, null, true, png), actorId, role, CancellationToken.None);
        Assert.Equal("image/png", ticket.ScreenshotContentType);
        Assert.Equal(png, repository.Screenshot!.Data);

        await service.UpdateAsync(1, new UpdateTicketCommand(null, null, null, null, false, null, true, jpeg), actorId, role, CancellationToken.None);
        Assert.Equal("image/jpeg", ticket.ScreenshotContentType);
        Assert.Equal(jpeg, repository.Screenshot!.Data);

        await service.UpdateAsync(1, new UpdateTicketCommand(null, null, null, null, false, null, true, null), actorId, role, CancellationToken.None);
        Assert.Null(ticket.ScreenshotContentType);
        Assert.Null(repository.Screenshot);
        Assert.Equal(3, ticket.ScreenshotRevision);
    }

    [Theory]
    [InlineData(UserRole.User, 2, TicketStatus.Open)]
    [InlineData(UserRole.User, 7, TicketStatus.Closed)]
    [InlineData(UserRole.Dev, 2, TicketStatus.Closed)]
    public async Task EditingScreenshotRejectsUnauthorizedUsers(UserRole role, int actorId, TicketStatus status)
    {
        var ticket = Ticket.Create("Original", "", TicketPriority.Medium, status, null, 7);
        var exception = await Assert.ThrowsAsync<AppException>(() => CreateService(ticket).UpdateAsync(
            1, new UpdateTicketCommand(null, null, null, null, false, null, true, null), actorId, role, CancellationToken.None));

        Assert.Equal(403, exception.StatusCode);
        Assert.Equal(0, ticket.ScreenshotRevision);
    }

    [Fact]
    public async Task EditingScreenshotRejectsInvalidImagesWithoutChangingTicket()
    {
        var ticket = CreateTicket(createdById: 7);
        var exception = await Assert.ThrowsAsync<AppException>(() => CreateService(ticket).UpdateAsync(
            1, new UpdateTicketCommand("Changed", null, null, null, false, null, true, "<script>"u8.ToArray()), 7, UserRole.User, CancellationToken.None));

        Assert.Equal(422, exception.StatusCode);
        Assert.Contains("screenshot", exception.Errors!.Keys);
        Assert.Equal("Original", ticket.Title);
        Assert.Equal(0, ticket.ScreenshotRevision);
    }

    [Fact]
    public async Task AssigneeCannotDeleteAnotherUsersTicket()
    {
        var ticket = Ticket.Create("Original", "", TicketPriority.Medium, TicketStatus.Open, 2, 7);
        var exception = await Assert.ThrowsAsync<AppException>(() => CreateService(ticket).DeleteAsync(
            1, 2, false, CancellationToken.None));
        Assert.Equal(403, exception.StatusCode);
    }

    // Vérifie qu'un administrateur peut modifier le titre et fermer le ticket d'un autre utilisateur.
    [Fact]
    public async Task AdminCanUpdateAnotherUsersTicket()
    {
        var service = CreateService(CreateTicket(createdById: 7));

        var ticket = await service.UpdateAsync(
            1,
            new UpdateTicketCommand("Changed", null, TicketStatus.Closed, null, false, null),
            8,
            UserRole.Admin,
            CancellationToken.None);

        Assert.Equal("Changed", ticket.Title);
        Assert.Equal(TicketStatus.Closed, ticket.Status);
    }

    // Vérifie qu'un utilisateur ne peut pas supprimer le ticket d'un autre et que le dépôt ne le supprime pas.
    [Fact]
    public async Task OwnerCannotDeleteAnotherUsersTicket()
    {
        var repository = new MemoryTicketRepository(CreateTicket(createdById: 7));
        var users = new MemoryUserRepository();
        var notifications = new TicketNotificationService(
            new MemoryNotificationRepository(),
            users,
            NullLogger<TicketNotificationService>.Instance);
        var service = new TicketService(repository, users, new MemoryTriageProvider(), notifications);

        var exception = await Assert.ThrowsAsync<AppException>(() => service.DeleteAsync(
            1,
            8,
            false,
            CancellationToken.None));

        Assert.Equal(403, exception.StatusCode);
        Assert.False(repository.WasDeleted);
    }

    // Vérifie que le créateur ou un administrateur archive le ticket avec l'identité de la personne qui le supprime.
    [Theory]
    [InlineData(7, false, TicketStatus.Open)]
    [InlineData(7, false, TicketStatus.InProgress)]
    [InlineData(8, true, TicketStatus.Open)]
    [InlineData(8, true, TicketStatus.Closed)]
    public async Task OwnerOrAdminCanArchiveTicket(int actorId, bool isAdmin, TicketStatus status)
    {
        var ticket = Ticket.Create("Original", "", TicketPriority.Medium, status, null, 7);
        SetTicketId(ticket, 12);
        var repository = new MemoryTicketRepository(ticket);
        var users = new MemoryUserRepository();
        var notifications = new TicketNotificationService(
            new MemoryNotificationRepository(), users, NullLogger<TicketNotificationService>.Instance);
        var service = new TicketService(repository, users, new MemoryTriageProvider(), notifications);

        await service.DeleteAsync(12, actorId, isAdmin, CancellationToken.None);

        Assert.True(repository.WasDeleted);
        Assert.Equal(12, repository.DeletedTicketId);
        Assert.Equal(actorId, repository.DeletedById);
        Assert.Empty(await service.ListAsync(CancellationToken.None));
        Assert.Single(await service.ListDeletedAsync(CancellationToken.None));
        var exception = await Assert.ThrowsAsync<AppException>(() => service.GetByIdAsync(12, CancellationToken.None));
        Assert.Equal(404, exception.StatusCode);
    }

    [Fact]
    public async Task OwnerCannotArchiveClosedTicket()
    {
        var ticket = Ticket.Create("Original", "", TicketPriority.Medium, TicketStatus.Closed, null, 7);
        var repository = new MemoryTicketRepository(ticket);
        var users = new MemoryUserRepository();
        var service = new TicketService(repository, users, new MemoryTriageProvider(),
            new TicketNotificationService(new MemoryNotificationRepository(), users, NullLogger<TicketNotificationService>.Instance));

        var exception = await Assert.ThrowsAsync<AppException>(() => service.DeleteAsync(1, 7, false, CancellationToken.None));

        Assert.Equal(403, exception.StatusCode);
        Assert.False(repository.WasDeleted);
    }

    // Applique un résultat IA au ticket et vérifie que la priorité manuelle reste distincte de la suggestion.
    [Fact]
    public void TriageSuggestionDoesNotReplaceTheSelectedPriority()
    {
        var ticket = Ticket.Create("Urgent outage", "The service is down", TicketPriority.Medium, TicketStatus.Open, null, 7);

        ticket.ApplyTriage(new TicketTriageResult(
            TicketPriority.High,
            TicketUrgency.Critical,
            "availability",
            "The report describes a service outage.",
            0.94m));

        Assert.Equal(TicketPriority.Medium, ticket.Priority);
        Assert.Equal(TicketPriority.High, ticket.SuggestedPriority);
        Assert.Equal(TicketUrgency.Critical, ticket.Urgency);
        Assert.Equal(TicketTriageState.Completed, ticket.TriageState);
        Assert.Equal(0.94m, ticket.TriageConfidence);
    }

    // Vérifie que le domaine rejette un score de confiance IA supérieur à 1.
    [Fact]
    public void TriageRejectsConfidenceOutsideTheNormalizedRange()
    {
        var ticket = Ticket.Create("Help", "Details", TicketPriority.Low, TicketStatus.Open, null, 7);

        Assert.Throws<ArgumentOutOfRangeException>(() => ticket.ApplyTriage(new TicketTriageResult(
            TicketPriority.High,
            TicketUrgency.High,
            "account",
            "An account is locked.",
            1.1m)));
    }

    // Simule un ticket critique fiable et vérifie que seuls l'administrateur et l'assigné sont notifiés.
    [Fact]
    public async Task CriticalHighConfidenceTicketNotifiesAdminsAndAssigneeOnly()
    {
        var users = new MemoryUserRepository();
        var notifications = new MemoryNotificationRepository();
        var service = new TicketNotificationService(notifications, users, NullLogger<TicketNotificationService>.Instance);
        var ticket = Ticket.Create("Service outage", "The application is down", TicketPriority.Medium, TicketStatus.Open, 2, 3);
        SetTicketId(ticket, 12);
        ticket.ApplyTriage(new TicketTriageResult(
            TicketPriority.High,
            TicketUrgency.Critical,
            "availability",
            "The service is down.",
            0.9m));

        await service.NotifyIfCriticalAsync(ticket, CancellationToken.None);

        Assert.Equal(new[] { 1, 2 }, notifications.Items.Select(notification => notification.RecipientId).OrderBy(id => id).ToArray());
    }

    [Fact]
    public async Task CriticalTicketNotifiesOnlyNewAssigneeAfterAssignmentChanges()
    {
        var users = new MemoryUserRepository();
        var notifications = new MemoryNotificationRepository();
        var ticket = Ticket.Create("Panne", "", TicketPriority.Medium, TicketStatus.Open, null, 3);
        SetTicketId(ticket, 12);
        ticket.ApplyTriage(new TicketTriageResult(TicketPriority.High, TicketUrgency.Critical, "Panne", "Service indisponible.", 0.85m));
        var repository = new MemoryTicketRepository(ticket);
        var service = new TicketService(repository, users, new MemoryTriageProvider(),
            new TicketNotificationService(notifications, users, NullLogger<TicketNotificationService>.Instance));

        await service.UpdateAsync(12, new UpdateTicketCommand(null, null, null, null, true, 2), 2, UserRole.Dev, CancellationToken.None);
        await service.UpdateAsync(12, new UpdateTicketCommand(null, null, null, null, true, 2), 1, UserRole.Admin, CancellationToken.None);
        await service.UpdateAsync(12, new UpdateTicketCommand(null, null, null, null, true, null), 1, UserRole.Admin, CancellationToken.None);
        await service.UpdateAsync(12, new UpdateTicketCommand(null, null, null, null, true, 1), 1, UserRole.Admin, CancellationToken.None);

        Assert.Equal(new[] { 2, 1 }, repository.AssignmentNotifications.Select(notification => notification.RecipientId));
        Assert.All(repository.AssignmentNotifications, notification => Assert.Equal(12, notification.TicketId));
        Assert.Empty(notifications.Items);
    }

    [Theory]
    [InlineData(TicketUrgency.Critical, 0.84)]
    [InlineData(TicketUrgency.High, 0.99)]
    public async Task AssignmentDoesNotNotifyForNonCriticalOrLowConfidenceTriage(TicketUrgency urgency, double confidence)
    {
        var users = new MemoryUserRepository();
        var notifications = new MemoryNotificationRepository();
        var ticket = Ticket.Create("Panne", "", TicketPriority.Medium, TicketStatus.Open, null, 3);
        SetTicketId(ticket, 12);
        ticket.ApplyTriage(new TicketTriageResult(TicketPriority.High, urgency, "Panne", "Service indisponible.", (decimal)confidence));
        var repository = new MemoryTicketRepository(ticket);
        var service = new TicketService(repository, users, new MemoryTriageProvider(),
            new TicketNotificationService(notifications, users, NullLogger<TicketNotificationService>.Instance));

        await service.UpdateAsync(12, new UpdateTicketCommand(null, null, null, null, true, 2), 1, UserRole.Admin, CancellationToken.None);

        Assert.Empty(repository.AssignmentNotifications);
    }

    [Fact]
    public async Task RejectedAssignmentDoesNotNotify()
    {
        var users = new MemoryUserRepository();
        var notifications = new MemoryNotificationRepository();
        var ticket = Ticket.Create("Panne", "", TicketPriority.Medium, TicketStatus.Open, null, 3);
        SetTicketId(ticket, 12);
        ticket.ApplyTriage(new TicketTriageResult(TicketPriority.High, TicketUrgency.Critical, "Panne", "Service indisponible.", 0.9m));
        var repository = new MemoryTicketRepository(ticket);
        var service = new TicketService(repository, users, new MemoryTriageProvider(),
            new TicketNotificationService(notifications, users, NullLogger<TicketNotificationService>.Instance));

        await Assert.ThrowsAsync<AppException>(() => service.UpdateAsync(12,
            new UpdateTicketCommand(null, null, null, null, true, 2), 3, UserRole.User, CancellationToken.None));

        Assert.Empty(repository.AssignmentNotifications);
    }

    // Vérifie qu'un résultat critique à 84 % de confiance ne produit aucune notification.
    [Fact]
    public async Task CriticalTicketBelowConfidenceThresholdDoesNotNotify()
    {
        var users = new MemoryUserRepository();
        var notifications = new MemoryNotificationRepository();
        var service = new TicketNotificationService(notifications, users, NullLogger<TicketNotificationService>.Instance);
        var ticket = Ticket.Create("Possible outage", "Intermittent connection", TicketPriority.Medium, TicketStatus.Open, 2, 3);
        ticket.ApplyTriage(new TicketTriageResult(
            TicketPriority.High,
            TicketUrgency.Critical,
            "availability",
            "The report may describe an outage.",
            0.84m));

        await service.NotifyIfCriticalAsync(ticket, CancellationToken.None);

        Assert.Empty(notifications.Items);
    }

    // Simule une erreur de stockage des notifications et vérifie qu'elle ne remonte pas à l'appelant.
    [Fact]
    public async Task NotificationStorageFailureDoesNotThrow()
    {
        var users = new MemoryUserRepository();
        var notifications = new MemoryNotificationRepository(throwOnAdd: true);
        var service = new TicketNotificationService(notifications, users, NullLogger<TicketNotificationService>.Instance);
        var ticket = Ticket.Create("Service outage", "The application is down", TicketPriority.Medium, TicketStatus.Open, 2, 3);
        SetTicketId(ticket, 12);
        ticket.ApplyTriage(new TicketTriageResult(
            TicketPriority.High,
            TicketUrgency.Critical,
            "availability",
            "The service is down.",
            0.9m));

        await service.NotifyIfCriticalAsync(ticket, CancellationToken.None);
    }

    private static TicketService CreateService(Ticket? existingTicket = null, TicketTriageResult? triageResult = null, MemoryTicketRepository? repository = null)
    {
        var users = new MemoryUserRepository();
        return new TicketService(
            repository ?? new MemoryTicketRepository(existingTicket),
            users,
            new MemoryTriageProvider(triageResult),
            new TicketNotificationService(new MemoryNotificationRepository(), users, NullLogger<TicketNotificationService>.Instance));
    }

    private static Ticket CreateTicket(int createdById)
    {
        return Ticket.Create("Original", "Details", TicketPriority.Low, TicketStatus.Open, null, createdById);
    }

    private sealed class MemoryTicketRepository(Ticket? existingTicket = null) : ITicketRepository
    {
        public TicketScreenshot? Screenshot { get; private set; }

        public List<TicketNotification> AssignmentNotifications { get; } = [];

        public bool WasDeleted { get; private set; }

        public int? DeletedTicketId { get; private set; }

        public int? DeletedById { get; private set; }

        public Task<IReadOnlyList<Ticket>> ListAsync(CancellationToken cancellationToken)
        {
            IReadOnlyList<Ticket> tickets = existingTicket is null || WasDeleted ? [] : [existingTicket];
            return Task.FromResult(tickets);
        }

        public Task<IReadOnlyList<Ticket>> ListDeletedAsync(CancellationToken cancellationToken)
        {
            IReadOnlyList<Ticket> tickets = WasDeleted && existingTicket is not null ? [existingTicket] : [];
            return Task.FromResult(tickets);
        }

        public Task<Ticket?> FindByIdAsync(int id, CancellationToken cancellationToken)
        {
            return Task.FromResult(WasDeleted ? null : existingTicket);
        }

        public Task<Ticket> AddAsync(Ticket ticket, TicketScreenshot? screenshot, int actorId, CancellationToken cancellationToken)
        {
            SetTicketId(ticket, 12);
            return Task.FromResult(ticket);
        }

        public Task<TicketScreenshot?> FindScreenshotAsync(int ticketId, CancellationToken cancellationToken)
            => Task.FromResult(Screenshot);

        public Task SetScreenshotAsync(int ticketId, TicketScreenshot? screenshot, CancellationToken cancellationToken)
        {
            Screenshot = screenshot;
            return Task.CompletedTask;
        }

        public Task SaveChangesAsync(int? actorId, CancellationToken cancellationToken, TicketNotification? assignmentNotification = null)
        {
            if (assignmentNotification is not null)
            {
                AssignmentNotifications.Add(assignmentNotification);
            }
            return Task.CompletedTask;
        }

        public Task<bool> DeleteAsync(int ticketId, int actorId, bool isAdmin, CancellationToken cancellationToken)
        {
            WasDeleted = true;
            DeletedTicketId = ticketId;
            DeletedById = actorId;
            return Task.FromResult(true);
        }

        public Task<IReadOnlyList<TicketHistoryEntry>?> ListHistoryAsync(int ticketId, CancellationToken cancellationToken)
            => throw new NotSupportedException();
    }

    private sealed class MemoryUserRepository : IUserRepository
    {
        private readonly User[] existingUsers =
        {
            CreateUser(1, "Admin", "admin@example.test", UserRole.Admin),
            CreateUser(2, "Assignee", "assignee@example.test", UserRole.Dev),
            CreateUser(3, "Creator", "creator@example.test", UserRole.User),
            CreateUser(4, "Triage-Check", "triage@example.test", UserRole.User),
        };

        public Task<User?> FindByIdAsync(int id, CancellationToken cancellationToken)
        {
            return Task.FromResult(existingUsers.SingleOrDefault(user => user.Id == id));
        }

        public Task<User?> FindByEmailAsync(string email, CancellationToken cancellationToken)
        {
            return Task.FromResult(existingUsers.SingleOrDefault(user => user.Email == email));
        }

        public Task<bool> UsernameOrEmailExistsAsync(string username, string email, CancellationToken cancellationToken)
        {
            return Task.FromResult(false);
        }

        public Task<User> AddAsync(User user, CancellationToken cancellationToken)
        {
            return Task.FromResult(user);
        }

        public Task<IReadOnlyList<User>> ListAsync(CancellationToken cancellationToken)
        {
            IReadOnlyList<User> users = existingUsers;
            return Task.FromResult(users);
        }

        public Task DeleteAsync(int userId, int actorId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task UpdateRoleAsync(int userId, UserRole role, CancellationToken cancellationToken) => throw new NotSupportedException();

        private static User CreateUser(int id, string username, string email, UserRole role)
        {
            var user = User.Create(username, email, "hash", role);
            typeof(User).GetProperty(nameof(User.Id))!.SetValue(user, id);
            return user;
        }
    }

    private sealed class UnusedPasswordHasher : IPasswordHasher
    {
        public string Hash(string password) => throw new NotSupportedException();

        public bool Verify(string password, string passwordHash) => throw new NotSupportedException();
    }

    private sealed class TestPasswordHasher : IPasswordHasher
    {
        public string Hash(string password) => "hash";

        public bool Verify(string password, string passwordHash) => password == "ancienmdp" && passwordHash == "hash";
    }

    private sealed class TestTokenGenerator : ITokenGenerator
    {
        public string Create(User user) => "test-token";
    }

    private sealed class UnusedTokenGenerator : ITokenGenerator
    {
        public string Create(User user) => throw new NotSupportedException();
    }

    private sealed class MemoryTriageProvider(TicketTriageResult? result = null) : ITicketTriageProvider
    {
        public Task<TicketTriageResult?> ClassifyAsync(string title, string description, CancellationToken cancellationToken)
        {
            return Task.FromResult(result);
        }
    }

    private sealed class MemoryNotificationRepository : INotificationRepository
    {
        private readonly bool throwOnAdd;

        public MemoryNotificationRepository(bool throwOnAdd = false)
        {
            this.throwOnAdd = throwOnAdd;
        }

        public List<TicketNotification> Items { get; } = new List<TicketNotification>();

        public Task AddAsync(TicketNotification notification, CancellationToken cancellationToken)
        {
            if (throwOnAdd)
            {
                throw new InvalidOperationException("Notification storage is unavailable.");
            }

            Items.Add(notification);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<TicketNotification>> ListForUserAsync(int userId, CancellationToken cancellationToken)
        {
            IReadOnlyList<TicketNotification> items = Items.Where(notification => notification.RecipientId == userId).ToArray();
            return Task.FromResult(items);
        }

        public Task<bool> MarkReadAsync(int notificationId, int userId, CancellationToken cancellationToken)
        {
            var notification = Items.SingleOrDefault(item => item.Id == notificationId && item.RecipientId == userId);

            if (notification is null)
            {
                return Task.FromResult(false);
            }

            notification.MarkRead();
            return Task.FromResult(true);
        }
    }

    private static void SetTicketId(Ticket ticket, int id)
    {
        typeof(Ticket).GetProperty(nameof(Ticket.Id))!.SetValue(ticket, id);
    }
}