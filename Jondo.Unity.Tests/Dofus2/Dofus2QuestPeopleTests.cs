using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Dofus2;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>Who stands on the maps for the 2.07 quests and what the NPCs still say besides. Without the client it checks nothing.</summary>
[Collection(Dofus2MsgsCollection.Name)]
public sealed class Dofus2QuestPeopleTests
{
    private static JsonElement Json(string file) => JsonDocument.Parse(File.ReadAllText(Paths.ContentFile(file))).RootElement;

    [Fact]
    public async Task An_npc_of_a_quest_comes_and_goes_with_it()
    {
        if (!Dofus2QuestPlayer.Ready()) return;
        using var seat = await MsgsSeat.ComeAsync();
        var player = seat.Player;
        var (map, npc, quest) = Json("dofus2/quests/npcs.json").GetProperty("spawns").EnumerateArray()
            .Where(s => s.TryGetProperty("criterion", out var c) && Regex.IsMatch(c.GetString()!, @"^Qa=\d+$"))
            .Select(s => (Map: s.GetProperty("map").GetInt64(), Npc: s.GetProperty("npc").GetInt32(), Quest: int.Parse(s.GetProperty("criterion").GetString()![3..])))
            .First(s => Dofus2Npcs.On(s.Map).Any(n => n.NpcId == s.Npc && n.Criterion.Length > 0));
        player.MapId = map;
        Assert.DoesNotContain(Dofus2Npcs.ShownTo(player), n => n.NpcId == npc);
        await new Dofus2QuestPlayer(seat).MeetAsync($"Qa={quest}");
        player.MapId = map;
        // The start may already have shown it: what counts is what is on the screen.
        Assert.Contains(Dofus2Npcs.OnScreen(player), n => n.NpcId == npc);
        Assert.Contains(await seat.HeardAsync(), m => m is GameRolePlayShowActorMessage { Informations: GameRolePlayNpcInformations shown } && shown.NpcId == npc);
        foreach (var (step, _) in Dofus2Quests.StepsOf(quest)) await Dofus2Quests.CompleteThroughAsync(player, quest, step);
        Assert.False(Dofus2Quests.IsActive(player, quest));
        Assert.DoesNotContain(Dofus2Npcs.OnScreen(player), n => n.NpcId == npc);
        Assert.Contains(await seat.HeardAsync(), m => m is GameContextRemoveElementMessage);
    }

    /// <summary>The shop, the lessons or the dungeon of an NPC stay within reach while a quest makes it say something else.</summary>
    [Fact]
    public async Task A_quests_line_keeps_the_npcs_own_replies()
    {
        if (!Dofus2QuestPlayer.Ready()) return;
        int checkedLines = 0;
        foreach (var file in Directory.GetFiles(Paths.ContentFile("dofus2/quests/dialogs"), "*.json").Order())
        {
            string name = Path.GetFileName(file);
            if (!File.Exists(Paths.ContentFile($"dofus2/dialogs/{name}"))) continue;
            var own = Json($"dofus2/dialogs/{name}");
            var greeting = own.GetProperty("start").EnumerateArray().First();
            if (greeting.TryGetProperty("if", out _)) continue;
            string Key(JsonElement e) => e.GetProperty("message").GetInt32().ToString();
            var always = own.GetProperty("messages").GetProperty(Key(greeting)).EnumerateArray()
                .Where(r => !r.TryGetProperty("if", out _)).Select(r => r.GetProperty("reply").GetUInt32()).ToList();
            int npc = own.GetProperty("npc").GetInt32();
            long map = Dofus2Npcs.Peopled.Order().FirstOrDefault(m => Dofus2Npcs.On(m).Any(n => n.NpcId == npc && n.Criterion.Length == 0));
            if (map == 0) continue;
            foreach (var opening in Json($"dofus2/quests/dialogs/{name}").GetProperty("start").EnumerateArray())
            {
                string criterion = opening.TryGetProperty("criterion", out var c) ? c.GetString()! : "";
                if (own.GetProperty("messages").TryGetProperty(Key(opening), out _) && Key(opening) != Key(greeting)) continue;
                using var seat = await MsgsSeat.ComeAsync();
                await new Dofus2QuestPlayer(seat).MeetAsync(criterion);
                seat.Player.MapId = map;
                await seat.HeardAsync();
                await Dofus2Npcs.ActAsync(seat.Player, Dofus2Npcs.On(map).First(n => n.NpcId == npc).ActorId, 3);
                var asked = (await seat.HeardAsync()).OfType<NpcDialogQuestionMessage>().LastOrDefault();
                await Dofus2Npcs.CloseAsync(seat.Player);
                if (asked is null || asked.MessageIdValue.ToString() != Key(opening)) continue;
                Assert.True(always.All(asked.VisibleReplies.Contains), $"{name}: message {Key(opening)} hides the NPC's own replies");
                checkedLines++;
            }
        }
        Assert.True(checkedLines > 10, $"only {checkedLines} lines seen");
    }

