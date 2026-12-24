namespace RaceIntelligence.Replay.RaceRoom.Playback;

/// <summary>One replay, as those who watch it see it.</summary>
internal sealed class RunningReplay(
    Guid recordingId, Playhead playhead, DateTimeOffset first, DateTimeOffset last, TimeProvider clock)
{
    private long _lastWatched = clock.GetUtcNow().UtcTicks;
    private volatile ReplayState _outcome;

    /// <summary>Also the id of its room in the hub.</summary>
    public Guid Id { get; } = Guid.NewGuid();
    public Guid RecordingId { get; } = recordingId;
    public Playhead Playhead { get; } = playhead;
    public Task Running { get; set; } = Task.CompletedTask;
    public DateTimeOffset EndedAt { get; private set; }
    public bool IsPlaying => _outcome is ReplayState.Playing;

    /// <summary>When a page last asked about it. Without anybody asking, it stops.</summary>
    public DateTimeOffset LastWatched => new(Interlocked.Read(ref _lastWatched), TimeSpan.Zero);

    public void Watched() => Interlocked.Exchange(ref _lastWatched, clock.GetUtcNow().UtcTicks);

    public void End(bool failed)
    {
        EndedAt = clock.GetUtcNow();
        _outcome = failed ? ReplayState.Failed : ReplayState.Ended;
    }

    public ReplayStatus Status() => new(
        Id,
        RecordingId,
        IsPlaying && Playhead.Paused ? ReplayState.Paused : _outcome,
        Playhead.Speed,
        Math.Round((Playhead.Position - first).TotalSeconds, 1),
        Math.Round((last - first).TotalSeconds, 1));
}

internal enum ReplayState
{
    Playing,
    Paused,
    Ended,
    Failed,
}

/// <param name="ReplayId">Its room in the live view is "replay-" and this without dashes.</param>
/// <param name="RecordingId">The stored session.</param>
/// <param name="State">Whether it goes on.</param>
/// <param name="Speed">1, 2 or 4 times as fast as it was driven.</param>
/// <param name="PositionSeconds">Since the beginning of the recording.</param>
/// <param name="DurationSeconds">The whole recording.</param>
internal sealed record ReplayStatus(
    Guid ReplayId, Guid RecordingId, ReplayState State, int Speed, double PositionSeconds, double DurationSeconds);
