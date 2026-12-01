namespace TicketManager.Application.Contracts;

public sealed record UserProfile(
	int Id,
	string Username,
	string Email,
	string Role,
	[property: System.Text.Json.Serialization.JsonPropertyName("created_at")] DateTimeOffset CreatedAt);

public sealed record AuthenticationResult(string Token, UserProfile User);

public sealed record PublicUser(int Id, string Username);

public sealed record RegisterCommand(string? Username, string? Email, string? Password);

public sealed record LoginCommand(string? Email, string? Password);