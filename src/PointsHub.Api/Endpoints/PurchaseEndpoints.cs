using PointsHub.Application.Purchases;
using PointsHub.Application.Redemptions;

namespace PointsHub.Api.Endpoints;

public static class PurchaseEndpoints
{
    public static IEndpointRouteBuilder MapPurchaseEndpoints(this IEndpointRouteBuilder app)
    {
        var purchases = app.MapGroup("/api/purchases").WithTags("Purchases");

        purchases.MapGet("/", ([AsParameters] PurchaseQuery query, PurchaseService service, CancellationToken ct) =>
            service.ListAsync(query, ct));

        purchases.MapGet("/{id:int}", (int id, PurchaseService service, CancellationToken ct) =>
            service.GetAsync(id, ct));

        purchases.MapPost("/", async (CreatePurchaseRequest request, PurchaseService service, CancellationToken ct) =>
        {
            var purchase = await service.RecordAsync(request, ct);
            return TypedResults.Created($"/api/purchases/{purchase.Id}", purchase);
        });

        purchases.MapPost("/quote", (QuoteRequest request, PurchaseService service, CancellationToken ct) =>
            service.QuoteAsync(request, ct));

        purchases.MapPost("/{id:int}/returns", async (int id, CreateReturnRequest request, PurchaseService service, CancellationToken ct) =>
        {
            var result = await service.ReturnAsync(id, request, ct);
            return TypedResults.Created($"/api/purchases/{id}", result);
        });

        return app;
    }

    public static IEndpointRouteBuilder MapRedemptionEndpoints(this IEndpointRouteBuilder app)
    {
        var redemptions = app.MapGroup("/api/redemptions").WithTags("Redemptions");

        redemptions.MapGet("/", ([AsParameters] RedemptionQuery query, RedemptionService service, CancellationToken ct) =>
            service.ListAsync(query, ct));

        redemptions.MapGet("/{id:int}", (int id, RedemptionService service, CancellationToken ct) =>
            service.GetAsync(id, ct));

        redemptions.MapPost("/", async (CreateRedemptionRequest request, RedemptionService service, CancellationToken ct) =>
        {
            var redemption = await service.RedeemAsync(request, ct);
            return TypedResults.Created($"/api/redemptions/{redemption.Id}", redemption);
        });

        return app;
    }
}
