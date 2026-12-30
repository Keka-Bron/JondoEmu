using System;
using System.Collections.Generic;

namespace Jondo.Unity.World.Quests
{
    /// <summary>
    /// What the engine can look up about a character in order to judge a start condition.
    /// </summary>
    /// <remarks>
    /// An interface rather than the character class itself so that the evaluator can be tested
    /// without a server, a database or a logged-in player. Every method here is cheap and
    /// side-effect free: the evaluator calls them in whatever order the condition happens to be
    /// written in, and short-circuits, so anything expensive would be paid for unpredictably.
    /// </remarks>
    public interface IQuestFacts
    {
        /// <summary>The character's level, for <c>PL</c>.</summary>
        int Level { get; }

        /// <summary>The map the character is standing on, for <c>Pm</c>.</summary>
        long MapId { get; }

        /// <summary>Whether a quest has been finished, for <c>Qf</c> and <c>Qc</c>.</summary>
        bool Finished(int questId);

        /// <summary>Whether a quest is under way right now, for <c>Qa</c>.</summary>
        bool Active(int questId);

        /// <summary>Whether one objective has been ticked off, for <c>Qo&gt;</c>.</summary>
        bool ObjectiveDone(int objectiveId);

        /// <summary>
        /// Whether one objective is in hand and not ticked off yet, for <c>Qo=</c>: on the step a
        /// quest under way is on. False where the facts know no quests.
        /// </summary>
        bool ObjectivePending(int objectiveId) => false;

        /// <summary>
        /// Whether an achievement has been earned, for <c>OA</c>.
        /// </summary>
        /// <remarks>
        /// Defaulted to false rather than made abstract because the criterion language is shared
        /// and the two users of it are not: a quest's start condition never mentions an
        /// achievement, and 2,157 of the achievements' own objectives are nothing but <c>OA</c> —
        /// achievements that need other achievements. Anything that only judges quests can leave
        /// this alone and get the old behaviour.
        /// </remarks>
        bool AchievementDone(int achievementId) => false;

        /// <summary>
        /// A single number about the character for an operator this reader has no meaning of its
        /// own for, such as <c>Oa</c> (achievement points) or <c>SC</c> (the server's game type).
        /// Null when the facts do not know it, which leaves the term unjudged.
        /// </summary>
        /// <remarks>
        /// Defaulted, like <see cref="AchievementDone"/>, so that everything that only judges
        /// quests keeps the behaviour it had: an operator nobody answers is let through and named.
        /// </remarks>
        long? Scalar(string op) => null;

        /// <summary>
        /// How many of one thing the character has done or holds, for the operators written as
        /// <c>OP&gt;key,n</c>: <c>PO</c> an item held, <c>Ef</c> a monster beaten with a challenge
        /// won, <c>EM</c> a monster beaten, <c>EH</c> a challenge validated.
        /// </summary>
        /// <remarks>
        /// <paramref name="flag"/> is the third value some of them carry — <c>EM&gt;147,0,d</c>, "in
        /// its dungeon" — and is empty otherwise. Null when the facts do not know it.
        /// </remarks>
        long? Count(string op, long key, string flag) => null;

        /// <summary>
        /// A term whose value is a word rather than a number: <c>PX=A</c>, the account's
        /// administrator rights, and <c>PN~Silaisie</c>, the character's name, which only some
        /// items carry. <paramref name="comparison"/> is the one written, <c>~</c> included (the
        /// client's equal ignoring case). Null when the facts do not know it.
        /// </summary>
        bool? Text(string op, char comparison, string value) => null;
    }

    /// <summary>One term of a condition: <c>Ef&gt;3567,0</c> is Ef, '&gt;', ["3567", "0"].</summary>
    public sealed class CriterionTerm
    {
        public CriterionTerm(string op, char comparison, IReadOnlyList<string> values)
        {
            Op = op;
            Comparison = comparison;
            Values = values;
        }

        public string Op { get; }
        public char Comparison { get; }
        public IReadOnlyList<string> Values { get; }

        /// <summary>The first value as a number, or zero when it is not one.</summary>
        public long Key => Values.Count > 0 && long.TryParse(Values[0], out long n) ? n : 0;

        /// <summary>The second value as a number, or -1 when there is none.</summary>
        public long Threshold => Values.Count > 1 && long.TryParse(Values[1], out long n) ? n : -1;

