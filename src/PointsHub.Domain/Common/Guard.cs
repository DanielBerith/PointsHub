namespace PointsHub.Domain.Common;

public static class Guard
{
    public static string Text(string? value, string field, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new BusinessRuleException("required", $"{field} is required.");
        }

        var trimmed = value.Trim();
        if (trimmed.Length > maxLength)
        {
            throw new BusinessRuleException("too_long", $"{field} must be at most {maxLength} characters.");
        }

        return trimmed;
    }

    public static string? OptionalText(string? value, string field, int maxLength) =>
        string.IsNullOrWhiteSpace(value) ? null : Text(value, field, maxLength);

    /// <summary>Trims and upper-cases a code made of letters, digits and dashes.</summary>
    public static string Code(string? value, string field, int maxLength)
    {
        var code = Text(value, field, maxLength).ToUpperInvariant();
        if (!code.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
        {
            throw new BusinessRuleException("invalid_code", $"{field} can only contain letters, digits and dashes.");
        }

        return code;
    }

    public static int Range(int value, string field, int min, int max)
    {
        if (value < min || value > max)
        {
            throw new BusinessRuleException("out_of_range", $"{field} must be between {min} and {max}.");
        }

        return value;
    }
}
