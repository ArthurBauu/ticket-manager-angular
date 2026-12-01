using System.Security.Claims;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using TicketManager.Api;
using TicketManager.Application.Abstractions;
using TicketManager.Domain.Users;
using TicketManager.Infrastructure.Security;

namespace TicketManager.Tests;

public sealed class CurrentUserJwtBearerEventsTests
{
    // Vérifie qu'un jeton reste accepté lorsque son rôle correspond au rôle actuel en base.
    [Theory]
    [InlineData("admin", UserRole.Admin)]
    [InlineData("user", UserRole.User)]
    public async Task TokenWithCurrentRoleIsAccepted(string tokenRole, UserRole currentRole)
    {
        var context = CreateContext("7", tokenRole);
        var events = new CurrentUserJwtBearerEvents(new TestUserRepository(CreateUser(currentRole)));

        await events.TokenValidated(context);

        Assert.Null(context.Result?.Failure);
    }

    // Vérifie qu'un changement de rôle invalide l'ancien jeton, notamment après retrait des droits admin.
    [Theory]
    [InlineData("admin", UserRole.User)]
    [InlineData("user", UserRole.Admin)]
    public async Task TokenWithOutdatedRoleIsRejected(string tokenRole, UserRole currentRole)
    {
        var context = CreateContext("7", tokenRole);
        var events = new CurrentUserJwtBearerEvents(new TestUserRepository(CreateUser(currentRole)));

        await events.TokenValidated(context);

        Assert.NotNull(context.Result?.Failure);
    }

    // Vérifie qu'un compte supprimé ne peut plus utiliser un jeton encore valide.
    [Fact]
    public async Task TokenForDeletedUserIsRejected()
    {
        var context = CreateContext("7", "admin");
        var events = new CurrentUserJwtBearerEvents(new TestUserRepository(null));

        await events.TokenValidated(context);

        Assert.NotNull(context.Result?.Failure);
    }

    // Vérifie qu'un jeton sans identifiant valide ou sans rôle est rejeté.
    [Theory]
    [InlineData(null, "admin")]
    [InlineData("0", "admin")]
    [InlineData("7", null)]
    public async Task TokenWithInvalidClaimsIsRejected(string? userId, string? role)
    {
        var context = CreateContext(userId, role);
        var events = new CurrentUserJwtBearerEvents(new TestUserRepository(CreateUser(UserRole.Admin)));

        await events.TokenValidated(context);

        Assert.NotNull(context.Result?.Failure);
    }

    // Utilise un vrai jeton et le middleware HTTP pour vérifier le refus immédiat après retrait du rôle admin.
    [Fact]
    public async Task AdminRequestIsRejectedAfterRoleIsRemoved()
    {
        const string secret = "test-secret-with-at-least-32-bytes";
        var admin = CreateUser(UserRole.Admin);
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(admin, 7);
        var repository = new TestUserRepository(admin);
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton<IUserRepository>(repository);
        builder.Services.AddScoped<CurrentUserJwtBearerEvents>();
        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
        {
            options.EventsType = typeof(CurrentUserJwtBearerEvents);
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret)),
                ValidateIssuer = true,
                ValidIssuer = "TicketManager",
                ValidateAudience = true,
                ValidAudience = "TicketManager.Client",
                ValidateLifetime = true,
                RoleClaimType = ClaimTypes.Role,
            };
        });
        builder.Services.AddAuthorization();
        await using var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapGet("/admin", () => Results.Ok()).RequireAuthorization(policy => policy.RequireRole("admin"));
        await app.StartAsync();

        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["JWT_SECRET"] = secret }).Build();
        var token = new JwtTokenGenerator(config).Create(admin);
        using var client = new HttpClient { BaseAddress = new Uri(address) };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var before = await client.GetAsync("/admin");
        Assert.Equal(HttpStatusCode.OK, before.StatusCode);

        repository.User = CreateUser(UserRole.User);
        using var after = await client.GetAsync("/admin");
        Assert.Equal(HttpStatusCode.Unauthorized, after.StatusCode);
    }

    private static TokenValidatedContext CreateContext(string? userId, string? role)
    {
        var claims = new List<Claim>();
        if (userId is not null)
        {
            claims.Add(new Claim(ClaimTypes.NameIdentifier, userId));
        }

        if (role is not null)
        {
            claims.Add(new Claim(ClaimTypes.Role, role));
        }

        return new TokenValidatedContext(
            new DefaultHttpContext(),
            new AuthenticationScheme(JwtBearerDefaults.AuthenticationScheme, null, typeof(JwtBearerHandler)),
            new JwtBearerOptions())
        {
            Principal = new ClaimsPrincipal(new ClaimsIdentity(claims, JwtBearerDefaults.AuthenticationScheme)),
        };
    }

    private static User CreateUser(UserRole role) => User.Create("Test user", "user@example.test", "hash", role);

    private sealed class TestUserRepository(User? user) : IUserRepository
    {
        public User? User { get; set; } = user;

        public Task<User?> FindByIdAsync(int id, CancellationToken cancellationToken) => Task.FromResult(User);

        public Task<User?> FindByEmailAsync(string email, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> UsernameOrEmailExistsAsync(string username, string email, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<User> AddAsync(User newUser, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<User>> ListAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task DeleteAsync(int userId, int actorId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task UpdateRoleAsync(int userId, UserRole role, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
