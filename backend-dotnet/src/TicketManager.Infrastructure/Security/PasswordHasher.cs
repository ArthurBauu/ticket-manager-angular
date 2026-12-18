using TicketManager.Application.Abstractions;

namespace TicketManager.Infrastructure.Security;

// Adaptateur sortant : hachage et vérification des mots de passe avec BCrypt.
public sealed class PasswordHasher : IPasswordHasher
{
    public string Hash(string password)
    {
        return BCrypt.Net.BCrypt.HashPassword(password, workFactor: 12);
    }

    public bool Verify(string password, string passwordHash)
    {
        return BCrypt.Net.BCrypt.Verify(password, passwordHash);
    }
}