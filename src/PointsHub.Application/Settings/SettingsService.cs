using PointsHub.Application.Abstractions;
using PointsHub.Application.Common;
using PointsHub.Application.Points;
using PointsHub.Domain.Settings;

namespace PointsHub.Application.Settings;

public sealed record SettingsDto(
    int ExpiryMonths,
    int ExpiryNoticeDays,
    int MinimumRedemption,
    int RedemptionStep,
    int ClaimWindowDays,
    DateOnly PointsEarnedTodayExpireOn,
    DateOnly OldestClaimableDate);

public sealed record UpdateSettingsRequest(int? ExpiryMonths, int? ExpiryNoticeDays, int? MinimumRedemption, int? RedemptionStep, int? ClaimWindowDays);

/// <summary>The programme rules every member shares. Changes apply from then on.</summary>
public sealed class SettingsService(IAppDbContext db, TimeProvider timeProvider)
{
    public static ValidationResult Validate(UpdateSettingsRequest request) => new ValidationBuilder()
        .Required(request.ExpiryMonths, "expiryMonths")
        .Range(request.ExpiryMonths, "expiryMonths", 1, ProgramSettings.MaxExpiryMonths)
        .Required(request.ExpiryNoticeDays, "expiryNoticeDays")
        .Range(request.ExpiryNoticeDays, "expiryNoticeDays", 0, ProgramSettings.MaxNoticeDays)
        .Required(request.MinimumRedemption, "minimumRedemption")
        .Range(request.MinimumRedemption, "minimumRedemption", 1, ProgramSettings.MaxRedemption)
        .Required(request.RedemptionStep, "redemptionStep")
        .Range(request.RedemptionStep, "redemptionStep", 1, ProgramSettings.MaxRedemption)
        .Required(request.ClaimWindowDays, "claimWindowDays")
        .Range(request.ClaimWindowDays, "claimWindowDays", 0, ProgramSettings.MaxClaimWindowDays)
        .Build();

    public async Task<SettingsDto> GetAsync(CancellationToken cancellationToken) =>
        ToDto(await db.SettingsAsync(cancellationToken), timeProvider.Today());

    public async Task<SettingsDto> UpdateAsync(UpdateSettingsRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var settings = await db.SettingsAsync(cancellationToken);
        settings.Update(
            request.ExpiryMonths!.Value,
            request.ExpiryNoticeDays!.Value,
            request.MinimumRedemption!.Value,
            request.RedemptionStep!.Value,
            request.ClaimWindowDays!.Value);
        await db.SaveChangesAsync(cancellationToken);
        return ToDto(settings, timeProvider.Today());
    }

    private static SettingsDto ToDto(ProgramSettings settings, DateOnly today) => new(
        settings.ExpiryMonths,
        settings.ExpiryNoticeDays,
        settings.MinimumRedemption,
        settings.RedemptionStep,
        settings.ClaimWindowDays,
        settings.ExpiryFor(today),
        today.AddDays(-settings.ClaimWindowDays));
}
