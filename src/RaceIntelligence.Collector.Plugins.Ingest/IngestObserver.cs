using Microsoft.Extensions.Logging;
using RaceIntelligence.Collector.Abstractions;
using RaceIntelligence.Collector.Abstractions.Buffering;
using RaceIntelligence.Collector.Abstractions.Telemetry;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Telemetry;

namespace RaceIntelligence.Collector.Plugins.Ingest;

/// <summary>Enqueues archive events in capture order. Only the worker performs HTTP requests.</summary>
public sealed class IngestObserver<TSample>(ITelemetryBuffer<TSample> buffer, ILogger<IngestObserver<TSample>> logger)
    : ISessionObserver, ISampleObserver<TSample>, IStandingsObserver
    where TSample : class, ITelemetrySample
{
    // A very long outage can fill even the reserved control slots. Retain the current
    // session locally until the worker has its registration ahead of any dependent items.
    private SessionInfo? _pendingStart;
    private Guid? _activeRecordingId;
    private TimingRecorder? _timing;

    public TimeSpan StandingsInterval => TimingRecorder.Interval;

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
        _activeRecordingId = session.RecordingId;
        _pendingStart = session;
        _timing = new TimingRecorder(session);
        TryQueueRegistration(cancellationToken);
        return ValueTask.CompletedTask;
    }

    public ValueTask OnLapCompletedAsync(LapInfo lap, CancellationToken cancellationToken)
    {
        if (_activeRecordingId == lap.RecordingId && TryQueueRegistration(cancellationToken))
        {
            buffer.TryWrite(lap, cancellationToken);
        }
        else
        {
            logger.LogWarning("Dropped lap {LapNumber} for unregistered session {RecordingId}.", lap.LapNumber, lap.RecordingId);
        }

        return ValueTask.CompletedTask;
    }

    public ValueTask OnSessionEndedAsync(Guid recordingId, DateTimeOffset occurredAtUtc, CancellationToken cancellationToken)
    {
        if (_activeRecordingId != recordingId)
        {
            return ValueTask.CompletedTask;
        }

        _activeRecordingId = null;
        if (TryQueueRegistration(cancellationToken))
        {
            Write(_timing?.Finish(), cancellationToken);
            buffer.TryWrite(new SessionEnded { RecordingId = recordingId, OccurredAtUtc = occurredAtUtc }, cancellationToken);
        }
        else
        {
            _pendingStart = null;
            logger.LogWarning("Session {RecordingId} ended before its registration could be queued. Skipping the session.", recordingId);
        }

        return ValueTask.CompletedTask;
    }

    public void OnSample(TSample sample, CancellationToken cancellationToken)
    {
        if (_activeRecordingId == sample.RecordingId && TryQueueRegistration(cancellationToken))
        {
            buffer.TryWrite(sample, cancellationToken);
        }
    }

    public void OnStandings(SessionStandings standings, CancellationToken cancellationToken)
    {
        if (_activeRecordingId == standings.RecordingId && TryQueueRegistration(cancellationToken))
        {
            Write(_timing?.Add(standings), cancellationToken);
        }
    }

    private void Write(SessionTiming? timing, CancellationToken ct)
    {
        if (timing is not null && !buffer.TryWrite(timing, ct))
        {
            _timing?.PutBack(timing);
        }
    }

    public void OnSampleStreamCompleted() => buffer.Complete();
}
