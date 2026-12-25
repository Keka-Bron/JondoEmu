using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The interactive type of the 2.07 drawings the later client no longer draws, or draws as something else: ores,
/// benches, Pandala's crops and the fishing spots. content/dofus2/interactive_types.json says where each one comes from.
/// </summary>
internal static class Dofus2InteractiveTypes
{
    private sealed record Fish(int River, int Sea, int OddRiver, int OddSea);

    private static Dictionary<string, int> _types = [];
    private static Dictionary<string, Fish> _fish = [];
    private static Dictionary<int, int> _elements = [];
    private static Dictionary<int, int[]> _skills = [];

    /// <summary>What anybody picks up from a drawing of an event: the skill it shows and the item it gives.</summary>
    internal sealed record Find(int Skill, int Item);

    private static Dictionary<int, Find> _finds = [];
    private static HashSet<int> _findSkills = [];
    private static HashSet<int> _seaSubAreas = [];
    private static HashSet<long> _seaMaps = [], _riverMaps = [];

    internal static void Open()
    {
        var root = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("dofus2/interactive_types.json"))).RootElement;
        _types = root.GetProperty("types").EnumerateArray()
            .SelectMany(t => t.GetProperty("drawings").EnumerateArray().Select(d => (Drawing: d.GetString()!, Type: t.GetProperty("type").GetInt32())))
            .ToDictionary(t => t.Drawing, t => t.Type);
        _fish = root.GetProperty("fish").EnumerateArray().ToDictionary(f => f.GetProperty("drawing").GetString()!, f =>
        {
            var even = Numbers(f.GetProperty("types"));
            var odd = f.TryGetProperty("odd", out var other) ? Numbers(other) : even;
            return new Fish(even[0], even[1], odd[0], odd[1]);
        });
        _elements = root.GetProperty("elements").EnumerateObject().ToDictionary(e => int.Parse(e.Name), e => e.Value.GetInt32());
        _skills = root.GetProperty("skills").EnumerateObject().ToDictionary(e => int.Parse(e.Name), e => Numbers(e.Value));
        _finds = root.GetProperty("finds").EnumerateArray()
            .SelectMany(f => Numbers(f.GetProperty("graphics")).Select(g => (Graphic: g, Find: new Find(f.GetProperty("skill").GetInt32(), f.GetProperty("item").GetInt32()))))
            .ToDictionary(f => f.Graphic, f => f.Find);
        _findSkills = _finds.Values.Select(f => f.Skill).ToHashSet();
        var sea = root.GetProperty("sea");
        _seaSubAreas = [.. Numbers(sea.GetProperty("subAreas"))];
        _seaMaps = sea.GetProperty("seaMaps").EnumerateArray().Select(m => m.GetInt64()).ToHashSet();
        _riverMaps = sea.GetProperty("riverMaps").EnumerateArray().Select(m => m.GetInt64()).ToHashSet();
    }

    private static int[] Numbers(JsonElement list) => list.EnumerateArray().Select(n => n.GetInt32()).ToArray();

    internal static bool IsSea(long mapId, int subArea)
        => _seaMaps.Contains(mapId) || _seaSubAreas.Contains(subArea) && !_riverMaps.Contains(mapId);

    /// <summary>Whether an element does this work of its type: a type can stand for several machines, each with one work.</summary>
    internal static bool Does(int elementId, int skill) => !_skills.TryGetValue(elementId, out var own) || own.Contains(skill);
    internal static bool IsFind(int skill) => _findSkills.Contains(skill);
    internal static Find? FindOf(int graphic) => _finds.GetValueOrDefault(graphic);

    /// <summary>What an element is, or null when this table has nothing to say of it.</summary>
    internal static int? Of(long mapId, int elementId, string drawing)
    {
        if (_elements.TryGetValue(elementId, out int own)) return own;
        if (_types.TryGetValue(drawing, out int type)) return type;
        if (!_fish.TryGetValue(drawing, out var fish)) return null;
        bool sea = IsSea(mapId, Dofus2Maps.SubAreaOf(mapId));
        return elementId % 2 == 0 ? (sea ? fish.Sea : fish.River) : (sea ? fish.OddSea : fish.OddRiver);
    }
}
