using System.Collections.Concurrent;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Combat;
using Jondo.Unity.World.Fights;
using Xunit;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// The Infinite Dreams' trials (content/dreams/trials.json): each at its own difficulty, and
    /// what each does to the dream's fights -- REVERSED's adventurers' scraps in the rooms and a
    /// guardian chosen to fight as, FONSOCAC's doubled monsters, NILEZAFF's Cohobación on everybody,
    /// SINJSONJ's Simueño.
    /// </summary>
    [Collection("MapManager")]
    public class DreamTrialTests
    {
        private static readonly ConcurrentDictionary<long, FightInstance> Active =
            (ConcurrentDictionary<long, FightInstance>)typeof(FightHandler)
                .GetField("_activeFights", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

        private const int Simueno = 8264, GuardianScraps = 8211, Cohobacion = 31891, GuardianChoice = 33;

        [Fact]
        public void The_five_trials_are_read_and_each_is_played_at_its_difficulty()
        {
            Assert.Equal(new[] { "FONSOCAC", "REVERSED", "NILEZAFF", "SINJSONJ", "DOFOUSSE" },
                         DreamTrials.All.Select(t => t.Seed));
            Assert.Equal(8, DreamTrials.BySeed("reversed")!.Difficulty);
            Assert.Null(DreamTrials.BySeed("AAAAAAAA"));

            Interactives.Initialize();
            Dreams.OlvidarTodo();
            var trial = Dreams.Crear(1, "Prueba", 200, 2, 100, 200, seed: "NILEZAFF");
            Assert.Equal(5, trial.Dificultad);
            Assert.Equal(17, DreamTrials.Of(trial)!.Id);
            Assert.Null(DreamTrials.Of(Dreams.Crear(2, "Otro", 200, 2, 100, 200)));
            Dreams.OlvidarTodo();
        }

        [Theory]
        [InlineData(3, true, false, false)]
        [InlineData(4, false, false, false)]
        [InlineData(4, true, false, true)]
        [InlineData(5, false, false, false)]
        [InlineData(5, true, false, true)]
        [InlineData(5, false, true, true)]
        public void Reversed_rogue_requires_a_late_hard_room_or_the_final(int band, bool hard, bool final, bool allowed)
        {
            var trial = DreamTrials.BySeed("REVERSED")! with
            {
                Enemies = System.Array.Empty<int>(),
                RareEnemies = System.Array.Empty<int>()
            };
            var enemy = DreamTrials.DrawEnemy(trial, band, final, new System.Random(1), hard);
            Assert.Equal(allowed ? trial.LateEnemies.Single() : 0, enemy);
        }

#if !JONDO_MODERN_PROTOCOL
        [Theory]
        [InlineData(1, false)]
        [InlineData(4, true)]
        public void Reversed_traumas_are_less_common_than_each_regular_variant(int band, bool hard)
        {
            var trial = DreamTrials.BySeed("REVERSED")!;
            var dice = new System.Random(3636);
            var counts = Enumerable.Range(0, 46000)
                .Select(_ => DreamTrials.DrawEnemy(trial, band, false, dice, hard))
                .GroupBy(id => id).ToDictionary(g => g.Key, g => g.Count());
            int leastCommon = trial.Enemies.Min(id => counts[id]);
            Assert.InRange(counts[8229], 1, leastCommon - 1);
            if (hard) Assert.InRange(counts[8228], 1, leastCommon - 1);
            else Assert.False(counts.ContainsKey(8228));
        }
#endif

        private sealed class FirstChoice : System.Random
        {
            public override int Next(int maxValue) => 0;
        }

        [Fact]
        public void Reversed_limits_the_Feca_to_one_across_the_whole_final_fight()
        {
            var trial = DreamTrials.BySeed("REVERSED")!;
            var dice = new FirstChoice();
            Assert.Equal(8229, DreamTrials.DrawEnemy(trial, 1, false, dice));
            Assert.Contains(DreamTrials.DrawEnemy(trial, 1, false, dice, fecaDrawn: true), trial.Enemies);
            var first = Dreams.FinalWave(1, dice, trial);
            Assert.Equal(4, first.Count);
            Assert.Single(first, m => m.Monstruo == 8229);
            var later = Dreams.FinalWave(9, dice, trial, fecaDrawn: true);
            Assert.Equal(8, later.Count);
            Assert.DoesNotContain(later, m => m.Monstruo == 8229);
            Assert.Single(Dreams.FinalWave(9, dice, trial), m => m.Monstruo == 8229);
        }

        [Fact]
        public void Reversed_rooms_hold_the_adventurers_scraps()
        {
            Interactives.Initialize();
            Dreams.OlvidarTodo();
            var dream = Dreams.Crear(3, "Prueba", 200, 8, 100, 200, seed: "REVERSED");
            var trial = DreamTrials.Of(dream)!;
            var allowed = trial.Enemies.Concat(trial.RareEnemies).Concat(trial.LateEnemies).ToHashSet();

            var members = dream.Salas.SelectMany(s => s.Miembros).ToList();
            Assert.All(dream.Salas, room => Assert.True(room.Miembros.Count(m => m.Monstruo == 8229) <= 1));
            if (members.Count == 0) return;   // no world groups in this base
            Assert.All(members, m => Assert.Contains(m.Monstruo, allowed));
            Assert.All(Dreams.FinalWave(1, new System.Random(1), trial), m => Assert.Contains(m.Monstruo, allowed));
            Dreams.OlvidarTodo();
        }

        [Fact]
        public void Fonsocac_doubles_the_monsters_and_nilezaff_gives_everybody_its_cohobacion()
        {
            Interactives.Initialize();
            Dreams.OlvidarTodo();
            var fonsocac = Dreams.Crear(4, "Prueba", 200, 2, 100, 200, seed: Dreams.FonsocacSeed);
            var monster = new Fighter { IsMonster = true, MaxHP = 200, CurrentHP = 200 };
            Dreams.AsTrialWants(monster, fonsocac);
            Assert.Equal((400, 400), (monster.MaxHP, monster.CurrentHP));
            var summon = new Fighter { IsMonster = true, MaxHP = 100, CurrentHP = 100 };
            Dreams.AsTrialWants(summon, fonsocac, monstersSide: false);
            Assert.Equal(100, summon.MaxHP);   // a player's summon keeps its life

            var nilezaff = Dreams.Crear(5, "Prueba", 200, 2, 100, 200, seed: "NILEZAFF");
            var player = new Fighter { MaxHP = 300, CurrentHP = 300 };
            var enemy = new Fighter { IsMonster = true, MaxHP = 300, CurrentHP = 300 };
            Dreams.AsTrialWants(player, nilezaff, monstersSide: false);
            Dreams.AsTrialWants(enemy, nilezaff);
            Assert.Contains(Cohobacion, player.Buffs.Actitudes);
            Assert.Contains(Cohobacion, enemy.Buffs.Actitudes);
            Assert.Equal(300, enemy.MaxHP);
            Dreams.OlvidarTodo();
        }

        [Fact]
        public void A_player_fights_as_simueno_with_its_sheet_spells_look_and_start()
        {
            var player = new Fighter { Id = 9_100_000_001, Name = "Sinj", MaxHP = 3000, CurrentHP = 3000, MaxAP = 11, MaxMP = 6, Power = 120, Range = 2 };
            if (!FightHandler.Incarnate(player, Simueno, 200)) return;   // no monster data in this base

            Assert.Equal(Simueno, player.IncarnatedMonster);
            Assert.Equal((8200, 8200, 12, 5), (player.MaxHP, player.CurrentHP, player.MaxAP, player.MaxMP));
            Assert.Equal((1500, 1500, 0, 0), (player.Strength, player.Agility, player.Power, player.Range));
            Assert.Equal("{3170|||110}", player.IncarnationLook);
            Assert.Contains(player.IncarnationSpells, s => s.Spell == 31901);   // Simueñería
            Assert.Equal(31912, player.Conducta.Spell);                          // summons its Monórico

            // Brought to a dream's level as its monsters are: the characteristics with the level.
            var higher = new Fighter { Id = 9_100_000_002, Name = "Sinj" };
            Assert.True(FightHandler.Incarnate(higher, Simueno, 300));
            Assert.Equal(2250, higher.Strength);
            Assert.True(higher.MaxHP > 8200);
        }

        [Fact]
        public void A_guardian_s_look_is_the_monster_whose_spells_its_choice_gives()
        {
            // «Retazos de Guardián» grade 1, the Jalató Real: Cura Jalató, Mordedura de Jalató Real
            // and Coraza Lanuda, the Jalató Real's (147) three.
            string? look = FightHandler.LookOfTheSpells(31795, 1);
            if (look == null) return;   // no spell data in this base
            Assert.Equal("{571|||100}", look);
        }

        [Fact]
        public void Effect_3008_proposes_its_choice_to_a_character_only()
        {
            var fight = new FightInstance(9_100_100, 191105026);
            var player = new Fighter { Id = 9_100_000_011, CellId = 200, MaxHP = 100, CurrentHP = 100 };
            var monster = new Fighter { Id = -1, TeamId = 1, CellId = 228, MaxHP = 100, CurrentHP = 100, IsMonster = true };
            fight.AddPlayer(player);
            fight.AddMonster(monster);
            var choose = new SpellEffect { EffectId = EffectSupport.ProposesChoice, Value = GuardianChoice, TargetMask = "C", Triggers = "I" };

            var outcomes = EffectEngine.ResolveEffects(fight, player, 31796, 1, player, EffectEngine.AlLanzar, 1, new[] { choose });
            Assert.Equal(GuardianChoice, Assert.Single(outcomes).Choice);
            Assert.Empty(EffectEngine.ResolveEffects(fight, monster, 31796, 1, monster, EffectEngine.AlLanzar, 1, new[] { choose }));
        }

        /// <summary>
        /// REVERSED end to end: fighting as the «Retazos de guardián», its start proposes choice 33
        /// (kss, three of its ten guardians); the kso's option is cast on him -- the guardian's spells
        /// for the fight, its look, and no weapon on his bar.
        /// </summary>
        [Fact]
        public async Task The_guardian_chosen_gives_its_spells_and_its_look()
        {
            const long who = 9_100_000_021;
            const long map = 191105026;
            Interactives.Initialize();
            var player = new Fighter { Id = who, Name = "Guardian", TeamId = 0, CellId = 200, Level = 200, MaxHP = 1000, CurrentHP = 1000, MaxAP = 6, CurrentAP = 6 };
            if (!FightHandler.Incarnate(player, GuardianScraps, 200) || player.Conducta.Spell == 0) return;
            if (TravelData.ChoiceOf(GuardianChoice) == null) return;

            await using var pipe = await ClientPipe.OpenAsync(who, who, map, "Guardian");
            var fight = new FightInstance(who, map);
            fight.AddPlayer(player);
            fight.AddMonster(new Fighter { Id = -1, TeamId = 1, CellId = 400, MaxHP = 4000, CurrentHP = 4000, IsMonster = true, MonsterId = 31, Level = 100 });
            Active[fight.FightId] = fight;
            pipe.Session.State.IsInFight = true;
            pipe.Session.State.FightId = fight.FightId;
            try
            {
                fight.StartFight();
                using (SessionContext.Push(pipe.Session)) await FightHandler.LanzarLaConductaAsync(pipe.ToClient, fight, player);

                var menu = await NextMenuAsync(pipe);
                Assert.Equal(GuardianChoice, menu.SelectionId);
                Assert.Equal(FightHandler.ChoiceOptionsShown, menu.Choices.Count);
                Assert.True(FightHandler.WaitsForChoice(who));

                var entry = new GameEntryService(pipe.Session, new GameEntryBackend());
#if JONDO_MODERN_PROTOCOL
                await pipe.DispatchAsync(new Game.ChoiceSelectedByIdRequest(menu.SelectionId, [-99]), entry);
                Assert.True(FightHandler.WaitsForChoice(who));
                await pipe.DispatchAsync(new Game.ChoiceSelectedByIdRequest(menu.SelectionId, [menu.Choices[1].Id]), entry);
#else
                await pipe.DispatchAsync(new Game.ChoiceSelectedRequest(1), entry);
#endif
                Assert.False(FightHandler.WaitsForChoice(who));
                Assert.NotEmpty(player.GrantedSpells);
                Assert.Contains(31795, player.Buffs.Actitudes);
                Assert.NotEqual("{4933}", player.IncarnationLook);

                var layout = FightSpellLayout.ForFight(pipe.Session);
                Assert.False(layout.WithWeapon);
                Assert.Equal(player.GrantedSpells.Select(g => g.Spell).OrderBy(s => s), layout.Spells.Select(s => s.Spell).OrderBy(s => s));
            }
            finally
            {
                Active.TryRemove(fight.FightId, out _);
            }
        }

        [Fact]
        public async Task AnimationConfirmationDoesNotPickADofousseHero()
        {
            const long who = 9_100_000_041, map = 191105026;
            Interactives.Initialize();
            var player = new Fighter { Id = who, Name = "Hero", TeamId = 0, CellId = 200, Level = 200,
                MaxHP = 1000, CurrentHP = 1000, MaxAP = 6, CurrentAP = 6 };
            if (TravelData.ChoiceOf(95) == null || !FightHandler.Incarnate(player, 8350, 200)) return;
            await using var pipe = await ClientPipe.OpenAsync(who, who, map, "Hero");
            var fight = new FightInstance(who, map);
            fight.AddPlayer(player);
            fight.AddMonster(new Fighter { Id = -1, TeamId = 1, CellId = 400, MaxHP = 4000,
                CurrentHP = 4000, IsMonster = true, MonsterId = 31, Level = 100 });
            Active[fight.FightId] = fight;
            pipe.Session.State.IsInFight = true;
            pipe.Session.State.FightId = fight.FightId;
            try
            {
                fight.StartFight();
                Assert.Equal(who, fight.CurrentFighter!.Id);
                using (SessionContext.Push(pipe.Session))
                {
                    await FightHandler.ProposeChoiceAsync(fight, player, 95);
                    var menu = await NextMenuAsync(pipe);
                    Assert.Equal(95, menu.SelectionId);
                    await FightHandler.ConfirmAsync(pipe.Session, fight);
                    await FightHandler.ConfirmAsync(pipe.Session, fight);
                    Assert.True(FightHandler.WaitsForChoice(who));
                    Assert.True(fight.TurnAwaitingConfirmation);
                    var entry = new GameEntryService(pipe.Session, new GameEntryBackend());
#if JONDO_MODERN_PROTOCOL
                    await pipe.DispatchAsync(new Game.ChoiceSelectedByIdRequest(menu.SelectionId, [menu.Choices[3].Id]), entry);
#else
                    await pipe.DispatchAsync(new Game.ChoiceSelectedRequest(3), entry);
#endif
                    Assert.False(FightHandler.WaitsForChoice(who));
                    Assert.False(fight.TurnAwaitingConfirmation);
                    Assert.Contains(32360, player.Buffs.Actitudes);
                }
            }
            finally
            {
                Active.TryRemove(fight.FightId, out _);
            }
        }

        private static async Task<Game.ChoiceSelectionEvent> NextMenuAsync(ClientPipe pipe)
        {
            var codec = new Game.Wire.GameCodec();
            for (int i = 0; i < 200; i++)
            {
                var bytes = await Jondo.Protocol.NetworkMessage.ReadFrameAsync(pipe.FromServer).WaitAsync(TimeSpan.FromSeconds(10));
                if (Game.Wire.GameBindings.StableName(codec.ReadEnvelope(bytes).Alias) == nameof(Game.ChoiceSelectionEvent))
                    return Assert.IsType<Game.ChoiceSelectionEvent>(codec.Decode(bytes).Content);
            }
            Assert.Fail("Choice menu never arrived");
            return null!;
        }
    }
}
