using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RaceIntelligence.Collector.Abstractions;
using RaceIntelligence.Collector.Abstractions.Telemetry;
using RaceIntelligence.Core.Telemetry;

namespace RaceIntelligence.Collector;

/// <summary>
/// The collect loop: reads <see cref="ITelemetrySource{TSample}.ReadAllAsync"/> and dispatches each event to
/// whichever plugins consume it.
/// </summary>
/// <remarks>
/// <para>
/// This class performs <b>no analysis</b> and knows nothing about where telemetry goes. It reads and
/// dispatches; a plugin decides what that means. Adding a destination therefore changes nothing
/// here.
/// </para>
/// <para>
/// <b>Plugins are isolated from each other.</b> Every observer is invoked inside its own try/catch,
/// so an ingest API outage cannot stop the live view and a wedged hub cannot stop archiving.
/// </para>
/// <para>
/// <b>Stopping the collector ends the session.</b> The source gives no <see cref="SessionEnded"/> when
/// it is cancelled, so the loop tells the observers itself. Without that the recording would stay open
/// for good, and what they hold back until the end would be lost.
/// </para>
/// <para>
/// <b>Must survive the simulator not running.</b> <see cref="ITelemetrySource{TSample}"/> implementations
/// handle reconnect internally (see <c>RaceRoomTelemetrySource</c>'s state machine), so the only
/// failure this class defends against is an exception from handling one event. Everything is logged
/// and the loop continues, rather than letting an exception escape <see cref="ExecuteAsync"/> and
/// stop the worker.
/// </para>
/// </remarks>
public sealed class TelemetryCollectorService<TSample>(
    ITelemetrySource<TSample> telemetrySource,
    IEnumerable<ISessionObserver> sessionObservers,
    IEnumerable<ISampleObserver<TSample>> sampleObservers,
    IEnumerable<IStandingsObserver> standingsObservers,
    ILogger<TelemetryCollectorService<TSample>> logger) : BackgroundService
    where TSample : class, ITelemetrySample
{
    private readonly ISessionObserver[] _sessionObservers = [.. sessionObservers];
    private readonly ISampleObserver<TSample>[] _sampleObservers = [.. sampleObservers];
    private readonly IStandingsObserver[] _standingsObservers = [.. standingsObservers];

    private Guid? _currentRecordingId;
    private DateTimeOffset _lastSeenAtUtc;

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var telemetryEvent in telemetrySource.ReadAllAsync(stoppingToken).ConfigureAwait(false))
            {
                try
                {
                    HandleEvent(telemetryEvent);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "Failed to handle telemetry event {EventType}; continuing.", telemetryEvent.Value?.GetType().Name);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
        finally
        {
            EndCurrentSession();
        }
    }

    private void EndCurrentSession()
    {
        if (_currentRecordingId is not { } recordingId)
        {
            return;
        }

        HandleSessionEnded(new SessionEnded { RecordingId = recordingId, OccurredAtUtc = _lastSeenAtUtc });
    }

    private void HandleEvent(TelemetryEvent<TSample> telemetryEvent)
    {
        switch (telemetryEvent)
        {
            case SessionStarted started:
                HandleSessionStarted(started);
                break;
            case TelemetrySampleReceived<TSample> received:
                HandleSample(received);
                break;
            case StandingsUpdated updated:
                // The timing goes on while nobody drives, and what is stored may not come after the end.
                _lastSeenAtUtc = updated.OccurredAtUtc;
                Notify(_standingsObservers, observer => observer.OnStandings(updated.Standings), nameof(IStandingsObserver.OnStandings));
                break;
            case LapCompleted completed:
                Notify(_sessionObservers, observer => observer.OnLapCompleted(completed.Lap), nameof(ISessionObserver.OnLapCompleted));
                break;
            case SessionEnded ended:
                HandleSessionEnded(ended);
                break;
            case ConnectionStateChanged changed:
                logger.LogInformation(
                    "Telemetry source connection state changed to {State}{Reason}.",
                    changed.State, changed.Reason is null ? string.Empty : $": {changed.Reason}");
                break;
        }
    }

    private void HandleSessionStarted(SessionStarted started)
    {
        _currentRecordingId = started.Session.RecordingId;
        _lastSeenAtUtc = started.OccurredAtUtc;

        logger.LogInformation(
            "Session {RecordingId} started ({SessionType} at {Track}/{Layout}).",
            started.Session.RecordingId, started.Session.SessionTypeName ?? $"type {(int)started.Session.SessionType}", started.Session.TrackName, started.Session.LayoutName);

        Notify(_sessionObservers, observer => observer.OnSessionStarted(started.Session), nameof(ISessionObserver.OnSessionStarted));
    }

    private void HandleSessionEnded(SessionEnded ended)
    {
        if (_currentRecordingId == ended.RecordingId)
        {
            _currentRecordingId = null;
        }

        logger.LogInformation("Session {RecordingId} ended.", ended.RecordingId);

        Notify(_sessionObservers, observer => observer.OnSessionEnded(ended.RecordingId, ended.OccurredAtUtc), nameof(ISessionObserver.OnSessionEnded));
    }

    private void HandleSample(TelemetrySampleReceived<TSample> received)
    {
        var sample = received.Sample;
        _lastSeenAtUtc = received.OccurredAtUtc;

        if (_currentRecordingId is { } currentRecordingId && sample.RecordingId != currentRecordingId)
        {
            logger.LogWarning(
                "Received a telemetry sample for session {SampleRecordingId} while tracking session {CurrentRecordingId}.",
                sample.RecordingId, currentRecordingId);
        }

        Notify(_sampleObservers, observer => observer.OnSample(sample), nameof(ISampleObserver<>.OnSample));
    }

    private void Notify<TObserver>(TObserver[] observers, Action<TObserver> call, string operation)
        where TObserver : class
    {
        foreach (var observer in observers)
        {
            try
            {
                call(observer);
            }
            catch (Exception ex)
            {
                LogObserverFailure(ex, observer, operation);
            }
        }
    }

    private void LogObserverFailure(Exception exception, object observer, string operation) =>
        logger.LogError(
            exception,
            "Plugin observer {Observer} failed during {Operation}; other plugins are unaffected.",
            observer.GetType().Name, operation);
}
