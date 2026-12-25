namespace RaceIntelligence.RaceRoom.Telemetry;

/// <summary>
/// The id that we give a computer driver, because RaceRoom has none for them: its <c>user_id</c> is above 0 for a player only.
/// </summary>
public static class RaceRoomComputerDriver
{
    /// <summary>The same in every session and from every collector, as it only depends on what the game says about the car.</summary>
    /// <param name="name">Never changes, but two computer drivers in one race can have the same.</param>
    /// <param name="liveryId">Tells those two apart.</param>
    public static string IdOf(string name, int liveryId) => FormattableString.Invariant($"ai:{name}:{liveryId}");
}
