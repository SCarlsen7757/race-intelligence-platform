using RaceIntelligence.Core.Storage;
using RaceIntelligence.Ingest.Api.Shared;

namespace RaceIntelligence.Ingest.Api.Auth;

/// <summary>Lets only the driver who uploaded a session add to it. Guards every route with a session id.</summary>
internal sealed class OwnSessionFilter(ISessionWriter sessions) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var id = Guid.Parse((string)http.GetRouteValue("id")!);

        var uploader = await sessions.FindUploaderAsync(id, http.RequestAborted).ConfigureAwait(false);
        if (uploader is null)
        {
            return ProblemResults.SessionNotFound(id);
        }

        return uploader == http.GetCollector().PersonId
            ? await next(context).ConfigureAwait(false)
            : ProblemResults.SessionOfAnotherDriver(id);
    }
}
