using Microsoft.EntityFrameworkCore;
using TicketManager.Domain.Notifications;
using TicketManager.Domain.Tickets;
using TicketManager.Domain.Users;

namespace TicketManager.Infrastructure.Persistence;

public sealed class TicketManagerDbContext(DbContextOptions<TicketManagerDbContext> options) : DbContext(options)
{
    public DbSet<Ticket> Tickets => Set<Ticket>();

    public DbSet<User> Users => Set<User>();

    public DbSet<TicketNotification> Notifications => Set<TicketNotification>();

    public DbSet<TicketHistoryEntry> TicketHistory => Set<TicketHistoryEntry>();

    public DbSet<TicketScreenshot> TicketScreenshots => Set<TicketScreenshot>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var users = modelBuilder.Entity<User>();
        users.ToTable("users");
        users.HasKey(user => user.Id);
        users.Property(user => user.Id).HasColumnName("id").UseIdentityAlwaysColumn();
        users.Property(user => user.Username).HasColumnName("username").HasMaxLength(50).IsRequired();
        users.Property(user => user.Email).HasColumnName("email").HasMaxLength(255).IsRequired();
        users.Property(user => user.PasswordHash).HasColumnName("password_hash").HasColumnType("text").IsRequired(false);
        users.Property(user => user.Role)
            .HasColumnName("role")
            .HasConversion(role => role.ToString().ToLowerInvariant(), value => Enum.Parse<UserRole>(value, true));
        users.Property(user => user.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        users.HasIndex(user => user.Username).IsUnique();
        users.HasIndex(user => user.Email).IsUnique();

        var tickets = modelBuilder.Entity<Ticket>();
        tickets.ToTable("tickets");
        tickets.HasKey(ticket => ticket.Id);
        tickets.Property(ticket => ticket.Id).HasColumnName("id").UseIdentityAlwaysColumn();
        tickets.Property(ticket => ticket.Title).HasColumnName("title").HasMaxLength(120).IsRequired();
        tickets.Property(ticket => ticket.Description).HasColumnName("description").HasColumnType("text").IsRequired();
        tickets.Property(ticket => ticket.Status)
            .HasColumnName("status")
            .IsConcurrencyToken()
            .HasConversion(
                status => status == TicketStatus.InProgress ? "progress" : status.ToString().ToLowerInvariant(),
                value => value == "progress" ? TicketStatus.InProgress : Enum.Parse<TicketStatus>(value, true));
        tickets.Property(ticket => ticket.Priority)
            .HasColumnName("priority")
            .HasConversion(priority => priority.ToString().ToLowerInvariant(), value => Enum.Parse<TicketPriority>(value, true));
        tickets.Property(ticket => ticket.AssigneeId).HasColumnName("user_id").IsConcurrencyToken();
        tickets.Property(ticket => ticket.CreatedById).HasColumnName("created_by");
        tickets.Property(ticket => ticket.CreatorUsernameSnapshot).HasColumnName("creator_username_snapshot").HasMaxLength(50);
        tickets.Property(ticket => ticket.AssigneeUsernameSnapshot).HasColumnName("assignee_username_snapshot").HasMaxLength(50);
        tickets.Property(ticket => ticket.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        tickets.Property(ticket => ticket.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamptz");
        tickets.Property(ticket => ticket.DeletedAt).HasColumnName("deleted_at").HasColumnType("timestamptz").IsConcurrencyToken();
        tickets.Property(ticket => ticket.DeletedById).HasColumnName("deleted_by");
        tickets.Property(ticket => ticket.DeletedByUsernameSnapshot).HasColumnName("deleted_by_username_snapshot").HasMaxLength(50);
        tickets.Property(ticket => ticket.SuggestedPriority)
            .HasColumnName("ai_suggested_priority")
            .HasConversion(
                value => value == null ? null : value.Value.ToString().ToLowerInvariant(),
                value => value == null ? null : Enum.Parse<TicketPriority>(value, true));
        tickets.Property(ticket => ticket.Urgency)
            .HasColumnName("ai_urgency")
            .HasConversion(
                value => value == null ? null : value.Value.ToString().ToLowerInvariant(),
                value => value == null ? null : Enum.Parse<TicketUrgency>(value, true));
        tickets.Property(ticket => ticket.Category).HasColumnName("ai_category").HasMaxLength(80);
        tickets.Property(ticket => ticket.TriageRationale).HasColumnName("ai_rationale").HasColumnType("text");
        tickets.Property(ticket => ticket.TriageConfidence).HasColumnName("ai_confidence").HasPrecision(4, 3);
        tickets.Property(ticket => ticket.TriageState)
            .HasColumnName("triage_state")
            .HasConversion(
                state => state.ToString().ToLowerInvariant(),
                value => Enum.Parse<TicketTriageState>(value, true));
        tickets.Property(ticket => ticket.ScreenshotContentType).HasColumnName("screenshot_content_type").HasMaxLength(30);
        tickets.Property(ticket => ticket.ScreenshotRevision).HasColumnName("screenshot_revision").IsConcurrencyToken();
        tickets.HasOne(ticket => ticket.Assignee).WithMany().HasForeignKey(ticket => ticket.AssigneeId).OnDelete(DeleteBehavior.SetNull);
        tickets.HasOne(ticket => ticket.Creator).WithMany().HasForeignKey(ticket => ticket.CreatedById).OnDelete(DeleteBehavior.SetNull);
        tickets.HasOne(ticket => ticket.DeletedBy).WithMany().HasForeignKey(ticket => ticket.DeletedById).OnDelete(DeleteBehavior.SetNull);
        tickets.HasQueryFilter(ticket => ticket.DeletedAt == null);
        tickets.HasIndex(ticket => ticket.AssigneeId);
        tickets.HasIndex(ticket => ticket.CreatedById);

        var screenshots = modelBuilder.Entity<TicketScreenshot>();
        screenshots.ToTable("ticket_screenshots");
        screenshots.HasKey(screenshot => screenshot.TicketId);
        screenshots.Property(screenshot => screenshot.TicketId).HasColumnName("ticket_id").ValueGeneratedNever();
        screenshots.Property(screenshot => screenshot.ContentType).HasColumnName("content_type").HasMaxLength(30).IsRequired();
        screenshots.Property(screenshot => screenshot.Data).HasColumnName("data").HasColumnType("bytea").IsRequired();

        var history = modelBuilder.Entity<TicketHistoryEntry>();
        history.ToTable("ticket_history");
        history.HasKey(entry => entry.Id);
        history.Property(entry => entry.Id).HasColumnName("id").UseIdentityAlwaysColumn();
        history.Property(entry => entry.TicketId).HasColumnName("ticket_id");
        history.Property(entry => entry.OccurredAt).HasColumnName("occurred_at");
        history.Property(entry => entry.ActorId).HasColumnName("actor_id");
        history.Property(entry => entry.ActorUsername).HasColumnName("actor_username");
        history.Property(entry => entry.Action).HasColumnName("action");
        history.Property(entry => entry.Changes).HasColumnName("changes").HasColumnType("jsonb");

        var notifications = modelBuilder.Entity<TicketNotification>();
        notifications.ToTable("ticket_notifications");
        notifications.HasKey(notification => notification.Id);
        notifications.Property(notification => notification.Id).HasColumnName("id").UseIdentityAlwaysColumn();
        notifications.Property(notification => notification.RecipientId).HasColumnName("recipient_user_id");
        notifications.Property(notification => notification.TicketId).HasColumnName("ticket_id");
        notifications.Property(notification => notification.Title).HasColumnName("title").HasMaxLength(120).IsRequired();
        notifications.Property(notification => notification.Message).HasColumnName("message").HasMaxLength(1000).IsRequired();
        notifications.Property(notification => notification.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        notifications.Property(notification => notification.ReadAt).HasColumnName("read_at").HasColumnType("timestamptz");
        notifications.HasOne<User>().WithMany().HasForeignKey(notification => notification.RecipientId).OnDelete(DeleteBehavior.Cascade);
        notifications.HasOne(notification => notification.Ticket).WithMany().HasForeignKey(notification => notification.TicketId).OnDelete(DeleteBehavior.Cascade);
        notifications.HasIndex(notification => new { notification.RecipientId, notification.ReadAt, notification.CreatedAt });
    }
}