using System.ComponentModel.DataAnnotations;

namespace RaceIntelligence.Ingest.Api;

/// <summary>What this server stores, from the <c>Ingest</c> section.</summary>
public sealed class IngestApiOptions
{
    public const string SectionName = "Ingest";

    /// <summary>
    /// The key of the simulator whose sessions this server stores. Each has a database of its own (ADR 0001), so there
    /// is no default: taking anything would mix them.
    /// </summary>
    [Required(ErrorMessage = "Ingest:GameKey is not set. It is the simulator that this server stores, such as 'raceroom'.")]
    public string GameKey { get; init; } = "";

    /// <summary>Whether to store sessions that nobody has driven. They look like any other, and recorded data is never deleted.</summary>
    public bool AllowSimulated { get; init; }
}
