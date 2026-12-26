using RaceIntelligence.Identity.Api.Auth;
using RaceIntelligence.Identity.Api.Features.CreateAlias;
using RaceIntelligence.Identity.Api.Features.CreateFirstAdmin;
using RaceIntelligence.Identity.Api.Features.CreatePerson;
using RaceIntelligence.Identity.Api.Features.DeleteAlias;
using RaceIntelligence.Identity.Api.Features.GetAccount;
using RaceIntelligence.Identity.Api.Features.GetPerson;
using RaceIntelligence.Identity.Api.Features.IssueKey;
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

        var portal = app.MapGroup($"{Portal.Path}/api/v1").AddEndpointFilter<SameOriginFilter>();

        var anyone = portal.MapGroup("").AllowAnonymous();
        anyone.MapGetAccount();
        anyone.MapCreateFirstAdmin();
        anyone.MapSignIn();
        // Also when the login has ended by itself.
        anyone.MapSignOut();

        var admins = portal.MapGroup("").RequireAuthorization();
        admins.MapListPeople();
        admins.MapGetPerson();
        admins.MapCreatePerson();
        admins.MapUpdatePerson();
        admins.MapCreateAlias();
        admins.MapDeleteAlias();
        admins.MapSetUploadPermission();
        admins.MapIssueKey();
        admins.MapRevokeKey();

        // For the landing page too, which is open to all.
        app.MapGroup("").AllowAnonymous().MapListSims();

        var services = app.MapGroup("/service/v1").AllowAnonymous().AddEndpointFilter<ServiceKeyFilter>();
        services.MapResolveKey();
    }
}
