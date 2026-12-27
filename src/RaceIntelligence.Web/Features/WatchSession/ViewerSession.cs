using System.Buffers;
using System.Net.WebSockets;
using System.Text.Json;
using RaceIntelligence.Live.Contracts.View;
using RaceIntelligence.Web.Shared;
using RaceIntelligence.Web.Shared.Transport;
using RaceIntelligence.Web.Shared.Viewers;

namespace RaceIntelligence.Web.Features.WatchSession;

/// <summary>
/// The hub's side of one browser's viewing connection: a command loop and a send pump, running
/// together for as long as the socket lives.
/// </summary>
/// <remarks>
/// <para>
/// Two loops rather than one, because the two directions are completely independent. A viewer that
/// sends nothing for an hour must still receive at 60 Hz, and a viewer clicking through drivers
/// must not have its commands read only between frames. They share nothing but the socket, which
/// permits one concurrent send and one concurrent receive.
/// </para>
/// <para>
/// <b>This endpoint is open — no key, no session, no identity.</b> Everything reachable from here
/// is read-only by construction: the commands select what to receive and touch nothing a publisher
/// owns. The two things an anonymous caller could otherwise cost the hub are bounded explicitly —
/// command size by <see cref="LiveViewJson.MaxCommandBytes"/>, and outbound memory by the
/// viewer's fixed-size conflating queue.
/// </para>
/// </remarks>
public sealed class ViewerSession(
    LiveRoomCopies copies,
    LiveViewerRegistry viewers,
    ILogger<ViewerSession> logger)
{
    /// <summary>Runs the connection until the browser disconnects or the host shuts down.</summary>
    public async Task RunAsync(ILiveSocket socket, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(socket);

        var viewer = new LiveViewer();
        // The room list is sent unprompted, before any command: it is the dashboard's landing view,
        // and a viewer that had to ask for it would render empty until its first request completed.
        copies.Add(viewer);

        // Linked so that whichever loop ends first — a browser tab closing, a send failing — takes
        // the other with it instead of leaving it parked on a dead socket.
        using var connectionEnded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        try
        {
            var receiving = ReceiveCommandsAsync(socket, viewer, connectionEnded.Token);
            var sending = SendAsync(socket, viewer, connectionEnded.Token);

            await Task.WhenAny(receiving, sending).ConfigureAwait(false);
            await connectionEnded.CancelAsync().ConfigureAwait(false);

            // Both are awaited so neither is left running against a socket about to be disposed.
            await Task.WhenAll(receiving, sending).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Either loop ending, or the host shutting down. Both are ordinary.
        }
        catch (WebSocketException ex)
        {
            logger.LogDebug(ex, "A viewer connection dropped.");
        }
        finally
        {
            viewers.Remove(viewer);

            var (tower, fast) = viewer.Queue.DroppedFrames;
            if (tower > 0 || fast > 0)
            {
                logger.LogDebug(
                    "A viewer disconnected having missed {Tower} tower and {Fast} fast car frames it could not keep up with.",
                    tower, fast);
            }
        }
    }

    private async Task ReceiveCommandsAsync(ILiveSocket socket, LiveViewer viewer, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            ReadOnlyMemory<byte>? payload;
            try
            {
                payload = await socket.ReceiveAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (LiveSocketMessageTooLargeException)
            {
                // Nothing a real dashboard sends comes close to the cap, so this is a broken or
                // hostile client. It is told and disconnected rather than the hub continuing to
                // read from it.
                await CloseQuietlyAsync(socket, WebSocketCloseStatus.MessageTooBig, "Command too large.")
                    .ConfigureAwait(false);
                return;
            }

            if (payload is null)
            {
                return;
            }

            LiveViewCommand? command;
            try
            {
                command = JsonSerializer.Deserialize<LiveViewCommand>(payload.Value.Span, LiveViewJson.Default);
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException)
            {
                // The second is what a command without a type gives.
                //
                // Unlike a publisher's undecodable frame, this does not end the connection. A
                // browser's commands are discrete requests rather than a position in a stream, so
                // one bad command costs that command and nothing else.
                viewer.Queue.OfferError(new LiveErrorMessage(
                    LiveErrorCodes.MalformedCommand, "The command could not be understood."));
                continue;
            }

            if (command is null)
            {
                continue;
            }

            Handle(viewer, command);
        }
    }

    private void Handle(LiveViewer viewer, LiveViewCommand command)
    {
        switch (command)
        {
            case WatchRoomCommand { RoomId: null }:
                viewer.WatchRoom(null);
                break;

            case WatchRoomCommand watch:
                copies.Watch(viewer, watch.RoomId);
                break;

            case FocusDriverCommand { DriverKey: { } driverKey }:
                copies.Focus(viewer, driverKey);
                break;

            case UnfocusDriverCommand { DriverKey: { } driverKey }:
                viewer.Unfocus(driverKey);
                break;

            case SubscribeLapHistoryCommand { DriverKey: { } driverKey }:
                copies.SubscribeLapHistory(viewer, driverKey);
                break;

            case UnsubscribeLapHistoryCommand { DriverKey: { } driverKey }:
                viewer.UnsubscribeLapHistory(driverKey);
                break;

            default:
                viewer.Queue.OfferError(new LiveErrorMessage(
                    LiveErrorCodes.MalformedCommand, "Unsupported command."));
                break;
        }
    }

    /// <summary>
    /// Drains the viewer's queue onto the socket, one message at a time.
    /// </summary>
    /// <remarks>
    /// The serialization buffer is reused across messages. At 60 Hz per focused viewer a fresh
    /// array per frame is real garbage for no reason, and a single pump per viewer means there is
    /// never a second writer to contend with it.
    /// </remarks>
    private static async Task SendAsync(ILiveSocket socket, LiveViewer viewer, CancellationToken cancellationToken)
    {
        var buffer = new ArrayBufferWriter<byte>(initialCapacity: 8 * 1024);

        while (!cancellationToken.IsCancellationRequested)
        {
            var message = await viewer.Queue.ReadAsync(cancellationToken).ConfigureAwait(false);

            buffer.ResetWrittenCount();
            using (var writer = new Utf8JsonWriter(buffer))
            {
                JsonSerializer.Serialize(writer, message, LiveViewJson.Default);
            }

            await socket.SendAsync(buffer.WrittenMemory, binary: false, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task CloseQuietlyAsync(ILiveSocket socket, WebSocketCloseStatus status, string description)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        await socket.CloseAsync(status, description, timeout.Token).ConfigureAwait(false);
    }
}
