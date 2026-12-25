using System.Net.WebSockets;
using System.Net;
using System.Text.Json;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RaceIntelligence.Collector.Plugins.Live;
using RaceIntelligence.Collector.TestSupport;
using RaceIntelligence.Identity.Client;
using RaceIntelligence.Live.Contracts.Publish;
using RaceIntelligence.Live.Contracts.View;
using RaceIntelligence.Web.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Web.Tests.Integration;

/// <summary>
/// The spine end to end, over real sockets: a collector publishes, a race engineer watches.
/// </summary>
/// <remarks>
/// Deliberately few. Everything about the hub's behaviour is faster and more precisely stated
/// against <see cref="FakeLiveSocket"/>; what these add is the layer underneath it — the HTTP
/// upgrade, the key check on that upgrade, and real WebSocket framing — which no fake can vouch
/// for.
/// </remarks>
public sealed class LiveEndpointsEndToEndTests
{
    /// <summary>
    /// The whole first slice in one test: bytes from a collector become a timing tower in a browser.
    /// </summary>
    [Fact]
    public async Task A_published_session_becomes_a_timing_tower_in_a_browser()
    {
        await using var server = await LiveHubServer.StartAsync();

        using var publisher = await server.ConnectPublisherAsync();
        await LiveHubServer.SendAsync(publisher, LiveDtoFactory.Hello());
        await LiveHubServer.SendAsync(publisher, LiveDtoFactory.SessionFrame(track: "Spa", simDriverId: "2"));

        using var viewer = await server.ConnectViewerAsync();

        // The room list arrives unprompted — it is the dashboard's landing view.
        var rooms = await LiveHubServer.ReceiveUntilAsync<RoomListMessage>(
            viewer, message => message.Rooms.Count > 0);
        var room = rooms.Rooms.ShouldHaveSingleItem();
        room.TrackName.ShouldBe("Spa");

        await LiveHubServer.SendAsync(viewer, new WatchRoomCommand(room.RoomId));
        await LiveHubServer.SendAsync(publisher, LiveDtoFactory.StandingsFrame(driverCount: 3));

        var tower = await LiveHubServer.ReceiveUntilAsync<TowerSnapshotMessage>(
            viewer, message => message.Drivers.Count == 3);

        // The driver whose own machine is publishing is the one that can be opened into a telemetry
        // panel, and the tier is how the dashboard knows.
        tower.Drivers.Single(row => row.DriverKey == "2").Tier.ShouldBe(LiveDataTier.Self);
        tower.Drivers.Count(row => row.Tier == LiveDataTier.Observed).ShouldBe(2);
    }

    /// <summary>
    /// A simulator with no speed, engine speed, pedals or tyres goes from its sample to a browser
    /// without anything on the way needing a value it does not have.
    /// </summary>
    [Fact]
    public async Task Another_simulators_car_goes_from_its_sample_to_a_viewer()
    {
        var ct = TestContext.Current.CancellationToken;
        var session = SessionInfoFactory.Create();
        var outbox = new LiveOutbox(NullLogger<LiveOutbox>.Instance);
        var observer = new LiveObserver<FakeSample>(
            outbox, new HeadingProjection(), Options.Create(new LiveOptions()), TimeProvider.System);

        await using var server = await LiveHubServer.StartAsync();
        using var publisher = await server.ConnectPublisherAsync();
        await LiveHubServer.SendAsync(publisher, LiveDtoFactory.Hello(gameKey: session.GameVersion.Game.Key));
        observer.OnSessionStarted(session, ct);
        await SendOutboxAsync();

        using var viewer = await server.ConnectViewerAsync();
        var rooms = await LiveHubServer.ReceiveUntilAsync<RoomListMessage>(viewer, message => message.Rooms.Count > 0);
        rooms.Rooms[0].GameKey.ShouldBe("fake");
        await LiveHubServer.SendAsync(viewer, new WatchRoomCommand(rooms.Rooms[0].RoomId));
        await LiveHubServer.SendAsync(viewer, new FocusDriverCommand($"{session.SimDriverId}"));

        // Published over and over, the way a collector does: a frame sent before the hub has handled
        // the focus command is not routed to this viewer.
        using var publishing = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var pump = Task.Run(
            async () =>
            {
                for (long sequence = 0; !publishing.IsCancellationRequested; sequence++)
                {
                    observer.OnSample(FakeSample.Create(session.RecordingId, sequence), ct);
                    await SendOutboxAsync();
                    await Task.Delay(16, publishing.Token);
                }
            },
            publishing.Token);

        var frame = await LiveHubServer.ReceiveUntilAsync<CarFrameMessage>(
            viewer, message => message.Rate is LiveRate.Fast);

        await publishing.CancelAsync();
        await pump.WaitAsync(TimeSpan.FromSeconds(5), ct).ContinueWith(_ => { }, TaskScheduler.Default);

        frame.DriverKey.ShouldBe($"{session.SimDriverId}");
        Encoding.UTF8.GetString(frame.Payload.Span).ShouldBe("""{"headingDegrees":90.5}""");

        async Task SendOutboxAsync()
        {
            while (outbox.TryRead() is { } message)
            {
                await LiveHubServer.SendAsync(publisher, message);
            }
        }
    }

