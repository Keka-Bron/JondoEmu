using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Achievements;
using Stats = Jondo.Unity.Server.Managers.CharacterStatistics;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>".statistics": a player's own lifetime figures (<see cref="CharacterStatistics"/>).</summary>
    public static partial class CommandHandler
    {
        private const int RecordsShown = 10;

        private static async Task StatisticsAsync(GameSession session, string rest)
        {
            bool records = rest.Trim().ToLowerInvariant() is "records" or "record" or "récords" or "récord";
            if (!records && rest.Trim().Length > 0)
            {
                await ReplyUsageAsync(session, ".statistics");
                return;
            }

            PlayTime.WriteNow(session.Id);
            var figures = Stats.Of(session.CharacterId);
            string text = records
                ? RecordsText(session.State.Language, figures)
                : StatisticsText(session.State.Language, session.State.CharacterName ?? "", figures,
                                 DatabaseManager.LoadAchievementCounters(session.CharacterId));
            await session.SendAsync(InfoMessages.Notice(text));
        }

        internal static string StatisticsText(string language, string name,
            IReadOnlyDictionary<(string Kind, long Key), long> figures,
            IReadOnlyDictionary<(string Kind, long Key), long> counters)
        {
            var lines = new List<string>();
            void Line(string key, params object[] values) => lines.Add(CommandTexts.Get(language, "statistics." + key, values));
            long One(string kind) => figures.GetValueOrDefault((kind, 0));
            long Sum(string kind) => Total(figures, kind);
            string N(long value) => Number(value);

            Line("title", name);
            Line("time", Duration(One(Stats.SecondsPlayed)), Duration(One(Stats.SecondsInFight)));
            if (One(Stats.CreatedAt) is > 0 and var made)
                Line("created", DateTimeOffset.FromUnixTimeSeconds(made).ToLocalTime().ToString("dd/MM/yyyy", CultureInfo.InvariantCulture));

            long won = Sum(Stats.Wins), lost = Sum(Stats.Losses), left = Sum(Stats.Abandons), all = won + lost + left;
            Line("fights", N(won), N(lost), N(left), all == 0 ? 0 : won * 100 / all);
            foreach (var kind in Enum.GetValues<Stats.FightKind>())
            {
                long w = figures.GetValueOrDefault((Stats.Wins, (long)kind)), l = figures.GetValueOrDefault((Stats.Losses, (long)kind)),
                     a = figures.GetValueOrDefault((Stats.Abandons, (long)kind));
                if (w + l + a > 0)
                    Line("fights_of", CommandTexts.Get(language, "statistics.kind." + kind.ToString().ToLowerInvariant()), N(w), N(l), N(a));
            }
            Line("streak", N(One(Stats.Streak)), N(One(Stats.BestStreak)));
            if (One(Stats.LongestFight) is > 0 and var longest) Line("longest", Duration(longest));

            Line("knockouts", N(One(Stats.KnockOuts)));
            if (Best(figures, Stats.KnockedOutBy) is { } nemesis) Line("nemesis", Stats.MonsterName(nemesis.Key), N(nemesis.Value));

            var beaten = MonstersBeaten(counters);
            Line("monsters", N(beaten.Sum(m => m.Count)));
            if (beaten.Count > 0)
            {
                var prey = beaten.MaxBy(m => m.Count);
                Line("prey", Stats.MonsterName(prey.Monster), N(prey.Count));
            }

            Line("damage", N(One(Stats.DamageDealt)), N(One(Stats.DamageTaken)), N(One(Stats.HealingDone)));
            if (Best(figures, Stats.SpellHit) is { } spell) Line("spell_hit", N(spell.Value), Stats.SpellName(spell.Key));
            if (Best(figures, Stats.WeaponHit) is { } weapon) Line("weapon_hit", N(weapon.Value), WeaponName(language, weapon.Key));

            Line("kamas", N(One(Stats.FightKamas)));
            Line("market", N(One(Stats.Sales)), N(One(Stats.SalesKamas)), N(One(Stats.Purchases)), N(One(Stats.PurchasesKamas)));
            Line("work", N(One(Stats.Harvested)), N(Total(counters, AchievementCatalogue.CraftKey)));
            Line("travel", N(One(Stats.MapsEntered)), N(One(Stats.ZaapsTaken)));
            return string.Join("\n", lines);
        }

        /// <summary>How many of each monster. The adventure mode's kills are counted apart, instead of the usual ones.</summary>
        internal static List<(long Monster, long Count)> MonstersBeaten(IReadOnlyDictionary<(string Kind, long Key), long> counters)
            => counters.Where(c => c.Key.Kind is "EM" or "Ek").GroupBy(c => c.Key.Key)
                       .Select(g => (Monster: g.Key, Count: g.Sum(c => c.Value))).ToList();

        internal static string RecordsText(string language, IReadOnlyDictionary<(string Kind, long Key), long> figures)
        {
            var lines = new List<string>();
            void Section(string title, string kind, Func<long, string> name)
            {
                var best = figures.Where(f => f.Key.Kind == kind).OrderByDescending(f => f.Value).ThenBy(f => f.Key.Key).Take(RecordsShown).ToList();
                if (best.Count == 0) return;
                lines.Add(CommandTexts.Get(language, title));
                lines.AddRange(best.Select(f => $"  {name(f.Key.Key)} : {Number(f.Value)}"));
            }
            Section("statistics.records.spells", Stats.SpellHit, Stats.SpellName);
            Section("statistics.records.weapons", Stats.WeaponHit, id => WeaponName(language, id));
            return lines.Count == 0 ? CommandTexts.Get(language, "statistics.records.none") : string.Join("\n", lines);
        }

        private static string WeaponName(string language, long id)
            => id == 0 ? CommandTexts.Get(language, "statistics.bare_hands") : Stats.ItemName(id);

        private static long Total(IReadOnlyDictionary<(string Kind, long Key), long> figures, string kind)
            => figures.Where(f => f.Key.Kind == kind).Sum(f => f.Value);

        private static (long Key, long Value)? Best(IReadOnlyDictionary<(string Kind, long Key), long> figures, string kind)
        {
            var best = figures.Where(f => f.Key.Kind == kind).OrderByDescending(f => f.Value).ThenBy(f => f.Key.Key).ToList();
            return best.Count == 0 ? null : (best[0].Key.Key, best[0].Value);
        }

        /// <summary>Thousands apart by a space, which reads the same in every language.</summary>
        private static string Number(long value) => value.ToString("#,0", CultureInfo.InvariantCulture).Replace(',', ' ');

        internal static string Duration(long seconds)
            => seconds < 60 ? $"{seconds} s"
             : seconds < 3600 ? $"{seconds / 60} min {seconds % 60:00} s"
             : $"{Number(seconds / 3600)} h {seconds / 60 % 60:00} min";
    }
}
