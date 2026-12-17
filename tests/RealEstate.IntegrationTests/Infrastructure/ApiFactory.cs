using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RealEstate.API.Extensions;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Domain.Enums;
using Testcontainers.MsSql;

namespace RealEstate.IntegrationTests.Infrastructure;

/// <summary>
/// Runs only when RUN_INTEGRATION_TESTS=1 (needs Docker, or TEST_SQL_CONNECTION pointing to a SQL Server).
/// </summary>
public sealed class IntegrationFactAttribute : FactAttribute
{
    public IntegrationFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("RUN_INTEGRATION_TESTS") != "1")
            Skip = "Set RUN_INTEGRATION_TESTS=1 (requires Docker or TEST_SQL_CONNECTION).";
    }
}

/// <summary>Captures OTP messages instead of sending them.</summary>
public sealed class CapturingSmsSender : ISmsSender
{
    public ConcurrentDictionary<string, string> LastMessage { get; } = new();

    public Task SendAsync(string phoneNumber, string message, OtpChannel channel, CancellationToken ct)
    {
        LastMessage[phoneNumber] = message;
        return Task.CompletedTask;
    }

    public string LastCode(string e164) =>
        System.Text.RegularExpressions.Regex.Match(LastMessage[e164], @"(?<![\d+])\d{6}(?!\d)").Value;
}

/// <summary>
/// Boots the real API (all middleware, EF Core, Identity, migrations) against a real SQL Server:
/// TEST_SQL_CONNECTION (e.g. LocalDB) if set, otherwise a disposable Testcontainers SQL Server.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string AdminPhone = "0999000009";
    public const string AdminPassword = "Admin12345";

    private MsSqlContainer? _container;
    private string _connectionString = default!;
    public CapturingSmsSender Sms { get; } = new();

    public static bool Enabled => Environment.GetEnvironmentVariable("RUN_INTEGRATION_TESTS") == "1";

    public async Task InitializeAsync()
    {
        if (!Enabled) return; // tests are skipped: don't start Docker / SQL Server

        var external = Environment.GetEnvironmentVariable("TEST_SQL_CONNECTION");
        if (!string.IsNullOrEmpty(external))
        {
            // Unique database per test run on the provided server.
            _connectionString = $"{external.TrimEnd(';')};Database=RealEstate_IT_{Guid.NewGuid():N}";
        }
        else
        {
            _container = new MsSqlBuilder().WithImage("mcr.microsoft.com/mssql/server:2022-latest").Build();
            await _container.StartAsync();
            _connectionString = _container.GetConnectionString();
        }

        // Environment variables are read by Program's configuration before services are built.
        Set("ConnectionStrings__DefaultConnection", _connectionString);
        Set("Jwt__SigningKey", new string('t', 64));
        Set("Database__MigrateOnStartup", "true");
        Set("ExchangeRates__AutoSyncEnabled", "false");
        Set("Jobs__Enabled", "false"); // no Hangfire server in tests: event jobs run in process
        Set("Search__UseFullTextSearch", "false");
        Set("Seed__AdminPhone", AdminPhone);
        Set("Seed__AdminPassword", AdminPassword);
        Set("Storage__Local__PublicRootPath", Path.Combine(Path.GetTempPath(), "realestate-it", "public"));
        Set("Storage__Local__PrivateRootPath", Path.Combine(Path.GetTempPath(), "realestate-it", "private"));

        _ = Server; // boot (runs migrations + seeding)
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ISmsSender>();
            services.AddSingleton<ISmsSender>(Sms);
        });
    }

    public new async Task DisposeAsync()
    {
        if (!Enabled) return;
        if (_container is not null)
        {
            await _container.DisposeAsync();
        }
        else
        {
            // Drop the per-run database on the external server.
            using var scope = Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<RealEstate.Infrastructure.Persistence.ApplicationDbContext>();
            await db.Database.EnsureDeletedAsync();
        }
        await base.DisposeAsync();
    }

    public HttpClient CreateApiClient(string? token = null, string language = "en")
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost/api/v1/") });
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd(language);
        client.DefaultRequestHeaders.Add("X-Client-Type", "mobile");
        if (token is not null) client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    public static readonly JsonSerializerOptions Json = CreateJson();

    private static JsonSerializerOptions CreateJson()
    {
        var o = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        ServiceCollectionExtensions.ConfigureJson(o);
        return o;
    }

    private static void Set(string key, string value) => Environment.SetEnvironmentVariable(key, value);
}

public static class HttpExtensions
{
    public static async Task<(HttpResponseMessage Response, JsonElement Body)> SendJsonAsync(
        this HttpClient client, HttpMethod method, string url, object? body = null)
    {
        using var request = new HttpRequestMessage(method, url);
        if (body is not null) request.Content = JsonContent.Create(body, options: ApiFactory.Json);
        var response = await client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        var json = string.IsNullOrEmpty(text) ? default : JsonDocument.Parse(text).RootElement.Clone();
        return (response, json);
    }

    public static JsonElement Data(this JsonElement body) => body.GetProperty("data");
}

/// <summary>
/// All integration tests share ONE API host: the host is configured through process-wide environment variables and
/// Serilog's bootstrap logger can be frozen only once per process, so two hosts cannot run side by side.
/// </summary>
[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<ApiFactory>
{
    public const string Name = "api";
}
