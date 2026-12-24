namespace RaceIntelligence.Core.Telemetry;

/// <summary>
/// The only things shared code may know about a telemetry sample: which session it belongs to, where
/// it comes in that session, and when it was captured.
/// </summary>
/// <remarks>
/// Speed, engine speed, pedals and tyres are deliberately absent. A simulator may not report them,
/// and a shared field would force its connector to invent a value. Each simulator declares its own
/// sample type, and shared code carries it as a type parameter.
/// </remarks>
public interface ITelemetrySample
{
    Guid RecordingId { get; }

    /// <summary>Assigned by the collector and increasing within the session. Identifies a sample across retries.</summary>
    long SequenceNumber { get; }

    DateTimeOffset Timestamp { get; }
}
