using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Dofus2;
using Xunit;
using Xunit.Abstractions;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>
/// The places of the 2.07 world: what can be walked to from the zaaps by the borders, doors, stairs and floor
/// passages the server knows, the zaapis of the two cities, and the training fights of the class temples.
/// </summary>
[Collection("Dofus2Estates")]
public class Dofus2PlacesTests(ITestOutputHelper output)
{
    private readonly bool _client = Open();

    private static bool Open()
    {
        if (!EstateSeat.OpenData()) return false;
        if (Dofus2JobData.Skills.Count == 0) Dofus2JobData.Open(Dofus2Maps.FindClient()!);
        return true;
    }

    private static readonly Lazy<HashSet<(long Map, int Cell)>> Walked = new(Walk);
    private static HashSet<long> Reached => Walked.Value.Select(c => c.Map).ToHashSet();

    /// <summary>Every cell one can stand on, starting beside the zaaps and where a new character wakes up.</summary>
    private static HashSet<(long Map, int Cell)> Walk()
    {
        var seen = new HashSet<(long, int)>();
        var queue = new Queue<(long Map, HashSet<int> Cells)>();
        var doors = Dofus2Interactives.Doors();
        var floors = Dofus2Interactives.FloorWarps();
        var keepers = Keepers();
        void Go(long map, int cell)
        {
            if (!Dofus2Maps.Exists(map)) return;
            cell = Math.Clamp(cell, 0, 559);
            if (!Dofus2Maps.IsWalkable(map, cell)) cell = Dofus2Maps.NearestWalkable(map, cell);
            if (seen.Contains((map, cell))) return;
            var cells = Dofus2Maps.Reachable(map, cell);
            foreach (int c in cells) seen.Add((map, c));
            queue.Enqueue((map, cells));
        }

        Go(Dofus2Maps.Start.MapId, Dofus2Maps.Start.CellId);
        foreach (var (map, cell) in Dofus2Interactives.Zaaps) Go(map, Dofus2Interactives.Beside(map, cell));
        while (queue.TryDequeue(out var at))
        {
            foreach (var (cell, toMap, toCell) in floors[at.Map])
                if (at.Cells.Contains(cell)) Go(toMap, toCell);
            foreach (var (element, _, toMap, toCell) in doors[at.Map])
                if (Near(at.Cells, Dofus2Interactives.CellOf(at.Map, element))) Go(toMap, toCell);
            foreach (var door in Dofus2EstateData.DoorsOn(at.Map))
                if (Near(at.Cells, door.Cell)) Go(door.Room.Entrance, door.Room.Cell);
            foreach (var npc in Dofus2Npcs.On(at.Map))
                foreach (var (toMap, toCell) in keepers[npc.NpcId])
                    if (Near(at.Cells, npc.Cell)) Go(toMap, toCell);
            foreach (int cell in at.Cells)
                foreach (var (dx, dy) in Sides(at.Map, cell))
                    if (Across(at.Map, cell, dx, dy) is { } to) Go(to.Map, to.Cell);
        }
        return seen;
    }

