using System.Globalization;
using System.Net;
using Microsoft.AspNetCore.HttpOverrides;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Asp.Versioning;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using Microsoft.IdentityModel.Tokens;
using RealEstate.API.Authorization;
using RealEstate.API.Contracts;
using RealEstate.API.Filters;
using RealEstate.API.Infrastructure;
using RealEstate.API.Middlewares;
using RealEstate.API.Services;
using RealEstate.Application;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Application.Common.Localization;
using RealEstate.Application.Common.Security;
using RealEstate.Infrastructure.Identity;
using RealEstate.Infrastructure.Options;
using RealEstate.Infrastructure.Persistence;
using Serilog;

namespace RealEstate.API.Extensions;

public static class ServiceCollectionExtensions
{
    public const string CorsPolicy = "Frontend";

    public static class RateLimits
    {
        public const string Otp = "otp";
        public const string Auth = "auth";
        public const string ListingCreate = "listing-create";
        public const string Upload = "upload";
        public const string Report = "report";
        public const string Contact = "contact";
        public const string Refresh = "refresh";
        public const string PushTest = "push-test";
    }

    // ---------------- Logging ----------------

    /// <summary>Serilog configured from appsettings ("Serilog" section): Console + rolling File.</summary>
    public static WebApplicationBuilder AddSerilogLogging(this WebApplicationBuilder builder)
    {
        builder.Host.UseSerilog((context, services, config) => config
            .ReadFrom.Configuration(context.Configuration)
            .ReadFrom.Services(services)
            .Enrich.FromLogContext()
            .Enrich.WithProperty("Application", "RealEstate.API"));
        return builder;
    }

    // ---------------- MVC / JSON / validation ----------------

    public static IServiceCollection AddApiControllers(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUserService, HttpCurrentUserService>();
        services.AddExceptionHandler<GlobalExceptionHandler>();
        services.AddProblemDetails();

        services.AddControllers(o => o.Filters.Add<FluentValidationFilter>())
            .AddJsonOptions(o => ConfigureJson(o.JsonSerializerOptions))
            .ConfigureApiBehaviorOptions(o =>
            {
                // Model-binding errors (malformed JSON, wrong types) => same ApiResponse shape, localized.
                o.InvalidModelStateResponseFactory = context =>
                {
                    var l = context.HttpContext.RequestServices.GetRequiredService<IStringLocalizer<SharedResource>>();
                    var errors = context.ModelState
                        .Where(kv => kv.Value?.Errors.Count > 0)
                        .SelectMany(kv => kv.Value!.Errors.Select(_ => new ApiError(
                            JsonNamingPolicy.CamelCase.ConvertName(kv.Key.TrimStart('$', '.')), l["Error.BadRequest"])))
                        .ToList();
                    return new BadRequestObjectResult(ApiResponse.Fail(l["Error.Validation"], errors, context.HttpContext.TraceIdentifier));
                };
            });

        services.Configure<Microsoft.AspNetCore.Http.Json.JsonOptions>(o => ConfigureJson(o.SerializerOptions));
        return services;
    }

    public static void ConfigureJson(JsonSerializerOptions o)
    {
        o.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        o.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
        o.Converters.Add(new FlagsEnumArrayConverterFactory()); // must be before the string-enum converter
        o.Converters.Add(new JsonStringEnumConverter());
    }

    // ---------------- Localization ----------------

    /// <summary>
    /// Arabic (default) / English via Accept-Language or ?lang=. Only the UI culture changes per request
    /// (messages, localized names); the formatting culture stays invariant-English (Gregorian dates, Latin digits).
    /// </summary>
    public static IServiceCollection AddApiLocalization(this IServiceCollection services)
    {
        services.AddLocalization(o => o.ResourcesPath = "Resources");
        services.Configure<RequestLocalizationOptions>(o =>
        {
            o.DefaultRequestCulture = new RequestCulture(culture: Lang.English, uiCulture: Lang.Arabic);
            o.SupportedCultures = [new CultureInfo(Lang.English)];
            o.SupportedUICultures = [Lang.ArabicCulture, Lang.EnglishCulture];
            o.FallBackToParentUICultures = true;
            o.RequestCultureProviders =
            [
                new QueryStringRequestCultureProvider { QueryStringKey = "lang", UIQueryStringKey = "lang" },
                new AcceptLanguageHeaderRequestCultureProvider()
            ];
        });
        return services;
    }

