using System.Collections.Concurrent;
using System.Text.Json;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The guard of the mounts (NPC 913), who trades the certificates of mounts, run out or not, for scrolls: one
/// certificate, one scroll, which depends on the mount's colour (content/dofus2/mount_scrolls.json).
/// </summary>
internal sealed class Dofus2MountGuard : IDofus2System
{
    public const int Npc = 913, TradeAction = 8;

    /// <summary>DialogTypeEnum.DIALOG_EXCHANGE.</summary>
    private const uint ExchangeDialog = 5;

    /// <summary>The scrolls shown on the guard's side are nobody's yet: their ids only have to be no real item's.</summary>
    private const int ShownUid = 2_000_000_000;

    private sealed class Table
    {
        public Dictionary<long, int> Certificates { get; } = [];
        public Dictionary<int, int> Scrolls { get; set; } = [];
        /// <summary>How many changes the client has been told, as it counts them.</summary>
        public uint Step { get; set; }
    }

    private static readonly ConcurrentDictionary<Dofus2Player, Table> Tables = new();

    private static readonly Lazy<Dictionary<int, int>> Prices = new(() =>
    {
        using var file = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("dofus2/mount_scrolls.json")));
        return file.RootElement.GetProperty("scrolls").EnumerateObject().ToDictionary(p => int.Parse(p.Name), p => p.Value.GetInt32());
    });

    /// <summary>The scroll given for a certificate, 0 when the guard does not want it.</summary>
    public static int ScrollFor(int certificate) => Prices.Value.GetValueOrDefault(Dofus2EstateData.MountOfCertificate(certificate));

    private static Table? TableOf(Dofus2Player player) =>
        player.Dialog == ExchangeDialog && Tables.TryGetValue(player, out var table) ? table : null;

    // ----- messages -------------------------------------------------------------------------------------------

    public bool Handles(Dofus2Player player, NetworkMessage message) => player.Fight is null && message switch
    {
        NpcGenericActionRequestMessage { NpcActionId: TradeAction } act => GuardOn(player, act.NpcId),
        ExchangeObjectMoveMessage or ExchangeObjectMoveKamaMessage or ExchangeReadyMessage or LeaveDialogRequestMessage
            or ExchangeObjectTransfertAllFromInvMessage or ExchangeObjectTransfertAllToInvMessage
            or ExchangeObjectTransfertExistingFromInvMessage or ExchangeObjectTransfertExistingToInvMessage
            or ExchangeObjectTransfertListFromInvMessage or ExchangeObjectTransfertListToInvMessage => TableOf(player) is not null,
        _ => false,
    };

    private static bool GuardOn(Dofus2Player player, int actorId) =>
        Dofus2Npcs.On(player.MapId).Any(n => n.ActorId == actorId && n.NpcId == Npc);

    public Task HandleAsync(Dofus2Player player, NetworkMessage message)
    {
        if (message is NpcGenericActionRequestMessage act) return OpenAsync(player, act.NpcId);
        if (TableOf(player) is not { } table) return Task.CompletedTask;
        return message switch
        {
            LeaveDialogRequestMessage => CloseAsync(player, done: false),
            ExchangeObjectMoveMessage move => MoveAsync(player, table, [(move.ObjectUID, move.Quantity)]),
            ExchangeObjectTransfertAllFromInvMessage => MoveAsync(player, table, Wanted(player)),
            ExchangeObjectTransfertListFromInvMessage list => MoveAsync(player, table, Wanted(player).Where(w => list.Ids.Contains((uint)w.Uid))),
            ExchangeObjectTransfertAllToInvMessage or ExchangeObjectTransfertExistingToInvMessage => MoveAsync(player, table, Laid(table)),
            ExchangeObjectTransfertListToInvMessage list => MoveAsync(player, table, Laid(table).Where(w => list.Ids.Contains((uint)w.Uid))),
            ExchangeReadyMessage ready => ReadyAsync(player, table, ready),
            _ => Task.CompletedTask,
        };
    }

    public Task LeaveMapAsync(Dofus2Player player) => TableOf(player) is null ? Task.CompletedTask : CloseAsync(player, done: false);

    public Task ForgetAsync(Dofus2Player player)
    {
        Tables.TryRemove(player, out _);
        return Task.CompletedTask;
    }

    private static IEnumerable<(long Uid, int Quantity)> Wanted(Dofus2Player player) =>
        player.Inventory.Where(i => i.Position == Dofus2Items.Bag && ScrollFor(i.Gid) > 0).Select(i => (i.Uid, i.Quantity));

    private static IEnumerable<(long Uid, int Quantity)> Laid(Table table) => table.Certificates.Select(c => (c.Key, -c.Value));

    // ----- the window -----------------------------------------------------------------------------------------

    private static Task OpenAsync(Dofus2Player player, int actorId)
    {
        if (Dofus2Commerce.Busy(player)) return player.Connection.SendAsync(Dofus2Commerce.Error(Dofus2Commerce.Occupied));
        Tables[player] = new Table();
        player.Dialog = (int)ExchangeDialog;
        return player.Connection.SendAsync(new ExchangeStartOkNpcTradeMessage { NpcId = actorId });
    }

    private static Task CloseAsync(Dofus2Player player, bool done)
    {
        Tables.TryRemove(player, out _);
        player.Dialog = 0;
        return player.Connection.SendAsync(new ExchangeLeaveMessage { DialogType = ExchangeDialog, Success = done });
    }

    private static async Task MoveAsync(Dofus2Player player, Table table, IEnumerable<(long Uid, int Quantity)> moves)
    {
        var told = new List<NetworkMessage>();
        foreach (var (uid, quantity) in moves.ToList())
        {
            if (player.Inventory.FirstOrDefault(i => i.Uid == uid && i.Position == Dofus2Items.Bag) is not { } item || ScrollFor(item.Gid) == 0) continue;
            int before = table.Certificates.GetValueOrDefault(uid), after = (int)Math.Clamp((long)before + quantity, 0, item.Quantity);
            if (after == 0) table.Certificates.Remove(uid);
            else table.Certificates[uid] = after;
            var shown = item.ToObjectItem();
            shown.Quantity = (uint)after;
            Tell(told, remote: false, shown, before, after);
        }
        var scrolls = ScrollsFor(player, table);
        foreach (int gid in table.Scrolls.Keys.Union(scrolls.Keys).ToList())
        {
            int after = scrolls.GetValueOrDefault(gid);
            var shown = new Dofus2Item
            {
                Uid = ShownUid + gid, Gid = gid, Quantity = after, Position = Dofus2Items.Bag,
                Effects = Dofus2Items.Template(gid) is { } template ? Dofus2ItemEffects.Fresh(template) : [],
            };
            Tell(told, remote: true, shown.ToObjectItem(), table.Scrolls.GetValueOrDefault(gid), after);
        }
        table.Scrolls = scrolls;
        table.Step += (uint)told.Count;
        if (told.Count > 0) await player.Connection.SendAsync([.. told]);
    }

    private static void Tell(List<NetworkMessage> told, bool remote, ObjectItem shown, int before, int after)
    {
        if (before == after) return;
        told.Add(after == 0 ? new ExchangeObjectRemovedMessage { Remote = remote, ObjectUID = shown.ObjectUID }
            : before == 0 ? new ExchangeObjectAddedMessage { Remote = remote, Object = shown }
            : new ExchangeObjectModifiedMessage { Remote = remote, Object = shown });
    }

    private static Dictionary<int, int> ScrollsFor(Dofus2Player player, Table table) => table.Certificates
        .Select(c => (Scroll: ScrollFor(player.Inventory.FirstOrDefault(i => i.Uid == c.Key)?.Gid ?? 0), Count: c.Value))
        .Where(c => c.Scroll > 0).GroupBy(c => c.Scroll).ToDictionary(g => g.Key, g => g.Sum(c => c.Count));

    /// <summary>The guard agrees at once: the character's "ready" ends the trade, unless its table is not the last one.</summary>
    private static async Task ReadyAsync(Dofus2Player player, Table table, ExchangeReadyMessage ready)
    {
        if (!ready.Ready || ready.Step != table.Step || table.Certificates.Count == 0)
        {
            await player.Connection.SendAsync(new ExchangeIsReadyMessage { Id = (uint)player.ActorId, Ready = false });
            return;
        }
        var given = table.Certificates.Select(c => (Item: player.Inventory.FirstOrDefault(i => i.Uid == c.Key && i.Position == Dofus2Items.Bag), Count: c.Value)).ToList();
        await CloseAsync(player, done: given.All(g => g.Item?.Quantity >= g.Count));
        if (given.Any(g => g.Item is null || g.Item.Quantity < g.Count)) return;

        var messages = new List<NetworkMessage>();
        var scrolls = ScrollsFor(player, table);
        Dofus2Ledger.Together(() =>
        {
            foreach (var (item, count) in given)
            {
                if (Dofus2MountStore.Get(Dofus2MountItems.MountIdOf(item!)) is { Place: MountPlace.Certificate } mount && count == item!.Quantity)
                    Dofus2MountStore.Move(mount, MountPlace.Gone);
                Dofus2Inventory.Take(player, item!, count, messages);
            }
            foreach (var (gid, count) in scrolls)
            {
                if (Dofus2Items.Give(player.Character.Id, player.Inventory, gid, count) is not { } got) continue;
                messages.Add(Dofus2Estates.Received(got.Item, got.Created));
                messages.Add(Dofus2Belongings.Line(0, 21, count, gid));
            }
        }, player);
        messages.Add(Dofus2World.WeightOf(player));
        messages.AddRange(Dofus2ShortcutBars.Follow(player));
        await player.Connection.SendAsync([.. messages]);
    }
}
