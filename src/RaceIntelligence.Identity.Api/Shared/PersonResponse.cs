using RaceIntelligence.Identity.Entities;

namespace RaceIntelligence.Identity.Api.Shared;

/// <summary>One simulator identity, as the registry reports it.</summary>
public sealed record AliasResponse(string SimKey, string SimDriverId, DateTimeOffset CreatedAt);

/// <summary>One person and every simulator they are known in.</summary>
public sealed record PersonResponse(
    Guid Id,
    string DisplayName,
    DateTimeOffset CreatedAt,
    IReadOnlyList<AliasResponse> Aliases);

internal static class PersonMapping
{
    internal static AliasResponse ToResponse(PersonSimAlias alias) =>
        new(alias.SimKey, alias.SimDriverId, alias.CreatedAt);

    internal static PersonResponse ToResponse(Person person) => new(
        person.Id,
        person.DisplayName,
        person.CreatedAt,
        person.Aliases
            .OrderBy(a => a.SimKey, StringComparer.Ordinal)
            .ThenBy(a => a.SimDriverId, StringComparer.Ordinal)
            .Select(ToResponse)
            .ToList());
}
