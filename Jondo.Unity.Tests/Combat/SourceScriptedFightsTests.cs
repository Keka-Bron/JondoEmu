using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// The Source's written fights (content/fights/npc_fights.json): a monster standing off the
    /// board's ground («offBoard», tested on made-up rows: Zuhul's own rows no longer need it on
    /// their real board, where his and the Dard's cells are ground), Zuhul's board, Tiama's
    /// sisters fought until Utu alone stands («endsWhenOnly»), the altar's reinforcements
    /// (ZuhulAltar), and the rows a world without the island leaves out.
    /// </summary>
    [Collection("MapManager")]
    public sealed class SourceScriptedFightsTests
    {
        private static Fighter Monster(long id, int template, int cell)
            => new() { Id = id, TeamId = 1, CellId = cell, MaxHP = 500, CurrentHP = 500, Level = 40,
                       IsMonster = true, MonsterId = template };

        private static Fighter Player(int cell)
            => new() { Id = 1, TeamId = 0, CellId = cell, MaxHP = 1000, CurrentHP = 1000, Level = 60 };

        [Fact]
        public void A_row_reads_its_off_board_monsters_and_its_last_ones_standing()
        {
            using var row = JsonDocument.Parse("""
                { "npc": 1, "reply": 2, "endsWhenOnly": [ 8403, 0 ],
                  "monsters": [ { "monster": 8427, "grade": 0, "cell": 153, "offBoard": true },
                                { "monster": 8431, "grade": 0, "cell": 126 } ] }
                """);
            var fight = NpcFights.Parse(row.RootElement);
            Assert.Equal(new[] { true, false }, fight.MonstersOffBoard);
            var start = Assert.IsType<NpcFights.StartCells>(fight.Start);
            Assert.True(start.OffBoard(0));
            Assert.False(start.OffBoard(1));
            Assert.False(start.OffBoard(2));
            Assert.Equal(new[] { 8403 }, fight.Rules.EndsWhenOnly);

            using var plain = JsonDocument.Parse("""{ "npc": 1, "reply": 2, "monsters": [ { "monster": 8427, "grade": 0 } ] }""");
            var old = NpcFights.Parse(plain.RootElement);
            Assert.Equal(new[] { false }, old.MonstersOffBoard);
            Assert.Same(FightInstance.QuestRules.None, old.Rules);
        }

        [Fact]
        public void An_off_board_monster_stands_on_its_cell_and_takes_no_placement_cell()
        {
            var fight = new FightInstance(1, 1);
            fight.SetPlacementCells(new[] { 300, 301 }, new[] { 400, 401 });
            var player = Player(300);
            fight.AddPlayer(player);
            var zuhul = Monster(-1, 8427, 400);
            var dard = Monster(-2, 8431, 401);
            fight.AddMonster(zuhul);
            fight.AddMonster(dard);

            // 153 and 126 are off the ground: a plain start cell there would be left to the board.
            var walkable = new HashSet<int> { 300, 301, 400, 401 };
            FightHandler.PinStartCells(fight, player, new List<Fighter>(), new[] { zuhul, dard },
                new NpcFights.StartCells(0, new List<int>(), new[] { 153, 126 }, new[] { true, true }), walkable);

            Assert.Equal(153, zuhul.CellId);
            Assert.Equal(126, dard.CellId);
            Assert.DoesNotContain(153, fight.RedPlacementCells);
            Assert.DoesNotContain(126, fight.RedPlacementCells);
            Assert.DoesNotContain(153, fight.BluePlacementCells);
            Assert.Equal(new[] { 400, 401 }, fight.RedPlacementCells);

            // Without the flag the same cell is not stood on, and a taken one is left to the board.
            var other = Monster(-3, 8427, 400);
            var fight2 = new FightInstance(2, 1);
            fight2.SetPlacementCells(new[] { 300 }, new[] { 400 });
            fight2.AddPlayer(Player(300));
            fight2.AddMonster(other);
            fight2.Azul[0].CellId = 153;
            other.CellId = 400;
            FightHandler.PinStartCells(fight2, fight2.Azul[0], new List<Fighter>(), new[] { other },
                new NpcFights.StartCells(0, new List<int>(), new[] { 153 }, new[] { true }), walkable);
            Assert.Equal(400, other.CellId);
            FightHandler.PinStartCells(fight2, fight2.Azul[0], new List<Fighter>(), new[] { other },
                new NpcFights.StartCells(0, new List<int>(), new[] { 126 }), walkable);
            Assert.Equal(400, other.CellId);
        }

        [Fact]
        public void The_sisters_fight_is_won_once_only_utu_stands()
        {
            var fight = new FightInstance(1, 1);
            var player = Player(300);
            fight.AddPlayer(player);
            var sisters = new[] { 8402, 8403, 8404, 8405, 8406 }.Select((m, i) => Monster(-1 - i, m, 400 + i)).ToList();
            foreach (var sister in sisters) fight.AddOpponent(sister);
            using var row = JsonDocument.Parse("""{ "endsWhenOnly": [ 8403 ] }""");
            FightHandler.ApplyRules(fight, player, NpcFights.RulesOf(row.RootElement), _ => 0);

            Assert.False(fight.EnemiesAllHoldTheWinState());
            foreach (var sister in sisters.Where(s => s.MonsterId != 8403 && s.MonsterId != 8406)) sister.CurrentHP = 0;
            Assert.False(fight.EnemiesAllHoldTheWinState());
            sisters.Single(s => s.MonsterId == 8406).CurrentHP = 0;
            Assert.True(fight.OnlyTheLastOnesStand());
            Assert.True(fight.EnemiesAllHoldTheWinState());

            // A summon of the others does not keep the fight going; nobody standing is no win by it.
            var summon = Monster(-9, 8404, 420);
            summon.Invocador = -3;
            fight.AddOpponent(summon);
            Assert.True(fight.OnlyTheLastOnesStand());
            sisters.Single(s => s.MonsterId == 8403).CurrentHP = 0;
            Assert.False(fight.OnlyTheLastOnesStand());
        }

        private static TravelData.Choice Reinforcements()
            => new(ZuhulAltar.Choice, 1197620, new[]
            {
                new TravelData.ChoiceOption(688, 1227521, 65, ZuhulAltar.AlterationReward, "907"),
                new TravelData.ChoiceOption(689, 1227522, 60, ZuhulAltar.AlterationReward, "908"),
                new TravelData.ChoiceOption(690, 1227523, 61, ZuhulAltar.AlterationReward, "909"),
                new TravelData.ChoiceOption(691, 1227524, 62, ZuhulAltar.AlterationReward, "910"),
                new TravelData.ChoiceOption(692, 1227525, 63, ZuhulAltar.AlterationReward, "911"),
                new TravelData.ChoiceOption(693, 1227526, 64, ZuhulAltar.AlterationReward, "912"),
            }, -1);

        [Fact]
        public void The_altar_reads_the_reinforcements_picked()
        {
            var choice = Reinforcements();
            Assert.Equal(new[] { 907, 909 }, ZuhulAltar.Chosen(choice, new ChoiceSelectedByIdRequest(112, new[] { 688, 690, 999 })));
            Assert.Empty(ZuhulAltar.Chosen(choice, new ChoiceSelectedByIdRequest(112, new int[0]))!);
            Assert.Null(ZuhulAltar.Chosen(choice, new ChoiceSelectedByIdRequest(28, new[] { 688 })));
            Assert.Equal(new[] { 908 }, ZuhulAltar.Chosen(choice, new ChoiceSelectedRequest(1)));
            Assert.Null(ZuhulAltar.Chosen(choice, new ChoiceSelectedRequest(6)));
        }

        [Fact]
        public void A_reinforcement_needs_its_revancha_and_the_launch_spends_it()
        {
            var bag = new Dictionary<int, int> { [34630] = 1, [34632] = 2 };
            int Held(int item) => bag.GetValueOrDefault(item);

            // Turquesa and Púrpura chosen, Esmeralda borne: Púrpura has no Revancha, Esmeralda is dropped.
            var (gain, lose) = ZuhulAltar.Settle(new[] { 907, 908 }, new[] { 909 }, Held);
            Assert.Equal(new[] { 907 }, gain);
            Assert.Equal(new[] { 909 }, lose);
            var (same, none) = ZuhulAltar.Settle(new[] { 907 }, new[] { 907 }, Held);
            Assert.Empty(same);
            Assert.Empty(none);

            var (spend, drop) = ZuhulAltar.AtLaunch(new[] { 907, 909, 912 }, Held);
            Assert.Equal(new[] { 34630, 34632 }, spend);
            Assert.Equal(new[] { 912 }, drop);
            Assert.Equal(6, ZuhulAltar.RevanchaOf.Count);
            Assert.Equal(Enumerable.Range(34630, 6), ZuhulAltar.RevanchaOf.OrderBy(p => p.Key).Select(p => p.Value));
        }

        [Fact]
        public void A_row_naming_what_the_world_lacks_says_what()
        {
            using var row = JsonDocument.Parse("""
                { "npc": 8035, "map": 243013126, "reply": 94414,
                  "monsters": [ { "monster": 8427, "grade": 0 } ], "allies": [ { "monster": 8435, "grade": 0 } ],
                  "then": { "npc": 8035, "map": 243013126, "monsters": [ { "monster": 8431, "grade": 0 } ] } }
                """);
            var fight = NpcFights.Parse(row.RootElement);
            var world = new NpcFights.WorldIds(new HashSet<long> { 8427 }, new HashSet<long> { 1 }, new HashSet<long> { 243013126 });
            Assert.Equal("npc 8035, monster 8435, npc 8035, monster 8431", world.Lacks(fight));
            var unread = new NpcFights.WorldIds(new HashSet<long>(), new HashSet<long>(), new HashSet<long>());
            Assert.Null(unread.Lacks(fight));
        }

        /// <summary>Whether the running world is one with the island: the summit of Zuhul's terrace is on its map.</summary>
        private static bool SourceWorld()
        {
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM MapPositions WHERE MapId = 243139584;";
            return (long)command.ExecuteScalar()! > 0;
        }

        private static JsonElement RawRow(int npc, long map, long reply)
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile(NpcFights.AuthoredFile)));
            return doc.RootElement.GetProperty("fights").EnumerateArray()
                .Single(r => Id(r, "npc") == npc && Id(r, "map") == map && Id(r, "reply") == reply)
                .Clone();
        }

        private static long Id(JsonElement row, string name)
            => row.TryGetProperty(name, out var value) && value.TryGetInt64(out long id) ? id : 0;

        /// <summary>
        /// Each of the Source's rows has its shape on any world, is fought on a world with the island
        /// (3.8) and is left out, said in the log, on one without it (3.6).
        /// </summary>
        [Theory]
        [InlineData(8035, 243013126L, 94414L)]
        [InlineData(8035, 243014150L, 83637L)]
        [InlineData(8035, 243015174L, 83638L)]
        [InlineData(8035, 243016198L, 83639L)]
        [InlineData(8035, 243017222L, 94411L)]
        [InlineData(8093, 243139584L, 94296L)]
        [InlineData(8036, 243540992L, 94263L)]
        [InlineData(8134, 245367297L, 94699L)]
        [InlineData(8134, 245367302L, 94813L)]
        [InlineData(8044, 245104644L, 83644L)]
        [InlineData(8044, 245104644L, 83647L)]
        [InlineData(8044, 245104644L, 83650L)]
        [InlineData(8084, 189792771L, 83880L)]
        public void A_source_fight_is_fought_where_the_island_is_and_left_out_elsewhere(int npc, long map, long reply)
        {
            var shape = NpcFights.Parse(RawRow(npc, map, reply));
            Assert.NotEmpty(shape.Monsters);
            Assert.All(shape.Monsters.Concat(shape.Allies).Concat(shape.Waves.SelectMany(w => w.Monsters)),
                m => Assert.True(m.Monster > 0 && m.Grade >= 0));
            Assert.All(shape.MonsterCells.Where((c, i) => shape.MonstersOffBoard.ElementAtOrDefault(i)),
                c => Assert.True(Jondo.Unity.World.Maps.MapGeometry.IsValid(c)));

            bool island = SourceWorld();
            bool fought = NpcFights.Loaded.Any(f => f.NpcId == npc && f.MapId == map && f.Reply == reply);
            bool leftOut = NpcFights.LeftOut.Any(l => l.Fight.NpcId == npc && l.Fight.MapId == map && l.Fight.Reply == reply);
            Assert.Equal(island, fought);
            Assert.Equal(!island, leftOut);
            if (island)
            {
                // Each monster at a grade it has (0-based), the incarnation at one too (1-based).
                foreach (var (monster, grade) in shape.Monsters.Concat(shape.Allies).Concat(shape.Waves.SelectMany(w => w.Monsters)))
                    Assert.InRange(grade, 0, GradesOf(monster) - 1);
                if (shape.Incarnates != 0) Assert.InRange(shape.IncarnationGrade, 1, GradesOf(shape.Incarnates));
            }
        }

        /// <summary>
        /// Zuhul's fights, the five terraces' and the summit's, are fought on «Zuhul's Terrace»
        /// (243013122), not on the generic fight board the island would otherwise fall to: the only
        /// map of the terraces' and the summit's subareas (1164, 1165) with no position and the
        /// arena flags, named as their maps are, in the summit's subarea. The terraces' and the
        /// summit's hidden maps used before (243019270, 243015170) are no arenas (flags 67230864)
        /// and lacked the Dard's posts and body cells: the fight showed a roleplay-looking map with
        /// the Dard on a red cell off the platform. Where the island is, the board is an arena
        /// named as the map the fight starts on, and Zuhul's cell (166, the one cell the board
        /// flags for the monsters) and the Dard's three posts (126, 518, 545) are its ground.
        /// </summary>
        [Theory]
        [InlineData(8035, 243013126L, 94414L)]
        [InlineData(8035, 243014150L, 83637L)]
        [InlineData(8035, 243015174L, 83638L)]
        [InlineData(8035, 243016198L, 83639L)]
        [InlineData(8035, 243017222L, 94411L)]
        [InlineData(8035, 243017222L, 94578L)]
        [InlineData(8093, 243139584L, 94296L)]
        public void Zuhul_is_fought_on_his_subarea_s_own_board(int npc, long map, long reply)
        {
            const long board = 243013122;
            var shape = NpcFights.Parse(RawRow(npc, map, reply));
            Assert.Equal(board, shape.ArenaMapId);
            Assert.Equal(166, shape.MonsterCells[0]);
            Assert.DoesNotContain(true, shape.MonstersOffBoard);
            if (!SourceWorld()) return;
            Assert.Equal(1165, DatabaseManager.SubAreaOfMap(board));
            if (!MapManager.WalkableCells.ContainsKey(board)) MapManager.Initialize();
            Assert.True(MapManager.IsArena(board));
            Assert.Equal(MapManager.GetMapInfo(map)!.Name, MapManager.GetMapInfo(board)!.Name);
            var ground = MapManager.GetFightWalkable(board) ?? new HashSet<int>();
            Assert.All(new[] { 166, 126, 518, 545 }, c => Assert.Contains(c, ground));
        }

        /// <summary>How many grades the running world gives a monster.</summary>
        private static int GradesOf(int monster)
        {
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT Grades FROM Monsters WHERE Id = $id;";
            command.Parameters.AddWithValue("$id", monster);
            using var doc = JsonDocument.Parse((string)command.ExecuteScalar()!);
            var grades = doc.RootElement.ValueKind == JsonValueKind.Object ? doc.RootElement.GetProperty("Array") : doc.RootElement;
            return grades.GetArrayLength();
        }

        /// <summary>The reinforcements' spells are read where the world has them, and left out where it does not.</summary>
        [Fact]
        public void The_reinforcement_spells_follow_the_world()
        {
            bool island = SourceWorld();
            AlterationSpells.Reload();
            for (int i = 0; i < 6; i++)
                Assert.Equal(island ? new[] { 33093 + i } : new int[0], AlterationSpells.Of(907 + i).ToArray());
            Assert.Equal(new[] { 6550 }, AlterationSpells.Of(92).ToArray());
        }

        /// <summary>The altar stands only in a world that has the summit, its element and the choice.</summary>
        [Fact]
        public void The_altar_stands_only_on_the_island()
        {
            Interactives.Initialize();
            Assert.Equal(SourceWorld(), ZuhulAltar.Stands());
            Assert.Equal(SourceWorld(), ZuhulAltar.Is(ZuhulAltar.Map, ZuhulAltar.Element));
            Assert.False(ZuhulAltar.Is(ZuhulAltar.Map, 543041));
        }

        /// <summary>
        /// The altar's choice is answered only while it is open for the character, and only by its own
        /// choice: an answer to another (the ankla's, a fight's) goes on to its owner.
        /// </summary>
        [Fact]
        public async System.Threading.Tasks.Task The_altar_answers_only_the_choice_it_opened()
        {
            Interactives.Initialize();
            ZuhulAltarHandler.Clear();
            var session = Jondo.Unity.Server.Network.GameSession.SinSocket();
            session.State.CharacterId = 77;
            Assert.False(await ZuhulAltarHandler.AnswerAsync(session, new ChoiceSelectedByIdRequest(ZuhulAltar.Choice, new[] { 688 })));
            Assert.False(await ZuhulAltarHandler.OnUsedAsync(session, ZuhulAltar.Map, 543041));
            Assert.False(ZuhulAltarHandler.IsOffered(77));
            if (!ZuhulAltar.Stands()) return;

            Assert.True(await ZuhulAltarHandler.OnUsedAsync(session, ZuhulAltar.Map, ZuhulAltar.Element));
            Assert.True(ZuhulAltarHandler.IsOffered(77));
            Assert.False(await ZuhulAltarHandler.AnswerAsync(session, new ChoiceSelectedByIdRequest(28, new[] { 1 })));
            Assert.True(ZuhulAltarHandler.IsOffered(77));
            ZuhulAltarHandler.Cancel(session);
            Assert.False(ZuhulAltarHandler.IsOffered(77));
        }
    }
}
