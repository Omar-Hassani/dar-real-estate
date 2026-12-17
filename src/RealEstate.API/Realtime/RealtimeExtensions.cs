using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using RealEstate.API.Extensions;
using RealEstate.Application.Common.Realtime;
using StackExchange.Redis;

namespace RealEstate.API.Realtime;

public static class RealtimeExtensions
{
    public const string HubsPathPrefix = "/hubs";
    private const string RedisConnectionKey = "SignalR:Redis:ConnectionString";

    /// <summary>
    /// SignalR hubs, JSON protocol with the API's JSON settings, the culture / error filter, and presence.
    /// When SignalR:Redis:ConnectionString is set: Redis backplane (scale-out) + Redis presence; otherwise both in memory.
    /// </summary>
    public static IServiceCollection AddRealtime(this IServiceCollection services, IConfiguration configuration, IHostEnvironment env)
    {
        var signalR = services
            .AddSignalR(o =>
            {
                o.EnableDetailedErrors = env.IsDevelopment();
                o.MaximumReceiveMessageSize = 32 * 1024; // text messages only; images go through REST
                o.KeepAliveInterval = TimeSpan.FromSeconds(15);
                o.ClientTimeoutInterval = TimeSpan.FromSeconds(40);
                o.AddFilter<RealtimeHubFilter>();
            })
            .AddJsonProtocol(o => ServiceCollectionExtensions.ConfigureJson(o.PayloadSerializerOptions));

        services.AddSingleton<IUserIdProvider, HubUserIdProvider>();
        services.AddSingleton<IRealtimeNotifier, SignalRRealtimeNotifier>();

        var redis = configuration[RedisConnectionKey];
        if (!string.IsNullOrWhiteSpace(redis))
        {
            var options = ConfigurationOptions.Parse(redis);
            options.AbortOnConnectFail = false; // start even if Redis is briefly down; reconnects in the background
            options.ClientName = "dar-api";

            signalR.AddStackExchangeRedis(o =>
            {
                o.Configuration = options.Clone();
                o.Configuration.ChannelPrefix = RedisChannel.Literal("dar:signalr");
            });
            services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(options));
            services.AddSingleton<RedisPresenceTracker>();
            services.AddSingleton<IPresenceTracker>(sp => sp.GetRequiredService<RedisPresenceTracker>());
            services.AddHostedService(sp => sp.GetRequiredService<RedisPresenceTracker>());
        }
        else
        {
            services.AddSingleton<IPresenceTracker, InMemoryPresenceTracker>();
        }

        return services;
    }

    public static WebApplication MapRealtimeHubs(this WebApplication app)
    {
        app.MapHub<NotificationHub>(NotificationHub.Path, ConfigureEndpoint).RequireCors(ServiceCollectionExtensions.CorsPolicy);
        app.MapHub<ChatHub>(ChatHub.Path, ConfigureEndpoint).RequireCors(ServiceCollectionExtensions.CorsPolicy);
        return app;

        static void ConfigureEndpoint(HttpConnectionDispatcherOptions o)
        {
            // WebSockets first; SSE / long polling remain as fallbacks for restrictive proxies.
            o.Transports = HttpTransportType.WebSockets | HttpTransportType.ServerSentEvents | HttpTransportType.LongPolling;
            // A connection stays authorized only until its access token expires; the client then reconnects with a fresh one.
            o.CloseOnAuthenticationExpiration = true;
        }
    }

    /// <summary>
    /// Browsers can't set the Authorization header on WebSocket / SSE requests, so the SignalR client sends the JWT
    /// as ?access_token=. Accepted only on hub paths (it never leaks into normal API URLs / logs).
    /// </summary>
    public static Task ReadHubAccessToken(Microsoft.AspNetCore.Authentication.JwtBearer.MessageReceivedContext context)
    {
        var token = context.Request.Query["access_token"];
        if (!string.IsNullOrEmpty(token) && context.HttpContext.Request.Path.StartsWithSegments(HubsPathPrefix))
            context.Token = token;
        return Task.CompletedTask;
    }
}
