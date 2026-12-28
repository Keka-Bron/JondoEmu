using System.Collections.Concurrent;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The prisms of the two cities: placing one makes its territory the side's, those with their wings on travel between
/// their side's, and what a side holds is a bonus for its characters. Attacking and defending them is in
/// Dofus2PrismFights.cs.
/// </summary>
internal sealed partial class Dofus2Guilds
{
    /// <summary>The conquest prism, and the potion that takes to the nearest prism of one's side.</summary>
    private const int PrismItem = 8990, PrismPotion = 9039;

    private const int PrismLevel = 10, PrismGrade = 3, PrismTeleporter = 2;
    private const uint TeleporterDialog = 10;

    /// <summary>A prism's first hour, when nobody can attack it.</summary>
    private static readonly TimeSpan PrismPeace = TimeSpan.FromHours(1);

    // SubareaUpdateEventEnum.
    private const int PrismAdded = 1, PrismRemoved = 2;

    /// <summary>The prism's window of destinations, open: each map and what going there costs.</summary>
    private static readonly ConcurrentDictionary<Dofus2Player, Dictionary<long, long>> Flying = new();

    // ----- being on the map -----------------------------------------------------------------------------------

    private static int ActorIdOf(Dofus2Prism prism) => PrismActors - prism.SubArea;

    /// <summary>A prism's grade, one to five: one more for each whole day it has stood.</summary>
    internal static int GradeOf(Dofus2Prism prism) => Math.Clamp(1 + (int)(DateTime.UtcNow - prism.PlacedAt).TotalDays, 1, 5);

    private static Dofus2MonsterKind? KindOf(int side) => Dofus2Monsters.Kind(side == Dofus2Alignment.Bonta ? 1111 : 1112);

    private static GameRolePlayPrismInformations ActorOf(Dofus2Prism prism) => new()
    {
        ContextualId = ActorIdOf(prism), Look = KindOf(prism.Side)?.Look ?? Dofus2Looks.Parse(prism.Side == Dofus2Alignment.Bonta ? "{828}" : "{827}"),
        Disposition = new EntityDispositionInformations { CellId = prism.CellId, Direction = 3 },
        AlignInfos = new ActorAlignmentInformations { AlignmentSide = prism.Side, AlignmentValue = 1, AlignmentGrade = (uint)GradeOf(prism) },
    };

    private static Dofus2Prism? PrismOn(long mapId) =>
        Dofus2GuildStore.PrismIn(Dofus2Maps.SubAreaOf(mapId)) is { } prism && prism.MapId == mapId ? prism : null;

    // ----- the territories ------------------------------------------------------------------------------------

    private static bool OfACity(int side) => side is Dofus2Alignment.Bonta or Dofus2Alignment.Brakmar;

    private static bool HasWings(Dofus2Player player) => Dofus2Alignment.Oaths.Of(player.Character.Id).PvpOn;

    private static AlignmentSubAreasListMessage SidesOf()
    {
        var held = Dofus2Territories.SubAreas.Select(s => (Id: s, Side: Dofus2Territories.HolderOf(s))).ToList();
        return new AlignmentSubAreasListMessage
        {
            AngelsSubAreas = [.. held.Where(s => s.Side == Dofus2Alignment.Bonta).Select(s => s.Id)],
            EvilsSubAreas = [.. held.Where(s => s.Side == Dofus2Alignment.Brakmar).Select(s => s.Id)],
        };
    }

    /// <summary>The whole world hears of a territory won or lost, and of the village its prism room rules.</summary>
    private static async Task SayTerritoryAsync(Dofus2Prism prism, bool placed)
    {
        int side = Dofus2Territories.HolderOf(prism.SubArea);
        var (x, y) = Dofus2Interactives.PositionOf(prism.MapId);
        var news = new List<NetworkMessage>
        {
            new AlignmentSubAreaUpdateExtendedMessage
            {
                SubAreaId = (uint)prism.SubArea, Side = side, Quiet = false, WorldX = x, WorldY = y, MapId = (int)prism.MapId,
                EventType = placed ? PrismAdded : PrismRemoved,
            },
        };
        foreach (var (area, room) in Dofus2Territories.Villages)
            if (room == prism.SubArea) news.Add(new AlignmentAreaUpdateMessage { AreaId = (uint)area, Side = side });
        foreach (var player in Dofus2World.Online.ToList()) await player.Connection.SendAsync([.. news]);
    }

