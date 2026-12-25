using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The stable window: the mounts of the character's shed, those of the paddock it was opened from, the equipped one
/// and the certificates in the bag, and moving mounts between them.
/// </summary>
internal static class Dofus2MountStable
{
    private const string Tag = "mounts";
    public const int ShedSize = 100;
    private const int StablesSterilize = 17, PaddockSterilize = 19;

    /// <summary>What each action of ExchangeHandleMountStableMessage moves, and where to.</summary>
    internal static readonly IReadOnlyDictionary<int, (MountPlace From, MountPlace To)> Moves = new Dictionary<int, (MountPlace, MountPlace)>
    {
        [1] = (MountPlace.Equipped, MountPlace.Shed), [2] = (MountPlace.Shed, MountPlace.Equipped),
        [3] = (MountPlace.Shed, MountPlace.Gone), [4] = (MountPlace.Shed, MountPlace.Certificate),
        [5] = (MountPlace.Certificate, MountPlace.Shed), [6] = (MountPlace.Shed, MountPlace.Paddock),
        [7] = (MountPlace.Paddock, MountPlace.Shed), [8] = (MountPlace.Paddock, MountPlace.Gone),
        [9] = (MountPlace.Equipped, MountPlace.Paddock), [10] = (MountPlace.Paddock, MountPlace.Equipped),
        [11] = (MountPlace.Equipped, MountPlace.Gone), [12] = (MountPlace.Certificate, MountPlace.Gone),
        [13] = (MountPlace.Equipped, MountPlace.Certificate), [14] = (MountPlace.Paddock, MountPlace.Certificate),
        [15] = (MountPlace.Certificate, MountPlace.Equipped), [16] = (MountPlace.Certificate, MountPlace.Paddock),
    };

    public static async Task OpenAsync(Dofus2Player player, PaddockPlace? paddock)
    {
        var state = Dofus2Estates.Open(player, EstateWindow.Stable);
        state.Paddock = paddock;
        var shed = Dofus2MountStore.InShed(player.Character.Id).Select(Dofus2MountViews.Describe).ToList();
        await player.Connection.SendAsync(paddock is null
            ? new ExchangeStartOkMountWithOutPaddockMessage { StabledMountsDescription = shed }
            : new ExchangeStartOkMountMessage
            {
                StabledMountsDescription = shed,
                PaddockedMountsDescription = Dofus2MountStore.InPaddock(paddock.Map).Where(m => Handles(player, paddock, m)).Select(Dofus2MountViews.Describe).ToList(),
            });
        await Dofus2Breeding.GiveBirthAsync(player);
    }

    /// <summary>One's own mounts, and in a guild's paddock the others' too with the right for it.</summary>
    private static bool Handles(Dofus2Player player, PaddockPlace paddock, Dofus2Mount mount) =>
        mount.OwnerId == player.Character.Id || !paddock.Public && Dofus2Paddocks.RightsIn(player, paddock).HasFlag(PaddockRights.TakeOthersMounts);

    /// <summary>What the equipped mount carries.</summary>
    public static Task OpenStockAsync(Dofus2Player player) =>
        Dofus2MountStore.Equipped(player.Character.Id) is { } mount && !Dofus2Estates.Busy(player)
            ? Dofus2EstateStorage.OpenAsync(player, mount) : Task.CompletedTask;

    private static Task RefuseAsync(Dofus2Player player, uint why) => Dofus2Estates.SayAsync(player, 1, why);

