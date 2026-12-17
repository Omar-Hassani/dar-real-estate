using System.Security.Cryptography;
using Hangfire;
using Hangfire.Dashboard;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using RealEstate.Application.Common.Options;
using RealEstate.Application.Common.Security;
using RealEstate.Domain.Entities.Identity;
using RealEstate.Infrastructure.Jobs;

namespace RealEstate.API.Realtime;

/// <summary>
/// Access to the Hangfire dashboard (design D3). A browser navigating to /hangfire cannot send the in-memory JWT, so an
/// admin first calls POST /api/v1/admin/jobs/dashboard-session, which sets a short-lived HttpOnly cookie valid only
/// under /hangfire. The cookie holds a Data Protection token (user id + expiry); every dashboard request re-checks
/// that the user is still an active admin.
/// </summary>
public sealed class JobsDashboardSession(IDataProtectionProvider dataProtection, TimeProvider clock)
{
    public const string CookieName = "dar_jobs";
    public const string Path = "/hangfire";
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);

    private readonly ITimeLimitedDataProtector _protector =
        dataProtection.CreateProtector("RealEstate.JobsDashboard.v1").ToTimeLimitedDataProtector();

    public DateTime Issue(HttpResponse response, Guid userId, bool secure)
    {
        var expires = clock.GetUtcNow().Add(Lifetime);
        response.Cookies.Append(CookieName, _protector.Protect(userId.ToString("N"), Lifetime), new CookieOptions
        {
            HttpOnly = true,
            Secure = secure,
            SameSite = SameSiteMode.Strict, // the site and the API are the same site (ports / subdomains don't matter)
            Path = Path,
            Expires = expires,
            IsEssential = true
        });
        return expires.UtcDateTime;
    }

    public Guid? Read(HttpRequest request)
    {
        if (!request.Cookies.TryGetValue(CookieName, out var token) || string.IsNullOrEmpty(token)) return null;
        try
        {
            return Guid.TryParseExact(_protector.Unprotect(token), "N", out var id) ? id : null;
        }
        catch (CryptographicException)
        {
            return null; // expired or forged
        }
    }
}

/// <summary>Dashboard gate: valid session cookie + the user is still an unlocked admin.</summary>
public sealed class JobsDashboardAuthorizationFilter : IDashboardAsyncAuthorizationFilter
{
    public async Task<bool> AuthorizeAsync(DashboardContext context)
    {
        var http = context.GetHttpContext();
        var session = http.RequestServices.GetRequiredService<JobsDashboardSession>();
        if (session.Read(http.Request) is not { } userId) return false;

        var users = http.RequestServices.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.FindByIdAsync(userId.ToString());
        return user is { IsDeleted: false } && !await users.IsLockedOutAsync(user) && await users.IsInRoleAsync(user, Roles.Admin);
    }
}

public static class JobsDashboardExtensions
{
    public static IServiceCollection AddJobsDashboard(this IServiceCollection services)
    {
        services.AddSingleton<JobsDashboardSession>();
        return services;
    }

    /// <summary>Creates / updates the recurring jobs. A database outage at startup is logged; the next start retries.</summary>
    public static WebApplication RegisterRecurringJobs(this WebApplication app)
    {
        try
        {
            RealEstate.Infrastructure.DependencyInjection.RegisterRecurringJobs(app.Services);
        }
        catch (Exception ex)
        {
            app.Logger.LogError(ex, "Could not register the recurring jobs");
        }
        return app;
    }

    /// <summary>Maps /hangfire when the Hangfire server is enabled.</summary>
    public static WebApplication MapJobsDashboard(this WebApplication app)
    {
        if (!app.Services.GetRequiredService<IOptions<JobOptions>>().Value.Enabled) return app;

        var site = app.Services.GetRequiredService<IOptions<SiteOptions>>().Value;
        app.MapHangfireDashboard(JobsDashboardSession.Path, new DashboardOptions
        {
            Authorization = [],                                     // drop the default "local requests only" filter
            AsyncAuthorization = [new JobsDashboardAuthorizationFilter()],
            DashboardTitle = "Dar — Background jobs",
            AppPath = $"{site.PublicUrl.TrimEnd('/')}/ar/admin",    // "back to site" link
            DisplayStorageConnectionString = false,
            StatsPollingInterval = 5000
        });
        return app;
    }
}
