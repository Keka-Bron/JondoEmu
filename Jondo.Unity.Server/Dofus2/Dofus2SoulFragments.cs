using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The fragments of the soul of Rushu's Shushus, set in a weapon that takes them until it holds too much: then they
/// all come out again. And the magic fragment, which gives a few smithmagic runes.
/// </summary>
internal static class Dofus2SoulFragments
{
    /// <summary>This server's own effect: a fragment a weapon holds, by its item.</summary>
    public const int Holds = -20;

    private const int WeaponSlot = 1;

    /// <summary>
    /// The weapon's maximum power. The texts say there is one and not how much: as many points of smithmagic weight as
    /// the weapon has levels.
    /// </summary>
    internal static double LimitOf(Dofus2ItemTemplate weapon) => weapon.Level;

    private static double WeightOf(int fragment) => Dofus2Items.Template(fragment)!.Lines.Sum(l => l.Num * Forgemagic.WeightOf(l.Id));

    public static void Apply(Dofus2ItemUse.Use use)
    {
        var player = use.Player;
        var weapon = player.Inventory.FirstOrDefault(i => i.Position == WeaponSlot && Dofus2ItemNames.TakesFragments(i.Gid));
        if (weapon is null)
        {
            use.Refuse(1, 1);
            return;
        }
        var held = weapon.Effects.Where(e => e.EffectId == Holds).Select(e => e.Value).ToList();
        use.Done = true;
        if (held.Append(use.Template.Id).Sum(WeightOf) > LimitOf(Dofus2Items.Template(weapon.Gid)!))
        {
            Dofus2Ledger.Together(() =>
            {
                foreach (int fragment in held)
                {
                    Change(weapon, fragment, -1);
                    Dofus2Inventory.Give(player, fragment, 1, use.Messages);
                }
                weapon.Effects.RemoveAll(e => e.EffectId == Holds);
                Dofus2Items.Update(weapon);
            }, player);
            if (held.Count == 0) use.Done = false;
        }
        else
        {
            Change(weapon, use.Template.Id, 1);
            weapon.Effects.Add((Holds, use.Template.Id));
            Dofus2Items.Update(weapon);
            use.Spent = true;
        }
        use.Messages.Add(new ObjectModifiedMessage { Object = weapon.ToObjectItem() });
    }

    private static void Change(Dofus2Item weapon, int fragment, int times)
    {
        foreach (var line in Dofus2Items.Template(fragment)!.Lines)
        {
            int now = Dofus2ItemEffects.Get(weapon, line.Id) + times * line.Num;
            if (now > 0) Dofus2ItemEffects.Set(weapon, line.Id, now);
            else weapon.Effects.RemoveAll(e => e.EffectId == line.Id);
        }
    }

    // ----- the magic fragment ---------------------------------------------------------------------------------

    /// <summary>Above this weight a rune is one of the precious ones (action points and the like), which it does not give.</summary>
    private const double Precious = 20;

    /// <summary>From none to four of the small runes: «con un poco de suerte, unas cuantas».</summary>
    internal static List<int> RunesOf(Random dice)
    {
        var small = Dofus2Items.All.Select(t => (t.Id, Rune: Dofus2Jobs.RuneOf(t))).Where(r => r.Rune is { } rune && Forgemagic.WeightOf(rune.Effect) <= Precious)
            .GroupBy(r => r.Rune!.Value.Effect).Select(g => g.MinBy(r => r.Rune!.Value.Points).Id).Order().ToList();
        return Enumerable.Range(0, dice.Next(0, 5)).Select(_ => small[dice.Next(small.Count)]).ToList();
    }
}
