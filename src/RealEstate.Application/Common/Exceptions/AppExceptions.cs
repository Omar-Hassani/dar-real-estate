namespace RealEstate.Application.Common.Exceptions;

/// <summary>
/// Base for expected application errors. The GlobalExceptionHandler maps each type to an HTTP status
/// and translates <see cref="MessageKey"/> using the request culture.
/// </summary>
public abstract class AppException(string messageKey, params object[] args) : Exception(messageKey)
{
    public string MessageKey { get; } = messageKey;
    public object[] Args { get; } = args;
}

/// <summary>404. EntityKey is a resource key such as "Entity.Listing".</summary>
public sealed class NotFoundException(string entityKey, object? id = null) : AppException("Error.NotFound", entityKey)
{
    public string EntityKey { get; } = entityKey;
    public object? Id { get; } = id;
}

/// <summary>401</summary>
public sealed class UnauthorizedException(string messageKey = "Error.Unauthorized", params object[] args) : AppException(messageKey, args);

/// <summary>403</summary>
public sealed class ForbiddenException(string messageKey = "Error.Forbidden", params object[] args) : AppException(messageKey, args);

/// <summary>409</summary>
public sealed class ConflictException(string messageKey, params object[] args) : AppException(messageKey, args);

/// <summary>422: request is well-formed but violates a business rule.</summary>
public sealed class BusinessRuleException(string messageKey, params object[] args) : AppException(messageKey, args);

/// <summary>429: application-level throttling (e.g. OTP cooldown).</summary>
public sealed class TooManyRequestsException(string messageKey, params object[] args) : AppException(messageKey, args);

public sealed record ValidationFailure(string Field, string Message);

/// <summary>400 with field errors (messages already localized).</summary>
public sealed class ValidationException(IReadOnlyList<ValidationFailure> errors) : AppException("Error.Validation")
{
    public IReadOnlyList<ValidationFailure> Errors { get; } = errors;

    public ValidationException(string field, string message) : this([new ValidationFailure(field, message)]) { }
}
