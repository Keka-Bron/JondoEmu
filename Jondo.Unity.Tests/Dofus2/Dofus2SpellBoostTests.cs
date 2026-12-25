using System;
using System.Linq;
using Jondo.Unity.Server.Dofus2;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>What a class set changes of one spell or another, by the client's own item lines.</summary>
public sealed class Dofus2SpellBoostTests
{
    private const int Worn = 6;

    private static bool Ready()
    {
        if (Dofus2Maps.FindClient() is not { } client) return false;
        Dofus2Items.Open(client);
        Dofus2Spells.Open(client);
        return true;
    }

    private static Dofus2SpellBoosts Of(params (int Gid, int Position)[] items) =>
        Dofus2SpellBoosts.Of(items.Select((i, n) => new Dofus2Item { Uid = n + 1, Gid = i.Gid, Quantity = 1, Position = i.Position }));

    private static Dofus2SpellLevel Spell(int id) => Dofus2Spells.Level(id, 1)!;

    [Fact]
    public void AWornItemChangesItsSpellsAndNoOthers()
    {
        if (!Ready()) return;
        var boosts = Of((8652, Worn));
        Assert.Equal(Spell(108).Range + 1, boosts.Apply(Spell(108))!.Range);
        Assert.Equal(Spell(118).Range + 2, boosts.Apply(Spell(118))!.Range);
        Assert.Equal(Spell(119).ApCost - 1, boosts.Apply(Spell(119))!.ApCost);
        Assert.True(Spell(116).NeedsSight);
        Assert.False(boosts.Apply(Spell(116))!.NeedsSight);
        Assert.Same(Spell(121), boosts.Apply(Spell(121)));
        Assert.Null(boosts.Apply(null));
    }

    [Fact]
    public void AWornItemCarriesItsPods()
    {
        var item = new Dofus2Item { Uid = 1, Gid = 3206, Quantity = 1, Position = Worn, Effects = [(158, 200), (159, 50)] };
        Assert.Equal(150, Dofus2Stats.Of([item])["pods"]);
        item.Position = Dofus2Items.Bag;
        Assert.False(Dofus2Stats.Of([item]).ContainsKey("pods"));
    }

    [Fact]
    public void AnItemInTheBagChangesNothing()
    {
        if (!Ready()) return;
        var boosts = Of((8652, Dofus2Items.Bag));
        Assert.Same(Spell(108), boosts.Apply(Spell(108)));
        Assert.Empty(boosts.Sheet());
    }

    [Fact]
    public void CriticalsLinesAndReachesFollowTheClient()
    {
        if (!Ready()) return;
        Assert.Equal(Math.Max(2, Spell(2892).CriticalHit - 30), Of((12388, Worn)).Apply(Spell(2892))!.CriticalHit);
        Assert.True(Of((12388, Worn)).Apply(Spell(2885))!.RangeBoosts);
        Assert.True(Spell(177).InLine);
        Assert.False(Of((8660, Worn)).Apply(Spell(177))!.InLine);
        Assert.Equal(Spell(90).MaxCastPerTurn == 0 ? 0 : Spell(90).MaxCastPerTurn + 1, Of((8654, Worn)).Apply(Spell(90))!.MaxCastPerTurn);
        Assert.Equal(20, Of((8650, Worn)).Sum(56, Dofus2SpellBoosts.Damage));
        Assert.Equal(100, Of((8632, Worn)).Sum(192, Dofus2SpellBoosts.Heal));
    }

    [Fact]
    public void TheSheetSumsEachChangeOnce()
    {
        if (!Ready()) return;
        var sheet = Of((8652, Worn), (8652, Worn + 1)).Sheet();
        Assert.Equal(2, Assert.Single(sheet, m => m.SpellId == 108 && m.ModificationType == Dofus2SpellBoosts.Range).Value.ObjectsAndMountBonus);
        Assert.Equal(sheet.Count, sheet.Select(m => (m.SpellId, m.ModificationType)).Distinct().Count());
    }
}
