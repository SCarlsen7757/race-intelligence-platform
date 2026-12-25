using RaceIntelligence.Core.Sessions;

namespace RaceIntelligence.Collector.Abstractions;

/// <summary>
/// Consumes the collector's session bookkeeping: a session starting, a lap being completed, a
/// session ending.
/// </summary>
/// <remarks>
/// Called on the collect loop, like <see cref="ISampleObserver{TSample}"/>. Enqueue network work
/// on a background worker so a slow destination cannot delay the other observers.
/// </remarks>
public interface ISessionObserver
{
    /// <summary>A session has started. The same instance is given to every observer; treat it as read-only.</summary>
    void OnSessionStarted(SessionInfo session, CancellationToken cancellationToken);

    /// <summary>A lap has been completed and scored.</summary>
    void OnLapCompleted(LapInfo lap, CancellationToken cancellationToken);

    /// <summary>A session has ended, or the collector stops while it is going on.</summary>
    void OnSessionEnded(Guid recordingId, DateTimeOffset occurredAtUtc, CancellationToken cancellationToken);
}
