using System.Text.Json;
using RaceIntelligence.Live.Contracts.Publish;
using RaceIntelligence.Live.Contracts.View;
using RaceIntelligence.Web.Shared;
using RaceIntelligence.Web.Shared.Rooms;
using RaceIntelligence.Web.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Web.Tests.Integration;

/// <summary>
/// Pins the JSON the dashboard parses, field by field.
/// </summary>
/// <remarks>
/// <para>
/// The dashboard's TypeScript types in <c>ClientApp/src/live/contracts.ts</c> are hand-written, and
/// nothing in either toolchain connects them to these records. A rename on this side would compile,
/// pass every other test, and reach a race engineer as a column that had quietly gone blank —
/// JavaScript reads a missing property as <c>undefined</c> rather than failing.
/// </para>
/// <para>
/// So this is the seam that fails instead. Each name below appears verbatim in that file; changing
/// one here without changing it there breaks this test, which is the cheapest possible way to
/// discover it.
/// </para>
/// </remarks>
public sealed class LiveViewContractShapeTests
{
    private static JsonElement Serialize(LiveViewMessage message) =>
        JsonSerializer.SerializeToElement(message, LiveViewJson.Default);

    private static IEnumerable<string> PropertyNames(JsonElement element) =>
        element.EnumerateObject().Select(property => property.Name);

    [Fact]
    public void The_room_list_carries_the_names_the_dashboard_reads()
    {
        var message = new RoomListMessage([
            new LiveRoomSummary(
                "room-1", "raceroom", "Spa", "Grand Prix", 3, 20,
                [
                    new LivePublisherSummary(
                        Guid.Empty, "Gaming PC", "Mark", "4242",
                        DateTimeOffset.UnixEpoch, ["TyreWear"]),
                ],
                DateTimeOffset.UnixEpoch,
                IsReplay: true),
        ]);

        var json = Serialize(message);
        json.GetProperty("type").GetString().ShouldBe("roomList");

        PropertyNames(json.GetProperty("rooms")[0]).ShouldBe(
            [
                "roomId", "gameKey", "trackName", "layoutName", "sessionType",
                "driverCount", "publishers", "lastUpdatedAtUtc", "isReplay",
            ],
            ignoreOrder: true);

        PropertyNames(json.GetProperty("rooms")[0].GetProperty("publishers")[0]).ShouldBe(
            ["clientId", "clientName", "driverName", "simDriverId", "connectedAtUtc", "capabilities"],
            ignoreOrder: true);
    }

    /// <summary>
    /// Capabilities cross as names rather than a bitmask. A <see cref="ulong"/> above 2^53 cannot
    /// be represented exactly by a JavaScript number, and the enum is deliberately sized for 64
    /// flags — so a mask would eventually arrive subtly wrong rather than obviously broken.
    /// </summary>
    [Fact]
    public void Capabilities_cross_as_names_rather_than_a_bitmask()
    {
        var message = new RoomListMessage([
            new LiveRoomSummary(
                "room-1", "raceroom", "Spa", "Grand Prix", 3, 20,
                [
                    new LivePublisherSummary(
                        Guid.Empty, "Gaming PC", "Mark", "4242", DateTimeOffset.UnixEpoch,
                        ["TyreWear", "OpponentStandings"]),
                ],
                DateTimeOffset.UnixEpoch),
        ]);

        var capabilities = Serialize(message)
            .GetProperty("rooms")[0].GetProperty("publishers")[0].GetProperty("capabilities");

        capabilities.ValueKind.ShouldBe(JsonValueKind.Array);
        capabilities.EnumerateArray().Select(value => value.GetString())
            .ShouldBe(["TyreWear", "OpponentStandings"]);
    }

    [Fact]
    public void A_tower_row_carries_the_names_the_dashboard_reads()
    {
        var message = new TowerSnapshotMessage(
            "room-1",
            DateTimeOffset.UnixEpoch,
            0,
            LiveTowerProjector.Project(
                LiveDtoFactory.Standings(LiveDtoFactory.Standing(
                    simDriverId: "1", position: 1, bestLap: TimeSpan.FromSeconds(102))),
                new HashSet<string>(),
                static _ => null));

        var json = Serialize(message);
        json.GetProperty("type").GetString().ShouldBe("towerSnapshot");

        var row = json.GetProperty("drivers")[0];

        // Only the always-present names. Nulls are omitted by design, so an optional field is
        // absent here and must be optional in TypeScript too.
        PropertyNames(row).ShouldContain("driverKey");
        PropertyNames(row).ShouldContain("displayName");
        PropertyNames(row).ShouldContain("tier");
        PropertyNames(row).ShouldContain("bestLapMs");
        PropertyNames(row).ShouldContain("currentSectorMs");
        PropertyNames(row).ShouldContain("pitStopStatus");
        PropertyNames(row).ShouldContain("pitLaneState");
        PropertyNames(row).ShouldContain("finishStatus");
    }

