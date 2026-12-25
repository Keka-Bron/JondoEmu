using System.Runtime.CompilerServices;
using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>The window of the estates a character has open.</summary>
internal enum EstateWindow { None, Lock, HouseTrade, PaddockTrade, Stable, Chest, MountStock, HouseAgency, PaddockAgency }

/// <summary>What the estates keep of a connected character.</summary>
internal sealed class EstateState
{
    public EstateWindow Window { get; set; }
    /// <summary>The house the lock or trade window is about, and its chest (0: the door).</summary>
    public HouseDoor? About { get; set; }
    public int Chest { get; set; }
    /// <summary>The price a paddock's window shows: its request to buy does not say it.</summary>
    public int Price { get; set; }
    /// <summary>The code window sets a code instead of asking for it.</summary>
    public bool Changing { get; set; }
    /// <summary>The house it is in, by the door it came in.</summary>
    public HouseDoor? House { get; set; }
    public Dofus2EstateStorage? Storage { get; set; }
    /// <summary>The paddock of the stable window, null when the character has no right to it.</summary>
    public PaddockPlace? Paddock { get; set; }
    public HouseToSellFilterMessage HouseFilter { get; set; } = new() { AreaId = -1 };
    public PaddockToSellFilterMessage PaddockFilter { get; set; } = new() { AreaId = -1 };
    /// <summary>The mount won experience or spent energy: the client gets it with the next map.</summary>
    public bool MountGrew { get; set; }
    /// <summary>What the mount took of the last experience won.</summary>
    public long MountShare { get; set; }
}

/// <summary>Houses, paddocks and mounts.</summary>
internal sealed partial class Dofus2Estates : IDofus2System
{
    private const uint LockDialog = 2, TradeDialog = 3, ExchangeDialog = 11;
    private const uint FirstDialog = 100;
    private const uint HousesAction = 9, PaddocksAction = 10;
    private const uint GuildPaddocks = 4, GuildHouses = 5;

    private static readonly ConditionalWeakTable<Dofus2Player, EstateState> States = new();

    public static EstateState Of(Dofus2Player player) => States.GetValue(player, _ => new EstateState());

    // ----- windows --------------------------------------------------------------------------------------------

    /// <summary>Takes note of a window the character opens, in place of the one it had.</summary>
    public static EstateState Open(Dofus2Player player, EstateWindow window)
    {
        var state = Of(player);
        Reset(player, state);
        state.Window = window;
        player.Dialog = FirstDialog + (uint)window;
        return state;
    }

    private static void Reset(Dofus2Player player, EstateState state)
    {
        if (state.Window == EstateWindow.None) return;
        state.Storage?.Forget(player);
        (state.Window, state.Storage, state.About, state.Paddock, state.Chest, state.Changing) = (EstateWindow.None, null, null, null, 0, false);
        if (player.Dialog >= FirstDialog) player.Dialog = 0;
    }

    /// <summary>
    /// Closes what is open and tells the client; with nothing open (a window the client opened by itself), closes
    /// <paramref name="orElse"/>.
    /// </summary>
    public static Task CloseAsync(Dofus2Player player, uint orElse = 0)
    {
        var state = Of(player);
        var window = state.Window;
        Reset(player, state);
        return window switch
        {
            EstateWindow.None => orElse == 0 ? Task.CompletedTask : player.Connection.SendAsync(new LeaveDialogMessage { DialogType = orElse }),
            EstateWindow.Stable or EstateWindow.Chest or EstateWindow.MountStock =>
                player.Connection.SendAsync(new ExchangeLeaveMessage { DialogType = ExchangeDialog, Success = true }),
            _ => player.Connection.SendAsync(new LeaveDialogMessage { DialogType = window == EstateWindow.Lock ? LockDialog : TradeDialog }),
        };
    }

    /// <summary>Whether the character is in the middle of something that is not the estates'.</summary>
    public static bool Busy(Dofus2Player player) =>
        player.Dialog is > 0 and < FirstDialog || Dofus2Trades.Busy(player) || Dofus2Duels.Busy(player) || Dofus2Shops.InShop(player);

