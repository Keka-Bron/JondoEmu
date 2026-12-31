using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;
using Xunit.Abstractions;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// The four horsemen of the Eliocalypse (2423), Entropix (6782) beside the player: each horseman
    /// is worn down to 10 %, his own condition is met three times, he is stood on his glyph, and the
    /// four fall together once all are neutralised.
    /// </summary>
    [Collection("MapManager")]
    public class HorsemenFightTests
    {
        private const long Map = 219938824;
        private const int Entropix = 6782, Servitude = 6783, Corruption = 6784, War = 6785, Misery = 6786;
        private const int Weakened = 2662, Neutralised = 2663, Invulnerable = 56;
        private const int Heal = 241, Shield = 216;

        private readonly ITestOutputHelper _out;
        public HorsemenFightTests(ITestOutputHelper output) => _out = output;

        private static readonly ConcurrentDictionary<long, FightInstance> Active =
            (ConcurrentDictionary<long, FightInstance>)typeof(FightHandler)
                .GetField("_activeFights", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

        private sealed record Scene(FightInstance Fight, Fighter Player, Fighter Ally, Dictionary<int, Fighter> Horsemen);

        private static async Task<Scene?> SceneAsync()
        {
            MobSpawnManager.EnsureMonsterData();
            if (MobSpawnManager.GetMonsterData(Entropix) == null) return null;   // no world base to read
            if (!MapManager.WalkableCells.ContainsKey(Map)) MapManager.Initialize();

            Fighter Built(int monster, long id)
            {
                var data = MobSpawnManager.GetMonsterData(monster)!;
                return FightHandler.BuildMonsterFighter(
                    new MobSpawnManager.MobMember { Monster = data, GradeIndex = 0, Level = data.Grades[0].Level }, id, 0);
            }

            var player = new Fighter
            {
                Id = 53000000043, Name = "P", Level = 200, MaxHP = 5000, CurrentHP = 5000,
                MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6, Initiative = 1000,
            };
            var fight = new FightInstance(player.Id, Map);
            fight.AddPlayer(player);
            var ally = Built(Entropix, -1);
            fight.JoinBeside(ally);
            var horsemen = new Dictionary<int, Fighter>();
            long next = -2;
            foreach (int m in new[] { Servitude, Corruption, War, Misery })
            {
                horsemen[m] = Built(m, next--);
                fight.AddMonster(horsemen[m]);
            }

            // Apart from one another: nobody is next to anybody until a test puts him there.
            var walk = MapManager.WalkableCells[Map].OrderBy(c => c).ToList();
            var taken = new List<int>();
            foreach (var who in fight.Azul.Concat(fight.Rojo))
            {
                who.CellId = walk.First(c => taken.All(t => MapGeometry.Distance(t, c) >= 4));
                taken.Add(who.CellId);
            }
            Active[fight.FightId] = fight;
            fight.StartFight();
            foreach (var who in fight.Azul.Concat(fight.Rojo).ToList())
                if (who.Conducta.Spell != 0) await FightHandler.LanzarLaConductaAsync(null, fight, who);
            return new Scene(fight, player, ally, horsemen);
        }

        /// <summary>
        /// Blows and rounds until the 10 % floor marks him: Misery is out of reach for a while when
        /// she crosses her own half, and War for as long as another rider still stands.
        /// </summary>
        private static async Task WeakenAsync(Scene s, Fighter who)
        {
            var blow = SpellEffects.De(32445, 1).First(e => e.EffectId == 99);
            for (int round = 0; round < 8 && !who.Buffs.TieneEstado(Weakened); round++)
            {
                for (int i = 0; i < 6 && !who.Buffs.TieneEstado(Weakened); i++)
                {
                    // Struck by the double: beside Entropix the player himself hits for a tenth (1172).
                    var striker = DoubleOf(s);
                    striker.CurrentHP = striker.MaxHP;
                    await FightHandler.UnGolpeAsync(null, s.Fight, striker, 32445, blow, 2, who, who.MaxHP / 20, 0, false);
                }
                await PlayRoundAsync(s);
            }
        }

        /// <summary>Everybody's turn started and ended once, nobody acting in it.</summary>
        private static async Task PlayRoundAsync(Scene s)
        {
            int round = s.Fight.RoundNumber;
            while (s.Fight.RoundNumber == round || s.Fight.CurrentFighter != s.Player)
            {
                var ending = s.Fight.CurrentFighter!;
                await FightHandler.TurnEndHooksAsync(null, s.Fight, ending);
                await FightHandler.TurnEndGlyphsAsync(null, s.Fight, ending);
                var next = s.Fight.NextTurn();
                await FightHandler.ApplyDuePendingAsync(null, s.Fight);
                FightHandler.TurnStartSweep(s.Fight, next);
                await FightHandler.TurnStartHooksAsync(null, s.Fight, next, null);
                s.Player.CurrentHP = s.Player.MaxHP;
            }
        }

        private static Fighter DoubleOf(Scene s) => s.Fight.Azul.First(f => f.DoubleOf == s.Player.Id);

        private static Task CastOnAsync(Scene s, int spell, Fighter on)
            => FightHandler.AplicarEfectosAsync(null, s.Fight, s.Player, spell, 1, on, EffectEngine.AlLanzar, on.CellId);

        private static void PutBeside(Scene s, Fighter who, Fighter whom)
        {
            var taken = s.Fight.Todos.Where(f => f.IsAlive && f != who).Select(f => f.CellId).ToHashSet();
            who.CellId = MapManager.WalkableCells[Map].First(c => !taken.Contains(c) && MapGeometry.Distance(c, whom.CellId) == 1);
        }

        private string States(Fighter f) => string.Join(",", f.Buffs.Estados.OrderBy(e => e));

        private void Show(Scene s, string when)
        {
            _out.WriteLine($"-- {when}");
            foreach (var f in s.Fight.Todos)
                _out.WriteLine($"  {f.Id} m{f.MonsterId} team {f.TeamId} cell {f.CellId} hp {f.CurrentHP}/{f.MaxHP} double {f.DoubleOf} [{States(f)}]");
            foreach (var g in s.Fight.Glifos)
                _out.WriteLine($"  glyph spell {g.Hechizo}/{g.Grado} at {g.Centro} {g.Cuando}");
        }

        [Fact]
        public async Task Entropix_gives_the_player_his_double()
        {
            var s = await SceneAsync();
            if (s == null) return;
            Show(s, "start");
            Assert.Contains(s.Fight.Azul, f => f.IsAlive && f.DoubleOf == s.Player.Id);
        }

        /// <summary>
        /// War cannot be hurt while another horseman stands, and what his allies lay on him each
        /// round (1566, the opening spell's own grade 2) does not take that off him.
        /// </summary>
        [Fact]
        public async Task War_stays_out_of_reach_while_another_horseman_stands()
        {
            var s = await SceneAsync();
            if (s == null) return;
            var war = s.Horsemen[War];
            var blow = SpellEffects.De(32445, 1).First(e => e.EffectId == 99);
            for (int round = 0; round < 3; round++)
            {
                Assert.True(war.Buffs.TieneEstado(Invulnerable), $"round {round}: [{States(war)}]");
                await FightHandler.UnGolpeAsync(null, s.Fight, DoubleOf(s), 32445, blow, 2, war, war.MaxHP / 20, 0, false);
                Assert.Equal(war.MaxHP, war.CurrentHP);
                await PlayRoundAsync(s);
            }
        }

        /// <summary>The horseman's own condition, met three times: his glyph goes down.</summary>
        private async Task CallTheGlyphAsync(Scene s, int monster)
        {
            var rider = s.Horsemen[monster];
            int stand = rider.CellId;
            for (int i = 0; i < 3; i++)
            {
                rider.CellId = stand;
                switch (monster)
                {
                    case Corruption:
                        // Each heal pushes her a cell away (15381), so he comes back beside her.
                        PutBeside(s, s.Player, rider);
                        s.Player.CurrentHP = 1000;
                        // One of the illnesses she gives at random takes 200 off every heal: this one would heal nothing.
                        s.Player.Buffs.QuitarDelHechizo(15334);
                        await CastOnAsync(s, Heal, s.Player);
                        break;
                    case Misery:
                        PutBeside(s, s.Player, rider);
                        await CastOnAsync(s, Shield, s.Player);
                        break;
                    case War:
                        await FightHandler.TurnEndHooksAsync(null, s.Fight, rider);
                        break;
                    case Servitude:
                        // The player cannot be tackled in this fight (state 96): his double can.
                        var walker = DoubleOf(s);
                        PutBeside(s, walker, rider);
                        // Agile enough to walk away: held, he would lose every movement point.
                        FightHandler.SetTackleSheet(walker, 100000, 0, 0);
                        walker.CurrentMP = 6;
                        var taken = s.Fight.Todos.Where(f => f.IsAlive).Select(f => f.CellId).ToHashSet();
                        int away = MapManager.WalkableCells[Map].First(c => !taken.Contains(c)
                            && MapGeometry.Distance(c, walker.CellId) == 1 && MapGeometry.Distance(c, rider.CellId) == 2);
                        await FightHandler.TestWalkAsync(Server.Network.GameSession.SinSocket(), s.Fight, walker, away);
                        break;
                }
                Show(s, $"{monster}: time {i + 1}");
            }
        }

        [Theory]
        [InlineData(Servitude, 21078)]
        [InlineData(Corruption, 21093)]
        [InlineData(War, 21104)]
        [InlineData(Misery, 21112)]
        public async Task A_horseman_s_condition_met_three_times_puts_his_glyph(int monster, int glyph)
        {
            var s = await SceneAsync();
            if (s == null) return;
            await CallTheGlyphAsync(s, monster);
            Assert.Contains(s.Fight.Glifos, g => g.Hechizo == glyph);
        }

        [Fact]
        public async Task The_four_fall_together_once_each_is_neutralised_on_his_glyph()
        {
            var s = await SceneAsync();
            if (s == null) return;
            var glyphs = new Dictionary<int, int>
                { [Misery] = 21112, [Corruption] = 21093, [Servitude] = 21078, [War] = 21104 };
            foreach (int monster in glyphs.Keys)
            {
                var rider = s.Horsemen[monster];
                await WeakenAsync(s, rider);
                Show(s, $"{monster} struck");
                Assert.True(rider.IsAlive);
                Assert.True(rider.Buffs.TieneEstado(Weakened), $"{monster} is not weakened");
                await CallTheGlyphAsync(s, monster);
                rider.CellId = s.Fight.Glifos.Last(g => g.Hechizo == glyphs[monster] && g.Grado == 2).Centro;
                await FightHandler.DispararLosGlifosAsync(null, s.Fight, rider, alPisar: true);
                Show(s, $"{monster} on the glyph");
                Assert.True(rider.Buffs.TieneEstado(Neutralised), $"{monster} is not neutralised");
                Assert.True(rider.IsAlive);
            }
            await FightHandler.TurnStartHooksAsync(null, s.Fight, s.Player, null);
            Show(s, "the next turn");
            Assert.All(s.Horsemen.Values, r => Assert.False(r.IsAlive));
        }
    }
}
