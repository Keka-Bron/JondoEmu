using Xunit;
using Deck = Jondo.Unity.Server.Managers.OsatopiaDeck;

namespace Jondo.Unity.Tests.Quests;

public sealed class TemporisSevenTests
{
    [Theory]
    [InlineData(26830,22242,6987,2987)]
    [InlineData(26824,22213,6981,2974)]
    [InlineData(26828,22233,6985,2982)]
    [InlineData(26826,22229,6983,2978)]
    public void OneRankForEveryTrainerLevel(int item, int spell, int monster, int state)
    {
        Deck.RankInfo rank = new(1,1,state+1,[new(1,0,[state,3372])]);
        Deck.Form form = new(item,"starter",spell,monster,[rank]);
        Assert.True(Deck.ValidStarter(form));
        foreach (var level in new[] {1,59,60,130,150,200})
        {
            var bar=Deck.Layout([form],level);
            Assert.Equal((0,spell),Assert.Single(bar.Bar));
            Assert.Equal((spell,1),Assert.Single(bar.Spells));
            Assert.Same(rank,form.At(level));
        }
        Assert.False(Deck.ValidStarter(form with {Spell=spell+1}));
        Assert.False(Deck.ValidStarter(form with {Monster=monster+2}));
        Assert.False(Deck.ValidStarter(form with {Grades=[]}));
        Assert.False(Deck.ValidStarter(form with {Grades=[rank,rank]}));
        Assert.False(Deck.ValidStarter(form with {Grades=[rank with {Lock=state}]}));
        Assert.False(Deck.ValidStarter(form with {Grades=[rank with {Choices=[new(2,0,[state,3372])]}]}));
        Assert.False(Deck.ValidStarter(form with {Grades=[rank with {Choices=[new(1,0,[state])]}]}));
    }
}
