using System.Linq;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Quests;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests;

[Collection("MapManager")]
public sealed class TebesVampyreQuestTests
{
    [Theory]
    [InlineData(3960,179831810L,27901,33482,-1875001)]
    [InlineData(3956,180617216L,27897,33478,-1875002)]
    [InlineData(3957,179962371L,27903,33484,-1875003)]
    [InlineData(3958,179962368L,27905,33486,-1875004)]
    public void Interviews_leave_distinct_persistent_marks(int npc,long map,int message,int reply,int mark)
    {
        var answer=NpcDialogues.For(npc,map)!.Line(message)!.Choice(reply)!;
        Assert.Equal(1875,answer.Quest);
        Assert.Equal(mark,answer.Marks);
        Assert.Equal(mark,answer.BeforeElement);
        Assert.Contains("Ue="+mark,NpcDialogues.For(3961,179962369)!.Line(27908)!.Choice(33494)!.Criterion);
    }

    [Fact]
    public void Every_objective_has_a_binding_and_the_real_talks_and_boss_keep_native_completion()
    {
        QuestEngine.Load();QuestEngine.ReloadContent();
        Assert.All(Enumerable.Range(12577,11),o=>Assert.Equal(1875,QuestEngine.Bindings.Of(o)!.QuestId));
        Assert.All(new[]{12578,12580,12581,12583,12585},o=>Assert.Equal(QuestBindingKind.Order,QuestEngine.Bindings.Of(o)!.Kind));
        Assert.Equal(182714368L,QuestEngine.Bindings.Of(12579)!.MapId);
        Assert.Equal(new[]{(18886,1)},QuestEngine.Bindings.Of(12582)!.Requires);
        Assert.Equal(179180812L,QuestEngine.Bindings.Of(12584)!.MapId);
    }

    [Fact]
    public void Spy_gives_the_real_rose_and_escort_requires_victory_then_is_consumed()
    {
        var spy=NpcDialogues.For(3961,179962369)!.Line(27912)!.Choice(33490)!;
        Assert.Equal(12578,spy.Completes);
        Assert.Equal(12245,spy.Gives);
        var rose=NpcDialogues.For(3963,182719488)!.Line(27913)!.Choice(33501)!;
        Assert.Equal(12245,rose.Takes);
        Assert.Equal(-1875006,rose.Marks);
        var capture=NpcDialogues.For(3965,172758018)!.Line(27926)!.Choice(33511)!;
        Assert.Equal(-1875005,capture.AfterElement);
        Assert.Equal(0,capture.Gives);
        Assert.Equal(18887,capture.Holds);
        Assert.Equal(12586,capture.Completes);
        var report=NpcDialogues.For(3953,172754442)!.Line(27868)!.Choice(33468)!;
        Assert.Equal(12587,report.Completes);
        Assert.Equal(12586,report.AfterObjective);
        Assert.Equal(18887,report.Takes);
    }
}
