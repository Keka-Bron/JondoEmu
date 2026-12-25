using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>Houses: going in and out, locks, buying and selling, the guild's share. A house belongs to an account.</summary>
internal static partial class Dofus2Houses
{
    private const string Tag = "houses";
    private const uint LockDialog = 2, TradeDialog = 3;
    private const uint CodeChanged = 0, WrongCode = 1, Forbidden = 2;
    public const int HomePotion = 2542, GuildHousePotion = 8883;

    /// <summary>
    /// The house a character stands in, null outside. Several doors can lead to one inside: the door it came in by
    /// says which house it is.
    /// </summary>
    public static HouseDoor? HouseOf(Dofus2Player player)
    {
        if (Dofus2EstateData.RoomOn(player.MapId) is not { } room) return null;
        var state = Dofus2Estates.Of(player);
        if (state.House is { } known && known.Room == room) return known;
        var last = Dofus2EstateData.Doors.GetValueOrDefault(Dofus2HouseStore.VisitOf(player.Character.Id));
        return state.House = last?.Room == room ? last : Dofus2EstateData.Doors.Values.First(d => d.Room == room);
    }

    private static bool Owns(Dofus2Player player, HouseDoor door) =>
        Dofus2HouseStore.Of(door.Id)?.AccountId == player.Connection.AccountId;

    /// <summary>What the lock says to someone: go on, ask for the code, or never.</summary>
    internal enum Entry { Free, Code, Never }

    /// <summary>The owner always gets through; then the guild's rights; then the lock.</summary>
    internal static Entry DoorFor(HouseDeed? deed, long account, long guild) =>
        EntryFor(deed, deed?.Code ?? "", account, guild, HouseRights.GuildEnters, HouseRights.OthersKeptOut);

    internal static Entry ChestFor(HouseDeed? deed, string code, long account, long guild) =>
        EntryFor(deed, code, account, guild, HouseRights.GuildOpensChests, HouseRights.ChestsClosedToOthers);

    private static Entry EntryFor(HouseDeed? deed, string code, long account, long guild, HouseRights forGuild, HouseRights notOthers)
    {
        if (deed is null || deed.AccountId == account) return Entry.Free;
        if (deed.Rights.HasFlag(HouseRights.Shared))
        {
            bool mate = deed.GuildId != 0 && deed.GuildId == guild;
            if (mate && deed.Rights.HasFlag(forGuild)) return Entry.Free;
            if (!mate && deed.Rights.HasFlag(notOthers)) return Entry.Never;
        }
        return code == "" ? Entry.Free : Entry.Code;
    }

    private static long GuildIdOf(Dofus2Player player) => Dofus2EstateGuilds.Of(player.Character.Id)?.Id ?? 0;

    // ----- doors, chests and ways out -------------------------------------------------------------------------

    public static async Task<bool> UseAsync(Dofus2Player player, int element, uint uid)
    {
        int skill = (int)(uid - (uint)element * 256);
        if (Dofus2EstateData.DoorsOn(player.MapId).FirstOrDefault(d => d.Id == element) is { } door)
        {
            var deed = Dofus2HouseStore.Of(door.Id);
            if (!DoorSkills(door, deed, player.Connection.AccountId).Contains(skill)) return true;
            await Dofus2Estates.WithUseAsync(player, element, skill, () => skill switch
            {
                EnterSkill => KnockAsync(player, door),
                LockSkill or UnlockSkill => AskCodeAsync(player, door, 0, changing: true),
                BuySkill => ShowTradeAsync(player, door, buying: true),
                _ => ShowTradeAsync(player, door, buying: false),
            });
            return true;
        }
        if (HouseOf(player) is not { } house || house.Room.On(player.MapId) is not { } room) return false;
        if (room.Exits.Contains(element))
        {
            if (skill == ExitSkill) await Dofus2Estates.WithUseAsync(player, element, skill, () => LeaveAsync(player));
            return true;
        }
        if (!room.Chests.Contains(element)) return false;
        bool owner = Owns(player, house);
        if (skill == ChestOpenSkill)
            await Dofus2Estates.WithUseAsync(player, element, skill, () => OpenChestAsync(player, house, element));
        else if (owner && skill is ChestLockSkill or ChestUnlockSkill)
            await Dofus2Estates.WithUseAsync(player, element, skill, () => AskCodeAsync(player, house, element, changing: true));
        return true;
    }

