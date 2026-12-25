using Jondo.Dofus2.Data;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>What Items.d2o says of how a weapon is used.</summary>
internal sealed record Dofus2WeaponStats(int ApCost, int MinRange, int Range, bool InLine, bool NeedsSight, int CriticalHit, int CriticalBonus,
                                         int CriticalFailure)
{
    /// <summary>The weapon part of a row of Items.d2o, or null when the item is no weapon.</summary>
    public static Dofus2WeaponStats? Read(Dictionary<string, object?> item)
    {
        if (!item.ContainsKey("apCost")) return null;
        int Int(string key) => Convert.ToInt32(item.GetValueOrDefault(key) ?? 0);
        bool Is(string key) => Convert.ToBoolean(item.GetValueOrDefault(key) ?? false);
        return new(Int("apCost"), Int("minRange"), Int("range"), Is("castInLine"), Is("castTestLos"), Int("criticalHitProbability"),
            Int("criticalHitBonus"), Int("criticalFailureProbability"));
    }
}

/// <summary>
/// The blow of a weapon, as the spell 0 the client turns it into (SpellWrapper.getEntityId, id 0): its cost, range and
/// criticals are the weapon's, its zone the one of its type, and nothing limits its uses but the action points.
/// </summary>
internal static class Dofus2Weapons
{
    /// <summary>Where the weapon goes (CharacterInventoryPositionEnum.ACCESSORY_POSITION_WEAPON).</summary>
    public const int Slot = 1;

    public const int Bow = 2;

    /// <summary>"Weapon damage %": its dice are the weapon type and the percent.</summary>
    public const int Mastery = 165;

    /// <summary>Everybody on the zone but whoever strikes.</summary>
    private const int AllButWielder = 0xF1E;

    private const int TakesAp = 101, TakesKamas = 130;

    private static Dictionary<int, string> _zones = [];

    public static void Open(string clientFolder) =>
        _zones = D2oFile.Open(Path.Combine(clientFolder, "data", "common", "ItemTypes.d2o")).ReadAll()
            .ToDictionary(t => Convert.ToInt32(t["id"]), t => t.GetValueOrDefault("rawZone") as string ?? "");

    public static Dofus2Item? Of(Dofus2Player player) => player.Inventory.FirstOrDefault(i => i.Position == Slot);

    /// <summary>What a character hits with: its weapon, or its fists when it holds none.</summary>
    public static Dofus2SpellLevel? BlowOf(Dofus2Player player) =>
        Of(player) is { } weapon && BlowOf(weapon) is { } blow ? blow : Dofus2Spells.Level(Dofus2Spells.Punch, 1);

    public static Dofus2SpellLevel? BlowOf(Dofus2Item weapon)
    {
        if (Dofus2Items.Template(weapon.Gid) is not { Weapon: { } stats } template) return null;
        string zone = _zones.GetValueOrDefault(template.TypeId) is { Length: > 0 } known ? known : "P";
        var hits = Dofus2ForgedEffects.DamageOf(weapon).ToList();
        // The points and the kamas a weapon takes come after its damage. Effects 168 and 169 are what wearing it costs, not a blow.
        var side = template.Lines.Where(l => l.Id is TakesAp or TakesKamas).Select(l => Row(l.Id, l.Num, l.Side, l.Id == TakesAp ? 1 : 0)).ToList();
        return new(0, Dofus2Spells.Punch, 1, stats.ApCost, stats.MinRange, stats.Range, 1,
            [.. hits.Where(h => h.Effect is >= 96 and <= 100).Select(h => new Dofus2Damage(h.Effect, h.Min, Math.Max(h.Min, h.Max)))])
        {
            Effects = Rows(0), Criticals = Rows(stats.CriticalBonus),
            CriticalHit = stats.CriticalHit, CriticalFailure = stats.CriticalFailure, CriticalFailureEndsTurn = true,
            NeedsSight = stats.NeedsSight, InLine = stats.InLine,
            WeaponGid = weapon.Gid, WeaponType = template.TypeId,
        };

        List<Dictionary<string, object?>> Rows(int bonus) =>
            [.. hits.Select(h => Row(h.Effect, h.Min + bonus, h.Max > 0 ? h.Max + bonus : 0, 0)), .. side];

        Dictionary<string, object?> Row(int effect, int min, int max, int duration) => new()
        {
            ["effectId"] = effect, ["diceNum"] = min, ["diceSide"] = max, ["duration"] = duration, ["rawZone"] = zone, ["targetId"] = AllButWielder,
        };
    }
}
