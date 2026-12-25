using System.Net.WebSockets;
using RaceIntelligence.Identity.Client;
using RaceIntelligence.Live.Contracts;
using RaceIntelligence.Live.Contracts.Publish;
using RaceIntelligence.Live.Contracts.View;
using RaceIntelligence.Web.Features.PublishTelemetry;
using RaceIntelligence.Web.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Web.Tests.Features.PublishTelemetry;

/// <summary>
/// Covers the hub's side of a collector's publishing connection: the handshake, what a frame does,
/// and what happens when the socket goes away.
/// </summary>
public sealed class PublisherSessionTests
{
    [Fact]
    public async Task A_hello_then_a_session_frame_opens_a_room()
    {
        var hub = new LiveHubFixture();
        var socket = new FakeLiveSocket();
        var clientId = Guid.NewGuid();

        socket.Push(LiveDtoFactory.Hello(clientId));
        socket.Push(LiveDtoFactory.SessionFrame(track: "Monza"));
        socket.Push(LiveDtoFactory.StandingsFrame(driverCount: 5));
        socket.PushClose();

        await hub.PublishAsync(socket);

        // The publisher has disconnected, so the room has no publishers — but it survives its
        // publisher leaving, which is what a reconnect depends on.
        var room = hub.Rooms.BuildRoomList().Rooms.ShouldHaveSingleItem();
        room.TrackName.ShouldBe("Monza");
    }

    /// <summary>
    /// Rejected at the handshake rather than on the first frame, so a client built against a schema
    /// this hub does not understand is told immediately and with a reason — instead of appearing to
    /// connect and then silently publishing nothing.
    /// </summary>
    /// <remarks>
    /// The mismatch this actually catches before the project ships is a stale process: a collector
    /// left running from an earlier build, against a hub that has since moved on. The wire shape is
    /// free to change in place while nothing is deployed (see the versioning rule in CLAUDE.md), so
    /// the handshake is what turns that into a named refusal rather than a decode error mid-race.
    /// The refusal therefore has to name <b>both</b> versions, or it says only that something is
    /// wrong and not which side is behind.
    /// </remarks>
    [Fact]
    public async Task A_client_speaking_an_unsupported_schema_is_refused_with_a_reason()
    {
        var hub = new LiveHubFixture();
        var socket = new FakeLiveSocket();

        socket.Push(LiveDtoFactory.Hello(schemaVersion: 99));

        await hub.PublishAsync(socket);

        socket.ClosedWith.ShouldBe(WebSocketCloseStatus.PolicyViolation);
        socket.CloseDescription.ShouldNotBeNull()
            .ShouldContain("99", Case.Sensitive, "the refusal names the version the client speaks");
        socket.CloseDescription.ShouldContain(
            LiveSchemaVersion.Current.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Case.Sensitive,
            "and the version this hub speaks, so the operator knows what to upgrade to");
        hub.Rooms.Count.ShouldBe(0);
    }

    [Fact]
    public async Task A_connection_that_does_not_open_with_a_hello_is_refused()
    {
        var hub = new LiveHubFixture();
        var socket = new FakeLiveSocket();

        socket.Push(LiveDtoFactory.SessionFrame());

        await hub.PublishAsync(socket);

        socket.ClosedWith.ShouldBe(WebSocketCloseStatus.PolicyViolation);
        hub.Rooms.Count.ShouldBe(0);
    }

    /// <summary>
    /// Undecodable bytes leave the stream position untrustworthy, so there is nothing to
    /// resynchronise to — the connection ends and the collector's own retry loop reconnects.
    /// </summary>
    [Theory]
    [InlineData((byte)0xC1, true)]
    [InlineData((byte)0xC1, false)]
    [InlineData((byte)0xC0, true)] // Nothing, in MessagePack.
    [InlineData((byte)0xC0, false)]
    public async Task An_undecodable_or_empty_frame_closes_the_connection(byte frame, bool isFirst)
    {
        var hub = new LiveHubFixture();
        var socket = new FakeLiveSocket();

        if (!isFirst)
        {
            socket.Push(LiveDtoFactory.Hello());
        }

        socket.Push([frame]);

        await hub.PublishAsync(socket);

        socket.ClosedWith.ShouldBe(WebSocketCloseStatus.InvalidPayloadData);
    }

