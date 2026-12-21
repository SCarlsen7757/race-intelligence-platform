using RaceIntelligence.Identity.Api.Auth;
using RaceIntelligence.Identity.Api.Features.CreateAlias;
using RaceIntelligence.Identity.Api.Features.CreatePerson;
using RaceIntelligence.Identity.Api.Features.DeleteAlias;
using RaceIntelligence.Identity.Api.Features.GetPerson;
using RaceIntelligence.Identity.Api.Features.ListAliases;
using RaceIntelligence.Identity.Api.Features.ListPeople;

namespace RaceIntelligence.Identity.Api;

public static class IdentityFeatures
{
    public static void MapIdentityFeatures(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var group = app.MapGroup("/api/v1").AddEndpointFilter<ApiKeyFilter>();
        group.MapListPeople();
        group.MapGetPerson();
        group.MapCreatePerson();
        group.MapCreateAlias();
        group.MapDeleteAlias();
        group.MapListAliases();
    }
}
