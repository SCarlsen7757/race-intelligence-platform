using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RaceIntelligence.Collector;
using RaceIntelligence.Collector.Abstractions.Buffering;
using RaceIntelligence.Collector.Plugins.Ingest;
using RaceIntelligence.Collector.Plugins.Ingest.Mapping;
using RaceIntelligence.Collector.Plugins.Ingest.Upload;
using RaceIntelligence.Ingest.Contracts;
using RaceIntelligence.Ingest.Contracts.Telemetry;
using RaceIntelligence.RaceRoom.Telemetry;

namespace RaceIntelligence.Simulator.RaceRoom;

/// <summary>
/// Fills a database with weekends from the past, as fast as the server takes them. It sends one thing after
/// another and stops at the first that is not stored, so finishing means that everything is there.
/// </summary>
internal static class FillCommand
{
    // Measured in the database: the telemetry of one driver, and the timing that is stored with it.
    private const double MegabytesAnHour = 180;
    private const double MegabytesAnHourForEachCar = 2.1;

    // Below the size that the server accepts.
    private const int SamplesInABatch = 5_000;
    private const int TimingInABatch = 60;

    /// <summary>In seconds. Two drivers can differ by twice as much.</summary>
    private const double MostClockError = 10;

    public static async Task<int> RunAsync(string[] args)
    {
        using var stop = new CancellationTokenSource();
        ConsoleCancelEventHandler cancel = (_, pressed) =>
        {
            pressed.Cancel = true;
            stop.Cancel();
        };
        Console.CancelKeyPress += cancel;
        try
        {
            args = CollectorCommandLine.Expand(args);
            var options = FillOptions.From(args);
            var builder = Host.CreateApplicationBuilder(args);
            builder.Logging.AddFilter("System.Net.Http", LogLevel.Warning);
            builder.Logging.AddFilter("Polly", LogLevel.Error);
            builder.AddServiceDefaults();
            builder.Services.AddSingleton(TimeProvider.System);
            new SimulatedIngestPlugin().Register(builder);
            // Never started. It only makes the client, with the settings and retries of a collector.
            using var host = builder.Build();
            await host.Services.GetRequiredService<PermissionToStore>().AskAsync(stop.Token).ConfigureAwait(false);

            var server = host.Services.GetRequiredService<IOptions<IngestOptions>>().Value.BaseUrl;
            // The last laps come after the time.
            var hours = options.Weekends * options.Drivers * options.Sessions.Sum(session => session.Seconds + 130) / 3600;
            var megabytes = hours * (MegabytesAnHour + MegabytesAnHourForEachCar * options.Field.Count);
            Console.WriteLine($"Filling {server} with {options.Weekends} {(options.Session is SessionChoice.Weekend ? "weekends" : "sessions")} and {options.Drivers} drivers. That takes about {megabytes:N0} MB there.");
            await StoreAsync(options, host.Services.GetRequiredService<IIngestClient>(), Console.Out, stop.Token).ConfigureAwait(false);
            Console.WriteLine("Everything is stored.");
            return 0;
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            Console.Error.WriteLine("Stopped halfway. The same command again adds what is missing.");
            return 1;
        }
        catch (Exception problem) when (problem is ValidationException or OptionsValidationException or StoringRefusedException)
        {
            Console.Error.WriteLine(problem.Message);
            return 1;
        }
        catch (Exception problem) when (problem is HttpRequestException or TimeoutException or Polly.ExecutionRejectedException)
        {
            Console.Error.WriteLine($"Not everything is stored. The same command again adds what is missing. {problem.Message}");
            return 1;
        }
        finally
        {
            Console.CancelKeyPress -= cancel;
        }
    }

