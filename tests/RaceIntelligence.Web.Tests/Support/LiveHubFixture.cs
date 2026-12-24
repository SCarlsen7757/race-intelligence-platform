using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using RaceIntelligence.Collector.TestSupport;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Identity.Client;
using RaceIntelligence.Live.Contracts.Publish;
using RaceIntelligence.Web.Features.PublishTelemetry;
using RaceIntelligence.Web.Features.WatchSession;
using RaceIntelligence.Web.Shared;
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
            AllowedOrigins = ["http://dashboard.test"],
            RoomExpiry = roomExpiry ?? TimeSpan.FromSeconds(30),
        });

        Time = new FakeTimeProvider(DateTimeOffset.Parse("2026-08-16T12:00:00Z", null));
        Viewers = new LiveViewerRegistry();
        Rooms = new LiveRoomRegistry(Viewers, Options, Time, NullLogger<LiveRoomRegistry>.Instance);
    }

    public IOptions<LiveHubOptions> Options { get; }

    public FakeTimeProvider Time { get; }

    public LiveViewerRegistry Viewers { get; }

    public LiveRoomRegistry Rooms { get; }

    public FakeCollectorKeys Keys { get; } = new();

    public Task PublishAsync(ILiveSocket socket, CollectorOwner? owner = null) =>
        PublishAsync(socket, new CollectorPass(FakeCollectorKeys.Key, owner ?? FakeCollectorKeys.Owner));

    public Task PublishAsync(ILiveSocket socket, PublisherPass pass) =>
        new PublisherSession(Rooms, Keys, Options, Time, NullLogger<PublisherSession>.Instance)
            .RunAsync(socket, pass, TestContext.Current.CancellationToken);

    public ViewerSession CreateViewerSession() =>
        new(Rooms, Viewers, Time, NullLogger<ViewerSession>.Instance);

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
            viewer.Focus(focusDriverKey);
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
        int? localSlotId = null,
        string? playerName = "Mark",
        LiveRoom? sharedWith = null)
    {
        var frame = LiveDtoFactory.SessionFrame(
            track: track,
            layout: layout,
            sessionType: sessionType,
            sessionIteration: sessionIteration,
            localSimDriverId: localSimDriverId,
            localSlotId: localSlotId,
            playerName: playerName);
        if (sharedWith is null)
        {
            return Rooms.Announce(identity, frame);
        }

        Rooms.Place(identity, frame, sharedWith);
        return sharedWith;
    }
}

/// <summary>Builds the wire and canonical shapes the hub tests exercise.</summary>
public static class LiveDtoFactory
{
    /// <summary>What everything is about that doesn't say otherwise.</summary>
    public static readonly Guid RecordingId = Guid.Parse("11111111-2222-3333-4444-555555555555");

    public static LivePublisherIdentity Identity(
        Guid? clientId = null,
        string clientName = "Gaming PC",
        DateTimeOffset? connectedAtUtc = null) =>
        new(
            clientId ?? Guid.NewGuid(),
            clientName,
            "1.0.0",
            connectedAtUtc ?? DateTimeOffset.Parse("2026-08-16T12:00:00Z", null));

    public static LiveHello Hello(Guid? clientId = null, int? schemaVersion = null, string gameKey = "raceroom", Guid? replayId = null) =>
        new(
            schemaVersion ?? RaceIntelligence.Live.Contracts.LiveSchemaVersion.Current,
            clientId ?? Guid.NewGuid(),
            "Gaming PC",
            "1.0.0",
            gameKey,
            Capabilities: 0,
            replayId);

    public static LiveSessionFrame SessionFrame(
        Guid? recordingId = null,
        string track = "Spa",
        string layout = "Grand Prix",
        int sessionType = 3,
        int? sessionIteration = 1,
        string? localSimDriverId = null,
        int? localSlotId = null,
        string? playerName = "Mark",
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
            localSimDriverId,
            localSlotId);

    /// <summary>A standings frame whose drivers are numbered 1..<paramref name="driverCount"/>.</summary>
    /// <param name="useSlotIdsInsteadOfDriverIds">
    /// Builds the roster the way an offline session arrives — every car identified by slot alone,
    /// because the simulator issues no account ids outside an authenticated online session. The
    /// rows then key on <c>slot:</c> rather than <c>id:</c>, which is what the local car has to
    /// match to get a focus stream.
    /// </param>
    public static LiveStandingsFrame StandingsFrame(
        Guid? recordingId = null,
        int driverCount = 3,
        string? localSimDriverId = null,
        DateTimeOffset? capturedAtUtc = null,
        bool useSlotIdsInsteadOfDriverIds = false) =>
        new(
            recordingId ?? RecordingId,
            capturedAtUtc ?? DateTimeOffset.Parse("2026-08-16T12:00:00Z", null),
            SimulationTime: 42.0,
            localSimDriverId,
            [.. Enumerable.Range(1, driverCount).Select(i => useSlotIdsInsteadOfDriverIds
                ? Driver(slotId: i, displayName: $"Driver {i}", position: i)
                : Driver(simDriverId: i.ToString(), position: i))]);

    public static LiveDriverDto Driver(
        string? simDriverId = null,
        int? slotId = null,
        string displayName = "Driver",
        int? position = null,
        int? completedLaps = null,
        TimeSpan? previousLapTime = null,
        IReadOnlyList<TimeSpan?>? previousSectorTimes = null,
        bool? currentLapValid = null) => new()
        {
            SimDriverId = simDriverId,
            SlotId = slotId,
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
            LocalSimDriverId: null,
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
        string? simDriverId = null,
        LiveRate rate = LiveRate.Fast,
        string payload = """{"headingDegrees":90.5}""") =>
        new(
            RecordingId,
            simDriverId,
            DateTimeOffset.Parse("2026-08-16T12:00:00Z", null),
            rate,
            Encoding.UTF8.GetBytes(payload));

    /// <summary>A canonical standing, for tests of the projection rather than of the wire.</summary>
    public static DriverStanding Standing(
        string? simDriverId = null,
        int? slotId = null,
        string displayName = "Driver",
        int? position = null,
        TimeSpan? bestLap = null) => new()
        {
            SimDriverId = simDriverId,
            SlotId = slotId,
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
