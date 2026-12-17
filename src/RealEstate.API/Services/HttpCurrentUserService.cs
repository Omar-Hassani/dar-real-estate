using RealEstate.Application.Common.Interfaces;
using RealEstate.Application.Common.Security;

namespace RealEstate.API.Services;

/// <summary>Reads the caller from the validated JWT (claims are not remapped: "sub", "role", ...).</summary>
public sealed class HttpCurrentUserService(IHttpContextAccessor accessor) : ICurrentUserService
{
    private HttpContext? Context => accessor.HttpContext;

    public Guid? UserId => Guid.TryParse(Context?.User.FindFirst(AppClaims.Subject)?.Value, out var id) ? id : null;

    public bool IsAuthenticated => Context?.User.Identity?.IsAuthenticated == true;

    public IReadOnlyCollection<string> Roles =>
        Context?.User.FindAll(AppClaims.Role).Select(c => c.Value).ToArray() ?? [];

    public bool IsInRole(string role) => Context?.User.IsInRole(role) == true;

    public string? IpAddress => Context?.Connection.RemoteIpAddress?.ToString();

    public string? UserAgent => Context?.Request.Headers.UserAgent.ToString() is { Length: > 0 } ua ? ua : null;
}