    private static async Task SendConquestAsync(Dofus2Player player)
    {
        int side = Dofus2Alignment.SideOf(player);
        var lands = Dofus2Territories.Conquerable.Select(s =>
        {
            var prism = Dofus2GuildStore.PrismIn(s);
            var (x, y) = prism is null ? (0, 0) : Dofus2Interactives.PositionOf(prism.MapId);
            return new PrismSubAreaInformation
            {
                WorldX = x, WorldY = y, MapId = (int)(prism?.MapId ?? 0), SubAreaId = (uint)s, Alignment = (uint)(prism?.Side ?? 0),
                IsInFight = prism is not null && InFight(prism), IsFightable = prism is not null && !InFight(prism) && !AtPeace(prism),
            };
        }).ToList();
        var villages = Dofus2Territories.Villages.Select(v => new VillageConquestPrismInformation
        {
            AreaId = (uint)v.Key, AreaAlignment = (uint)Dofus2Territories.HolderOf(v.Value),
            // "Doors open" and "heart attacked" beside the village's name (ui.conquest.openedDoors, isInRoom).
            IsEntered = new[] { Dofus2Alignment.Bonta, Dofus2Alignment.Brakmar }.Any(s =>
                s != Dofus2Territories.HolderOf(v.Value) && Dofus2Territories.HeartOpensTo(s, v.Value)),
            IsInRoom = Dofus2GuildStore.PrismIn(v.Value) is { } heart && InFight(heart),
        }).ToList();
        bool Own(uint owner) => OfACity(side) && owner == side;
        await player.Connection.SendAsync(new PrismWorldInformationMessage
        {
            NbSubOwned = (uint)lands.Count(l => Own(l.Alignment)), SubTotal = (uint)lands.Count(l => l.Alignment != 0), MaxSub = (uint)lands.Count,
            SubAreasInformation = lands, NbConqsOwned = (uint)villages.Count(v => Own(v.AreaAlignment)), ConqsTotal = (uint)villages.Count,
            ConquetesInformation = villages,
        });
    }

    // ----- the bonus ------------------------------------------------------------------------------------------

    private static int BalanceAround(Dofus2Player player) =>
        Dofus2Territories.BalanceOf(Dofus2Alignment.SideOf(player), Dofus2Territories.AreaOf(Dofus2Maps.SubAreaOf(player.MapId)));

    /// <summary>One percent for each ten the side holds of the area, times a tenth more for each grade above the first.</summary>
    internal static (int Percent, double Multiplier) BonusOf(int balance, int grade) => (balance / 10, 1 + 0.1 * Math.Max(0, grade - 1));

    /// <summary>The percent of experience and drops (and of harvest) the conquests give a character; its wings must be on.</summary>
    public static int ConquestBonusOf(Dofus2Player player)
    {
        var alignment = Dofus2Alignment.Oaths.Of(player.Character.Id);
        if (!alignment.PvpOn) return 0;
        var (percent, multiplier) = BonusOf(BalanceAround(player), alignment.HonourGrade);
        return (int)(percent * multiplier);
    }

    private static Task SendBalanceAsync(Dofus2Player player) => player.Connection.SendAsync(new PrismBalanceResultMessage
    {
        TotalBalanceValue = (uint)Dofus2Territories.BalanceOf(Dofus2Alignment.SideOf(player)), SubAreaBalanceValue = (uint)BalanceAround(player),
    });

    private static Task SendBonusAsync(Dofus2Player player)
    {
        var (percent, multiplier) = BonusOf(BalanceAround(player), Dofus2Alignment.Oaths.Of(player.Character.Id).HonourGrade);
        return player.Connection.SendAsync(new PrismAlignmentBonusResultMessage
        {
            AlignmentBonus = new AlignmentBonusInformations { Pctbonus = (uint)percent, Grademult = multiplier },
        });
    }

    // ----- placing --------------------------------------------------------------------------------------------

