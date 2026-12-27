using System.Net.WebSockets;
using RaceIntelligence.Live.Contracts.Publish;
using RaceIntelligence.Live.Contracts.View;
using RaceIntelligence.Web.Shared;
using RaceIntelligence.Web.Shared.Publishers;
using RaceIntelligence.Web.Shared.Rooms;
using RaceIntelligence.Web.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Web.Tests.Features.WatchSession;

/// <summary>
/// Covers the open viewing endpoint: what a browser is sent unprompted, what its commands do, and
/// what it is told when it asks for something that is not there.
/// </summary>
public sealed class ViewerSessionTests
{
    /// <summary>Runs a viewer session against a scripted socket until this kind of message has come.</summary>
    private static Task<List<LiveViewMessage>> RunUntilAsync<TMessage>(LiveHubFixture hub, FakeLiveSocket socket) =>
        RunUntilAsync(hub, socket, messages => messages.OfType<TMessage>().Any());

    private static async Task<List<LiveViewMessage>> RunUntilAsync(
        LiveHubFixture hub,
        FakeLiveSocket socket,
        Func<IReadOnlyList<LiveViewMessage>, bool> isEnough)
    {
        var running = hub.CreateViewerSession().RunAsync(socket, TestContext.Current.CancellationToken);
        using var enough = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var asking = AskKeeperAsync(hub, enough.Token);
        var messages = await socket.CollectUntilAllAsync(isEnough);
        await enough.CancelAsync();
        await asking.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        return await EndAsync(socket, running, messages);
    }

    /// <summary>Asks the keeper whenever a viewer wants something that the hub doesn't know, as the hub does by itself.</summary>
    private static async Task AskKeeperAsync(LiveHubFixture hub, CancellationToken enough)
    {
        while (true)
        {
            await hub.Copies.HasQuestion.WaitAsync(enough);
            hub.Reports.Report();
        }
    }

    /// <summary>
    /// Starts a viewer that watches the room and has given its commands, and returns when the hub has carried them
    /// all out: they are handled in order, and the lap history that is asked for last is answered at once.
    /// </summary>
    private static async Task<(FakeLiveSocket Socket, Task Running, List<LiveViewMessage> Messages)> StartAsync(
        LiveHubFixture hub, LiveRoom room, params LiveViewCommand[] commands)
    {
        var socket = new FakeLiveSocket();
        socket.PushCommand(new WatchRoomCommand(room.RoomId));
        foreach (var command in commands)
        {
            socket.PushCommand(command);
        }

        socket.PushCommand(new SubscribeLapHistoryCommand("2"));
        var running = hub.CreateViewerSession().RunAsync(socket, TestContext.Current.CancellationToken);
        return (socket, running, await socket.CollectUntilAsync(message => message is LapHistoryMessage));
    }

    private static async Task<List<LiveViewMessage>> EndAsync(FakeLiveSocket socket, Task running, List<LiveViewMessage> messages)
    {
        socket.PushClose();
        await running;
        return [.. messages, .. socket.DrainViewMessages()];
    }

    private static bool HasFramesOf(IEnumerable<LiveViewMessage> messages, params IEnumerable<string> drivers) =>
        drivers.All(driver => messages.OfType<CarFrameMessage>().Any(frame => frame.DriverKey == driver));

    /// <summary>
    /// Sent before any command: the room list is the dashboard's landing view, and a viewer that had
    /// to ask for it would render empty until its first request completed.
    /// </summary>
    [Fact]
    public async Task A_viewer_is_sent_the_room_list_on_connecting()
    {
        var hub = new LiveHubFixture();
        hub.AnnounceRoom(LiveDtoFactory.Identity(), track: "Spa");

        var messages = await RunUntilAsync<RoomListMessage>(hub, new FakeLiveSocket());

        messages[0].ShouldBeOfType<RoomListMessage>()
            .Rooms.ShouldHaveSingleItem().TrackName.ShouldBe("Spa");
    }

    /// <summary>
    /// Sent immediately rather than at the next publisher frame. The wait would only be ~100 ms, but
    /// a viewer switching rooms would see an empty table for it — and a room whose publisher has
    /// gone quiet would show nothing at all.
    /// </summary>
    [Fact]
    public async Task Watching_a_room_answers_with_its_current_tower()
    {
        var hub = new LiveHubFixture();
        var identity = LiveDtoFactory.Identity();
        var room = hub.AnnounceRoom(identity);
        hub.Rooms.ApplyStandings(identity, LiveDtoFactory.StandingsFrame(driverCount: 6));

        var socket = new FakeLiveSocket();
        socket.PushCommand(new WatchRoomCommand(room.RoomId));

        var messages = await RunUntilAsync<TowerSnapshotMessage>(hub, socket);

        messages.OfType<TowerSnapshotMessage>().ShouldHaveSingleItem().Drivers.Count.ShouldBe(6);
    }

