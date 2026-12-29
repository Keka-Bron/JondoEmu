using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Crafts;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Nations;

namespace Jondo.Wakfu.Tests;

public sealed class CitizenshipTests
{
    private static HarvestConditions Local(int trees, int monsters)
    {
        Protector protector = new(1, 1, 0, 0, 0)
        {
            Nation = 1, Resources = [new(1, 5, 10)], Monsters = [new(14, 3, 5)],
        };
        return HarvestConditions.From(protector, new Ecosystem(1, new Dictionary<int, int> { [14] = monsters },
            new Dictionary<int, int> { [1] = trees }), ResourceKind.Tree);
    }

    [Fact]
    public void The_clan_members_wishes_change_harvest_experience()
    {
        Assert.Equal(90, Local(4, 2).Experience(100));
        Assert.Equal(110, Local(4, 3).Experience(100));
        Assert.Equal(130, Local(5, 5).Experience(100));
        Assert.Equal(100, default(HarvestConditions).Experience(100));
    }

    [Fact]
    public void Shortages_favour_cuttings_and_surpluses_favour_cutting_down()
    {
        Assert.Equal(2, Local(4, 3).ExtraRange(false));
        Assert.Equal(0, Local(4, 3).ExtraRange(true));
        Assert.Equal(1, Local(11, 3).ExtraRange(true));
        Assert.Equal(0, Local(11, 3).ExtraRange(false));
        Assert.Equal(0, Local(5, 3).ExtraRange(false));
        Assert.Equal(0, Local(10, 3).ExtraRange(true));
    }

    [Theory]
    [InlineData(4, true, LawKind.Devotion)]
    [InlineData(5, false, LawKind.Disobedience)]
    [InlineData(8, true, null)]
    [InlineData(10, true, LawKind.Disobedience)]
    [InlineData(11, false, LawKind.Devotion)]
    public void Only_movement_towards_or_away_from_balance_counts(int count, bool planting, LawKind? law) =>
        Assert.Equal(law, Local(count, 5).Effect(planting));

    [Fact]
    public void The_first_election_has_no_outgoing_governor()
    {
        Assert.Null(NationHandler.ElectionLaw(null, 7, false));
        Assert.Null(NationHandler.ElectionLaw(7, 7, true));
        Assert.Equal(LawKind.OneParty, NationHandler.ElectionLaw(7, 8, true));
        Assert.Equal(LawKind.Activism, NationHandler.ElectionLaw(7, 7, false));
        Assert.Equal(LawKind.Opposition, NationHandler.ElectionLaw(7, 8, false));
    }

    [Fact]
    public void Law_numbers_and_effects_match_the_client()
    {
        if (MapTests.Client is not { } folder)
            return;
        var laws = NationLaw.All(folder).ToDictionary(each => each.Id);
        Assert.Equal((LawKind.Devotion, 10, 0, true), (laws[9].Kind, laws[9].Points, laws[9].Percent, laws[9].IsLocked));
        Assert.Equal((LawKind.Disobedience, -10, -1, 3, false), (laws[7].Kind, laws[7].Points, laws[7].Percent, laws[7].Cost, laws[7].IsLocked));
        Assert.Equal(LawKind.DomesticTrade, laws[24].Kind);
        Assert.Equal(LawKind.ForeignTrade, laws[25].Kind);
        Assert.Equal(LawKind.OneParty, laws[28].Kind);
        Assert.Equal(LawKind.Opposition, laws[27].Kind);
        Assert.Equal(LawKind.Activism, laws[29].Kind);
    }
}
