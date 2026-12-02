namespace PointsHub.Application.Common;

public sealed class RequestValidationException(IReadOnlyDictionary<string, string[]> errors)
    : Exception("One or more validation errors occurred.")
{
    public IReadOnlyDictionary<string, string[]> Errors { get; } = errors;
}

public class ConflictException(string message, Exception? innerException = null) : Exception(message, innerException);

public sealed class ConcurrencyConflictException(Exception innerException)
    : ConflictException("The record was changed by another request. Reload it and try again.", innerException);
