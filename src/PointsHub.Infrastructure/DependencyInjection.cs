using PointsHub.Application.Abstractions;
using PointsHub.Infrastructure.Events;
using PointsHub.Infrastructure.Jobs;
using PointsHub.Infrastructure.Persistence;
using PointsHub.Infrastructure.Seeding;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace PointsHub.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "PointsHub";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException($"Connection string '{ConnectionStringName}' is not configured.");

        services.Configure<DatabaseOptions>(configuration.GetSection(DatabaseOptions.SectionName));
        services.Configure<DailyJobOptions>(configuration.GetSection(DailyJobOptions.SectionName));
        services.AddDbContext<AppDbContext>(options => options.UseSqlite(connectionString));
        services.AddScoped<IAppDbContext>(provider => provider.GetRequiredService<AppDbContext>());
        services.AddScoped<IDomainEventDispatcher, DomainEventDispatcher>();
        services.TryAddScoped<ICurrentUser, SystemUser>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<DataSeeder>();
        services.AddSingleton<DailyPointsJob>();
        services.AddHostedService(provider => provider.GetRequiredService<DailyPointsJob>());
        return services;
    }
}