        /// <summary>The third value, <c>d</c> in <c>EM&gt;147,0,d</c>, or empty.</summary>
        public string Flag => Values.Count > 2 ? Values[2] : "";

        public override string ToString() => $"{Op}{Comparison}{string.Join(",", Values)}";
    }

    /// <summary>What came of judging a condition.</summary>
    public readonly struct CriterionVerdict
    {
        public CriterionVerdict(bool met, IReadOnlyList<string> skipped, bool broke = false)
        {
            Met = met;
            Skipped = skipped;
            Broke = broke;
        }

        /// <summary>
        /// True when the string could not be read as a condition at all.
        /// </summary>
        /// <remarks>
        /// Kept apart from <see cref="Skipped"/> because the two mean opposite things about this
        /// code. An operator this engine does not model is expected and permanent — there are 23 of
        /// them and no plan to support alignment. A condition that will not parse is a bug in this
        /// class or a change in the client's format, and it should be shouted about rather than
        /// counted alongside the ordinary gaps. Every one of the 1,976 conditions in the catalogue
        /// parses today.
        /// </remarks>
        public bool Broke { get; }

        /// <summary>Whether the character may be offered the quest.</summary>
        public bool Met { get; }

        /// <summary>
        /// The operators in the condition that this engine cannot judge, and therefore let through.
        /// </summary>
        /// <remarks>
        /// Reported rather than swallowed, because a quest offered on a condition that was only
        /// half read is a different thing from one offered on a condition that passed, and only the
        /// caller knows whether that matters. The editor shows it; the server logs it once.
        /// </remarks>
        public IReadOnlyList<string> Skipped { get; }

        /// <summary>True when every term was understood.</summary>
        public bool FullyJudged => Skipped.Count == 0;
    }

    /// <summary>
    /// Reads and judges one of Ankama's criterion strings.
    /// </summary>
    /// <remarks>
    /// Named for quests because that is where it was first needed, but the language is shared: an
    /// achievement's objectives are written in exactly the same one, brackets and bare <c>!</c>
    /// and all. The only difference is which operators turn up — quests lean on <c>PL</c> and
    /// <c>Qf</c>, achievements on <c>OA</c> and <c>Ef</c> — so the reader is common and the set of
    /// operators it understands is a single list.
    ///
    /// Ankama writes the whole thing as one string per quest, and the grammar was measured over all
    /// 1,976 of them rather than assumed:
    ///
    /// <code>
    ///   condition := term | condition '&amp;' condition | condition '|' condition | '(' condition ')'
    ///   term      := OP CMP VALUE (',' VALUE)*
    ///   OP        := two letters      29 of them in use
    ///   CMP       := '=' | '!' | '&gt;' | '&lt;'
    /// </code>
    ///
    /// Three things about that are easy to get wrong and were checked:
    ///
    /// <b>Not-equal is <c>!</c> on its own, never <c>!=</c>.</b> <c>Qa!496</c> means "quest 496 is
    /// not active". There is not one <c>!=</c> in the whole file, and reading <c>Qf!55</c> as if the
    /// <c>!</c> were noise would inverte 236 conditions.
    ///
    /// <b>There are brackets, and they nest three deep.</b> 170 quests use them. A flat left-to-right
    /// reader would get <c>PL&gt;8&amp;((Pm=69207040&amp;(Qc=715|Qo=4594))|…)</c> wrong.
    ///
    /// <b>Precedence turns out not to matter, but is implemented anyway.</b> 168 conditions mix
    /// <c>&amp;</c> and <c>|</c>, and in every one of them the mixing is bracketed explicitly — only
    /// 7 have a bare <c>|</c> at the top level and those bracket their <c>&amp;</c> groups. So the
    /// data never relies on it. <c>&amp;</c> binds tighter here, as it does in C, which is the
    /// reading that agrees with all 168.
    ///
    /// <b>What it cannot judge, it lets through and says so.</b> Seven operators are understood —
    /// <c>PL Qf Qa Qc Qo Pm OA</c> — and the six that quests use cover every term of 935 of the
    /// 1,976 start conditions. The rest
    /// need alignment, guild rank, server flags and other things this emulator does not model at
    /// all. Refusing those would mean 53% of quests could never be started by anybody, which is a
    /// worse answer than offering them slightly early; the terms that <em>are</em> understood in
    /// those conditions are still enforced, and <see cref="CriterionVerdict.Skipped"/> names the
    /// ones that were not.
    ///
    /// <b>Beyond its own seven, the facts can answer.</b> <see cref="IQuestFacts.Scalar"/> and
    /// <see cref="IQuestFacts.Count"/> let whoever holds the character's state judge the rest —
    /// the achievement engine answers items held, monsters beaten, challenges validated, the
    /// server type; the quest log answers <c>Ad</c>, today's Almanax entry. An operator nobody
    /// answers is let through and named, as before.
    /// </remarks>
    public static class QuestCriterion
    {
        /// <summary>Judges a condition. An empty condition is met.</summary>
        public static CriterionVerdict Judge(string criterion, IQuestFacts facts)
        {
            var skipped = new List<string>();
            if (string.IsNullOrWhiteSpace(criterion))
            {
                return new CriterionVerdict(true, skipped);
            }

            var reader = new Reader(criterion, facts, skipped);
            try
            {
                bool met = reader.Condition();

                // Trailing rubbish means the string was not what this grammar says it is, and a
                // half-read condition that reports a clean verdict is the worst of both.
                if (!reader.Done)
                {
                    skipped.Add(criterion.Substring(reader.At));
                    return new CriterionVerdict(true, skipped, broke: true);
                }

                return new CriterionVerdict(met, skipped);
            }
            catch (FormatException)
            {
                skipped.Add(criterion);
                return new CriterionVerdict(true, skipped, broke: true);
            }
        }