    /// <summary>
    /// A payload is written into viewers' messages as it stands, so one that is not a whole JSON
    /// object would break the message around it, and one that is not UTF-8 would make browsers drop
    /// their connection.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("90.5")]
    [InlineData("[1,2]")]
    [InlineData("{\"headingDegrees\":")]
    [InlineData("{},\"roomId\":\"another\"")]
    [InlineData("{}{}")]
    public Task A_payload_that_is_not_one_json_object_closes_the_connection(string payload) =>
        ShouldCloseOnAsync(LiveDtoFactory.CarFrame(payload: payload));

    [Fact]
    public Task A_payload_that_is_not_utf8_closes_the_connection() =>
        ShouldCloseOnAsync(LiveDtoFactory.CarFrame() with { Payload = new byte[] { (byte)'{', (byte)'"', 0xFF, (byte)'"', (byte)':', (byte)'1', (byte)'}' } });

    [Fact]
    public Task An_unknown_rate_closes_the_connection() =>
        ShouldCloseOnAsync(LiveDtoFactory.CarFrame(rate: (LiveRate)7));

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public async Task A_session_or_a_car_without_a_driver_closes_the_connection(string driver)
    {
        await ShouldCloseOnAsync(LiveDtoFactory.SessionFrame(simDriverId: driver));
        await ShouldCloseOnAsync(LiveDtoFactory.StandingsFrameOf(LiveDtoFactory.RecordingId, LiveDtoFactory.Driver(), LiveDtoFactory.Driver(driver)));
    }

    [Fact]
    public Task A_driver_who_is_in_the_timing_twice_closes_the_connection() =>
        ShouldCloseOnAsync(LiveDtoFactory.StandingsFrameOf(LiveDtoFactory.RecordingId, LiveDtoFactory.Driver("7"), LiveDtoFactory.Driver("7")));

    private static async Task ShouldCloseOnAsync(LivePublisherMessage message)
    {
        var hub = new LiveHubFixture();
        var socket = new FakeLiveSocket();

        socket.Push(LiveDtoFactory.Hello());
        socket.Push(LiveDtoFactory.SessionFrame());
        socket.Push(message);

        await hub.PublishAsync(socket);

        socket.ClosedWith.ShouldBe(WebSocketCloseStatus.InvalidPayloadData);
    }

    [Fact]
    public async Task A_driver_without_permission_for_the_simulator_is_refused()
    {
        var hub = new LiveHubFixture();
        var socket = new FakeLiveSocket();
        socket.Push(LiveDtoFactory.Hello(gameKey: "another-sim"));

        await hub.PublishAsync(socket);

        socket.ClosedWith.ShouldBe(WebSocketCloseStatus.PolicyViolation);
    }

    /// <summary>Two replays of one session, and the session itself, on the same track at the same time.</summary>
    [Fact]
    public async Task Every_replay_has_a_room_of_its_own()
    {
        var hub = new LiveHubFixture();
        var (one, two) = (Guid.NewGuid(), Guid.NewGuid());
        await PublishAsync(LiveDtoFactory.Hello(), new CollectorPass(FakeCollectorKeys.Key, FakeCollectorKeys.Owner));
        await PublishAsync(LiveDtoFactory.Hello(replayId: one), new ReplayPass("raceroom"));
        await PublishAsync(LiveDtoFactory.Hello(replayId: two), new ReplayPass("raceroom"));

        var rooms = hub.Rooms.BuildRoomList().Rooms;
        rooms.Count.ShouldBe(3);
        rooms.Where(room => room.IsReplay).Select(room => room.RoomId).ShouldBe([$"replay-{one:n}", $"replay-{two:n}"], ignoreOrder: true);

        Task PublishAsync(LiveHello hello, PublisherPass pass)
        {
            var socket = new FakeLiveSocket();
            socket.Push(hello);
            socket.Push(LiveDtoFactory.SessionFrame());
            socket.PushClose();
            return hub.PublishAsync(socket, pass);
        }
    }

