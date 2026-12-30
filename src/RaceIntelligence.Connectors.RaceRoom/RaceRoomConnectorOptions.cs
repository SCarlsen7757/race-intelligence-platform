namespace RaceIntelligence.Connectors.RaceRoom;

/// <summary>Tuning knobs for <see cref="RaceRoomTelemetrySource"/>.</summary>
public sealed record RaceRoomConnectorOptions
{
    /// <summary>How often to poll the shared memory block while connected. Default: 60 Hz.</summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(1.0 / 60.0);

    /// <summary>
    /// How long to wait between attempts to (re)open the shared memory block while
    /// disconnected or waiting for the simulator to start.
    /// </summary>
    public TimeSpan ReconnectDelay { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// How long the simulation tick counter may stay frozen while in a session before the game is
    /// presumed to have exited (or crashed). This is the connector's only liveness signal: the
    /// shared memory section outlives the RaceRoom process, so a dead game looks exactly like a
    /// live one that stopped writing. Must comfortably exceed the longest legitimate freeze (an
    /// alt-tab/loading stall), hence a default well above a paused frame or two.
    /// </summary>
    public TimeSpan StaleFrameTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How long a suspended session may stand still (the game paused, a replay being watched, or
    /// nothing moving) before it is ended anyway. While the race goes on without the driver, in the
    /// garage or when they watch another car, it does not count.
    /// </summary>
    /// <remarks>
    /// Suspension exists so a menu visit does not fragment one session into several, so this has to
    /// comfortably exceed a realistic pause — adjusting a setup, answering the door. It is also the
    /// only liveness check that applies while suspended: a paused simulator freezes
    /// <c>game_simulation_ticks</c>, so <see cref="StaleFrameTimeout"/> cannot run at the same time
    /// without declaring every long pause a crashed game.
    /// </remarks>
    public TimeSpan MaxSuspendDuration { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// How long a session's identifying tuple must stay unchanged before a session is considered
    /// started.
    /// </summary>
    /// <remarks>
    /// The game briefly publishes the next session's type while it is still loading, which produced
    /// real sessions lasting a fraction of a second and holding a handful of samples. Waiting for
    /// the tuple to settle discards those without needing to know the loading sequence. Set to
    /// <see cref="TimeSpan.Zero"/> to start on the first qualifying frame.
    /// </remarks>
    public TimeSpan SessionStartDebounce { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// How long a car can be in the session before it counts as one without an id, and so as that of a computer driver.
    /// Until then it is left out. The game also gets this long for the id of the player themself, before the log says that
    /// nothing is recorded without it.
    /// </summary>
    public TimeSpan DriverIdWait { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How often to re-read the whole field's scoring data — the source of
    /// <see cref="RaceIntelligence.Collector.Abstractions.Telemetry.StandingsUpdated"/>. Default: 10 Hz.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Deliberately much slower than <see cref="PollInterval"/>. The driver array is 328 bytes per
    /// car, so a full grid is a far larger read than the player snapshot, and every field in it —
    /// position, lap and sector times, gaps, pit state — changes on the scale of seconds. Reading
    /// it at the sample rate would multiply the connector's memory traffic for data that could not
    /// possibly differ between consecutive frames.
    /// </para>
    /// <para>
    /// Set to <see cref="TimeSpan.Zero"/> to read it on every poll, or to
    /// <see cref="Timeout.InfiniteTimeSpan"/> to disable standings entirely.
    /// </para>
    /// </remarks>
    public TimeSpan StandingsInterval { get; init; } = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// How often a reading carries the tyre and brake operating windows. Default: once a second.
    /// </summary>
    /// <remarks>
    /// They are constant for a compound, so this only bounds how soon a new compound's windows are
    /// seen after a pit stop. Set to <see cref="TimeSpan.Zero"/> to attach them to every reading.
    /// </remarks>
    public TimeSpan OperatingWindowInterval { get; init; } = TimeSpan.FromSeconds(1);
}