        /// <summary>
        /// The terms of a condition, in the order they are written, without judging anything.
        /// </summary>
        /// <remarks>
        /// For the questions asked of a condition rather than of a character: which quests,
        /// monsters or items an achievement is waiting on, and which number its progress bar
        /// counts. The brackets and connectives are skipped, since none of those questions
        /// depends on them.
        /// </remarks>
        public static List<CriterionTerm> Terms(string criterion)
        {
            var terms = new List<CriterionTerm>();
            if (string.IsNullOrEmpty(criterion)) return terms;

            int at = 0;
            while (at + 2 < criterion.Length)
            {
                if (!char.IsLetter(criterion[at]) || !char.IsLetter(criterion[at + 1])
                    || criterion[at + 2] is not ('=' or '!' or '>' or '<' or 'E' or '~'))
                {
                    at++;
                    continue;
                }

                string op = criterion.Substring(at, 2);
                char comparison = criterion[at + 2];
                at += 3;

                int start = at;
                while (at < criterion.Length && criterion[at] is not ('&' or '|' or '(' or ')')) at++;
                terms.Add(new CriterionTerm(op, comparison is 'E' or '~' ? '=' : comparison,
                                            criterion.Substring(start, at - start).Split(',')));
            }

            return terms;
        }

        /// <summary>Whether this engine knows what an operator means.</summary>
        /// <summary>
        /// The server's clock, read by <c>SH</c> and <c>Sh</c>. One clock for the whole server: the almanax and
        /// the seasonal events read it through <c>Almanax.Clock</c>, which forwards here, so a test
        /// that sets the hour sets it for every criterion at once.
        /// </summary>
        /// <remarks>
        /// The default clock is the real one moved by <see cref="ClockShift"/>, so the test harness
        /// can play a quest that waits for 19:00 or the 16th of the month at any time of day.
        /// </remarks>
        public static Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow.AddTicks(System.Threading.Interlocked.Read(ref _shiftTicks)).ToLocalTime();

        private static long _shiftTicks;

        /// <summary>
        /// How far the server's default <see cref="Clock"/> runs ahead of (or behind) the real one.
        /// Zero unless the test harness moved it; process-wide, never saved, so a restart resets it.
        /// The shifted clock keeps ticking.
        /// </summary>
        public static TimeSpan ClockShift
        {
            get => TimeSpan.FromTicks(System.Threading.Interlocked.Read(ref _shiftTicks));
            set => System.Threading.Interlocked.Exchange(ref _shiftTicks, value.Ticks);
        }

        /// <summary>
        /// The moment the age of an item or a criminal's return is judged at: now, moved by
        /// <see cref="ClockShift"/>. Only the reading moves, never the date an item is stamped with,
        /// so a wait can be tested by moving the clock and putting it back.
        /// </summary>
        public static DateTimeOffset Now => DateTimeOffset.UtcNow + ClockShift;

        /// <summary>
        /// Moves the default clock so that it reads <paramref name="parisTime"/> on Paris's clock
        /// now, and keeps ticking from there. Throws <see cref="ArgumentException"/> for an hour
        /// Paris skips when the clocks go forward.
        /// </summary>
        public static void ShiftClockTo(DateTime parisTime)
        {
            var utc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(parisTime, DateTimeKind.Unspecified), Paris);
            ClockShift = utc - DateTime.UtcNow;
        }

