namespace RaceIntelligence.Simulator.RaceRoom;

/// <param name="AfterLap">The car comes in at the end of this lap.</param>
/// <param name="Litres">What it takes on.</param>
/// <param name="Seconds">How long it stands still.</param>
internal sealed record PitStop(int AfterLap, double Litres, double Seconds);

/// <param name="Fuel">Litres at the start.</param>
internal sealed record Strategy(double Fuel, IReadOnlyList<PitStop> Stops)
{
    // Slower than the ideal lap, because nobody drives that.
    private const double UsualPace = 0.97;

    /// <summary>One stop, or as many as the tank needs. None in a race of one lap.</summary>
    /// <param name="share">When the stop is, as a share of the race. Several are spread over it.</param>
    /// <param name="extra">Stops that are not needed, for fresh tyres.</param>
    /// <param name="service">Seconds that a stop takes besides filling up.</param>
    public static Strategy For(Circuit circuit, double seconds, CarModel model, double share, int extra, Func<int, double> service)
    {
        var ideal = circuit.IdealLapOf(model);
        var laps = LapsIn(seconds, ideal);
        var tank = Math.Max(1, (int)(model.Tank / ideal.LitresPerLap) - 2);
        var count = Math.Min(laps - 1, Math.Max(1, (laps + tank - 1) / tank - 1) + extra);
        if (count == 0)
        {
            return new Strategy(2.5 * ideal.LitresPerLap, []);
        }

        var ends = new List<int>();
        for (var stop = 0; stop < count; stop++)
        {
            var last = stop == 0 ? 0 : ends[^1];
            var wanted = count == 1 ? laps * share : laps * (stop + 1 + (share - 0.5)) / (count + 1);
            // Not before the rest fits in the tanks that are left, and not after this one is empty.
            var earliest = Math.Max(last + 1, laps - tank * (count - stop));
            ends.Add(Math.Clamp((int)Math.Round(wanted), earliest, Math.Max(earliest, Math.Min(last + tank, laps - count + stop))));
        }

        return new Strategy(
            Math.Min(model.Tank, (ends[0] + 1.5) * ideal.LitresPerLap),
            [
                .. ends.Select((end, stop) =>
                {
                    var litres = ((stop + 1 < ends.Count ? ends[stop + 1] : laps + 1) - end) * ideal.LitresPerLap;
                    return new PitStop(end, litres, service(stop) + litres * 0.12);
                }),
            ]);
    }

    private static int LapsIn(double seconds, IdealLap ideal) => (int)(seconds * UsualPace / ideal.Seconds) + 1;
}
