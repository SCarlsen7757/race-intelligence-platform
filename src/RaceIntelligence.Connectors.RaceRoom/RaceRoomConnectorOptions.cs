namespace RaceIntelligence.Connectors.RaceRoom;

/// <summary>The settings of <see cref="RaceRoomTelemetrySource"/>.</summary>
public sealed record RaceRoomConnectorOptions
{
    /// <summary>How often the shared memory is read.</summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(1.0 / 60.0);

    /// <summary>How long to wait before looking for the game again.</summary>
    public TimeSpan ReconnectDelay { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// How long the tick counter may stand still while driving before the game counts as gone. The shared memory outlives the game.
    /// Must be longer than a stall from loading or alt-tab.
    /// </summary>
    public TimeSpan StaleFrameTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How long a waiting session may go without anything moving before it ends. Time in which the race goes on without the player
    /// doesn't count.
    /// </summary>
    public TimeSpan MaxSuspendDuration { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// How long the session must stay the same before it starts, as the game shows the next one while it loads.
    /// <see cref="TimeSpan.Zero"/> skips the wait.
    /// </summary>
    public TimeSpan SessionStartDebounce { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// How long a car without an id is left out before it counts as a computer driver. Also how long the player can lack an id before
    /// the log says so.
    /// </summary>
    public TimeSpan DriverIdWait { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How often the timing of all cars is sent. <see cref="TimeSpan.Zero"/> is every time, and
    /// <see cref="Timeout.InfiniteTimeSpan"/> never.
    /// </summary>
    public TimeSpan StandingsInterval { get; init; } = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// How often a reading has the normal ranges of tyres and brakes, which only change with the tyres.
    /// <see cref="TimeSpan.Zero"/> is every time.
    /// </summary>
    public TimeSpan OperatingWindowInterval { get; init; } = TimeSpan.FromSeconds(1);
}