    /// <summary>
    /// The session's own state comes with the room, and before the tower.
    /// </summary>
    /// <remarks>
    /// Unconditionally, unlike the publisher-driven broadcast, which only fires on a change. A viewer
    /// joining a race whose pit window opened ten minutes ago would otherwise never be told it is
    /// open, and every average speed in the tower would stay blank until some publisher happened to
    /// re-announce the session.
    /// </remarks>
    [Fact]
    public async Task Watching_a_room_answers_with_its_session_state_before_the_tower()
    {
        var hub = new LiveHubFixture();
        var identity = LiveDtoFactory.Identity();
        var room = hub.AnnounceRoom(identity);
        hub.Rooms.ApplyStandings(identity, LiveDtoFactory.StandingsFrame());

        var socket = new FakeLiveSocket();
        socket.PushCommand(new WatchRoomCommand(room.RoomId));

        var messages = await RunUntilAsync<TowerSnapshotMessage>(hub, socket);

        var state = messages.OfType<SessionStateMessage>().ShouldHaveSingleItem();
        state.RoomId.ShouldBe(room.RoomId);
        state.LayoutLengthMeters.ShouldBe(7004f);

        // Before the tower, so a tower never arrives ahead of the lap length its averages need.
        var order = messages.Select(message => message.GetType()).ToList();
        order.IndexOf(typeof(SessionStateMessage))
            .ShouldBeLessThan(order.IndexOf(typeof(TowerSnapshotMessage)));
    }

    /// <summary>This hub may not have heard of it yet, so it asks the keeper first.</summary>
    [Fact]
    public async Task Watching_an_unknown_room_is_answered_with_an_error()
    {
        var hub = new LiveHubFixture();
        var socket = new FakeLiveSocket();
        socket.PushCommand(new WatchRoomCommand("no-such-room"));

        var running = hub.CreateViewerSession().RunAsync(socket, TestContext.Current.CancellationToken);
        await hub.Copies.HasQuestion.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        socket.DrainViewMessages().ShouldNotContain(message => message is LiveErrorMessage);
        hub.Reports.Report();

        var messages = await EndAsync(socket, running, await socket.CollectUntilAsync(message => message is LiveErrorMessage));
        messages.OfType<LiveErrorMessage>().ShouldHaveSingleItem().Code.ShouldBe(LiveErrorCodes.RoomClosed);
    }

    [Fact]
    public async Task Focusing_a_driver_whose_machine_is_publishing_starts_their_stream()
    {
        var hub = new LiveHubFixture();
        var identity = LiveDtoFactory.Identity();
        var room = hub.AnnounceRoom(identity, localSimDriverId: "2");
        hub.Rooms.ApplyStandings(identity, LiveDtoFactory.StandingsFrame(driverCount: 3));

        var (socket, running, _) = await StartAsync(hub, room, new FocusDriverCommand("2"));
        hub.Rooms.ApplyCar(identity, LiveDtoFactory.CarFrame());

        var messages = await EndAsync(socket, running, await socket.CollectUntilAsync(message => message is CarFrameMessage));
        messages.OfType<CarFrameMessage>().ShouldHaveSingleItem().DriverKey.ShouldBe("2");
    }

    /// <summary>
    /// Answered explicitly rather than by silence. A driver with no client running looks identical
    /// in the tower to one whose telemetry has simply not arrived yet, and a viewer that clicked a
    /// row deserves to be told which it is instead of watching an empty panel.
    /// </summary>
    [Fact]
    public async Task Focusing_a_driver_nobody_is_publishing_for_is_answered_with_an_error()
    {
        var hub = new LiveHubFixture();
        var identity = LiveDtoFactory.Identity();
        var room = hub.AnnounceRoom(identity, localSimDriverId: "2");
        hub.Rooms.ApplyStandings(identity, LiveDtoFactory.StandingsFrame(driverCount: 3));

        var socket = new FakeLiveSocket();
        socket.PushCommand(new WatchRoomCommand(room.RoomId));
        socket.PushCommand(new FocusDriverCommand("3"));

        var messages = await RunUntilAsync<LiveErrorMessage>(hub, socket);

        messages.OfType<LiveErrorMessage>().ShouldHaveSingleItem()
            .Code.ShouldBe(LiveErrorCodes.NoTelemetryForDriver);
    }

