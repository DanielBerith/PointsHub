using PointsHub.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace PointsHub.Application.Common;

public static class QueryExtensions
{
    public static async Task<T> FindRequiredAsync<T>(
        this IQueryable<T> source,
        int id,
        string entityName,
        CancellationToken cancellationToken)
        where T : Entity =>
        await source.FirstOrDefaultAsync(e => e.Id == id, cancellationToken)
            ?? throw new NotFoundException(entityName, id);

    public static DateOnly Today(this TimeProvider timeProvider) =>
        DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);

    public static DateTimeOffset StartOfDayUtc(this DateOnly date) =>
        new(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
}
