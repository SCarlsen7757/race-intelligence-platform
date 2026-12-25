using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using RaceIntelligence.Dashboard.TestSupport;
using RaceIntelligence.Live.Contracts.Publish;
using RaceIntelligence.Live.Contracts.View;
using RaceIntelligence.Web.Shared;
using RaceIntelligence.Web.Shared.Rooms;
using RaceIntelligence.Web.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Web.Tests.Integration;

/// <summary>What the hub sends has the names that the web pages read, and the other way round.</summary>
public sealed class LiveViewContractShapeTests
{
    private static readonly DashboardTypes Pages = DashboardTypes.In("packages/shared/src/live/contracts.ts");

    /// <summary>Every message and command with all that is inside them, so that a new one can't be forgotten.</summary>
    private static HashSet<Type> OnTheWire()
    {
        HashSet<Type> found = [];
        Add(typeof(LiveViewMessage));
        Add(typeof(LiveViewCommand));
        return found;

        void Add(Type type)
        {
            foreach (var inside in type.GetGenericArguments())
            {
                Add(inside);
            }

            if (type.Assembly != typeof(LiveViewMessage).Assembly || !found.Add(type) || type.IsEnum)
            {
                return;
            }

            foreach (var other in type.GetCustomAttributes<JsonDerivedTypeAttribute>().Select(kind => kind.DerivedType)
                .Concat(type.GetProperties().Select(property => property.PropertyType)))
            {
                Add(other);
            }
        }
    }

    [Fact]
    public void Every_type_has_the_fields_that_the_pages_declare()
    {
        var types = OnTheWire().Where(type => !type.IsEnum && !type.IsAbstract).ToList();
        types.Count.ShouldBeGreaterThan(15);

        foreach (var type in types)
        {
            var kind = type.BaseType!.GetCustomAttributes<JsonDerivedTypeAttribute>().FirstOrDefault(kind => kind.DerivedType == type);
            var fields = DashboardTypes.FieldsInJson(type, LiveViewJson.Default);
            if (type.IsAssignableTo(typeof(LiveViewCommand)))
            {
                // The page writes these, and says null where the hub leaves a field out.
                fields = [.. fields.Select(field => field.TrimEnd('?'))];
            }

            Pages.FieldsOf(type.Name).ShouldBe(kind is null ? fields : fields.Append("type"), ignoreOrder: true, type.Name);
            Pages.KindOf(type.Name).ShouldBe(kind?.TypeDiscriminator as string ?? "", type.Name);
        }
    }

    [Fact]
    public void Every_choice_has_the_values_that_the_pages_declare()
    {
        var types = OnTheWire().Where(type => type.IsEnum).ToList();
        types.Count.ShouldBeGreaterThan(3);

        foreach (var type in types)
        {
            var name = type.Name.EndsWith("View", StringComparison.Ordinal) ? type.Name[..^"View".Length] : type.Name;
            Enum.GetValuesAsUnderlyingType(type).Cast<object>()
                .Select(value => JsonSerializer.SerializeToElement(Enum.ToObject(type, value), type, LiveViewJson.Default).GetString()!)
                .ShouldBe(Pages.ValuesOf(name), ignoreOrder: true, name);
        }

        var codes = typeof(LiveErrorCodes).GetFields();
        codes.Select(code => JsonNamingPolicy.CamelCase.ConvertName(code.Name)).ShouldBe(codes.Select(code => (string)code.GetValue(null)!));
        codes.Select(code => (string)code.GetValue(null)!).ShouldBe(Pages.ValuesOf("LiveErrorCode"), ignoreOrder: true);
    }

    private static JsonElement Serialize(LiveViewMessage message) =>
        JsonSerializer.SerializeToElement(message, LiveViewJson.Default);

