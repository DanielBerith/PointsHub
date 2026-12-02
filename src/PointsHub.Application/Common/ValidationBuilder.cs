using System.Globalization;
using System.Net.Mail;
using System.Text.RegularExpressions;

namespace PointsHub.Application.Common;

public sealed class ValidationResult(IReadOnlyDictionary<string, string[]> errors)
{
    public IReadOnlyDictionary<string, string[]> Errors { get; } = errors;

    public bool IsValid => Errors.Count == 0;

    public void ThrowIfInvalid()
    {
        if (!IsValid)
        {
            throw new RequestValidationException(Errors);
        }
    }
}

/// <summary>Collects field errors for a request. Field names match the JSON property names.</summary>
public sealed class ValidationBuilder
{
    private readonly Dictionary<string, List<string>> _errors = new(StringComparer.Ordinal);

    public ValidationBuilder AddError(string field, string message)
    {
        if (!_errors.TryGetValue(field, out var messages))
        {
            messages = [];
            _errors[field] = messages;
        }

        messages.Add(message);
        return this;
    }

    public ValidationBuilder Required(string? value, string field, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return AddError(field, "Required.");
        }

        return Optional(value, field, maxLength);
    }

    public ValidationBuilder Optional(string? value, string field, int maxLength)
    {
        if (value is not null && value.Trim().Length > maxLength)
        {
            AddError(field, $"Must be at most {maxLength} characters.");
        }

        return this;
    }

    public ValidationBuilder Required<T>(T? value, string field)
        where T : struct =>
        value is null ? AddError(field, "Required.") : this;

    public ValidationBuilder Matches(string? value, string field, Regex pattern, string message)
    {
        if (!string.IsNullOrWhiteSpace(value) && !pattern.IsMatch(value.Trim()))
        {
            AddError(field, message);
        }

        return this;
    }

    public ValidationBuilder Email(string? value, string field, int maxLength)
    {
        Required(value, field, maxLength);
        if (string.IsNullOrWhiteSpace(value))
        {
            return this;
        }

        var trimmed = value.Trim();
        var valid = MailAddress.TryCreate(trimmed, out var address)
            && string.Equals(address.Address, trimmed, StringComparison.OrdinalIgnoreCase)
            && address.Host.Contains('.', StringComparison.Ordinal);
        return valid ? this : AddError(field, "Must be a valid email address.");
    }

    public ValidationBuilder Id(int? value, string field, bool required = true)
    {
        if (value is null)
        {
            return required ? AddError(field, "Required.") : this;
        }

        return value <= 0 ? AddError(field, "Must be a positive number.") : this;
    }

    /// <summary>Checks an optional decimal: it must be above <paramref name="exclusiveMinimum"/> (or equal when <paramref name="allowMinimum"/>), at most <paramref name="maximum"/>, with limited decimals.</summary>
    public ValidationBuilder Decimal(decimal? value, string field, decimal exclusiveMinimum, decimal maximum, int decimals, bool allowMinimum = false)
    {
        if (value is not { } number)
        {
            return this;
        }

        var tooLow = allowMinimum ? number < exclusiveMinimum : number <= exclusiveMinimum;
        if (tooLow)
        {
            var bound = exclusiveMinimum.ToString(CultureInfo.InvariantCulture);
            return AddError(field, allowMinimum ? $"Must be at least {bound}." : $"Must be greater than {bound}.");
        }

        if (number > maximum)
        {
            return AddError(field, $"Must be at most {maximum.ToString(CultureInfo.InvariantCulture)}.");
        }

        if (decimal.Round(number, decimals) != number)
        {
            AddError(field, $"Can have at most {decimals} decimals.");
        }

        return this;
    }

    public ValidationBuilder Range(int? value, string field, int min, int max)
    {
        if (value is { } number && (number < min || number > max))
        {
            AddError(field, $"Must be between {min} and {max}.");
        }

        return this;
    }

    public ValidationBuilder Defined<TEnum>(TEnum? value, string field)
        where TEnum : struct, Enum
    {
        if (value is { } member && !Enum.IsDefined(member))
        {
            AddError(field, $"Must be one of: {string.Join(", ", Enum.GetNames<TEnum>())}.");
        }

        return this;
    }

    public ValidationBuilder Must(bool condition, string field, string message) =>
        condition ? this : AddError(field, message);

    public ValidationBuilder DateRange(DateOnly? from, DateOnly? to, string toField, string fromField)
    {
        if (from is { } start && to is { } end && end < start)
        {
            AddError(toField, $"Must be on or after {fromField}.");
        }

        return this;
    }

    public ValidationBuilder Paging(IPagedQuery query) =>
        Range(query.Page, "page", 1, Paged.MaxPage).Range(query.PageSize, "pageSize", 1, Paged.MaxPageSize);

    public ValidationResult Build() =>
        new(_errors.ToDictionary(e => e.Key, e => e.Value.ToArray(), StringComparer.Ordinal));
}
