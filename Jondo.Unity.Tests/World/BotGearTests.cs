using System.Linq;
using Jondo.Unity.World.Fights;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Bots;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// The simulated players' equipment: what the planner puts on a bot of each level and element,
    /// and the ways to the marketplace counters and workshops they buy, sell and craft at.
    /// </summary>
    [Collection("MapManager")]
    public class BotGearTests
    {
        private static void World()
        {
            if (MapManager.GetMapInfo(CharacterCreationHandler.StartingMap) == null) MapManager.Initialize();
            if (Interactives.Waypoints.Count == 0) Interactives.Initialize();
            Workshops.Initialize();
            Marketplaces.Initialize();
            TeleportManager.Initialize();
            InteractiveRegistry.Initialize();
            if (RecipeManager.Count == 0) RecipeManager.Initialize();
        }

        private static Outfitter.Piece Piece(int gid, int type, int level, params (int Effect, int Value)[] lines)
            => new(gid, type, level, 0, false, 0,
                   lines.Select(l => new Forgemagic.TemplateLine(l.Effect, l.Value, l.Value, l.Value)).ToList());

        [Fact]
        public void A_bot_wears_its_elements_pieces_of_its_level_and_two_different_rings()
        {
            Outfitter.Declare(118, 10);      // strength
            Outfitter.Declare(126, 15);      // intelligence
            Outfitter.Declare(125, 11);      // vitality
            Outfitter.Declare(111, 1);       // AP
            var pool = new[]
            {
                Piece(900001, 1, 20, (118, 30)),
                Piece(900002, 1, 20, (126, 40)),
                Piece(900003, 1, 60, (118, 80)),
                Piece(900004, 9, 20, (118, 10)),
                Piece(900005, 9, 20, (118, 12)),
                Piece(900006, 9, 20, (125, 20)),
                Piece(900007, 16, 30, (111, 1)),
            };

            var plan = Outfitter.Best(40, Outfitter.Element.Strength, pool);

            Assert.Equal(900001, plan.Slots[Outfitter.Amulet].Gid);
            Assert.Equal(new[] { 900004, 900005 }, new[] { plan.Slots[Outfitter.LeftRing].Gid, plan.Slots[Outfitter.RightRing].Gid }.OrderBy(g => g));
            Assert.Equal(900007, plan.Slots[Outfitter.Hat].Gid);
            Assert.Equal(900002, Outfitter.Best(40, Outfitter.Element.Intelligence, pool).Slots[Outfitter.Amulet].Gid);
        }

        [Fact]
        public void Dungeon_costumes_vary_by_identity_and_keep_equipment_legal_and_effective()
        {
            Outfitter.Declare(118, 10);
            Outfitter.Declare(125, 11);
            var pieces = new[]
            {
                Piece(910001, 16, 50, (118, 50)), Piece(910002, 16, 50, (118, 48)),
                Piece(910003, 16, 49, (118, 47)), Piece(910004, 16, 48, (118, 46)),
                Piece(910005, 17, 50, (118, 42)), Piece(910006, 17, 49, (118, 40)),
                Piece(910007, 17, 48, (118, 38)), Piece(910008, 17, 47, (118, 36)),
                Piece(910009, 1, 50, (118, 30)), Piece(910010, 10, 50, (125, 20)),
                Piece(910011, 11, 50, (125, 20)), Piece(910012, 10, 50, (125, 19)),
                Piece(910013, 11, 50, (125, 19))
            };
            var best = Outfitter.Best(50, Outfitter.Element.Strength, pieces);
            var looks = Enumerable.Range(1, 24)
                .Select(seed => Outfitter.Diverse(50, Outfitter.Element.Strength, pieces, seed)).ToArray();
            Assert.True(looks.Select(p => p.Slots[Outfitter.Hat].Gid).Distinct().Count() >= 3);
            Assert.True(looks.Select(p => p.Slots[Outfitter.Cloak].Gid).Distinct().Count() >= 3);
            // Boots and belt are not drawn on the character: they stay the strongest ones.
            Assert.All(looks, plan => Assert.Equal(best.Slots[Outfitter.Belt].Gid, plan.Slots[Outfitter.Belt].Gid));
            Assert.All(looks, plan => Assert.Equal(best.Slots[Outfitter.Boots].Gid, plan.Slots[Outfitter.Boots].Gid));
            Assert.All(looks, plan =>
            {
                Assert.True(plan.Score >= best.Score * 0.78);
                Assert.All(plan.Slots, slot =>
                {
                    Assert.True(slot.Value.Level <= 50);
                    Assert.Contains(slot.Key, Outfitter.SlotsOf(slot.Value.Type));
                });
            });
            Assert.True(SimulatedPlayer.ShouldRide(101, 100, 1)
                || SimulatedPlayer.ShouldRide(102, 100, 1)
                || SimulatedPlayer.ShouldRide(103, 100, 1)
                || SimulatedPlayer.ShouldRide(104, 100, 1)
                || SimulatedPlayer.ShouldRide(105, 100, 1));
            Assert.False(SimulatedPlayer.ShouldRide(101, 20, 1));
            Assert.Equal(-1, SimulatedPlayer.StyleIndex(101, 9, 0));
            Assert.True(Enumerable.Range(1, 24)
                .Select(number => SimulatedPlayer.StyleIndex(number, 10, 20))
                .Distinct().Count() >= 10);
        }

        [Theory]
        [InlineData(50)]
        [InlineData(100)]
        [InlineData(180)]
        public void Party_sadida_does_not_sacrifice_an_injured_character_to_cast_a_summon(int level)
        {
            World();
            SpellTable.Initialize();
            var bot = new Fighter { Id = 11, TeamId = 0, Breed = 10, Level = level, MaxHP = 2000, CurrentHP = 1700,
                CellId = 300, CurrentAP = 9, CurrentMP = 3, Intelligence = 100, Strength = 100, Agility = 100, Chance = 100 };
            var ally = new Fighter { Id = 12, TeamId = 0, Breed = 9, Level = level, MaxHP = 1800, CurrentHP = 240, CellId = 272 };
            var weak = new Fighter { Id = -1, TeamId = 1, IsMonster = true, Level = level, MaxHP = 1500, CurrentHP = 100, CellId = 342 };
            var strong = new Fighter { Id = -2, TeamId = 1, IsMonster = true, Level = level, MaxHP = 1500, CurrentHP = 1500, CellId = 357 };
            var board = new MonsterTactics.Board { Fighters = [bot, ally, weak, strong], PartyBot = true };
            var known = SpellTable.KnownFor(10, level, null, System.Array.Empty<int>());
            var spells = FightHandler.TacticsFor(bot, known.Select(k => (k.SpellId, k.Grade)));
            Assert.NotEmpty(spells);
            var plan = MonsterTactics.PlanTurn(board, bot, spells, width: 6, depth: 5, branch: 6, budgetMs: 120);
            Assert.NotEmpty(plan);
            using (var sim = MonsterTactics.Simulation.Replay(board, bot, plan))
                Assert.True(ally.CurrentHP > 0);
            Assert.Equal(240, ally.CurrentHP);
        }

        [Fact]
        public void Lobby_companions_have_stable_distinct_wearable_outfits()
        {
            World();
            Cosmetics.Initialize();
            var looks = Enumerable.Range(10001, 64).Select(id =>
            {
                var look = SimulatedPlayer.DungeonLook(id, 100).ToArray();
                Assert.Equal(look, SimulatedPlayer.DungeonLook(id, 100).ToArray());
                Assert.Contains(look, g => g.Slot == Cosmetics.SlotHat);
                Assert.Contains(look, g => g.Slot == Cosmetics.SlotCape);
                Assert.All(look, g =>
                {
                    Assert.Equal(g.Slot, Cosmetics.SlotOf(g.Gid));
                    Assert.NotEmpty(Cosmetics.SkinsOf(g.Gid, 0));
                    Assert.InRange(Cosmetics.Of(g.Gid)!.Level, 1, 100);
                });
                return string.Join(",", look.Select(g => g.Gid));
            }).ToArray();
            Assert.True(looks.Distinct().Count() >= 60);
        }

        [Fact]
        public void Real_client_cosmetic_and_mount_catalogues_supply_multiple_distinct_bot_looks()
        {
            World();
            Cosmetics.Initialize();
            Mounts.Initialize();
            Assert.True(SimulatedPlayer.AvailableGarments(200) >= 20,
                $"Measured cosmetic options: {SimulatedPlayer.AvailableGarments(200)}");
            Assert.True(SimulatedPlayer.AvailableMounts(200) >= 15,
                $"Real native mounts: {SimulatedPlayer.AvailableMounts(200)}");
        }

        [Fact]
        public void A_two_handed_weapon_leaves_no_shield()
        {
            Outfitter.Declare(118, 10);
            var pool = new[]
            {
                Piece(900011, 82, 10, (118, 5)),
                Piece(900012, 6, 10, (118, 5)),
                new Outfitter.Piece(900013, 7, 10, 0, true, 0, new[] { new Forgemagic.TemplateLine(118, 30, 30, 30) }),
            };

            var plan = Outfitter.Best(10, Outfitter.Element.Strength, pool);

            Assert.Equal(900013, plan.Slots[Outfitter.Weapon].Gid);
            Assert.False(plan.Slots.ContainsKey(Outfitter.Shield));
        }

        [Fact]
        public void The_real_craftable_equipment_dresses_a_bot_of_every_level()
        {
            World();
            foreach (int level in new[] { 20, 100, 200 })
            {
                var plan = Outfitter.Best(level, Outfitter.Element.Agility, Outfitter.Craftable.Value);
                Assert.True(plan.Slots.Count >= 7, $"level {level}: {plan.Slots.Count} slots");
                Assert.All(plan.Slots, s =>
                {
                    Assert.True(s.Value.Level <= level);
                    Assert.Contains(s.Key, Outfitter.SlotsOf(s.Value.Type));
                    Assert.True(RecipeManager.TryGetByResult(s.Value.Gid, out _));
                });
                Assert.NotEqual(plan.Slots[Outfitter.LeftRing].Gid, plan.Slots[Outfitter.RightRing].Gid);
            }
        }

        [Fact]
        public void From_Astrub_the_counters_are_walked_to_and_a_workshop_is_through_its_door()
        {
            World();
            long start = CharacterCreationHandler.StartingMap;

            var toCounter = SimulatedPlayer.RouteTo(start, m => Marketplaces.On(m).Any(c => c.House.Id == SimulatedPlayer.EquipmentHouse));
            Assert.NotNull(toCounter);
            Assert.All(toCounter!, s => Assert.Equal(SimulatedPlayer.StepKind.Border, s.Kind));

            var toJeweller = SimulatedPlayer.RouteTo(start, m => m == 192937990);
            Assert.NotNull(toJeweller);
            Assert.Equal(SimulatedPlayer.StepKind.Passage, toJeweller!.Last().Kind);
        }

        [Fact]
        public void Far_from_Astrub_a_bot_takes_a_zaap()
        {
            World();
            var waypoint = Interactives.Waypoints.First(w => w.Activated && w.MapId != CharacterCreationHandler.StartingMap
                                                             && MapManager.GetMapInfo(w.MapId) != null
                                                             && SimulatedPlayer.AreaOf(w.MapId) != SimulatedPlayer.HomeArea.Value);

            var route = SimulatedPlayer.RouteTo(waypoint.MapId, m => m == CharacterCreationHandler.StartingMap);

            Assert.NotNull(route);
            Assert.Contains(route!, s => s.Kind == SimulatedPlayer.StepKind.Zaap);
        }

        [Fact]
        public void An_item_is_worth_ten_kamas_a_level_at_the_least()
        {
            World();
            var piece = Outfitter.Craftable.Value.First(p => p.Level >= 50);
            Assert.True(SimulatedPlayer.ValueOf(piece.Gid) >= 10L * piece.Level);
        }
    }
}
