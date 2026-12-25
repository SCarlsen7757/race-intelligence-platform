using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Shouldly;

namespace RaceIntelligence.Identity.Tests;

/// <summary>What every service has in common, as it is in production.</summary>
public sealed class ServiceDefaultsTests
{
    [Theory]
    [InlineData("GET", "/nothing", HttpStatusCode.NotFound, null)]
    [InlineData("GET", "/fails", HttpStatusCode.InternalServerError, null)]
    [InlineData("POST", "/laps", HttpStatusCode.BadRequest, "$.number")]
    public async Task An_error_that_no_endpoint_answers_is_a_problem_as_well(
        string method, string path, HttpStatusCode status, string? reason)
    {
        await using var service = await StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(service.App.Urls.Single()) };
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (method == "POST")
        {
            request.Content = new StringContent("""{"number":"four"}""", Encoding.UTF8, "application/json");
        }

        using var answer = await client.SendAsync(request, TestContext.Current.CancellationToken);

        answer.StatusCode.ShouldBe(status);
        var problem = await answer.Content.ReadFromJsonAsync<ProblemDetails>(TestContext.Current.CancellationToken);
        problem.ShouldNotBeNull().Title.ShouldNotBeNullOrEmpty();
        if (reason is not null)
        {
            problem.Detail.ShouldNotBeNull().ShouldContain(reason);
        }

        (problem.Detail ?? "").ShouldNotContain("secret", customMessage: "what went wrong inside is only for the log");
        service.Lines.Any(line => line.Level >= LogLevel.Error).ShouldBe(status is HttpStatusCode.InternalServerError);
    }

    [Fact]
    public async Task Providers_such_as_OpenTelemetry_get_the_log_without_the_frameworks_own_lines()
    {
        await using var service = await StartAsync(("Serilog:MinimumLevel:Override:Chatty", "Warning"));
        var loggers = service.App.Services.GetRequiredService<ILoggerFactory>();

        loggers.CreateLogger("Ours").LogInformation("Stored lap {Lap}", 4);
        loggers.CreateLogger("Microsoft.EntityFrameworkCore.Database.Command").LogInformation("SELECT");
        loggers.CreateLogger("Chatty").LogInformation("A setting silences this one.");

        service.Lines.Where(line => line.Category is "Ours" or "Chatty" || line.Category.Contains("EntityFramework"))
            .ShouldHaveSingleItem().Text.ShouldBe("Stored lap 4");
    }

    private static async Task<Service> StartAsync(params (string Name, string Value)[] settings)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        foreach (var (name, value) in settings)
        {
            builder.Configuration[name] = value;
        }

        var lines = new Lines();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.AddServiceDefaults();
        builder.Logging.AddProvider(lines);
        builder.Services.AddProblemAnswers();
        var app = builder.Build();
        app.UseProblemAnswers();
        app.MapGet("/fails", string () => throw new InvalidOperationException("the secret reason"));
        app.MapPost("/laps", (Lap lap) => lap.Number);
        await app.StartAsync(TestContext.Current.CancellationToken);
        return new Service(app, lines);
    }

    private sealed record Lap(int Number);

    private sealed record Line(string Category, LogLevel Level, string Text);

    private sealed record Service(WebApplication App, Lines Log) : IAsyncDisposable
    {
        public IReadOnlyList<Line> Lines => [.. Log.All];

        public ValueTask DisposeAsync() => App.DisposeAsync();
    }

    private sealed class Lines : ILoggerProvider
    {
        public ConcurrentQueue<Line> All { get; } = [];

        public ILogger CreateLogger(string categoryName) => new Logger(categoryName, All);

        public void Dispose()
        {
        }

        private sealed class Logger(string category, ConcurrentQueue<Line> lines) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                lines.Enqueue(new Line(category, logLevel, formatter(state, exception)));
        }
    }
}
