using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Xunit;

namespace Jondo.Unity.Tests.World;

public sealed class ShaperWorkshopTests
{
    // The prismaradite bench (gfx 65158) stands in every shaper workshop beside the trophy and shield
    // stations. The official server declares it with type 12 and skill 380; only one of them was measured,
    // so the others offered nothing (the koliseo's, the right-hand bench of its workshop, among them).
    [Fact]
    public void Every_prismaradite_bench_offers_its_craft()
    {
        string datos = Path.GetDirectoryName(Paths.DungeonsJson)!;
        using var elements = JsonDocument.Parse(File.ReadAllText(Path.Combine(datos, "interactive_elements.json")));
        var benches = elements.RootElement.EnumerateObject()
            .SelectMany(map => map.Value.EnumerateArray()
                .Where(e => e.GetProperty("g").GetInt32() == 65158)
                .Select(e => (Map: long.Parse(map.Name), Element: e.GetProperty("e").GetInt32())))
            .ToList();
        Assert.Contains((81788930L, 517999), benches);

        using var stations = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("interactives/workshops.json")));
        var declared = stations.RootElement.GetProperty("stations").EnumerateArray()
            .GroupBy(s => (s.GetProperty("map").GetInt64(), s.GetProperty("element").GetInt32()))
            .ToDictionary(g => g.Key, g => g.Last());
        Assert.All(benches, bench =>
        {
            Assert.True(declared.TryGetValue(bench, out var station), $"no station for {bench}");
            Assert.Equal(12, station.GetProperty("type").GetInt32());
            Assert.Equal(new[] { 380 }, station.GetProperty("skills").EnumerateArray().Select(s => s.GetInt32()));
        });
    }

    // The rune grinder has two drawings: 49490 (measured) and the older toothed stone head, 7947, which is
    // the one of Sufokia and of the Treechnid Forest. Neither the captures nor the content had the second.
    [Fact]
    public void Every_old_grinder_breaks_items_into_runes()
    {
        string datos = Path.GetDirectoryName(Paths.DungeonsJson)!;
        using var elements = JsonDocument.Parse(File.ReadAllText(Path.Combine(datos, "interactive_elements.json")));
        var grinders = elements.RootElement.EnumerateObject()
            .SelectMany(map => map.Value.EnumerateArray()
                .Where(e => e.GetProperty("g").GetInt32() == 7947)
                .Select(e => (Map: long.Parse(map.Name), Element: e.GetProperty("e").GetInt32())))
            .ToList();
        Assert.Contains((91750921L, 520537), grinders);
        Assert.Contains((149946368L, 488129), grinders);

        using var stations = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("interactives/workshops.json")));
        var declared = stations.RootElement.GetProperty("stations").EnumerateArray()
            .GroupBy(s => (s.GetProperty("map").GetInt64(), s.GetProperty("element").GetInt32()))
            .ToDictionary(g => g.Key, g => g.Last());
        Assert.All(grinders, grinder =>
        {
            Assert.True(declared.TryGetValue(grinder, out var station), $"no station for {grinder}");
            Assert.Equal(50, station.GetProperty("type").GetInt32());
            Assert.Contains(181, station.GetProperty("skills").EnumerateArray().Select(s => s.GetInt32()));
        });
    }
}
