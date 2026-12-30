using RaceIntelligence.Core.Telemetry;

namespace RaceIntelligence.Collector.Abstractions.Telemetry;

/// <summary>
/// A live source of telemetry from a single simulator connection — implemented once per
/// simulator by that simulator's connector.
/// </summary>
/// <remarks>
/// Everything is interleaved into one ordered <see cref="TelemetryEvent{TSample}"/> stream rather than a
/// sample stream plus separate session-started/ended callbacks, because separate channels race:
/// samples can still arrive after "session ended" fires and the consumer cannot tell which session
/// they belong to. One stream makes ordering a guarantee of the interface — after observing
/// <see cref="SessionEnded"/>, no further <see cref="TelemetrySampleReceived{TSample}"/> for that session
/// can follow.
/// <para>
/// When a source records and what it sends is the same for every simulator, and is in <c>docs/collector.md</c>. Above all,
/// it never gives a replay or a car that is only watched as the player's own.
/// </para>
/// </remarks>
public interface ITelemetrySource<TSample> : IAsyncDisposable
    where TSample : class, ITelemetrySample
{
    /// <summary>
    /// Reads every event this source produces, in order, until <paramref name="cancellationToken"/>
    /// is cancelled or the source is disposed.
    /// </summary>
    IAsyncEnumerable<TelemetryEvent<TSample>> ReadAllAsync(CancellationToken cancellationToken = default);
}
