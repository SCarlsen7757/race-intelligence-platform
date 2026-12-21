using Microsoft.Extensions.Logging;
using RaceIntelligence.Collector.Abstractions;
using RaceIntelligence.Collector.Abstractions.Buffering;
using RaceIntelligence.Collector.Abstractions.Telemetry;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.RaceRoom.Telemetry;

namespace RaceIntelligence.Collector.Plugins.Ingest;

/// <summary>Enqueues archive events in capture order. Only the worker performs HTTP requests.</summary>
public sealed class IngestObserver(ITelemetryBuffer buffer, ILogger<IngestObserver> logger)
    : ISessionObserver, ISampleObserver, ISlowChannelObserver
{
    // A very long outage can fill even the reserved control slots. Retain the current
    // session locally until the worker has its registration ahead of any dependent items.
    private SessionInfo? _pendingStart;
    private Guid? _activeSessionId;

    private bool TryQueueRegistration(CancellationToken ct)
    {
        if (_pendingStart is not { } session)
        {
            return true;
        }

        if (!buffer.TryWrite(session, ct))
        {
            return false;
        }

        _pendingStart = null;
        return true;
    }

    public ValueTask OnSessionStartedAsync(SessionInfo session, CancellationToken cancellationToken)
    {
        _activeSessionId = session.SessionId;
        _pendingStart = session;
        TryQueueRegistration(cancellationToken);
        return ValueTask.CompletedTask;
    }

    public ValueTask OnLapCompletedAsync(LapInfo lap, CancellationToken cancellationToken)
    {
        if (_activeSessionId == lap.SessionId && TryQueueRegistration(cancellationToken))
        {
            buffer.TryWrite(lap, cancellationToken);
        }
        else
        {
            logger.LogWarning("Dropped lap {LapNumber} for unregistered session {SessionId}.", lap.LapNumber, lap.SessionId);
        }

        return ValueTask.CompletedTask;
    }

    public ValueTask OnSessionEndedAsync(Guid sessionId, DateTimeOffset occurredAtUtc, CancellationToken cancellationToken)
    {
        if (_activeSessionId != sessionId)
        {
            return ValueTask.CompletedTask;
        }

        _activeSessionId = null;
        if (TryQueueRegistration(cancellationToken))
        {
            buffer.TryWrite(new SessionEnded { SessionId = sessionId, OccurredAtUtc = occurredAtUtc }, cancellationToken);
        }
        else
        {
            _pendingStart = null;
            logger.LogWarning("Session {SessionId} ended before its registration could be queued. Skipping the session.", sessionId);
        }

        return ValueTask.CompletedTask;
    }

    public void OnSample(RaceRoomTelemetrySample sample, CancellationToken cancellationToken)
    {
        if (_activeSessionId == sample.SessionId && TryQueueRegistration(cancellationToken))
        {
            buffer.TryWrite(sample, cancellationToken);
        }
    }

    public void OnSampleStreamCompleted() => buffer.Complete();

    public TimeSpan SlowChannelInterval => TimeSpan.FromSeconds(1);

    public void OnSlowChannels(RaceRoomTelemetrySample sample, IReadOnlyList<OperatingWindow> windows)
    {
        if (_activeSessionId != sample.SessionId || !TryQueueRegistration(CancellationToken.None))
        {
            return;
        }

        buffer.TryWrite(new SlowChannelsUpdated
        {
            OccurredAtUtc = sample.Timestamp,
            Sample = sample,
            OperatingWindows = [.. windows],
        });
    }
}
