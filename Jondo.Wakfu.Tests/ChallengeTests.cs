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
    public void The_ground_of_a_territory_is_that_of_its_protector()
    {
        if (MapTests.Client is not { } folder)
            return;
        var maps = new WorldMaps(folder);
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(folder);
        var territories = new Territories(folder, maps, new WorldElements(folder), kinds, new Dungeons(folder, maps, kinds));
        const long Astrub = 527;
        foreach (var (protector, ground) in territories.Of(Astrub).Where(each => each.Ground.Count > 0))
            foreach (Place place in ground.Where((_, index) => index % 997 == 0))
                Assert.Equal(protector.Id, territories.At(place)?.Id);
    }
}
