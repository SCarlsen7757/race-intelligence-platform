using RaceIntelligence.Connectors.RaceRoom.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Connectors.RaceRoom.Tests;

/// <summary>The time of the game, which it doesn't give while another car is watched.</summary>
public sealed class R3EGameClockTests
{
    private readonly R3EGameClock _clock = new();
    private DateTimeOffset _now = DateTimeOffset.UnixEpoch;

    private double? After(double seconds, double? gameTime, bool isGoingOn = true, bool hasMoved = true)
    {
        _now += TimeSpan.FromSeconds(seconds);
        var raw = new R3ESharedRawBuilder().WithTicks(gameTime is null ? 0 : 1).WithSimulationTime(gameTime ?? 0).Build();
        _clock.MoveTo(in raw, isGoingOn, _now);
        if (isGoingOn)
        {
            _clock.Look(hasMoved);
        }

        return _clock.Seconds;
    }

    [Fact]
    public void It_goes_on_from_the_last_time_until_the_game_gives_one_again()
    {
        After(0, gameTime: null).ShouldBeNull();
        After(5, gameTime: 700).ShouldBe(700);
        After(0.5, gameTime: null).ShouldBe(700.5);
        After(2, gameTime: null).ShouldBe(702.5, "the collector was held up, and the race wasn't.");
        After(1, gameTime: 703.4).ShouldBe(703.4);
    }

    [Fact]
    public void It_stands_still_in_a_pause_and_in_a_replay()
    {
        After(0, gameTime: 700);
        After(1, gameTime: null, isGoingOn: false).ShouldBe(700);
        After(60, gameTime: 20, isGoingOn: false).ShouldBe(700);
        // The collector was held up for these two seconds, and most of them were still the pause.
        After(2, gameTime: null)!.Value.ShouldBeInRange(700.01, 700.05, "the cars have moved, so the time has too.");
        After(1, gameTime: null)!.Value.ShouldBeInRange(701.01, 701.05);
    }

    [Fact]
    public void It_stands_still_while_the_game_hangs()
    {
        After(0, gameTime: 700);
        After(1, gameTime: null).ShouldBe(701);
        After(1, gameTime: null, hasMoved: false).ShouldBe(701);
        After(1, gameTime: null, hasMoved: false).ShouldBe(701);
        After(0.5, gameTime: null).ShouldBe(701.5);
        After(1, gameTime: null).ShouldBe(702.5);
    }

    /// <summary>The cars are read less often than the block.</summary>
    [Fact]
    public void Time_without_a_look_counts_at_the_next()
    {
        After(0, gameTime: 700);
        var raw = new R3ESharedRawBuilder().WithTicks(0).Build();
        _clock.MoveTo(in raw, isGoingOn: true, _now += TimeSpan.FromSeconds(1));
        _clock.Seconds.ShouldBe(700);

        After(1, gameTime: null).ShouldBe(702);
    }
}
