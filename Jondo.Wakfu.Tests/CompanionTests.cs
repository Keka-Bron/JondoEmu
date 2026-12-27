using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Companions;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>How the companions come out of their items, dress, go along with their player and go back.</summary>
public sealed class CompanionTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    private const int TrankItem = 17880, Trank = 2830, Breastplate = 9687, Chest = 5;
    private const long Known = 5000;

    private readonly CharacterStore _store = new();
    private WakfuServer _server = null!;

    public Task InitializeAsync()
    {
        _server = new WakfuServer(new WakfuSettings { Port = 0 }, new FakeAccounts(), _store.Storage, _ => { });
        if (MapTests.Client is { } client)
            _server.UseClient(client);
        _server.Start();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        _store.Dispose();
    }

    [Fact]
    public void Companions_are_kept_with_their_account()
    {
        IWakfuCompanions all = _store.Storage.Companions;
        Companion one = all.Add(1, Trank, 0, ""), other = all.Add(2, Trank, 7, "Bark");
        Assert.True(one.Uid > 7_000_000_000 && other.Uid > one.Uid && one.MemberId < 0 && one.FighterId < one.MemberId);
        all.Save(one with { Name = "Twig", Experience = Known });
        Assert.Equal(("Twig", Known), (all.Of(1).Single().Name, all.Of(1).Single().Experience));
        all.Drop(one.Uid);
        Assert.Empty(all.Of(1));
        Assert.Equal("Bark", all.Of(2).Single().Name);
    }

    [Fact]
    public async Task Another_character_of_the_account_goes_along_and_fights()
    {
        if (MapTests.Client is null)
            return;
        long staff = FakeAccounts.Staff.Length;
        var place = new Place(1071, 22, 18, -43);
        long id = _store.Add(new WakfuCharacter(0, staff, "Belnador", 8, [1, 2], place) { IsNew = false, Experience = 100_000 })!.Id;
        long hero = _store.Add(new WakfuCharacter(0, staff, "Tilvena", 9, [1, 2], place with { World = 527 }) { IsNew = false, Experience = 50_000 })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, FakeAccounts.Staff);
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("Company");

            await client.SayAsync("HeroFollowRequest", WorldChannel, new WireWriter().Long(id).ToArray());       // not itself
            Assert.Equal(FollowerAnswer.Unknown, (await client.WaitForAsync("FollowerAnswer")).Byte());
            await client.SayAsync("HeroFollowRequest", WorldChannel, new WireWriter().Long(hero).ToArray());
            Assert.NotEqual(0, (await client.WaitForAsync("HeroInformation")).Int());
            WireReader party = await client.WaitForAsync("PartyUpdate");
            long partyId = party.Long();
            Assert.Equal(FollowerAnswer.Ok, (await client.WaitForAsync("FollowerAnswer")).Byte());
            await client.SayAsync("TakeOffAllRequest", WorldChannel, new WireWriter().Long(hero).Long(1).ToArray());         // its builds, and not the other's
            Assert.Equal(hero, (await client.WaitForAsync("WornInNone")).Long());
            await client.SayAsync("PartyExcludeRequest", WorldChannel, new WireWriter().Long(partyId).Long(hero).ToArray());
            Assert.Equal(partyId, (await client.WaitForAsync("PartyMembersLeft")).Long());
        }
    }

    [Fact]
    public void Whatever_an_item_brings_as_a_companion_is_one()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int brings = 39;
        Challengers all = Challengers.From(folder);
        ItemAction[] items = [.. new ItemBook(folder).Items.Values.SelectMany(item => item.Actions).Where(action => action.Kind == brings)];
        Assert.True(items.Length >= 16);
        Assert.All(items, action => Assert.True(all.IsCompanion(int.Parse(action.Values[0].Split(',')[0])), action.Values[0]));
    }

    [Fact]
    public async Task One_comes_dresses_follows_and_becomes_an_item_again()
    {
        if (MapTests.Client is not { } folder)
            return;
        var book = new ItemBook(folder);
        long staff = FakeAccounts.Staff.Length;
        long id = _store.Add(new WakfuCharacter(0, staff, "Belnador", 8, [1, 2], new Place(527, 8, 53, 0)) { IsNew = false, Experience = 100_000 })!.Id;
        var pockets = new Belongings(id, _store.Storage.Items, book);
        pockets.Add(TrankItem, 1, out _, new OwnedItem(_store.Storage.Items.NextUid(), id, TrankItem) { Companion = Known });
        pockets.Add(Breastplate, 1, out _);
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, FakeAccounts.Staff);
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("Company");

            OwnedItem Mine(int kind) => _store.Storage.Items.Of(id).Single(each => each.Kind == kind);
            await client.SayAsync("ItemUseRequest", WorldChannel, new WireWriter().Int(book.Items[TrankItem].Actions[0].Id).Long(Mine(TrankItem).Uid).ToArray());
            WireReader comes = await client.WaitForAsync("CompanionArrives");
            long uid = comes.Long();
            Assert.Equal((Trank, staff, Known), (comes.Short(), comes.Long(), comes.Long()));

            await client.SayAsync("CompanionNameRequest", WorldChannel, new WireWriter().Long(uid).ShortText("Twig").ToArray());
            Assert.Equal(uid, (await client.WaitForAsync("CompanionNamed")).Long());

            await client.SayAsync("CompanionWearRequest", WorldChannel, new WireWriter().Long(uid).Short(1).Bool(true).Byte(Chest).Long(Mine(Breastplate).Uid).ToArray());
            WireReader wears = await client.WaitForAsync("CompanionWears");
            Assert.Equal((uid, false, true, 1, Chest), (wears.Long(), wears.Bool(), wears.Bool(), (int)wears.Short(), (int)wears.Short()));
            Assert.DoesNotContain(_store.Storage.Items.Of(id), each => each.Kind == Breastplate);

            await client.SayAsync("CompanionFollowRequest", WorldChannel, new WireWriter().Long(uid).ToArray());
            WireReader party = await client.WaitForAsync("PartyUpdate");
            long partyId = party.Long();
            Assert.Equal(FollowerAnswer.Ok, (await client.WaitForAsync("FollowerAnswer")).Byte());
            await client.SayAsync("PartyExcludeRequest", WorldChannel, new WireWriter().Long(partyId).Long(-uid).ToArray());
            Assert.Equal(partyId, (await client.WaitForAsync("PartyMembersLeft")).Long());

            await client.SayAsync("CompanionItemRequest", WorldChannel, new WireWriter().Long(uid).ToArray());   // not while it wears something
            await client.SayAsync("CompanionUndressRequest", WorldChannel, new WireWriter().Long(uid).ToArray());
            await client.WaitForAsync("CompanionWears");
            Mine(Breastplate);
            await client.SayAsync("CompanionItemRequest", WorldChannel, new WireWriter().Long(uid).ToArray());
            Assert.Equal(0, (await client.WaitForAsync("CompanionsLeft")).Byte());
            await client.WaitForAsync("InventoryChanges");
            Assert.Equal(Known, Mine(TrankItem).Companion);
        }
    }

    [Fact]
    public void Monsters_come_to_a_fight_in_the_states_they_are_always_in()
    {
        if (MapTests.Client is not { } folder)
            return;
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(folder);
        var spells = new FightSpells(new SpellBook(folder), kinds);
        Challenger trank = spells.Of(kinds[Trank], 10, -1, default);
        Assert.Equal(kinds[Trank].States.Count / 3, trank.Passives.Count(each => each.Id < 0));
        Assert.True(trank.Passives.Count > kinds[Trank].States.Count / 3 && trank.Spells.Count > 4);
        Assert.Empty(trank.Spells.Select(each => each.Id).Intersect(trank.Passives.Select(each => each.Id)));
    }
}
