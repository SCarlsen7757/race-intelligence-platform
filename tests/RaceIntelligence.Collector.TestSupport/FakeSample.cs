using MessagePack;
using RaceIntelligence.Core.Telemetry;

namespace RaceIntelligence.Collector.TestSupport;

/// <summary>
/// The sample of a made-up simulator with no speed, engine speed, pedals or tyres. Tests of shared
/// code use it, so they stop compiling if that code starts to need any of those.
/// </summary>
[MessagePackObject]
public sealed record FakeSample(
    [property: Key(0)] Guid RecordingId,
    [property: Key(1)] long SequenceNumber,
    [property: Key(2)] DateTimeOffset Timestamp,
    [property: Key(3)] double HeadingDegrees = 0) : ITelemetrySample
{
    public static FakeSample Create(Guid recordingId, long sequenceNumber = 0) =>
        new(recordingId, sequenceNumber, DateTimeOffset.UtcNow, HeadingDegrees: 90.5);
}
