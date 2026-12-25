using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Dofus2;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>
/// What a client may not do in the 2.07 world, and what a legitimate one still can. Without the client it checks
/// nothing.
/// </summary>
[Collection(Dofus2MsgsCollection.Name)]
public sealed class Dofus2WorldGuardTests : IDisposable
{
    private const uint TeleporterDialog = 10;

    private readonly List<string> _warnings = [];

    private bool Ready()
    {
        if (!Dofus2QuestPlayer.Ready()) return false;
        Dofus2Log.WarningSink = line => { lock (_warnings) _warnings.Add(line); };
        return true;
    }

    private int Warned(string words)
    {
        lock (_warnings) return _warnings.Count(w => w.Contains(words));
    }

    public void Dispose() => Dofus2Log.WarningSink = null;

    private static GameMapMovementRequestMessage Walk(MsgsSeat seat, params int[] cells) =>
        new() { MapId = (uint)seat.Player.MapId, KeyMovements = cells.Select(c => (uint)c).ToList() };

    // ----- what a reply costs ---------------------------------------------------------------------------------

    [Fact]
    public async Task A_reply_is_only_done_by_who_can_pay_all_of_it()
    {
        if (!Ready()) return;
        using var seat = await MsgsSeat.ComeAsync();
        var player = seat.Player;
        int gid = Dofus2Items.All.First(i => i.Id != 0).Id;
        player.Progress.Kamas = 100;
        Assert.True(Dofus2Npcs.Affords(player, ["kamas:-100"]));
        Assert.False(Dofus2Npcs.Affords(player, ["kamas:-101"]));
        Assert.False(Dofus2Npcs.Affords(player, ["kamas:-60", "kamas:-60"]));
        Assert.True(Dofus2Npcs.Affords(player, ["kamas:60", "kamas:-160"]));

        Assert.False(Dofus2Npcs.Affords(player, [$"item.take:{gid}:1"]));
        Dofus2Items.Give(player.Character.Id, player.Inventory, gid, 3);
        Assert.True(Dofus2Npcs.Affords(player, [$"item.take:{gid}:3"]));
        Assert.False(Dofus2Npcs.Affords(player, [$"item.take:{gid}:2", $"item.take:{gid}:2"]));
        // A lost or worn copy taken as a new one is given: having none is what the reply is for.
        Assert.True(Dofus2Npcs.Affords(player, [$"item.take:{gid}:9", $"item.give:{gid}:1"]));
    }

    // ----- a quest's objective --------------------------------------------------------------------------------

    [Fact]
    public async Task An_objective_is_kept_as_done_before_anything_changes_hands()
    {
        if (!Ready()) return;
        using var seat = await MsgsSeat.ComeAsync();
        var player = seat.Player;
        var closer = Dofus2QuestContent.Closers.First(c => c is { Kind: "kill", Objective: > 0, Maps.Count: 0, After.Count: 0, Criterion: "" });
        await new Dofus2QuestPlayer(seat).MeetAsync($"Qo={closer.Objective}");
        Assert.True(Dofus2Quests.Awaits(player, closer.Quest, closer.Objective));
        await seat.HeardAsync();

        int hands = 0;
        await Dofus2Quests.ValidateObjectiveAsync(player, closer.Quest, closer.Objective, async () =>
        {
            hands++;
            Assert.False(Dofus2Quests.Awaits(player, closer.Quest, closer.Objective));
            Assert.DoesNotContain(await seat.HeardAsync(), m => m is QuestObjectiveValidatedMessage);
            // Whatever the handover sets off cannot have it done twice.
            await Dofus2Quests.ValidateObjectiveAsync(player, closer.Quest, closer.Objective, () => { hands++; return Task.CompletedTask; });
        });
        Assert.Equal(1, hands);
        Assert.Equal((uint)closer.Objective, Assert.Single((await seat.HeardAsync()).OfType<QuestObjectiveValidatedMessage>()).ObjectiveId);
        await Dofus2Quests.ValidateObjectiveAsync(player, closer.Quest, closer.Objective, () => { hands++; return Task.CompletedTask; });
        Assert.Equal(1, hands);
    }

