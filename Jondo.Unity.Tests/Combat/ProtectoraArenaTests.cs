using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// The Cólera de la Protectora (8383), the Arena Vitrificada's boss. Her behaviour (32881)
    /// takes her to cell 261 at the back of her board and lays her «hitbox» on the eight cells
    /// round it (32972), which every spell may be aimed at (Dofus pour les noobs). The adventure
    /// room (245629188) has no board of its own and fights on its advanced twin's (245628932).
    /// The 3.8 data only; with the 3.6 data the tests have nothing to look at.
    /// </summary>
    [Collection("MapManager")]
    public class ProtectoraArenaTests
    {
        private const int Colera = 8383;
        private const long AdventureRoom = 245629188;
        private const long AdvancedRoom = 245628928;
        private const long Board = 245628932;
        private const int Home = 261;
        private static readonly int[] Body = { 233, 246, 247, 260, 262, 274, 275, 289 };

        private static bool Loaded()
        {
            MobSpawnManager.EnsureMonsterData();
            if (MobSpawnManager.GetMonsterData(Colera) == null) return false;
            if (MapManager.Maps.Count == 0) MapManager.Initialize();
            if (!MapManager.Maps.ContainsKey(AdventureRoom) || !MapManager.Maps.ContainsKey(Board)) return false;
            using (var world = new SqliteConnection(DatabaseManager.WorldConnectionString))
            {
                world.Open();
                AdventureMode.Load(world);
            }
            DungeonManager.Initialize();
            return true;
        }

        private static Fighter Monster(long id, int cell, int monster) => new()
        {
            Id = id, TeamId = 1, CellId = cell, IsMonster = true, MonsterId = monster, Level = 200,
            MaxHP = 5000, CurrentHP = 5000, MaxAP = 12, CurrentAP = 12, MaxMP = 3, CurrentMP = 3,
        };

        [Fact]
        public void The_adventure_room_fights_on_its_advanced_twins_board()
        {
            if (!Loaded()) return;
            Assert.Equal(Board, MapManager.ResolveArenaMapId(AdvancedRoom));
            Assert.Equal(Board, MapManager.ResolveArenaMapId(AdventureRoom));
            var (players, monsters) = FightHandler.NextPlacement(AdventureRoom, Board);
            Assert.Contains(380, players);
            Assert.Contains(Home, monsters);
            var walkable = MapManager.GetFightWalkable(Board);
            Assert.All(Body.Append(Home), cell => Assert.Contains(cell, walkable));
        }

        [Fact]
        public void Her_behaviour_names_her_cell_and_her_body()
        {
            if (!Loaded()) return;
            var boss = MobSpawnManager.GetMonsterData(Colera);
            var (home, body) = EffectEngine.WhereTheBehaviourStands(32881, 2);
            Assert.Equal(Home, home);
            Assert.Equal(Body, body.OrderBy(c => c));
            Assert.NotNull(boss);
        }

        [Fact]
        public async Task She_starts_at_the_back_her_body_round_her_and_her_group_off_it()
        {
            if (!Loaded()) return;
            var fight = new FightInstance(990_008_383, AdventureRoom, Board);
            var (players, monsters) = FightHandler.NextPlacement(AdventureRoom, Board);
            fight.SetPlacementCells(players, monsters);
            var player = new Fighter
            {
                Id = 10, TeamId = 0, CellId = players[0], MaxHP = 50000, CurrentHP = 50000, Level = 200,
                MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6,
            };
            fight.AddPlayer(player);
            // The group as the board's monster cells take it in order: her on the first, a
            // Charbosaure on her own cell.
            var boss = Monster(-1, monsters[0], Colera);
            boss.Conducta = (32881, 2);
            var group = new List<Fighter> { boss };
            for (int i = 1; i <= 3; i++) group.Add(Monster(-1 - i, monsters[i], 8380));
            foreach (var m in group) fight.AddMonster(m);
            Assert.Contains(group, m => m != boss && m.CellId == Home);

            FightHandler.StandWhereTheirBehaviourTakesThem(fight, group);
            Assert.Equal(Home, boss.CellId);
            Assert.All(group.Where(m => m != boss), m =>
            {
                Assert.DoesNotContain(m.CellId, Body);
                Assert.Contains(m.CellId, monsters);
            });
            Assert.Equal(group.Count, group.Select(m => m.CellId).Distinct().Count());

            fight.StartFight();
            await FightHandler.LanzarLaConductaAsync(null, fight, boss);
            Assert.Equal(Home, boss.CellId);
            Assert.Equal(Body, boss.ExtraCells.OrderBy(c => c));
            Assert.True(boss.Buffs.TieneEstado(97));

            // Aimed at a cell of her body, a spell finds her there.
            foreach (int cell in Body) Assert.Same(boss, FightHandler.VictimAt(fight, player, cell));
        }

        [Fact]
        public async Task A_zone_over_her_body_strikes_her_once()
        {
            if (!Loaded()) return;
            var fight = new FightInstance(990_008_384, AdventureRoom, Board);
            var player = new Fighter
            {
                Id = 10, TeamId = 0, CellId = 380, MaxHP = 50000, CurrentHP = 50000, Level = 200,
                MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6,
            };
            var boss = Monster(-1, Home, Colera);
            boss.Conducta = (32881, 2);
            fight.AddPlayer(player);
            fight.AddOpponent(boss);
            boss.CellId = Home;
            fight.StartFight();
            await FightHandler.LanzarLaConductaAsync(null, fight, boss);
            Assert.Equal(8, boss.ExtraCells.Count);

            var blow = new SpellEffect
            {
                EffectId = 97, EffectUid = 900201, DiceNum = 100, DiceSide = 100, Element = 1, TargetMask = "A",
                Forma = 'C', Tamano = 1,
            };
            var point = new SpellEffect
            {
                EffectId = 97, EffectUid = 900202, DiceNum = 100, DiceSide = 100, Element = 1, TargetMask = "A",
            };
            // A circle of one round 246 covers 233, 246, 260 and her own 261: one blow all the same.
            int life = boss.CurrentHP;
            await FightHandler.HurtAsync(null, fight, player, 1, 1, boss, 246, tirada: new[] { blow });
            int byTheZone = life - boss.CurrentHP;
            boss.CurrentHP = life;
            // A blow aimed at one cell of her body strikes her as one on her own cell does.
            await FightHandler.HurtAsync(null, fight, player, 1, 1, boss, 289, tirada: new[] { point });
            int byTheCell = life - boss.CurrentHP;
            Assert.True(byTheCell > 0);
            Assert.Equal(byTheCell, byTheZone);
        }
    }
}