    private static IEnumerable<string> PropertyNames(JsonElement element) =>
        element.EnumerateObject().Select(property => property.Name);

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
        var driver = LiveDtoFactory.Standing(simDriverId: "1", position: 1, bestLap: TimeSpan.FromSeconds(102.5)) with
        {
            GapToCarAhead = TimeSpan.FromSeconds(1.25),
        };
        var row = Serialize(new TowerSnapshotMessage(
                "room-1",
                DateTimeOffset.UnixEpoch,
                0,
                LiveTowerProjector.Project(LiveDtoFactory.Standings(driver), new HashSet<string>(), static _ => null)))
            .GetProperty("drivers")[0];

        // As numbers, which this refuses for a text.
        row.GetProperty("bestLapMs").GetDouble().ShouldBe(102_500);
        row.GetProperty("gapToCarAheadMs").GetDouble().ShouldBe(1_250);

        Serialize(new LapHistoryMessage("room-1", "1", [new LapRecord(7, 91_125, [30_500], Valid: true)], Truncated: false))
            .GetProperty("laps")[0].GetProperty("lapTimeMs").GetDouble().ShouldBe(91_125);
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

    /// <summary>A real zero is not left out like an unknown value.</summary>
    [Fact]
    public void A_driver_without_a_finished_lap_has_zero_laps()
    {
        var driver = LiveDtoFactory.Standing(simDriverId: "1", position: 1) with { CompletedLaps = 0 };

        Serialize(new TowerSnapshotMessage(
                "room-1",
                DateTimeOffset.UnixEpoch,
                0,
                LiveTowerProjector.Project(LiveDtoFactory.Standings(driver), new HashSet<string>(), static _ => null)))
            .GetProperty("drivers")[0].GetProperty("completedLaps").GetInt32().ShouldBe(0);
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
                new HashSet<string>(["1"]),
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
            "room-1", "1", DateTimeOffset.UnixEpoch, LiveRate.Slow, """{"heel":null,"sails":[1,2]}"""u8.ToArray()));

        json.GetProperty("type").GetString().ShouldBe("carFrame");
        PropertyNames(json).ShouldBe(
            ["type", "roomId", "driverKey", "capturedAtUtc", "rate", "payload"], ignoreOrder: true);
        json.GetProperty("rate").GetString().ShouldBe("Slow");
        json.GetProperty("payload").GetRawText().ShouldBe("""{"heel":null,"sails":[1,2]}""");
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
            "room-1", "1", [new LapRecord(7, LapTimeMs: null, SectorMs: [], Valid: null)], Truncated: false);

        var names = PropertyNames(Serialize(message).GetProperty("laps")[0]).ToList();

        names.ShouldContain("lapNumber");
        names.ShouldNotContain("lapTimeMs");
        names.ShouldNotContain("valid");
    }

    /// <summary>
    /// The commands the dashboard sends, read back as the hub reads them. A discriminator mismatch
    /// here is silent in both directions — the hub answers an unrecognised command with an error
    /// the dashboard would show as a mysterious failure to subscribe.
    /// </summary>
    [Theory]
    [InlineData("""{"type":"watchRoom","roomId":"abc"}""", typeof(WatchRoomCommand))]
    [InlineData("""{"type":"focusDriver","driverKey":"2"}""", typeof(FocusDriverCommand))]
    [InlineData("""{"type":"unfocusDriver","driverKey":"2"}""", typeof(UnfocusDriverCommand))]
    [InlineData("""{"type":"subscribeLapHistory","driverKey":"2"}""", typeof(SubscribeLapHistoryCommand))]
    [InlineData("""{"type":"unsubscribeLapHistory","driverKey":"2"}""", typeof(UnsubscribeLapHistoryCommand))]
    [InlineData("""{"type":"watchRoom","roomId":null}""", typeof(WatchRoomCommand))]
    public void The_commands_the_dashboard_sends_deserialize(string json, Type expected)
    {
        JsonSerializer.Deserialize<LiveViewCommand>(json, LiveViewJson.Default)
            .ShouldNotBeNull()
            .ShouldBeOfType(expected);
    }
}
