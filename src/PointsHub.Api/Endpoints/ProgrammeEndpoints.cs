using PointsHub.Application.Catalogue;
using PointsHub.Application.Earning;
using PointsHub.Application.Settings;
using PointsHub.Application.Tiers;

namespace PointsHub.Api.Endpoints;

/// <summary>The programme's set-up: settings, categories, tiers and earning rules.</summary>
public static class ProgrammeEndpoints
{
    public static IEndpointRouteBuilder MapProgrammeEndpoints(this IEndpointRouteBuilder app)
    {
        var settings = app.MapGroup("/api/settings").WithTags("Settings");

        settings.MapGet("/", (SettingsService service, CancellationToken ct) => service.GetAsync(ct));

        settings.MapPut("/", (UpdateSettingsRequest request, SettingsService service, CancellationToken ct) =>
            service.UpdateAsync(request, ct));

        var categories = app.MapGroup("/api/categories").WithTags("Categories");

        categories.MapGet("/", ([AsParameters] CategoryQuery query, CategoryService service, CancellationToken ct) =>
            service.ListAsync(query, ct));

        categories.MapGet("/{id:int}", (int id, CategoryService service, CancellationToken ct) =>
            service.GetAsync(id, ct));

        categories.MapPost("/", async (CreateCategoryRequest request, CategoryService service, CancellationToken ct) =>
        {
            var category = await service.CreateAsync(request, ct);
            return TypedResults.Created($"/api/categories/{category.Id}", category);
        });

        categories.MapPut("/{id:int}", (int id, RenameCategoryRequest request, CategoryService service, CancellationToken ct) =>
            service.RenameAsync(id, request, ct));

        var tiers = app.MapGroup("/api/tiers").WithTags("Tiers");

        tiers.MapGet("/", ([AsParameters] TierQuery query, TierService service, CancellationToken ct) =>
            service.ListAsync(query, ct));

        tiers.MapGet("/{id:int}", (int id, TierService service, CancellationToken ct) =>
            service.GetAsync(id, ct));

        tiers.MapPost("/", async (CreateTierRequest request, TierService service, CancellationToken ct) =>
        {
            var change = await service.CreateAsync(request, ct);
            return TypedResults.Created($"/api/tiers/{change.Tier.Id}", change);
        });

        tiers.MapPut("/{id:int}", (int id, UpdateTierRequest request, TierService service, CancellationToken ct) =>
            service.UpdateAsync(id, request, ct));

        tiers.MapDelete("/{id:int}", async (int id, TierService service, CancellationToken ct) =>
            TypedResults.Ok(new { MembersMoved = await service.DeleteAsync(id, ct) }));

        var rules = app.MapGroup("/api/earning-rules").WithTags("Earning rules");

        rules.MapGet("/", ([AsParameters] EarningRuleQuery query, EarningRuleService service, CancellationToken ct) =>
            service.ListAsync(query, ct));

        rules.MapGet("/{id:int}", (int id, EarningRuleService service, CancellationToken ct) =>
            service.GetAsync(id, ct));

        rules.MapPost("/", async (CreateEarningRuleRequest request, EarningRuleService service, CancellationToken ct) =>
        {
            var rule = await service.CreateAsync(request, ct);
            return TypedResults.Created($"/api/earning-rules/{rule.Id}", rule);
        });

        rules.MapPut("/{id:int}", (int id, UpdateEarningRuleRequest request, EarningRuleService service, CancellationToken ct) =>
            service.UpdateAsync(id, request, ct));

        rules.MapPost("/{id:int}/activate", (int id, EarningRuleService service, CancellationToken ct) =>
            service.ActivateAsync(id, ct));

        rules.MapPost("/{id:int}/retire", (int id, EarningRuleService service, CancellationToken ct) =>
            service.RetireAsync(id, ct));

        return app;
    }
}
