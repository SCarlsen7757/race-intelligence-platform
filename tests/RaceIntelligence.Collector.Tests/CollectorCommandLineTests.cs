using Shouldly;

namespace RaceIntelligence.Collector.Tests;

public sealed class CollectorCommandLineTests
{
    [Theory]
    [InlineData("--ingest", "Collector:Ingest:Enabled=true")]
    [InlineData("--no-ingest", "Collector:Ingest:Enabled=false")]
    [InlineData("--NO-INGEST", "Collector:Ingest:Enabled=false")]
    public void A_flag_becomes_the_setting_it_stands_for(string flag, string expected) =>
        CollectorCommandLine.Expand([flag]).ShouldBe([expected]);

    [Fact]
    public void Everything_else_is_left_as_it_is() =>
        CollectorCommandLine.Expand(["--Collector:PollInterval", "00:00:00.02", "--no-ingestt"])
            .ShouldBe(["--Collector:PollInterval", "00:00:00.02", "--no-ingestt"]);
}
