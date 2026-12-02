using System.Text.RegularExpressions;

namespace PointsHub.Application.Common;

public static partial class Codes
{
    public const string PatternMessage = "Can only contain letters, digits and dashes.";
    public const int SearchMaxLength = 100;

    public static ValidationBuilder Code(this ValidationBuilder builder, string? value, string field, int maxLength) => builder
        .Required(value, field, maxLength)
        .Matches(value, field, Pattern(), PatternMessage);

    /// <summary>Checks a list of ids: each positive, no repeats, at most <paramref name="max"/>.</summary>
    public static ValidationBuilder Ids(this ValidationBuilder builder, IReadOnlyList<int>? ids, string field, int max)
    {
        if (ids is null)
        {
            return builder;
        }

        return builder
            .Must(ids.Count <= max, field, $"Can have at most {max} items.")
            .Must(ids.All(id => id > 0), field, "Must contain positive numbers.")
            .Must(ids.Distinct().Count() == ids.Count, field, "Must not repeat an item.");
    }

    [GeneratedRegex("^[A-Za-z0-9-]+$")]
    private static partial Regex Pattern();
}
