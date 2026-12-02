using PointsHub.Application.Abstractions;
using PointsHub.Domain.Common;
using PointsHub.Infrastructure.Seeding;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace PointsHub.Infrastructure.Persistence;

public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    public bool ApplyMigrations { get; set; } = true;

    public bool SeedSampleData { get; set; } = true;
}

public static class DatabaseInitializer
{
    public static async Task InitialiseDatabaseAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var options = scope.ServiceProvider.GetRequiredService<IOptions<DatabaseOptions>>().Value;

        if (options.ApplyMigrations)
        {
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync(cancellationToken);
        }

        if (options.SeedSampleData)
        {
            await scope.ServiceProvider.GetRequiredService<DataSeeder>().SeedAsync(cancellationToken);
        }
    }
}

/// <summary>Used by the dotnet-ef tool to create the context when adding migrations.</summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite("Data Source=pointshub.db")
            .Options;
        return new AppDbContext(options, TimeProvider.System, new SystemUser(), new NoDispatch());
    }

    private sealed class NoDispatch : IDomainEventDispatcher
    {
        public Task DispatchAsync(IReadOnlyCollection<IDomainEvent> domainEvents, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}

/// <summary>The actor recorded when no request user is available, for example during seeding.</summary>
public sealed class SystemUser : ICurrentUser
{
    public const string ActorName = "system";

    public string Name => ActorName;
}
