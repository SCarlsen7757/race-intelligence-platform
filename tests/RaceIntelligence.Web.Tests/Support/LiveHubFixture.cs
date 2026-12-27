using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Identity.Client;
using RaceIntelligence.Live.Contracts.Publish;
using RaceIntelligence.Live.Contracts.View;
using RaceIntelligence.Web.Features.PublishTelemetry;
using RaceIntelligence.Web.Features.WatchSession;
using RaceIntelligence.Web.Shared;
using RaceIntelligence.Web.Shared.Bus;
using RaceIntelligence.Web.Shared.Publishers;
using RaceIntelligence.Web.Shared.Rooms;
using RaceIntelligence.Web.Shared.Transport;
using RaceIntelligence.Web.Shared.Viewers;

namespace RaceIntelligence.Web.Tests.Support;

/// <summary>
/// Builds the hub's object graph the way <c>Program.cs</c> does, on a controllable clock.
/// </summary>
/// <remarks>
/// Assembled by hand rather than through a host: the graph is four singletons, and building it
/// directly keeps the fake clock in the test's hands. Room expiry is measured in tens of seconds,
/// which is not something to wait for in a test suite.
/// </remarks>
public sealed class LiveHubFixture
{
    public LiveHubFixture(TimeSpan? roomExpiry = null)
    {
        Options = Microsoft.Extensions.Options.Options.Create(new LiveHubOptions
        {
            RoomExpiry = roomExpiry ?? TimeSpan.FromSeconds(30),
        });

        Time = new FakeTimeProvider(DateTimeOffset.Parse("2026-08-16T12:00:00Z", null));
        var bus = new LocalLiveBus();
        Rooms = new LiveRoomRegistry(new KeeperLink(bus, keeper: 1), Options, Time, NullLogger<LiveRoomRegistry>.Instance);
        _ = new LiveKeeper(Rooms, bus, Time, NullLogger<LiveKeeper>.Instance);
        var link = new HubLink(bus);
        var connections = new ConnectionNumbers(Time);
        Collectors = new LiveCollectors(link, connections, Time);
        Viewers = new LiveViewerRegistry();
        Copies = new LiveRoomCopies(Viewers, connections, bus, NullLogger<LiveRoomCopies>.Instance);
        Reports = new HubReports(Collectors, Copies, link, Time);
        Reports.Report();
    }

    public IOptions<LiveHubOptions> Options { get; }

    public FakeTimeProvider Time { get; }

    public LiveViewerRegistry Viewers { get; }

    public LiveRoomRegistry Rooms { get; }

    public LiveCollectors Collectors { get; }

    public LiveRoomCopies Copies { get; }

    /// <summary>What the hub does by itself every now and then. Here a test does it.</summary>
    public HubReports Reports { get; }

    public FakeCollectorKeys Keys { get; } = new();

    public Task PublishAsync(ILiveSocket socket, CollectorOwner? owner = null) =>
        PublishAsync(socket, new CollectorPass(FakeCollectorKeys.Key, owner ?? FakeCollectorKeys.Owner));

    /// <summary>Until the hub or the collector closes the connection. A hub that forgets to must not hang the tests.</summary>
    public Task PublishAsync(ILiveSocket socket, PublisherPass pass) =>
        new PublisherSession(Collectors, Keys, Options, Time, NullLogger<PublisherSession>.Instance)
            .RunAsync(socket, pass, TestContext.Current.CancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

    public ViewerSession CreateViewerSession() =>
        new(Copies, Viewers, NullLogger<ViewerSession>.Instance);

    /// <summary>Registers a viewer directly, for tests about fan-out rather than about the socket.</summary>
    public LiveViewer AddViewer(string? roomId = null, string? focusDriverKey = null)
    {
        var viewer = new LiveViewer();
        Viewers.Add(viewer);

        if (roomId is not null)
        {
            viewer.WatchRoom(roomId);
        }

        if (focusDriverKey is not null)
        {
            viewer.Focus(focusDriverKey, latest: null);
        }

        return viewer;
    }

    /// <summary>Announces a session for a publisher and returns the room it landed in.</summary>
    /// <param name="sharedWith">
    /// The room of somebody who is known to be in the same session, for tests that are not about finding that out.
    /// </param>
    public LiveRoom AnnounceRoom(
        LivePublisherIdentity identity,
        string track = "Spa",
        string layout = "Grand Prix",
        int sessionType = 3,
        int sessionIteration = 1,
        string? localSimDriverId = null,
        string? playerName = "Nicki Thiim",
        LiveRoom? sharedWith = null)
    {
        var frame = LiveDtoFactory.SessionFrame(
            track: track,
            layout: layout,
            sessionType: sessionType,
            sessionIteration: sessionIteration,
            // Nobody in the timing, unless it is said who.
            simDriverId: localSimDriverId ?? $"driver-of-{identity.ClientId:N}",
            playerName: playerName);
        if (sharedWith is null)
        {
            return Rooms.Announce(identity, frame)!;
        }

        Rooms.Place(identity, frame, sharedWith);
        return sharedWith;
    }
}

/// <summary>Builds the wire and canonical shapes the hub tests exercise.</summary>
public static class LiveDtoFactory
{
    /// <summary>What everything is about that doesn't say otherwise.</summary>
    /// <summary>Every identity is another connection, and a newer one than those before it.</summary>
    private static long _connections;

    public static readonly Guid RecordingId = Guid.Parse("11111111-2222-3333-4444-555555555555");