    public static async Task StoreAsync(FillOptions options, IIngestClient client, TextWriter output, CancellationToken cancellationToken)
    {
        for (var number = 0; number < options.Weekends; number++)
        {
            var start = options.Start!.Value.ToUniversalTime().AddDays(7 * number);
            var simulation = options.Number(number);
            var (added, known) = (0L, 0L);
            var weekend = new Weekend(simulation);
            while (weekend.Next())
            {
                var race = weekend.Race;
                var began = start + TimeSpan.FromSeconds(weekend.Began);
                var uploads = options.Slots
                    .Select(slot =>
                    {
                        // Nobody's computer has the right time, and it is as wrong in every session of the weekend.
                        var now = began + TimeSpan.FromSeconds(new Draw(simulation.Seed).Between(-MostClockError, MostClockError, Purpose.Clock, slot));
                        return new Upload(client, new DriverView(simulation, race, slot, RecordingIdOf(simulation, race.Kind, slot, now), now), race);
                    })
                    .ToList();
                foreach (var upload in uploads)
                {
                    await upload.StartAsync(cancellationToken).ConfigureAwait(false);
                }

                var on = true;
                while (on)
                {
                    on = weekend.Advance();
                    foreach (var upload in uploads)
                    {
                        await upload.AdvanceAsync(cancellationToken).ConfigureAwait(false);
                    }
                }

                foreach (var upload in uploads)
                {
                    await upload.EndAsync(cancellationToken).ConfigureAwait(false);
                    (added, known) = (added + upload.Added, known + upload.Known);
                }
            }

            await output.WriteLineAsync(
                $"{start:yyyy-MM-dd}, {simulation.Circuit.TrackName}, {number + 1} of {options.Weekends}: {added:N0} samples added, {known:N0} were already there.").ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The same driver in the same race always gets the same id, so that storing it again adds nothing. A race with
    /// other computer drivers is another race. It begins with the time, as every version 7 does.
    /// </summary>
    private static Guid RecordingIdOf(SimulationOptions options, RaceRoomSession kind, int slot, DateTimeOffset start)
    {
        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(Encoding.UTF8.GetBytes(FormattableString.Invariant(
            $"{options.Scenario} {options.Seed} {options.Server} {options.Cars} {options.Minutes} {options.Track} {options.Session} {kind} {options.Clock} {start.UtcTicks} {slot} {string.Join(',', options.Computers.Order())}")), hash);
        Span<byte> id = stackalloc byte[16];
        Guid.CreateVersion7(start).TryWriteBytes(id, bigEndian: true, out _);
        hash[6..16].CopyTo(id[6..]);
        id[6] = (byte)(0x70 | (id[6] & 0x0F));
        id[8] = (byte)(0x80 | (id[8] & 0x3F));
        return new Guid(id, bigEndian: true);
    }

    /// <summary>What one driver's collector would have stored of the race.</summary>
    private sealed class Upload(IIngestClient client, DriverView view, Race race)
    {
        private double _nextStandings = race.Time + view.Moment * TimingRecorder.Interval.TotalSeconds;
        private readonly Guid _id = view.Session.RecordingId;
        private readonly TimingRecorder _recorder = new(view.Session);
        private readonly List<RaceRoomReading> _samples = [with(SamplesInABatch)];
        private readonly List<SessionTiming> _timing = [with(TimingInABatch)];

        public long Added { get; private set; }

        public long Known { get; private set; }

        public Task StartAsync(CancellationToken ct) =>
            client.CreateRecordingAsync(CollectorRequestMapper.ToRecordingCreateRequest(view.Session), ct);

        public async Task AdvanceAsync(CancellationToken ct)
        {
            view.Advance();
            while (view.NextSample() is { } sample)
            {
                _samples.Add(sample);
            }

            if (_samples.Count >= SamplesInABatch)
            {
                await SendSamplesAsync(ct).ConfigureAwait(false);
            }

            if (view.NextLap() is { } lap)
            {
                await SendSamplesAsync(ct).ConfigureAwait(false);
                await client.RecordLapAsync(_id, CollectorRequestMapper.ToLapCompletedRequest(lap), ct).ConfigureAwait(false);
            }

            if (race.Time < _nextStandings)
            {
                return;
            }

            _nextStandings += TimingRecorder.Interval.TotalSeconds;
            if (_recorder.Add(view.Standings()) is { } timing)
            {
                _timing.Add(timing);
                if (_timing.Count >= TimingInABatch)
                {
                    await SendTimingAsync(ct).ConfigureAwait(false);
                }
            }
        }

        public async Task EndAsync(CancellationToken ct)
        {
            if (_recorder.Finish() is { } last)
            {
                _timing.Add(last);
            }

            await SendSamplesAsync(ct).ConfigureAwait(false);
            await SendTimingAsync(ct).ConfigureAwait(false);
            await client.UpdateRecordingAsync(_id, CollectorRequestMapper.ToRecordingEndedRequest(view.Now), ct).ConfigureAwait(false);
        }

        private async Task SendSamplesAsync(CancellationToken ct)
        {
            if (_samples.Count == 0)
            {
                return;
            }

            var result = await client.UploadTelemetryBatchAsync(
                _id, new TelemetryBatchRequest<RaceRoomReading>(SchemaVersion.Current, _id, [.. _samples]), ct).ConfigureAwait(false);
            Added += result.Accepted;
            Known += result.Duplicates;
            _samples.Clear();
        }

        private async Task SendTimingAsync(CancellationToken ct)
        {
            if (_timing.Count == 0)
            {
                return;
            }

            await client.UploadTimingBatchAsync(_id, TimingRecorder.ToRequest(_id, _timing), ct).ConfigureAwait(false);
            _timing.Clear();
        }
    }
}
