using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.Items;

namespace Jondo.Wakfu.Server.Shop;

/// <summary>The client's Gift Items: what has been bought in the shop waits there. Without a shop there is nothing, but what was bought is still given.</summary>
public sealed class GiftHandler(ShopWallet wallet, ItemHandler items, Action<string> log)
{
    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        // The client says its language to ask for its gifts: on coming into a world, and when it closes the shop.
        WakfuHandler loaded = handlers["PlayerLanguage"];
        handlers["PlayerLanguage"] = async (client, body) =>
        {
            await loaded(client, body);
            await TellAsync(client);
        };
        handlers["GiftTakeRequest"] = TakeAsync;
    }

    public Task TellAsync(WakfuConnection client) => client is { IsSimulated: false, InWorld: true, Character: not null }
        ? client.SendAsync(new GiftList(wallet.GiftsOf(client))) : Task.CompletedTask;

    private async Task TakeAsync(WakfuConnection client, WireReader body)
    {
        GiftTakeRequest asked = GiftTakeRequest.Read(body);
        (int Item, int Quantity)? gift = client is { Character: { } character, Account: { IsSimulated: false } account } && character.AccountId == account.Id
            ? wallet.TakeGift(account.Id, asked.Id, asked.All) : null;
        if (gift is { } given)
        {
            log($"character {client.Character!.Id} takes gift {asked.Id}, {given.Quantity} of {given.Item}");
            if (ShopWallet.IsSeed(asked.Id))
            {
                await client.SendAsync(new AccountItemChanged(new AccountItemChange(ShopWallet.SeedIcon, 1)));
                await StaffCommands.SayAsync(client, Texts.SeedsClaimed(client.Language, 1));
            }
            else
                await items.GiveAsync(client, given.Item, given.Quantity);
        }

        await client.SendAsync(new GiftTaken(gift is not null));
    }
}
