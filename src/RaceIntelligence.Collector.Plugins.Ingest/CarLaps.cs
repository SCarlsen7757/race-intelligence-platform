using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;

namespace RaceIntelligence.Collector.Plugins.Ingest;

/// <summary>Works out the laps of one car from everything that is seen of it.</summary>
/// <param name="number">Its number among the entries.</param>
/// <param name="laps">Gets every completed lap, a moment after it ended.</param>
/// <param name="visits">Gets every time through the pit lane when it is over.</param>
internal sealed class CarLaps(int number, List<TimedLap> laps, List<PitVisit> visits)
{
    /// <summary>Further apart, and nobody knows what the car did in between.</summary>
    private const double LongestGap = 1.5;

    /// <summary>The finish and the lap that ends with it do not have to be reported at the same moment.</summary>
    private const double FinishLasts = 2;

    /// <summary>
    /// The same for the end of a lap and its times. Until then they can be missing, or still be those of the lap before.
    /// </summary>
    private const double TimesLast = 1;

    /// <summary>What two clocks that are read at almost the same time may differ by.</summary>
    private const double ClockSlack = 0.1;

    private DriverStanding? _last;
    private double _lastAt;
    private int? _completed;
    private double? _finishedAt;
    private (int Lap, double At, DateTimeOffset SeenAtUtc, bool Stopped)? _pit;

    /// <summary>The lap that ended last, for as long as its times can still come.</summary>
    private (TimedLap Lap, double? CrossedAt, double SeenAt, DateTimeOffset SeenAtUtc)? _open;

    /// <summary>When the last lap ended, if that is known.</summary>
    private double? _crossedAt;

    /// <summary>How the session has gone so far.</summary>
    public SessionEntry Entry { get; private set; } = new() { EntryNumber = number, DisplayName = string.Empty };

    /// <summary>Gives out a lap that still waits for its times. False if there is none.</summary>
    public bool Close()
    {
        if (_open is not { } open)
        {
            return false;
        }

        _crossedAt = open.CrossedAt ?? _crossedAt + open.Lap.LapTimeMs / 1000;
        laps.Add(open.Lap with
        {
            CrossedAtUtc = open.SeenAtUtc.AddSeconds(_crossedAt - open.SeenAt),
            GameSeconds = _crossedAt,
        });
        _open = null;
        return true;
    }

    /// <summary>For when its driver begins again, as another entry.</summary>
    public void Replace()
    {
        Close();
        Entry = Entry with { StartedAgain = true };
    }

    /// <summary>Takes in the next moment. <paramref name="at"/> is in seconds and never goes back.</summary>
    public void Add(double at, DateTimeOffset seenAt, DriverStanding car)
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
            CountLaps(at, seenAt, car);
            FollowPits(at, seenAt, car);
        }

        Entry = Entry with
        {
            DisplayName = car.DisplayName,
            SimDriverId = car.SimDriverId,
            IsComputer = car.IsComputer,
            CarNumber = car.CarNumber,
            SimCarId = car.SimCarId,
            SimCarClassId = car.SimCarClassId,
            SimManufacturerId = car.SimManufacturerId,
            SimLiveryId = car.SimLiveryId,
            LastSeenAtUtc = seenAt,
            Position = car.Position ?? Entry.Position,
            PositionInClass = car.PositionInClass ?? Entry.PositionInClass,
            FinishStatus = car.FinishStatus is DriverFinishStatus.Unavailable ? Entry.FinishStatus : car.FinishStatus,
        };
        _last = car;
        _lastAt = at;
    }

    private void CountLaps(double at, DateTimeOffset seenAt, DriverStanding car)
    {
        FindTimes(at, car);
        if (car.CompletedLaps is not { } completed)
        {
            return;
        }

        if (_completed is null || (completed == 0 && _completed > 0))
        {
            // Seen for the first time. Or it is the driver's own car that started again, which is always the same entry.
            _pit = null;
            _crossedAt = null;
            _completed = completed;
            Entry = Entry with
            {
                CompletedLaps = completed,
                GridPosition = completed == 0 ? car.Position : null,
                EarlierBestLapTimeMs = completed == 0 ? null : car.BestLapTime.ToMs(),
                EarlierBestSectorTimesMs = completed == 0 ? [] : car.BestSectorTimes.ToMs(),
                FirstSeenAtUtc = seenAt,
            };
            if (completed > 0)
            {
                // Nobody saw it, but its times are still there.
                _open = (WithTimes(new TimedLap { EntryNumber = number, LapNumber = completed }, car), null, at, seenAt);
            }

            return;
        }

        if (completed <= _completed)
        {
            return;
        }

        for (var missed = _completed.Value + 1; missed < completed; missed++)
        {
            laps.Add(new TimedLap { EntryNumber = number, LapNumber = missed });
            _crossedAt = null;
        }

        var lap = new TimedLap
        {
            EntryNumber = number,
            LapNumber = completed,
            Position = car.Position,
            // The flag is about the lap in progress, so this one's is from before it ended.
            IsValid = _last?.CompletedLaps == completed - 1 ? _last.CurrentLapValid : null,
        };
        _open = (WithTimes(lap, car), CrossedAt(at, car), at, seenAt);
        _completed = completed;
        Entry = Entry with { CompletedLaps = completed };
    }

    private void FindTimes(double at, DriverStanding car)
    {
        if (_open is not { } open)
        {
            return;
        }

        if (car.CompletedLaps == open.Lap.LapNumber)
        {
            _open = open with { Lap = WithTimes(open.Lap, car) };
        }

        if (at - open.SeenAt > TimesLast || (car.CompletedLaps is { } completed && completed != open.Lap.LapNumber))
        {
            Close();
        }
    }

    /// <summary>With the newest times. Those that are known are not replaced by nothing.</summary>
    private static TimedLap WithTimes(TimedLap lap, DriverStanding car)
    {
        var knowsLess = car.PreviousLapTime is null
            && (lap.LapTimeMs is not null
                || (lap.SectorTimesMs.Any(sector => sector is not null) && car.PreviousSectorTimes.All(sector => sector is null)));
        return knowsLess ? lap : lap with
        {
            LapTimeMs = car.PreviousLapTime.ToMs(),
            SectorTimesMs = car.PreviousSectorTimes.ToMs(),
        };
    }

    /// <summary>When the car crossed the line, which was between the last moment and this one. Null if they don't say.</summary>
    private double? CrossedAt(double at, DriverStanding car)
    {
        if (_last is null || at - _lastAt > LongestGap)
        {
            return null;
        }

        var byClock = at - car.CurrentLapTime?.TotalSeconds;
        if (byClock >= _lastAt - ClockSlack)
        {
            return byClock;
        }

        if (_last.TrackPositionFraction is { } before && car.TrackPositionFraction is { } after && before > 0.5 && after < 0.5)
        {
            var driven = 1 - before + after;
            return driven > 0 ? _lastAt + (1 - before) / driven * (at - _lastAt) : _lastAt;
        }

        return null;
    }

    private void FollowPits(double at, DateTimeOffset seenAt, DriverStanding car)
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
                _pit = (completed + 1, at, seenAt, false);
            }

            if (_pit is { } visit && car.PitLaneState == PitLaneState.Stopped)
            {
                _pit = visit with { Stopped = true };
            }
        }
        else if (_pit is { } visit)
        {
            visits.Add(new PitVisit
            {
                EntryNumber = number,
                EnteredAtUtc = visit.SeenAtUtc,
                InLap = visit.Lap,
                OutLap = completed + 1,
                Seconds = at - visit.At,
                Stopped = visit.Stopped,
            });
            _pit = null;
        }
    }
}
