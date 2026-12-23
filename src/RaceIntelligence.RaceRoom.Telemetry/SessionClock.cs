namespace RaceIntelligence.RaceRoom.Telemetry;

/// <summary>What is left of a session that ends on the clock.</summary>
/// <param name="SecondsRemaining">Until the clock reaches zero.</param>
/// <param name="ExtraLap">Whether one more lap is driven after that.</param>
public sealed record SessionClock(float SecondsRemaining, bool ExtraLap);
