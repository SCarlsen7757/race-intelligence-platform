using RaceIntelligence.Core.Storage;

namespace RaceIntelligence.Read.Api.Features.GetTiming;

/// <param name="Entries">Everyone in the session.</param>
/// <param name="Snapshots">The whole field, about twice a second, in order.</param>
/// <param name="Next">Where the rest begins. Null when there is no more.</param>
public sealed record TimingResponse(
    IReadOnlyList<TimingEntry> Entries,
    IReadOnlyList<TimingSnapshot> Snapshots,
    int? Next);
