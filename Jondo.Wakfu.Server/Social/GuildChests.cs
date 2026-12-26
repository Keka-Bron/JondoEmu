using System.Collections.Concurrent;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Social;

/// <summary>The chests of the guilds, each with the tabs the guild has learnt, and its money.</summary>
public sealed class GuildChests(GuildHandler guilds, IWakfuItems items, IWakfuChests tabs, ItemHandler bags, TimeProvider clock)
{
    private const int Tabs = 4, Size = 40;

    /// <summary>The guilds own things under numbers no account has.</summary>
    private const long FirstOwner = 1_000_000_000_000;

    private const int Remembered = 20;

    private readonly ConcurrentDictionary<long, AccountChest> _chests = new();

    /// <summary>Who has one open, and at which tab.</summary>
    private readonly ConcurrentDictionary<WakfuConnection, int> _open = new();

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["GuildChestTabRequest"] = (client, body) => ShowAsync(client, body.Int());
        handlers["GuildChestRequest"] = (client, body) => ActAsync(client, GuildChestRequest.Read(body));
        handlers["GuildChestShiftRequest"] = (client, body) => ShiftAsync(client, GuildChestShiftRequest.Read(body));
        handlers["GuildMoneyRequest"] = (client, body) => PayAsync(client, body.Long());
    }

    private static GuildChestHistory HistoryOf(Guild guild) => new(guild.Moves, guild.MoneyMoves);

    private AccountChest? ChestOf(Guild guild) =>
        bags.Book is { } book ? _chests.GetOrAdd(guild.Id, id => new AccountChest(FirstOwner + id, items, tabs, book, Tabs, Size)) : null;

    private static bool HasTab(Guild guild, int tab) =>
        guild.Bonuses.Any(each => each.Active > 0 && GuildBonus.All.GetValueOrDefault(each.Id) is { Kind: GuildBonusKind.Chest } bonus && bonus.Value == tab);

    private static string NameOf(int tab) => $"{tab + 1}";

    /// <summary>Somebody opens the chest of its guild, in one of the places for it.</summary>
    public Task OpenAsync(WakfuConnection client)
    {
        if (guilds.Of(client) is not { } guild)
            return Task.CompletedTask;
        _open[client] = 0;
        return client.SendAsync(new GuildChestOpened([.. Enumerable.Range(0, Tabs).Select(tab => HasTab(guild, tab))], guild.Kamas, HistoryOf(guild)));
    }

    public void Close(WakfuConnection client) => _open.TryRemove(client, out _);

    private Task ShowAsync(WakfuConnection client, int tab)
    {
        if (!_open.ContainsKey(client) || guilds.Of(client) is not { } guild || !HasTab(guild, tab) || ChestOf(guild) is not { } chest)
            return Task.CompletedTask;
        _open[client] = tab;
        return client.SendAsync(ContentOf(guild, chest, tab));
    }

    private static GuildChestContent ContentOf(Guild guild, AccountChest chest, int tab)
    {
        lock (chest)
            return new(tab, [.. chest.In(NameOf(tab)).Select(each => (each.Place, each.Item.Sheet))], HistoryOf(guild));
    }

    /// <summary>Everybody who is looking at a tab sees it as it is now.</summary>
    private Task TellAsync(long guildId, AccountChest chest, params int[] changed) =>
        Population.TellAsync(_open.Where(each => changed.Contains(each.Value) && guilds.Of(each.Key)?.Id == guildId)
            .Select(each => (each.Key, (IToClient)ContentOf(guilds.Of(each.Key)!, chest, each.Value))));

    private static bool MayTake(Guild guild, long character, int tab) =>
        guild.May(character, GuildRight.TakeFromChest) || guild.May(character, GuildRight.FirstChest + tab);

    private async Task ActAsync(WakfuConnection client, GuildChestRequest asked)
    {
        if (!_open.ContainsKey(client) || client is not { Character: { } character, Belongings: { } belongings } || bags.IsBusy(client)
            || guilds.Of(client) is not { } guild || !HasTab(guild, asked.Tab) || ChestOf(guild) is not { } chest)
            return;
        string tab = NameOf(asked.Tab);
        List<ItemChange> news = [];
        GuildChestMove? done = null;
        long now = clock.GetUtcNow().ToUnixTimeMilliseconds();
        lock (chest)
        {
            if (asked.Act == GuildChestAct.Put)
            {
                if (belongings.Find(asked.Uid) is { Bag: > 0, Locked: false } item && belongings.KindOf(item) is { CanBeTraded: true }
                    && Math.Min(Math.Min(asked.Quantity, item.Quantity), chest.RoomFor(tab, asked.Place, item)) is var going and > 0)
                {
                    news.AddRange(belongings.Remove(item.Uid, going));
                    chest.Put(tab, asked.Place, item with { Uid = going == item.Quantity ? item.Uid : items.NextUid(), Quantity = going });
                    done = new(character.Name, now, item.Sheet, going);
                }
            }
            else if (chest.Find(asked.Uid) is { } at && at.Tab == tab && chest.At(tab, at.Place) is { } there)
            {
                if (asked.Act == GuildChestAct.Move)
                    chest.Move(tab, at.Place, there.Quantity, tab, asked.Place);
                else if (MayTake(guild, character.Id, asked.Tab) && Math.Min(asked.Quantity, there.Quantity) is var going and > 0
                    && belongings.PutAt(there with { Uid = going == there.Quantity ? there.Uid : items.NextUid(), Quantity = going, Locked = false }, asked.Bag, asked.Place) is { } put)
                {
                    news.Add(put);
                    chest.Take(tab, at.Place, going);
                    done = new(character.Name, now, there.Sheet, -going);
                }
            }

            chest.Changes();
        }

        if (news.Count > 0)
            await client.SendAsync(new InventoryChanges(news, Announced: false));
        if (done is not null)
            await guilds.KeepAsync(guild.Id, each => each with { Moves = [done, .. each.Moves.Take(Remembered - 1)] });
        await TellAsync(guild.Id, chest, asked.Tab);
    }

    private async Task ShiftAsync(WakfuConnection client, GuildChestShiftRequest asked)
    {
        if (!_open.ContainsKey(client) || client.Character is not { } character || guilds.Of(client) is not { } guild || ChestOf(guild) is not { } chest
            || !HasTab(guild, asked.Tab) || !HasTab(guild, asked.ToTab) || !MayTake(guild, character.Id, asked.Tab))
            return;
        lock (chest)
        {
            chest.Move(NameOf(asked.Tab), asked.Place, int.MaxValue, NameOf(asked.ToTab), asked.ToPlace);
            chest.Changes();
        }

        await TellAsync(guild.Id, chest, asked.Tab, asked.ToTab);
    }

    /// <summary>Puts kamas in the chest, or below zero takes them out.</summary>
    private async Task PayAsync(WakfuConnection client, long amount)
    {
        if (amount == 0 || !_open.ContainsKey(client) || client.Character is not { } character || guilds.Of(client) is not { } guild
            || (amount < 0 && !guild.May(character.Id, GuildRight.TakeMoney)))
            return;
        bool enough = true;
        var move = new GuildMoneyMove(character.Name, clock.GetUtcNow().ToUnixTimeMilliseconds(), amount);
        if (amount > 0 && !await bags.PayAsync(client, -amount))
            return;
        await guilds.KeepAsync(guild.Id, each =>
        {
            enough = each.Kamas + amount >= 0;
            return enough ? each with { Kamas = each.Kamas + amount, MoneyMoves = [move, .. each.MoneyMoves.Take(Remembered - 1)] } : each;
        });
        if (amount < 0 && enough)
            await bags.PayAsync(client, -amount);
        if (guilds.Of(client) is { } now)
            await Population.TellAsync(_open.Keys.Where(each => guilds.Of(each)?.Id == guild.Id).Select(each => (each, (IToClient)new GuildChestMoney(now.Kamas, HistoryOf(now)))));
    }
}
