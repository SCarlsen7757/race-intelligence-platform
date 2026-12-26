using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using RaceIntelligence.Collector.Plugins.Ingest.Upload;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Core.Telemetry;
using RaceIntelligence.Ingest.Contracts.Telemetry;
using RaceIntelligence.Ingest.Contracts;
using RaceIntelligence.Persistence.RaceRoom.Repositories;
using Shouldly;

namespace RaceIntelligence.Simulator.RaceRoom.Tests;

public sealed class FillCommandTests
{
    private static readonly FillOptions Two = new() { Weekends = 2, Drivers = 2, Minutes = 2, Session = SessionChoice.Race, Cars = "LMP2=3,LMGT3=4" };

    [Fact]
    public async Task A_second_run_sends_the_same_again()
    {
        var weekends = Two with { Session = SessionChoice.Weekend };
        var first = await StoreAsync(weekends);
        var second = await StoreAsync(weekends);

        first.Sessions.Count.ShouldBe(12);
        first.Sessions.Keys.ShouldBe(second.Sessions.Keys);
        foreach (var (id, session) in first.Sessions)
        {
            var again = second.Sessions[id];
            session.Samples.ShouldBe(again.Samples);
            session.Laps.ShouldBe(again.Laps);
            session.Timing.ShouldBe(again.Timing);
            session.Ended.ShouldBe(again.Ended);
        }
    }

    /// <summary>What the pages have to cope with: somebody changes their name, and there are computer drivers.</summary>
    [Fact]
    public async Task Somebody_has_a_new_name_in_the_second_half_and_the_game_drives_some_cars()
    {
        var server = await StoreAsync(Two with { Cars = "LMGT3=12" });

        var names = server.Sessions.Values.OrderBy(session => session.Start)
            .GroupBy(session => session.Driver, session => session.Entries[SessionEntry.Own].DisplayName)
            .Select(driver => driver.Distinct().Count());
        names.ShouldBe([1, 2], ignoreOrder: true);
        server.Sessions.Values.ShouldAllBe(session => session.Entries.Values.Count(car => car.IsComputer) == 1);
        server.Sessions.Values.ShouldAllBe(session => session.Entries.Values.All(car => car.SimDriverId!.StartsWith("ai:") == car.IsComputer));
        server.Sessions.Values.ShouldAllBe(session => session.Entries[SessionEntry.Own].SimDriverId == session.Driver);
    }

    /// <summary>What was stored of a race can't be changed afterwards, so one with another player has to be another race.</summary>
    [Fact]
    public async Task More_who_send_data_are_added_and_other_computer_drivers_give_other_sessions()
    {
        var options = Two with { Cars = "LMP2=12", Drive = "LMP2:4", Drivers = 1 };
        var one = await StoreAsync(options);
        // The second is in the car that a computer drove.
        var two = await StoreAsync(options with { Drivers = 2 });
        one.Sessions.Keys.Intersect(two.Sessions.Keys).ShouldBeEmpty();

        var fewer = await StoreAsync(Two with { Drivers = 1 });
        (await StoreAsync(Two)).Sessions.Keys.Intersect(fewer.Sessions.Keys).Count().ShouldBe(fewer.Sessions.Count);
    }

    [Fact]
    public async Task Every_session_is_whole()
    {
        var server = await StoreAsync(Two);

        foreach (var session in server.Sessions.Values)
        {
            session.Samples.Select(sample => sample.Number).ShouldBe(Enumerable.Range(0, session.Samples.Count).Select(number => (long)number));
            session.Laps.ShouldBe(Enumerable.Range(1, session.Laps.Count));
            session.Laps.ShouldNotBeEmpty();
            session.Timing.Select(timing => timing.Number).ShouldBe(Enumerable.Range(0, session.Timing.Count));
            session.Timing.Count.ShouldBeGreaterThan(session.Samples.Count / 40);
            session.Ended.ShouldNotBeNull().ShouldBeGreaterThan(session.Start.AddMinutes(2));
        }

        // The clocks of the two are not the same, and neither are the moments that they look at the timing.
        var races = server.Sessions.Values.GroupBy(session => session.Start.Date).Select(race => race.ToList()).ToList();
        races.Select(race => race[0].Start - Two.Start!.Value).ShouldAllBe(late => Math.Abs(late.TotalSeconds % TimeSpan.SecondsPerDay) <= 10);
        races.Select(race => Math.Abs((race[0].Start - race[1].Start).TotalSeconds)).ShouldAllBe(apart => apart > 0.5 && apart <= 20);
        races.ShouldAllBe(race => race[0].Timing[5].At - race[0].Start != race[1].Timing[5].At - race[1].Start);
        server.Sessions.Values.Select(session => session.Driver).Distinct().Count().ShouldBe(2);
    }