    [Theory]
    [InlineData(true, false, "raceroom")]
    [InlineData(false, true, "raceroom")]
    [InlineData(true, true, "another-sim")]
    public async Task A_replay_key_only_opens_replays_of_its_game_and_a_collector_key_none(
        bool replayKey, bool replay, string gameKey)
    {
        var hub = new LiveHubFixture();
        var socket = new FakeLiveSocket();
        socket.Push(LiveDtoFactory.Hello(gameKey: gameKey, replayId: replay ? Guid.NewGuid() : null));

        await hub.PublishAsync(socket, replayKey
            ? new ReplayPass("raceroom")
            : new CollectorPass(FakeCollectorKeys.Key, FakeCollectorKeys.Owner));

        socket.ClosedWith.ShouldBe(WebSocketCloseStatus.PolicyViolation);
        hub.Rooms.Count.ShouldBe(0);
    }

    /// <summary>Viewers know a session by its id alone.</summary>
    [Fact]
    public async Task A_replay_cannot_take_the_id_of_a_session_that_people_watch()
    {
        var hub = new LiveHubFixture();
        await PublishAsync(LiveDtoFactory.Hello(), new CollectorPass(FakeCollectorKeys.Key, FakeCollectorKeys.Owner));
        var race = hub.Rooms.BuildRoomList().Rooms.ShouldHaveSingleItem();

        await PublishAsync(LiveDtoFactory.Hello(replayId: Guid.Parse(race.RoomId)), new ReplayPass("raceroom"));

        hub.Rooms.BuildRoomList().Rooms.Select(room => room.RoomId).ShouldBeUnique();
        hub.Rooms.FindByRoomId(race.RoomId)!.Summarize().IsReplay.ShouldBeFalse();

        Task PublishAsync(LiveHello hello, PublisherPass pass)
        {
            var socket = new FakeLiveSocket();
            socket.Push(hello);
            socket.Push(LiveDtoFactory.SessionFrame());
            socket.PushClose();
            return hub.PublishAsync(socket, pass);
        }
    }

    [Fact]
    public async Task A_replay_has_one_room_whatever_session_it_says_it_is()
    {
        var hub = new LiveHubFixture();
        var socket = new FakeLiveSocket();
        socket.Push(LiveDtoFactory.Hello(replayId: Guid.NewGuid()));
        socket.Push(LiveDtoFactory.SessionFrame());
        socket.Push(LiveDtoFactory.SessionFrame() with { TrackName = "Another track" });
        socket.PushClose();

        await hub.PublishAsync(socket, new ReplayPass("raceroom"));

        hub.Rooms.Count.ShouldBe(1);
    }

    /// <summary>The identity service has never heard of a replay key.</summary>
    [Fact]
    public async Task A_replay_goes_on_when_collector_keys_are_checked_again()
    {
        var hub = new LiveHubFixture();
        hub.Keys.Answer = new KeyRefused();
        var socket = new FakeLiveSocket();
        socket.Push(LiveDtoFactory.Hello(replayId: Guid.NewGuid()));
        socket.Push(LiveDtoFactory.SessionFrame());
        var publishing = hub.PublishAsync(socket, new ReplayPass("raceroom"));
        await UntilAsync(() => hub.Rooms.Count == 1);

        hub.Time.Advance(3 * hub.Options.Value.KeyCheckInterval);

        await Task.Delay(50, TestContext.Current.CancellationToken);
        publishing.IsCompleted.ShouldBeFalse();
        hub.Keys.Checks.ShouldBe(0);
        socket.PushClose();
        await publishing;
    }

    [Fact]
    public void A_game_without_a_replay_key_lets_nobody_in_with_an_empty_one()
    {
        var keys = new Dictionary<string, string?> { ["raceroom"] = "replays", ["another-sim"] = "" };

        ReplayPass.From("replays", keys).ShouldBe(new ReplayPass("raceroom"));
        ReplayPass.From("", keys).ShouldBeNull();
        ReplayPass.From("replay", keys).ShouldBeNull();
    }

