using PointsHub.Application.Common;
using PointsHub.Domain.Members;
using PointsHub.Domain.Points;

namespace PointsHub.Application.Members;

public sealed record MemberDto(
    int Id,
    string Number,
    string Name,
    MemberStatus Status,
    IReadOnlyList<MemberStatus> AllowedTransitions,
    string? StatusReason,
    DateOnly? StatusChangedOn,
    DateOnly JoinedOn,
    int TierId,
    string TierCode,
    string TierName,
    DateOnly TierSince,
    int AvailablePoints,
    int OwedPoints,
    int EarnedLast12Months,
    string? NextTierCode,
    int PointsToNextTier,
    DateOnly? NextExpiryOn,
    int NextExpiryPoints,
    DateTimeOffset CreatedAt);

/// <summary>Points due to expire on one day.</summary>
public sealed record ExpiringPointsDto(DateOnly ExpiresOn, int Points);

/// <summary>A member's points in one view: what they hold, what is due to expire and the totals by kind of movement.</summary>
public sealed record BalanceDto(
    int MemberId,
    string Number,
    string TierCode,
    int AvailablePoints,
    int OwedPoints,
    int EarnedLast12Months,
    int TotalEarned,
    int TotalRedeemed,
    int TotalExpired,
    int TotalReversed,
    int TotalSettled,
    int TotalForfeited,
    IReadOnlyList<ExpiringPointsDto> Expiring);

public sealed record LedgerEntryDto(
    int Id,
    LedgerEntryType Type,
    int Points,
    int BalanceAfter,
    int OwedAfter,
    DateOnly OccurredOn,
    string? Reference,
    string Description,
    DateTimeOffset RecordedAt);

public sealed record PointsLotDto(
    int Id,
    int? PurchaseId,
    DateOnly EarnedOn,
    DateOnly ExpiresOn,
    int Points,
    int Remaining,
    int ExpiredPoints,
    int ReversedPoints,
    int WrittenOffPoints,
    DateOnly? NoticeSentOn);

public sealed record CreateMemberRequest(string? Number, string? Name);

public sealed record RenameMemberRequest(string? Name);

public sealed record MemberStatusRequest(string? Reason);

/// <summary>A closed membership and the points it forfeited.</summary>
public sealed record CloseResultDto(MemberDto Member, int PointsForfeited, int OwedPointsWrittenOff);

public sealed record MemberQuery(
    string? Search = null,
    MemberStatus? Status = null,
    int? TierId = null,
    int? MinPoints = null,
    bool? HasOwedPoints = null,
    int? Page = null,
    int? PageSize = null) : IPagedQuery;

public sealed record LedgerQuery(
    LedgerEntryType? Type = null,
    DateOnly? From = null,
    DateOnly? To = null,
    string? Reference = null,
    int? Page = null,
    int? PageSize = null) : IPagedQuery;

public sealed record LotQuery(bool? Open = null, DateOnly? ExpiresBy = null, int? Page = null, int? PageSize = null) : IPagedQuery;
