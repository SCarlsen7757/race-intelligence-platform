using RaceIntelligence.Identity.Api.Auth;
using RaceIntelligence.Identity.Api.Features.CreateAlias;
using RaceIntelligence.Identity.Api.Features.CreateFirstAdmin;
using RaceIntelligence.Identity.Api.Features.CreatePerson;
using RaceIntelligence.Identity.Api.Features.DeleteAlias;
using RaceIntelligence.Identity.Api.Features.GetAccount;
using RaceIntelligence.Identity.Api.Features.GetPerson;
using RaceIntelligence.Identity.Api.Features.IssueKey;
using RaceIntelligence.Identity.Api.Features.ListAliases;
using RaceIntelligence.Identity.Api.Features.ListPeople;
using RaceIntelligence.Identity.Api.Features.ListSims;
using RaceIntelligence.Identity.Api.Features.ResolveKey;
using RaceIntelligence.Identity.Api.Features.RevokeKey;
using RaceIntelligence.Identity.Api.Features.SetUploadPermission;
using RaceIntelligence.Identity.Api.Features.SignIn;
using RaceIntelligence.Identity.Api.Features.SignOut;
using RaceIntelligence.Identity.Api.Features.UpdatePerson;

namespace RaceIntelligence.Identity.Api;

public static class IdentityFeatures
{
    public static void MapIdentityFeatures(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var portal = app.MapGroup("/api/v1").AddEndpointFilter<SameOriginFilter>();

        var anyone = portal.MapGroup("").AllowAnonymous();
        anyone.MapGetAccount();
        anyone.MapCreateFirstAdmin();
        anyone.MapSignIn();

        var admins = portal.MapGroup("").RequireAuthorization();
        admins.MapSignOut();
        admins.MapListSims();
        admins.MapListPeople();
        admins.MapGetPerson();
        admins.MapCreatePerson();
        admins.MapUpdatePerson();
        admins.MapCreateAlias();
        admins.MapDeleteAlias();
        admins.MapListAliases();
        admins.MapSetUploadPermission();
        admins.MapIssueKey();
        admins.MapRevokeKey();

        var services = app.MapGroup("/service/v1").AllowAnonymous().AddEndpointFilter<ServiceKeyFilter>();
        services.MapResolveKey();
    }
}
