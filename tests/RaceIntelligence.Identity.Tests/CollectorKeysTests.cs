using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using RaceIntelligence.Identity.Client;
using RaceIntelligence.Identity.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Identity.Tests;

/// <summary>How the ingest APIs and the hub ask about keys, and what they remember.</summary>
public sealed class CollectorKeysTests : IDisposable
{
    private static readonly CollectorOwner Owner =
        new(Guid.NewGuid(), Guid.NewGuid(), "Driver", "Laptop", ["raceroom"], [new SimAccount("raceroom", "77")]);

    private readonly FakeTimeProvider _clock = new();
    private readonly FakeIdentity _identity = new();
    private readonly CollectorKeys _keys;

    public CollectorKeysTests() =>
        _keys = new(new HttpClient(_identity) { BaseAddress = new Uri("http://identity.test/") }, _clock, NullLogger<CollectorKeys>.Instance);

    public void Dispose() => _keys.Dispose();

    [Fact]
    public async Task An_allowed_key_is_asked_about_again_only_after_a_while()
    {
        _identity.Answer = Allowed;
        await CheckAsync<KeyAllowed>();
        await CheckAsync<KeyAllowed>();
        _identity.Questions.ShouldBe(1);

        _clock.Advance(CollectorKeys.FreshFor);
        await CheckAsync<KeyAllowed>();
        _identity.Questions.ShouldBe(2);
    }

    [Fact]
    public async Task A_revoked_key_stops_working_when_it_is_asked_about_again()
    {
        _identity.Answer = Allowed;
        await CheckAsync<KeyAllowed>();

        _identity.Answer = Refused;
        _clock.Advance(CollectorKeys.FreshFor);
        await CheckAsync<KeyRefused>();

        // And it is forgotten, so losing the identity service does not bring it back.
        _identity.Answer = Down;
        await CheckAsync<KeyCheckUnavailable>();
    }

    [Fact]
    public async Task A_known_key_keeps_working_while_the_identity_service_is_down()
    {
        _identity.Answer = Allowed;
        await CheckAsync<KeyAllowed>();

        _identity.Answer = Down;
        _clock.Advance(TimeSpan.FromHours(3));
        await CheckAsync<KeyAllowed>();
        await CheckAsync<KeyAllowed>();
        _identity.Questions.ShouldBe(2, "a service that is down must not be asked for every upload");

        _identity.Answer = Refused;
        _clock.Advance(CollectorKeys.RetryAfter);
        await CheckAsync<KeyRefused>();
    }

    /// <summary>A collector gives its session up when it is refused, so only a real refusal may say so.</summary>
    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.Redirect)]
    public async Task A_problem_between_the_services_is_not_a_refusal(HttpStatusCode status)
    {
        _identity.Answer = () => new HttpResponseMessage(status);
        await CheckAsync<KeyCheckUnavailable>();
    }

    [Theory]
    [InlineData("<html>Sign in to the hotel network</html>")]
    [InlineData("{}")]
    [InlineData("""{"accepted":true}""")]
    [InlineData("null")]
    public async Task An_answer_from_something_else_is_not_a_refusal(string body)
    {
        _identity.Answer = () => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json"),
        };
        await CheckAsync<KeyCheckUnavailable>();
    }

    [Fact]
    public async Task Requests_that_arrive_together_ask_once()
    {
        var release = new TaskCompletionSource();
        _identity.Before = release.Task;
        _identity.Answer = Allowed;

        var checks = Enumerable.Range(0, 20).Select(_ => CheckAsync<KeyAllowed>()).ToList();
        release.SetResult();
        await Task.WhenAll(checks);

        _identity.Questions.ShouldBe(1);
    }

    [Fact]
    public async Task A_caller_that_gives_up_does_not_take_the_answer_from_the_others()
    {
        var release = new TaskCompletionSource();
        _identity.Before = release.Task;
        _identity.Answer = Allowed;
        using var impatient = new CancellationTokenSource();

        var first = _keys.CheckAsync("a-key", impatient.Token).AsTask();
        var second = CheckAsync<KeyAllowed>();
        await impatient.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(first);
        release.SetResult();

        await second;
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task No_key_is_refused_without_asking(string? key)
    {
        (await _keys.CheckAsync(key, CancellationToken.None)).Value.ShouldBeOfType<KeyRefused>();
        _identity.Questions.ShouldBe(0);
    }

    [Theory]
    [InlineData("raceroom", "77", false)]
    [InlineData("raceroom", "78", true)]
    [InlineData("raceroom", null, false)]
    [InlineData("another-sim", "78", false)]
    public void Only_an_account_that_differs_from_the_linked_ones_belongs_to_someone_else(string sim, string? reported, bool other) =>
        Owner.IsOtherAccount(sim, reported).ShouldBe(other);

    private async Task CheckAsync<TExpected>() =>
        (await _keys.CheckAsync("a-key", CancellationToken.None)).Value.ShouldBeOfType<TExpected>();

    private static HttpResponseMessage Allowed() => Answered(new ResolveKeyResponse { Accepted = true, Owner = Owner });

    private static HttpResponseMessage Refused() => Answered(new ResolveKeyResponse { Accepted = false });

    private static HttpResponseMessage Down() => throw new HttpRequestException("Connection refused");

    private static HttpResponseMessage Answered(ResolveKeyResponse answer) =>
        new(HttpStatusCode.OK) { Content = JsonContent.Create(answer) };

    private sealed class FakeIdentity : HttpMessageHandler
    {
        private int _questions;

        public int Questions => _questions;

        public Task Before { get; set; } = Task.CompletedTask;

        public Func<HttpResponseMessage> Answer { get; set; } = Down;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref _questions);
            await Before.WaitAsync(ct);
            return Answer();
        }
    }
}

/// <summary>The same client against the real service.</summary>
[Collection(IdentityPostgresCollection.Name)]
public sealed class CollectorKeysServiceTests(IdentityPostgresFixture fixture)
{
    [Fact]
    public async Task The_service_confirms_an_issued_key_and_refuses_an_unknown_one()
    {
        var admin = fixture.Admin();
        var id = await admin.CreatePersonAsync("Uploader");
        var issued = await admin.IssueKeyAsync(id);
        using var keys = Client(IdentityApp.ServiceKey);

        (await keys.CheckAsync(issued.Secret, CancellationToken.None)).Value
            .ShouldBeOfType<KeyAllowed>().Owner.PersonId.ShouldBe(id);
        (await keys.CheckAsync(CollectorKeyFormat.Create(), CancellationToken.None)).Value.ShouldBeOfType<KeyRefused>();
    }

    [Fact]
    public async Task A_wrong_service_key_does_not_refuse_any_collector()
    {
        using var keys = Client("not-the-service-key");

        (await keys.CheckAsync(CollectorKeyFormat.Create(), CancellationToken.None)).Value.ShouldBeOfType<KeyCheckUnavailable>();
    }

    private CollectorKeys Client(string serviceKey) =>
        new(fixture.App().CreateService(serviceKey), TimeProvider.System, NullLogger<CollectorKeys>.Instance);
}
