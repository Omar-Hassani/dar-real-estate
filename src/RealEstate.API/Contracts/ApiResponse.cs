namespace RealEstate.API.Contracts;

/// <summary>Unified envelope for every API response (success and error).</summary>
public sealed class ApiResponse<T>
{
    public bool Success { get; init; }
    public T? Data { get; init; }
    /// <summary>Localized human-readable message (Accept-Language).</summary>
    public string? Message { get; init; }
    /// <summary>Field-level errors (validation) — null on success.</summary>
    public IReadOnlyList<ApiError>? Errors { get; init; }
    /// <summary>Correlates the response with server logs.</summary>
    public string? TraceId { get; init; }
}

/// <param name="Field">camelCase field path ("price", "location.lat"), empty for general errors.</param>
/// <param name="Code">Stable machine-readable code for the client (e.g. "NotEmptyValidator", "Listing.NoPhotos").</param>
public sealed record ApiError(string Field, string Message, string? Code = null);

public static class ApiResponse
{
    public static ApiResponse<T> Ok<T>(T data, string? message = null, string? traceId = null) =>
        new() { Success = true, Data = data, Message = message, TraceId = traceId };

    public static ApiResponse<object> Ok(string? message = null, string? traceId = null) =>
        new() { Success = true, Message = message, TraceId = traceId };

    public static ApiResponse<object> Fail(string message, IReadOnlyList<ApiError>? errors = null, string? traceId = null) =>
        new() { Success = false, Message = message, Errors = errors, TraceId = traceId };
}

/// <summary>Result of a single-file upload.</summary>
public sealed record UploadedFileDto(string Url);