    [Fact]
    public void The_session_state_carries_the_names_the_dashboard_reads()
    {
        var json = Serialize(new SessionStateMessage(
            "room-1",
            7004f,
            new PitWindowState(PitWindowStatusView.Open, 12, 20, PitWindowUnitView.Laps),
            new RaceLengthState(30, 3600, RaceLengthUnitView.Laps)));

        json.GetProperty("type").GetString().ShouldBe("sessionState");

        PropertyNames(json).ShouldBe(
            ["type", "roomId", "layoutLengthMeters", "pitWindow", "raceLength"], ignoreOrder: true);
        PropertyNames(json.GetProperty("pitWindow")).ShouldBe(
            ["status", "start", "end", "unit"], ignoreOrder: true);
        PropertyNames(json.GetProperty("raceLength")).ShouldBe(
            ["laps", "durationSeconds", "unit"], ignoreOrder: true);
    }

    /// <summary>
    /// The unit crosses as a name for the reason the pit window's does, and it carries more weight
    /// here: it is the only thing saying which of the two figures ends the race, and a browser that
    /// read the lap count of a timed session would count down to a flag that is not there.
    /// </summary>
    [Fact]
    public void A_room_that_moved_says_where_to()
    {
        Serialize(new RoomMovedMessage("room-1", "room-2")).GetRawText()
            .ShouldBe("""{"type":"roomMoved","roomId":"room-1","movedTo":"room-2"}""");
    }

    [Fact]
    public void The_race_length_unit_crosses_as_a_name_and_keeps_both_figures()
    {
        var length = Serialize(new SessionStateMessage(
                "room-1",
                null,
                null,
                new RaceLengthState(30, 3600, RaceLengthUnitView.Time)))
            .GetProperty("raceLength");

        length.GetProperty("unit").GetString().ShouldBe("Time");
        length.GetProperty("laps").GetInt32().ShouldBe(30);
        length.GetProperty("durationSeconds").GetDouble().ShouldBe(3600);
    }

    /// <summary>
    /// A session nobody reported a length for omits it entirely, so a browser sees an absent
    /// property rather than a length of zero laps.
    /// </summary>
    [Fact]
    public void A_session_with_no_reported_length_omits_it()
    {
        var json = Serialize(new SessionStateMessage("room-1", null, null, null));

        PropertyNames(json).ShouldNotContain("raceLength");
    }

    /// <summary>
    /// The pit window's two codes cross as names, unlike the per-car pit fields which are ints. The
    /// message is low-rate, so the bytes are free, and a browser matching on <c>"Open"</c> cannot
    /// drift out of step with the server the way a hand-maintained table of integers does.
    /// </summary>
    [Fact]
    public void The_pit_window_status_and_unit_cross_as_names()
    {
        var window = Serialize(new SessionStateMessage(
                "room-1",
                null,
                new PitWindowState(PitWindowStatusView.Closed, null, 20, PitWindowUnitView.Minutes)))
            .GetProperty("pitWindow");

        window.GetProperty("status").GetString().ShouldBe("Closed");
        window.GetProperty("unit").GetString().ShouldBe("Minutes");

        // Nulls are omitted, so an unreported bound is an absent property rather than a zero.
        PropertyNames(window).ShouldNotContain("start");
    }

    /// <summary>
    /// Durations cross as milliseconds, not as <see cref="TimeSpan"/> strings. The dashboard does
    /// arithmetic on these — session-best comparisons, sector subtraction — and a string would
    /// concatenate rather than fail.
    /// </summary>
    [Fact]
    public void Durations_cross_as_numeric_milliseconds()
    {
        var message = new TowerSnapshotMessage(
            "room-1",
            DateTimeOffset.UnixEpoch,
            0,
            LiveTowerProjector.Project(
                LiveDtoFactory.Standings(LiveDtoFactory.Standing(
                    simDriverId: "1", position: 1, bestLap: TimeSpan.FromSeconds(102.5))),
                new HashSet<string>(),
                static _ => null));

        var bestLap = Serialize(message).GetProperty("drivers")[0].GetProperty("bestLapMs");

        bestLap.ValueKind.ShouldBe(JsonValueKind.Number);
        bestLap.GetDouble().ShouldBe(102_500);
    }

    /// <summary>
    /// The omission the dashboard's optional types depend on: an unreported value is an absent
    /// property, never a zero. A tower that rendered "unavailable" as a confident 0.0s gap would be
    /// actively misleading to the person making a pit call from it.
    /// </summary>
    [Fact]
    public void An_unreported_value_is_omitted_rather_than_written_as_zero()
    {
        var message = new TowerSnapshotMessage(
            "room-1",
            DateTimeOffset.UnixEpoch,
            0,
            LiveTowerProjector.Project(
                LiveDtoFactory.Standings(LiveDtoFactory.Standing(simDriverId: "1", position: 1)),
                new HashSet<string>(),
                static _ => null));

        var names = PropertyNames(Serialize(message).GetProperty("drivers")[0]).ToList();

        names.ShouldNotContain("bestLapMs");
        names.ShouldNotContain("gapToCarAheadMs");
        names.ShouldNotContain("completedLaps");
    }

