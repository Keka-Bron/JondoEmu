using System.Linq;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Quests;
using Xunit;
using QuestEngine=Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests;
[Collection("MapManager")]
public sealed class TebesGisgoulInvestigationTests
{
    [Fact]
    public void Investigation_chain_has_native_clues_and_real_item_use()
    {
        QuestEngine.Load(); QuestEngine.ReloadContent();
        var ids=new[]{12673}.Concat(Enumerable.Range(12680,23)).ToArray();
        Assert.All(ids,o=>Assert.Equal(1883,QuestEngine.Bindings.Of(o)!.QuestId));
        Assert.Equal(new[]{(19099,1)},QuestEngine.Bindings.Of(12673)!.Requires);
        Assert.Equal(new[]{(176818181L,510965)},QuestEngine.Bindings.Of(12686)!.Elements);
        Assert.Equal(new[]{(19098,1)},QuestEngine.Bindings.Of(12686)!.Gives);
        Assert.Equal(new[]{12685},QuestEngine.Bindings.Of(12686)!.AfterObjectives);
        var bag=QuestEngine.Bindings.Of(12693)!;
        Assert.Equal(QuestBindingKind.Use,bag.Kind);
        Assert.Equal(19103,bag.ItemId);
        Assert.Equal(new[]{12692},bag.AfterObjectives);
        Assert.Empty(bag.Gives);
        Assert.Equal(20L,NpcDialogues.For(4002,214695938)!.Line(28124)!.Choice(33762)!.BuysPrice);
        Assert.Equal(1000L,NpcDialogues.For(4004,214695938)!.Line(28136)!.Choice(33769)!.BuysPrice);
        Assert.Equal(1884,NpcDialogues.For(4003,219414536)!.Line(28143)!.Choice(33772)!.StartsQuest);
    }

    [Fact]
    public void Ritual_chain_requires_both_real_fights_and_correct_map()
    {
        QuestEngine.Load(); QuestEngine.ReloadContent();
        Assert.All(new[]{12674}.Concat(Enumerable.Range(12703,13)),o=>Assert.Equal(1884,QuestEngine.Bindings.Of(o)!.QuestId));
        Assert.Equal(new[]{(176818179L,510970)},QuestEngine.Bindings.Of(12703)!.Elements);
        var search = QuestEngine.Bindings.Of(12704)!;
        Assert.Equal(new[]{12703}, search.AfterObjectives);
        Assert.Equal(QuestBindingKind.Enter, search.Kind);
        Assert.Equal(176685059L, search.MapId);
        Assert.True(search.OverridesMap);
        foreach(var (o,previous,monster) in new[]{(12712,12711,4937),(12714,12713,4938)})
        {
            var b=QuestEngine.Bindings.Of(o)!;
            Assert.Equal(QuestBindingKind.Order,b.Kind);
            Assert.Equal(new[]{previous},b.AfterObjectives);
            Assert.Equal(monster,b.MonsterId);
            Assert.Equal(212861955L,b.MapId);
        }
        Assert.Equal(new[]{12714},QuestEngine.Bindings.Of(12715)!.AfterObjectives);
        Assert.Equal(12715,NpcDialogues.For(4007,212861955)!.Line(28178)!.Choice(33814)!.Completes);
    }

    [Fact]
    public void Walking_and_clicking_share_conditional_destination_selection()
    {
        var route=new InteractiveTeleport{DestinationMapId=176818181,DestinationCellId=214,
            InsteadMapId=176818179,InsteadCellId=214,InsteadWhen="Qa=1884&Qo>12674"};
        Assert.Equal((176818179L,214),TeleportHandler.ResolveDestination(route,c=>c=="Qa=1884&Qo>12674"));
        Assert.Equal((176818181L,214),TeleportHandler.ResolveDestination(route,_=>false));
        var ordinary=new InteractiveTeleport{DestinationMapId=176819201,DestinationCellId=274};
        Assert.Equal((176819201L,274),TeleportHandler.ResolveDestination(ordinary,_=>throw new System.Exception("No criterion to evaluate")));
    }
}
