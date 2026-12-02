using PointsHub.Application.Common;
using PointsHub.Domain.Purchases;

namespace PointsHub.Application.Purchases;

public sealed record PurchaseLineDto(
    int LineNumber,
    int CategoryId,
    string CategoryCode,
    decimal Amount,
    decimal ReturnedAmount,
    string? RuleCode,
    decimal? SpendPerPoint,
    decimal? Multiplier,
    int Points,
    int ReversedPoints,
    string Explanation);

public sealed record ReturnedLineDto(int LineNumber, string CategoryCode, decimal Amount, int Points);

public sealed record PurchaseReturnDto(
    int Id,
    DateOnly ReturnDate,
    string? Reason,
    decimal Amount,
    IReadOnlyList<ReturnedLineDto> Lines,
    int PointsReversed,
    int PointsFromPurchase,
    int PointsWrittenOff,
    int PointsFromOtherPoints,
    int PointsOwed,
    string RecordedBy,
    DateTimeOffset RecordedAt);

public sealed record PurchaseDto(
    int Id,
    int MemberId,
    string MemberNumber,
    string Reference,
    DateOnly PurchaseDate,
    PurchaseStatus Status,
    IReadOnlyList<PurchaseStatus> AllowedTransitions,
    decimal TotalAmount,
    decimal ReturnedAmount,
    int PointsEarned,
    int PointsReversed,
    int NetPoints,
    DateOnly ExpiresOn,
    IReadOnlyList<PurchaseLineDto> Lines,
    IReadOnlyList<PurchaseReturnDto> Returns,
    string RecordedBy,
    DateTimeOffset CreatedAt);

/// <summary>A recorded return, with the member's points afterwards and a sentence on how the points were taken back.</summary>
public sealed record ReturnResultDto(
    PurchaseDto Purchase,
    PurchaseReturnDto Return,
    int AvailablePoints,
    int OwedPoints,
    string TierCode,
    string Outcome);

/// <summary>What a purchase would earn, line by line, without recording it.</summary>
public sealed record QuoteDto(DateOnly PurchaseDate, IReadOnlyList<QuoteLineDto> Lines, int Points, DateOnly ExpiresOn);

public sealed record QuoteLineDto(int LineNumber, int CategoryId, string CategoryCode, decimal Amount, string? RuleCode, int Points, string Explanation);

public sealed record PurchaseLineRequest(int? CategoryId, decimal? Amount);

public sealed record CreatePurchaseRequest(int? MemberId, string? Reference, DateOnly? PurchaseDate, IReadOnlyList<PurchaseLineRequest>? Lines);

public sealed record QuoteRequest(DateOnly? PurchaseDate, IReadOnlyList<PurchaseLineRequest>? Lines);

public sealed record ReturnItemRequest(int? LineNumber, decimal? Amount);

/// <summary>Goods taken back. Without lines, everything not yet returned is returned.</summary>
public sealed record CreateReturnRequest(DateOnly? ReturnDate, string? Reason, IReadOnlyList<ReturnItemRequest>? Lines);

public sealed record PurchaseQuery(
    int? MemberId = null,
    string? Search = null,
    DateOnly? From = null,
    DateOnly? To = null,
    PurchaseStatus? Status = null,
    int? CategoryId = null,
    bool? HasReturns = null,
    int? Page = null,
    int? PageSize = null) : IPagedQuery;