    /// <summary>
    /// After an interruption the browser and the collector both come back, in any order, and the browser asks only once.
    /// </summary>
    [Fact]
    public async Task A_driver_that_was_followed_before_their_collector_is_back_is_streamed_when_it_is()
    {
        var hub = new LiveHubFixture();
        var identity = LiveDtoFactory.Identity();
        var room = hub.AnnounceRoom(identity, localSimDriverId: "2");
        hub.Rooms.ApplyStandings(identity, LiveDtoFactory.StandingsFrameOf(
            LiveDtoFactory.RecordingId, LiveDtoFactory.Driver(simDriverId: "2") with { CompletedLaps = 0 }));
        hub.Rooms.ApplyStandings(identity, LiveDtoFactory.StandingsFrameOf(
            LiveDtoFactory.RecordingId, LiveDtoFactory.Driver(simDriverId: "2") with { CompletedLaps = 1 }));
        hub.Rooms.RemovePublisher(identity);

        var (socket, running, messages) = await StartAsync(hub, room, new FocusDriverCommand("2"));
        hub.AnnounceRoom(identity, localSimDriverId: "2");
        hub.Rooms.ApplyCar(identity, LiveDtoFactory.CarFrame());

        messages = await EndAsync(
            socket, running, [.. messages, .. await socket.CollectUntilAsync(message => message is CarFrameMessage)]);
        messages.OfType<LiveErrorMessage>().ShouldHaveSingleItem().Code.ShouldBe(LiveErrorCodes.NoTelemetryForDriver);
        messages.OfType<CarFrameMessage>().ShouldHaveSingleItem().DriverKey.ShouldBe("2");
    }

    [Fact]
    public async Task Focusing_a_driver_who_is_not_in_the_session_is_answered_with_an_error()
    {
        var hub = new LiveHubFixture();
        var identity = LiveDtoFactory.Identity();
        var room = hub.AnnounceRoom(identity, localSimDriverId: "2");
        hub.Rooms.ApplyStandings(identity, LiveDtoFactory.StandingsFrame(driverCount: 3));

        var socket = new FakeLiveSocket();
        socket.PushCommand(new WatchRoomCommand(room.RoomId));
        socket.PushCommand(new FocusDriverCommand("nobody"));

        var messages = await RunUntilAsync<LiveErrorMessage>(hub, socket);

        messages.OfType<LiveErrorMessage>().ShouldHaveSingleItem().Code.ShouldBe(LiveErrorCodes.UnknownDriver);
    }

    /// <summary>
    /// The comparison case: two cars streaming at full rate down one socket, neither replacing the
    /// other.
    /// </summary>
    /// <remarks>
    /// Two publishers in one room rather than one, because only a driver whose own machine is
    /// publishing has full-rate channels at all — which is exactly why a session with a single
    /// collector has nothing to compare against.
    /// </remarks>
    [Fact]
    public async Task Two_drivers_can_be_followed_at_once()
    {
        var hub = new LiveHubFixture();

        var first = LiveDtoFactory.Identity();
        var room = hub.AnnounceRoom(first, localSimDriverId: "1");
        hub.Rooms.ApplyStandings(first, LiveDtoFactory.StandingsFrame(driverCount: 3));

        // The same session announced by a second machine, so "2" is Self-tier as well.
        var second = LiveDtoFactory.Identity();
        hub.AnnounceRoom(second, localSimDriverId: "2");
        hub.Rooms.ApplyStandings(second, LiveDtoFactory.StandingsFrame(driverCount: 3));

        var (socket, running, _) = await StartAsync(hub, room, new FocusDriverCommand("1"), new FocusDriverCommand("2"));
        hub.Rooms.ApplyCar(first, LiveDtoFactory.CarFrame());
        hub.Rooms.ApplyCar(second, LiveDtoFactory.CarFrame());

        var messages = await EndAsync(socket, running, await socket.CollectUntilAllAsync(sent => HasFramesOf(sent, "1", "2")));
        messages.OfType<CarFrameMessage>().Select(frame => frame.DriverKey).ShouldBe(["1", "2"], ignoreOrder: true);
    }

