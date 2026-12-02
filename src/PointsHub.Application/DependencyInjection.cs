using PointsHub.Application.Audit;
using PointsHub.Application.Catalogue;
using PointsHub.Application.Earning;
using PointsHub.Application.Jobs;
using PointsHub.Application.Members;
using PointsHub.Application.Purchases;
using PointsHub.Application.Redemptions;
using PointsHub.Application.Settings;
using PointsHub.Application.Tiers;
using Microsoft.Extensions.DependencyInjection;

namespace PointsHub.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<SettingsService>();
        services.AddScoped<CategoryService>();
        services.AddScoped<TierService>();
        services.AddScoped<EarningRuleService>();
        services.AddScoped<MemberService>();
        services.AddScoped<PurchaseService>();
        services.AddScoped<RedemptionService>();
        services.AddScoped<DailyJobService>();
        services.AddScoped<AuditService>();
        return services;
    }
}
