using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using RaceIntelligence.Collector.Plugins.Live.Tests.Support;
using RaceIntelligence.Collector.TestSupport;
using RaceIntelligence.Live.Contracts.Publish;
using Shouldly;

namespace RaceIntelligence.Collector.Plugins.Live.Tests;

/// <summary>
/// The observer's own job: when each rate is due, and whose car it is. A sample describes a car, and
/// only the session knows the driver in it.
/// </summary>
public sealed class LiveObserverTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-08-17T10:00:00Z", null);

    private readonly FakeTimeProvider _clock = new(Now);
    private readonly RecordingLiveOutbox _outbox = new();
    private readonly FakeProjection _projection = new();
    private readonly LiveObserver<FakeSample> _observer;

    public LiveObserverTests() => _observer = new(
        _outbox,
        _projection,
        Options.Create(new LiveOptions
        {
            BaseUrl = "https://home-server:5444/",
            ApiKey = "key",
            MediumInterval = TimeSpan.FromSeconds(1),
            SlowInterval = TimeSpan.FromSeconds(2),
        }),
        _clock);

    private IEnumerable<LiveRate> PublishedRates => _outbox.PublishedCarFrames.Select(frame => frame.Rate);

    [Fact]
    public async Task Each_rate_goes_out_when_it_is_due()
    {
        var ct = TestContext.Current.CancellationToken;
        var session = SessionInfoFactory.Create();
        await _observer.OnSessionStartedAsync(session, ct);

        _observer.OnSample(FakeSample.Create(session.RecordingId, 0), ct);
        PublishedRates.ShouldBe([LiveRate.Fast, LiveRate.Medium, LiveRate.Slow], "a new session shows everything at once");

        _observer.OnSample(FakeSample.Create(session.RecordingId, 1), ct);
        PublishedRates.Skip(3).ShouldBe([LiveRate.Fast]);

        _clock.Advance(TimeSpan.FromSeconds(1));
        _observer.OnSample(FakeSample.Create(session.RecordingId, 2), ct);
        PublishedRates.Skip(4).ShouldBe([LiveRate.Fast, LiveRate.Medium]);

        _clock.Advance(TimeSpan.FromSeconds(1));
        _observer.OnSample(FakeSample.Create(session.RecordingId, 3), ct);
        PublishedRates.Skip(6).ShouldBe([LiveRate.Fast, LiveRate.Medium, LiveRate.Slow]);
    }

    [Fact]
    public async Task A_frame_carries_the_sessions_driver_and_the_samples_own_time()
    {
        var ct = TestContext.Current.CancellationToken;
        var session = SessionInfoFactory.Create();
        var sample = FakeSample.Create(session.RecordingId);

        await _observer.OnSessionStartedAsync(session, ct);
        _observer.OnSample(sample, ct);

        var frame = _outbox.PublishedCarFrames[0];
        frame.RecordingId.ShouldBe(session.RecordingId);
        frame.SimDriverId.ShouldBe(session.SimDriverId);
        frame.CapturedAtUtc.ShouldBe(sample.Timestamp);
        Encoding.UTF8.GetString(frame.Payload.Span).ShouldBe("""{"headingDegrees":90.5}""");
    }

    /// <summary>
    /// Between sessions there is no driver to name, and using the previous session's would put one
    /// driver's car on another driver's row.
    /// </summary>
    [Fact]
    public async Task A_frame_after_the_session_ended_names_no_driver()
    {
        var ct = TestContext.Current.CancellationToken;
        var session = SessionInfoFactory.Create();

        await _observer.OnSessionStartedAsync(session, ct);
        await _observer.OnSessionEndedAsync(session.RecordingId, Now, ct);
        _observer.OnSample(FakeSample.Create(session.RecordingId), ct);

        _outbox.PublishedCarFrames.ShouldAllBe(frame => frame.SimDriverId == null);
    }

    [Fact]
    public async Task A_new_session_resets_the_projection()
    {
        await _observer.OnSessionStartedAsync(SessionInfoFactory.Create(), TestContext.Current.CancellationToken);

        _projection.Resets.ShouldBe(1);
    }

    [Fact]
    public void A_projection_with_nothing_to_say_sends_nothing()
    {
        _projection.IsSilent = true;

        _observer.OnSample(FakeSample.Create(Guid.NewGuid()), TestContext.Current.CancellationToken);

        _outbox.PublishedCarFrames.ShouldBeEmpty();
    }

    private sealed class FakeProjection : ILiveProjection<FakeSample>
    {
        public int Resets { get; private set; }

        public bool IsSilent { get; set; }

        public void Reset() => Resets++;

        public byte[]? Project(FakeSample sample, LiveRate rate) =>
            IsSilent ? null : JsonSerializer.SerializeToUtf8Bytes(new { headingDegrees = sample.HeadingDegrees });
    }
}
