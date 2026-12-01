using TicketManager.Domain.Users;

namespace TicketManager.Domain.Tickets;

public sealed class Ticket
{
    private Ticket()
    {
        Title = string.Empty;
        Description = string.Empty;
    }

    private Ticket(
        string title,
        string description,
        TicketPriority priority,
        TicketStatus status,
        int? assigneeId,
        int createdById,
        DateTimeOffset createdAt,
        string? screenshotContentType)
    {
        Title = title;
        Description = description;
        Priority = priority;
        Status = status;
        AssigneeId = assigneeId;
        CreatedById = createdById;
        CreatedAt = createdAt;
        UpdatedAt = createdAt;
        TriageState = TicketTriageState.Pending;
        ScreenshotContentType = screenshotContentType;
    }

    public int Id { get; private set; }

    public string Title { get; private set; }

    public string Description { get; private set; }

    public TicketPriority Priority { get; private set; }

    public TicketStatus Status { get; private set; }

    public int? AssigneeId { get; private set; }

    public User? Assignee { get; private set; }

    public int? CreatedById { get; private set; }

    public User? Creator { get; private set; }

    public string? CreatorUsernameSnapshot { get; private set; }

    public string? AssigneeUsernameSnapshot { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public DateTimeOffset? DeletedAt { get; private set; }

    public int? DeletedById { get; private set; }

    public User? DeletedBy { get; private set; }

    public string? DeletedByUsernameSnapshot { get; private set; }

    public TicketPriority? SuggestedPriority { get; private set; }

    public TicketUrgency? Urgency { get; private set; }

    public string? Category { get; private set; }

    public string? TriageRationale { get; private set; }

    public decimal? TriageConfidence { get; private set; }

    public TicketTriageState TriageState { get; private set; }

    public string? ScreenshotContentType { get; private set; }

    public int ScreenshotRevision { get; private set; }

    public void SetScreenshot(TicketScreenshot? screenshot)
    {
        ScreenshotContentType = screenshot?.ContentType;
        ScreenshotRevision++;
    }

    public static Ticket Create(
        string title,
        string? description,
        TicketPriority priority,
        TicketStatus status,
        int? assigneeId,
        int createdById,
        DateTimeOffset? createdAt = null,
        TicketScreenshot? screenshot = null)
    {
        var normalizedTitle = title?.Trim();

        if (string.IsNullOrWhiteSpace(normalizedTitle))
        {
            throw new ArgumentException("Un titre de ticket est requis.", nameof(title));
        }

        if (normalizedTitle.Length > 120)
        {
            throw new ArgumentException("Le titre du ticket ne doit pas dépasser 120 caractères.", nameof(title));
        }

        var normalizedDescription = description?.Trim() ?? string.Empty;

        if (normalizedDescription.Length > 1000)
        {
            throw new ArgumentException("La description du ticket ne doit pas dépasser 1000 caractères.", nameof(description));
        }

        if (createdById < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(createdById));
        }

        if (assigneeId is < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(assigneeId));
        }

        if (!Enum.IsDefined(priority))
        {
            throw new ArgumentOutOfRangeException(nameof(priority));
        }

        if (!Enum.IsDefined(status))
        {
            throw new ArgumentOutOfRangeException(nameof(status));
        }

        return new Ticket(
            normalizedTitle,
            normalizedDescription,
            priority,
            status,
            assigneeId,
            createdById,
            createdAt ?? DateTimeOffset.UtcNow,
            screenshot?.ContentType);
    }

    public void Update(
        string? title,
        string? description,
        TicketPriority? priority,
        TicketStatus? status,
        bool updateAssignee,
        int? assigneeId)
    {
        if (title is not null)
        {
            var normalizedTitle = title.Trim();

            if (string.IsNullOrWhiteSpace(normalizedTitle) || normalizedTitle.Length > 120)
            {
                throw new ArgumentException("Le titre du ticket doit contenir de 1 à 120 caractères.", nameof(title));
            }

            Title = normalizedTitle;
        }

        if (description is not null)
        {
            var normalizedDescription = description.Trim();

            if (normalizedDescription.Length > 1000)
            {
                throw new ArgumentException("La description du ticket ne doit pas dépasser 1000 caractères.", nameof(description));
            }

            Description = normalizedDescription;
        }

        if (priority is not null)
        {
            if (!Enum.IsDefined(priority.Value))
            {
                throw new ArgumentOutOfRangeException(nameof(priority));
            }

            Priority = priority.Value;
        }

        if (status is not null)
        {
            if (!Enum.IsDefined(status.Value))
            {
                throw new ArgumentOutOfRangeException(nameof(status));
            }

            if (Status == TicketStatus.Closed && status.Value != TicketStatus.Closed && AssigneeId is null)
            {
                AssigneeUsernameSnapshot = null;
            }

            Status = status.Value;
        }

        if (updateAssignee)
        {
            if (assigneeId is < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(assigneeId));
            }

            if (assigneeId != AssigneeId)
            {
                AssigneeId = assigneeId;
                AssigneeUsernameSnapshot = null;
            }
        }

        UpdatedAt = DateTimeOffset.UtcNow;
    }

    public void ApplyTriage(TicketTriageResult result)
    {
        if (!Enum.IsDefined(result.SuggestedPriority))
        {
            throw new ArgumentOutOfRangeException(nameof(result), "La priorité suggérée est invalide.");
        }

        if (!Enum.IsDefined(result.Urgency))
        {
            throw new ArgumentOutOfRangeException(nameof(result), "L'urgence est invalide.");
        }

        var category = result.Category.Trim();
        var rationale = result.Rationale.Trim();

        if (category.Length is < 1 or > 80)
        {
            throw new ArgumentException("La catégorie doit contenir de 1 à 80 caractères.", nameof(result));
        }

        if (rationale.Length is < 1 or > 500)
        {
            throw new ArgumentException("La justification du tri doit contenir de 1 à 500 caractères.", nameof(result));
        }

        if (result.Confidence is < 0 or > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(result), "La confiance doit être comprise entre 0 et 1.");
        }

        SuggestedPriority = result.SuggestedPriority;
        Urgency = result.Urgency;
        Category = category;
        TriageRationale = rationale;
        TriageConfidence = result.Confidence;
        TriageState = TicketTriageState.Completed;
        UpdatedAt = DateTimeOffset.UtcNow;
    }

    public void MarkTriageUnavailable()
    {
        TriageState = TicketTriageState.Unavailable;
        UpdatedAt = DateTimeOffset.UtcNow;
    }
}