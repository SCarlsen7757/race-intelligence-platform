using RaceIntelligence.Connectors.RaceRoom.Interop;
using RaceIntelligence.Connectors.RaceRoom.Tests.Support;
using RaceIntelligence.Core.Sessions;
using Shouldly;

namespace RaceIntelligence.Connectors.RaceRoom.Tests;

public class R3ETelemetryMapperSectorTests
{
    private static IReadOnlyList<TrackSector> Sectors(float[] starts, int[] yellow)
    {
        var raw = new R3ESharedRawBuilder()
            .InRaceSession("Spa", "Grand Prix")
            .Configure((ref R3ESharedRaw r) =>
            {
                r.SectorStartFactors = new R3ESectorStarts { Sector1 = starts[0], Sector2 = starts[1], Sector3 = starts[2] };
                for (var i = 0; i < 3; i++)
                {
                    r.Flags.SectorYellow[i] = yellow[i];
                }
            })
            .Build();

        return R3ETelemetryMapper.ToSectors(in raw);
    }

    [Fact]
    public void Each_sector_has_its_place_and_its_flag() =>
        Sectors([0, 0.31f, 0.72f], [0, 1, -1]).ShouldBe(
        [
            new TrackSector { Start = 0, Yellow = false },
            new TrackSector { Start = 0.31f, Yellow = true },
            new TrackSector { Start = 0.72f, Yellow = null },
        ]);

    [Theory]
    [InlineData(-1f, -1f, -1f)]
    [InlineData(0f, 0f, 0f)]
    [InlineData(0f, 0.7f, 0.3f)]
    [InlineData(0f, 0.3f, float.NaN)]
    [InlineData(0f, 900f, 1800f)]
    public void A_flag_still_counts_when_the_places_make_no_sense(float first, float second, float third)
    {
        var sectors = Sectors([first, second, third], [0, 0, 1]);

        sectors.ShouldAllBe(sector => sector.Start == null);
        sectors[2].Yellow.ShouldBe(true);
    }
}