    private static async Task KnockAsync(Dofus2Player player, HouseDoor door)
    {
        if (Dofus2Mounts.IsRiding(player)) await Dofus2Estates.SayAsync(player, 1, 118);
        else if (DoorFor(Dofus2HouseStore.Of(door.Id), player.Connection.AccountId, GuildIdOf(player)) == Entry.Free) await EnterAsync(player, door);
        else await AskCodeAsync(player, door, 0, changing: false);
    }

    public static Task EnterAsync(Dofus2Player player, HouseDoor door)
    {
        Dofus2Estates.Of(player).House = door;
        Dofus2HouseStore.SaveVisit(player.Character.Id, door.Id);
        Dofus2Log.Info(Tag, $"house {door.Id}: somebody goes in to {door.Room.Entrance}");
        return Dofus2World.TeleportAsync(player, door.Room.Entrance, door.Room.Cell);
    }

    /// <summary>Out to the street, beside the door one came in by.</summary>
    public static Task LeaveAsync(Dofus2Player player) => HouseOf(player) is not { } door ? Task.CompletedTask
        : Dofus2World.TeleportAsync(player, door.Map, Dofus2Interactives.Beside(door.Map, door.Cell));

    /// <summary>Whether the cell a character has walked onto leads out of the house.</summary>
    public static bool IsWayOut(long map, int cell) => Dofus2EstateData.RoomOn(map)?.On(map)?.ExitCells.Contains(cell) == true;

    private static async Task OpenChestAsync(Dofus2Player player, HouseDoor house, int element)
    {
        var chest = Dofus2HouseStore.ChestOf(house.Id, element);
        if (ChestFor(Dofus2HouseStore.Of(house.Id), chest.Code, player.Connection.AccountId, GuildIdOf(player)) == Entry.Free)
            await Dofus2EstateStorage.OpenAsync(player, chest);
        else await AskCodeAsync(player, house, element, changing: false);
    }

    // ----- codes ----------------------------------------------------------------------------------------------

    /// <summary>Opens the code window of a door, or of a chest when there is one.</summary>
    private static Task AskCodeAsync(Dofus2Player player, HouseDoor house, int chest, bool changing)
    {
        var state = Dofus2Estates.Open(player, EstateWindow.Lock);
        (state.About, state.Chest, state.Changing) = (house, chest, changing);
        return player.Connection.SendAsync(new LockableShowCodeDialogMessage { ChangeOrUse = changing, CodeSize = HouseStore.CodeLength });
    }

    public static async Task UseCodeAsync(Dofus2Player player, string typed)
    {
        var state = Dofus2Estates.Of(player);
        if (state is not { Window: EstateWindow.Lock, Changing: false, About: { } house }) return;
        int element = state.Chest;
        var deed = Dofus2HouseStore.Of(house.Id);
        string expected = element == 0 ? deed?.Code ?? "" : Dofus2HouseStore.ChestOf(house.Id, element).Code;
        long account = player.Connection.AccountId, guild = GuildIdOf(player);
        var entry = element == 0 ? DoorFor(deed, account, guild) : ChestFor(deed, expected, account, guild);
        bool opens = entry == Entry.Free || entry == Entry.Code && HouseStore.Matches(expected, Typed(typed));
        if (!opens) await player.Connection.SendAsync(new LockableCodeResultMessage { Result = entry == Entry.Never ? Forbidden : WrongCode });
        await Dofus2Estates.CloseAsync(player);
        if (!opens) return;
        if (element == 0) await EnterAsync(player, house);
        else await Dofus2EstateStorage.OpenAsync(player, Dofus2HouseStore.ChestOf(house.Id, element));
    }

    /// <summary>The client's keypad fills the digits left out with "_".</summary>
    private static string Typed(string code) => code.Replace("_", "");

