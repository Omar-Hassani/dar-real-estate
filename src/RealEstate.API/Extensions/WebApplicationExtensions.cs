using System.Text.Json;
using FluentValidation;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using RealEstate.API.Middlewares;
using RealEstate.API.Realtime;
using RealEstate.Application;
using RealEstate.Application.Common.Security;
using RealEstate.Infrastructure.Identity;
using RealEstate.Infrastructure.Options;
using RealEstate.Infrastructure.Persistence;
using Serilog;

namespace RealEstate.API.Extensions;

public static class WebApplicationExtensions
{
    /// <summary>Middleware order matters: errors → logging → CORS → localization → auth → rate limits → endpoints.</summary>
    public static WebApplication UseApiPipeline(this WebApplication app)
    {
        // Behind a reverse proxy: real client IP + scheme first, so everything below (rate limits, logs, https
        // redirection, Secure cookies) sees them. Enabled with ForwardedHeaders:Enabled.
        if (app.Configuration.GetValue<bool>("ForwardedHeaders:Enabled")) app.UseForwardedHeaders();

        app.UseMiddleware<CorrelationIdMiddleware>();
        // Localization FIRST: the culture is an AsyncLocal that only flows *down* the pipeline, so the exception
        // handler (and request logging) must run inside it to produce messages in the request language.
        app.UseRequestLocalization();
        // Request logging wraps the exception handler, so it logs the FINAL status (e.g. 422), not a raw 500.
        app.UseSerilogRequestLogging(o =>
        {
            o.MessageTemplate = "HTTP {RequestMethod} {RequestPath} responded {StatusCode} in {Elapsed:0} ms";
            o.EnrichDiagnosticContext = (diag, http) =>
            {
                diag.Set("UserId", http.User.FindFirst(AppClaims.Subject)?.Value ?? "anonymous");
                diag.Set("ClientIp", http.Connection.RemoteIpAddress?.ToString() ?? "unknown");
                diag.Set("UserAgent", http.Request.Headers.UserAgent.ToString());
            };
        });
        app.UseExceptionHandler();

        if (app.Environment.IsDevelopment()) app.UseSwaggerDocumentation();
        else app.UseHsts();

        app.UseHttpsRedirection();
        app.UseLocalUploads();
        app.UseCors(ServiceCollectionExtensions.CorsPolicy);
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseRateLimiter();

        app.MapControllers();
        app.MapRealtimeHubs();
        app.MapJobsDashboard();
        app.MapHealthEndpoints();
        return app;
    }

    /// <summary>Serves locally stored public uploads at /uploads (Local storage provider only).</summary>
    private static void UseLocalUploads(this WebApplication app)
    {
        var storage = app.Services.GetRequiredService<IOptions<StorageOptions>>().Value;
        if (storage.Provider != StorageProvider.Local) return;

        var root = Path.GetFullPath(Path.Combine(app.Environment.ContentRootPath, storage.Local.PublicRootPath));
        Directory.CreateDirectory(root);
        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = new PhysicalFileProvider(root),
            RequestPath = "/uploads",
            OnPrepareResponse = ctx => ctx.Context.Response.Headers.CacheControl = "public, max-age=31536000, immutable"
        });
    }

    /// <summary>/health/live = process is up; /health/ready = dependencies (SQL Server) reachable.</summary>
    private static void MapHealthEndpoints(this WebApplication app)
    {
        app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).DisableRateLimiting();
        app.MapHealthChecks("/health/ready", new HealthCheckOptions
        {
            Predicate = c => c.Tags.Contains("ready"),
            ResponseWriter = async (ctx, report) =>
            {
                ctx.Response.ContentType = "application/json";
                await ctx.Response.WriteAsync(JsonSerializer.Serialize(new
                {
                    status = report.Status.ToString(),
                    durationMs = report.TotalDuration.TotalMilliseconds,
                    checks = report.Entries.Select(e => new { name = e.Key, status = e.Value.Status.ToString(), e.Value.Description })
                }, JsonSerializerOptions.Web));
            }
        }).DisableRateLimiting();
    }

    /// <summary>
    /// FluentValidation localization: messages follow CurrentUICulture (built-in Arabic/English),
    /// field display names come from resources ("Field.{Property}"), error paths are camelCase.
    /// </summary>
    public static WebApplication ConfigureValidationLocalization(this WebApplication app)
    {
        var l = app.Services.GetRequiredService<IStringLocalizer<SharedResource>>();
        ValidatorOptions.Global.LanguageManager.Enabled = true;
        ValidatorOptions.Global.PropertyNameResolver = (_, member, expression) =>
            member is null ? null : JsonNamingPolicy.CamelCase.ConvertName(member.Name);
        ValidatorOptions.Global.DisplayNameResolver = (_, member, _) =>
        {
            if (member is null) return null;
            var localized = l[$"Field.{member.Name}"];
            return localized.ResourceNotFound ? member.Name : localized.Value;
        };
        return app;
    }

    /// <summary>Development convenience: apply migrations (Database:MigrateOnStartup) and seed the first admin.</summary>
    public static async Task InitializeDatabaseAsync(this WebApplication app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
        try
        {
            if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                await db.Database.MigrateAsync();
            }
            await scope.ServiceProvider.GetRequiredService<IdentitySeeder>().SeedAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            // The API still starts (health/ready reports the database as unhealthy).
            logger.LogError(ex, "Database initialization failed");
        }
    }
}
