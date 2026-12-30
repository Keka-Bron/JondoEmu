using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

public sealed class PrizeTests
{
    private const int Straw = 4278, Token = 14168;

    /// <summary>The window shows each thing of a prize with its own button, and can take all those of a sort.</summary>
    [Fact]
    public async Task What_waits_for_a_player_can_be_taken_one_thing_at_a_time()
    {
        if (MapTests.Client is not { } folder)
            return;
        using var store = new CharacterStore();
        await using var server = new WakfuServer(new WakfuSettings { Port = 0 }, new FakeAccounts(), store.Storage, _ => { });
        server.UseClient(folder);
        server.Start();
        long id = store.Add(new WakfuCharacter(0, FakeAccounts.Staff.Length, "Belnador", 8, [], new Place(527, 8, 53, 0)) { IsNew = false })!.Id;
        Prize two = store.Storage.Prizes.Add(new Prize(0, id, PrizeOrigin.Battle, 0, [(Straw, 3), (Token, 2)]) { Kamas = 500 });
        int Has(int kind) => store.Storage.Items.Of(id).Where(item => item.Kind == kind).Sum(item => item.Quantity);
        (FakeClient client, _) = await FakeClient.ArriveAsync(server.Port, FakeAccounts.Staff);
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", 2, new WireWriter().Long(id).LongText("Belnador").ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", 3, "en"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");

            await client.SayAsync("PrizeRequest", 3, new WireWriter().Text(two.Name).Text(two.NameOf(0)).Long(id).ToArray());
            await client.WaitForAsync("PrizesWaiting");
            Assert.Equal((3, 0, 0L), (Has(Straw), Has(Token), store.Storage.Items.Kamas(FakeAccounts.Staff.Length)));
            Prize rest = Assert.Single(store.Storage.Prizes.Of(id));
            Assert.Equal(((Token, 2), 500L), (Assert.Single(rest.Items), rest.Kamas));

            // Only the money: the item is left.
            await client.SayAsync("PrizesRequest", 3, new WireWriter().Long(id).Int(1).Int((int)PrizeKind.Kamas).Int(0).ToArray());
            await client.WaitForAsync("PrizesWaiting");
            Assert.Equal((0, 500L), (Has(Token), store.Storage.Items.Kamas(FakeAccounts.Staff.Length)));

            // What somebody of the staff sends waits there too.
            await client.SayAsync("VicinityChatRequest", 3, new WireWriter().Text($".present {Straw} 4 Belnador").ToArray());
            await client.WaitForAsync("PrizesWaiting");
            Assert.Equal([PrizeOrigin.Battle, PrizeOrigin.Staff], store.Storage.Prizes.Of(id).Select(prize => prize.Origin));

            await client.SayAsync("PrizesRequest", 3, new WireWriter().Long(id).Int(0).Int(0).ToArray());
            await client.WaitForAsync("PrizesWaiting");
            Assert.Equal((7, 2), (Has(Straw), Has(Token)));
            Assert.Empty(store.Storage.Prizes.Of(id));
        }
    }
}
