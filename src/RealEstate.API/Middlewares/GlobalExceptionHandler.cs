using System.Diagnostics;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.Extensions.Localization;
using RealEstate.API.Contracts;
using RealEstate.Application;
using RealEstate.Application.Common.Exceptions;
using RealEstate.Domain.Exceptions;

namespace RealEstate.API.Middlewares;

/// <summary>
/// Converts every exception into an <see cref="ApiResponse{T}"/> with the right status code and a message
/// translated to the request language:
/// 400 validation · 401 unauthenticated · 403 forbidden · 404 not found · 409 conflict · 422 business rule · 429 throttled · 500 unexpected.
/// </summary>
public sealed class GlobalExceptionHandler(
    IStringLocalizer<SharedResource> l,
    IHostEnvironment env,
    ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        if (exception is OperationCanceledException && context.RequestAborted.IsCancellationRequested)
        {
            context.Response.StatusCode = 499; // client closed request — nothing to log
            return true;
        }

        var (status, message, errors) = Map(exception);

        if (status >= 500)
            logger.LogError(exception, "Unhandled exception for {Method} {Path}", context.Request.Method, context.Request.Path);
        else
            logger.LogInformation("Request failed with {Status}: {Error}", status, exception.Message);

        if (status >= 500 && env.IsDevelopment())
            message = $"{message} [{exception.GetType().Name}: {exception.Message}]";

        context.Response.StatusCode = status;
        await context.Response.WriteAsJsonAsync(
            ApiResponse.Fail(message, errors, Activity.Current?.Id ?? context.TraceIdentifier), ct);
        return true;
    }

    private (int Status, string Message, IReadOnlyList<ApiError>? Errors) Map(Exception exception) => exception switch
    {
        ValidationException v => (StatusCodes.Status400BadRequest, l["Error.Validation"],
            v.Errors.Select(e => new ApiError(e.Field, e.Message)).ToList()),

        FluentValidation.ValidationException fv => (StatusCodes.Status400BadRequest, l["Error.Validation"],
            fv.Errors.Select(e => new ApiError(e.PropertyName, e.ErrorMessage, e.ErrorCode)).ToList()),

        NotFoundException nf => (StatusCodes.Status404NotFound, l["Error.NotFound", l[nf.EntityKey]], null),
        UnauthorizedException u => (StatusCodes.Status401Unauthorized, l[u.MessageKey, u.Args], null),
        ForbiddenException f => (StatusCodes.Status403Forbidden, l[f.MessageKey, f.Args], null),
        ConflictException c => (StatusCodes.Status409Conflict, l[c.MessageKey, c.Args], Code(c.MessageKey)),
        TooManyRequestsException t => (StatusCodes.Status429TooManyRequests, l[t.MessageKey, t.Args], Code(t.MessageKey)),
        BusinessRuleException b => (StatusCodes.Status422UnprocessableEntity, l[b.MessageKey, b.Args], Code(b.MessageKey)),

        InvalidListingStateException s => (StatusCodes.Status422UnprocessableEntity,
            l[s.MessageKey, l[$"Status.{s.Current}"].Value], Code(s.MessageKey)),
        DomainException d => (StatusCodes.Status422UnprocessableEntity, l[d.MessageKey, d.Args], Code(d.MessageKey)),

        BadHttpRequestException bad => (bad.StatusCode, l["Error.BadRequest"], null),
        _ => (StatusCodes.Status500InternalServerError, l["Error.Internal"], null)
    };

    /// <summary>Business errors carry their resource key as a stable code the client can switch on.</summary>
    private static IReadOnlyList<ApiError> Code(string key) => [new ApiError(string.Empty, string.Empty, key)];
}
