using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Telemetry;

namespace RaceIntelligence.Collector.Abstractions.Telemetry;

/// <summary>The connectivity state of an <see cref="ITelemetrySource{TSample}"/>.</summary>
public enum ConnectionState
{
    /// <summary>No connection has been attempted, or a previous connection was cleanly closed.</summary>
    Disconnected,

    /// <summary>The source is actively trying to reach the simulator but has not yet succeeded.</summary>
    WaitingForSimulator,

    /// <summary>Connected to the simulator, but no session is currently active (e.g. sim is at the main menu).</summary>
    Connected,

    /// <summary>Connected and an on-track session is active.</summary>
    InSession,

    /// <summary>
    /// A session is still active but the simulator is not currently producing on-track frames —
    /// the driver is in an in-session menu, the game is paused, or a replay or another car is being watched.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Distinct from <see cref="Connected"/>, which means no session exists at all. Suspension is
    /// deliberately <b>not</b> a session boundary: the same session resumes afterwards, keeping its
    /// id, its sequence numbering and its lap count. Treating a menu visit as the end of a session
    /// fragmented one real session into many, and silently dropped any lap completed while the menu
    /// was open.
    /// </para>
    /// <para>
    /// No <see cref="TelemetrySampleReceived{TSample}"/> is emitted while suspended. A paused simulator
    /// republishes the same frame indefinitely, so sampling it would store thousands of identical
    /// rows describing a car that is not moving. <see cref="StandingsUpdated"/> goes on for as long as the race does.
    /// </para>
    /// </remarks>
    SessionSuspended,

    /// <summary>The source encountered an error it did not anticipate and is not currently connected.</summary>
    /// <remarks>
    /// Distinct from <see cref="WaitingForSimulator"/>, which names a diagnosed cause ("the game is
    /// not running"); this one means the source does not know what went wrong. It is <b>not</b>
    /// terminal — a source is expected to keep retrying, because an unrecognised error is not the
    /// same as a permanent one, and the alternative is losing a session to a fault that would have
    /// cleared on the next attempt.
    /// </remarks>
    Faulted,
}

/// <summary>Everything an <see cref="ITelemetrySource{TSample}"/> can emit.</summary>
/// <remarks>Each case carries <c>OccurredAtUtc</c>, the time the source observed it.</remarks>
public union TelemetryEvent<TSample>(
    SessionStarted,
    TelemetrySampleReceived<TSample>,
    StandingsUpdated,
    LapCompleted,
    SessionEnded,
    ConnectionStateChanged)
    where TSample : class, ITelemetrySample;

/// <summary>Raised when a new session begins.</summary>
public sealed record SessionStarted
{
    public required DateTimeOffset OccurredAtUtc { get; init; }

    public required SessionInfo Session { get; init; }
}

/// <summary>Raised for every telemetry sample captured during a session.</summary>
public sealed record TelemetrySampleReceived<TSample>
    where TSample : class, ITelemetrySample
{
    public required DateTimeOffset OccurredAtUtc { get; init; }

    public required TSample Sample { get; init; }
}

/// <summary>Raised when the simulator's view of the whole field is re-read.</summary>
/// <remarks>
/// Emitted at its own cadence, independent of <see cref="TelemetrySampleReceived{TSample}"/>: the
/// field's scoring data changes far more slowly than a car's control inputs, and re-reading it is
/// comparatively expensive. Unlike samples, it is also emitted while
/// <see cref="ConnectionState.SessionSuspended"/>, for as long as the race goes on without the driver.
/// Not while the game is paused or shows a replay: a frozen frame's standings describe the moment of the
/// pause, not the moment they are read.
/// </remarks>
public sealed record StandingsUpdated
{
    public required DateTimeOffset OccurredAtUtc { get; init; }

    public required SessionStandings Standings { get; init; }
}

/// <summary>Raised when a lap completes.</summary>
public sealed record LapCompleted
{
    public required DateTimeOffset OccurredAtUtc { get; init; }

    public required LapInfo Lap { get; init; }
}

/// <summary>Raised when a session ends.</summary>
public sealed record SessionEnded
{
    public required DateTimeOffset OccurredAtUtc { get; init; }

    public required Guid RecordingId { get; init; }
}

/// <summary>Raised whenever the source's <see cref="ConnectionState"/> changes.</summary>
public sealed record ConnectionStateChanged
{
    public required DateTimeOffset OccurredAtUtc { get; init; }

    public required ConnectionState State { get; init; }

    /// <summary>An optional human-readable explanation (e.g. an error message when transitioning to <see cref="Telemetry.ConnectionState.Faulted"/>).</summary>
    public string? Reason { get; init; }
}