        /// <summary>
        /// <paramref name="moment"/> on Paris's clock: UTC and local instants converted, unspecified
        /// ones taken as already on it (see <see cref="ServerHour"/>).
        /// </summary>
        public static DateTime OnParisClock(DateTime moment) => moment.Kind switch
        {
            DateTimeKind.Utc => TimeZoneInfo.ConvertTimeFromUtc(moment, Paris),
            DateTimeKind.Local => TimeZoneInfo.ConvertTime(new DateTimeOffset(moment), Paris).DateTime,
            _ => moment,
        };

        private static readonly TimeZoneInfo Paris = FindParis();

        private static TimeZoneInfo FindParis()
        {
            foreach (string id in new[] { "Europe/Paris", "Romance Standard Time" })
            {
                try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
                catch (TimeZoneNotFoundException) { }
                catch (InvalidTimeZoneException) { }
            }
            return TimeZoneInfo.Utc;
        }

        /// <summary>
        /// The hour (0 to 23) of <paramref name="moment"/> on Paris's clock (Ankama's server time).
        /// UTC and local instants are converted to Europe/Paris; unspecified instants are treated as
        /// already on Paris's clock so tests constructing plain <see cref="DateTime"/> values do not
        /// depend on the host machine's timezone.
        /// </summary>
        public static int ServerHour(DateTime moment) => OnParisClock(moment).Hour;

        public static bool Understands(string op) => op switch
        {
            "PL" or "Qf" or "Qa" or "Qc" or "Qo" or "Pm" or "OA" or "SH" or "Sh" => true,
            _ => false,
        };

        /// <summary>
        /// A recursive-descent reader over one condition.
        /// </summary>
        /// <remarks>
        /// A struct-free nested class rather than a regular expression because of the brackets: a
        /// pattern can find the terms but cannot tell which of them an <c>|</c> three levels down
        /// belongs to, and that is the whole difficulty.
        /// </remarks>
        private sealed class Reader
        {
            private readonly string _text;
            private readonly IQuestFacts _facts;
            private readonly List<string> _skipped;

            public Reader(string text, IQuestFacts facts, List<string> skipped)
            {
                _text = text;
                _facts = facts;
                _skipped = skipped;
            }

            public int At { get; private set; }

            public bool Done => At >= _text.Length;

            /// <summary>The whole thing: a run of AND groups joined by OR.</summary>
            public bool Condition()
            {
                bool value = AndGroup();
                while (Peek() == '|')
                {
                    At++;

                    // No short-circuit: the right-hand side is read even when the answer is already
                    // known, so that whatever it skips still gets reported. Skipping quietly is the
                    // failure this class is written to avoid.
                    bool right = AndGroup();
                    value = value || right;
                }

                return value;
            }

            private bool AndGroup()
            {
                bool value = Single();
                while (Peek() == '&')
                {
                    At++;
                    bool right = Single();
                    value = value && right;
                }

                return value;
            }

            private bool Single()
            {
                if (Peek() == '(')
                {
                    At++;
                    bool inside = Condition();
                    if (Peek() != ')') throw new FormatException("unclosed bracket");
                    At++;
                    return inside;
                }

                return Term();
            }

