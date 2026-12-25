using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using RaceIntelligence.Collector.Abstractions.Buffering;
using RaceIntelligence.Collector.Abstractions.Telemetry;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Telemetry;

namespace RaceIntelligence.Collector.Plugins.Ingest.Buffering;

/// <summary>A bounded, ordered queue shared by the collector and the archive worker.</summary>
public sealed class ChannelTelemetryBuffer<TSample> : ITelemetryBuffer<TSample>
    where TSample : class, ITelemetrySample
{
    /// <summary>For registrations and laps, which samples can't fill.</summary>
    private const int BoundaryPlaces = 64;

    /// <summary>Has no limit of its own. <see cref="TakePlace"/> keeps it.</summary>
    private readonly Channel<ArchiveItem<TSample>> _channel;
    private readonly ILogger<ChannelTelemetryBuffer<TSample>> _logger;
    private readonly BoundedChannelFullMode _fullMode;

    private readonly SemaphoreSlim _samplePlaces;
    private readonly SemaphoreSlim _boundaryPlaces = new(BoundaryPlaces);
    private readonly CancellationTokenSource _completed = new();
    private long _totalWritten;
    private long _totalRead;
    private long _totalDropped;
    private Guid? _blockedRegistration;

    public ChannelTelemetryBuffer(int capacity, BoundedChannelFullMode fullMode, ILogger<ChannelTelemetryBuffer<TSample>> logger)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        ArgumentNullException.ThrowIfNull(logger);

        _samplePlaces = new SemaphoreSlim(capacity);
        _fullMode = fullMode;
        _logger = logger;
        _channel = Channel.CreateUnbounded<ArchiveItem<TSample>>(new UnboundedChannelOptions { SingleWriter = true });
    }

    public bool TryWrite(ArchiveItem<TSample> item, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item.Value);

        if (TakePlace(item, cancellationToken) && _channel.Writer.TryWrite(item))
        {
            if (item is SessionInfo)
            {
                _blockedRegistration = null;
            }

            Interlocked.Increment(ref _totalWritten);
            return true;
        }

        long dropped = Interlocked.Increment(ref _totalDropped);
        // The single producer retries the same registration before every dependent event.
        // Count each failed write, but warn only once for that session until it gets through.
        if (item is SessionInfo session)
        {
            if (_blockedRegistration != session.RecordingId)
            {
                _blockedRegistration = session.RecordingId;
                _logger.LogWarning("Archive queue full or closed. Registration for {RecordingId} is pending. Dependent events will be dropped until it is queued.",
                    session.RecordingId);
            }
        }
        else if (PlacesFor(item) != _samplePlaces || dropped == 1 || dropped % 100 == 0)
        {
            _logger.LogWarning("Archive queue full or closed. Dropped {ItemType}, {Dropped} total drops.",
                item.Value.GetType().Name, dropped);
        }

        return false;
    }

    /// <summary>
    /// Null for the end of a recording, which always gets in: without it the recording stays open for good. There are
    /// only two such items for each registration, so they can't fill the queue.
    /// </summary>
    private SemaphoreSlim? PlacesFor(ArchiveItem<TSample> item) => item switch
    {
        SessionEnded or SessionTiming { IsLast: true } => null,
        SessionInfo or LapInfo => _boundaryPlaces,
        _ => _samplePlaces,
    };

    /// <summary>Only a sample waits, and only in <see cref="BoundedChannelFullMode.Wait"/>.</summary>
    private bool TakePlace(ArchiveItem<TSample> item, CancellationToken cancellationToken)
    {
        var places = PlacesFor(item);
        if (places is null || places.Wait(0, CancellationToken.None))
        {
            return true;
        }

        if (places != _samplePlaces || _fullMode != BoundedChannelFullMode.Wait)
        {
            return false;
        }

        using var released = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _completed.Token);
        try
        {
            places.Wait(released.Token);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    public ValueTask<bool> WaitToReadAsync(CancellationToken cancellationToken = default) =>
        _channel.Reader.WaitToReadAsync(cancellationToken);

    public bool TryRead(out ArchiveItem<TSample> item)
    {
        if (!_channel.Reader.TryRead(out item))
        {
            return false;
        }

        PlacesFor(item)?.Release();

        Interlocked.Increment(ref _totalRead);
        return true;
    }

    public void Complete()
    {
        _channel.Writer.TryComplete();
        _completed.Cancel();
    }

    public BufferMetrics Metrics => new(
        Interlocked.Read(ref _totalWritten),
        Interlocked.Read(ref _totalRead),
        Interlocked.Read(ref _totalDropped),
        _channel.Reader.Count);

    public ValueTask DisposeAsync()
    {
        Complete();
        return ValueTask.CompletedTask;
    }
}
