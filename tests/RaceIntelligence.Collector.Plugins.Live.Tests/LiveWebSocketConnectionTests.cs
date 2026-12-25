using System.Net.WebSockets;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace RaceIntelligence.Collector.Plugins.Live.Tests;

public sealed class LiveWebSocketConnectionTests
{
    [Theory]
    [InlineData("This driver may not publish this simulator.")]
    [InlineData(null)]
    public async Task A_connection_that_the_hub_closes_ends_with_its_reason(string? reason)
    {
        var closes = Task.FromResult(new ValueWebSocketReceiveResult(0, WebSocketMessageType.Close, endOfMessage: true));
        await using var connection = Connect(new ReceivingWebSocket(closes, reason));

        (await connection.Closed).ShouldBe(reason);
    }

    [Fact]
    public async Task A_connection_that_breaks_is_not_closed_by_the_hub()
    {
        var breaks = Task.FromException<ValueWebSocketReceiveResult>(
            new WebSocketException(WebSocketError.ConnectionClosedPrematurely));
        await using var connection = Connect(new ReceivingWebSocket(breaks));

        await Should.ThrowAsync<WebSocketException>(() => connection.Closed);
    }

    private static LiveWebSocketConnection Connect(WebSocket socket) => new(socket, NullLogger.Instance);

    /// <summary>A socket on which one thing happens.</summary>
    private sealed class ReceivingWebSocket(Task<ValueWebSocketReceiveResult> next, string? reason = null) : WebSocket
    {
        public override WebSocketCloseStatus? CloseStatus => WebSocketCloseStatus.NormalClosure;

        public override string? CloseStatusDescription => reason;

        public override WebSocketState State => WebSocketState.Closed;

        public override string? SubProtocol => null;

        public override ValueTask<ValueWebSocketReceiveResult> ReceiveAsync(Memory<byte> buffer, CancellationToken cancellationToken) =>
            new(next);

        public override Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public override Task CloseAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public override Task CloseOutputAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public override void Abort()
        {
        }

        public override void Dispose()
        {
        }
    }
}