    /// <summary>
    /// There is no cap: a viewer may follow every driver in a room at full rate at once, and none of
    /// them are refused.
    /// </summary>
    [Fact]
    public async Task Every_driver_in_a_room_can_be_followed_at_once()
    {
        const int DriverCount = 5;

        var hub = new LiveHubFixture();
        LiveRoom? room = null;
        var identities = new List<LivePublisherIdentity>();

        // One publisher per driver, so every one of them is Self-tier and has a focus stream to send.
        for (int i = 1; i <= DriverCount; i++)
        {
            var identity = LiveDtoFactory.Identity();
            identities.Add(identity);
            room = hub.AnnounceRoom(identity, localSimDriverId: i.ToString(), sharedWith: room);
            hub.Rooms.ApplyStandings(identity, LiveDtoFactory.StandingsFrame(driverCount: DriverCount));
        }

        var everybody = Enumerable.Range(1, DriverCount).Select(i => $"{i}").ToArray();
        var (socket, running, messages) = await StartAsync(hub, room!, [.. everybody.Select(driver => new FocusDriverCommand(driver))]);

        for (int i = 1; i <= DriverCount; i++)
        {
            hub.Rooms.ApplyCar(identities[i - 1], LiveDtoFactory.CarFrame());
        }

        messages = await EndAsync(
            socket, running, [.. messages, .. await socket.CollectUntilAllAsync(sent => HasFramesOf(sent, everybody))]);
        messages.OfType<LiveErrorMessage>().ShouldBeEmpty();
        messages.OfType<CarFrameMessage>().Select(frame => frame.DriverKey).ShouldBe(everybody, ignoreOrder: true);
    }

    /// <summary>
    /// Dropping one half of a comparison must leave the other half streaming. The command names the
    /// driver for exactly that reason: emulating it by clearing every focus and re-stating the rest
    /// leaves a window at 60 Hz in which the driver still being watched sends nothing.
    /// </summary>
    [Fact]
    public async Task Unfocusing_one_driver_leaves_the_other_streaming()
    {
        var hub = new LiveHubFixture();

        var first = LiveDtoFactory.Identity();
        var room = hub.AnnounceRoom(first, localSimDriverId: "1");
        hub.Rooms.ApplyStandings(first, LiveDtoFactory.StandingsFrame(driverCount: 3));

        var second = LiveDtoFactory.Identity();
        hub.AnnounceRoom(second, localSimDriverId: "2");
        hub.Rooms.ApplyStandings(second, LiveDtoFactory.StandingsFrame(driverCount: 3));

        var (socket, running, _) = await StartAsync(
            hub, room, new FocusDriverCommand("1"), new FocusDriverCommand("2"), new UnfocusDriverCommand("1"));

        // Slow frames go last, so when the second driver's has come, the first one's would have as well.
        hub.Rooms.ApplyCar(first, LiveDtoFactory.CarFrame(LiveRate.Fast));
        hub.Rooms.ApplyCar(second, LiveDtoFactory.CarFrame(LiveRate.Slow));

        var messages = await EndAsync(socket, running, await socket.CollectUntilAllAsync(sent => HasFramesOf(sent, "2")));
        messages.OfType<CarFrameMessage>().ShouldAllBe(frame => frame.DriverKey == "2");
    }

    /// <summary>
    /// Answered from what the hub already holds rather than at the driver's next lap, which on a long
    /// circuit is minutes of an empty panel — and never at all for a driver who has finished.
    /// </summary>
    [Fact]
    public async Task Subscribing_to_lap_history_answers_immediately()
    {
        var hub = new LiveHubFixture();
        var identity = LiveDtoFactory.Identity();
        var room = hub.AnnounceRoom(identity, localSimDriverId: "2");
        hub.Rooms.ApplyStandings(identity, LiveDtoFactory.StandingsFrame(driverCount: 3));

        var socket = new FakeLiveSocket();
        socket.PushCommand(new WatchRoomCommand(room.RoomId));
        socket.PushCommand(new SubscribeLapHistoryCommand("2"));

        var messages = await RunUntilAsync<LapHistoryMessage>(hub, socket);

        messages.OfType<LapHistoryMessage>().ShouldHaveSingleItem().DriverKey.ShouldBe("2");
    }

