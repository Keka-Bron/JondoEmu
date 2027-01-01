using System;
using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Combat;
using Jondo.Unity.World.Fights;
using Stats = Jondo.Unity.Server.Managers.CharacterStatistics;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>What a fight leaves in its characters' lifetime statistics (<see cref="CharacterStatistics"/>).</summary>
    public static partial class FightHandler
    {
        /// <summary>The kind a fight counts as, or null for the training dummies, which count for nothing.</summary>
        internal static Stats.FightKind? StatisticsKindOf(FightInstance fight)
        {
            if (fight.Reglas == FightRules.Entrenamiento) return null;
            if (fight.Reglas == FightRules.EnUnSueno || Dreams.IsDreamMap(fight.RoleplayMapId)) return Stats.FightKind.Dream;
            if (fight.Reglas == FightRules.Koliseo) return Stats.FightKind.Koliseo;
            if (fight.Reglas == FightRules.Desafio) return Stats.FightKind.Duel;
            // Aggressions, and the tax collectors and prisms alliances fight over.
            if (fight.Reglas == FightRules.Agresion || fight.Reglas == FightRules.ContraRecaudador
                || fight.Reglas == FightRules.ContraPrisma) return Stats.FightKind.Players;
            return Stats.FightKind.Monsters;
        }

        private static bool HasLifetimeStatistics(Fighter fighter)
            => fighter is { IsMonster: false, EsInvocado: false, EsIlusion: false, IsCompanion: false };

        /// <summary>The fight over, for everybody who was in it to the end.</summary>
        private static void RecordLifetimeStatistics(FightInstance fight)
        {
            foreach (var fighter in fight.Azul.Concat(fight.Rojo).ToList())
                RecordLifetimeStatistics(fight, fighter,
                    fight.HaGanado(fighter.Id) ? Stats.FightOutcome.Won : Stats.FightOutcome.Lost);
        }

        /// <summary>One character's fight over. The first outcome told is the one that stays: who gave up did not win.</summary>
        internal static void RecordLifetimeStatistics(FightInstance fight, Fighter fighter, Stats.FightOutcome outcome)
        {
            if (!HasLifetimeStatistics(fighter) || fight.State == FightState.Placement
                || StatisticsKindOf(fight) is not { } kind || !fight.LifetimeRecorded.Add(fighter.Id)) return;

            var numbers = fight.StatisticsOf(fighter.Id);
            long seconds = Math.Max(0, (long)(DateTime.UtcNow - fight.StartedAt).TotalSeconds);
            var changes = new List<Stats.Change>
            {
                new(outcome switch
                {
                    Stats.FightOutcome.Won => Stats.Wins,
                    Stats.FightOutcome.Lost => Stats.Losses,
                    _ => Stats.Abandons,
                }, (long)kind, 1),
                new(Stats.DamageDealt, 0, numbers.TotalDamage),
                new(Stats.DamageTaken, 0, numbers.DamageTaken),
                new(Stats.HealingDone, 0, numbers.HealsGiven),
                new(Stats.SecondsInFight, 0, seconds),
                new(Stats.LongestFight, 0, seconds, Largest: true),
                new(Stats.KnockOuts, 0, numbers.KnockOuts),
            };
            changes.AddRange(numbers.KnockedOutBy.Select(by => new Stats.Change(Stats.KnockedOutBy, by.Key, by.Value)));
            changes.AddRange(numbers.BestSpellHits.Select(hit => new Stats.Change(Stats.SpellHit, hit.Key, hit.Value, Largest: true)));
            changes.AddRange(numbers.BestWeaponHits.Select(hit => new Stats.Change(Stats.WeaponHit, hit.Key, hit.Value, Largest: true)));

            // Duels stake nothing and could be arranged: they leave the run of wins alone.
            Stats.Write(fighter.Id, changes, kind == Stats.FightKind.Duel ? null : outcome == Stats.FightOutcome.Won);
        }

        /// <summary>
        /// A character put down by somebody else. Who gives up, or whose side falls at once, is told as
        /// his own author and is not knocked out.
        /// </summary>
        private static void NoteKnockOut(FightInstance fight, long author, Fighter dead)
        {
            if (author == dead.Id || !HasLifetimeStatistics(dead)) return;
            var numbers = fight.StatisticsOf(dead.Id);
            numbers.KnockOuts++;
            var by = fight.Buscar(author);
            // A monster's summon knocks out on its summoner's account.
            if (by is { EsInvocado: true } && fight.Buscar(by.Invocador) is { } owner) by = owner;
            if (by is { IsMonster: true, MonsterId: > 0 })
                numbers.KnockedOutBy[by.MonsterId] = numbers.KnockedOutBy.GetValueOrDefault(by.MonsterId) + 1;
        }

        /// <summary>
        /// The biggest blow of each spell and weapon. During a cast the spell is the one cast, not the
        /// inner one its damage may hang from; a glyph's or a poison's is the spell that carries it.
        /// </summary>
        private static void NoteBestHit(FightInstance fight, Fighter author, int spell, int amount, bool fromTurnTrigger, int weaponTemplate)
        {
            if (!HasLifetimeStatistics(author)) return;
            var numbers = fight.StatisticsOf(author.Id);
            bool direct = !fromTurnTrigger && fight.CurrentDamageSource == DamageSource.Direct;
            if (direct && spell != Network.FightProtocol.HechizoCuerpoACuerpo
                && fight.CastLanded is { } cast && cast.Caster == author.Id) spell = cast.Spell;

            if (spell > 0) Keep(numbers.BestSpellHits, spell);
            else if (spell == Network.FightProtocol.HechizoCuerpoACuerpo && direct) Keep(numbers.BestWeaponHits, weaponTemplate);

            void Keep(Dictionary<int, int> best, int key) => best[key] = Math.Max(best.GetValueOrDefault(key), amount);
        }
    }
}
