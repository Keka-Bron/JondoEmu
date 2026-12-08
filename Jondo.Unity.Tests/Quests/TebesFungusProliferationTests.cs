using System.Linq;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Quests;
using Xunit;
using QuestEngine=Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests;
[Collection("MapManager")]
public sealed class TebesFungusProliferationTests
{
    [Fact]
    public void Six_distinct_samples_then_native_drops_and_temperature_readings()
    {
        QuestEngine.Load(); QuestEngine.ReloadContent();
        var ids=new[]{12588,12602,12603,12604,12605,12606};
        var expected=new[]{(180356608L,510411),(180356610L,510410),(180356612L,510417),
            (180355589L,510416),(180355075L,510415),(180486657L,510413)};
        for(int i=0;i<ids.Length;i++)
        {
            var b=QuestEngine.Bindings.Of(ids[i])!;
            Assert.Equal(1876,b.QuestId);
            Assert.Equal(QuestBindingKind.Click,b.Kind);
            Assert.Equal(new[]{expected[i]},b.Elements);
            Assert.Equal(new[]{(18826,1)},b.Gives);
        }
        var loot=QuestEngine.Bindings.Of(12589)!;
        Assert.Equal(ids,loot.AfterObjectives);
        Assert.Equal("PO>18827,5",loot.Criterion);
        var exchange=QuestEngine.Bindings.Of(12591)!;
        Assert.Equal(new[]{(18826,6),(18827,6)},exchange.Requires);
        Assert.True(exchange.SpendsRequired);
        Assert.Equal(new[]{(18863,1)},exchange.Gives);
        Assert.Equal(new[]{181142536L,181146632L,181145600L},new[]{12592,12593,12594}.Select(o=>QuestEngine.Bindings.Of(o)!.MapId));
        Assert.All(new[]{12592,12593,12594},o=>Assert.Equal(new[]{(18863,1)},QuestEngine.Bindings.Of(o)!.Requires));
        Assert.Equal(new[]{12592,12593,12594},QuestEngine.Bindings.Of(12595)!.AfterObjectives);
    }

    [Fact]
    public void Final_ambush_requires_both_mushrooms_and_correct_map()
    {
        QuestEngine.Load(); QuestEngine.ReloadContent();
        var b=QuestEngine.Bindings.Of(12598)!;
        Assert.Equal(QuestBindingKind.Beat,b.Kind);
        Assert.Equal(new[]{12597},b.AfterObjectives);
        Assert.True(b.AllMonsters);
        Assert.True(b.Alone);
        Assert.Equal(new[]{4884,4885},b.AnyOfMonsters);
        Assert.Equal(181403648L,b.MapId);
        Assert.Equal(new[]{(181403648L,510409)},b.Elements);
        Assert.Empty(b.FightMaps);
        Assert.Equal(new[]{12598},QuestEngine.Bindings.Of(12599)!.AfterObjectives);
        Assert.Equal(new[]{12599},QuestEngine.Bindings.Of(12600)!.AfterObjectives);
        Assert.Equal(12600,NpcDialogues.For(3893,181143558)!.Line(27341)!.Choice(32830)!.Completes);
    }
}