    /// <summary>The hand-placed list takes one copy of an NPC away, not the others of its map.</summary>
    [Theory]
    [InlineData(54172488, 1369)]
    [InlineData(54174510, 1261)]
    public void A_removed_place_is_only_that_cell(long map, int npc)
    {
        if (!Dofus2QuestPlayer.Ready()) return;
        var gone = Json("npcs/spawns.json").GetProperty("spawns").EnumerateArray().Where(s => s.GetProperty("map").GetInt64() == map
            && s.GetProperty("npc").GetInt32() == npc && s.TryGetProperty("remove", out _)).Select(s => s.GetProperty("cell").GetInt32()).ToList();
        Assert.NotEmpty(gone);
        Assert.DoesNotContain(Assert.Single(Dofus2Npcs.On(map), n => n.NpcId == npc).Cell, gone);
    }

    [Fact]
    public void Caves_have_the_monsters_of_their_subarea()
    {
        if (!Dofus2QuestPlayer.Ready()) return;
        var kinds = Enumerable.Range(1, 5000).Where(m => Dofus2Monsters.Kind(m) is not null).ToList();
        var caves = Dofus2Maps.InSubAreas(Enumerable.Range(1, 1000).ToHashSet()).Order()
            .Where(m => !Dofus2Interactives.IsOutdoor(m) && kinds.Any(k => Dofus2Monsters.Lives(k, m))).Take(5).ToList();
        Assert.NotEmpty(caves);
        Assert.All(caves, m => Assert.NotEmpty(Dofus2Monsters.On(m)));
    }

    /// <summary>The Mino crater and the Minotoror's labyrinth: no boss in the groups, and those with a lair alone in it.</summary>
    [Fact]
    public void Caves_keep_their_bosses_out_of_the_groups_and_lairs_have_theirs()
    {
        if (!Dofus2QuestPlayer.Ready()) return;
        var groups = Dofus2Maps.InSubAreas([771, 319]).Where(Dofus2Monsters.Wild).SelectMany(m => Dofus2Monsters.On(m)).ToList();
        Assert.NotEmpty(groups);
        Assert.All(groups.Where(g => g.Monsters.Any(m => m.Kind.Boss)), g => Assert.Single(g.Monsters));
        const long lair = 64225280;
        Assert.Equal(lair, Dofus2Monsters.HauntOf(2822));
        var alone = Assert.Single(Dofus2Monsters.On(lair));
        Assert.Equal(2822, Assert.Single(alone.Monsters).Kind.Id);
        Assert.True(Dofus2Maps.IsWalkable(lair, alone.CellId) && Dofus2Maps.IsWalkableInFight(lair, alone.CellId));
        Assert.Null(Dofus2Monsters.HauntOf(832));
    }

