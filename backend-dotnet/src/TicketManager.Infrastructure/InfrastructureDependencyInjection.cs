using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TicketManager.Application.Abstractions;
using TicketManager.Application.Services;
using TicketManager.Infrastructure.AI;
using TicketManager.Infrastructure.Persistence;
using TicketManager.Infrastructure.Security;

namespace TicketManager.Infrastructure;

public static class InfrastructureDependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Default") ?? BuildConnectionString(configuration);

        services.AddDbContext<TicketManagerDbContext>(options => options.UseNpgsql(connectionString));
        services.AddScoped<ITicketRepository, TicketRepository>();
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<INotificationRepository, NotificationRepository>();
        services.AddHttpClient<ITicketTriageProvider, OpenAiCompatibleTicketTriageProvider>(client =>
            client.Timeout = TimeSpan.FromSeconds(20));
        services.AddScoped<TicketService>();
        services.AddScoped<TicketNotificationService>();
        services.AddScoped<AuthService>();
        services.AddSingleton<IPasswordHasher, PasswordHasher>();
        services.AddSingleton<ITokenGenerator, JwtTokenGenerator>();

        return services;
    }

    private static string BuildConnectionString(IConfiguration configuration)
    {
        var password = configuration["PGPASSWORD"];

        if (string.IsNullOrWhiteSpace(password))
        {
            throw new InvalidOperationException("Configure ConnectionStrings:Default or PGPASSWORD.");
        }

        return new NpgsqlConnectionStringBuilder
        {
            Host = configuration["PGHOST"] ?? "localhost",
            Port = int.TryParse(configuration["PGPORT"], out var port) ? port : 5432,
            Database = configuration["PGDATABASE"] ?? "ticket_manager",
            Username = configuration["PGUSER"] ?? "ticket_manager_app",
            Password = password,
        }.ConnectionString;
    }
}