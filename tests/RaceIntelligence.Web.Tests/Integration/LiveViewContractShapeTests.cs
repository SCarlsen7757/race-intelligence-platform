using RaceIntelligence.Collector.Plugins.Live.Tests.Support;
using System.Text.Json;
using RaceIntelligence.Collector.TestSupport;
using RaceIntelligence.Live.Contracts.View;
using RaceIntelligence.RaceRoom.Telemetry;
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
                DateTimeOffset.UnixEpoch),
        ]);

        var json = Serialize(message);
        json.GetProperty("type").GetString().ShouldBe("roomList");

        PropertyNames(json.GetProperty("rooms")[0]).ShouldBe(
            [
                "roomId", "gameKey", "trackName", "layoutName", "sessionType",
                "driverCount", "publishers", "lastUpdatedAtUtc",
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
            LiveTowerProjector.Project(
                LiveDtoFactory.Standings(LiveDtoFactory.Standing(simDriverId: "1", position: 1)),
                new HashSet<string>(["id:1"]),
                static _ => null));

        Serialize(message).GetProperty("drivers")[0].GetProperty("tier").GetString().ShouldBe("Self");
    }

    [Fact]
    public void A_focus_frame_carries_the_names_the_dashboard_reads()
    {
        var message = new FocusFrameMessage(
            "room-1", "id:1", DateTimeOffset.UnixEpoch, 1.0, 2, 1, 0.25f, 55f,
            1f, 0f, 0.5f, 0.1f, 4, 7200f, 40f, [3.1f, 3.2f, 1.4f, null],
            3, true, 4, false, 0.43f);

        var json = Serialize(message);
        json.GetProperty("type").GetString().ShouldBe("focusFrame");

        PropertyNames(json).ShouldBe(
            [
                "type", "roomId", "driverKey", "capturedAtUtc", "simulationTime", "lapNumber",
                "sector", "trackPositionFraction", "speedMetersPerSecond", "throttle", "brake",
                "clutch", "steering", "gear", "engineRpm", "fuelLeftLiters",
                "brakePressureKiloNewtons", "absSetting", "absActive",
                "tractionControlSetting", "tractionControlActive", "brakeBias",
            ],
            ignoreOrder: true);

        // FL, FR, RL, RR — the platform's wheel order, which the dashboard indexes positionally.
        var pressure = json.GetProperty("brakePressureKiloNewtons");
        pressure.GetArrayLength().ShouldBe(4);
        pressure[0].GetSingle().ShouldBe(3.1f);

        // An unreported corner is null, never zero: a brake drawn at zero reads as one that did
        // nothing, which is a different and much more alarming fact.
        pressure[3].ValueKind.ShouldBe(JsonValueKind.Null);
    }

    /// <summary>
    /// The tyre channels have their own message now, at their own rate. On the focus frame they were
    /// the majority of a payload sent sixty times a second, for readings the dashboard thinned back
    /// to about 1 Hz the moment they arrived.
    /// </summary>
    [Fact]
    public void A_stint_frame_carries_the_tyre_names_the_dashboard_reads()
    {
        var message = new StintFrameMessage(
            "room-1", "id:1", DateTimeOffset.UnixEpoch,
            [180f, 181f, 175f, 176f],
            [0.1f, 0.1f, 0.1f, 0.1f],
            [
                new TreadTemperatures(84f, 85f, 86f),
                new TreadTemperatures(85f, 86f, 87f),
                new TreadTemperatures(81f, 82f, 83f),
                new TreadTemperatures(82f, 83f, null),
            ]);

        var json = Serialize(message);
        json.GetProperty("type").GetString().ShouldBe("stintFrame");

        PropertyNames(json).ShouldBe(
            [
                "type", "roomId", "driverKey", "capturedAtUtc",
                "tyrePressureKpa", "tyreWear", "tyreTemperatureCelsius",
            ],
            ignoreOrder: true);

        json.GetProperty("tyrePressureKpa").GetArrayLength().ShouldBe(4);

        // A tyre temperature is an object per corner, not a number: three tread readings. The live
        // path used to send only the middle one, which left the dashboard unable to draw the
        // shoulder spread at all. The operating window used to be here too and is now on the slow
        // frame, keyed by compound — it never changed between frames, so sending it per tyre per
        // frame was five constants riding a 1 Hz message.
        var frontLeft = json.GetProperty("tyreTemperatureCelsius")[0];
        PropertyNames(frontLeft).ShouldBe(["inner", "middle", "outer"], ignoreOrder: true);
        frontLeft.GetProperty("inner").GetSingle().ShouldBe(84f);

        // A reading the simulator did not report is absent rather than zero — the same rule as
        // everywhere else here. A tread at 0 °C would read as a tyre that had never been driven.
        PropertyNames(json.GetProperty("tyreTemperatureCelsius")[3]).ShouldNotContain("outer");
    }

    /// <summary>
    /// The slow channels, typed. This used to be an opaque JSON string the hub carried through
    /// without parsing, with a warning that its <c>-1</c> sentinels were untranslated; the channels
    /// are named and nullable now, so an absent reading is absent rather than alarming.
    /// </summary>
    [Fact]
    public void A_slow_frame_carries_the_names_the_dashboard_reads()
    {
        var message = new SlowFrameMessage(
            "room-1",
            "id:1",
            DateTimeOffset.UnixEpoch,
            TelemetrySampleFactory.Create(Guid.Empty) with
            {
                DamageEngine = 0.5f,
                DamageTransmission = null,
            },
            OperatingWindowFactory.Create());

        var json = Serialize(message);
        json.GetProperty("type").GetString().ShouldBe("slowFrame");

        PropertyNames(json).ShouldBe(
            ["type", "roomId", "driverKey", "capturedAtUtc", "sample", "operatingWindows"],
            ignoreOrder: true);

        var sample = json.GetProperty("sample");
        sample.GetProperty("damageEngine").GetSingle().ShouldBe(0.5f);

        // Nulls are omitted by design, so a channel the simulator did not report is an absent
        // property. That is what makes it impossible for a damage panel to say "undamaged" when the
        // truth is "not known" — there is no number there to misread.
        PropertyNames(sample).ShouldNotContain("damageTransmission");

        // The bands, one per corner, keyed by the compound they belong to.
        var windows = json.GetProperty("operatingWindows");
        windows.GetArrayLength().ShouldBe(4);
        PropertyNames(windows[0]).ShouldContain("corner");
        PropertyNames(windows[0]).ShouldContain("compound");
        PropertyNames(windows[0]).ShouldContain("tyreOptimalCelsius");
        PropertyNames(windows[0]).ShouldContain("brakeOptimalCelsius");

        // The rear right reports no ceiling, and an absent bound stays absent: a hot threshold of
        // 0 °C would put every tyre on the car permanently over its limit.
        PropertyNames(windows[3]).ShouldNotContain("tyreHotCelsius");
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