    [Fact]
    public void The_tier_crosses_as_a_string_the_dashboard_can_switch_on()
    {
        var message = new TowerSnapshotMessage(
            "room-1",
            DateTimeOffset.UnixEpoch,
            0,
            LiveTowerProjector.Project(
                LiveDtoFactory.Standings(LiveDtoFactory.Standing(simDriverId: "1", position: 1)),
                new HashSet<string>(["id:1"]),
                static _ => null));

        Serialize(message).GetProperty("drivers")[0].GetProperty("tier").GetString().ShouldBe("Self");
    }

    /// <summary>
    /// The envelope only. What is inside the payload is between a simulator's collector and its
    /// frontend, and is tested with that collector.
    /// </summary>
    [Fact]
    public void A_car_frame_wraps_the_payload_without_changing_it()
    {
        var json = Serialize(new CarFrameMessage(
            "room-1", "id:1", DateTimeOffset.UnixEpoch, LiveRate.Medium, """{"heel":null,"sails":[1,2]}"""u8.ToArray()));

        json.GetProperty("type").GetString().ShouldBe("carFrame");
        PropertyNames(json).ShouldBe(
            ["type", "roomId", "driverKey", "capturedAtUtc", "rate", "payload"], ignoreOrder: true);
        json.GetProperty("rate").GetString().ShouldBe("Medium");
        json.GetProperty("payload").GetRawText().ShouldBe("""{"heel":null,"sails":[1,2]}""");
    }

    [Fact]
    public void A_lap_history_carries_the_names_the_dashboard_reads()
    {
        var message = new LapHistoryMessage(
            "room-1",
            "id:1",
            [new LapRecord(7, 104_500, [30_000, 70_000, 104_500], Valid: false)],
            Truncated: true);

        var json = Serialize(message);
        json.GetProperty("type").GetString().ShouldBe("lapHistory");

        PropertyNames(json).ShouldBe(
            ["type", "roomId", "driverKey", "laps", "truncated"],
            ignoreOrder: true);

        PropertyNames(json.GetProperty("laps")[0]).ShouldBe(
            ["lapNumber", "lapTimeMs", "sectorMs", "valid"],
            ignoreOrder: true);

        // Milliseconds as a JSON number, never a TimeSpan string — the same rule as everywhere else
        // on this wire.
        json.GetProperty("laps")[0].GetProperty("lapTimeMs").GetDouble().ShouldBe(104_500);
    }

    /// <summary>
    /// A lap whose time the hub never saw must not arrive as <c>0</c>. Nulls are dropped from this
    /// wire, so the property is simply absent and the dashboard reads it as unknown — where a zero
    /// would render as an impossibly quick lap at the top of the sheet.
    /// </summary>
    [Fact]
    public void A_lap_with_no_recorded_time_omits_it_rather_than_sending_zero()
    {
        var message = new LapHistoryMessage(
            "room-1", "id:1", [new LapRecord(7, LapTimeMs: null, SectorMs: [], Valid: null)], Truncated: false);

        var names = PropertyNames(Serialize(message).GetProperty("laps")[0]).ToList();

        names.ShouldContain("lapNumber");
        names.ShouldNotContain("lapTimeMs");
        names.ShouldNotContain("valid");
    }

    [Fact]
    public void An_error_carries_a_code_the_dashboard_can_branch_on()
    {
        var json = Serialize(new LiveErrorMessage(
            LiveErrorCodes.NoTelemetryForDriver, "no telemetry"));

        json.GetProperty("type").GetString().ShouldBe("error");
        json.GetProperty("code").GetString().ShouldBe("noTelemetryForDriver");
        json.GetProperty("message").GetString().ShouldBe("no telemetry");
    }

    /// <summary>
    /// The commands the dashboard sends, read back as the hub reads them. A discriminator mismatch
    /// here is silent in both directions — the hub answers an unrecognised command with an error
    /// the dashboard would show as a mysterious failure to subscribe.
    /// </summary>
    [Theory]
    [InlineData("""{"type":"watchRoom","roomId":"abc"}""", typeof(WatchRoomCommand))]
    [InlineData("""{"type":"focusDriver","driverKey":"id:2"}""", typeof(FocusDriverCommand))]
    [InlineData("""{"type":"unfocusDriver","driverKey":"id:2"}""", typeof(UnfocusDriverCommand))]
    [InlineData("""{"type":"subscribeLapHistory","driverKey":"id:2"}""", typeof(SubscribeLapHistoryCommand))]
    [InlineData("""{"type":"unsubscribeLapHistory","driverKey":"id:2"}""", typeof(UnsubscribeLapHistoryCommand))]
    [InlineData("""{"type":"watchRoom","roomId":null}""", typeof(WatchRoomCommand))]
    public void The_commands_the_dashboard_sends_deserialize(string json, Type expected)
    {
        JsonSerializer.Deserialize<LiveViewCommand>(json, LiveViewJson.Default)
            .ShouldNotBeNull()
            .ShouldBeOfType(expected);
    }
}
