using PointsHub.Domain.Common;

namespace PointsHub.Domain.Catalogue;

/// <summary>A category of goods that purchase lines are recorded under and earning rules are set for.</summary>
public sealed class Category : AggregateRoot
{
    public const string EntityName = "Category";
    public const int CodeMaxLength = 20;
    public const int NameMaxLength = 100;

    private Category()
    {
    }

    public Category(string code, string name)
    {
        Code = Guard.Code(code, "Code", CodeMaxLength);
        Name = Guard.Text(name, "Name", NameMaxLength);
    }

    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public void Rename(string name) => Name = Guard.Text(name, "Name", NameMaxLength);
}
