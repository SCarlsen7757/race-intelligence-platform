namespace RaceIntelligence.Ingest.Api;

/// <summary>What this server stores.</summary>
public sealed class IngestApiOptions
{
    public const string SectionName = "Ingest";

    /// <summary>
    /// The key of the simulator whose sessions this server stores. Set by the program, not in the settings.
    /// </summary>
    public string GameKey { get; set; } = "";

    /// <summary>Whether to store sessions that nobody has driven. They look like any other, and recorded data is never deleted.</summary>
    public bool AllowSimulated { get; init; }
}