    public static async Task HandleAsync(Dofus2Player player, int action, uint id)
    {
        var state = Dofus2Estates.Of(player);
        if (state.Window != EstateWindow.Stable) return;
        if (action is >= StablesSterilize and <= PaddockSterilize)
        {
            var from = action == StablesSterilize ? MountPlace.Shed : action == PaddockSterilize ? MountPlace.Paddock : MountPlace.Equipped;
            if (Find(player, from, id) is not { } sterile) await RefuseAsync(player, 104);
            else await SterilizeAsync(player, sterile);
            return;
        }
        if (!Moves.TryGetValue(action, out var move)) return;
        if (move.From == MountPlace.Certificate)
        {
            await FromCertificateAsync(player, move.To, id);
            return;
        }
        if (Find(player, move.From, id) is not { } mount)
        {
            await RefuseAsync(player, 104);
            return;
        }
        if (mount.OwnerId != player.Character.Id) await TakeOthersAsync(player, mount, move.To);
        else await MoveAsync(player, mount, move.To, null);
    }

    private static Dofus2Mount? Find(Dofus2Player player, MountPlace place, long id)
    {
        var mount = place == MountPlace.Equipped ? Dofus2MountStore.Equipped(player.Character.Id) : Dofus2MountStore.Get(id);
        if (mount is null || mount.Place != place) return null;
        if (place != MountPlace.Paddock) return mount.OwnerId == player.Character.Id ? mount : null;
        return Dofus2Estates.Of(player).Paddock is { } paddock && mount.Map == paddock.Map && Handles(player, paddock, mount) ? mount : null;
    }

    private static async Task FromCertificateAsync(Dofus2Player player, MountPlace to, uint id)
    {
        // Setting free says the mount's id; anything else, the certificate's own.
        var item = player.Inventory.FirstOrDefault(i => i.Position == Dofus2Items.Bag && Dofus2EstateData.MountOfCertificate(i.Gid) > 0
                                                        && (to == MountPlace.Gone ? Dofus2MountItems.MountIdOf(i) == id : i.Uid == id));
        if (item is null)
        {
            await RefuseAsync(player, 104);
            return;
        }
        int known = Dofus2MountItems.MountIdOf(item);
        // The mount of a certificate nobody bred is made when it comes out, not before it is known that it can.
        var mount = known == 0 ? null : Dofus2MountStore.Get(known);
        if (known != 0 && mount is not { Place: MountPlace.Certificate })
        {
            await RefuseAsync(player, 104);
            return;
        }
        if (mount is not null && Dofus2MountRules.HasEscaped(mount, DateTime.UtcNow))
        {
            await RefuseAsync(player, 108);
            return;
        }
        await MoveAsync(player, mount, to, item);
    }

    /// <summary>The message (type 1) that says why a place has no room for one more mount, 0 when it has.</summary>
    internal static int NoRoom(MountPlace to, int inShed, int inPaddock, int places) => to switch
    {
        MountPlace.Shed when inShed >= ShedSize => 105,
        MountPlace.Paddock when inPaddock >= places => 107,
        _ => 0,
    };

