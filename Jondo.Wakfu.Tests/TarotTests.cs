using System.Net;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>The cards that an Ecaflip has in its hand.</summary>
public sealed class TarotTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    private const int Ecaflip = 6, FirstCard = 7961, Cards = 13, Hand = 7941, FirstSpell = 7938;

    private readonly CharacterStore _store = new();
    private WakfuServer _server = null!;

    public Task InitializeAsync()
    {
        _server = new WakfuServer(new WakfuSettings { Address = IPAddress.Loopback, Port = 0 }, new FakeAccounts(), _store.Storage, _ => { });
        if (MapTests.Client is { } folder)
            _server.UseClient(folder);
        _server.Start();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        _store.Dispose();
    }

    /// <summary>The client's own rules only fill the hand again from level 6 on.</summary>
    [Theory]
    [InlineData(5, false)]
    [InlineData(8, true)]
    public async Task Its_hand_is_filled_again_when_its_turn_is_over(int level, bool refilled)
    {
        if (MapTests.Client is not { } folder)
            return;
        long id = _store.Add(new WakfuCharacter(0, 3, "Belnador", Ecaflip, [1, 2], new Place(527, 8, 53, 0)) { IsNew = false, Experience = Experience.Of(level) }).Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            for (int i = 0; i < 100 && !_server.Parts.Population.Everybody().Any(); i++)
                await Task.Delay(50);
            WakfuConnection side = _server.Parts.Population.Everybody().Single();
            MonsterArea area = new(527, 8, 53, 6, 1, [Monster.All(folder).Values.First(each => each.MinLevel is > 0 and < 5).Id]);
            MonsterGroup group = (await _server.Parts.Population.Monsters!.BringAsync(area))[0];
            await client.SayAsync("FightWithActorRequest", WorldChannel, new WireWriter().Long(group.Monsters[0].Id).Bool(false).ToArray());
            await client.WaitForAsync("FightCreationEnd");
            Fight fight = _server.Parts.Fights.Of(side)!;
            await client.SayAsync("FightReadyRequest", WorldChannel, new WireWriter().Bool(true).ToArray());
            Fighter me = fight.FighterOf(side)!;
            me.SetHealth(9000, most: true);
            HashSet<int> before = await HandAsync(fight, me);
            Assert.Equal(3, before.Count);

            int card = before.First();
            await client.SayAsync("FightSpellCastRequest", WorldChannel, new WireWriter().Long(id).Long(card - FirstCard + FirstSpell)
                .Int(me.Cell.X).Int(me.Cell.Y).Short(me.Cell.Altitude).ToArray());
            for (int i = 0; i < 200 && me.InState(Hand)?.Level != 3; i++)
                await Task.Delay(20);
            Assert.Equal(3, me.InState(Hand)?.Level);

            int round = fight.Round;
            await client.SayAsync("FighterTurnEndRequest", WorldChannel, new WireWriter().Long(id).Short(round).ToArray());
            await client.SayShownAsync();
            for (int i = 0; i < 500 && fight.Round == round; i++)
                await Task.Delay(20);
            HashSet<int> after = await HandAsync(fight, me);
            Assert.Equal(refilled ? 4 : 3, me.InState(Hand)?.Level);
            Assert.Equal(refilled ? 1 : 0, after.Except(before).Count());
        }
    }

    /// <summary>The cards that have come to its hand, once it is its turn.</summary>
    private static async Task<HashSet<int>> HandAsync(Fight fight, Fighter me)
    {
        for (int i = 0; i < 500 && fight.Current != me; i++)
            await Task.Delay(20);
        await Task.Delay(200);
        return [.. me.Lasting.Select(each => each.State?.Id ?? 0).Where(state => state is >= FirstCard and < FirstCard + Cards)];
    }
}
