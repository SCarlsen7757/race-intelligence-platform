using System.Text.Json;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace RaceIntelligence.Persistence.RaceRoom.Converters;

/// <summary>
/// Shared EF Core value conversion for <see cref="JsonElement"/>-shaped columns (jsonb).
/// </summary>
/// <remarks>
/// <para>
/// <b>Why a converter alone is not enough.</b> <see cref="JsonElement"/> is a struct around its
/// <see cref="JsonDocument"/> and has no equality of its own, so the same text that was read twice is not equal.
/// The comparer makes it equal, and setting a property to the text it already has is then not a change.
/// </para>
/// <para>
/// It compares the text and not the meaning, which is cheap: <c>{"a":1}</c> and <c>{ "a": 1 }</c> are different.
/// PostgreSQL gives a value back with its own order of keys and spaces, so sending the original text again is an
/// update that changes nothing.
/// </para>
/// </remarks>
public static class JsonElementConverter
{
    /// <summary>Converts a <see cref="JsonElement"/> column to/from its jsonb <see cref="string"/> representation.</summary>
    public static readonly ValueConverter<JsonElement, string> Converter = new(
        value => Serialize(value),
        text => Deserialize(text));

    /// <summary>Structural comparer for <see cref="JsonElement"/> columns. See remarks on why this is required.</summary>
    public static readonly ValueComparer<JsonElement> Comparer = new(
        (left, right) => RawTextEquals(left, right),
        value => value.GetRawText().GetHashCode(StringComparison.Ordinal),
        value => Snapshot(value));

    private static bool RawTextEquals(JsonElement left, JsonElement right) => left.GetRawText() == right.GetRawText();

    /// <summary>
    /// Serializes a <see cref="JsonElement"/> to the raw jsonb text Postgres should store. A
    /// default/<see langword="undefined"/> element (e.g. an uninitialized <c>required</c> property
    /// on a Core record that was never explicitly set) is written as JSON <c>null</c> rather than
    /// throwing.
    /// </summary>
    private static string Serialize(JsonElement value) => value.ValueKind == JsonValueKind.Undefined ? "null" : value.GetRawText();

    /// <summary>
    /// Parses a jsonb column back into a <see cref="JsonElement"/>. The element is cloned off the
    /// parsed document so that document can be disposed here and its pooled buffers returned —
    /// returning <c>RootElement</c> directly would keep every materialized document alive until the
    /// GC got to it, because a <see cref="JsonElement"/> holds a reference to its parent.
    /// </summary>
    private static JsonElement Deserialize(string text)
    {
        using var document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    /// <summary>
    /// Produces the change tracker's original-values snapshot. <see cref="JsonElement.Clone"/>
    /// detaches the value from a document that may later be disposed; where the parent is already
    /// non-disposable it returns the element unchanged, which is safe because a
    /// <see cref="JsonDocument"/>'s contents cannot be mutated after parsing.
    /// </summary>
    private static JsonElement Snapshot(JsonElement value) => value.Clone();
}
