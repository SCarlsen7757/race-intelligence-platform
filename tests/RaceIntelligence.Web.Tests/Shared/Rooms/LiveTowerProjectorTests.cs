using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Live.Contracts.View;
using RaceIntelligence.Web.Shared.Rooms;
using RaceIntelligence.Web.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Web.Tests.Shared.Rooms;

/// <summary>
/// Covers the projection from a simulator's scoring view into the rows a race engineer reads.
/// </summary>
public sealed class LiveTowerProjectorTests
{
    private static IReadOnlySet<string> Self(params string[] keys) => keys.ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// The lookup a room with no recorded laps supplies: nothing is known about anyone's previous
    /// lap. Most tests here project a single snapshot, and one snapshot can never establish the
    /// validity of a lap that finished before it.
    /// </summary>
    private static bool? NoRecordedLaps(string driverKey) => null;

    [Fact]
    public void Rows_are_ordered_by_position()
    {
        var standings = LiveDtoFactory.Standings(
            LiveDtoFactory.Standing(simDriverId: "c", position: 3),
            LiveDtoFactory.Standing(simDriverId: "a", position: 1),
            LiveDtoFactory.Standing(simDriverId: "b", position: 2));

        var rows = LiveTowerProjector.Project(standings, Self(), NoRecordedLaps);

        rows.Select(row => row.DriverKey).ShouldBe(["a", "b", "c"]);
    }

    /// <summary>
    /// A car with no reported position has not retired to the back of the field; it is a car the
    /// simulator has not placed. Sorting it last keeps it visible without making a claim the data
    /// does not support.
    /// </summary>
    [Fact]
    public void A_car_with_no_position_sorts_last_rather_than_first()
    {
        var standings = LiveDtoFactory.Standings(
            LiveDtoFactory.Standing(simDriverId: "unplaced", position: null),
            LiveDtoFactory.Standing(simDriverId: "leader", position: 1));

        var rows = LiveTowerProjector.Project(standings, Self(), NoRecordedLaps);

        rows.Select(row => row.DriverKey).ShouldBe(["leader", "unplaced"]);
    }

    /// <summary>
    /// The tier is what the dashboard branches on to decide whether a row can be opened into a
    /// telemetry panel, so it has to follow whose machine is actually publishing.
    /// </summary>
    [Fact]
    public void A_driver_whose_own_machine_is_publishing_is_marked_self()
    {
        var standings = LiveDtoFactory.Standings(
            LiveDtoFactory.Standing(simDriverId: "publishing", position: 1),
            LiveDtoFactory.Standing(simDriverId: "watched", position: 2));

        var rows = LiveTowerProjector.Project(standings, Self("publishing"), NoRecordedLaps);

        rows.Single(row => row.DriverKey == "publishing").Tier.ShouldBe(LiveDataTier.Self);
        rows.Single(row => row.DriverKey == "watched").Tier.ShouldBe(LiveDataTier.Observed);
    }

    [Fact]
    public void A_computer_driver_is_marked()
    {
        var computer = LiveDtoFactory.Standing(simDriverId: "ai:Kim:7") with { IsComputer = true };

        LiveTowerProjector.Project(LiveDtoFactory.Standings(LiveDtoFactory.Standing(simDriverId: "4242"), computer), Self(), NoRecordedLaps)
            .Select(row => (row.DriverKey, row.IsComputer)).ShouldBe([("4242", false), ("ai:Kim:7", true)]);
    }

    [Fact]
    public void Durations_cross_to_the_browser_as_milliseconds() =>
        LiveTowerProjector
            .Project(
                LiveDtoFactory.Standings(LiveDtoFactory.Standing(
                    simDriverId: "a", position: 1, bestLap: TimeSpan.FromSeconds(102.5))),
                Self(),
                NoRecordedLaps)
            .Single().BestLapMs.ShouldBe(102_500);

    /// <summary>
    /// The sentinel discipline the whole platform runs on, at the point where it is most visible: a
    /// gap the simulator does not report must not reach a race engineer as a confident 0.0s. That
    /// is not a smaller version of "unknown" — it is the number someone makes a pit call on.
    /// </summary>
    [Fact]
    public void An_unreported_time_stays_null_rather_than_becoming_zero()
    {
        var rows = LiveTowerProjector.Project(
            LiveDtoFactory.Standings(LiveDtoFactory.Standing(simDriverId: "a", position: 1)),
            Self(),
            NoRecordedLaps);

        var row = rows.Single();
        row.BestLapMs.ShouldBeNull();
        row.PreviousLapMs.ShouldBeNull();
        row.GapToCarAheadMs.ShouldBeNull();
        row.CompletedLaps.ShouldBeNull();
    }

    [Fact]
    public void Sector_times_are_converted_element_by_element_and_keep_their_gaps()
    {
        var standing = LiveDtoFactory.Standing(simDriverId: "a", position: 1) with
        {
            PreviousSectorTimes = [TimeSpan.FromSeconds(30), null, TimeSpan.FromSeconds(95)],
        };

        var row = LiveTowerProjector.Project(LiveDtoFactory.Standings(standing), Self(), NoRecordedLaps).Single();

        row.PreviousSectorMs.ShouldBe([30_000, null, 95_000]);
    }

    [Fact]
    public void Status_enums_cross_as_their_underlying_values()
    {
        var standing = LiveDtoFactory.Standing(simDriverId: "a", position: 1) with
        {
            PitStopStatus = PitStopStatus.Served,
            FinishStatus = DriverFinishStatus.Finished,
        };

        var row = LiveTowerProjector.Project(LiveDtoFactory.Standings(standing), Self(), NoRecordedLaps).Single();

        row.PitStopStatus.ShouldBe((int)PitStopStatus.Served);
        row.FinishStatus.ShouldBe((int)DriverFinishStatus.Finished);
    }

    [Fact]
    public void An_empty_field_projects_to_no_rows() =>
        LiveTowerProjector.Project(LiveDtoFactory.Standings(), Self(), NoRecordedLaps).ShouldBeEmpty();
}