    /// <summary>Moves one of the character's mounts, or the one of a certificate, which is not made yet when it is null.</summary>
    private static async Task MoveAsync(Dofus2Player player, Dofus2Mount? kept, MountPlace to, Dofus2Item? certificate)
    {
        var from = kept?.Place ?? MountPlace.Certificate;
        var paddock = Dofus2Estates.Of(player).Paddock;
        int shed = Dofus2MountStore.InShed(player.Character.Id).Count;
        if (to == MountPlace.Paddock && (paddock is null || Dofus2EstateData.FarmCells(paddock.Map).Count == 0)
            || to == MountPlace.Certificate && (kept is null || Dofus2MountItems.CertificateOf(kept).Gid == 0))
        {
            await player.Connection.SendAsync(new ExchangeMountStableErrorMessage());
            // The client does nothing with that message: its own text says why a guild's paddock takes no mount of theirs.
            if (to == MountPlace.Paddock && paddock is null)
                await RefuseAsync(player, Dofus2PaddockStore.Of(player.MapId) is { GuildId: not 0 } deed
                    && deed.GuildId == Dofus2EstateGuilds.Of(player.Character.Id)?.Id ? 101u : 100u);
            return;
        }
        int refusal = NoRoom(to, shed, paddock is null ? 0 : Dofus2MountStore.InPaddock(paddock.Map).Count, paddock?.Places ?? 0);
        // The mount being ridden makes room for the new one: it goes to the shed.
        var old = to == MountPlace.Equipped ? Dofus2MountStore.Equipped(player.Character.Id) : null;
        if (old is not null && from != MountPlace.Shed) refusal = NoRoom(MountPlace.Shed, shed, 0, 0);
        if (refusal != 0)
        {
            await RefuseAsync(player, (uint)refusal);
            return;
        }
        if (from == MountPlace.Equipped && !await Dofus2Mounts.LetGoAsync(player, kept!)) return;
        if (old is not null && !await Dofus2Mounts.LetGoAsync(player, old)) return;

        long fromMap = kept?.Map ?? 0;
        NetworkMessage? paper = null;
        var mount = Dofus2Ledger.Together(() =>
        {
            // Somebody else may have filled the paddock, or taken the mount from it, meanwhile.
            if (to == MountPlace.Paddock && Dofus2MountStore.InPaddock(paddock!.Map).Count >= paddock.Places) return null;
            if (kept is not null && (kept.Place != from || kept.Map != fromMap)) return null;
            if (certificate is not null)
            {
                if (!player.Inventory.Contains(certificate)) return null;
                paper = Dofus2Estates.Lose(player, certificate, 1);
            }
            var moved = kept ?? Dofus2MountItems.CreateFor(player.Character.Id, certificate!.Gid);
            Dofus2MountStore.Keep(moved);
            if (certificate is not null)
            {
                // A mount belongs to whoever holds its certificate.
                moved.OwnerId = player.Character.Id;
                moved.Sheet.OwnerName = player.Character.Name;
            }
            if (old is not null) Dofus2MountStore.Move(old, MountPlace.Shed);
            if (to == MountPlace.Paddock) moved.Sheet.Cell = FreeCell(paddock!.Map);
            Dofus2MountStore.Move(moved, to, to == MountPlace.Paddock ? paddock!.Map : 0);
            if (to != MountPlace.Certificate) return moved;
            var (item, created) = Dofus2Items.Receive(player.Character.Id, player.Inventory, Dofus2MountItems.CertificateOf(moved), 1);
            paper = Dofus2Estates.Received(item, created);
            return moved;
        }, player);
        if (mount is null)
        {
            await RefuseAsync(player, to == MountPlace.Paddock ? 107u : 104u);
            // The one it let go of is still its own.
            if (Dofus2MountStore.Equipped(player.Character.Id) is { } still && (from == MountPlace.Equipped || old is not null))
                await player.Connection.SendAsync(new MountSetMessage { MountData = Dofus2MountViews.Describe(still) });
            return;
        }

        switch (from)
        {
            case MountPlace.Shed: await player.Connection.SendAsync(new ExchangeMountStableRemoveMessage { MountId = mount.Id }); break;
            case MountPlace.Paddock: await LeavePaddockAsync(player, mount, fromMap); break;
            case MountPlace.Certificate: await player.Connection.SendAsync(paper!, Dofus2World.WeightOf(player)); break;
        }
        if (old is not null)
            await player.Connection.SendAsync(new ExchangeMountStableAddMessage { MountDescription = Dofus2MountViews.Describe(old) });
        switch (to)
        {
            case MountPlace.Shed:
                await player.Connection.SendAsync(new ExchangeMountStableAddMessage { MountDescription = Dofus2MountViews.Describe(mount) });
                break;
            case MountPlace.Equipped:
                await player.Connection.SendAsync(new MountSetMessage { MountData = Dofus2MountViews.Describe(mount) });
                break;
            case MountPlace.Paddock:
                await player.Connection.SendAsync(new ExchangeMountPaddockAddMessage { MountDescription = Dofus2MountViews.Describe(mount) });
                await Dofus2World.BroadcastAsync(mount.Map, new GameRolePlayShowActorMessage { Informations = Dofus2MountViews.ActorOf(mount) });
                break;
            case MountPlace.Certificate:
                await player.Connection.SendAsync(paper!, Dofus2World.WeightOf(player));
                break;
            case MountPlace.Gone:
                await player.Connection.SendAsync(new MountReleasedMessage { MountId = mount.Id });
                break;
        }
        Dofus2Log.Info(Tag, $"mount {mount.Id}: {from} -> {to}");
    }