    private sealed class HeadingProjection : ILiveProjection<FakeSample>
    {
        public void Reset()
        {
        }

        public byte[]? Project(FakeSample sample, LiveRate rate) =>
            JsonSerializer.SerializeToUtf8Bytes(new { headingDegrees = sample.HeadingDegrees });
    }

    /// <summary>
    /// The upgrade itself is refused, before any socket exists. Checking after
    /// <c>AcceptWebSocketAsync</c> would be too late — the response is committed by then and there
    /// is no 401 left to return.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("wrong-key")]
    public async Task Publishing_without_the_right_key_is_refused_at_the_upgrade(string? apiKey)
    {
        await using var server = await LiveHubServer.StartAsync();

        var connecting = server.ConnectPublisherAsync(apiKey);

        var failure = await Should.ThrowAsync<WebSocketException>(connecting);
        failure.Message.ShouldContain("401");
    }

    /// <summary>Not a 401, which would tell the collector that its key is wrong.</summary>
    [Fact]
    public async Task Publishing_while_keys_cannot_be_checked_asks_the_collector_to_come_back()
    {
        await using var server = await LiveHubServer.StartAsync(keys: new() { Answer = new KeyCheckUnavailable() });

        var failure = await Should.ThrowAsync<WebSocketException>(server.ConnectPublisherAsync());

        failure.Message.ShouldContain("503");
    }

    /// <summary>
    /// The hub reads the hello after it has accepted the socket, so the reason for a refusal comes in the closing frame.
    /// </summary>
    [Fact]
    public async Task A_collector_hears_why_the_hub_does_not_want_it()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await LiveHubServer.StartAsync();
        var factory = new LiveWebSocketConnectionFactory(
            Options.Create(new LiveOptions { BaseUrl = server.BaseAddress.ToString(), ApiKey = FakeCollectorKeys.Key }),
            NullLogger<LiveWebSocketConnectionFactory>.Instance)
        {
            GameKey = "a-game-that-this-driver-may-not-publish",
        };

        await using var connection = await factory.ConnectAsync(ct);

