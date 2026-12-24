using MessagePack;
using RaceIntelligence.Core.Storage;

namespace RaceIntelligence.Ingest.Contracts.Telemetry;

/// <summary>
/// Request body for <c>POST /api/v1/recordings/{id}/timing:batch</c>, in MessagePack. May be sent
/// again after a network failure.
/// </summary>
/// <param name="Entries">Everyone that the others name, also when sent before.</param>
/// <param name="Laps">Those that ended before the last of <paramref name="Snapshots"/> and were not in an earlier request.</param>
/// <param name="PitVisits">As <paramref name="Laps"/>.</param>
[MessagePackObject]
public sealed record TimingBatchRequest(
    [property: Key(0)] int SchemaVersion,
    [property: Key(1)] Guid RecordingId,
    [property: Key(2)] IReadOnlyList<SessionEntry> Entries,
    [property: Key(3)] IReadOnlyList<TimingSnapshot> Snapshots,
    [property: Key(4)] IReadOnlyList<TimedLap> Laps,
    [property: Key(5)] IReadOnlyList<PitVisit> PitVisits);