    [Fact]
    public async Task A_weekend_is_three_sessions_after_each_other()
    {
        var server = await StoreAsync(Two with { Weekends = 1, Minutes = 6, Session = SessionChoice.Weekend });

        var sessions = server.Sessions.Values.GroupBy(session => session.Type).OrderBy(session => session.Min(driver => driver.Start)).ToList();
        sessions.Select(session => session.Count()).ShouldBe([2, 2, 2]);
        sessions[0].ShouldAllBe(session => (session.Start - Two.Start!.Value).Duration() <= TimeSpan.FromSeconds(10));
        sessions.Zip(sessions.Skip(1)).ShouldAllBe(pair => pair.Second.Min(session => session.Start) > pair.First.Max(session => session.Ended));
        server.Sessions.Values.ShouldAllBe(session => session.Laps.Count > 0);
    }

    /// <summary>What the server works out from the timing, for the same weekend and for one on another server.</summary>
    [Fact]
    public async Task Two_drivers_of_one_weekend_are_known_to_be_in_the_same_sessions()
    {
        var weekend = Two with { Weekends = 1, Minutes = 6, Session = SessionChoice.Weekend };
        var sessions = (await StoreAsync(weekend)).Sessions.Values.GroupBy(session => session.Type).Select(session => session.ToList()).ToList();
        var elsewhere = (await StoreAsync(weekend with { Server = 2, Seed = 2 })).Sessions.Values.ToLookup(session => session.Type);

        sessions.Count.ShouldBe(3);
        foreach (var drivers in sessions)
        {
            var ahead = SessionJoin.ClockDifference(drivers[0].Cars, drivers[1].Cars).ShouldNotBeNull();
            ahead.TotalSeconds.ShouldBe((drivers[0].Start - drivers[1].Start).TotalSeconds, 0.1);
            foreach (var other in elsewhere[drivers[0].Type].Concat(sessions.Where(another => another != drivers).SelectMany(another => another)))
            {
                SessionJoin.ClockDifference(drivers[0].Cars, other.Cars).ShouldBeNull();
            }
        }
    }

    [Fact]
    public async Task Another_seed_date_or_kind_gives_other_sessions()
    {
        var one = Two with { Weekends = 1 };
        var ids = (await StoreAsync(one)).Sessions.Keys.ToHashSet();

        (await StoreAsync(one with { Session = SessionChoice.Weekend })).Sessions.Keys.ShouldAllBe(id => !ids.Contains(id), "the grid is another one");
        (await StoreAsync(one with { Seed = 2 })).Sessions.Keys.ShouldAllBe(id => !ids.Contains(id));
        (await StoreAsync(one with { Start = one.Start!.Value.AddDays(1) })).Sessions.Keys.ShouldAllBe(id => !ids.Contains(id));
    }

    [Fact]
    public async Task It_stops_at_the_first_thing_that_is_not_stored()
    {
        var server = new FakeServer { FailsAfter = 3 };

        await Should.ThrowAsync<HttpRequestException>(FillCommand.StoreAsync(Two, server, TextWriter.Null, TestContext.Current.CancellationToken));

        server.Batches.ShouldBe(3);
    }

    [Theory]
    [InlineData(HttpStatusCode.NoContent, true)]
    [InlineData(HttpStatusCode.OK, false)]
    [InlineData(HttpStatusCode.Unauthorized, false)]
    [InlineData(HttpStatusCode.Forbidden, false)]
    [InlineData(HttpStatusCode.NotFound, false)]
    public async Task Only_a_clear_yes_from_the_server_is_a_yes(HttpStatusCode answer, bool allowed)
    {
        using var client = new HttpClient(new Answers(answer)) { BaseAddress = new Uri("http://server/") };
        var asked = new PermissionToStore(client).AskAsync(TestContext.Current.CancellationToken);

        if (allowed)
        {
            await asked;
        }
        else
        {
            (await Should.ThrowAsync<StoringRefusedException>(asked)).Message.ShouldContain("Nothing was sent");
        }
    }

    /// <summary>A key and a race must not follow a redirect to a server that nobody chose.</summary>
    [Fact]
    public async Task A_redirect_is_not_followed()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var server = builder.Build();
        var elsewhere = 0;
        server.MapGet("/elsewhere", () =>
        {
            elsewhere++;
            return Results.NoContent();
        });
        server.MapFallback(() => Results.Redirect("/elsewhere", preserveMethod: true));
        await server.StartAsync(TestContext.Current.CancellationToken);

        var host = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        host.Configuration["Collector:Ingest:BaseUrl"] = server.Urls.Single() + "/";
        host.Configuration["Collector:Ingest:ApiKey"] = "key";
        host.Services.AddSingleton(TimeProvider.System);
        new SimulatedIngestPlugin().Register(host);
        using var services = host.Build();

