using RaceIntelligence.Connectors.RaceRoom.Interop;
using RaceIntelligence.Connectors.RaceRoom.Tests.Support;
using RaceIntelligence.Core.Capabilities;
using RaceIntelligence.Core.Games;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.RaceRoom.Telemetry;
using Shouldly;

namespace RaceIntelligence.Connectors.RaceRoom.Tests;

/// <summary>
/// Who the player is, and the rates of fuel use and tyre wear. The rates are stored as the game gives them
/// (<c>-1</c> = N/A, <c>0</c> = off, <c>1</c>-<c>4</c> = 1x-4x).
/// </summary>
public class R3ETelemetryMapperSessionIdentityTests
{
    private static readonly GameVersionIdentity TestGameVersion = new()
    {
        Game = RaceRoomGame.Identity,
        GameVersion = "0.0.0.0",
        ApiVersionMajor = R3EVersionGate.RequiredMajor,
        ApiVersionMinor = R3EVersionGate.MinimumMinor,
        ConnectorVersion = "1.0.0",
    };

    private static SessionInfo MapSessionInfo(Action<R3ESharedRawBuilder> configure)
    {
        var builder = new R3ESharedRawBuilder().InRaceSession("Identity Test Track", "Identity Test Layout");
        configure(builder);
        var raw = builder.Build();
        return R3ETelemetryMapper.ToSessionInfo(
            in raw,
            Guid.NewGuid(),
            "1234567",
            TestGameVersion,
            SimCapabilities.TyreWear | SimCapabilities.FuelFlow,
            DateTimeOffset.UtcNow);
    }

    [Fact]
    public void ToSessionInfo_NamesTheSessionAndSaysWhichOfItsKindItIs()
    {
        var practice = MapSessionInfo(builder => builder.WithSessionType(R3ESessionType.Practice).WithSessionIteration(-1));
        var second = MapSessionInfo(builder => builder.WithSessionIteration(2));

        (practice.SessionTypeName, practice.SessionIteration).ShouldBe(("Practice", null));
        (second.SessionTypeName, second.SessionIteration).ShouldBe(("Race", 2));
    }

    /// <summary>
    /// 0 is RaceRoom's "no account", and not an account. Taking it for one would make one driver of everybody without one.
    /// </summary>
    [Theory]
    [InlineData(1234567, 7654321, "1234567")]
    [InlineData(0, 4242, "4242")]
    [InlineData(-1, 4242, "4242")]
    [InlineData(4242, -1, "4242")]
    [InlineData(0, 0, null)]
    [InlineData(-1, -1, null)]
    [InlineData(0, -1, null)]
    [InlineData(-1, 0, null)]
    public void The_players_id_is_that_of_the_car_or_else_of_the_player(int ofTheCar, int ofThePlayer, string? expected)
    {
        var raw = new R3ESharedRawBuilder().Configure((ref R3ESharedRaw raw) =>
        {
            raw.VehicleInfo.UserId = ofTheCar;
            raw.Player.UserId = ofThePlayer;
        }).Build();

        R3EDriverRoster.OwnIdOf(in raw).ShouldBe(expected);
    }

    // --- FuelUsageRate / TyreWearRate: raw pass-through, no sentinel filtering. ---

    [Theory]
    [InlineData(-1)] // N/A
    [InlineData(0)] // consumption off
    [InlineData(1)] // 1x
    [InlineData(4)] // 4x
    public void FuelUsageRate_PassesRawRateCodeThroughUnchanged(int rateCode)
    {
        var session = MapSessionInfo(b => b.Configure((ref R3ESharedRaw raw) => raw.FuelUseActive = rateCode));

        Details(session).FuelUsageRate.ShouldBe(rateCode);
    }

    [Theory]
    [InlineData(-1)] // N/A
    [InlineData(0)] // wear off
    [InlineData(1)] // 1x
    [InlineData(4)] // 4x
    public void TyreWearRate_PassesRawRateCodeThroughUnchanged(int rateCode)
    {
        var session = MapSessionInfo(b => b.Configure((ref R3ESharedRaw raw) => raw.TireWearActive = rateCode));

        Details(session).TyreWearRate.ShouldBe(rateCode);
    }

    [Theory]
    [InlineData(3, 0)] // accelerated tyre wear with fuel consumption switched off entirely
    [InlineData(0, 4)] // no tyre wear, 4x fuel usage
    [InlineData(-1, 2)] // tyre wear N/A, 2x fuel usage
    [InlineData(4, 4)]
    public void FuelUsageRate_AndTyreWearRate_AreIndependentOfEachOther(int tyreWearRate, int fuelUsageRate)
    {
        var session = MapSessionInfo(b => b.Configure((ref R3ESharedRaw raw) =>
        {
            raw.TireWearActive = tyreWearRate;
            raw.FuelUseActive = fuelUsageRate;
        }));

        Details(session).TyreWearRate.ShouldBe(tyreWearRate);
        Details(session).FuelUsageRate.ShouldBe(fuelUsageRate);
    }

    /// <summary>Everybody who can open the session can read the details.</summary>
    [Fact]
    public void Details_CarryTheSlotButNotTheAccount()
    {
        var session = MapSessionInfo(b => b.Configure((ref R3ESharedRaw raw) =>
        {
            raw.VehicleInfo.UserId = 1234567;
            raw.Player.UserId = 1234567;
            raw.VehicleInfo.SlotId = 17;
        }));

        Details(session).Vehicle.ShouldNotBeNull().SlotId.ShouldBe(17);
        session.SimDriverId.ShouldBe("1234567");
        session.Details.ShouldNotBeNull().GetRawText().ShouldNotContain("1234567");
    }

    private static RaceRoomSessionDetails Details(SessionInfo session) =>
        RaceRoomDetails.FromJson<RaceRoomSessionDetails>(session.Details).ShouldNotBeNull();
}