    // ----- walking --------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_walk_follows_the_eight_directions_over_free_cells()
    {
        if (!Ready()) return;
        using var seat = await MsgsSeat.ComeAsync();
        var player = seat.Player;
        long map = player.MapId;
        var (x, y) = Dofus2Maps.Point(player.CellId);
        var free = Enumerable.Range(0, 560).Where(c => Dofus2Maps.IsWalkable(map, c)).ToList();

        // A corner nobody could turn at: neither in a line nor in a diagonal.
        int far = free.First(c => Dofus2Maps.Point(c) is var (a, b) && a != x && b != y && Math.Abs(a - x) != Math.Abs(b - y));
        Assert.Null(Dofus2Maps.WalkOf(map, [player.CellId, far]));
        int before = player.CellId;
        var heard = await seat.DoAsync(Walk(seat, before, far));
        Assert.Single(heard.OfType<GameMapNoMovementMessage>());
        Assert.Empty(heard.OfType<GameMapMovementMessage>());
        Assert.Equal(1, Warned("nobody can make"));
        await seat.DoAsync(new GameMapMovementConfirmMessage());
        Assert.Equal(before, player.CellId);

        // In a line, but through something: refused too.
        int blocked = Enumerable.Range(0, 560).First(c => !Dofus2Maps.IsWalkable(map, c)
            && Dofus2Maps.Point(c) is var (a, b) && free.Contains(Dofus2Maps.CellAt(a - 1, b)) && free.Contains(Dofus2Maps.CellAt(a + 1, b)));
        var (bx, by) = Dofus2Maps.Point(blocked);
        Assert.Null(Dofus2Maps.WalkOf(map, [Dofus2Maps.CellAt(bx - 1, by), Dofus2Maps.CellAt(bx + 1, by)]));

        // One step to a neighbour, and the cells between two corners are walked.
        int next = free.First(c => Dofus2Maps.Distance(before, c) == 1);
        Assert.Equal([before, next], Dofus2Maps.WalkOf(map, [before, next]));
        Assert.Single((await seat.DoAsync(Walk(seat, before, next))).OfType<GameMapMovementMessage>());
        await seat.DoAsync(new GameMapMovementConfirmMessage());
        Assert.Equal(next, player.CellId);
    }

    /// <summary>The client stops at a cell of its walk and starts another there before the server knows.</summary>
    [Fact]
    public async Task A_walk_from_a_cell_the_server_did_not_know_of_goes_on()
    {
        if (!Ready()) return;
        using var seat = await MsgsSeat.ComeAsync();
        var player = seat.Player;
        int other = Enumerable.Range(0, 560).First(c => Dofus2Maps.IsWalkable(player.MapId, c) && Dofus2Maps.Distance(c, player.CellId) > 4);
        int next = Enumerable.Range(0, 560).First(c => Dofus2Maps.IsWalkable(player.MapId, c) && Dofus2Maps.Distance(c, other) == 1);
        Assert.Single((await seat.DoAsync(Walk(seat, other, next))).OfType<GameMapMovementMessage>());
        await seat.DoAsync(new GameMapMovementConfirmMessage());
        Assert.Equal(next, player.CellId);
        Assert.Empty(_warnings);
    }

    [Fact]
    public async Task A_walk_cancelled_late_moves_nobody()
    {
        if (!Ready()) return;
        using var seat = await MsgsSeat.ComeAsync();
        var player = seat.Player;
        int before = player.CellId;
        int next = Enumerable.Range(0, 560).First(c => Dofus2Maps.IsWalkable(player.MapId, c) && Dofus2Maps.Distance(c, before) == 1);
        await seat.DoAsync(new GameMapMovementCancelMessage { CellId = (uint)next });
        Assert.Equal(before, player.CellId);
        // With a walk under way it is where the character stops.
        await seat.DoAsync(Walk(seat, before, next));
        await seat.DoAsync(new GameMapMovementCancelMessage { CellId = (uint)next });
        Assert.Equal(next, player.CellId);
        await seat.DoAsync(new GameMapMovementConfirmMessage());
        Assert.Equal(next, player.CellId);
    }

