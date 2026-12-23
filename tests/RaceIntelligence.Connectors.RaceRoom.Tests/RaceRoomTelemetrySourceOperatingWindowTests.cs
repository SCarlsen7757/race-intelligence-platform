using RaceIntelligence.Connectors.RaceRoom.Interop;
using RaceIntelligence.Connectors.RaceRoom.Tests.Support;
using RaceIntelligence.Collector.Abstractions.Telemetry;
using RaceIntelligence.RaceRoom.Telemetry;
using Shouldly;

namespace RaceIntelligence.Connectors.RaceRoom.Tests;

/// <summary>Drives the real state machine and checks which readings carry the operating windows.</summary>
public class RaceRoomTelemetrySourceOperatingWindowTests
{
    private static RaceRoomConnectorOptions Options(TimeSpan windowInterval) => new()
    {
        PollInterval = TimeSpan.FromMilliseconds(2),
        ReconnectDelay = TimeSpan.FromMilliseconds(5),
        StaleFrameTimeout = TimeSpan.FromMinutes(5),
        MaxSuspendDuration = TimeSpan.FromMinutes(5),
        SessionStartDebounce = TimeSpan.Zero,
        StandingsInterval = Timeout.InfiniteTimeSpan,
        OperatingWindowInterval = windowInterval,
    };

    private static byte[] OnTrackFrame(int ticks) =>
        new R3ESharedRawBuilder()
            .InRaceSession("Test Track", "Test Layout")
            .WithTicks(ticks)
            .Configure((ref R3ESharedRaw r) => r.VehicleInfo.UserId = 4242)
            .BuildBytes();

    /// <summary>Collects the first <paramref name="sampleCount"/> readings.</summary>
    private static async Task<List<RaceRoomReading>> CollectAsync(
        RaceRoomConnectorOptions options,
        int sampleCount)
    {
        var view = new FakeSharedMemoryView(new R3ESharedRawBuilder().InMenus().BuildBytes());
        await using var source = new RaceRoomTelemetrySource(options, () => view);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(15));
        await using var enumerator = source.ReadAllAsync(cts.Token).GetAsyncEnumerator();

        var collected = new List<RaceRoomReading>();
        int ticks = 100;
        bool onTrack = false;

        while (await enumerator.MoveNextAsync())
        {
            if (!onTrack && enumerator.Current.Value is ConnectionStateChanged)
            {
                onTrack = true;
                view.SetFrame(OnTrackFrame(ticks));
                continue;
            }

            if (enumerator.Current.Value is TelemetrySampleReceived<RaceRoomReading> received)
            {
                collected.Add(received.Sample);
                if (collected.Count >= sampleCount)
                {
                    return collected;
                }
            }

            // The tick counter has to keep moving or the stale-frame check declares the game gone.
            view.SetFrame(OnTrackFrame(++ticks));
        }

        throw new ShouldAssertException($"the event stream ended before {sampleCount} samples were produced.");
    }

    [Fact]
    public async Task A_reading_carries_one_operating_window_per_corner()
    {
        var readings = await CollectAsync(Options(TimeSpan.Zero), sampleCount: 3);

        readings.ShouldAllBe(reading => reading.OperatingWindows != null);
        readings[0].OperatingWindows!.Select(w => w.Corner)
            .ShouldBe([Corner.FrontLeft, Corner.FrontRight, Corner.RearLeft, Corner.RearRight]);
    }

    /// <summary>
    /// The first reading of a session always has them, so a dashboard does not wait an interval for
    /// its first look. The rest of these span a fraction of a second, so none of them does.
    /// </summary>
    [Fact]
    public async Task Most_readings_go_without_the_windows()
    {
        var readings = await CollectAsync(Options(TimeSpan.FromMinutes(1)), sampleCount: 30);

        readings[0].OperatingWindows.ShouldNotBeNull();
        readings.Skip(1).ShouldAllBe(reading => reading.OperatingWindows == null);
    }
}