    /// <summary>Otherwise the hello would be a way around the permission.</summary>
    [Fact]
    public async Task A_session_from_another_simulator_than_the_hello_closes_the_connection()
    {
        var hub = new LiveHubFixture();
        var socket = new FakeLiveSocket();
        socket.Push(LiveDtoFactory.Hello());
        socket.Push(LiveDtoFactory.SessionFrame(gameKey: "another-sim"));

        await hub.PublishAsync(socket);

        socket.ClosedWith.ShouldBe(WebSocketCloseStatus.InvalidPayloadData);
        hub.Rooms.Count.ShouldBe(0);
    }

    /// <summary>A collector chooses its own client id, so another driver could send the same one.</summary>
    [Fact]
    public async Task A_copied_client_id_does_not_replace_another_drivers_connection()
    {
        var hub = new LiveHubFixture();
        var clientId = Guid.NewGuid();
        var (victim, intruder) = (new FakeLiveSocket(), new FakeLiveSocket());
        victim.Push(LiveDtoFactory.Hello(clientId));
        victim.Push(LiveDtoFactory.SessionFrame());
        var publishing = hub.PublishAsync(victim);
        await UntilAsync(() => hub.Rooms.Count == 1);

        intruder.Push(LiveDtoFactory.Hello(clientId));
        intruder.Push(LiveDtoFactory.SessionFrame());
        intruder.PushClose();
        await hub.PublishAsync(intruder, FakeCollectorKeys.Owner with { PersonId = Guid.NewGuid() });

        hub.Time.Advance(TimeSpan.FromSeconds(3));
        hub.Rooms.BuildRoomList().Rooms.Select(room => room.Publishers.Count).ShouldBe([1, 0], ignoreOrder: true);
        victim.PushClose();
        await publishing;
    }

    /// <summary>Whether the key was revoked or only the permission, the open connection must end.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_open_connection_ends_once_its_driver_may_no_longer_publish(bool keepsKey)
    {
        var hub = new LiveHubFixture();
        var socket = new FakeLiveSocket();
        socket.Push(LiveDtoFactory.Hello());
        socket.Push(LiveDtoFactory.SessionFrame());
        var publishing = hub.PublishAsync(socket);
        await UntilAsync(() => hub.Rooms.Count == 1);

        hub.Keys.Answer = keepsKey ? new KeyAllowed(FakeCollectorKeys.Owner with { UploadSims = [] }) : new KeyRefused();
        hub.Time.Advance(hub.Options.Value.KeyCheckInterval);

        await publishing.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        hub.Rooms.BuildRoomList().Rooms.ShouldHaveSingleItem().Publishers.ShouldBeEmpty();
    }

    [Fact]
    public async Task An_open_connection_survives_an_identity_service_that_is_down()
    {
        var hub = new LiveHubFixture();
        var socket = new FakeLiveSocket();
        socket.Push(LiveDtoFactory.Hello());
        socket.Push(LiveDtoFactory.SessionFrame());
        var publishing = hub.PublishAsync(socket);
        await UntilAsync(() => hub.Rooms.Count == 1);

        hub.Keys.Answer = new KeyCheckUnavailable();
        for (var i = 1; i <= 3; i++)
        {
            hub.Time.Advance(hub.Options.Value.KeyCheckInterval);
            await UntilAsync(() => hub.Keys.Checks == i);
        }

        publishing.IsCompleted.ShouldBeFalse();
        socket.PushClose();
        await publishing;
    }

    private static async Task UntilAsync(Func<bool> reached)
    {
        for (var i = 0; i < 1000 && !reached(); i++)
        {
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }

        reached().ShouldBeTrue();
    }

    [Fact]
    public async Task An_oversized_message_closes_the_connection()
    {
        var hub = new LiveHubFixture();
        var socket = new FakeLiveSocket();

        socket.Push(LiveDtoFactory.Hello());
        socket.FailNextReceiveAsTooLarge = true;

        await hub.PublishAsync(socket);

        socket.ClosedWith.ShouldBe(WebSocketCloseStatus.MessageTooBig);
    }