    [Fact]
    public async Task A_map_is_left_only_for_one_beside_it_and_the_dialog_stays_behind()
    {
        if (!Ready()) return;
        using var seat = await MsgsSeat.ComeAsync();
        var player = seat.Player;
        // Inside a street of the city of Astrub, with a map on every side.
        long map = Dofus2Maps.AllMaps().First(m => !Dofus2Tutorial.Is(m) && Dofus2Maps.Neighbours(m) is var n
            && new[] { n.Top, n.Bottom, n.Left, n.Right }.All(o => Dofus2Maps.Exists(o) && !Dofus2Maps.IsScenery(m, o)));
        (player.MapId, player.CellId) = (map, Dofus2Maps.NearestWalkable(map, 300));
        var sides = Dofus2Maps.Neighbours(map);
        long away = Dofus2Maps.AllMaps().First(m => m != map && m != sides.Top && m != sides.Bottom && m != sides.Left && m != sides.Right);
        await seat.DoAsync(new ChangeMapMessage { MapId = (uint)away });
        Assert.Equal(map, player.MapId);
        Assert.Equal(1, Warned("is not next to"));

        (player.Dialog, player.DialogNpc, player.DialogMessage) = (TeleporterDialog, 5, 7);
        await seat.DoAsync(new ChangeMapMessage { MapId = (uint)sides.Right });
        Assert.NotEqual(map, player.MapId);
        Assert.Equal((0u, 0, 0), (player.Dialog, (int)player.DialogNpc, (int)player.DialogMessage));
    }

    // ----- elements and zaaps ---------------------------------------------------------------------------------

    [Fact]
    public async Task An_element_used_from_afar_is_written_down_and_not_refused()
    {
        if (!Ready()) return;
        using var seat = await MsgsSeat.ComeAsync();
        var player = seat.Player;
        var (map, element, near, far) = Afar();
        (player.MapId, player.CellId) = (map, near);
        await seat.DoAsync(new InteractiveUseRequestMessage { ElemId = (uint)element, SkillInstanceUid = 0 });
        Assert.Equal(0, Warned("cells away"));
        (player.MapId, player.CellId) = (map, far);
        await seat.DoAsync(new InteractiveUseRequestMessage { ElemId = (uint)element, SkillInstanceUid = 0 });
        Assert.Equal(1, Warned("cells away"));

        // One of another map does nothing at all.
        await seat.DoAsync(new InteractiveUseRequestMessage { ElemId = 999_999_999, SkillInstanceUid = 1 });
        Assert.Equal((map, far), (player.MapId, player.CellId));
    }

    /// <summary>An element, the nearest cell to it and one of the same ground a long walk away.</summary>
    private static (long Map, int Element, int Near, int Far) Afar()
    {
        foreach (long map in Dofus2Maps.AllMaps())
            foreach (var element in Dofus2Interactives.On(map).Where(e => e.Cell is >= 0 and < 560))
            {
                int near = Dofus2Maps.NearestWalkable(map, element.Cell);
                var ground = Dofus2Maps.Reachable(map, near);
                int nearest = ground.Min(c => Dofus2Maps.Distance(c, element.Cell));
                int far = ground.MaxBy(c => Dofus2Maps.Distance(c, element.Cell));
                if (nearest <= 2 && Dofus2Maps.Distance(far, element.Cell) > nearest + 14)
                    return (map, element.Id, ground.MinBy(c => Dofus2Maps.Distance(c, element.Cell)), far);
            }
        throw new InvalidOperationException("no element with room around it");
    }

