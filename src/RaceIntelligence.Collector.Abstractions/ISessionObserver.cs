using RaceIntelligence.Core.Sessions;

namespace RaceIntelligence.Collector.Abstractions;

/// <summary>
/// Consumes the collector's session bookkeeping: a session starting, a lap being completed, a
/// session ending.
/// </summary>
/// <remarks>
/// The loop awaits observers before reading the next simulator frame. Enqueue network work
/// on a background worker so a slow destination cannot delay the other observers.
/// </remarks>
public interface ISessionObserver
{
    /// <summary>A session has started. The same instance is given to every observer; treat it as read-only.</summary>
    ValueTask OnSessionStartedAsync(SessionInfo session, CancellationToken cancellationToken);

    /// <summary>A lap has been completed and scored.</summary>
    ValueTask OnLapCompletedAsync(LapInfo lap, CancellationToken cancellationToken);

    /// <summary>A session has ended.</summary>
    ValueTask OnSessionEndedAsync(Guid recordingId, DateTimeOffset occurredAtUtc, CancellationToken cancellationToken);
}