    /// <summary>
    /// The difference between lap history and a focus stream. Lap history is read out of the
    /// standings snapshot, which describes every car in the session, so a driver who is not running
    /// a collector — the tier that gets <c>noTelemetryForDriver</c> when focused — has a full
    /// history like anyone else.
    /// </summary>
    [Fact]
    public async Task Lap_history_works_for_an_observed_tier_driver_too()
    {
        var hub = new LiveHubFixture();
        var identity = LiveDtoFactory.Identity();
        var room = hub.AnnounceRoom(identity, localSimDriverId: "2");
        hub.Rooms.ApplyStandings(identity, LiveDtoFactory.StandingsFrame(driverCount: 3));

        var socket = new FakeLiveSocket();
        socket.PushCommand(new WatchRoomCommand(room.RoomId));

        // "3" is in the field but nobody publishes their machine, so focusing them is refused.
        socket.PushCommand(new SubscribeLapHistoryCommand("3"));

        var messages = await RunUntilAsync<LapHistoryMessage>(hub, socket);

        messages.OfType<LiveErrorMessage>().ShouldBeEmpty();
        messages.OfType<LapHistoryMessage>().ShouldHaveSingleItem().DriverKey.ShouldBe("3");
    }

    [Fact]
    public async Task Subscribing_to_lap_history_for_an_unknown_driver_is_answered_with_an_error()
    {
        var hub = new LiveHubFixture();
        var identity = LiveDtoFactory.Identity();
        var room = hub.AnnounceRoom(identity, localSimDriverId: "2");
        hub.Rooms.ApplyStandings(identity, LiveDtoFactory.StandingsFrame(driverCount: 3));

        var socket = new FakeLiveSocket();
        socket.PushCommand(new WatchRoomCommand(room.RoomId));
        socket.PushCommand(new SubscribeLapHistoryCommand("nobody"));

        // The connection stays open: one bad subscription costs that subscription and nothing else,
        // which is why a later command is still answered.
        socket.PushCommand(new SubscribeLapHistoryCommand("2"));

        var messages = await RunUntilAsync(
            hub, socket, sent => sent.OfType<LiveErrorMessage>().Any() && sent.OfType<LapHistoryMessage>().Any());

        messages.OfType<LiveErrorMessage>().ShouldHaveSingleItem().Code.ShouldBe(LiveErrorCodes.UnknownDriver);
        // The laps of the other driver may come a second time, with the keeper's answer.
        messages.OfType<LapHistoryMessage>().ShouldAllBe(laps => laps.DriverKey == "2");
    }

    [Fact]
    public async Task Subscribing_to_lap_history_before_watching_a_room_is_answered_with_an_error()
    {
        var hub = new LiveHubFixture();
        var socket = new FakeLiveSocket();
        socket.PushCommand(new SubscribeLapHistoryCommand("2"));

        var messages = await RunUntilAsync<LiveErrorMessage>(hub, socket);

        messages.OfType<LiveErrorMessage>().ShouldHaveSingleItem().Code.ShouldBe(LiveErrorCodes.NotWatchingRoom);
    }

    [Fact]
    public async Task Focusing_before_watching_a_room_is_answered_with_an_error()
    {
        var hub = new LiveHubFixture();
        var socket = new FakeLiveSocket();
        socket.PushCommand(new FocusDriverCommand("2"));

        var messages = await RunUntilAsync<LiveErrorMessage>(hub, socket);

        messages.OfType<LiveErrorMessage>().ShouldHaveSingleItem().Code.ShouldBe(LiveErrorCodes.NotWatchingRoom);
    }

    /// <summary>
    /// A driver key is only meaningful within a room, so a focus must not survive a room switch.
    /// </summary>
    /// <remarks>
    /// The case that makes this matter, and the reason the test uses two rooms containing the same
    /// driver key rather than simply leaving the first room: the danger is not a focus that resolves
    /// to nobody — that is harmless — it is a focus that silently re-resolves to a <i>different</i>
    /// driver who happens to share an id. A viewer that switched sessions would start receiving
    /// someone else's pedal traces under the name it had selected, with nothing on screen to say so.
    /// </remarks>
    [Fact]
    public async Task Switching_rooms_does_not_carry_a_focus_onto_a_driver_with_the_same_key()
    {
        var hub = new LiveHubFixture();

        var first = LiveDtoFactory.Identity();
        var firstRoom = hub.AnnounceRoom(first, track: "Spa", localSimDriverId: "2");
        hub.Rooms.ApplyStandings(first, LiveDtoFactory.StandingsFrame(driverCount: 3));

        // A different session whose publisher happens to carry the same simulator driver id.
        var second = LiveDtoFactory.Identity();
        var secondRoom = hub.AnnounceRoom(second, track: "Monza", localSimDriverId: "2");
        hub.Rooms.ApplyStandings(second, LiveDtoFactory.StandingsFrame(driverCount: 3));

        var socket = new FakeLiveSocket();
        socket.PushCommand(new WatchRoomCommand(firstRoom.RoomId));
        socket.PushCommand(new FocusDriverCommand("2"));
        socket.PushCommand(new WatchRoomCommand(secondRoom.RoomId));

        var running = hub.CreateViewerSession().RunAsync(socket, TestContext.Current.CancellationToken);

        // Waited for by content, not by count: commands are handled in order, so the second room's
        // tower arriving proves all three have been processed. Counting sends would be wrong here —
        // the queue conflates, so the two towers may legitimately arrive as one.
        var collected = await socket.CollectUntilAsync(message =>
            message is TowerSnapshotMessage tower && tower.RoomId == secondRoom.RoomId);

        hub.Rooms.ApplyCar(second, LiveDtoFactory.CarFrame());
        await Task.Delay(50, TestContext.Current.CancellationToken);

        socket.PushClose();
        await running;
        collected.AddRange(socket.DrainViewMessages());

        // The viewer is watching the room this telemetry belongs to and the key matches — the only
        // thing keeping it out is that the focus was cleared on the switch.
        collected.OfType<CarFrameMessage>().ShouldBeEmpty();
    }

