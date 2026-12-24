namespace RaceIntelligence.Replay.RaceRoom.Playback;

/// <summary>
/// Where in the recording the replay is. The player moves it, and anyone who watches can pause it or
/// change its speed.
/// </summary>
internal sealed class Playhead(DateTimeOffset start, TimeProvider clock)
{
    /// <summary>The most. Faster, and one lost message would leave a hole in a lap.</summary>
    public const int MaxSpeed = 4;

    /// <summary>
    /// After a longer standstill, such as a slow database, the replay goes on from where it was. It
    /// would otherwise jump and leave out what happened.
    /// </summary>
    private static readonly TimeSpan LongestStep = TimeSpan.FromMilliseconds(100);

    private long _last = clock.GetTimestamp();

    /// <summary>Ticks, because requests read it while the player moves it.</summary>
    private long _position = start.UtcTicks;
    private volatile bool _paused;
    private volatile int _speed = 1;

    public DateTimeOffset Position => new(Volatile.Read(ref _position), TimeSpan.Zero);

    public bool Paused
    {
        get => _paused;
        set => _paused = value;
    }

    public int Speed
    {
        get => _speed;
        set => _speed = value is 1 or 2 or MaxSpeed
            ? value
            : throw new ArgumentOutOfRangeException(nameof(value), value, "The speed is 1, 2 or 4.");
    }

    public void Advance()
    {
        var now = clock.GetTimestamp();
        var passed = clock.GetElapsedTime(_last, now);
        _last = now;
        if (!Paused)
        {
            SkipTo(Position + (passed < LongestStep ? passed : LongestStep) * Speed);
        }
    }

    public void SkipTo(DateTimeOffset time) => Volatile.Write(ref _position, time.UtcTicks);
}
