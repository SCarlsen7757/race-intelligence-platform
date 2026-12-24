using RaceIntelligence.Core.Storage;

namespace RaceIntelligence.Replay.RaceRoom.Playback;

/// <summary>What the last and the best lap of a car were at any time, which a snapshot does not say.</summary>
internal sealed class CarHistory
{
    /// <summary>A car is moved evenly between two snapshots, so it can be on the line a little before it really was.</summary>
    private static readonly TimeSpan Early = TimeSpan.FromSeconds(2);

    private readonly IReadOnlyList<TimedLap> _laps;
    private readonly (float? TimeMs, float?[] SectorsMs)[] _bests;

    public CarHistory(TimedCar car)
    {
        Entry = car.Entry;
        _laps = car.Laps;
        _bests = new (float?, float?[])[car.Laps.Count + 1];
        _bests[0] = (car.Entry.EarlierBestLapTimeMs, car.Entry.EarlierBestSectorTimesMs);
        for (var i = 0; i < _laps.Count; i++)
        {
            var (lap, best) = (_laps[i], _bests[i]);
            _bests[i + 1] = lap.IsValid != false && (best.TimeMs is null || lap.LapTimeMs < best.TimeMs)
                ? (lap.LapTimeMs, lap.SectorTimesMs)
                : best;
        }
    }

    public SessionEntry Entry { get; }

    /// <summary>The last and the best lap of a car that has completed this many at this time.</summary>
    /// <remarks>
    /// Only the last laps of a driver who started again are stored. Before that they have not been driven yet, and
    /// those from before it are not known.
    /// </remarks>
    public (TimedLap? Last, float? BestMs, float?[] BestSectorsMs) After(int? completedLaps, DateTimeOffset time)
    {
        var count = _laps.TakeWhile(lap => lap.LapNumber <= completedLaps && !(lap.CrossedAtUtc > time + Early)).Count();
        var (bestMs, bestSectorsMs) = _bests[count];
        return (count == 0 ? null : _laps[count - 1], bestMs, bestSectorsMs);
    }
}
