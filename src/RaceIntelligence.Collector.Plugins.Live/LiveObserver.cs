using Microsoft.Extensions.Options;
using RaceIntelligence.Collector.Abstractions;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Telemetry;
using RaceIntelligence.Live.Contracts;
using RaceIntelligence.Live.Contracts.Publish;

namespace RaceIntelligence.Collector.Plugins.Live;

/// <summary>
/// Feeds the live outbox, and owns the session state the live wire needs but the canonical model
/// does not carry.
/// </summary>
/// <remarks>
/// <para>
/// Every method here returns without doing I/O. The outbox conflates into single slots rather than
/// queueing, so publishing is an interlocked exchange — it cannot block the collect loop and cannot
/// grow without bound, whatever the socket is doing.
/// </para>
/// <para>
/// Nothing here awaits, including the session methods that are allowed to. A hub that is down must
/// not slow the collector for the archive plugin's sake, and the outbox is the component whose whole
/// job is absorbing that.
/// </para>
/// </remarks>
/// <typeparam name="TSample">The simulator's own reading, which only its projection looks inside.</typeparam>
public sealed class LiveObserver<TSample>(
    ILiveOutbox outbox,
    ILiveProjection<TSample> projection,
    IOptions<LiveOptions> options,
    TimeProvider timeProvider)
    : ISessionObserver, ISampleObserver<TSample>, IStandingsObserver
    where TSample : class, ITelemetrySample
{
    /// <summary>
    /// The current session's driver identity, carried so live frames for the local car can say whose
    /// they are. A sample describes a car; only the session knows the driver
    /// in it.
    /// </summary>
    private string? _currentSimDriverId;

    /// <summary>When the medium frame last went out.</summary>
    /// <remarks>
    /// Measured by elapsed time, not every Nth sample: a machine under load reports fewer frames a
    /// second, so a fixed count would silently stretch the interval whenever the game got busy.
    /// Starts at <see cref="DateTimeOffset.MinValue"/> so the first sample of a session publishes
    /// immediately.
    /// </remarks>
    private DateTimeOffset _lastMediumAtUtc = DateTimeOffset.MinValue;

    /// <summary>When the slow frame last went out. Measured the same way as <see cref="_lastMediumAtUtc"/>.</summary>
    private DateTimeOffset _lastSlowAtUtc = DateTimeOffset.MinValue;

    /// <inheritdoc />
    public TimeSpan StandingsInterval => options.Value.StandingsInterval;

    /// <inheritdoc />
    public ValueTask OnSessionStartedAsync(SessionInfo session, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);

        _currentSimDriverId = session.SimDriverId;
        _lastMediumAtUtc = DateTimeOffset.MinValue;
        _lastSlowAtUtc = DateTimeOffset.MinValue;
        projection.Reset();

        outbox.PublishSessionStarted(session);
        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// Nothing to do: completed laps are archive business. The tower reads lap times from the
    /// standings snapshot instead, which has them for every car rather than only the local one.
    /// </summary>
    public ValueTask OnLapCompletedAsync(LapInfo lap, CancellationToken cancellationToken) => ValueTask.CompletedTask;

    /// <inheritdoc />
    /// <remarks>
    /// Announced immediately rather than after any drain. The archive waits for its tail samples to
    /// land before marking a session ended; the live view has no tail to wait for, and telling the
    /// hub now is what stops a finished session sitting in the dashboard until its room times out.
    /// </remarks>
    public ValueTask OnSessionEndedAsync(Guid recordingId, DateTimeOffset occurredAtUtc, CancellationToken cancellationToken)
    {
        outbox.PublishSessionEnded(recordingId, reason: null);

        _currentSimDriverId = null;

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    /// <remarks>
    /// Decimated here rather than at the far end, because the far end is across a network: a
    /// consumer thinning the stream after it arrives has already paid for every byte it discards.
    /// </remarks>
    public void OnSample(TSample sample, CancellationToken cancellationToken)
    {
        Publish(sample, LiveRate.Fast);

        var now = timeProvider.GetUtcNow();
        if (now - _lastMediumAtUtc >= options.Value.MediumInterval)
        {
            _lastMediumAtUtc = now;
            Publish(sample, LiveRate.Medium);
        }

        if (now - _lastSlowAtUtc >= options.Value.SlowInterval)
        {
            _lastSlowAtUtc = now;
            Publish(sample, LiveRate.Slow);
        }
    }

    private void Publish(TSample sample, LiveRate rate)
    {
        if (projection.Project(sample, rate) is { } payload)
        {
            outbox.PublishCar(new LiveCarFrame(
                sample.RecordingId, _currentSimDriverId, sample.Timestamp, rate, payload));
        }
    }

    /// <summary>
    /// Nothing to unpark. The outbox drops rather than blocking, so this observer can never be
    /// holding the collect loop when shutdown begins.
    /// </summary>
    public void OnSampleStreamCompleted()
    {
    }

    /// <inheritdoc />
    public void OnStandings(SessionStandings standings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(standings);

        outbox.PublishStandings(standings);
    }
}
