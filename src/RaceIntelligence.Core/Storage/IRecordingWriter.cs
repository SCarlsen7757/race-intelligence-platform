using RaceIntelligence.Core.Sessions;

namespace RaceIntelligence.Core.Storage;

public interface IRecordingWriter
{
    /// <summary>
    /// Stores a recording together with its session and the driver, car and track it references. Either all of it is
    /// stored or none of it is. Repeating a call with the same recording id stores nothing more.
    /// </summary>
    /// <param name="session">The session as the collector reported it.</param>
    /// <param name="schemaVersion">The telemetry schema version its samples conform to.</param>
    /// <param name="uploader">Who the recording belongs to from now on.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<CreateRecordingResult> CreateAsync(SessionInfo session, int schemaVersion, RecordingUploader uploader, CancellationToken ct);

    /// <summary>The person who made a recording, or <see langword="null"/> if it is missing.</summary>
    Task<Guid?> FindUploaderAsync(Guid recordingId, CancellationToken ct);

    /// <summary>Applies the values that are set. Returns false if the recording is missing.</summary>
    Task<bool> UpdateAsync(Guid recordingId, RecordingUpdate update, CancellationToken ct);
}

/// <param name="PersonId">Their id in the identity service.</param>
/// <param name="DriverMismatch">The session was driven with a simulator account that is known not to be theirs.</param>
public readonly record struct RecordingUploader(Guid PersonId, bool DriverMismatch);

/// <summary>Changes to a stored recording. A <see langword="null"/> value leaves the stored one alone.</summary>
public sealed record RecordingUpdate(DateTimeOffset? EndedAtUtc);

/// <summary>The recording was stored by this call.</summary>
public sealed record RecordingCreated;

/// <summary>The same uploader already stored the recording, by an earlier call or a concurrent one.</summary>
public sealed record RecordingAlreadyExists;

/// <summary>The id is taken by a recording that someone else made. Nothing was stored.</summary>
public sealed record RecordingOfAnotherUploader;

/// <summary>
/// Nothing was stored, because a raw simulator code does not fit the storage type.
/// </summary>
/// <remarks>
/// Refused rather than narrowed: a wrapped value would look like a real code, and <c>-1</c> in
/// particular is RaceRoom's "not available".
/// </remarks>
public sealed record RecordingValueOutOfRange(string Field, int Value, int Minimum, int Maximum);

/// <summary>Nothing was stored, because this simulator's storage could not read the details.</summary>
public sealed record InvalidDetails(string Message);

public union CreateRecordingResult(RecordingCreated, RecordingAlreadyExists, RecordingOfAnotherUploader, RecordingValueOutOfRange, InvalidDetails);
