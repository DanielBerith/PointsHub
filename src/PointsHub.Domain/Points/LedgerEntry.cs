namespace PointsHub.Domain.Points;

public enum LedgerEntryType
{
    Earned,
    Redeemed,
    Expired,
    Reversed,
    Settled,
    Forfeited,
}

/// <summary>One movement on a member's points, with the balance after it. Entries are never changed.</summary>
public sealed class LedgerEntry : Common.Entity
{
    public const int ReferenceMaxLength = 40;
    public const int DescriptionMaxLength = 300;

    private LedgerEntry()
    {
    }

    internal LedgerEntry(
        int memberId,
        LedgerEntryType type,
        int points,
        int balanceAfter,
        int owedAfter,
        DateOnly occurredOn,
        string? reference,
        string description,
        DateTimeOffset recordedAt)
    {
        MemberId = memberId;
        Type = type;
        Points = points;
        BalanceAfter = balanceAfter;
        OwedAfter = owedAfter;
        OccurredOn = occurredOn;
        Reference = reference;
        Description = description.Length > DescriptionMaxLength ? description[..DescriptionMaxLength] : description;
        RecordedAt = recordedAt;
    }

    public int MemberId { get; private set; }

    public LedgerEntryType Type { get; private set; }

    /// <summary>Points added (positive) or taken off (negative) the balance.</summary>
    public int Points { get; private set; }

    public int BalanceAfter { get; private set; }

    public int OwedAfter { get; private set; }

    public DateOnly OccurredOn { get; private set; }

    public string? Reference { get; private set; }

    public string Description { get; private set; } = string.Empty;

    public DateTimeOffset RecordedAt { get; private set; }
}