    // ----- what the client says -------------------------------------------------------------------------------

    public bool Handles(Dofus2Player player, NetworkMessage message)
    {
        var window = Of(player).Window;
        return message switch
        {
            LeaveDialogRequestMessage => window != EstateWindow.None,
            ExchangeObjectMovePricedMessage => false,
            ExchangeObjectMoveMessage or ExchangeObjectMoveKamaMessage or ExchangeObjectTransfertAllFromInvMessage
                or ExchangeObjectTransfertListFromInvMessage or ExchangeObjectTransfertExistingFromInvMessage
                or ExchangeObjectTransfertAllToInvMessage or ExchangeObjectTransfertListToInvMessage
                or ExchangeObjectTransfertExistingToInvMessage => window is EstateWindow.Chest or EstateWindow.MountStock,
            NpcGenericActionRequestMessage ask => player.Fight is null && ask.NpcActionId is HousesAction or PaddocksAction,
            ObjectUseMessage or ObjectSetPositionMessage => TakesItem(player, message),
            GuildGetInformationsMessage ask => ask.InfoType is GuildPaddocks or GuildHouses,
            GuildHouseTeleportRequestMessage or GuildPaddockTeleportRequestMessage => true,
            HouseBuyRequestMessage or HouseSellRequestMessage or HouseKickRequestMessage or HouseKickIndoorMerchantRequestMessage
                or LockableUseCodeMessage or LockableChangeCodeMessage or HouseGuildRightsViewMessage or HouseGuildShareRequestMessage
                or HouseToSellFilterMessage or HouseToSellListRequestMessage => true,
            PaddockBuyRequestMessage or PaddockSellRequestMessage or PaddockMoveItemRequestMessage or PaddockRemoveItemRequestMessage
                or PaddockToSellFilterMessage or PaddockToSellListRequestMessage => true,
            ExchangeHandleMountStableMessage or ExchangeRequestOnMountStockMessage or MountToggleRidingRequestMessage
                or MountFeedRequestMessage or MountInformationRequestMessage or MountInformationInPaddockRequestMessage
                or MountReleaseRequestMessage or MountRenameRequestMessage or MountSetXpRatioRequestMessage or MountSterilizeRequestMessage => true,
            _ => false,
        };
    }

    private static int GidOf(Dofus2Player player, uint uid) => player.Inventory.FirstOrDefault(i => i.Uid == uid)?.Gid ?? 0;

    /// <summary>Whether what is done with an item is for the estates: an object of a paddock, the potion home, a pet over a mount.</summary>
    public static bool TakesItem(Dofus2Player player, NetworkMessage message) => message switch
    {
        ObjectUseOnCellMessage use => Dofus2EstateData.Objects.ContainsKey(GidOf(player, use.ObjectUID)),
        ObjectUseMessage use => GidOf(player, use.ObjectUID) == Dofus2Houses.HomePotion,
        // A pet and a ridden mount take the same place.
        ObjectSetPositionMessage set => set.Position == Dofus2Mounts.PetPosition && player.Fight is null && Dofus2Mounts.IsRiding(player),
        _ => false,
    };

