using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using RaceIntelligence.Read.Api.Shared;
using Shouldly;

namespace RaceIntelligence.Read.Api.Tests;

/// <summary>An answer that is too large to keep in memory is sent as if nobody had asked for a tag.</summary>
public sealed class LargeAnswerTests
{
    // The quotes are two bytes.
    [Theory]
    [InlineData(SameAnswer.Most - 2, 1, true)]
    [InlineData(SameAnswer.Most - 1, 1, false)]
    [InlineData(1000, SameAnswer.Most / 1000, false)]
    public async Task Only_an_answer_that_fits_has_a_tag_and_both_are_complete(int length, int count, bool isKept)
    {
        object answer = count == 1 ? new string('a', length) : Enumerable.Repeat(new string('a', length), count).ToArray();
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        await using var app = builder.Build();
        app.Urls.Add("http://127.0.0.1:0");
        app.MapGet("/", () => TypedResults.Ok(answer)).NotSentTwice();
        app.MapGet("/plain", () => TypedResults.Ok(answer));
        await app.StartAsync(TestContext.Current.CancellationToken);
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };

        using var response = await client.GetAsync("/", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (response.Headers.ETag is not null).ShouldBe(isKept);
        response.Content.Headers.ContentType.ShouldBe(MediaTypeHeaderValue.Parse("application/json; charset=utf-8"));
        var body = await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken);
        var plain = await client.GetByteArrayAsync("/plain", TestContext.Current.CancellationToken);
        // Not with ShouldBe on the bytes, which would print all of them.
        HashOf(body).ShouldBe(HashOf(JsonSerializer.SerializeToUtf8Bytes(answer)));
        HashOf(plain).ShouldBe(HashOf(body));
    }

    private static string HashOf(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
}
