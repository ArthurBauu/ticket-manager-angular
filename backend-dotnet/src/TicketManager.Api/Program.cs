using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using TicketManager.Api;
using TicketManager.Application.Common;
using TicketManager.Application.Contracts;
using TicketManager.Application.Services;
using TicketManager.Domain.Notifications;
using TicketManager.Domain.Tickets;
using TicketManager.Domain.Users;
using TicketManager.Infrastructure;

var builder = WebApplication.CreateBuilder(args);
var jwtSecret = builder.Configuration["JWT_SECRET"] ?? builder.Configuration["Jwt:Secret"];

if (string.IsNullOrWhiteSpace(jwtSecret) || Encoding.UTF8.GetByteCount(jwtSecret) < 32)
{
    throw new InvalidOperationException("JWT_SECRET must be configured with at least 32 bytes.");
}

var jwtIssuer = builder.Configuration["Jwt:Issuer"] ?? "TicketManager";
var jwtAudience = builder.Configuration["Jwt:Audience"] ?? "TicketManager.Client";

builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddScoped<CurrentUserJwtBearerEvents>();
builder.Services.AddOpenApi();
builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
    policy.WithOrigins(builder.Configuration["FRONTEND_ORIGIN"] ?? "http://localhost:4200")
        .AllowAnyHeader()
        .AllowAnyMethod()));
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.EventsType = typeof(CurrentUserJwtBearerEvents);
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSecret)),
            ValidateIssuer = true,
            ValidIssuer = jwtIssuer,
            ValidateAudience = true,
            ValidAudience = jwtAudience,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30),
            NameClaimType = ClaimTypes.Name,
            RoleClaimType = ClaimTypes.Role,
        };
    });
builder.Services.AddAuthorization();

var app = builder.Build();

app.Use(async (context, next) =>
{
    try
    {
        await next();
    }
    catch (AppException exception)
    {
        context.Response.StatusCode = exception.StatusCode;
        await context.Response.WriteAsJsonAsync(new { message = exception.Message, errors = exception.Errors });
    }
    catch (Exception exception)
    {
        app.Logger.LogError(exception, "Unhandled request error");
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await context.Response.WriteAsJsonAsync(new { message = "Une erreur inattendue s'est produite" });
    }
});

app.UseCors();
app.UseAuthentication();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapGet("/", () => Results.Ok(new { service = "Ticket Manager API", status = "ok" }));

var auth = app.MapGroup("/api/auth");
auth.MapPost("/register", async (RegisterRequest request, AuthService service, CancellationToken cancellationToken) =>
{
    var result = await service.RegisterAsync(new RegisterCommand(request.Username, request.Email, request.Password), cancellationToken);
    return Results.Created("/api/auth/me", result);
});
auth.MapPost("/login", async (LoginRequest request, AuthService service, CancellationToken cancellationToken) =>
{
    var result = await service.LoginAsync(new LoginCommand(request.Email, request.Password), cancellationToken);
    return Results.Ok(result);
});
auth.MapGet("/me", async (ClaimsPrincipal principal, AuthService service, CancellationToken cancellationToken) =>
{
    var profile = await service.GetCurrentUserAsync(GetUserId(principal), cancellationToken);
    return Results.Ok(new { user = profile });
}).RequireAuthorization();

app.MapGet("/api/users", async (AuthService service, CancellationToken cancellationToken) =>
    Results.Ok(await service.ListUsersAsync(cancellationToken)))
    .RequireAuthorization();

app.MapGet("/api/admin/users", async (AuthService authService, TicketService ticketService, CancellationToken cancellationToken) =>
{
    var users = await authService.ListUsersForAdminAsync(cancellationToken);
    var tickets = await ticketService.ListAsync(cancellationToken);
    return Results.Ok(users.Select(user => new
    {
        user.Id,
        user.Username,
        user.Email,
        user.Role,
        created_at = user.CreatedAt,
        ticket_count = tickets.Count(ticket => ticket.CreatedById == user.Id),
    }));
}).RequireAuthorization(policy => policy.RequireRole("admin"));

app.MapPatch("/api/admin/users/{id:int}/role", async (int id, RoleRequest request, ClaimsPrincipal principal, AuthService service, CancellationToken cancellationToken) =>
    Results.Ok(await service.ChangeRoleAsync(id, GetUserId(principal), request.Role, cancellationToken)))
    .RequireAuthorization(policy => policy.RequireRole("admin"));

