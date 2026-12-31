using System;
using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.World.Combat;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// A monster's turn, thought out: what is worth doing, from where, to whom -- and where to
    /// stand when it is done.
    /// </summary>
    /// <remarks>
    /// The turn it replaces walked once toward the nearest enemy and then went down its spell
    /// list in the order of its sheet, casting the first that reached as often as it could and
    /// giving up on any that was out of range or out of sight. So monsters repeated one spell,
    /// stood still behind a pillar, and never moved after attacking.
    ///
    /// This one weighs every spell it can pay for, against every target it can reach, from every
    /// cell its movement points can take it to, and takes the best -- again and again while it
    /// has points. What a spell is worth:
    ///
    ///   damage   the blow as the fight would roughly deal it, against the target's resistance,
    ///            with the zone's other enemies; a kill is worth half the victim's life on top,
    ///            and the weaker the victim the more it is worth -- they all go for the same one
    ///   heal     the life it gives back to the most wounded of its side, if any is wounded
    ///   debuff   AP and MP taken from an enemy that still has them
    ///   buff     once a turn, and only when nothing better is at hand
    ///   summon   once a turn, when a cell next to it is free; a monster whose spell states more
    ///            casts a turn repeats that one spell up to them
    ///
    /// divided by what it costs, and a little less for every cell it has to walk. The fight's
    /// own limits apply: per turn, per target, and the cooldown.
    ///
    /// When it has nothing left worth casting it places itself: a ranged one at the reach of its
    /// best spell and as far from the enemy as that allows, a melee one next to the weakest enemy
    /// it can reach -- where it locks -- and one with little life left and no heal, as far away
    /// as it can get.
    /// </remarks>
    public static partial class MonsterTactics
    {

        /// <summary>One of the monster's spells, as the tactics see it.</summary>
        public sealed class Spell
        {
            public int Id { get; init; }
            public int Grade { get; init; }
            public int Cost { get; init; }
            public int MinRange { get; init; }
            public int MaxRange { get; init; }
            public bool NeedsLineOfSight { get; init; }
            public bool InLine { get; init; }

            /// <summary>
            /// Whether its level casts it along the diagonals (CastInDiagonal): alone, only there --
            /// the client's range is the cross of the two diagonals, and Dark Vlad's Llamas
            /// Diagonales is dodged by standing off them; with <see cref="InLine"/>, along either.
            /// A diagonal cell is as far as one of its offsets, unless the level counts it walked
            /// (<see cref="ProportionalDiagonal"/>).
            /// </summary>
            public bool InDiagonal { get; init; }
            public bool ProportionalDiagonal { get; init; }
            public int PerTurn { get; init; }
            public int PerTarget { get; init; }

            /// <summary>Average base damage of the spell's blow to enemies, and its element.</summary>
            public double Damage { get; init; }
            public ElementType Element { get; init; }

            /// <summary>The cells around the aimed one the blow also reaches: 0 for one cell.</summary>
            public int Zone { get; init; }

            /// <summary>
            /// The blow's row whose zone that is, for its shape: a ring (Salto del Grillete, O2) does
            /// not reach the cell beside the caster, and weighed as a disc of radius 2 the surprised
            /// Tigredón leapt with its only foe in the hole and hit nobody. Null for one cell.
            /// </summary>
            public SpellEffect? ZoneRow { get; init; }

            /// <summary>
            /// Whether a blow row hits the aimed cell itself (shape 'P') besides <see cref="ZoneRow"/>.
            /// The Mastodon Cemetery's 4620 casts 7217, which hits its target in earth (P1) and
            /// the cells round it in air (Q1, a cross without its centre): weighed by the cross
            /// alone, the target was never hit and the spell was never cast.
            /// </summary>
            public bool BlowOnTheAim { get; init; }

            /// <summary>
            /// Whom its blow names when it is for the players of the caster's own side alone and the
            /// caster has no other (<see cref="OwnSideBiters"/>): null for everybody else's spells.
            /// </summary>
            public string? OwnSideBlow { get; init; }

            /// <summary>Whether its blow also hurts the caster's side inside the zone.</summary>
            public bool HurtsAllies { get; init; }

            /// <summary>Life given back to one of its side.</summary>
            public double Heal { get; init; }

            /// <summary>
            /// The heal's row when it reaches a zone, for whom it gives back life to: the Famished
            /// Doll's 712 heals her whole side from her own cell (a circle of 63). Weighed by her
            /// own missing life alone, it was worth nothing and never cast. Null for one cell.
            /// </summary>
            public SpellEffect? HealZoneRow { get; init; }

            /// <summary>AP and MP taken from an enemy.</summary>
            public int Removal { get; init; }

            /// <summary>
            /// The removal's row when it reaches a zone, for whom it takes points from: the Dark
            /// Miner's Desatino de Masas (8161, range 0) takes AP from every enemy in a circle of
            /// eight round him, and the Coralador's Golpe de Coral (1023) MP in a circle of six.
            /// Cast on himself, the removal was weighed on himself, worth nothing, and neither was
            /// ever cast. Null for one cell.
            /// </summary>
            public SpellEffect? RemovalZoneRow { get; init; }

            /// <summary>Points of characteristics given to one of its side.</summary>
            public int Buff { get; init; }

            /// <summary>
            /// Escape (characteristic 78) given to one of its side: worth something only to one an
            /// enemy stands next to. Weighed as any boost, the Tiwabbit Kiafin's Atiwabbo (3783,
            /// 2 AP, +20 escape) was worth eight of its Viento de Pánico per AP with nobody near
            /// him, and the poison was never cast.
            /// </summary>
            public int Escape { get; init; }

            /// <summary>
            /// The masks of its heals and boosts when each of them lands on the aimed cell alone;
            /// none when one reaches a zone. Whom they may be aimed at: the Minotoror's Semillas
            /// Mágicas boosts an allied summon only («j»), and aimed at one of his companions it
            /// was six AP spent on nothing, every turn.
            /// </summary>
            public IReadOnlyList<string> SupportMasks { get; init; } = Array.Empty<string>();

            /// <summary>Whether its heals and boosts, aimed at that one of its side, reach him (<see cref="SupportMasks"/>).</summary>
            public bool Supports(Fighter caster, Fighter ally)
                => SupportMasks.Count == 0 || SupportMasks.Any(mask => EffectEngine.CumpleLaMascara(caster, ally, mask));

            public bool Summons { get; init; }

            /// <summary>
            /// What a spell of pure mechanics is worth -- a state, a glyph, a teleport, a sub-cast,
            /// nothing that hurts or heals: the boss's own moves, which scored nothing and were
            /// never cast. Cast once a turn, on the enemy when its rows are for enemies
            /// (<see cref="UtilityOnEnemies"/>), on itself otherwise.
            /// </summary>
            public double Utility { get; init; }

            /// <summary>
            /// The masks of its mechanics that name one of its side by template, each landing on the
            /// aimed cell alone: whom it is aimed at instead of itself. The age-old minogolem's
            /// Sustitución swaps him with the salt, gold or blood one ("a,F3743,*E200"...), and cast
            /// on himself -- out of its range of one to sixty-three -- it was never cast.
            /// </summary>
            public IReadOnlyList<string> UtilityAllyMasks { get; init; } = Array.Empty<string>();

            /// <summary>
            /// Whether a mask aimed at one of its side holds for this caster and that fighter, the
            /// caster's own conditions (the starred ones) with it.
            /// </summary>
            public bool UtilityReaches(Fighter caster, Fighter ally)
                => UtilityAllyMasks.Any(mask => EffectEngine.CumpleLaMascara(caster, ally, mask)
                                                && EffectEngine.CasterQualifies(caster, mask));

            /// <summary>
            /// The masks of its mechanics when they are for its side and can never be for the caster:
            /// «g», one of its side but not himself, or a spell cast from one cell away at least.
            /// Whom it is aimed at instead of itself. The Tynrils' Forca swaps one with another of
            /// his side («g», one to sixty-three cells), and aimed at himself it was never cast: in
            /// the game each of them changes places with another every turn.
            /// </summary>
            public IReadOnlyList<string> UtilityOwnSideMasks { get; init; } = Array.Empty<string>();

            /// <summary>Whether one of those masks names that fighter of its side.</summary>
            public bool UtilityReachesOwnSide(Fighter caster, Fighter ally)
                => ally != caster && UtilityOwnSideMasks.Any(mask => EffectEngine.CumpleLaMascara(caster, ally, mask));

            /// <summary>
            /// Whether those masks put a condition on the caster: a step of the boss's own script,
            /// cast when its state says so and before anything else of the turn.
            /// </summary>
            public bool UtilityScripted => NamedAllyStep || UtilityAllyMasks.Any(mask => mask.Contains('*'));

            /// <summary>
            /// A blow that spares its own side with a state for one of its side it names on the aimed
            /// cell: aimed at that one, as a step of the boss's script, and the blow round him on top.
            /// </summary>
            public bool NamedAllyStep { get; init; }

            /// <summary>
            /// Whether it eats a summon and rewards its caster (<see cref="Handlers.FightHandler.EatsSummons"/>):
            /// aimed at an enemy's summon only, and as many times a turn as its level allows.
            /// </summary>
            public bool EatsSummons { get; init; }

            /// <summary>
            /// Whether it kills its caster and costs more than his own AP: what he ends with once the
            /// fight has given him the rest, before anything else of the turn. The Famished Doll's
            /// Digestión Explosiva (711) costs 8 and she has 4: «arrivée à 8 PA celle-ci explosera
            /// d'elle-même» (Dofus pour les noobs, «Repaire de Skeunk»).
            /// </summary>
            public bool LastAct { get; init; }

            /// <summary>The level asks for a free cell: a leap lands NEXT to its target, never on him.</summary>
            public bool NeedsFreeCell { get; init; }

            /// <summary>
            /// Whether it kills its own caster and is born waiting: a timed blow-up, cast as soon as
            /// it may, whoever it reaches. The Puñeta's Piquete (2601) waits four turns and then hurts
            /// whoever stands eight cells or more from it; weighed by the enemies it reached, it was
            /// worth nothing with the player beside it, and the Puñeta never went off.
            /// </summary>
            public bool BlowsUpOnTimer { get; init; }
            public bool UtilityOnEnemies { get; init; }

            /// <summary>
            /// Whether it is a mark: what it does comes after the turn. Either it only hooks a row on
            /// the enemy it is aimed at -- Tiama's Clarividencia (33369) hooks on its target the cast
            /// of its own second grade at the end of his turn, the Écho put under him --, or its blow
            /// is a spell it casts on the same cell a turn later -- the Melancolía de la Vagabunda's
            /// cage (33018, and 33716 in the adventure), whose circle is hit at her next turn.
            /// Weighed per AP against the blows of this turn it lost: Tiama spent her twelve AP on
            /// four blows and never had the two the mark costs, and the adventure's cage, half her
            /// blows' worth, was never thrown. A mark is kept the AP it costs (<see cref="Next"/>),
            /// as a summon is.
            /// </summary>
            public bool Marks { get; init; }

            /// <summary>
            /// The row of what it does to enemies when that row's zone leaves out the cell it is
            /// aimed at (a ring, a cross without its centre), and nothing else it does to them
            /// lands there: aimed at the enemy, it misses him. Null otherwise. Dungeon 35's 301
            /// casts 2028, a push on a ring (O1) round the aimed cell: aimed at the player, it
            /// pushed its caster and allies round him and never him.
            /// </summary>
            public SpellEffect? UtilityZoneRow { get; init; }

            /// <summary>
            /// The masks of its mechanics on enemies when every one of them asks the target for a
            /// state: whom among the enemies it does anything to. The Mirador's spirits' burn
            /// specials (Combustión Espontánea, 1160 and 951 on «A,E556») only touch one who burns,
            /// and were cast at an enemy who did not, four AP spent on nothing each turn.
            /// </summary>
            public IReadOnlyList<string> UtilityEnemyMasks { get; init; } = Array.Empty<string>();

            /// <summary>Whether its mechanics on enemies do anything to that one (<see cref="UtilityEnemyMasks"/>).</summary>
            public bool UtilityReachesEnemy(Fighter caster, Fighter enemy)
                => UtilityEnemyMasks.Count == 0 || UtilityEnemyMasks.Any(mask => EffectEngine.CumpleLaMascara(caster, enemy, mask));

            /// <summary>Cast on itself only: range zero.</summary>
            public bool OnSelf => MaxRange <= 0;

            /// <summary>
            /// Whether the caster's range adds to the spell's (the level's RangeCanBeBoosted). A
            /// JondoBot's +6 made Ira de Yopuka, a blow of range 1, land from seven cells away.
            /// </summary>
            public bool RangeBoostable { get; init; } = true;

            /// <summary>
            /// Whether what it does depends on where it is cast from, not only on where it is aimed:
            /// a line or a cone drawn from the caster, a push, a pull, a leap, a swap.
            /// </summary>
            public bool DependsOnWhereFrom => _dependsOnWhereFrom ??= Rows.Any(r =>
                DirectionalShapes.Contains((char)r.Forma) || Moving.Contains(r.EffectId));

            private bool? _dependsOnWhereFrom;

            /// <summary>
            /// Whether the spell moves somebody, by its rows or by what they cast: a leap, a swap, a
            /// way back -- Rebobinamiento's, cast by its sub-spell when the turn ends. What it is
            /// worth is where it leaves them, which only playing it on a copy of the fight shows.
            /// </summary>
            public bool Moves => _moves ??= MovesByRows(Rows, 0);

            private bool? _moves;

            internal static bool MovesByRows(IEnumerable<SpellEffect> rows, int depth)
                => rows.Any(r => !r.ForClientOnly
                                 && (Moving.Contains(r.EffectId) || Returning.Contains(r.EffectId)
                                     || (depth < SubCastDepth && EffectEngine.EsDeLaFamiliaDeSublanzar(r.EffectId) && r.DiceNum > 0
                                         && MovesByRows(SpellEffects.De(r.DiceNum, Math.Max(1, r.DiceSide)), depth + 1))));

            /// <summary>
            /// Whether the spell puts or takes a state on its caster, by its rows or by what they
            /// cast: the Pandawa's Comilona, sober to drunk and back; or picks somebody up, which
            /// leaves him Carrying and opens his throws. What it is worth is the spells
            /// the new state opens and changes, which only playing it on a copy of the fight shows.
            /// </summary>
            public bool Switches => _switches ??= SwitchesByRows(Rows, 0);

            private bool? _switches;

            private static bool SwitchesByRows(IEnumerable<SpellEffect> rows, int depth)
                => rows.Any(r => !r.ForClientOnly
                                 && ((r.EffectId is EffectSupport.AddState or EffectSupport.RemoveState && OnCaster(r))
                                     || r.EffectId == EffectSupport.Carry
                                     || (depth < SubCastDepth && EffectEngine.EsDeLaFamiliaDeSublanzar(r.EffectId) && r.DiceNum > 0
                                         && OnCaster(r)
                                         && SwitchesByRows(SpellEffects.De(r.DiceNum, Math.Max(1, r.DiceSide)), depth + 1))));

            /// <summary>
            /// The states the spell puts on its caster, by its rows or by what they cast on him:
            /// Guerra's Bravoure (15249) leaves her Brave (1567).
            /// </summary>
            public IReadOnlyCollection<int> CasterStates => _casterStates ??= CasterStatesByRows(Rows, 0).ToHashSet();

            private HashSet<int>? _casterStates;

            private static IEnumerable<int> CasterStatesByRows(IEnumerable<SpellEffect> rows, int depth)
            {
                foreach (var r in rows)
                {
                    if (r.ForClientOnly || !OnCaster(r)) continue;
                    if (r.EffectId == EffectSupport.AddState && r.Value != 0) yield return r.Value;
                    else if (depth < SubCastDepth && EffectEngine.EsDeLaFamiliaDeSublanzar(r.EffectId) && r.DiceNum > 0)
                        foreach (int state in CasterStatesByRows(SpellEffects.De(r.DiceNum, Math.Max(1, r.DiceSide)), depth + 1))
                            yield return state;
                }
            }

            /// <summary>
            /// Whether the spell puts or takes a state on the caster's own creatures, by its rows or
            /// by what they cast: the Steamer's Evolución, its turret's states II and III. What it is
            /// worth is what the creature does after it, on its turn and to its summoner.
            /// </summary>
            public bool Tends => _tends ??= TendsByRows(Rows, 0);

            private bool? _tends;

            private static bool TendsByRows(IEnumerable<SpellEffect> rows, int depth)
                => rows.Any(r => !r.ForClientOnly
                                 && ((r.EffectId is EffectSupport.AddState or EffectSupport.RemoveState && OnOwnCreature(r))
                                     || (depth < SubCastDepth && EffectEngine.EsDeLaFamiliaDeSublanzar(r.EffectId) && r.DiceNum > 0
                                         && TendsByRows(SpellEffects.De(r.DiceNum, Math.Max(1, r.DiceSide)), depth + 1))));

            /// <summary>Whether a row's mask names the caster's own creatures: P, or its side with a template.</summary>
            private static bool OnOwnCreature(SpellEffect row)
            {
                var parts = (row.TargetMask ?? "").Split(',').Select(p => p.Trim()).ToList();
                return parts.Contains("P") || (parts.Contains("a") && parts.Any(p => p.Length > 1 && p[0] == 'F' && char.IsDigit(p[1])));
            }

            /// <summary>Whether a row's mask names the caster: C, or c in its zone.</summary>
            private static bool OnCaster(SpellEffect row)
                => (row.TargetMask ?? "").Split(',').Any(p => p.Trim() is "C" or "c");

            /// <summary>The turns between two casts of it: Ira de Yopuka's three.</summary>
            public int Interval { get; init; }

            /// <summary>
            /// Whether it may be cast through the portals: not when its level forbids it
            /// (PortalProjectionForbidden), nor when it switches portals off -- Neutral aimed at one
            /// switches it off (FightHandler.Projection).
            /// </summary>
            public bool ThroughPortals { get; init; } = true;

            /// <summary>
            /// Whether it lays a portal (1181): Portal, Errancia, Exilio. Worth nothing alone, it
            /// is worth the casts through the network it makes.
            /// </summary>
            public bool LaysPortals => Rows.Any(r => r.EffectId == EffectEngine.ColocaUnPortal);

            /// <summary>How far the spell reaches in this caster's hands.</summary>
            public int ReachFor(Fighter caster) => MaxRange + (RangeBoostable ? Math.Max(0, caster.Range) : 0);

            /// <summary>
            /// The spell's own rows, as the effect engine reads them. A class spell -- a JondoBot's
            /// -- carries them, and is weighed row by row: whom each row reaches from where the
            /// caster stands and where it aims, and what it does to each of them (see
            /// <see cref="ValueOfRows"/>). A monster's spell, and one made by hand for a test,
            /// has none and is weighed by the summary above.
            /// </summary>
            public IReadOnlyList<SpellEffect> Rows { get; init; } = Array.Empty<SpellEffect>();

            public bool HasRows => Rows.Count > 0;

            /// <summary>A scripted cast that drops the caster's shield and restores the AP it costs.</summary>
            public bool ShieldRelease { get; init; }

            /// <summary>A mark that lets an enemy lift the caster's shield by ending its turn beside it.</summary>
            public SpellEffect? ShieldReleaseMark { get; init; }

            /// <summary>
            /// The rows that strip an invulnerability when the spell is cast (951 or 952 on a state
            /// that shields): what makes the blow worth aiming at one who holds it. A summary
            /// spell weighs the blow alike on everybody; the siphon turret's Sea Wave (6851)
            /// strips the shorrokh's 56 and wounds it, and was thrown at whoever stood nearest.
            /// </summary>
            public IReadOnlyList<SpellEffect> Strips { get; init; } = Array.Empty<SpellEffect>();

            /// <summary>
            /// The masks of the rows that deal its damage. A blow is worth something only against one
            /// of them: Artand's 10290 hurts "A,F5271", the Bear-Man's summon, and nobody else.
            /// Empty (a spell made by hand, a class spell weighed by its rows): any target.
            /// </summary>
            public IReadOnlyList<string> DamageMasks { get; init; } = Array.Empty<string>();

            /// <summary>Whether one of its damage rows admits the target, as the effect engine reads the mask.</summary>
            public bool DamagesByMask(Fighter caster, Fighter target)
                => DamageMasks.Count == 0 || DamageMasks.Any(m => EffectEngine.CumpleLaMascara(caster, target, m));

            /// <summary>
            /// The same rows when a spell the cast throws (792) carries them, with the mask the throw
            /// asks of the one aimed at. Artand's The Dice Are Cast (10287) hurts nobody: thrown at
            /// the Bear-Man's summon (5271) it casts its own second grade, which takes the Bear-Man's
            /// invulnerability (952 56) for four turns. Weighed by its own rows it was worth nothing,
            /// and the Bear-Man of «Woodcutters in Distress» stayed invulnerable.
            /// </summary>
            public IReadOnlyList<(string AimMask, SpellEffect Row)> StripsThroughChild { get; init; }
                = Array.Empty<(string, SpellEffect)>();

            /// <summary>
            /// Whether one of its rows summons -- a double too: it is then aimed at free cells too.
            /// Or what it casts on its caster when cast: the Kwapa's Pepinobus (16721) shows the
            /// water bombombre's summon to the client only, and summons it through 2794 down to
            /// 16741's fourth grade, at the grade of the caster's kind. Weighed by its own rows
            /// alone it summoned nothing, was never cast, and Nagate's islet stayed out of reach.
            /// </summary>
            public bool SummonsByRow => _summonsByRow ??= SummonsByRows(Rows, 0);

            private bool? _summonsByRow;

            internal static bool SummonsByRows(IEnumerable<SpellEffect> rows, int depth)
                => rows.Any(r => !r.ForClientOnly
                                 && (EffectEngine.EsInvocacion(r.EffectId) || EffectEngine.EsDobleDelLanzador(r.EffectId)
                                     || (depth < SubCastDepth && EffectEngine.EsDeLaFamiliaDeSublanzar(r.EffectId) && r.DiceNum > 0
                                         && OnCaster(r)
                                         && string.Equals(r.Triggers ?? EffectEngine.AlLanzar, EffectEngine.AlLanzar, StringComparison.OrdinalIgnoreCase)
                                         && SummonsByRows(SpellEffects.De(r.DiceNum, Math.Max(1, r.DiceSide)), depth + 1))));

            /// <summary>
            /// The map cells its summon is worth more on: the ones a ';' zone names, in what the spell
            /// casts on its caster when cast, for a creature by template, when the caster meets that
            /// row's own conditions. A Kwapa's water bombombre born on the cells 16747 names, with
            /// Nagate's state 1888 on the Kwapa, turns into the one that takes a fighter to her
            /// islet; born anywhere else it stays a plain bombombre.
            /// </summary>
            public IReadOnlyList<int> SummonCellsFor(Fighter caster)
            {
                if (caster == null || !Summons && !SummonsByRow) return Array.Empty<int>();
                var cells = new List<int>();
                FixedSummonCells(SpellEffects.De(Id, Math.Max(1, Grade)), caster, 0, cells);
                return cells;
            }

            private static void FixedSummonCells(IEnumerable<SpellEffect> rows, Fighter caster, int depth, List<int> cells)
            {
                foreach (var r in rows)
                {
                    if (r.ForClientOnly
                        || !string.Equals(r.Triggers ?? EffectEngine.AlLanzar, EffectEngine.AlLanzar, StringComparison.OrdinalIgnoreCase))
                        continue;
                    var parts = (r.TargetMask ?? "").Split(',').Select(p => p.Trim()).ToList();
                    if (!CasterMeets(parts, caster, OnCaster(r))) continue;
                    if (r.Forma == ';' && r.CeldasFijas.Count > 0 && parts.Any(p => p.Length > 1 && p[0] == 'F' && char.IsDigit(p[1])))
                        cells.AddRange(r.CeldasFijas.Where(c => !cells.Contains(c)));
                    else if (depth < SubCastDepth && EffectEngine.EsDeLaFamiliaDeSublanzar(r.EffectId) && r.DiceNum > 0 && OnCaster(r))
                        FixedSummonCells(SpellEffects.De(r.DiceNum, Math.Max(1, r.DiceSide)), caster, depth + 1, cells);
                }
            }

            /// <summary>The caster's states a mask asks for ("*E1888", and "E"/"e" on a row aimed at the caster itself).</summary>
            private static bool CasterMeets(IEnumerable<string> parts, Fighter caster, bool onCaster)
            {
                foreach (var part in parts)
                {
                    string t = part.StartsWith("*") ? part.Substring(1) : onCaster ? part : "";
                    if (t.Length < 2 || !int.TryParse(t.Substring(1), out int state)) continue;
                    if (t[0] == 'E' && !caster.Buffs.TieneEstado(state)) return false;
                    if (t[0] == 'e' && caster.Buffs.TieneEstado(state)) return false;
                }
                return true;
            }

            /// <summary>Whether one of its rows lays a trap: it is then aimed at the cells the enemy may walk.</summary>
            public bool LaysTraps => Rows.Any(r => r.EffectId == EffectEngine.ColocaUnaTrampa);

            public bool Offensive => Damage > 0 || Removal > 0;

            /// <summary>
            /// Whether the spell lays a trap (effect 400) at its level, whether or not its rows are
            /// carried. The engine refuses one aimed at a cell that already holds a trap
            /// (<see cref="Board.HoldsATrap"/>), so the tactics must not aim it there.
            /// </summary>
            public bool PlacesTrap { get; init; }
        }

        /// <summary>What the board says: where one can stand, who stands where, who sees whom.</summary>
        /// <remarks>A record: the copies the weighing and the plans make of it are <c>with</c> it, and keep all of it.</remarks>
        public sealed record Board
        {
            // Scoped to the current PvE companion's plan. Monsters, PvP and Heroes use the normal weights.
            internal bool PartyBot { get; init; }
            internal bool DungeonBot { get; init; }

            // Only automated party members opt in. Rebuild on every live decision so a
            // disarmed Bonbombe or a removed glyph immediately frees its cells.
            internal Func<int, int>? EndRisk { get; init; }

            internal Board WithBossMechanics(IEnumerable<Glifo> glyphs)
            {
                var bombs = Fighters.Where(f => f.IsAlive && f.MonsterId == 3725
                    && !f.Buffs.TieneEstado(198)).Select(f => MapGeometry.CellToPoint(f.CellId)).ToArray();
                HashSet<int>? lethal = null, protection = null;
                foreach (var g in glyphs)
                {
                    if (g.Gastado || g.QuitadaAvisada) continue;
                    // Kimbo's two parities and both Korriandre triggers.
                    if (g.Hechizo is 1077 or 1078 or 2700 or 2701)
                        (lethal ??= new()).UnionWith(g.Casillas);
                    else if (g.Hechizo == 3487 && Round >= 2)
                        (protection ??= new()).UnionWith(g.Casillas);
                }
                // The Disciple may lay the board immediately before our next turn.
                // Kimbo passes state 29 (odd) or 30 (even) via 1076/1075.
                var kimbo = Fighters.FirstOrDefault(f => f.IsAlive && f.MonsterId == 1045);
                var disciple = kimbo == null ? null : Fighters.FirstOrDefault(f =>
                    f.IsAlive && f.MonsterId == 1088 && f.TeamId == kimbo.TeamId);
                int parity = kimbo == null || disciple == null ? -1 :
                    kimbo.Buffs.TieneEstado(29) ? 1 : kimbo.Buffs.TieneEstado(30) ? 0 : -1;
                if (bombs.Length == 0 && lethal == null && protection == null && parity < 0) return this;
                int Risk(int cell)
                {
                    int risk = lethal?.Contains(cell) == true ? 100 : 0;
                    if (parity >= 0 && MapGeometry.Distance(cell, disciple!.CellId) % 2 == parity) risk += 100;
                    if (protection != null && !protection.Contains(cell)) risk++;
                    // Nova (4689) is a cross of radius ten, including chained red bombs.
                    var (x, y) = MapGeometry.CellToPoint(cell);
                    foreach (var b in bombs)
                        if ((x == b.X && Math.Abs(y - b.Y) <= 10) ||
                            (y == b.Y && Math.Abs(x - b.X) <= 10)) risk += 10;
                    return risk;
                }
                return this with { EndRisk = Risk };
            }


            public Func<int, bool> Walkable { get; init; } = _ => true;
            public Func<int, int, bool> Sees { get; init; } = (_, _) => true;
            public IReadOnlyList<Fighter> Fighters { get; init; } = Array.Empty<Fighter>();

            /// <summary>
            /// What leaving a cell costs the walker holding these AP and MP: the fight's own
            /// tackle rule (<see cref="Tackle"/>), handed in by the fight. Nothing by default.
            /// </summary>
            public Func<Fighter, int, int, int, Tackle.Loss> TackleAt { get; init; } = (_, _, _, _) => Tackle.Loss.None;

            public bool Occupied(int cell) => Fighters.Any(f => f.IsAlive && f.Occupies(cell));

            /// <summary>
            /// Whom a row reaches when the caster stands on the first cell and aims at the second:
            /// the engine's own reading of its mask and zone (<see cref="EffectEngine.ReachOf"/>),
            /// handed in by the fight. Without one, a plain reading of the zone and the sides.
            /// </summary>
            public Func<SpellEffect, Fighter, int, int, IReadOnlyList<Fighter>>? Reach { get; init; }

            /// <summary>
            /// Whether the caster may put out one more of this template at this grade: the fight's
            /// own limit, which counts each summon by its cost. Without one, it may.
            /// </summary>
            public Func<Fighter, int, int, bool>? CanSummon { get; init; }

            /// <summary>
            /// The last of a caster's side to have fallen, the one «Invoca al último aliado muerto»
            /// (780, 1034) would bring back; null when none has. Without one, nobody has.
            /// </summary>
            public Func<Fighter, Fighter?>? LastFallen { get; init; }

            /// <summary>
            /// Whether a fighter is out of sight -- invisible -- and where his enemies saw him
            /// last, -1 for nowhere. An invisible enemy is not aimed at where he stands, which
            /// nobody on the other side knows, but at where he was last seen (<see cref="Ghosts"/>).
            /// </summary>
            public Func<Fighter, bool> Hidden { get; init; } = _ => false;
            public Func<Fighter, int> LastSeen { get; init; } = _ => -1;

            /// <summary>
            /// The fight's round: the rows a buff holds count from the round they start in, and the
            /// base damage a spell has grown -- Ira de Yopuka's +110 a turn of its wait -- is read by it.
            /// </summary>
            public int Round { get; init; }

            /// <summary>
            /// The telefrags of the spell being resolved (FightInstance.Telefrags): the «T» of the
            /// masks reads them, and the plan's copy of the fight writes its own there while it plays a
            /// spell, as the engine does.
            /// </summary>
            public Func<Dictionary<long, long>>? Telefrags { get; init; }

            /// <summary>
            /// A fighter's spells as the tactics weigh them (FightHandler.TacticsOf): what the bot's
            /// summons will cast on their turn -- a turret evolved hits and heals harder.
            /// </summary>
            public Func<Fighter, List<Spell>>? SpellsOf { get; init; }

            /// <summary>
            /// The fight's portals (FightInstance.Portales): a spell aimed at one goes through the
            /// network and lands beyond its way out, harder for the cells between them.
            /// </summary>
            public Func<PortalNetwork>? Portals { get; init; }

            /// <summary>
            /// Tells the fight whether the cast being weighed goes through a portal, which the «R»
            /// and «r» of the masks read (FightInstance.CastThroughPortal): Mofa steals the range
            /// it only takes otherwise, Ridículo takes MP. Only ever on while a cast is weighed.
            /// </summary>
            public Action<bool>? ThroughPortal { get; init; }

            /// <summary>Whether a trap of the caster's side already covers the cell, and how many it has out.</summary>
            public Func<int, bool> Trapped { get; init; } = _ => false;

            /// <summary>Whether any trap, of either side, lies on the cell: the one a trap cannot be laid on.</summary>
            public Func<int, bool> HoldsATrap { get; init; } = _ => false;
            public Func<int> TrapsOut { get; init; } = () => 0;
        }

        /// <summary>The enemies the monster sees: alive, of the other side, not invisible.</summary>
        internal static List<Fighter> Foes(Board board, Fighter monster)
        {
            var visible = board.Fighters.Where(f => f.IsAlive && f.TeamId != monster.TeamId && !board.Hidden(f)).ToList();
            // The first phase of the palace ambush targets the devoted samurai. Each fallen
            // samurai clears one of the three states that prevent the Ninja Execution.
            if (monster.MonsterId == 6560 && monster.Buffs.TieneEstado(2161)
                && visible.Exists(f => f.MonsterId == 6562))
                visible.RemoveAll(f => f.MonsterId != 6562);
            return visible;
        }

        /// <summary>Whether a removal has points to take from him on his next turn: his full points, or more if buffed.</summary>
        internal static bool HoldsPoints(Fighter who)
            => Math.Max(who.MaxAP, who.CurrentAP) > 0 || Math.Max(who.MaxMP, who.CurrentMP) > 0;

        /// <summary>
        /// The invisible enemies, each where he was last seen -- where he went invisible, or
        /// where he last cast from. A guess: he may have walked away since, so what lands there
        /// is worth <see cref="GuessOdds"/> of a sure blow.
        /// </summary>
        internal static List<(Fighter Enemy, int Cell)> Ghosts(Board board, Fighter monster)
            => board.Fighters.Where(f => f.IsAlive && f.TeamId != monster.TeamId && board.Hidden(f))
                             .Select(f => (f, board.LastSeen(f)))
                             .Where(g => MapGeometry.IsValid(g.Item2))
                             .ToList();

        /// <summary>How likely an invisible enemy still stands where he was last seen.</summary>
        internal const double GuessOdds = 0.5;

        /// <summary>Whether a fighter is invisible: an invisibility row (150) on him that has taken hold.</summary>
        public static bool IsInvisible(Fighter fighter)
            => fighter.Buffs.Puestos.Any(b => b.EffectId == Jondo.Unity.World.Combat.EffectSupport.Visibility && !b.Pendiente);

        /// <summary>
        /// A way to a cell: the path, and the AP and MP the monster still holds on arrival once
        /// every tackle on the way is paid.
        /// </summary>
        public sealed record Route(List<int> Path, int ActionPoints, int MovementPoints)
        {
            /// <summary>The points the walk costs beyond its steps: what the tackles take.</summary>
            public int LostToTackles(Fighter monster)
                => monster.CurrentAP - ActionPoints + (monster.CurrentMP - MovementPoints - Steps);

            /// <summary>The cells walked: going through a portal is no step.</summary>
            public int Steps
            {
                get
                {
                    int steps = 0;
                    for (int i = 1; i < Path.Count; i++)
                        if (MapGeometry.Distance(Path[i - 1], Path[i]) == 1) steps++;
                    return steps;
                }
            }
        }

        /// <summary>A step of the turn: walk this path, then cast this spell at this cell.</summary>
        /// <param name="Score">What it is worth per AP, a little less for every cell walked: what <see cref="Next"/> picks by.</param>
        /// <param name="Value">What it is worth whole, a little less for every cell walked: what a plan adds up.</param>
        /// <param name="ActionPoints">The AP left on arrival, the tackles of the way paid, before the cast.</param>
        /// <param name="MovementPoints">The MP left on arrival.</param>
        public sealed record Action(IReadOnlyList<int> Path, Spell Spell, Fighter Target, int TargetCell, double Score,
                                    double Value = 0, int ActionPoints = 0, int MovementPoints = 0)
        {
            public int From => Path[Path.Count - 1];
        }

        /// <summary>Walking a cell costs a little of what an action is worth: it spends the MP that places the monster afterwards.</summary>
        private const double WalkPenalty = 0.06;

        /// <summary>The next thing worth doing, or null when there is none.</summary>
        /// <param name="locked">The monster's spells its states do not allow now, for <see cref="OpenerBefore"/>.</param>
        public static Action? Next(Board board, Fighter monster, IReadOnlyList<Spell> spells,
                                   IReadOnlyList<Spell>? locked = null)
        {
            if (spells.Any(s => s.OwnSideBlow != null)) return OwnSideBite(board, monster, spells);

            if (spells.Any(s => s.LastAct && s.Cost <= monster.CurrentAP))
            {
                var last = Options(board, monster, spells.Where(s => s.LastAct).ToList()).MaxBy(o => o.Score);
                if (last != null) return last;
            }

            if (locked is { Count: > 0 })
            {
                var opener = OpenerBefore(board, monster, spells, locked);
                if (opener != null) return opener;
            }

            Action? best = null, summon = null, mark = null;
            var options = Options(board, monster, spells);
            foreach (var option in options)
            {
                if (best == null || option.Score > best.Score) best = option;
                if (option.Spell.Summons && !option.Spell.Offensive && option.Score > 0
                    && (summon == null || option.Score > summon.Score)) summon = option;
                if (option.Spell.Marks && option.Score > 0 && (mark == null || option.Score > mark.Score)) mark = option;
            }

            // In the wreck the cannonball's blast is its only attack. A target on its cross
            // is worth firing at even when the ordinary damage planner finds no profitable move.
            if (best == null && monster.MonsterId == 2921
                && board.Fighters.Any(f => f.IsAlive && f.MonsterId == 2918 && f.TeamId == monster.TeamId))
            {
                var blast = spells.FirstOrDefault(spell => spell.Id == 2438);
                var origin = MapGeometry.CellToPoint(monster.CellId);
                if (blast != null && blast.Cost <= monster.CurrentAP
                    && board.Fighters.Any(f => f.IsAlive && f.TeamId != monster.TeamId
                        && IsOnWreckBlastCross(origin, f.CellId))
                    && CanCast(board, blast, monster, monster.CellId, monster.CellId, monster))
                    return new Action(new[] { monster.CellId }, blast, monster, monster.CellId, TimerWorth,
                        TimerWorth, monster.CurrentAP, monster.CurrentMP);
            }

            // Its creature before the blow that would leave no AP for it: one that comes out plays
            // the rest of the fight, and weighed per AP against a single blow it never came out.
            // Toxina (5187) spent seven rounds on her Vengeance aiguisée and never cast her
            // Rassemblement du gang (10115/10116), which «invoque une Chasseuse de poison» (Dofus
            // pour les noobs, «Le piège se referme»). While both can be paid the best goes first:
            // the Shin Larva still sinks the enemies (506) before it calls its larva (507).
            // One a turn all the same (Options), and only while the summon limit has room (Board.CanSummon).
            // A JondoBot plans its turn whole and weighs its creatures by their standing (PlanTurn).
            if (summon != null && !monster.IsBot && best != summon && best!.ActionPoints - best.Spell.Cost < summon.Spell.Cost)
                return summon;

            // A mark the same (Spell.Marks): what it does comes after the turn, and weighed per AP
            // against the blows it never had the AP left for. Tiama spent her twelve on four blows
            // and never put her Clarividencia (33369) on anybody.
            if (mark != null && !monster.IsBot && best != mark && best!.ActionPoints - best.Spell.Cost < mark.Spell.Cost)
                return mark;

            // The turn's AP spent whole: the best spell per AP first leaves points no spell can use,
            // where another one that costs more fits them (Packed). The mark's AP are kept for it.
            if (best != null && !monster.IsBot && Packed(monster, options, best, mark) is { } packed) best = packed;

            // Power before the blow: a buff that raises its damage goes first when both can be
            // paid -- "lancer puissance le tour d'avant", as the players' own advice goes.
            if (best != null && best.Spell.Offensive && best.Target.TeamId != monster.TeamId)
            {
                var boost = BoostBefore(board, monster, spells, best);
                if (boost != null && boost.Score >= BoostShare * best.Score) return boost;
            }
            return best;
        }

        /// <summary>How much more a turn packed whole must be worth than the greedy one to change its order.</summary>
        private const double PackMargin = 1.05;

        /// <summary>
        /// The cast to begin with when the best per AP, cast first, leaves the turn worth less than
        /// another set of casts its AP pays for -- or null, when it does not. The adventure's
        /// Pezcorpión has seven AP for Acuapedreo, three AP twice a target, and Escorplof, four once
        /// a turn: greedy, the three went twice and one AP was lost, and Escorplof was never cast;
        /// the adventure's Tornagón, with eight, the same with Garras del Viento and Aliento
        /// Tempestuoso. Each spell
        /// counts its best cast as many times as it can still go this turn -- its casts a turn and
        /// on each target, once when it is not a blow or waits turns between casts -- and the
        /// set worth the most for the AP is packed the knapsack way. When the best per AP is part of
        /// it nothing changes; when it is not, the best per AP of those in it goes first. Each
        /// cast decides again on the AP that are left, so the rest follows. A mark's AP are kept
        /// out of the packing: it is cast all the same, and the blows round it should fit what is
        /// left -- the adventure's Tiama, with eight, kept two for it and spent four on her two
        /// cheap blows, and the two over paid for nothing.
        /// </summary>
        private static Action? Packed(Fighter monster, List<Action> options, Action best, Action? mark)
        {
            if (mark != null && best.Spell.Id == mark.Spell.Id) return null;
            int ap = monster.CurrentAP - (mark?.Spell.Cost ?? 0);
            if (ap <= 0 || options.Count < 2) return null;
            var items = new List<(int Spell, int Cost, double Value, int Casts)>();
            foreach (var group in options.Where(o => o.Value > 0 && o.Spell.Cost > 0 && o.Spell.Id != mark?.Spell.Id)
                                         .GroupBy(o => o.Spell.Id))
            {
                var spell = group.First().Spell;
                monster.LanzadosEsteTurno.TryGetValue(spell.Id, out int thisTurn);
                int casts = ap / spell.Cost;
                if (spell.PerTurn > 0) casts = Math.Min(casts, spell.PerTurn - thisTurn);
                if (!spell.Offensive || spell.Interval > 0) casts = Math.Min(casts, 1);
                if (spell.PerTarget > 0)
                    casts = Math.Min(casts, group.Select(o => o.Target).Where(t => t != null).Distinct()
                        .Sum(t => Math.Max(0, spell.PerTarget - monster.LanzadosPorObjetivo.GetValueOrDefault((spell.Id, t.Id)))));
                if (casts > 0) items.Add((spell.Id, spell.Cost, group.Max(o => o.Value), casts));
            }
            if (items.Count < 2) return null;

            // Greedy: the best per AP while it fits, as the turn goes when nothing is packed.
            double greedy = 0;
            int left = ap;
            var used = new int[items.Count];
            while (true)
            {
                int pick = -1;
                for (int i = 0; i < items.Count; i++)
                    if (used[i] < items[i].Casts && items[i].Cost <= left
                        && (pick < 0 || items[i].Value / items[i].Cost > items[pick].Value / items[pick].Cost)) pick = i;
                if (pick < 0) break;
                used[pick]++;
                left -= items[pick].Cost;
                greedy += items[pick].Value;
            }

            // Packed: the most the AP buy, each spell up to its casts.
            var worth = new double[ap + 1];
            var sets = new List<int>[ap + 1];
            for (int a = 0; a <= ap; a++) sets[a] = new List<int>();
            for (int i = 0; i < items.Count; i++)
                for (int n = 0; n < items[i].Casts; n++)
                    for (int a = ap; a >= items[i].Cost; a--)
                        if (worth[a - items[i].Cost] + items[i].Value > worth[a])
                        {
                            worth[a] = worth[a - items[i].Cost] + items[i].Value;
                            sets[a] = new List<int>(sets[a - items[i].Cost]) { items[i].Spell };
                        }
            if (worth[ap] <= greedy * PackMargin) return null;
            var packed = sets[ap].ToHashSet();
            if (packed.Count == 0 || packed.Contains(best.Spell.Id)) return null;
            return options.Where(o => packed.Contains(o.Spell.Id)).MaxBy(o => o.Score);
        }

        private static bool IsOnWreckBlastCross((int X, int Y) origin, int target)
        {
            var point = MapGeometry.CellToPoint(target);
            return point.X == origin.X || point.Y == origin.Y;
        }

        /// <summary>
        /// Everything worth doing from where the monster stands: for each spell and each cell it can
        /// be aimed at, the best place to cast it from, with what it is worth.
        /// </summary>
        /// <remarks>
        /// With <paramref name="movers"/>, a spell that moves somebody (<see cref="Spell.Moves"/>)
        /// is kept when it is worth nothing by itself, each way of casting it from each cell it
        /// can be cast from: the plan plays it and sees where it leaves things. So is one that
        /// switches the caster's own states (<see cref="Spell.Switches"/>), once, and one that
        /// tends its creatures (<see cref="Spell.Tends"/>).
        /// </remarks>
        internal static List<Action> Options(Board board, Fighter monster, IReadOnlyList<Spell> spells, bool movers = false,
                                             IReadOnlyCollection<(int Cell, int From)>? landings = null)
        {
            // Who sees whom does not change between one spell and the next: worked out once per
            // pair of cells for the whole decision, not once per spell.
            var seen = new Dictionary<int, bool>();
            var raw = board.Sees;
            board = board with
            {
                Sees = (from, to) =>
                {
                    int key = from * MapGeometry.MaxCells + to;
                    if (!seen.TryGetValue(key, out bool sees)) seen[key] = sees = raw(from, to);
                    return sees;
                },
            };
            // The portals a spell may be aimed at to go through the network: the ones on.
            var portalCells = board.Portals?.Invoke()?.All.Where(p => p.Active).Select(p => p.Cell).ToList() ?? new List<int>();
            var options = new Dictionary<(int Spell, int Aim, int From), Action>();
            var enemies = Foes(board, monster);
            if (enemies.Count == 0 && Ghosts(board, monster).Count == 0) return new List<Action>();
            var allies = board.Fighters.Where(f => f.IsAlive && f.TeamId == monster.TeamId).ToList();

            var reach = Routes(board, monster);
            var ordered = reach.OrderBy(kv => kv.Value.Path.Count).ThenByDescending(kv => kv.Value.ActionPoints).ToList();
            var cache = new AimCache(board, monster, enemies, landings);
            var mirrored = MirroredFroms(board, monster, portalCells, enemies, reach);

            // One summon a turn, whichever spell brings it: a Feca with three of them spent a whole
            // turn putting out barricades. A monster repeats the one it cast when the spell states
            // more than one a turn: Hyakune puts out his three eyes in the same turn (20041).
            bool summoned = spells.Any(s => s.Summons && monster.LanzadosEsteTurno.TryGetValue(s.Id, out int n) && n > 0);

            foreach (var spell in spells)
            {
                if (spell.Cost < 0 || spell.Cost > monster.CurrentAP) continue;
                // A javelin that hits and leaves its lance is a blow first: only the spells that
                // do nothing but summon wait for the next turn.
                monster.LanzadosEsteTurno.TryGetValue(spell.Id, out int thisTurn);
                bool repeats = spell.Summons && spell.PerTurn > 1 && thisTurn > 0 && spell.Cost > 0
                               && monster.MonsterId > 0 && !monster.IsBot;
                if (spell.Summons && summoned && !spell.Offensive && !repeats) continue;
                if (spell.Cost == 0 && spell.Utility <= 0 && !spell.Offensive) continue;
                if (monster.Recarga.TryGetValue(spell.Id, out int wait) && wait > 0) continue;
                if (spell.PerTurn > 0 && thisTurn >= spell.PerTurn) continue;
                // Support once a turn: a monster that buffs itself three times has wasted two.
                // And anything free once a turn too, or a free spell is cast until the cap.
                // A meal is neither: the Famished Doll eats two summons a turn (710).
                if ((!spell.Offensive || spell.Cost == 0) && thisTurn > 0 && !repeats && !(spell.EatsSummons && spell.PerTurn > 1)) continue;

                // Nearest cells first, and an aim weighed from the nearest cell it can be cast from:
                // farther away it is worth the same and costs the walk -- unless where it is cast
                // from changes what it does (a line, a cone, a push, a leap), and then from the few
                // nearest. An aim on the cell it is cast from -- a blow around the caster -- is
                // weighed on every cell with somebody within its zone, and on one of the others.
                var tries = new Dictionary<int, int>();
                int triesPerAim = spell.DependsOnWhereFrom ? DirectionalTries : 1;
                bool lonelyDone = false;
                int around = spell.Rows.Count == 0 ? spell.Zone : spell.Rows.Max(r => r.Forma == 'P' ? 0 : r.Tamano);
                // A zone round the caster as wide as the walk itself is much the same from any of
                // its cells: the nearest few are weighed. The Tymador's Último Aliento, nine cells
                // round him, was weighed from every one he could reach, and took a second a plan.
                int selfAims = 0, selfAimCap = around >= WideOwnZone ? WideOwnZoneTries : int.MaxValue;
                foreach (var (cell, route) in ordered)
                {
                    // What the tackles on the way take is not there to cast with, and every
                    // point they take weighs like a cell walked.
                    if (spell.Cost > route.ActionPoints) continue;
                    var path = route.Path;
                    double walk = 1.0 - WalkPenalty * (route.Steps + route.LostToTackles(monster));
                    var aims = spell.HasRows ? AimsByRows(board, spell, monster, cell, enemies, cache) : Targets(spell, monster, cell, enemies, allies, cache);
                    // And the portals that are on: aimed at one, the spell goes through the network.
                    if (portalCells.Count > 0 && spell.HasRows && spell.ThroughPortals)
                        aims = aims.Concat(portalCells.Where(c => c != cell).Select(c => (monster, c))).ToList();
                    foreach (var (target, aim) in aims)
                    {
                        // Without a summon to eat its reward is not worth the cast, nor given for it.
                        if (spell.EatsSummons && !(target.EsInvocado && target.TeamId != monster.TeamId)) continue;
                        // A cell a cast from here lands somebody on is weighed from here, whatever
                        // nearer cell it was weighed from already: the telefrag needs both from here.
                        bool landing = landings != null && landings.Contains((aim, cell));
                        // Through a portal, where the spell lands depends on where it is cast from:
                        // the vector from the caster to the portal, laid from the way out.
                        bool throughPortal = portalCells.Contains(aim);
                        if (throughPortal && !mirrored.Contains((cell, aim))
                            && tries.TryGetValue(aim, out int portalTries) && portalTries >= PortalTries) continue;
                        if (!landing && !throughPortal && aim != cell && tries.TryGetValue(aim, out int tried) && tried >= triesPerAim) continue;
                        bool lonely = aim == cell && !board.Fighters.Any(f => f.IsAlive && f != monster
                                                                           && MapGeometry.Distance(f.CellId, cell) <= around + 1);
                        if (lonely && lonelyDone) continue;
                        if (aim == cell && !lonely && selfAims >= selfAimCap) continue;
                        if (!CanCast(board, spell, monster, cell, aim, target)) continue;
                        if (aim != cell) tries[aim] = tries.GetValueOrDefault(aim) + 1;
                        if (lonely) lonelyDone = true;
                        else if (aim == cell) selfAims++;
                        double value = ValueOfCast(board, spell, monster, cell, aim, enemies, allies, target);
                        bool leaves = movers && spell.Moves;
                        // A creature of its own tended: only one of its own, the turret it evolves.
                        bool tends = movers && spell.Tends && target != monster && target.TeamId == monster.TeamId && target.EsInvocado;
                        // A timed blow-up goes off whoever it reaches, worth a little so the turn's plan takes it.
                        if (value <= 0 && spell.BlowsUpOnTimer) value = TimerWorth;
                        if (value <= 0 && !leaves && !(movers && (spell.Switches || spell.LaysPortals)) && !tends) continue;

                        double score = value / Math.Max(1, spell.Cost) * walk;
                        // A spell that moves somebody does it otherwise from every cell: each of them
                        // is its own option for the plan to play.
                        var key = (spell.Id, aim, leaves || landing || throughPortal ? cell : -1);
                        if (!options.TryGetValue(key, out var known) || score > known.Score)
                            options[key] = new Action(path, spell, target, aim, score, value * walk,
                                                      route.ActionPoints, route.MovementPoints);
                    }
                }
            }
            return options.Values.ToList();
        }

        /// <summary>
        /// A spell that puts on the monster a state its locked blows ask for, cast before them --
        /// or null. Guerra's Bravoure (15249) leaves her Brave (1567), and only then has she
        /// Lynchage and Impact; weighed blow by blow it was worth less than the Martirio it closes,
        /// and she never cast it.
        /// </summary>
        private static Action? OpenerBefore(Board board, Fighter monster, IReadOnlyList<Spell> spells,
                                            IReadOnlyList<Spell> locked)
        {
            Action? best = null;
            foreach (var spell in spells)
            {
                var states = spell.CasterStates.Where(state => !monster.Buffs.TieneEstado(state)).ToHashSet();
                if (states.Count == 0) continue;
                if (!locked.Any(l => l.Offensive && SpellCriteria.Allows(monster, l.Id, l.Grade, states.Contains))) continue;
                foreach (var option in Options(board, monster, new[] { spell }, movers: true))
                    if (best == null || option.Score > best.Score) best = option;
            }
            return best;
        }

        /// <summary>
        /// The characteristics that make a blow hit harder, for <see cref="BoostBefore"/>: the
        /// four elements, power, damage, critical hits and the action points to cast with.
        /// </summary>
        private static readonly HashSet<int> Boosting = new() { 1, 10, 13, 14, 15, 16, 18, 25 };

        /// <summary>
        /// How much of the blow's worth a buff must be worth, per AP, to go before it: one that
        /// is not takes the AP of a blow for less than a blow gives.
        /// </summary>
        private const double BoostShare = 0.5;

        /// <summary>
        /// A spell of the caster's own that raises what the coming blow does, castable where it
        /// stands and leaving the AP to strike after it -- or null.
        /// </summary>
        private static Action? BoostBefore(Board board, Fighter monster, IReadOnlyList<Spell> spells, Action blow)
        {
            Action? boost = null;
            foreach (var spell in spells)
            {
                if (spell == blow.Spell || spell.Offensive) continue;
                // A monster's own buff is weighed by its kind, not row by row, but its rows say
                // what it raises all the same: the Bontarian chafer's Frenesí Mortal (9236, +100
                // power for three turns) was worth less per AP than his Estocada, and with the
                // rows asked for, it never went first and was never cast.
                var rows = spell.HasRows ? spell.Rows : SpellEffects.De(spell.Id, spell.Grade);
                if (rows.Count == 0) continue;
                if (spell.Cost < 0 || spell.Cost + blow.Spell.Cost > monster.CurrentAP) continue;
                if (monster.Recarga.TryGetValue(spell.Id, out int wait) && wait > 0) continue;
                monster.LanzadosEsteTurno.TryGetValue(spell.Id, out int thisTurn);
                if (thisTurn > 0 || (spell.PerTurn > 0 && thisTurn >= spell.PerTurn)) continue;

                int from = monster.CellId;
                foreach (int aim in new[] { from }.Concat(board.Fighters.Where(f => f.IsAlive && f.TeamId == monster.TeamId).Select(f => f.CellId)).Distinct())
                {
                    var target = board.Fighters.FirstOrDefault(f => f.IsAlive && f.CellId == aim) ?? monster;
                    if (!CanCast(board, spell, monster, from, aim, target)) continue;
                    // Aimed at one of its side, its boosts must reach him, as in Targets: Count
                    // Razof's Trofeo de Caza (8538) boosts only him ("C") and is aimed at an enemy
                    // summon; aimed at his own Carghnicero it still gave him +200 power, every turn.
                    if (target != monster && !spell.Supports(monster, target)) continue;
                    bool raises = rows.Any(row =>
                    {
                        var (characteristic, sign) = DatabaseManager.EffectMeta(row.EffectId);
                        return sign > 0 && Boosting.Contains(characteristic) && Timing(row) >= 1
                               && ReachOf(board, row, monster, from, aim).Contains(monster)
                               && !AlreadyHas(monster, spell.Id);
                    });
                    if (!raises) continue;
                    double value = spell.HasRows
                        ? ValueOfRows(board, spell, monster, from, aim, Foes(board, monster))
                        : Value(spell, monster, target, aim, from, Foes(board, monster),
                                board.Fighters.Where(f => f.IsAlive && f.TeamId == monster.TeamId).ToList(), board);
                    if (value <= 0) continue;
                    double score = value / Math.Max(1, spell.Cost);
                    if (boost == null || score > boost.Score)
                        boost = new Action(new List<int> { from }, spell, target, aim, score);
                }
            }
            return boost;
        }

        /// <summary>
        /// The bite of a creature that only bites its own side (<see cref="OwnSideBiters"/>): the first
        /// of them it can get to and bite with the points it has left there, by the shortest way; null
        /// when it reaches nobody.
        /// </summary>
        private static Action? OwnSideBite(Board board, Fighter biter, IReadOnlyList<Spell> spells)
        {
            var routes = Routes(board, biter);
            foreach (var prey in OwnSideBiters.Prey(board, biter, spells))
                foreach (var spell in spells)
                {
                    if (spell.OwnSideBlow == null || !EffectEngine.CumpleLaMascara(biter, prey, spell.OwnSideBlow)) continue;
                    if (spell.PerTurn > 0 && biter.LanzadosEsteTurno.GetValueOrDefault(spell.Id) >= spell.PerTurn) continue;
                    var way = routes.Where(r => r.Value.ActionPoints >= spell.Cost
                                                && CanCast(board, spell, biter, r.Key, prey.CellId, prey))
                                    .OrderBy(r => r.Value.Steps).ThenBy(r => r.Key).Select(r => r.Value).FirstOrDefault();
                    if (way != null)
                        return new Action(way.Path, spell, prey, prey.CellId, 1, 1, way.ActionPoints, way.MovementPoints);
                }
            return null;
        }

        /// <summary>Where such a creature ends its turn: as near as it gets to whom it is after.</summary>
        private static List<int> TowardsItsPrey(Board board, Fighter biter, IReadOnlyList<Spell> spells)
        {
            var prey = OwnSideBiters.Prey(board, biter, spells).FirstOrDefault();
            if (prey == null) return new List<int> { biter.CellId };
            var walk = WalkingDistances(board, prey.CellId);
            return Reachable(board, biter).OrderBy(kv => walk.GetValueOrDefault(kv.Key, UnreachableSteps))
                                          .ThenBy(kv => kv.Value.Count).First().Value;
        }

        /// <summary>
        /// Where to stand once the casting is done: the path there, or just the monster's own cell.
        /// </summary>
        public static List<int> Reposition(Board board, Fighter monster, IReadOnlyList<Spell> spells,
                                           bool retreat = false)
        {
            if (spells.Any(s => s.OwnSideBlow != null)) return TowardsItsPrey(board, monster, spells);

            var enemies = Foes(board, monster);
            // Where it can get to once the tackles of its way are paid: a monster held in melee
            // does not plan a retreat its MP will not cover.
            var reach = Reachable(board, monster);
            if (!reach.ContainsKey(monster.CellId))
                return reach.Values.OrderBy(path => path.Count).First();
            if (enemies.Count == 0 || reach.Count <= 1) return new List<int> { monster.CellId };

            int Nearest(int cell) => enemies.Min(e => MapGeometry.Distance(cell, e.CellId));

            // "Le nombre de gens qui passent leur tour sur la case où ils viennent de taper est
            // impressionnant": the turn ends where no enemy sees it, when it can, and not stuck
            // to one of them -- whoever ends next to an enemy is tackled on his next turn.
            bool Seen(int cell) => enemies.Any(e => board.Sees(e.CellId, cell));
            bool Stuck(int cell) => enemies.Any(e => MapGeometry.Distance(cell, e.CellId) == 1);

            // Not the one who holds the key to the fight: with a quarter of his life left Artand went
            // to a corner of the board and stayed there, and the two toys of fate that only his dice
            // can make vulnerable (2050) could never be beaten.
            bool holdsTheKey = enemies.Any(e => SpellStates.IsInvulnerable(e)
                                                && spells.Any(s => TakesOffAnInvulnerability(s, monster, e)));
            bool dying = monster.MaxHP > 0 && monster.CurrentHP * 100 / monster.MaxHP < 25
                         && !spells.Any(s => s.Heal > 0) && !holdsTheKey;
            // Close-range self-centred blows (MaxRange 0 with a zone of 1 to 3 cells, not an
            // inverted circle) count as melee attacks: excluding every OnSelf spell hid melee
            // AoEs like the Zombruto's Cumul des Mandales (9452, G1) and left a weaker ranged
            // spell to pull the monster away. Likewise, a spell whose DamageMasks currently
            // match no living enemy (such as the Macrab's 9464 on "A,E872") is passed over while
            // another blow can deal damage now, so the monster does not kite to an inert range.
            bool MeleeAroundSelf(Spell s) => s.OnSelf && s.Zone is > 0 and <= 3 && s.ZoneRow?.Forma != 'I';
            bool DamagesSomeoneNow(Spell s)
                => s.DamageMasks.Count == 0
                   || s.DamageMasks.Any(m => EffectEngine.CasterQualifies(monster, m)
                                             && enemies.Any(e => EffectEngine.CumpleLaMascara(monster, e, m)));
            var attacks = spells.Where(s => s.Damage > 0 && (!s.OnSelf || MeleeAroundSelf(s))).ToList();
            var activeAttacks = attacks.Where(DamagesSomeoneNow).ToList();
            var attack = (activeAttacks.Count > 0 ? activeAttacks : attacks)
                .OrderByDescending(s => s.Damage / Math.Max(1, s.Cost)).FirstOrDefault();
            bool ranged = attack != null && (attack.MinRange >= 2 || attack.MaxRange >= 4);

            IEnumerable<KeyValuePair<int, List<int>>> cells = reach;
            KeyValuePair<int, List<int>> chosen;

            if (retreat || dying)
            {
                // Away from all of them, as far as its legs go, and out of their sight.
                chosen = cells.OrderBy(kv => Seen(kv.Key) ? 1 : 0)
                              .ThenByDescending(kv => Nearest(kv.Key)).ThenBy(kv => kv.Value.Count).First();
            }
            else if (board.PartyBot && spells.Any(s => s.Heal > 0 && s.MaxRange > 0)
                && board.Fighters.Where(a => a.IsAlive && !a.EsInvocado && a.TeamId == monster.TeamId
                    && a != monster && a.MaxHP > 0 && a.CurrentHP * 2 <= a.MaxHP)
                    .MinBy(a => (double)a.CurrentHP / a.MaxHP) is Fighter injured)
            {
                // End close enough to support the weakest ally next turn without clustering
                // on their cell or stepping into melee for a marginal range improvement.
                int range = Math.Clamp(spells.Where(s => s.Heal > 0).Max(s => s.ReachFor(monster)), 1, 7);
                double Cost(int cell)
                {
                    int d = MapGeometry.Distance(cell, injured.CellId);
                    return 3 * Math.Max(0, d - range) + (board.Sees(cell, injured.CellId) ? 0 : 4)
                        + (Stuck(cell) ? 8 : 0) + (Seen(cell) ? HiddenWorth : 0)
                        + Math.Max(0, 3 - Nearest(cell)) + (d == 1 && range > 1 ? 2 : 0);
                }
                chosen = cells.OrderBy(kv => Cost(kv.Key)).ThenBy(kv => kv.Value.Count).First();
            }
            else if (ranged)
            {
                // At the reach of its best spell from the nearest enemy, no closer than it must be;
                // or at the distance its own row keeps (MonsterStandoffs): the library yokais push
                // from two cells and are only beaten by reaching all five at once.
                int standoff = MonsterStandoffs.For(monster.MonsterId);
                int want = standoff > 0 ? standoff : attack!.ReachFor(monster);
                // Keep a useful firing lane for the next turn rather than retreating to maximum range.
                if (board.DungeonBot && standoff == 0) want = Math.Min(want, Math.Max(4, attack!.MinRange));
                chosen = cells.OrderBy(kv => Math.Abs(Nearest(kv.Key) - want)
                                             + (board.DungeonBot && !enemies.Any(e => board.Sees(kv.Key, e.CellId)) ? 3 : 0)
                                             + (Seen(kv.Key) ? HiddenWorth : 0) + (Stuck(kv.Key) ? StuckCost : 0))
                              .ThenByDescending(kv => Nearest(kv.Key))
                              .ThenBy(kv => kv.Value.Count).First();
            }
            else
            {
                // Next to the weakest enemy it can reach, where it locks him; else toward the nearest.
                var weakest = enemies.OrderBy(e => e.CurrentHP).ThenBy(e => MapGeometry.Distance(monster.CellId, e.CellId));
                chosen = default;
                foreach (var enemy in weakest)
                {
                    var next = cells.Where(kv => MapGeometry.Distance(kv.Key, enemy.CellId) == 1)
                                    .OrderBy(kv => kv.Value.Count).FirstOrDefault();
                    if (next.Value != null) { chosen = next; break; }
                }
                // Toward the nearest by the steps it would take to get there, not as the crow flies:
                // the cell nearest as the crow flies is often across a hole or behind crates, a dead
                // end it never leaves -- Feu Follets stood there turn after turn, their turns passed
                // at once, until the player came to them.
                if (chosen.Value == null)
                {
                    var walks = enemies.Select(e => WalkingDistances(board, e.CellId)).ToList();
                    int Steps(int cell)
                    {
                        int best = int.MaxValue;
                        foreach (var walk in walks)
                            if (walk.TryGetValue(cell, out int steps) && steps < best) best = steps;
                        return best == int.MaxValue ? UnreachableSteps + Nearest(cell) : best;
                    }
                    chosen = cells.OrderBy(kv => Steps(kv.Key)).ThenBy(kv => Nearest(kv.Key)).ThenBy(kv => kv.Value.Count).First();
                }
            }
            return chosen.Value;
        }

        /// <summary>What ending the turn out of every enemy's sight is worth, in cells of distance.</summary>
        private const int HiddenWorth = 2;

        /// <summary>What a timed blow-up (<see cref="Spell.BlowsUpOnTimer"/>) is worth when it reaches nobody.</summary>
        private const int TimerWorth = 1;

        /// <summary>Steps counted for a cell no walk leads to from any enemy: behind every reachable one.</summary>
        private const int UnreachableSteps = 1000;

        /// <summary>
        /// How many steps each walkable cell is from <paramref name="from"/>, walking on the board's
        /// floor around holes and obstacles. The fighters are walked through: they move, and a
        /// cell behind one is still the way.
        /// </summary>
        internal static Dictionary<int, int> WalkingDistances(Board board, int from)
        {
            var steps = new Dictionary<int, int> { [from] = 0 };
            var queue = new Queue<int>();
            queue.Enqueue(from);
            while (queue.Count > 0)
            {
                int here = queue.Dequeue();
                foreach (int next in MapGeometry.GetNeighbors(here))
                {
                    if (steps.ContainsKey(next) || !board.Walkable(next)) continue;
                    steps[next] = steps[here] + 1;
                    queue.Enqueue(next);
                }
            }
            return steps;
        }

        /// <summary>What ending it next to an enemy costs a ranged fighter, in cells of distance.</summary>
        private const int StuckCost = 5;

        /// <summary>
        /// Every cell the monster can stand on this turn, with the path there: a search over the
        /// four neighbours of each cell, as far as its MP go, around whoever stands in the way.
        /// </summary>
        public static Dictionary<int, List<int>> Reachable(Board board, Fighter monster)
            => Routes(board, monster).ToDictionary(kv => kv.Key, kv => kv.Value.Path);

        /// <summary>
        /// <see cref="Reachable"/> with the points left on arrival. Every cell left next to an
        /// enemy able to tackle costs what the board's tackle rule says -- computed on the
        /// points held when leaving it, as the walk will -- so the search keeps, for each cell,
        /// the way that leaves the most MP, then the most AP, then the fewest steps. With nobody
        /// to tackle it is the plain breadth-first search it always was, cell for cell.
        /// </summary>
        public static Dictionary<int, Route> Routes(Board board, Fighter monster)
        {
            var routes = new Dictionary<int, Route>
            {
                [monster.CellId] = new Route(new List<int> { monster.CellId }, monster.CurrentAP, monster.CurrentMP),
            };
            var queue = new Queue<int>();
            queue.Enqueue(monster.CellId);
            while (queue.Count > 0)
            {
                int here = queue.Dequeue();
                var route = routes[here];

                // Leaving this cell: the tackle is paid before the step.
                var loss = board.TackleAt(monster, here, route.ActionPoints, route.MovementPoints);
                int actionPoints = route.ActionPoints - loss.ActionPoints;
                int movementPoints = route.MovementPoints - loss.MovementPoints;
                if (movementPoints <= 0) continue;

                foreach (int next in MapGeometry.GetNeighbors(here))
                {
                    if (!board.Walkable(next) || board.Occupied(next)) continue;
                    var candidate = new Route(new List<int>(route.Path) { next }, actionPoints, movementPoints - 1);
                    // Walked onto a portal that is on, the walk stops there and the network takes
                    // him on (FightHandler, StopAtThePortal and CrossPortalAsync): he is at its way
                    // out with what he had left. One crossing a walk: the two portals go off.
                    if (!route.Path.Zip(route.Path.Skip(1)).Any(s => MapGeometry.Distance(s.First, s.Second) > 1)
                        && WayOut(board, monster, next) is int exit)
                    {
                        if (exit == next) continue;
                        candidate = new Route(new List<int>(route.Path) { next, exit }, actionPoints, movementPoints - 1);
                        if (routes.TryGetValue(exit, out var there) && !Better(candidate, there)) continue;
                        routes[exit] = candidate;
                        queue.Enqueue(exit);
                        continue;
                    }
                    if (routes.TryGetValue(next, out var known) && !Better(candidate, known)) continue;
                    routes[next] = candidate;
                    queue.Enqueue(next);
                }
            }
            // Restrict destinations after pathfinding. A dangerous end cell can still
            // be crossed, and a trapped fighter retains the least exposed choices.
            if (board.EndRisk is { } risk)
            {
                int best = routes.Keys.Min(risk);
                foreach (int cell in routes.Keys.Where(c => risk(c) > best).ToArray())
                    routes.Remove(cell);
            }
            return routes;
        }

        /// <summary>
        /// The cells a blow through the portals lands ON an enemy from: it comes out at the way
        /// out plus the vector from the caster to the way in (PortalNetwork.Projection), so the
        /// cell to cast from is the way in plus the way out less him. Those are tried whatever
        /// else was: the nearest few cells a portal is tried from hardly ever are the one, and a
        /// Selatrop with its network out struck the enemy straight and never through it.
        /// </summary>
        private static HashSet<(int From, int Entry)> MirroredFroms(Board board, Fighter monster, List<int> portalCells,
                                                                   List<Fighter> enemies, Dictionary<int, Route> reach)
        {
            var mirrored = new HashSet<(int From, int Entry)>();
            var network = board.Portals?.Invoke();
            if (network == null || portalCells.Count < 2) return mirrored;
            long Occupant(int cell)
                => board.Fighters.FirstOrDefault(f => f.IsAlive && !f.EstaCargado && f != monster && f.CellId == cell)?.Id ?? 0;
            foreach (int entryCell in portalCells)
            {
                var entry = network.At(entryCell);
                if (entry == null) continue;
                var chain = network.Chain(entry, Occupant, monster.Id);
                if (chain.Count < 2) continue;
                var (ex, ey) = MapGeometry.CellToPoint(entryCell);
                var (ox, oy) = MapGeometry.CellToPoint(chain[chain.Count - 1].Cell);
                foreach (var enemy in enemies)
                {
                    var (tx, ty) = MapGeometry.CellToPoint(enemy.CellId);
                    int from = MapGeometry.PointToCell(ex + ox - tx, ey + oy - ty);
                    if (MapGeometry.IsValid(from) && reach.ContainsKey(from)) mirrored.Add((from, entryCell));
                }
            }
            return mirrored;
        }

        /// <summary>
        /// Where one who walks onto this cell comes out, when a portal that is on stands there and
        /// a network is behind it: its way out (FightHandler.CrossPortalAsync). Null when he just
        /// stands on the cell.
        /// </summary>
        internal static int? WayOut(Board board, Fighter walker, int cell)
        {
            var network = board.Portals?.Invoke();
            if (network == null || network.Count < 2) return null;
            var entry = network.At(cell);
            if (entry == null || !entry.Active || !CanUsePortals(walker)) return null;
            long Occupant(int at) => board.Fighters.FirstOrDefault(f => f.IsAlive && !f.EstaCargado && f != walker && f.CellId == at)?.Id ?? 0;
            var chain = network.Chain(entry, Occupant, walker.Id);
            return chain.Count < 2 ? null : chain[chain.Count - 1].Cell;
        }

        /// <summary>Whether a fighter may go through the portals at all (FightHandler.CanUsePortals).</summary>
        internal static bool CanUsePortals(Fighter who)
            => who.IsAlive && !who.EstaCargado && !who.EsIlusion && !SpellStates.KeepsOutOfPortals(who);

        private static bool Better(Route candidate, Route known)
        {
            if (candidate.MovementPoints != known.MovementPoints) return candidate.MovementPoints > known.MovementPoints;
            if (candidate.ActionPoints != known.ActionPoints) return candidate.ActionPoints > known.ActionPoints;
            return candidate.Steps < known.Steps;
        }

        /// <summary>Whom a spell can be aimed at, and at which cell.</summary>
        private static IEnumerable<(Fighter Target, int Aim)> Targets(Spell spell, Fighter monster, int from,
                                                                     List<Fighter> enemies, List<Fighter> allies,
                                                                     AimCache cache)
        {
            if (spell.OnSelf)
            {
                yield return (monster, from);
                yield break;
            }
            if (spell.Offensive && spell.NeedsFreeCell)
            {
                // A leap whose blow falls round where it lands reaches its target from as far as
                // its zone goes: the Elsumo's Salto de Luna (C2), its only foe walled in by the
                // captain's men in the Ring, found no free cell beside him and never jumped. Hit()
                // keeps the zone's shape when the cast is weighed.
                foreach (var enemy in enemies)
                    foreach (int cell in Around(enemy.CellId, Math.Max(1, spell.Zone)))
                        yield return (enemy, cell);
            }
            else if (spell.Offensive)
                foreach (var enemy in enemies) yield return (enemy, enemy.CellId);
            if (spell.Heal > 0 || spell.Buff > 0 || spell.Escape > 0)
                foreach (var ally in allies.Where(ally => spell.Supports(monster, ally)))
                    yield return (ally, ally == monster ? from : ally.CellId);
            if (spell.Summons)
            {
                foreach (int cell in MapGeometry.GetNeighbors(from)) yield return (monster, cell);
                // The cells its summon is worth more on (Spell.SummonCellsFor), those in its reach.
                foreach (int cell in spell.SummonCellsFor(monster).Where(c => c != from && cache.Free(c)))
                {
                    int d = MapGeometry.Distance(from, cell);
                    if (d >= spell.MinRange && d <= spell.ReachFor(monster) && OnItsLines(spell, from, cell))
                        yield return (monster, cell);
                }
                // A summon that cannot be put next to its caster: the free cells nearest the
                // enemy, in its reach. The Kralamoure's tentacles come out four to twelve cells
                // away, and the cells around him are not walkable: aimed at its neighbours only,
                // he never summoned one.
                // And one that can, when none of its neighbours is free: the Scaraleaf boss (797),
                // with the player, his own creatures and the bushes all round him, did not cast his
                // Nacimiento (790, one to three cells) until one of them walked off.
                bool hemmedIn = spell.MinRange <= 1 && spell.ReachFor(monster) > 1
                                && !MapGeometry.GetNeighbors(from).Any(c => c == monster.CellId || cache.Free(c));
                if (spell.MinRange > 1 || hemmedIn)
                    foreach (int cell in cache.Toward
                                 .Where(c => c != from)
                                 .Where(c => { int d = MapGeometry.Distance(from, c); return d >= spell.MinRange && d <= spell.ReachFor(monster); })
                                 // Only cells on its lines, when its level asks for them: the few
                                 // cells tried are spent on ones the server would accept.
                                 .Where(c => OnItsLines(spell, from, c))
                                 .Take(spell.MinRange > 1 ? int.MaxValue : SummonCellsTried))
                        yield return (monster, cell);
            }
            if (spell.Utility > 0)
            {
                // One that asks for a free cell is aimed beside the enemy, never on him: Vantarde
                // Smis's Tymadura Vil (1097, copies of him where he lands) was aimed at the
                // enemy's own cell, refused there every time and never cast.
                if (spell.UtilityOnEnemies && spell.NeedsFreeCell)
                {
                    if (!spell.Offensive)
                        foreach (var enemy in enemies)
                            foreach (int cell in MapGeometry.GetNeighbors(enemy.CellId))
                                yield return (enemy, cell);
                }
                else if (spell.UtilityOnEnemies && spell.UtilityZoneRow != null)
                {
                    // Its zone leaves the aimed cell out: aimed round the enemy so that he is in it,
                    // its own cell among them.
                    if (!spell.Offensive)
                        foreach (var enemy in enemies)
                            foreach (int cell in Around(enemy.CellId, Math.Max(1, spell.UtilityZoneRow.Tamano)))
                                yield return (enemy, cell);
                }
                else if (spell.UtilityOnEnemies)
                {
                    if (!spell.Offensive) foreach (var enemy in enemies) yield return (enemy, enemy.CellId);
                }
                else if (spell.UtilityAllyMasks.Count > 0)
                {
                    foreach (var ally in allies.Where(a => a != monster && spell.UtilityReaches(monster, a)))
                        yield return (ally, ally.CellId);
                }
                else if (spell.UtilityOwnSideMasks.Count > 0)
                {
                    foreach (var ally in allies.Where(a => spell.UtilityReachesOwnSide(monster, a)))
                        yield return (ally, ally.CellId);
                }
                else yield return (monster, from);
            }
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<(int Cell, int Radius), int[]> AroundCache = new();

        /// <summary>The cells one to <paramref name="radius"/> away from a cell, by the fight's distance.</summary>
        private static IEnumerable<int> Around(int cell, int radius)
            => radius <= 1
                ? MapGeometry.GetNeighbors(cell)
                : AroundCache.GetOrAdd((cell, radius), key => Enumerable.Range(0, MapGeometry.MaxCells)
                    .Where(c => c != key.Cell && MapGeometry.Distance(key.Cell, c) <= key.Radius)
                    .ToArray());

        private static bool CanCast(Board board, Spell spell, Fighter monster, int from, int aim, Fighter target)
        {
            // A spell cast on the caster's own cell that needs that cell free can never be cast by
            // hand: such spells only fire from other spells' rows (the red Ush's 6238).
            if (spell.PlacesTrap && board.HoldsATrap(aim)) return false;
            if (spell.OnSelf) return aim == from && !spell.NeedsFreeCell;
            if (!spell.HasRows && spell.Summons && target == monster && aim != from)
                return board.Walkable(aim) && !board.Occupied(aim)
                       && MapGeometry.Distance(from, aim) >= spell.MinRange
                       && MapGeometry.Distance(from, aim) <= Math.Max(1, spell.MaxRange)
                       && OnItsLines(spell, from, aim)
                       && (!spell.NeedsLineOfSight || MapGeometry.Distance(from, aim) <= 1 || board.Sees(from, aim));

            if (spell.NeedsFreeCell && (board.Occupied(aim) || aim == from || !board.Walkable(aim))) return false;

            int distance = spell.InDiagonal
                ? MapGeometry.CastDistance(from, aim, diagonal: true, spell.ProportionalDiagonal)
                : MapGeometry.Distance(from, aim);
            if (distance < spell.MinRange || distance > spell.ReachFor(monster)) return false;
            if (!OnItsLines(spell, from, aim)) return false;
            if (spell.NeedsLineOfSight && distance > 1 && !board.Sees(from, aim)) return false;

            if (spell.PerTarget > 0 && monster.LanzadosPorObjetivo.TryGetValue((spell.Id, target.Id), out int onIt)
                && onIt >= spell.PerTarget)
                return false;
            return true;
        }

        /// <summary>Whether a living enemy stands next to the cell, so that escape is worth anything there.</summary>
        private static bool Tackled(int cell, List<Fighter> enemies)
            => enemies.Any(e => e.IsAlive && MapGeometry.Distance(cell, e.CellId) == 1);

        private static double Value(Spell spell, Fighter monster, Fighter target, int aim, int from,
                                    List<Fighter> enemies, List<Fighter> allies, Board board)
        {
            // Tengu removes its own invulnerability once Fulguration and Floutage coexist.
            // Treat Toison givrée as the encounter transition before ordinary attacks spend its AP.
            if (monster.MonsterId == 2967 && spell.Id == 2684)
                return monster.Buffs.TieneEstado(56) && monster.Buffs.TieneEstado(86)
                    && monster.Buffs.TieneEstado(87) ? 10_000 : 0;

            double value = 0;
            bool onEnemy = target.TeamId != monster.TeamId;

            // A spell that hurts whoever stands on the aimed cell is never aimed at one of its
            // own, whatever else it gives: the JondoBot's Bumerán Pérfido "buffed" its own summon
            // to death.
            bool namedAlly = spell.NamedAllyStep && !onEnemy && target != monster && spell.UtilityReaches(monster, target);
            if (!onEnemy && target != monster && spell.Damage > 0 && Hit(spell, from, aim, target) && !namedAlly) return 0;

            // Aimed at the one of its side it names, the blow lands round him on the enemies only.
            if (namedAlly && spell.Damage > 0)
                foreach (var hit in enemies.Where(e => Hit(spell, from, aim, e)))
                    value += TargetWorth(spell, monster, hit, board.PartyBot, board.DungeonBot);

            if (spell.Damage > 0 && (onEnemy || spell.OnSelf))
            {
                foreach (var hit in enemies.Where(e => Hit(spell, from, aim, e)))
                    value += TargetWorth(spell, monster, hit, board.PartyBot, board.DungeonBot) + StripWorth(spell, monster, hit);
                if (spell.HurtsAllies)
                    foreach (var own in allies.Where(a => Hit(spell, from, aim, a)))
                    {
                        double harm = Blow(spell, monster, own);
                        if (board.PartyBot && own != monster && !own.EsInvocado && harm >= own.CurrentHP) return 0;
                        value -= harm;
                    }
            }

            // A throw aimed at the one it names takes an invulnerability off whoever its child's row
            // names, wherever he stands (the row's mask names him by template). It weighs more than
            // any blow on the one aimed at: Artand hit the Bear-Man's bear (about 240) rather than
            // throw his dice again (about 200) once they were ready, and the Bear-Man stayed
            // invulnerable for the rest of the fight.
            if (onEnemy)
                foreach (var (aimMask, row) in spell.StripsThroughChild)
                    if (EffectEngine.CumpleLaMascara(monster, target, aimMask))
                        foreach (var enemy in enemies)
                            if (enemy.Buffs.TieneEstado(row.Value)
                                && EffectEngine.CumpleLaMascara(monster, enemy, row.TargetMask ?? ""))
                                value += 1.5 * PerPointPerTurn(enemy, 25) * 1000;

            // A removal lasts into the enemy's next turn, so what it is worth is what he will hold
            // then, not what he has left now: during the monster's turn a player who has spent his
            // turn shows 0 and 0, and asking that kept self-cast removals (monster 2975's spell 2444,
            // summon 2976's 2448) from ever being cast. The rows path already asks the same.
            if (spell.Removal > 0 && onEnemy && HoldsPoints(target))
                value += spell.Removal * (20 + target.Level / 4.0);
            else if (spell.Removal > 0 && spell.OnSelf && spell.RemovalZoneRow != null)
            {
                // Cast on itself, it takes points from every enemy its zone reaches.
                var cells = EffectEngine.CasillasDelEfecto(spell.RemovalZoneRow, from, aim);
                foreach (var hit in enemies.Where(e => e.IsAlive && cells.Contains(e.CellId) && HoldsPoints(e)))
                    value += spell.Removal * (20 + hit.Level / 4.0);
            }

            if (spell.Heal > 0 && !onEnemy && spell.HealZoneRow != null)
            {
                // A heal over a zone gives back life to every one of its side it reaches and names.
                var cells = EffectEngine.CasillasDelEfecto(spell.HealZoneRow, from, aim);
                string mask = spell.HealZoneRow.TargetMask ?? "";
                foreach (var own in allies.Append(monster).Distinct())
                {
                    if (!own.IsAlive || !cells.Contains(own == monster ? from : own.CellId)) continue;
                    if (mask.Length > 0 && !EffectEngine.CumpleLaMascara(monster, own, mask)) continue;
                    value += HealWorth(board, own, spell.Heal);
                }
            }
            else if (spell.Heal > 0 && !onEnemy)
            {
                value += HealWorth(board, target, spell.Heal);
            }

            if (spell.Buff > 0 && !onEnemy)
                value += 10 + spell.Buff * 2 + monster.Level / 10.0;

            if (spell.Escape > 0 && !onEnemy && Tackled(target == monster ? from : target.CellId, enemies))
                value += 10 + spell.Escape * 2 + monster.Level / 10.0;

            // Cast on itself, a summon comes out round it all the same: the Enutrof ghost's Un
            // Tesoro Bien Custodiado (9213, range 0) calls his four keepers, and aimed at its own
            // cell it was worth nothing and never cast.
            if (spell.Summons && target == monster && (aim != from || spell.OnSelf))
            {
                // On the side the enemy is on, between them, not behind: a barricade behind its
                // caster shields him from nothing.
                int Nearest(int cell) => enemies.Count == 0 ? 0 : enemies.Min(e => MapGeometry.Distance(cell, e.CellId));
                value += 40 + monster.Level / 2.0 + 15 * (Nearest(from) - Nearest(aim));
                if (spell.SummonCellsFor(monster).Contains(aim)) value += 60;
            }

            // Cast on itself, a spell for enemies is never aimed at one, and weighed as one it was
            // worth nothing.
            if (spell.Utility > 0 && spell.OnSelf && spell.UtilityOnEnemies)
                value += OwnZoneUtility(spell);
            else if (spell.Utility > 0 && spell.UtilityAllyMasks.Count > 0)
            {
                // Aimed at the one of its side its masks name; a step of its script goes first.
                if (!onEnemy && target != monster && spell.UtilityReaches(monster, target))
                    value += spell.Utility + (spell.UtilityScripted ? ScriptedStep : 0);
            }
            else if (spell.Utility > 0 && spell.UtilityOwnSideMasks.Count > 0)
            {
                // Aimed at one of its side, never at itself: the Tynrils' Forca. One without range is
                // cast on itself and reaches its side by its zone: «Lo que será» sets its eight small
                // wheels turning that way (11639, «g» over the whole board), and aimed at one of them
                // it was refused, so they kept the colours they were born with.
                if (spell.OnSelf
                        ? target == monster && SpellEffects.De(spell.Id, spell.Grade).Any(row =>
                              !row.ForClientOnly && !EffectEngine.EsMarcadorDeGuion(row.EffectId)
                              && ReachOf(board, row, monster, from, aim).Any(who => spell.UtilityReachesOwnSide(monster, who)))
                        : !onEnemy && spell.UtilityReachesOwnSide(monster, target))
                    value += spell.Utility;
            }
            else if (spell.Utility > 0 && (spell.UtilityOnEnemies ? onEnemy && spell.UtilityReachesEnemy(monster, target) : target == monster)
                     && (!spell.UtilityOnEnemies || spell.UtilityZoneRow == null
                         || EffectEngine.CasillasDelEfecto(spell.UtilityZoneRow, from, aim).Contains(target.CellId)))
            {
                value += spell.Utility;
                // Of the aims round the enemy, the ones that leave its own side out of the zone
                // when its mask names them: the caster pushed off its own blows.
                if (spell.UtilityOnEnemies && spell.UtilityZoneRow is { } ring
                    && (ring.TargetMask ?? "").Split(',').Any(t => t.Trim() is "a" or "g" or "C" or "c"))
                {
                    var zone = EffectEngine.CasillasDelEfecto(ring, from, aim);
                    int own = allies.Append(monster).Distinct()
                                    .Count(a => a.IsAlive && zone.Contains(a == monster ? from : a.CellId)
                                                && EffectEngine.CumpleLaMascara(monster, a, ring.TargetMask ?? ""));
                    value -= own * spell.Utility * OwnSideInTheRing;
                }
            }

            return value;
        }

        /// <summary>
        /// What hitting an enemy is worth: the blow, a kill on top, and more the weaker he is --
        /// which is what makes the whole group go for the same one.
        /// </summary>
        /// <summary>
        /// What the invulnerability a cast takes off an enemy is worth (<see cref="Spell.Strips"/>):
        /// the same as a dispel of it (<see cref="BuffsWorth"/>), for the rows whose mask names him.
        /// </summary>
        private static double StripWorth(Spell spell, Fighter monster, Fighter enemy)
        {
            double worth = 0;
            foreach (var row in spell.Strips)
                if (enemy.Buffs.TieneEstado(row.Value) && EffectEngine.CumpleLaMascara(monster, enemy, row.TargetMask ?? ""))
                    worth += 0.6 * PerPointPerTurn(enemy, 25) * 1000;
            return worth;
        }

        /// <summary>Whether a spell, thrown at him or at one of his, takes off a state that shields this enemy.</summary>
        private static bool TakesOffAnInvulnerability(Spell spell, Fighter monster, Fighter enemy)
            => spell.Strips.Concat(spell.StripsThroughChild.Select(child => child.Row))
                    .Any(row => enemy.Buffs.TieneEstado(row.Value)
                                && EffectEngine.CumpleLaMascara(monster, enemy, row.TargetMask ?? ""));

        private static double Worth(Spell spell, Fighter monster, Fighter enemy)
            => TargetWorth(spell, monster, enemy, false);

        private static double TargetWorth(Spell spell, Fighter monster, Fighter enemy, bool partyBot, bool dungeonBot = false)
        {
            // An opponent's summon must strike the Kolosso to trigger its vulnerability.
            if (monster.EsInvocado && monster.TeamId != enemy.TeamId && enemy.MonsterId == 2986
                && enemy.Buffs.TieneEstado(56) && spell.Damage > 0 && spell.DamagesByMask(monster, enemy))
                return 150;

            return SpellStates.IsInvulnerable(enemy) || !spell.DamagesByMask(monster, enemy)
                ? 0 : WorthOfBlow(Blow(spell, monster, enemy), enemy, partyBot, dungeonBot);
        }

        // Both the beam search and revalidation use the current (possibly simulated) HP.
        // Spend a rescue on a party member before topping off a summon. Overhealing has no value.
        private static double HealWorth(Board board, Fighter who, double amount)
        {
            int missing = who.MaxHP - who.CurrentHP;
            if (who.MaxHP <= 0 || who.CurrentHP <= 0 || missing * 10 < who.MaxHP) return 0;
            double effective = Math.Min(amount, missing);
            if (!board.PartyBot) return effective * (who.CurrentHP * 2 < who.MaxHP ? 1.5 : 1.0);
            if (who.EsInvocado) return effective * 0.55;
            double fraction = (double)who.CurrentHP / who.MaxHP;
            // Save endangered allies first. At safe HP spend AP on the encounter instead.
            if (board.DungeonBot)
                return effective * (fraction <= 0.35 ? 7.0 : fraction <= 0.55 ? 3.8 : fraction <= 0.70 ? 1.6 : 0.40);
            return effective * (fraction <= 0.30 ? 4.5 : fraction <= 0.5 ? 2.6 : fraction <= 0.7 ? 1.45 : 0.85);
        }

        private static double WorthOfBlow(double blow, Fighter enemy, bool partyBot, bool dungeonBot)
        {
            double worth = Math.Min(blow, enemy.CurrentHP);
            if (blow >= enemy.CurrentHP) worth += enemy.MaxHP * 0.5;
            if (enemy.MaxHP > 0) worth *= 1.0 + 0.5 * (1.0 - (double)enemy.CurrentHP / enemy.MaxHP);
            if (partyBot && !enemy.EsInvocado && enemy.MaxHP > 0 && blow > 0)
            {
                // Removing a source of damage buys a whole party turn. If nobody can
                // finish it now, focus fire instead of splitting damage evenly.
                worth *= 1 + 0.65 * (1 - (double)enemy.CurrentHP / enemy.MaxHP);
                if (dungeonBot) worth *= 1.25 + 0.35 * (1 - (double)enemy.CurrentHP / enemy.MaxHP);
                if (blow >= enemy.CurrentHP) worth += Math.Min(enemy.MaxHP * 0.45, blow * 1.5);
            }
            if (enemy.EsInvocado) worth *= 0.6;
            return worth;
        }

        /// <summary>
        /// The blow as the fight would roughly deal it: the base, raised by the caster's
        /// characteristic of its element, its power and its fixed damage, cut by the target's
        /// resistance. An estimate to compare spells with, not the fight's own reckoning.
        /// </summary>
        public static double Blow(Spell spell, Fighter caster, Fighter target)
            => Blow(spell.Damage, spell.Element, caster, target);

        /// <param name="networkCombo">On an explosion set off with others, the combos of all of them, in percent.</param>
        public static double Blow(double baseDamage, ElementType element, Fighter caster, Fighter target, int networkCombo = -1)
        {
            int characteristic = Math.Max(0, caster.GetStatForElement(element));
            double raw = baseDamage * (100 + characteristic + Math.Max(0, caster.Power)) / 100.0 + caster.FlatDamage;
            int resistance = Math.Clamp(target.CappedResistance(target.GetResPctForElement(element)), -100, 100);
            // And a bomb's combo, as the fight deals it (FightHandler, THE COMBO): from nothing at
            // Combo I to +360% at XV -- the Tymador's Detonador is worth what the bombs have grown.
            int combo = networkCombo >= 0 ? networkCombo : Combo.PercentOf(caster);
            return Math.Max(0, raw * (100 - resistance) / 100.0 * (100 + combo) / 100.0);
        }

        // ─── A class spell, weighed row by row ─────────────────────────────────────────────

        /// <summary>
        /// Where a spell weighed by its rows may be aimed from a cell: its own cell when it
        /// reaches it, every fighter's cell, the free cells around the enemies -- a leap lands
        /// there, a line thrown there passes through them -- and, for a spell that summons, the
        /// free cells in its reach nearest to the enemy. The target is whoever stands there.
        /// </summary>
        /// <remarks>
        /// A lance thrown was only ever put down on one of the four cells next to its caster,
        /// whichever way the enemy was: the Forjalanza JondoBot threw it behind itself on its
        /// first turn.
        /// </remarks>
        /// <summary>
        /// The cells a summon or a trap may be put on, worked out once per decision rather than once
        /// for every cell the caster could cast from: the free ones nearest the enemy, and the ones an
        /// enemy is likeliest to walk on.
        /// </summary>
        private sealed class AimCache
        {
            private readonly Board _board;
            private readonly Fighter _monster;
            private readonly List<Fighter> _enemies;
            private List<int>? _toward;
            private List<(int Cell, double Odds)>? _likely;

            public AimCache(Board board, Fighter monster, List<Fighter> enemies, IReadOnlyCollection<(int Cell, int From)>? landings = null)
            {
                _board = board;
                _monster = monster;
                _enemies = enemies;
                Landings = landings ?? Array.Empty<(int, int)>();
            }

            /// <summary>
            /// The cells the bot's own casts land somebody on, and the cell each is cast from
            /// (MonsterTactics.PlanTurn): a summon cast from that cell is weighed on it too.
            /// </summary>
            public IReadOnlyCollection<(int Cell, int From)> Landings { get; }

            /// <summary>The free cells nearest the enemy, nearest first.</summary>
            public List<int> Toward => _toward ??= _enemies.Count == 0 ? new List<int>()
                : Enumerable.Range(0, MapGeometry.MaxCells)
                    .Where(c => c != _monster.CellId && _board.Walkable(c) && !_board.Occupied(c) && !_board.Trapped(c))
                    .OrderBy(c => _enemies.Min(e => MapGeometry.Distance(c, e.CellId)))
                    .Take(SummonCellsKept).ToList();

            /// <summary>Whether a summon can come out on the cell: walkable, with nobody and no trap on it.</summary>
            public bool Free(int cell) => _board.Walkable(cell) && !_board.Occupied(cell) && !_board.Trapped(cell);

            /// <summary>The free cells an enemy is likeliest to walk on, likeliest first.</summary>
            public List<(int Cell, double Odds)> Likely
            {
                get
                {
                    if (_likely != null) return _likely;
                    var threats = Threats(_board, _monster, _enemies);
                    _likely = Enumerable.Range(0, MapGeometry.MaxCells)
                        .Where(c => c != _monster.CellId && _board.Walkable(c) && !_board.Occupied(c) && !_board.Trapped(c))
                        .Select(c => (Cell: c, Odds: threats.Count == 0 ? 0 : threats.Max(t => TrapOdds(_board, new[] { c }, t.Cell, t.MP, _monster.CellId))))
                        .Where(c => c.Odds > 0)
                        .OrderByDescending(c => c.Odds).Take(TrapCellsKept).ToList();
                    return _likely;
                }
            }
        }

        /// <summary>What a pull that leaves the enemy next to the caster is worth, in turns of its damage.</summary>
        private const double PullShare = 0.25;

        /// <summary>«Invoca al último aliado muerto»: the two effects that bring the last of a side to fall back.</summary>
        private const int Revives = 780, RevivesToo = 1034;

        /// <summary>How many cells an aim is weighed from when where it is cast from matters.</summary>
        private const int DirectionalTries = 3;

        /// <summary>The zone shapes drawn from the caster's side: lines, the perpendicular, cones, half circles.</summary>
        private static readonly HashSet<char> DirectionalShapes = new() { 'L', 'l', 'T', 'V', 'U', 'W', '-', '/', 'A', 'a' };

        /// <summary>The ways back: to the cell before the last move (1100), the turn's start (1099), the fight's (784); and the teleport-or-swap (1101).</summary>
        private static readonly HashSet<int> Returning = new() { 1100, 1099, 784, 1101 };

        /// <summary>The effects that move someone, which way depending on where the caster stands.</summary>
        private static readonly HashSet<int> Moving = new()
        {
            EffectSupport.Push, EffectSupport.Pull, EffectSupport.Teleport, EffectSupport.SwapPositions,
            EffectSupport.PushWithoutDamage, EffectSupport.PushToTargetCell, EffectSupport.PullToTargetCell,
            EffectSupport.StepBack, EffectSupport.StepForward, 1021, 1022, 1023, 1104, 1105, 1106,
            EffectSupport.Carry, EffectSupport.Throw,
        };

        /// <summary>
        /// What a step of a boss's script is worth on top of its utility: more than any blow, so
        /// that it is played first -- the age-old minogolem goes to its next corner and raises its
        /// wall from there, not from the one it leaves.
        /// </summary>
        private const double ScriptedStep = 1000;

        /// <summary>How many of the cells nearest the enemy are kept for summons, and of the likeliest for traps.</summary>
        private const int SummonCellsKept = 40;
        private const int TrapCellsKept = 40;

        private static IEnumerable<(Fighter Target, int Aim)> AimsByRows(Board board, Spell spell, Fighter monster,
                                                                          int from, List<Fighter> enemies, AimCache? cache = null)
        {
            cache ??= new AimCache(board, monster, enemies);
            var aims = new HashSet<int>();
            if (spell.OnSelf || spell.MinRange == 0) aims.Add(from);
            bool Unseen(Fighter f) => f.TeamId != monster.TeamId && board.Hidden(f);
            if (!spell.OnSelf)
            {
                foreach (var fighter in board.Fighters)
                    if (fighter.IsAlive && !Unseen(fighter)) aims.Add(fighter == monster ? from : fighter.CellId);
                foreach (var enemy in enemies)
                    foreach (int cell in MapGeometry.GetNeighbors(enemy.CellId))
                        if (board.Walkable(cell) && !board.Occupied(cell)) aims.Add(cell);
                // Where an invisible one was last seen, and around it: a blow thrown there on a guess.
                foreach (var (_, seen) in Ghosts(board, monster))
                {
                    aims.Add(seen);
                    foreach (int cell in MapGeometry.GetNeighbors(seen))
                        if (board.Walkable(cell)) aims.Add(cell);
                }

                // The last ally to fall comes back on a free cell by the caster, or, when the spell
                // does not reach that near, on the free ones in its range nearest the enemy: Cycle
                // (2403) goes from 5 to 10 cells, and with the enemy next to him Grolloum had no
                // cell to try and brought nobody back.
                if (spell.Rows.Any(r => r.EffectId is Revives or RevivesToo))
                {
                    foreach (int cell in MapGeometry.GetNeighbors(from))
                        if (board.Walkable(cell) && !board.Occupied(cell)) aims.Add(cell);
                    if (spell.MinRange > 1)
                    {
                        int reach = spell.ReachFor(monster);
                        foreach (int cell in Enumerable.Range(0, MapGeometry.MaxCells)
                                     .Where(c => { int d = MapGeometry.Distance(from, c); return d >= spell.MinRange && d <= reach; })
                                     .Where(c => board.Walkable(c) && !board.Occupied(c) && OnItsLines(spell, from, c))
                                     .Where(c => !spell.NeedsLineOfSight || board.Sees(from, c))
                                     .OrderBy(c => enemies.Select(e => MapGeometry.Distance(c, e.CellId)).DefaultIfEmpty(0).Min())
                                     .Take(SummonCellsTried))
                            aims.Add(cell);
                    }
                }

                // A portal goes by the enemy, its way out, and by the caster, its way in.
                if (spell.LaysPortals)
                    foreach (int cell in MapGeometry.GetNeighbors(from))
                        if (board.Walkable(cell) && !board.Occupied(cell)) aims.Add(cell);

                // A throw lands what the caster carries on a free cell: next to it, to pick him up
                // again, and as far as it goes, out of his way.
                if (monster.Carrying != 0 && spell.Rows.Any(r => r.EffectId == EffectSupport.Throw))
                {
                    int reach = spell.ReachFor(monster);
                    var free = Enumerable.Range(0, MapGeometry.MaxCells)
                        .Where(c => { int d = MapGeometry.Distance(from, c); return d >= Math.Max(1, spell.MinRange) && d <= reach; })
                        .Where(c => board.Walkable(c) && !board.Occupied(c))
                        .ToList();
                    foreach (int cell in free.Where(c => MapGeometry.Distance(from, c) <= 1)) aims.Add(cell);
                    foreach (int cell in free.OrderByDescending(c => enemies.Where(e => e.Id != monster.Carrying)
                                                                           .Select(e => -MapGeometry.Distance(c, e.CellId))
                                                                           .DefaultIfEmpty(MapGeometry.Distance(from, c)).Max())
                                             .Take(ThrowCellsTried))
                        aims.Add(cell);
                }

                // A trap goes where the enemy is likely to walk: the free cells in its reach
                // with the best odds of being stepped on.
                if (spell.LaysTraps)
                {
                    int reach = spell.ReachFor(monster);
                    var likely = cache.Likely
                        .Where(c => c.Cell != from)
                        .Where(c => { int d = MapGeometry.Distance(from, c.Cell); return d >= spell.MinRange && d <= reach; })
                        .Take(TrapCellsTried);
                    foreach (var (cell, _) in likely) aims.Add(cell);
                }

                if (spell.SummonsByRow && enemies.Count > 0)
                {
                    int reach = spell.ReachFor(monster);
                    // Only cells it can be cast on are worth a place among the few tried: a summon
                    // cast in line and in sight (the Scaraleaf boss's Nacimiento) kept six cells
                    // off its lines and missed a legal one farther out.
                    var toward = cache.Toward
                        .Where(c => c != from)
                        .Where(c => { int d = MapGeometry.Distance(from, c); return d >= spell.MinRange && d <= reach; })
                        .Where(c => OnItsLines(spell, from, c))
                        .Where(c => !spell.NeedsLineOfSight || MapGeometry.Distance(from, c) <= 1 || board.Sees(from, c))
                        .Take(SummonCellsTried);
                    foreach (int cell in toward) aims.Add(cell);
                    // And where a bomb raises a wall over the enemy, with one of its kind already out.
                    foreach (int template in spell.Rows.Where(r => EffectEngine.EsInvocacion(r.EffectId) && BombWalls.WallSpell.ContainsKey(r.DiceNum))
                                                       .Select(r => r.DiceNum).Distinct())
                        foreach (int cell in WallCellsOver(board, monster, template, enemies))
                        {
                            int d = MapGeometry.Distance(from, cell);
                            if (cell != from && d >= spell.MinRange && d <= reach) aims.Add(cell);
                        }
                    // And where its own casts from here will land somebody: a creature there is a telefrag.
                    foreach (var (cell, castFrom) in cache.Landings)
                    {
                        if (castFrom != from) continue;
                        int d = MapGeometry.Distance(from, cell);
                        if (cell != from && d >= spell.MinRange && d <= reach && board.Walkable(cell) && !board.Occupied(cell))
                            aims.Add(cell);
                    }
                }
            }

            foreach (int aim in aims)
            {
                var there = aim == from ? monster
                    : board.Fighters.FirstOrDefault(f => f.IsAlive && f != monster && f.CellId == aim && !Unseen(f));
                yield return (there ?? monster, aim);
            }
        }

        /// <summary>How many far cells a throw is weighed on, besides the ones next to the caster.</summary>
        private const int ThrowCellsTried = 4;

        /// <summary>How wide a zone round the caster has to be to be weighed from its nearest cells only, and from how many.</summary>
        private const int WideOwnZone = 5;
        private const int WideOwnZoneTries = 3;

        /// <summary>How many of the cells nearest to the enemy a summon is weighed on.</summary>
        private const int SummonCellsTried = 6;

        /// <summary>How many of the likeliest cells a trap is weighed on.</summary>
        private const int TrapCellsTried = 8;

        /// <summary>
        /// Where the enemies are, as the monster knows it: each one it sees where he stands, each
        /// invisible one where he was last seen, with the MP he will walk on his turn.
        /// </summary>
        private static List<(Fighter Who, int Cell, int MP, double Sure)> Threats(Board board, Fighter monster, List<Fighter> enemies)
        {
            var threats = enemies.Select(e => (e, e.CellId, Math.Max(e.MaxMP, e.CurrentMP), 1.0)).ToList();
            foreach (var (ghost, seen) in Ghosts(board, monster))
                threats.Add((ghost, seen, Math.Max(ghost.MaxMP, ghost.CurrentMP), GuessOdds));
            return threats;
        }

        /// <summary>
        /// The odds an enemy walks onto a trap covering these cells on his coming turn -- a
        /// guess, the enemy not seeing it: best on his way to the monster within his MP, then
        /// next to the monster, where one who fights up close ends, then anywhere he can walk,
        /// and a little for later, a trap lasting until something steps on it.
        /// </summary>
        internal static double TrapOdds(Board board, IEnumerable<int> footprint, int enemyCell, int enemyMp, int monsterCell)
        {
            double best = 0;
            int apart = MapGeometry.Distance(enemyCell, monsterCell);
            foreach (int cell in footprint)
            {
                if (!board.Walkable(cell)) continue;
                int toCell = MapGeometry.Distance(enemyCell, cell);
                // Under him it waits for him to be moved onto it again, which is not his to choose.
                if (toCell == 0) continue;
                int toMonster = MapGeometry.Distance(cell, monsterCell);
                double odds = toCell > enemyMp ? 0.05
                    : toCell + toMonster == apart ? 0.5
                    : toMonster == 1 ? 0.35
                    : 0.15;
                best = Math.Max(best, odds);
            }
            return best;
        }

        /// <summary>
        /// What a cast of a class spell is worth, read the way the engine will apply it: row by
        /// row, whom each one reaches from <paramref name="from"/> aimed at <paramref name="aim"/>,
        /// and what it does to each of them.
        /// </summary>
        /// <remarks>
        /// <code>
        ///   damage    the blow of each row on each enemy it reaches, summed per enemy and then
        ///             worth what a kill and a weak enemy make it worth; on one of its own side,
        ///             twice its cost -- a JondoBot does not hit its own
        ///   heal      the life given back to a wounded one of its side, and lost if it is an enemy's
        ///   stats     each point by what it is (<see cref="StatWeight"/>): given to its side,
        ///             taken from the enemy; a buff it already carries from the same spell, nothing
        ///   summon    once, on a free cell, the nearer the enemy the better
        ///   sub-cast  the child spell's own rows, cast by whom and at whom the row says
        ///   delayed   a poison or a buff that waits on the turn's start or end, a little less
        /// </code>
        /// It replaces a summary that added every positive number of the spell as a buff --
        /// Bumerán Pérfido's four random characteristics made it 640, Punzón 200 -- and cast
        /// whatever did nothing it could weigh on itself: Eclipse, which only moves the lance,
        /// went out with no lance on the board.
        /// </remarks>
        internal static double ValueOfRows(Board board, Spell spell, Fighter monster, int from, int aim, List<Fighter> enemies)
        {
            var blows = new Dictionary<Fighter, double>();
            var heals = new Dictionary<Fighter, double>();
            Dictionary<Fighter, double>? friendlyDamage = null;
            double value = 0;
            int Nearest(int cell) => enemies.Count == 0 ? 0 : enemies.Min(e => MapGeometry.Distance(cell, e.CellId));
            var ghosts = Ghosts(board, monster);
            bool trapped = false;
            // The states this cast puts, as it goes: what it casts after them sees them, as the
            // engine resolves a sub-cast (EffectEngine.Resolver, «estadosAlEmpezar»), and its own
            // rows do not. Emboscada marks the enemy (130) and its turrets' specials strike whoever
            // carries the mark: weighed without it, they struck nobody.
            var marked = new List<(Fighter Who, int State)>();
            // The combos of the bomb network whose explosions are being weighed; -1 outside one.
            int network = -1;

            void Rows(int spellId, IReadOnlyList<SpellEffect> rows, Fighter caster, int castFrom, int castAim,
                      double weight, int depth)
            {
                bool summoned = false;
                bool replacedSummon = false;
                foreach (var row in rows)
                {
                    if (EffectEngine.EsMarcadorDeGuion(row.EffectId) || row.ForClientOnly) continue;
                    double timing = Timing(row);
                    if (timing <= 0) continue;
                    double chance = row.Probabilidad > 0 && row.Probabilidad < 100 ? row.Probabilidad / 100.0 : 1.0;
                    double p = weight * timing * chance;
                    int id = row.EffectId;

                    if (id is KillsAndReplaces or KillsAndReplacesBySummon)
                    {
                        var replaced = ReachOf(board, row, caster, castFrom, castAim)
                            .FirstOrDefault(w => CanReplace(caster, row, w));
                        if (replaced != null && !summoned && row.DiceNum > 0 && EffectEngine.CasterMeets(caster, row))
                        {
                            value += p * (SummonStanding(monster, caster, row) + 15 * (Nearest(castFrom) - Nearest(replaced.CellId)));
                            summoned = true;
                            replacedSummon = true;
                        }
                        continue;
                    }

                    if (id is Revives or RevivesToo)
                    {
                        // The last of its side to fall, back on the aimed cell with the die's share
                        // of his life (FightHandler.ResucitarAsync): worth what a summon is, the
                        // more the more life he comes back with. With nobody fallen it does
                        // nothing -- Halouine's Plantas Zombis was never cast while it weighed
                        // nothing at all.
                        var fallen = board.LastFallen?.Invoke(caster);
                        if (fallen != null && !summoned && depth == 0 && castAim != castFrom && board.Walkable(castAim)
                            && !board.Occupied(castAim) && !board.Trapped(castAim) && EffectEngine.CasterMeets(caster, row))
                        {
                            double share = Math.Clamp(Math.Max(row.DiceNum, row.DiceSide), 1, 100) / 100.0;
                            // Cycle gives Grolloum the zombie needed by White Jelly. Closing into
                            // melee for a regular hit must not outrank starting that mechanic.
                            double mechanic = monster.MonsterId == 2942 && spell.Id == 2403 ? 160 : 0;
                            value += p * ((150 + 1.5 * fallen.Level) * (0.3 + 0.7 * share)
                                          + 15 * (Nearest(castFrom) - Nearest(castAim)) + mechanic);
                            summoned = true;
                        }
                        continue;
                    }

                    bool twin = EffectEngine.EsDobleDelLanzador(id);
                    if (EffectEngine.EsInvocacion(id) || twin)
                    {
                        // Put down where it was aimed: a free cell, and the nearer the enemy the
                        // better. It plays every turn from then on, so it is worth a blow or two --
                        // when the fight's limit lets it out at all --, the more the longer it
                        // stands (SummonStanding); what it deals is counted at the plan's end. A
                        // double -- the Sram's, a copy of it that locks and takes the blows -- goes
                        // out the same way; the engine does not count it against the limit.
                        if (!summoned && castAim != castFrom && board.Walkable(castAim) && !board.Occupied(castAim)
                            && !board.Trapped(castAim) && EffectEngine.CasterMeets(caster, row)
                            && (twin || board.CanSummon == null || board.CanSummon(caster, row.DiceNum, Math.Max(1, row.DiceSide))))
                        {
                            value += p * ((twin ? 150 + 1.5 * monster.Level : SummonStanding(monster, caster, row))
                                          + 15 * (Nearest(castFrom) - Nearest(castAim)));
                            summoned = true;
                        }
                        continue;
                    }

                    if (id == EffectEngine.ColocaUnaTrampa)
                    {
                        // A trap: its own spell on whoever steps on it, times the odds anybody
                        // does. Put on a free cell, one per cast, not over another of its side's,
                        // and each one out already makes the next less likely to be walked on.
                        if (trapped || depth > 0 || row.DiceNum <= 0) continue;
                        if (castAim == castFrom || !board.Walkable(castAim) || board.Occupied(castAim) || board.Trapped(castAim)) continue;
                        trapped = true;
                        var footprint = EffectEngine.CasillasDelEfecto(row, castFrom, castAim);
                        if (footprint.Count == 0) footprint = new List<int> { castAim };
                        double crowd = Math.Pow(TrapCrowding, board.TrapsOut());
                        foreach (var (who, cell, mp, sure) in Threats(board, monster, enemies))
                        {
                            double odds = TrapOdds(board, footprint, cell, mp, castFrom) * sure * crowd;
                            if (odds <= 0) continue;
                            double sprung = TrapBlow(caster, who, row.DiceNum, Math.Max(1, row.DiceSide), castAim, 0);
                            blows.TryGetValue(who, out double had);
                            blows[who] = had + sprung * odds * p;
                        }
                        continue;
                    }

                    if (id == Jondo.Unity.World.Combat.EffectSupport.Visibility)
                    {
                        // Invisible: the enemy cannot aim at it, only guess. Worth more to one
                        // under half its life, nothing to one already out of sight, and the
                        // opposite of a gift on an enemy.
                        foreach (var who in ReachOf(board, row, caster, castFrom, castAim))
                        {
                            if (IsInvisible(who)) continue;
                            double worth = p * InvisibleShare * who.MaxHP
                                           * (who.CurrentHP * 2 < who.MaxHP ? 1.5 : 1.0);
                            value += who.TeamId == monster.TeamId ? worth : -worth;
                        }
                        continue;
                    }

                    // Whom it reaches -- but not an invisible enemy where he really is: nobody on
                    // this side knows that. He counts where he was last seen, on a guess.
                    var reached = ReachOf(board, row, caster, castFrom, castAim)
                        .Where(w => w.TeamId == monster.TeamId || !board.Hidden(w)).ToList();
                    bool damage = IsDamage(id);
                    if (damage && ghosts.Count > 0 && HitsEnemies(row))
                    {
                        var zone = EffectEngine.CasillasDelEfecto(row, castFrom, castAim);
                        foreach (var (ghost, seen) in ghosts)
                        {
                            if (!zone.Contains(seen)) continue;
                            double guess = Blow(Average(row), ElementOf(id, caster), caster, ghost) * p * GuessOdds;
                            blows.TryGetValue(ghost, out double had);
                            blows[ghost] = had + guess;
                        }
                    }
                    if (reached.Count == 0) continue;

                    if (id == EffectSupport.Kill)
                    {
                        // Killed outright, whatever shields him (EffectEngine.MataAlObjetivo): a blow
                        // worth the enemy's whole life. The miaumiau ghost of «Examen de paso» strikes
                        // from afar and kills whoever stands beside it («os au càc»); weighed as
                        // nothing, it kept to its claw's range and never came to bite. Its own side's
                        // -- the bomb its explosion takes, the turret replaced -- go by their own rows.
                        foreach (var who in reached.Where(w => w.TeamId != monster.TeamId))
                        {
                            blows.TryGetValue(who, out double had);
                            blows[who] = had + who.CurrentHP * p;
                        }

                        // One of its own summons eaten on purpose: the row names it (F) and another
                        // gives the caster something for it. Uwabami's 17207 swallows its bottle for
                        // 100 % damage; weighed as nothing, it never did.
                        if (reached.Any(w => w.TeamId == monster.TeamId && w != caster && w.EsInvocado
                                             && NamedBy(row.TargetMask, w.MonsterId))
                            && rows.Any(r => r.EffectId is 120 or 138 && r.DiceNum > 0 && r.TargetMask == "C"))
                            value += OwnSummonEaten * p;
                        continue;
                    }

                    if (id == EffectSupport.DisableState)
                    {
                        // A state switched off for a while: an enemy's invulnerability is worth what
                        // it shields (BuffsWorth). The offering of the miaumiau ghost's tomb walks up
                        // to the ghost and takes it off; weighed as nothing, it stood where it came out.
                        var state = SpellStates.Of(row.Value);
                        if (state == null || !(state.Invulnerable || state.InvulnerableMelee || state.InvulnerableRange)) continue;
                        foreach (var who in reached.Where(w => w.Buffs.TieneEstado(row.Value)))
                        {
                            // A replacement may deliberately trade the caster's shield for the new summon.
                            if (replacedSummon && who == caster) continue;
                            double worth = 0.6 * PerPointPerTurn(who, 25) * 1000 * p;
                            value += who.TeamId == monster.TeamId ? -worth : worth;
                        }
                        continue;
                    }

                    if (damage)
                    {
                        double dice = Average(row) + BaseBonus(board, caster, spellId);
                        var element = ElementOf(id, caster);
                        foreach (var who in reached)
                        {
                            double blow = Shielded(caster, castFrom, who) ? 0
                                : (network >= 0 ? Blow(dice, element, monster, who, network) : Blow(dice, element, caster, who)) * p;
                            if (who.TeamId != monster.TeamId)
                            {
                                blows.TryGetValue(who, out double had);
                                blows[who] = had + blow;
                                // Life stolen: half of it back to whoever stole it.
                                if (StealsLife(id) && caster.TeamId == monster.TeamId)
                                {
                                    heals.TryGetValue(caster, out double healed);
                                    heals[caster] = healed + blow / 2;
                                }
                            }
                            else
                            {
                                // One of its own that hands blows back -- the Yopuka's strategist --
                                // is struck on purpose: it takes its share of the blow, and what it
                                // takes goes to every enemy around it. Any other of its own, never.
                                var echo = EchoOf(who);
                                if (echo.Share > 0 && who.EsInvocado)
                                {
                                    double taken = Math.Min(blow * echo.AllyDamageTaken, who.CurrentHP);
                                    value -= taken * EchoSelfCost;
                                    foreach (var enemy in enemies.Where(e => MapGeometry.Distance(e.CellId, who.CellId) <= echo.Radius))
                                    {
                                        blows.TryGetValue(enemy, out double had);
                                        blows[enemy] = had + taken * echo.Share;
                                    }
                                }
                                // In the wreck, cannonball fire can also damage the rebel spirit and nearby cannonballs.
                                else if (caster.MonsterId != 2921 || spellId != 2438 || who.MonsterId is not (2918 or 2921))
                                {
                                    if (board.PartyBot && !who.EsInvocado && who != monster && blow > 0)
                                    {
                                        friendlyDamage ??= new();
                                        friendlyDamage[who] = friendlyDamage.GetValueOrDefault(who) + blow;
                                    }
                                    value -= blow * (who.EsInvocado ? 1.0 : 2.0);
                                }
                            }
                        }
                        continue;
                    }

                    // The fixed heals of the other elements too (2998 to 3002), grown by their own
                    // characteristic: the Amargura de la Psicopompa heals in his best element (32950).
                    if (id == Jondo.Unity.World.Combat.EffectSupport.FireHeal || id == Jondo.Unity.World.Combat.EffectSupport.HealPercent
                        || id == Jondo.Unity.World.Combat.EffectSupport.FlatHeal || EffectEngine.IsFixedHeal(id))
                    {
                        foreach (var who in reached)
                        {
                            double amount = id == Jondo.Unity.World.Combat.EffectSupport.HealPercent
                                ? who.MaxHP * Average(row) / 100.0
                                : id == Jondo.Unity.World.Combat.EffectSupport.FlatHeal ? Average(row)
                                : id == Jondo.Unity.World.Combat.EffectSupport.FireHeal
                                    ? Average(row) * (100 + Math.Max(0, caster.Intelligence)) / 100.0
                                    : Average(row) * (100 + Math.Max(0, EffectEngine.FixedHealPoints(row, caster, board.Round))) / 100.0;
                            amount *= p;
                            if (who.TeamId == monster.TeamId)
                            {
                                heals.TryGetValue(who, out double had);
                                heals[who] = had + amount;
                            }
                            else value -= Math.Min(amount, who.MaxHP - who.CurrentHP);
                        }
                        continue;
                    }

                    if (EffectEngine.EsDeLaFamiliaDeSublanzar(id))
                    {
                        if (depth >= ValueDepth || row.DiceNum <= 0) continue;
                        var child = SpellEffects.De(row.DiceNum, Math.Max(1, row.DiceSide));
                        // The states put so far, on for what it casts, and off again after.
                        var applied = marked.Distinct().Where(m => !m.Who.Buffs.TieneEstado(m.State)).ToList();
                        foreach (var (who, state) in applied) who.Buffs.PonerEstado(state);
                        try
                        {
                            // Where the bot stands is where it would cast from, not where it is now.
                            foreach (var (childCaster, childFrom, childAim) in SubCasts(row, caster, castFrom, castAim,
                                                                                        reached, w => w == monster ? from : w.CellId))
                                Rows(row.DiceNum, child, childCaster, childFrom, childAim, p * SubCastShare, depth + 1);
                        }
                        finally
                        {
                            foreach (var (who, state) in applied) who.Buffs.QuitarEstado(state);
                        }
                        continue;
                    }

                    if (id == EffectEngine.ActivarBomba)
                    {
                        // «Activa una bomba»: each bomb it reaches casts its own explosion, from its
                        // cell and at its grade (EffectEngine, ActivarBomba) -- the Tymador's
                        // Detonador on a bomb by the enemy is the bomb's blow on him.
                        if (depth >= ValueDepth) continue;
                        foreach (var (bomb, combo) in BombChain(board.Fighters, reached))
                        {
                            int explosion = Bombs.Explosion(bomb.MonsterId);
                            if (explosion == 0) continue;
                            int before = network;
                            network = combo;
                            Rows(explosion, SpellEffects.De(explosion, Math.Max(1, bomb.GradeIndex)), bomb, bomb.CellId, bomb.CellId,
                                 p, depth + 1);
                            network = before;
                        }
                        continue;
                    }

                    if (id is EffectEngine.ShieldPerLevel or EffectEngine.ShieldPerLife)
                    {
                        // A shield: life the next blows take first, worth as life is to whom gets it.
                        foreach (var who in reached)
                        {
                            if (who.TeamId != monster.TeamId) continue;
                            double shield = id == EffectEngine.ShieldPerLevel ? caster.StatLevel * Average(row) / 100.0
                                                                              : who.MaxHP * Average(row) / 100.0;
                            value += shield * LifeWorth(who) * ShieldShare * p * (who.EsInvocado ? 0.5 : 1.0);
                        }
                        continue;
                    }

                    if (id == DamageTakenTimes)
                    {
                        // «Daños sufridos x#1%»: on an enemy above a hundred, every blow of its side
                        // worth that much more while it lasts; on one of its own below a hundred,
                        // the enemy's blows that much less.
                        double share = (Average(row) - 100) / 100.0;
                        foreach (var who in reached)
                        {
                            bool mine = who.TeamId == monster.TeamId;
                            if (mine && share < 0)
                                value += -share * IncomingPerTurn(enemies) * LifeWorth(who) * (1 + FutureTurns(row.Duration)) * p;
                            else if (!mine && share > 0)
                                value += share * TurnDamageOf(monster) * (0.5 + FutureTurns(row.Duration)) * p;
                        }
                        continue;
                    }

                    if (id == DamageTakenLess)
                    {
                        // «-#1 de daños recibidos»: that much off each enemy blow, three or four a turn.
                        foreach (var who in reached.Where(w => w.TeamId == monster.TeamId))
                            value += Average(row) * BlowsPerTurn * LifeWorth(who) * (1 + FutureTurns(row.Duration)) * p;
                        continue;
                    }

                    if (id == EffectSupport.AddState && row.Value != 0)
                        foreach (var who in reached) marked.Add((who, row.Value));

                    if (id == EffectSupport.AddState && row.Duration >= 1)
                    {
                        // A state is mostly what the rows that read it do -- the plan plays them --,
                        // but some are worth by themselves: out of reach on its own side, unable to
                        // strike on the enemy's, for the enemy's coming turn.
                        var state = SpellStates.Of(row.Value);
                        if (state == null) continue;
                        foreach (var who in reached)
                        {
                            bool mine = who.TeamId == monster.TeamId;
                            if (mine && !who.Buffs.TieneEstado(row.Value))
                            {
                                double shielded = state.Invulnerable ? 1.0 : (state.InvulnerableMelee || state.InvulnerableRange) ? 0.5 : 0;
                                value += shielded * IncomingPerTurn(enemies) * LifeWorth(who) * p * (who.EsInvocado ? 0.3 : 1.0);
                            }
                            else if (!mine && state.CantDealDamage)
                                value += IncomingPerTurn(new List<Fighter> { who }) * LifeWorth(monster) * p;
                        }
                        continue;
                    }

                    if (id == ShortensEffects)
                    {
                        // Effects that end sooner: half of what a dispel takes off, on whom it reaches.
                        foreach (var who in reached)
                        {
                            double worth = 0.5 * BuffsWorth(who) * p;
                            value += who.TeamId == monster.TeamId ? -worth : worth;
                        }
                        continue;
                    }

                    if (id == EffectEngine.DesvelaLosInvisibles)
                    {
                        // An invisible enemy in the zone is seen again: no more guessing where to strike.
                        var zone = EffectEngine.CasillasDelEfecto(row, castFrom, castAim);
                        foreach (var (ghost, seen) in ghosts)
                            if (zone.Contains(seen) || zone.Contains(ghost.CellId)) value += TurnDamageOf(monster) * 0.3 * p;
                        continue;
                    }

                    if (id == Erodes)
                    {
                        // Erosion: a share of every blow it takes stays off its maximum for good.
                        foreach (var who in reached.Where(w => w.TeamId != monster.TeamId))
                            value += Average(row) / 100.0 * TurnDamageOf(monster) * ErosionShare * p;
                        continue;
                    }

                    if (id == EffectSupport.Push && depth == 0)
                    {
                        // A push into something: the crash's damage on whom it reaches, as the
                        // engine reckons it (EffectEngine.DanoDeColision).
                        foreach (var who in reached.Where(w => w.TeamId != monster.TeamId && w != caster))
                        {
                            int short_ = Pushed(board, who.CellId, castFrom, Math.Max(1, row.DiceNum), away: true).Short;
                            if (short_ <= 0) continue;
                            double crash = EffectEngine.DanoDeColision(caster.Level, caster.PushDamage, 0, short_);
                            blows.TryGetValue(who, out double had);
                            blows[who] = had + crash * p;
                        }
                        continue;
                    }

                    if (id == EffectSupport.Pull && depth == 0 && !PlayerSpells.Contains(spell.Id))
                    {
                        // A pull brings the enemy to its blows: worth a share of a turn's damage,
                        // whole when he lands next to it. Weighed at nothing, Halouine's Rastrimán
                        // was never cast and its melee boss walked after whoever kept away.
                        // A class spell's pull is the plan's to weigh, as it moves the board (Simulation).
                        foreach (var who in reached.Where(w => w.TeamId != monster.TeamId && w != caster))
                        {
                            int before = MapGeometry.Distance(who.CellId, castFrom);
                            int after = MapGeometry.Distance(Pushed(board, who.CellId, castFrom, Math.Max(1, row.DiceNum), away: false).Cell, castFrom);
                            if (after >= before) continue;
                            double closer = after <= 1 ? 1.0 : (before - after) / (double)before;
                            value += PullShare * TurnDamageOf(monster) * closer * p;
                        }
                        continue;
                    }

                    if (id == Dispel)
                    {
                        // What it takes off: the enemy's buffs, worth what they would have done; one
                        // of its own side's, the same lost.
                        foreach (var who in reached)
                        {
                            double worth = BuffsWorth(who) * p;
                            value += who.TeamId == monster.TeamId ? -worth : worth;
                        }
                        continue;
                    }

                    if (id is EffectSupport.VitalityPercentBonus or EffectSupport.VitalityPercentBoost
                        or EffectSupport.VitalityFlatBonus)
                    {
                        // Life given, the percentage of it on its own maximum: Vitalidad's +20 % is
                        // 1,333 of a JondoBot's 6,666. Worth more the less life is left.
                        foreach (var who in reached)
                        {
                            if (who.TeamId != monster.TeamId || AlreadyHas(who, spellId)) continue;
                            double life = id == EffectSupport.VitalityFlatBonus ? Average(row) : who.MaxHP * Average(row) / 100.0;
                            value += life * LifeWorth(who) * p * (who.EsInvocado ? 0.5 : 1.0);
                        }
                        continue;
                    }

                    var (characteristic, sign) = DatabaseManager.EffectMeta(id);
                    if (characteristic > 0 && sign != 0 && Raising.Contains(characteristic) && sign > 0)
                    {
                        // A buff that makes the blows hit harder, weighed by the turns it lasts
                        // after this one: what it does to the blows of this turn is in the plan,
                        // which plays them with it on (MonsterTactics.Planner).
                        foreach (var who in reached)
                        {
                            if (who.TeamId != monster.TeamId || AlreadyHas(who, spellId)) continue;
                            value += Average(row) * PerPointPerTurn(who, characteristic) * FutureTurns(row.Duration) * p
                                     * (who.EsInvocado ? 0.3 : 1.0);
                        }
                        continue;
                    }
                    if (characteristic > 0 && sign != 0)
                    {
                        double amount = Average(row) * sign * StatWeight(characteristic) * p
                                        * (row.Duration >= 2 ? 1.3 : 1.0);
                        foreach (var who in reached)
                        {
                            bool mine = who.TeamId == monster.TeamId;
                            if (mine && amount > 0 && AlreadyHas(who, spellId)) continue;
                            double onHim = amount * (who.EsInvocado ? 0.5 : 1.0);
                            // Holding out is worth twice as much to one of its side under half its life.
                            if (mine && amount > 0 && Defensive.Contains(characteristic) && who.CurrentHP * 2 < who.MaxHP)
                                onHim *= 2;
                            // Points taken are only ever the ones he has: Influencia's "-100 MP"
                            // is all of them, six, not a hundred.
                            if (onHim < 0 && (characteristic == 1 || characteristic == 23))
                            {
                                int held = characteristic == 1 ? Math.Max(who.MaxAP, who.CurrentAP) : Math.Max(who.MaxMP, who.CurrentMP);
                                onHim = Math.Max(onHim, -held * StatWeight(characteristic) * p);
                            }
                            value += mine ? onHim : -onHim;
                        }
                    }
                }
            }

            Rows(spell.Id, spell.Rows, monster, from, aim, 1.0, 0);

            if (friendlyDamage != null && friendlyDamage.Any(pair => pair.Value >= pair.Key.CurrentHP)) return 0;
            foreach (var (enemy, blow) in blows) value += WorthOfBlow(blow, enemy, board.PartyBot, board.DungeonBot);
            foreach (var (own, healed) in heals) value += HealWorth(board, own, healed);
            return value;
        }

        /// <summary>What the life a creature that hands blows back loses to them is worth, as a share of it.</summary>
        private const double EchoSelfCost = 0.3;

        /// <summary>What a summon of its own eaten for what it gives is worth: more than a plain blow.</summary>
        private const double OwnSummonEaten = 120;

        /// <summary>Whether a row's mask names this very creature («F6378»).</summary>
        private static bool NamedBy(string? mask, int monster)
            => (mask ?? "").Split(',').Any(part => part.Trim() == "F" + monster);

        /// <summary>
        /// The base damage a spell has gained on its caster (293, «+#3 de daños básicos»): what Ira de
        /// Yopuka adds to itself each turn it waits, the Ocra's charged arrows.
        /// </summary>
        internal static int BaseBonus(Board board, Fighter caster, int spellId)
            => spellId <= 0 ? 0 : SpellModifiers.Total(caster, spellId, SpellAspect.DanoBase, board.Round);

        /// <summary>Whether an effect deals damage: the ten of an element (91-100), and the best and worst element's.</summary>
        internal static bool IsDamage(int effect)
            => (effect >= EffectSupport.FirstDamage && effect <= EffectSupport.LastDamage)
               || effect is BestElementDamage or WorstElementDamage or BestElementLifeSteal;

        /// <summary>Whether a damage effect gives the caster life: 91-95, and the best element's theft.</summary>
        internal static bool StealsLife(int effect) => effect <= LastLifeSteal || effect == BestElementLifeSteal;

        /// <summary>The element a damage effect deals: its own, or the caster's best or worst.</summary>
        internal static ElementType ElementOf(int effect, Fighter caster)
        {
            if (effect is BestElementDamage or BestElementLifeSteal or WorstElementDamage)
            {
                var elements = new[]
                {
                    (ElementType.Earth, caster.Strength), (ElementType.Fire, caster.Intelligence),
                    (ElementType.Water, caster.Chance), (ElementType.Air, caster.Agility),
                };
                return effect == WorstElementDamage
                    ? elements.OrderBy(e => e.Item2).First().Item1
                    : elements.OrderByDescending(e => e.Item2).First().Item1;
            }
            return ElementOfDamage(effect);
        }

        /// <summary>«Daños del mejor elemento» (2822), «del peor» (2832), and life stolen with the best (2828).</summary>
        private const int BestElementDamage = 2822;
        private const int WorstElementDamage = 2832;
        private const int BestElementLifeSteal = 2828;

        /// <summary>«Daños sufridos x#1%» (1163) and «-#1 de daños recibidos» (265).</summary>
        private const int DamageTakenTimes = 1163;
        private const int DamageTakenLess = 265;

        /// <summary>«Duración de los efectos: -#1» (1075).</summary>
        private const int ShortensEffects = 1075;

        /// <summary>«#1% daños sufridos incurables» (776), erosion.</summary>
        private const int Erodes = 776;

        /// <summary>What share of a turn of blows a point of erosion is worth: it pays off over the fight.</summary>
        private const double ErosionShare = 0.3;

        /// <summary>A shield is life that goes when the effect ends: a little less than life.</summary>
        private const double ShieldShare = 0.8;

        /// <summary>The blows a turn has, three or four.</summary>
        private const double BlowsPerTurn = 3.5;

        /// <summary>A turn of a fighter's blows, roughly: ten of base damage per AP, raised by its best element and its power.</summary>
        internal static double TurnDamageOf(Fighter who)
        {
            int best = Math.Max(Math.Max(who.Strength, who.Intelligence), Math.Max(who.Chance, who.Agility));
            return Math.Max(6, Math.Max(who.MaxAP, who.CurrentAP)) * BaseDamagePerAp * (100 + Math.Max(0, best) + Math.Max(0, who.Power)) / 100.0;
        }

        /// <summary>The blows the enemy's coming turn threatens: the strongest of them, a turn of his.</summary>
        internal static double IncomingPerTurn(IReadOnlyList<Fighter> enemies)
            => enemies.Count == 0 ? 0 : enemies.Max(TurnDamageOf);

        /// <summary>
        /// Where a push or a pull leaves whom it moves, and how many of its cells it could not go:
        /// straight away from the caster, or toward him, one cell at a time, stopped by what cannot
        /// be walked or by anybody.
        /// </summary>
        /// <param name="stops">
        /// Cells that stop the one moved dead on them: the bomb walls that would catch him --
        /// «desplazar una entidad a un muro detendrá su desplazamiento y le infligirá daños».
        /// </param>
        internal static (int Cell, int Short) Pushed(Board board, int cell, int from, int cells, bool away,
                                                     IReadOnlyCollection<int>? stops = null)
        {
            var (x, y) = MapGeometry.CellToPoint(cell);
            var (fx, fy) = MapGeometry.CellToPoint(from);
            int dx = Math.Sign(x - fx), dy = Math.Sign(y - fy);
            if (!away) { dx = -dx; dy = -dy; }
            if (dx == 0 && dy == 0) return (cell, 0);
            int at = cell;
            for (int step = 0; step < cells; step++)
            {
                var (cx, cy) = MapGeometry.CellToPoint(at);
                int next = MapGeometry.PointToCell(cx + dx, cy + dy);
                if (!MapGeometry.IsValid(next) || !board.Walkable(next) || board.Occupied(next) || next == from)
                    return (at, cells - step);
                at = next;
                if (stops != null && stops.Contains(at)) return (at, 0);
            }
            return (at, 0);
        }

        /// <summary>«Desembruja al objetivo» (132): the dispellable rows of whom it reaches, off.</summary>
        private const int Dispel = 132;

        /// <summary>
        /// Whether a blow of the caster's does nothing to this one: a state shields him from it at
        /// that distance -- Influencia's Invulnerable (269), Duelo Yopukil's at range (375) --, or a
        /// state of the caster's keeps him from dealing damage at all.
        /// </summary>
        internal static bool Shielded(Fighter caster, int from, Fighter who)
            => SpellStates.ShieldsFromBlow(who, MapGeometry.Distance(from, who.CellId))
               || SpellStates.KeepsFromDealingDamage(caster);

        /// <summary>The characteristics that make one's blows hit harder: power, damage and the four elements.</summary>
        private static readonly HashSet<int> Raising = new() { 25, 16, 10, 13, 14, 15 };

        /// <summary>
        /// What one point of a characteristic that raises the blows adds to a turn of them: a turn of
        /// a fighter's blows as roughly ten of base damage per AP, raised by its best element and its
        /// power -- some 1,900 for a JondoBot --, and a point of power or of the element its share of
        /// it; a point of damage is a point on each of the three or four blows of a turn.
        /// </summary>
        internal static double PerPointPerTurn(Fighter who, int characteristic)
        {
            int best = Math.Max(Math.Max(who.Strength, who.Intelligence), Math.Max(who.Chance, who.Agility));
            double multiplier = 100 + Math.Max(0, best) + Math.Max(0, who.Power);
            double turn = Math.Max(6, Math.Max(who.MaxAP, who.CurrentAP)) * BaseDamagePerAp * multiplier / 100.0;
            return characteristic == 16 ? Math.Max(6, who.MaxAP) / 3.0 : turn / multiplier;
        }

        /// <summary>Base damage per AP of a class's blows, before the characteristics: about thirty for three AP.</summary>
        private const double BaseDamagePerAp = 10;

        /// <summary>
        /// The turns after this one a buff of this duration is still on, each a little less sure than
        /// the one before: Potencia's three are two more turns, worth 0.8 and 0.64.
        /// </summary>
        internal static double FutureTurns(int duration)
        {
            double total = 0, weight = FutureDiscount;
            for (int turn = 1; turn < Math.Min(duration, 5); turn++, weight *= FutureDiscount) total += weight;
            return total;
        }

        private const double FutureDiscount = 0.8;

        /// <summary>
        /// What a point of life given back or added is worth to whom gets it: little at full life, a
        /// point for a point at half of it, half as much again below that.
        /// </summary>
        internal static double LifeWorth(Fighter who)
        {
            double missing = who.MaxHP <= 0 ? 0 : 1.0 - (double)who.CurrentHP / who.MaxHP;
            return 0.25 + 1.5 * missing;
        }

        /// <summary>
        /// What a fighter's dispellable rows are worth to him: each characteristic by its weight for
        /// the turns it has left, a state that keeps him out of reach -- invulnerable -- as much as a
        /// turn of blows, and a malus he carries counted against.
        /// </summary>
        internal static double BuffsWorth(Fighter who)
        {
            double worth = 0;
            foreach (var row in who.Buffs.Puestos)
            {
                if (!Buffs.TakenByADispel(row)) continue;
                double turns = Math.Max(1, row.Duracion);
                if (row.Estado != 0 && row.EffectId == EffectSupport.AddState)
                {
                    var state = SpellStates.Of(row.Estado);
                    if (state != null && (state.Invulnerable || state.InvulnerableMelee || state.InvulnerableRange))
                        worth += 0.6 * PerPointPerTurn(who, 25) * 1000;
                    continue;
                }
                if (row.Caracteristica <= 0 || row.Cuanto == 0) continue;
                double each = Raising.Contains(row.Caracteristica) ? PerPointPerTurn(who, row.Caracteristica) : StatWeight(row.Caracteristica);
                worth += row.Cuanto * each * Math.Min(turns, 3);
            }
            return worth;
        }

        /// <summary>
        /// The children a sub-cast row brings out, as the engine resolves them (EffectEngine.SubCastOf):
        /// who casts each, from where, at what -- the candidate its mask picked, the parent's caster,
        /// the parent's cell, the nearest one; and only so many when its value caps them. The Steamer's
        /// Evolución has its turret pass the evolution back to him and he casts it at the turret
        /// (1017, «at the parent's caster»): read as «at the candidate», the turret's states landed
        /// on the Steamer.
        /// </summary>
        internal static IEnumerable<(Fighter Caster, int From, int Aim)> SubCasts(SpellEffect row, Fighter caster, int from, int aim,
                                                                               IReadOnlyList<Fighter> reached,
                                                                               Func<Fighter, int>? cellOf = null)
        {
            cellOf ??= w => w.CellId;
            var rule = EffectEngine.SubCastOf(row.EffectId);
            var candidates = reached.Where(w => w.IsAlive).ToList();
            if (rule.CappedByValue && row.Value > 0 && row.Value < 999 && candidates.Count > row.Value)
                candidates = candidates.Take(row.Value).ToList();
            if (rule.Aim == EffectEngine.SubCastAim.Nearest && candidates.Count > 1)
                candidates = candidates.OrderBy(w => aim >= 0 ? MapGeometry.Distance(aim, cellOf(w)) : 0).ThenBy(w => w.Id).Take(1).ToList();
            foreach (var candidate in candidates)
            {
                var childCaster = rule.ByTheOrigin ? caster : rule.ByTheCandidate ? candidate : caster;
                int childFrom = childCaster == caster ? from : cellOf(childCaster);
                int childAim = rule.Aim switch
                {
                    EffectEngine.SubCastAim.ParentCaster or EffectEngine.SubCastAim.Origin => from,
                    EffectEngine.SubCastAim.ParentCell => aim >= 0 ? aim : cellOf(candidate),
                    _ => cellOf(candidate),
                };
                yield return (childCaster, childFrom, childAim);
            }
        }

        /// <summary>
        /// The bombs a detonation sets off -- the ones it reaches and the network of each
        /// (<see cref="BombWalls.Network"/>) -- with the combos each one explodes with. Worked out
        /// before any goes off: a bomb that has blown up holds no wall.
        /// </summary>
        internal static List<(Fighter Bomb, int Combo)> BombChain(IEnumerable<Fighter> everybody, IEnumerable<Fighter> reached)
        {
            var all = everybody.ToList();
            var chain = new List<(Fighter Bomb, int Combo)>();
            foreach (var bomb in reached.Where(b => b.IsAlive))
            {
                if (chain.Any(c => c.Bomb == bomb)) continue;
                var network = BombWalls.Network(all, bomb);
                int combo = Combo.PercentOfNetwork(network);
                chain.AddRange(network.Select(one => (one, combo)));
            }
            return chain;
        }

        /// <summary>
        /// Where a bomb raises a wall over an enemy: in line with a bomb of its kind the caster has
        /// out, on the far side of the enemy, between two and seven cells from it -- the wall runs
        /// between the two and hits him as it is raised, and again when his turn begins inside.
        /// </summary>
        private static IEnumerable<int> WallCellsOver(Board board, Fighter monster, int template, List<Fighter> enemies)
        {
            var bombs = board.Fighters.Where(f => f.IsAlive && f.EsInvocado && f.Invocador == monster.Id && f.MonsterId == template).ToList();
            foreach (var bomb in bombs)
            {
                var (bx, by) = MapGeometry.CellToPoint(bomb.CellId);
                foreach (var enemy in enemies)
                {
                    var (ex, ey) = MapGeometry.CellToPoint(enemy.CellId);
                    if (bx != ex && by != ey) continue;
                    int dx = Math.Sign(ex - bx), dy = Math.Sign(ey - by);
                    for (int k = 1; k <= BombWalls.MaxGap; k++)
                    {
                        int cell = MapGeometry.PointToCell(ex + dx * k, ey + dy * k);
                        if (!MapGeometry.IsValid(cell)) break;
                        int gap = MapGeometry.Distance(bomb.CellId, cell);
                        if (gap > BombWalls.MaxGap) break;
                        if (gap >= BombWalls.MinGap && board.Walkable(cell) && !board.Occupied(cell)) yield return cell;
                    }
                }
            }
        }

        /// <summary>The life from which a summon counts whole for standing on the board: a turret, a doll.</summary>
        private const double SturdySummonLife = 1500;

        // Graine de Dremoan (2415) replaces a zombie on either side (A,E74,g).
        // The player's summon bears state 74 after Pourrissement accéléré. The other
        // route is a monster revived by Dremoan, which may have no summoner.
        private static bool IsDremoanSeed(SpellEffect row)
            => row.EffectId == KillsAndReplaces && row.DiceNum == 2971;

        private static bool CanReplace(Fighter caster, SpellEffect row, Fighter target)
        {
            if (IsDremoanSeed(row))
                return target != caster && target.Buffs.TieneEstado(74)
                    && (target.EsInvocado || (target.IsMonster && target.TeamId == caster.TeamId));
            // Most replacements target a friendly summon. The Dark Hornbeam needs an enemy summon (J).
            return target.EsInvocado && (target.TeamId != caster.TeamId) == (row.TargetMask == "J");
        }

        /// <summary>
        /// What a creature put down is worth for standing on the board -- blocking, taking blows,
        /// being there to cast its own --: a blow or two of the bot's, the more the longer it lasts.
        /// A 315-life spider (Invocación de Arakna) was worth as much as a 1,890-life turret, and
        /// every class opened its turn with one.
        /// </summary>
        private static double SummonStanding(Fighter monster, Fighter caster, SpellEffect row)
        {
            double whole = 150 + 1.5 * monster.Level;
            var recipe = Summons.De(row.DiceNum, Math.Max(1, row.DiceSide));
            if (recipe == null) return whole;
            int life = Summons.VidaDelInvocado(recipe.Vida, caster.StatLevel, recipe.VidaFija);
            return whole * (0.3 + 0.7 * Math.Min(1, life / SturdySummonLife));
        }

        /// <summary>How many cells a cast through one portal is weighed from: where it lands moves with each.</summary>
        private const int PortalTries = 6;

        /// <summary>A cast through the portals: where it lands, the way out it comes from, the bonus of the network.</summary>
        internal readonly record struct Projection(int Landing, int Exit, int Bonus);

        /// <summary>
        /// Where a spell cast from a cell at a portal comes out, as the fight projects it
        /// (FightHandler.Projection): the portal on, a network behind it to go through, the caster
        /// one the portals let in; the vector from the caster to the portal laid from the way out,
        /// and «+#3% daños, +#1% de daños por casilla que separe entre 2 portales». Null when the
        /// spell would land on the portal itself. Landing is -1 when nothing may be cast through:
        /// the aim leads off the board, off its ground, or out of sight of the way out.
        /// </summary>
        internal static Projection? ThroughPortals(Board board, Spell spell, Fighter caster, int from, int aim)
        {
            if (!spell.ThroughPortals || board.Portals == null) return null;
            var network = board.Portals();
            if (network == null || network.Count < 2) return null;
            var entry = network.At(aim);
            if (entry == null || !entry.Active || !caster.IsAlive) return null;
            long Occupant(int cell)
                => board.Fighters.FirstOrDefault(f => f.IsAlive && !f.EstaCargado && (f == caster ? from : f.CellId) == cell)?.Id ?? 0;
            var chain = network.Chain(entry, Occupant);
            if (chain.Count < 2) return null;
            int exit = chain[chain.Count - 1].Cell;
            int lands = PortalNetwork.Projection(from, entry.Cell, exit);
            if (!MapGeometry.IsValid(lands) || !board.Walkable(lands)
                || spell.NeedsLineOfSight && lands != exit && !board.Sees(exit, lands))
                return new Projection(-1, exit, 0);
            return new Projection(lands, exit, PortalNetwork.BonusPercent(chain));
        }

        /// <summary>
        /// What a cast is worth, from a cell at a cell: weighed row by row where it lands -- beyond
        /// the portals' way out when it is aimed at one, as if cast from there, its damage and
        /// healing grown by the network's bonus, the masks' «R» told so --, or by its summary.
        /// </summary>
        internal static double ValueOfCast(Board board, Spell spell, Fighter monster, int from, int aim,
                                           List<Fighter> enemies, List<Fighter> allies, Fighter target)
        {
            if (spell.ShieldReleaseMark is { } mark && monster.Buffs.TieneEstado(56)
                && ReachOf(board, mark, monster, from, aim).Any(who =>
                    who.TeamId != monster.TeamId && !board.Hidden(who)))
                return ScriptedStep * spell.Cost;
            if (spell.ShieldRelease && monster.Buffs.TieneEstado(56))
                return ScriptedStep * spell.Cost;
            if (!spell.HasRows) return Value(spell, monster, target, aim, from, enemies, allies, board);
            if (ThroughPortals(board, spell, monster, from, aim) is { } through)
            {
                if (through.Landing < 0) return 0;
                board.ThroughPortal?.Invoke(true);
                try
                {
                    return ValueOfRows(board, spell, monster, through.Exit, through.Landing, enemies) * (100 + through.Bonus) / 100.0;
                }
                finally
                {
                    board.ThroughPortal?.Invoke(false);
                }
            }
            double byRows = ValueOfRows(board, spell, monster, from, aim, enemies);
            return byRows > 0 ? byRows : OwnZoneUtility(spell);
        }

        /// <summary>
        /// A spell cast on itself for the enemies round it, worth its utility every turn. The
        /// tactirelle's and the chalutier's put a state round them and push or pull: row by row
        /// that is worth nothing, and they passed every turn. In the game they cast it every turn,
        /// whoever stands round them.
        /// </summary>
        private static double OwnZoneUtility(Spell spell)
            => spell.Utility > 0 && spell.OnSelf && spell.UtilityOnEnemies ? spell.Utility : 0;

        /// <summary>«Mata al objetivo y lo sustituye por la invocación» (405), and its twin (2796).</summary>
        internal const int KillsAndReplaces = 405;
        internal const int KillsAndReplacesBySummon = 2796;

        /// <summary>How deep a spell's sub-casts are followed, and how much of theirs counts.</summary>
        /// <remarks>
        /// Four: the Zobal's masks take the mask he wears off three sub-spells down (18634 at
        /// grade 1, then 2, then 5); followed two deep, every mask he put on stayed on.
        /// </remarks>
        private const int SubCastDepth = 4;

        /// <summary>
        /// How deep the weighing of a spell (<see cref="ValueOfRows"/>) follows its sub-casts, as
        /// deep as the copy of the fight: the Steamer's Emboscada strikes three sub-casts down --
        /// its activation, the turret's special, the turret's blow.
        /// </summary>
        private const int ValueDepth = SubCastDepth;
        private const double SubCastShare = 0.9;

        /// <summary>
        /// What going invisible is worth, as a share of the life of whoever goes invisible: the
        /// blow or so of the enemy's that cannot be aimed. For a JondoBot, 333 of its 6,666 --
        /// on 2 AP as much as its best blow per AP --, half as much again under half its life.
        /// </summary>
        private const double InvisibleShare = 0.05;

        /// <summary>How much less likely a trap is walked on for each one of its side already out.</summary>
        private const double TrapCrowding = 0.7;

        /// <summary>Whether a row's mask takes in enemies -- all of them, or the players among them.</summary>
        private static bool HitsEnemies(SpellEffect row)
            => (row.TargetMask ?? "").Split(',').Select(t => t.Trim().TrimStart('*'))
                                     .Any(t => t == "A" || t == "H");

        /// <summary>
        /// What a trap's own spell does to the one who steps on it, the spell going off on the
        /// trap's centre with him on it: the rows whose zone takes his cell in -- Fragmentación
        /// hits the centre with one row and three rings around it with three more, and he is in
        /// the centre, not in the rings --, its sub-casts' as far as they go, and the AP and MP
        /// it takes from him.
        /// </summary>
        private static double TrapBlow(Fighter caster, Fighter victim, int spell, int grade, int centre, int depth)
        {
            double total = 0;
            foreach (var row in SpellEffects.De(spell, grade))
            {
                if (EffectEngine.EsMarcadorDeGuion(row.EffectId) || row.ForClientOnly || Timing(row) <= 0) continue;
                int id = row.EffectId;
                bool onHim = EffectEngine.CasillasDelEfecto(row, centre, centre).Contains(centre);
                if (id >= Jondo.Unity.World.Combat.EffectSupport.FirstDamage && id <= Jondo.Unity.World.Combat.EffectSupport.LastDamage)
                {
                    if (onHim && HitsEnemies(row)) total += Blow(Average(row), ElementOfDamage(id), caster, victim) * Timing(row);
                }
                else if (EffectEngine.EsDeLaFamiliaDeSublanzar(id) && depth < SubCastDepth && row.DiceNum > 0)
                    total += SubCastShare * TrapBlow(caster, victim, row.DiceNum, Math.Max(1, row.DiceSide), centre, depth + 1);
                else if (onHim && HitsEnemies(row))
                {
                    var (characteristic, sign) = DatabaseManager.EffectMeta(id);
                    if (sign < 0 && (characteristic == 1 || characteristic == 23))
                    {
                        int held = characteristic == 1 ? Math.Max(victim.MaxAP, victim.CurrentAP) : Math.Max(victim.MaxMP, victim.CurrentMP);
                        total += Math.Min(Average(row), held) * StatWeight(characteristic);
                    }
                }
            }
            return total;
        }

        /// <summary>The life-stealing blows run from 91 to 95; 96 to 100 only hurt.</summary>
        private const int LastLifeSteal = 95;

        /// <summary>
        /// Whether a row goes off at the cast, later -- a poison or a buff hooked on the start or
        /// the end of a turn, worth a little less -- or on something this turn cannot count on.
        /// </summary>
        private static double Timing(SpellEffect row)
        {
            bool now = false, later = false;
            foreach (var trigger in row.Disparadores())
            {
                if (string.Equals(trigger, EffectEngine.AlLanzar, StringComparison.OrdinalIgnoreCase)) now = true;
                else if (string.Equals(trigger, EffectEngine.AlEmpezarElTurno, StringComparison.OrdinalIgnoreCase)
                         || string.Equals(trigger, EffectEngine.AlAcabarElTurno, StringComparison.OrdinalIgnoreCase)) later = true;
            }
            return now ? 1.0 : later ? 0.7 * Repeats(row) : 0;
        }

        /// <summary>
        /// How many times a row that waits on the turn's start or end goes off: once for each
        /// turn it lasts -- a poison of three turns bites three times --, each a little less sure
        /// than the one before, and no more than four counted.
        /// </summary>
        private static double Repeats(SpellEffect row)
        {
            int turns = row.Duration < 0 ? 4 : Math.Clamp(row.Duration, 1, 4);
            double total = 0, weight = 1;
            for (int i = 0; i < turns; i++, weight *= 0.8) total += weight;
            return total;
        }

        /// <summary>
        /// The amount a row deals or gives: its dice, as the fight rolls them. Never its value,
        /// which is a parameter for most rows -- the state a 950 puts, the spell a 1160 casts --
        /// and read as an amount it made every state a buff of five thousand points.
        /// </summary>
        private static double Average(SpellEffect row)
            => row.DiceSide > row.DiceNum ? (row.DiceNum + row.DiceSide) / 2.0 : row.DiceNum;

        /// <summary>The element of a damage effect: 91-95 steal life and 96-100 only hurt, water, earth, air, fire, neutral.</summary>
        private static ElementType ElementOfDamage(int effect) => ((effect - 91) % 5) switch
        {
            0 => ElementType.Water,
            1 => ElementType.Earth,
            2 => ElementType.Air,
            3 => ElementType.Fire,
            _ => ElementType.Neutral,
        };

        /// <summary>
        /// What one point of a characteristic is worth to a fighter of level 200 with 1,500 in
        /// every element -- a JondoBot: an AP is a spell, a hundred of an element a few percent
        /// of every blow, a point of resistance a point of every blow taken.
        /// </summary>
        private static double StatWeight(int characteristic) => characteristic switch
        {
            1 => 55,                   // action points
            23 => 30,                  // movement points
            19 => 8,                   // range
            26 => 10,                  // summons
            16 => 4,                   // damage
            18 => 2,                   // critical hits
            25 => 0.35,                // power
            10 or 13 or 14 or 15 => 0.25, // strength, chance, agility, intelligence
            11 => 0.2,                 // vitality
            49 => 1.5,                 // heals
            78 or 79 => 1.5,           // escape, lock
            27 or 28 => 1,             // AP and MP dodge
            82 or 83 => 1,             // AP and MP withdrawal
            96 => 0.8,                 // shield points
            >= 33 and <= 37 => 3,      // resistance in percent: a point off every blow taken
            101 => 3,                  // the same against every element (1076, Protección Goblina's)
            // The damage percentages, a point on every blow dealt; and the ones taken, which a
            // resistance lowers (DamagePercentages), a point on every blow taken.
            120 or 122 or 123 or 125 => 3,
            107 => 3,                  // final damage in percent (1171, 1172)
            121 or 124 or 141 or 142 => -3,
            44 => 0.02,                // initiative
            0 or 97 => 0,              // life and its loss go by the blows and heals
            71 => 0,                   // a state: what it does is in the rows that read it
            _ => 0.5,
        };

        /// <summary>The characteristics that keep one standing: shield, resistances, vitality.</summary>
        private static readonly HashSet<int> Defensive = new() { 96, 33, 34, 35, 36, 37, 101, 11 };

        /// <summary>Whether a fighter already carries a row of this spell: a buff is not stacked on itself.</summary>
        private static bool AlreadyHas(Fighter who, int spellId)
            => who.Buffs.Puestos.Any(b => b.HechizoOrigen == spellId);

        /// <summary>Whom a row reaches: the board's reading, or a plain one of its zone and sides.</summary>
        private static IReadOnlyList<Fighter> ReachOf(Board board, SpellEffect row, Fighter caster, int from, int aim)
        {
            if (board.Reach != null) return board.Reach(row, caster, from, aim);
            // A starred mask gates the whole row, including any sub-casts it would expand.
            if (!EffectEngine.CasterMeets(caster, row)) return Array.Empty<Fighter>();

            var cells = EffectEngine.CasillasDelEfecto(row, from, aim);
            var inside = cells.Count > 0 ? new HashSet<int>(cells) : new HashSet<int> { aim };
            var parts = (row.TargetMask ?? "").Split(',').Select(p => p.Trim())
                                              .Where(p => p.Length > 0 && p[0] != '*').ToList();
            var templates = parts.Where(p => p.Length > 1 && p[0] == 'F' && int.TryParse(p.Substring(1), out _))
                                 .Select(p => int.Parse(p.Substring(1))).ToList();
            bool self = parts.Contains("C"), own = parts.Contains("a"), other = parts.Contains("A"), mates = parts.Contains("g");

            var reached = new List<Fighter>();
            if (self) reached.Add(caster);
            foreach (var who in board.Fighters)
            {
                if (!who.IsAlive || reached.Contains(who)) continue;
                int cell = who == caster ? from : who.CellId;
                if (!inside.Contains(cell)) continue;
                bool mine = who.TeamId == caster.TeamId;
                bool takes = parts.Count == 0 ? cell == aim
                           : (own && mine) || (other && !mine) || (mates && mine && who != caster)
                             || (parts.Contains("J") && !mine && who.EsInvocado);
                if (templates.Count > 0 && (!who.IsMonster || !templates.Contains(who.MonsterId))) takes = false;
                if (takes) reached.Add(who);
            }
            return reached;
        }

        /// <summary>
        /// Whether a blow aimed there from there reaches that fighter: the cells of its zone as the
        /// engine draws them (<see cref="EffectEngine.CasillasDelEfecto"/>), rings and lines with
        /// their own shape; a spell with no zone row, a disc of its radius.
        /// </summary>
        private static bool Hit(Spell spell, int from, int aim, Fighter who)
            => spell.ZoneRow != null
                ? spell.BlowOnTheAim && who.CellId == aim
                  || EffectEngine.CasillasDelEfecto(spell.ZoneRow, from, aim).Contains(who.CellId)
                : MapGeometry.Distance(aim, who.CellId) <= spell.Zone;

        /// <summary>Same row or same column of the diamond grid: a straight line.</summary>
        private static bool InLine(int a, int b)
        {
            var (ax, ay) = MapGeometry.CellToPoint(a);
            var (bx, by) = MapGeometry.CellToPoint(b);
            return ax == bx || ay == by;
        }

        /// <summary>As far along one axis as along the other: a diagonal of the diamond grid.</summary>
        private static bool OnDiagonal(int a, int b)
        {
            var (ax, ay) = MapGeometry.CellToPoint(a);
            var (bx, by) = MapGeometry.CellToPoint(b);
            return Math.Abs(ax - bx) == Math.Abs(ay - by);
        }

        /// <summary>
        /// Whether the aimed cell lies where the spell's level lets it be cast: anywhere, along the
        /// straight lines (CastInLine), along the diagonals (CastInDiagonal) or along both.
        /// </summary>
        /// <summary>The share of a ring's utility lost for each of the caster's side the ring also takes.</summary>
        private const double OwnSideInTheRing = 0.25;

        /// <summary>Whether a row's zone leaves out the cell it is aimed at: a ring, a cross without its centre.</summary>
        internal static bool MissesItsCentre(SpellEffect row)
        {
            const int centre = 300;
            return !EffectEngine.CasillasDelEfecto(row, centre, centre).Contains(centre);
        }

        internal static bool OnItsLines(Spell spell, int from, int aim)
            => !spell.InLine && !spell.InDiagonal
               || spell.InLine && InLine(from, aim)
               || spell.InDiagonal && OnDiagonal(from, aim);
    }
}
