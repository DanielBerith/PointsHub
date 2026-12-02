namespace PointsHub.Application.Common;

/// <summary>Builds LIKE patterns from user input, escaping the wildcard characters.</summary>
public static class SearchPattern
{
    public const string EscapeCharacter = "\\";

    public static string Contains(string term) => $"%{Escape(term.Trim())}%";

    public static string Exact(string term) => Escape(term.Trim());

    public static string Escape(string term) =>
        term.Replace(EscapeCharacter, EscapeCharacter + EscapeCharacter, StringComparison.Ordinal)
            .Replace("%", EscapeCharacter + "%", StringComparison.Ordinal)
            .Replace("_", EscapeCharacter + "_", StringComparison.Ordinal);
}
