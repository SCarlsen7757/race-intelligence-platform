namespace RaceIntelligence.Core.Games;

/// <summary>
/// Identifies a racing simulator as reference data — a stable key plus a human-readable name.
/// </summary>
/// <remarks>
/// Display and query data only. What analysis can use is said by
/// <see cref="RaceIntelligence.Core.Capabilities.SimCapabilities"/>, never on <see cref="Key"/>.
/// </remarks>
/// <param name="Key">Stable, lowercase, machine-readable identifier (e.g. <c>"raceroom"</c>). Never changes once assigned.</param>
/// <param name="Name">Human-readable display name (e.g. <c>"RaceRoom Racing Experience"</c>).</param>
public sealed record GameIdentity(string Key, string Name);
