using RaceIntelligence.Core.Games;

namespace RaceIntelligence.RaceRoom.Telemetry;

/// <summary>RaceRoom's identity on every wire and in the driver registry.</summary>
public static class RaceRoomGame
{
    public static readonly GameIdentity Identity = new("raceroom", "RaceRoom Racing Experience");
}
