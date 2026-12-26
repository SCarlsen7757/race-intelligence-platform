using System.Text.Json;
using Shouldly;

namespace RaceIntelligence.Simulator.RaceRoom.Tests;

/// <summary>Every id that the simulator sends is one of RaceRoom's, and is what the simulator says it is.</summary>
public sealed class RaceRoomIdsTests
{
    private static readonly JsonElement List = JsonElement.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "r3e-data.json")));

    public static TheoryData<string> Cars => [.. CarClass.All.SelectMany(one => one.Models).Select(model => model.Name)];

    public static TheoryData<string> Tracks => [.. Circuit.All.Select(circuit => circuit.Name)];

    [Theory]
    [MemberData(nameof(Cars))]
    public void A_car_is_in_that_class_and_has_those_liveries(string name)
    {
        var carClass = CarClass.All.Single(one => one.Models.Any(model => model.Name == name));
        var model = carClass.Models.Single(one => one.Name == name);

        var car = Find("cars", model.Id);
        (Name(car), car.GetProperty("Class").GetInt32()).ShouldBe((model.Name, carClass.Id));
        foreach (var livery in model.Liveries)
        {
            var listed = Find("liveries", livery.Id);
            (Name(listed), listed.GetProperty("Car").GetInt32()).ShouldBe(($"#{livery.Number}", model.Id));
        }
    }

    [Theory]
    [MemberData(nameof(Tracks))]
    public void A_layout_is_of_that_track(string name)
    {
        var circuit = Circuit.All.Single(one => one.Name == name);

        Find("tracks", circuit.TrackId);
        var layout = Find("layouts", circuit.LayoutId);
        (Name(layout), layout.GetProperty("Track").GetInt32()).ShouldBe((circuit.LayoutName, circuit.TrackId));
    }

    private static JsonElement Find(string part, int id) => List.GetProperty(part).GetProperty($"{id}");

    private static string Name(JsonElement one) => one.GetProperty("Name").GetString()!.Trim();
}
