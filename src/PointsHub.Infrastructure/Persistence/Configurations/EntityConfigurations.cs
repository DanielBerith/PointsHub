using PointsHub.Domain.Auditing;
using PointsHub.Domain.Catalogue;
using PointsHub.Domain.Earning;
using PointsHub.Domain.Jobs;
using PointsHub.Domain.Members;
using PointsHub.Domain.Points;
using PointsHub.Domain.Purchases;
using PointsHub.Domain.Redemptions;
using PointsHub.Domain.Settings;
using PointsHub.Domain.Tiers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace PointsHub.Infrastructure.Persistence.Configurations;

internal sealed class ProgramSettingsConfiguration : IEntityTypeConfiguration<ProgramSettings>
{
    public void Configure(EntityTypeBuilder<ProgramSettings> builder)
    {
        builder.ToTable("ProgramSettings");

        // The single settings record exists from the start, with the defaults.
        var defaults = ProgramSettings.Default();
        builder.HasData(new
        {
            Id = ProgramSettings.SingletonId,
            defaults.ExpiryMonths,
            defaults.ExpiryNoticeDays,
            defaults.MinimumRedemption,
            defaults.RedemptionStep,
            defaults.ClaimWindowDays,
            Version = 0,
        });
    }
}

internal sealed class CategoryConfiguration : IEntityTypeConfiguration<Category>
{
    public void Configure(EntityTypeBuilder<Category> builder)
    {
        builder.ToTable("Categories");
        builder.Property(c => c.Code).HasMaxLength(Category.CodeMaxLength).IsRequired();
        builder.Property(c => c.Name).HasMaxLength(Category.NameMaxLength).IsRequired();
        builder.HasIndex(c => c.Code).IsUnique();
    }
}

internal sealed class TierLevelConfiguration : IEntityTypeConfiguration<TierLevel>
{
    public const int BaseTierId = 1;

    public void Configure(EntityTypeBuilder<TierLevel> builder)
    {
        builder.ToTable("Tiers");
        builder.Property(t => t.Code).HasMaxLength(TierLevel.CodeMaxLength).IsRequired();
        builder.Property(t => t.Name).HasMaxLength(TierLevel.NameMaxLength).IsRequired();
        builder.HasIndex(t => t.Code).IsUnique();
        builder.HasIndex(t => t.MinPoints).IsUnique();

        // Every member starts in the base tier, so it exists from the start.
        builder.HasData(new { Id = BaseTierId, Code = "MEMBER", Name = "Member", MinPoints = 0, Version = 0 });
    }
}