    [Fact]
    public async Task A_zaap_is_taken_from_a_zaap()
    {
        if (!Ready()) return;
        using var seat = await MsgsSeat.ComeAsync();
        var player = seat.Player;
        player.Progress.Kamas = 1_000_000;
        var (here, there) = (Dofus2Interactives.Zaaps[0], Dofus2Interactives.Zaaps[1]);
        long nowhere = Dofus2Maps.AllMaps().First(m => Dofus2Interactives.Zaaps.All(z => z.Map != m) && Dofus2Interactives.Zaapis.All(z => z.Map != m));
        (player.MapId, player.CellId, player.Dialog) = (nowhere, Dofus2Maps.NearestWalkable(nowhere, 300), TeleporterDialog);
        await seat.DoAsync(new TeleportRequestMessage { TeleporterType = 0, MapId = (uint)there.Map });
        Assert.Equal((nowhere, 1_000_000L), (player.MapId, player.Progress.Kamas));

        (player.MapId, player.CellId) = (here.Map, Dofus2Maps.NearestWalkable(here.Map, here.Cell));
        // The window of a zaap does not take one to a zaapi.
        if (Dofus2Interactives.Zaapis.All(z => z.Map != here.Map))
        {
            await seat.DoAsync(new TeleportRequestMessage { TeleporterType = 1, MapId = (uint)Dofus2Interactives.Zaapis[0].Map });
            Assert.Equal(here.Map, player.MapId);
        }
        await seat.DoAsync(new TeleportRequestMessage { TeleporterType = 0, MapId = (uint)there.Map });
        Assert.Equal(there.Map, player.MapId);
        Assert.True(player.Progress.Kamas < 1_000_000);
    }

    // ----- the Kolizeum ---------------------------------------------------------------------------------------

    private static async Task<bool> RegistersAsync(MsgsSeat seat)
    {
        await Dofus2Arena.RegisterAsync(seat.Player);
        bool registered = (await seat.HeardAsync()).OfType<GameRolePlayArenaRegistrationStatusMessage>().Last().Registered;
        await Dofus2Arena.UnregisterAsync(seat.Player);
        await seat.HeardAsync();
        return registered;
    }

    [Fact]
    public async Task The_kolizeum_takes_the_living_past_the_tutorial()
    {
        if (!Ready()) return;
        using var seat = await MsgsSeat.ComeAsync(Dofus2Interactives.Zaaps[0].Map);
        var player = seat.Player;
        player.Character.Level = Dofus2Arena.MinimumLevel - 1;
        Assert.False(await RegistersAsync(seat));
        player.Character.Level = 100;
        Assert.True(await RegistersAsync(seat));

        long street = player.MapId;
        player.MapId = Dofus2Maps.AllMaps().First(Dofus2Tutorial.Is);
        Assert.False(await RegistersAsync(seat));
        player.MapId = street;

        Dofus2Souls.Set(player, 1);
        await Dofus2Souls.DefeatedAsync(player, there: true);
        Assert.True(Dofus2Souls.IsDead(player));
        Assert.False(await RegistersAsync(seat));
        Assert.Empty(Dofus2Arena.StillThere([player]));
    }

    [Fact]
    public async Task Whoever_hung_up_is_not_put_in_the_kolizeum_fight()
    {
        if (!Ready()) return;
        long street = Dofus2Interactives.Zaaps[0].Map;
        using var stays = await MsgsSeat.ComeAsync(street);
        using var goes = await MsgsSeat.ComeAsync(street);
        stays.Player.Character.Level = goes.Player.Character.Level = 100;
        Dofus2Player[] team = [stays.Player, goes.Player];
        Assert.Equal(team, Dofus2Arena.StillThere(team));
        goes.Player.Connection.Close();
        Assert.Equal([stays.Player], Dofus2Arena.StillThere(team));
        Dofus2World.Leave(goes.Player.Connection);
        Assert.Equal([stays.Player], Dofus2Arena.StillThere(team));
    }

    // ----- one client for an account --------------------------------------------------------------------------

