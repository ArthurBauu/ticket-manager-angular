namespace TicketManager.Domain.Users;

// ici on a les regles du domain pour les users


public sealed class User
{
    private User()
    {
        Username = string.Empty;
        Email = string.Empty;
        PasswordHash = null;
    }

    private User(string username, string email, string passwordHash, UserRole role, DateTimeOffset createdAt)
    {
        Username = username;
        Email = email;
        PasswordHash = passwordHash;
        Role = role;
        CreatedAt = createdAt;
    }

    public int Id { get; private set; }

    public string Username { get; private set; }

    public string Email { get; private set; }

    public string? PasswordHash { get; private set; }

    public UserRole Role { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public bool CanBeAssigned() => Role != UserRole.User
        && !string.Equals(Username, "triage-check", StringComparison.OrdinalIgnoreCase);

    public static User Create(
        string username,
        string email,
        string passwordHash,
        UserRole role = UserRole.User,
        DateTimeOffset? createdAt = null)
    {
        var normalizedUsername = username.Trim();
        var normalizedEmail = email.Trim().ToLowerInvariant();

        if (normalizedUsername.Length is < 3 or > 50)
        {
            throw new ArgumentException("Le nom d'utilisateur doit contenir entre 3 et 50 caractères.", nameof(username));
        }

        if (normalizedEmail.Length is < 3 or > 255 || !normalizedEmail.Contains('@'))
        {
            throw new ArgumentException("Une adresse e-mail valide est requise.", nameof(email));
        }

        if (string.IsNullOrWhiteSpace(passwordHash))
        {
            throw new ArgumentException("Un hachage de mot de passe est requis.", nameof(passwordHash));
        }

        if (!Enum.IsDefined(role))
        {
            throw new ArgumentOutOfRangeException(nameof(role));
        }

        return new User(normalizedUsername, normalizedEmail, passwordHash, role, createdAt ?? DateTimeOffset.UtcNow);
    }
}