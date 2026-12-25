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

    private bool TryQueueRegistration()
    {
        if (_pendingStart is not { } session)
        {
            return true;
        }

        if (!buffer.TryWrite(session))
        {
            return false;
        }

        _pendingStart = null;
        return true;
    }

    public void OnSessionStarted(SessionInfo session)
    {
        _activeRecordingId = session.RecordingId;
        _pendingStart = session;
        _timing = new TimingRecorder(session);
        TryQueueRegistration();
    }

    public void OnLapCompleted(LapInfo lap)
    {
        if (_activeRecordingId == lap.RecordingId && TryQueueRegistration())
        {
            buffer.TryWrite(lap);
        }
        else
        {
            logger.LogWarning("Dropped lap {LapNumber} for unregistered session {RecordingId}.", lap.LapNumber, lap.RecordingId);
        }
    }

    public void OnSessionEnded(Guid recordingId, DateTimeOffset occurredAtUtc)
    {
        if (_activeRecordingId != recordingId)
        {
            return;
        }

        _activeRecordingId = null;
        if (TryQueueRegistration())
        {
            Write(_timing?.Finish(), CancellationToken.None);
            buffer.TryWrite(new SessionEnded { RecordingId = recordingId, OccurredAtUtc = occurredAtUtc });
        }
        else
        {
            _pendingStart = null;
            logger.LogWarning("Session {RecordingId} ended before its registration could be queued. Skipping the session.", recordingId);
        }
    }

    public void OnSample(TSample sample, CancellationToken cancellationToken)
    {
        if (_activeRecordingId == sample.RecordingId && TryQueueRegistration())
        {
            buffer.TryWrite(sample, cancellationToken);
        }
    }

    public void OnStandings(SessionStandings standings, CancellationToken cancellationToken)
    {
        if (_activeRecordingId == standings.RecordingId && TryQueueRegistration())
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
}
