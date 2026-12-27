using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace RaceIntelligence.Collector.Plugins.Live;

/// <summary>
/// Consumer half of the live path: drains <see cref="LiveOutbox"/> onto a connection to the hub,
/// reconnecting for as long as the collector runs.
/// </summary>
/// <remarks>
/// <para>
/// The live counterpart of the ingest plugin's <c>TelemetryUploadService</c>, and independent of it by
/// design. A hub outage must not stall archiving, and a full archive buffer must not stall the live
/// view — they share only the collect loop that feeds them both, and that loop blocks on neither.
/// </para>
/// <para>
/// <b>A failed send is not a lost frame worth recovering.</b> Where the upload path retries,
/// buffers and drains before letting a session end, this one drops what it was holding and
/// reconnects. That is not a weaker version of the same policy — it is the correct policy for data
/// whose value expires in milliseconds. Re-sending a frame from before an outage would show a race
/// engineer a car where it was thirty seconds ago.
/// </para>
/// </remarks>
public sealed class LivePublishService(
    LiveOutbox outbox,
    ILiveConnectionFactory connectionFactory,
    IOptions<LiveOptions> options,
    TimeProvider timeProvider,
    ILogger<LivePublishService> logger) : BackgroundService
{
    /// <summary>
    /// How long a connection must hold before the wait starts over. The hub accepts a collector before it reads
    /// who it is, and closing takes it up to 2 seconds, so a connection that was opened may be one it refuses.
    /// </summary>
    private static readonly TimeSpan HoldsAfter = TimeSpan.FromSeconds(5);

    private readonly LiveOptions _live = options.Value;

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var backoff = _live.ReconnectDelay;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var connection = await connectionFactory.ConnectAsync(stoppingToken).ConfigureAwait(false);
                var connectedAt = timeProvider.GetTimestamp();
                try
                {
                    await PumpAsync(connection, stoppingToken).ConfigureAwait(false);
                }
                finally
                {
                    // Before it is disposed, which can take a while of its own.
                    if (timeProvider.GetElapsedTime(connectedAt) >= HoldsAfter)
                    {
                        backoff = _live.ReconnectDelay;
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                var saysItAll = ex is LiveConnectionClosedException or TimeoutException;
                logger.LogWarning(
                    saysItAll ? null : ex,
                    "{Failure} Reconnecting in {Backoff}.",
                    saysItAll ? ex.Message : "The live publishing connection failed. Archiving is unaffected.",
                    backoff);
            }

            if (stoppingToken.IsCancellationRequested)
            {
                break;
            }

            try
            {
                await Task.Delay(backoff, timeProvider, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            // Doubling, capped. Uncapped, a hub that was down for an hour would not be picked back
            // up until long after it returned — quite possibly after the race had finished.
            backoff = backoff < _live.MaxReconnectDelay
                ? TimeSpan.FromTicks(Math.Min(backoff.Ticks * 2, _live.MaxReconnectDelay.Ticks))
                : _live.MaxReconnectDelay;
        }

        var (standings, fast) = outbox.DroppedFrames;
        if (standings > 0 || fast > 0)
        {
            logger.LogInformation(
                "Live publishing stopped. {Standings} standings and {Fast} fast telemetry frames were superseded before they could be sent.",
                standings, fast);
        }
    }

    /// <summary>
    /// Sends whatever the outbox has, for as long as the connection holds.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The session is re-announced first on every connection, not only when it starts. A hub learns
    /// which session a client is publishing from the announcement carried on that socket, so a
    /// reconnect mid-race would otherwise deliver standings for a session it has never heard of.
    /// </para>
    /// <para>
    /// A frame in flight when the socket fails is lost, and deliberately not recovered. For the two
    /// conflated streams that is the correct behaviour outright — something current replaces it
    /// within milliseconds. For the session announcement it is covered by the re-announce above. A
    /// lost goodbye is the one real gap, and it costs only that the hub expires the room on its
    /// timeout instead of immediately.
    /// </para>
    /// </remarks>
    private async Task PumpAsync(ILiveConnection connection, CancellationToken cancellationToken)
    {
        // Asks the outbox to queue the announcement rather than sending it here. Sending it
        // directly would race the outbox's own queue and could put it behind standings it is
        // supposed to precede — and would double-send it on the first connection, where the
        // session was announced before this loop existed.
        outbox.RequireSessionAnnouncement();

        using var ended = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var sending = SendAsync(connection, ended.Token);
        await Task.WhenAny(sending, connection.Closed).ConfigureAwait(false);
        await ended.CancelAsync().ConfigureAwait(false);
        await sending.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

        cancellationToken.ThrowIfCancellationRequested();
        if (connection.Closed.IsCompleted)
        {
            // Says more than the send that failed because of it.
            throw new LiveConnectionClosedException(await connection.Closed.ConfigureAwait(false));
        }

        await sending.ConfigureAwait(false);
    }

    private async Task SendAsync(ILiveConnection connection, CancellationToken cancellationToken)
    {
        while (true)
        {
            var message = await outbox.ReadAsync(cancellationToken).ConfigureAwait(false);
            await connection.SendAsync(message, cancellationToken).ConfigureAwait(false);
        }
    }
}
