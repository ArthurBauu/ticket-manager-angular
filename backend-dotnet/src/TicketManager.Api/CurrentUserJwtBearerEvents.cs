using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using TicketManager.Application.Abstractions;

namespace TicketManager.Api;

public sealed class CurrentUserJwtBearerEvents(IUserRepository users) : JwtBearerEvents
{
    public override async Task TokenValidated(TokenValidatedContext context)
    {
        var principal = context.Principal;
        var userIdClaim = principal?.FindFirstValue(JwtRegisteredClaimNames.Sub)
            ?? principal?.FindFirstValue(ClaimTypes.NameIdentifier);
        var role = principal?.FindFirstValue(ClaimTypes.Role);

        if (!int.TryParse(userIdClaim, out var userId) || userId < 1 || role is null)
        {
            context.Fail("Invalid token claims.");
            return;
        }

        var user = await users.FindByIdAsync(userId, context.HttpContext.RequestAborted);

        if (user is null || role != user.Role.ToString().ToLowerInvariant())
        {
            context.Fail("User no longer exists or their role has changed.");
        }
    }
}