app.MapDelete("/api/admin/users/{id:int}", async (int id, ClaimsPrincipal principal, AuthService service, CancellationToken cancellationToken) =>
{
    await service.DeleteUserAsync(id, GetUserId(principal), cancellationToken);
    return Results.NoContent();
}).RequireAuthorization(policy => policy.RequireRole("admin"));

app.MapGet("/api/admin/deleted-tickets", async (TicketService service, CancellationToken cancellationToken) =>
{
    var tickets = await service.ListDeletedAsync(cancellationToken);
    return Results.Ok(tickets.Select(ToResponse));
}).RequireAuthorization(policy => policy.RequireRole("admin"));

app.MapGet("/api/admin/tickets/{id:int}/history", async (int id, TicketService service, CancellationToken cancellationToken) =>
{
    var history = await service.ListHistoryAsync(id, cancellationToken);
    return Results.Ok(history.Select(entry => new
    {
        entry.Id,
        occurred_at = entry.OccurredAt,
        actor_id = entry.ActorId,
        actor_username = entry.ActorUsername,
        entry.Action,
        changes = JsonSerializer.Deserialize<JsonElement>(entry.Changes),
    }));
}).RequireAuthorization(policy => policy.RequireRole("admin"));

var ticketsApi = app.MapGroup("/api/tickets");
ticketsApi.MapGet("/", async (TicketService service, CancellationToken cancellationToken) =>
{
    var tickets = await service.ListAsync(cancellationToken);
    return Results.Ok(tickets.Select(ToResponse));
}).RequireAuthorization();
ticketsApi.MapGet("/{id:int}", async (int id, TicketService service, CancellationToken cancellationToken) =>
    Results.Ok(ToResponse(await service.GetByIdAsync(id, cancellationToken))))
    .RequireAuthorization();
ticketsApi.MapGet("/{id:int}/screenshot", async (int id, ClaimsPrincipal principal, TicketService service, HttpContext context, CancellationToken cancellationToken) =>
{
    var screenshot = await service.GetScreenshotAsync(id, principal.IsInRole("admin"), cancellationToken);
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    return Results.File(screenshot.Data, screenshot.ContentType);
}).RequireAuthorization();
ticketsApi.MapPost("/", async (TicketWriteRequest request, ClaimsPrincipal principal, TicketService service, CancellationToken cancellationToken) =>
{
    ValidateTicketFields(request.AdditionalData);
    var ticket = await service.CreateAsync(
        new CreateTicketCommand(request.Title, request.Description, ParseStatus(request.Status), ParsePriority(request.Priority), request.UserId, ParseScreenshot(request.Screenshot)),
        GetUserId(principal),
        GetRole(principal),
        cancellationToken);

    return Results.Created($"/api/tickets/{ticket.Id}", ToResponse(ticket));
}).RequireAuthorization();
ticketsApi.MapPatch("/{id:int}", async (int id, TicketUpdateRequest request, ClaimsPrincipal principal, TicketService service, CancellationToken cancellationToken) =>
{
    ValidateTicketFields(request.AdditionalData, allowScreenshot: true);
    var hasUserId = request.AdditionalData?.ContainsKey("user_id") == true;
    var hasScreenshot = request.AdditionalData?.ContainsKey("screenshot") == true;
    int? userId = null;
    byte[]? screenshot = null;

    if (hasUserId && request.AdditionalData!["user_id"].ValueKind != JsonValueKind.Null)
    {
        var userIdElement = request.AdditionalData["user_id"];

        if (userIdElement.ValueKind != JsonValueKind.Number || !userIdElement.TryGetInt32(out var parsedUserId))
        {
            throw new AppException(422, "user_id doit être un entier ou null", new Dictionary<string, string>
            {
                ["user_id"] = "user_id doit être un entier ou null",
            });
        }

        userId = parsedUserId;
    }

    if (hasScreenshot)
    {
        var element = request.AdditionalData!["screenshot"];
        if (element.ValueKind != JsonValueKind.Null)
        {
            if (element.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(element.GetString()))
            {
                throw new AppException(422, "La capture d'écran est invalide", new Dictionary<string, string>
                {
                    ["screenshot"] = "La capture d'écran est invalide",
                });
            }

            screenshot = ParseScreenshot(element.GetString());
        }
    }

    var ticket = await service.UpdateAsync(
        id,
        new UpdateTicketCommand(request.Title, request.Description, ParseStatus(request.Status), ParsePriority(request.Priority), hasUserId, userId, hasScreenshot, screenshot),
        GetUserId(principal),
        GetRole(principal),
        cancellationToken);

    return Results.Ok(ToResponse(ticket));
}).RequireAuthorization();
ticketsApi.MapDelete("/{id:int}", async (int id, ClaimsPrincipal principal, TicketService service, CancellationToken cancellationToken) =>
{
    await service.DeleteAsync(id, GetUserId(principal), principal.IsInRole("admin"), cancellationToken);
    return Results.NoContent();
}).RequireAuthorization();

