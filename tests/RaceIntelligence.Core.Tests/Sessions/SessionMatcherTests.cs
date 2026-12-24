using RaceIntelligence.Core.Sessions;
using Shouldly;

namespace RaceIntelligence.Core.Tests.Sessions;

public sealed class SessionMatcherTests
{
    // Ten cars that are spread around the track.
    private static readonly Dictionary<string, double?> Field =
        Enumerable.Range(1, 10).ToDictionary(car => $"car {car}", car => (double?)(car / 10d % 1));

    private static SessionView View(string? me, double moved = 0) => new()
    {
        Me = me,
        Cars = Field.ToDictionary(car => car.Key, car => (car.Value + moved) % 1),
        Iteration = 1,
        SecondsRemaining = 600,
    };

    private static SessionView Without(SessionView view, params string[] cars) =>
        view with { Cars = view.Cars.Where(car => !cars.Contains(car.Key)).ToDictionary() };

    /// <summary>The rule can't depend on who is asked first.</summary>
    private static SessionMatch Compare(SessionView one, SessionView other)
    {
        var match = SessionMatcher.Compare(one, other).Match;
        SessionMatcher.Compare(other, one).Match.ShouldBe(match);
        return match;
    }

    [Fact]
    public void Two_who_see_each_other_are_in_the_same_session()
    {
        // A second of driving later, and the clock runs a little behind.
        var comparison = SessionMatcher.Compare(View("car 1"), View("car 2", moved: 0.012) with { SecondsRemaining = 598.5 });

        comparison.ShouldBe(new SessionComparison(SessionMatch.Same, SharedCars: 10, CarsWithPlaces: 10, CarsTogether: 10, SecondsApart: 1.5));
    }

    [Fact]
    public void Two_servers_on_the_same_track_are_not()
    {
        var other = new SessionView { Me = "car 11", Cars = new Dictionary<string, double?> { ["car 11"] = 0.1, ["car 12"] = 0.2 } };

        Compare(View("car 1"), other).ShouldBe(SessionMatch.NotSeen);
    }

    /// <summary>They have the same opponents, in much the same places, and still don't race each other.</summary>
    [Fact]
    public void Two_who_each_race_alone_against_the_same_computer_drivers_are_not() =>
        Compare(Without(View("car 1"), "car 2"), Without(View("car 2"), "car 1")).ShouldBe(SessionMatch.NotSeen);

    [Fact]
    public void Somebody_who_has_only_just_joined_is_not_until_both_see_it()
    {
        Compare(Without(View("car 1"), "car 2"), View("car 2")).ShouldBe(SessionMatch.NotSeen);
        Compare(View("car 1"), View("car 2")).ShouldBe(SessionMatch.Same);
    }

    /// <summary>No timing comes from somebody in a menu, so they can't say who has joined since.</summary>
    [Fact]
    public void It_is_enough_to_see_somebody_who_is_in_a_menu()
    {
        var before = Without(View("car 1", moved: 0.5), "car 2") with { IsCurrent = false, SecondsRemaining = 900 };

        Compare(before, View("car 2")).ShouldBe(SessionMatch.Same);
        Compare(before, Without(View("car 2"), "car 1")).ShouldBe(SessionMatch.NotSeen);
        Compare(before, View("car 2") with { IsCurrent = false }).ShouldBe(SessionMatch.NotSeen);
        // The one in the menu saw car 2, who has gone to another server since.
        Compare(View("car 1") with { IsCurrent = false }, Without(View("car 2"), "car 1")).ShouldBe(SessionMatch.NotSeen);
        // In a race over laps it can have been started again.
        Compare(before with { SecondsRemaining = null }, View("car 2")).ShouldBe(SessionMatch.TimeUnknown);
    }

    [Fact]
    public void A_session_that_was_started_again_is_another_one()
    {
        Compare(View("car 1") with { SecondsRemaining = 1200 }, View("car 2")).ShouldBe(SessionMatch.OtherTime);
        Compare(View("car 1") with { SecondsRemaining = null }, View("car 2", moved: 0.3)).ShouldBe(SessionMatch.OtherPlaces);
        // There can't be more time left than there was.
        Compare(View("car 1") with { SecondsRemaining = 1200 }, View("car 2") with { IsCurrent = false }).ShouldBe(SessionMatch.OtherTime);
    }

    [Fact]
    public void The_second_race_is_another_one_than_the_first()
    {
        Compare(View("car 1"), View("car 2") with { Iteration = 2 }).ShouldBe(SessionMatch.OtherIteration);
        Compare(View("car 1"), View("car 2") with { Iteration = null }).ShouldBe(SessionMatch.Same);
    }

    [Fact]
    public void A_place_just_before_the_line_is_close_to_one_just_after_it()
    {
        SessionView At(string me, double place) => new() { Me = me, Cars = new Dictionary<string, double?> { ["car 1"] = place, ["car 2"] = place } };

        Compare(At("car 1", 0.99), At("car 2", 0.01)).ShouldBe(SessionMatch.Same);
    }

    /// <summary>The connection of a few of them is bad, or the game doesn't say where they are.</summary>
    [Fact]
    public void A_few_cars_in_another_place_do_not_matter()
    {
        var view = View("car 2");
        var cars = view.Cars.ToDictionary();
        (cars["car 3"], cars["car 4"], cars["car 5"]) = (0.9, 0.9, null);

        Compare(View("car 1"), view with { Cars = cars }).ShouldBe(SessionMatch.Same);
    }

    [Fact]
    public void Somebody_who_only_watches_or_is_the_same_driver_proves_nothing()
    {
        Compare(View(null), View("car 2")).ShouldBe(SessionMatch.OnlyWatches);
        Compare(View("car 1"), View("car 1")).ShouldBe(SessionMatch.SameDriver);
    }
}
