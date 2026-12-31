using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Bots;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.World;
using Xunit;

namespace Jondo.Unity.Tests.Network;

/// <summary>With simulated players in the world, nobody is left waiting in a Koliseo queue past the owner's time.</summary>
[Collection("MapManager")]
public sealed class KoliseoFillTests : IDisposable
{
    private const int Level = 60;
    private DateTime _now = new(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
    private readonly List<MatchmakingClient> _people = [];

    public KoliseoFillTests()
    {
        KoliseoQueue.ForgetEverything();
        KoliseoQueue.Describe = (_, _) => new(Level, 1000, false);
        KoliseoQueue.Clock = () => _now;
        SimulatedPlayers.InTheWorldForTests = true;
        ServerSettings.UseForTests(new ServerSettings { KoliseoBotSeconds = 30 });
    }

    public void Dispose()
    {
        foreach (var person in _people)
        {
            if (KoliseoOffers.Of(person.Id) is { } offer) KoliseoOffers.Close(offer);
            person.Dispose();
        }
        KoliseoOffers.ForgetEverything();
        KoliseoQueue.ForgetEverything();
        SimulatedPlayers.InTheWorldForTests = null;
        ServerSettings.UseForTests(new ServerSettings());
    }

    private MatchmakingClient Person()
    {
        var person = new MatchmakingClient(300 + _people.Count);
        _people.Add(person);
        return person;
    }

    [Theory]
    [InlineData(0, 1, 1)]
    [InlineData(1, 2, 1)]
    [InlineData(1, 2, 3)]
    [InlineData(2, 3, 1)]
    [InlineData(2, 3, 2)]
    [InlineData(2, 3, 5)]
    public async Task Whoever_has_waited_the_owners_time_fights_with_bots_in_the_places_left(int mode, int teamSize, int people)
    {
        for (int i = 0; i < people; i++) Assert.True(KoliseoQueue.Enrol(Person().Id, mode));
        _now = _now.AddSeconds(29);
        await KoliseoHandler.TickAsync();
        Assert.All(_people, person => Assert.Null(KoliseoOffers.Of(person.Id)));

        _now = _now.AddSeconds(1);
        await KoliseoHandler.TickAsync();
        var offer = KoliseoOffers.Of(_people[0].Id);
        Assert.NotNull(offer);
        Assert.Equal((mode, teamSize, teamSize), (offer.Mode, offer.Blue.Count, offer.Red.Count));
        Assert.All(_people, person => Assert.Same(offer, KoliseoOffers.Of(person.Id)));
        var bots = offer.Everybody.Where(KoliseoBots.IsBot).ToArray();
        Assert.Equal(teamSize * 2 - people, bots.Length);
        // They have said yes already, and are of the level of whom they fight.
        Assert.All(bots, bot => Assert.Contains(bot, offer.Accepted));
        Assert.All(bots, bot => Assert.Equal(Level, KoliseoBots.BuildFighter(KoliseoBots.Of(bot)!).Level));
        Assert.Equal(0, KoliseoQueue.CountIn(mode));
    }

    [Fact]
    public void Parties_stay_whole_and_the_one_that_does_not_fit_goes_on_waiting()
    {
        long[] first = [Person().Id, Person().Id], second = [Person().Id, Person().Id], third = [Person().Id, Person().Id];
        foreach (var pair in new[] { first, second, third })
        {
            KoliseoQueue.EnrolUnit(pair, 2);
            _now = _now.AddSeconds(1);
        }
        _now = _now.AddSeconds(30);
        long next = KoliseoBots.FirstId;
        var match = KoliseoQueue.TryFill(2, 3, TimeSpan.FromSeconds(30), _ => true, _ => next++, out var matched);
        Assert.NotNull(match);
        Assert.Equal(2, matched.Count);
        var (blue, red) = match.Value;
        Assert.Equal(first, blue.Where(id => !KoliseoBots.IsBot(id)));
        Assert.Equal(second, red.Where(id => !KoliseoBots.IsBot(id)));
        Assert.All(third, id => Assert.True(KoliseoQueue.Waits(id)));
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 30)]
    public async Task Nobody_is_given_bots_where_the_owner_has_none_or_does_not_want_it(bool bots, int seconds)
    {
        SimulatedPlayers.InTheWorldForTests = bots;
        ServerSettings.UseForTests(new ServerSettings { KoliseoBotSeconds = seconds });
        KoliseoQueue.Enrol(Person().Id, 0);
        _now = _now.AddHours(1);
        await KoliseoHandler.TickAsync();
        Assert.Null(KoliseoOffers.Of(_people[0].Id));
        Assert.True(KoliseoQueue.Waits(_people[0].Id));
    }
}