var notificationsApi = app.MapGroup("/api/notifications").RequireAuthorization();
notificationsApi.MapGet("/", async (
    ClaimsPrincipal principal,
    TicketNotificationService service,
    CancellationToken cancellationToken) =>
{
    var notifications = await service.ListForUserAsync(GetUserId(principal), cancellationToken);
    return Results.Ok(notifications.Select(ToNotificationResponse));
});
notificationsApi.MapPatch("/{id:int}/read", async (
    int id,
    ClaimsPrincipal principal,
    TicketNotificationService service,
    CancellationToken cancellationToken) =>
{
    await service.MarkReadAsync(id, GetUserId(principal), cancellationToken);
    return Results.NoContent();
});

app.Run();

static UserRole GetRole(ClaimsPrincipal principal)
{
    return Enum.TryParse<UserRole>(principal.FindFirstValue(ClaimTypes.Role), true, out var role)
        ? role
        : throw new AppException(401, "Jeton invalide ou expiré");
}

static byte[]? ParseScreenshot(string? value)
{
    if (string.IsNullOrWhiteSpace(value))
    {
        return null;
    }

    // Accepte une URL de données (data:image/png;base64,...) ou du base64 brut.
    var separator = value.IndexOf("base64,", StringComparison.Ordinal);
    var base64 = value.StartsWith("data:", StringComparison.Ordinal) && separator >= 0 ? value[(separator + 7)..] : value;

    // Borne la taille avant décodage pour ne pas allouer un tampon démesuré.
    if (base64.Length > TicketScreenshot.MaxBytes * 4 / 3 + 8)
    {
        throw new AppException(422, "La capture d'écran ne doit pas dépasser 2 Mo", new Dictionary<string, string>
        {
            ["screenshot"] = "La capture d'écran ne doit pas dépasser 2 Mo",
        });
    }

    try
    {
        return Convert.FromBase64String(base64);
    }
    catch (FormatException)
    {
        throw new AppException(422, "La capture d'écran est invalide", new Dictionary<string, string>
        {
            ["screenshot"] = "La capture d'écran est invalide",
        });
    }
}

static int GetUserId(ClaimsPrincipal principal)
{
    var claim = principal.FindFirstValue(JwtRegisteredClaimNames.Sub)
        ?? principal.FindFirstValue(ClaimTypes.NameIdentifier);

    return int.TryParse(claim, out var userId) && userId > 0
        ? userId
        : throw new AppException(401, "Jeton invalide ou expiré");
}


// Structure ligne 408 
static void ValidateTicketFields(Dictionary<string, JsonElement>? additionalData, bool allowScreenshot = false)
{
    var errors = additionalData?
        .Where(field => field.Key != "user_id" && !(allowScreenshot && field.Key == "screenshot"))
        .ToDictionary(field => field.Key, _ => "Ce champ n'est pas autorisé");

    if (errors is { Count: > 0 })
    {
        throw new AppException(422, "La requête contient des champs non pris en charge", errors);
    }
}

static TicketStatus? ParseStatus(string? value)
{
    if (value is null)
    {
        return null;
    }

    return value.ToLowerInvariant() switch
    {
        "open" => TicketStatus.Open,
        "progress" => TicketStatus.InProgress,
        "closed" => TicketStatus.Closed,
        _ => throw new AppException(422, "Le statut est invalide", new Dictionary<string, string>
        {
            ["status"] = "Le statut doit être open, progress ou closed",
        }),
    };
}