    /// <summary>The owner sets a code on what the window is open for, or, from inside, on the house. An empty one unlocks it.</summary>
    public static async Task ChangeCodeAsync(Dofus2Player player, string typed, bool fromInside)
    {
        var state = Dofus2Estates.Of(player);
        bool window = state is { Window: EstateWindow.Lock, Changing: true };
        if (!fromInside && !window) return;
        var house = fromInside ? HouseOf(player) : state.About;
        int element = fromInside ? 0 : state.Chest;
        var code = HouseStore.Normalize(Typed(typed));
        if (house is null) return;
        if (!Owns(player, house) || code is null)
        {
            await player.Connection.SendAsync(new LockableCodeResultMessage { Result = code is null ? WrongCode : Forbidden });
            await Dofus2Estates.CloseAsync(player, LockDialog);
            return;
        }
        if (element == 0)
        {
            var deed = Dofus2HouseStore.Of(house.Id)!;
            deed.Code = code;
            Dofus2HouseStore.Save(deed);
        }
        else
        {
            var chest = Dofus2HouseStore.ChestOf(house.Id, element);
            chest.Code = code;
            Dofus2HouseStore.Save(chest);
        }
        await player.Connection.SendAsync(new LockableCodeResultMessage { Result = CodeChanged });
        await Dofus2Estates.CloseAsync(player, LockDialog);
        if (element == 0)
        {
            await player.Connection.SendAsync(new LockableStateUpdateHouseDoorMessage { Locked = code != "", HouseId = house.Id });
            await ShowDoorAsync(house);
        }
        else
        {
            await player.Connection.SendAsync(
                new LockableStateUpdateStorageMessage { Locked = code != "", MapId = (int)player.MapId, ElementId = (uint)element },
                new InteractiveElementUpdatedMessage { InteractiveElement = ChestElement(element, code, owner: true) });
        }
    }

    /// <summary>The door again, and the house it opens, for everybody in the street.</summary>
    private static async Task ShowDoorAsync(HouseDoor door)
    {
        var deed = Dofus2HouseStore.Of(door.Id);
        foreach (var other in Dofus2World.Online.Where(p => p.InWorld && p.MapId == door.Map).ToList())
            await other.Connection.SendAsync(
                new HousePropertiesMessage { Properties = OutsideFor(other, door) },
                new InteractiveElementUpdatedMessage { InteractiveElement = DoorElement(door, deed, other.Connection.AccountId) });
    }

    // ----- buying and selling ---------------------------------------------------------------------------------

    private static Task ShowTradeAsync(Dofus2Player player, HouseDoor door, bool buying)
    {
        Dofus2Estates.Open(player, EstateWindow.HouseTrade).About = door;
        int price = PriceOf(door, Dofus2HouseStore.Of(door.Id));
        return player.Connection.SendAsync(new PurchasableDialogMessage
        {
            BuyOrSell = buying, PurchasableId = (uint)door.Id, Price = (uint)(price > 0 ? price : door.Price),
        });
    }