    /// <summary>
    /// Unlike a publisher's undecodable frame, this does not end the connection. A browser's
    /// commands are discrete requests rather than a position in a stream, so one bad command costs
    /// that command and nothing else.
    /// </summary>
    [Theory]
    [InlineData("{ not json")]
    [InlineData("{}")]
    [InlineData("{\"type\":\"noSuchCommand\"}")]
    [InlineData("{\"type\":\"unfocusDriver\"}")]
    [InlineData("{\"type\":\"unsubscribeLapHistory\"}")]
    public async Task A_malformed_command_is_answered_without_dropping_the_connection(string command)
    {
        var hub = new LiveHubFixture();
        var socket = new FakeLiveSocket();
        socket.PushText(command);

        var messages = await RunUntilAsync<LiveErrorMessage>(hub, socket);

        messages.OfType<LiveErrorMessage>().ShouldHaveSingleItem().Code.ShouldBe(LiveErrorCodes.MalformedCommand);
        socket.ClosedWith.ShouldBeNull();
    }

    /// <summary>
    /// Nothing a real dashboard sends comes close to the cap, so this is a broken or hostile client
    /// — and the endpoint is the one anybody on the internet can open.
    /// </summary>
    [Fact]
    public async Task An_oversized_command_closes_the_connection()
    {
        var hub = new LiveHubFixture();
        var socket = new FakeLiveSocket();
        socket.FailNextReceiveAsTooLarge = true;

        var running = hub.CreateViewerSession().RunAsync(socket, TestContext.Current.CancellationToken);
        await running;

        socket.ClosedWith.ShouldBe(WebSocketCloseStatus.MessageTooBig);
    }

    /// <summary>
    /// The guarantee the whole design exists for: a viewer that has stopped reading loses frames,
    /// and the publisher's path stays clear. If the hub blocked here, a single browser on a bad
    /// connection would stall the live view for everyone in the room.
    /// </summary>
    [Fact]
    public async Task A_viewer_that_stops_reading_loses_frames_instead_of_stalling_the_publisher()
    {
        var hub = new LiveHubFixture();
        var identity = LiveDtoFactory.Identity();
        var room = hub.AnnounceRoom(identity, localSimDriverId: "1");

        var socket = new FakeLiveSocket();
        socket.PushCommand(new WatchRoomCommand(room.RoomId));

        var running = hub.CreateViewerSession().RunAsync(socket, TestContext.Current.CancellationToken);
        await socket.CollectUntilAsync(message => message is SessionStateMessage);

        socket.BlockSends();

        // A thousand snapshots into a viewer that is not reading. Each of these returns immediately
        // or the test would never finish. Only the last one has 21 cars.
        for (int i = 0; i < 1_000; i++)
        {
            hub.Rooms.ApplyStandings(identity, LiveDtoFactory.StandingsFrame(driverCount: 20));
        }

        hub.Rooms.ApplyStandings(identity, LiveDtoFactory.StandingsFrame(driverCount: 21));

        // Everything that was kept is sent before the last one, so the number until then tells how much that was.
        socket.ReleaseSends();
        var messages = await socket.CollectUntilAsync(message => message is TowerSnapshotMessage { Drivers.Count: 21 });
        socket.PushClose();
        await running;

        // The one that was being sent, and the newest.
        messages.OfType<TowerSnapshotMessage>().Count().ShouldBeLessThan(10);
    }
}
