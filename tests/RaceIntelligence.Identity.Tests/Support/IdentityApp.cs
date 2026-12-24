using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using RaceIntelligence.Identity.Api.Auth;
using RaceIntelligence.Identity.Client;
using Serilog.Core;
using Serilog.Events;

namespace RaceIntelligence.Identity.Tests.Support;

/// <summary>The real service, as it runs in production, on a database of its own.</summary>
public sealed class IdentityApp : WebApplicationFactory<Program>, ILogEventSink
{
    public const string AdminName = "admin";

    public const string ServiceKey = "test-service-key";

    private readonly string _connectionString;
    private readonly string? _webRoot;

    public IdentityApp(string connectionString, string? webRoot = null)
    {
        _connectionString = connectionString;
        _webRoot = webRoot;

        // The login cookie is only ever sent over HTTPS.
        ClientOptions.BaseAddress = new Uri("https://localhost");
    }

    /// <summary>Unique per app, so no real password ends up in the tests.</summary>
    public string AdminPassword { get; } = Guid.NewGuid().ToString("N");

    /// <summary>What <see cref="KnownKey"/> adds. Nothing does so by itself.</summary>
    public string ChosenKey { get; } = CollectorKeyFormat.Create();

    /// <summary>The code from the log, as whoever sets up the portal reads it.</summary>
    public string? SetupCode { get; private set; }

    public void Emit(LogEvent logEvent)
    {
        if (logEvent.Properties.TryGetValue("SetupCode", out var code) && code is ScalarValue { Value: string value })
        {
            SetupCode = value;
        }
    }

    /// <summary>A browser showing the portal, with nobody signed in.</summary>
    public HttpClient CreateBrowser()
    {
        var browser = CreateClient();
        browser.DefaultRequestHeaders.Add("Sec-Fetch-Site", "same-origin");
        return browser;
    }

    public async Task<HttpClient> CreateFirstAdminAsync()
    {
        var browser = CreateBrowser();
        using var response = await browser.PostAsJsonAsync(
            "/api/v1/setup", new { code = SetupCode, userName = AdminName, password = AdminPassword });
        response.EnsureSuccessStatusCode();
        return browser;
    }

    /// <summary>What an ingest API or the live hub calls with.</summary>
    public HttpClient CreateService(string serviceKey = ServiceKey)
    {
        var service = CreateClient();
        service.DefaultRequestHeaders.Add(ServiceKeyFilter.HeaderName, serviceKey);
        return service;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");
        if (_webRoot is not null)
        {
            builder.UseWebRoot(_webRoot);
        }

        builder.UseSetting("ConnectionStrings:identity", _connectionString);
        builder.UseSetting("Identity:ServiceKey", ServiceKey);
        builder.UseSetting("Identity:Sims:raceroom", "RaceRoom");
        builder.UseSetting(KnownKey.SettingName, ChosenKey);
        builder.ConfigureTestServices(services => services.AddSingleton<ILogEventSink>(this));
    }
}
