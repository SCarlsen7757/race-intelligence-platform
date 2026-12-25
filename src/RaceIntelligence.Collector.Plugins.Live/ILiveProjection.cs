using RaceIntelligence.Core.Telemetry;
using RaceIntelligence.Live.Contracts.Publish;

namespace RaceIntelligence.Collector.Plugins.Live;

/// <summary>
/// Decides what one simulator shows live. Each simulator's collector supplies its own.
/// </summary>
/// <remarks>
/// Called from the collect loop, one sample at a time and never concurrently, so an implementation
/// may keep state between samples but must not do I/O.
/// </remarks>
/// <typeparam name="TSample">The simulator's own reading.</typeparam>
public interface ILiveProjection<in TSample>
    where TSample : class, ITelemetrySample
{
    /// <summary>Forgets anything kept from the previous session.</summary>
    void Reset();

    /// <summary>
    /// Writes the part of <paramref name="sample"/> that belongs at <paramref name="rate"/> as a
    /// UTF-8 JSON object, or returns <see langword="null"/> when there is nothing to send.
    /// </summary>
    /// <remarks>
    /// Called with <see cref="LiveRate.Fast"/> for every sample, and with <see cref="LiveRate.Slow"/> only
    /// when it is due. A projection that remembers a value between samples can rely on that.
    /// </remarks>
    byte[]? Project(TSample sample, LiveRate rate);
}