static TicketPriority? ParsePriority(string? value)
{
    if (value is null)
    {
        return null;
    }

    return value.ToLowerInvariant() switch
    {
        "low" => TicketPriority.Low,
        "medium" => TicketPriority.Medium,
        "high" => TicketPriority.High,
        _ => throw new AppException(422, "La priorité est invalide", new Dictionary<string, string>
        {
            ["priority"] = "La priorité doit être low, medium ou high",
        }),
    };
}

static TicketResponse ToResponse(Ticket ticket)
{
    return new TicketResponse(
        ticket.Id,
        ticket.Title,
        ticket.Description,
        ticket.Status switch
        {
            TicketStatus.Open => "open",
            TicketStatus.InProgress => "progress",
            TicketStatus.Closed => "closed",
            _ => throw new InvalidOperationException("Unknown ticket status"),
        },
        ticket.Priority.ToString().ToLowerInvariant(),
        ticket.AssigneeId,
        ticket.CreatedById,
        ticket.CreatedAt,
        ticket.UpdatedAt,
        ticket.Assignee?.Username ?? ticket.AssigneeUsernameSnapshot,
        ticket.Creator?.Username ?? ticket.CreatorUsernameSnapshot,
        ticket.SuggestedPriority?.ToString().ToLowerInvariant(),
        ticket.Urgency?.ToString().ToLowerInvariant(),
        ticket.Category,
        ticket.TriageRationale,
        ticket.TriageConfidence,
        ticket.TriageState.ToString().ToLowerInvariant(),
        ticket.DeletedAt,
        ticket.DeletedById,
        ticket.DeletedBy?.Username ?? ticket.DeletedByUsernameSnapshot,
        ticket.ScreenshotContentType is not null);
}

    static NotificationResponse ToNotificationResponse(TicketNotification notification)
    {
        return new NotificationResponse(
        notification.Id,
        notification.TicketId,
        notification.Title,
        notification.Message,
        notification.CreatedAt,
        notification.ReadAt,
        notification.Ticket.DeletedAt is not null);
    }

public sealed record RegisterRequest(string? Username, string? Email, string? Password);

public sealed record LoginRequest(string? Email, string? Password);

public sealed record RoleRequest(string? Role);

public sealed class TicketWriteRequest
{
    public string? Title { get; init; }

    public string? Description { get; init; }

    public string? Status { get; init; }

    public string? Priority { get; init; }

    public string? Screenshot { get; init; }

    [JsonPropertyName("user_id")]
    public int? UserId { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? AdditionalData { get; set; }
}

public sealed class TicketUpdateRequest
{
    public string? Title { get; init; }

    public string? Description { get; init; }

    public string? Status { get; init; }

    public string? Priority { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? AdditionalData { get; set; }
}

public sealed record TicketResponse(
    int Id,
    string Title,
    string Description,
    string Status,
    string Priority,
    [property: JsonPropertyName("user_id")] int? UserId,
    [property: JsonPropertyName("created_by")] int? CreatedBy,
    [property: JsonPropertyName("created_at")] DateTimeOffset CreatedAt,
    [property: JsonPropertyName("updated_at")] DateTimeOffset UpdatedAt,
    [property: JsonPropertyName("assigned_username")] string? AssignedUsername,
    [property: JsonPropertyName("creator_username")] string? CreatorUsername,
    [property: JsonPropertyName("ai_suggested_priority")] string? SuggestedPriority,
    [property: JsonPropertyName("ai_urgency")] string? Urgency,
    [property: JsonPropertyName("ai_category")] string? Category,
    [property: JsonPropertyName("ai_rationale")] string? Rationale,
    [property: JsonPropertyName("ai_confidence")] decimal? Confidence,
    [property: JsonPropertyName("triage_state")] string TriageState,
    [property: JsonPropertyName("deleted_at")] DateTimeOffset? DeletedAt,
    [property: JsonPropertyName("deleted_by")] int? DeletedBy,
    [property: JsonPropertyName("deleted_by_username")] string? DeletedByUsername,
    [property: JsonPropertyName("has_screenshot")] bool HasScreenshot);

public sealed record NotificationResponse(
    int Id,
    [property: JsonPropertyName("ticket_id")] int TicketId,
    string Title,
    string Message,
    [property: JsonPropertyName("created_at")] DateTimeOffset CreatedAt,
    [property: JsonPropertyName("read_at")] DateTimeOffset? ReadAt,
    [property: JsonPropertyName("ticket_deleted")] bool TicketDeleted);