    private static async Task PlacePrismAsync(Dofus2Player player, Dofus2Item item)
    {
        if (IsBusy(player)) return;
        int side = Dofus2Alignment.SideOf(player), subArea = Dofus2Maps.SubAreaOf(player.MapId);
        int refusal = !OfACity(side) || !HasWings(player) ? 148
            : player.Level < PrismLevel || Dofus2Alignment.Oaths.Of(player.Character.Id).HonourGrade < PrismGrade ? 155
            : !Dofus2Territories.Conquerable.Contains(subArea) ? 147
            : !Dofus2Territories.TakesPrism(player.MapId) ? 146
            : Dofus2GuildStore.PrismIn(subArea) is not null ? 149
            : !Dofus2Territories.HeartOpensTo(side, subArea) ? 152 : 0;
        if (refusal != 0) { await SayAsync(player, 1, refusal); return; }
        var prism = new Dofus2Prism(subArea, player.MapId, player.CellId, side, DateTime.UtcNow, player.Character.Id);
        var messages = new List<NetworkMessage>();
        bool placed = Dofus2Ledger.Together(() =>
        {
            if (!player.Inventory.Contains(item) || !Dofus2GuildStore.Place(prism)) return false;
            Dofus2Inventory.Take(player, item, 1, messages);
            return true;
        }, player);
        if (!placed) { await SayAsync(player, 1, 149); return; }
        await Dofus2Inventory.LostAsync(player, item, false, default, messages);
        Dofus2Log.Info(Tag, $"side {side} takes the territory {subArea} on {prism.MapId}");
        await Dofus2World.BroadcastAsync(prism.MapId, new GameRolePlayShowActorMessage { Informations = ActorOf(prism) });
        await SayTerritoryAsync(prism, placed: true);
    }

    // ----- travelling -----------------------------------------------------------------------------------------

    private static List<Dofus2Prism> PrismsOf(int side) => [.. Dofus2GuildStore.Prisms.Where(p => p.Side == side && !InFight(p))];

    private static async Task UsePrismAsync(Dofus2Player player)
    {
        if (IsBusy(player)) return;
        if (PrismOn(player.MapId) is not { } prism || prism.Side != Dofus2Alignment.SideOf(player)) { await SayAsync(player, 1, 143); return; }
        if (!HasWings(player)) { await SayAsync(player, 1, 144); return; }
        if (InFight(prism)) { await SayAsync(player, 1, 221); return; }
        var others = PrismsOf(prism.Side).Where(p => p.SubArea != prism.SubArea).ToList();
        Flying[player] = others.ToDictionary(p => p.MapId, p => Dofus2Interactives.TravelCost(prism.MapId, p.MapId));
        player.Dialog = TeleporterDialog;
        await player.Connection.SendAsync(new TeleportDestinationsListMessage
        {
            TeleporterType = PrismTeleporter, MapIds = [.. others.Select(p => (uint)p.MapId)], SubAreaIds = [.. others.Select(p => (uint)p.SubArea)],
            Costs = [.. others.Select(p => (uint)Flying[player][p.MapId])],
        });
    }

    private static async Task FlyAsync(Dofus2Player player, uint mapId)
    {
        // Whoever is attacked with the window open does not fly out of the fight.
        if (player.Fight is not null || !Flying.TryGetValue(player, out var destinations) || !destinations.TryGetValue(mapId, out long cost)) return;
        if (PrismOn(mapId) is not { } prism || prism.Side != Dofus2Alignment.SideOf(player)) { await SayAsync(player, 1, 143); return; }
        if (!await PayAsync(player, cost)) return;
        Flying.TryRemove(player, out _);
        player.Dialog = 0;
        await player.Connection.SendAsync(new LeaveDialogMessage { DialogType = TeleporterDialog });
        await Dofus2World.TeleportAsync(player, prism.MapId, Dofus2Maps.NearestWalkable(prism.MapId, prism.CellId));
    }

    private static async Task RecallAsync(Dofus2Player player, Dofus2Item item)
    {
        if (IsBusy(player)) return;
        if (!HasWings(player)) { await SayAsync(player, 1, 144); return; }
        var (x, y) = Dofus2Interactives.PositionOf(player.MapId);
        var nearest = PrismsOf(Dofus2Alignment.SideOf(player)).MinBy(p =>
        {
            var (px, py) = Dofus2Interactives.PositionOf(p.MapId);
            return (px - x) * (px - x) + (py - y) * (py - y);
        });
        if (nearest is null) { await SayAsync(player, 1, 143); return; }
        await Dofus2Inventory.DestroyAsync(player, item.Uid, 1);
        await Dofus2World.TeleportAsync(player, nearest.MapId, Dofus2Maps.NearestWalkable(nearest.MapId, nearest.CellId));
    }
}
