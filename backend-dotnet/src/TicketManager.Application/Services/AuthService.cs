using System.Text;
using System.Text.RegularExpressions;
using TicketManager.Application.Abstractions;
using TicketManager.Application.Common;
using TicketManager.Application.Contracts;
using TicketManager.Domain.Users;

namespace TicketManager.Application.Services;

public sealed partial class AuthService(
    IUserRepository users,
    IPasswordHasher passwordHasher,
    ITokenGenerator tokenGenerator)
{
    public async Task<AuthenticationResult> RegisterAsync(RegisterCommand command, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string>();
        var username = command.Username?.Trim() ?? string.Empty;
        var email = command.Email?.Trim().ToLowerInvariant() ?? string.Empty;

        if (username.Length is < 3 or > 50)
        {
            errors["username"] = "Le nom d'utilisateur doit contenir entre 3 et 50 caractères";
        }

        if (email.Length > 255 || !EmailPattern().IsMatch(email))
        {
            errors["email"] = "Une adresse e-mail valide est requise";
        }

        if (command.Password is null || command.Password.Length < 8 || !HasUppercaseAndDigit(command.Password))
        {
            errors["password"] = "Le mot de passe doit contenir au moins 8 caractères, une majuscule et un chiffre";
        }

        if (errors.Count > 0)
        {
            throw new AppException(422, "Les données du compte sont invalides", errors);
        }

        if (await users.UsernameOrEmailExistsAsync(username, email, cancellationToken))
        {
            throw new AppException(409, "Ce nom d'utilisateur ou cette adresse e-mail existe déjà");
        }

        var user = User.Create(username, email, passwordHasher.Hash(command.Password!));
        user = await users.AddAsync(user, cancellationToken); // Enregistrement du User crée dans la base de donnée
        return CreateResult(user);
    }

    public async Task<AuthenticationResult> LoginAsync(LoginCommand command, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(command.Email) || string.IsNullOrWhiteSpace(command.Password))
        {
            throw new AppException(422, "L'adresse e-mail et le mot de passe sont requis");
        }

        var user = await users.FindByEmailAsync(command.Email.Trim().ToLowerInvariant(), cancellationToken);

        if (user?.PasswordHash is null || !passwordHasher.Verify(command.Password, user.PasswordHash))
        {
            throw new AppException(401, "Adresse e-mail ou mot de passe incorrect");
        }

        return CreateResult(user);
    }

    public async Task<UserProfile> GetCurrentUserAsync(int id, CancellationToken cancellationToken)
    {
        var user = await users.FindByIdAsync(id, cancellationToken)
            ?? throw new AppException(404, "Utilisateur introuvable");

        return ToProfile(user);
    }

    public async Task<IReadOnlyList<PublicUser>> ListUsersAsync(CancellationToken cancellationToken)
    {
        var allUsers = await users.ListAsync(cancellationToken);
        return allUsers.Where(user => user.CanBeAssigned())
            .Select(user => new PublicUser(user.Id, user.Username)).ToArray();
    }

    public async Task<IReadOnlyList<UserProfile>> ListUsersForAdminAsync(CancellationToken cancellationToken)
    {
        var allUsers = await users.ListAsync(cancellationToken);
        return allUsers.Select(ToProfile).ToArray();
    }

    public Task DeleteUserAsync(int userId, int actorId, CancellationToken cancellationToken)
    {
        if (userId < 1)
        {
            throw new AppException(404, "Utilisateur introuvable");
        }

        if (userId == actorId)
        {
            throw new AppException(409, "Vous ne pouvez pas supprimer votre propre compte");
        }

        return users.DeleteAsync(userId, actorId, cancellationToken);
    }

    public async Task<UserProfile> ChangeRoleAsync(int userId, int actorId, string? role, CancellationToken cancellationToken)
    {
        if (!Enum.TryParse<UserRole>(role, true, out var newRole) || !Enum.IsDefined(newRole))
        {
            throw new AppException(422, "Le rôle doit être user, dev ou admin", new Dictionary<string, string>
            {
                ["role"] = "Le rôle doit être user, dev ou admin",
            });
        }

        if (userId == actorId)
        {
            throw new AppException(409, "Vous ne pouvez pas modifier votre propre rôle");
        }

        var user = await users.FindByIdAsync(userId, cancellationToken)
            ?? throw new AppException(404, "Utilisateur introuvable");

        await users.UpdateRoleAsync(userId, newRole, cancellationToken);
        return ToProfile(await users.FindByIdAsync(userId, cancellationToken) ?? user);
    }

    private AuthenticationResult CreateResult(User user)
    {
        return new AuthenticationResult(tokenGenerator.Create(user), ToProfile(user));
    }

    private static UserProfile ToProfile(User user)
    {
        return new UserProfile(user.Id, user.Username, user.Email, user.Role.ToString().ToLowerInvariant(), user.CreatedAt);
    }

    private static bool HasUppercaseAndDigit(string password)
    {
        var hasUppercase = false;
        var hasDigit = false;
        foreach (var character in password.EnumerateRunes())
        {
            hasUppercase |= Rune.IsUpper(character);
            hasDigit |= Rune.IsDigit(character);
        }

        return hasUppercase && hasDigit;
    }

    [GeneratedRegex("^[^\\s@]+@[^\\s@]+\\.[^\\s@]+$")]
    private static partial Regex EmailPattern();
}