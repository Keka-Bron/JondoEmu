using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// A spell through the portals against what the client foresees of it: the same way out, the same
    /// cell, the same people hit, and refused where the client offers no portal.
    /// </summary>
    [Collection("MapManager")]
    public class PortalCastTests
    {
        private const long Caster = 53000000127;
        private const int Rayon = 14579, Faisceau = 14606, Tribulation = 14603, Camouflet = 14590, Commotion = 14583;
        private static long _next = 9_612_000;

        private static Fighter Body(long id, int cell) => new()
        {
            Id = id, Name = "F" + (id & 0xFF), CellId = cell, Level = 200, MaxHP = 9000, CurrentHP = 9000, Breed = 8,
            MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6,
        };

        /// <summary>The caster and the foes on these cells, his turn, and the portals laid in their order, on.</summary>
        private static (FightInstance Fight, Fighter Him, List<Fighter> Foes) Board(int caster, IEnumerable<int> foes, params int[] portals)
        {
            var fight = new FightInstance(System.Threading.Interlocked.Increment(ref _next), 1);
            var him = Body(Caster, caster);
            him.Breed = 16;
            him.Initiative = 5000;
            var others = foes.Select((cell, i) => Body(Caster + 1 + i, cell)).ToList();
            fight.AddPlayer(him);
            foreach (var foe in others) fight.AddOpponent(foe);
            him.CellId = caster;
            foreach (var (foe, cell) in others.Zip(foes)) foe.CellId = cell;
            fight.StartFight();
            for (int i = 0; i < portals.Length; i++)
                fight.Portales.Add(new Portal
                {
                    Id = i + 1, Owner = Caster, Team = him.TeamId, Cell = portals[i], LayingSpell = 14574, Grade = 3,
                    DiceNum = 2, DiceSide = 44338, Active = true,
                });
            return (fight, him, others);
        }

        private static async Task Cast(FightInstance fight, PortalTests.Wire wire, int spell, int cell)
        {
            var active = (ConcurrentDictionary<long, FightInstance>)typeof(FightHandler)
                .GetField("_activeFights", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
            Assert.True(active.TryAdd(fight.FightId, fight));
            try
            {
                using (SessionContext.Push(wire.Session))
                    await FightHandler.CastAsync(wire.Session.Stream, fight, cell, spell);
            }
            finally { active.TryRemove(fight.FightId, out _); }
        }

        private static int At(int from, int dx, int dy)
        {
            var (x, y) = MapGeometry.CellToPoint(from);
            return MapGeometry.PointToCell(x + dx, y + dy);
        }

        // ─── The chain ───────────────────────────────────────────────────────────────────────

        /// <summary>
        /// The client's own chain, step for step as its code has it (3.6.10.11: fie.bdfo, bfjw,
        /// bfjx, bfjy, bfjz, bfka, bfkb), angles and all, for the server's to be held against.
        /// </summary>
        private static List<int> ClientChain(int start, IEnumerable<int> portals)
        {
            static (int X, int Y) P(int cell) => MapGeometry.CellToPoint(cell);
            static int Compare((int X, int Y) o, (int X, int Y) a, (int X, int Y) b)
            {
                int ax = a.X - o.X, ay = a.Y - o.Y, bx = b.X - o.X, by = b.Y - o.Y, det = ax * by - ay * bx;
                if (det != 0) return det < 1 ? 3 : 2;
                return (ax ^ bx) < 0 || (~by ^ ~ay) < 0 ? 1 : 0;
            }
            static float Length((int X, int Y) a, (int X, int Y) b)
                => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
            static float Between((int X, int Y) o, (int X, int Y) a, (int X, int Y) b)
            {
                float ab = Length(a, b), oa = Length(o, a), ob = Length(o, b);
                return MathF.Acos((ob * ob + oa * oa - ab * ab) / ((oa + oa) * ob));
            }
            static float Angle((int X, int Y) o, (int X, int Y) a, (int X, int Y) b) => Compare(o, a, b) switch
            {
                0 => 0, 1 => MathF.PI, 2 => Between(o, a, b), _ => 6.2831855f - Between(o, a, b),
            };

            var left = portals.Where(p => p != start).ToList();
            var chain = new List<int>();
            int at = start;
            while (true)
            {
                chain.Add(at);
                left.Remove(at);
                if (left.Count == 0) return chain;
                int least = left.Min(p => Math.Abs(P(p).X - P(at).X) + Math.Abs(P(p).Y - P(at).Y));
                var near = left.Where(p => Math.Abs(P(p).X - P(at).X) + Math.Abs(P(p).Y - P(at).Y) == least).ToList();
                if (near.Count == 1) { at = near[0]; continue; }

                var here = P(at);
                var nudge = (here.X, here.Y + 1);
                near.Sort((a, b) => Angle(here, nudge, P(a)).CompareTo(Angle(here, nudge, P(b))));
                int before = near[^1], best = -1;
                foreach (int p in near)
                {
                    int side = Compare(here, P(before), P(p));
                    if (side == 1) { best = near.Count < 3 ? -1 : before; break; }
                    if (side == 3) { best = before; break; }
                    before = p;
                }
                at = best < 0 ? near[0] : best;
            }
        }

        /// <summary>
        /// Every network of the sweep, from each of its portals and laid in any order, is crossed in
        /// the client's order: half of them close together, where the ties are.
        /// </summary>
        [Fact]
        public void The_chain_is_the_client_s()
        {
            var dice = new Random(3112);
            var cells = Enumerable.Range(0, 560).Where(MapGeometry.IsValid).ToList();
            int newestWouldDiffer = 0;
            for (int n = 0; n < 30_000; n++)
            {
                int centre = cells[dice.Next(cells.Count)];
                var pool = n % 2 == 0 ? cells : cells.Where(c => MapGeometry.Distance(centre, c) <= 5).ToList();
                var laid = pool.OrderBy(_ => dice.Next()).Take(2 + n % 3).ToList();
                var network = new PortalNetwork();
                for (int i = 0; i < laid.Count; i++)
                    network.Add(new Portal { Id = i + 1, Owner = Caster, Team = 0, Cell = laid[i], Active = true });
                foreach (var entry in network.All)
                {
                    var chain = network.Chain(entry, _ => 0).Select(p => p.Cell).ToList();
                    Assert.Equal(ClientChain(entry.Cell, laid), chain);

                    int at = entry.Cell;
                    var left = network.All.Where(p => p != entry).ToList();
                    while (left.Count > 0)
                    {
                        var next = left.OrderBy(p => MapGeometry.Distance(at, p.Cell)).ThenByDescending(p => p.Id).First();
                        left.Remove(next);
                        at = next.Cell;
                    }
                    if (at != chain[^1]) newestWouldDiffer++;
                }
            }
            // The rule there was, the newest of the nearest, came out of another portal in some of them.
            Assert.True(newestWouldDiffer > 100, $"{newestWouldDiffer}");
        }

        // ─── Where it lands and whom it hits ─────────────────────────────────────────────────

        /// <summary>
        /// The report: Rayon de Wakfu, a line of three cells, cast through a portal whose way out is
        /// anywhere on the board, hits the three in the line it was aimed along.
        /// </summary>
        [Fact]
        public async Task Rayon_de_Wakfu_runs_on_from_the_way_out()
        {
            await using var wire = await PortalTests.Wire.Open(Caster);
            var dice = new Random(14579);
            var cells = Enumerable.Range(0, 560).Where(MapGeometry.IsValid).ToList();
            var missed = new List<string>();
            int casts = 0;
            for (int n = 0; casts < 160 && n < 5000; n++)
            {
                var (dx, dy) = new[] { (1, 0), (0, 1), (-1, 0), (0, -1) }[n % 4];
                int reach = 1 + dice.Next(5), him = cells[dice.Next(cells.Count)], exit = cells[dice.Next(cells.Count)];
                int entry = At(him, dx * reach, dy * reach);
                var line = Enumerable.Range(0, 3).Select(i => At(exit, dx * (reach + i), dy * (reach + i))).ToList();
                if (entry < 0 || line.Any(c => c < 0) || entry == exit || him == exit) continue;
                if (line.Append(entry).Append(exit).Append(him).Distinct().Count() != 6) continue;
                if (!MapGeometry.HasLineOfSight(him, entry, line.Contains)) continue;
                casts++;
                var (fight, caster, foes) = Board(him, line, entry, exit);

                await Cast(fight, wire, Rayon, entry);

                Assert.True(caster.CurrentAP < 12, $"refused: {him} at {entry}, out of {exit}");
                if (foes.Any(f => f.CurrentHP == f.MaxHP))
                    missed.Add($"{him}->{entry}, {exit}->{string.Join('/', line)}: {string.Join('/', foes.Select(f => f.MaxHP - f.CurrentHP))}");
            }
            Assert.Equal(160, casts);
            Assert.True(missed.Count == 0, $"{missed.Count} of {casts}: {string.Join("; ", missed.Take(5))}");
        }

        /// <summary>
        /// What each of the three in the line loses is what the client's preview says for the die that
        /// fell: the dice with their characteristics and fixed damages, times the zone and the portals
        /// as one factor, rounded down once.
        /// </summary>
        [Fact]
        public async Task Rayon_de_Wakfu_hits_for_what_the_preview_says()
        {
            await using var wire = await PortalTests.Wire.Open(Caster);
            var wrong = new List<string>();
            for (int n = 0; n < 60; n++)
            {
                const int him = 299, entry = 270;
                int exit = new[] { 287, 302, 316 }[n % 3];
                var line = Enumerable.Range(0, 3).Select(i => At(exit, -2 - i, 0)).ToList();
                var (fight, caster, foes) = Board(him, line, entry, exit);
                (caster.Intelligence, caster.FlatDamage) = (100, 7);

                await Cast(fight, wire, Rayon, entry);

                double portals = 1 + 0.01 * 2 * MapGeometry.Distance(entry, exit);
                var lost = foes.Select(f => f.MaxHP - f.CurrentHP).ToList();
                // 26 to 28 on the dice, 31 to 34 on a critical.
                if (!new[] { 26, 27, 28, 31, 32, 33, 34 }.Any(roll => lost.SequenceEqual(
                        new[] { 1.0, 0.9, 0.8 }.Select(zone => (int)Math.Floor((float)((2 * roll + 7) * (zone * portals)))))))
                    wrong.Add($"{exit}: {string.Join('/', lost)}");
            }
            Assert.True(wrong.Count == 0, $"{wrong.Count} of 60: {string.Join("; ", wrong.Take(5))}");
        }

        /// <summary>
        /// «Cette projection fonctionne comme un vecteur»: whoever a spell hits through the portals
        /// is whom it hits cast straight from the way out, whatever its shape -- its cone, its
        /// line across, its crosses.
        /// </summary>
        [Theory]
        [InlineData(Faisceau)]
        [InlineData(Tribulation)]
        [InlineData(Camouflet)]
        [InlineData(Commotion)]
        public async Task It_hits_whom_it_hits_from_the_way_out(int spell)
        {
            await using var wire = await PortalTests.Wire.Open(Caster);
            var dice = new Random(spell);
            var cells = Enumerable.Range(0, 560).Where(MapGeometry.IsValid).ToList();
            int compared = 0, hits = 0;
            for (int n = 0; compared < 60 && n < 5000; n++)
            {
                var (dx, dy) = new[] { (1, 0), (0, 1), (-1, 0), (0, -1) }[n % 4];
                int reach = 1 + dice.Next(4), him = cells[dice.Next(cells.Count)], exit = cells[dice.Next(cells.Count)];
                int entry = At(him, dx * reach, dy * reach), lands = At(exit, dx * reach, dy * reach);
                if (entry < 0 || lands < 0 || new[] { him, entry, exit, lands }.Distinct().Count() != 4) continue;
                var way = Enumerable.Range(1, reach).SelectMany(i => new[] { At(him, dx * i, dy * i), At(exit, dx * (i - 1), dy * (i - 1)) })
                                    .Append(him).ToHashSet();
                var crowd = cells.Where(c => MapGeometry.Distance(lands, c) <= 3 && !way.Contains(c)).OrderBy(_ => dice.Next()).Take(9)
                                 .Append(lands).Distinct().ToList();
                if (way.Contains(lands)) continue;
                compared++;

                var through = Board(him, crowd, entry, exit);
                await Cast(through.Fight, wire, spell, entry);
                var straight = Board(exit, crowd);
                await Cast(straight.Fight, wire, spell, lands);

                Assert.True(through.Him.CurrentAP < 12 && straight.Him.CurrentAP < 12);
                int[] Hit(List<Fighter> foes) => crowd.Zip(foes).Where(x => x.Second.CurrentHP < x.Second.MaxHP).Select(x => x.First).Order().ToArray();
                if (Hit(straight.Foes).Length > 0) hits++;
                Assert.Equal(Hit(straight.Foes), Hit(through.Foes));
            }
            Assert.Equal(60, compared);
            Assert.True(hits >= 30, $"{hits}");
        }

        // ─── What the client does not offer ──────────────────────────────────────────────────

        /// <summary>
        /// «Les restrictions de lignes de vue ... s'appliquent même s'ils sont lancés au travers du
        /// réseau»: somebody between the way out and where it lands stops Rayon, and a landing off
        /// the board is no landing. Neither spends an AP; Audace (14593), which needs no sight, goes.
        /// </summary>
        [Theory]
        [InlineData(Rayon, false, true)]
        [InlineData(Rayon, true, false)]
        [InlineData(14593, true, true)]
        public async Task Beyond_the_portals_it_must_see_where_it_lands(int spell, bool blocked, bool cast)
        {
            await using var wire = await PortalTests.Wire.Open(Caster);
            int him = 300, entry = At(him, 3, 0), exit = At(him, 0, 7), lands = At(exit, 3, 0);
            var foes = new List<int> { lands };
            if (blocked) foes.Add(At(exit, 1, 0));
            var (fight, caster, others) = Board(him, foes, entry, exit);

            await Cast(fight, wire, spell, entry);

            Assert.Equal(cast, caster.CurrentAP < 12);
            Assert.Equal(cast, others[0].CurrentHP < others[0].MaxHP);
        }

        [Fact]
        public async Task An_aim_off_the_board_is_refused()
        {
            await using var wire = await PortalTests.Wire.Open(Caster);
            int him = 300, entry = At(him, 4, 0);
            int exit = Enumerable.Range(0, 560).First(c => MapGeometry.IsValid(c) && At(c, 4, 0) < 0);
            var (fight, caster, _) = Board(him, new[] { 100 }, entry, exit);

            await Cast(fight, wire, Rayon, entry);

            Assert.Equal(12, caster.CurrentAP);
        }

        /// <summary>
        /// "Teleportal Imposible" (678), on the enemies of a Selatrop for his first turn, keeps them
        /// from walking through, not their spells: the client projects them all the same.
        /// </summary>
        [Fact]
        public async Task The_first_turn_s_state_keeps_the_walker_out_and_not_his_spell()
        {
            await using var wire = await PortalTests.Wire.Open(Caster);
            int him = 300, entry = At(him, 2, 0), exit = At(him, 0, 7), lands = At(exit, 2, 0);
            var (fight, caster, foes) = Board(him, new[] { lands }, entry, exit);
            caster.Buffs.PonerEstado(678);

            Assert.False(FightHandler.CanUsePortals(caster));
            await Cast(fight, wire, Rayon, entry);

            Assert.True(foes[0].CurrentHP < foes[0].MaxHP);
        }

        // ─── The others that aim at a portal ─────────────────────────────────────────────────

        /// <summary>
        /// Every class spell with a turned area and blows, any class's: whom it reaches through the
        /// portals is whom it reaches from the way out. The rows for casts through portals alone,
        /// or not through them (R and r), are the Selatrop's and left out here.
        /// </summary>
        [Fact]
        public void Every_class_s_turned_areas_leave_from_the_way_out()
        {
            var dice = new Random(18);
            var cells = Enumerable.Range(0, 560).Where(MapGeometry.IsValid).ToList();
            int turned = 0;
            var wrong = new List<string>();
            foreach (int spell in Enumerable.Range(1, 20).SelectMany(SpellTable.PairsOf).SelectMany(p => new[] { p.Base, p.Variant })
                                            .Where(s => s > 0).Distinct())
            {
                int grade = SpellTable.GradeFor(spell, 200);
                var rows = SpellEffects.De(spell, grade)
                    .Where(e => EffectEngine.EsDeDano(e.EffectId) && e.Forma is Zone.Linea or Zone.Segmento or Zone.Cone or Zone.LineaPerpendicular
                                    or 'T' or Zone.DiagonalLine or Zone.MedioCirculo or Zone.Fork)
                    .Where(e => !(e.TargetMask ?? "").Split(',').Any(m => m is "R" or "r")).ToList();
                if (rows.Count == 0) continue;
                turned++;
                for (int n = 0; n < 12; n++)
                {
                    var (dx, dy) = new[] { (1, 0), (0, 1), (-1, 0), (0, -1) }[n % 4];
                    int reach = 1 + n % 3, him, exit, entry, lands;
                    do
                    {
                        him = cells[dice.Next(cells.Count)]; exit = cells[dice.Next(cells.Count)];
                        entry = At(him, dx * reach, dy * reach); lands = At(exit, dx * reach, dy * reach);
                    } while (entry < 0 || lands < 0 || new[] { him, entry, exit, lands }.Distinct().Count() != 4);
                    var crowd = cells.Where(c => MapGeometry.Distance(lands, c) <= 4 && c != him && c != entry && c != exit).ToList();

                    var straight = Board(exit, crowd);
                    var through = Board(him, crowd, entry, exit);
                    through.Fight.Project(Caster, through.Fight.Portales.All, lands);
                    (int, int)[] Reached((FightInstance Fight, Fighter Him, List<Fighter> Foes) b)
                        => EffectEngine.Golpes(b.Fight, b.Him, spell, grade, b.Foes[crowd.IndexOf(lands)], lands, efectos: rows)
                                       .Select(g => (g.Sobre.CellId, g.Lejos)).Distinct().Order().ToArray();
                    var from = Reached(straight);
                    if (!from.SequenceEqual(Reached(through))) wrong.Add($"{spell} {him}->{entry} out of {exit} on {lands}");
                }
            }
            Assert.True(turned >= 20, $"{turned}");
            Assert.True(wrong.Count == 0, $"{wrong.Count}: {string.Join("; ", wrong.Take(8))}");
        }

        // ─── His death ───────────────────────────────────────────────────────────────────────

        /// <summary>«Les portails d'un Eliotrope disparaissent lorsqu'il meurt»: each told gone, and only his.</summary>
        [Fact]
        public async Task His_portals_go_with_him()
        {
            await using var pipe = await Economy.ClientPipe.OpenAsync(8_900_019_127, Caster, 9_000_000_127);
            var (fight, him, foes) = Board(300, new[] { 100 }, 310, 330);
            fight.Portales.Add(new Portal { Id = 9, Owner = foes[0].Id, Team = foes[0].TeamId, Cell = 350 });

            await FightHandler.PortalsOfTheDeadAsync(fight, him);

            Assert.Equal(9, Assert.Single(fight.Portales.All).Id);
            foreach (int id in new[] { 1, 2 })
                Assert.Equal(CombatActions.GlyphGone(Caster, id), await pipe.Until<global::Jondo.Unity.Protocol.Game.GameActionFightEvent>());
        }
    }
}
