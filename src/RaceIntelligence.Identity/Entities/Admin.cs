using Microsoft.AspNetCore.Identity;

namespace RaceIntelligence.Identity.Entities;

/// <summary>Someone who can sign in to the admin portal. Drivers have no login.</summary>
public sealed class Admin : IdentityUser<Guid>;
