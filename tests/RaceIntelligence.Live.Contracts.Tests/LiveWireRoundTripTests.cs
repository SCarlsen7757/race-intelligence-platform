using MessagePack;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Live.Contracts.Mapping;
using RaceIntelligence.Live.Contracts.Publish;
using RaceIntelligence.Live.Contracts.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Live.Contracts.Tests;

/// <summary>
/// Proves the publishing wire format survives the trip from a collector to the hub. The collector
/// and the hub are separate processes on separate machines, so nothing else in the system would
/// catch a field that encodes but does not decode — it would simply arrive as a default value and
/// be rendered as a plausible, wrong number.
/// </summary>
public sealed class LiveWireRoundTripTests
{
    private static T RoundTrip<T>(T message)
        where T : LivePublisherMessage
    {
        byte[] bytes = MessagePackSerializer.Serialize<LivePublisherMessage>(message, LiveMessagePackOptions.Default);
        return MessagePackSerializer
            .Deserialize<LivePublisherMessage>(bytes, LiveMessagePackOptions.Default)
            .ShouldBeOfType<T>();
    }

    [Fact]
    public void Hello_survives_the_round_trip()
    {
        var hello = new LiveHello(
            LiveSchemaVersion.Current,
            Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"),
            ClientName: "Marco Sørensen's PC",
            ClientVersion: "0.1.0",
            GameKey: "raceroom",
            ReplayId: Guid.Parse("11111111-2222-3333-4444-555555555555"));

        RoundTrip(hello).ShouldBe(hello);
    }

    [Fact]
    public void SessionFrame_survives_the_round_trip()
    {
        var frame = new LiveSessionFrame(
            RecordingId: Guid.Parse("11111111-2222-3333-4444-555555555555"),
            GameKey: "raceroom",
            TrackName: "Spa-Francorchamps",
            LayoutName: "Grand Prix",
            LayoutLengthMeters: 7004f,
            SessionType: 3,
            SessionIteration: 2,
            StartedAtUtc: new DateTimeOffset(2026, 8, 16, 12, 0, 0, TimeSpan.Zero),
            PlayerName: "Marco Sørensen",
            SimDriverId: "4242");

        RoundTrip(frame).ShouldBe(frame);
    }

    [Fact]
    public void Goodbye_survives_the_round_trip()
    {
        var goodbye = new LiveGoodbye(Guid.NewGuid());

        RoundTrip(goodbye).ShouldBe(goodbye);
    }

    /// <summary>
    /// The hub reuses its receive buffer, so a payload that still pointed into it would turn into
    /// the next message's bytes while viewers were being sent it.
    /// </summary>
    [Fact]
    public void A_car_frames_payload_survives_the_round_trip_as_its_own_copy()
    {
        var frame = new LiveCarFrame(
            Guid.NewGuid(), new DateTimeOffset(2026, 8, 16, 12, 0, 0, TimeSpan.Zero), LiveRate.Slow,
            """{"headingDegrees":90.5}"""u8.ToArray());
        byte[] bytes = MessagePackSerializer.Serialize<LivePublisherMessage>(frame, LiveMessagePackOptions.Default);

        var decoded = MessagePackSerializer.Deserialize<LivePublisherMessage>(bytes, LiveMessagePackOptions.Default)
            .ShouldBeOfType<LiveCarFrame>();
        Array.Clear(bytes);

        decoded.Payload.ToArray().ShouldBe(frame.Payload.ToArray());
        (decoded with { Payload = frame.Payload }).ShouldBe(frame);
    }

    /// <summary>
    /// The union is what makes a single socket carry several message shapes, and its keys are
    /// permanent — reusing one would decode an old client's frames as the wrong type instead of
    /// failing. This pins that each type still arrives as itself.
    /// </summary>
    [Fact]
    public void Every_publisher_message_decodes_back_to_its_own_type()
    {
        LivePublisherMessage[] messages =
        [
            new LiveHello(LiveSchemaVersion.Current, Guid.NewGuid(), "rig", "0.1.0", "raceroom"),
            new LiveSessionFrame(Guid.NewGuid(), "raceroom", "Spa", "GP", null, 3, 1, DateTimeOffset.UnixEpoch, null, "4242"),
            LiveStandingsContractMapper.ToFrame(LiveDtoFactory.FullyPopulatedStandings()),
            new LiveCarFrame(Guid.NewGuid(), DateTimeOffset.UnixEpoch, LiveRate.Fast, "{}"u8.ToArray()),
            new LiveGoodbye(Guid.NewGuid()),
        ];

        foreach (var message in messages)
        {
            byte[] bytes = MessagePackSerializer.Serialize(message, LiveMessagePackOptions.Default);
            var decoded = MessagePackSerializer.Deserialize<LivePublisherMessage>(bytes, LiveMessagePackOptions.Default);

            decoded.GetType().ShouldBe(message.GetType());
        }
    }

