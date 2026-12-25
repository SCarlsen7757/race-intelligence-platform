using RaceIntelligence.Live.Contracts.Publish;

namespace RaceIntelligence.Collector.Plugins.Live;

/// <summary>
/// One connection to the live hub, for the lifetime of which frames can be sent.
/// </summary>
/// <remarks>
/// The seam that lets <see cref="LivePublishService"/>'s reconnect and drain logic be tested
/// without a hub, a socket, or a network — the same role
/// <c>Connectors.RaceRoom.Interop.ISharedMemoryView</c> plays for the shared-memory reader.
/// Production uses <see cref="LiveWebSocketConnection"/>.
/// </remarks>
public interface ILiveConnection : IAsyncDisposable
{
    /// <summary>
    /// Sends one message. Throws when the connection has failed, which is how the caller learns to
    /// reconnect.
    /// </summary>
    ValueTask SendAsync(LivePublisherMessage message, CancellationToken cancellationToken);

    /// <summary>
    /// Completes when the hub ends the connection, with the reason if it gave one, and fails when the connection
    /// broke. The hub reads
    /// <see cref="LiveHello"/> only after it has accepted the socket, so this is also how it refuses a collector.
    /// </summary>
    Task<string?> Closed { get; }
}

/// <summary>The hub ended the connection.</summary>
/// <param name="reason">What it said, if anything.</param>
public sealed class LiveConnectionClosedException(string? reason)
    : Exception(string.IsNullOrWhiteSpace(reason) ? "The hub closed the live connection without a reason." : $"The hub closed the live connection: {reason}");

/// <summary>Opens connections to the live hub.</summary>
/// <remarks>
/// Separate from <see cref="ILiveConnection"/> because reconnecting means getting a <i>new</i>
/// connection: a failed WebSocket cannot be reopened, only replaced.
/// </remarks>
public interface ILiveConnectionFactory
{
    /// <summary>
    /// Opens a connection and sends <see cref="LiveHello"/>. A wrong key fails here. A refusal of what the hello
    /// says comes through <see cref="ILiveConnection.Closed"/>.
    /// </summary>
    Task<ILiveConnection> ConnectAsync(CancellationToken cancellationToken);
}
