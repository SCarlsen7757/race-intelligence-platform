using System.Text.Json;
using RaceIntelligence.Persistence.RaceRoom.Converters;
using Shouldly;

namespace RaceIntelligence.Persistence.RaceRoom.Tests;

/// <summary>
/// Pure unit tests for the EF Core value converters and comparers.
/// </summary>
/// <remarks>
/// These need no database, so unlike the Testcontainers-backed suites they run everywhere —
/// including CI without a container runtime. A broken comparer fails silently: it produces an UPDATE
/// for a row that did not change.
/// </remarks>
public class ConverterTests
{
    private static JsonElement Json(string raw) => JsonDocument.Parse(raw).RootElement.Clone();

    [Fact]
    public void JsonElement_round_trips_through_the_converter()
    {
        var original = Json("""{"ERSMode":3,"HybridBattery":0.72}""");

        var serialized = JsonElementConverter.Converter.ConvertToProvider(original) as string;
        var restored = (JsonElement)JsonElementConverter.Converter.ConvertFromProvider(serialized!)!;

        restored.GetProperty("ERSMode").GetInt32().ShouldBe(3);
        restored.GetProperty("HybridBattery").GetDouble().ShouldBe(0.72);
    }

    [Fact]
    public void Comparer_treats_structurally_equal_elements_as_equal()
    {
        // This is the regression guard for the "every entity looks permanently modified" bug:
        // materialization always produces a fresh JsonElement instance, so reference equality
        // would report a change on every load.
        var left = Json("""{"a":1,"b":[2,3]}""");
        var right = Json("""{"a":1,"b":[2,3]}""");

        // JsonElement has no value-based Equals override, so the comparer EF would use by default
        // does NOT see these as equal — which is precisely why the explicit comparer is required.
        EqualityComparer<JsonElement>.Default.Equals(left, right).ShouldBeFalse();
        JsonElementConverter.Comparer.Equals(left, right).ShouldBeTrue();
        JsonElementConverter.Comparer.GetHashCode(left).ShouldBe(JsonElementConverter.Comparer.GetHashCode(right));
    }

    [Fact]
    public void Comparer_detects_a_genuine_difference()
    {
        JsonElementConverter.Comparer
            .Equals(Json("""{"a":1}"""), Json("""{"a":2}"""))
            .ShouldBeFalse();
    }
}
