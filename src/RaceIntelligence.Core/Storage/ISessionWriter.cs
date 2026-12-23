using RaceIntelligence.Core.Sessions;

namespace RaceIntelligence.Core.Storage;

public interface ISessionWriter
{
    /// <summary>
    /// Stores a session together with the driver, car and track it references. Either all of it is
    /// stored or none of it is. Repeating a call with the same session id stores nothing more.
    /// </summary>
    /// <param name="session">The session as the collector reported it.</param>
    /// <param name="schemaVersion">The telemetry schema version its samples conform to.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<CreateSessionResult> CreateAsync(SessionInfo session, int schemaVersion, CancellationToken ct);

    /// <summary>Applies the values that are set. Returns false if the session is missing.</summary>
    Task<bool> UpdateAsync(Guid sessionId, SessionUpdate update, CancellationToken ct);
}

/// <summary>Changes to a stored session. A <see langword="null"/> value leaves the stored one alone.</summary>
public sealed record SessionUpdate(DateTimeOffset? EndedAtUtc);

/// <summary>The session was stored by this call.</summary>
public sealed record SessionCreated;

/// <summary>The session was already stored, by an earlier call or a concurrent one.</summary>
public sealed record SessionAlreadyExists;

/// <summary>
/// Nothing was stored, because a raw simulator code does not fit the storage type.
/// </summary>
/// <remarks>
/// Refused rather than narrowed: a wrapped value would look like a real code, and <c>-1</c> in
/// particular is RaceRoom's "not available".
/// </remarks>
public sealed record SessionValueOutOfRange(string Field, int Value, int Minimum, int Maximum);

/// <summary>Nothing was stored, because this simulator's storage could not read the details.</summary>
public sealed record InvalidDetails(string Message);

public union CreateSessionResult(SessionCreated, SessionAlreadyExists, SessionValueOutOfRange, InvalidDetails);
