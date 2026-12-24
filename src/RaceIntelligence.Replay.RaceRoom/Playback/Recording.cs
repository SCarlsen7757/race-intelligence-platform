using RaceIntelligence.Core.Games;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.RaceRoom.Telemetry;

namespace RaceIntelligence.Replay.RaceRoom.Playback;

/// <summary>What is read of a session before it plays.</summary>
internal sealed record RecordedSession
{
    public required StoredRecording Session { get; init; }
    public required IReadOnlyList<LapInfo> Laps { get; init; }

    /// <summary>Everybody in the timing. Empty when only the driver's own car was saved.</summary>
    public required IReadOnlyList<TimedCar> Cars { get; init; }
    public required IReadOnlyList<OperatingWindow> Windows { get; init; }
}

/// <summary>A stored session, played from its beginning to its end.</summary>
internal sealed class Recording
{
    /// <summary>Without timing for this long, only the driver's own car is known.</summary>
    private static readonly TimeSpan TimingLasts = TimeSpan.FromSeconds(3);

    private readonly RecordedSession _recorded;
    private readonly AheadReader<RaceRoomTelemetrySample> _samples;
    private readonly AheadReader<TimingSnapshot> _timing;
    private readonly Dictionary<int, CarHistory> _cars;
    private readonly OwnCar _ownCar;
    private readonly bool _extraLap;
    private RaceRoomTelemetrySample? _played;

    public Recording(
        RecordedSession recorded,
        AheadReader<RaceRoomTelemetrySample> samples,
        AheadReader<TimingSnapshot> timing)
    {
        var session = recorded.Session;
        var name = session.PlayerName ?? session.DriverName ?? "Driver";
        var entries = recorded.Cars.Select(car => car.Entry).ToList();
        var own = entries.Find(entry => entry.EntryNumber == session.EntryNumber);
        // When the driver is not in the timing, their telemetry must not end up with somebody who is.
        var slot = own?.EntryNumber ?? entries.Select(entry => entry.EntryNumber + 1).DefaultIfEmpty().Max();
        _recorded = recorded;
        _samples = samples;
        _timing = timing;
        _cars = recorded.Cars.ToDictionary(car => car.Entry.EntryNumber, car => new CarHistory(car));
        _ownCar = new OwnCar(session.RecordingId, own?.DisplayName ?? name, slot, recorded.Laps);
        _extraLap = RaceRoomDetails.FromJson<RaceRoomSessionDetails>(session.Details)?.SessionLengthFormat == 2;
        Session = new SessionInfo
        {
            RecordingId = session.RecordingId,
            GameVersion = new GameVersionIdentity
            {
                Game = RaceRoomGame.Identity,
                ApiVersionMajor = 0,
                ApiVersionMinor = 0,
                ConnectorVersion = "replay",
            },
            Capabilities = RaceRoomGame.Capabilities,
            TrackName = session.TrackName ?? string.Empty,
            LayoutName = session.LayoutName ?? string.Empty,
            LayoutLengthMeters = (float?)session.LayoutLengthMeters,
            SessionType = session.SessionType,
            StartedAtUtc = session.StartedAtUtc,
            PlayerName = own?.DisplayName ?? name,
            // Account ids are not stored, so the entry says which row the telemetry belongs to.
            SimSlotId = slot,
            Details = session.Details,
        };
    }

    public SessionInfo Session { get; }

    /// <summary>The next moment that something was recorded. Null at the end.</summary>
    public DateTimeOffset? NextTime => (_samples.NextTime, _timing.NextTime) switch
    {
        ({ } sample, { } timing) => sample < timing ? sample : timing,
        var (sample, timing) => sample ?? timing,
    };

    public async ValueTask MoveToAsync(DateTimeOffset time, CancellationToken ct)
    {
        await _samples.MoveToAsync(time, ct).ConfigureAwait(false);
        await _timing.MoveToAsync(time, ct).ConfigureAwait(false);
    }

    /// <summary>The newest telemetry, or null when it has been given already.</summary>
    public RaceRoomReading? TakeReading(DateTimeOffset time)
    {
        if (_samples.Current is not { } sample || ReferenceEquals(sample, _played))
        {
            return null;
        }

        var otherTyres = _played?.TyreSubtypeFront != sample.TyreSubtypeFront || _played?.TyreSubtypeRear != sample.TyreSubtypeRear;
        var windows = _played is null || otherTyres ? WindowsFor(sample) : null;
        _played = sample;
        _ownCar.Follow(sample);
        return new RaceRoomReading(sample, windows)
        {
            Clock = _timing.Current is { SecondsRemaining: { } seconds } snapshot
                ? new SessionClock((float)Math.Max(0, seconds - (time - snapshot.CapturedAtUtc).TotalSeconds), _extraLap)
                : null,
        };
    }

    public SessionStandings? StandingsAt(DateTimeOffset time) =>
        _timing.Current is { } snapshot && time - snapshot.CapturedAtUtc <= TimingLasts
            ? StoredTiming.At(_recorded.Session.RecordingId, _cars, snapshot, _timing.Next, time)
            : _ownCar.At(time);

    private List<OperatingWindow> WindowsFor(RaceRoomTelemetrySample sample) =>
    [
        .. _recorded.Windows.Where(window => window.Compound ==
            (window.Corner is Corner.FrontLeft or Corner.FrontRight ? sample.TyreSubtypeFront : sample.TyreSubtypeRear)),
    ];
}