    public static async Task BuyAsync(Dofus2Player player, uint proposed)
    {
        if (Dofus2Estates.Of(player) is not { Window: EstateWindow.HouseTrade, About: { } door }) return;
        // Two may want it at once: the second is told no, and nobody pays for a house already sold.
        if (!Selling.TryAdd(door.Id, true))
        {
            await player.Connection.SendAsync(new HouseBuyResultMessage { HouseId = (uint)door.Id, Bought = false, RealPrice = proposed });
            await Dofus2Estates.CloseAsync(player);
            return;
        }
        try
        {
            await BuyAsync(player, door, proposed);
        }
        finally
        {
            Selling.TryRemove(door.Id, out _);
        }
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<long, bool> Selling = new();

    private static async Task BuyAsync(Dofus2Player player, HouseDoor door, uint proposed)
    {
        var connection = player.Connection;
        var old = Dofus2HouseStore.Of(door.Id);
        int price = PriceOf(door, old);
        int most = MostHouses(connection.AccountId);
        bool full = Dofus2HouseStore.OfAccount(connection.AccountId).Count >= most;
        bool poor = player.Progress.Kamas < price;
        if (full) await Dofus2Estates.SayAsync(player, 1, 32, most.ToString());
        else if (poor) await Dofus2Estates.SayAsync(player, 1, 82);
        if (full || poor || price <= 0 || proposed != price || old?.AccountId == connection.AccountId)
        {
            await connection.SendAsync(new HouseBuyResultMessage { HouseId = (uint)door.Id, Bought = false, RealPrice = (uint)Math.Max(0, price) });
            await Dofus2Estates.CloseAsync(player);
            return;
        }
        var chests = old is null ? [] : door.Room.Maps.SelectMany(m => m.Chests).Select(e => Dofus2HouseStore.ChestOf(door.Id, e)).ToList();
        foreach (var chest in chests) await Dofus2EstateStorage.Of(chest).CloseAsync();
        HandedOver? handed = null;
        bool bought = Dofus2Ledger.Together(() =>
        {
            // The windows of the chests took a moment to close: the price and the purse are looked at again.
            if (Dofus2HouseStore.Of(door.Id) != old || PriceOf(door, old) != price || player.Progress.Kamas < price) return false;
            Dofus2Commerce.Pay(player, -price);
            if (old is not null) handed = HandOver(old, chests, price);
            Dofus2HouseStore.Save(new HouseDeed
            {
                HouseId = door.Id, AccountId = connection.AccountId, CharacterId = player.Character.Id, Owner = connection.AccountNickname,
            });
            return true;
        }, player);
        if (!bought)
        {
            await connection.SendAsync(new HouseBuyResultMessage { HouseId = (uint)door.Id, Bought = false, RealPrice = (uint)price });
            await Dofus2Estates.CloseAsync(player);
            return;
        }
        if (handed is not null) await TellSellerAsync(door, old!, handed, price, connection.AccountNickname);
        Dofus2Log.Info(Tag, $"house {door.Id} sold for {price}");
        // The door first: the client names the bought house by the owner it knows for it when the result comes (HouseFrame).
        await ShowDoorAsync(door);
        await connection.SendAsync(Dofus2Estates.Purse(player),
            new HouseBuyResultMessage { HouseId = (uint)door.Id, Bought = true, RealPrice = (uint)price }, AccountHouses(connection.AccountId));
        await Dofus2Estates.CloseAsync(player);
    }

    /// <summary>One house per character of the account.</summary>
    private static int MostHouses(long account) =>
        Math.Max(1, DatabaseManager.GetCharactersByAccountId(account, Dofus2Settings.CharacterServerId).Count);

    /// <summary>What the seller of a house got from its chests, the guild that shared it, and what its bank is told.</summary>
    private sealed record HandedOver(long Kamas, int Lots, long Guild, List<NetworkMessage> Arrived);

    /// <summary>The seller gets the price and what the chests held; the guild loses its share, the chests their codes.</summary>
    private static HandedOver HandOver(HouseDeed old, List<HouseChest> chests, int price)
    {
        long guild = Unshare(old);
        List<NetworkMessage> arrived = [Dofus2EstateBank.Pay(old.AccountId, price)];
        long kamas = 0;
        int lots = 0;
        foreach (var chest in chests)
        {
            var (chestKamas, items) = Dofus2EstateStorage.Empty(chest);
            kamas += chestKamas;
            lots += items.Count;
            foreach (var item in items) arrived.Add(Dofus2EstateBank.Store(old.AccountId, item, item.Quantity));
        }
        if (kamas > 0) arrived.Add(Dofus2EstateBank.Pay(old.AccountId, kamas));
        return new HandedOver(kamas, lots, guild, arrived);
    }

    private static async Task TellSellerAsync(HouseDoor door, HouseDeed old, HandedOver handed, int price, string buyer)
    {
        var (kamas, lots, guild, arrived) = handed;
        await TellUnsharedAsync(door, old, guild, sold: true);
        await Dofus2EstateBank.ShowAsync(old.AccountId, arrived);
        foreach (var seller in Dofus2World.Online.Where(p => p.Connection.AccountId == old.AccountId).ToList())
        {
            await Dofus2Estates.SayAsync(seller, 4, 5, price.ToString(), buyer);
            if (kamas > 0) await Dofus2Estates.SayAsync(seller, 1, 263, kamas.ToString());
            if (lots > 0) await Dofus2Estates.SayAsync(seller, 1, 264, lots.ToString());
            await seller.Connection.SendAsync(new HouseSoldMessage { HouseId = (uint)door.Id, RealPrice = (uint)price, BuyerName = buyer },
                AccountHouses(old.AccountId, door.Id));
        }
    }

    /// <summary>The owner puts it up for sale, changes the price, or with 0 takes it off.</summary>
    public static async Task SellAsync(Dofus2Player player, uint price, bool fromInside)
    {
        var state = Dofus2Estates.Of(player);
        var door = fromInside ? HouseOf(player) : state is { Window: EstateWindow.HouseTrade } ? state.About : null;
        if (door is null || !Owns(player, door) || price > int.MaxValue)
        {
            await Dofus2Estates.CloseAsync(player, TradeDialog);
            return;
        }
        var deed = Dofus2HouseStore.Of(door.Id)!;
        long guild = Dofus2Ledger.Together(() =>
        {
            Dofus2HouseStore.Keep(deed);
            long shared = price > 0 ? Unshare(deed) : 0;
            deed.Price = (int)price;
            Dofus2HouseStore.Save(deed);
            return shared;
        });
        await TellUnsharedAsync(door, deed, guild, sold: false);
        // With the owner's own name the client says it is for sale, or, for 0, no longer.
        await player.Connection.SendAsync(new HouseSoldMessage { HouseId = (uint)door.Id, RealPrice = price, BuyerName = deed.Owner });
        await Dofus2Estates.CloseAsync(player, TradeDialog);
        await ShowDoorAsync(door);
    }

    public static AccountHouseMessage AccountHouses(long account, int except = 0) => new()
    {
        Houses = Dofus2HouseStore.OfAccount(account).Where(d => d.HouseId != except)
            .Select(d => Dofus2EstateData.Doors.GetValueOrDefault(d.HouseId)).OfType<HouseDoor>().Select(ForAccount).ToList(),
    };

    // ----- sending people out ---------------------------------------------------------------------------------

    public static async Task KickAsync(Dofus2Player player, int actorId)
    {
        if (HouseOf(player) is not { } house || !Owns(player, house)) return;
        if (Dofus2World.OnMap(player.MapId, actorId) is not { } guest || guest == player || HouseOf(guest) != house || guest.Fight is not null) return;
        await Dofus2Estates.SayAsync(guest, 0, 18, player.Character.Name);
        await LeaveAsync(guest);
    }

    public static Task KickMerchantAsync(Dofus2Player player, int cell) =>
        HouseOf(player) is { } house && Owns(player, house) ? Dofus2Merchants.SendAwayAsync(player.MapId, cell) : Task.CompletedTask;

    // ----- the guild's share ----------------------------------------------------------------------------------

    public static IEnumerable<HouseInformationsForGuild> OfGuild(long guildId) => Dofus2HouseStore.OfGuild(guildId)
        .Where(d => Dofus2EstateData.Doors.ContainsKey(d.HouseId)).Select(d => ForGuild(Dofus2EstateData.Doors[d.HouseId], d));

    /// <summary>How many houses a guild may share: one at level 10 and one more every 10 levels.</summary>
    public static int MostShared(int guildLevel) => guildLevel / Dofus2EstateGuilds.LevelsPerEstate;

    public static async Task ShowRightsAsync(Dofus2Player player)
    {
        if (HouseOf(player) is not { } house) return;
        var deed = Dofus2HouseStore.Of(house.Id);
        var guild = deed is { GuildId: not 0 } ? Dofus2EstateGuilds.ById(deed.GuildId) : null;
        await player.Connection.SendAsync(guild is null
            ? new HouseGuildNoneMessage { HouseId = (uint)house.Id }
            : new HouseGuildRightsMessage { HouseId = (uint)house.Id, GuildInfo = guild.Informations, Rights = (uint)deed!.Rights });
    }

    public static async Task ShareAsync(Dofus2Player player, bool enable, uint rights)
    {
        if (HouseOf(player) is not { } house || !Owns(player, house)) return;
        var deed = Dofus2HouseStore.Of(house.Id)!;
        if (!enable) await UnshareAsync(house, deed, sold: false, say: false);
        else if (Dofus2EstateGuilds.Of(player.Character.Id) is { } guild)
        {
            if (deed.Price > 0) await Dofus2Estates.SayAsync(player, 1, 336);
            else if (deed.GuildId != guild.Id && Dofus2HouseStore.OfGuild(guild.Id).Count >= MostShared(guild.Level))
                await Dofus2Estates.SayAsync(player, 1, 151);
            else
            {
                if (deed.GuildId != 0 && deed.GuildId != guild.Id) await UnshareAsync(house, deed, sold: false, say: false);
                deed.GuildId = guild.Id;
                deed.Rights = (HouseRights)(rights & 0x1FF) | HouseRights.Shared;
                Dofus2HouseStore.Save(deed);
                foreach (var mate in Dofus2EstateGuilds.Online(guild.Id))
                    await mate.Connection.SendAsync(new GuildHouseUpdateInformationMessage { HousesInformations = ForGuild(house, deed) });
            }
        }
        await ShowRightsAsync(player);
        await ShowDoorAsync(house);
    }

    private static async Task UnshareAsync(HouseDoor door, HouseDeed deed, bool sold, bool say = true) =>
        await TellUnsharedAsync(door, deed, Unshare(deed), sold, say);

    /// <summary>Takes a house from the guild that shares it; answers which one it was, 0 when none did.</summary>
    private static long Unshare(HouseDeed deed) => Dofus2Ledger.Together(() =>
    {
        long guild = deed.GuildId;
        if (guild == 0) return 0;
        Dofus2HouseStore.Keep(deed);
        deed.GuildId = 0;
        deed.Rights = HouseRights.None;
        Dofus2HouseStore.Save(deed);
        return guild;
    });

    private static async Task TellUnsharedAsync(HouseDoor door, HouseDeed deed, long guild, bool sold, bool say = true)
    {
        if (guild == 0) return;
        foreach (var mate in Dofus2EstateGuilds.Online(guild))
        {
            await mate.Connection.SendAsync(new GuildHouseRemoveMessage { HouseId = (uint)door.Id });
            if (say && sold) await Dofus2Estates.SayAsync(mate, 1, 278, deed.Owner);
        }
    }

    /// <summary>Into a house of the guild from wherever one is; the caller takes the potion when it answers true.</summary>
    public static async Task<bool> EnterGuildHouseAsync(Dofus2Player player, uint houseId)
    {
        var deed = Dofus2HouseStore.Of((int)houseId);
        long guild = GuildIdOf(player);
        if (deed is null || guild == 0 || deed.GuildId != guild || !Dofus2EstateData.Doors.TryGetValue(deed.HouseId, out var door)) return false;
        return await JumpInAsync(player, door, deed, deed.Rights.HasFlag(HouseRights.Teleport) || deed.AccountId == player.Connection.AccountId);
    }

    /// <summary>The home potion: into one's own house.</summary>
    public static async Task<bool> GoHomeAsync(Dofus2Player player)
    {
        var deed = Dofus2HouseStore.OfAccount(player.Connection.AccountId).FirstOrDefault(d => Dofus2EstateData.Doors.ContainsKey(d.HouseId));
        if (deed is not null) return await JumpInAsync(player, Dofus2EstateData.Doors[deed.HouseId], deed, allowed: true);
        await Dofus2Estates.SayAsync(player, 1, 61);
        return false;
    }

    private static async Task<bool> JumpInAsync(Dofus2Player player, HouseDoor door, HouseDeed deed, bool allowed)
    {
        if (player.Fight is not null || Dofus2Estates.Busy(player)) return false;
        int refusal = !allowed ? 136
            : HouseOf(player) == door ? 259
            : Dofus2Mounts.IsRiding(player) ? 118
            : DoorFor(deed, player.Connection.AccountId, GuildIdOf(player)) != Entry.Free ? 26 : 0;
        if (refusal != 0)
        {
            await Dofus2Estates.SayAsync(player, 1, (uint)refusal);
            return false;
        }
        await EnterAsync(player, door);
        return true;
    }
}