    /// <summary>The crater: four doors by level, two rooms each, a hall where one of four pairs is chosen, and a way out of each.</summary>
    [Fact]
    public async Task The_crater_opens_by_level_and_ends_in_one_of_four_pairs()
    {
        if (!Dofus2QuestPlayer.Ready()) return;
        const long lobby = 74973185, hall = 74977795;
        using var seat = await MsgsSeat.ComeAsync();
        var player = seat.Player;
        foreach (var (door, behind, low, high) in new[]
                 { (461980, 74974727L, 1, 50), (461981, 74974725L, 51, 100), (461982, 74974721L, 101, 150), (461983, 74974723L, 151, 200) })
            foreach (int level in new[] { 1, 50, 51, 100, 101, 150, 151, 200 })
            {
                player.Character.Level = level;
                player.MapId = lobby;
                await Dofus2Interactives.UseAsync(player, door, (uint)(door * 8 + 1));
                Assert.Equal(level >= low && level <= high ? behind : lobby, player.MapId);
            }
        foreach (var (map, one, other, exit) in new[]
                 {
                     (74978817L, 3142, 3143, 74979841L), (74978819L, 3293, 3296, 74979843L),
                     (74978821L, 3294, 3297, 74979845L), (74978823L, 3295, 3298, 74979847L),
                 })
        {
            Assert.Equal([one, other], Assert.Single(Dofus2Monsters.On(map)).Monsters.Select(m => m.Kind.Id));
            Assert.Equal(exit, Dofus2Dungeons.RoomOf(map)!.Exit);
            Assert.Equal(2, Dofus2Dungeons.GroupSize(map, 1, 2));
            Assert.Empty(Dofus2Monsters.On(exit));
            Assert.Contains(Dofus2Npcs.On(exit), n => n.NpcId == 1468);
        }
        var rooms = Dofus2Dungeons.All.Where(d => d.Hall == hall).SelectMany(d => d.Rooms).ToList();
        Assert.Equal(8, rooms.Count);
        Assert.All(rooms, r => Assert.Equal(5, Dofus2Dungeons.GroupSize(r.Map, 1, Assert.Single(Dofus2Monsters.On(r.Map)).Monsters.Count)));
        Assert.Contains(Dofus2Npcs.On(hall), n => n.NpcId == 1468);
        Assert.Contains(Dofus2Npcs.On(76285958), n => n.NpcId == 1467);
        int[] bosses = [3142, 3143, 3293, 3294, 3295, 3296, 3297, 3298];
        Assert.DoesNotContain(Dofus2Maps.InSubAreas([771]).Where(Dofus2Monsters.Wild).SelectMany(m => Dofus2Monsters.On(m)),
            g => g.Monsters.Any(m => bosses.Contains(m.Kind.Id)));
    }

    /// <summary>The masters of the three youngest classes and their dopeul masters, each in its temple on a free cell.</summary>
    [Theory]
    [InlineData(1412, 67108864)]
    [InlineData(1429, 69208064)]
    [InlineData(1593, 96470528)]
    [InlineData(1414, 67109888)]
    [InlineData(1425, 69207040)]
    [InlineData(1594, 96471552)]
    public void The_young_classes_have_their_masters(int npc, long map)
    {
        if (!Dofus2QuestPlayer.Ready()) return;
        var one = Assert.Single(Dofus2Npcs.On(map), n => n.NpcId == npc);
        // The 2.07 maps close to walkers the very cell their own NPC stands on: a floor, not a free one.
        Assert.True(Dofus2Maps.Map(map)!.Cells[one.Cell].Mov);
        Assert.Single(Dofus2Npcs.On(map), n => n.Cell == one.Cell);
    }

    /// <summary>The Frosteez is the farmer's; what the six events drew with the same type is nobody's.</summary>
    [Fact]
    public void Only_the_farmer_gathers_from_the_events_element()
    {
        if (!Dofus2QuestPlayer.Ready()) return;
        var skills = Dofus2JobData.Skills.Values.Where(s => s.Interactive == Dofus2JobData.EventElement && s.Gathers > 0 && !Dofus2InteractiveTypes.IsFind(s.Id)).ToList();
        Assert.Equal(191, Assert.Single(skills, s => s.IsGathering).Id);
        Assert.Contains(skills, s => s.IsForAll);
    }
}
