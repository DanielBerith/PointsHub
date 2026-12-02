using PointsHub.Application.Jobs;

namespace PointsHub.Api.Endpoints;

public static class JobEndpoints
{
    public static IEndpointRouteBuilder MapJobEndpoints(this IEndpointRouteBuilder app)
    {
        var runs = app.MapGroup("/api/jobs/daily-runs").WithTags("Daily job");

        runs.MapGet("/", ([AsParameters] DailyRunQuery query, DailyJobService service, CancellationToken ct) =>
            service.ListAsync(query, ct));

        runs.MapGet("/{id:int}", (int id, DailyJobService service, CancellationToken ct) =>
            service.GetAsync(id, ct));

        // Runs the job now, for example after correcting data; a run finds only what has become due since the last.
        runs.MapPost("/", async (DailyJobService service, CancellationToken ct) =>
        {
            var run = await service.RunAsync(ct);
            return TypedResults.Created($"/api/jobs/daily-runs/{run.Id}", run);
        });

        return app;
    }
}
