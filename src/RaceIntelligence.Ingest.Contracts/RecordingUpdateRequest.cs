namespace RaceIntelligence.Ingest.Contracts;

/// <summary>
/// Request body for <c>PATCH /api/v1/recordings/{id}</c>: records information only known once a
/// session has progressed or ended.
/// </summary>
/// <param name="SchemaVersion">The wire schema version this body was written against. See <see cref="SchemaVersion"/>.</param>
/// <param name="EndedAtUtc">UTC time the session ended, if it has ended. <see langword="null"/> to leave unchanged.</param>
public sealed record RecordingUpdateRequest(
    int SchemaVersion,
    DateTimeOffset? EndedAtUtc);
