using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using RaceIntelligence.Collector.Abstractions;
using RaceIntelligence.Collector.Plugins.Ingest;
using RaceIntelligence.Collector.Plugins.Ingest.Upload;
using RaceIntelligence.RaceRoom.Telemetry;

namespace RaceIntelligence.Simulator.RaceRoom;

/// <summary>Stores a simulated race, but only on a server that says it wants one.</summary>
internal sealed class SimulatedIngestPlugin : ITelemetryPlugin
{
    private readonly IngestPlugin<RaceRoomReading> _ingest = new();

    public string Id => _ingest.Id;

    public void Register(IHostApplicationBuilder builder)
    {
        builder.Services.AddHttpClient<PermissionToStore>((services, client) =>
        {
            var options = services.GetRequiredService<IOptions<IngestOptions>>().Value;
            client.BaseAddress = new Uri(options.BaseUrl);
            client.DefaultRequestHeaders.Add("X-Api-Key", options.ApiKey);
        }).ConfigurePrimaryHttpMessageHandler(ToThisServerOnly);
        // Before the one that uploads. They start in this order, and an error stops the start.
        builder.Services.AddHostedService<AsksFirst>();
        _ingest.Register(builder);
        builder.Services.AddHttpClient(nameof(IIngestClient)).ConfigurePrimaryHttpMessageHandler(ToThisServerOnly);
    }

    // The yes of one server is not the yes of another that it sends us to.
    private static SocketsHttpHandler ToThisServerOnly() => new() { AllowAutoRedirect = false };

    private sealed class AsksFirst(PermissionToStore permission) : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken) => permission.AskAsync(cancellationToken);

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}

/// <summary>
/// Asks before anything is sent, because a server from before simulated sessions were refused would
/// just store them, and nothing there is ever deleted.
/// </summary>
internal sealed class PermissionToStore(HttpClient client)
{
    public async Task AskAsync(CancellationToken cancellationToken)
    {
        using var response = await client.GetAsync("api/v1/simulated", cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.NoContent)
        {
            return;
        }

        throw new StoringRefusedException(response.StatusCode is HttpStatusCode.Unauthorized
            ? $"{client.BaseAddress} does not know the key in Collector__Ingest__ApiKey. Nothing was sent."
            : $"{client.BaseAddress} does not take simulated sessions (HTTP {(int)response.StatusCode}). Nothing was sent. "
                + "A server for tests allows them with Ingest__AllowSimulated=true.");
    }
}

internal sealed class StoringRefusedException(string message) : Exception(message);
