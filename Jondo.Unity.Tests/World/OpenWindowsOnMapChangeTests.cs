using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.World;

/// <summary>
/// A window left open on a map change is closed on the client too, by its own close and before the map
/// changes: a client that believes it is still talking answers no door, workshop or NPC until it relogs.
/// </summary>
[Collection("MapManager")]
public sealed class OpenWindowsOnMapChangeTests
{
    private const long Street = 191104002, Elsewhere = 191105026;
    private static readonly GameCodec Codec = new();
    private static readonly GameEvent Exchange = new ExchangeLeaveEvent(false, DialogType.DialogExchange);
    private static GameEvent Dialog(DialogType type) => new DialogLeaveEvent(type);

    private static readonly Dictionary<string, (Action<SessionState> Open, GameEvent Close, Func<SessionState, bool> IsOpen)> Windows = new()
    {
        ["conversation"] = (s => { s.OpenDialogueNpcId = 4368; s.OpenDialogueMapId = s.MapId; }, Dialog(DialogType.DialogDialog), s => s.OpenDialogueNpcId != 0),
        ["actor"] = (s => s.OpenActorDialogue = -9, Dialog(DialogType.DialogDialog), s => s.OpenActorDialogue != 0),
        ["portal"] = (s => { s.OpenDialogueNpcId = 4368; s.OpenActorDialogue = -9; }, Dialog(DialogType.DialogDialog), s => s.OpenDialogueNpcId != 0 || s.OpenActorDialogue != 0),
        ["shop"] = (s => { s.OpenNpcShopId = -20000; s.OpenNpcShopNpcId = 176; }, Exchange, s => s.OpenNpcShopId != 0),
        ["workshop"] = (s => s.Workshop = new WorkshopHandler.Bench { ElementId = 1, SkillId = 1 }, Exchange, s => s.Workshop != null),
        ["marketplace"] = (s => s.Marketplace = new MarketplaceWindow(), Exchange, s => s.Marketplace != null),
        ["bank"] = (s => s.BankMapId = s.MapId, Exchange, s => s.BankMapId != 0),
        ["storage"] = (s => s.Storage = new StorageHandler.Window { Kind = StorageHandler.Kind.Bin, MapId = s.MapId }, Exchange, s => s.Storage != null),
        ["chest"] = (s => s.IsChestOpen = true, Exchange, s => s.IsChestOpen),
        ["house sale"] = (s => s.HouseDialog = new HouseHandler.Dialog { Kind = HouseHandler.DialogKind.Sale, OpenedOn = s.MapId }, Dialog(DialogType.DialogPurchasable), s => s.HouseDialog != null),
        ["house code"] = (s => s.HouseDialog = new HouseHandler.Dialog { Kind = HouseHandler.DialogKind.EnterCode, OpenedOn = s.MapId }, Dialog(DialogType.DialogLockable), s => s.HouseDialog != null),
        ["estate agency"] = (s => s.EstateFilter = EstateAgencyHandler.Filter.Any, Dialog(DialogType.DialogDialog), s => s.EstateFilter != null),
        ["barter"] = (s => s.Barter = new NpcBarterHandler.Barter { NpcId = 836 }, Exchange, s => s.Barter != null),
        ["trade"] = (s => s.Trade = new Trade { SourceId = s.CharacterId, TargetId = 1, Accepted = true }, Exchange, s => s.Trade != null),
        ["commission"] = (s => s.Commission = new Commission { CrafterId = s.CharacterId, CustomerId = 1 }, Exchange, s => s.Commission != null),
        ["tax collector"] = (s => s.TaxCollectorExchange = "none", Exchange, s => s.TaxCollectorExchange != null),
        ["prism crystals"] = (s => s.OpenPrismCrystals = 999, Exchange, s => s.OpenPrismCrystals != 0),
        ["travel"] = (s => s.TravelWindow = new TravelWindow(s.MapId, 0, []), Dialog(DialogType.DialogTeleporter), s => s.TravelWindow != null),
        ["document"] = (s => s.DocumentOpen = true, Dialog(DialogType.DialogBook), s => s.DocumentOpen),
        ["notice"] = (s => { s.DocumentOpen = true; s.NoticeOffer = (1, 2); }, Dialog(DialogType.DialogDialog), s => s.NoticeOffer != null),
    };

