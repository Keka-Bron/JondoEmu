using System.Linq;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Quests;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests;

/// <summary>
/// «Al servicio de Danathor» (80): its two endings pay different kamas, which the step itself does
/// not hold, and the poisoner can close Danathor's window anywhere without losing the quest.
/// </summary>
[Collection("MapManager")]
public sealed class ServingDanathorTests
{
    private const int Danathor = 6364, Cook = 6366, GreenBlopChunk = 1773, Poison = 2147;

    [Fact]
    public void The_poisoned_cake_pays_what_Danathor_promised()
    {
        QuestEngine.Load(); QuestEngine.ReloadContent();
        var deposit = QuestEngine.Bindings.Of(1727)!;
        Assert.Equal(QuestBindingKind.Click, deposit.Kind);
        Assert.Equal(new[] { (2151, 1) }, deposit.Requires);
        Assert.True(deposit.SpendsRequired);
        Assert.Equal(10000, deposit.GivesKamas);
    }

    [Fact]
    public void The_cook_asks_for_the_meat_and_pays_whoever_refused()
    {
        var cook = NpcDialogues.For(Cook, 0)!;
        var greeting = cook.Line(48909)!;
        Assert.Equal(1516, cook.Line(greeting.Choice(67146)!.Next)!.Choice(67147)!.Completes);
        var delivery = greeting.Choice(65201)!;
        Assert.Equal((9725, 5000L, 48919L), (delivery.Completes, delivery.GivesKamas, delivery.Next));
    }

    [Fact]
    public void The_ingredients_are_shown_and_stay_for_the_cake()
    {
        var shown = NpcDialogues.For(Danathor, 0)!.Line(48263)!.Choice(64262)!;
        Assert.Equal(1513, shown.Completes);
        Assert.Equal(0, shown.Takes);
        Assert.StartsWith($"PO>{GreenBlopChunk},4&", shown.Criterion);
    }

    [Fact]
    public void The_poison_is_handed_over_once()
    {
        var rows = NpcDialogues.For(Danathor, 0)!.Line(48271)!.Choices.Where(choice => choice.Reply == 64253).ToList();
        Assert.Equal(2, rows.Count);
        var first = Assert.Single(rows, row => row.Gives == Poison);
        Assert.Equal($"Ue!{first.Marks}", first.Criterion);
        Assert.Equal($"Ue={first.Marks}", rows.Single(row => row.Gives == 0).Criterion);
    }
}
