using RaceIntelligence.Core.Sessions;

namespace RaceIntelligence.Core.Storage;

public interface ILapWriter
{
    /// <summary>Records what the collector reported about a lap, replacing any earlier report of it.</summary>
    Task<RecordLapResult> UpsertAsync(LapInfo lap, CancellationToken ct);
}

public sealed record LapRecorded;

public sealed record LapRecordingMissing;

public union RecordLapResult(LapRecorded, LapRecordingMissing, InvalidDetails);