    private static readonly Dictionary<string, Func<GameSession, Task>> Ways = new()
    {
        ["teleport"] = s => TeleportHandler.ToMapAsync(s, Elsewhere),
        ["reply"] = s => WorldMoveHandler.TeleportAsync(s, Elsewhere),
        ["walk"] = async s =>
        {
            // Off the right edge: the scroll's neighbour, or the map beside by its coordinates.
            int border = Enumerable.Range(0, 40).Select(row => row * 14 + 13).First(cell => WorldMoveHandler.NeighbourPast(Street, cell) > 0);
            s.State.CellId = border;
            await WorldMoveHandler.ChangeMapAsync(s, new MapChangeRequest(checked((int)WorldMoveHandler.NeighbourPast(Street, border)), false));
        },
        ["haven bag"] = s => MerkasakoHandler.EnterFromOutsideAsync(s, 0),
        ["house"] = s => HouseHandler.GoHomeAsync(s, Houses.AllHouses().First(d => MapManager.GetMapInfo(d.InteriorMapId) != null), Houses.FirstInstance),
    };

    public static TheoryData<string> EveryWindow() => new(Windows.Keys);
    public static TheoryData<string> EveryWay() => new(Ways.Keys);

    [Theory, MemberData(nameof(EveryWindow))]
    public Task Each_window_gets_its_own_close_before_the_map_changes(string window) => With(async pipe =>
    {
        var (open, close, isOpen) = Windows[window];
        open(pipe.Session.State);
        await Ways["teleport"](pipe.Session);
        Assert.Equal([close], await ClosesUpToTheMapAsync(pipe));
        Assert.False(isOpen(pipe.Session.State));
        Assert.False(pipe.Session.State.WindowsLeftBehind);
        Assert.Empty(pipe.Session.State.ClosesOwed);
    });

    [Theory, MemberData(nameof(EveryWay))]
    public Task Each_way_out_closes_a_conversation_and_a_bank(string way) => With(async pipe =>
    {
        Windows["conversation"].Open(pipe.Session.State);
        Windows["bank"].Open(pipe.Session.State);
        await Ways[way](pipe.Session);
        Assert.NotEqual(Street, pipe.Session.MapId);
        Assert.Equal([Exchange, Dialog(DialogType.DialogDialog)], await ClosesUpToTheMapAsync(pipe));
    });

    [Fact]
    public Task Leaving_the_haven_bag_and_a_house_closes_them_too() => With(async pipe =>
    {
        var state = pipe.Session.State;
        await Ways["haven bag"](pipe.Session);
        Assert.Empty(await ClosesUpToTheMapAsync(pipe));
        state.IsChestOpen = true;
        await MerkasakoHandler.ExitAsync(pipe.Session);
        Assert.Equal([Exchange], await ClosesUpToTheMapAsync(pipe));

        await Ways["house"](pipe.Session);
        Assert.Empty(await ClosesUpToTheMapAsync(pipe));
        Windows["storage"].Open(state);
        await HouseHandler.LeaveAsync(pipe.Session, 1, 0);
        Assert.Equal([Exchange], await ClosesUpToTheMapAsync(pipe));
    });

    /// <summary>The transporter's own window is closed behind the new map, as the captures have it, and once.</summary>
    [Fact]
    public Task A_transporter_closes_the_rest_before_and_its_own_window_after() => With(async pipe =>
    {
        var state = pipe.Session.State;
        Windows["conversation"].Open(state);
        state.TravelWindow = new TravelWindow(Street, Zaapis.Teleporter, [new TravelOption(Elsewhere, 0, 1, 0, Zaapis.Kind)]);
        await ZaapTravelHandler.TravelAsync(pipe.Session, new TeleportRequest(Elsewhere, (TeleporterType)Zaapis.Teleporter, (TeleporterType)Zaapis.Kind), () => { });
        Assert.Equal(Elsewhere, state.MapId);
        Assert.Equal([Dialog(DialogType.DialogDialog)], await ClosesUpToTheMapAsync(pipe));
        await pipe.Session.SendAsync(new MapCurrentEvent(Elsewhere));
        Assert.Equal([Dialog(DialogType.DialogTeleporter)], await ClosesUpToTheMapAsync(pipe));
    });

