using System.Net;
using System.Net.WebSockets;
using System.Reflection;
using MessagePack;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RaceIntelligence.Live.Contracts;
using RaceIntelligence.Live.Contracts.Publish;

namespace RaceIntelligence.Collector.Plugins.Live;

/// <summary>
/// A publishing connection to the live hub over a WebSocket.
/// </summary>
/// <remarks>
/// <para>
/// <b>Outbound only, and that is the whole point.</b> The collector runs on a gaming PC behind a
/// home router; the hub runs on a server the driver controls. Having the collector dial out means
/// nothing needs forwarding, no firewall rule is added to the machine the driver plays on, and NAT
/// is simply not involved. It is also why this is a WebSocket rather than the UDP broadcast the
/// idea usually starts as: UDP does not leave the subnet, does not survive NAT, and does not pass
/// through an HTTP tunnel.
/// </para>
/// <para>
/// One frame per message, MessagePack-encoded, no fragmentation: live frames are a few kilobytes
/// at most. The hub sends nothing back, but one receive is always waiting. That is how its reason for
/// closing arrives, and .NET answers the hub's pings only while there is one.
/// </para>
/// </remarks>
public sealed class LiveWebSocketConnection : ILiveConnection
{
    private readonly WebSocket _socket;
    private readonly ILogger _logger;

    /// <summary>
    /// Serializes sends. A WebSocket permits only one send at a time, and violating that faults the
    /// socket rather than interleaving — cheap insurance even though the drain loop is the only
    /// caller today.
    /// </summary>
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    internal LiveWebSocketConnection(WebSocket socket, ILogger logger)
    {
        _socket = socket;
        _logger = logger;
        Closed = ReceiveUntilClosedAsync();
    }

    /// <inheritdoc />
    public Task<string?> Closed { get; }

    private async Task<string?> ReceiveUntilClosedAsync()
    {
        var ignored = new byte[256];
        while (true)
        {
            var received = await _socket.ReceiveAsync(ignored.AsMemory(), CancellationToken.None).ConfigureAwait(false);
            if (received.MessageType == WebSocketMessageType.Close)
            {
                return _socket.CloseStatusDescription;
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask SendAsync(LivePublisherMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        cancellationToken.ThrowIfCancellationRequested();
        byte[] payload = MessagePackSerializer.Serialize(message, LiveMessagePackOptions.Default);

        await _sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _socket.SendAsync(payload, WebSocketMessageType.Binary, endOfMessage: true, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                // A brief, bounded close handshake. A hub that has already gone away will not
                // answer, and waiting on it would stall collector shutdown for nothing.
                using var closeTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, statusDescription: null, closeTimeout.Token)
                    .ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or ObjectDisposedException)
        {
            _logger.LogDebug(ex, "The live connection did not close cleanly; disposing it anyway.");
        }
        finally
        {
            _socket.Dispose();
            _sendLock.Dispose();
        }
    }
}

/// <summary>Opens <see cref="LiveWebSocketConnection"/>s from <see cref="LiveOptions"/>.</summary>
public sealed class LiveWebSocketConnectionFactory(
    IOptions<LiveOptions> options,
    TimeProvider timeProvider,
    ILogger<LiveWebSocketConnectionFactory> logger) : ILiveConnectionFactory
{
    /// <summary>The hub path a collector publishes to. The viewing endpoint is separate and open.</summary>
    private const string PublishPath = "live/publish";

    /// <summary>Longer than the gateway needs to try another hub.</summary>
    private static readonly TimeSpan AnswersWithin = TimeSpan.FromSeconds(15);

    private readonly LiveOptions _live = options.Value;

    /// <summary>
    /// This installation's stable id. Generated once per process when unconfigured, so at least a
    /// single run is consistent — see <see cref="LiveOptions.ClientId"/>.
    /// </summary>
    private readonly Guid _clientId = options.Value.ClientId ?? Guid.NewGuid();

    /// <inheritdoc />
    public async Task<ILiveConnection> ConnectAsync(CancellationToken cancellationToken)
    {
        var socket = new ClientWebSocket();
        try
        {
            socket.Options.CollectHttpResponseDetails = true;
            socket.Options.SetRequestHeader("X-Api-Key", _live.ApiKey);

            // Dangerous only for secrets, and the key is not sent on the socket itself.
            socket.Options.DangerousDeflateOptions = new WebSocketDeflateOptions();

            // A hub that has gone without a word would otherwise look connected until there is something to send. This has to
            // be well below the 30 seconds that a race waits for a collector that is away.
            socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(5);
            socket.Options.KeepAliveTimeout = TimeSpan.FromSeconds(10);

            await OpenAsync(socket, cancellationToken).ConfigureAwait(false);

            var connection = new LiveWebSocketConnection(socket, logger);

            await connection.SendAsync(
                new LiveHello(
                    LiveSchemaVersion.Current,
                    _clientId,
                    string.IsNullOrWhiteSpace(_live.ClientName) ? "Collector" : _live.ClientName,
                    ClientVersion,
                    GameKey,
                    ReplayId),
                cancellationToken).ConfigureAwait(false);

            logger.LogInformation("Publishing live telemetry to {Uri} as client {ClientId}.", BuildUri(), _clientId);
            return connection;
        }
        catch (WebSocketException) when (socket.HttpStatusCode is HttpStatusCode.Unauthorized)
        {
            socket.Dispose();
            throw new LiveConnectionClosedException("It does not accept this key.");
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    /// <summary>A hub that hangs accepts the connection, and never answers.</summary>
    private async Task OpenAsync(ClientWebSocket socket, CancellationToken cancellationToken)
    {
        using var timeout = new CancellationTokenSource(AnswersWithin, timeProvider);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            await socket.ConnectAsync(BuildUri(), either.Token).ConfigureAwait(false);
        }
        catch (Exception) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"The hub did not answer within {AnswersWithin.TotalSeconds:0} seconds.");
        }
    }

    /// <summary>
    /// Turns the configured HTTP base address into the WebSocket URL of the publishing endpoint.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The scheme is switched here rather than being configured as <c>ws</c>/<c>wss</c> so the hub's
    /// address is written the same way every other endpoint in the configuration is.
    /// </para>
    /// <para>
    /// <b>Service discovery does not apply to this address.</b> A <see cref="ClientWebSocket"/> dials
    /// the URI directly and never passes through an <c>HttpClient</c>, which is where
    /// ServiceDefaults attaches the resolving handler — so a logical name such as
    /// <c>https+http://web/</c> would reach DNS unresolved and fail. Unlike
    /// <c>Collector:Ingest:BaseUrl</c>, this must be given a real address; the AppHost supplies the
    /// hub's resolved endpoint for exactly this reason.
    /// </para>
    /// </remarks>
    private Uri BuildUri()
    {
        var http = new Uri(new Uri(_live.BaseUrl), PublishPath);
        var builder = new UriBuilder(http)
        {
            Scheme = http.Scheme == Uri.UriSchemeHttps ? "wss" : "ws",
        };

        return builder.Uri;
    }

    /// <summary>
    /// Set by the collector at startup. A property rather than a constructor parameter because the
    /// simulator is chosen in <c>Program.cs</c>, and threading it through configuration would make
    /// it settable to something that disagrees with the connector actually registered.
    /// </summary>
    public string GameKey { get; init; } = string.Empty;

    /// <summary>Which replay of a stored session is published. Null for a collector.</summary>
    public Guid? ReplayId { get; init; }

    private static string ClientVersion { get; } =
        typeof(LiveWebSocketConnectionFactory).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? "unknown";
}
