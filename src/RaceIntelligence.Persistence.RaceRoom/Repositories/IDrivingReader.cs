namespace RaceIntelligence.Persistence.RaceRoom.Repositories;

/// <summary>Counts what a driver did, which is far less to send than the samples it is counted from.</summary>
public interface IDrivingReader
{
    /// <summary>The use of the pedals and gears on every lap with telemetry, in order.</summary>
    /// <param name="recordingId">The recording to read.</param>
    /// <param name="pressed">Percent. A pedal that is pressed less is only resting under the foot.</param>
    /// <param name="full">Percent. A throttle that is pressed more is fully open.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<IReadOnlyList<LapDriving>> ListPedalsAndGearsAsync(Guid recordingId, double pressed, double full, CancellationToken ct);
}

/// <summary>How many samples of a lap were what. They are taken evenly, so a share of them is a share of the time.</summary>
/// <param name="LapNumber">The lap.</param>
/// <param name="WithPedals">Those with a value for both pedals. The next four are some of them.</param>
/// <param name="FullThrottle">Of these, with the throttle fully open.</param>
/// <param name="Braking">With the brake pressed.</param>
/// <param name="NoPedals">With neither pressed.</param>
/// <param name="BothPedals">With both pressed.</param>
/// <param name="Gears">In each gear, from the first one. A gear change counts as the gear before it, and reverse and unknown as none.</param>
public sealed record LapDriving(
    int LapNumber,
    int WithPedals,
    int FullThrottle,
    int Braking,
    int NoPedals,
    int BothPedals,
    IReadOnlyList<int> Gears);