    [Fact]
    public async Task A_character_whose_old_connection_does_not_end_is_never_in_the_world_twice()
    {
        if (!Ready()) return;
        using var old = await MsgsSeat.ComeAsync();
        long character = old.Player.Character.Id;
        // The account's new client, with another character for the time being.
        var list = await MsgsSeat.ComeAsync(character: MsgsSeat.NewCharacter(old.Account), enter: false);
        // Nothing reads the old connection here, so it cannot end on its own.
        Assert.True(await Dofus2Game.EndOthersAsync(list.Player.Connection, TimeSpan.FromMilliseconds(100)));
        list.Dispose();
        Assert.True(old.Player.Connection.Closed);
        Assert.True(old.Player.Gone.IsCompleted);
        Assert.DoesNotContain(old.Player, Dofus2World.Online);
        Assert.Equal(1, Warned("does not end"));

        using var back = await MsgsSeat.ComeAsync(character: character);
        Assert.Contains(back.Player, Dofus2World.Online);
        long there = Dofus2Interactives.Zaaps[0].Map;
        await Dofus2World.TeleportAsync(back.Player, there, Dofus2Maps.NearestWalkable(there, 300));
        // The old connection gets to its end at last: the one that plays now loses nothing.
        Dofus2World.Leave(old.Player.Connection);
        Assert.Contains(back.Player, Dofus2World.Online);
        Assert.Equal(there, DatabaseManager.MapOfOffline(character));
        Assert.False(await Dofus2Game.EndOthersAsync(back.Player.Connection));
    }

    [Fact]
    public async Task An_old_connection_that_ends_is_waited_for()
    {
        if (!Ready()) return;
        using var old = await MsgsSeat.ComeAsync();
        using var back = await MsgsSeat.ComeAsync(character: MsgsSeat.NewCharacter(old.Account), enter: false);
        var ends = Dofus2Game.EndOthersAsync(back.Player.Connection, TimeSpan.FromSeconds(20));
        Assert.False(ends.IsCompleted);
        Dofus2World.Leave(old.Player.Connection);
        Assert.True(await ends);
        Assert.Equal(0, Warned("does not end"));
    }

    // ----- reports --------------------------------------------------------------------------------------------

    [Fact]
    public async Task Reports_are_kept_short_once_and_not_without_end()
    {
        if (!Ready()) return;
        using var seat = await MsgsSeat.ComeAsync();
        using var rude = await MsgsSeat.ComeAsync();
        List<Dofus2Reports.Report> Mine() => Dofus2Reports.Pending(100_000).Where(r => r.ReporterId == seat.Player.Character.Id).ToList();
        try
        {
            var report = new ChatMessageReportMessage { SenderName = rude.Name, Content = new string('a', 5000), Reason = 2, Channel = 0, Timestamp = 5 };
            await seat.DoAsync(report);
            await seat.DoAsync(report);
            Assert.Equal(Dofus2Reports.LongestLine, Assert.Single(Mine()).Line.Length);

            for (int i = 0; i < Dofus2Reports.MostOpen + 5; i++)
                await seat.DoAsync(new ChatMessageReportMessage { SenderName = rude.Name, Content = $"line {i}", Reason = 2, Channel = 0, Timestamp = 5 });
            Assert.Equal(Dofus2Reports.MostOpen, Mine().Count);
            // Once the staff has closed one there is room again.
            Assert.True(Dofus2Reports.Close(Mine()[0].Id, 1));
            await seat.DoAsync(new CharacterReportMessage { ReportedId = (uint)rude.Id, Reason = 3 });
            Assert.Contains(Mine(), r => r.ReportedId == rude.Player.Character.Id && r.Line.Length == 0);
        }
        finally { foreach (var left in Mine()) Dofus2Reports.Close(left.Id, 1); }
    }

    // ----- the honour of the last hour ------------------------------------------------------------------------

    [Fact]
    public void Who_was_beaten_long_ago_is_forgotten()
    {
        var beaten = Dofus2Alignment.BeatenLately;
        var (old, lately) = ((-1L, -2L), (-1L, -3L));
        beaten[old] = DateTime.UtcNow - Honour.Lately - TimeSpan.FromMinutes(1);
        beaten[lately] = DateTime.UtcNow - TimeSpan.FromMinutes(1);
        Dofus2Alignment.Settle([], [], attackersWon: true);
        Assert.False(beaten.ContainsKey(old));
        Assert.True(beaten.TryRemove(lately, out _));
    }
}
