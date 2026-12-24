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
    /// <param name="uploader">Who the session belongs to from now on.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<CreateSessionResult> CreateAsync(SessionInfo session, int schemaVersion, SessionUploader uploader, CancellationToken ct);

    /// <summary>The person who uploaded a session, or <see langword="null"/> if the session is missing.</summary>
    Task<Guid?> FindUploaderAsync(Guid recordingId, CancellationToken ct);

    /// <summary>Applies the values that are set. Returns false if the session is missing.</summary>
    Task<bool> UpdateAsync(Guid recordingId, SessionUpdate update, CancellationToken ct);
}

/// <param name="PersonId">Their id in the identity service.</param>
/// <param name="DriverMismatch">The session was driven with a simulator account that is known not to be theirs.</param>
public readonly record struct SessionUploader(Guid PersonId, bool DriverMismatch);

/// <summary>Changes to a stored session. A <see langword="null"/> value leaves the stored one alone.</summary>
public sealed record SessionUpdate(DateTimeOffset? EndedAtUtc);

/// <summary>The session was stored by this call.</summary>
public sealed record SessionCreated;

/// <summary>The same uploader already stored the session, by an earlier call or a concurrent one.</summary>
public sealed record SessionAlreadyExists;

/// <summary>The session id is taken by a session someone else uploaded. Nothing was stored.</summary>
public sealed record SessionOfAnotherUploader;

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

public union CreateSessionResult(SessionCreated, SessionAlreadyExists, SessionOfAnotherUploader, SessionValueOutOfRange, InvalidDetails);
