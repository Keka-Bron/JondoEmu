using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Crafts;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>The challenges of the territories: that all of them are read, belong somewhere and have somebody or something in them.</summary>
public sealed class ChallengeTests
{
    [Fact]
    public void Every_challenge_has_its_place_and_something_to_do()
    {
        if (MapTests.Client is not { } folder)
            return;
        IReadOnlyDictionary<int, Challenge> all = Challenge.All(folder);
        Assert.Equal(1238, all.Count);
        Assert.True(all.Values.Count(each => each.Kind != ChallengeKind.Archmonster && !(each.Steps.Count == 1 && each.Rewards.Count > 0 && each.Variables.Count > 0)) <= 1);

        IReadOnlyDictionary<int, IReadOnlyList<int>> groups = Challenge.GroupsIn(new WakfuSettings().ContentFolder);
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(folder);
        Assert.All(groups.Values.SelectMany(group => group), kind => Assert.True(kinds.ContainsKey(kind), $"{kind}"));
        IReadOnlyDictionary<int, Resource> resources = Resource.All(folder);
        int[] empty = [.. all.Values.Where(each => each.Of("ressourceRefId") is > 0 and var resource
            ? !resources.ContainsKey(resource)
            : each.Breeds.Count == 0 && each.Of("specialBreedId") == 0 && each.Of("userGroupTemplateId") != 0 && !groups.ContainsKey(each.Of("userGroupTemplateId"))).Select(each => each.Id)];
        Assert.True(empty.Length <= 4, string.Join(" ", empty));

        IReadOnlyDictionary<int, IReadOnlyList<(int Challenge, string When)>> lists = Challenge.Lists(folder);
        Assert.All(lists.Values.SelectMany(list => list), each => Assert.True(all.ContainsKey(each.Challenge)));
        Assert.True(Protector.All(folder).Count(each => lists.ContainsKey(each.Challenges)) > 90);
    }

    [Fact]
    public void All_horde_conditions_are_evaluated_against_the_current_ecosystem()
    {
        if (MapTests.Client is not { } folder)
            return;
        var protector = new Protector(1, 1, 0, 0, 0) { Monsters = [new(5, 2, 4)], Resources = [new(6, 3, 5)] };
        Satisfaction Mood(int animals, int plants) => HarvestConditions.MoodOf(protector,
            new Ecosystem(1, new Dictionary<int, int> { [5] = animals }, new Dictionary<int, int> { [6] = plants }));
        var all = Challenge.All(folder);
        var hordes = Challenge.Lists(folder).Values.SelectMany(list => list)
            .Where(entry => all[entry.Challenge].Kind == ChallengeKind.Hordes).ToArray();
        Assert.Equal(96, hordes.Select(entry => entry.Challenge).Distinct().Count());
        foreach (var (id, when) in hordes)
        {
            var horde = all[id];
            int leader = horde.Of("specialBreedId");
            var pack = ChallengeHandler.Pack(527, protector, [], horde, [leader, 88, leader, 99]);
            Assert.Equal(leader, pack.Leader);
            Assert.DoesNotContain(leader, pack.Monsters);
            Assert.Equal([88, 99], pack.Monsters);
            if (leader == 5020)
                Assert.Equal(6, horde.Of("userGroupQuantityToSpawn"));
            Assert.False(ChallengeHandler.MayOffer(horde, when.Trim(), () => Mood(1, 3)));
            Assert.False(ChallengeHandler.MayOffer(horde, when.Trim(), () => Mood(2, 6)));
            Assert.True(ChallengeHandler.MayOffer(horde, when.Trim(), () => Mood(2, 5)));
            Assert.True(ChallengeHandler.MayOffer(horde, when.Trim(), () => Mood(4, 3)));
            Assert.False(ChallengeHandler.MayOffer(horde, "other condition", () => Mood(4, 3)));
        }
    }

    [Fact]
    public void A_horde_counts_once_but_every_party_member_meets_the_minimum()
    {
        var territory = new ChallengeHandler.Score();
        var a = new ChallengeHandler.Score();
        var b = new ChallengeHandler.Score();
        ChallengeHandler.Credit(territory, [a, b, b], new ChallengeHandler.Score { Groups = 1, Monsters = 6 });
        Assert.All(new[] { territory, a, b }, score => Assert.Equal((1, 6), (score.Groups, score.Monsters)));
        if (MapTests.Client is not { } folder)
            return;
        var all = Challenge.All(folder);
        var horde = all.Values.First(c => c.Kind == ChallengeKind.Hordes && c.Of("nbGroupForReward") == 1);
        Assert.True(ChallengeHandler.Reaches(horde, a.Monsters, a.Groups, 0));
        Assert.False(ChallengeHandler.Reaches(horde, a.Monsters, 0, 0));
    }

    [Fact]
    public void Competition_requires_its_minimum_and_ties_share_the_same_rank()
    {
        var ranks = ChallengeHandler.Ranks([9, 5, 7, 9]);
        Assert.Equal((0, 2, 3), (ranks[9], ranks[7], ranks[5]));
        if (MapTests.Client is not { } folder)
            return;
        var challenge = Challenge.All(folder).Values.First(c => c.Rivalry == Rivalry.Competitive && c.Of("nbMobForReward") == 5);
        Assert.False(ChallengeHandler.Reaches(challenge, 4, 0, 0));
        Assert.True(ChallengeHandler.Reaches(challenge, 5, 0, 0));
    }

    [Fact]
    public void A_natural_archmonster_obeys_the_client_limit_and_its_spawn_clock()
    {
        if (MapTests.Client is not { } folder)
            return;
        var entries = Challenge.Lists(folder).Values.SelectMany(list => list).ToArray();
        var rule = entries.First(e => e.Challenge == -1497).When;
        Assert.True(ChallengeHandler.NaturalSpawn(rule, 4220, 3));
        Assert.False(ChallengeHandler.NaturalSpawn(rule, 4220, 4));
        Assert.False(ChallengeHandler.NaturalSpawn(rule, 4752, 0));
        Assert.False(ChallengeHandler.NaturalSpawn(rule + " and False", 4220, 0));
        Assert.Equal(TimeSpan.FromHours(4), ChallengeHandler.RareDelay(4220));
    }

    [Fact]
    public void The_ground_of_a_territory_is_that_of_its_protector()
    {
        if (MapTests.Client is not { } folder)
            return;
        var maps = new WorldMaps(folder);
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(folder);
        var territories = new Territories(folder, maps, kinds, new Dungeons(folder, maps, kinds));
        const long Astrub = 527;
        foreach (var (protector, ground) in territories.Of(Astrub).Where(each => each.Ground.Count > 0))
            foreach (Place place in ground.Where((_, index) => index % 997 == 0))
                Assert.Equal(protector.Id, territories.At(place)?.Id);
    }
}
