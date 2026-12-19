using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Jondo.Unity.World.Fights;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// La Source's adventure fights (client 3.8): the monsters that stand at their adventure grade
    /// (<see cref="AdventureMode"/>) brought to the level of the strongest character who fights them,
    /// with the scale formulas the client ships, and the experience its group tooltip promises.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The client does not scale a monster itself: in a fight every number is the server's
    /// (<c>FightMonsterInformation.CreatureLevel</c> is shown as sent). It does ship the scale
    /// formulas, in its <c>luaformulas</c> table, keyed per characteristic by
    /// <c>characteristics.scaleFormulaId</c> and fed the monster's <c>characRatios</c>
    /// (<c>MonsterData.GetCharacRatio</c>, 1.0 for a characteristic it does not list) by
    /// <c>frn::bgbu</c>, a scaler no 3.8.2.5 method calls. They are written here as their Lua reads:
    /// </para>
    /// <list type="bullet">
    /// <item>life (0) and vitality (11), formula 4: <c>max(1, roundToSignificantFigures(floor(ratio *
    /// level^1.625), 2))</c>;</item>
    /// <item>strength (10), wisdom (12), chance (13), agility (14), intelligence (15) and damage
    /// percent (25), formula 5: <c>floor(7 + level^1.26 * ratio)</c>;</item>
    /// <item>movement points (23), formula 3: <c>base + floor(((level - gradeLevel) / 70)^0.77)</c>,
    /// a base of -1 or 0 kept; range (19), formula 12, the same without them;</item>
    /// <item>experience, formula 2 (<c>getEXP</c>, copied in C# by the client's tooltip,
    /// <c>fad::bbxj</c>): below 200, <c>level*100 + level^2*2</c>, a boss
    /// <c>floor((level*100 + level^1.75*2) * level * 0.1 * 1.2 * 0.5)</c>; from 200,
    /// <c>floor(100000 * (1 + (level-200)/100))</c>, a boss 500000.</item>
    /// </list>
    /// <para>
    /// The level: the client's group tooltip (<c>GetMonstersGroupData</c>) shows every monster of an
    /// evolutive subarea at <c>max(min(party level, 200), the level sent)</c>, and its experience
    /// (<c>GetXp</c>) as <c>getEXP(min(party level, 200), isBoss)</c>, whatever level was sent. So a
    /// monster here fights at <c>max(min(strongest, 200), its adventure grade's level)</c>, 25 (30 for
    /// a boss) at the least, which keeps formulas 3 and 12 defined (they are not below their grade's
    /// level), and pays <c>getEXP(min(strongest, 200))</c>. The adventure grade is the base of
    /// formulas 3 and 12 (<c>stat_base</c>, <c>monster_grade_level</c>; no hidden level exists in
    /// the client data). That base and the use of these formulas by the official server are
    /// INFERRED: no 3.8 capture shows a scaled monster (wave1-adventure-formula.md, section 5).
    /// </para>
    /// <para>
    /// Kept at the grade's value, as no formula covers them (scaleFormulaId 0): action points, the
    /// resistances, the grade's own AP and MP dodge and its tackle bonuses. Covered by a formula but
    /// not applied, because the engine reads none of them off a monster's grade: vitality (a
    /// monster's life is its <c>lifePoints</c>), range and damage percent. Initiative, dodge and
    /// tackle follow the scaled characteristics by the engine's own rules
    /// (<c>FightHandler.BuildMonsterFighter</c>).
    /// </para>
    /// <para>
    /// Who counts: the players' characters on the blue side, a bot playing one included; not a
    /// monster on their side (an ally, one they play by hand as Joris in Zuhul's quest fights, a
    /// companion), a summon or a double. Only the red side's monsters at their adventure grade
    /// scale, so Zuhul (8427), who has none (<see cref="AdventureMode.AdventureGradeIndex(MobSpawnManager.MonsterData)"/>),
    /// keeps the quest version his npc_fights row writes on the terraces of subarea 1164, and an
    /// ally keeps its own grade. The level is set when the fight is created, again when the room's
    /// monsters are rebuilt for a join or a leave, and last when the fight starts; every later wave
    /// comes at the level the fight started with.
    /// </para>
    /// </remarks>
    public static class AdventureScaling
    {
        /// <summary>The highest level the client's tooltip scales to: <c>min(level, 200)</c>.</summary>
        public const int LevelCap = 200;

        // The client's characteristics ids, as its characteristics table numbers them.
        private const int HitPointsStat = 0, StrengthStat = 10, WisdomStat = 12, ChanceStat = 13,
                          AgilityStat = 14, IntelligenceStat = 15;

        /// <summary>The level each fight's monsters were last brought to, by fight.</summary>
        private static readonly ConditionalWeakTable<FightInstance, StrongBox<int>> _fightLevels = new();

        /// <summary>The strongest level each monster was brought to, so a fighter is not rebuilt twice for one level.</summary>
        private static readonly ConditionalWeakTable<Fighter, StrongBox<int>> _scaledTo = new();

        private static readonly ConcurrentDictionary<int, IReadOnlyDictionary<int, double>> _ratios = new();

        // ─── The client's formulas ──────────────────────────────────────────────

        /// <summary>luaformula 2, <c>getEXP(level, boss)</c>: what a monster pays at that level.</summary>
        public static long Experience(int level, bool boss)
        {
            if (level < 200)
                return boss
                    ? (long)Math.Floor((level * 100 + Math.Pow(level, 1.75) * 2) * level * 0.1 * 1.2 * 0.5)
                    : (long)(level * 100 + Math.Pow(level, 2) * 2);
            return (long)Math.Floor((boss ? 500000 : 100000) * (1 + (level - 200) / 100.0));
        }

        /// <summary>luaformula 4, life and vitality: <c>max(1, roundToSignificantFigures(floor(ratio * level^1.625), 2))</c>.</summary>
        public static int Life(int level, double ratio)
            => (int)Math.Max(1, RoundToSignificantFigures(Math.Floor(ratio * Math.Pow(level, 1.625)), 2));

        /// <summary>luaformula 5, the characteristics and damage percent: <c>floor(7 + level^1.26 * ratio)</c>.</summary>
        public static int Characteristic(int level, double ratio)
            => (int)Math.Floor(7 + Math.Pow(level, 1.26) * ratio);

        /// <summary>
        /// luaformula 12, range: <c>base + floor(((level - gradeLevel) / 70)^0.77)</c>. Below the
        /// grade's level the Lua takes the power of a negative number, which is no number: the
        /// grade's points stay.
        /// </summary>
        public static int Points(int level, int stat, int gradeLevel)
        {
            if (level <= gradeLevel) return stat;
            return stat + (int)Math.Floor(Math.Pow((level - gradeLevel) / 70.0, 0.77));
        }

        /// <summary>
        /// luaformula 3, movement points: formula 12 with its bypass. A base of -1 is kept, as its
        /// code does («-1pm remains -1pm : no scale, no boostable»), and a base of 0 too, as its
        /// comment says («monsters with 0 pm remains 0 pm : no scale») though its code does not:
        /// the adventure bosses 8383 and 8421 have 0 movement points in every grade, their
        /// level-220 ones included, and the code would let them walk from level 100 on.
        /// </summary>
        public static int MovementPoints(int level, int stat, int gradeLevel)
            => stat is -1 or 0 ? stat : Points(level, stat, gradeLevel);

        /// <summary>The Lua's <c>roundToSignificantFigures</c>, its <c>roundToNearest</c> rounding a half up.</summary>
        private static double RoundToSignificantFigures(double number, int figures)
        {
            if (number == 0) return 0;
            double digits = Math.Ceiling(Math.Log(Math.Abs(number)) / Math.Log(10));
            if (digits <= figures) return number;
            double magnitude = Math.Floor(Math.Pow(10, Math.Floor(digits - figures)));
            double scaled = number / magnitude;
            double rounded = scaled - Math.Floor(scaled) >= 0.5 ? Math.Ceiling(scaled) : Math.Floor(scaled);
            return rounded * magnitude;
        }

        /// <summary><c>MonsterData.GetCharacRatio</c>: the monster's ratio for a characteristic, 1.0 when it lists none.</summary>
        public static double Ratio(IReadOnlyDictionary<int, double> ratios, int stat)
            => ratios != null && ratios.TryGetValue(stat, out double ratio) ? ratio : 1.0;

        /// <summary>
        /// A grade's sheet brought to the level of the strongest character, in place, and returned:
        /// a fresh copy, as <see cref="DatabaseManager.GetMonsterGradeStats"/> gives one per call.
        /// </summary>
        /// <param name="grade">The monster's adventure grade.</param>
        /// <param name="ratios">Its <c>characRatios</c>, characteristic to ratio.</param>
        /// <param name="boss">Whether it is a boss (its template's IsBoss flag), for the experience.</param>
        /// <param name="strongest">The strongest character's level, capped at 200 here.</param>
        public static MonsterGradeStats ScaleGrade(MonsterGradeStats grade, IReadOnlyDictionary<int, double> ratios,
                                                   bool boss, int strongest)
        {
            int party = Math.Clamp(strongest, 1, LevelCap);
            int gradeLevel = grade.Level;
            int level = Math.Max(party, gradeLevel);
            grade.Level = level;
            grade.LifePoints = Life(level, Ratio(ratios, HitPointsStat));
            grade.MovementPoints = MovementPoints(level, grade.MovementPoints, gradeLevel);
            grade.Strength = Characteristic(level, Ratio(ratios, StrengthStat));
            grade.Intelligence = Characteristic(level, Ratio(ratios, IntelligenceStat));
            grade.Chance = Characteristic(level, Ratio(ratios, ChanceStat));
            grade.Agility = Characteristic(level, Ratio(ratios, AgilityStat));
            grade.Wisdom = Characteristic(level, Ratio(ratios, WisdomStat));
            grade.GradeXp = (int)Experience(party, boss);
            return grade;
        }

        // ─── The monster's ratios ───────────────────────────────────────────────

        /// <summary>A monster's <c>characRatios</c> from its template; none, so 1.0 for all, when it has none.</summary>
        public static IReadOnlyDictionary<int, double> RatiosOf(int monsterId)
            => _ratios.GetOrAdd(monsterId, id =>
            {
                try
                {
                    using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
                    connection.Open();
                    using var command = connection.CreateCommand();
                    command.CommandText = "SELECT Data FROM MonsterTemplates WHERE Id = $id;";
                    command.Parameters.AddWithValue("$id", id);
                    return command.ExecuteScalar() is string data ? ReadRatios(data) : new Dictionary<int, double>();
                }
                catch (Exception)
                {
                    return new Dictionary<int, double>();
                }
            });

        /// <summary>
        /// The <c>characRatios</c> of a template's data: a list of <c>[characteristic, ratio]</c>
        /// pairs, each wrapped as the client's tables wrap their lists (<c>{"Array": [...]}</c>).
        /// </summary>
        internal static IReadOnlyDictionary<int, double> ReadRatios(string templateData)
        {
            var ratios = new Dictionary<int, double>();
            try
            {
                using var doc = JsonDocument.Parse(templateData);
                if (doc.RootElement.ValueKind != JsonValueKind.Object
                    || !doc.RootElement.TryGetProperty("characRatios", out var list)) return ratios;
                foreach (var entry in Unwrap(list).EnumerateArray())
                {
                    var pair = Unwrap(entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty("values", out var values) ? values : entry);
                    if (pair.ValueKind != JsonValueKind.Array || pair.GetArrayLength() < 2) continue;
                    ratios[(int)pair[0].GetDouble()] = pair[1].GetDouble();
                }
            }
            catch (Exception)
            {
                // A template it cannot read scales at the client's default ratio, 1.0.
            }
            return ratios;

            static JsonElement Unwrap(JsonElement element)
                => element.ValueKind == JsonValueKind.Object && element.TryGetProperty("Array", out var inner) ? inner : element;
        }

        // ─── The fight ──────────────────────────────────────────────────────────

        /// <summary>
        /// The strongest character's level on the players' side, capped at 200; zero when no
        /// character fights there.
        /// </summary>
        public static int StrongestLevel(FightInstance fight)
            => Math.Min(LevelCap, fight.Azul.Where(Counts).Select(f => f.Level).DefaultIfEmpty(0).Max());

        /// <summary>Whether a fighter's level counts for the fight's: a character, not a monster, a summon or a double.</summary>
        internal static bool Counts(Fighter fighter) => !fighter.IsMonster && !fighter.EsInvocado && !fighter.EsIlusion;

        /// <summary>The level a fight's monsters were brought to; zero when it is no adventure fight.</summary>
        public static int LevelOf(FightInstance fight)
            => fight != null && _fightLevels.TryGetValue(fight, out var level) ? level.Value : 0;

        /// <summary>A fight just created: see <see cref="Apply"/>.</summary>
        public static void OnFightCreated(FightInstance fight) => Apply(fight);

        /// <summary>
        /// On an adventure map, every monster of the red side at its adventure grade brought to the
        /// strongest character's level (each rebuilt from its grade, so a level that went down
        /// takes it down again). The level, or zero when the fight is not in adventure mode.
        /// </summary>
        public static int Apply(FightInstance fight)
        {
            if (fight == null || !AdventureMode.IsAdventureMap(fight.RoleplayMapId)) return 0;
            return ScaleMonsters(fight);
        }

        /// <summary><see cref="Apply"/> without the map's check.</summary>
        internal static int ScaleMonsters(FightInstance fight)
        {
            int level = StrongestLevel(fight);
            if (level <= 0) return 0;
            _fightLevels.AddOrUpdate(fight, new StrongBox<int>(level));

            int scaled = 0;
            foreach (var monster in fight.Rojo.Where(f => f.IsMonster && !f.EsInvocado).ToList())
            {
                if (_scaledTo.TryGetValue(monster, out var at) && at.Value == level) continue;
                if (ScaleFighter(monster, level)) scaled++;
            }
            if (scaled > 0)
            {
                // Their initiative is the scaled one now. The turn list is built as each fighter
                // comes in, before this, and a fight starts with the list it has: while placing,
                // it is built again so the list shown and the first turn follow the scaled sheets.
                if (fight.State == FightState.Placement) fight.UpdateTurnOrder();
                Program.LogDebug($"[Adventure] Fight #{fight.FightId}: {scaled} monster(s) at the level of the " +
                                 $"strongest character, {level}.");
            }
            return level;
        }

        /// <summary>
        /// A monster that comes later in an adventure fight (a wave, a waiting boss), at the level its
        /// fight's monsters were brought to. Nothing for any other fight.
        /// </summary>
        public static void OnArrival(FightInstance fight, Fighter monster)
        {
            int level = LevelOf(fight);
            if (level > 0 && monster is { IsMonster: true, EsInvocado: false }) ScaleFighter(monster, level);
        }

        /// <summary>
        /// One monster rebuilt from its adventure grade at that level: its sheet as
        /// <see cref="Handlers.FightHandler.BuildMonsterFighter"/> makes it from the scaled grade (the
        /// server's hardcore factor, dodge and tackle included), its life full. False, and nothing
        /// changed, when it does not stand at an adventure grade.
        /// </summary>
        internal static bool ScaleFighter(Fighter monster, int strongest)
        {
            var data = MobSpawnManager.GetMonsterData(monster.MonsterId);
            if (data == null || AdventureMode.AdventureGradeIndex(data) != monster.GradeIndex) return false;
            var grade = DatabaseManager.GetMonsterGradeStats(monster.MonsterId, monster.GradeIndex);
            if (grade == null) return false;

            ScaleGrade(grade, RatiosOf(monster.MonsterId), Dreams.IsBoss(monster.MonsterId), strongest);
            var member = new MobSpawnManager.MobMember { Monster = data, GradeIndex = monster.GradeIndex, Level = grade.Level };
            var sheet = Handlers.FightHandler.BuildMonsterFighter(member, monster.Id, monster.CellId, grade);

            monster.Level = sheet.Level;
            monster.MaxHP = monster.CurrentHP = sheet.MaxHP;
            monster.MaxAP = monster.CurrentAP = sheet.MaxAP;
            monster.MaxMP = monster.CurrentMP = sheet.MaxMP;
            monster.Initiative = sheet.Initiative;
            monster.Strength = sheet.Strength;
            monster.Intelligence = sheet.Intelligence;
            monster.Chance = sheet.Chance;
            monster.Agility = sheet.Agility;
            monster.XpReward = sheet.XpReward;
            foreach (int characteristic in SheetCharacteristics)
                monster.Otras[characteristic] = sheet.Otra(characteristic);

            _scaledTo.AddOrUpdate(monster, new StrongBox<int>(strongest));
            return true;
        }

        /// <summary>What the monster's sheet derives from its characteristics: its dodges and removals, its escape and tackle.</summary>
        private static readonly int[] SheetCharacteristics =
        {
            EffectEngine.EsquivaPA, EffectEngine.EsquivaPM, EffectEngine.RetiraPA, EffectEngine.RetiraPM,
            Tackle.EscapeCharacteristic, Tackle.TackleCharacteristic,
        };
    }
}
