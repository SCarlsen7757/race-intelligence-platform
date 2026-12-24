using RaceIntelligence.Core.Games;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.RaceRoom.Telemetry;

namespace RaceIntelligence.Replay.RaceRoom.Playback;

/// <summary>What is read of one recording before it plays.</summary>
internal sealed record StoredTelemetry
{
    public required StoredRecording Recording { get; init; }
    public required IReadOnlyList<LapInfo> Laps { get; init; }
    public required IReadOnlyList<OperatingWindow> Windows { get; init; }

    /// <summary>When the first sample was taken, in the time of the session.</summary>
    public required DateTimeOffset First { get; init; }
    public required DateTimeOffset Last { get; init; }
}

/// <summary>
/// The telemetry of one driver, played from its beginning to its end. It was stored with the time of the driver's
/// computer. Here it all goes by the time of the session.
/// </summary>
internal sealed class Recording
{
    private readonly StoredTelemetry _stored;
    private readonly AheadReader<RaceRoomTelemetrySample> _samples;
    private readonly OwnCar _ownCar;
    private readonly TimeSpan _clockAhead;
    private RaceRoomTelemetrySample? _played;

    /// <param name="session">What was recorded.</param>
    /// <param name="stored">What this driver recorded of it.</param>
    /// <param name="samples">As they were stored.</param>
    /// <param name="name">What the driver is called in the timing.</param>
    /// <param name="slot">The driver's car in the timing.</param>
    public Recording(
        StoredSession session, StoredTelemetry stored, AheadReader<RaceRoomTelemetrySample> samples, string name, int slot)
    {
        var recording = stored.Recording;
        _stored = stored;
        _samples = samples;
        _clockAhead = recording.ClockAhead;
        _ownCar = new OwnCar(recording.RecordingId, name, slot, stored.Laps);
        Session = new SessionInfo
        {
            RecordingId = recording.RecordingId,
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
            StartedAtUtc = recording.StartedAtUtc,
            PlayerName = name,
            // Account ids are not stored, so the entry says which row the telemetry belongs to.
            SimSlotId = slot,
            Details = recording.Details,
        };
    }

    public SessionInfo Session { get; }

    public DateTimeOffset First => _stored.First;

    /// <summary>The next moment that a sample was taken. Null at the end.</summary>
    public DateTimeOffset? NextTime => _samples.NextTime - _clockAhead;

    /// <summary>Whether the driver was recording at this time.</summary>
    public bool Lasts(DateTimeOffset time) => time >= _stored.First && time <= _stored.Last;

    public ValueTask MoveToAsync(DateTimeOffset time, CancellationToken ct) => 
        _samples.MoveToAsync(time + _clockAhead, ct);

    /// <summary>The newest telemetry, or null when it has been given already.</summary>
    public RaceRoomReading? TakeReading(SessionClock? clock)
    {
        if (_samples.Current is not { } sample || ReferenceEquals(sample, _played))
        {
            return null;
        }

        var otherTyres = _played?.TyreSubtypeFront != sample.TyreSubtypeFront || _played?.TyreSubtypeRear != sample.TyreSubtypeRear;
        var windows = _played is null || otherTyres ? WindowsFor(sample) : null;
        _played = sample;
        _ownCar.Follow(sample);
        return new RaceRoomReading(sample with { Timestamp = sample.Timestamp - _clockAhead }, windows) { Clock = clock };
    }

    /// <summary>The driver's own car alone, for when the timing is not known.</summary>
    public SessionStandings? OwnCarAt(DateTimeOffset time) => _ownCar.At(time);

    private List<OperatingWindow> WindowsFor(RaceRoomTelemetrySample sample) =>
    [
        .. _stored.Windows.Where(window => window.Compound ==
            (window.Corner is Corner.FrontLeft or Corner.FrontRight ? sample.TyreSubtypeFront : sample.TyreSubtypeRear)),
    ];
}