    public static LivePublisherIdentity Identity(
        Guid? clientId = null,
        string clientName = "Tom Kristensen",
        DateTimeOffset? connectedAtUtc = null) =>
        new(
            clientId ?? Guid.NewGuid(),
            clientName,
            "1.0.0",
            connectedAtUtc ?? DateTimeOffset.Parse("2026-08-16T12:00:00Z", null),
            ReplayId: null,
            Interlocked.Increment(ref _connections),
            HubId: Guid.Empty);

    public static LiveHello Hello(Guid? clientId = null, int? schemaVersion = null, string gameKey = "raceroom", Guid? replayId = null) =>
        new(
            schemaVersion ?? RaceIntelligence.Live.Contracts.LiveSchemaVersion.Current,
            clientId ?? Guid.NewGuid(),
            "Tom Kristensen",
            "1.0.0",
            gameKey,
            replayId);

    public static LiveSessionFrame SessionFrame(
        Guid? recordingId = null,
        string track = "Spa",
        string layout = "Grand Prix",
        int sessionType = 3,
        int? sessionIteration = 1,
        string simDriverId = "publisher",
        string? playerName = "Nicki Thiim",
        string gameKey = "raceroom") =>
        new(
            recordingId ?? RecordingId,
            gameKey,
            track,
            layout,
            LayoutLengthMeters: 7004f,
            sessionType,
            sessionIteration,
            DateTimeOffset.Parse("2026-08-16T12:00:00Z", null),
            playerName,
            simDriverId);

    /// <summary>A standings frame whose drivers are numbered 1..<paramref name="driverCount"/>.</summary>
    public static LiveStandingsFrame StandingsFrame(
        Guid? recordingId = null,
        int driverCount = 3,
        DateTimeOffset? capturedAtUtc = null) =>
        new(
            recordingId ?? RecordingId,
            capturedAtUtc ?? DateTimeOffset.Parse("2026-08-16T12:00:00Z", null),
            SimulationTime: 42.0,
            [.. Enumerable.Range(1, driverCount).Select(i => Driver(simDriverId: i.ToString(), position: i))]);

    public static LiveDriverDto Driver(
        string simDriverId = "1",
        string displayName = "Driver",
        int? position = null,
        int? completedLaps = null,
        TimeSpan? previousLapTime = null,
        IReadOnlyList<TimeSpan?>? previousSectorTimes = null,
        bool? currentLapValid = null) => new()
        {
            SimDriverId = simDriverId,
            DisplayName = displayName,
            Position = position,
            CompletedLaps = completedLaps,
            PreviousLapTime = previousLapTime,
            PreviousSectorTimes = previousSectorTimes,
            CurrentLapValid = currentLapValid,
            PitLaneState = (int)Core.Sessions.PitLaneState.Unavailable,
            PitStopStatus = (int)Core.Sessions.PitStopStatus.Unavailable,
            FinishStatus = (int)DriverFinishStatus.Unavailable,
        };

    /// <summary>A standings frame carrying exactly the drivers given, for lap-history tests.</summary>
    public static LiveStandingsFrame StandingsFrameOf(Guid recordingId, params LiveDriverDto[] drivers) =>
        new(
            recordingId,
            DateTimeOffset.Parse("2026-08-16T12:00:00Z", null),
            SimulationTime: 42.0,
            drivers);

    /// <summary>A standings frame whose only interesting content is the session's pit window.</summary>
    public static LiveStandingsFrame StandingsFrameWithWindow(
        Guid recordingId,
        PitWindowStatus status,
        int? start = 12,
        int? end = 20,
        PitWindowUnit unit = PitWindowUnit.Laps) =>
        StandingsFrameOf(recordingId, Driver(simDriverId: "77", position: 1)) with
        {
            PitWindow = new LivePitWindowDto((int)status, start, end, (int)unit),
        };

    /// <summary>
    /// A car frame from a simulator the hub has never heard of, which is how it sees all of them.
    /// </summary>
    public static LiveCarFrame CarFrame(
        LiveRate rate = LiveRate.Fast,
        string payload = """{"headingDegrees":90.5}""") =>
        new(
            RecordingId,
            DateTimeOffset.Parse("2026-08-16T12:00:00Z", null),
            rate,
            Encoding.UTF8.GetBytes(payload));

    /// <summary>A canonical standing, for tests of the projection rather than of the wire.</summary>
    public static DriverStanding Standing(
        string simDriverId = "1",
        string displayName = "Driver",
        int? position = null,
        TimeSpan? bestLap = null) => new()
        {
            SimDriverId = simDriverId,
            DisplayName = displayName,
            Position = position,
            BestLapTime = bestLap,
        };

    public static SessionStandings Standings(params DriverStanding[] drivers) => new()
    {
        RecordingId = Guid.NewGuid(),
        CapturedAtUtc = DateTimeOffset.Parse("2026-08-16T12:00:00Z", null),
        Drivers = drivers,
    };
}

/// <summary>Reads what the hubs are told about a room.</summary>
internal static class LiveRoomReader
{
    public static LapHistoryMessage? LapHistoryFor(this LiveRoom room, string driverKey) =>
        Contents(room).Laps.SingleOrDefault(laps => laps.DriverKey == driverKey);

    public static CarFrameMessage? LatestSlowFrameFor(this LiveRoom room, string driverKey) =>
        Contents(room).Slow.SingleOrDefault(car => car.DriverKey == driverKey);

    public static IReadOnlyList<string> WithTelemetry(this LiveRoom room) => Contents(room).WithTelemetry;

    private static RoomContents Contents(LiveRoom room) => room.Contents(DateTimeOffset.UnixEpoch);
}
