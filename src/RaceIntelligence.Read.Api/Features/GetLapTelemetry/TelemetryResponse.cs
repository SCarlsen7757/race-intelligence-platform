using RaceIntelligence.Core.Storage;

namespace RaceIntelligence.Read.Api.Features.GetLapTelemetry;

/// <summary>
/// One lap's samples, one list per channel. A lap is thousands of samples, and naming every channel
/// in each of them would make the answer four times as large.
/// </summary>
/// <param name="LapNumber">The lap read.</param>
/// <param name="SampleCount">How many samples the lap has, which is the length of every list.</param>
/// <param name="Channels">
/// The channels the request asked for, by name, in capture order. Null where a sample has no value. One the
/// simulator never reported on this lap is absent. There are no fixed channels, because which exist
/// is up to the simulator.
/// </param>
public sealed record LapSamplesResponse(
    int LapNumber,
    int SampleCount,
    IReadOnlyDictionary<string, IReadOnlyList<object?>> Channels);

/// <param name="RecordingId">The session read.</param>
/// <param name="Laps">One entry per requested lap, ascending by <see cref="LapSamplesResponse.LapNumber"/>.</param>
public sealed record TelemetryResponse(
    Guid RecordingId,
    IReadOnlyList<LapSamplesResponse> Laps)
{
    public static TelemetryResponse From(Guid recordingId, IReadOnlyList<LapSamples> laps) =>
        new(recordingId, [.. laps.Select(ToResponse)]);

    private static LapSamplesResponse ToResponse(LapSamples lap)
    {
        Dictionary<string, IReadOnlyList<object?>> channels = [with(StringComparer.Ordinal)];
        for (int i = 0; i < lap.Samples.Count; i++)
        {
            foreach (var (name, value) in lap.Samples[i].Channels)
            {
                if (!channels.TryGetValue(name, out var values))
                {
                    channels[name] = values = new object?[lap.Samples.Count];
                }

                ((object?[])values)[i] = value;
            }
        }

        return new(lap.LapNumber, lap.Samples.Count, channels);
    }
}