    public Task HandleAsync(Dofus2Player player, NetworkMessage message)
    {
        // In a fight the mount's sheet can be read and its share of the experience set; the rest waits.
        if (player.Fight is not null && message is not (MountInformationRequestMessage or MountSetXpRatioRequestMessage or MountRenameRequestMessage))
            return Task.CompletedTask;
        return message switch
        {
            LeaveDialogRequestMessage => CloseAsync(player),
            ObjectUseOnCellMessage use => Dofus2Paddocks.PlaceObjectAsync(player, use.ObjectUID, (int)use.Cells),
            ObjectUseMessage use => UsePotionAsync(player, use.ObjectUID),
            ObjectSetPositionMessage set => Dofus2Mounts.WearPetAsync(player, set),
            NpcGenericActionRequestMessage ask => Dofus2EstateAgency.OpenAsync(player, ask.NpcId, ask.NpcActionId == HousesAction),
            GuildGetInformationsMessage ask => ShowGuildEstatesAsync(player, ask.InfoType == GuildHouses),
            GuildHouseTeleportRequestMessage to => WithPotionAsync(player, Dofus2Houses.GuildHousePotion, 137, () => Dofus2Houses.EnterGuildHouseAsync(player, to.HouseId)),
            GuildPaddockTeleportRequestMessage to => WithPotionAsync(player, Dofus2Paddocks.GuildPotion, 159, () => Dofus2Paddocks.EnterGuildPaddockAsync(player, to.PaddockId)),
            HouseBuyRequestMessage buy => Dofus2Houses.BuyAsync(player, buy.ProposedPrice),
            HouseSellRequestMessage sell => Dofus2Houses.SellAsync(player, sell.Amount, sell is HouseSellFromInsideRequestMessage),
            HouseKickRequestMessage kick => Dofus2Houses.KickAsync(player, (int)kick.Id),
            HouseKickIndoorMerchantRequestMessage kick => Dofus2Houses.KickMerchantAsync(player, (int)kick.CellId),
            LockableUseCodeMessage use => Dofus2Houses.UseCodeAsync(player, use.Code),
            LockableChangeCodeMessage change => Dofus2Houses.ChangeCodeAsync(player, change.Code, change is HouseLockFromInsideRequestMessage),
            HouseGuildRightsViewMessage => Dofus2Houses.ShowRightsAsync(player),
            HouseGuildShareRequestMessage share => Dofus2Houses.ShareAsync(player, share.Enable, share.Rights),
            HouseToSellFilterMessage or HouseToSellListRequestMessage or PaddockToSellFilterMessage or PaddockToSellListRequestMessage =>
                Dofus2EstateAgency.HandleAsync(player, message),
            PaddockBuyRequestMessage => Dofus2Paddocks.BuyAsync(player),
            PaddockSellRequestMessage sell => Dofus2Paddocks.SellAsync(player, sell.Price),
            PaddockMoveItemRequestMessage move => Dofus2Paddocks.MoveObjectAsync(player, (int)move.OldCellId, (int)move.NewCellId),
            PaddockRemoveItemRequestMessage remove => Dofus2Paddocks.RemoveObjectAsync(player, (int)remove.CellId),
            ExchangeHandleMountStableMessage act => Dofus2MountStable.HandleAsync(player, act.ActionType, act.RideId),
            ExchangeRequestOnMountStockMessage => Dofus2MountStable.OpenStockAsync(player),
            MountToggleRidingRequestMessage or MountFeedRequestMessage or MountInformationRequestMessage or MountInformationInPaddockRequestMessage
                or MountReleaseRequestMessage or MountRenameRequestMessage or MountSetXpRatioRequestMessage or MountSterilizeRequestMessage =>
                Dofus2Mounts.HandleAsync(player, message),
            _ => Of(player).Storage?.HandleAsync(player, message) ?? Task.CompletedTask,
        };
    }

    private static async Task ShowGuildEstatesAsync(Dofus2Player player, bool houses)
    {
        if (Dofus2EstateGuilds.Of(player.Character.Id) is not { } guild) return;
        await player.Connection.SendAsync(houses
            ? new GuildHousesInformationMessage { HousesInformations = Dofus2Houses.OfGuild(guild.Id).ToList() }
            : new GuildInformationsPaddocksMessage
            {
                NbPaddockMax = (uint)(guild.Level / Dofus2EstateGuilds.LevelsPerEstate),
                PaddocksInformations = Dofus2Paddocks.OfGuild(guild.Id).ToList(),
            });
    }

    private static async Task UsePotionAsync(Dofus2Player player, uint uid)
    {
        if (await Dofus2Houses.GoHomeAsync(player)) await Dofus2Inventory.DestroyAsync(player, uid, 1);
    }

    private static async Task WithPotionAsync(Dofus2Player player, int potion, uint none, Func<Task<bool>> teleport)
    {
        var bottle = player.Inventory.FirstOrDefault(i => i.Gid == potion && i.Position == Dofus2Items.Bag);
        if (bottle is null) await SayAsync(player, 1, none);
        else if (await teleport()) await Dofus2Inventory.DestroyAsync(player, bottle.Uid, 1);
    }