    /// <summary>A field that the test data leaves out could be lost on the way without any test noticing.</summary>
    [Fact]
    public void The_test_data_has_a_value_in_every_field_of_a_car()
    {
        var full = LiveDtoFactory.FullyPopulatedStanding();
        var bare = new DriverStanding { SimDriverId = "", DisplayName = "" };

        typeof(DriverStanding).GetProperties()
            .Where(field => Equals(field.GetValue(full), field.GetValue(bare)))
            .Select(field => field.Name)
            .ShouldBeEmpty();
    }

    [Fact]
    public void A_fully_populated_standings_snapshot_survives_the_round_trip_through_Core()
    {
        var original = LiveDtoFactory.FullyPopulatedStandings();

        var frame = RoundTrip(LiveStandingsContractMapper.ToFrame(original));
        var restored = LiveStandingsContractMapper.ToCore(frame);

        restored.RecordingId.ShouldBe(original.RecordingId);
        restored.CapturedAtUtc.ShouldBe(original.CapturedAtUtc);
        restored.SimulationTime.ShouldBe(original.SimulationTime);
        restored.PitWindow.ShouldBe(original.PitWindow);
        restored.RaceLength.ShouldBe(original.RaceLength);
        restored.SecondsRemaining.ShouldNotBeNull().ShouldBe(original.SecondsRemaining!.Value);
        restored.Drivers.Count.ShouldBe(original.Drivers.Count);

        for (int i = 0; i < restored.Drivers.Count; i++)
        {
            // Records compare structurally, but IReadOnlyList members compare by reference, so the
            // sector arrays are asserted separately below rather than relying on record equality.
            var expected = original.Drivers[i];
            var actual = restored.Drivers[i];

            actual.ShouldBe(expected with
            {
                CurrentSectorTimes = actual.CurrentSectorTimes,
                PreviousSectorTimes = actual.PreviousSectorTimes,
                BestSectorTimes = actual.BestSectorTimes,
            });

            actual.CurrentSectorTimes.ShouldBe(expected.CurrentSectorTimes);
            actual.PreviousSectorTimes.ShouldBe(expected.PreviousSectorTimes);
            actual.BestSectorTimes.ShouldBe(expected.BestSectorTimes);
        }
    }

    /// <summary>
    /// The half a populated round trip cannot prove: that an absent reading stays absent. A timing
    /// tower that renders "no gap reported" as a confident 0.0s is worse than one that renders
    /// nothing, because a race engineer will act on it.
    /// </summary>
    [Fact]
    public void Absent_readings_stay_absent_rather_than_becoming_zero()
    {
        var empty = LiveDtoFactory.EmptyStanding();

        var restored = LiveStandingsContractMapper.ToCore(
            RoundTrip(new LiveStandingsFrame(
                Guid.NewGuid(),
                DateTimeOffset.UnixEpoch,
                SimulationTime: null,
                [LiveStandingsContractMapper.ToDto(empty)])));

        var driver = restored.Drivers.ShouldHaveSingleItem();

        driver.IsComputer.ShouldBeFalse();
        driver.Position.ShouldBeNull();
        driver.BestLapTime.ShouldBeNull();
        driver.GapToCarAhead.ShouldBeNull();
        driver.GapToCarBehind.ShouldBeNull();
        driver.InPitLane.ShouldBeNull();
        driver.CurrentLapValid.ShouldBeNull();
        driver.PitStopStatus.ShouldBe(PitStopStatus.Unavailable);
        driver.FinishStatus.ShouldBe(DriverFinishStatus.Unavailable);
        restored.SimulationTime.ShouldBeNull();
    }

    [Fact]
    public void Sectors_keep_apart_a_clear_track_and_one_nobody_knows_about()
    {
        TrackSector[] sectors =
            [new() { Start = 0, Yellow = false }, new() { Start = 0.3f, Yellow = true }, new()];

        var restored = LiveStandingsContractMapper.ToCore(RoundTrip(LiveStandingsContractMapper.ToFrame(
            new SessionStandings
            {
                RecordingId = Guid.NewGuid(),
                CapturedAtUtc = DateTimeOffset.UnixEpoch,
                Drivers = [],
                Sectors = sectors,
            })));

        restored.Sectors.ShouldBe(sectors);
    }

