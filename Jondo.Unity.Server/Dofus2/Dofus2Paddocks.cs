using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// Paddocks: what their gate does, buying and selling them for a guild, and the breeding objects in them. The mounts
/// themselves are Dofus2Mounts'; what they do there, Dofus2Breeding's.
/// </summary>
internal static class Dofus2Paddocks
{
    private const string Tag = "paddocks";
    private const int GateType = 120, AccessSkill = 175, BuySkill = 176, SellSkill = 177, PriceSkill = 178;
    public const int GuildPotion = 9035;

    private static PaddockPlace? PlaceOf(long map) => Dofus2EstateData.Paddocks.GetValueOrDefault(map);

    /// <summary>What it costs: a guild's, what its leader asks; nobody's, its own price; 0 when it is not for sale.</summary>
    public static int PriceOf(PaddockPlace place) =>
        place.Public ? 0 : Dofus2PaddockStore.Of(place.Map) is { GuildId: not 0 } deed ? deed.Price : place.Price;

    /// <summary>What a character may do in a paddock: anybody uses a public one, and only the owning guild its own.</summary>
    public static PaddockRights RightsIn(Dofus2Player player, PaddockPlace place)
    {
        if (place.Public) return PaddockRights.Use;
        long guild = Dofus2PaddockStore.Of(place.Map)?.GuildId ?? 0;
        return guild != 0 && Dofus2EstateGuilds.Of(player.Character.Id)?.Id == guild
            ? Dofus2EstateGuilds.RightsOf(player.Character.Id) : PaddockRights.None;
    }

    private static bool Leads(Dofus2Player player, PaddockPlace place) => RightsIn(player, place).HasFlag(PaddockRights.Leader);

    // ----- what the client is told ----------------------------------------------------------------------------

    internal static PaddockInformations Describe(PaddockPlace place, PaddockDeed? deed, EstateGuild? guild)
    {
        PaddockInformations info = place.Public ? new PaddockInformations()
            : deed is null || deed.GuildId == 0 ? new PaddockBuyableInformations { Price = (uint)place.Price }
            : guild is null ? new PaddockAbandonnedInformations { Price = (uint)deed.Price, GuildId = (int)deed.GuildId }
            : new PaddockPrivateInformations { Price = (uint)deed.Price, GuildId = (int)deed.GuildId, GuildInfo = guild.Informations };
        info.MaxOutdoorMount = info.MaxItems = (uint)place.Places;
        return info;
    }

    private static PaddockPropertiesMessage PropertiesOf(PaddockPlace place)
    {
        var deed = Dofus2PaddockStore.Of(place.Map);
        return new PaddockPropertiesMessage { Properties = Describe(place, deed, deed is null ? null : Dofus2EstateGuilds.ById(deed.GuildId)) };
    }

    internal static PaddockContentInformations ContentOf(PaddockPlace place)
    {
        var (x, y) = Dofus2Interactives.PositionOf(place.Map);
        return new PaddockContentInformations
        {
            MaxOutdoorMount = (uint)place.Places, MaxItems = (uint)place.Places, PaddockId = (int)place.Map, WorldX = x, WorldY = y,
            MapId = (int)place.Map, SubAreaId = (uint)Dofus2Maps.SubAreaOf(place.Map), Abandonned = false,
            MountsInformations = Dofus2MountStore.InPaddock(place.Map).Select(m => new MountInformationsForPaddock
            {
                ModelId = m.Model, Name = m.Sheet.Name, OwnerName = m.Sheet.OwnerName,
            }).ToList(),
        };
    }

    public static PaddockInformationsForSell ForSale(PaddockPlace place)
    {
        var (x, y) = Dofus2Interactives.PositionOf(place.Map);
        var owner = Dofus2PaddockStore.Of(place.Map) is { GuildId: not 0 } deed ? Dofus2EstateGuilds.ById(deed.GuildId) : null;
        return new PaddockInformationsForSell
        {
            GuildOwner = owner?.Name ?? "", WorldX = x, WorldY = y, SubAreaId = (uint)Dofus2Maps.SubAreaOf(place.Map),
            NbMount = place.Places, NbObject = place.Places, Price = (uint)PriceOf(place),
        };
    }

