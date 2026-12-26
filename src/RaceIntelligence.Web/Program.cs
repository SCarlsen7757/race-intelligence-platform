using RaceIntelligence.Web;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

// Logging, service discovery, resilience, health checks (/health, /alive), and OpenTelemetry.
builder.AddServiceDefaults();

builder.Services.AddProblemAnswers();

builder.Services.AddLiveHub(builder.Configuration);

var app = builder.Build();

app.UseSerilogRequestLogging();
app.UseProblemAnswers();

app.UseLiveHub();

app.MapDefaultEndpoints();
app.MapLiveFeatures();

// This host serves no UI. Each game's dashboard is a Node service of its own (web/apps), and the gateway passes
// the sockets on to this hub without that service in between.
//
// So there is no static-file middleware and no SPA fallback here, and an unmatched request is a
// plain 404. That is worth having on its own: with a fallback, a typo in a fetch URL came back as
// 200 and a page of HTML, which is a far worse thing to debug than a status code.
app.Run();

/// <summary>Entry point partial, exposed so test hosts can reference this assembly's <c>Program</c>.</summary>
public partial class Program;
