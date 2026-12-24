using MessagePack;
using RaceIntelligence.Core.Telemetry;

namespace RaceIntelligence.RaceRoom.Telemetry;

/// <summary>What RaceRoom's connector hands to shared code for each poll: the sample, and sometimes the operating windows.</summary>
/// <remarks>
/// The windows ride along instead of being channels because they only change with the tyre compound.
/// The connector attaches them about once a second, and storage keeps the first of each. They sit
/// beside the generated sample rather than on it so that the manifest alone decides its keys.
/// </remarks>
/// <param name="Sample">The generated channels.</param>
/// <param name="OperatingWindows">One entry per corner, or <see langword="null"/> on most readings.</param>
[MessagePackObject]
public sealed record RaceRoomReading(
    [property: Key(0)] RaceRoomTelemetrySample Sample,
    [property: Key(1)] IReadOnlyList<OperatingWindow>? OperatingWindows = null) : ITelemetrySample
{
    /// <summary>What is left of a session that ends on the clock. Only watched live, so it is never uploaded.</summary>
    [IgnoreMember]
    public SessionClock? Clock { get; init; }

    [IgnoreMember]
    public Guid RecordingId => Sample.RecordingId;

    [IgnoreMember]
    public long SequenceNumber => Sample.SequenceNumber;

    [IgnoreMember]
    public DateTimeOffset Timestamp => Sample.Timestamp;
}