        await Should.ThrowAsync<StoringRefusedException>(services.Services.GetRequiredService<PermissionToStore>().AskAsync(TestContext.Current.CancellationToken));
        await Should.ThrowAsync<HttpRequestException>(services.Services.GetRequiredService<IIngestClient>()
            .UpdateRecordingAsync(Guid.NewGuid(), new RecordingUpdateRequest(SchemaVersion.Current, DateTimeOffset.UtcNow), TestContext.Current.CancellationToken));
        elsewhere.ShouldBe(0);
    }

    [Fact]
    public void The_command_line_has_its_own_defaults()
    {
        FillOptions.From([]).ShouldBe(new FillOptions());
        FillOptions.From(["--weekends", "2", "--drivers", "4", "--cars", "LMP2=4"]).Slots.Order().ShouldBe([0, 1, 2, 3]);
        Should.Throw<ValidationException>(() => FillOptions.From(["--drivers", "5", "--cars", "LMP2=4"])).Message.ShouldContain("4 cars");
        Should.Throw<ValidationException>(() => FillOptions.From(["--weekends", "0"]));
        Should.Throw<ValidationException>(() => FillOptions.From(["--start", "18:00"])).Message.ShouldContain("date");
        FillOptions.From(["--start", "2025-06-01T12:00:00Z"]).Start.ShouldBe(new DateTimeOffset(2025, 6, 1, 12, 0, 0, TimeSpan.Zero));
    }

    private static async Task<FakeServer> StoreAsync(FillOptions options)
    {
        var server = new FakeServer();
        await FillCommand.StoreAsync(options, server, TextWriter.Null, TestContext.Current.CancellationToken);
        return server;
    }

    private sealed class Answers(HttpStatusCode status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status));
    }

    private sealed class Stored(DateTimeOffset start, string? driver, int type)
    {
        public int Type => type;

        public DateTimeOffset Start => start;

        public string? Driver => driver;

        public List<(long Number, DateTimeOffset At, float Speed)> Samples { get; } = [];

        public List<int> Laps { get; } = [];

        public List<(int Number, DateTimeOffset At, float? FirstCar)> Timing { get; } = [];

        public DateTimeOffset? Ended { get; set; }

        public Dictionary<int, SessionEntry> Entries { get; } = [];

        public List<TimedLap> TimedLaps { get; } = [];

        public IReadOnlyList<TimedCar> Cars =>
        [
            .. Entries.Values.Select(entry => new TimedCar(
                entry,
                entry.EntryNumber == SessionEntry.Own ? [Guid.CreateVersion7()] : [],
                [.. TimedLaps.Where(lap => lap.EntryNumber == entry.EntryNumber)],
                [])),
        ];
    }

    private sealed class FakeServer : IIngestClient
    {
        public Dictionary<Guid, Stored> Sessions { get; } = [];

        public int FailsAfter { get; init; } = int.MaxValue;

        public int Batches { get; private set; }

        public Task CreateRecordingAsync(RecordingCreateRequest request, CancellationToken cancellationToken = default)
        {
            Sessions.Add(request.RecordingId, new Stored(request.StartedAtUtc, request.SimDriverId, request.SessionType));
            return Task.CompletedTask;
        }

        public Task UpdateRecordingAsync(Guid recordingId, RecordingUpdateRequest request, CancellationToken cancellationToken = default)
        {
            Sessions[recordingId].Ended = request.EndedAtUtc;
            return Task.CompletedTask;
        }

        public Task RecordLapAsync(Guid recordingId, LapCompletedRequest request, CancellationToken cancellationToken = default)
        {
            Sessions[recordingId].Laps.Add(request.LapNumber);
            return Task.CompletedTask;
        }

        public Task<TelemetryBatchResponse> UploadTelemetryBatchAsync<TSample>(Guid recordingId, TelemetryBatchRequest<TSample> batch, CancellationToken cancellationToken = default)
            where TSample : class, ITelemetrySample
        {
            if (Batches == FailsAfter)
            {
                throw new HttpRequestException("The server is gone.");
            }

            Batches++;
            Sessions[recordingId].Samples.AddRange(batch.Samples.Cast<RaceIntelligence.RaceRoom.Telemetry.RaceRoomReading>()
                .Select(reading => (reading.SequenceNumber, reading.Timestamp, reading.Sample.Speed)));
            return Task.FromResult(new TelemetryBatchResponse(batch.Samples.Count, 0));
        }

        public Task UploadTimingBatchAsync(Guid recordingId, TimingBatchRequest batch, CancellationToken cancellationToken = default)
        {
            var session = Sessions[recordingId];
            foreach (var entry in batch.Entries)
            {
                // The same id for the same driver, as the server has it.
                session.Entries[entry.EntryNumber] = entry with { DriverId = new Guid(MD5.HashData(Encoding.UTF8.GetBytes(entry.SimDriverId!))) };
            }

            session.TimedLaps.AddRange(batch.Laps);
            session.Timing.AddRange(batch.Snapshots.Select(snapshot => (snapshot.SnapshotNumber, snapshot.CapturedAtUtc, snapshot.Cars[0].TrackPositionFraction)));
            return Task.CompletedTask;
        }
    }
}
