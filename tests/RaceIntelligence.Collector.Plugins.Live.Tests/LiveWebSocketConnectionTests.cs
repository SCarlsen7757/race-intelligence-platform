using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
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

    /// <summary>It accepts the connection like any other. Without a limit the collector would wait until the hub is stopped.</summary>
    [Fact]
    public async Task A_hub_that_hangs_is_not_waited_for()
    {
        var ct = TestContext.Current.CancellationToken;
        var time = new FakeTimeProvider();
        using var hub = new TcpListener(IPAddress.Loopback, 0);
        hub.Start();
        var factory = new LiveWebSocketConnectionFactory(
            Options.Create(new LiveOptions { BaseUrl = $"http://{hub.LocalEndpoint}/", ApiKey = "a-key" }),
            time,
            NullLogger<LiveWebSocketConnectionFactory>.Instance)
        {
            GameKey = "a-game",
        };

        var connecting = factory.ConnectAsync(ct);
        using var accepted = await hub.AcceptTcpClientAsync(ct);
        connecting.IsCompleted.ShouldBeFalse();
        time.Advance(TimeSpan.FromSeconds(15));

        (await Should.ThrowAsync<TimeoutException>(connecting.WaitAsync(TimeSpan.FromSeconds(10), ct)))
            .Message.ShouldBe("The hub did not answer within 15 seconds.");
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
