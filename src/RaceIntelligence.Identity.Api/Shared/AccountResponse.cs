namespace RaceIntelligence.Identity.Api.Shared;

/// <param name="UserName">The signed-in admin, or <see langword="null"/> if nobody is signed in.</param>
/// <param name="NeedsSetup">There is no admin yet, so the first one has to be created.</param>
public sealed record AccountResponse(string? UserName, bool NeedsSetup);
