using System.Linq;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Quests;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests;

[Collection("MapManager")]
public sealed class TebesFungusPurificationTests
{
    [Fact]
    public void Starter_requires_baptism_and_cannot_reopen_completed_quest()
    {
        QuestEngine.Load(); QuestEngine.ReloadContent();
        var starter=NpcDialogues.For(3895,181145610)!;
        Assert.Equal(1865,starter.Line(27522)!.Choice(33030)!.StartsQuest);
        Assert.Contains("Qf=1864",starter.Line(27522)!.Choice(33030)!.Criterion);
        Assert.Contains("Qf!1865",starter.Line(27522)!.Choice(33030)!.Criterion);
    }
    [Fact]
    public void Sacred_stalks_are_awarded_once_and_native_handover_consumes_them()
    {
        QuestEngine.Load(); QuestEngine.ReloadContent();
        var entry=QuestEngine.Bindings.Of(12434)!;
        Assert.Equal(181143552L,entry.MapId);
        var gift=QuestEngine.Bindings.Of(12435)!;
        Assert.Equal(new[]{12434},gift.AfterObjectives);
        Assert.Equal(new[]{(18987,1)},gift.Gives);
        Assert.Equal(12435,NpcDialogues.For(3105,181143552)!.Line(27607)!.Choice(33134)!.Completes);
        var chapel=QuestEngine.Bindings.Of(12436)!;
        Assert.Equal(181404672L,chapel.MapId);
        Assert.Equal(new[]{12435},chapel.AfterObjectives);
        var delivery=QuestEngine.Book!.Objective(12437)!;
        Assert.Equal(18987,delivery.ItemId);
        Assert.Equal(1,delivery.ItemCount);
        Assert.True(delivery.ConsumesItems);
        var reply=NpcDialogues.For(3896,181404672)!.Line(27523)!.Choice(33035)!;
        Assert.Equal(12437,reply.Completes);
        Assert.Equal(18987,reply.Holds);
        Assert.Equal(0,reply.Takes);
        Assert.Equal(new[]{12436},QuestEngine.Bindings.Of(12437)!.AfterObjectives);
    }

    [Fact]
    public void Three_mushrooms_each_roll_one_personal_outcome_in_sequence()
    {
        QuestEngine.Load(); QuestEngine.ReloadContent();
        foreach (var o in Enumerable.Range(12438,3))
        {
            var b=QuestEngine.Bindings.Of(o)!;
            Assert.Equal(QuestBindingKind.Click,b.Kind);
            Assert.Equal(new[]{(181404672L,510498)},b.Elements);
            Assert.Equal(new[]{o-1},b.AfterObjectives);
            Assert.Equal(4,b.ClickOutcomes.Count);
            Assert.All(b.ClickOutcomes,c=>Assert.True(c.Valid));
            Assert.Equal(1155,QuestClickOutcome.Pick(b.ClickOutcomes,n=>0)!.Monster);
            Assert.Equal(7041,QuestClickOutcome.Pick(b.ClickOutcomes,n=>1)!.Item);
            // The two trips are those of the client's own world graph.
            Assert.Equal(104863233L,QuestClickOutcome.Pick(b.ClickOutcomes,n=>2)!.ToMap);
            Assert.Equal(178785282L,QuestClickOutcome.Pick(b.ClickOutcomes,n=>3)!.ToMap);
        }
        Assert.False(new QuestClickOutcome(7041,1155,1,0,0).Valid);
        Assert.False(new QuestClickOutcome(0,0,1,104071684,560).Valid);
        Assert.Null(QuestClickOutcome.Pick(System.Array.Empty<QuestClickOutcome>(),_=>0));
    }
    [Fact]
    public void Purification_grants_blessing_and_boss_requires_equipped_sword()
    {
        QuestEngine.Load(); QuestEngine.ReloadContent();
        Assert.All(Enumerable.Range(12434,11),o=>Assert.Equal(1865,QuestEngine.Bindings.Of(o)!.QuestId));
        Assert.Equal(new[]{12440},QuestEngine.Bindings.Of(12441)!.AfterObjectives);
        Assert.Equal(new[]{(18905,1)},QuestEngine.Bindings.Of(12441)!.Gives);
        var avatar=NpcDialogues.For(3892,181404680)!;
        Assert.Equal(12442,avatar.Line(27503)!.Choice(33038)!.Completes);
        Assert.Contains("POE18853,1",avatar.Line(27503)!.Choice(33037)!.Criterion);
        Assert.Contains("PO=18905",avatar.Line(27503)!.Choice(33037)!.Criterion);
        var win=QuestEngine.Bindings.Of(12443)!;
        Assert.True(win.SpendsRequired);
        Assert.Equal(new[]{(18853,1)},win.Requires);
        Assert.Equal(4900,QuestEngine.Book!.Objective(12443)!.MonsterId);
        Assert.Equal(12444,NpcDialogues.For(3891,181404680)!.Line(27526)!.Choice(33040)!.Completes);
    }
    [Fact]
    public void Following_quest_requires_four_native_dungeon_props_then_real_ougah_victory()
    {
        QuestEngine.Load(); QuestEngine.ReloadContent();
        var props=new[]{(182327297L,510921),(182326273L,510872),(182325249L,510873),(182191105L,510874)};
        foreach(var i in Enumerable.Range(0,4))
        {
            var b=QuestEngine.Bindings.Of(12607+i)!;
            Assert.Equal(1866,b.QuestId);
            Assert.Equal(QuestBindingKind.Click,b.Kind);
            Assert.Equal(new[]{props[i]},b.Elements);
            if(i>0) Assert.Equal(new[]{12606+i},b.AfterObjectives);
        }
        var boss=QuestEngine.Book!.Objective(12611)!;
        Assert.Equal(1159,boss.MonsterId);
        Assert.Equal(182192129L,boss.OnMap);
        Assert.True(boss.DungeonOnly);
        Assert.Equal(new[]{12610},QuestEngine.Bindings.Of(12611)!.AfterObjectives);
        Assert.Equal(new[]{12611},QuestEngine.Bindings.Of(12612)!.AfterObjectives);
        Assert.Equal(1866,NpcDialogues.For(3897,181404680)!.Line(27536)!.Choice(33041)!.StartsQuest);
        Assert.Equal(12613,NpcDialogues.For(3897,181146624)!.Line(27539)!.Choice(33051)!.Completes);
    }

}
