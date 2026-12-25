using System.Collections;
using Jondo.Dofus2.Data;
using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>The item sets of the client's data: what wearing several pieces of one adds.</summary>
internal static class Dofus2ItemSets
{
    /// <summary>Set id to its bonuses: entry n is what n + 1 pieces give.</summary>
    private static Dictionary<int, List<List<(int EffectId, int Value)>>> _bonuses = [];

    public static void Open(string clientFolder) =>
        _bonuses = D2oFile.Open(Path.Combine(clientFolder, "data", "common", "ItemSets.d2o")).ReadAll().ToDictionary(
            s => Convert.ToInt32(s["id"]),
            s => (s["effects"] as IList ?? Array.Empty<object>()).Cast<IList?>().Select(level =>
                (level ?? Array.Empty<object>()).Cast<object?>().OfType<Dictionary<string, object?>>()
                    .Select(e => (Convert.ToInt32(e["effectId"]), Convert.ToInt32(e.GetValueOrDefault("value") ?? 0))).ToList()).ToList());

    /// <summary>The sets worn, each with its pieces.</summary>
    public static Dictionary<int, List<int>> Worn(IEnumerable<Dofus2Item> items) => items
        .Where(i => i.Position is >= 0 and <= 15)
        .Select(i => (i.Gid, Set: Dofus2Items.Template(i.Gid)?.ItemSetId ?? 0))
        .Where(i => i.Set > 0).Distinct().GroupBy(i => i.Set, i => i.Gid).ToDictionary(g => g.Key, g => g.Order().ToList());

    public static List<(int EffectId, int Value)> Bonus(int set, int pieces) =>
        pieces > 0 && _bonuses.TryGetValue(set, out var levels) && levels.Count > 0 ? levels[Math.Min(pieces, levels.Count) - 1] : [];

    public static IEnumerable<(int EffectId, int Value)> BonusOf(IEnumerable<Dofus2Item> items) =>
        Worn(items).SelectMany(s => Bonus(s.Key, s.Value.Count));

    /// <summary>What the client keeps of a set for its tooltip and its set window.</summary>
    public static SetUpdateMessage Update(int set, List<int> pieces) => new()
    {
        SetId = (uint)set, SetObjects = pieces.Select(p => (uint)p).ToList(),
        SetEffects = Bonus(set, pieces.Count)
            .Select(e => (ObjectEffect)new ObjectEffectInteger { ActionId = (uint)e.EffectId, Value = (uint)Math.Max(0, e.Value) }).ToList(),
    };

    /// <summary>The sets that changed from one moment to another.</summary>
    public static IEnumerable<SetUpdateMessage> Changes(Dictionary<int, List<int>> before, Dictionary<int, List<int>> after) =>
        before.Keys.Union(after.Keys)
            .Select(set => (Set: set, Was: before.GetValueOrDefault(set) ?? [], Is: after.GetValueOrDefault(set) ?? []))
            .Where(s => !s.Was.SequenceEqual(s.Is)).Select(s => Update(s.Set, s.Is));
}
