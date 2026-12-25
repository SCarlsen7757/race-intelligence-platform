using RaceIntelligence.Core.Sessions;
using RaceIntelligence.RaceRoom.Telemetry;

namespace RaceIntelligence.Replay.RaceRoom.Playback;

/// <summary>
/// The timing of the driver's own car, worked out from its telemetry and lap times. For sessions that were
/// recorded before the timing of everybody was saved. The rest of the field is not known, so it is not there.
/// </summary>
internal sealed class OwnCar(Guid recordingId, string name, string driver, IReadOnlyList<LapInfo> laps)
{
    private readonly Dictionary<int, LapInfo> _laps = laps.ToDictionary(lap => lap.LapNumber);
    private RaceRoomTelemetrySample? _last;

    /// <summary>The game's clock at the start of the lap. Null when that was not seen.</summary>
    private double? _lapStartedAt;

    /// <summary>Call it with every sample that is played, since it notes when each lap begins.</summary>
    public void Follow(RaceRoomTelemetrySample sample)
    {
        if (_last is { } last && sample.LapNumber != last.LapNumber)
        {
            _lapStartedAt = sample.LapNumber == last.LapNumber + 1 ? sample.SimulationTime : null;
        }

        _last = sample;
    }

    public SessionStandings? At(DateTimeOffset time)
    {
        if (_last is not { } sample)
        {
            return null;
        }

        var pitLane = sample.PitState is >= (short)PitLaneState.OnTrack and <= (short)PitLaneState.Exiting
            ? (PitLaneState)sample.PitState.Value
            : PitLaneState.Unavailable;
        return new SessionStandings
        {
            RecordingId = recordingId,
            CapturedAtUtc = time,
            SimulationTime = sample.SimulationTime,
            Drivers =
            [
                new DriverStanding
                {
                    SimDriverId = driver,
                    DisplayName = name,
                    Position = sample.Position,
                    CompletedLaps = sample.LapNumber - 1,
                    TrackPositionFraction = sample.TrackPositionFraction,
                    Sector = sample.Sector,
                    CurrentLapTime = _lapStartedAt is { } start ? TimeSpan.FromSeconds(sample.SimulationTime - start) : null,
                    PreviousLapTime = _laps.GetValueOrDefault(sample.LapNumber - 1)?.LapTime,
                    BestLapTime = _laps.Values
                        .Where(lap => lap.LapNumber < sample.LapNumber && lap.IsValid)
                        .Min(lap => lap.LapTime),
                    // Stored for the lap as a whole, so the replay knows it from the start of the lap.
                    CurrentLapValid = _laps.GetValueOrDefault(sample.LapNumber)?.IsValid,
                    PitLaneState = pitLane,
                    InPitLane = pitLane is PitLaneState.Unavailable ? null : pitLane >= PitLaneState.Entering,
                    PitStopCount = sample.PitStopsPerformed,
                },
            ],
        };
    }
}
