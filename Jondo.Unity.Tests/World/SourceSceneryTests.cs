#if JONDO_PROTOCOL_DECEMBER
using System.Collections.Concurrent;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.World;

[Collection("MapManager")]
public sealed class SourceSceneryTests
{
    private static void Load()
    {
        Npcs.Initialize();
        TeleportManager.Initialize();
        MapStagings.Forget();
        SourceMemoryFlames.Forget();
    }
    private static Task Click(GameSession s, int e) => InteractiveActionHandler.UseAsync(s, new(Interactives.SkillInstanceOf(e), e, null));
    private static int[] Stages(ConcurrentQueue<GameEvent> frames) => frames.OfType<StagingEvent>().Select(e => e.StagingId).ToArray();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Offerings_animate_only_accepted_inspections_and_open_after_all_three(bool ready)
        => SourceFrescoTests.WithCharacter(243139844, async (s, frames) =>
        {
            Load();
            s.State.Quests!.Restore(2551, 3234, ready ? "19560,19561,19562,19563,19564,19565" : "19560,19561,19562,19563,19564", false);
            foreach (int item in new[] { 34665, 34664, 34663 }) Assert.True(await Equipment.GiveAsync(s, item, 1));
            frames.Clear();
            await Click(s, 542526);
            if (!ready)
            {
                Assert.Empty(Stages(frames));
                Assert.DoesNotContain(305, MapStagings.OnArrival(s.MapId)); // Refused clicks are remembered, but never deposited.
                Assert.Equal(1, Equipment.HowMany(s, 34665));
                return;
            }
            Assert.Equal(new[] { 305 }, Stages(frames));
            var partial = MapStagings.OnArrival(s.MapId);
            Assert.Contains(305, partial);
            Assert.DoesNotContain(303, partial);
            Assert.DoesNotContain(1, partial);
            await Click(s, 542526);
            Assert.Equal(new[] { 305 }, Stages(frames));
            await Click(s, 542527);
            Assert.DoesNotContain(1, Stages(frames));
            await Click(s, 542528);
            Assert.Equal(new[] { 305, 303, 301, 1 }, Stages(frames));
            Assert.True(s.State.Quests.ObjectiveDone(19566));
            foreach (int item in new[] { 34665, 34664, 34663 }) Assert.Equal(0, Equipment.HowMany(s, item));
            var restored = MapStagings.OnArrival(s.MapId);
            Assert.All(new[] { 305, 303, 301, 1 }, id => Assert.Contains(id, restored));
            frames.Clear();
            await Click(s, 542528);
            Assert.Empty(Stages(frames));
            Assert.Empty(frames.OfType<QuestObjectiveValidatedEvent>());
        });

    [Fact]
    public Task Five_objects_release_Elil_and_open_her_dialogue_before_the_stairs()
        => SourceFrescoTests.WithCharacter(243533312, async (s, frames) =>
        {
            Load();
            s.State.Quests!.Restore(2552, 3235, "19651,19652", false);
            for (int i = 0; i < 5; i++)
            {
                await Click(s, 542735 + i);
                Assert.Equal(i == 4, s.State.Quests.ObjectiveDone(19653));
                Assert.Equal(i == 4, frames.OfType<NpcDialogQuestionEvent>().Any(e => e.MessageId == 71319));
            }
            Assert.Equal(new[] { 1, 2, 3, 4, 5, 6 }, Stages(frames));
            Assert.DoesNotContain(101, MapStagings.OnArrival(s.MapId));
            await TeleportHandler.UseAsync(s, 542480, 447);
            Assert.Equal(243533312, s.MapId);
            frames.Clear();
            await NpcHandler.ReplyAsync(s, new(94158));
            Assert.Equal(new[] { 666, 101 }, Stages(frames));
            Assert.NotEmpty(frames.OfType<ContextRemoveElementEvent>());
            Assert.DoesNotContain(Npcs.OnMap(s.MapId), n => n.NpcId == 8024);
            Assert.Contains(101, MapStagings.OnArrival(s.MapId));
            await TeleportHandler.UseAsync(s, 542480, 447);
            Assert.Equal(243534848, s.MapId);
        });

