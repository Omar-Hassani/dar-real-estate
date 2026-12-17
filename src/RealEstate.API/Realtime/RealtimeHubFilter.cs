using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Localization;
using RealEstate.Application;
using RealEstate.Application.Common.Exceptions;
using RealEstate.Application.Common.Localization;
using RealEstate.Application.Common.Security;
using RealEstate.Domain.Exceptions;

namespace RealEstate.API.Realtime;

/// <summary>Maps users to the "sub" claim, so Clients.User(id) reaches every device and tab of that user.</summary>
public sealed class HubUserIdProvider : IUserIdProvider
{
    public string? GetUserId(HubConnectionContext connection) => connection.User.FindFirst(AppClaims.Subject)?.Value;
}

/// <summary>
/// For every hub invocation:
/// 1. Language: the culture chosen at connect time (?lang=ar|en, then the token's "lang" claim) is applied, because
///    request localization only covers the initial HTTP request, not later WebSocket frames.
/// 2. Errors: application exceptions become a HubException whose message is JSON {"code","message"} with the text
///    translated — the same codes as the REST ApiResponse, so the client handles both alike. Unexpected errors are
///    logged and reported as a generic "Error.Internal".
/// </summary>
public sealed class RealtimeHubFilter(IStringLocalizer<SharedResource> l, ILogger<RealtimeHubFilter> logger) : IHubFilter
{
    private const string CultureKey = "culture";

    public Task OnConnectedAsync(HubLifetimeContext context, Func<HubLifetimeContext, Task> next)
    {
        var http = context.Context.GetHttpContext();
        var lang = http?.Request.Query["lang"].ToString();
        if (string.IsNullOrEmpty(lang)) lang = context.Context.User?.FindFirst(AppClaims.Language)?.Value;
        var culture = string.Equals(lang, Lang.English, StringComparison.OrdinalIgnoreCase) ? Lang.EnglishCulture : Lang.ArabicCulture;

        context.Context.Items[CultureKey] = culture;
        CultureInfo.CurrentUICulture = culture;
        return next(context);
    }

    public async ValueTask<object?> InvokeMethodAsync(HubInvocationContext invocation, Func<HubInvocationContext, ValueTask<object?>> next)
    {
        if (invocation.Context.Items.TryGetValue(CultureKey, out var value) && value is CultureInfo culture)
            CultureInfo.CurrentUICulture = culture;

        try
        {
            return await next(invocation);
        }
        catch (HubException)
        {
            throw;
        }
        catch (OperationCanceledException) when (invocation.Context.ConnectionAborted.IsCancellationRequested)
        {
            throw; // connection closed mid-call: nobody to answer
        }
        catch (Exception ex)
        {
            var (code, message) = Map(ex);
            if (code == "Error.Internal")
                logger.LogError(ex, "Hub method {Hub}.{Method} failed", invocation.Hub.GetType().Name, invocation.HubMethodName);
            else
                logger.LogInformation("Hub method {Method} rejected: {Code}", invocation.HubMethodName, code);

            throw new HubException(JsonSerializer.Serialize(new { code, message }, JsonSerializerOptions.Web));
        }
    }

    private (string Code, string Message) Map(Exception exception) => exception switch
    {
        NotFoundException nf => (nf.MessageKey, l["Error.NotFound", l[nf.EntityKey]]),
        ValidationException v => (v.MessageKey, v.Errors.FirstOrDefault()?.Message ?? l["Error.Validation"]),
        FluentValidation.ValidationException fv => ("Error.Validation", fv.Errors.FirstOrDefault()?.ErrorMessage ?? l["Error.Validation"]),
        AppException app => (app.MessageKey, l[app.MessageKey, app.Args]),
        DomainException d => (d.MessageKey, l[d.MessageKey, d.Args]),
        _ => ("Error.Internal", l["Error.Internal"])
    };
}
