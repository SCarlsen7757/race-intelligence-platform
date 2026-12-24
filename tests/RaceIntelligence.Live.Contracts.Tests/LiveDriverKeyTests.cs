using RaceIntelligence.Core.Sessions;
using Shouldly;

namespace RaceIntelligence.Live.Contracts.Tests;

public sealed class LiveDriverKeyTests
{
    private static DriverStanding Driver(string? simDriverId = null, int? slotId = null, string name = "Someone") => new()
    {
        SimDriverId = simDriverId,
        SlotId = slotId,
        DisplayName = name,
        CompletedLaps = 0,
    };

    /// <summary>
    /// The fallback keys are prefixed for a reason: they are used precisely when driver identities
    /// are missing, which is exactly when an unprefixed "7" (a slot) and "7" (an id) would collide.
    /// </summary>
    [Fact]
    public void An_identity_and_a_slot_with_the_same_number_are_different_keys()
    {
        LiveDriverKey.KeyFor(Driver(simDriverId: "7"))
            .ShouldNotBe(LiveDriverKey.KeyFor(Driver(slotId: 7)));
    }

    [Fact]
    public void Identity_is_preferred_over_slot_and_slot_over_name()
    {
        LiveDriverKey.KeyFor(Driver(simDriverId: "42", slotId: 7, name: "Kimi")).ShouldBe("id:42");
        LiveDriverKey.KeyFor(Driver(slotId: 7, name: "Kimi")).ShouldBe("slot:7");
        LiveDriverKey.KeyFor(Driver(name: "Kimi")).ShouldBe("name:Kimi");
    }

    [Fact]
    public void An_empty_identity_falls_through_to_the_next_key()
    {
        // RaceRoom reports no id for an offline slot, and the mapper turns that into null; an empty
        // string is the same absence arriving by a different route and must behave identically.
        LiveDriverKey.KeyFor(Driver(simDriverId: "", slotId: 7)).ShouldBe("slot:7");
    }
}