    [Fact]
    public Task Ninma_button_animates_the_waterfall_without_duplicating_its_marker()
        => SourceFrescoTests.WithCharacter(243534848, async (s, frames) =>
        {
            Load();
            await Click(s, 542779);
            Assert.Empty(Stages(frames));
            Assert.Equal(0, Equipment.HowMany(s, 34849));
            s.State.Quests!.Restore(2552, 3235, "19651,19652,19653,19654", false);
            frames.Clear();
            await Click(s, 542779);
            Assert.Equal(new[] { 2, 201 }, Stages(frames));
            Assert.Equal(1, Equipment.HowMany(s, 34849));
            Assert.Contains(201, MapStagings.OnArrival(s.MapId));
            await Click(s, 542779);
            Assert.Equal(1, Equipment.HowMany(s, 34849));
            await TeleportHandler.UseAsync(s, 542489, 459);
            Assert.Equal(243536384, s.MapId);
            await Jondo.Unity.Server.Managers.Quests.OnMapEnteredAsync(s, s.MapId, 1163);
            Assert.True(s.State.Quests.ObjectiveDone(19655));
            s.State.MapId = 243534848;
            frames.Clear();
            Assert.Contains(201, MapStagings.OnArrival(s.MapId));
            await TeleportHandler.UseAsync(s, 542489, 459);
            Assert.Equal(243536384, s.MapId);
            Assert.Empty(frames.OfType<QuestObjectiveValidatedEvent>());
            Assert.Equal(1, Equipment.HowMany(s, 34849));
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Guira_resets_a_crossed_flame_even_with_a_safe_endpoint_or_cancelled_walk(bool cancel)
        => SourceFrescoTests.WithCharacter(SourceMemoryFlames.Map, async (s, frames) =>
        {
            Load();
            s.State.Quests!.Restore(2552, 3235, "", false);
            s.State.CellId = 353;
            Assert.False(SourceMemoryFlames.IsFire(353));
            Assert.Contains(2, MapStagings.OnArrival(s.MapId));
            int[] path = [353, 339, 325, 311, 297, 283, 269, 255];
            await WorldMoveHandler.ConfirmMovementAsync(s, new(s.MapId, Keys(path), false));
            if (cancel) WorldMoveHandler.StopMovement(s, new(283));
            await WorldMoveHandler.AllowMapExitAsync(s, 701);
            Assert.Equal(353, s.State.CellId);
            Assert.Equal(SourceMemoryFlames.Map, s.MapId);
            Assert.Contains(frames.OfType<TextInformationEvent>(), e => e.MessageId == 1779);
            Assert.False(s.State.Quests.ObjectiveDone(19651));
        });

    [Fact]
    public Task Guira_has_a_safe_route_and_cannot_be_talked_to_from_the_arrival()
        => SourceFrescoTests.WithCharacter(SourceMemoryFlames.Map, async (s, frames) =>
        {
            Load();
            s.State.Quests!.Restore(2552, 3235, "", false);
            s.State.CellId = 353;
            var npc = Assert.Single(Npcs.OnMap(s.MapId), n => n.NpcId == 8025);
            await NpcHandler.InteractAsync(s, new(Npcs.Talk, s.MapId, checked((int)npc.ContextualId)));
            Assert.Empty(frames.OfType<NpcDialogCreationEvent>());
            int[] path = SafePath(353, 232);
            Assert.NotEmpty(path);
            await WorldMoveHandler.ConfirmMovementAsync(s, new(s.MapId, Keys(path), false));
            await WorldMoveHandler.AllowMapExitAsync(s, 702);
            Assert.Equal(232, s.State.CellId);
            Assert.DoesNotContain(frames.OfType<TextInformationEvent>(), e => e.MessageId == 1779);
            await NpcHandler.InteractAsync(s, new(Npcs.Talk, s.MapId, checked((int)npc.ContextualId)));
            Assert.NotEmpty(frames.OfType<NpcDialogCreationEvent>());
            await NpcHandler.ReplyAsync(s, new(83619));
            await NpcHandler.ReplyAsync(s, new(83620));
            await NpcHandler.ReplyAsync(s, new(94151));
            Assert.True(s.State.Quests.ObjectiveDone(19651));
            Assert.Contains(1, Stages(frames));
            Assert.Contains(101, Stages(frames));
            Assert.DoesNotContain(Npcs.OnMap(s.MapId), n => n.NpcId == 8025);
            Assert.False(await SourceMemoryFlames.WalkedAsync(s, s.MapId, [283]));
        });

    private static readonly (int X, int Y)[] Directions = [(1,1),(1,0),(1,-1),(0,-1),(-1,-1),(-1,0),(-1,1),(0,1)];

    [Fact]
    public Task Completed_temple_and_partial_Utu_journals_restore_their_visuals_without_consuming_again()
        => SourceFrescoTests.WithCharacter(243139844, (s, frames) =>
        {
            Load();
            s.State.Quests!.Restore(2551, 0, "", true);
            Assert.All(new[] { 305, 303, 301, 1 }, id => Assert.Contains(id, MapStagings.OnArrival(s.MapId)));
            Assert.Empty(frames.OfType<QuestObjectiveValidatedEvent>());
            s.State.MapId = 243539456;
            s.State.Quests.Restore(2552, 3235, "19651,19652,19653,19654,19655,19656,19657,19658", false);
            s.State.Quests.Run(2552)!.Counted[19659] = 40; // Sorted elements: cushion bit 3, drawer bit 5.
            var visuals = MapStagings.OnArrival(s.MapId);
            Assert.Contains(1, visuals);
            Assert.Contains(3, visuals);
            Assert.DoesNotContain(101, visuals);
            return Task.CompletedTask;
        });

    [Fact]
    public Task Eresh_lights_the_pillar_reveals_Utu_and_waits_for_the_conversation_before_leaving()
        => SourceFrescoTests.WithCharacter(243537920, async (s, frames) =>
        {
            Load();
            s.State.Quests!.Restore(2552, 3235, "19651,19652,19653,19654,19655,19656", false);
            await Click(s, 542754);
            Assert.True(s.State.Quests.ObjectiveDone(19657));
            Assert.Equal(new[] { 11, 1, 3 }, Stages(frames));
            Assert.Contains(frames.OfType<NpcDialogQuestionEvent>(), e => e.MessageId == 71371);
            await TeleportHandler.UseAsync(s, 542482, 447);
            Assert.Equal(243537920, s.MapId);
            frames.Clear();
            await NpcHandler.ReplyAsync(s, new(94220));
            await NpcHandler.ReplyAsync(s, new(94222));
            await NpcHandler.ReplyAsync(s, new(94221));
            Assert.Equal(new[] { 5, 666, 101 }, Stages(frames));
            Assert.DoesNotContain(Npcs.OnMap(s.MapId), n => n.NpcId == 8023);
            Assert.Contains(101, MapStagings.OnArrival(s.MapId));
            await TeleportHandler.UseAsync(s, 542482, 447);
            Assert.Equal(243539456, s.MapId);
        });

    [Fact]
    public Task Utu_moves_the_cushion_opens_the_drawer_and_only_reveals_stairs_after_seven_inspections()
        => SourceFrescoTests.WithCharacter(243539456, async (s, frames) =>
        {
            Load();
            s.State.Quests!.Restore(2552, 3235, "19651,19652,19653,19654,19655,19656,19657,19658", false);
            await Click(s, 542780);
            Assert.Equal(new[] { 1 }, Stages(frames));
            Assert.Contains(1, MapStagings.OnArrival(s.MapId));
            Assert.DoesNotContain(101, Stages(frames));
            await Click(s, 542781);
            await Click(s, 542782);
            Assert.Equal(new[] { 1, 3 }, Stages(frames));
            await Click(s, 542783);
            await Click(s, 542746);
            await Click(s, 542747);
            Assert.False(s.State.Quests.ObjectiveDone(19659));
            await Click(s, 542748);
            Assert.True(s.State.Quests.ObjectiveDone(19659));
            Assert.Equal(new[] { 1, 3, 101 }, Stages(frames));
            Assert.Contains(frames.OfType<TextInformationEvent>(), e => e.MessageId == 1784);
            Assert.Contains(frames.OfType<TextInformationEvent>(), e => e.MessageId == 1785);
            Assert.Contains(101, MapStagings.OnArrival(s.MapId));
            frames.Clear();
            await Click(s, 542748);
            Assert.Empty(Stages(frames));
            Assert.Empty(frames.OfType<QuestObjectiveValidatedEvent>());
        });

    private static int[] Keys(int[] path) => path.Select((cell, i) =>
    {
        if (i == path.Length - 1) return cell;
        var (x, y) = MapGeometry.CellToPoint(cell);
        var (nx, ny) = MapGeometry.CellToPoint(path[i + 1]);
        int direction = Array.IndexOf(Directions, (nx - x, ny - y));
        Assert.True(direction >= 0);
        return (direction << 12) | cell;
    }).ToArray();
    private static int[] SafePath(int start, int end)
    {
        var previous = new Dictionary<int, int> { [start] = -1 };
        var queue = new Queue<int>(); queue.Enqueue(start);
        var walkable = MapManager.WalkableCells[SourceMemoryFlames.Map];
        while (queue.TryDequeue(out int cell))
        {
            if (cell == end)
            {
                var path = new List<int>();
                for (int c = end; c != -1; c = previous[c]) path.Add(c);
                path.Reverse(); return path.ToArray();
            }
            var (x, y) = MapGeometry.CellToPoint(cell);
            foreach (var (dx, dy) in Directions)
            {
                int next = MapGeometry.PointToCell(x + dx, y + dy);
                if (!walkable.Contains(next) || SourceMemoryFlames.IsFire(next) || previous.ContainsKey(next)) continue;
                previous[next] = cell; queue.Enqueue(next);
            }
        }
        return [];
    }
}
#endif
