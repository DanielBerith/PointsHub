namespace PointsHub.Application.Common;

/// <summary>Bounds for dates accepted from requests.</summary>
public static class DateRules
{
    public static readonly DateOnly Earliest = new(2000, 1, 1);
    public static readonly DateOnly Latest = new(2100, 12, 31);

    public static ValidationBuilder Date(this ValidationBuilder builder, DateOnly? value, string field) =>
        value is { } date && (date < Earliest || date > Latest)
            ? builder.AddError(field, $"Must be between {Earliest:yyyy-MM-dd} and {Latest:yyyy-MM-dd}.")
            : builder;
}