    /// <summary>
    /// A goodbye ends the session, not the connection: the collector stays connected and announces
    /// the next session on the same socket.
    /// </summary>
    [Fact]
    public async Task A_goodbye_removes_the_publisher_but_leaves_the_connection_open()
    {
        var hub = new LiveHubFixture();
        var socket = new FakeLiveSocket();
        var clientId = Guid.NewGuid();
        var recordingId = Guid.NewGuid();

        socket.Push(LiveDtoFactory.Hello(clientId));
        socket.Push(LiveDtoFactory.SessionFrame(recordingId, sessionType: 2));
        socket.Push(new LiveGoodbye(recordingId));
        socket.Push(LiveDtoFactory.SessionFrame(Guid.NewGuid(), sessionType: 3));
        socket.PushClose();

        await hub.PublishAsync(socket);

        // Both sessions were seen on the one connection.
        hub.Rooms.BuildRoomList().Rooms.Select(room => room.SessionType).ShouldBe([2, 3], ignoreOrder: true);
    }

    /// <summary>
    /// Nothing in a hello can change mid-connection, so there is nothing to apply — and nothing
    /// worth dropping a live race's telemetry over either.
    /// </summary>
    [Fact]
    public async Task A_duplicate_hello_is_ignored_rather_than_ending_the_connection()
    {
        var hub = new LiveHubFixture();
        var socket = new FakeLiveSocket();

        socket.Push(LiveDtoFactory.Hello());
        socket.Push(LiveDtoFactory.Hello());
        socket.Push(LiveDtoFactory.SessionFrame());
        socket.PushClose();

        await hub.PublishAsync(socket);

        socket.ClosedWith.ShouldBeNull();
        hub.Rooms.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_dropped_connection_removes_the_publisher_from_its_room()
    {
        var hub = new LiveHubFixture();
        var socket = new FakeLiveSocket();

        socket.Push(LiveDtoFactory.Hello());
        socket.Push(LiveDtoFactory.SessionFrame());
        socket.PushClose();

        await hub.PublishAsync(socket);

        hub.Rooms.BuildRoomList().Rooms.ShouldHaveSingleItem().Publishers.ShouldBeEmpty();
    }

    /// <summary>
    /// The end-to-end shape of the live path, from the bytes a collector writes to the message a
    /// browser reads.
    /// </summary>
    [Fact]
    public async Task Standings_published_on_the_socket_reach_a_watching_viewer()
    {
        var hub = new LiveHubFixture();
        var socket = new FakeLiveSocket();
        var clientId = Guid.NewGuid();

        socket.Push(LiveDtoFactory.Hello(clientId));
        socket.Push(LiveDtoFactory.SessionFrame(simDriverId: "2"));

        // Announce first, so the viewer can subscribe to a room that exists before standings arrive.
        var running = hub.PublishAsync(socket);

        for (int i = 0; i < 200 && hub.Rooms.Count == 0; i++)
        {
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }

        hub.Rooms.Count.ShouldBe(1, "the session announcement should have opened a room.");
        var viewer = hub.AddViewer(hub.Rooms.BuildRoomList().Rooms.Single().RoomId);

        socket.Push(LiveDtoFactory.StandingsFrame(driverCount: 3));
        socket.Push(LiveDtoFactory.CarFrame());

        TowerSnapshotMessage? tower = null;
        for (int i = 0; i < 200 && tower is null; i++)
        {
            tower = viewer.Queue.TryRead() as TowerSnapshotMessage;
            if (tower is null)
            {
                await Task.Delay(5, TestContext.Current.CancellationToken);
            }
        }

        socket.PushClose();
        await running;

        tower.ShouldNotBeNull();
        tower.Drivers.Count.ShouldBe(3);
        tower.Drivers.Single(row => row.DriverKey == "2").Tier.ShouldBe(LiveDataTier.Self);
    }
}
