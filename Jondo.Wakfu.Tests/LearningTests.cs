using System.Net;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>What a client is told when its character gains a level.</summary>
public sealed class LearningTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    private const int Iop = 8;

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

    [Fact]
    public async Task The_spells_of_the_levels_gained_are_learnt_at_once()
    {
        if (MapTests.Client is not { } folder)
            return;
        long id = _store.Add(new WakfuCharacter(0, 3, "Belnador", Iop, [1, 2], new Place(527, 8, 53, 0)) { IsNew = false }).Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            WakfuConnection side = await UntilInAsync();

            await _server.Parts.Quests.EarnAsync(side, Experience.Of(12));
            WireReader learned = await client.WaitForAsync("SpellsLearned");
            Assert.Equal(id, learned.Long());
            List<int> spells = [];
            while (learned.Left > 0)
            {
                int spell = learned.Int();
                Assert.Equal(((long)spell, (short)12), (learned.Long(), learned.Short()));
                spells.Add(spell);
            }

            var book = new SpellBook(folder);
            Assert.Equal(book.Of(Iop, 12).Where(spell => spell.FromLevel > 1).Select(spell => spell.Id).Order(), spells.Order());
        }
    }

    [Fact]
    public async Task The_quest_of_a_dragon_gives_a_Bellaphone_its_passive_at_once()
    {
        if (MapTests.Client is null)
            return;
        const int firstOfEmerald = 5815, aerafal = 8662;
        long id = _store.Add(new WakfuCharacter(0, 3, "Belnador", Lineage.Breed, [1, 2], new Place(527, 8, 53, 0)) { IsNew = false, Experience = Experience.Of(70) }).Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            WakfuConnection side = await UntilInAsync();
            var quests = _server.Parts.Quests;
            await quests.FinishAsync(side, quests.Book!.Quests[firstOfEmerald]);

            WireReader learned = await client.WaitForAsync("SpellsLearned");
            Assert.Equal((id, aerafal, (long)aerafal, (short)70, 0), (learned.Long(), learned.Int(), learned.Long(), learned.Short(), learned.Left));
        }
    }

    [Fact]
    public void How_far_it_has_gone_is_told_in_the_part_of_its_breed()
    {
        var writer = new WireWriter();
        new LineageNow(5, new LineageSheet(new Dictionary<int, int> { [3] = 2 }, 3)).Write(writer);
        Assert.Equal("0000000000000005" + "000A" + "1F" + "00" + "01" + "01" + "0300000002" + "03", Convert.ToHexString(writer.ToArray()));
    }

    private async Task<WakfuConnection> UntilInAsync()
    {
        for (int i = 0; i < 100 && !_server.Parts.Population.Everybody().Any(); i++)
            await Task.Delay(50);
        return _server.Parts.Population.Everybody().Single();
    }

    /// <summary>With a level of its own in it, the client would open no more places nor spells when the character gains one.</summary>
    [Fact]
    public void A_deck_goes_with_the_level_its_build_is_kept_at_and_none_otherwise()
    {
        if (MapTests.Client is not { } folder)
            return;
        var book = new SpellBook(folder);
        Assert.Equal(-1, SpellDeck.Of(book, Iop, 40, [new Server.Builds.Build(0, "One")]).Decks[0].Level);
        Assert.Equal(20, SpellDeck.Of(book, Iop, 40, [new Server.Builds.Build(0, "One") { Level = 20 }]).Decks[0].Level);
    }
}