    // ----- the map --------------------------------------------------------------------------------------------

    public async Task EnterAsync(Dofus2Player player)
    {
        await player.Connection.SendAsync(Dofus2Houses.AccountHouses(player.Connection.AccountId));
        await Dofus2Mounts.EnterAsync(player);
        Dofus2Breeding.Start();
    }

    public async Task MapShownAsync(Dofus2Player player)
    {
        await Dofus2Paddocks.ShowAsync(player);
        await Dofus2Mounts.MapShownAsync(player);
    }

    public async Task LeaveMapAsync(Dofus2Player player)
    {
        await CloseAsync(player);
        await Dofus2Mounts.TravelAsync(player);
    }

    /// <summary>A fight on the spot is no travel for the mount.</summary>
    public Task LeaveForFightAsync(Dofus2Player player) => CloseAsync(player);

    public Task ForgetAsync(Dofus2Player player)
    {
        Reset(player, Of(player));
        return Task.CompletedTask;
    }

    public IEnumerable<GameRolePlayActorInformations> ActorsOn(long mapId) => Dofus2Paddocks.ActorsOn(mapId);

    public void Furnish(Dofus2Player player, MapComplementaryInformationsDataMessage map)
    {
        Dofus2Houses.Furnish(player, map);
        Dofus2Paddocks.Furnish(player, map);
    }

    public async Task<bool> UseAsync(Dofus2Player player, int element, uint skillInstance)
    {
        bool mine = Dofus2EstateData.DoorsOn(player.MapId).Any(d => d.Id == element)
                    || Dofus2EstateData.RoomOn(player.MapId)?.On(player.MapId) is { } room && (room.Chests.Contains(element) || room.Exits.Contains(element))
                    || Dofus2EstateData.Paddocks.GetValueOrDefault(player.MapId)?.Element == element;
        if (!mine) return false;
        if (Busy(player)) return true;
        return await Dofus2Houses.UseAsync(player, element, skillInstance) || await Dofus2Paddocks.UseAsync(player, element, skillInstance);
    }

    /// <summary>What a skill does, between the messages that tell everybody on the map somebody uses it.</summary>
    public static async Task WithUseAsync(Dofus2Player player, int element, int skill, Func<Task> action)
    {
        await player.Connection.SendAsync(new InteractiveUsedMessage
        {
            EntityId = (uint)player.ActorId, ElemId = (uint)element, SkillId = (uint)skill, Duration = 0,
        });
        await action();
        await player.Connection.SendAsync(new InteractiveUseEndedMessage { ElemId = (uint)element, SkillId = (uint)skill });
    }

    // ----- small messages -------------------------------------------------------------------------------------

    public static Task SayAsync(Dofus2Player player, uint type, uint id, params string[] values) =>
        player.Connection.SendAsync(new TextInformationMessage { MsgType = type, MsgId = id, Parameters = [.. values] });

    public static KamasUpdateMessage Purse(Dofus2Player player) => new() { KamasTotal = (int)Math.Min(player.Progress.Kamas, int.MaxValue) };

    public static NetworkMessage Received(Dofus2Item item, bool created) => created
        ? new ObjectAddedMessage { Object = item.ToObjectItem() }
        : new ObjectQuantityMessage { ObjectUID = (uint)item.Uid, Quantity = (uint)item.Quantity };

    /// <summary>Takes so many of an item out of the bag; answers what the client has to be told.</summary>
    public static NetworkMessage Lose(Dofus2Player player, Dofus2Item item, int quantity)
    {
        lock (Dofus2Ledger.Gate) return Dofus2Commerce.TakeFromBag(player, item, Math.Min(quantity, item.Quantity));
    }

    /// <summary>A place as the client's texts want it: its coordinates.</summary>
    public static string PlaceName(long map)
    {
        var (x, y) = Dofus2Interactives.PositionOf(map);
        return $"{x},{y}";
    }
}
