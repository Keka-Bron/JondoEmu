using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>How one becomes a citizen of a nation.</summary>
public sealed class NationTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    private const int Bonta = 31, Brakmar = 32, Reads = 28;
    private const long Board = 527;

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
    public async Task A_nation_is_chosen_once_at_its_board()
    {
        if (MapTests.Client is not { } folder)
            return;
        var board = new WorldElements(folder).Of(Board).Values.Single(element => element.Kind == ElementKind.NationBoard);
        long staff = FakeAccounts.Staff.Length;
        long id = _store.Add(new WakfuCharacter(0, staff, "Belnador", 8, [1, 2], new Place(Board, board.X, board.Y + 1, 0)) { IsNew = false })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, FakeAccounts.Staff);
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            WireReader now = await client.WaitForAsync("NationsNow");      // the client looks for its own before it comes in
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            Assert.Equal(30, now.Int());
            var amakna = new WireReader(now.Block());
            Assert.Equal((17, 30), ((int)amakna.Byte(), amakna.Int()));
            (long voting, long between, long begins, bool votes) = (amakna.Long(), amakna.Long(), amakna.Long(), amakna.Bool());
            Assert.Equal((2, 14), (TimeSpan.FromSeconds(voting).TotalDays, TimeSpan.FromSeconds(between).TotalDays));
            WorldClock clock = WorldEntry.ClockOf(WakfuCalendar.Auto, WakfuServer.DefaultClock.GetUtcNow());
            double away = (DateTimeOffset.FromUnixTimeMilliseconds(begins) - clock.Now).TotalDays;
            Assert.InRange(away, votes ? -2 : 0, votes ? 0 : 12);

            await client.SayAsync("ElementActionRequest", WorldChannel, new WireWriter().Long(board.Id).Short(Reads).ToArray());
            WireReader offers = await client.WaitForAsync("NationOffers");
            Assert.Equal((4, 30, 0), (offers.Int(), offers.Int(), offers.Int()));

            await client.SayAsync("NationJoinRequest", WorldChannel, new WireWriter().Int(Bonta).Short(0).ToArray());
            await client.WaitForAsync("NationsNow");
            await client.SayAsync("NationJoinRequest", WorldChannel, new WireWriter().Int(Brakmar).Short(0).ToArray());
            await client.SayAsync("DiplomacyRequest", WorldChannel, []);
            await client.WaitForAsync("NationsNow");
            Assert.Equal(Bonta, _store.Of(staff).Single().Nation);
            // Its client shows most of the achievements only to who has done this one, which it never shows itself.
            for (int wait = 0; wait < 100 && !_store.Storage.Quests.Of(id).Finished.ContainsKey(2192); wait++)
                await Task.Delay(20);
            Assert.True(_store.Storage.Quests.Of(id).Finished.ContainsKey(2192));
            Assert.Equal(1, _store.Citizens()[Bonta]);
        }
    }

    /// <summary>
    /// The number on the icon of the territories is a level and not how many there are: the client adds 2 for each that has all it wishes, 1 for
    /// some of it and -2 for nothing of it, and none for those that wish nothing (eKt.a, fBm). It does so with what it is told of its nation.
    /// </summary>
    [Theory]
    [InlineData(30, 24, 46)]
    [InlineData(31, 23, 44)]
    [InlineData(32, 23, 42)]
    [InlineData(33, 23, 42)]
    public void The_bonus_of_the_territories_is_the_level_that_the_client_reckons(int nation, int territories, int level)
    {
        if (MapTests.Client is null)
            return;
        HeldTerritory[] told = [.. _server.Parts.Nations.ProtectorsOf(nation).Select(_server.Parts.Nations.HoldingOf)];
        Assert.Equal(territories, told.Length);
        Assert.Equal(level, told.Sum(each => each.Wishes == 0 ? 0 : each.Granted == 0 ? -2 : each.Granted == each.Wishes ? 2 : 1));
        Assert.Equal(level, _server.Items.FromLands(nation));
    }
}