    /// <summary>
    /// The status enums cross the wire as plain ints, and the sending client may be a build that
    /// knows a code this one does not. An unrecognised value must land on Unavailable rather than
    /// becoming an out-of-range enum every downstream switch falls through.
    /// </summary>
    [Fact]
    public void An_unrecognised_status_code_decodes_as_unavailable()
    {
        var dto = LiveStandingsContractMapper.ToDto(LiveDtoFactory.FullyPopulatedStanding()) with
        {
            PitLaneState = 100,
            PitStopStatus = 99,
            FinishStatus = 98,
        };

        var restored = LiveStandingsContractMapper.ToCore(dto);

        restored.PitLaneState.ShouldBe(PitLaneState.Unavailable);
        restored.PitStopStatus.ShouldBe(PitStopStatus.Unavailable);
        restored.FinishStatus.ShouldBe(DriverFinishStatus.Unavailable);
    }

    /// <summary>
    /// The pit window's two codes travel as ints under the same rule, and the failure they have to
    /// avoid is worse than a dangling enum: a status nobody recognises rendering as an open window
    /// would tell a strategist to pit when the session says otherwise.
    /// </summary>
    [Fact]
    public void An_unrecognised_pit_window_code_decodes_as_unavailable()
    {
        var restored = LiveStandingsContractMapper.ToCore(new LivePitWindowDto(97, 12, 20, 96));

        restored.Status.ShouldBe(PitWindowStatus.Unavailable);
        restored.Unit.ShouldBe(PitWindowUnit.Unknown);
        restored.Exists.ShouldBeFalse();
    }

    /// <summary>
    /// A connector that does not report a window at all must produce no window, not an empty one:
    /// <c>Exists</c> is what every consumer branches on, and a default-constructed record answers it
    /// correctly only because <c>Unavailable</c> is its default.
    /// </summary>
    [Fact]
    public void A_snapshot_without_a_pit_window_round_trips_as_none()
    {
        var original = LiveDtoFactory.FullyPopulatedStandings() with { PitWindow = null };

        var restored = LiveStandingsContractMapper.ToCore(
            RoundTrip(LiveStandingsContractMapper.ToFrame(original)));

        restored.PitWindow.ShouldBeNull();
    }

    /// <summary>
    /// The unit is what says which figure ends the race, so an unrecognised one must not leave a lap
    /// count looking authoritative. <c>Unknown</c> makes <c>Exists</c> false, and a fuel readout
    /// then declines to project rather than counting down to a flag it has mislabelled.
    /// </summary>
    [Fact]
    public void An_unrecognised_race_length_unit_decodes_as_unknown()
    {
        var restored = LiveStandingsContractMapper.ToCore(new LiveRaceLengthDto(30, 3600, 96));

        restored.Unit.ShouldBe(RaceLengthUnit.Unknown);
        restored.Exists.ShouldBeFalse();
        restored.Laps.ShouldBe(30);
    }

    /// <summary>
    /// Both figures cross together and neither is inferred from the other: RaceRoom reports a lap
    /// count in a timed session too, and a consumer reading whichever is present would count down to
    /// a flag that is not there.
    /// </summary>
    [Fact]
    public void A_timed_race_keeps_its_lap_count_but_is_governed_by_the_clock()
    {
        var original = LiveDtoFactory.FullyPopulatedStandings() with
        {
            RaceLength = new RaceLength { Laps = 30, DurationSeconds = 3600, Unit = RaceLengthUnit.Time },
        };

        var restored = LiveStandingsContractMapper.ToCore(
            RoundTrip(LiveStandingsContractMapper.ToFrame(original)));

        restored.RaceLength!.Unit.ShouldBe(RaceLengthUnit.Time);
        restored.RaceLength.Laps.ShouldBe(30);
        restored.RaceLength.Exists.ShouldBeTrue();
    }

    /// <summary>
    /// A unit with no matching figure is not a length. <c>Exists</c> folds that away so every
    /// consumer answers it the same way rather than each remembering to check both.
    /// </summary>
    [Fact]
    public void A_lap_race_that_never_reported_its_lap_count_is_not_a_usable_length()
    {
        var length = new RaceLength { DurationSeconds = 3600, Unit = RaceLengthUnit.Laps };

        length.Exists.ShouldBeFalse();
    }

    [Fact]
    public void A_snapshot_without_a_race_length_round_trips_as_none()
    {
        var original = LiveDtoFactory.FullyPopulatedStandings() with { RaceLength = null };

        var restored = LiveStandingsContractMapper.ToCore(
            RoundTrip(LiveStandingsContractMapper.ToFrame(original)));

        restored.RaceLength.ShouldBeNull();
    }
}