    private static async Task LeavePaddockAsync(Dofus2Player player, Dofus2Mount mount, long map)
    {
        await player.Connection.SendAsync(new ExchangeMountPaddockRemoveMessage { MountId = mount.Id });
        await Dofus2World.BroadcastAsync(map, new GameContextRemoveElementMessage { Id = Dofus2MountViews.ActorIdOf(mount) });
    }

    /// <summary>A cell of the paddock with nothing on it.</summary>
    private static int FreeCell(long map)
    {
        var taken = Dofus2MountStore.InPaddock(map).Select(m => m.Sheet.Cell).ToHashSet();
        var things = Dofus2PaddockStore.ObjectsOn(map);
        lock (things) taken.UnionWith(things.Select(t => t.Cell));
        var cells = Dofus2EstateData.FarmCells(map);
        var free = cells.Where(c => !taken.Contains(c)).ToList();
        return free.Count > 0 ? free[Random.Shared.Next(free.Count)] : cells[Random.Shared.Next(cells.Count)];
    }

    // ----- somebody else's mount ------------------------------------------------------------------------------

    /// <summary>
    /// Somebody else's mount leaves the guild's paddock: set free, or to its owner's shed whatever was asked; its
    /// owner is told who did it.
    /// </summary>
    private static async Task TakeOthersAsync(Dofus2Player player, Dofus2Mount mount, MountPlace to)
    {
        long map = mount.Map;
        var owner = Dofus2World.Online.FirstOrDefault(p => p.Character.Id == mount.OwnerId);
        var (x, y) = Dofus2Interactives.PositionOf(map);
        await LeavePaddockAsync(player, mount, map);
        if (to == MountPlace.Gone)
        {
            Dofus2MountStore.Move(mount, MountPlace.Gone);
            await player.Connection.SendAsync(new MountReleasedMessage { MountId = mount.Id });
            if (owner is not null)
                await owner.Connection.SendAsync(new ExchangeMountFreeFromPaddockMessage { Name = Dofus2MountItems.NameOf(mount), WorldX = x, WorldY = y, Liberator = player.Character.Name });
            return;
        }
        // A full shed still takes it: the mount has nowhere else to go.
        Dofus2MountStore.Move(mount, MountPlace.Shed);
        await Dofus2Estates.SayAsync(player, 0, 184, Dofus2MountItems.NameOf(mount));
        if (owner is null) return;
        // The client writes its own chat line for this message: text 0/181 on top of it told the owner twice.
        await owner.Connection.SendAsync(new ExchangeMountTakenFromPaddockMessage { Name = Dofus2MountItems.NameOf(mount), WorldX = x, WorldY = y, Ownername = player.Character.Name });
        if (Dofus2Estates.Of(owner).Window == EstateWindow.Stable)
            await owner.Connection.SendAsync(new ExchangeMountPaddockRemoveMessage { MountId = mount.Id }, new ExchangeMountStableAddMessage { MountDescription = Dofus2MountViews.Describe(mount) });
    }

    private static async Task SterilizeAsync(Dofus2Player player, Dofus2Mount mount)
    {
        await Dofus2Mounts.SterilizeAsync(player, mount);
        if (mount.OwnerId == player.Character.Id || Dofus2World.Online.FirstOrDefault(p => p.Character.Id == mount.OwnerId) is not { } owner) return;
        var (x, y) = Dofus2Interactives.PositionOf(mount.Map);
        await owner.Connection.SendAsync(new ExchangeMountSterilizeFromPaddockMessage { Name = Dofus2MountItems.NameOf(mount), WorldX = x, WorldY = y, Sterilizator = player.Character.Name });
    }
}