    // ---------------- Authentication / authorization ----------------

    public static IServiceCollection AddJwtAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        var jwt = configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>() ?? new JwtOptions();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(o =>
            {
                o.MapInboundClaims = false; // keep "sub", "role" as issued
                o.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = jwt.Issuer,
                    ValidAudience = jwt.Audience,
                    IssuerSigningKey = JwtTokenService.CreateKey(jwt.SigningKey ?? string.Empty),
                    ValidateIssuerSigningKey = true,
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromSeconds(30),
                    NameClaimType = AppClaims.Name,
                    RoleClaimType = AppClaims.Role
                };
                // 401/403 in the same ApiResponse shape.
                o.Events = new JwtBearerEvents
                {
                    OnChallenge = async ctx =>
                    {
                        ctx.HandleResponse();
                        await WriteErrorAsync(ctx.HttpContext, StatusCodes.Status401Unauthorized, "Error.Unauthorized");
                    },
                    OnForbidden = ctx => WriteErrorAsync(ctx.HttpContext, StatusCodes.Status403Forbidden, "Error.Forbidden"),
                    // SignalR: the JWT arrives as ?access_token= on /hubs/* (WebSockets can't carry headers).
                    OnMessageReceived = Realtime.RealtimeExtensions.ReadHubAccessToken
                };
            });

        services.AddSingleton<IAuthorizationHandler, PhoneVerifiedHandler>();
        services.AddAuthorizationBuilder()
            .AddPolicy(Policies.PhoneVerified, p => p.RequireAuthenticatedUser().AddRequirements(new PhoneVerifiedRequirement()))
            .AddPolicy(Policies.CanModerate, p => p.RequireRole(Roles.Admin, Roles.Moderator))
            .AddPolicy(Policies.AdminOnly, p => p.RequireRole(Roles.Admin));

        return services;
    }

    // ---------------- Rate limiting ----------------

    /// <summary>
    /// Global limiter per client + strict named policies on sensitive endpoints.
    /// (The OTP service additionally enforces per-phone cooldown / hourly caps.)
    /// </summary>
    public static IServiceCollection AddApiRateLimiting(this IServiceCollection services)
    {
        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
                RateLimitPartition.GetTokenBucketLimiter(ClientKey(ctx), _ => new TokenBucketRateLimiterOptions
                {
                    TokenLimit = 200, TokensPerPeriod = 100, ReplenishmentPeriod = TimeSpan.FromSeconds(30), QueueLimit = 0
                }));

            o.AddPolicy(RateLimits.Otp, ctx => Fixed(ClientIp(ctx), 10, TimeSpan.FromHours(1)));
            o.AddPolicy(RateLimits.Auth, ctx => Fixed(ClientIp(ctx), 10, TimeSpan.FromMinutes(1)));
            o.AddPolicy(RateLimits.ListingCreate, ctx => Fixed(ClientKey(ctx), 20, TimeSpan.FromDays(1)));
            o.AddPolicy(RateLimits.Upload, ctx => Fixed(ClientKey(ctx), 60, TimeSpan.FromHours(1)));
            o.AddPolicy(RateLimits.Report, ctx => Fixed(ClientKey(ctx), 20, TimeSpan.FromHours(1)));
            o.AddPolicy(RateLimits.Contact, ctx => Fixed(ClientIp(ctx), 5, TimeSpan.FromHours(1)));
            o.AddPolicy(RateLimits.Refresh, ctx => Fixed(ClientIp(ctx), 120, TimeSpan.FromMinutes(1)));
            o.AddPolicy(RateLimits.PushTest, ctx => Fixed(ClientKey(ctx), 10, TimeSpan.FromHours(1)));

            o.OnRejected = async (ctx, ct) =>
            {
                if (ctx.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                    ctx.HttpContext.Response.Headers.RetryAfter = ((int)retryAfter.TotalSeconds).ToString(CultureInfo.InvariantCulture);
                await WriteErrorAsync(ctx.HttpContext, StatusCodes.Status429TooManyRequests, "Error.TooManyRequests");
            };
        });
        return services;

        static RateLimitPartition<string> Fixed(string key, int limit, TimeSpan window) =>
            RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = limit, Window = window, QueueLimit = 0
            });
    }

    private static string ClientIp(HttpContext ctx) => ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    /// <summary>Authenticated: per user; anonymous: per IP.</summary>
    private static string ClientKey(HttpContext ctx) =>
        ctx.User.FindFirstValue(AppClaims.Subject) is { } sub ? $"u:{sub}" : $"ip:{ClientIp(ctx)}";

    // ---------------- Reverse proxy ----------------

    /// <summary>
    /// Behind nginx / a load balancer / the SSR server, the client IP and https come in X-Forwarded-For / -Proto.
    /// Without this, every user shares the proxy's IP (per-IP rate limits would lock everyone out together),
    /// https redirection loops, and cookies decided by Request.IsHttps lose "Secure".
    /// Only the listed proxies are trusted; an empty list trusts any sender (only when the API is not reachable directly).
    /// </summary>
    public static IServiceCollection AddReverseProxySupport(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection("ForwardedHeaders");
        services.Configure<ForwardedHeadersOptions>(o =>
        {
            o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
            o.ForwardLimit = section.GetValue("ForwardLimit", 2); // e.g. nginx → SSR server → API

            var proxies = section.GetSection("KnownProxies").Get<string[]>() ?? [];
            var networks = section.GetSection("KnownNetworks").Get<string[]>() ?? [];
            if (proxies.Length > 0 || networks.Length > 0)
            {
                o.KnownProxies.Clear();
                o.KnownNetworks.Clear();
                foreach (var ip in proxies) o.KnownProxies.Add(IPAddress.Parse(ip));
                foreach (var cidr in networks)
                {
                    var parts = cidr.Split('/');
                    o.KnownNetworks.Add(new Microsoft.AspNetCore.HttpOverrides.IPNetwork(IPAddress.Parse(parts[0]), int.Parse(parts[1], CultureInfo.InvariantCulture)));
                }
            }
            else
            {
                // Trust whoever connects (container networks change addresses); safe only when the API port is private.
                o.KnownProxies.Clear();
                o.KnownNetworks.Clear();
            }
        });
        return services;
    }

    // ---------------- CORS / versioning / health ----------------

    public static IServiceCollection AddFrontendCors(this IServiceCollection services, IConfiguration configuration)
    {
        var origins = configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? ["http://localhost:4200"];
        services.AddCors(o => o.AddPolicy(CorsPolicy, p => p
            .WithOrigins(origins)
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials() // refresh-token cookie
            .WithExposedHeaders(CorrelationIdMiddleware.HeaderName, "Retry-After", "Content-Disposition")
            .SetPreflightMaxAge(TimeSpan.FromHours(1))));
        return services;
    }

    public static IServiceCollection AddApiVersioningSetup(this IServiceCollection services)
    {
        services.AddApiVersioning(o =>
            {
                o.DefaultApiVersion = new ApiVersion(1, 0);
                o.AssumeDefaultVersionWhenUnspecified = true;
                o.ReportApiVersions = true;
                o.ApiVersionReader = new UrlSegmentApiVersionReader();
            })
            .AddMvc()
            .AddApiExplorer(o =>
            {
                o.GroupNameFormat = "'v'VVV";
                o.SubstituteApiVersionInUrl = true;
            });
        return services;
    }

    public static IServiceCollection AddApiHealthChecks(this IServiceCollection services)
    {
        services.AddHealthChecks()
            .AddDbContextCheck<ApplicationDbContext>("database", tags: ["ready"]);
        return services;
    }

    private static Task WriteErrorAsync(HttpContext context, int status, string messageKey)
    {
        var l = context.RequestServices.GetRequiredService<IStringLocalizer<SharedResource>>();
        context.Response.StatusCode = status;
        return context.Response.WriteAsJsonAsync(ApiResponse.Fail(l[messageKey], null, context.TraceIdentifier));
    }
}