    /// <summary>A monster attacks him with the shop and the bank open: his map is the arena's before he is told.</summary>
    [Fact]
    public Task A_fight_closes_them_too() => With(async pipe =>
    {
        Windows["shop"].Open(pipe.Session.State);
        Windows["bank"].Open(pipe.Session.State);
        pipe.Session.State.MapId = Elsewhere;
        await FightHandler.SendFightEntryAsync(pipe.Session, new FightInstance(9_131_201, Elsewhere));
        Assert.Equal([Exchange, Exchange], await ClosesUpToTheMapAsync(pipe));
    });

    [Fact]
    public Task A_conversation_a_reply_has_closed_is_not_closed_again() => With(async pipe =>
    {
        Windows["conversation"].Open(pipe.Session.State);
        await NpcHandler.CloseAsync(pipe.Session);
        await Ways["reply"](pipe.Session);
        Assert.Equal([Dialog(DialogType.DialogDialog)], await ClosesUpToTheMapAsync(pipe));
    });

    /// <summary>A way out that closed nothing: settled when the client asks for the new map, whatever the state forgot.</summary>
    [Theory, MemberData(nameof(EveryWindow))]
    public Task What_was_left_behind_is_closed_with_the_new_map(string window) => With(async pipe =>
    {
        var (open, close, isOpen) = Windows[window];
        open(pipe.Session.State);
        pipe.Session.State.MapId = Elsewhere;
        await OnlyWindowsOf(pipe.Session);
        await pipe.Session.SendAsync(new MapCurrentEvent(Elsewhere));
        Assert.Equal([close], await ClosesUpToTheMapAsync(pipe));
        Assert.False(isOpen(pipe.Session.State));
    });

    [Fact]
    public Task What_was_opened_for_the_new_map_stays() => With(async pipe =>
    {
        await Ways["teleport"](pipe.Session);
        await ClosesUpToTheMapAsync(pipe);
        Windows["conversation"].Open(pipe.Session.State);
        await OnlyWindowsOf(pipe.Session);
        await pipe.Session.SendAsync(new MapCurrentEvent(Elsewhere));
        Assert.Empty(await ClosesUpToTheMapAsync(pipe));
        Assert.Equal(4368, pipe.Session.State.OpenDialogueNpcId);
    });

    [Fact]
    public Task A_close_asked_with_nothing_open_lets_a_conversation_go_as_well() => With(async pipe =>
    {
        await pipe.DispatchAsync(new DialogLeaveRequest());
        await pipe.Session.SendAsync(new MapCurrentEvent(Street));
        Assert.Equal([Dialog(DialogType.DialogTeleporter), Dialog(DialogType.DialogDialog)], await ClosesUpToTheMapAsync(pipe));
    });

    private static Task OnlyWindowsOf(GameSession session) => OpenWindows.CloseLeftBehindAsync(session);

    private static async Task With(Func<ClientPipe, Task> play)
    {
        DatabaseManager.EnsureProgressionTables();
        MapManager.Initialize(); TeleportManager.Initialize(); Merkasako.Initialize(); Houses.Initialize();
        const long who = 8_810_131_201;
        await using var pipe = await ClientPipe.OpenAsync(who, who, Street);
        pipe.Session.State.CharacterLevel = 200;
        using var scope = SessionContext.Push(pipe.Session);
        await play(pipe);
    }

    /// <summary>The closes the client is sent before it is told to load a map.</summary>
    private static async Task<List<GameEvent>> ClosesUpToTheMapAsync(ClientPipe pipe)
    {
        var closes = new List<GameEvent>();
        while (true)
        {
            var bytes = await Jondo.Protocol.NetworkMessage.ReadFrameAsync(pipe.FromServer).WaitAsync(TimeSpan.FromSeconds(10));
            switch (Codec.Decode(bytes).Content)
            {
                case MapCurrentEvent or MapCurrentInstanceEvent: return closes;
                case GameEvent close and (DialogLeaveEvent or ExchangeLeaveEvent): closes.Add(close); break;
            }
        }
    }
}
