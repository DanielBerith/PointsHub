using PointsHub.Application.Jobs;
using PointsHub.Domain.Jobs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace PointsHub.Infrastructure.Jobs;

public sealed class DailyJobOptions
{
    public const string SectionName = "DailyJob";

    public bool Enabled { get; set; } = true;

    /// <summary>The time of day, in UTC, the job runs at.</summary>
    public TimeOnly RunAtUtc { get; set; } = new(2, 0);
}

/// <summary>
/// Runs the daily points job: on start-up if it has not run today, and then every day at <see cref="DailyJobOptions.RunAtUtc"/>.
/// A failed run is logged and tried again at the next start or the next day; a run finds everything that has
/// become due since the last one, so nothing is lost.
/// </summary>
public sealed partial class DailyPointsJob(
    IServiceScopeFactory scopeFactory,
    IOptions<DailyJobOptions> options,
    TimeProvider timeProvider,
    ILogger<DailyPointsJob> logger) : BackgroundService
{
    /// <summary>Runs the job once if it is due and returns the run, or null when it was not due or failed.</summary>
    public async Task<DailyRunDto?> RunIfDueAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var run = await scope.ServiceProvider.GetRequiredService<DailyJobService>().RunIfDueAsync(cancellationToken);
            if (run is not null)
            {
                LogRun(run.Summary);
            }

            return run;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogFailed(exception);
            return null;
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            LogDisabled();
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            await RunIfDueAsync(stoppingToken);
            try
            {
                var delay = DailySchedule.DelayUntilNext(timeProvider.GetUtcNow(), options.Value.RunAtUtc);
                await Task.Delay(delay, timeProvider, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Daily points job is disabled")]
    private partial void LogDisabled();

    [LoggerMessage(Level = LogLevel.Information, Message = "Daily points job: {Summary}")]
    private partial void LogRun(string summary);

    [LoggerMessage(Level = LogLevel.Error, Message = "Daily points job failed")]
    private partial void LogFailed(Exception exception);
}
