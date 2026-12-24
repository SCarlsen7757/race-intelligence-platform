namespace RaceIntelligence.Simulator.RaceRoom;

internal enum Mistake
{
    None,

    /// <summary>Braked too late, which costs time.</summary>
    Late,

    /// <summary>Left the track. It hardly costs time, but the lap does not count.</summary>
    Cut,

    /// <summary>Stands beside the track for a while.</summary>
    Spin,
}

/// <param name="Loss">The share of the speed that the driver leaves in the corner.</param>
/// <param name="Seconds">How long the car stands after a spin.</param>
internal readonly record struct CornerDrive(double Loss, Mistake Mistake = Mistake.None, double Seconds = 0);

/// <summary>How somebody drives. A driver is the same person in every race, and has better and worse days.</summary>
/// <param name="Person">Tells the drivers apart.</param>
/// <param name="Pace">1 is as fast as the car can go.</param>
/// <param name="Spread">How much the same corner differs from lap to lap.</param>
/// <param name="Mistakes">In a usual lap.</param>
/// <param name="Stabbing">From 0 for a foot that finds the right place on the throttle, to 1 for one that presses it on and off.</param>
internal sealed record DriverStyle(int Person, double Pace, double Spread, double Mistakes, double Stabbing)
{
    // Good and bad phases last about this long.
    private const double LapsOfAPhase = 5;

    public static DriverStyle Of(int person, double pace)
    {
        var self = new Draw(0);
        return new DriverStyle(
            person, pace,
            self.Between(0.010, 0.028, Purpose.Spread, person),
            // Most make few, and some make many.
            0.04 + 0.4 * Math.Pow(self.At(Purpose.Mistakes, person), 2),
            self.Between(0.5, 1, Purpose.Pedal, person));
    }

    /// <summary>Usually between -1.5 and 1.5, and more is better. It changes slowly.</summary>
    public double Form(Draw race, int lap)
    {
        var phase = Math.Max(0, lap) / LapsOfAPhase + race.At(Purpose.Form, Person, -1);
        var share = phase - Math.Floor(phase);
        share = share * share * (3 - 2 * share);
        return race.Normal(Purpose.Form, Person, (int)phase) * (1 - share) + race.Normal(Purpose.Form, Person, (int)phase + 1) * share;
    }

    /// <summary>What the driver makes of one corner in one lap.</summary>
    public CornerDrive Take(Draw race, int lap, int corner, int corners, int lapsOnTheseTyres)
    {
        var form = Form(race, lap);
        var usual = 0.012 + new Draw(0).Between(-0.01, 0.01, Purpose.Skill, Person, corner)
            // Everyone has one corner that always costs time, so that an analysis has something to find.
            + (corner == Person % corners ? 0.025 : 0);
        var loss = usual - 0.005 * form + Spread * race.Normal(Purpose.Corner, Person, lap, corner);
        // One mistake makes the next more likely, because both come from a bad phase.
        var chance = Mistakes / corners * Math.Exp(-form) * (1 + 0.02 * lapsOnTheseTyres) * (lap == 0 ? 2 : 1);
        if (lap < 0 || race.At(Purpose.Mistake, Person, lap, corner) >= chance)
        {
            return new CornerDrive(loss);
        }

        var size = race.At(Purpose.MistakeSize, Person, lap, corner);
        return race.At(Purpose.MistakeKind, Person, lap, corner) switch
        {
            < 0.30 => new CornerDrive(loss + 0.06 + 0.12 * size, Mistake.Late),
            < 0.95 => new CornerDrive(loss + 0.10 * size * size, Mistake.Cut),
            _ => new CornerDrive(loss + 0.10, Mistake.Spin, 3 + 7 * size),
        };
    }
}