internal sealed class EarningRuleConfiguration : IEntityTypeConfiguration<EarningRule>
{
    public void Configure(EntityTypeBuilder<EarningRule> builder)
    {
        builder.ToTable("EarningRules");
        builder.Property(r => r.Code).HasMaxLength(EarningRule.CodeMaxLength).IsRequired();
        builder.Property(r => r.Name).HasMaxLength(EarningRule.NameMaxLength).IsRequired();
        builder.Property(r => r.Status).HasConversion<string>().HasMaxLength(20);
        builder.HasOne<Category>().WithMany().HasForeignKey(r => r.CategoryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(r => r.Code).IsUnique();
        builder.HasIndex(r => new { r.Status, r.CategoryId });
    }
}

internal sealed class MemberConfiguration : IEntityTypeConfiguration<Member>
{
    public void Configure(EntityTypeBuilder<Member> builder)
    {
        builder.ToTable("Members");
        builder.Property(m => m.Number).HasMaxLength(Member.NumberMaxLength).IsRequired();
        builder.Property(m => m.Name).HasMaxLength(Member.NameMaxLength).IsRequired();
        builder.Property(m => m.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(m => m.StatusReason).HasMaxLength(Member.ReasonMaxLength);
        builder.Property(m => m.TierCode).HasMaxLength(TierLevel.CodeMaxLength).IsRequired();
        builder.HasOne<TierLevel>().WithMany().HasForeignKey(m => m.TierId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(m => m.Number).IsUnique();
        builder.HasIndex(m => new { m.Status, m.TierId });
    }
}

internal sealed class PointsLotConfiguration : IEntityTypeConfiguration<PointsLot>
{
    public void Configure(EntityTypeBuilder<PointsLot> builder)
    {
        builder.ToTable("PointsLots");
        builder.HasOne<Member>().WithMany().HasForeignKey(l => l.MemberId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Purchase>().WithMany().HasForeignKey(l => l.PurchaseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(l => l.PurchaseId).IsUnique();
        builder.HasIndex(l => new { l.MemberId, l.Remaining });
        builder.HasIndex(l => new { l.Remaining, l.ExpiresOn });
        builder.HasIndex(l => new { l.MemberId, l.EarnedOn });
    }
}

internal sealed class LedgerEntryConfiguration : IEntityTypeConfiguration<LedgerEntry>
{
    public void Configure(EntityTypeBuilder<LedgerEntry> builder)
    {
        builder.ToTable("LedgerEntries");
        builder.Property(e => e.Type).HasConversion<string>().HasMaxLength(20);
        builder.Property(e => e.Reference).HasMaxLength(LedgerEntry.ReferenceMaxLength);
        builder.Property(e => e.Description).HasMaxLength(LedgerEntry.DescriptionMaxLength).IsRequired();
        builder.HasOne<Member>().WithMany().HasForeignKey(e => e.MemberId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(e => new { e.MemberId, e.Type });
    }
}

internal sealed class PurchaseConfiguration : IEntityTypeConfiguration<Purchase>
{
    public void Configure(EntityTypeBuilder<Purchase> builder)
    {
        builder.ToTable("Purchases");
        builder.Property(p => p.Reference).HasMaxLength(Purchase.ReferenceMaxLength).IsRequired();
        builder.Property(p => p.MemberNumber).HasMaxLength(Member.NumberMaxLength).IsRequired();
        builder.Property(p => p.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(p => p.RecordedBy).HasMaxLength(AuditEntry.ActorMaxLength).IsRequired();
        builder.HasOne<Member>().WithMany().HasForeignKey(p => p.MemberId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(p => p.Reference).IsUnique();
        builder.HasIndex(p => new { p.MemberId, p.PurchaseDate });
        builder.OwnsMany(p => p.Lines, line =>
        {
            line.ToTable("PurchaseLines");
            line.WithOwner().HasForeignKey("PurchaseId");
            line.Property<int>("Id");
            line.HasKey("Id");
            line.Property(l => l.CategoryCode).HasMaxLength(Category.CodeMaxLength).IsRequired();
            line.Property(l => l.RuleCode).HasMaxLength(EarningRule.CodeMaxLength);
            line.Property(l => l.Explanation).HasMaxLength(PurchaseLine.ExplanationMaxLength).IsRequired();
            line.HasOne<Category>().WithMany().HasForeignKey(l => l.CategoryId).OnDelete(DeleteBehavior.Restrict);
            line.HasOne<EarningRule>().WithMany().HasForeignKey(l => l.RuleId).OnDelete(DeleteBehavior.Restrict);
            line.HasIndex("PurchaseId", nameof(PurchaseLine.LineNumber)).IsUnique();
        });
        builder.OwnsMany(p => p.Returns, purchaseReturn =>
        {
            purchaseReturn.ToTable("PurchaseReturns");
            purchaseReturn.WithOwner().HasForeignKey("PurchaseId");
            purchaseReturn.HasKey(r => r.Id);
            purchaseReturn.Property(r => r.Reason).HasMaxLength(PurchaseReturn.ReasonMaxLength);
            purchaseReturn.Property(r => r.RecordedBy).HasMaxLength(AuditEntry.ActorMaxLength).IsRequired();
            purchaseReturn.Property(r => r.Lines).HasJsonConversion().IsRequired();
        });
        builder.Navigation(p => p.Lines).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.Navigation(p => p.Returns).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class RedemptionConfiguration : IEntityTypeConfiguration<Redemption>
{
    public void Configure(EntityTypeBuilder<Redemption> builder)
    {
        builder.ToTable("Redemptions");
        builder.Property(r => r.MemberNumber).HasMaxLength(Member.NumberMaxLength).IsRequired();
        builder.Property(r => r.Description).HasMaxLength(Redemption.DescriptionMaxLength).IsRequired();
        builder.Property(r => r.Reference).HasMaxLength(Redemption.ReferenceMaxLength);
        builder.Property(r => r.RecordedBy).HasMaxLength(AuditEntry.ActorMaxLength).IsRequired();
        builder.Property(r => r.Allocations).HasJsonConversion().IsRequired();
        builder.HasOne<Member>().WithMany().HasForeignKey(r => r.MemberId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(r => r.Reference).IsUnique();
        builder.HasIndex(r => new { r.MemberId, r.RedeemedOn });
    }
}

internal sealed class DailyRunConfiguration : IEntityTypeConfiguration<DailyRun>
{
    public void Configure(EntityTypeBuilder<DailyRun> builder)
    {
        builder.ToTable("DailyRuns");
        builder.Property(r => r.RunBy).HasMaxLength(AuditEntry.ActorMaxLength).IsRequired();
        builder.Property(r => r.Summary).HasMaxLength(DailyRun.SummaryMaxLength).IsRequired();
        builder.Property(r => r.Changes).HasJsonConversion().IsRequired();
        builder.HasIndex(r => r.RunDate);
    }
}

internal sealed class AuditEntryConfiguration : IEntityTypeConfiguration<AuditEntry>
{
    public void Configure(EntityTypeBuilder<AuditEntry> builder)
    {
        builder.ToTable("AuditEntries");
        builder.Property(e => e.EntityType).HasMaxLength(AuditEntry.EntityTypeMaxLength).IsRequired();
        builder.Property(e => e.EntityId).HasMaxLength(50).IsRequired();
        builder.Property(e => e.Action).HasConversion<string>().HasMaxLength(20);
        builder.Property(e => e.Summary).HasMaxLength(AuditEntry.SummaryMaxLength).IsRequired();
        builder.Property(e => e.Changes).IsRequired();
        builder.Property(e => e.Actor).HasMaxLength(AuditEntry.ActorMaxLength).IsRequired();
        builder.HasIndex(e => new { e.EntityType, e.EntityId });
        builder.HasIndex(e => e.OccurredAt);
    }
}
