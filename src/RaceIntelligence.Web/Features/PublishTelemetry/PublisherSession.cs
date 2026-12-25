using System.Net.WebSockets;
using System.Security.Cryptography;
using MessagePack;
using Microsoft.Extensions.Options;
using RaceIntelligence.Identity.Client;
using RaceIntelligence.Live.Contracts;
using RaceIntelligence.Live.Contracts.Publish;
using RaceIntelligence.Web.Shared;
using RaceIntelligence.Web.Shared.Rooms;
using RaceIntelligence.Web.Shared.Transport;

namespace RaceIntelligence.Web.Features.PublishTelemetry;

/// <summary>
/// The hub's side of one collector's publishing connection: handshake, then a receive loop.
/// </summary>
/// <remarks>
/// <para>
/// Receive-only after the handshake. The hub sends a collector nothing but a close frame, which is
/// what keeps this loop as tight as it is — there is no send pump, no queue, and no way for a slow
/// hub-to-client path to delay reading the next frame.
/// </para>
/// <para>
/// <b>Nothing in the dispatch blocks.</b> Every registry call fans out through per-viewer
/// conflating queues that drop rather than wait, so a viewer on a bad connection cannot slow this
/// loop down. If it could, the collector's socket buffer would fill, and the collector would start
/// dropping frames it could otherwise have sent — one stalled browser degrading the live view for
/// everyone.
/// </para>
/// </remarks>
public sealed class PublisherSession(
    LiveRoomRegistry rooms,
    ICollectorKeys keys,
    IOptions<LiveHubOptions> options,
    TimeProvider timeProvider,
    ILogger<PublisherSession> logger)
{
    /// <summary>
    /// Runs the connection until the collector disconnects, its key is revoked or the host shuts down.
    /// </summary>
    /// <param name="socket">The accepted connection.</param>
    /// <param name="pass">What it was let in with.</param>
    /// <param name="cancellationToken">Cancelled when the request or the host ends.</param>
    public async Task RunAsync(ILiveSocket socket, PublisherPass pass, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(socket);

        LivePublisherIdentity? identity = null;
        using var allowed = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var recheck = Task.CompletedTask;

        try
        {
            var hello = await HandshakeAsync(socket, pass, cancellationToken).ConfigureAwait(false);
            if (hello is null)
            {
                return;
            }

            identity = new LivePublisherIdentity(
                PublisherId(pass is CollectorPass { Owner.PersonId: var personId } ? personId : Guid.Empty, hello.ClientId),
                hello.ClientName,
                hello.ClientVersion,
                timeProvider.GetUtcNow(),
                hello.Capabilities,
                hello.ReplayId);

            logger.LogInformation(
                "Publisher {ClientName} ({ClientId}) of {Driver} connected, running client version {ClientVersion}.",
                identity.ClientName, identity.ClientId, NameOf(pass), identity.ClientVersion);

            if (pass is CollectorPass collector)
            {
                recheck = CancelWhenRefusedAsync(collector.Key, hello.GameKey, collector.Owner.Name, allowed);
            }

            await PumpAsync(socket, identity, hello.GameKey, allowed.Token).ConfigureAwait(false);
        }
        catch (LiveSocketMessageTooLargeException ex)
        {
            logger.LogWarning("A publisher sent an oversized message; closing the connection. {Message}", ex.Message);
            await CloseQuietlyAsync(socket, WebSocketCloseStatus.MessageTooBig, "Message too large.").ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is MessagePackSerializationException or InvalidDataException)
        {
            // Nothing after a frame that cannot be read can be trusted either, so the connection ends
            // and the collector reconnects.
            logger.LogWarning(ex, "A publisher sent a frame that could not be decoded; closing the connection.");
            await CloseQuietlyAsync(socket, WebSocketCloseStatus.InvalidPayloadData, "Malformed frame.").ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (allowed.IsCancellationRequested)
        {
            // The host is shutting down, or the key was refused. Cancelling a read ends the
            // connection. The collector then connects again and is told why it cannot.
        }
        finally
        {
            await allowed.CancelAsync().ConfigureAwait(false);
            await recheck.ConfigureAwait(false);

            if (identity is not null)
            {
                rooms.RemovePublisher(identity);
                logger.LogInformation(
                    "Publisher {ClientName} ({ClientId}) disconnected.", identity.ClientName, identity.ClientId);
            }
        }
    }

    /// <summary>
    /// Reads the opening <see cref="LiveHello"/> and accepts or refuses the connection.
    /// </summary>
    /// <remarks>
    /// The version check happens here rather than on the first data frame, so a client built
    /// against a schema this hub does not understand is told so immediately and with a reason,
    /// instead of appearing to connect and then silently publishing nothing.
    /// </remarks>
    private async Task<LiveHello?> HandshakeAsync(ILiveSocket socket, PublisherPass pass, CancellationToken cancellationToken)
    {
        var payload = await socket.ReceiveAsync(cancellationToken).ConfigureAwait(false);
        if (payload is null)
        {
            return null;
        }

        var message = Deserialize(payload.Value);
        if (message is not LiveHello hello)
        {
            logger.LogWarning(
                "A publisher opened with {MessageType} instead of a hello; closing the connection.",
                message.GetType().Name);
            await CloseQuietlyAsync(socket, WebSocketCloseStatus.PolicyViolation, "Expected a hello.").ConfigureAwait(false);
            return null;
        }

        if (!LiveSchemaVersion.IsSupported(hello.SchemaVersion))
        {
            logger.LogWarning(
                "Publisher {ClientName} speaks live schema {SchemaVersion}; this hub speaks {Supported}. Refusing.",
                hello.ClientName, hello.SchemaVersion, LiveSchemaVersion.Current);
            await CloseQuietlyAsync(
                socket,
                WebSocketCloseStatus.PolicyViolation,
                $"Unsupported live schema version {hello.SchemaVersion}; this hub supports {LiveSchemaVersion.Current}.")
                .ConfigureAwait(false);
            return null;
        }

        // A collector can't pass a race of its own off as a replay, nor a replay end up in a real race.
        if ((hello.ReplayId is not null) != (pass is ReplayPass))
        {
            logger.LogWarning("{Driver} may only open the other kind of session. Refusing.", NameOf(pass));
            await CloseQuietlyAsync(
                socket, WebSocketCloseStatus.PolicyViolation, "This key is only for the other kind of session.").ConfigureAwait(false);
            return null;
        }

        if (!MayPublish(pass, hello.GameKey))
        {
            logger.LogWarning("{Driver} may not publish {GameKey}. Refusing.", NameOf(pass), hello.GameKey);
            await CloseQuietlyAsync(
                socket, WebSocketCloseStatus.PolicyViolation, "This driver may not publish this simulator.").ConfigureAwait(false);
            return null;
        }

        return hello;
    }

    private static string NameOf(PublisherPass pass) => pass switch
    {
        CollectorPass collector => collector.Owner.Name,
        ReplayPass replay => $"the replay of {replay.GameKey}",
    };

    private static bool MayPublish(PublisherPass pass, string gameKey) => pass switch
    {
        CollectorPass collector => collector.Owner.MayUpload(gameKey),
        ReplayPass replay => string.Equals(replay.GameKey, gameKey, StringComparison.OrdinalIgnoreCase),
    };

    /// <summary>
    /// The client id is whatever the collector says it is. Mixed with the driver, it cannot be used
    /// to take the place of another driver's connection.
    /// </summary>
    private static Guid PublisherId(Guid personId, Guid clientId) =>
        new(SHA256.HashData([.. personId.ToByteArray(), .. clientId.ToByteArray()]).AsSpan(0, 16));

    /// <summary>
    /// Checks the key again and again while the connection is open, and cancels <paramref name="allowed"/>
    /// once the driver may no longer publish. An identity service that does not answer changes nothing.
    /// </summary>
    private async Task CancelWhenRefusedAsync(string key, string gameKey, string driver, CancellationTokenSource allowed)
    {
        using var timer = new PeriodicTimer(options.Value.KeyCheckInterval, timeProvider);
        try
        {
            while (await timer.WaitForNextTickAsync(allowed.Token).ConfigureAwait(false))
            {
                var check = await keys.CheckAsync(key, allowed.Token).ConfigureAwait(false);
                if (check is KeyRefused || (check is KeyAllowed { Owner: var owner } && !owner.MayUpload(gameKey)))
                {
                    logger.LogWarning("{Driver} may no longer publish {GameKey}. Closing the connection.", driver, gameKey);
                    await allowed.CancelAsync().ConfigureAwait(false);
                    return;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The connection ended first.
        }
    }

    private async Task PumpAsync(ILiveSocket socket, LivePublisherIdentity identity, string gameKey, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            var payload = await socket.ReceiveAsync(cancellationToken).ConfigureAwait(false);
            if (payload is null)
            {
                return;
            }

            Dispatch(identity, gameKey, Deserialize(payload.Value));
        }
    }

    private static bool HasEverybodyOnce(IReadOnlyList<LiveDriverDto> drivers)
    {
        var known = new HashSet<string>(drivers.Count, StringComparer.Ordinal);
        return drivers.All(driver => !string.IsNullOrWhiteSpace(driver?.SimDriverId) && known.Add(driver.SimDriverId));
    }

    private void Dispatch(LivePublisherIdentity identity, string gameKey, LivePublisherMessage message)
    {
        switch (message)
        {
            // The permission was checked for the simulator in the hello, so a session has to be from that one.
            case LiveSessionFrame session when !string.Equals(session.GameKey, gameKey, StringComparison.OrdinalIgnoreCase):
                throw new InvalidDataException($"A '{gameKey}' connection announced a '{session.GameKey}' session.");

            // Everything goes by the drivers' ids, and a connector always gives them.
            case LiveSessionFrame session when string.IsNullOrWhiteSpace(session.SimDriverId):
                throw new InvalidDataException("The session does not say who is driving.");

            case LiveSessionFrame session:
                rooms.Announce(identity, session);
                break;

            case LiveStandingsFrame standings when !HasEverybodyOnce(standings.Drivers):
                throw new InvalidDataException("The timing has a car without a driver, or a driver twice.");

            case LiveStandingsFrame standings:
                rooms.ApplyStandings(identity, standings);
                break;

            case LiveCarFrame car:
                LiveCarPayload.ThrowIfInvalid(car);
                rooms.ApplyCar(identity, car);
                break;

            case LiveGoodbye goodbye:
                // The publisher is leaving the session, not the connection: it stays connected and
                // will announce the next session on the same socket.
                logger.LogInformation(
                    "Publisher {ClientId} ended session {RecordingId}. {Reason}",
                    identity.ClientId, goodbye.RecordingId, goodbye.Reason ?? "No reason given.");
                rooms.LeaveSession(identity, goodbye.RecordingId);
                break;

            case LiveHello:
                // A second hello on an established connection. Ignored rather than treated as an
                // error: nothing in it can change mid-connection, so there is nothing to apply and
                // nothing worth dropping a live race's telemetry over.
                logger.LogDebug("Publisher {ClientId} sent a duplicate hello; ignoring.", identity.ClientId);
                break;

            default:
                // A message type added to the union by a newer client. Skipping it is the correct
                // reading of a versioned wire format: the hub already accepted the schema version,
                // and refusing everything it does not recognise would break forward compatibility
                // the union was designed to allow.
                logger.LogDebug(
                    "Publisher {ClientId} sent an unhandled {MessageType}; ignoring.",
                    identity.ClientId, message.GetType().Name);
                break;
        }
    }

    private static LivePublisherMessage Deserialize(ReadOnlyMemory<byte> payload) =>
        MessagePackSerializer.Deserialize<LivePublisherMessage>(payload.Span, LiveMessagePackOptions.Default);

    private static async Task CloseQuietlyAsync(ILiveSocket socket, WebSocketCloseStatus status, string description)
    {
        // Not the request's cancellation token: it is already cancelled in some of the paths that
        // get here, and a close frame the peer never receives leaves it waiting for a timeout
        // instead of reconnecting. Bounded so a peer that has stopped reading cannot hang shutdown.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        await socket.CloseAsync(status, description, timeout.Token).ConfigureAwait(false);
    }
}