    public static IEnumerable<PaddockContentInformations> OfGuild(long guild) =>
        Dofus2PaddockStore.OfGuild(guild).Select(d => PlaceOf(d.Map)).OfType<PaddockPlace>().Select(ContentOf);

    private static InteractiveElement Gate(Dofus2Player player, PaddockPlace place)
    {
        int price = PriceOf(place);
        var skills = new List<int> { AccessSkill };
        if (Leads(player, place)) skills.Add(price > 0 ? PriceSkill : SellSkill);
        else if (price > 0) skills.Add(BuySkill);
        return Dofus2Houses.Element(place.Element, GateType, [.. skills]);
    }

    public static void Furnish(Dofus2Player player, MapComplementaryInformationsDataMessage map)
    {
        if (PlaceOf(player.MapId) is not { } place) return;
        map.InteractiveElements.RemoveAll(e => e.ElementId == place.Element);
        map.InteractiveElements.Add(Gate(player, place));
    }

    public static IEnumerable<GameRolePlayActorInformations> ActorsOn(long map) =>
        PlaceOf(map) is null ? [] : Dofus2MountStore.InPaddock(map).Select(Dofus2MountViews.ActorOf);

    internal static PaddockItem ItemOf(PaddockObject thing) => new()
    {
        CellId = (uint)thing.Cell, ObjectGID = (uint)thing.Gid,
        Durability = new ItemDurability { Durability = thing.Durability, DurabilityMax = thing.DurabilityMax },
    };

    /// <summary>The paddock of the map just shown: whose it is, and what stands in it.</summary>
    public static async Task ShowAsync(Dofus2Player player)
    {
        if (PlaceOf(player.MapId) is not { } place) return;
        await player.Connection.SendAsync(PropertiesOf(place));
        var things = Dofus2PaddockStore.ObjectsOn(place.Map);
        List<PaddockItem> shown;
        lock (things) shown = things.Select(ItemOf).ToList();
        if (shown.Count > 0) await player.Connection.SendAsync(new GameDataPaddockObjectListAddMessage { PaddockItemDescription = shown });
    }

    /// <summary>The paddock again for everybody at its gate, after it changes hands or price.</summary>
    private static async Task ShowAgainAsync(PaddockPlace place)
    {
        foreach (var other in Dofus2World.Online.Where(p => p.InWorld && p.MapId == place.Map).ToList())
            await other.Connection.SendAsync(PropertiesOf(place), new InteractiveElementUpdatedMessage { InteractiveElement = Gate(other, place) });
    }

    // ----- the gate -------------------------------------------------------------------------------------------

    public static async Task<bool> UseAsync(Dofus2Player player, int element, uint uid)
    {
        if (PlaceOf(player.MapId) is not { } place || place.Element != element) return false;
        int skill = (int)(uid - (uint)element * 256);
        if (Gate(player, place).EnabledSkills.All(s => s.SkillId != skill)) return true;
        await Dofus2Estates.WithUseAsync(player, element, skill, () => skill == AccessSkill
            ? Dofus2MountStable.OpenAsync(player, RightsIn(player, place).HasFlag(PaddockRights.Use) ? place : null)
            : ShowTradeAsync(player, place, selling: skill != BuySkill));
        return true;
    }

    private static Task ShowTradeAsync(Dofus2Player player, PaddockPlace place, bool selling)
    {
        int price = PriceOf(place);
        Dofus2Estates.Open(player, EstateWindow.PaddockTrade).Price = price;
        return player.Connection.SendAsync(new PaddockSellBuyDialogMessage
        {
            Bsell = selling, OwnerId = (uint)Math.Max(0, Dofus2PaddockStore.Of(place.Map)?.GuildId ?? 0), Price = (uint)(price > 0 ? price : place.Price),
        });
    }

    /// <summary>How many paddocks a guild of a level may hold: one at level 10 and one more every 10 levels.</summary>
    public static int MostFor(int guildLevel) => guildLevel / Dofus2EstateGuilds.LevelsPerEstate;

