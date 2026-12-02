using PointsHub.Application.Common;
using PointsHub.Domain.Members;

namespace PointsHub.UnitTests.Application;

public class ValidationBuilderTests
{
    private sealed record Paging(int? Page, int? PageSize) : IPagedQuery;

    private static string[] ErrorsFor(ValidationBuilder builder, string field) =>
        builder.Build().Errors.TryGetValue(field, out var errors) ? errors : [];

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Required_text_reports_missing_values(string? value)
    {
        Assert.Equal(["Required."], ErrorsFor(new ValidationBuilder().Required(value, "name", 10), "name"));
    }

    [Fact]
    public void Required_text_checks_the_trimmed_length()
    {
        Assert.Empty(ErrorsFor(new ValidationBuilder().Required("  abcde  ", "name", 5), "name"));
        Assert.Equal(["Must be at most 5 characters."], ErrorsFor(new ValidationBuilder().Required("abcdef", "name", 5), "name"));
    }

    [Fact]
    public void Optional_text_allows_null_but_checks_length()
    {
        Assert.Empty(ErrorsFor(new ValidationBuilder().Optional(null, "search", 3), "search"));
        Assert.Single(ErrorsFor(new ValidationBuilder().Optional("abcd", "search", 3), "search"));
    }

    [Fact]
    public void Required_value_type_reports_null()
    {
        Assert.Single(ErrorsFor(new ValidationBuilder().Required<DateOnly>(null, "date"), "date"));
        Assert.Empty(ErrorsFor(new ValidationBuilder().Required<DateOnly>(new DateOnly(2026, 1, 1), "date"), "date"));
    }

    [Theory]
    [InlineData("user1@example.com", true)]
    [InlineData("first.last+tag@example.org", true)]
    [InlineData("not-an-email", false)]
    [InlineData("user1@localhost", false)]
    [InlineData("user 1@example.com", false)]
    [InlineData("Name <user1@example.com>", false)]
    [InlineData("@example.com", false)]
    public void Email_accepts_only_plain_addresses(string value, bool valid)
    {
        Assert.Equal(valid, ErrorsFor(new ValidationBuilder().Email(value, "email", 254), "email").Length == 0);
    }

    [Fact]
    public void Email_reports_missing_value_once()
    {
        Assert.Equal(["Required."], ErrorsFor(new ValidationBuilder().Email(null, "email", 254), "email"));
    }

    [Theory]
    [InlineData(null, true, "Required.")]
    [InlineData(0, true, "Must be a positive number.")]
    [InlineData(-4, false, "Must be a positive number.")]
    public void Id_must_be_positive(int? value, bool required, string message)
    {
        Assert.Equal([message], ErrorsFor(new ValidationBuilder().Id(value, "employeeId", required), "employeeId"));
    }

    [Fact]
    public void Optional_id_may_be_missing()
    {
        Assert.Empty(ErrorsFor(new ValidationBuilder().Id(null, "employeeId", required: false), "employeeId"));
    }

    [Theory]
    [InlineData("0", false, "Must be greater than 0.")]
    [InlineData("-1", true, "Must be at least 0.")]
    [InlineData("100.01", false, "Must be at most 100.")]
    [InlineData("1.234", false, "Can have at most 2 decimals.")]
    public void Decimal_checks_bounds_and_decimals(string value, bool allowMinimum, string message)
    {
        var number = decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);

        var errors = ErrorsFor(new ValidationBuilder().Decimal(number, "amount", 0m, 100m, 2, allowMinimum), "amount");

        Assert.Equal([message], errors);
    }

    [Fact]
    public void Decimal_accepts_the_minimum_when_allowed_and_ignores_null()
    {
        Assert.Empty(ErrorsFor(new ValidationBuilder().Decimal(0m, "amount", 0m, 100m, 2, allowMinimum: true), "amount"));
        Assert.Empty(ErrorsFor(new ValidationBuilder().Decimal(null, "amount", 0m, 100m, 2), "amount"));
        Assert.Empty(ErrorsFor(new ValidationBuilder().Decimal(100m, "amount", 0m, 100m, 2), "amount"));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(12, true)]
    [InlineData(13, false)]
    public void Range_is_inclusive(int value, bool valid)
    {
        Assert.Equal(valid, ErrorsFor(new ValidationBuilder().Range(value, "month", 1, 12), "month").Length == 0);
    }

    [Fact]
    public void Defined_rejects_values_outside_the_enum()
    {
        var errors = ErrorsFor(new ValidationBuilder().Defined((MemberStatus?)99, "status"), "status");

        Assert.Equal(["Must be one of: Active, Suspended, Closed."], errors);
        Assert.Empty(ErrorsFor(new ValidationBuilder().Defined((MemberStatus?)MemberStatus.Closed, "status"), "status"));
    }

    [Fact]
    public void Date_range_requires_the_end_on_or_after_the_start()
    {
        var start = new DateOnly(2026, 3, 10);

        Assert.Single(ErrorsFor(new ValidationBuilder().DateRange(start, start.AddDays(-1), "to", "from"), "to"));
        Assert.Empty(ErrorsFor(new ValidationBuilder().DateRange(start, start, "to", "from"), "to"));
        Assert.Empty(ErrorsFor(new ValidationBuilder().DateRange(null, start, "to", "from"), "to"));
    }

    [Theory]
    [InlineData(0, null, "page")]
    [InlineData(null, 0, "pageSize")]
    [InlineData(null, Paged.MaxPageSize + 1, "pageSize")]
    [InlineData(Paged.MaxPage + 1, 10, "page")]
    public void Paging_limits_page_and_page_size(int? page, int? pageSize, string field)
    {
        Assert.Single(ErrorsFor(new ValidationBuilder().Paging(new Paging(page, pageSize)), field));
    }

    [Fact]
    public void Errors_for_the_same_field_accumulate()
    {
        var builder = new ValidationBuilder()
            .Must(false, "amount", "First.")
            .Must(false, "amount", "Second.")
            .Must(true, "amount", "Never.");

        Assert.Equal(["First.", "Second."], ErrorsFor(builder, "amount"));
    }

    [Fact]
    public void Throw_if_invalid_carries_all_errors()
    {
        var result = new ValidationBuilder()
            .Required(null, "title", 10)
            .Id(0, "employeeId")
            .Build();

        var exception = Assert.Throws<RequestValidationException>(result.ThrowIfInvalid);

        Assert.False(result.IsValid);
        Assert.Equal(["employeeId", "title"], exception.Errors.Keys.Order());
    }

    [Fact]
    public void Valid_result_does_not_throw()
    {
        var result = new ValidationBuilder().Required("x", "title", 10).Build();

        Assert.True(result.IsValid);
        result.ThrowIfInvalid();
    }
}
