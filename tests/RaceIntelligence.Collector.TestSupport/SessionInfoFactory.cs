using System.Text.Json;
using RaceIntelligence.Core.Capabilities;
using RaceIntelligence.Core.Games;
using RaceIntelligence.Core.Sessions;

namespace RaceIntelligence.Collector.TestSupport;

/// <summary>Builds minimal-but-valid <see cref="SessionInfo"/> instances for tests.</summary>
public static class SessionInfoFactory
{
    public static SessionInfo Create(Guid? recordingId = null, DateTimeOffset? startedAtUtc = null) => new()
    {
        RecordingId = recordingId ?? Guid.NewGuid(),
        GameVersion = new GameVersionIdentity
        {
            Game = new GameIdentity("fake", "Fake Simulator"),
            GameVersion = "1.2.3.4",
            ApiVersionMajor = 3,
            ApiVersionMinor = 5,
            ConnectorVersion = "0.1.0",
        },
        Capabilities = SimCapabilities.TyreWear | SimCapabilities.TyrePressure,
        TrackName = "Test Track",
        LayoutName = "Test Layout",
        LayoutLengthMeters = 4000f,
        SessionType = SessionType.Practice,
        StartedAtUtc = startedAtUtc ?? DateTimeOffset.UtcNow,
        PlayerName = "Test Driver",
        SimDriverId = "sim-driver-4711",
        CarName = "Test Car",
        Details = JsonElement.Parse("""{"wind":"north"}"""),
    };
}