    /// <summary>The message (type 1) that says why a guild leader cannot buy a paddock, 0 when nothing stops it.</summary>
    internal static int Refusal(PaddockPlace place, int price, EstateGuild? guild, bool leader, bool own, int held, bool hasMount, long kamas) =>
        place.Public ? 96 : price <= 0 || own ? 97 : guild is null || !leader ? 98 : held >= MostFor(guild.Level) ? 103
        : !hasMount ? 119 : kamas < price ? 82 : 0;

    public static async Task BuyAsync(Dofus2Player player)
    {
        if (Dofus2Estates.Of(player).Window != EstateWindow.PaddockTrade || PlaceOf(player.MapId) is not { } place) return;
        int shown = Dofus2Estates.Of(player).Price;
        await Dofus2Estates.CloseAsync(player);
        // Two may want it at once: the second finds it being sold, and sees it with its new owner.
        if (!Selling.TryAdd(place.Map, true)) return;
        try
        {
            // The owner put another price on it with the window open: nobody pays what it was not shown.
            if (PriceOf(place) != shown) await ShowTradeAsync(player, place, selling: false);
            else await BuyAsync(player, place);
        }
        finally
        {
            Selling.TryRemove(place.Map, out _);
        }
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<long, bool> Selling = new();

    private static async Task BuyAsync(Dofus2Player player, PaddockPlace place)
    {
        var guild = Dofus2EstateGuilds.Of(player.Character.Id);
        PaddockDeed? old = null;
        int price = 0;
        long leader = 0;
        List<Dofus2Mount> theirs = [];
        var arrived = new List<NetworkMessage>();
        var seller = default(DbCharacter);
        int refusal = Dofus2Ledger.Together(() =>
        {
            old = Dofus2PaddockStore.Of(place.Map);
            price = PriceOf(place);
            int why = Refusal(place, price, guild, Dofus2EstateGuilds.RightsOf(player.Character.Id).HasFlag(PaddockRights.Leader),
                guild is not null && old?.GuildId == guild.Id, guild is null ? 0 : Dofus2PaddockStore.OfGuild(guild.Id).Count,
                Dofus2MountStore.Equipped(player.Character.Id) is not null, player.Progress.Kamas);
            if (why != 0) return why;
            seller = old is not { GuildId: not 0 } ? null : LeaderOf(old.GuildId, out leader);
            Dofus2Commerce.Pay(player, -price);
            if (old is { GuildId: not 0 })
            {
                if (seller is not null) arrived.Add(Dofus2EstateBank.Pay(seller.AccountId, price));
                theirs = Dofus2MountStore.InPaddock(place.Map).ToList();
                foreach (var mount in theirs) Dofus2MountStore.Move(mount, MountPlace.Shed);
            }
            Dofus2PaddockStore.Save(new PaddockDeed { Map = place.Map, GuildId = guild!.Id });
            return 0;
        }, player);
        if (refusal != 0)
        {
            await Dofus2Estates.SayAsync(player, 1, (uint)refusal);
            return;
        }
        await player.Connection.SendAsync(Dofus2Estates.Purse(player));
        if (old is { GuildId: not 0 })
        {
            if (seller is not null) await Dofus2EstateBank.ShowAsync(seller.AccountId, arrived);
            await TellHandedOverAsync(place, old, price, guild!.Name, seller is null ? 0 : leader, theirs);
        }
        Dofus2Log.Info(Tag, $"paddock {place.Map} bought for {price}");
        foreach (var mate in Dofus2EstateGuilds.Online(guild!.Id))
            await mate.Connection.SendAsync(new GuildPaddockBoughtMessage { PaddockInfo = ContentOf(place) });
        await ShowAgainAsync(place);
    }

    /// <summary>Who leads a guild, through whom it is paid.</summary>
    private static DbCharacter? LeaderOf(long guild, out long leader)
    {
        leader = Dofus2EstateGuilds.Members(guild).FirstOrDefault(m => Dofus2EstateGuilds.RightsOf(m).HasFlag(PaddockRights.Leader));
        return leader == 0 ? null : DatabaseManager.GetCharacterById(leader);
    }

    /// <summary>The old guild was paid through its leader, and the mounts its members had there went to their stables.</summary>
    private static async Task TellHandedOverAsync(PaddockPlace place, PaddockDeed old, int price, string buyer, long leader, List<Dofus2Mount> mounts)
    {
        foreach (var mate in Dofus2EstateGuilds.Online(old.GuildId))
            await mate.Connection.SendAsync(new GuildPaddockRemovedMessage { PaddockId = (int)place.Map });
        if (leader != 0 && Dofus2World.Online.FirstOrDefault(p => p.Character.Id == leader) is { } online)
            await Dofus2Estates.SayAsync(online, 4, 17, price.ToString(), buyer);
        foreach (var mount in mounts)
        {
            await Dofus2World.BroadcastAsync(place.Map, new GameContextRemoveElementMessage { Id = Dofus2MountViews.ActorIdOf(mount) });
            if (Dofus2World.Online.FirstOrDefault(p => p.Character.Id == mount.OwnerId) is { } owner)
                await Dofus2Estates.SayAsync(owner, 0, 158, mount.Sheet.Name);
        }
    }

    public static async Task SellAsync(Dofus2Player player, uint price)
    {
        if (Dofus2Estates.Of(player).Window != EstateWindow.PaddockTrade || PlaceOf(player.MapId) is not { } place) return;
        await Dofus2Estates.CloseAsync(player);
        bool offered = Dofus2Ledger.Together(() =>
        {
            var deed = Dofus2PaddockStore.Of(place.Map);
            if (deed is null || !Leads(player, place) || price > int.MaxValue) return false;
            int before = deed.Price;
            Dofus2Ledger.Undo(() => deed.Price = before);
            deed.Price = (int)price;
            Dofus2PaddockStore.Save(deed);
            return true;
        });
        if (!offered)
        {
            await Dofus2Estates.SayAsync(player, 1, place.Public ? 94u : 95u);
            return;
        }
        await ShowAgainAsync(place);
    }

    /// <summary>To a paddock of the guild from wherever one is; the caller takes the potion when it answers true.</summary>
    public static async Task<bool> EnterGuildPaddockAsync(Dofus2Player player, int paddockId)
    {
        long guild = Dofus2EstateGuilds.Of(player.Character.Id)?.Id ?? 0;
        if (PlaceOf(paddockId) is not { } place || guild == 0 || player.Fight is not null || Dofus2Estates.Busy(player)) return false;
        if (Dofus2PaddockStore.Of(place.Map)?.GuildId != guild)
        {
            await Dofus2Estates.SayAsync(player, 1, 100);
            return false;
        }
        await Dofus2World.TeleportAsync(player, place.Map, Dofus2Interactives.Beside(place.Map, place.Cell));
        return true;
    }

    // ----- breeding objects -----------------------------------------------------------------------------------

    /// <summary>How many uses an object lasts.</summary>
    public static int DurabilityOf(BreedingObject thing) => 100 * thing.Size;

    /// <summary>The paddock of the map when the character may arrange it; otherwise says why not.</summary>
    private static async Task<PaddockPlace?> ArrangedByAsync(Dofus2Player player)
    {
        if (PlaceOf(player.MapId) is not { } place) return null;
        if (!place.Public && RightsIn(player, place).HasFlag(PaddockRights.Organize)) return place;
        await Dofus2Estates.SayAsync(player, 1, place.Public ? 92u : 93u);
        return null;
    }

    /// <summary>Whether an object can stand on a cell: the paddock's ground, with nothing on it.</summary>
    internal static bool IsFree(long map, int cell, IEnumerable<PaddockObject> things) =>
        Dofus2EstateData.FarmCells(map).Contains(cell) && things.All(t => t.Cell != cell);

    public static async Task PlaceObjectAsync(Dofus2Player player, uint uid, int cell)
    {
        var item = player.Inventory.FirstOrDefault(i => i.Uid == uid && i.Position == Dofus2Items.Bag);
        if (item is null || !Dofus2EstateData.Objects.TryGetValue(item.Gid, out var model)) return;
        if (model.Kind == BreedingKind.Remover)
        {
            await RemoveObjectAsync(player, cell);
            return;
        }
        if (await ArrangedByAsync(player) is not { } place) return;
        var things = Dofus2PaddockStore.ObjectsOn(place.Map);
        var thing = new PaddockObject { Map = place.Map, Cell = cell, Gid = item.Gid, Durability = DurabilityOf(model), DurabilityMax = DurabilityOf(model) };
        var placed = Dofus2Ledger.Together(() =>
        {
            lock (things)
            {
                if (things.Count >= place.Places || !IsFree(place.Map, cell, things) || !player.Inventory.Contains(item)) return null;
                Dofus2PaddockStore.Keep(things);
                Dofus2PaddockStore.Save(thing);
                things.Add(thing);
            }
            return Dofus2Estates.Lose(player, item, 1);
        }, player);
        if (placed is null) return;
        await player.Connection.SendAsync(placed, Dofus2World.WeightOf(player));
        await Dofus2World.BroadcastAsync(place.Map, new GameDataPaddockObjectAddMessage { PaddockItemDescription = ItemOf(thing) });
    }

    public static async Task MoveObjectAsync(Dofus2Player player, int from, int to)
    {
        if (await ArrangedByAsync(player) is not { } place) return;
        var things = Dofus2PaddockStore.ObjectsOn(place.Map);
        var thing = Dofus2Ledger.Together(() =>
        {
            lock (things)
            {
                var found = things.FirstOrDefault(t => t.Cell == from);
                if (found is null || !IsFree(place.Map, to, things)) return null;
                Dofus2PaddockStore.Keep(things);
                Dofus2PaddockStore.RemoveObject(place.Map, from);
                found.Cell = to;
                Dofus2PaddockStore.Save(found);
                return found;
            }
        });
        if (thing is null) return;
        await Dofus2World.BroadcastAsync(place.Map, new GameDataPaddockObjectRemoveMessage { CellId = (uint)from });
        await Dofus2World.BroadcastAsync(place.Map, new GameDataPaddockObjectAddMessage { PaddockItemDescription = ItemOf(thing) });
    }

    /// <summary>Takes an object away. It breaks, unless the character spends the tool that takes them out whole.</summary>
    public static async Task RemoveObjectAsync(Dofus2Player player, int cell)
    {
        if (await ArrangedByAsync(player) is not { } place) return;
        var things = Dofus2PaddockStore.ObjectsOn(place.Map);
        var told = new List<NetworkMessage>();
        bool taken = Dofus2Ledger.Together(() =>
        {
            PaddockObject? thing;
            lock (things)
            {
                thing = things.FirstOrDefault(t => t.Cell == cell);
                if (thing is null) return false;
                Dofus2PaddockStore.Keep(things);
                Dofus2PaddockStore.RemoveObject(place.Map, cell);
                things.Remove(thing);
            }
            var tool = player.Inventory.FirstOrDefault(i => i.Position == Dofus2Items.Bag
                                                            && Dofus2EstateData.Objects.GetValueOrDefault(i.Gid)?.Kind == BreedingKind.Remover);
            // A worn object would come back as new: only a whole one does.
            if (tool is null || thing.Durability < thing.DurabilityMax) return true;
            told.Add(Dofus2Estates.Lose(player, tool, 1));
            if (Dofus2Items.Give(player.Character.Id, player.Inventory, thing.Gid, 1) is { } got) told.Add(Dofus2Estates.Received(got.Item, got.Created));
            return true;
        }, player);
        if (!taken) return;
        await Dofus2World.BroadcastAsync(place.Map, new GameDataPaddockObjectRemoveMessage { CellId = (uint)cell });
        if (told.Count > 0) await player.Connection.SendAsync([.. told, Dofus2World.WeightOf(player), .. Dofus2ShortcutBars.Follow(player)]);
    }
}
