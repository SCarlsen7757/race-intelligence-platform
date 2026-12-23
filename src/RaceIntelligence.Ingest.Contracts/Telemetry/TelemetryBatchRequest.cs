using MessagePack;
using RaceIntelligence.Core.Telemetry;

namespace RaceIntelligence.Ingest.Contracts.Telemetry;

/// <summary>
/// Request body for <c>POST /api/v1/sessions/{id}/telemetry:batch</c>: a batch of raw telemetry
/// samples, serialized with MessagePack for the 50-60 Hz hot path.
/// </summary>
/// <remarks>
/// A batch may be sent again after a network failure: storage skips the samples it already has.
/// </remarks>
/// <typeparam name="TSample">
/// The simulator's own sample. Both ends of one simulator's ingest name the same type, which is what
/// lets this contract and the endpoint stay free of any simulator.
/// </typeparam>
/// <param name="SchemaVersion">The wire schema version this body was written against. See <see cref="Contracts.SchemaVersion"/>.</param>
/// <param name="SessionId">The session every sample in <paramref name="Samples"/> belongs to.</param>
/// <param name="FirstSequenceNumber">
/// The lowest <see cref="ITelemetrySample.SequenceNumber"/> in this batch. Carried for the
/// collector's own upload logging and for operators reading a captured request; the server reads
/// neither this nor <paramref name="LastSequenceNumber"/> — it works from the samples themselves,
/// so a batch whose declared range disagrees with its contents is still stored correctly.
/// </param>
/// <param name="LastSequenceNumber">The highest <see cref="ITelemetrySample.SequenceNumber"/> in this batch. See <paramref name="FirstSequenceNumber"/>.</param>
/// <param name="Samples">The telemetry samples in this batch. May be empty.</param>
[MessagePackObject]
public sealed record TelemetryBatchRequest<TSample>(
    [property: Key(0)] int SchemaVersion,
    [property: Key(1)] Guid SessionId,
    [property: Key(2)] long FirstSequenceNumber,
    [property: Key(3)] long LastSequenceNumber,
    [property: Key(4)] IReadOnlyList<TSample> Samples)
    where TSample : class, ITelemetrySample;