        (await connection.Closed.WaitAsync(TimeSpan.FromSeconds(10), ct)).ShouldBe("This driver may not publish this simulator.");
    }

    /// <summary>The hub may be on a home connection, and the timing is nearly the same every time.</summary>
    [Fact]
    public async Task Both_sockets_are_compressed_for_who_offers_it()
    {
        await using var server = await LiveHubServer.StartAsync();

        using var publisher = await server.ConnectPublisherAsync();
        using var viewer = await server.ConnectViewerAsync();

        foreach (var socket in new[] { publisher, viewer })
        {
            var headers = socket.HttpResponseHeaders.ShouldNotBeNull();
            headers.ShouldContainKey("Sec-WebSocket-Extensions");
            headers["Sec-WebSocket-Extensions"].ShouldHaveSingleItem().ShouldStartWith("permessage-deflate");
        }
    }

    /// <summary>
    /// A command of a few kilobytes on the wire can be megabytes once it is unpacked, and anybody can
    /// open the viewing socket. The cap has to count what comes out.
    /// </summary>
    [Fact]
    public async Task A_command_that_unpacks_to_more_than_the_cap_ends_the_connection()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await LiveHubServer.StartAsync();
        using var viewer = await server.ConnectViewerAsync();
        await LiveHubServer.ReceiveUntilAsync<RoomListMessage>(viewer);

        await viewer.SendAsync(
            LiveHubServer.Utf8(new string(' ', 4 * 1024 * 1024)), WebSocketMessageType.Text, endOfMessage: true, ct);

        var answer = await viewer.ReceiveAsync(new byte[1024].AsMemory(), ct).AsTask()
            .WaitAsync(TimeSpan.FromSeconds(10), ct);
        answer.MessageType.ShouldBe(WebSocketMessageType.Close);
        viewer.CloseStatus.ShouldBe(WebSocketCloseStatus.MessageTooBig);
    }

    /// <summary>Viewing needs no key at all — that is the whole point of the split.</summary>
    [Fact]
    public async Task Viewing_needs_no_key()
    {
        await using var server = await LiveHubServer.StartAsync();

        using var viewer = await server.ConnectViewerAsync();

        (await LiveHubServer.ReceiveUntilAsync<RoomListMessage>(viewer)).Rooms.ShouldBeEmpty();
    }

    /// <summary>
    /// The REST room list is the same message the socket opens with, so the dashboard can paint
    /// before it has a socket without needing a second parser.
    /// </summary>
    [Fact]
    public async Task The_room_list_is_readable_over_plain_http_in_the_same_shape()
    {
        await using var server = await LiveHubServer.StartAsync();

        using var publisher = await server.ConnectPublisherAsync();
        await LiveHubServer.SendAsync(publisher, LiveDtoFactory.Hello());
        await LiveHubServer.SendAsync(publisher, LiveDtoFactory.SessionFrame(track: "Monza"));

        // The publisher's frames cross a real socket, so give the hub a moment to apply them.
        string json = string.Empty;
        for (int i = 0; i < 100 && !json.Contains("Monza", StringComparison.Ordinal); i++)
        {
            json = await server.GetRoomListJsonAsync();
            if (!json.Contains("Monza", StringComparison.Ordinal))
            {
                await Task.Delay(20, TestContext.Current.CancellationToken);
            }
        }

        json.ShouldContain("\"type\":\"roomList\"");
        json.ShouldContain("Monza");
    }

    /// <summary>
    /// A malformed upgrade is a 400, not an unhandled exception — anyone can reach the viewing
    /// endpoint with a plain browser request.
    /// </summary>
    [Fact]
    public async Task A_plain_get_on_a_socket_endpoint_is_a_bad_request()
    {
        await using var server = await LiveHubServer.StartAsync();

        using var client = new HttpClient { BaseAddress = server.BaseAddress };
        var response = await client.GetAsync(
            "live/view", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    /// <summary>
    /// The viewing socket is open — no key — so the origin check is the only thing standing between
    /// a session's live timing and any page that cares to open a socket at it. Before the dashboard
    /// moved to its own origin this was unset, which means every origin was accepted.
    /// </summary>
    [Fact]
    public async Task A_browser_on_an_unlisted_origin_is_refused_the_upgrade()
    {
        await using var server = await LiveHubServer.StartAsync();

        var refused = await Should.ThrowAsync<WebSocketException>(
            () => server.ConnectViewerAsync("http://not-the-dashboard.test"));

        refused.Message.ShouldContain("403");
    }

    /// <summary>
    /// The configured origin still gets in, and a client that sends no <c>Origin</c> at all — a
    /// collector, curl, a test harness — is unaffected. Origin is a browser's self-report about
    /// which page opened the connection; it says nothing about a program, and treating its absence
    /// as a rejection would break every non-browser client for no gain.
    /// </summary>
    [Fact]
    public async Task The_configured_origin_and_clients_that_send_none_are_both_accepted()
    {
        await using var server = await LiveHubServer.StartAsync();

        using var dashboard = await server.ConnectViewerAsync(LiveHubServer.AllowedOrigin);
        dashboard.State.ShouldBe(WebSocketState.Open);

        using var collector = await server.ConnectViewerAsync();
        collector.State.ShouldBe(WebSocketState.Open);
    }

    /// <summary>
    /// An empty origin list means "accept every origin" as far as ASP.NET Core is concerned, so a
    /// hub that forgot the setting would look configured and be open to every page on the internet.
    /// Refusing to start is the honest outcome.
    /// </summary>
    [Fact]
    public async Task The_hub_refuses_to_start_with_no_allowed_origins()
    {
        var failure = await Should.ThrowAsync<OptionsValidationException>(
            () => LiveHubServer.StartAsync(new Dictionary<string, string?>
            {
                ["Live:AllowedOrigins:0"] = null,
            }));

        failure.Message.ShouldContain("Live:AllowedOrigins");
    }

    /// <summary>
    /// The hub serves no UI. Answering a request for anything that is not an API or a socket with a
    /// page of HTML would hide a typo in a fetch URL behind a 200.
    /// </summary>
    [Fact]
    public async Task An_unmatched_route_is_a_not_found_rather_than_an_spa_fallback()
    {
        await using var server = await LiveHubServer.StartAsync();

        using var client = new HttpClient { BaseAddress = server.BaseAddress };
        var response = await client.GetAsync("rooms/abc123", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