            private bool Term()
            {
                int start = At;

                // Two letters, and they are case sensitive: Pa and PA are different operators, and
                // so are Pj and PJ.
                if (At + 2 > _text.Length || !char.IsLetter(_text[At]) || !char.IsLetter(_text[At + 1]))
                {
                    throw new FormatException("expected an operator");
                }

                string op = _text.Substring(At, 2);
                At += 2;

                if (Done) throw new FormatException("operator with nothing after it");
                char comparison = _text[At];

                // Four comparisons, and then E, which appears exactly twice in the whole catalogue
                // — POE14271 and POE11563 — where every other PO term uses =, ! or >. It is
                // Ankama's typo, not a fifth comparison, and it is accepted here only so that two
                // conditions are not thrown away over it. PO is not understood anyway.
                //
                // And ~, the client's equal ignoring case, which only items carry: five of them,
                // all «PN~» and a character's name, «PN~Silaisie&BI=1» on the Amuleto de Jiva.
                // Not read, it broke the whole condition, and a broken condition is let through.
                if (comparison is not ('=' or '!' or '>' or '<' or 'E' or '~'))
                {
                    throw new FormatException("bad comparison");
                }

                At++;

                // One value, or several separated by commas. Usually a number, but not always:
                // PJ>a,199 in quest 1751 starts with a letter. Keep each token intact
                // until the operation determines whether it represents a number.
                var values = new List<string>();
                while (true)
                {
                    values.Add(Value());
                    if (Peek() != ',') break;
                    At++;
                }

                if (!Understands(op))
                {
                    // Not one of the reader's own, but the facts may know it: the achievement
                    // engine answers item counts, monster tallies and the like through here.
                    bool? answered = ByFacts(op, comparison, values);
                    if (answered.HasValue) return answered.Value;

                    string term = _text.Substring(start, At - start);
                    if (!_skipped.Contains(term)) _skipped.Add(term);
                    return true;
                }

                // Every understood operator carries a plain number in all 1,976 conditions. One
                // that did not would be a change in the format, and saying so is better than
                // quietly judging it as zero.
                if (!long.TryParse(values[0], out long value))
                {
                    throw new FormatException($"{op} with a value that is not a number");
                }

                return Judge(op, comparison == '~' ? '=' : comparison, value);
            }

            /// <summary>
            /// A term the facts answer, or null when they do not know it.
            /// </summary>
            /// <remarks>
            /// Two shapes, told apart by how many values the term carries. <c>OP&gt;key,n</c> is a
            /// tally compared with n: <c>Ef&gt;3567,0</c> is "monster 3567 beaten at least once".
            /// <c>OP=value</c> is either a number compared with the value — <c>SC=5</c>, the server
            /// type — or, when the facts have no single number for the operator, "holds at least
            /// one": <c>PO=20737</c> is "has item 20737", <c>PO!10207</c> "has none".
            /// </remarks>
            private bool? ByFacts(string op, char comparison, List<string> values)
            {
                // «POE15990,1»: the rikiki wand worn, which is what opens a vilinsekt's hideout
                // («Il suffit d'équiper la baguette Rikiki pour entrer»). PO with E counts what is
                // equipped, asked of the facts as "POE"; the comparison is then '='.
                bool worn = comparison == 'E';
                if (worn) comparison = '=';
                if (worn && op == "PO") op = "POE";

                // JobItemCriterion: "a" means at least one profession. For a strict
                // lower bound it is enough to compare the highest trained level.
                if (op == "PJ" && comparison == '>' && values.Count == 2 && values[0] == "a"
                    && long.TryParse(values[1], out long minimum))
                {
                    long? highest = _facts.Count(op, 0, "a");
                    return highest.HasValue ? highest.Value > minimum : null;
                }

                // A raid's variable, «RV=10,n3_success,1»: its namespace, its name and the value, read whole.
                if (op == "RV") return _facts.Text(op, comparison, string.Join(',', values));

                // A word for a value -- «PX=A», «PN~Silaisie» -- is the facts' to read as it is.
                if (!long.TryParse(values[0], out long first))
                    return values.Count == 1 ? _facts.Text(op, comparison, values[0]) : null;
                if (comparison == '~') comparison = '=';

                // DD>7,31582: more than seven days since item 31582 was received -- the days first,
                // the item second, the other way round from every other OP>key,n. The facts answer
                // Count("DD", item) with the days; DH and DM the same in hours and minutes.
                // Without the item there is no date to count from: «DD<30,21172», the pollen net
                // received less than thirty days ago, is not met by whoever has no net.
                if (op is "DD" or "DH" or "DM" && values.Count >= 2)
                {
                    if (!long.TryParse(values[1], out long item)) return null;
                    if (_facts.Count("PO", item, "") == 0) return false;
                    long? days = _facts.Count(op, item, "");
                    return days.HasValue ? Compare(days.Value, comparison, first) : null;
                }

                // «MK>205259265,306,0»: more than none of the characters of that map stand on that cell,
                // the plates that bring the Qilin of «Sacred Lands» (2157). The cell goes as the flag.
                if (op == "MK" && values.Count >= 3)
                {
                    if (!long.TryParse(values[2], out long standing)) return null;
                    long? there = _facts.Count(op, first, values[1]);
                    return there.HasValue ? Compare(there.Value, comparison, standing) : null;
                }

                if (values.Count >= 2)
                {
                    if (!long.TryParse(values[1], out long threshold)) return null;
                    string flag = values.Count >= 3 ? values[2] : "";
                    long? tally = _facts.Count(op, first, flag);
                    return tally.HasValue ? Compare(tally.Value, comparison, threshold) : null;
                }

                long? scalar = _facts.Scalar(op);
                if (scalar.HasValue) return Compare(scalar.Value, comparison, first);

                long? held = _facts.Count(op, first, "");
                if (!held.HasValue) return null;
                return comparison == '!' ? held.Value == 0 : held.Value > 0;
            }

