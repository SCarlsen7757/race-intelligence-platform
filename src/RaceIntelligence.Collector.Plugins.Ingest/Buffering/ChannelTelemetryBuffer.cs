using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using RaceIntelligence.Collector.Abstractions.Buffering;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Telemetry;
using RaceIntelligence.Collector.Abstractions.Telemetry;

namespace RaceIntelligence.Collector.Plugins.Ingest.Buffering;

/// <summary>A bounded, ordered queue shared by the collector and the archive worker.</summary>
public sealed class ChannelTelemetryBuffer<TSample> : ITelemetryBuffer<TSample>
    where TSample : class, ITelemetrySample
{
    // Keep room for session and lap boundaries, and for the result of the session, even if samples have filled the queue.
    private const int ReservedControlSlots = 64;
    private readonly Channel<ArchiveItem<TSample>> _channel;
    private readonly ILogger<ChannelTelemetryBuffer<TSample>> _logger;
    private readonly BoundedChannelFullMode _fullMode;

    /// <summary>What is left for samples. Boundaries don't take any of it.</summary>
    private readonly SemaphoreSlim _room;
    private readonly CancellationTokenSource _completed = new();
    private long _totalWritten;
    private long _totalRead;
    private long _totalDropped;
    private Guid? _blockedRegistration;

    public ChannelTelemetryBuffer(int capacity, BoundedChannelFullMode fullMode, ILogger<ChannelTelemetryBuffer<TSample>> logger)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        ArgumentNullException.ThrowIfNull(logger);

        _room = new SemaphoreSlim(capacity);
        _fullMode = fullMode;
        _logger = logger;
        int reserve = Math.Min(ReservedControlSlots, int.MaxValue - capacity);
        _channel = Channel.CreateBounded<ArchiveItem<TSample>>(new BoundedChannelOptions(capacity + reserve)
        {
            // Explicit TryWrite failure lets us count and report drops.
            FullMode = BoundedChannelFullMode.Wait,
            SingleWriter = true,
            SingleReader = true,
        });
    }

    public bool TryWrite(ArchiveItem<TSample> item, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item.Value);

        bool control = IsControl(item);
        if ((control || TryTakeRoom(cancellationToken)) && _channel.Writer.TryWrite(item))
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
        else if (control || dropped == 1 || dropped % 100 == 0)
        {
            _logger.LogWarning("Archive queue full or closed. Dropped {ItemType}, {Dropped} total drops.",
                item.Value.GetType().Name, dropped);
        }

        return false;
    }

    private static bool IsControl(ArchiveItem<TSample> item) => item is SessionInfo or LapInfo or SessionEnded or SessionTiming { IsLast: true };

    /// <summary>Only a sample waits, and only in <see cref="BoundedChannelFullMode.Wait"/>. The end of a session must get through while the collector stops.</summary>
    private bool TryTakeRoom(CancellationToken cancellationToken)
    {
        if (_room.Wait(0, CancellationToken.None))
        {
            return true;
        }

        if (_fullMode != BoundedChannelFullMode.Wait)
        {
            return false;
        }

        using var released = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _completed.Token);
        try
        {
            _room.Wait(released.Token);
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

        if (!IsControl(item))
        {
            _room.Release();
        }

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
