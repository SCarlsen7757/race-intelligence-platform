using System.Buffers;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace RaceIntelligence.Live.Contracts.View;

/// <summary>
/// Writes the rows of the timing as a table: the names of the fields once, and then only values.
/// <c>{"columns":["driverKey","position"],"rows":[["7",1],["12",null]]}</c>
/// </summary>
/// <remarks>
/// <para>
/// The timing is small on the network because it is compressed, and nearly all of it was in the timing before it.
/// The compression finds that only within the last 32 KB. With every name in every row, 52 cars and the telemetry of
/// one driver were more than that, and each timing cost over four times as much as with 50 cars.
/// </para>
/// <para>
/// The names and the values come from the same list, so they can't get out of order, and a new field of
/// <see cref="TowerRow"/> is sent without a change here. What is not known is null in a row, as leaving it out would
/// move the values after it. <c>readMessage.ts</c> makes rows of it again.
/// </para>
/// </remarks>
internal sealed class TowerRowsConverter : JsonConverter<IReadOnlyList<TowerRow>>
{
    private Column[]? _columns;

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, IReadOnlyList<TowerRow> value, JsonSerializerOptions options)
    {
        var columns = _columns ??= [.. options.GetTypeInfo(typeof(TowerRow)).Properties.Select(field => Column.Of(field, options))];

        writer.WriteStartObject();
        writer.WriteStartArray("columns");
        foreach (var column in columns)
        {
            writer.WriteStringValue(column.Name);
        }

        writer.WriteEndArray();
        writer.WriteStartArray("rows");
        foreach (var row in value)
        {
            writer.WriteStartArray();
            foreach (var column in columns)
            {
                column.Write(writer, row, options);
            }

            writer.WriteEndArray();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    /// <summary>Reads what the keeper sent to a hub.</summary>
    public override IReadOnlyList<TowerRow> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var table = JsonDocument.ParseValue(ref reader);
        string[] columns = [.. table.RootElement.GetProperty("columns").EnumerateArray().Select(name => name.GetString()!)];

        var rows = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(rows))
        {
            writer.WriteStartArray();
            foreach (var row in table.RootElement.GetProperty("rows").EnumerateArray())
            {
                if (row.GetArrayLength() != columns.Length)
                {
                    throw new JsonException($"A row of the timing has {row.GetArrayLength()} values for {columns.Length} columns.");
                }

                writer.WriteStartObject();
                foreach (var (name, value) in columns.Zip(row.EnumerateArray()))
                {
                    writer.WritePropertyName(name);
                    value.WriteTo(writer);
                }

                writer.WriteEndObject();
            }

            writer.WriteEndArray();
        }

        return JsonSerializer.Deserialize<TowerRow[]>(rows.WrittenSpan, options)!;
    }

    /// <summary>One field of a row, with its name.</summary>
    private abstract class Column(string name)
    {
        public string Name => name;

        public abstract void Write(Utf8JsonWriter writer, TowerRow row, JsonSerializerOptions options);

        public static Column Of(JsonPropertyInfo field, JsonSerializerOptions options) =>
            (Column)Activator.CreateInstance(typeof(Column<>).MakeGenericType(field.PropertyType), field, options)!;
    }

    /// <summary>Knows the type, so that a number isn't put on the heap to be written. Every viewer's timing is written by itself.</summary>
    private sealed class Column<T>(JsonPropertyInfo field, JsonSerializerOptions options) : Column(field.Name)
    {
        private readonly Func<TowerRow, T> _valueOf =
            ((PropertyInfo)field.AttributeProvider!).GetMethod!.CreateDelegate<Func<TowerRow, T>>();

        private readonly JsonConverter<T> _converter = (JsonConverter<T>)options.GetConverter(typeof(T));

        public override void Write(Utf8JsonWriter writer, TowerRow row, JsonSerializerOptions options)
        {
            if (_valueOf(row) is { } value)
            {
                _converter.Write(writer, value, options);
            }
            else
            {
                writer.WriteNullValue();
            }
        }
    }
}
