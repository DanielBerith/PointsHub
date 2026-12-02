using PointsHub.Application.Abstractions;

namespace PointsHub.Application.Common;

/// <summary>
/// Runs an operation again from fresh data when another request saved the same records first. The
/// operation must load everything it changes, so the retry decides on what is now in the database.
/// </summary>
public static class ConcurrencyRetry
{
    public const int MaxAttempts = 5;

    public static async Task<T> RunAsync<T>(IAppDbContext db, Func<Task<T>> operation)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await operation();
            }
            catch (ConcurrencyConflictException) when (attempt < MaxAttempts)
            {
                db.DiscardChanges();
            }
        }
    }
}
