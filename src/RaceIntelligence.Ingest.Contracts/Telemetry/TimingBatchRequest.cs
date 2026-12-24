using MessagePack;
using RaceIntelligence.Core.Storage;

namespace RaceIntelligence.Ingest.Contracts.Telemetry;

/// <summary>
/// Request body for <c>POST /api/v1/recordings/{id}/timing:batch</c>, in MessagePack. May be sent
/// again after a network failure.
/// </summary>
/// <param name="Entries">Everyone the cars in <paramref name="Snapshots"/> name, also when sent before.</param>
[MessagePackObject]
public sealed record TimingBatchRequest(
    [property: Key(0)] int SchemaVersion,
    [property: Key(1)] Guid RecordingId,
    [property: Key(2)] IReadOnlyList<TimingEntry> Entries,
    [property: Key(3)] IReadOnlyList<TimingSnapshot> Snapshots);
