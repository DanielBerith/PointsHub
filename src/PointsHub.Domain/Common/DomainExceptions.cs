namespace PointsHub.Domain.Common;

public abstract class DomainException : Exception
{
    protected DomainException(string code, string message)
        : base(message)
    {
        Code = code;
    }

    public string Code { get; }
}

public sealed class BusinessRuleException(string code, string message) : DomainException(code, message);

public sealed class InvalidStatusTransitionException(string entityName, string from, string to)
    : DomainException("invalid_status_transition", $"{entityName} cannot move from {from} to {to}.")
{
    public string EntityName { get; } = entityName;

    public string From { get; } = from;

    public string To { get; } = to;
}

public sealed class NotFoundException(string entityName, object key)
    : Exception($"{entityName} {key} was not found.")
{
    public string EntityName { get; } = entityName;

    public object Key { get; } = key;
}
