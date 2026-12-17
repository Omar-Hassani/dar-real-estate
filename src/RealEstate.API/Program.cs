using RealEstate.API.Extensions;
using RealEstate.API.Realtime;
using RealEstate.Application;
using RealEstate.Infrastructure;
using Serilog;

// Bootstrap logger: captures startup failures before the host's logger exists.
Log.Logger = new LoggerConfiguration().WriteTo.Console().CreateBootstrapLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);

    builder.AddSerilogLogging();

    builder.Services
        .AddApplication(builder.Configuration)          // services, validators, mapping, business options
        .AddInfrastructure(builder.Configuration)       // EF Core, Identity, storage, SMS/email, maps, AI, jobs
        .AddApiControllers()                            // controllers, JSON, validation filter, exception handler
        .AddRealtime(builder.Configuration, builder.Environment) // SignalR hubs, presence, optional Redis backplane
        .AddJobsDashboard()                             // /hangfire behind a short admin cookie
        .AddApiLocalization()                           // ar (default) / en
        .AddJwtAuthentication(builder.Configuration)    // JWT bearer + policies
        .AddApiRateLimiting()
        .AddReverseProxySupport(builder.Configuration)   // X-Forwarded-For / -Proto (ForwardedHeaders:*)
        .AddFrontendCors(builder.Configuration)
        .AddApiVersioningSetup()
        .AddSwaggerDocumentation()
        .AddApiHealthChecks();

    var app = builder.Build();

    app.ConfigureValidationLocalization();
    app.UseApiPipeline();
    await app.InitializeDatabaseAsync();
    app.RegisterRecurringJobs();                        // Hangfire schedules (after the database is ready)

    await app.RunAsync();
}
catch (Exception ex) when (ex is not HostAbortedException) // HostAbortedException = EF tooling stopping the host
{
    Log.Fatal(ex, "Application terminated unexpectedly");
    throw;
}
finally
{
    await Log.CloseAndFlushAsync();
}

/// <summary>Exposed for WebApplicationFactory in integration tests.</summary>
public partial class Program;
