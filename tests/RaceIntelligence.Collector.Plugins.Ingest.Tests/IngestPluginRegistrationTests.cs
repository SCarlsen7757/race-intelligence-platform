using System.Collections.Concurrent;
using System.Net;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Http.Resilience;
using RaceIntelligence.Collector.Plugins.Ingest;
using RaceIntelligence.Collector.Plugins.Ingest.Upload;
using RaceIntelligence.Collector.TestSupport;
using Shouldly;

namespace RaceIntelligence.Collector.Plugins.Ingest.Tests;

/// <summary>
/// Covers what <see cref="IngestPlugin.Register"/> configures on the ingest <c>HttpClient</c>.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Upload.IngestClientTests"/> cannot cover any of this: they construct an
/// <see cref="HttpClient"/> by hand around a fake handler, so they see nothing the DI registration
/// sets. That left the base address, the API key header and the HTTP version untested — the wiring
/// most likely to be silently wrong, because a mistake in it looks like a server problem.
/// </para>
/// </remarks>
public sealed class IngestPluginRegistrationTests
{
    private const string BaseUrl = "https://race-ingest.example.com/";
    private const string ApiKey = "test-collector-key";

    private static readonly KeyValuePair<string, string?>[] Settings =
    [
        new("Collector:Ingest:Enabled", "true"),
        new("Collector:Ingest:BaseUrl", BaseUrl),
        new("Collector:Ingest:ApiKey", ApiKey),
    ];

    /// <summary>
    /// With the handler that the collector really has, and the options that it asks for when it sends something.
    /// Options under a name that nothing reads would pass a test that only looks at the options.
    /// </summary>
    [Fact]
    public async Task Uploads_get_longer_than_the_framework_gives_them()
    {
        var timeouts = new ConcurrentBag<(TimeSpan Attempt, TimeSpan Total)>();

        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(Settings);
        builder.AddServiceDefaults();
        new IngestPlugin<FakeSample>().Register(builder);
        builder.Services.PostConfigureAll<HttpStandardResilienceOptions>(options =>
            timeouts.Add((options.AttemptTimeout.Timeout, options.TotalRequestTimeout.Timeout)));
        builder.Services.AddHttpClient(nameof(IIngestClient)).ConfigurePrimaryHttpMessageHandler(() => new AnsweringHandler());

        using var host = builder.Build();
        var client = host.Services.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(IIngestClient));
        using var response = await client.GetAsync("api/v1/recordings", TestContext.Current.CancellationToken);

        timeouts.ShouldNotBeEmpty("the request went through no resilience handler at all.");
        timeouts.Distinct().ShouldBe([(TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(120))]);
    }

    private sealed class AnsweringHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
    }

    private static HttpClient Client()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(Settings);

        new IngestPlugin<FakeSample>().Register(builder);

        // The typed client's name is the interface name, which is what
        // AddHttpClient<TClient, TImplementation> registers it under.
        return builder.Build().Services
            .GetRequiredService<IHttpClientFactory>().CreateClient(nameof(IIngestClient));
    }

    /// <summary>
    /// A remote collector points at a public origin rather than a LAN address, so the configured
    /// base address has to survive registration untouched — including its trailing slash, without
    /// which the relative request paths would replace the last segment rather than append to it.
    /// </summary>
    [Fact]
    public void The_configured_base_address_is_used() =>
        Client().BaseAddress.ShouldBe(new Uri(BaseUrl));

    [Fact]
    public void The_api_key_is_sent_as_a_header() =>
        Client().DefaultRequestHeaders.GetValues("X-Api-Key").ShouldHaveSingleItem().ShouldBe(ApiKey);

    /// <summary>
    /// HTTP/2 is requested so the tunnel leg negotiates h2 over TLS, and
    /// <see cref="HttpVersionPolicy.RequestVersionOrLower"/> so the cleartext LAN leg — which
    /// serves HTTP/1.1 only — downgrades instead of failing.
    /// </summary>
    [Fact]
    public void Http2_is_requested_but_not_required()
    {
        var client = Client();

        client.DefaultRequestVersion.ShouldBe(HttpVersion.Version20);
        client.DefaultVersionPolicy.ShouldBe(HttpVersionPolicy.RequestVersionOrLower);
    }
}