            /// <summary>Everything up to the next thing that ends a value.</summary>
            private string Value()
            {
                int start = At;
                while (!Done && _text[At] is not ('&' or '|' or '(' or ')' or ',')) At++;
                if (At == start) throw new FormatException("expected a value");

                return _text.Substring(start, At - start);
            }

            private bool Judge(string op, char comparison, long value)
            {
                switch (op)
                {
                    case "PL":
                        // Strictly greater and strictly less. PL>29 is level 30 and up: the level
                        // the client shows on the quest card is one more than the number here.
                        return Compare(_facts.Level, comparison, value);

                    case "Pm":
                        return Compare(_facts.MapId, comparison, value);

                    // Qf is "finished". Qc is the same question asked by a different name: it holds
                    // quest ids too — 70 of 70 — and it turns up beside Qa in conditions that read
                    // "(Qa=890|Qc=890)", which is "quest 890 is under way or has been done". Read
                    // as anything else that pair means nothing.
                    case "Qf":
                    case "Qc":
                        return Truth(_facts.Finished((int)value), comparison);

                    case "Qa":
                        return Truth(_facts.Active((int)value), comparison);

                    // Qo holds objective ids — 116 of 116 — with the client's four words for them
                    // (ui.grimoire.quest.objective pending / notPending / done / notDone), as
                    // PlayerCriteria reads them: '>' is "ticked off" -- "(Qa=1523&Qo>8635)|Qf=1523",
                    // a quest under way and past a given point, or over --, '<' "not ticked off
                    // yet" -- the world graph's passages open between two objectives,
                    // «(Qo>7357&Qo<7374)» --, '=' "in hand now" and '!' "not in hand". The 44 '='
                    // say so themselves: «(Qo=15210|(Qo>15210&PO=21858))» is the objective in hand,
                    // or done with its item; «Qc=458|Qo=3147», the dopeul hunt done or under way.
                    case "Qo":
                        return comparison switch
                        {
                            '>' => _facts.ObjectiveDone((int)value),
                            '<' => !_facts.ObjectiveDone((int)value),
                            '!' => !_facts.ObjectivePending((int)value),
                            _ => _facts.ObjectivePending((int)value),
                        };

                    // OA is "achievement obtained", and it is the commonest operator in the whole
                    // achievement catalogue: 2,157 objectives use it. Achievement 8520 is nothing
                    // but (OA=8518) and (OA=8519) — a badge for having the two badges.
                    case "OA":
                        return Truth(_facts.AchievementDone((int)value), comparison);

                    // SH is Ankama's server-clock hour, 0 to 23 on Paris's clock: quest 679's
                    // «(Pm=54171466&(SH>19|SH<8))|(Pm=54171978&SH>7&SH<20)» (night 20h-8h / day
                    // 8h-20h) and world-graph passages' «SH=1|SH=13». Not in the client's
                    // ItemCriterionFactory (mw.ood), where DayCriterion (Sd) and MonthCriterion (SG)
                    // read server wall-clock time via TimeManager (elc.zga).
                    case "SH":
                        return Compare(ServerHour(Clock()), comparison, value);

                    // Sh is the server's hour, 0 to 23. It is not one of the client's operators --
                    // its criterion factory has no hour -- and it is only ever written on spawns,
                    // which the client never judges: Dauredine (2685) in «Le temps des fleurs» moves
                    // between four maps of the Jour présent every six hours.
                    case "Sh":
                        return Compare(Clock().Hour, comparison, value);

                    default:
                        return true;
                }
            }

            private static bool Compare(long have, char comparison, long value) => comparison switch
            {
                '=' => have == value,
                '!' => have != value,
                '>' => have > value,
                '<' => have < value,
                _ => true,
            };

            /// <summary>A yes-or-no fact, where '!' asks for the opposite.</summary>
            private static bool Truth(bool have, char comparison) => comparison == '!' ? !have : have;

            private char Peek() => Done ? '\0' : _text[At];
        }
    }
}
