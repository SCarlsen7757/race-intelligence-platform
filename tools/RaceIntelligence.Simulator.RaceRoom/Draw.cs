namespace RaceIntelligence.Simulator.RaceRoom;

/// <summary>What a random number is for. Each has its own, so a new one leaves all others as they were.</summary>
internal enum Purpose
{
    Pace,
    GridPlace,
    StopLap,
    StopSeconds,
    ExtraStop,
    Retirement,
    LostConnection,
    Penalty,
    When,
    HowLong,
    Corner,
    Skill,
    Spread,
    Form,
    Mistakes,
    Mistake,
    MistakeKind,
    MistakeSize,
    Sampling,
    Pedal,
    PedalSeconds,
    Bump,
    Pass,
    RunLaps,
    RunPause,
    Delay,
    Moment,
    Clock,
}

/// <summary>
/// The random numbers of one race. The same question always has the same answer, in any order, so the
/// same seed gives the same race whoever looks at it.
/// </summary>
/// <param name="Part">0 is the race. Practice and qualifying are other numbers, so that nobody makes the same mistakes in them.</param>
internal readonly record struct Draw(int Seed, int Part = 0)
{
    /// <summary>From 0 up to 1.</summary>
    public double At(Purpose purpose, int car, int lap = 0, int corner = 0)
    {
        var mixed = Mix((uint)Seed | (ulong)Part << 32);
        mixed = Mix(mixed ^ (uint)purpose);
        mixed = Mix(mixed ^ (uint)car);
        mixed = Mix(mixed ^ (uint)lap);
        mixed = Mix(mixed ^ (uint)corner);
        return (mixed >> 11) * (1.0 / (1UL << 53));
    }

    public double Between(double from, double to, Purpose purpose, int car, int lap = 0) =>
        from + (to - from) * At(purpose, car, lap);

    /// <summary>Around 0, mostly between -1 and 1, and never beyond 2.5.</summary>
    public double Normal(Purpose purpose, int car, int lap = 0, int corner = 0)
    {
        var size = Math.Sqrt(-2 * Math.Log(1 - At(purpose, car, lap, corner)));
        return Math.Clamp(size * Math.Cos(2 * Math.PI * At(purpose, car, lap, corner + 100_000)), -2.5, 2.5);
    }

    // SplitMix64.
    private static ulong Mix(ulong value)
    {
        unchecked
        {
            value += 0x9E3779B97F4A7C15;
            value = (value ^ value >> 30) * 0xBF58476D1CE4E5B9;
            value = (value ^ value >> 27) * 0x94D049BB133111EB;
            return value ^ value >> 31;
        }
    }
}
