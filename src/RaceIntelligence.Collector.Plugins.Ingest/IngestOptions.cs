using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;
using RaceIntelligence.Collector.Abstractions;

namespace RaceIntelligence.Collector.Plugins.Ingest;

/// <summary>
/// Configuration for the archive plugin: batched upload to the ingest API, bound from
/// <c>Collector:Ingest</c>.
/// </summary>
public sealed class IngestOptions
{
    /// <summary>The configuration section this type binds to.</summary>
    public const string SectionName = $"{CollectorOptions.SectionName}:{PluginId}";

    /// <summary>The plugin's id, and the name of its configuration block under <c>Collector</c>.</summary>
    public const string PluginId = "Ingest";

    /// <summary>
    /// Base URL of the ingest API. Must end with a trailing slash so relative request paths
    /// (<c>api/v1/recordings</c>, ...) combine correctly with <see cref="HttpClient.BaseAddress"/>.
    /// </summary>
    /// <remarks>
    /// Accepts either a concrete address (<c>http://home-server:8080/raceroom/ingest/</c>) for a server, or a service-discovery name (<c>https+http://ingest-api/</c>) when something —
    /// Aspire's AppHost in the local dev loop — resolves logical service names for us.
    /// </remarks>
    [ServiceUrl]
    public string BaseUrl { get; init; } = string.Empty;

    /// <summary>
    /// The driver's collector key, sent as the <c>X-Api-Key</c> header on every request. Never commit a real one.
    /// </summary>
    public string ApiKey { get; init; } = string.Empty;

    /// <summary>
    /// Maximum number of queued items. When it is reached, new samples are dropped and counted, and the game is
    /// still read. Session and lap events have extra space.
    /// </summary>
    [Range(1, int.MaxValue)]
    public int BufferCapacity { get; init; } = 20_000;

    /// <summary>
    /// Maximum number of samples in a single upload batch, regardless of age.
    /// </summary>
    [Range(1, 10_000)]
    public int MaxBatchSize { get; init; } = 500;

    /// <summary>
    /// Maximum time a batch is allowed to sit open before <see cref="Upload.TelemetryUploadService{TSample}"/>
    /// flushes it, regardless of size — guarantees a slow-filling batch still uploads promptly.
    /// </summary>
    [Range(typeof(TimeSpan), "00:00:00.100", "00:01:00")]
    public TimeSpan MaxBatchAge { get; init; } = TimeSpan.FromSeconds(2);
}

/// <summary>
/// Validates the rules that depend on the plugin being switched on, which cannot be expressed as
/// attributes.
/// </summary>
/// <remarks>
/// Registered only when the plugin is enabled, so it never has to ask. That is the point of a plugin
/// owning its own configuration: an endpoint the collector will never call must not be able to fail
/// startup for a collector that is only publishing live.
/// </remarks>
public sealed class IngestOptionsValidator : IValidateOptions<IngestOptions>
{
    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, IngestOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();

        if (string.IsNullOrWhiteSpace(options.BaseUrl))
        {
            failures.Add("'Collector:Ingest:BaseUrl', the address that laps are sent to.");
        }

        if (string.IsNullOrWhiteSpace(options.ApiKey))
        {
            failures.Add("'Collector:Ingest:ApiKey', the driver's key.");
        }

        return failures.Count > 0
            ? ValidateOptionsResult.Fail(failures)
            : ValidateOptionsResult.Success;
    }
}
