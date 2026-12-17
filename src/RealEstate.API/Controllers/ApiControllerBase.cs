using System.Diagnostics;
using Asp.Versioning;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using RealEstate.API.Contracts;
using RealEstate.Application;
using RealEstate.Application.Common.Interfaces;

namespace RealEstate.API.Controllers;

/// <summary>
/// Base controller: versioned route, JSON in/out, and helpers that wrap results in <see cref="ApiResponse{T}"/>.
/// Controllers stay thin: bind → call a service → wrap. No business logic here.
/// </summary>
[ApiController]
[ApiVersion("1.0")]
[Produces("application/json")]
public abstract class ApiControllerBase : ControllerBase
{
    private IStringLocalizer<SharedResource>? _localizer;

    protected IStringLocalizer<SharedResource> L =>
        _localizer ??= HttpContext.RequestServices.GetRequiredService<IStringLocalizer<SharedResource>>();

    protected string TraceId => Activity.Current?.Id ?? HttpContext.TraceIdentifier;

    protected ActionResult<ApiResponse<T>> Success<T>(T data, string? messageKey = null, params object[] args) =>
        Ok(ApiResponse.Ok(data, Localize(messageKey, args), TraceId));

    protected ActionResult<ApiResponse<object>> Success(string? messageKey = null, params object[] args) =>
        Ok(ApiResponse.Ok(Localize(messageKey, args), TraceId));

    protected ActionResult<ApiResponse<T>> Created<T>(string actionName, object routeValues, T data, string? messageKey = null) =>
        CreatedAtAction(actionName, routeValues, ApiResponse.Ok(data, Localize(messageKey, []), TraceId));

    /// <summary>Maps an uploaded IFormFile to the framework-agnostic Application type.</summary>
    protected static FileUpload ToUpload(IFormFile file) =>
        new(file.OpenReadStream(), Path.GetFileName(file.FileName), file.ContentType, file.Length);

    private string? Localize(string? key, object[] args) => key is null ? null : L[key, args].Value;
}
