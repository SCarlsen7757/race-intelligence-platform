using RaceIntelligence.Identity.Entities;

namespace RaceIntelligence.Identity.Api.Shared;

/// <summary>One simulator identity, as the registry reports it.</summary>
public sealed record AliasResponse(string SimKey, string SimDriverId, DateTimeOffset CreatedAt);

/// <summary>A collector key, without anything that could be used as one.</summary>
public sealed record KeyResponse(Guid Id, string Label, DateTimeOffset CreatedAt, DateTimeOffset? RevokedAt);

/// <summary>One person, every simulator they are known in, and what they may upload with.</summary>
public sealed record PersonResponse(
    Guid Id,
    string DisplayName,
    DateTimeOffset CreatedAt,
    IReadOnlyList<AliasResponse> Aliases,
    IReadOnlyList<string> UploadSims,
    IReadOnlyList<KeyResponse> Keys);

internal static class PersonMapping
{
    internal static AliasResponse ToResponse(PersonSimAlias alias) =>
        new(alias.SimKey, alias.SimDriverId, alias.CreatedAt);

    internal static KeyResponse ToResponse(CollectorKey key) =>
        new(key.Id, key.Label, key.CreatedAt, key.RevokedAt);

    internal static PersonResponse ToResponse(Person person) => new(
        person.Id,
        person.DisplayName,
        person.CreatedAt,
        person.Aliases
            .OrderBy(a => a.SimKey, StringComparer.Ordinal)
            .ThenBy(a => a.SimDriverId, StringComparer.Ordinal)
            .Select(ToResponse)
            .ToList(),
        [.. person.UploadPermissions.Select(u => u.SimKey).Order(StringComparer.Ordinal)],
        [.. person.Keys.OrderByDescending(k => k.CreatedAt).ThenBy(k => k.Id).Select(ToResponse)]);
}
