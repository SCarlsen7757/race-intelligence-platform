using RaceIntelligence.Core.Storage;
using RaceIntelligence.Ingest.Api.Shared;

namespace RaceIntelligence.Ingest.Api.Auth;

/// <summary>Lets only the driver who made a recording add to it. Guards every route with the id of one.</summary>
internal sealed class OwnRecordingFilter(IRecordingWriter recordings) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var id = Guid.Parse((string)http.GetRouteValue("id")!);

        var uploader = await recordings.FindUploaderAsync(id, http.RequestAborted).ConfigureAwait(false);
        if (uploader is null)
        {
            return ProblemResults.RecordingNotFound(id);
        }

        return uploader == http.GetCollector().PersonId
            ? await next(context).ConfigureAwait(false)
            : ProblemResults.RecordingOfAnotherDriver(id);
    }
}
