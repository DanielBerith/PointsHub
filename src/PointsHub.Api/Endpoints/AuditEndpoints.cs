using PointsHub.Application.Audit;

namespace PointsHub.Api.Endpoints;

public static class AuditEndpoints
{
    public static IEndpointRouteBuilder MapAuditEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGroup("/api/audit")
            .WithTags("Audit")
            .MapGet("/", ([AsParameters] AuditQuery query, AuditService service, CancellationToken ct) =>
                service.ListAsync(query, ct));

        return app;
    }
}
