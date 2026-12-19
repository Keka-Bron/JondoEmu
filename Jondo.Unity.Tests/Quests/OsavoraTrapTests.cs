using System;
using System.Linq;
using Jondo.Unity.Launcher;
using Jondo.Unity.World.Content;
using Xunit;

namespace Jondo.Unity.Tests.Quests;

public class OsavoraTrapTests
{
    [Fact]
    public void The_hunter_draws_five_distinct_traps_and_the_poacher_points_to_one_entrance()
    {
        var store = NpcDialogueContent.Load(Paths.ContentFile(NpcDialogueContent.AuthoredFile));
        DialogueChoice Choice(int npc, long map, int reply) => NpcDialogueContent.For(store, npc, map)!
            .Lines.SelectMany(l => l.Choices).First(c => c.Reply == reply);
        var offer = Choice(7657, 234752517, 79666);
        Assert.Equal(5, offer.GiftPicks);
        Assert.Equal(Enumerable.Range(31632, 9), offer.GivesOneOf);
        var random = new Random(2526);
        var draws = Enumerable.Range(0, 40).Select(_ => offer.DrawGifts(random).ToArray()).ToArray();
        Assert.All(draws, items => Assert.Equal(5, items.Distinct().Count()));
        Assert.Equal(9, draws.SelectMany(items => items).Distinct().Count());
        var clue = Choice(7734, 235145985, 79858);
        Assert.Equal(5, clue.TakesCount);
        Assert.Equal(31656, clue.Takes);
        Assert.Equal(Enumerable.Range(31642, 3), clue.GivesOneOf);
        Assert.Single(clue.DrawGifts(random));
        foreach (var (marker, reply, map) in new[] { (31642, 79859, 235145986), (31643, 79860, 235146499), (31644, 79857, 235145728) })
        {
            Assert.Contains("PO=" + marker, Choice(7734, 235145985, reply).Criterion);
            Assert.Contains("PO=" + marker, Choice(7734, map, 79876).Criterion);
        }
    }
}
