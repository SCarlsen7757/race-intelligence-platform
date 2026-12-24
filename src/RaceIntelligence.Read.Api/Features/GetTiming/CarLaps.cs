using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;

namespace RaceIntelligence.Read.Api.Features.GetTiming;

/// <summary>Works out the laps of one car from everything that was saved of it.</summary>
internal sealed class CarLaps
{
    /// <summary>Further apart, and nobody knows what the car did in between.</summary>
    private const double LongestGap = 1.5;

    /// <summary>The finish and the lap that ends with it do not have to be reported at the same moment.</summary>
    private const double FinishLasts = 2;

    /// <summary>What two clocks that are read at almost the same time may differ by.</summary>
    private const double ClockSlack = 0.1;

    private readonly List<LapTiming> _laps = [];
    private readonly List<PitVisit> _pitVisits = [];
    private TimingCar? _last;
    private double _lastAt;
    private int? _completed;
    private int? _gridPosition;
    private double? _finishedAt;
    private (int Lap, double At, bool Stopped)? _pit;

    /// <summary>Takes in the next moment. <paramref name="at"/> never goes back.</summary>
    public void Add(double at, TimingCar car)
    {
        _finishedAt = car.FinishStatus switch
        {
            // Another start.
            DriverFinishStatus.None => null,
            DriverFinishStatus.Unavailable => _finishedAt,
            _ => _finishedAt ?? at,
        };

        // What it does after the flag is not part of the race.
        if (_finishedAt is not { } finished || at - finished <= FinishLasts)
        {
            CountLaps(at, car);
            FollowPits(at, car);
        }

        _last = car with
        {
            Position = car.Position ?? _last?.Position,
            PositionInClass = car.PositionInClass ?? _last?.PositionInClass,
            FinishStatus = car.FinishStatus is DriverFinishStatus.Unavailable && _last is not null ? _last.FinishStatus : car.FinishStatus,
        };
        _lastAt = at;
    }

    public CarTiming ToResponse(TimingEntry entry) => new(
        entry.EntryNumber,
        entry.IsLocal,
        entry.DisplayName,
        entry.CarNumber,
        entry.SimCarId,
        entry.SimCarClassId,
        _last?.Position,
        _last?.PositionInClass,
        _gridPosition,
        _completed,
        _last?.FinishStatus ?? DriverFinishStatus.Unavailable,
        _laps,
        _pitVisits);

    private void CountLaps(double at, TimingCar car)
    {
        if (car.CompletedLaps is not { } completed)
        {
            return;
        }

        if (_completed is null || (completed == 0 && _completed > 0))
        {
            // Seen for the first time, or started again.
            _laps.Clear();
            _pitVisits.Clear();
            _pit = null;
            _completed = completed;
            _gridPosition = completed == 0 ? car.Position : null;
            return;
        }

        if (completed <= _completed)
        {
            return;
        }

        for (var missed = _completed.Value + 1; missed < completed; missed++)
        {
            _laps.Add(new LapTiming(missed, null, null, null, [], null));
        }

        _laps.Add(new LapTiming(
            completed,
            CrossedAt(at, car),
            car.Position,
            car.PreviousLapTimeMs,
            car.PreviousSectorTimesMs,
            // The flag is about the lap in progress, so this one's is from before it ended.
            _last?.CompletedLaps == completed - 1 ? _last.CurrentLapValid : null));
        _completed = completed;
    }

    /// <summary>When the car crossed the line, which was between the last moment and this one.</summary>
    private double? CrossedAt(double at, TimingCar car)
    {
        if (_last is null || at - _lastAt > LongestGap)
        {
            return null;
        }

        var byClock = at - car.CurrentLapTimeMs / 1000;
        if (byClock >= _lastAt - ClockSlack)
        {
            return byClock;
        }

        if (_last.TrackPositionFraction is { } before && car.TrackPositionFraction is { } after && before > 0.5 && after < 0.5)
        {
            var driven = 1 - before + after;
            return driven > 0 ? _lastAt + (1 - before) / driven * (at - _lastAt) : _lastAt;
        }

        return _laps.LastOrDefault()?.CrossedAt + car.PreviousLapTimeMs / 1000;
    }

    private void FollowPits(double at, TimingCar car)
    {
        if (car.InPitLane is not { } inPit || _completed is not { } completed || at - _lastAt > LongestGap)
        {
            _pit = null;
            return;
        }

        if (inPit)
        {
            if (_last?.InPitLane == false)
            {
                _pit = (completed + 1, at, false);
            }

            if (_pit is { } visit && car.PitLaneState == PitLaneState.Stopped)
            {
                _pit = visit with { Stopped = true };
            }
        }
        else if (_pit is { } visit)
        {
            _pitVisits.Add(new PitVisit(visit.Lap, completed + 1, at - visit.At, visit.Stopped));
            _pit = null;
        }
    }
}
