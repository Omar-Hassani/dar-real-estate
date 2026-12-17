using Amazon.Runtime;
using Amazon.S3;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Application.Features.Admin;
using RealEstate.Application.Features.Search;
using RealEstate.Domain.Entities.Identity;
using RealEstate.Infrastructure.AI;
using RealEstate.Infrastructure.BackgroundJobs;
using RealEstate.Infrastructure.ExchangeRates;
using RealEstate.Infrastructure.Identity;
using RealEstate.Infrastructure.Imaging;
using RealEstate.Infrastructure.Maps;
using RealEstate.Infrastructure.Notifications;
using RealEstate.Infrastructure.Jobs;
using RealEstate.Application.Common.Jobs;
using Hangfire;
using Hangfire.SqlServer;
using Microsoft.Data.SqlClient;
using Microsoft.AspNetCore.DataProtection;
using StackExchange.Redis;
using RealEstate.Application.Features.Notifications;
using RealEstate.Infrastructure.Messaging;
using RealEstate.Infrastructure.Options;
using RealEstate.Infrastructure.Persistence;
using RealEstate.Infrastructure.Persistence.Interceptors;
using RealEstate.Infrastructure.Search;
using RealEstate.Infrastructure.Storage;

namespace RealEstate.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddMemoryCache();
        services.AddHybridCache();

        AddOptions(services, configuration);
        AddPersistence(services, configuration);
        AddIdentity(services, configuration);
        AddStorage(services, configuration);
        AddMessaging(services, configuration);
        AddExternalServices(services, configuration);
        AddExchangeRates(services, configuration);
        AddBackgroundJobs(services, configuration);

        return services;
    }

    private static void AddOptions(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<JwtOptions>().Bind(configuration.GetSection(JwtOptions.SectionName)).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<OtpOptions>().Bind(configuration.GetSection(OtpOptions.SectionName)).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<StorageOptions>().Bind(configuration.GetSection(StorageOptions.SectionName)).ValidateDataAnnotations().ValidateOnStart();
        services.Configure<SmsOptions>(configuration.GetSection(SmsOptions.SectionName));
        services.Configure<EmailOptions>(configuration.GetSection(EmailOptions.SectionName));
        services.Configure<MapsOptions>(configuration.GetSection(MapsOptions.SectionName));
        services.Configure<AiOptions>(configuration.GetSection(AiOptions.SectionName));
        services.Configure<SeedOptions>(configuration.GetSection(SeedOptions.SectionName));
        services.Configure<ExchangeRateOptions>(configuration.GetSection(ExchangeRateOptions.SectionName));
    }

    private static void AddPersistence(IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<AuditableEntityInterceptor>();
        services.AddScoped<NotificationDispatchInterceptor>();
        services.AddDbContext<ApplicationDbContext>((sp, options) =>
        {
            options.UseSqlServer(configuration.GetConnectionString("DefaultConnection"), sql =>
            {
                sql.UseNetTopologySuite();                         // geography <-> NTS Point
                sql.MigrationsAssembly(typeof(ApplicationDbContext).Assembly.FullName);
                sql.EnableRetryOnFailure(maxRetryCount: 3);
                sql.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery); // listing + media + amenities
            });
            options.AddInterceptors(
                sp.GetRequiredService<AuditableEntityInterceptor>(),
                sp.GetRequiredService<NotificationDispatchInterceptor>()); // after a successful save: broadcast + schedule
        });
        services.AddScoped<IApplicationDbContext>(sp => sp.GetRequiredService<ApplicationDbContext>());
    }

    private static void AddIdentity(IServiceCollection services, IConfiguration configuration)
    {
        AddKeyRing(services, configuration);

        services.AddIdentityCore<ApplicationUser>(o =>
            {
                o.User.RequireUniqueEmail = false;          // phone is the primary identifier
                o.SignIn.RequireConfirmedPhoneNumber = true;
                o.Password.RequiredLength = 8;
                o.Password.RequireDigit = true;
                o.Password.RequireLowercase = false;
                o.Password.RequireUppercase = false;
                o.Password.RequireNonAlphanumeric = false;
                o.Lockout.MaxFailedAccessAttempts = 5;
                o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                o.Lockout.AllowedForNewUsers = true;
            })
            .AddRoles<ApplicationRole>()
            .AddEntityFrameworkStores<ApplicationDbContext>()
            .AddDefaultTokenProviders();

        services.AddScoped<IJwtTokenService, JwtTokenService>();
        services.AddScoped<IRefreshTokenService, RefreshTokenService>();
        services.AddScoped<IOtpService, OtpService>();
        services.AddScoped<IdentitySeeder>();
    }

    /// <summary>
    /// Data Protection protects password-reset tokens, signed chat-image links and the /hangfire cookie. Its keys must
    /// survive restarts and be shared by every API instance, otherwise those links and cookies break after a deploy:
    /// Redis when SignalR:Redis:ConnectionString is set (scale-out), otherwise DataProtection:KeysPath (a mounted volume).
    /// Without either (local development) the framework default under the user profile is used.
    /// </summary>
    private static void AddKeyRing(IServiceCollection services, IConfiguration configuration)
    {
        var builder = services.AddDataProtection().SetApplicationName("Dar");

        var redis = configuration["SignalR:Redis:ConnectionString"];
        var keysPath = configuration["DataProtection:KeysPath"];
        if (!string.IsNullOrWhiteSpace(redis))
        {
            var options = ConfigurationOptions.Parse(redis);
            options.AbortOnConnectFail = false;
            // One shared connection (the factory runs on every key-ring access; connecting there would leak connections).
            var connection = new Lazy<IConnectionMultiplexer>(() => ConnectionMultiplexer.Connect(options));
            builder.PersistKeysToStackExchangeRedis(() => connection.Value.GetDatabase(), "dar:data-protection-keys");
        }
        else if (!string.IsNullOrWhiteSpace(keysPath))
        {
            builder.PersistKeysToFileSystem(new DirectoryInfo(keysPath));
        }
    }

    private static void AddStorage(IServiceCollection services, IConfiguration configuration)
    {
        var storage = configuration.GetSection(StorageOptions.SectionName).Get<StorageOptions>() ?? new StorageOptions();
        if (storage.Provider == StorageProvider.S3)
        {
            services.AddSingleton<IAmazonS3>(_ =>
            {
                var config = new AmazonS3Config { ForcePathStyle = true };
                if (!string.IsNullOrEmpty(storage.S3.ServiceUrl)) config.ServiceURL = storage.S3.ServiceUrl;
                if (!string.IsNullOrEmpty(storage.S3.Region)) config.AuthenticationRegion = storage.S3.Region;
                return new AmazonS3Client(new BasicAWSCredentials(storage.S3.AccessKey, storage.S3.SecretKey), config);
            });
            services.AddSingleton<IFileStorage, S3FileStorage>();
        }
        else
        {
            services.AddSingleton<IFileStorage, LocalFileStorage>();
        }

        services.AddSingleton<IImageProcessor, ImageSharpProcessor>();
        services.AddSingleton<IPrivateUrlSigner, DataProtectionUrlSigner>();
    }

    private static void AddMessaging(IServiceCollection services, IConfiguration configuration)
    {
        // Only the logging SMS sender exists in this phase; a real gateway plugs in here via SmsOptions.Provider.
        services.AddSingleton<ISmsSender, LoggingSmsSender>();

        var email = configuration.GetSection(EmailOptions.SectionName).Get<EmailOptions>() ?? new EmailOptions();
        if (email.Provider == MessagingProvider.Smtp) services.AddSingleton<IEmailSender, SmtpEmailSender>();
        else services.AddSingleton<IEmailSender, LoggingEmailSender>();
    }

    private static void AddExternalServices(IServiceCollection services, IConfiguration configuration)
    {
        var maps = configuration.GetSection(MapsOptions.SectionName).Get<MapsOptions>() ?? new MapsOptions();
        services.AddHttpClient<IGeocodingService, NominatimGeocodingService>(c =>
        {
            c.BaseAddress = new Uri(maps.NominatimBaseUrl);
            c.Timeout = TimeSpan.FromSeconds(maps.TimeoutSeconds);
            c.DefaultRequestHeaders.UserAgent.ParseAdd(maps.UserAgent);
        });

        services.AddSingleton<IFraudDetector, NullFraudDetector>();
        services.AddSingleton<IPriceEstimator, NullPriceEstimator>();
        services.AddSingleton<IListingTextSearch, SqlServerListingTextSearch>();
    }

    private static void AddExchangeRates(IServiceCollection services, IConfiguration configuration)
    {
        var o = configuration.GetSection(ExchangeRateOptions.SectionName).Get<ExchangeRateOptions>() ?? new ExchangeRateOptions();

        services.AddScoped<IExchangeRateService, ExchangeRateService>();
        services.AddScoped<IExchangeRateSynchronizer, ExchangeRateSynchronizer>();
        services.AddScoped<IListingPriceRecalculator, ListingPriceRecalculator>();

        // Registration order = priority order: LiraScope (primary), BankSyria (fallback / confirmation).
        services.AddHttpClient<LiraScopeRateProvider>(c =>
        {
            c.BaseAddress = new Uri(o.LiraScopeBaseUrl);
            c.Timeout = TimeSpan.FromSeconds(o.HttpTimeoutSeconds);
        });
        services.AddHttpClient<BankSyriaRateProvider>(c =>
        {
            c.BaseAddress = new Uri(o.BankSyriaBaseUrl);
            c.Timeout = TimeSpan.FromSeconds(o.HttpTimeoutSeconds);
        });
        services.AddTransient<IExchangeRateProvider>(sp => sp.GetRequiredService<LiraScopeRateProvider>());
        services.AddTransient<IExchangeRateProvider>(sp => sp.GetRequiredService<BankSyriaRateProvider>());
    }

    private static void AddBackgroundJobs(IServiceCollection services, IConfiguration configuration)
    {
        // Views are buffered in memory and flushed every minute: stays a BackgroundService (nothing to persist or retry).
        services.AddSingleton<BufferedViewCounter>();
        services.AddSingleton<IViewCounter>(sp => sp.GetRequiredService<BufferedViewCounter>());
        services.AddHostedService<ViewCountFlushJob>();

        // Browser push: real VAPID sender when keys are configured, otherwise a logging stand-in (push reported as off).
        var webPush = configuration.GetSection(WebPushOptions.SectionName).Get<WebPushOptions>() ?? new WebPushOptions();
        if (webPush.IsConfigured)
        {
            services.AddHttpClient(nameof(VapidWebPushSender), c => c.Timeout = TimeSpan.FromSeconds(15))
                // Long-lived singleton client: recycle connections so push-service DNS changes are picked up.
                .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) });
            services.AddSingleton<IWebPushSender>(sp => new VapidWebPushSender(
                sp.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(VapidWebPushSender)),
                sp.GetRequiredService<IOptions<WebPushOptions>>(),
                sp.GetRequiredService<ILogger<VapidWebPushSender>>()));
        }
        else
        {
            services.AddSingleton<IWebPushSender, LoggingWebPushSender>();
        }

        services.AddOptions<JobOptions>().Bind(configuration.GetSection(JobOptions.SectionName)).ValidateDataAnnotations().ValidateOnStart();
        var jobs = configuration.GetSection(JobOptions.SectionName).Get<JobOptions>() ?? new JobOptions();

        if (!jobs.Enabled)
        {
            // Tests / tooling: event jobs run in process; recurring jobs are not scheduled.
            services.AddSingleton<InProcessJobRunner>();
            services.AddHostedService<InProcessJobWorker>();
            services.AddSingleton<INotificationJobScheduler, InProcessNotificationJobScheduler>();
            services.AddSingleton<IBackgroundJobQueue, InProcessBackgroundJobQueue>();
            return;
        }

        var connectionString = configuration.GetConnectionString("DefaultConnection");
        services.AddHangfire(config => config
            .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
            .UseSimpleAssemblyNameTypeSerializer()
            .UseRecommendedSerializerSettings()
            .UseSqlServerStorage(() => new SqlConnection(connectionString), new SqlServerStorageOptions
            {
                SchemaName = jobs.Schema,
                PrepareSchemaIfNecessary = true,          // creates / upgrades the hangfire schema (outside EF migrations)
                CommandBatchMaxTimeout = TimeSpan.FromMinutes(5),
                SlidingInvisibilityTimeout = TimeSpan.FromMinutes(5),
                QueuePollInterval = TimeSpan.Zero,        // long polling: jobs start almost immediately
                UseRecommendedIsolationLevel = true,
                DisableGlobalLocks = true
            }));

        services.AddHangfireServer(o =>
        {
            o.Queues = JobQueues.All;
            o.WorkerCount = jobs.WorkerCount;
            o.ServerName = $"{Environment.MachineName}:{Environment.ProcessId}";
            o.SchedulePollingInterval = TimeSpan.FromSeconds(5); // quiet-hours deliveries leave on time
        });

        services.AddSingleton<INotificationJobScheduler, HangfireNotificationJobScheduler>();
        services.AddSingleton<IBackgroundJobQueue, HangfireBackgroundJobQueue>();
    }

    /// <summary>
    /// Creates / updates the recurring jobs. Called once at startup AFTER the database is ready (Hangfire creates its
    /// schema on first use). No-op when Jobs:Enabled is false.
    /// </summary>
    public static void RegisterRecurringJobs(IServiceProvider services)
    {
        if (!services.GetRequiredService<IOptions<JobOptions>>().Value.Enabled) return;
        RecurringJobSchedule.Register(
            services.GetRequiredService<IRecurringJobManager>(),
            services.GetRequiredService<IOptions<ExchangeRateOptions>>().Value);
    }
}
