using PointsHub.Application.Members;

namespace PointsHub.Api.Endpoints;

public static class MemberEndpoints
{
    public static IEndpointRouteBuilder MapMemberEndpoints(this IEndpointRouteBuilder app)
    {
        var members = app.MapGroup("/api/members").WithTags("Members");

        members.MapGet("/", ([AsParameters] MemberQuery query, MemberService service, CancellationToken ct) =>
            service.ListAsync(query, ct));

        members.MapGet("/{id:int}", (int id, MemberService service, CancellationToken ct) =>
            service.GetAsync(id, ct));

        members.MapPost("/", async (CreateMemberRequest request, MemberService service, CancellationToken ct) =>
        {
            var member = await service.CreateAsync(request, ct);
            return TypedResults.Created($"/api/members/{member.Id}", member);
        });

        members.MapPut("/{id:int}", (int id, RenameMemberRequest request, MemberService service, CancellationToken ct) =>
            service.RenameAsync(id, request, ct));

        members.MapPost("/{id:int}/suspend", (int id, MemberStatusRequest? request, MemberService service, CancellationToken ct) =>
            service.SuspendAsync(id, request, ct));

        members.MapPost("/{id:int}/reactivate", (int id, MemberService service, CancellationToken ct) =>
            service.ReactivateAsync(id, ct));

        members.MapPost("/{id:int}/close", (int id, MemberStatusRequest? request, MemberService service, CancellationToken ct) =>
            service.CloseAsync(id, request, ct));

        members.MapGet("/{id:int}/balance", (int id, MemberService service, CancellationToken ct) =>
            service.BalanceAsync(id, ct));

        members.MapGet("/{id:int}/ledger", (int id, [AsParameters] LedgerQuery query, MemberService service, CancellationToken ct) =>
            service.LedgerAsync(id, query, ct));

        members.MapGet("/{id:int}/lots", (int id, [AsParameters] LotQuery query, MemberService service, CancellationToken ct) =>
            service.LotsAsync(id, query, ct));

        return app;
    }
}
