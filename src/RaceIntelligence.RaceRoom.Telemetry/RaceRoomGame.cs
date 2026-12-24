using RaceIntelligence.Core.Capabilities;
using RaceIntelligence.Core.Games;

namespace RaceIntelligence.RaceRoom.Telemetry;

/// <summary>RaceRoom's identity on every wire and in the driver registry.</summary>
public static class RaceRoomGame
{
    public static readonly GameIdentity Identity = new("raceroom", "RaceRoom Racing Experience");

    /// <summary>What RaceRoom can report. The same for a session being driven and one played from storage.</summary>
    public static SimCapabilities Capabilities { get; } =
        SimCapabilities.TyreWear |
        SimCapabilities.TyrePressure |
        SimCapabilities.TyreTemperature |
        SimCapabilities.BrakeTemperature |
        SimCapabilities.FuelFlow |
        SimCapabilities.PushToPass |
        SimCapabilities.Drs |
        SimCapabilities.Damage |
        SimCapabilities.PitWindow |
        SimCapabilities.SuspensionTelemetry |
        // Root-level in the shared block, so local car only — which is why it is declared here and
        // not alongside the opponent capabilities below.
        SimCapabilities.IncidentPoints |
        // RaceRoom's driver array covers every car in the session, but only at scoring granularity
        // — hence no opponent tyre/fuel/input capability to declare alongside these three.
        SimCapabilities.OpponentStandings |
        SimCapabilities.OpponentSectorTimes |
        SimCapabilities.OpponentPitState;
}
