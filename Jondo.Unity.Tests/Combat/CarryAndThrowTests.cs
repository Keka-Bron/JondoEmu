using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Combat;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// Carrying and throwing through the server's own doors, with the Pandawa's real rows: what
    /// goes on the two of them goes off again however the carry ends.
    /// </summary>
    [Collection("MapManager")]
    public sealed class CarryAndThrowTests
    {
        private const long Panda = 990_019_301, Mate = 990_019_302;
        private const long Foe = -1;
        private const long Map = 191105026;
        private const int Karcham = 12787, Chamrak = 12810, Pandikulation = 12793, Propulsion = 12788,
                          EauDeVie = 12808, Brancard = 12811, Cascade = 12823;
        private const int Vertigo = 3579, VertigoSpell = 32176;

        private static readonly GameCodec Codec = new();

        private static ConcurrentDictionary<long, FightInstance> Active
            => (ConcurrentDictionary<long, FightInstance>)typeof(FightHandler)
                .GetField("_activeFights", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

        private static Fighter Character(long id, int breed, int cell, int initiative)
        {
            var f = new Fighter
            {
                Id = id, Name = "Test", Breed = breed, Level = 200, CellId = cell, MaxHP = 4000, CurrentHP = 4000,
                MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6, Strength = 400, Intelligence = 400, Chance = 400,
                Agility = 400, Initiative = initiative,
            };
            var known = SpellTable.PairsOf(breed)
                .SelectMany(p => new[] { (p.Base, SpellTable.GradeFor(p.Base, 200)), (p.Variant, SpellTable.GradeFor(p.Variant, 200)) })
                .Where(s => s.Item1 > 0 && s.Item2 > 0).ToList();
            int passive = ClassPassives.PassiveOf(breed);
            foreach (var (spell, grade) in ClassPassives.ForFight(breed, known, 200))
                if (spell != passive) f.Buffs.PonerActitud(spell, grade);
            if (passive != 0) f.Buffs.PonerActitud(passive, SpellTable.PassiveGrade(passive, 200));
            return f;
        }

        private sealed class Board : IAsyncDisposable
        {
            public FightInstance Fight = null!;
            public Fighter Panda = null!, Mate = null!, Foe = null!;
            public ClientPipe PandaPipe = null!, MatePipe = null!;
            public List<object> Told = new();
            /// <summary>One, two and three cells from the Pandawa, in line.</summary>
            public int Beyond, Other, Landing;
            public int Far;
            private Task _drain = Task.CompletedTask, _drainMate = Task.CompletedTask;

            public static async Task<Board> OpenAsync(int foeLife = 4000)
            {
                if (!MapManager.WalkableCells.ContainsKey(Map)) MapManager.Initialize();
                var floor = MapManager.GetFightWalkable(Map)!;
                int Step(int c, int dx, int dy)
                {
                    var (x, y) = MapGeometry.CellToPoint(c);
                    int n = MapGeometry.PointToCell(x + dx, y + dy);
                    return n >= 0 && floor.Contains(n) ? n : -1;
                }
                int centre = floor.OrderBy(c => Math.Abs(c - 280)).First(c => new[] { (1, 0), (-1, 0), (0, 1), (0, 2), (0, 3), (0, 4), (0, -1) }.All(d => Step(c, d.Item1, d.Item2) >= 0));
                var board = new Board { Far = floor.OrderByDescending(c => MapGeometry.Distance(centre, c)).First(), Beyond = Step(centre, 0, 1), Other = Step(centre, 0, 2), Landing = Step(centre, 0, 3) };
                var fight = board.Fight = new FightInstance(990_019_300, Map);
                board.Panda = Character(CarryAndThrowTests.Panda, 12, centre, 9000);
                board.Mate = Character(CarryAndThrowTests.Mate, 8, Step(centre, 1, 0), 8000);
                board.Foe = new Fighter
                {
                    Id = CarryAndThrowTests.Foe, IsMonster = true, MonsterId = 494, TeamId = 1, Level = 50, MaxHP = foeLife, CurrentHP = foeLife,
                    MaxAP = 0, MaxMP = 0, Initiative = 1,
                };
                var cells = (board.Panda.CellId, board.Mate.CellId, Step(centre, -1, 0));
                fight.AddPlayer(board.Panda);
                fight.AddPlayer(board.Mate);
                fight.AddMonster(board.Foe);
                (board.Panda.CellId, board.Mate.CellId, board.Foe.CellId) = cells;
                Active[fight.FightId] = fight;
                board.PandaPipe = await ClientPipe.OpenAsync(8_900_019_301, CarryAndThrowTests.Panda, Map, "TestP");
                board.MatePipe = await ClientPipe.OpenAsync(8_900_019_302, CarryAndThrowTests.Mate, Map, "TestM");
                board._drain = board.Drain(board.PandaPipe, true);
                board._drainMate = board.Drain(board.MatePipe, false);
                foreach (var (pipe, breed) in new[] { (board.PandaPipe, 12), (board.MatePipe, 8) })
                {
                    pipe.Session.State.IsInFight = true;
                    pipe.Session.State.FightId = fight.FightId;
                    pipe.Session.State.CharacterLevel = 200;
                    pipe.Session.State.Breed = breed;
                }
                using (SessionContext.Push(board.PandaPipe.Session))
                    await FightHandler.InTurnAsync(fight, () => FightHandler.StartFightAsync(fight));
                await board.ConfirmAsync();
                return board;
            }

            private Task Drain(ClientPipe pipe, bool keep) => Task.Run(async () =>
            {
                try
                {
                    while (await Jondo.Protocol.NetworkMessage.ReadFrameAsync(pipe.FromServer) is { } bytes)
                        if (keep) lock (Told) Told.Add(Codec.Decode(bytes).Content);
                }
                catch { }
            });

            public ClientPipe PipeOf(Fighter f) => f == Mate ? MatePipe : PandaPipe;

            public async Task ConfirmAsync()
            {
                foreach (var pipe in new[] { PandaPipe, MatePipe })
                    using (SessionContext.Push(pipe.Session)) await FightHandler.ConfirmAsync(pipe.ToClient);
            }

            public async Task CastAsync(int spell, int cell)
            {
                var who = Fight.CurrentFighter;
                who.CurrentAP = who.MaxAP;
                who.Recarga.Clear();
                using (SessionContext.Push(PipeOf(who).Session)) await FightHandler.CastAsync(PipeOf(who).ToClient, Fight, cell, spell);
                await Task.Delay(40);
            }

            /// <summary>The one whose turn it is asks to walk to those cells, as his client does.</summary>
            public async Task WalkAsync(params int[] cells)
            {
                var who = Fight.CurrentFighter;
                var keys = cells.Prepend(who.CellId).Select(c => c | (7 << 12)).ToArray();
                using (SessionContext.Push(PipeOf(who).Session))
                    await (Task)typeof(FightHandler).GetMethod("WalkAsync", BindingFlags.NonPublic | BindingFlags.Static)!
                        .Invoke(null, new object[] { PipeOf(who).ToClient, Fight, new MapMovementRequest(Map, keys, false) })!;
            }

            public async Task PassAsync()
            {
                var who = Fight.CurrentFighter;
                using (SessionContext.Push(PipeOf(who).Session)) await FightHandler.PassTurnAsync(PipeOf(who).ToClient);
                await ConfirmAsync();
            }

            public async Task UntilAsync(Fighter who)
            {
                for (int n = 0; n < 40 && Fight.CurrentFighter != who; n++)
                {
                    if (Fight.CurrentFighter == Foe) await Task.Delay(100); else await PassAsync();
                    await ConfirmAsync();
                }
                Assert.Same(who, Fight.CurrentFighter);
            }

            /// <summary>What the Pandawa's client has been told of, in a word each and in order, since the last asked.</summary>
            public async Task<List<string>> NewsAsync()
            {
                await Task.Delay(120);
                lock (Told)
                {
                    var news = Told.Select(m => m switch
                    {
                        GameActionFightEvent { Payload: FightActionCaseCarryCharacter } => "carry",
                        GameActionFightEvent { Payload: FightActionCaseThrowCharacter t } => $"throw {Who(t.Value.TargetId)} {t.Value.Cell}",
                        GameActionFightEvent { Payload: FightActionCaseDropCharacter d } => $"drop {Who(d.Value.TargetId)} {d.Value.Cell}",
                        GameActionFightEvent { Payload: FightActionCaseDeath d } => $"death {Who(d.Value.TargetId)}",
                        GameActionFightEvent { ActionType: >= 96 and <= 99 } => "blow",
                        GameMapMovementEvent => "walk",
                        FightEffectAddedEvent { Effect: { ActionId: EffectSupport.AddState } e } => $"state {e.Effect.Param3} on {Who(e.Effect.TargetId)}",
                        FightEffectRemovedEvent r => $"row off {Who(r.TargetId)}",
                        _ => "",
                    }).Where(s => s != "").ToList();
                    Told.Clear();
                    return news;
                }
            }

            private string Who(long id) => id == Panda.Id ? "panda" : id == Mate.Id ? "mate" : id == Foe.Id ? "foe" : "other";

            /// <summary>Nothing of a carry is left on either of the two.</summary>
            public void AssertApart(Fighter load)
            {
                Assert.Equal(0, Panda.Carrying);
                Assert.Equal(0, load.CarriedBy);
                foreach (var f in new[] { Panda, load })
                {
                    Assert.DoesNotContain(f.Buffs.Estados, s => s is EffectSupport.CarryingState or EffectSupport.CarriedState or Vertigo);
                    Assert.DoesNotContain(f.Buffs.Puestos, b => b.Estado is EffectSupport.CarryingState or EffectSupport.CarriedState or Vertigo
                                                                || b.HechizoOrigen == VertigoSpell);
                    Assert.DoesNotContain(f.Buffs.ActiveSpells, a => a.Hechizo == VertigoSpell);
                }
            }

            public async ValueTask DisposeAsync()
            {
                Active.TryRemove(Fight.FightId, out _);
                await PandaPipe.DisposeAsync();
                await MatePipe.DisposeAsync();
            }
        }

        private static int Vertigos(Fighter f) => f.Buffs.Puestos.Count(b => b.HechizoOrigen == VertigoSpell && b.EffectId == DamagePercent);

        private const int DamagePercent = 1172;

        /// <summary>
        /// «pandawa-karcham», «pandawa-camilla» and «pandawa-pandikulacion»: the 50, a 950 of state 8 on
        /// the one lifted and one of 3 on the Pandawa; then the 51, both rows off, and the blow last.
        /// Vertigo (32176: -50% damage, «si c'est un combattant») goes on his own side alone, once.
        /// </summary>
        [Theory]
        [InlineData(Karcham, true)]
        [InlineData(Chamrak, true)]
        [InlineData(Pandikulation, true)]
        [InlineData(Propulsion, true)]
        [InlineData(EauDeVie, true)]
        [InlineData(Brancard, true)]
        [InlineData(Cascade, true)]
        [InlineData(Karcham, false)]
        [InlineData(Chamrak, false)]
        [InlineData(Pandikulation, false)]
        [InlineData(Propulsion, false)]
        [InlineData(EauDeVie, false)]
        [InlineData(Brancard, false)]
        [InlineData(Cascade, false)]
        public async Task What_the_lift_puts_the_throw_takes_off(int thrower, bool ally)
        {
            if (!SpellTable.IsLoaded) return;
            await using var b = await Board.OpenAsync();
            var load = ally ? b.Mate : b.Foe;
            string name = ally ? "mate" : "foe";
            await b.NewsAsync();
            await b.CastAsync(thrower == Chamrak ? Chamrak : Karcham, load.CellId);

            Assert.Equal(load.Id, b.Panda.Carrying);
            Assert.True(b.Panda.Buffs.TieneEstado(EffectSupport.CarryingState));
            Assert.True(load.Buffs.TieneEstado(EffectSupport.CarriedState));
            Assert.True(SpellCriteria.Allows(b.Panda, thrower, FightHandler.CastingGradeOf(b.Panda, thrower)), "the throw is not his to cast");
            Assert.Equal(ally ? 1 : 0, Vertigos(load));
            Assert.Equal(ally, load.Buffs.TieneEstado(Vertigo));
            var news = await b.NewsAsync();
            Assert.Equal(new[] { "carry", $"state 8 on {name}", "state 3 on panda" }, news.Take(3));

            int life = load.CurrentHP;
            int landing = thrower is Karcham or Chamrak ? b.Other : b.Landing;
            await b.CastAsync(thrower, landing);

            Assert.Equal(landing, load.CellId);
            b.AssertApart(load);
            news = await b.NewsAsync();
            int thrown = news.IndexOf($"throw {name} {landing}");
            Assert.True(thrown >= 0, string.Join(", ", news));
            Assert.Contains($"row off {name}", news.Skip(thrown));
            Assert.Contains("row off panda", news.Skip(thrown));
            bool strikes = !ally && thrower is not (Karcham or Chamrak);
            Assert.Equal(strikes, load.CurrentHP < life);
            Assert.Equal(strikes ? 1 : 0, news.Count(n => n == "blow"));
            if (strikes) Assert.True(news.IndexOf("blow") > thrown, string.Join(", ", news));
        }

        /// <summary>
        /// However late the lift and however long the carry: Vertigo has no end of its own, and what
        /// takes it off has to be there still. Lifted again, he has it once again.
        /// </summary>
        [Theory]
        [InlineData(0, 3)]
        [InlineData(3, 0)]
        [InlineData(2, 2)]
        public async Task Vertigo_lasts_as_long_as_the_carry(int roundsBefore, int roundsCarried)
        {
            if (!SpellTable.IsLoaded) return;
            await using var b = await Board.OpenAsync();
            async Task Rounds(int n) { for (; n > 0; n--) { await b.UntilAsync(b.Mate); await b.UntilAsync(b.Panda); } }
            await Rounds(roundsBefore);
            for (int time = 0; time < 2; time++)
            {
                await b.CastAsync(Karcham, b.Mate.CellId);
                Assert.Equal(1, Vertigos(b.Mate));
                await Rounds(roundsCarried);
                Assert.Equal(1, Vertigos(b.Mate));
                await b.CastAsync(Chamrak, b.Beyond);
                b.AssertApart(b.Mate);
                await Rounds(1);   // Karcham is one a turn on the same target
            }
        }

        /// <summary>One the throw's own blow kills has landed when he falls, and the Pandawa carries nobody.</summary>
        [Theory]
        [InlineData(Pandikulation)]
        [InlineData(Propulsion)]
        [InlineData(EauDeVie)]
        [InlineData(Brancard)]
        [InlineData(Cascade)]
        public async Task One_killed_by_the_throw_lands_first(int thrower)
        {
            if (!SpellTable.IsLoaded) return;
            await using var b = await Board.OpenAsync(foeLife: 5);
            await b.CastAsync(Karcham, b.Foe.CellId);
            Assert.Equal(b.Foe.Id, b.Panda.Carrying);
            await b.NewsAsync();
            await b.CastAsync(thrower, b.Landing);

            Assert.False(b.Foe.IsAlive);
            b.AssertApart(b.Foe);
            var news = await b.NewsAsync();
            int thrown = news.IndexOf($"throw foe {b.Landing}"), blow = news.IndexOf("blow"), death = news.IndexOf("death foe");
            Assert.True(thrown >= 0 && thrown < blow && blow < death, string.Join(", ", news));
        }

        /// <summary>
        /// A carried ally who walks gets off his carrier: his MP buy him the way, Vertigo goes, and the
        /// Pandawa's next steps take nobody along.
        /// </summary>
        [Fact]
        public async Task A_carried_ally_walks_off_his_carrier()
        {
            if (!SpellTable.IsLoaded) return;
            await using var b = await Board.OpenAsync();
            await b.CastAsync(Karcham, b.Mate.CellId);
            await b.UntilAsync(b.Mate);
            Assert.Equal(1, Vertigos(b.Mate));
            b.Foe.CellId = b.Far;   // nobody to hold him
            await b.NewsAsync();
            int from = b.Panda.CellId, mp = b.Mate.CurrentMP;

            await b.WalkAsync(b.Beyond, b.Other);

            Assert.Equal(b.Other, b.Mate.CellId);
            Assert.Equal(from, b.Panda.CellId);
            Assert.Equal(mp - 2, b.Mate.CurrentMP);
            b.AssertApart(b.Mate);
            var news = await b.NewsAsync();
            int drop = news.IndexOf($"drop mate {from}"), walk = news.IndexOf("walk");
            Assert.True(drop >= 0 && drop < walk, string.Join(", ", news));
        }

        /// <summary>
        /// A carrier's load is told dropped behind his death («resto hechizos pandawa-variantes», the
        /// bamboo's); a load that dies is let go first. Neither leaves anything on the other.
        /// </summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task A_death_ends_the_carry(bool ofTheCarrier)
        {
            if (!SpellTable.IsLoaded) return;
            await using var b = await Board.OpenAsync();
            await b.CastAsync(Karcham, b.Mate.CellId);
            await b.NewsAsync();
            var (dead, name) = ofTheCarrier ? (b.Panda, "panda") : (b.Mate, "mate");
            int cell = b.Panda.CellId;
            using (SessionContext.Push(b.PandaPipe.Session)) await FightHandler.TestKillAsync(b.PandaPipe.ToClient, b.Fight, dead, b.Foe);

            Assert.False(dead.IsAlive);
            // What a dead one still wears goes if he is brought back (Buffs.Vaciar).
            if (ofTheCarrier) b.AssertApart(b.Mate);
            Assert.Equal((0L, 0L), (b.Panda.Carrying, b.Mate.CarriedBy));
            Assert.False(b.Panda.Buffs.TieneEstado(EffectSupport.CarryingState));
            Assert.Equal(cell, b.Mate.CellId);
            var news = await b.NewsAsync();
            int drop = news.IndexOf($"drop mate {cell}"), death = news.IndexOf($"death {name}");
            Assert.True(drop >= 0 && death >= 0, string.Join(", ", news));
            Assert.Equal(ofTheCarrier, death < drop);
        }

        /// <summary>A Pandawa who gives the fight up from the character screen leaves nothing of the carry on his ally.</summary>
        [Fact]
        public async Task Giving_up_from_outside_ends_the_carry()
        {
            if (!SpellTable.IsLoaded) return;
            await using var b = await Board.OpenAsync();
            await b.CastAsync(Karcham, b.Mate.CellId);
            Assert.Equal(1, Vertigos(b.Mate));
            using (SessionContext.Push(b.PandaPipe.Session)) await FightHandler.AbandonFromOutsideAsync(b.Fight, b.Panda.Id);
            Assert.False(b.Panda.IsAlive);
            b.AssertApart(b.Mate);
        }

        /// <summary>A carried ally whose own spell takes him elsewhere is carried no more.</summary>
        [Fact]
        public async Task A_carried_ally_jumps_off_his_carrier()
        {
            if (!SpellTable.IsLoaded) return;
            await using var b = await Board.OpenAsync();
            await b.CastAsync(Karcham, b.Mate.CellId);
            await b.UntilAsync(b.Mate);
            await b.UntilAsync(b.Panda);
            await b.UntilAsync(b.Mate);   // Bond waits a turn
            Assert.NotEqual(0, b.Mate.CarriedBy);
            await b.NewsAsync();

            await b.CastAsync(FightHandler.BondSpell, b.Landing);

            Assert.Equal(b.Landing, b.Mate.CellId);
            b.AssertApart(b.Mate);
        }

        /// <summary>The one carried goes with his carrier's steps, and is thrown from where they took him.</summary>
        [Fact]
        public async Task The_load_goes_where_its_carrier_walks()
        {
            if (!SpellTable.IsLoaded) return;
            await using var b = await Board.OpenAsync();
            await b.CastAsync(Karcham, b.Foe.CellId);
            await b.WalkAsync(b.Beyond);
            Assert.Equal(b.Beyond, b.Panda.CellId);
            Assert.Equal(b.Beyond, b.Foe.CellId);
            Assert.Equal(b.Foe.Id, b.Panda.Carrying);

            await b.CastAsync(Propulsion, b.Landing);
            Assert.Equal(b.Landing, b.Foe.CellId);
            b.AssertApart(b.Foe);
        }
    }
}