    /// <summary>The characters whose talk ends somewhere else, and where.</summary>
    private static ILookup<int, (long Map, int Cell)> Keepers() =>
        Directory.GetFiles(Paths.ContentFile("dofus2/dialogs"), "*.json")
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"map\.go:(\d+):(\d+)"), (f, m) => (Npc: int.Parse(Path.GetFileNameWithoutExtension(f)), m))
            .ToLookup(k => k.Npc, k => (long.Parse(k.m.Groups[1].Value), int.Parse(k.m.Groups[2].Value)));

    /// <summary>The client walks as near an element as it can; farther than this it is another room.</summary>
    private static bool Near(HashSet<int> cells, int element) => element >= 0 && cells.Any(c => Dofus2Maps.Distance(c, element) <= 4);

    /// <summary>The borders a cell changes map by, as the client reads its mapChangeData.</summary>
    private static IEnumerable<(int Dx, int Dy)> Sides(long map, int cell)
    {
        int data = Dofus2Maps.Map(map)!.Cells[cell].MapChangeData;
        if (data == 0) yield break;
        if (cell % 14 == 13 && ((data & 1) != 0 || (cell % 28 == 27 && (data & 0x82) != 0))) yield return (1, 0);
        if (cell % 14 == 0 && ((data & 0x10) != 0 || (cell % 28 == 0 && (data & 0x28) != 0))) yield return (-1, 0);
        if (cell < 28 && ((data & 0x40) != 0 || (cell < 14 && (data & 0xA0) != 0))) yield return (0, -1);
        if (cell >= 532 && ((data & 4) != 0 || (cell >= 546 && (data & 0x0A) != 0))) yield return (0, 1);
    }

    /// <summary>Where the server puts whoever leaves by a border (Dofus2World.ChangeMapAsync).</summary>
    private static (long Map, int Cell)? Across(long map, int cell, int dx, int dy)
    {
        var (top, bottom, left, right) = Dofus2Maps.Neighbours(map);
        long target = dx > 0 ? right : dx < 0 ? left : dy > 0 ? bottom : top;
        int next = dx > 0 ? cell - 13 : dx < 0 ? cell + 13 : dy > 0 ? cell - 532 : cell + 532;
        if (Dofus2Edges.Of(map, target) is { } edge) return (edge.ToMap, edge.ToCell ?? next);
        if (!Dofus2Maps.Exists(target)) return null;
        if (!Dofus2Maps.IsScenery(map, target)) return (target, next);
        return (Dofus2Maps.BeyondScenery(target, dx, dy) ?? Dofus2Maps.OutdoorNextTo(map, dx, dy)) is { } real ? (real, next) : null;
    }

    private static List<long> MapsWith(Func<Dofus2Skill, bool> skill) => Dofus2Maps.AllMaps()
        .Where(m => Dofus2Interactives.On(m).Any(e => e.Skills.Any(s => Dofus2JobData.Skills.GetValueOrDefault(s.Skill) is { } known && skill(known)))).ToList();

    [Fact]
    public void Mines_workshops_and_harvests_can_be_walked_to()
    {
        if (!_client) return;
        var reached = Reached;
        void AtLeast(string what, int floor, Func<Dofus2Skill, bool> skill)
        {
            var maps = MapsWith(skill);
            int count = maps.Count(reached.Contains);
            output.WriteLine($"{what}: {count} of {maps.Count}");
            Assert.True(count >= floor, $"{what}: {count} of {maps.Count} maps can be reached, there were {floor}");
        }
        output.WriteLine($"maps: {reached.Count}");
        AtLeast("ore", 116, s => s.IsGathering && s.Job == 24);
        AtLeast("workshops", 222, s => s.IsWorkshop);
        AtLeast("harvests", 1428, s => s.IsGathering);
        Assert.True(reached.Count >= 6918, $"{reached.Count} maps can be reached");
    }

    [Fact]
    public void Every_passage_lands_on_ground_one_can_leave()
    {
        if (!_client) return;
        var own = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(
            Jondo.Unity.Launcher.Paths.ContentFile("dofus2/teleporters.json"))).RootElement;
        var doors = Dofus2Interactives.Doors();
        var bad = new List<string>();
        foreach (string kind in new[] { "warps", "floor", "edges" })
            foreach (var row in own.GetProperty(kind).EnumerateArray())
            {
                long map = row.GetProperty("map").GetInt64(), to = row.GetProperty("toMap").GetInt64();
                string name = $"{kind} {map} -> {to}";
                if (string.IsNullOrWhiteSpace(row.GetProperty("why").GetString())) bad.Add($"{name}: no why");
                if (!Dofus2Maps.Exists(map) || !Dofus2Maps.Exists(to)) bad.Add($"{name}: no such map");
                else if (kind == "warps" && doors[map].All(d => d.Element != row.GetProperty("element").GetInt32())) bad.Add($"{name}: not loaded");
                else if (kind == "floor" && Dofus2Interactives.FloorWarp(map, row.GetProperty("cell").GetInt32()) is null) bad.Add($"{name}: not loaded");
                else if (row.TryGetProperty("toCell", out var cell) && kind == "floor" && Dofus2Interactives.FloorWarp(to, cell.GetInt32()) is { } again && again.Map != to)
                    bad.Add($"{name}: arrives on another passage");
            }
        Assert.True(bad.Count == 0, string.Join("\n", bad.Take(20)) + $"\n{bad.Count}");
        Assert.Equal(own.GetProperty("edges").GetArrayLength(), Dofus2Edges.All.Count);
    }

    /// <summary>The places the doors were in doubt about: the militia, the Koliseo, two dungeons and two workshops.</summary>
    [Theory]
    [InlineData(148280, 5506048)] // the gate of Bonta's militia
    [InlineData(138013, 81788928)] // the Koliseo's hall
    [InlineData(81788928, 81788930)] // the workshop behind the hall
    [InlineData(72618499, 72222720)] // dungeon 6
    [InlineData(72619011, 38010880)] // the miners' workshop beside it
    [InlineData(88082705, 20709376)] // the farmers' workshop
    [InlineData(20709376, 96338944)] // and dungeon 48 under it
    public void A_door_leads_where_its_sign_says_and_back(long outside, long inside)
    {
        if (!_client) return;
        Assert.Contains(Dofus2Interactives.Doors()[outside], d => d.ToMap == inside);
        Assert.Contains(outside, Leads(inside));
        Assert.Contains(outside, Reached);
        Assert.Contains(inside, Reached);
    }

    private static IEnumerable<long> Leads(long map) => Dofus2Interactives.Doors()[map].Select(d => d.ToMap)
        .Concat(Dofus2Interactives.FloorWarps()[map].Select(f => f.ToMap));

    [Theory]
    [InlineData(169)]
    [InlineData(272)]
    [InlineData(300)]
    [InlineData(503)]
    [InlineData(564)]
    [InlineData(722)] // the militia's bid house
    [InlineData(1599)]
    public void A_character_of_the_world_can_be_walked_up_to(int npc)
    {
        if (!_client) return;
        var places = Dofus2Maps.AllMaps().SelectMany(m => Dofus2Npcs.On(m).Where(n => n.NpcId == npc).Select(n => (Map: m, n.Cell))).ToList();
        Assert.NotEmpty(places);
        Assert.Contains(places, p => Walked.Value.Any(c => c.Map == p.Map && Dofus2Maps.Distance(c.Cell, p.Cell) <= 2));
    }

    /// <summary>The quest that sends one to the militia is told by a character one can still get to.</summary>
    [Fact]
    public void The_militia_quest_still_has_its_character_within_reach()
    {
        if (!_client) return;
        var maps = Dofus2Maps.AllMaps().Where(m => Dofus2Npcs.On(m).Any(n => n.NpcId == 180)).ToList();
        Assert.NotEmpty(maps);
        Assert.Contains(maps, Reached.Contains);
        Assert.Contains(5506050L, Reached);
        Assert.Contains("quest.objective:448:2927", Dofus2Npcs.ActionsOf("quest.objective"));
    }

    // ----- borders ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_border_with_no_map_of_its_own_leads_to_the_real_one()
    {
        if (!_client) return;
        var edge = Dofus2Edges.All.First(e => e.Value.ToCell is null);
        var (map, neighbour) = edge.Key;
        var (top, bottom, left, _) = Dofus2Maps.Neighbours(map);
        var side = neighbour == top ? (0, -1) : neighbour == bottom ? (0, 1) : neighbour == left ? (-1, 0) : (1, 0);
        int cell = Walked.Value.Where(c => c.Map == map).Select(c => c.Cell).Order().First(c => Sides(map, c).Contains(side));
        var (seat, _) = await EstateSeat.SitAsync(map, cell);
        using (seat)
        {
            seat.Player.Dialog = 1;
            await seat.AskAsync(new ChangeMapMessage { MapId = (uint)neighbour });
            // A conversation left open on the map behind does not follow.
            Assert.Equal(0u, seat.Player.Dialog);
            Assert.Equal(edge.Value.ToMap, seat.Player.MapId);
            Assert.True(Dofus2Maps.IsWalkable(seat.Player.MapId, seat.Player.CellId));
        }
    }

    // ----- the zaapis ------------------------------------------------------------------------------------------

    [Fact]
    public void Every_zaapi_of_the_cities_can_be_used()
    {
        if (!_client) return;
        var zaapis = Dofus2Interactives.Zaapis;
        Assert.Equal(84, zaapis.Count);
        Assert.Equal([5, 39, 40], zaapis.GroupBy(z => Dofus2Interactives.AreaOf(z.Map)).Select(g => g.Count()).Order());
        Assert.All(zaapis, z =>
        {
            Assert.Contains(Dofus2Interactives.On(z.Map), e => e.Skills.Any(s => s.Skill == 157 && s.Enabled));
            Assert.Contains(z.Map, Reached);
        });
    }

    [Fact]
    public async Task A_zaapi_lists_its_own_city_and_takes_twenty_kamas()
    {
        if (!_client) return;
        var cities = Dofus2Interactives.Zaapis.GroupBy(z => Dofus2Interactives.AreaOf(z.Map)).Where(g => g.Count() > 30).ToList();
        Assert.Equal(2, cities.Count);
        foreach (var city in cities)
        {
            var (from, to) = (city.First(), city.Last());
            long elsewhere = cities.Single(c => c.Key != city.Key).First().Map;
            var (seat, _) = await EstateSeat.SitAsync(from.Map, Dofus2Interactives.Beside(from.Map, from.Cell), 50);
            using (seat)
            {
                var element = Dofus2Interactives.On(from.Map).First(e => e.Skills.Any(s => s.Skill == 157));
                int index = element.Skills.ToList().FindIndex(s => s.Skill == 157);
                var use = new InteractiveUseRequestMessage { ElemId = (uint)element.Id, SkillInstanceUid = Dofus2Interactives.SkillUid(element.Id, index) };
                var list = (await seat.AskAsync(use)).One<TeleportDestinationsListMessage>();
                Assert.Equal(1, (int)list.TeleporterType);
                Assert.Equal(city.Select(z => (uint)z.Map).Where(m => m != from.Map).Order(), list.MapIds.Order());
                Assert.All(list.Costs, c => Assert.Equal(20u, c));

                await seat.AskAsync(new TeleportRequestMessage { TeleporterType = 1, MapId = (uint)elsewhere });
                Assert.Equal(from.Map, seat.Player.MapId);
                await seat.AskAsync(new TeleportRequestMessage { TeleporterType = 1, MapId = (uint)to.Map });
                Assert.Equal(to.Map, seat.Player.MapId);
                Assert.Equal(30, seat.Player.Progress.Kamas);
            }
        }
    }

    // ----- the dopeul masters ----------------------------------------------------------------------------------

    private static readonly int[] Masters = [433, 434, 435, 436, 437, 438, 439, 440, 441, 442, 443, 672, 1414, 1425, 1594];

    [Fact]
    public void Every_class_temple_can_be_entered_and_its_master_has_a_dopeul_to_fight()
    {
        if (!_client) return;
        Assert.Equal(Masters.Length, Dofus2Dopeuls.All.Count);
        foreach (int master in Masters)
        {
            var places = Dofus2Maps.AllMaps().Where(m => Dofus2Npcs.On(m).Any(n => n.NpcId == master)).ToList();
            Assert.True(places.Any(Reached.Contains), $"nobody can walk up to {master}");
        }
        Assert.All(Dofus2Dopeuls.All, m => Assert.Equal(10, Dofus2Monsters.Kind(m)!.Grades.Count));
    }

    [Fact]
    public async Task A_dopeul_is_fought_once_a_day_and_pays_in_doploons()
    {
        if (!_client) return;
        const int master = 434, quest = 460, dopeul = 167, doploon = 13052;
        long map = Dofus2Maps.AllMaps().First(m => Dofus2Npcs.On(m).Any(n => n.NpcId == master) && Reached.Contains(m));
        var npc = Dofus2Npcs.On(map).First(n => n.NpcId == master);
        var (seat, _) = await EstateSeat.SitAsync(map, Dofus2Interactives.Beside(map, npc.Cell));
        Forget(seat.Id);
        using (seat)
            try
            {
                Task<List<NetworkMessage>> Talk() => seat.AskAsync(
                    new NpcGenericActionRequestMessage { NpcId = npc.ActorId, NpcActionId = 3, NpcMapId = (int)map });
                Task<List<NetworkMessage>> Reply(uint id) => seat.AskAsync(new NpcDialogReplyMessage { ReplyId = id });

                // The round of all the temples is asked for: a quest with a dopeul to beat at each.
                await Talk();
                Assert.Equal(11313u, (uint)(await Reply(12503)).One<NpcDialogQuestionMessage>().MessageIdValue);
                await Reply(12502);
                Assert.Equal(Dofus2Dopeuls.All.Count, Dofus2Quests.ObjectivesOf(seat.Player, Dofus2Dopeuls.Round).Count);
                Assert.All(Dofus2Dopeuls.All, m => Assert.Single(Dofus2Quests.DefeatsOf(seat.Player, Dofus2Dopeuls.Round, m)));

                await Talk();
                Assert.Equal(11314u, (uint)(await Reply(12544)).One<NpcDialogQuestionMessage>().MessageIdValue);
                await Reply(12501);
                var fight = seat.Player.Fight;
                Assert.NotNull(fight);
                await seat.AskAsync(new GameContextReadyMessage { MapId = (uint)map });
                await fight!.WinAsync(seat.Player);
                for (int i = 0; i < 100 && seat.Player.Fight is not null; i++) await Task.Delay(100);
                Assert.Null(seat.Player.Fight);
                for (int i = 0; i < 50 && (Held(seat, doploon) == 0 || Dofus2Quests.DefeatsOf(seat.Player, Dofus2Dopeuls.Round, dopeul).Count > 0); i++) await Task.Delay(100);
                output.WriteLine($"doploons: {Held(seat, doploon)}, kamas: {seat.Player.Progress.Kamas}");
                Assert.True(Held(seat, doploon) > 0);
                Assert.Empty(Dofus2Quests.ObjectivesOf(seat.Player, quest));
                Assert.Empty(Dofus2Quests.DefeatsOf(seat.Player, Dofus2Dopeuls.Round, dopeul));

                // Tired: it says for how many hours, and does not fight.
                await seat.GoAsync(map, Dofus2Interactives.Beside(map, npc.Cell));
                await Talk();
                var tired = (await Reply(12544)).One<NpcDialogQuestionMessage>();
                Assert.Equal(11315u, (uint)tired.MessageIdValue);
                Assert.InRange(int.Parse(Assert.Single(tired.DialogParams)), 1, 24);
                await Dofus2Dopeuls.FightAsync(seat.Player, quest, dopeul);
                Assert.Null(seat.Player.Fight);

                // It is remembered, and a day later the dopeul is fit and the same quest starts again.
                Dofus2Dopeuls.Reload();
                Assert.False(Dofus2Dopeuls.Rested(seat.Player, dopeul));
                Sql("UPDATE Dofus2Dopeuls SET Fought = Fought - 86400 WHERE CharacterId = $1 AND Monster > 0;", seat.Id);
                Dofus2Dopeuls.Reload();
                Assert.True(Dofus2Dopeuls.Rested(seat.Player, dopeul));
                await Dofus2Dopeuls.FightAsync(seat.Player, quest, dopeul);
                Assert.NotNull(seat.Player.Fight);
                Assert.NotEmpty(Dofus2Quests.ObjectivesOf(seat.Player, quest));
                await seat.Player.Fight!.WinAsync(seat.Player);
                for (int i = 0; i < 100 && seat.Player.Fight is not null; i++) await Task.Delay(100);

                // The last dopeul of the round ends its quest, which pays by the character's level.
                foreach (int other in Dofus2Dopeuls.All.Skip(1).Where(m => m != dopeul))
                    foreach (int objective in Dofus2Quests.DefeatsOf(seat.Player, Dofus2Dopeuls.Round, other))
                        await Dofus2Quests.ValidateObjectiveAsync(seat.Player, Dofus2Dopeuls.Round, objective);
                Assert.True(Dofus2Quests.IsActive(seat.Player, Dofus2Dopeuls.Round));
                int before = Held(seat, doploon);
                foreach (int objective in Dofus2Quests.ObjectivesOf(seat.Player, Dofus2Dopeuls.Round))
                    await Dofus2Quests.ValidateObjectiveAsync(seat.Player, Dofus2Dopeuls.Round, objective);
                Assert.True(Dofus2Quests.IsFinished(seat.Player, Dofus2Dopeuls.Round));
                Assert.True(Held(seat, doploon) > before);
            }
            finally
            {
                Forget(seat.Id);
            }
    }

    [Theory]
    [InlineData("2011-12-20T05:59:59Z", "2011-12-20T06:00:00Z")]
    [InlineData("2011-12-20T06:00:00Z", "2011-12-21T06:00:00Z")]
    [InlineData("2011-12-20T23:30:00Z", "2011-12-21T06:00:00Z")]
    public void Dopeuls_are_fit_again_at_seven_in_the_morning_of_paris(string fought, string fit) =>
        Assert.Equal(DateTimeOffset.Parse(fit).ToUnixTimeSeconds(), Dofus2Dopeuls.FitAt(DateTimeOffset.Parse(fought).ToUnixTimeSeconds()));

    [Fact]
    public async Task A_master_gives_the_characteristic_points_back_for_a_doploon()
    {
        if (!_client) return;
        const int master = 434, doploon = 13052;
        long map = Dofus2Maps.AllMaps().First(m => Dofus2Npcs.On(m).Any(n => n.NpcId == master) && Reached.Contains(m));
        var npc = Dofus2Npcs.On(map).First(n => n.NpcId == master);
        var (seat, _) = await EstateSeat.SitAsync(map, Dofus2Interactives.Beside(map, npc.Cell));
        using (seat)
        {
            var progress = seat.Player.Progress;
            foreach (int stat in Dofus2Spells.StatFields.Keys) Dofus2World.StatRef(progress, stat) = 0;
            (progress.Strength, progress.Wisdom, progress.StatsPoints) = (150, 101, 3);
            int paid = Dofus2StatReset.CostOf(seat.Player.Character.Breed, 10, 101, 150);
            Assert.True(paid >= 49);

            async Task Say(params uint[] replies)
            {
                await seat.AskAsync(new NpcGenericActionRequestMessage { NpcId = npc.ActorId, NpcActionId = 3, NpcMapId = (int)map });
                foreach (uint id in replies) await seat.AskAsync(new NpcDialogReplyMessage { ReplyId = id });
            }

            // Without a doploon nothing is given back.
            await Say(12541, 12540, 12539, 12538);
            Assert.Equal((150, 101, 3), (progress.Strength, progress.Wisdom, progress.StatsPoints));

            // The second power only undoes what is above 101.
            await Dofus2Inventory.GiveAsync(seat.Player, doploon, 2);
            await Say(12541, 12540, 12539, 12538);
            Assert.Equal((101, 101, 3 + paid), (progress.Strength, progress.Wisdom, progress.StatsPoints));
            Assert.Equal(1, Held(seat, doploon));

            // The first one takes everything back to a newcomer's, and the scrolls can be read again.
            var extras = Dofus2CharacterExtras.Of(seat.Player.Character.Id);
            extras.Scrolled[607] = 100;
            await Say(12541, 12537, 12536, 12535);
            Assert.Equal((0, 0, 5 * (seat.Player.Level - 1)), (progress.Strength, progress.Wisdom, progress.StatsPoints));
            Assert.False(extras.Scrolled.ContainsKey(607));
            Assert.Equal(0, Held(seat, doploon));
        }
    }

    [Fact]
    public async Task The_keeper_of_the_evil_forest_lets_in_for_a_nail_or_once_for_the_trial()
    {
        if (!_client) return;
        const int keeper = 88, nail = 382;
        const long street = 133133, forest = 53086733;
        var npc = Dofus2Npcs.On(street).First(n => n.NpcId == keeper);
        int beside = Dofus2Interactives.Beside(street, npc.Cell);
        var (seat, _) = await EstateSeat.SitAsync(street, beside);
        Forget(seat.Id);
        using (seat)
            try
            {
                async Task Say(params uint[] replies)
                {
                    await seat.AskAsync(new NpcGenericActionRequestMessage { NpcId = npc.ActorId, NpcActionId = 3, NpcMapId = (int)street });
                    foreach (uint id in replies) await seat.AskAsync(new NpcDialogReplyMessage { ReplyId = id });
                }

                await Say(195, 196, 197, 167);
                Assert.Equal(street, seat.Player.MapId);
                await Dofus2Inventory.GiveAsync(seat.Player, nail, 1);
                await Say(195, 196, 197, 167);
                Assert.Equal(forest, seat.Player.MapId);
                Assert.Equal(0, Held(seat, nail));

                await Dofus2Dopeuls.TrialAsync(seat.Player);
                var fight = seat.Player.Fight;
                Assert.NotNull(fight);
                await seat.AskAsync(new GameContextReadyMessage { MapId = (uint)forest });
                await fight!.WinAsync(seat.Player);
                for (int i = 0; i < 100 && seat.Player.Fight is not null; i++) await Task.Delay(100);
                Assert.True(Dofus2Dopeuls.Beaten(seat.Player, Dofus2Dopeuls.Evil));

                await seat.GoAsync(street, beside);
                await Say(195, 2392, 2393);
                Assert.Equal(forest, seat.Player.MapId);
                Assert.False(Dofus2Dopeuls.Beaten(seat.Player, Dofus2Dopeuls.Evil));
            }
            finally
            {
                Forget(seat.Id);
            }
    }

    private static int Held(EstateSeat seat, int gid) => seat.Player.Inventory.ToList().Where(i => i.Gid == gid).Sum(i => i.Quantity);

    private static void Sql(string sql, params object[] values) => Dofus2EstateDb.Run(sql, values);

    private static void Forget(long id)
    {
        foreach (string table in new[] { "Dofus2Dopeuls", "Dofus2Quests" })
            try { Sql($"DELETE FROM {table} WHERE CharacterId = $1;", id); }
            catch (Microsoft.Data.Sqlite.SqliteException) { } // Not made yet.
        Dofus2Dopeuls.Reload();
    }

    [Fact]
    public async Task The_temple_merchant_sells_scrolls_for_doploons()
    {
        if (!EstateSeat.OpenData()) return;
        const int merchant = 1516, doploon = 13052, smallScroll = 798;
        const long fecaTemple = 17043458;
        var npc = Assert.Single(Dofus2Npcs.On(fecaTemple), n => n.NpcId == merchant);
        Assert.True(Dofus2Maps.IsWalkable(fecaTemple, npc.Cell));
        using var seat = (await EstateSeat.SitAsync(fecaTemple, Dofus2Interactives.Beside(fecaTemple, npc.Cell))).Seat;
        await Dofus2Inventory.GiveAsync(seat.Player, doploon, 50);
        await seat.ReadAsync();
        var shop = (await seat.AskAsync(new NpcGenericActionRequestMessage
        {
            NpcId = npc.ActorId, NpcActionId = Dofus2Shops.BuySellAction, NpcMapId = (int)fecaTemple,
        })).One<ExchangeStartOkNpcShopMessage>();
        Assert.Equal((uint)doploon, shop.TokenId);
        Assert.Equal(20u, shop.ObjectsInfos.Single(o => o.ObjectGID == smallScroll).ObjectPrice);

        long kamas = seat.Player.Progress.Kamas;
        await Dofus2Shops.BuyAsync(seat.Player, smallScroll, 2);
        await Dofus2Shops.BuyAsync(seat.Player, smallScroll, 1);
        int Count(int gid) => seat.Player.Inventory.Where(i => i.Gid == gid).Sum(i => i.Quantity);
        Assert.Equal((10, 2, kamas), (Count(doploon), Count(smallScroll), seat.Player.Progress.Kamas));
    }

    [Theory]
    [InlineData(239, 134660, 8)]
    [InlineData(564, 791, 3)]
    public async Task The_hunter_teachers_sell_the_hunting_weapons(int teacher, long map, int weapons)
    {
        if (!EstateSeat.OpenData()) return;
        const int knife = 1934, hammer = 1940;
        var npc = Assert.Single(Dofus2Npcs.On(map), n => n.NpcId == teacher);
        using var seat = (await EstateSeat.SitAsync(map, Dofus2Interactives.Beside(map, npc.Cell))).Seat;
        var shop = (await seat.AskAsync(new NpcGenericActionRequestMessage
        {
            NpcId = npc.ActorId, NpcActionId = Dofus2Shops.BuySellAction, NpcMapId = (int)map,
        })).One<ExchangeStartOkNpcShopMessage>();
        var prices = shop.ObjectsInfos.ToDictionary(o => o.ObjectGID, o => o.ObjectPrice);
        Assert.Equal((weapons, 1u, 20000u, 0u), (prices.Count, prices[knife], prices[hammer], shop.TokenId));
    }
}
