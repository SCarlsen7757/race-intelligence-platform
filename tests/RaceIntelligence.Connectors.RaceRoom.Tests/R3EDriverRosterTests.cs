using RaceIntelligence.Connectors.RaceRoom.Interop;
using RaceIntelligence.Connectors.RaceRoom.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Connectors.RaceRoom.Tests;

/// <summary>Who drives a car: the player at this computer, another player or a computer driver.</summary>
public sealed class R3EDriverRosterTests
{
    private const int Me = 4242;
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);
    private static readonly DateTimeOffset Start = new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);

    private readonly R3EDriverRoster _roster = new(Me.ToString(), Wait);

    private static R3EDriverData Car(string name, int slot, int userId = -1, int livery = 7)
    {
        var car = new R3EDriverDataBuilder().WithName(name).WithSlotId(slot).WithUserId(userId).Build();
        car.DriverInfo.LiveryId = livery;
        return car;
    }

    /// <summary>The player is in slot 1. What a car is after so many seconds, as text.</summary>
    private string[] Decide(double seconds, params R3EDriverData[] cars)
    {
        var raw = new R3ESharedRawBuilder().WithPlayerName("Me").Configure((ref R3ESharedRaw raw) => raw.VehicleInfo.SlotId = 1).Build();
        return
        [
            .. _roster.Decide(cars, in raw, isOwnCar: true, Start.AddSeconds(seconds)).Select(driver => driver is { } known
                ? $"{(known.IsOwn ? "own " : "")}{(known.IsComputer ? "computer " : "")}{known.SimDriverId}"
                : "left out"),
        ];
    }

    [Fact]
    public void An_id_makes_a_player_at_once_and_none_makes_a_computer_driver_after_a_while()
    {
        R3EDriverData[] cars = [Car("Me", 1, Me), Car("Anna", 2, 77), Car("Kim", 3), Car("Lee", 4, userId: 0)];

        Decide(0, cars).ShouldBe(["own 4242", "77", "left out", "left out"]);
        _roster.Waiting.ShouldBe(2);
        Decide(4.9, cars).ShouldBe(["own 4242", "77", "left out", "left out"]);
        Decide(5, cars).ShouldBe(["own 4242", "77", "computer ai:Kim:7", "computer ai:Lee:7"]);
        _roster.Waiting.ShouldBe(0);
        _roster.Counts.ShouldBe(new R3EDriverCounts(Cars: 4, Players: 2, Computers: 2, LeftOut: 0));
    }

    /// <summary>The block then has the slot and the name of the computer driver, who has no id to tell them apart by.</summary>
    [Fact]
    public void A_computer_driver_who_is_watched_is_not_the_player()
    {
        R3EDriverData[] cars = [Car("Me", 1, Me), Car("Kim", 3)];
        Decide(0, cars);
        var watching = new R3ESharedRawBuilder().Watching(3, "Kim", userId: null, completedLaps: 2).Build();

        var drivers = _roster.Decide(cars, in watching, isOwnCar: false, Start.AddSeconds(5));

        drivers.Select(driver => driver!.Value.SimDriverId).ShouldBe(["4242", "ai:Kim:7"]);
        drivers.Select(driver => driver!.Value.IsOwn).ShouldBe([true, false]);
    }

    /// <summary>A block that is read just as the player goes to watch can still say that it is theirs, with the other's slot and name.</summary>
    [Fact]
    public void Half_a_block_does_not_make_the_watched_car_the_players()
    {
        R3EDriverData[] cars = [Car("Me", 1, Me), Car("Kim", 3)];
        Decide(0, cars);
        var half = new R3ESharedRawBuilder().Watching(3, "Kim", userId: null, completedLaps: 2).Build();
        _roster.Decide(cars, in half, isOwnCar: true, Start.AddSeconds(5));

        var drivers = _roster.Decide(cars, in half, isOwnCar: false, Start.AddSeconds(5.1));

        drivers.Select(driver => driver!.Value.IsOwn).ShouldBe([true, false]);
    }

    [Fact]
    public void An_id_that_is_gone_for_a_moment_is_still_that_player()
    {
        Decide(0, Car("Me", 1, Me), Car("Anna", 2, 77));

        Decide(60, Car("Me", 1, -1), Car("Anna", 2)).ShouldBe(["own 4242", "77"]);
    }

    [Fact]
    public void A_slot_that_is_given_to_somebody_else_starts_over()
    {
        Decide(0, Car("Anna", 2, 77));

        Decide(60, Car("Kim", 2)).ShouldBe(["left out"]);
        Decide(65, Car("Kim", 2)).ShouldBe(["computer ai:Kim:7"]);
        Decide(70, Car("Bo", 2, 88)).ShouldBe(["88"]);
    }

    [Fact]
    public void Somebody_whose_id_comes_late_is_a_player_from_then_on()
    {
        Decide(0, Car("Anna", 2));
        Decide(5, Car("Anna", 2)).ShouldBe(["computer ai:Anna:7"]);
        _roster.LatePlayers.ShouldBe(0);

        Decide(6, Car("Anna", 2, 77)).ShouldBe(["77"]);
        Decide(7, Car("Anna", 2)).ShouldBe(["77"]);
        Decide(8, Car("Anna", 2, 77)).ShouldBe(["77"]);
        _roster.LatePlayers.ShouldBe(1);
    }

    /// <summary>Everybody in a race has to get the same ids, and not everybody sees the cars in the same order.</summary>
    [Fact]
    public void Two_computer_drivers_with_one_name_are_told_apart_by_their_livery()
    {
        Decide(0, Car("Kim", 2, livery: 7), Car("Kim", 3, livery: 8));

        Decide(5, Car("Kim", 2, livery: 7), Car("Kim", 3, livery: 8)).ShouldBe(["computer ai:Kim:7", "computer ai:Kim:8"]);
        Decide(6, Car("Kim", 3, livery: 8), Car("Kim", 2, livery: 7)).ShouldBe(["computer ai:Kim:8", "computer ai:Kim:7"]);
        Decide(7, Car("Kim", 2, livery: 7), Car("Kim", 3, livery: 7)).ShouldBe(["computer ai:Kim:7", "left out"]);
    }

    [Fact]
    public void Who_cannot_be_told_apart_or_has_no_name_is_left_out()
    {
        R3EDriverData[] cars = [Car("Anna", 2, 77), Car("Bo", 3, 77), Car("", 4), Car("", 5, 99)];
        Decide(0, cars);

        Decide(5, cars).ShouldBe(["77", "left out", "left out", "99"]);
        _roster.Counts.LeftOut.ShouldBe(2);
    }

    [Theory]
    // Its id, or its slot and name.
    [InlineData(Me, 9, "Another name", true)]
    [InlineData(-1, 1, "Me", true)]
    [InlineData(-1, 1, "Kim", false)]
    [InlineData(-1, 2, "Me", false)]
    [InlineData(77, 1, "Me", false)]
    public void The_own_car_is_found_from_the_start(int userId, int slot, string name, bool own) =>
        Decide(0, Car("Anna", 5, 88), Car(name, slot, userId))[1].ShouldBe(own ? "own 4242" : userId > 0 ? "77" : "left out");

    /// <summary>The game can still have the player's id on a car that was theirs.</summary>
    [Fact]
    public void Of_two_cars_with_the_players_id_the_one_in_their_slot_is_theirs()
    {
        Decide(0, Car("Me", 8, Me), Car("Me", 1, Me)).ShouldBe(["left out", "own 4242"]);
        Decide(1, Car("Me", 1, Me), Car("Me", 8, Me)).ShouldBe(["own 4242", "left out"]);
        Decide(2, Car("Me", 8, Me), Car("Me", 1)).ShouldBe(["left out", "own 4242"]);
        Decide(60, Car("Me", 1), Car("Me", 8)).ShouldBe(["own 4242", "left out"]);
    }

    /// <summary>Whichever of the two comes first in the field.</summary>
    [Fact]
    public void An_id_that_is_gone_belongs_to_the_slot_where_the_player_was_last()
    {
        Decide(0, Car("Anna", 2, 77));
        Decide(1, Car("Anna", 2), Car("Anna", 3, 77)).ShouldBe(["left out", "77"]);

        Decide(2, Car("Anna", 2), Car("Anna", 3)).ShouldBe(["left out", "77"]);
        Decide(3, Car("Anna", 3), Car("Anna", 2)).ShouldBe(["77", "left out"]);
    }
}
