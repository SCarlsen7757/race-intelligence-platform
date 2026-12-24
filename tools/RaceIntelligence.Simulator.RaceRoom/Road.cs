namespace RaceIntelligence.Simulator.RaceRoom;

/// <summary>A road that is not flat, with kerbs in the corners. It is the same in every lap.</summary>
internal static class Road
{
    private static readonly Draw Surface = new(0);

    /// <summary>How far it pushes a wheel up, in metres.</summary>
    /// <param name="distance">Metres driven.</param>
    /// <param name="length">Of the lap.</param>
    /// <param name="left">The left and the right wheels don't meet the same bumps.</param>
    /// <param name="curvature">Positive turns right.</param>
    public static double BumpAt(double distance, double length, bool left, double curvature)
    {
        var metres = distance - Math.Floor(distance / length) * length;
        var lane = left ? 0 : 1;
        var bumps = 0.0034 * Noise(metres / 7, lane) + 0.0014 * Noise(metres / 2.5, lane + 2);
        // The wheels on the inside touch the kerb where the corner is tight.
        var inside = left ? -curvature : curvature;
        var kerb = Math.Clamp((inside - 0.012) / 0.01, 0, 1);
        return bumps + kerb * 0.022 * Math.Max(0, Noise(metres / 4, lane + 4));
    }

    /// <summary>Goes back and forth between -1 and 1, about once for every 2.</summary>
    public static double Wobble(double at) => Noise(at, 9);

    private static double Noise(double at, int kind)
    {
        var from = Math.Floor(at);
        var share = at - from;
        share = share * share * (3 - 2 * share);
        return Value(from) * (1 - share) + Value(from + 1) * share;

        double Value(double place) => Surface.At(Purpose.Bump, kind, (int)place) * 2 - 1;
    }
}
