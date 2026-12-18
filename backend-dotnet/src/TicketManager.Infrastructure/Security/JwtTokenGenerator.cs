using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using TicketManager.Application.Abstractions;
using TicketManager.Domain.Users;

namespace TicketManager.Infrastructure.Security;

// Adaptateur sortant : création de jetons JWT pour les utilisateurs.
public sealed class JwtTokenGenerator : ITokenGenerator
{
    private readonly SigningCredentials credentials;
    private readonly string issuer;
    private readonly string audience;

    public JwtTokenGenerator(IConfiguration configuration)
    {
        var secret = configuration["JWT_SECRET"] ?? configuration["Jwt:Secret"];

        if (string.IsNullOrWhiteSpace(secret) || Encoding.UTF8.GetByteCount(secret) < 32)
        {
            throw new InvalidOperationException("JWT_SECRET must be configured with at least 32 bytes.");
        }

        issuer = configuration["Jwt:Issuer"] ?? "TicketManager";
        audience = configuration["Jwt:Audience"] ?? "TicketManager.Client";
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret));
        credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
    }

    public string Create(User user)
    {
        var claims = new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Name, user.Username),
            new Claim(ClaimTypes.Email, user.Email),
            new Claim(ClaimTypes.Role, user.Role.ToString().ToLowerInvariant()),
        };

        var token = new JwtSecurityToken(
            issuer,
            audience,
            claims,
            expires: DateTime.UtcNow.AddHours(1),
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}