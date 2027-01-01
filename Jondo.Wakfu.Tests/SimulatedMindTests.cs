using System.Net;
using System.Reflection;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Bots;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>How the server's own players fight, each breed with what it wears: one of them is drawn by lot for the other tests.</summary>
public sealed class SimulatedMindTests : IAsyncLifetime
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private const int Foggernaut = 16, Charring = 6904, Rounds = 20;

    private readonly CharacterStore _store = new();
    private WakfuServer _server = null!;
    private WakfuConnection _played = null!;
    private long _account = SimulatedAccounts.First + 500_000;

    public async Task InitializeAsync()
    {
        var rules = new WakfuRules { SimulatedPlayers = true, SimulatedPlayersMax = 1 };
        _server = new WakfuServer(new WakfuSettings { Address = IPAddress.Loopback, Port = 0, Rules = () => rules }, new FakeAccounts(), _store.Storage, _ => { });
        if (MapTests.Client is not { } folder)
            return;
        _server.UseClient(folder);
        _server.Start();
        for (int left = 1500; left > 0 && !_server.Parts.Population.Everybody().Any(each => each.IsSimulated); left--)
            await Task.Delay(20);
        _played = _server.Parts.Population.Everybody().First(each => each.IsSimulated);     // whoever it is, it only tells the mind that a simulated player has this turn
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        _store.Dispose();
    }

    [Fact]
    public async Task Every_breed_hurts_who_stands_in_front_of_it()
    {
        if (MapTests.Client is null)
            return;
        List<string> never = [];
        IReadOnlyList<int> breeds = _server.Bots.Maker!.Breeds;
        Assert.Contains(Foggernaut, breeds);
        foreach (int breed in breeds)
            foreach (int level in new[] { 1, 20, 35, 75, 140, 245 })
                for (int seed = 0; seed < 2; seed++)
                    if (await FightAsync(breed, level, seed) is (false, var casts))
                        never.Add($"breed {breed} level {level} seed {seed}, which cast {string.Join(", ", casts.GroupBy(each => each).Select(each => $"{each.Key} x{each.Count()}"))}");
        Assert.True(never.Count == 0, $"in {Rounds} rounds they never hurt anybody: {string.Join("; ", never)}");
    }

    /// <summary>It only burns whoever the Foggernaut does not see: on open ground it is never the one to cast.</summary>
    [Fact]
    public async Task A_Foggernaut_does_not_cast_Charring_at_who_it_sees()
    {
        if (MapTests.Client is null)
            return;
        for (int seed = 0; seed < 6; seed++)
        {
            var (hurt, casts) = await FightAsync(Foggernaut, 20, seed);
            Assert.True(hurt);
            Assert.DoesNotContain(Charring, casts);
        }
    }

    /// <summary>One of a breed and a level against somebody who only stands there, until it has hurt it.</summary>
    private async Task<(bool Hurt, List<int> Casts)> FightAsync(int breed, int level, int seed)
    {
        var here = new Place(1, 0, 0, 0);
        WakfuCharacter character = _server.Bots.Maker!.Of(_account++, here, new Random(1000 * breed + 10 * level + seed), level, breed)!;
        var items = (ItemHandler)typeof(WakfuServer).GetField("_items", Any)!.GetValue(_server)!;
        Challenger own = _server.Parts.Fights.Challengers!.Of(character, _played, items.BuildsOf(character, items.Of(character)));
        var target = new Challenger(1, ActorKind.Player, 8, 20, here with { X = 6 }) { Health = 10_000_000 };
        List<int> casts = [];
        var clock = new HandClock();
        var fight = new Fight(1, new Arena(here, null), [target], [own], clock, _ => Task.CompletedTask)
        {
            Lots = new Random(seed), Overheard = message =>
            {
                if (message is SpellCast cast)
                    casts.Add(cast.SpellId);
            },
        };
        await fight.StartAsync();
        typeof(Fight).GetMethod("Begin", Any)!.Invoke(fight, []);
        Fighter stands = fight.Fighters.Single(each => each.Id == target.Id);
        int most = stands.Health;
        for (int turns = 0; turns < 40 * Rounds && stands.Health >= most && fight.Round <= Rounds && !fight.Over; turns++)
        {
            clock.Advance(TimeSpan.FromSeconds(2));
            if (!await fight.PlayAsync(_played) && fight.Current == stands)
                await (Task)typeof(Fight).GetMethod("DoAsync", Any)!.Invoke(fight, [() => { typeof(Fight).GetMethod("EndTurn", Any)!.Invoke(fight, []); }])!;
        }

        return (stands.Health < most, casts);
    }
}
