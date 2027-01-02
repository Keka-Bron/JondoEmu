using Jondo.Unity.World.Combat;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// What has to be done with an already resolved effect: apply it and tell the client.
    /// The engine decides WHAT happens; whoever calls it decides how it is sent on the wire.
    /// </summary>
    public sealed class Outcome
    {
        public Fighter Sobre { get; init; } = null!;
        /// <summary>The concrete caster after following a hidden spell chain.</summary>
        public Fighter Caster { get; set; }

        /// <summary>
        /// A sub-cast's child that waits on a trigger, and on whom: nothing to apply or announce,
        /// only a hook to put -- see FightHandler.EngancharLoPendiente.
        /// </summary>
        public bool EnganchePendiente { get; init; }

        public bool BlockedChallengeMove { get; init; }

        /// <summary>One row of a monster spell armed on <see cref="Sobre"/>, the row in <see cref="Efecto"/>.</summary>
        public bool FilaArmada { get; init; }
        /// <summary>
        /// The fighter from whose cell a hidden chained spell is visually launched. Damage still
        /// belongs to <see cref="Caster"/>; a nearest-target rebound merely travels from its
        /// previous victim to the next one on the client.
        /// </summary>
        public Fighter AnimationCaster { get; init; }
        public SpellEffect Efecto { get; init; } = null!;
        public Buff Buff { get; init; }
        public int HechizoOrigen { get; init; }
        public int NivelOrigen { get; init; }

        /// <summary>The caster's turn ends once this cast has gone out (effect 1031).</summary>
        public bool AcabaElTurno { get; init; }

        /// <summary>The fight ends once this action is over, won by the team its die names (effect 3402).</summary>
        public bool EndsTheFight { get; init; }

        /// <summary>The caster plays twice a round from now on, its second turn this far into the round, in percent (effect 4059).</summary>
        public int PlaysTwice { get; init; }

        /// <summary>A staging of the fight's map to play, by its uniqueId (effect 2192); -1 for none.</summary>
        public int Staging { get; init; } = -1;

        /// <summary>The fight's scene goes on to its next phase (effect 2194).</summary>
        public bool ScenePhase { get; init; }

        /// <summary>A spell given or taken for the fight (3405, 3406): the bearer's bar is drawn again.</summary>
        public bool SpellBarChanged { get; init; }

        /// <summary>A choice proposed to the bearer (3008), by its ChoicesDataRoot id; 0 for none.</summary>
        public int Choice { get; init; }

        /// <summary>
        /// Whether this row comes out of a spell's CRITICAL list: the jxm carries it as its f9.
        /// A critical cast runs the whole chain on the critical lists, and a spell with none
        /// runs its ordinary one unflagged.
        /// </summary>
        public bool Critico { get; set; }

        /// <summary>The caster picked <see cref="Sobre"/> up (effect 50): it rides on him from now on.</summary>
        public bool Carga { get; init; }

        /// <summary>The caster threw <see cref="Sobre"/> (effect 51) to <see cref="CasillaHasta"/>.</summary>
        public bool Lanza { get; init; }

        /// <summary>The rows of the two states a lift put, or a throw took off, in the order they are told.</summary>
        public IReadOnlyList<(Fighter Who, Buff Row)> CarryRows { get; init; } = System.Array.Empty<(Fighter, Buff)>();

        /// <summary>
        /// The copies Tymadura left (effect 1097), already on the board. The caster himself went
        /// from <see cref="CasillaDesde"/> to <see cref="CasillaHasta"/>.
        /// </summary>
        public List<Fighter> Ilusiones { get; init; }

        /// <summary>If the effect changes a characteristic on the spot, which one and by how much.</summary>
        public int Caracteristica { get; init; }
        public int Cuanto { get; init; }

        /// <summary>If the effect chains another spell, which one and at which grade.</summary>
        public int HechizoEncadenado { get; init; }
        public int GradoEncadenado { get; init; }

        /// <summary>
        /// A concrete damage row selected inside a chained spell. Root-cast damage still follows
        /// the ordinary damage pipeline; this marker preserves the target and spell-bonus
        /// snapshot of a hidden 792/1160/2160 execution.
        /// </summary>
        public bool NestedDamage { get; init; }
        public int DamageElement { get; init; }
        public int DamageDistance { get; init; }
        public int DamageSpellBonus { get; init; }
        /// <summary>A chained blow resolved while its target's invulnerability was removed or disabled,
        /// before a later row restored it. This applies only to the selected recipient.</summary>
        public bool IgnoreReappliedShield { get; init; }
        public bool CriticalDamage { get; init; }

        /// <summary>
        /// On the blow of a bomb set off by a 1009, what the combos of its whole network add to it, in
        /// percent (<see cref="Combo.PercentOfNetwork"/>); null on any other blow.
        /// </summary>
        public int? NetworkCombo { get; set; }

        /// <summary>
        /// If the effect moves somebody, from where to where. Minus one when it moves nobody.
        /// </summary>
        public int CasillaDesde { get; init; } = -1;
        public int CasillaHasta { get; init; } = -1;
        public bool Mueve => CasillaHasta >= 0 && CasillaHasta != CasillaDesde;

        /// <summary>
        /// True when the engine does not know yet what this effect does but DOES know that it lasts and that the
        /// client draws it. It is sent to the panel all the same and noted in the log, instead of being thrown
        /// away silently, which is what used to be done with fourteen whole families.
        /// </summary>
        public bool SoloParaElPanel { get; init; }

        /// <summary>The creature template that has to be brought onto the board, if the effect summons.</summary>
        public int Invoca { get; init; }

        /// <summary>
        /// Where the summon goes: the cell of the resolution that summoned it -- a fixed cell of a
        /// ';' zone, a chained spell's own cell -- and not always the cast's. Minus one: the cast's.
        /// </summary>
        public int CasillaDeLaInvocacion { get; init; } = -1;

        /// <summary>A spell's cooldown on the bearer changed (1036, 1045): his client is told.</summary>
        public bool CambiaLaRecarga { get; init; }

        /// <summary>2023, 1026 or 1025: the caster's runes or glyphs, or the traps of a zone, go off now.</summary>
        public int ActivaSuelo { get; init; }

        /// <summary>
        /// Everybody's states when the spell reached its 2023 or 1026, by fighter: the runes and
        /// glyphs read them as they go off (<see cref="ActivaSuelo"/>) -- the caster's markers,
        /// the target's (Sobrecarga Rúnica's 6980) -- though the spell's later rows take them off.
        /// </summary>
        public IReadOnlyDictionary<long, HashSet<int>> EstadosAlActivar { get; init; }

        /// <summary>
        /// The cells whose runes a 2023 sets off: its zone round the aimed cell -- Runificación's
        /// one rune, the one under each fighter its sub-cast reaches --, or null for every rune of
        /// the caster's (a zone over the whole map: Sobrecarga Rúnica's «todas las runas»). A
        /// 1026's too, for a monster's glyphs: Selección uncovers the one blop on the cell aimed
        /// at, and Bolgrot's Fuego, over the whole map, sets all of his off.
        /// </summary>
        public IReadOnlyCollection<int> CeldasActivadas { get; init; }

        /// <summary>
        /// The caster's glyphs on the board when the spell reached its 1026. A later row of the
        /// same spell may dispel them («Activa los glifos», then «Disipa los glifos»: Bolgrot's
        /// Fuego, Pacto Maléfico, the Pyramid's curse), and the engine takes them off as it
        /// resolves that row, before the fight sets these off.
        /// </summary>
        public IReadOnlyList<Jondo.Unity.World.Fights.Glifo> GlifosAlActivar { get; init; }

        /// <summary>The life, in percent, the last ally to fall comes back with (780, 1034); zero for any other outcome.</summary>
        public int Revive { get; init; }

        /// <summary>The glyphs a 2018 took off the board, for the client to be told.</summary>
        public List<Jondo.Unity.World.Fights.Glifo> GlifosQuitados { get; init; }

        /// <summary>Effect 141: kills the target, with no calculation in between.</summary>
        public bool Fulmina { get; init; }

        /// <summary>
        /// A pull whose bearer's own marks for being drawn in (MA) went on while the cast was
        /// resolved (EffectEngine.MarksOfBeingDrawnIn): its MA is not fired again at the end.
        /// </summary>
        public bool DrawnInAnswered { get; set; }

        /// <summary>The double a 180 has just put on the board, for the fight to announce.</summary>
        public Fighter Doble { get; init; }

        /// <summary>
        /// A child cast held back until the creatures summoned before it in the same spell are on
        /// the board (see <see cref="EffectEngine.HoldBackUntilBorn"/>): the fight casts it, by
        /// <see cref="HeldCaster"/>, at <see cref="Sobre"/> and <see cref="HeldCell"/>, when it reaches this
        /// outcome in the order.
        /// </summary>
        public bool HeldChild { get; init; }
        public Fighter HeldCaster { get; init; }
        public int HeldSpell { get; init; }
        public int HeldGrade { get; init; }
        public int HeldCell { get; init; } = -1;
        /// <summary>
        /// Whom the held child is aimed at, when it is a fighter and not a cell of the ground: it is cast
        /// where he stands by then. Grougalorasalar's trial (11740) summons, takes the dragon to his end
        /// of the track (11658) and casts 11552 on him, which sets the pillars; aimed at the cell he had
        /// left, it reached nobody and the board had none.
        /// </summary>
        public Fighter HeldAim { get; init; }
        public bool HeldCritical { get; init; }

        /// <summary>
        /// The cell the spell that produced this outcome was aimed at, when it was resolved: what a
        /// chained cast's jwe 300 names, though a row of the same cast has moved its target since
        /// -- Estela's sub-cast goes out on 371, where the Selatrop stood, not on the 427 he jumped
        /// to (frame 10). Minus one when not known.
        /// </summary>
        public int CeldaDelLanzamiento { get; set; } = -1;

        /// <summary>A Forgelance child cast, including a cast at an empty cell, announced once before its rows.</summary>
        public bool ForgelanceCast { get; init; }

        /// <summary>
        /// A portal to lay on this cell (1181), with the placing row in <see cref="Efecto"/>: the
        /// fight lays it, since what it does to the network -- which portal goes, which turns on
        /// -- is told frame by frame. Minus one for any other outcome.
        /// </summary>
        public int PortalAt { get; init; } = -1;

        /// <summary>
        /// Who stood on <see cref="PortalAt"/> when the portal was laid: a row of the same cast
        /// may have moved him before the fight tells it (Estela's caster jumps away), and the
        /// portal goes down off while he is there.
        /// </summary>
        public long PortalOccupant { get; init; }

        /// <summary>The cells whose portals a 1183 switches off, until the caster's next turn.</summary>
        public List<int> PortalsOffAt { get; init; }

        /// <summary>The cells whose portals a 4007 takes off the board for good.</summary>
        public List<int> PortalsGoneAt { get; init; }

        /// <summary><see cref="Sobre"/> goes through the portal he stands on (1182, "Teleportal").</summary>
        public bool Teleportal { get; init; }

        /// <summary>
        /// <see cref="Sobre"/> walks after <see cref="Caster"/> (2184), up to this many cells;
        /// zero for any other outcome.
        /// </summary>
        public int Follows { get; init; }

        /// <summary>
        /// <see cref="Caster"/> walks up to <see cref="Sobre"/> with the MP he holds (2187,
        /// "Sigue al objetivo"); see FightHandler.ApproachAsync.
        /// </summary>
        public bool ApproachesTarget { get; init; }

        /// <summary>
        /// A mark laid that casts nothing and only shows: a prison glyph (4040) or a preview mark
        /// (4074). It is in the fight's glyphs, so it expires, is dispelled and is told again to a
        /// client that comes back like any other.
        /// </summary>
        public Jondo.Unity.World.Fights.Glifo ShownMark { get; init; }

        /// <summary>The cells this outcome took off the board (4076) or gave back to it (4075).</summary>
        public IReadOnlyList<int> CellsSwitched { get; init; }

        /// <summary>The cells this outcome added to the caster's body (2191) or took from it (2193), by <see cref="Efecto"/>.</summary>
        public IReadOnlyList<int> HitboxCells { get; init; }

        /// <summary>The challenge this outcome fails (2877, FightInvalidateChallenge); zero for any other.</summary>
        public int InvalidatesChallenge { get; init; }

        /// <summary>
        /// A script marker going off now: 3793, or 3792 for a Forgelance, travels as an action with the
        /// spell, its grade, its value and the cell of <see cref="Sobre"/>, and leaves no row.
        /// </summary>
        public bool Marcador { get; init; }

        /// <summary>
        /// Points of a removal the target dodged: they go out as a jwe 308 (AP) or 309 (MP)
        /// before anything else of the effect. Zero when nothing was dodged.
        /// </summary>
        public int PuntosEsquivados { get; init; }

        /// <summary>
        /// The effect the row is announced as when it is not the catalogue's own: a landed
        /// "retira PA" travels as a "-N PA" (168) with N the points really lost, in the 74
        /// removal rows of the captures. Zero to announce the effect as it is.
        /// </summary>
        public int EfectoEnElCable { get; init; }

        /// <summary>
        /// A row registered for later -- a "-N de daños recibidos" that waits for a blow of its
        /// kind. It travels with its own trigger, hidden, and with the value in the dice slot
        /// when the effect rolls none: "jxm 265 f1=23 f10=23 'DR' f15=7" on the bomb of the
        /// Remisión capture.
        /// </summary>
        public bool FilaEnganchada { get; init; }

        /// <summary>The shield points this effect has set. Zero when it sets none.</summary>
        public int Escudo { get; init; }

        /// <summary>Life that goes without being a hit: the «-N% HP».</summary>
        public int VidaQueSeVa { get; init; }

        /// <summary>
        /// Who cast the top-level spell this effect comes from, when it differs from
        /// <see cref="Caster"/>: a sub-spell cast «by» its target (mask C) is still the enemy's blow.
        /// </summary>
        public Fighter RootCaster { get; init; }

        /// <summary>Life the caster passes to the target.</summary>
        public int VidaTransferida { get; init; }

        /// <summary>How many buffs an effect that shortens durations has taken down.</summary>
        public int EmbrujosCaidos { get; init; }

        /// <summary>
        /// The rounds an effect that shortens durations (1075) took off the target's buffs, told
        /// to the client so its panel shortens them too.
        /// </summary>
        public int RondasAcortadas { get; init; }

        /// <summary>That the summon comes out where the one who has just died was, and not beside him.</summary>
        public bool EnLaCasillaDelMuerto { get; init; }

        /// <summary>What this effect has left on the ground, if it left anything.</summary>
        public Jondo.Unity.World.Fights.Glifo Glifo { get; init; }

        /// <summary>
        /// The SECOND displacement, when the effect moves two. Minus one when not.
        /// </summary>
        /// <remarks>
        /// The position swap asks for it, which is the only one that moves the caster and the target at once.
        /// Announcing only one of the two leaves the client with somebody drawn where he no longer is.
        /// </remarks>
        public Fighter Tambien { get; init; }
        public int CasillaDesdeDelOtro { get; init; } = -1;
        public int CasillaHastaDelOtro { get; init; } = -1;
        public bool MueveTambien => Tambien != null && CasillaHastaDelOtro >= 0
                                    && CasillaHastaDelOtro != CasillaDesdeDelOtro;

        /// <summary>The life points given back, if the effect heals.</summary>
        public int Cura { get; init; }

        /// <summary>
        /// The damage of having crashed when pushed, ALREADY WORKED OUT BUT NOT APPLIED.
        ///
        /// Taking life is the fight driver's job: it is what clips by the remaining life, erodes, announces the
        /// death and judges the challenges. Here only how much is said.
        /// </summary>
        public int CollisionDamage { get; init; }

        /// <summary>Whoever served as the wall, if what stopped the push was another fighter.</summary>
        public Fighter Blocker { get; init; }

        /// <summary>
        /// What the wall takes: HALF the pushed one's damage, rounding down.
        ///
        /// And it is half of that damage, not a new calculation with the wall's characteristics: measured in the
        /// koliseo, the 497/248 pair comes out with the VICTIM's push resistance included in the 497.
        /// Recalculating it with the blocker's, the numbers do not add up.
        /// </summary>
        public int CollisionDamageToBlocker { get; init; }

        /// <summary>
        /// The fighters lined up behind the <see cref="Blocker"/>, in order, each with half of what
        /// the one before him was worth (EffectEngine.CollisionOf). Empty for most crashes.
        /// </summary>
        public IReadOnlyList<(Fighter Who, int Damage)> FurtherBlockers { get; init; } = Array.Empty<(Fighter, int)>();

        /// <summary>
        /// A push that stopped on a portal that is on: the cells it has left, and the step they go
        /// along from the way out. Null for any other push. The fight sends him through and walks
        /// the rest (<see cref="EffectEngine.PastThePortal"/>).
        /// </summary>
        public (int Cells, int Dx, int Dy)? PastThePortal { get; init; }

        /// <summary>
        /// For a hook mark: the round it lasts to, when it is not its rows' durations that say so --
        /// a poison's hook lives to the bearer's next turn. Null: the rows say.
        /// </summary>
        public int? HookUntil { get; init; }

        /// <summary>
        /// For an armed row: whether its caster's conditions (states, template, life) held at the
        /// cast. An armed row is kept whatever they say, and a hook for good reads them again when
        /// it goes off; one for some rounds does not.
        /// </summary>
        public bool CasterConditionsHeld { get; init; } = true;

        /// <summary>Buffs removed by an effect 406 or by a state being removed.</summary>
        public IReadOnlyList<Buff> BuffsQuitados { get; init; } = Array.Empty<Buff>();

        /// <summary>A counter of the bearer's that has changed, and what it stands at (<see cref="Counters"/>).</summary>
        public (int Counter, int Value)? CounterChanged { get; init; }

        /// <summary>What that counter stood at before it changed: a counter that went down fires "CTD" (<see cref="SpellHalos.CounterWentDown"/>).</summary>
        public int CounterBefore { get; init; }

        /// <summary>
        /// For a 950: the bearer held no row of the state when it was put. Read at the put, not after
        /// the spell: a 951 behind it in the same spell -- the telefrag's 13265 puts 6130 and takes it
        /// off at once, a pulse for Reloj de Arena's "EON6130" -- leaves none by then.
        /// </summary>
        public bool EstadoNuevo { get; init; }

        /// <summary>
        /// For a 951: the state, when the bearer was left with no row of it as it was taken; zero
        /// when he still holds one. Read at the removal, as <see cref="EstadoNuevo"/> is at the put:
        /// a 950 of the same state behind it in the same spell puts it back before the spell's
        /// triggers go off, and its loss went untold while its return was told. The Archivos de la Corteza's form spells (33418-33421)
        /// take every form, their own too, and put their own back: their counters (33571, under
        /// EON and EOFF of each form) went up a second time with nothing taken.
        /// </summary>
        public int EstadoPerdido { get; init; }

        /// <summary>
        /// The rows the new row REPLACED on the bearer -- the old copy of a spell that does not
        /// stack, the oldest of one that stacks to a cap. Announced gone, jya and jwe 514, before
        /// the new row, as the real server does when Espada del Juicio is cast again.
        /// </summary>
        public IReadOnlyList<Buff> Relevados { get; set; } = Array.Empty<Buff>();

        /// <summary>Temporary appearance requested by effect 335, or zero.</summary>
        public int Apariencia { get; init; }
    }

    /// <summary>A delayed one-shot heal that has just reached its activation round.</summary>
    internal sealed class DelayedHealOutcome
    {
        public Fighter Target { get; init; } = null!;
        public long CasterId { get; init; }
        public Buff Buff { get; init; } = null!;
        public int Healed { get; init; }
    }

    /// <summary>
    /// A waiting row whose round has come: what it was, on whom, and the live row it turned
    /// into when it is one that lasts. A kill and a marker turn into nothing: the death and the
    /// jwe 3793 are the whole of them.
    /// </summary>
    internal sealed class PendingActivation
    {
        public Fighter Target { get; init; } = null!;
        public long CasterId { get; init; }
        public Buff Waiting { get; init; } = null!;
        public Buff Live { get; init; }

        /// <summary>The points a waiting removal rolled against the target's dodge and missed.</summary>
        public int PointsDodged { get; init; }

        /// <summary>A waiting removal that landed goes out as -N AP (168) or -N MP (169), 0 otherwise.</summary>
        public int WireEffect { get; init; }

        public bool Kills => Waiting.EffectId == EffectEngine.MataAlObjetivo;
        public bool Marks => Waiting.EffectId == EffectEngine.MarcadorDeGuion;

        /// <summary>The rows a waiting "remove state" took off when its round came.</summary>
        public List<Buff> Quitados { get; init; }

        /// <summary>A waiting sub-cast: its round has come and the child is cast now.</summary>
        public bool Casts => EffectEngine.EsDeLaFamiliaDeSublanzar(Waiting.EffectId);

        /// <summary>A waiting blow: its round has come and it is dealt now (see EffectEngine.IsDelayedBlow).</summary>
        public bool Hits => EffectEngine.EsDeDano(Waiting.EffectId);

        /// <summary>A waiting summon: its round has come and the creature comes out now, where it was cast.</summary>
        public bool Summons => EffectEngine.EsInvocacion(Waiting.EffectId);

        /// <summary>
        /// A waiting move back to a cell the target stood on: its round has come and the target
        /// goes now -- El Tiempo Vuela's «a su posición anterior en el siguiente turno».
        /// </summary>
        public bool MovesBack => EffectEngine.EsVueltaAtras(Waiting.EffectId);

        // These effects change the fighter itself, not just a characteristic in its buff list.
        public bool Replays => Waiting.EffectId is 405 or 2796 or 1048
            or EffectSupport.ChangeLook or EffectSupport.ChangeAppearance
            or EffectSupport.VitalityPercentBonus or EffectSupport.VitalityPercentMalus
            or EffectSupport.VitalityPercentBoost or EffectSupport.VitalityPercentLoss;
    }

    /// <summary>
    /// The effect engine: it takes the entries of a spell's EffectsJson and turns them into things that
    /// happen to somebody.
    ///
    /// There is not a single hand-written spell in here. Everything comes from two places in the database:
    ///
    ///   - <c>SpellLevels.EffectsJson</c>, which says which effects the spell has, how much, to whom
    ///     (<c>targetMask</c>), when (<c>triggers</c>) and for how many turns.
    ///   - The client's <c>Effects</c> table, which says which characteristic each effect number touches
    ///     and with what sign (<c>BonusType</c>).
    ///
    /// With that, things like these come out by themselves, which before had to be written one by one:
    ///
    ///   Flecha Helada  = 1079 (removes 2 AP) + 96 (21-24 water) + 293 (+8 basic damage of
    ///                    Flecha Helada, three turns, on oneself)
    ///   Disparos Lejanos = 280 and 281 repeated (+3 minimum range and +6 maximum) on a long
    ///                    list of spells, one turn
    ///   Ochre Dofus    = the item gives the "spell" 8394 through its effect 1175; that spell, at its
    ///                    grade 1, says "when I am hit cast my grade 2" and "at the start of the turn
    ///                    cast my grade 3"; grade 2 sets state 519 and grade 3 gives +1 AP if that state
    ///                    is NOT present, +20 dodge if it is, and removes it at the end of the turn.
    /// </summary>
    public static class EffectEngine
    {
        // The effect numbers the engine understands in a special way. The rest are resolved by
        // their characteristic in the catalogue.
        //
        // The ones that hit are TEN, not five: 91 to 95 are the LIFE STEAL ones and 96 to 100
        // the plain damage ones, one per element in each run. The emulator only looked at 96 to
        // 100, so spells like Flecha Voraz -- which hits with 94, fire steal -- or Ojo de Topo --
        // 91, water steal -- fitted nowhere and the damage came from where it should not.
        //
        // And the element does not have to be deduced from the number: the catalogue says it in
        // its ElementId column, with 0 neutral, 1 earth, 2 fire, 3 water and 4 air.
        private const int DanoPrimero = EffectSupport.FirstDamage;
        private const int DanoUltimo = EffectSupport.LastDamage;

        /// <summary>
        /// The ones that hit according to how much the target has ERODED. There are five, one per element, in
        /// two runs: 1092 to 1096 and 1118 to 1122. In their description the die is not the damage but the
        /// percentage.
        /// </summary>
        private static readonly HashSet<int> PorLoErosionado
            = new HashSet<int> { 1092, 1093, 1094, 1095, 1096, 1118, 1119, 1120, 1121, 1122 };

        public static bool PegaSegunLoErosionado(int efecto) => PorLoErosionado.Contains(efecto);

        /// <summary>
        /// The ones that hit out of the CASTER's life: 275 to 279 a percentage of the life he is
        /// missing -- "PdV faltantes del lanzador", Conde Kontatrás's Contratiempo among many
        /// monsters -- and 85 to 89 of the life he has. The die is the percentage, and the
        /// caster's characteristics do not grow it: only the target's resistances bring it down.
        /// </summary>
        private static readonly HashSet<int> PorLaVidaQueLeFalta = new HashSet<int> { 275, 276, 277, 278, 279 };
        private static readonly HashSet<int> PorSuVida = new HashSet<int> { 85, 86, 87, 88, 89 };

        public static bool PegaSegunLaVidaDelLanzador(int efecto)
            => PorLaVidaQueLeFalta.Contains(efecto) || PorSuVida.Contains(efecto);

        /// <summary>
        /// How a blow gets its number when it is not the ordinary die grown by the caster's
        /// characteristics. None of these is grown by them: only the target's resistances apply.
        /// </summary>
        public enum ModoDeDano { Normal, VidaDelLanzador, Fijo, VidaDelObjetivo, DanoSufrido, PorPuntos }

        /// <summary>
        /// "#1 a #2 daños Tierra/Aire/Agua/Fuego (fijo)", 1063 to 1066, and the neutral one, 144: the
        /// admins' Pichenette (30092) hits with it, 1 a time, and did nothing without it.
        /// </summary>
        private static readonly HashSet<int> Fijos = new HashSet<int> { 144, 1063, 1064, 1065, 1066 };
        private static readonly HashSet<int> PorLaVidaDelObjetivo = new HashSet<int> { 1067, 1068, 1069, 1070, 1071 };
        private static readonly HashSet<int> PorElDanoSufrido = new HashSet<int> { 1123, 1124, 1125, 1126, 1127, 1128 };

        /// <summary>
        /// "Daños: #1% de los daños FINALES sufridos" (1223) and its five elements (1224 to 1228):
        /// the blow the bearer took, after everything, returned in part. Masacre, Dispersión,
        /// Corona de Espinas, Soberbia. Measured: the Xelor's 92 of air on his cómplice comes
        /// back 75% as "jwe 1225 69" on the enemy next to it; the Yopuka's 64 of water on the
        /// Masacre target 30% as "jwe 1227 19".
        /// </summary>
        private static readonly HashSet<int> PorElDanoFinalSufrido = new HashSet<int> { 1223, 1224, 1225, 1226, 1227, 1228 };

        /// <summary>
        /// The one of the family in an element, for the first of it that names none (1123, 1223):
        /// neutral, air, fire, water, earth follow it in that order -- 1225 is air, 1227 water.
        /// </summary>
        internal static int DelElemento(int efecto, int elemento)
        {
            if (efecto != 1123 && efecto != 1223) return efecto;
            int paso = elemento switch { 4 => 2, 2 => 3, 3 => 4, 1 => 5, _ => 1 };
            return efecto + paso;
        }

        /// <summary>Whether a blow is a share of the blow that set it off.</summary>
        internal static bool DevuelveElGolpe(int efecto)
            => PorElDanoSufrido.Contains(efecto) || PorElDanoFinalSufrido.Contains(efecto);
        private static readonly HashSet<int> PorPAUsado = new HashSet<int> { 1131, 1132, 1133, 1134, 1135 };
        private static readonly HashSet<int> PorPMUsado = new HashSet<int> { 1136, 1137, 1138, 1139, 1140 };

        public static ModoDeDano ModoDe(int efecto)
            => PegaSegunLaVidaDelLanzador(efecto) ? ModoDeDano.VidaDelLanzador
             : Fijos.Contains(efecto) ? ModoDeDano.Fijo
             : PorLaVidaDelObjetivo.Contains(efecto) ? ModoDeDano.VidaDelObjetivo
             : DevuelveElGolpe(efecto) ? ModoDeDano.DanoSufrido
             : PorPAUsado.Contains(efecto) || PorPMUsado.Contains(efecto) ? ModoDeDano.PorPuntos
             : ModoDeDano.Normal;

        /// <summary>
        /// The number such a blow starts from: "1063 a 1066 (fijo)" the die itself; "1067 a 1071
        /// % PdV del objetivo" of the target's life; "1123 a 1128 % de los daños iniciales
        /// sufridos" of the blow that set it off; "1131 a 1140, #2 por #1 PA/PM utilizado" of the
        /// points the target has spent this turn; the caster's life for 275-279 and 85-89.
        /// </summary>
        public static int BaseDelModo(SpellEffect efecto, int dado, Fighter lanzador, Fighter objetivo, FightInstance combate)
        {
            switch (ModoDe(efecto.EffectId))
            {
                case ModoDeDano.VidaDelLanzador: return VidaDeLaQueSale(efecto.EffectId, lanzador) * dado / 100;
                case ModoDeDano.Fijo: return dado;
                case ModoDeDano.VidaDelObjetivo: return Math.Max(0, objetivo.CurrentHP) * dado / 100;
                case ModoDeDano.DanoSufrido: return Math.Max(0, combate.DanoInicialDelDisparo ?? combate.DanoDelDisparo) * dado / 100;
                case ModoDeDano.PorPuntos:
                    // Spent from what his turn started with (Fighter.MPAtTurnStart), not from the
                    // maximum: a point taken off him before it was never used.
                    int usados = PorPAUsado.Contains(efecto.EffectId)
                        ? Math.Max(0, (objetivo.APAtTurnStart ?? objetivo.MaxAP) - objetivo.CurrentAP)
                        : Math.Max(0, (objetivo.MPAtTurnStart ?? objetivo.MaxMP) - objetivo.CurrentMP);
                    return Math.Max(0, efecto.DiceSide) * (usados / Math.Max(1, efecto.DiceNum));
                default: return dado;
            }
        }

        /// <summary>The life the percentage of a 275-279 or 85-89 is taken from.</summary>
        public static int VidaDeLaQueSale(int efecto, Fighter lanzador)
            => PorLaVidaQueLeFalta.Contains(efecto)
                ? Math.Max(0, lanzador.MaxHP - lanzador.CurrentHP)
                : Math.Max(0, lanzador.CurrentHP);

        internal static bool IsSummonDeathDebit(SpellEffect effect, Fighter caster, Fighter target)
            => caster.Muriendo && caster.EsInvocado && target.Id == caster.Invocador
                && PorLaVidaQueLeFalta.Contains(effect.EffectId);

        /// <summary>Does this effect hit?</summary>
        public static bool EsDeDano(int efecto)
            => (efecto >= DanoPrimero && efecto <= DanoUltimo)
               || efecto == DanoDelMejorElemento
               || efecto == DanoDelPeorElemento
               // And the two steals that pick their element at the blow: Concentración de Chakra's
               // 24003 «roba vida con el mejor elemento» went to the panel unapplied, as did
               // every 2828 of the monsters'.
               || efecto == RoboDelMejorElemento
               || efecto == RoboDelPeorElemento
               || PegaSegunLoErosionado(efecto)
               || PorLosPMRestantes.Contains(efecto)
               || ModoDe(efecto) != ModoDeDano.Normal;

        /// <summary>
        /// "#1 a #2 de daños de aire (% PM restantes)" and its four brothers, 1012 to 1016: an
        /// ordinary blow, grown by the caster's characteristics, whose die is scaled by the share
        /// of his turn's movement points he still holds. Cénit's capture holds both ends: cast with
        /// the Yopuka's three MP untouched, its 1013 (52-58) hits 108 next to the 56 of its
        /// 27-29; cast with none left, "jwe 1013" goes out with no amount. The share in between
        /// is the reading of the words "% PM restantes", not a measure.
        /// </summary>
        private static readonly HashSet<int> PorLosPMRestantes = new HashSet<int> { 1012, 1013, 1014, 1015, 1016 };

        /// <summary>The die of a "% PM restantes" blow, scaled by the MP the caster has left of his turn's.</summary>
        public static int ConLosPMRestantes(SpellEffect efecto, int dado, Fighter lanzador, int ronda)
        {
            if (efecto == null || lanzador == null || !PorLosPMRestantes.Contains(efecto.EffectId)) return dado;
            int deSuTurno = Math.Max(1, lanzador.MaxMP + lanzador.Buffs.De(PuntosDeMovimiento, ronda));
            int quedan = Math.Clamp(lanzador.CurrentMP, 0, deSuTurno);
            return dado * quedan / deSuTurno;
        }

        /// <summary>
        /// 782, "Maximiza los efectos aleatorios en el objetivo", and 781, "Minimiza los efectos
        /// aleatorios del objetivo": rows on a fighter that turn a die rolled for a blow or a heal
        /// on him to its top (782), or a die he rolls himself to its bottom (781). The Zurcarák's
        /// El Diablo "maximiza los efectos aleatorios en todo el mundo" on "a,A"; Mala Sombra
        /// "minimiza los efectos aleatorios del enemigo objetivo". Where both meet on one die the
        /// caster's minimisation is read first -- no capture has the two together.
        /// </summary>
        public const int MaximizaLosAzares = 782;
        public const int MinimizaLosAzares = 781;

        /// <summary>A die with the 781 of its roller and the 782 of its target applied.</summary>
        public static int ConLosAzares(SpellEffect efecto, Fighter lanzador, Fighter objetivo, int ronda, int sacado)
        {
            if (efecto == null) return sacado;
            int minimo = efecto.DiceNum, maximo = Math.Max(efecto.DiceNum, efecto.DiceSide);
            if (maximo <= minimo) return sacado;
            if (lanzador != null && lanzador.Buffs.Puestos.Any(b => b.EffectId == MinimizaLosAzares && b.Vivo(ronda))) return minimo;
            if (objetivo != null && objetivo.Buffs.Puestos.Any(b => b.EffectId == MaximizaLosAzares && b.Vivo(ronda))) return maximo;
            return sacado;
        }

        /// <summary>
        /// The blows a spell deals: one for each damage effect that reaches the target.
        ///
        /// It is resolved with the same masks as the rest -- hence Flecha Voraz hits 11-13 or 34-38 depending on
        /// the state the target carries -- and the element is returned already resolved. If the spell has not a
        /// single damage effect, it returns nothing: Tiro de Repliegue only moves the caster away and must not
        /// take a single life point off anybody.
        /// </summary>
        /// <param name="efectos">
        /// The cast's own draw of the rows (<see cref="EfectosSorteados"/>), so that the blows
        /// and the rows of one cast agree on what the dice said. Without it, drawn here.
        /// </param>
        public static List<(SpellEffect Efecto, int Elemento, Fighter Sobre, int Lejos)> Golpes(
            FightInstance combate, Fighter quienLanza, int hechizo, int grado, Fighter objetivo,
            int celdaApuntada = -1, bool critico = false, IReadOnlyList<SpellEffect> efectos = null,
            string disparador = AlLanzar, bool soloAlObjetivo = false)
        {
            var fuera = new List<(SpellEffect, int, Fighter, int)>();
            var asItLanded = StatesAsItLanded(combate, quienLanza, hechizo, grado, disparador);
            bool delMonstruo = !PlayerSpells.Contains(hechizo);
            foreach (var efecto in efectos ?? EfectosSorteados(hechizo, grado, critico))
            {
                if (!EsDeDano(efecto.EffectId)) continue;

                // A poison hits when its trigger comes, not at the cast: 285 monster attack spells
                // carry damage under TB or TE, and so do 37 rows of class spells -- Arsénico's
                // "98 under TB": in sram-arsenico.pcapng the cast only hooks the row, and the 27
                // air damage go out at the start of each target's turn (frames of -2, -3, -4).
                if (!efecto.RespondeA(disparador))
                    continue;

                // And a blow with a delay is not dealt at the cast either: it waits on whoever it
                // lands on and hits when its round comes (see IsDelayedBlow).
                if (IsDelayedBlow(efecto, disparador)) continue;

                int elemento = ElementOfTheBlow(efecto, quienLanza, combate.RoundNumber);

                // A share of the blow that set it off, in that blow's element (see ResolveEffects).
                var fila = efecto;
                if (DevuelveElGolpe(efecto.EffectId))
                {
                    if (elemento < 0) elemento = combate.ElementoDelDisparo;
                    int suyo = DelElemento(efecto.EffectId, elemento);
                    if (suyo != efecto.EffectId) fila = efecto.ComoEfecto(suyo);
                }
                int lineFrom = LineFromWhereHeStood(combate, quienLanza, hechizo, efecto, celdaApuntada);
                foreach (var sobre in AQuien(combate, quienLanza, objetivo, efecto, celdaApuntada, asItLanded,
                                             soloAlObjetivo: soloAlObjetivo, lineFrom: lineFrom))
                {
                    if (sobre == null || !sobre.IsAlive) continue;

                    // How many cells of falloff he is from the centre of the area, measured the
                    // way the zone's shape measures them. Damage drops with each, and the spell
                    // itself says by how much.
                    int lejos = FalloffOn(efecto, quienLanza, lineFrom >= 0 ? lineFrom : combate.AreaOrigin(quienLanza, celdaApuntada), celdaApuntada, sobre);
                    fuera.Add((fila, elemento, sobre, lejos));
                }
            }
            return fuera;
        }

        /// <summary>
        /// The states a cast's masks are judged on when it is resolved in parts and its own earlier
        /// rows have changed some: whoever lost one of them to a row of this cast still has it, and
        /// whoever got one does not yet. Null when nobody's differ.
        /// </summary>
        /// <remarks>
        /// The game picks whom every row reaches before the first has run; within one resolution so do
        /// we, but the rows ahead of the blows (<see cref="BoostsBeforeTheBlows"/>) are resolved apart.
        /// Strengthstorm opens with «406 13121» on every enemy but its target and then hits «A,E590» in
        /// that same ring: read after the 406, nobody carried 590 and the first target was never hit
        /// again. Flecha Voraz takes its 573, 574 and 662 off and then hits by them, and never grew;
        /// the Dralas' marks do it with a 951. Only what the cast's OWN rows put or take off counts:
        /// what its sub-casts do is there to be read (Ronce's marks). Nor is a state it puts hidden
        /// when its rows only ever ask for it, as some are written to: only when others ask for the
        /// lack of it, which makes them two casts' rows (Tierpanación's «e424» and «E424»).
        /// </remarks>
        private static Dictionary<Fighter, HashSet<int>> StatesAsItLanded(FightInstance fight, Fighter caster,
                                                                          int spell, int grade, string trigger)
        {
            if (fight.StatesAtCast is not { } cast || caster == null || cast.Caster != caster.Id || cast.Spell != spell
                || cast.Grade != grade || !string.Equals(cast.Trigger, trigger, StringComparison.OrdinalIgnoreCase)) return null;
            var (puts, takesOff) = StatesOfItsOwnRows(spell, grade);
            if (puts.Count == 0 && takesOff.Count == 0) return null;
            Dictionary<Fighter, HashSet<int>> judged = null;
            foreach (var fighter in Todos(fight))
            {
                if (fighter == null || !cast.States.TryGetValue(fighter.Id, out var landed)) continue;
                var now = new HashSet<int>(fighter.Buffs.Estados);
                int changes = 0;
                foreach (int state in landed) if (takesOff.Contains(state) && now.Add(state)) changes++;
                changes += now.RemoveWhere(state => puts.Contains(state) && !landed.Contains(state));
                if (changes > 0) (judged ??= new Dictionary<Fighter, HashSet<int>>())[fighter] = now;
            }
            return judged;
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<(int, int), (HashSet<int> Puts, HashSet<int> TakesOff)>
            _statesOfItsOwnRows = new();

        /// <summary>
        /// The states a spell grade's own rows put, but for those its rows ask for and never for the
        /// lack of, and the ones they take off, by name (951) or with the rest of a spell's effects (406).
        /// </summary>
        private static (HashSet<int> Puts, HashSet<int> TakesOff) StatesOfItsOwnRows(int spell, int grade)
            => _statesOfItsOwnRows.GetOrAdd((spell, grade), _ =>
            {
                var rows = SpellEffects.De(spell, grade).Concat(SpellEffects.Criticos(spell, grade)).ToList();
                var puts = rows.Where(row => row.EffectId == PonerEstado).Select(row => row.Value).ToHashSet();
                var masks = rows.SelectMany(row => (row.TargetMask ?? "").Split(',')).Select(part => part.Trim().TrimStart('*')).ToHashSet();
                puts.RemoveWhere(state => masks.Contains("E" + state) && !masks.Contains("e" + state));
                var takesOff = rows.Where(row => row.EffectId == QuitarEstado).Select(row => row.Value).ToHashSet();
                foreach (int cleared in rows.Where(row => row.EffectId == QuitarEfectosDeHechizo)
                                            .Select(row => row.Value != 0 ? row.Value : row.DiceNum).Where(id => id > 0).Distinct().ToList())
                    for (int each = 1; SpellEffects.De(cleared, each) is { } its && (its.Count > 0 || each == 1); each++)
                        takesOff.UnionWith(its.Concat(SpellEffects.Criticos(cleared, each))
                                              .Where(row => row.EffectId == PonerEstado).Select(row => row.Value));
                return (puts, takesOff);
            });

        /// <summary>
        /// Where the line from the caster (zone 'l') of a cast's blows starts when a row before them
        /// has moved him: the cell he stood on as the cast landed; -1 when he has not moved, or for
        /// any other zone. Zancada Rubicunda is "teleport to the aimed cell" and then "fire steal on
        /// l1/63, stopping at the target": the blows go after the teleport (TeleportsBeforeTheBlows),
        /// and drawn from where he had landed the line ran from the aimed cell to itself, and the
        /// enemies on the way he had dashed through lost nothing.
        /// </summary>
        internal static int LineFromWhereHeStood(FightInstance combate, Fighter quienLanza, int hechizo, SpellEffect efecto,
                                                 int celdaApuntada = -1)
        {
            // Through the portals it starts at the way out, wherever he stands (FightInstance.AreaOrigin).
            if (combate.AreaOrigin(quienLanza, celdaApuntada) != quienLanza.CellId) return -1;
            if (efecto.Forma != Jondo.Unity.World.Maps.Zone.Segmento || hechizo == 0) return -1;
            var landed = combate.CellsAtCast(quienLanza.Id, hechizo);
            return landed != null && landed.TryGetValue(quienLanza.Id, out int stood) && stood >= 0 && stood != quienLanza.CellId
                ? stood : -1;
        }

        /// <summary>
        /// The element a damage row hits in. The spell says it in its effectElement and, when it
        /// carries none, the catalogue does through the effect number.
        /// </summary>
        /// <remarks>
        /// The «best element» is not an element: it is a question to the caster. It is resolved
        /// at the blow, with the buffs on, because a spell that raises your agility halfway through
        /// the fight can change which is your best element, and that is exactly what it is cast for.
        /// </remarks>
        internal static int ElementOfTheBlow(SpellEffect efecto, Fighter quienLanza, int ronda)
        {
            int elemento = efecto.Element >= 0 ? efecto.Element
                                               : DatabaseManager.EffectElement(efecto.EffectId);
            // Its steal as well: Tijeras del destino's "robo del mejor elemento" (2828), and the worst's.
            if (efecto.EffectId == DanoDelMejorElemento || efecto.EffectId == RoboDelMejorElemento || elemento == ElementoMejor)
                return MejorElementoDe(quienLanza, ronda);
            if (efecto.EffectId == DanoDelPeorElemento || efecto.EffectId == RoboDelPeorElemento)
                return PeorElementoDe(quienLanza, ronda);
            return elemento;
        }

        /// <summary>
        /// A damage row cast with a delay: it is not dealt at the cast but waits on its target, and
        /// hits when its round comes.
        /// </summary>
        /// <remarks>
        /// Espada del Juicio hits 31 to 35 of water and, two turns later, 48 to 52 more. Both were
        /// dealt at the cast -- a blow far above the client's preview -- and two turns later only
        /// the 3793 marker that goes with the second went out: its animation and no damage. In
        /// the capture the cast hits 66 and registers the second as a waiting row ("jxm 96",
        /// 48 to 52, f12 the round two on), and at the first turn of that round the 3793 goes out
        /// and then the blow, 96.
        /// </remarks>
        internal static bool IsDelayedBlow(SpellEffect efecto, string disparador)
            => efecto.Delay > 0 && EsDeDano(efecto.EffectId)
               && string.Equals(disparador, AlLanzar, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// The damage left for somebody <paramref name="lejos"/> cells from the centre.
        ///
        /// A percentage is lost per cell, with a cap on steps, and both numbers come with the spell in its
        /// <c>zoneDescr</c>: the Cra's that fall off do so at ten per cent with a cap of four, so from the
        /// fifth ring on it no longer drops.
        ///
        /// The die roll is ONE for the whole cast: if "25 to 30" rolls 26, 26 goes in at the centre and at one
        /// cell, 90% of that.
        /// </summary>
        public static int ConLaCaidaDeLaZona(int dano, SpellEffect efecto, int lejos)
        {
            if (dano <= 0) return dano;
            return (int)Math.Round(dano * (double)DamagePercentInZone(efecto, lejos) / 100);
        }

        internal static int DamagePercentInZone(SpellEffect efecto, int lejos)
        {
            if (lejos <= 0 || efecto.PasoDeCaida <= 0) return 100;

            // The client's grz::blil: the steps capped at the zone's count (a count of zero caps
            // them at zero), times the percentage, never past all of it. It is one subtraction,
            // not a percentage of a percentage: four steps of 10% leave 60%, not 66%.
            int lost = Math.Min(Math.Min(lejos, Math.Max(0, efecto.TopeDeCaida)) * efecto.PasoDeCaida, 100);
            return 100 - lost;
        }

        /// <summary>
        /// The cells of falloff a row counts against somebody on <paramref name="cell"/>, by its
        /// zone's shape (<see cref="Jondo.Unity.World.Maps.Zone.FalloffCells"/>). Zero with no
        /// aimed cell.
        /// </summary>
        internal static int FalloffCells(SpellEffect efecto, int casterCell, int aimedCell, int cell)
            => aimedCell < 0 ? 0
             : Jondo.Unity.World.Maps.Zone.FalloffCells(efecto.Forma, efecto.Tamano, efecto.TamanoMinimo,
                                                         casterCell, aimedCell, cell);

        /// <summary>
        /// The cells of falloff a blow counts against <paramref name="sobre"/>: from his own cell,
        /// and for a big body (<see cref="Fighter.ExtraCells"/>, effect 2191) from the nearest of
        /// its cells the zone takes. INFERRED: the blow lands where the zone touches him -- an
        /// area aimed at a cell of Zuhul's red zone is aimed at him, not at his post seven
        /// cells behind it.
        /// </summary>
        private static int FalloffOn(SpellEffect efecto, Fighter quienLanza, int desde, int celdaApuntada, Fighter sobre)
        {
            int lejos = FalloffCells(efecto, desde, celdaApuntada, sobre.CellId);
            if (sobre.ExtraCells.Count == 0 || celdaApuntada < 0) return lejos;
            var zona = CasillasDelEfecto(efecto, desde, celdaApuntada, quienLanza.LastFacing);
            var tocadas = sobre.ExtraCells.Prepend(sobre.CellId).Where(zona.Contains).ToList();
            return tocadas.Count == 0 ? lejos : tocadas.Min(celda => FalloffCells(efecto, desde, celdaApuntada, celda));
        }
        private const int Empujar = EffectSupport.Push;

        /// <summary>84, «Empuje» (push): the pusher's FLAT addition. The percentage is 158.</summary>
        private const int DanoDeEmpuje = 84;

        /// <summary>158, PushDamagePercent: the pusher's push damage in percent.</summary>
        private const int DanoDeEmpujePorCiento = 158;

        /// <summary>143, DealtHealMultiplier: the healer's final heals in percent, over 100.</summary>
        private const int DealtHealMultiplier = 143;

        /// <summary>85, «Empuje (fijo)» (fixed push): the receiver's FLAT subtraction.</summary>
        private const int ResistenciaAlEmpuje = 85;

        /// <summary>
        /// 150, AllDamageMultiplier in the client's StatId: the striker's multiplier on every blow,
        /// its base at 100. The client's preview multiplies a crash (effect 80) by the pusher's
        /// (ham.irz), and by none of his other dealt ones.
        /// </summary>
        internal const int TodosLosDanos = 150;

        /// <summary>The state that pins one to the spot. Not to be confused with characteristic 97.</summary>
        private const int Indesplazable = 97;

        /// <summary>
        /// The fixed term of the collision damage formula.
        ///
        /// It comes from no client data -- neither the constants bundle nor the 38 lua formulas have anything
        /// about fights --: it comes from measuring. With a level 200 caster with no bonuses, the parenthesis
        /// is 132 and the damage per cell 33.
        /// </summary>
        private const int BaseDelEmpuje = 32;

        /// <summary>
        /// The damage of crashing when pushed.
        ///
        ///   damage = cellsNotCovered × (level/2 + the pusher's 84
        ///                               − the receiver's 85 + 32) / 4
        ///
        /// It is in a separate method so that the regression guard can check it against the samples that
        /// measured it, which are in AssertPushDamageMatchesTheCapture.
        ///
        /// The division by four goes AT THE END, on the product: with the resistance inside the parenthesis and
        /// a single division, the koliseo gives 331 for two cells, which is what was measured. Subtracting
        /// outside it would give 316.
        /// </summary>
        public static int DanoDeColision(int nivelDelQueEmpuja, int suEmpuje, int laResistencia,
                                         int casillasSinRecorrer)
        {
            if (casillasSinRecorrer <= 0) return 0;

            int porCasilla = nivelDelQueEmpuja / 2 + suEmpuje - laResistencia + BaseDelEmpuje;
            return Math.Max(0, casillasSinRecorrer * porCasilla / 4);
        }

        /// <summary>
        /// What a push crashed into costs: the damage to the one pushed, the fighter he was
        /// pushed into and that one's half, and the fighters lined up behind that one.
        /// </summary>
        /// <remarks>
        /// The client's own fight preview works the same crash out (3.6.10.11, read with Ghidra over
        /// the REA IL2CPP seeds; the names are obfuscated). haf.guf takes the cells left, DOUBLES
        /// them when the push goes along an even direction -- og.ovo(direction) is
        /// <c>(direction &amp; 1) == 0</c>, the four that touch by a corner, a diagonal in our
        /// (x, y) --, hurts the pushed one, then each fighter standing in a row behind the blocker,
        /// as many as those cells, with their rank. hal.bncs is the damage of effect 80 with it:
        /// <c>floor((84 - the target's 85 + floor(level × 0.5) + 32) × cells / (4 × 2^rank))</c>,
        /// the level being the summoner's for a summon. ham.irz then multiplies it by the pusher's
        /// 150 (AllDamageMultiplier), the target's spells-or-weapons taken (141/142, gvq.bmcm), its
        /// melee-or-range taken (124/121, gvq.bmcn) and its 1163 buffs (ham.bndv); not by
        /// resistances nor by the pusher's 107 and other dealt ones (gzj.bmvw is false for 80).
        /// The ids' names are the client's StatId enum's.
        ///
        /// The formula at rank 0 is the one measured (see <see cref="DanoDeColision"/>). For the
        /// blocker the capture wins over the preview: the koliseo's 497/248 is half the pushed one's
        /// damage, his resistance in it, and not one worked out with the blocker's own as the
        /// preview does. Those further down the row get halved again at each rank, from the same
        /// damage: INFERRED, no capture has two fighters behind.
        /// </remarks>
        private static (int Damage, Fighter Blocker, int ToBlocker,
                        List<(Fighter Who, int Damage)> Further) CollisionOf(
            FightInstance fight, Fighter pusher, Fighter pushed, SpellEffect effect, int cells,
            Jondo.Unity.World.Maps.Zone.PushResult push, int round)
        {
            // COLLISION DAMAGE, which was not done at all.
            //
            // It comes from the cells NOT covered, and the formula is measured on the 127 push
            // damage messages of the 401 captures:
            //
            //   damage = cellsNotCovered × (level/2 + the pusher's 84
            //                               − the receiver's 85 + 32) / 4
            //
            // The three anchors: a level 200 caster with no bonuses hits 33 per cell -- 132/4 -- and
            // only 33, 66, 99 and 132 come out, not one value in between; the Zurkarak «Daddy», who
            // is LEVEL 165, hits 57 for two cells, which is floor(2 × 114.5 / 4) and which no fixed
            // constant can give; and a Zobal with 100 push from equipment and masks of 0, 40, 80
            // and 120 hits 58, 68, 78 and 88 per cell.
            //
            // The resistance goes INSIDE the quarter: in the koliseo, 561 push against 30
            // resistance give 331 for two cells. Subtracting it outside would give 316.
            //
            // And only the push does it: the catalogue has a separate effect, «Pushes (no damage)»,
            // which 54 spells use precisely so as not to do it, which is the proof that the normal
            // 5 does. Of the PULL there is not a single blocked case in the 401 captures, so it
            // stays at zero until it is measured.
            int damage = 0, toBlocker = 0;
            Fighter blocker = null;
            var further = new List<(Fighter Who, int Damage)>();

            // And a wall is NOT a crash. It stops the displacement, but the damage it deals
            // is its own -- applied by the glyph, over in the handler -- not the damage of
            // slamming into something: the class sheet mentions no collision damage at all
            // for pushing somebody into a wall.
            bool hurts = effect.EffectId == Empujar && cells > 0
                         && push.Stop != Jondo.Unity.World.Maps.Zone.PushStop.Wall
                         && push.Stop != Jondo.Unity.World.Maps.Zone.PushStop.Portal;
            // The 1103 is the 5 that never collides; it took this same branch and paid.
            if (hurts && push.BlockedCells > 0)
            {
                int pushDamage = pusher.PushDamage + pusher.Buffs.De(DanoDeEmpuje, round);
                int resistance = pushed.Otra(ResistenciaAlEmpuje) +
                                 pushed.Buffs.De(ResistenciaAlEmpuje, round);

                // Along a diagonal each cell counts twice (haf.guf).
                int blocked = push.BlockedCells * (push.Dx != 0 && push.Dy != 0 ? 2 : 1);

                damage = DanoDeColision(LevelForPush(fight, pusher), pushDamage, resistance, blocked);

                // And the pusher's push damage in percent (158, PushDamagePercent): a dream's
                // "Carambolage", "+100% de daño de empuje". INFERRED to multiply the whole of it;
                // the client's preview of the crash does not read 158 (hal.bncs, ham.irz).
                int pushPercent = pusher.Otra(DanoDeEmpujePorCiento) + pusher.Buffs.De(DanoDeEmpujePorCiento, round);
                if (pushPercent != 0 && damage > 0)
                    damage = Math.Max(0, (int)Math.Round(damage * (100 + pushPercent) / 100.0));

                // And if what stopped him was another fighter, that one pays half, and each one
                // standing right behind him half of that again, up to as many as the cells. Walls
                // do not pay.
                int shared = damage;
                if (damage > 0 && push.Stop == Jondo.Unity.World.Maps.Zone.PushStop.Fighter)
                {
                    var row = RowBehind(fight, push.BlockerCell, push.Dx, push.Dy, blocked);
                    for (int rank = 1; rank <= row.Count; rank++)
                    {
                        int share = PushTaken(fight, pusher, row[rank - 1], shared >> rank, round);
                        if (rank == 1) { blocker = row[0]; toBlocker = share; }
                        else if (share > 0) further.Add((row[rank - 1], share));
                    }
                }

                damage = PushTaken(fight, pusher, pushed, damage, round);
            }

            return (damage, blocker, toBlocker, further);
        }

        /// <summary>
        /// The level a push's crash reads: a summon's is its summoner's, as the client's preview
        /// has it (hal.bncs reads the level of the fighter the summoned one names as its master).
        /// </summary>
        internal static int LevelForPush(FightInstance fight, Fighter pusher)
        {
            if (pusher.EsInvocado)
            {
                var master = Todos(fight).FirstOrDefault(f => f != null && f.Id == pusher.Invocador);
                if (master != null) return master.StatLevel;
            }
            return pusher.StatLevel;
        }

        /// <summary>
        /// The fighters standing one after the other from <paramref name="firstCell"/> along
        /// (<paramref name="dx"/>, <paramref name="dy"/>), at most <paramref name="most"/>: the row
        /// a crash goes down (haf.bnbn).
        /// </summary>
        private static List<Fighter> RowBehind(FightInstance fight, int firstCell, int dx, int dy, int most)
        {
            var row = new List<Fighter>();
            int cell = firstCell;
            while (row.Count < most && Jondo.Unity.World.Maps.MapGeometry.IsValid(cell))
            {
                var there = Todos(fight).FirstOrDefault(f => f != null && f.IsAlive && !f.EstaCargado
                                                             && f.CellId == cell);
                if (there == null) break;
                row.Add(there);
                var (x, y) = Jondo.Unity.World.Maps.MapGeometry.CellToPoint(cell);
                cell = Jondo.Unity.World.Maps.MapGeometry.PointToCell(x + dx, y + dy);
            }
            return row;
        }

        /// <summary>
        /// A crash's damage on whoever takes it, through the multipliers the client's preview
        /// applies to effect 80 (ham.irz, ham.bndv): the pusher's 150; the taker's spells-taken 141
        /// and melee or range taken (124 next to the pusher, 121 further), each with its base at
        /// 100; and the taker's 1163 buffs.
        /// </summary>
        internal static int PushTaken(FightInstance fight, Fighter pusher, Fighter who, int damage, int round)
        {
            if (damage <= 0 || who == null) return Math.Max(0, damage);

            int Percent(Fighter of, int characteristic)
                => Math.Max(0, 100 + of.Otra(characteristic) + of.Buffs.De(characteristic, round));

            bool melee = Jondo.Unity.World.Maps.MapGeometry.Distance(pusher.CellId, who.CellId) <= 1;
            double factor = Percent(pusher, TodosLosDanos) / 100.0
                            * Percent(who, DamagePercentages.SpellsTaken) / 100.0
                            * Percent(who, melee ? DamagePercentages.MeleeTaken : DamagePercentages.RangedTaken) / 100.0;
            var kinds = new List<string> { "D", melee ? CuandoMePeganDeCerca : CuandoMePeganDeLejos };
            if (melee) kinds.Add("DCAC");
            factor *= who.Buffs.Multiplicador(Buffs.DanoSufridoPorCiento, round, kinds) / 100.0;

            return factor == 1.0 ? damage : Math.Max(0, (int)Math.Round(damage * factor));
        }

        /// <summary>
        /// The cells where a push of <paramref name="effect"/> hands <paramref name="moved"/> to a
        /// portal: one that is on, and that would take him (FightHandler.PortalCatches). Null for
        /// a displacement that does not go through portals -- a teleport does not.
        /// </summary>
        private static Func<int, bool> PortalStops(FightInstance fight, Fighter moved, SpellEffect effect)
        {
            if (fight.Portales.Count == 0 || !Handlers.FightHandler.DisplacementCrossesPortals(effect.EffectId)) return null;
            return cell => Handlers.FightHandler.PortalCatches(fight, moved, cell);
        }

        /// <summary>
        /// The cells a push or a pull of <paramref name="moved"/> stops on once it enters them: the
        /// bomb walls that catch him, and the traps that do (FightHandler.TrapCells) -- pushed into
        /// the first trap of a network, he stops there and it goes off.
        /// </summary>
        private static HashSet<int> StoppingCells(FightInstance fight, Fighter moved)
        {
            var cells = BombWalls.StoppingCells(fight, moved);
            cells.UnionWith(Handlers.FightHandler.TrapCells(fight, moved));
            return cells;
        }

        /// <summary>What a push that stopped on a portal has left to do from the way out, or null.</summary>
        private static (int Cells, int Dx, int Dy)? LeftPastThePortal(Jondo.Unity.World.Maps.Zone.PushResult push)
            => push.Stop == Jondo.Unity.World.Maps.Zone.PushStop.Portal
                ? (push.BlockedCells, push.Dx, push.Dy)
                : null;

        /// <summary>
        /// The rest of a push that went through a portal: the cells it had left, walked from the
        /// way out the same way it was going, with what they crash into and any portal they find.
        /// Null when nothing is left or he cannot move.
        /// </summary>
        /// <param name="leg">The push that took him into the portal, with what it had left (<see cref="Outcome.PastThePortal"/>).</param>
        public static Outcome PastThePortal(FightInstance fight, Fighter pusher, Outcome leg)
        {
            if (leg?.PastThePortal is not { } rest || rest.Cells <= 0) return null;
            var moved = leg.Sobre;
            if (moved == null || !moved.IsAlive) return null;

            var occupied = new HashSet<int>();
            foreach (var other in Todos(fight))
                // A big body's cells stop it as its own cell does: nobody stands on them (Fighter.ExtraCells).
                if (other != null && other.IsAlive && !other.EstaCargado && other != moved) { occupied.Add(other.CellId); occupied.UnionWith(other.ExtraCells); }

            int from = moved.CellId;
            var push = Jondo.Unity.World.Maps.Zone.PushAlong(
                from, rest.Dx, rest.Dy, rest.Cells,
                FightPrisons.GroundFrom(fight, MapManager.GetFightWalkable(fight), from), occupied,
                StoppingCells(fight, moved), PortalStops(fight, moved, leg.Efecto));
            moved.MoverA(push.ToCell);

            // A rest that is blocked crashes as a blocked push would: the cells it could not
            // walk, at the pusher's damage. The sign of the cells says push or pull.
            int cells = leg.Efecto.EffectId is Tirar or EffectSupport.PullToTargetCell or TironForzado
                ? -rest.Cells : rest.Cells;
            var (damage, blocker, toBlocker, further) = CollisionOf(fight, pusher, moved, leg.Efecto,
                                                                    cells, push, fight.RoundNumber);
            if (push.ToCell == from && damage <= 0) return null;

            return new Outcome
            {
                Sobre = moved, Efecto = leg.Efecto,
                HechizoOrigen = leg.HechizoOrigen, NivelOrigen = leg.NivelOrigen,
                CasillaDesde = from, CasillaHasta = push.ToCell,
                CollisionDamage = damage,
                Blocker = blocker,
                CollisionDamageToBlocker = toBlocker,
                FurtherBlockers = further,
                PastThePortal = LeftPastThePortal(push),
            };
        }
        /// <summary>What a sub-cast's child spell aims at.</summary>
        private enum Apunta
        {
            /// <summary>At the candidate the mask has just picked.</summary>
            AlCandidato,

            /// <summary>Back at whoever cast the parent spell.</summary>
            AlLanzadorPadre,

            /// <summary>At the cell the parent aimed at, resolved AGAIN at that moment.</summary>
            ALaCasillaDelPadre,

            /// <summary>At the nearest one in the area.</summary>
            AlMasCercano,

            /// <summary>
            /// At the source of what set the parent off -- the one whose blow fired the trigger,
            /// or the parent's caster at a cast. 1019 casts the child there.
            /// </summary>
            AlOrigen,
        }

        /// <summary>A row of the «make another spell be cast» family.</summary>
        private readonly struct Sublanzamiento
        {
            public Sublanzamiento(bool lanzaElCandidato, Apunta apunta, bool topePorValor,
                                  bool yaLoHaceElCaminoViejo = false, bool lanzaElOrigen = false)
            {
                LanzaElCandidato = lanzaElCandidato;
                Apunta = apunta;
                TopePorValor = topePorValor;
                YaLoHaceElCaminoViejo = yaLoHaceElCaminoViejo;
                LanzaElOrigen = lanzaElOrigen;
            }

            /// <summary>
            /// Whether the child is cast by the SOURCE of what set the parent off: the attacker
            /// whose blow fired a damage trigger, or the parent's caster when nothing did.
            /// </summary>
            public bool LanzaElOrigen { get; }

            /// <summary>Whether whoever casts the child is the candidate instead of the parent's caster.</summary>
            public bool LanzaElCandidato { get; }

            public Apunta Apunta { get; }

            /// <summary>Whether the value field limits how many candidates are taken.</summary>
            public bool TopePorValor { get; }

            /// <summary>The three the old code already resolves, which are not touched today.</summary>
            public bool YaLoHaceElCaminoViejo { get; }
        }

        /// <summary>Whether this effect casts its child at the cell its parent was aimed at (2794, 2960).</summary>
        internal static bool CastsAtTheParentCell(int effectId)
            => Familia.TryGetValue(effectId, out var sub) && sub.Apunta == Apunta.ALaCasillaDelPadre;

        /// <summary>
        /// The whole «make another spell be cast» family, in a single table.
        /// </summary>
        /// <remarks>
        /// They are NINE effects and not nine mechanics: the same resolution with three parameters -- who casts
        /// the child, what it aims at, and how many candidates it takes --. In all of them, diceNum is the child
        /// spell and diceSide its grade, and in all of them the child is FREE: it costs no AP.
        ///
        /// The table comes from the census of the real game's 431 captures, pairing each cast announcement with
        /// the parent that produced it. Two independent agents redid the corpus and got the same totals --
        /// 37,947 jwe frames, 21,307 casts --, and these are the counts:
        ///
        ///   effect   n      same caster      same cell       target==caster
        ///   792      6332   4447             3560            6269
        ///   1160     3826   3783             1772             918
        ///   2160      332    332               54              18
        ///   2792       10      0                2              10
        ///   2793      323     68               74             320
        ///   2794      235    182              228              79
        ///   2795        6      0                6               0
        ///
        /// And 1017 apart, with 97 chainings and ZERO counterexamples: the child's target is the parent's
        /// caster in 97 of 97, and the child's caster is not in 97 of 97.
        ///
        /// The control that settles it: with THE SAME mask «h,P», 792 does not invert once in 106 and 1017
        /// inverts all 77. So what decides is not the mask, it is the effect. And in Jormun a 1160 and a 1017
        /// live together with the same mask in the same cast, in adjacent frames, with opposite results.
        ///
        /// What has NOT been measured and is stated: that the value is the cap on candidates is the best
        /// explanation of why 792 and 2792 live together with the same mask and the same child spell changing
        /// only that field -- levels 80667 and 35952 --, but the ten executions of 2792 in the corpus always had
        /// a single candidate, so it is not proven.
        /// </remarks>
        private static readonly Dictionary<int, Sublanzamiento> Familia = new()
        {
            // The three the engine already resolved. They are here so that the table is complete
            // and to be able to compare them, but their code is still the old one: rewriting them
            // tonight, with the server in use, would be swapping what works for what does not yet.
            [EffectSupport.CastSpell]     = new(true,  Apunta.AlCandidato,        true,  true),
            [EffectSupport.TriggerSpell]  = new(false, Apunta.AlCandidato,        false, true),
            [NearestTargetExecuteSpell]  = new(false, Apunta.AlMasCercano,       false, true),

            // The four that were missing, and their two cousins.
            [1017] = new(true,  Apunta.AlLanzadorPadre,    false),
            [2792] = new(true,  Apunta.AlCandidato,        true),
            [2793] = new(true,  Apunta.AlCandidato,        true),
            [2794] = new(true,  Apunta.ALaCasillaDelPadre, false),
            [2795] = new(true,  Apunta.AlCandidato,        true),
            [2960] = new(false, Apunta.ALaCasillaDelPadre, false),

            // The three the monsters use and no class capture shows, read off the only place
            // that spells them out -- Conde Kontatrás's clock, where each one is the only reading
            // that makes the dofuspourlesnoobs guide come true:
            //
            //   793   like the 792, the candidate casts: Alternancia's "793 under D, mask C" has
            //         the Count cast Huso, whose "1105 A,O" throws the attacker to the other
            //         side of him -- "every hit on him teleports the ATTACKER" on odd turns.
            //   1018  the SOURCE casts at the candidate: Medio Tiempo's "1018 under D, mask C"
            //         has the attacker cast Reloj de Bolsillo at the Count, whose "1105 A,F3416"
            //         -- the attacker's enemy that is template 3416 -- throws the Count to the
            //         other side of the attacker, as the guide has it on even turns.
            //   1019  the source casts at itself.
            //
            // With no blow behind them -- at a cast -- the source is the parent's caster.
            [793]  = new(true,  Apunta.AlCandidato,        false),
            [1018] = new(false, Apunta.AlCandidato,        false, lanzaElOrigen: true),
            [1019] = new(false, Apunta.AlOrigen,           false, lanzaElOrigen: true),

            // 2017 is to 1017 what 2792 is to 792: the candidate casts the child back at the
            // parent's caster, and the value caps how many candidates do. Recursividad is the
            // one class spell that writes it: the enemy it pushed casts 13881's grade 1, whose
            // "2017 13881-3 value 1" on the turrets in contact (Q1) has ONE turret cast grade 3
            // back at him -- its 1105 throws him to the other side of that turret, its 1160
            // pushes him on, and its 792 has him look for the next turret: "si el objetivo
            // termina su desplazamiento en contacto con una torreta, esta lo teletransporta
            // simétricamente y le vuelve a aplicar los efectos del hechizo". INFERRED from that
            // sheet and those rows: the Steamer capture only casts it with no turret in contact
            // (frames 3782-3788: grades 2 and 6, nothing of 2017).
            [2017] = new(true,  Apunta.AlLanzadorPadre,    true),
        };

        /// <summary>
        /// A monster's delayed row with no duration, hooked on somebody else under a turn's trigger,
        /// counts its delay in its caster's turns, as every duration is: it goes off on the bearer's
        /// first such turn once the caster's turn of the round its delay names has come. The
        /// Yenaparda's Mort Sûre (7222) bites, and at the target's next turn start after that (TB,
        /// delay 1) casts its grade 2 -- 449 and the hook that makes the next bite kill, recast two
        /// rounds later. Counted in the target's rounds, a target playing before the dog got it in
        /// the round after the bite, before the dog's turn, and all of it fell with that turn.
        ///
        /// Not a behaviour spell's row: the behaviour is cast as its monster enters the fight, before
        /// any turn of his, so there is no turn of his to count from and its delay is in rounds. The
        /// Tower of Bethel's Aquazomb (9450) hooks "cast 9451 at turn end, delay 1" on every enemy
        /// player, and the guide has its 6-cell rule «à partir du tour 2» for everybody; counted in
        /// the monster's turns, a player playing before the monsters was let off until round 3.
        /// </summary>
        private static bool DelayCountsInItsCastersTurns(int spell, SpellEffect efecto, Fighter caster, Fighter bearer)
            => efecto.Delay > 0 && efecto.Duration == 0 && WaitsOnATurn(efecto) && !PlayerSpells.Contains(spell)
               && caster != null && bearer != null && caster != bearer && caster.Conducta.Spell != spell;

        /// <summary>Whether <paramref name="who"/> still plays in this round.</summary>
        private static bool StillToPlay(FightInstance fight, Fighter who)
            => who.IsAlive && fight.TurnOrder.IndexOf(who) > fight.CurrentTurnIndex;

        /// <summary>Whether a row waits on anything but the cast.</summary>
        private static bool EsperaUnDisparador(SpellEffect efecto)
            => efecto.Disparadores().Any(d => !string.Equals(d, AlLanzar, StringComparison.OrdinalIgnoreCase));

        /// <summary>Whether a row waits on the start or the end of a turn (TB, TE).</summary>
        private static bool WaitsOnATurn(SpellEffect effect)
            => effect.Disparadores().Any(d => string.Equals(d, AlEmpezarElTurno, StringComparison.OrdinalIgnoreCase)
                                           || string.Equals(d, AlAcabarElTurno, StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// Whether a root's sub-cast waits on its bearer being hurt (D), with no row of its own to
        /// stay on him: Distribución's "1160 14578-3 under D|XD on a,A", which heals the allies
        /// round the target for a share of each blow he takes. Hooked on nobody, it never went off.
        /// </summary>
        private static bool WaitsOnBeingHit(SpellEffect effect)
            => CastsASpell(effect) && effect.Duration == 0
               && effect.Disparadores().Any(d => string.Equals(d, AlRecibirDano, StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// Whether a row waits on its bearer being swapped or teleported (MS, TP): Premonición's
        /// "1160 13314-2 under MS|TP on g,A", which its capture registers on the target at the cast
        /// (frames 193-194) and the swap right behind sets off -- the telefrag (196-200). Only a
        /// root's: Astrolabio's and Permutación's sit in a sub-cast, which is hooked as a child.
        /// </summary>
        /// <summary>
        /// Whether a hooked row, gone off, acts on its bearer alone: one that waited on the bearer
        /// being pulled, swapped or teleported was hooked on him because the cast reached him, and
        /// what it does is his. Imantación's cross has a hole in its middle -- the Tymador's cell
        /// at the cast --, and read again round the bomb the hook was on, the bomb fell in the
        /// hole and got no combo.
        /// </summary>
        internal static bool ActsOnItsBearer(SpellEffect effect) => WaitsOnBeingMoved(effect);

        private static bool WaitsOnBeingMoved(SpellEffect effect)
            => effect.Disparadores().Any(d => string.Equals(d, AlSerIntercambiado, StringComparison.OrdinalIgnoreCase)
                                           || string.Equals(d, AlSerTeletransportado, StringComparison.OrdinalIgnoreCase))
               || WaitsOnBeingDrawnIn(effect);

        /// <summary>
        /// Whether a root's sub-cast waits on its bearer being pulled (MA): Imantación's and
        /// Cruce's "1160 20676/20677 under MA on the bombs", the combo «solo si las bombas son
        /// desplazadas», which the capture registers on the bomb at the cast (a 1160 buff with
        /// the 2136 state) whether it moves or not. Only a cast: Flecha Tiránica's "98 under P|MA"
        /// is a blow its own state carries.
        /// </summary>
        private static bool WaitsOnBeingDrawnIn(SpellEffect effect)
            => CastsASpell(effect) && effect.Duration == 0
               && effect.Disparadores().Any(d => string.Equals(d, AlSerAtraido, StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// The round a hook for <paramref name="bearer"/>'s next turn lasts to: the next one when he
        /// still plays this round, the one after when his turn has gone by -- a round starts with
        /// the first of the order, so his next turn is then in the next round. Either way it goes
        /// off on that turn and on no other.
        /// </summary>
        private static int UntilTheirNextTurn(FightInstance fight, Fighter bearer, int round)
        {
            int at = fight.TurnOrder.IndexOf(bearer);
            return at > fight.CurrentTurnIndex ? round + 1 : round + 2;
        }

        /// <summary>
        /// A mask without the conditions read when a row goes off -- states, life, the attacker,
        /// the telefragged, the summoned, the caster's -- for arming it by side, kind and zone.
        /// </summary>
        private static string SinCondiciones(string mascara)
        {
            var quedan = new List<string>();
            foreach (var trozo in (mascara ?? "").Split(','))
            {
                string t = trozo.Trim();
                if (t.Length == 0 || t[0] == '*' || t == "O" || t == "T" || t == "W" || t == "U") continue;
                if (t == "o" || t == "u" || t == "PB" || t == "pb" || t == "R" || t == "r") continue;
                if (SpellHalos.IsPartOfACondition(t)) continue;
                if (t.Length > 1 && "EeVv".IndexOf(t[0]) >= 0 && char.IsDigit(t[1])) continue;
                quedan.Add(t);
            }
            return string.Join(",", quedan);
        }

        /// <summary>
        /// How long an armed row lives on its bearer: its own duration, for good at -1, and at 0
        /// to the next round -- or for good when it comes from a behaviour spell, which is the
        /// monster's for the whole fight. A row waiting on its bearer's death with the client's
        /// "no limit" trigger duration (63, the value of 4,692 rows against 1 to 10 for the real
        /// round counts) stays too: a Malterego's «when I fall, my summoner loses 3 MP, 40 % of
        /// its resistances and half its damage» (21477) was armed to the next round, and the copy
        /// that died any later took its penalty with it. Only the death trigger: the turn and
        /// blow rows of a 63 keep their reading.
        ///
        /// With no duration of its own, a row listens for its trigger duration's rounds (1 to 62):
        /// a Sacurador's Tact is «792 Tica under D, duration 0, trigger duration 1», and Blakjak's
        /// «curas recibidas» row, «duration 0, trigger duration 2», cast in round 5 drops in 7 in
        /// its capture. Read as one round whatever it said, the two-round listeners lost a round.
        ///
        /// A behaviour spell's row with a duration of its own and the «no limit» trigger duration
        /// listens for the whole fight too: the duration is what it gives once set off. XLII's
        /// «state 237 for a turn when moved» (5106) went deaf after round 2, so a later push never
        /// gave him the state his Desajuste (5123) needs.
        /// </summary>
        public static int CaducidadDeLaFila(SpellEffect fila, int ronda, bool deConducta)
            => fila.Duration < 0 ? -1
             : deConducta && fila.TriggerDuration >= NoLimitTriggerDuration ? -1
             : fila.Duration > 0 ? ronda + fila.Duration
             : deConducta || WaitsForeverOnDeath(fila) ? -1
             : ronda + (CountsItsTriggerRounds(fila) ? fila.TriggerDuration : 1);

        /// <summary>
        /// Whether a row with no duration of its own lasts its trigger duration's rounds, as a
        /// row of that duration would: a real count (1 to 62), not the «no limit» 63.
        /// </summary>
        internal static bool CountsItsTriggerRounds(SpellEffect row)
            => row != null && row.Duration == 0 && row.TriggerDuration > 0 && row.TriggerDuration < NoLimitTriggerDuration;

        /// <summary>
        /// Whether a row is half of an alternating clock: a "793 under D" with a real trigger
        /// duration, in a spell the behaviour chains (not the behaviour itself) that also casts,
        /// with a delay, the spell that takes its turn. Count Harebourg's Alternancia (3647: Huso
        /// on a blow, Medio Tiempo next round) and Medio Tiempo (3648: Reloj de Bolsillo on a
        /// blow, Alternancia next round) are the two. Such a row listens for its trigger
        /// duration's rounds from each cast and no longer: hooked for good with its behaviour,
        /// both halves answered every blow, so on an even round the attacker was rotated and
        /// the Count thrown about the rotated cell.
        /// </summary>
        internal static bool IsAnAlternatingHook(Fighter caster, int spell, int grade, SpellEffect row)
        {
            if (caster == null || row == null || (row.EffectId != 793 && row.EffectId != 1018) || row.Delay != 0 || !CountsItsTriggerRounds(row)) return false;
            if (!row.Disparadores().Any(d => string.Equals(d, "D", StringComparison.OrdinalIgnoreCase))) return false;
            if (caster.Conducta == (spell, grade)) return false;
            return SpellEffects.De(spell, grade).Any(other => other.EffectId == 793 && other.Delay > 0 && other.Duration == 0);
        }

        /// <summary>How many times each behaviour row of a monster has gone off, for the ones that go off a set number of times.</summary>
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Fighter, Dictionary<(int Spell, int Grade, int Effect, int DiceNum, int DiceSide, string Triggers), int>> BehaviourGoOffs = new();

        /// <summary>
        /// Whether a behaviour row whose trigger duration counts (<see cref="CountsItsTriggerRounds"/>)
        /// still has one go-off left on its monster, and if so takes it.
        /// </summary>
        private static bool OneMoreGoOff(Fighter monster, int spell, int grade, SpellEffect row)
        {
            var goOffs = BehaviourGoOffs.GetOrCreateValue(monster);
            var key = (spell, grade, row.EffectId, row.DiceNum, row.DiceSide, row.Triggers ?? "");
            lock (goOffs)
            {
                int done = goOffs.GetValueOrDefault(key);
                if (done >= row.TriggerDuration) return false;
                goOffs[key] = done + 1;
                return true;
            }
        }

        /// <summary>The spells a monster's behaviour chains and hooks for good on it, at their grade.</summary>
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Fighter, HashSet<(int Spell, int Grade)>> BehaviourChain = new();

        /// <summary>
        /// Records that a spell the monster's behaviour chains (not the behaviour itself) has just
        /// been hooked on it, and gives its rows their go-offs back: a cast again, such as Darkli
        /// Moon's 3276 every five rounds recasting 302, unlocks his four totems once more.
        /// </summary>
        public static void NoteBehaviourHook(Fighter monster, int spell, int grade)
        {
            if (monster == null || monster.Conducta == (spell, grade)) return;
            var chain = BehaviourChain.GetOrCreateValue(monster);
            lock (chain) chain.Add((spell, grade));
            var goOffs = BehaviourGoOffs.GetOrCreateValue(monster);
            lock (goOffs)
                foreach (var key in goOffs.Keys.Where(k => k.Spell == spell && k.Grade == grade).ToList())
                    goOffs.Remove(key);
        }

        /// <summary>
        /// Gives a spell of the behaviour's chain its go-offs back when the monster's own hooks cast
        /// it again: Solar's Nadir (9439) casts Aurora (9436) once more, and Aurora's single
        /// "792 9437 under TB" must go off again three turns later. Still counted from the fight's
        /// start, the second Aurora never ended and the cycle stopped there.
        /// </summary>
        public static void GiveTheChainItsGoOffsBack(Fighter monster, int spell, int grade)
        {
            if (monster == null || monster.Conducta == (spell, grade)) return;
            if (!BehaviourChain.TryGetValue(monster, out var chain)) return;
            lock (chain) if (!chain.Contains((spell, grade))) return;
            var goOffs = BehaviourGoOffs.GetOrCreateValue(monster);
            lock (goOffs)
                foreach (var key in goOffs.Keys.Where(k => k.Spell == spell && k.Grade == grade).ToList())
                    goOffs.Remove(key);
        }

        /// <summary>Whether a spell is the monster's behaviour or one that behaviour chains and hooks on it.</summary>
        private static bool IsTheBehaviourOrItsChain(Fighter monster, int spell, int grade)
        {
            if (monster.Conducta == (spell, grade)) return true;
            if (!BehaviourChain.TryGetValue(monster, out var chain)) return false;
            lock (chain) return chain.Contains((spell, grade));
        }

        /// <summary>Whether a row with no duration of its own carries the client's «no limit» trigger duration.</summary>
        internal static bool WaitsWithNoLimit(SpellEffect row)
            => row != null && row.Duration == 0 && row.TriggerDuration >= NoLimitTriggerDuration;

        /// <summary>Whether a row listens with no limit to take the effects of the spell it belongs to off (406 on itself).</summary>
        internal static bool TakesItsOwnSpellOff(SpellEffect row, int spell)
            => WaitsWithNoLimit(row) && row.EffectId == QuitarEfectosDeHechizo && row.Value == spell;

        /// <summary>Whether a row with no duration of its own waits on its bearer's death for as long as the fight lasts.</summary>
        internal static bool WaitsForeverOnDeath(SpellEffect row)
            => row.TriggerDuration >= NoLimitTriggerDuration
               && row.Disparadores().Count() > 0
               && row.Disparadores().All(d => string.Equals(d, AlMorir, StringComparison.OrdinalIgnoreCase));

        /// <summary>The client's effectTriggerDuration for «as long as it lasts».</summary>
        private const int NoLimitTriggerDuration = 63;

        /// <summary>
        /// The mark that hooks a sub-cast's child on its target when the child has rows waiting on
        /// a trigger: Morsagüino's Refresgüino, cast on each enemy, holds only an "H" row -- when
        /// healed -- and left nothing on anybody, so it was never hooked and the heal that makes
        /// him vulnerable did nothing. Null when the child waits on nothing.
        /// </summary>
        private static Outcome MarcaDeEnganche(Fighter lanzaElHijo, Fighter sobre, SpellEffect subcast)
        {
            if (sobre == null || subcast.DiceNum <= 0) return null;
            if (!PlayerSpells.Contains(subcast.DiceNum)) return null;
            int grado = Math.Max(1, subcast.DiceSide);
            var pendingRows = SpellEffects.De(subcast.DiceNum, grado).Where(e =>
                e.Disparadores().Any(d => !string.Equals(d, AlLanzar, StringComparison.OrdinalIgnoreCase))
                && !EsFilaQueLeeElGolpe(e.EffectId)).ToList();
            if (pendingRows.Count == 0) return null;
            // Target-turn rows are armed on their actual recipients by ResolveEffects, even
            // inside an area sub-cast. Hooking them on the area anchor would fire twice,
            // and on the anchor's turn instead of the poisoned enemy's (Miasmes).
            if (pendingRows.All(e => WaitsOnATurn(e) && e.TargetMask is not ("C" or "c"))) return null;
            // Rows that all wait on the child's CASTER -- mask C or c -- are his to hook, wherever
            // the child was aimed: Ralentización casts 18973 on the enemy in telefrag, and its
            // "792 30839 under CAPAS on C" waits on the Xelor removing AP. Hooked on the enemy,
            // whom that trigger never reaches, it stole nothing and outlived the cast's 406.
            var bearer = pendingRows.All(e => e.TargetMask is "C" or "c") && lanzaElHijo != null ? lanzaElHijo : sobre;
            return new Outcome
            {
                Sobre = bearer, Caster = lanzaElHijo, Efecto = subcast,
                HechizoOrigen = subcast.DiceNum, NivelOrigen = grado,
                EnganchePendiente = true,
            };
        }

        /// <summary>
        /// How long a hooked child lives on its bearer when it left no row to measure it by: its
        /// waiting rows' longest duration, for good if one of them is, and to the next round if
        /// they carry none.
        /// </summary>
        public static int CaducidadDelEnganche(int hechizo, int grado, int ronda)
        {
            int hasta = ronda + 1;
            foreach (var e in SpellEffects.De(hechizo, grado))
            {
                if (!e.Disparadores().Any(d => !string.Equals(d, AlLanzar, StringComparison.OrdinalIgnoreCase))) continue;
                if (e.Duration < 0) return -1;
                hasta = Math.Max(hasta, ronda + e.Duration);
            }
            return hasta;
        }

        /// <summary>
        /// Whether a 406 row takes off a hook that an EARLIER row of the same spell laid: the
        /// hook then lives for the cast alone. Pampandulo hooks 25182 on its caster, takes AP
        /// off, and only then "406 25182"; Zarzas Agresivas hooks its own CMPAS row, hits, and
        /// ends on "406 13527"; Mala Sombra hooks 28716 on the enemy, drains him, "406 28716".
        /// The real server fires a trigger as the row that sets it off lands, so the 406 finds
        /// the hook already spent; here the triggers go off once the cast has been told, after
        /// the engine ran the 406 -- which found nothing yet -- so the fight takes the hook off
        /// again once they have. A 406 written BEFORE the row that hooks, a refresh, does not
        /// count, nor one with a delay or under a trigger of its own.
        /// </summary>
        public static bool CierraUnEngancheDelLanzamiento(int hechizo, int grado, SpellEffect fila, bool critico = false)
        {
            if (fila == null || fila.EffectId != QuitarEfectosDeHechizo || fila.Delay > 0) return false;
            if (EsperaUnDisparador(fila)) return false;
            int cual = fila.Value != 0 ? fila.Value : fila.DiceNum;
            if (cual <= 0) return false;

            var filas = critico && SpellEffects.Criticos(hechizo, grado).Count > 0
                ? SpellEffects.Criticos(hechizo, grado)
                : SpellEffects.De(hechizo, grado);
            int donde = -1;
            for (int i = 0; i < filas.Count; i++)
            {
                if (ReferenceEquals(filas[i], fila) || (fila.EffectUid != 0 && filas[i].EffectUid == fila.EffectUid)) { donde = i; break; }
            }
            for (int i = 0; i < donde; i++)
            {
                var antes = filas[i];
                bool suFilaEspera = cual == hechizo && EsperaUnDisparador(antes) && !EsFilaQueLeeElGolpe(antes.EffectId);
                bool lanzaUnoQueEspera = EsDeLaFamiliaDeSublanzar(antes.EffectId) && antes.DiceNum == cual
                    && SpellEffects.De(cual, Math.Max(1, antes.DiceSide)).Any(e => EsperaUnDisparador(e) && !EsFilaQueLeeElGolpe(e.EffectId));
                if (suFilaEspera || lanzaUnoQueEspera) return true;
            }
            return false;
        }

        /// <summary>Is this effect one of those that make another spell be cast?</summary>
        public static bool EsDeLaFamiliaDeSublanzar(int efecto) => Familia.ContainsKey(efecto);

        /// <summary>
        /// "Umbral: #1 PdV": the bearer's life stops at #1 percent of its maximum, once; the blow
        /// that reaches it goes no further and sets off "TR" followed by the spell that put it --
        /// Guerra's Arsenal changes weapon at 80, 60, 40 and 20 %, Miseria turns at 50 %.
        /// </summary>
        public const int Umbral = 2872;

        /// <summary>The trigger a threshold sets off: TR and the spell that put it.</summary>
        public static string AlCruzarElUmbral(int hechizo) => "TR" + hechizo;

        /// <summary>"Invoca al último aliado muerto con entre el #1 y el #2% de sus PdV", and 147 "con el #3%".</summary>
        private static readonly HashSet<int> Resucitar = new HashSet<int> { 780, 1034, 147 };

        private const int TeletransportaOIntercambia = 1101;
        private const int RecargaMenos = 1036;
        internal const int RecargaFijada = 1045;

        /// <summary>"#1: +#3 de reactivación": a spell's cooldown raised (CharacterAddSpellCooldown).</summary>
        private const int RecargaMas = 1035;

        /// <summary>
        /// "Consomme #3 ressource de songe" (ConsumeDreamResource): a dream spell's charge spent.
        /// Spent once per cast, where the cast is paid (DreamSpells); nothing to put on anybody.
        /// </summary>
        public const int ConsumeDreamResource = 4004;

        /// <summary>"Retira el efecto #2" (CharacterDispellRawSpellEffect): the rows of one effect, by its uid.</summary>
        public const int RetiraElEfecto = 2406;

        /// <summary>"Cambia el bando del objetivo" (ChangeEntityTeam): Domi Reversi, until its next turn.</summary>
        public const int CambiaDeBando = 3107;
        public const int ActivaLasRunas = 2023;
        public const int ActivaLosGlifos = 1026;

        /// <summary>
        /// "Activa las trampas": the traps in its zone go off, whoever laid them. The Bobalicor's
        /// Busca (8504) sets off the Count's camp traps round the one it hunts.
        /// </summary>
        public const int ActivaLasTrampas = 1025;

        /// <summary>Damage dealt by a summon: DI.</summary>
        public const string DanoDeInvocacion = "DI";

        /// <summary>
        /// The bit a fighter stands for in a Dofus 2 mask, seen from the caster: 1 itself (32768 too, the
        /// mask of the caster alone), then the allies -- 2 characters, 4 monsters, 8 summons that play,
        /// 16 summons that stay still -- and the enemies the same eight bits higher. 32767 is everyone.
        /// </summary>
        internal static int Dofus2MaskBit(Fighter desde, Fighter quien)
        {
            if (quien == desde) return 1 | 32768;
            int bit = quien.NamedAsSummon ? (quien.JuegaTurno ? 8 : 16) : quien.IsMonster ? 4 : 2;
            return quien.TeamId == desde.TeamId ? bit : bit << 8;
        }

        /// <summary>
        /// Whether <paramref name="quien"/> is what a mask names, seen from <paramref name="desde"/>:
        /// its sides and kinds -- any of them -- and its conditions -- all of them. For the
        /// triggers that carry a mask, "EK:a,F2992" (an ally of template 2992 died) and
        /// "EC:=0:g" (no allies left). No zone: the whole board.
        /// </summary>
        public static bool CumpleLaMascara(Fighter desde, Fighter quien, string mascara)
        {
            if (desde == null || quien == null) return false;
            bool suyo = quien.TeamId == desde.TeamId;
            bool esInvocado = quien.NamedAsSummon, esMonstruo = quien.IsMonster && !esInvocado, esJugador = !quien.IsMonster && !esInvocado;
            bool hayLado = false, loNombra = false;
            bool hayPlantilla = false, esDeLaPlantilla = false;
            var trozos = (mascara ?? "").Split(',').Select(t => t.Trim()).ToList();

            // A scene's sides are Def and Atq; its "a" and "A" name nobody (see AQuien).
            bool deEscena = trozos.Contains("Def") || trozos.Contains("Atq");
            foreach (var t in trozos)
            {
                if (t.Length == 0) continue;

                // PR: somebody in a prison -- the Reina's jails' (GuildRaidReina.Jailed).
                if (t == "PR") { if (!GuildRaidReina.Jailed(quien)) return false; continue; }

                // #bits: the Dofus 2 masks (SpellLevels targetId), one bit a side and kind of fighter.
                if (t.Length > 1 && t[0] == '#' && int.TryParse(t.AsSpan(1), out int bits))
                {
                    hayLado = true;
                    loNombra |= (bits & Dofus2MaskBit(desde, quien)) != 0;
                    continue;
                }

                bool? lado = t switch
                {
                    "a" => deEscena ? null : suyo,
                    "A" => deEscena ? null : !suyo,
                    "Def" => quien.TeamId == FightInstance.Rojos,
                    "Atq" => quien.TeamId == FightInstance.Azules,
                    "g" => suyo && quien != desde,
                    "c" or "C" => quien == desde,
                    "i" or "j" or "d" => esInvocado && suyo,
                    "I" or "J" or "D" => esInvocado && !suyo,
                    "l" or "h" => esJugador && suyo,
                    "L" or "H" => esJugador && !suyo,
                    "m" => esMonstruo && suyo && quien != desde,
                    "M" => esMonstruo && !suyo,
                    _ => null,
                };
                if (lado.HasValue) { hayLado = true; loNombra |= lado.Value; continue; }
                if (t.Length > 1 && int.TryParse(t.Substring(1), out int n))
                {
                    switch (t[0])
                    {
                        // Several F are several templates, any of them, as AQuien reads them: the
                        // Tymador's "a,P,F3112,F3113,F3114,F5161" is any of his bombs. Read as all
                        // of them at once, no fighter ever met it.
                        case 'F': hayPlantilla = true; esDeLaPlantilla |= quien.IsMonster && quien.MonsterId == n; break;
                        case 'f': if (quien.IsMonster && quien.MonsterId == n) return false; break;
                        case 'E': if (!quien.Buffs.TieneEstado(n)) return false; break;
                        case 'e': if (quien.Buffs.TieneEstado(n)) return false; break;
                    }
                }
            }
            if (hayPlantilla && !esDeLaPlantilla) return false;
            return !hayLado || loNombra;
        }

        /// <summary>
        /// Whether a child cast of this spell has to wait for the board: a creature summoned by an
        /// earlier row of the same resolution is not on it yet -- the fight puts it there once the
        /// whole list is resolved --, so a child that names it by template or state ("F4279",
        /// "E334") would find nobody. Rows written for the newborn itself ("U") are done on it as
        /// it comes and need no waiting.
        /// </summary>
        private static bool HoldBackUntilBorn(FightInstance combat, List<Outcome> done, SpellEffect row)
            => combat.HoldChildrenForBirth && done.Any(o => o.Invoca != 0 || o.Doble != null)
               && !(row.TargetMask ?? "").Split(',').Any(t => t.Trim() == "U");

        /// <summary>Who casts the child and what it aims at, to be able to check it from outside.</summary>
        public static (bool LanzaElCandidato, string Apunta) ComoSublanza(int efecto)
            => Familia.TryGetValue(efecto, out var fila)
                ? (fila.LanzaElCandidato, fila.Apunta.ToString())
                : (false, "");

        /// <summary>
        /// How a row of the «make another spell be cast» family resolves, for whoever plays it out
        /// of the fight (the bots' copy of it, MonsterTactics.Simulation): who casts the child, at
        /// whom, and how many candidates it takes -- the same table the cast reads.
        /// </summary>
        internal readonly record struct SubCastRule(bool ByTheCandidate, bool ByTheOrigin, SubCastAim Aim, bool CappedByValue);

        /// <summary>Whom a sub-cast's child is aimed at: see <see cref="Apunta"/>.</summary>
        internal enum SubCastAim { Candidate, ParentCaster, ParentCell, Nearest, Origin }

        /// <summary>The rule of a sub-cast row, or the plain one (the caster, at the candidate) when it has none.</summary>
        internal static SubCastRule SubCastOf(int efecto)
            => Familia.TryGetValue(efecto, out var fila)
                ? new SubCastRule(fila.LanzaElCandidato, fila.LanzaElOrigen,
                                  fila.Apunta switch
                                  {
                                      Apunta.AlLanzadorPadre => SubCastAim.ParentCaster,
                                      Apunta.ALaCasillaDelPadre => SubCastAim.ParentCell,
                                      Apunta.AlMasCercano => SubCastAim.Nearest,
                                      Apunta.AlOrigen => SubCastAim.Origin,
                                      _ => SubCastAim.Candidate,
                                  },
                                  fila.TopePorValor)
                : new SubCastRule(false, false, SubCastAim.Candidate, false);

        /// <summary>
        /// 3793: a marker, not an effect. There is nothing to apply.
        /// </summary>
        /// <remarks>
        /// 430 rows in 163 spells, with no text, no characteristic, no dice and no duration. The real server
        /// records it as one more buff and announces it when its trigger fires, but it drags nobody along: the
        /// effects that go with it -- the poison, the heal, the delayed AP -- are recorded on their own, with
        /// their own trigger and their own mask, and fire by themselves. They coincide in time because they
        /// share the trigger, not because this one calls them.
        ///
        /// So treating it as a conditional gate would be making up a mechanic. It goes to the panel like any
        /// other effect that cannot be applied, which is what the generic road already does, and here it is
        /// only stated why it is right for it to stay that way.
        /// </remarks>
        internal const int MarcadorDeGuion = 3793;

        /// <summary>
        /// 793: the candidate casts a spell, as 792 has it, the monsters' own. Under a turn's
        /// trigger with a delay and no duration it goes off once, in the round of its delay.
        /// </summary>
        internal const int CastsOnTheTurnOnce = 793;

        /// <summary>3792: 3793's immediate sibling. No characteristic or damage to apply.</summary>
        /// <remarks>
        /// 165 rows in 48 spells, and they are the same animal. Measured over the 164 rows that have a spell
        /// template, without a single exception: the <c>value</c> is the identifier of an entry of THE SPELL'S
        /// OWN <c>boundScriptUsageData</c>. And the rest of the row is empty in all 165: die 0, side 0, duration
        /// 0, delay 0, and the trigger always immediate.
        ///
        /// So it carries no number to apply to anybody. It is the «a script of the spell runs here» marker, the
        /// same as 3793, and the only difference between the two is that 3793 can go with a trigger and this
        /// one cannot.
        ///
        /// The Forgelance spell captures additionally require a jwe 3792 visual action; that class-scoped
        /// path leaves no buff. Other classes retain their existing handling.
        /// It is declared here, and not simply left to fall into the generic road, because between the two
        /// they touch 39 class spells: without saying so, those 39 are counted forever as «not implemented» and
        /// somebody looks at them again every time.
        /// </remarks>
        private const int MarcadorDeGuionInmediato = 3792;

        /// <summary>Is it one of the two script markers, which do nothing?</summary>
        public static bool EsMarcadorDeGuion(int efecto)
            => efecto == MarcadorDeGuion || efecto == MarcadorDeGuionInmediato;

        /// <summary>
        /// What is put on the ground: aura glyph, turn-start glyph, trap and rune.
        /// </summary>
        /// <remarks>
        /// 623 spells among the four, and all four with THE SAME measured shape:
        ///
        ///   diceNum   the spell it casts when it fires
        ///   diceSide  its grade
        ///   value     the colour in RGB -- the Avispero carries 16777215, pure white --
        ///   duration  the rounds; -1 means it does not drop by itself
        ///   zoneDescr the footprint around the aimed cell
        ///
        /// The only thing that changes is when they fire, so they go by a single road with four triggers
        /// instead of by four roads with the same body.
        /// </remarks>
        private const int GlifoDeAura = 1091;
        private const int GlifoDeInicioDeTurno = 401;

        /// <summary>«Coloca un glifo de fin de turno».</summary>
        private const int GlifoDeFinDeTurno = 402;

        /// <summary>«Coloca un glifo»: goes off on the turn start of whoever is on it, and on entering.</summary>
        private const int GlifoCorriente = 1165;

        /// <summary>«Disipa los glifos»: the target's glyphs go, the ones of the spell in the die when it names one.</summary>
        private const int DisipaLosGlifos = 2018;

        /// <summary>«Dissipe les pièges» and «Dissipe les runes»: the same, for the target's traps and runes.</summary>
        private const int DisipaLasTrampas = 2019, DisipaLasRunas = 2024;

        /// <summary>«Retira los embrujos»: every row that can be dispelled comes off the target.</summary>
        private const int Desembrujar = 132;

        /// <summary>
        /// «Desvela las entidades invisibles»: the target's invisibility rows (150) come off,
        /// whoever put them and whether they can be dispelled or not. Percepción, Predación,
        /// Ojo de Topo, Temblor, Sónar, Centinela.
        /// </summary>
        public const int DesvelaLosInvisibles = 202;

        /// <summary>«Turno cancelado»: a live row of it and the bearer's next turn is lost.</summary>
        public const int TurnoCancelado = 140;

        /// <summary>The forced push and swap: the same as 5 and 8, and nobody pinned escapes them.</summary>
        private const int EmpujeForzado = 1021;
        private const int TironForzado = 1022;
        private const int IntercambioForzado = 1023;
        private const int Trampa = 400;
        private const int Runa = 2022;

        /// <summary>
        /// A forced push or pull whose mask asks for this creature: by its template, or by the state
        /// its own behaviour spell puts on it when it is struck. The small wheels of «Ce qui est»
        /// (5638, 5643-5645, whose template no push moves) take 892 for a blow from afar (11699), and
        /// the striker's 11702 draws "A,E892" to him: «il suffit de la frapper en étant en ligne avec
        /// elle. Elle sera alors attirée à votre càc» (Dofus pour les noobs). No other creature has both.
        /// </summary>
        internal static bool IsForcedMoveOf(SpellEffect efecto, Fighter who)
        {
            if (efecto.EffectId is not (EmpujeForzado or TironForzado) || !who.IsMonster) return false;
            var parts = (efecto.TargetMask ?? "").Split(',').Select(part => part.Trim()).ToList();
            if (parts.Contains("F" + who.MonsterId)) return true;
            return who.Conducta.Spell > 0
                && SpellEffects.De(who.Conducta.Spell, who.Conducta.Grade).Any(row =>
                       row.EffectId == EffectSupport.AddState && row.TargetMask == "C"
                       && EsperaUnDisparador(row) && parts.Contains("E" + row.Value));
        }

        /// <summary>
        /// Whether a spell that lays runes also sets them off in one of its grades: Capitan Meno's
        /// 6804 lays them in grades 1-5 and its "792 grade 6" sets them all off (2023) at once.
        /// Such runes are there to be set off, not stepped on. So are the ones whose OWN spell sets
        /// runes off: Rainikron's behaviour (8917) and its 8915 lay the runes of 8916, whose red
        /// grade activates the four round it, and the Minikron's step (8922) makes her activate the
        /// one he lands on -- fired on the step too, each pink took two of her four life points.
        /// </summary>
        private static bool SetsOffItsOwnRunes(int hechizo)
        {
            for (int grado = 1; grado <= 12; grado++)
                if (SpellEffects.De(hechizo, grado).Any(e => e.EffectId == ActivaLasRunas)) return true;
            return false;
        }

        /// <summary>
        /// «Devuelve #1 PA» (120): the points in the bearer's hand, told as the real server tells
        /// them -- the AP sheet, then "jwe 120 f20{f1=N f2=who}" in the caster's name: 117 of them
        /// in 35 captures, Neutral's at frame 11 of "usar neutral en portales". 163 spells carry
        /// it; the number goes in the die and the mask is «C».
        /// </summary>
        /// <remarks>
        /// Doom and Matanza carry it, which cost 1 AP and give it back, so they can be chained. It is not an AP
        /// boost with a duration: it is an immediate refund, and that is why it does not go through the buff.
        /// </remarks>
        internal const int DevuelvePA = 120;

        /// <summary>«Effect duration: -N» (167 spells). It cuts rounds off the buffs.</summary>
        /// <remarks>
        /// Grito Terrorífico carries die 4 and mask «A»: it takes four rounds off whatever the enemy has on him.
        /// A buff with no rounds left drops.
        /// </remarks>
        private const int AcortaLosEfectos = 1075;

        /// <summary>«Kills the target and replaces it with the summon» (59 spells).</summary>
        /// <remarks>
        /// The Sacrier's Reaping. The die carries the template of the creature that comes out in its place and
        /// the die's side its grade. It is both things at once and in that order: killing and then bringing out.
        /// </remarks>
        private const int MataYReemplaza = 405;
        private const int MataYReemplazaPorInvocacion = 2796;

        /// <summary>
        /// 1406, "Retira los efectos del rango #1 del hechizo #2": the rows of one GRADE of a spell,
        /// the spell in the value and the grade on the side of the dice. Aguja takes its own
        /// poison's grade 6 off before putting it again -- in its capture five jya and then
        /// "jwe 1406 f33{f2=30842 f3=6 f4=-3}": the spell, the grade, off whom.
        /// </summary>
        public const int QuitaUnGradoDeUnHechizo = 1406;

        /// <summary>
        /// 786, "Cura en el atacante: #1% de los daños": a row under "D" on the bearer -- the
        /// Uginak's prey, the Sram's Zalagarda -- that heals whoever just hit him by that share of
        /// the blow. The Uginak's class sheet: "cuando el uginak y sus aliados infligen daños a
        /// una presa, se curan una parte de los daños que han ocasionado".
        /// </summary>
        private const int CuraAlAtacante = Jondo.Unity.World.Combat.EffectSupport.HealsTheAttacker;

        /// <summary>
        /// 788, «Castigo de #2 #1 durante #3 turnos»: a row under "D" on the bearer (the Mane
        /// curioso's Castigo Fortalecedor, «Castigo de 200 Fuerza durante 5 turnos»). Each blow he
        /// takes gives him its damage in the characteristic of effect #1 (118, Fuerza) for #3
        /// turns, never more than #2 in one round.
        /// </summary>
        public const int Punishment = 788;

        /// <summary>
        /// 2973, "Cura #1% de los daños ocasionados", and 2020, "Cura #1% de los daños sufridos":
        /// a heal that is a share of the blow that set its spell off. Mala Sombra's hook on the
        /// enemy casts 28716 when he is hit, and its 2973 heals the Sram's allies around him by
        /// half of it; Perfusión's 2020 heals the Sacrógrito's marked allies by a quarter of what
        /// he takes. Not scaled by the healer's characteristics: the die is the share.
        /// </summary>
        private const int CuraPorElDanoOcasionado = 2973;
        private const int CuraPorElDanoSufrido = 2020;

        /// <summary>«N% of the level as a shield» (234 spells) and «N% of HP as a shield» (167).</summary>
        /// <remarks>
        /// The percentage goes in the DIE, not in the value: Caparazón carries diceNum 150 and Soldagüino 200 on
        /// the level; Bendición Maravillosa carries 10 and Coraza de Dopeul 20 on the life. The value is zero in
        /// the six that were read.
        ///
        /// The shield is not life and is not healed: that is why it lives in the fighter's own bag and not in
        /// CurrentHP.
        /// </remarks>
        private const int EscudoPorNivel = 1020;
        private const int EscudoPorVida = 1039;

        /// <summary>The two shields, as the tactics weigh them: a share of the level, a share of the life.</summary>
        internal const int ShieldPerLevel = EscudoPorNivel;
        internal const int ShieldPerLife = EscudoPorVida;

        /// <summary>
        /// 1040, the row the client draws for a shield: "#1 de escudo". Both 1020 and 1039 go
        /// out as it, with the points computed. Measured on Patada (1020) in the Tymador captures.
        /// </summary>
        public const int ShieldPanelEffect = 1040;

        /// <summary>The sheet's characteristic for the shield points: 96 in the Patada capture.</summary>
        public const int ShieldCharacteristic = 96;

        private const int VitalityCharacteristic = 11;

        /// <summary>
        /// The same effect, but announced as another one with a flat number: what the panel
        /// shows for a shield (1040 with the points) or for a vitality percentage (153 with the
        /// points). The zone, the mask and the triggers are kept; the dice become the number.
        /// </summary>
        private static SpellEffect ComoSePinta(SpellEffect efecto, int effectId, int puntos) => new()
        {
            EffectId = effectId,
            EffectUid = efecto.EffectUid,
            Value = 0,
            DiceNum = puntos,
            DiceSide = 0,
            Duration = efecto.Duration,
            Delay = efecto.Delay,
            Element = efecto.Element,
            Dispellable = efecto.Dispellable,
            Triggers = efecto.Triggers,
            TargetMask = efecto.TargetMask,
            Forma = efecto.Forma,
            Tamano = efecto.Tamano,
            TamanoMinimo = efecto.TamanoMinimo,
            ParaEnElObjetivo = efecto.ParaEnElObjetivo,
            PasoDeCaida = efecto.PasoDeCaida,
            TopeDeCaida = efecto.TopeDeCaida,
            MaxStack = efecto.MaxStack,
            Probabilidad = efecto.Probabilidad,
            Sorteo = efecto.Sorteo,
        };

        /// <summary>«N damage of the best element» (20 class spells).</summary>
        /// <remarks>
        /// Llamilla, Bilbipo, Apetito de Cocobur. The die is the damage and the element is set by the caster:
        /// his highest of the four. The client's catalogue already numbers that case -- Effects.ElementId's 5
        /// is «best» --, so here it only has to be resolved by looking at the four characteristics and keeping
        /// the largest.
        /// </remarks>
        private const int DanoDelMejorElemento = 2822;

        /// <summary>
        /// «N de daños del peor elemento» (2832): Llamita, "ocasiona daños en el peor elemento
        /// del lanzador". The same question the other way round: of the four characteristics,
        /// the lowest names the element. It went to the panel as a row that nobody knew how to
        /// apply, and the spell hit for nothing.
        /// </summary>
        private const int DanoDelPeorElemento = 2832;

        /// <summary>«Robo de vida del mejor elemento» and «del peor»: steals whose element is the caster's best or worst.</summary>
        private const int RoboDelMejorElemento = 2828, RoboDelPeorElemento = 2890;

        /// <summary>Effects.ElementId's 5: «the best», which is not an element but a question.</summary>
        private const int ElementoMejor = 5;

        /// <summary>The two "-N de daños recibidos": a flat cut on the blows the row names.</summary>
        internal static bool EsReduccionDeDanoRecibido(int efecto)
            => efecto == Buffs.DanoRecibidoMenos || efecto == Buffs.DanoRecibidoMenosFijo;

        /// <summary>
        /// The rows a BLOW reads rather than a trigger fires: the flat cuts above and the
        /// "daños sufridos x#1%" (1163). Under a damage kind they are registered at the cast
        /// with the kind as their condition. Salto's 1163 is "trig D": in its capture it goes
        /// out at the cast on the enemy next to the arrival, hidden, until the next round,
        /// and the D says which blows read it -- any. Left as a trigger, nothing fired it and
        /// the enemy took his 100%.
        /// </summary>
        internal static bool EsFilaQueLeeElGolpe(int efecto)
            => EsReduccionDeDanoRecibido(efecto) || efecto == Buffs.DanoSufridoPorCiento
               || efecto == InterceptaLosDanos || efecto == ComparteLosDanos
               // And the heal's: Blakjak's "curas recibidas 94%" under H waits on its target for a
               // heal, as the jxm 1159 of its capture shows (frames 4586 and 4953).
               || efecto == ReceivedHealingPercent;

        /// <summary>
        /// «Intercepta los daños» (765): a row on the bearer, under the blows it names -- "D"
        /// Sacrificio's and Égida's, "DM" Albarrama's -- whose caster takes those blows in his
        /// place. Measured: the row itself, "jxm 765 'D' f15=7" with no dice, on each ally the zone
        /// names ("Sacrifice", frame 62; the Feca's Égida, frame 1500, laid by the shield summon on
        /// its master). The blow's way to the one who intercepts it is the sheets' words --
        /// "intercepta los daños que reciben los aliados" -- and INFERRED: no capture holds an
        /// intercepted blow, so how it is computed (here: against the interceptor, his resistances
        /// and his shield) and sent (an ordinary blow on him) is not measured.
        /// </summary>
        public const int InterceptaLosDanos = 765;

        /// <summary>
        /// «Comparte los daños» (1061): the same kind of row, on every fighter one cast links --
        /// Don Natural's allies around the tree, Armonía's trees and the Sadida, Comunión Animal's
        /// summon and its Osamodas, Flechas Amorosas' pair. Measured: the rows, "jxm 1061 'D'
        /// f15=7", one per bearer (DonNaturel frame 334, Harmonie 182-185, the Osamodas variants
        /// 1896-1897). The split itself is INFERRED from the words: no capture has a linked fighter
        /// hit. A blow on one of them is cut in as many equal shares as there are linked fighters
        /// alive, each takes his, and what does not divide stays on the one hit.
        /// </summary>
        public const int ComparteLosDanos = 1061;

        /// <summary>«-N% HP» (9 spells). The die is the PERCENTAGE of the maximum life.</summary>
        private const int QuitaPorcentajeDeVida = 1048;

        /// <summary>«-N PdV» (6 spells): N life gone, a fixed amount, without being a hit.</summary>
        /// <remarks>
        /// Measured on the Mutatruz of «Cómo perder la pluma»: 100 of life, its Cebado takes 99
        /// at the start and every blow it takes gives it +10 vitality, and it blows up when it is
        /// not under 91% (v91). Dofus pour les noobs: «pour le tuer il doit avoir 1000 PV» --
        /// 1,001 of 1,100 after a hundred blows is exactly 91%. Taken off the maximum instead, it
        /// would stand at 1 of 1 and blow up at the first blow.
        /// </remarks>
        private const int QuitaVida = 1047;

        /// <summary>«Transfers N% of his life» (7 spells).</summary>
        /// <remarks>
        /// The caster gives and the target receives. The die is the percentage of the giver's CURRENT life,
        /// which is what keeps you from transferring what you no longer have.
        /// </remarks>
        private const int TransfiereVida = 90;

        /// <summary>A walkable cell nobody else stands on: the one asked for, or the nearest such; -1 if none.</summary>
        private static int CeldaLibreMasCercana(FightInstance combate, int celda, Fighter quien, Func<int, bool> aparte = null)
        {
            var suelo = MapManager.GetFightWalkable(combate);
            var tomadas = new HashSet<int>(Todos(combate).Where(f => f != null && f.IsAlive && f != quien).Select(f => f.CellId));
            bool Libre(int c) => !tomadas.Contains(c) && (suelo == null || suelo.Count == 0 || suelo.Contains(c)) && (aparte == null || !aparte(c));
            if (celda >= 0 && Libre(celda)) return celda;
            if (suelo == null || suelo.Count == 0) return -1;
            return suelo.Where(Libre).OrderBy(c => Jondo.Unity.World.Maps.MapGeometry.Distance(c, celda)).ThenBy(c => c)
                        .Cast<int?>().FirstOrDefault() ?? -1;
        }

        /// <summary>«Teleports to the target cell». 425 spells carry it.</summary>
        /// <remarks>
        /// It is not a push of many cells: it does not travel the path, so it neither crashes nor does
        /// collision damage, and it does not care whether something is in the way. It only cares about the
        /// destination cell, which has to be free and walkable.
        /// </remarks>
        private const int Teletransportar = 4;

        /// <summary>
        /// The four symmetric teleports: to the other side of a pivot, at the same distance.
        /// </summary>
        /// <remarks>
        /// 54 class spells among the four. What changes is the pivot, and nothing else:
        ///
        ///   1104  «symmetric with respect to the target»   pivot: the effect's target
        ///   1105  «symmetric with respect to the caster»   pivot: whoever casts
        ///   1106  «symmetric teleport»                     pivot: the aimed cell
        ///   1100  «teleports to the previous position»     not symmetric: it undoes the movement
        ///
        /// The reflection is worked out in map coordinates, not on the cell number: Dofus's grid is diagonal and
        /// adding to the index gives a place unrelated to the reflection.
        /// </remarks>
        private const int SimetricoRespectoAlObjetivo = 1104;
        private const int SimetricoRespectoAlLanzador = 1105;
        private const int Simetrico = 1106;
        private const int ALaPosicionAnterior = 1100;

        /// <summary>«Teletransporta a la posición de inicio de turno».</summary>
        private const int AlInicioDelTurno = 1099;

        /// <summary>Back to a cell the fighter stood on: before his last move, at his turn's start, at the fight's.</summary>
        internal static bool EsVueltaAtras(int effectId)
            => effectId is ALaPosicionAnterior or AlInicioDelTurno or AlInicioDelCombate;

        /// <summary>«Teletransporta a la posición de inicio de combate».</summary>
        private const int AlInicioDelCombate = 784;

        /// <summary>
        /// A teleport to a cell worked out by the effect -- the mirror of a pivot, a cell the
        /// fighter stood on before. A free cell he lands on; a taken one is a TELEFRAG, in the
        /// client's own words on the Xelor: "se generan cuando dos entidades intercambian
        /// posiciones debido a los efectos de teletransportación de un hechizo". The two swap
        /// and are noted in the spell's telefrags, which the T of the masks reads -- Kontatrás
        /// loses his invulnerability exactly so. Every pair a cast takes onto each other swaps:
        /// Rolbac sends everybody on the map back a cell, and each one whose cell is taken trades
        /// it. Held to one swap per cast, the rest stayed where they were. "Un hechizo solo puede
        /// generar y activar un único telefrag por lanzamiento" is the gain, not the swaps: the
        /// +2 AP and the syncro's growth already keep to once a turn by their own states.
        /// </summary>
        /// <remarks>
        /// Nobody pinned to the floor goes anywhere -- the Indesplazable (97) and the states the
        /// catalogue flags cantBeMoved --, and nobody trades places who holds a state flagged
        /// cantSwitchPosition: Pesanteur still lets him be taken to a free cell. That is the
        /// "Stabilisation" the guide advises against the Count.
        /// </remarks>
        private static Outcome TeletransportarConTelefrag(FightInstance combate, Fighter quienLanza, Fighter sobre,
                                                          int destino, int hechizo, int grado, SpellEffect efecto)
        {
            // Undoing the last move does not count as a move of its own: it takes that move off his
            // history, so a second 1100 goes one cell further back and not to where the first one
            // started -- «xelor-recuerdo»'s 287 → 300 → 314 (Fighter.CasillaAnterior).
            bool deshace = efecto.EffectId == ALaPosicionAnterior;
            void Llevar(Fighter quien, int casilla)
            {
                if (deshace && quien == sobre) quien.VolverALaAnterior(casilla); else quien.MoverA(casilla);
            }

            if (!sobre.IsAlive || destino == sobre.CellId) return null;
            if (NoSeDejaLlevar(sobre)) return null;

            // El suelo manda, igual que en el teletransporte normal. A cell that is not there, or
            // not ground, is a teleport that could not land: the W of the masks.
            var suelo = MapManager.GetFightWalkable(combate);
            if (destino < 0 || (suelo != null && !suelo.Contains(destino)))
            {
                combate.TeleportsFallidos.Add(sobre.Id);
                return null;
            }

            Fighter ocupante = null;
            foreach (var otro in Todos(combate))
            {
                if (otro != null && otro.IsAlive && otro != sobre && otro.CellId == destino) { ocupante = otro; break; }
            }

            int veniaDe = sobre.CellId;
            if (ocupante == null)
            {
                Llevar(sobre, destino);
                return new Outcome
                {
                    Sobre = sobre, Caster = quienLanza, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                    CasillaDesde = veniaDe, CasillaHasta = destino,
                };
            }

            var pareja = sobre.Id < ocupante.Id ? (sobre.Id, ocupante.Id) : (ocupante.Id, sobre.Id);
            if (combate.SwapsOfTheCast.Contains(pareja)
                || NoSeDejaMover(sobre) || NoSeDejaMover(ocupante)) return null;

            Llevar(sobre, destino);
            ocupante.MoverA(veniaDe);
            combate.Telefrags[sobre.Id] = ocupante.Id;
            combate.Telefrags[ocupante.Id] = sobre.Id;
            combate.SwapsOfTheCast.Add(pareja);
            return new Outcome
            {
                Sobre = sobre, Caster = quienLanza, Efecto = efecto,
                HechizoOrigen = hechizo, NivelOrigen = grado,
                CasillaDesde = veniaDe, CasillaHasta = destino,
                Tambien = ocupante,
                CasillaDesdeDelOtro = destino, CasillaHastaDelOtro = veniaDe,
            };
        }

        /// <summary>Whether nobody stands on a cell and it can be stood on.</summary>
        private static bool LibreYPisable(FightInstance combat, int cell)
        {
            var walkable = MapManager.GetFightWalkable(combat);
            return cell >= 0 && (walkable == null || walkable.Contains(cell)) && !combat.DisabledCells.Contains(cell)
                   && EnLaCasilla(combat, cell) == null
                   // Nor a big body's cell: nobody stands on them (Fighter.ExtraCells).
                   && !Todos(combat).Any(f => f != null && f.IsAlive && f.ExtraCells.Contains(cell));
        }

        /// <summary>
        /// Where a summon's line teleport takes it when the direction comes from the board's direction
        /// glyphs: the way from the middle of the glyph group to the glyph cell whose state its owner
        /// carries, as many cells as the zone is long, stopping at the first cell that is taken or not
        /// ground. -1 when no glyph names a direction.
        /// </summary>
        /// <remarks>
        /// The large llamas of the 2048 fight («Quemadura celestial», 11661) carry one of the states
        /// 886-889 while the player stands on one of four white glyphs (11662, grades 1-4); each
        /// Llamita's grade 3/4 teleport (11681-11683, 11689) is a line zone aimed at itself, so the
        /// data holds no direction. The guide has the white glyph's cell say it: the glyph up moves the
        /// balls up, and so on. Nothing here names a spell: a glyph is a direction glyph when its rows
        /// put a state the owner carries, and its direction is read off the cells.
        /// </remarks>
        internal static int DestinoPorGlifoDeDireccion(FightInstance combat, Fighter caster, SpellEffect efecto)
        {
            if (!caster.EsInvocado || efecto.Tamano <= 0) return -1;
            var owner = combat.Buscar(caster.Invocador);
            if (owner == null) return -1;
            foreach (var mark in combat.Glifos)
            {
                if (mark.Casillas.Count == 0) continue;
                bool names = SpellEffects.De(mark.Hechizo, mark.Grado).Any(row =>
                    row.EffectId == PonerEstado && row.Value > 0 && owner.Buffs.TieneEstado(row.Value));
                if (!names) continue;
                // The glyph group: every cell of every mark of the same spell.
                var group = combat.Glifos.Where(g => g.Hechizo == mark.Hechizo).SelectMany(g => g.Casillas)
                    .Distinct().Select(Jondo.Unity.World.Maps.MapGeometry.CellToPoint).ToList();
                if (group.Count < 2) continue;
                double cx = group.Average(p => p.X), cy = group.Average(p => p.Y);
                var own = mark.Casillas.Select(Jondo.Unity.World.Maps.MapGeometry.CellToPoint).ToList();
                int dx = Math.Sign(own.Average(p => p.X) - cx), dy = Math.Sign(own.Average(p => p.Y) - cy);
                if (dx == 0 && dy == 0) continue;
                var (x, y) = Jondo.Unity.World.Maps.MapGeometry.CellToPoint(caster.CellId);
                int last = -1;
                for (int step = 0; step < efecto.Tamano; step++)
                {
                    x += dx; y += dy;
                    int next = Jondo.Unity.World.Maps.MapGeometry.PointToCell(x, y);
                    if (next < 0 || !LibreYPisable(combat, next)) break;
                    last = next;
                }
                return last;
            }
            return -1;
        }

        /// <summary>Whether a fighter stays where he is whatever moves him: Indesplazable, or a flagged state.</summary>
        internal static bool NoSeDejaMover(Fighter quien)
        {
            if (quien.Buffs.TieneEstado(IndesplazableEstado)) return true;
            foreach (int estado in quien.Buffs.Estados)
            {
                var flags = SpellStates.Of(estado);
                if (flags != null && (flags.CantBeMoved || flags.CantSwitchPosition)) return true;
            }
            return false;
        }

        /// <summary>
        /// Whether a fighter stays where he is even when he swaps with nobody: Indesplazable, or a
        /// state flagged cantBeMoved. Not cantSwitchPosition alone: Pesanteur (7) keeps him from
        /// trading places, and Golpe de Xelor or Desincronización still take him to a free cell.
        /// </summary>
        internal static bool NoSeDejaLlevar(Fighter quien)
        {
            if (quien.Buffs.TieneEstado(IndesplazableEstado)) return true;
            foreach (int estado in quien.Buffs.Estados)
            {
                if (SpellStates.Of(estado) is { CantBeMoved: true }) return true;
            }
            return false;
        }

        /// <summary>«Indesplazable», which the catalogue does not flag and every push already honours.</summary>
        private const int IndesplazableEstado = 97;

        /// <summary>«Swaps positions». 253 spells.</summary>
        /// <remarks>
        /// Two who swap places. BOTH move, so both displacements have to be announced: with only one, the
        /// client leaves one of them drawn where he was and from then on it no longer agrees with the server
        /// on anything.
        /// </remarks>
        private const int IntercambiarPosiciones = 8;

        private const int Tirar = EffectSupport.Pull;

        /// <summary>"Moves back #1 cells" and "Moves forward #1 cells": they move WHOEVER CASTS.</summary>
        private const int Retroceder = EffectSupport.StepBack;
        private const int Avanzar = EffectSupport.StepForward;
        private const int PonerEstado = EffectSupport.AddState;
        private const int QuitarEstado = EffectSupport.RemoveState;

        /// <summary>
        /// "Casts the die's spell at the side's grade". It is the hook the items' attitudes chain what they
        /// really do with.
        /// </summary>
        public const int EfectoQueLanzaHechizo = EffectSupport.CastSpell;
        private const int LanzarHechizo = EfectoQueLanzaHechizo;

        /// <summary>
        /// Variant used by class spells. For the Ouginak, it links Molosse/Apaisement in particular to the
        /// sub-spells that add or remove Rage.
        /// </summary>
        private const int DispararHechizo = EffectSupport.TriggerSpell;
        private const int NearestTargetExecuteSpell = EffectSupport.NearestTargetExecuteSpell;

        // The Ouginak's Rage is granted by sub-spells, after the parent spell's damage: 24128
        // sets the chain up and 13745 moves the Rage from one step to the next. So the target
        // that was hit must not drop out of these two sub-spells' routing when the blow that
        // sets them off has just killed it.
        private const int OuginakRageManager = 13745;
        private const int OuginakRageRelay = 24128;

        /// <summary>
        /// The delay of the first script marker (3793) listed after a row with a longer delay than
        /// its own: the round, counted from the first, its stretch of an item's spell ends. Null
        /// when no marker closes it.
        /// </summary>
        internal static int? EndOfItsStretch(IReadOnlyList<SpellEffect> effects, SpellEffect row)
        {
            bool after = false;
            foreach (var other in effects)
            {
                if (ReferenceEquals(other, row)) { after = true; continue; }
                if (after && other.EffectId == MarcadorDeGuion && other.Delay > row.Delay) return other.Delay;
            }
            return null;
        }

        /// <summary>Whether a row casts another spell (792, 1160, 2160 and the rest of the family).</summary>
        public static bool CastsASpell(SpellEffect efecto) => efecto != null && Familia.ContainsKey(efecto.EffectId);

        private static bool IsOuginakRageChain(SpellEffect efecto)
            => (efecto.EffectId == LanzarHechizo
                || efecto.EffectId == DispararHechizo
                || efecto.EffectId == NearestTargetExecuteSpell)
               && (efecto.DiceNum == OuginakRageManager
                   || efecto.DiceNum == OuginakRageRelay);

        private const int QuitarEfectosDeHechizo = EffectSupport.RemoveSpellEffects;
        private const int CambiarApariencia = EffectSupport.ChangeLook;

        /// <summary>
        /// The effects that place something ON A CELL instead of on somebody: a summon, a trap, a glyph. Their
        /// target is the ground, so no owner is looked for.
        ///
        ///   181, 1008, 1011  "Summons: #1"     400  "Places a trap"
        ///   401  "Places a turn-start glyph"
        ///   1091 "Places an aura glyph"        2022 "Places a rune"
        ///
        /// 1008 and 1011 are summons just like 181 and with the same shape -- the die carries the creature's
        /// template and the side its grade, checked: 3987 is «Gladiador aprendiz ocra» and 3112 «Explobomba» --.
        /// They were outside the set and that is why the 22 spells carrying them summoned nothing, silently.
        /// </summary>
        private static readonly HashSet<int> AlSuelo =
            new HashSet<int> { 181, 1008, 1011, 400, 401, 402, 1091, 1165, 2022, EffectSupport.Illusions, EffectSupport.MonsterIllusions, 780, 1034, 147, 1101, InvocaUnDoble,
                               InvocaUnDobleDelLanzador, ColocaUnPortal, DesactivaUnPortal, RetiraLosPortales,
                               // The 3.8 bosses' cell effects: what they do is to the aimed cell or
                               // the zone round it, once a cast, whoever stands there.
                               EffectSupport.PrisonGlyph, EffectSupport.PreviewMark, EffectSupport.DispelGlyphsOnCell,
                               EffectSupport.TeleportFacing, EffectSupport.EnableCell, EffectSupport.DisableCell,
                               EffectSupport.CreateHitbox, EffectSupport.RemoveHitbox };

        /// <summary>«Invoca un doble del lanzador»: the Sram's Doble and Conspirador.</summary>
        public const int InvocaUnDoble = 180;

        /// <summary>
        /// The other «Invoca un doble del lanzador» (1189): the Kutulu temple's Shorrokh, whose hit
        /// (6736) has its victim cast 6735 and bring out a double of himself, and the Ignorancia,
        /// Visiones Absurdas and Clonabzión spells. Left without a handler, it fell to the generic
        /// row and stuck an inert 1189 row on every fighter in its circle instead of the double.
        /// It is the same summon as 180.
        /// </summary>
        public const int InvocaUnDobleDelLanzador = 1189;

        public static bool EsDobleDelLanzador(int efecto) => efecto is InvocaUnDoble or InvocaUnDobleDelLanzador;

        /// <summary>«Coloca un portal»: see Jondo.Unity.World.Fights.PortalNetwork.</summary>
        public const int ColocaUnPortal = 1181;

        /// <summary>«Teleportal»: whoever stands on a portal goes through the network.</summary>
        public const int AtraviesaLosPortales = 1182;

        /// <summary>«Desactiva un portal»: off until the caster's next turn (Neutral, Interrupción).</summary>
        public const int DesactivaUnPortal = 1183;

        /// <summary>«Retira los portales de la casilla» (4007): Qilby's turn end and portal spell clear the cells.</summary>
        public const int RetiraLosPortales = 4007;

        /// <summary>«Sigue al lanzador»: Lazo Espiritual's bond.</summary>
        public const int SigueAlLanzador = 2184;

        /// <summary>
        /// The double of a fighter: his characteristics -- life, points, stats, resistances,
        /// the rest of his sheet -- his name, level and look, as a summon of his that plays no
        /// spell ("no ataca") and walks with his MP, so it is his to play. Read off the
        /// "sram-doble" capture, frame 16: the block carries the Sram's look and name, level
        /// 200, and his sheet's numbers, 12 AP and 6 MP among them. Its life at birth, the whole
        /// of his maximum, is an inference: the capture says the maximum, not what it starts
        /// with.
        /// </summary>
        public static Fighter DobleDe(FightInstance combate, Fighter original, int celda)
        {
            var doble = new Fighter
            {
                Id = combate.SiguienteIdDeInvocado(),
                Name = original.Name,
                CellId = celda,
                IsMonster = true,
                DoubleOf = original.Id,
                Level = original.Level,
                Look = original.Look,
                LookBoneId = original.LookBoneId,
                MaxHP = original.MaxHP,
                CurrentHP = original.MaxHP,
                MaxAP = original.MaxAP, CurrentAP = original.MaxAP,
                MaxMP = original.MaxMP, CurrentMP = original.MaxMP,
                Initiative = original.Initiative,
                Strength = original.Strength, Intelligence = original.Intelligence,
                Chance = original.Chance, Agility = original.Agility,
                Power = original.Power, Vitality = original.Vitality,
                CriticalBonus = original.CriticalBonus, CriticalDamage = original.CriticalDamage,
                DamageDealtPercent = original.DamageDealtPercent, FlatDamage = original.FlatDamage,
                EarthDamage = original.EarthDamage, FireDamage = original.FireDamage,
                WaterDamage = original.WaterDamage, AirDamage = original.AirDamage,
                NeutralDamage = original.NeutralDamage, PushDamage = original.PushDamage,
                Range = original.Range,
                NeutralResPct = original.NeutralResPct, EarthResPct = original.EarthResPct,
                FireResPct = original.FireResPct, WaterResPct = original.WaterResPct,
                AirResPct = original.AirResPct,
                JuegaTurno = true,
            };
            foreach (var (caracteristica, valor) in original.Otras) doble.Otras[caracteristica] = valor;
            return doble;
        }

        /// <summary>
        /// A monster's «Crea ilusiones» (1024): the Chafer Ronin's Bunshin, "il cree quatre
        /// illusions de lui-meme et passe son tour" (Dofus pour les noobs). Laid out as 1097
        /// is -- the caster jumps to the aimed free cell, and the copies stand on that jump
        /// turned a quarter, three quarters and a half around the cell he left -- and, as he
        /// makes more than three, the cell he left and then the free cells nearest it. INFERRED:
        /// no capture of a Bunshin; the shape keeps the real one among the copies, which is what
        /// the guide asks the player to find out. The copies wear his monster identity, his life
        /// and his look, play no turn, and stay until they are hit or he is (see
        /// <see cref="Fighter.IllusionsOutlastHisTurn"/>). Cast again while copies still stand, it
        /// only makes up the number the effect gives.
        /// </summary>
        internal static Outcome IlusionesDeMonstruo(FightInstance combate, Fighter quienLanza, Fighter sobre,
                                                    SpellEffect efecto, int hechizo, int grado, int celdaApuntada)
        {
            if (sobre != quienLanza) return null;
            var suelo = MapManager.GetFightWalkable(combate);
            bool Libre(int celda) => celda >= 0 && (suelo == null || suelo.Contains(celda))
                                     && EnLaCasilla(combate, celda) == null;
            // A cast on his own cell, or on one taken since it was chosen: the nearest free one.
            if (!Libre(celdaApuntada)) celdaApuntada = CeldaLibreMasCercana(combate, celdaApuntada, null);
            if (!Libre(celdaApuntada) || celdaApuntada == quienLanza.CellId) return null;

            int origen = quienLanza.CellId;
            quienLanza.MoverA(celdaApuntada);
            quienLanza.IllusionsOutlastHisTurn = true;

            int faltan = Math.Max(1, efecto.DiceNum) - quienLanza.Ilusiones.Count(id => combate.Buscar(id)?.IsAlive == true);
            var (ox, oy) = Jondo.Unity.World.Maps.MapGeometry.CellToPoint(origen);
            var (ax, ay) = Jondo.Unity.World.Maps.MapGeometry.CellToPoint(celdaApuntada);
            int vx = ax - ox, vy = ay - oy;
            var sitios = new List<int>();
            foreach (var (dx, dy) in new[] { (-vy, vx), (vy, -vx), (-vx, -vy) })
                sitios.Add(Jondo.Unity.World.Maps.MapGeometry.PointToCell(ox + dx, oy + dy));
            sitios.Add(origen);
            var cerca = new List<(int Celda, int Lejos)>();
            for (int dx = -4; dx <= 4; dx++)
                for (int dy = -4; dy <= 4; dy++)
                {
                    int lejos = Math.Abs(dx) + Math.Abs(dy);
                    if (lejos == 0 || lejos > 4) continue;
                    int celda = Jondo.Unity.World.Maps.MapGeometry.PointToCell(ox + dx, oy + dy);
                    if (celda >= 0) cerca.Add((celda, lejos));
                }
            sitios.AddRange(cerca.OrderBy(c => c.Lejos).ThenBy(c => c.Celda).Select(c => c.Celda));

            var copias = new List<Fighter>();
            foreach (int celda in sitios.Distinct())
            {
                if (copias.Count >= faltan) break;
                if (!Libre(celda)) continue;
                var copia = new Fighter
                {
                    Id = combate.SiguienteIdDeInvocado(),
                    Name = quienLanza.Name,
                    CellId = celda,
                    Level = quienLanza.Level,
                    IsMonster = true,
                    MonsterId = quienLanza.MonsterId,
                    GradeIndex = quienLanza.GradeIndex,
                    MaxHP = quienLanza.MaxHP,
                    CurrentHP = Math.Max(1, quienLanza.CurrentHP),
                    SummonCost = 0,
                    JuegaTurno = false,
                    EsIlusion = true,
                    Look = quienLanza.Look,
                    LookBoneId = quienLanza.LookBoneId,
                };
                combate.Invocar(copia, quienLanza);
                quienLanza.Ilusiones.Add(copia.Id);
                copias.Add(copia);
            }

            return new Outcome
            {
                Sobre = quienLanza, Caster = quienLanza, Efecto = efecto,
                HechizoOrigen = hechizo, NivelOrigen = grado,
                CasillaDesde = origen, CasillaHasta = celdaApuntada,
                Ilusiones = copias,
            };
        }

        /// <summary>The zone shape that names its cells outright.</summary>
        private const int FormaDeCeldasFijas = ';';

        /// <summary>
        /// The cells an effect covers: the ones a ';' zone names, or its shape around the cell.
        /// </summary>
        /// <summary>
        /// The aimed cell and the <paramref name="size"/> cells past it, away from the caster, along
        /// the one of its four neighbours that best carries on the caster's way to it: where a
        /// summon on a line zone comes out (see the summons in Resolver).
        /// </summary>
        internal static List<int> BehindInItsMelee(int from, int aimed, int size)
        {
            var cells = new List<int> { aimed };
            var (ax, ay) = Jondo.Unity.World.Maps.MapGeometry.CellToPoint(from);
            var (bx, by) = Jondo.Unity.World.Maps.MapGeometry.CellToPoint(aimed);
            int dx = bx - ax, dy = by - ay;
            if (dx == 0 && dy == 0) return cells;
            var (stepX, stepY) = new[] { (1, 0), (0, -1), (-1, 0), (0, 1) }
                .OrderByDescending(d => d.Item1 * dx + d.Item2 * dy).First();
            for (int i = 1, x = bx, y = by; i <= size; i++)
            {
                x += stepX; y += stepY;
                int next = Jondo.Unity.World.Maps.MapGeometry.PointToCell(x, y);
                if (next < 0) break;
                cells.Add(next);
            }
            return cells;
        }

        /// <summary>The cells along the <paramref name="which"/>-th diagonal out of a cell, nearest first.</summary>
        internal static List<int> AlongItsDiagonal(int from, int which, int size)
        {
            var cells = new List<int>();
            var (stepX, stepY) = new[] { (1, 1), (-1, -1), (1, -1), (-1, 1) }[which % 4];
            var (x, y) = Jondo.Unity.World.Maps.MapGeometry.CellToPoint(from);
            for (int i = 1; i <= size; i++)
            {
                x += stepX; y += stepY;
                int next = Jondo.Unity.World.Maps.MapGeometry.PointToCell(x, y);
                if (next < 0) break;
                cells.Add(next);
            }
            return cells;
        }

        /// <param name="facing">
        /// The way the caster faces, for a relative zone cast on his own cell (-1 when unknown):
        /// see <see cref="Jondo.Unity.World.Maps.Zone.RelativeCells"/>.
        /// </param>
        internal static List<int> CasillasDelEfecto(SpellEffect efecto, int desde, int centro, int facing = -1)
            => efecto.Forma == FormaDeCeldasFijas && efecto.CeldasFijas.Count > 0
                ? new List<int>(efecto.CeldasFijas)
                : efecto.Forma == Jondo.Unity.World.Maps.Zone.Relative
                ? Jondo.Unity.World.Maps.Zone.RelativeCells(desde, centro, efecto.RelativeOffsets, efecto.RelativeWrittenFor, facing)
                : efecto.DireccionFija >= 0
                ? Jondo.Unity.World.Maps.Zone.Rayo(centro, efecto.DireccionFija, efecto.Tamano)
                : Jondo.Unity.World.Maps.Zone.Casillas(FormaDeLaZona(efecto), efecto.Tamano, desde, centro, efecto.TamanoMinimo,
                                                       efecto.ParaEnElObjetivo);

        /// <summary>
        /// The shape the zone is built with: a line with a forced direction runs every way from its
        /// centre (<see cref="SpellEffect.DireccionForzada"/>), the straight L as the four straight
        /// rays and the '/' as the four diagonal ones; every other shape as it is.
        /// </summary>
        private static int FormaDeLaZona(SpellEffect efecto)
            => !efecto.DireccionForzada ? efecto.Forma
             : efecto.Forma == Jondo.Unity.World.Maps.Zone.Linea ? Jondo.Unity.World.Maps.Zone.Aspa
             : efecto.Forma == Jondo.Unity.World.Maps.Zone.DiagonalLine ? Jondo.Unity.World.Maps.Zone.DiagonalCross
             : efecto.Forma;

        /// <summary>The three effects that bring a creature onto the board.</summary>
        private static readonly HashSet<int> Invocaciones = new HashSet<int> { 181, 1008, 1011 };

        /// <summary>"Activa una bomba". 36 spells carry it, and none of them worked before.</summary>
        /// <remarks>
        /// It is what the Rogue's Detonador is made of, and Estopín, Detonación, the three
        /// Explosión Tymadora, Tornado Tymador, Tormenta Tymadora, Polvo and Bombinmóvil. Without
        /// it a bomb sat on the board until something killed it, and dying is not exploding: per
        /// the client's own class sheet, "si se mata una bomba que no sea mediante un hechizo que
        /// active la explosión, normalmente morirá sin ocasionar daños ni retiradas".
        /// </remarks>
        public const int ActivarBomba = 1009;

        /// <summary>
        /// How far an explosion reaches, read from its own spell.
        /// </summary>
        /// <remarks>
        /// It is not a two written by hand: the Explosión Tymadora's effect 99 carries
        /// <c>zoneDescr{shape: 67, param1: 2}</c>, which is a circle of radius two, and the four explosions
        /// carry their own. If Ankama ever changes it, it changes by itself.
        /// </remarks>
        internal static int RadioDeLaExplosion(int hechizo, int grado)
        {
            int radio = 0;
            foreach (var efecto in SpellEffects.De(hechizo, grado))
            {
                if (efecto.Forma != Jondo.Unity.World.Maps.Zone.Circulo) continue;
                if (efecto.Tamano > radio) radio = efecto.Tamano;
            }
            return radio;
        }


        public static bool VaAlSuelo(int efecto) => AlSuelo.Contains(efecto);

        /// <summary>Whether this effect puts a summoned creature on the board.</summary>
        /// <remarks>
        /// The three ids read the same in the client -- "Invoca: #1", with the template in the
        /// die -- and the caller almost always wants all three. Checking only 181, which is what
        /// the cast preflight did, misses the Rogue's bombs and the Sadida's trees: those come
        /// through 1008.
        /// </remarks>
        public static bool EsInvocacion(int efecto) => Invocaciones.Contains(efecto);

        /// <summary>Fixed healing. The element's characteristic scales the roll; 49 is flat.</summary>
        private const int FixedHeal = EffectSupport.FireHeal;

        /// <summary>
        /// The five fixed heals, one per element.
        /// </summary>
        /// <remarks>
        /// 108 fire, 2998 water, 2999 air, 3000 earth, 3001 neutral. The four that were missing touch 31 class
        /// spells.
        ///
        /// Nothing new had to be written for them: the heal calculation was already written without being tied
        /// to the element -- it reads the effect's own effectElement and looks up with it the characteristic that
        /// scales it --, and whoever wrote it left the reason in a comment: «nailing 15 here is what makes the
        /// other five come out wrong the day they are implemented». The only thing tying it to fire was that the
        /// constant was a loose number instead of a set.
        /// </remarks>
        private static readonly HashSet<int> CurasFijas = new()
        {
            FixedHeal, 2998, 2999, 3000, 3001, CuraDelMejorElemento,
        };

        /// <summary>
        /// 3002, "#1 a #2 de curas del mejor elemento": the sixth fixed heal, whose element is
        /// the caster's best -- Escalpelo, Zarza Tranquilizadora, Socorrismo, Don Natural. The
        /// Aniripsa's class sheet says it in so many words: "puede curar en todos los elementos
        /// ... o incluso en su mejor elemento".
        /// </summary>
        private const int CuraDelMejorElemento = 3002;

        /// <summary>Is it one of the five fixed heals?</summary>
        private static bool EsCuraFija(int efecto) => CurasFijas.Contains(efecto);

        /// <summary>Whether an effect is one of the fixed heals, fire's (108) and its five siblings (2998 to 3002).</summary>
        internal static bool IsFixedHeal(int effect) => CurasFijas.Contains(effect);

        /// <summary>
        /// The points a fixed heal grows with: its element's characteristic, and for 3002 the
        /// caster's best element -- the heal branch's own reading, for the tactics to weigh it.
        /// </summary>
        internal static int FixedHealPoints(SpellEffect row, Fighter caster, int round)
        {
            int element = row.Element >= 0 ? row.Element : DatabaseManager.EffectElement(row.EffectId);
            if (row.EffectId == CuraDelMejorElemento || element == ElementoMejor) element = MejorElementoDe(caster, round);
            int characteristic = CharacteristicOfElement(element);
            return StatOf(caster, characteristic) + caster.Buffs.De(characteristic, round);
        }

        private const int HealsCharacteristic = 49;

        /// <summary>The fighter's own points for one of the four elemental characteristics.</summary>
        private static int StatOf(Fighter quien, int caracteristica) => caracteristica switch
        {
            10 => quien.Strength,
            13 => quien.Chance,
            14 => quien.Agility,
            15 => quien.Intelligence,
            _ => quien.Otra(caracteristica),
        };

        /// <summary>
        /// What his "+#1 % fuerza / agilidad / inteligencia / suerte" rows (2834 to 2841) add to an
        /// elemental characteristic: that share of his own points in it, not of what the fight's
        /// rows have added -- their characteristics are the 3.8 client's strength-, agility-,
        /// intelligence- and chanceInitialPercent (127, 126, 129, 128). The Amalgalma Artificial's
        /// 30 % (32946) and the 3.6 data's rows of them (39 of 2834 alone) were rows nothing read.
        /// </summary>
        internal static int PercentOfOwnPoints(Fighter quien, int caracteristica, int ronda)
        {
            int porCiento = caracteristica switch { 10 => 127, 13 => 128, 14 => 126, 15 => 129, _ => 0 };
            if (porCiento == 0 || quien == null) return 0;
            int share = quien.Buffs.De(porCiento, ronda);
            return share == 0 ? 0 : StatOf(quien, caracteristica) * share / 100;
        }

        /// <summary>
        /// Which characteristic scales an elemental effect, by the element the effect declares.
        /// </summary>
        /// <remarks>
        /// The same numbers <c>FightHandler.CaracteristicaDelElemento</c> uses for damage, keyed on
        /// the element id rather than on the enum, because that is what <c>SpellEffect.Element</c>
        /// carries -- straight out of the spell's own <c>effectElement</c>, in the numbering of
        /// <c>Effects.ElementId</c>: 0 neutral, 1 earth, 2 fire, 3 water, 4 air, 5 best.
        ///
        /// Written as a lookup rather than a 15 on the grounds that the 15 is only correct by
        /// accident: it is right for the one heal that is implemented, fire, and wrong for the
        /// five that are not. Best-element (5) is never asked here: the heal branch turns it into
        /// the caster's best element first (3002).
        /// </remarks>
        internal static int CharacteristicOfElement(int element) => element switch
        {
            1 => 10,   // tierra, fuerza
            2 => 15,   // fuego, inteligencia
            3 => 13,   // agua, suerte
            4 => 14,   // aire, agilidad
            _ => 10,   // neutral
        };

        /// <summary>
        /// A fighter's BEST element: the one whose characteristic he has highest.
        /// </summary>
        /// <remarks>
        /// The client's catalogue numbers this case -- Effects.ElementId's 5 is «best» -- and there is also a
        /// whole effect for it, 2822 «N damage of the best element», which twenty class spells carry: Llamilla,
        /// Bilbipo, Apetito de Cocobur.
        ///
        /// The characteristic is looked at WITH THE BUFFS ON, not the sheet's: a spell that raises your agility
        /// can change which is your best element halfway through a fight, and that is exactly what it is cast
        /// for.
        ///
        /// A tie is broken as the 3.6 client breaks it (gvq.bmcb): the elements are walked in the order
        /// earth, fire, water, air; a tie on the characteristic goes to the highest damage of that element
        /// (88 to 91), buffs on as well, and a tie on both to the first of the order.
        /// </remarks>
        internal static int MejorElementoDe(Fighter quien, int ronda)
        {
            int mejor = 1, cuanto = int.MinValue, suDano = int.MinValue;

            foreach (int elemento in new[] { 1, 2, 3, 4 })
            {
                int tiene = PointsOfElement(quien, elemento, ronda);
                int dano = DamageOfElement(quien, elemento, ronda);
                if (tiene > cuanto || (tiene == cuanto && dano > suDano))
                {
                    cuanto = tiene; suDano = dano; mejor = elemento;
                }
            }

            return mejor;
        }

        /// <summary>
        /// A fighter's points in the characteristic an element hits with, buffs included:
        /// strength for neutral and earth, intelligence fire, chance water, agility air.
        /// </summary>
        internal static int PointsOfElement(Fighter quien, int element, int ronda)
        {
            int car = CharacteristicOfElement(element);
            return StatOf(quien, car) + quien.Buffs.De(car, ronda) + PercentOfOwnPoints(quien, car, ronda);
        }

        /// <summary>
        /// A fighter's fixed damage of an element (88 earth, 89 fire, 90 water, 91 air, 92 neutral),
        /// buffs included.
        /// </summary>
        internal static int DamageOfElement(Fighter quien, int element, int ronda)
        {
            var (car, sheet) = element switch
            {
                1 => (88, quien.EarthDamage),
                2 => (89, quien.FireDamage),
                3 => (90, quien.WaterDamage),
                4 => (91, quien.AirDamage),
                _ => (92, quien.NeutralDamage),
            };
            return sheet + quien.Buffs.De(car, ronda);
        }

        /// <summary>
        /// The element of the caster's lowest characteristic; a tie goes to the lowest damage of that
        /// element, then to the first of earth, fire, water, air (the 3.6 client's gvq.bmcc).
        /// </summary>
        internal static int PeorElementoDe(Fighter quien, int ronda)
        {
            int peor = 1, cuanto = int.MaxValue, suDano = int.MaxValue;

            foreach (int elemento in new[] { 1, 2, 3, 4 })
            {
                int tiene = PointsOfElement(quien, elemento, ronda);
                int dano = DamageOfElement(quien, elemento, ronda);
                if (tiene < cuanto || (tiene == cuanto && dano < suDano))
                {
                    cuanto = tiene; suDano = dano; peor = elemento;
                }
            }

            return peor;
        }

        /// <summary>Effect 1159, received healing as a percentage multiplier.</summary>
        private const int ReceivedHealingPercent = 1159;

        /// <summary>
        /// Applies the fixed-heal formula after the shared effect roll and zone falloff.
        /// </summary>
        /// <remarks>
        /// <b>The shape of this formula is an inference and is written down as one.</b> Power and
        /// damage bonuses not participating, the flat heals landing after the multiply rather than
        /// before it, and the received-healing multiplier going last: none of the three is measured.
        /// There is no capture of a fixed heal anywhere in this repository -- the only healing
        /// capture is the Ocra's percentage beacon, which takes a different path entirely.
        ///
        /// It follows the damage formula next door, which IS measured, and that is the whole of the
        /// argument for it. What would settle it: a capture of a character with known Intelligence
        /// and known "Curas" casting a 108 spell, twice, with the flat bonus changed in between.
        /// </remarks>
        internal static int CalculateFixedHeal(int baseHeal, int intelligence, int flatHeals,
                                               int receivedMultiplier = 100)
        {
            if (baseHeal <= 0 || receivedMultiplier <= 0) return 0;

            long scaled = (long)baseHeal * Math.Max(0L, 100L + intelligence) / 100L + flatHeals;
            if (scaled <= 0) return 0;

            double received = scaled * (receivedMultiplier / 100.0);
            if (received >= int.MaxValue) return int.MaxValue;
            return Math.Max(0, (int)Math.Round(received));
        }

        /// <summary>"Heal: #1% of maximum HP". The die is the percentage.</summary>
        private const int CuraPorcentual = EffectSupport.HealPercent;

        /// <summary>
        /// The effects that STEAL life: they hit and heal the caster for half.
        ///
        /// They come from the client's catalogue, as it describes them: 91 is «water steal», 92 earth, 93 air,
        /// 94 fire, 95 neutral and 82 the fixed neutral. 2828 and 2890 are «best element steal» and «worst»,
        /// which choose the element on the fly but steal all the same.
        ///
        /// Not to be confused with 96 to 100, which are the same element's damage and heal nothing. A single
        /// number of difference and the behaviour is another.
        /// </summary>
        private static readonly HashSet<int> RobosDeVida = new HashSet<int>
        {
            82, 91, 92, 93, 94, 95, RoboDelMejorElemento, RoboDelPeorElemento
        };

        public static bool EsRoboDeVida(int efecto) => RobosDeVida.Contains(efecto);

        /// <summary>«Kills the target», the client catalogue's 141.</summary>
        /// <remarks>
        /// Doom de Masas (3450) carries it, which is an administration spell: one AP, range zero, area, and an
        /// effect 120 behind it that gives back the AP spent. Until now 141 fell into the «I do not know how to
        /// apply it but I announce it» branch, which drew it on the buff panel and killed nobody.
        /// </remarks>
        internal const int MataAlObjetivo = 141;

        /// <summary>"Sin efecto adicional": the sheet's marker for a grade that does nothing more.</summary>
        internal const int SinEfectoAdicional = 666;

        /// <summary>The two characteristic numbers of the points.</summary>
        private const int PuntosDeAccion = 1;
        private const int PuntosDeMovimiento = 23;

        /// <summary>How many chained spells are allowed before suspecting a loop.</summary>
        /// <remarks>
        /// Eight: the Turbine's evolution to III is the sixth link (13874, 30136-1, 30136-3,
        /// 13852-3, 13852-4, 13852-1), and its sending the other turret at III back to II
        /// (13851-4, 13851-1, and its 792 13852-2) the next three. Cut at six, two turrets stood at
        /// Evolución III, which the game never allows.
        /// Ten: a Mandragon of the Archivos de la Corteza whose Syncrise hits changes form ten links
        /// from his turn start (33429-1, 33429-3, 33423-1, 33577-1, the scene's 33577-2, 33423-2,
        /// 33423-6, 33409-1, the form spell 33418-33421, and 33651-33654, which puts the new form).
        /// Cut at eight, it took his form off and never put the next one on; and the Historiadora's
        /// second form pick at her turn start (33645-1 casting itself again «on c,e7404») was cut the
        /// same way, after her form was gone.
        /// </remarks>
        private const int HondoMaximo = 10;

        /// <summary>
        /// Whether a row passes its own spell on from fighter to fighter and its data end the chain:
        /// the same grade leaves a state on each one it reaches and the row's mask passes over whoever
        /// carries it. Such a chain is as long as the fighters are many, so its links do not count
        /// against <see cref="HondoMaximo"/>: the arrow of «Le destin de Kalisthe» (7267 grade 2,
        /// states 341) runs a row of at least twelve elementals, and cut at eight it never got there.
        /// </summary>
        internal static bool PassesItselfOn(int spell, int grade, SpellEffect row)
        {
            if (row.DiceNum != spell || Math.Max(1, row.DiceSide) != grade || row.Delay > 0) return false;
            foreach (var part in (row.TargetMask ?? "").Split(','))
            {
                if (part.Length > 1 && part[0] == 'e' && int.TryParse(part.Substring(1), out int state)
                    && SpellEffects.De(spell, grade).Any(r => r.EffectId == Jondo.Unity.World.Combat.EffectSupport.AddState
                                                              && r.Value == state))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// The kills of one row, from the cell it was aimed at outwards: they matter when the row takes
        /// the last of both sides. The curse of Crâ (7205 grade 4, 141 on «a,A,E479,E480,E481,E482»)
        /// strikes down every bearer of the four states of its rows, and the player who fired them bears
        /// them too; taken first, the fight the guide says is won then was lost. The order is INFERRED:
        /// the zone opens from its centre, which is the curse's own cell.
        /// </summary>
        internal static void KillsFromTheCentre(List<Outcome> outcomes)
        {
            for (int from = 0; from < outcomes.Count; from++)
            {
                if (!outcomes[from].Fulmina) continue;
                int to = from + 1;
                while (to < outcomes.Count && outcomes[to].Fulmina && outcomes[to].Efecto == outcomes[from].Efecto
                       && outcomes[to].CeldaDelLanzamiento == outcomes[from].CeldaDelLanzamiento) to++;
                int centre = outcomes[from].CeldaDelLanzamiento;
                if (to - from > 1 && centre >= 0)
                {
                    var kills = outcomes.GetRange(from, to - from)
                                        .OrderBy(o => Jondo.Unity.World.Maps.MapGeometry.Distance(centre, o.Sobre.CellId)).ToList();
                    for (int i = 0; i < kills.Count; i++) outcomes[from + i] = kills[i];
                }
                from = to - 1;
            }
        }

        /// <summary>How deep the child of a row is: one more, but for a new link of a chain that ends itself.</summary>
        private static int NextDepth(FightInstance combat, int spell, int grade, SpellEffect row, Fighter target, int depth)
            => target != null && PassesItselfOn(spell, grade, row) && combat.ReachedByTheChain.Add((spell, grade, target.Id))
                ? Math.Max(1, depth)
                : depth + 1;

        /// <summary>The "right now" trigger.</summary>
        public const string AlLanzar = "I";
        public const string AlEmpezarElTurno = "TB";
        /// <summary>The turn has begun, behind everything its start sets off: a belaura goes back to its size.</summary>
        public const string AfterTheTurnBegan = "ATB";
        public const string AlAcabarElTurno = "TE";
        public const string CuandoMePegan = "DBE";

        /// <summary>
        /// When the bearer is hurt by somebody standing next to him (DM, "cuerpo a cuerpo")
        /// or by somebody further away (DR), whichever side he is on. Remisión is written on
        /// the pair: its push and its state go under DM, its "-N% de daños recibidos" on a
        /// bomb under DR. The blow's dealer is at hand as the fight's TriggeringAttacker.
        /// </summary>
        public const string CuandoMePeganDeCerca = "DM";
        public const string CuandoMePeganDeLejos = "DR";

        /// <summary>
        /// When the bearer dies. Read off Polvo: "haciendo que explote si es destruida" is its
        /// 1009 "Activa una bomba" and its two 792 under trigger X, and nothing else in the spell
        /// speaks of the bomb's death. The Tymobot's own passive casts 20683 under X too.
        /// </summary>
        public const string AlMorir = "X";

        /// <summary>
        /// When the bearer stops being invisible (IOFF): its row ran out, a dispel or a reveal took
        /// it, or he dealt direct damage. The Sram's passive, La Sombra de Sram (21978), casts
        /// 21979 under it -- the class sheet's "cuando el sram pierde su invisibilidad ... gana un
        /// bonus de golpe crítico durante 1 turno" -- and nothing else in the data waits on it.
        /// </summary>
        public const string AlVolverseVisible = "IOFF";

        /// <summary>
        /// When one WALKS, per cell. It is the trigger of the Cra's Centinela, which gives range and ranged damage
        /// in exchange for standing still: each step takes one range and two per cent of damage.
        ///
        /// Measured in its capture: eleven moves, eleven drops, no exception.
        /// </summary>
        public const string AlAndar = "CCMPARR";

        // The triggers the monsters' spells wait on, named by the census of their 12,546 spells
        // (scratch/census/monster_triggers.tsv). The damage ones are read off the rows that use
        // them: Moon's four totems wait on DE, DF, DW and DA, one element each; Hell Mina's
        // "Cólera" spells on CDE, CDF, CDW and CDA, one per element her players deal. What the
        // others mean is read off their names and their spells, and said so where it is a guess.

        /// <summary>The bearer takes damage, from anybody, of any element.</summary>
        public const string AlRecibirDano = "D";

        /// <summary>
        /// The bearer takes the damage of a SPELL -- a blow that is not a weapon's. Read off
        /// Dispersión, the Xelor's cómplice, which "devuelve una parte de los daños de hechizo
        /// que sufre" through a 792 under "DS|XDS"; in its capture the chain goes off after the
        /// Xelor's 13254 lands on it. XDS is not read.
        /// </summary>
        public const string AlRecibirDanoDeHechizo = "DS";

        /// <summary>The bearer takes damage from somebody of his own side.</summary>
        public const string DanoDeAliado = "DBA";

        /// <summary>The bearer takes damage in melee: the same melee the reduction rows read it as.</summary>
        public const string DanoCuerpoACuerpo = "DCAC";

        /// <summary>The bearer takes damage of one element: DN, DE, DF, DW, DA.</summary>
        public static string DanoDeElemento(int elemento) => elemento switch
        {
            1 => "DE",
            2 => "DF",
            3 => "DW",
            4 => "DA",
            _ => "DN",
        };

        /// <summary>The bearer DEALS damage of one element: CDN, CDE, CDF, CDW, CDA.</summary>
        public static string CausaDanoDeElemento(int elemento) => "C" + DanoDeElemento(elemento);

        /// <summary>The bearer deals damage in melee.</summary>
        public const string CausaDanoDeCerca = "CDM";

        /// <summary>
        /// The bearer dealt a blow from further than next door: Clarividencia de Mériana's spell
        /// (31858) waits on it next to the elements' and the melee one, and it never went off.
        /// </summary>
        public const string CausaDanoDeLejos = "CDR";

        /// <summary>The bearer is healed (H); the bearer heals somebody (CH).</summary>
        public const string AlSerCurado = "H";
        public const string AlCurar = "CH";

        /// <summary>
        /// The bearer's life points changed by something that is no blow: a heal, a life steal,
        /// life given or paid. Corruption's count (21042, 792 of 21090) waits on it and on nothing
        /// else, and the guide has it go up by healing: «Se soigner trois fois en étant en mêlée
        /// avec lui», life steal included.
        /// </summary>
        public const string LifePointsChanged = "LPU";

        /// <summary>A state goes on the bearer (EON&lt;n&gt;) or comes off him (EOFF&lt;n&gt;).</summary>
        public static string AlPonerseElEstado(int estado) => "EON" + estado;
        public static string AlQuitarseElEstado(int estado) => "EOFF" + estado;

        /// <summary>
        /// A state comes into force on the bearer (EACT&lt;n&gt;): set off with EON, as nothing here
        /// puts a state on without it being in force. 30 rows of the client wait on it, Osavora's
        /// season reactions on 6157 among them.
        /// </summary>
        public static string AlActivarseElEstado(int estado) => "EACT" + estado;

        /// <summary>The bearer is pushed or pulled (P), teleported (TP), or moved at all by an effect (M).</summary>
        public const string AlSerEmpujado = "P";
        public const string AlSerTeletransportado = "TP";
        public const string AlSerMovido = "M";

        /// <summary>
        /// The bearer takes the damage of a collision: his own push into something (PD), or
        /// somebody pushed into him (PPD). Klim's Galuchat waits on PPD on himself ("c"), and the
        /// guide lifts his invulnerability by pushing an entity into him.
        /// </summary>
        public const string AlChocarEmpujado = "PD";
        public const string AlChocarleUnEmpujado = "PPD";

        /// <summary>
        /// The bearer, pushed, crashes into another fighter (PMD): the PUSHED one's trigger, not the
        /// wall's. Obsidiantre's Obligación (673) arms its two 792 under PMD on his enemies ("A") and
        /// on his other allies ("g") over the whole board, never on him; their children are cast by
        /// the one pushed around himself -- 676's "952 on A,F2924, X1" is the Obsidiantre next to
        /// him, 672 heals the allies next to the monster pushed. Fired on the one pushed into, as it
        /// used to be, it went off on the boss, who carries neither, and nothing ever happened.
        /// Percusión's "+50% incurable damage under PMD on A" is armed the same way on the one its
        /// push then sends off. Whether a crash into a wall sets it off too is not read: the guide
        /// only pushes somebody into the boss.
        /// </summary>
        public const string CrashedIntoAFighter = "PMD";

        /// <summary>The bearer loses AP (APA) or MP (MPA) to an enemy.</summary>
        public const string AlPerderPA = "APA";
        public const string AlPerderPM = "MPA";

        // The triggers the class spells wait on and the fight did not fire, read off the class
        // sheets that describe them. Each is the reading of those words; none is in a capture.

        /// <summary>
        /// Per MP the bearer uses (CMPARR), like CCMPARR: Palabra Maliciosa "retira potencia al
        /// objetivo por cada PM que utiliza"; El Sol maximises "en una entidad si esta utiliza
        /// sus PM".
        /// </summary>
        public const string AlUsarUnPM = "CMPARR";

        /// <summary>The bearer is dispelled (DIS): Barricada "aumenta sus PM si es ... desembrujado".</summary>
        public const string AlSerDesembrujado = "DIS";

        /// <summary>
        /// The bearer summons (CI), with the new summon as the one who set it off -- the "u" of the
        /// masks. Pacto Bestial sacrifices "todas sus invocaciones osamodas presentes y futuras";
        /// Caja de Herramientas makes "todas las invocaciones del aliado objetivo" pacifist.
        /// </summary>
        public const string AlInvocar = "CI";

        /// <summary>The bearer takes a trap's blow (DT): Concentración de Chakra, Toxinas.</summary>
        public const string AlSufrirDanoDeTrampa = "DT";

        /// <summary>The bearer lands a critical hit (CC): Buena Estrella, Destino de Zurcarák.</summary>
        public const string AlGolpeCritico = "CC";

        /// <summary>The bearer is moved by a pull (MA): Imantación, Cruce -- "si las bombas son desplazadas".</summary>
        public const string AlSerAtraido = "MA";

        /// <summary>The bearer is moved by a swap (MS): Impostura, and the Xelor's "MS|TP".</summary>
        public const string AlSerIntercambiado = "MS";

        /// <summary>
        /// The bearer moves somebody else (PO) or deals push damage (CPD): Osadía goes off "si el
        /// objetivo atrae, repele, intercambia posición o inflige daños de empuje".
        /// </summary>
        public const string AlDesplazarAOtro = "PO";
        public const string CausaDanoDeEmpuje = "CPD";

        /// <summary>The bearer loses range to somebody (R): Desprendimiento.</summary>
        public const string AlPerderAlcance = "R";

        /// <summary>
        /// The bearer makes somebody lose AP (CAPAS) or MP (CMPAS): the C of the one who causes
        /// it, as in CH and CDM, on the AP/MP loss of APA/MPA. Pampandulo "retira PA ... los PA
        /// que se retiren se distribuyen a ... los aliados" hooks 25182 on its caster, whose one
        /// row gives AP under CAPAS, before its 1079; Zarzas Agresivas hooks "+1 PM on C" under
        /// CMPAS before its 1080, "da 1 PM al lanzador por enemigo alcanzado". So it goes off
        /// for a removal that lands, a steal's included, once per fighter who lost points. That
        /// the S asks for the points to land (CAPA and CMPA, without it, are only on monster
        /// spells) is an inference.
        /// </summary>
        public const string AlQuitarPA = "CAPAS";
        public const string AlQuitarPM = "CMPAS";

        /// <summary>
        /// The bearer kills another entity (K): the Zurcarák's Emperatriz and Emperador "aumenta
        /// los PM / los PA de una entidad si esta acaba con otra entidad", Pesadilla de Rakooper
        /// "cada vez que un atacante mata a una entidad". On the one whose blow took the last
        /// life, once per death. The reading of those sheets; no capture fires it.
        /// </summary>
        public const string AlMatar = "K";

        /// <summary>
        /// The bearer puts a shield on somebody (CS): El Crupier "aumenta los PM de una entidad si
        /// esta aplica un escudo", Sueño de Rakooper "cuando un defensor aplica un escudo", Amor de
        /// Helsefina "cuando el portador aplica escudo". On the caster of the shield row, once per
        /// cast. The reading of those sheets; no capture fires it.
        /// </summary>
        public const string AlPonerEscudo = "CS";

        /// <summary>
        /// The bearer goes through a portal (PT): Coalición "cura al objetivo cuando atraviesa un
        /// portal", and the Osamodas' Lazo Espiritual goes when he does (M|TP|...|PT). Fired on
        /// whoever crossed, walking in or by a Teleportal.
        /// </summary>
        public const string AlCruzarUnPortal = "PT";

        /// <summary>
        /// An entity goes through a portal of the bearer's (CPT): Ayuda Mutua "aplica efectos
        /// cuando una entidad atraviesa un portal", on its Selatrop. The C of the one it comes from,
        /// as in CH and CAPAS: fired on the owner of the portal crossed. INFERRED that it is the
        /// owner's portals and not anybody's: the sheet does not say whose.
        /// </summary>
        public const string AlCruzarseSuPortal = "CPT";

        /// <summary>
        /// The bearer casts a spell through a portal (PST): the Selatrop's passive hooks its grade 2
        /// on him so -- "+2% daños y curas finales", ten times -- and in the captures it goes off
        /// after every projected cast: "pegar a traves de diferentes portales", frames 21, 74, 96,
        /// 130, 212 and 233; after the spell's own effects in Extinción's, frame 13.
        /// </summary>
        public const string AlProyectarPorUnPortal = "PST";

        /// <summary>
        /// The bearer takes a blow cast through the portals (PDT): only Qilby's islet glyphs carry
        /// it (32144, grades 1-4), «damage through a portal removes that islet's blue glyph».
        /// </summary>
        public const string AlSufrirDanoPorUnPortal = "PDT";

        /// <summary>The trap of the glyph family, for the fight to tell a trap's blow.</summary>
        public const int ColocaUnaTrampa = Trampa;

        /// <summary>«Retira los embrujos», for the fight to tell a dispel.</summary>
        public const int Desembrujo = Desembrujar;

        /// <summary>
        /// Resolves a whole spell and returns what has to be done, in order.
        ///
        /// <paramref name="disparador"/> filters: on casting the "I" ones are asked for, at the start of the turn
        /// the "TB" ones, and so on. Effects with another trigger stay still until their time comes.
        /// </summary>
        /// <param name="efectosSorteados">
        /// The cast's own draw of the random rows, when the blows of the same cast were dealt
        /// from it: without one, the rows are drawn here.
        /// </param>
        /// <param name="rondaDelEnganche">
        /// For a trigger fired off a hooked spell, the round the hook was put in: a hooked row
        /// with a delay does not go off before that round plus its delay. Negative at a cast.
        /// </param>
        /// <param name="delayHoldsBackOnly">
        /// The delay only held the trigger back: gone off, the row does what it does at once,
        /// for a class spell too. An attitude given during the fight (a summon's own spell).
        /// </param>
        public static List<Outcome> Resolver(FightInstance combate, Fighter quienLanza,
                                                  int hechizo, int grado, Fighter objetivo,
                                                  string disparador, int ronda, int hondo = 0,
                                                  int celdaApuntada = -1, bool critico = false,
                                                  int nearestChainBudget = -1,
                                                  Fighter animationCaster = null,
                                                  HashSet<long> bombasYaEstalladas = null,
                                                  IReadOnlyList<SpellEffect> efectosSorteados = null,
                                                  int rondaDelEnganche = -1,
                                                  bool armar = true, bool soloAlObjetivo = false,
                                                  bool delayHoldsBackOnly = false,
                                                  bool orderedForgelance = false)
        {
            if (hondo > HondoMaximo) return new List<Outcome>();
            if (!armar) combate.SinArmar++;
            int spellOutside = _spellOfTheRows, gradeOutside = _gradeOfTheRows;
            _spellOfTheRows = hechizo;
            _gradeOfTheRows = grado;
            var raizDeFuera = combate.RootCaster;
            int hechizoRaizDeFuera = combate.CastRootSpell, filasDeFuera = combate.CastRowsAfter;
            var struckDownOutside = combate.StruckDownThisCast;
            var newbornsOutside = combate.NewbornsOutOfReach;
            // The cast's own rows do not pick its newborns; its sub-casts do (Piojoporojo's 6278
            // grade 2 hands each flea its state by template).
            combate.NewbornsOutOfReach = hondo == 0 && combate.BornOfTheCast is { } born
                                         && born.Caster == quienLanza?.Id && born.Spell == hechizo
                                         && born.Grade == grado
                ? born.Ids
                : null;
            if (hondo == 0)
            {
                combate.StruckDownThisCast = new HashSet<long>();
                combate.RootCaster = quienLanza;
                combate.CastRootSpell = hechizo;
                combate.CastRowsAfter = combate.UltimoEmbrujo;
            }
            try
            {
            if (nearestChainBudget < 0)
                nearestChainBudget = Todos(combate).Count(fighter => fighter != null && fighter.IsAlive);
            // A spell only the server has, which the client's rows call by its number (OsavoraFights).
            efectosSorteados ??= OsavoraFights.ServerRows(combate, hechizo, quienLanza);
            return ResolveEffects(combate, quienLanza, hechizo, grado, objetivo, disparador, ronda,
                                  efectosSorteados ?? EfectosDeLaTirada(hechizo, grado, critico), hondo,
                                  celdaApuntada, critical: critico,
                                  nearestChainBudget: nearestChainBudget,
                                  animationCaster: animationCaster,
                                  bombasYaEstalladas: bombasYaEstalladas,
                                  yaSorteado: efectosSorteados != null,
                                  rondaDelEnganche: rondaDelEnganche,
                                  soloAlObjetivo: soloAlObjetivo,
                                  delayHoldsBackOnly: delayHoldsBackOnly,
                                  orderedForgelance: orderedForgelance);
            }
            finally
            {
                _spellOfTheRows = spellOutside;
                _gradeOfTheRows = gradeOutside;
                if (!armar) combate.SinArmar--;
                // Cast: from now on its triggered rows can answer for an attitude (see
                // Buffs.GradosLanzados). After its rows, so a 406 of its own clears the older
                // grades' marks and not this one's.
                if (string.Equals(disparador, AlLanzar, StringComparison.OrdinalIgnoreCase))
                    quienLanza?.Buffs.GradosLanzados.Add((hechizo, grado));
                combate.RootCaster = raizDeFuera;
                combate.CastRootSpell = hechizoRaizDeFuera;
                combate.CastRowsAfter = filasDeFuera;
                combate.StruckDownThisCast = struckDownOutside;
                combate.NewbornsOutOfReach = newbornsOutside;
            }
        }

        // The Crocuzko moon phases are a single rotating state, not independent buffs.
        // Both phase spells contain eight alternatives. Select the alternative against the
        // phase at cast entry, before ordered runs or EON hooks can change it.
        private static bool IsLunarCycle(int spell, int grade) => grade == 1 && (spell == 13953 || spell == 14056);
        private static bool IsLunarPhaseRow(SpellEffect row) => row.EffectId == PonerEstado && row.Value >= 1199 && row.Value <= 1206;

        internal static IReadOnlyList<SpellEffect> SelectLunarPhaseRows(Fighter caster, int spell, int grade, IReadOnlyList<SpellEffect> rows)
        {
            if (!IsLunarCycle(spell, grade) || caster == null || rows.Count(IsLunarPhaseRow) < 2) return rows;
            int current = caster.Buffs.Estados.Where(state => state >= 1199 && state <= 1206).DefaultIfEmpty(1206).Max();
            int next = current == 1206 ? 1199 : current + 1;
            return rows.Where(row => !IsLunarPhaseRow(row) || row.Value == next).ToArray();
        }

        /// <summary>
        /// Runs the real effect pipeline over an explicit list. Tests inject catalogue-shaped
        /// effects here so they exercise targeting, shared rolls, delays and HP mutation without
        /// replacing the production database.
        /// </summary>
        /// <remarks>
        /// The signature is English and the body is Spanish, and that is the house rule rather than
        /// an oversight: this is <c>Resolver</c>, which has been here a long time, given an English
        /// name and one new parameter so a test can inject the roll. The rule for a legacy file is
        /// to write what you ADD in English and leave the surrounding prose alone -- a wholesale
        /// translation makes a large diff that hides the small change inside it. So the new
        /// parameter, the new comment about the shared heal roll, and nothing else.
        /// </remarks>
        internal static List<Outcome> ResolveEffects(
            FightInstance combat, Fighter caster, int spell, int grade, Fighter target,
            string trigger, int round, IReadOnlyList<SpellEffect> effects, int depth = 0,
            int aimedCell = -1, Func<SpellEffect, int> rollEffect = null,
            bool critical = false, int nearestChainBudget = -1,
            Fighter animationCaster = null,
            HashSet<long> bombasYaEstalladas = null,
            bool yaSorteado = false, int rondaDelEnganche = -1, bool soloAlObjetivo = false,
            bool delayHoldsBackOnly = false, bool orderedForgelance = false)
        {
            var fuera = new List<Outcome>();
            bombasYaEstalladas ??= new HashSet<long>();
            if (depth > HondoMaximo) return fuera;
            if (spell == 5502 && grade == 2 && caster.MonsterId == 3970 && trigger == AlLanzar)
            {
                // The Time Bird counts the party once. Resolving both masks
                // per fighter can arm the timer AND wipe a full party when
                // the first branch clears state 6376 before the second runs.
                int party = combat.Azul.Count(f => f.IsAlive && !f.EsInvocado && (f.Id > 0 || f.IsCompanion));
                return Resolver(combat, caster, spell, party == 4 ? 3 : 4, caster,
                    AlLanzar, round, depth + 1, caster.CellId);
            }
            if (combat.ArenaMapId == 195303938 && spell == 11655 && caster.MonsterId == 5388
                && trigger == AlLanzar && combat.Azul.FirstOrDefault(f => f.Id > 0 && f.IsAlive) is { } player)
            {
                // The marker on the turn's starting cell can expire before the
                // dragon checks it. Apply the same penalty as a dark projection.
                if (!caster.Buffs.TieneEstado(873) && HeirTrial.MissedMove(player, round))
                    fuera.AddRange(Resolver(combat, caster, 11760, 1, caster, AlLanzar, round, depth + 1, caster.CellId));
                // A white cell on the central pattern pulls all four counters
                // towards their pillars. A projection charges just its own.
                bool all = HeirTrial.Recharges(player, round);
                var projected = HeirTrial.Projected(combat, player, round);
                foreach (var pillar in combat.Todos.Where(f => f.IsAlive))
                {
                    int pull = HeirTrial.RechargeSpell(pillar.MonsterId);
                    if (pull == 0) continue;
                    for (int n = projected.Count(p => HeirTrial.Tall(p) == pillar.MonsterId) + (all ? 1 : 0); n > 0; n--)
                        fuera.AddRange(Resolver(combat, pillar, pull, 1, pillar, AlLanzar, round, depth + 1, pillar.CellId));
                }
            }
            // The projection has been read where the turn ended (HeirTrial.Projected).
            if (combat.ArenaMapId == 195303938 && spell == 11742)
                effects = effects.Where(row => !HeirTrial.IsProjection(row)).ToArray();
            // These L1 jumps have a direction flag but no heading. The two colour
            // bands on each track supply it. Let the usual 873 check in 11655
            // decide who advances, including the penalty for a missed move.
            if (combat.ArenaMapId == 195303938 && trigger == AlLanzar &&
                ((spell == 11621 && caster.MonsterId == 5388) || (spell == 11622 && caster.MonsterId == 5519)))
            {
                var egg = combat.Todos.FirstOrDefault(x => x.IsAlive && x.MonsterId == 5637);
                if (egg == null) return fuera;
                int next = HeirTrial.Next(caster.MonsterId, caster.CellId);
                if (next == egg.CellId)
                {
                    // The last step reaches the occupied pedestal. Its own behaviour
                    // spell 11796 responds to states 868 and 869.
                    return Resolver(combat, caster, spell == 11621 ? 11787 : 11809, 1, egg,
                        AlLanzar, round, depth + 1, egg.CellId);
                }
                var jump = effects.FirstOrDefault(e => e.EffectId == Teletransportar);
                if (next >= 0 && jump != null &&
                    Aplicar(combat, caster, caster, spell, grade, jump, round, next) is { } move)
                    fuera.Add(move);
                return fuera;
            }
            effects = SelectLunarPhaseRows(caster, spell, grade, effects);

            // Forgelance captures announce the child at its aimed cell, even if that cell is empty.
            // A per-victim damage announcement loses that cell and incorrectly adds the manual-cast f8.
            if (depth > 0 && ForgelanceCombat.IsActor(combat, caster))
                fuera.Add(new Outcome
                {
                    ForgelanceCast = true, Caster = caster, Sobre = target,
                    HechizoOrigen = spell, NivelOrigen = grade, CeldaDelLanzamiento = aimedCell,
                    Efecto = new SpellEffect { Triggers = AlLanzar },
                });

            // The telefrags this spell makes are its own: a child spell's T reads the child's.
            var telefragsDeFuera = combat.Telefrags;
            combat.Telefrags = new Dictionary<long, long>();
            // But a pair swapped in this cast is not swapped back by one of its sub-casts.
            var swapsDeFuera = combat.SwapsOfTheCast;
            if (depth == 0) combat.SwapsOfTheCast = new HashSet<(long, long)>();
            var reachedDeFuera = combat.ReachedByTheChain;
            if (depth == 0) combat.ReachedByTheChain = new HashSet<(int, int, long)>();
            var fallidosDeFuera = combat.TeleportsFallidos;
            combat.TeleportsFallidos = new HashSet<long>();

            // Whom the caster carries as the spell begins, for the K of its rows after a throw.
            var cargadoDeFuera = combat.CarriedAtCast;
            // A part of a cast resolved after its throw still names the one it threw.
            bool thrownByThisCast = depth == 0 && caster.Carrying == 0
                                    && cargadoDeFuera.Caster == caster.Id && cargadoDeFuera.Carried != 0;
            if (!thrownByThisCast) combat.CarriedAtCast = (caster.Id, caster.Carrying);

            // A monster spell's triggered rows are armed at its cast; a player's keep their hooks.
            // An attitude answering a trigger arms none of its own -- they stand already -- but
            // what it casts arms its rows still: the Protozorreur's Infection sets off 4971 on
            // him, and its "792 4970 on TE" is what lifts the count to his death at the first
            // turn he ends out of the state. Left unarmed, the count ran out however he fought.
            bool armaSusFilas = (combat.SinArmar == 0 || depth > 0 && !caster.Buffs.Actitudes.Contains(spell))
                                && !PlayerSpells.Contains(spell)
                                && string.Equals(trigger, AlLanzar, StringComparison.OrdinalIgnoreCase);
            if (nearestChainBudget < 0)
                nearestChainBudget = Todos(combat).Count(fighter => fighter != null && fighter.IsAlive);

            // WHERE EVERYBODY STANDS AS THE SPELL LANDS, judged once for all its rows. The
            // real server picks the targets of every row before it moves anybody: in the
            // Fricción capture the pull carries the enemy from 202 to 216 and the state that
            // follows it still lands on him, cast at 202. Read live, the row after a pull
            // found the cell empty and the state went nowhere, and with it the hook that
            // makes the spell keep pulling.
            var celdasAlEmpezar = new Dictionary<Fighter, int>();
            // A cast's own rows go back further, to where everybody stood as it LANDED, before
            // its blows: a blow can set off a hook that moves the one it hit, and the rest of the
            // spell still reaches him. Shock's blow sets off Resonancia, whose Teleportal takes -1
            // from 425 to 526, and Shock's pull, aimed around 411, moves him still, from 526 to
            // 513 ("hechizos trascendencia y resonancia", frames 176-193). Judged after the blow,
            // the pull found nobody in its zone, and Insulto's push after Resonancia's did nothing.
            var asItLanded = depth == 0 && string.Equals(trigger, AlLanzar, StringComparison.OrdinalIgnoreCase)
                ? combat.CellsAtCast(caster.Id, spell)
                : null;
            foreach (var fighter in Todos(combat))
            {
                if (fighter == null) continue;
                int cell = fighter.CellId;
                if (asItLanded != null && asItLanded.TryGetValue(fighter.Id, out int landedOn) && landedOn != cell)
                    cell = landedOn;
                celdasAlEmpezar[fighter] = cell;
            }
            var foundOutside = combat.CellsTheCastFound;
            combat.CellsTheCastFound = celdasAlEmpezar;
            var halosOutside = combat.HalosTheCastFound;
            combat.HalosTheCastFound = combat.HasHalosOrCounters ? SpellHalos.Now(combat) : null;

            // Every state condition of one spell is judged against the SAME snapshot, and Rage is
            // why that matters: grade 1 of spell 13745 carries all three branches -- 0->I, I->II
            // and II->beast. Without a snapshot the state the first branch sets makes the second
            // one true inside the same resolution, then the third, and a single point of Rage
            // walks the character straight through all three tiers.
            var estadosAlEmpezar = new Dictionary<Fighter, HashSet<int>>();
            foreach (var luchador in Todos(combat))
            {
                if (luchador == null) continue;
                estadosAlEmpezar[luchador] = new HashSet<int>(luchador.Buffs.Estados);
                // The glyphs of a turn start judge the states that fall at that start as held.
                if (combat.StatesBeforeTheSweep is { } beforeTheSweep && beforeTheSweep.Id == luchador.Id)
                    estadosAlEmpezar[luchador].UnionWith(beforeTheSweep.States);
            }

            // What the parts of this cast already resolved did to them is not read yet.
            if (depth == 0 && StatesAsItLanded(combat, caster, spell, grade, trigger) is { } asItLandedStates)
                foreach (var (luchador, judged) in asItLandedStates) estadosAlEmpezar[luchador] = judged;

            // The effects that go by chance: they are drawn BEFORE walking anything, and the ones
            // that do not come out are left out of this resolution. A cast draws once for its
            // blows and its rows.
            var descartados = yaSorteado ? new HashSet<SpellEffect>() : Sortear(effects);

            // Whether these rows are the critical list's: only when the cast was critical AND
            // this spell has one at this grade, which is what the f9 of the jxm says.
            bool deLaListaCritica = critical && SpellEffects.Criticos(spell, grade).Count > 0;

            // Whether this cast has already hooked the spell on its caster for a row of his.
            bool enganchadoAlLanzador = false;

            // Who this cast has already hooked the spell on for a row that waits on their turn.
            var hookedForTheirTurn = new HashSet<Fighter>();

            // Whether a row of the cast stays on whoever it lands on, hooking the spell there by
            // itself (Resonancia's state of one round): only a spell with none needs its "when
            // hurt" sub-cast hooked on purpose (Distribución).
            bool algoSeQueda = effects.Any(x => x.Duration != 0
                                                && x.Disparadores().Any(d => string.Equals(d, AlLanzar, StringComparison.OrdinalIgnoreCase))
                                                && !(x.TargetMask ?? "").Split(',').Any(t => t.Trim() is "C" or "c"));

            // A line summon aimed at the caster's own cell has no way of its own: each such row takes
            // the next of its four diagonals.
            int diagonalesTomadas = 0;
            foreach (var filaLeida in effects)
            {
                if (descartados.Contains(filaLeida)) continue;
                var efecto = filaLeida;

                bool leToca = efecto.RespondeA(trigger);

                // ARMED, a monster spell's row that waits on a trigger: at the cast, on every
                // fighter its mask and zone name -- its conditions are read when it goes off -- to
                // go off on him alone. Klim's Carcassetagne lands on him and every monster, and
                // goes off at the start of each of THEIR turns; Kontatrás's confusion lands on
                // every player and goes off at each player's turn start.
                if (armaSusFilas && EsperaUnDisparador(efecto) && !EsFilaQueLeeElGolpe(efecto.EffectId))
                {
                    var armada = efecto.Copia();
                    armada.TargetMask = SinCondiciones(efecto.TargetMask);
                    foreach (var portador in AQuien(combat, caster, target, armada, aimedCell, estadosAlEmpezar, celdasAlEmpezar))
                    {
                        if (portador == null || !portador.IsAlive) continue;
                        fuera.Add(new Outcome
                        {
                            Sobre = portador, Caster = caster, Efecto = efecto,
                            HechizoOrigen = spell, NivelOrigen = grade,
                            EnganchePendiente = true, FilaArmada = true,
                            CasterConditionsHeld = CasterQualifies(caster, efecto.TargetMask, estadosAlEmpezar),
                            // A row with no duration that waits on a turn of someone else lives to
                            // that turn, as a class spell's does: the Blopiseta's Bloproyección, cast
                            // as the last of the round, burns "por cada PM utilizado" at the end of
                            // the player's next turn. Armed to the next round alone, it was gone by
                            // the time he ended it, and nobody ever paid for a step.
                            //
                            // And one with no duration on its own caster, waiting on a blow or a
                            // move of somebody else's (not on a turn): it lives to his next turn,
                            // through everybody else's. The Sramurái's Sentido del Deber (4727)
                            // hooks "when hurt" on himself; armed to the next round alone, cast
                            // as the round's last turn, it was gone before anybody could hit him.
                            HookUntil = efecto.Duration == 0
                                        && (portador != caster ? WaitsOnATurn(efecto) : !WaitsOnATurn(efecto))
                                ? UntilTheirNextTurn(combat, portador, round)
                                  + (DelayCountsInItsCastersTurns(spell, efecto, caster, portador) ? efecto.Delay : 0)
                                : null,
                        });
                    }
                    if (!leToca) continue;
                }
                // "-N de daños recibidos" under a damage kind is not something to fire: it is a
                // row that waits on the target for a blow of that kind, put at the cast and
                // read when the blow lands (Buffs.ReduccionDeDanoRecibido). Registered here,
                // on whoever the mask and the zone name, with its trigger kept as it is.
                if (!leToca && string.Equals(trigger, AlLanzar, StringComparison.OrdinalIgnoreCase)
                    && EsFilaQueLeeElGolpe(efecto.EffectId))
                {
                    foreach (var recipient in AQuien(combat, caster, target, efecto, aimedCell, estadosAlEmpezar, celdasAlEmpezar, soloAlObjetivo: soloAlObjetivo))
                    {
                        if (recipient == null || !recipient.IsAlive) continue;
                        var fila = recipient.Buffs.Poner(new Buff
                        {
                            EffectId = efecto.EffectId,
                            EffectUid = efecto.EffectUid,
                            MaxStacks = efecto.MaxStack,
                            Cuanto = DelDado(efecto.DiceNum, efecto.DiceSide, efecto.Value),
                            HechizoOrigen = spell,
                            NivelOrigen = grade,
                            Quien = caster.Id,
                            Disparador = efecto.Triggers,
                            // A heal's row with no duration lasts its trigger's: Blakjak's, cast in
                            // round 5, drops in 7 (its capture's f6). The blows' rows keep theirs.
                            CaducaEnRonda = efecto.EffectId == ReceivedHealingPercent && efecto.Duration == 0
                                            && efecto.TriggerDuration > 0
                                ? round + efecto.Delay + efecto.TriggerDuration
                                // A behaviour spell's row is the monster's for the whole fight, as
                                // its armed rows are (CaducidadDeLaFila): the dead wabbits' Solidawidad
                                // (9143) shares every blow between the two, and kept to the next
                                // round, the second round's blows were not shared.
                                : efecto.Duration == 0 && caster.Conducta == (spell, grade) ? -1
                                : Caduca(efecto, round),
                            EmpiezaEnRonda = Empieza(efecto, round),
                        }, combat.SiguienteEmbrujo);
                        fuera.Add(new Outcome
                        {
                            Sobre = recipient, Efecto = efecto, Buff = fila,
                            HechizoOrigen = spell, NivelOrigen = grade, FilaEnganchada = true,
                            Relevados = new List<Buff>(recipient.Buffs.Relevados),
                        });
                        recipient.Buffs.Relevados.Clear();
                    }
                    continue;
                }

                // A player spell's own row that waits on a trigger OF ITS CASTER -- mask C or c --
                // hooks the spell on him at the cast, although nothing it did stayed on him to
                // hook it by. Zarzas Agresivas' "1160 13554-8 under CMPAS on C" ("da 1 PM al
                // lanzador por enemigo alcanzado"), Golpe por Golpe's "1160 13152 under D on C",
                // Flecha Búmeran's "792 32434 under TE on C": each waits on the caster, and until
                // now was hooked on nobody, so it never went off.
                if (!leToca && depth == 0 && !enganchadoAlLanzador
                    && string.Equals(trigger, AlLanzar, StringComparison.OrdinalIgnoreCase)
                    && PlayerSpells.Contains(spell) && EsperaUnDisparador(efecto)
                    && !EsFilaQueLeeElGolpe(efecto.EffectId)
                    && efecto.TargetMask is "C" or "c")
                {
                    enganchadoAlLanzador = true;
                    fuera.Add(new Outcome
                    {
                        Sobre = caster, Caster = caster, Efecto = efecto,
                        HechizoOrigen = spell, NivelOrigen = grade,
                        EnganchePendiente = true,
                    });
                }

                // A player spell's row, including a nested area spell, that waits on a TURN of its target -- a poison or a heal
                // at the start or the end of it -- hooks the spell on whoever its mask and zone
                // name at the cast, although nothing it did stayed on them. Extinción's "99 under
                // TE on a,A,R": in its capture the real server puts its 3793 and its 99 on -1 at
                // the cast (frames 10-11) and burns him at the end of his turn (45-46). Hooked by
                // nothing -- its blow stays on nobody -- the poison never went off. The row's
                // conditions are read when it goes off, the R with the cast's portals, which the
                // hook keeps.
                if (!leToca
                    && string.Equals(trigger, AlLanzar, StringComparison.OrdinalIgnoreCase)
                    && PlayerSpells.Contains(spell) && (WaitsOnATurn(efecto) || (depth == 0 && WaitsOnBeingMoved(efecto))
                                                        || (depth == 0 && !algoSeQueda && WaitsOnBeingHit(efecto)
                                                            && !(efecto.TargetMask ?? "").Split(',').Any(t => t.Trim() is "C" or "c")))
                    && !EsFilaQueLeeElGolpe(efecto.EffectId)
                    && efecto.TargetMask is not ("C" or "c"))
                {
                    var onTheirTurn = efecto.Copia();
                    onTheirTurn.TargetMask = SinCondiciones(efecto.TargetMask);
                    foreach (var bearer in AQuien(combat, caster, target, onTheirTurn, aimedCell,
                                                  estadosAlEmpezar, celdasAlEmpezar, soloAlObjetivo: soloAlObjetivo))
                    {
                        if (bearer == null || !bearer.IsAlive
                            || (depth == 0 && !hookedForTheirTurn.Add(bearer))) continue;
                        fuera.Add(new Outcome
                        {
                            Sobre = bearer, Caster = caster, Efecto = efecto,
                            HechizoOrigen = spell, NivelOrigen = grade,
                            EnganchePendiente = true,
                            FilaArmada = depth > 0,
                            HookUntil = UntilTheirNextTurn(combat, bearer, round),
                        });
                    }
                }

                if (!leToca) continue;

                // The caster's halos and counters a row asks about ("*Ct33276=2", "*HCH11").
                if (!SpellHalos.CasterMeets(combat, caster, efecto.TargetMask)) continue;

                // A hooked row with a delay waits: Furor's 28604 carries its "1160 under TE" with
                // a delay of one, and in the capture that row goes out with the round after the
                // cast as its activation (f12) -- put in round 19, it fires at the end of a turn
                // of round 20, when the spell was not cast again. Fired at the end of the very
                // turn of the cast, it took the +20 away the moment it was given.
                if (rondaDelEnganche >= 0 && efecto.Delay > 0
                    && !string.Equals(trigger, AlLanzar, StringComparison.OrdinalIgnoreCase)
                    && (round < rondaDelEnganche + efecto.Delay
                        || (round == rondaDelEnganche + efecto.Delay
                            && DelayCountsInItsCastersTurns(spell, efecto, caster, target)
                            && StillToPlay(combat, caster))))
                {
                    continue;
                }

                // And a monster's 793 under a turn's trigger, with a delay and no duration, goes off
                // once, in the round its delay names, however long the hook it rides on lasts. The
                // age-old minogolem's starting spell (4762) has "793 4759 under TB, delay 1": the
                // first draw of the states that say which corner it goes to each turn, after which
                // 4788 draws the next four rounds and casts itself again every four. Hooked for
                // good with its behaviour, 4759 went off at every turn start, each draw on top of
                // the others, and the minogolem stood in two states at once.
                if (rondaDelEnganche >= 0 && efecto.EffectId == CastsOnTheTurnOnce && efecto.Delay > 0
                    && efecto.Duration == 0 && WaitsOnATurn(efecto) && !PlayerSpells.Contains(spell)
                    && round > rondaDelEnganche + efecto.Delay)
                {
                    continue;
                }

                // And a behaviour's own row on its monster under a turn's trigger, with no duration
                // and a real trigger duration (1 to 62, not the «no limit» 63), goes off as many
                // times as that count, and no more. The immature Scaraleaf's 29833 is «792 29828
                // under TB, trigger duration 1»: one growth two turns in (+1 AP, +1 MP, +20% life).
                // Hooked for good with its behaviour, 29828 went off at every turn start, and each
                // cast queued one more growth on top. Counted in goes-off rather than in rounds
                // from the hook: the Ush Galesh's 6264 («792 6264-2 under TE, trigger duration 1»)
                // is hooked at the fight's start and still goes off at its first turn end.
                if (rondaDelEnganche >= 0 && target == caster && IsTheBehaviourOrItsChain(caster, spell, grade)
                    && !PlayerSpells.Contains(spell) && WaitsOnATurn(efecto)
                    && CountsItsTriggerRounds(efecto) && !OneMoreGoOff(caster, spell, grade, efecto))
                {
                    continue;
                }

                // And an item's is over once a later script marker's round has come. Prisanacion
                // "cura un 60% de los danos enemigos sufridos en el primer turno, un 30% en el
                // segundo turno y un 10% en el tercer turno": three casts under D, of delay 0, 1
                // and 2, with a 3793 of delay 1 and one of delay 2 between them -- each turn's row
                // is the one before its marker. Held back only, from the third turn all three
                // answered every blow.
                if (rondaDelEnganche >= 0 && !PlayerSpells.Contains(spell)
                    && !string.Equals(trigger, AlLanzar, StringComparison.OrdinalIgnoreCase)
                    && EndOfItsStretch(effects, filaLeida) is int fin && round >= rondaDelEnganche + fin)
                {
                    continue;
                }

                // Gone off, a triggered row does what it does NOW: its delay held the trigger
                // back, and is not a second wait. Klim's "952 under PPD, delay 2" is "not before
                // turn 3", not "two turns after the push".
                if (efecto.Delay > 0 && !string.Equals(trigger, AlLanzar, StringComparison.OrdinalIgnoreCase)
                    && (rondaDelEnganche >= 0 || !PlayerSpells.Contains(spell) || delayHoldsBackOnly))
                {
                    efecto = efecto.Copia();
                    efecto.Delay = 0;
                }

                // And it never FIRES: the row registered at the cast is read by the blow. Fired
                // on the blow's own trigger it would put a second, unconditional row.
                if (EsFilaQueLeeElGolpe(efecto.EffectId)
                    && !string.Equals(trigger, AlLanzar, StringComparison.OrdinalIgnoreCase)) continue;

                // A push or a pull under a trigger is the SHEET's copy of a displacement the
                // spell really does through a sub-cast, and does not run. Remisión carries
                // "5 dice 6 trig DM mask a,A" next to its "1160 13430 trig DM", and 13430
                // holds the push that goes out -- to the attacker, through O; Fricción's "6
                // dice 2 trig DBE", Ojo por Ojo's and Palabra Turbulenta's sit next to their
                // 1160 the same way, and the two left (Maldición Movediza, Puño Meteoro) are
                // under D, which nothing fires yet. In the Remisión capture the real server
                // registers the 950 and the 1160 as hooked rows and the push as nothing, and
                // the bearer does not move when he is hit.
                if ((efecto.EffectId == EffectSupport.Push || efecto.EffectId == EffectSupport.Pull)
                    && !string.Equals(trigger, AlLanzar, StringComparison.OrdinalIgnoreCase)
                    && PlayerSpells.Contains(spell))
                {
                    continue;
                }

                // "Plays twice a round" (4059) is the caster's whoever its mask names -- the
                // Defensor's names its enemies on its own cell, where none stands --: once, on him,
                // for the fight's order to take (FightInstance.TwiceARound).
                if (efecto.EffectId == EffectSupport.PlaysTwice)
                {
                    fuera.Add(new Outcome
                    {
                        Sobre = caster, Caster = caster, Efecto = efecto,
                        HechizoOrigen = spell, NivelOrigen = grade,
                        PlaysTwice = efecto.Value > 0 ? efecto.Value : 50,
                    });
                    continue;
                }

                // A blow with a delay waits on each one it lands on, for its round to come.
                if (IsDelayedBlow(efecto, trigger))
                {
                    foreach (var recipient in AQuien(
                                 combat, caster, target, efecto, aimedCell, estadosAlEmpezar, celdasAlEmpezar, soloAlObjetivo: soloAlObjetivo))
                    {
                        if (recipient == null || !recipient.IsAlive) continue;
                        fuera.Add(Pendiente(combat, caster, recipient, spell, grade, efecto, round, critico: critical));
                    }
                    continue;
                }

                // Root damage normally goes through HurtAsync. The Forgelance opts into one ordered
                // pipeline so its script commands precede the blow; other classes keep the existing path.
                if ((depth > 0 || (orderedForgelance && ForgelanceCombat.IsActor(combat, caster)))
                    && EsDeDano(efecto.EffectId))
                {
                    int element = efecto.Element >= 0
                        ? efecto.Element
                        : DatabaseManager.EffectElement(efecto.EffectId);
                    int spellBonus = caster.Buffs.DelHechizo(
                        spell, SpellAspect.DanoBase, round);

                    // A share of the blow that set it off goes out in that blow's element, as the
                    // family's elemental one, and in the name of whoever began the resolution --
                    // "jwe 1227" by the Yopuka in the Masacre capture, though the enemy carrying
                    // Masacre casts the spell that returns it; "jwe 1225" by the cómplice in the
                    // Xelor's, whose own hook it is.
                    var golpeador = caster;
                    var fila = efecto;
                    if (DevuelveElGolpe(efecto.EffectId))
                    {
                        if (element < 0) element = combat.ElementoDelDisparo;
                        int suyo = DelElemento(efecto.EffectId, element);
                        if (suyo != efecto.EffectId) fila = efecto.ComoEfecto(suyo);
                        golpeador = combat.RootCaster ?? caster;
                    }
                    foreach (var recipient in AQuien(
                                 combat, caster, target, efecto, aimedCell, estadosAlEmpezar, celdasAlEmpezar, soloAlObjetivo: soloAlObjetivo))
                    {
                        if (recipient == null || !recipient.IsAlive) continue;
                        fuera.Add(new Outcome
                        {
                            Sobre = recipient,
                            Caster = golpeador,
                            AnimationCaster = animationCaster ?? caster,
                            Efecto = fila,
                            HechizoOrigen = spell,
                            NivelOrigen = grade,
                            NestedDamage = true,
                            DamageElement = element,
                            // By the zone's own measure, as a direct blow's and a heal's: the plain
                            // distance took 10% a cell off a point's and the whole map's.
                            DamageDistance = FalloffCells(efecto, combat.AreaOrigin(caster, aimedCell), aimedCell, recipient.CellId),
                            DamageSpellBonus = spellBonus,
                            // A nested arm attack disables a state (952), hits, then removes
                            // its own effects (406). Resolve protection now, before the cleanup
                            // restores it. Only the original recipient can use this snapshot.
                            IgnoreReappliedShield = (fuera.Any(previous =>
                                    previous.HechizoOrigen == spell
                                    && ReferenceEquals(previous.Sobre, recipient)
                                    && previous.Buff is { EffectId: EffectSupport.DisableState } disabled
                                    && recipient.Buffs.Desactivado(disabled.Estado)
                                    && SpellStates.Of(disabled.Estado) is { Invulnerable: true })
                                && !SpellStates.ShieldsFromBlow(recipient,
                                    Jondo.Unity.World.Maps.MapGeometry.Distance(golpeador.CellId, recipient.CellId)))
                                || ((ReferenceEquals(caster, recipient)
                                    && Fijos.Contains(efecto.EffectId))
                                || IsSummonDeathDebit(efecto, caster, recipient))
                                && !SpellStates.ShieldsFromBlow(recipient, 0)
                                && fuera.Any(previous => ReferenceEquals(previous.Sobre, recipient)
                                    && previous.HechizoOrigen == spell
                                    && previous.Efecto.EffectId == QuitarEstado
                                    && SpellStates.Of(previous.Efecto.Value != 0
                                        ? previous.Efecto.Value : previous.Efecto.DiceNum) is { Invulnerable: true }),
                            CriticalDamage = critical,
                        });
                    }
                    continue;
                }

                // Fixed healing follows damage's roll semantics: one effect roll is shared by all
                // recipients in the zone, then each recipient gets its own distance falloff.
                int sharedHealRoll = EsCuraFija(efecto.EffectId)
                    ? (rollEffect != null ? rollEffect(efecto)
                                          : DelDado(efecto.DiceNum, efecto.DiceSide, efecto.Value))
                    : int.MinValue;

                // What is put ON THE GROUND looks for nobody: it goes to the cell, whoever is there.
                //
                // This is where the beacons fell. Effect 181 carries mask "a,A" and a point zone, and
                // the engine looked for a fighter on the aimed cell to apply it to. But a beacon is
                // summoned precisely where there is NOBODY: there was no candidate, the consequence
                // was not created and no summon was asked for. The packet and the resent list were
                // fine; what did not arrive was the order.
                // A bomb cast on a TAKEN cell is not planted: it blows up right there, and with its
                // other spell. Here and not in the summoner because the decision is the effect's:
                // depending on where it aims, the same 1008 brings out a bomb or none.
                int alObjetivo = Bombs.OnTarget(efecto.DiceNum);
                if (Invocaciones.Contains(efecto.EffectId) && alObjetivo != 0 && aimedCell >= 0)
                {
                    var quienEstaAhi = EnLaCasilla(combat, aimedCell);
                    if (quienEstaAhi != null)
                    {
                        if (depth >= HondoMaximo) continue;
                        fuera.AddRange(Resolver(combat, caster, alObjetivo,
                                                Math.Max(1, efecto.DiceSide),
                                                quienEstaAhi, AlLanzar, round, depth + 1,
                                                aimedCell, critico: false,
                                                nearestChainBudget: nearestChainBudget,
                                                bombasYaEstalladas: bombasYaEstalladas));
                        continue;
                    }
                }

                if (VaAlSuelo(efecto.EffectId))
                {
                    // Its starred conditions are the caster's, as for any row: an Éclat is only
                    // summoned by an escort that does not already have one (*e968).
                    if (!CasterQualifies(caster, efecto.TargetMask, estadosAlEmpezar)) continue;
                    if (!TheRowIsTheCasters(caster, efecto.TargetMask, estadosAlEmpezar)) continue;

                    // A summon with a delay comes out when its round comes, where it was cast:
                    // each of Capitan Meno's runes (6808, 6812, 6813) brings its monsters one a
                    // round, "181" rows with delays 0 to 4. All at once, three runes filled the
                    // room with fifteen monsters on the second round.
                    if (EsInvocacion(efecto.EffectId) && efecto.Delay > 0
                        && string.Equals(trigger, AlLanzar, StringComparison.OrdinalIgnoreCase))
                    {
                        fuera.Add(Pendiente(combat, caster, caster, spell, grade, efecto, round,
                                            castCell: aimedCell >= 0 ? aimedCell : caster.CellId, critico: critical));
                        continue;
                    }

                    // A summon on fixed cells, one on each, up to its value when it names one; a
                    // rune on its own. Elsewhere, the aimed cell.
                    bool fijas = efecto.Forma == FormaDeCeldasFijas && efecto.CeldasFijas.Count > 0;
                    var dondeVan = !fijas ? new List<int> { aimedCell }
                                 : EsInvocacion(efecto.EffectId)
                                     ? efecto.CeldasFijas.Take(efecto.Value > 0 && efecto.Value < 999 ? efecto.Value : int.MaxValue)
                                                         .Where(cell => EnLaCasilla(combat, cell) == null).ToList()
                                     : new List<int> { efecto.CeldasFijas[0] };
                    // A fixed cell somebody stands on gets nothing: Miauvizor's dice (6235, "181 4282
                    // on ;" over every cell of his face) skip the cells taken, «si une entité est
                    // présente sur une case où devrait apparaître un Dé, ce dernier n'est pas
                    // invoqué» (Dofus pour les noobs). Left to the handler, each came out on the
                    // nearest free cell, off his face.

                    // A summon over a zone, with how many it raises as its value, comes out on the
                    // zone's free cells, one on each, up to that number. The client's own sheet of
                    // Pavés (13016: "181 5910" on T1 with value 3 and on Q1 with value 4, the cells of
                    // each zone) reads «Invoca varios escudos estáticos en zona ... En un objetivo:
                    // invoca estos escudos en su contacto»; the Bontarian chafer's Terror del Panteón
                    // (9237, "181 4962" on Q1, value 4) «invoque des chafers à votre càc» (Dofus pour
                    // les noobs). Aimed at the cell, one came out, and a cross without its centre
                    // does not even hold that cell. A value of 63 is the whole zone: the Brâkmarian
                    // chafer's Pared de Huesos (9231, "181 4962" on T63) «invoque une ligne de 9
                    // chafers», as wide as his crypt. Over the whole map, as many as its value on the
                    // free cells nearest the aimed one: the Enutrof ghost's Un Tesoro Bien Custodiado
                    // (9213, "181 5050" on A, value 4, cast on himself) «invoque 4 Gardiens du
                    // Trésor». A line from the caster keeps its own way, below.
                    bool todoElMapa = efecto.Forma is Jondo.Unity.World.Maps.Zone.TodoElMapa or Jondo.Unity.World.Maps.Zone.WholeMap;
                    if (!fijas && EsInvocacion(efecto.EffectId) && efecto.Value > 0 && aimedCell >= 0
                        && efecto.Tamano >= 1 && (!todoElMapa || efecto.Value < 63)
                        && efecto.Forma is not (Jondo.Unity.World.Maps.Zone.Punto or Jondo.Unity.World.Maps.Zone.Linea))
                    {
                        // The nearest first and, at the same distance, clockwise: the Malters' double
                        // (21476, "181" on C63, value 1) comes out beside him, «la case où le Malterego
                        // est invoquée suit, comme d'habitude, la règle de la priorité horaire» (Dofus
                        // pour les noobs). In the order of the cells' numbers it was born at the top of
                        // the board, and so was the black bow wow of the two Misses (7328, quest 1792).
                        var libres = Handlers.FightHandler.PorPrioridadHoraria(
                            CasillasDelEfecto(efecto, combat.AreaOrigin(caster, aimedCell), aimedCell, caster.LastFacing).Where(cell => LibreYPisable(combat, cell)), aimedCell);
                        var enLaZona = libres.Take(efecto.Value >= 63 ? int.MaxValue : efecto.Value).ToList();
                        if (enLaZona.Count == 0) continue;
                        dondeVan = enLaZona;
                    }

                    // A summon over a relative zone ('c') with no value comes out on that zone's free
                    // ground cell nearest the aimed one, past the cells this cast's other summons took:
                    // the Titan Zuhul's Turquoise pair (33378 g2, "181 8376" and "181 8375" over his
                    // prison's square, cast on his own cell) «sont également invoqués dans cette
                    // prison» (Dofus pour les noobs). Aimed at his cell, they came out beside him.
                    if (!fijas && EsInvocacion(efecto.EffectId) && efecto.Forma == Jondo.Unity.World.Maps.Zone.Relative
                        && efecto.Value <= 0 && aimedCell >= 0)
                    {
                        var tomadas = fuera.Where(o => o.Invoca != 0).Select(o => o.CasillaDeLaInvocacion).ToHashSet();
                        int libre = Handlers.FightHandler.PorPrioridadHoraria(
                                CasillasDelEfecto(efecto, combat.AreaOrigin(caster, aimedCell), aimedCell, caster.LastFacing)
                                    .Where(cell => !tomadas.Contains(cell) && LibreYPisable(combat, cell)), aimedCell)
                            .DefaultIfEmpty(-1).First();
                        if (libre < 0) continue;
                        dondeVan = new List<int> { libre };
                    }

                    // A summon whose zone is a line from the aimed cell comes out on that line's
                    // first free cell, past whoever stands on the aimed one, and nowhere when there
                    // is none. The age-old minogolem's Pared (4763, "181 3744 on L1") is aimed at the
                    // soulless mummy and raises its Murito on the cell behind her, on the far side
                    // from him -- «si cette case n'est pas libre, pas de mur» (Dofus pour les noobs).
                    // Put next to her wherever there was room, the wall came out on her own side.
                    // The line goes through her melee, the four cells next to her: «sur la case de
                    // votre corps-à-corps opposée à ce Minogolem».
                    if (!fijas && EsInvocacion(efecto.EffectId) && efecto.Forma == Jondo.Unity.World.Maps.Zone.Linea
                        && efecto.Tamano >= 1 && aimedCell >= 0)
                    {
                        var walkable = MapManager.GetFightWalkable(combat);
                        // Aimed at the caster's own cell the line has no way: Agony's Exhumación de la
                        // Guardia Malakita (12136, four "181 5686" rows on L63, cast on herself)
                        // «invoque 4 x Golem Malakite à 1PO en diagonale d'elle (si la case n'est pas
                        // disponible, invoque sur la prochaine cellule dans la diagonale)» (Dofus pour
                        // les noobs). Through her melee there was no way at all, and none came out.
                        var linea = aimedCell == caster.CellId
                            ? AlongItsDiagonal(aimedCell, diagonalesTomadas++, efecto.Tamano)
                            : BehindInItsMelee(combat.AreaOrigin(caster, aimedCell), aimedCell, efecto.Tamano);
                        int libre = linea
                            .FirstOrDefault(cell => (walkable == null || walkable.Contains(cell)) && EnLaCasilla(combat, cell) == null, -1);
                        // The assigned diagonal is full to its end (the large llamas of 11661 start side by
                        // side, and each raises its Llamita): the first free cell of the other diagonals.
                        for (int otra = 1; libre < 0 && aimedCell == caster.CellId && otra < 4; otra++)
                            libre = AlongItsDiagonal(aimedCell, diagonalesTomadas + otra, efecto.Tamano)
                                .FirstOrDefault(cell => (walkable == null || walkable.Contains(cell)) && EnLaCasilla(combat, cell) == null, -1);
                        if (libre < 0) continue;
                        dondeVan = new List<int> { libre };
                    }
                    foreach (int alSuelo in dondeVan)
                    {
                        var puesta = Aplicar(combat, caster, caster, spell, grade, efecto,
                                             round, alSuelo, sharedHealRoll);
                        if (puesta == null) continue;
                        fuera.Add(puesta);

                        // Holmgang's aura reads its guard state before the later row removes it.
                        // The pose announces the aura itself; only its chained casts need a cast message.
                        if (puesta.Glifo is { } aura && spell == ForgelanceCombat.Holmgang
                            && ForgelanceCombat.Is(caster) && depth < HondoMaximo)
                        {
                            var victims = Todos(combat).Where(f => f.IsAlive && aura.Cubre(f.CellId)
                                && CumpleLaMascara(caster, f, aura.Mascara)).ToList();
                            foreach (var victim in victims)
                            {
                                var auraEffects = Resolver(combat, caster, aura.Hechizo, aura.Grado, victim,
                                    AlLanzar, round, depth + 1, victim.CellId, critico: critical, soloAlObjetivo: true);
                                fuera.AddRange(auraEffects.Skip(1));
                            }
                        }
                    }
                    continue;
                }

                // "Teletransporta a la casilla objetivo" (4) moves THE CASTER, and is aimed at
                // a cell that has to be empty: nobody in the zone is ever the one who moves.
                // Its "a,A" -- 330 of its 470 rows, Paso de Cacería among them -- went looking
                // for somebody on the empty cell and found no one, so the Ocra kept his cell
                // and only the +1 MP of the spell went out. Measured in his capture: the jwe 4
                // carries the Ocra to the aimed cell three casts out of three. The starred
                // conditions on him are still honoured.
                if (efecto.EffectId == Teletransportar)
                {
                    // A ';' zone names where it goes: Belladona to her island (165), Nagate to hers.
                    int aDonde = efecto.Forma == FormaDeCeldasFijas && efecto.CeldasFijas.Count > 0
                        ? efecto.CeldasFijas[0] : aimedCell;
                    if (aDonde < 0) continue;
                    if (!CasterQualifies(caster, efecto.TargetMask, estadosAlEmpezar)) continue;
                    // Made to cast it by somebody else's spell -- the Steamer's Asistencia has the
                    // ally cast the teleport that brings him over --, he is being moved: an
                    // Indesplazable one stays where he is. Not a Pesante one, who only cannot
                    // trade places: Nagate's Hors de ma vue (16826) puts the Pesanteur on whoever
                    // stands on her islet and then sends him off it, and nobody ever left.
                    if (combat.RootCaster != null && combat.RootCaster != caster && NoSeDejaLlevar(caster)) continue;

                    // Rempotage's sub-cast is cast by the doll towards its owner. Mode 63
                    // picks the first free cell from that owner towards the doll, rather
                    // than attempting to occupy the owner's cell (capture: 286 -> 272,
                    // owner on 259; then 273 -> 244, owner on 230). Only when the aimed cell is
                    // taken: Superposicionamiento's 30196 is a 63 too, aimed at a free cell, and
                    // landed one cell short of it -- or not at all when it was next door.
                    // A line from the caster that stops short of the aimed cell is read as a line:
                    // the yellow rune's step on (9091 grade 2, "4 63" on l1/0) is aimed at
                    // Rainikron's corner and takes the Minikron one cell towards it, not to her.
                    bool lineaCorta = efecto.Forma == Jondo.Unity.World.Maps.Zone.Segmento
                                      && !CasillasDelEfecto(efecto, combat.AreaOrigin(caster, aDonde), aDonde, caster.LastFacing).Contains(aDonde);
                    // Belladona's second and fourth phase: she leaves her isolated platform
                    // for the nearest opponent's contact, in clockwise priority. A straight
                    // segment to that opponent can cross only unwalkable gaps (e.g. 165 -> 233
                    // in the actual arena), leaving her on the lethal island while enabling
                    // her melee spells. Use the same ring ordering as the other boss scripts.
                    // A line teleport aimed at its own caster has no direction of its own; a board of
                    // direction glyphs gives it one (the Llamitas of «Quemadura celestial»).
                    int porGlifo = efecto.Forma == Jondo.Unity.World.Maps.Zone.Linea && aDonde == caster.CellId
                        ? DestinoPorGlifoDeDireccion(combat, caster, efecto) : -1;
                    if (porGlifo >= 0) aDonde = porGlifo;
                    // One of four ways written in the spell (SpellEffect.DireccionFija): the first free
                    // cell along it, or nowhere.
                    else if (aDonde == caster.CellId && efecto.DireccionFija >= 0)
                    {
                        aDonde = CasillasDelEfecto(efecto, combat.AreaOrigin(caster, aDonde), aDonde, caster.LastFacing)
                            .FirstOrDefault(cell => cell != caster.CellId && LibreYPisable(combat, cell), -1);
                        if (aDonde < 0) continue;
                    }
                    else if (spell == 23793 && grade == 2 && caster.MonsterId == 7210
                        && EnLaCasilla(combat, aDonde) is { } opponent && opponent != caster)
                    {
                        aDonde = Handlers.FightHandler.PrimeraDelAnillo(
                            Jondo.Unity.World.Maps.MapGeometry.GetNeighbors(opponent.CellId),
                            opponent.CellId, cell => LibreYPisable(combat, cell));
                        if (aDonde < 0) continue;
                    }
                    // A diagonal cross without its centre ('#'), aimed at a fighter: one of those
                    // diagonal cells, the first free one clockwise from the right. The Rouet of the
                    // Nordes (5405) comes so to the player's side at its turn (10944 grade 3, "4 63 on
                    // #1"), «à 1 case en diagonale de votre personnage en respectant la priorité
                    // horaire» (Dofus pour les noobs, «La fin... ou le commencement», picture 76); read
                    // as a way towards him it stood in his contact, and pulled no Norde where the
                    // guide has it pull them.
                    else if (efecto.Forma == Jondo.Unity.World.Maps.Zone.DiagonalCrossWithoutCentre && EnLaCasilla(combat, aDonde) is { } beside
                             && beside != caster)
                    {
                        var corners = CasillasDelEfecto(efecto, combat.AreaOrigin(caster, aDonde), aDonde, caster.LastFacing);
                        aDonde = Handlers.FightHandler.PrimeraDelAnillo(corners, beside.CellId, cell => LibreYPisable(combat, cell));
                        if (aDonde < 0) continue;
                    }
                    else if (efecto.DiceNum == 63 && !lineaCorta && !LibreYPisable(combat, aDonde))
                    {
                        var walkable = MapManager.GetFightWalkable(combat);
                        int ownerCell = aDonde;
                        int comesFrom = combat.AreaOrigin(caster, ownerCell);
                        int span = Jondo.Unity.World.Maps.MapGeometry.Distance(ownerCell, comesFrom);
                        aDonde = Jondo.Unity.World.Maps.Zone.FirstCellOnTheLine(ownerCell, comesFrom, false,
                            cell => Jondo.Unity.World.Maps.MapGeometry.Distance(ownerCell, cell)
                                    + Jondo.Unity.World.Maps.MapGeometry.Distance(cell, comesFrom) == span
                                    && (walkable == null || walkable.Contains(cell)) && EnLaCasilla(combat, cell) == null);
                        if (aDonde < 0) continue;
                    }
                    // Along the line from the caster (zone 'l') -- Fulgor, Balestra, Cartílago --:
                    // «a la primera casilla disponible entre el objetivo y él», the first free cell
                    // from the aimed one back towards him. Aimed at a fighter, he lands beside him.
                    else if (efecto.Forma == Jondo.Unity.World.Maps.Zone.Segmento)
                    {
                        var walkable = MapManager.GetFightWalkable(combat);
                        var line = CasillasDelEfecto(efecto, combat.AreaOrigin(caster, aDonde), aDonde, caster.LastFacing);
                        line.Reverse();
                        aDonde = line.FirstOrDefault(cell => cell != caster.CellId && (walkable == null || walkable.Contains(cell))
                                                             && EnLaCasilla(combat, cell) == null, -1);
                        if (aDonde < 0) continue;
                    }
                    // A straight line ('L') aimed at a taken cell runs on from it, away from the
                    // caster, and he lands on its first free cell, over whatever is not ground.
                    // The water bombombre (6234) of Nagate's valley: hit from next door, it is
                    // pushed a cell back (16771), and when it could not move the one who hit it
                    // casts 16745 at it, "4 on L63" -- he goes through the bombombre, and from
                    // the edge of the waterfall onto her islet, as the guides have it. Aimed at
                    // the bombombre's own cell, the teleport was refused and nobody ever crossed.
                    else if (efecto.Forma == Jondo.Unity.World.Maps.Zone.Linea && EnLaCasilla(combat, aDonde) != null)
                    {
                        aDonde = CasillasDelEfecto(efecto, combat.AreaOrigin(caster, aDonde), aDonde, caster.LastFacing)
                            .FirstOrDefault(cell => cell != caster.CellId && LibreYPisable(combat, cell), -1);
                        if (aDonde < 0) continue;
                    }
                    // Handed to him by somebody else's spell and aimed at a fighter, he lands in
                    // that fighter's contact, on the free cell nearest him. The Kutulu larva's
                    // Vacilación del Universo (6752) has every enemy cast its grade 4 at her,
                    // "4 on C", which brings them all to her contact at her turn start; aimed at
                    // her own cell, the teleport was refused and nobody ever moved. One already
                    // in her contact stays where he is.
                    else if (combat.RootCaster != null && combat.RootCaster != caster && EnLaCasilla(combat, aDonde) != null)
                    {
                        int junto = aDonde, desde = caster.CellId;
                        if (Jondo.Unity.World.Maps.MapGeometry.Distance(junto, desde) <= 1) continue;
                        aDonde = Jondo.Unity.World.Maps.MapGeometry.GetNeighbors(junto)
                            .Where(cell => cell != desde && LibreYPisable(combat, cell))
                            .OrderBy(cell => Jondo.Unity.World.Maps.MapGeometry.Distance(cell, desde)).ThenBy(cell => cell)
                            .DefaultIfEmpty(-1).First();
                        if (aDonde < 0) continue;
                    }
                    // A circle-zoned teleport aimed at a fighter -- the Tryde's Prisión Acuosa
                    // (6693) and the Puñometeoro of Meno's crew (6772), both cast only at a taken
                    // cell -- takes the caster to that fighter's back: his free neighbour farthest
                    // from where the caster stands. Aimed at his own cell, it was refused at every
                    // cast and the caster never moved.
                    else if (efecto.Forma == Jondo.Unity.World.Maps.Zone.Circulo
                             && EnLaCasilla(combat, aDonde) is { } apuntado && apuntado != caster)
                    {
                        int desde = caster.CellId;
                        aDonde = Jondo.Unity.World.Maps.MapGeometry.GetNeighbors(apuntado.CellId)
                            .Where(cell => cell != desde && LibreYPisable(combat, cell))
                            .OrderByDescending(cell => Jondo.Unity.World.Maps.MapGeometry.Distance(cell, desde)).ThenBy(cell => cell)
                            .DefaultIfEmpty(-1).First();
                        if (aDonde < 0) continue;
                    }

                    var saltado = Aplicar(combat, caster, caster, spell, grade, efecto, round,
                                          aDonde, sharedHealRoll);
                    if (saltado != null) fuera.Add(saltado);
                    continue;
                }

                // "Hasta la casilla objetivo" (783, 1043) is aimed at a cell that is usually
                // empty: the one moved is the first fighter on the caster's line, before the
                // cell for the push and past it for the pull. The mask is still honoured.
                if (efecto.EffectId == EffectSupport.PushToTargetCell
                    || efecto.EffectId == EffectSupport.PullToTargetCell)
                {
                    if (aimedCell < 0) continue;
                    int celda = Jondo.Unity.World.Maps.Zone.FirstCellOnTheLine(
                        combat.AreaOrigin(caster, aimedCell), aimedCell, beyond: efecto.EffectId == EffectSupport.PullToTargetCell,
                        c => EnLaCasilla(combat, c) != null);
                    var enLaLinea = EnLaCasilla(combat, celda);
                    if (enLaLinea == null) continue;
                    if (!AQuien(combat, caster, enLaLinea, efecto, -1, estadosAlEmpezar).Contains(enLaLinea)) continue;

                    var movido = Aplicar(combat, caster, enLaLinea, spell, grade, efecto, round,
                                         aimedCell, sharedHealRoll);
                    if (movido != null) fuera.Add(movido);
                    continue;
                }

                // A throw (51) lands what the caster carries on the aimed cell: the carried one
                // is the target, whatever the cell holds.
                if (efecto.EffectId == EffectSupport.Throw)
                {
                    if (aimedCell < 0 || caster.Carrying == 0) continue;
                    var llevado = combat.Buscar(caster.Carrying);
                    if (llevado == null) continue;
                    if (!AQuien(combat, caster, llevado, efecto, -1, estadosAlEmpezar).Contains(llevado)) continue;

                    var lanzado = Aplicar(combat, caster, llevado, spell, grade, efecto, round,
                                          aimedCell, sharedHealRoll);
                    if (lanzado != null) fuera.Add(lanzado);
                    continue;
                }

                // Effect 2160 executes one spell on the nearest eligible target. This selection
                // intentionally uses live states: the same hidden spell has just marked its
                // current victim, and that mark is the loop guard for the next rebound.
                if (efecto.EffectId == NearestTargetExecuteSpell)
                {
                    if (nearestChainBudget <= 0) continue;
                    Fighter nearest = AQuien(combat, caster, target, efecto, aimedCell, soloAlObjetivo: soloAlObjetivo)
                        .Where(candidate => candidate != null && candidate.IsAlive)
                        .OrderBy(candidate => aimedCell >= 0
                            ? Jondo.Unity.World.Maps.MapGeometry.Distance(
                                aimedCell, candidate.CellId)
                            : 0)
                        .ThenBy(candidate => candidate.CellId)
                        .ThenBy(candidate => candidate.Id)
                        .FirstOrDefault();
                    if (nearest == null) continue;

                    var chained = Aplicar(combat, caster, nearest, spell, grade, efecto, round,
                                          nearest.CellId, sharedHealRoll);
                    if (chained == null) continue;
                    fuera.Add(chained);
                    if (chained.HechizoEncadenado != 0)
                    {
                        // A bounce is a chained cast however near the root it starts: its blows
                        // are nested ones. Desecamiento's 2160 sits in the root, and resolved at
                        // depth 0 its 30962's "98 de daños de aire" was taken for a root blow and
                        // dropped -- the bounces marked their enemies and burnt none. The budget,
                        // not the depth, bounds the chain.
                        fuera.AddRange(Resolver(
                            combat, caster, chained.HechizoEncadenado,
                            chained.GradoEncadenado, nearest, AlLanzar, round,
                            Math.Max(depth, 1), nearest.CellId, critical, nearestChainBudget - 1,
                            // Keep damage attribution on the Cra while drawing the next spell
                            // from the previous victim's cell.
                            target));
                    }
                    continue;
                }

                // «Activates a bomb»: the aimed bomb casts ITS explosion, and the explosion carries
                // everything else inside -- its element's damage in a circle of radius two, the 141
                // that kills it and another 1009 that sets off the bombs it catches inside --.
                if (efecto.EffectId == ActivarBomba)
                {
                    if (depth >= HondoMaximo) continue;

                    // THE WALL SPREADS. Setting off a bomb sets off the ones joined to it by a wall, and
                    // theirs, and so on as far as the chain reaches: «Si una bomba esta unida a otras por
                    // un muro y explota, hara explotar tambien a las otras bombas del muro», says the class
                    // sheet. That is why it is a queue and not a loop: each bomb that blows up puts its
                    // wall companions in.
                    var cola = new Queue<Fighter>();
                    foreach (var apuntada in AQuien(combat, caster, target, efecto, aimedCell,
                                                    estadosAlEmpezar, celdasAlEmpezar, soloAlObjetivo: soloAlObjetivo))
                    {
                        if (apuntada != null && apuntada.IsAlive) cola.Enqueue(apuntada);
                    }

                    var enElCombate = Todos(combat).ToList();
                    // Every bomb of a network explodes with the combos of all, added up BEFORE any of
                    // them goes off: the first to die would take its own away from the rest.
                    var combos = new Dictionary<long, int>();
                    while (cola.Count > 0)
                    {
                        var bomba = cola.Dequeue();
                        if (bomba == null || !bomba.IsAlive) continue;
                        int explosion = Bombs.Explosion(bomba.MonsterId);
                        if (explosion == 0) continue;

                        // ONCE PER CHAIN. Two bombs within each other's radius set each other off, and without
                        // this they would charge the damage once per bounce until the depth ran out.
                        if (!bombasYaEstalladas.Add(bomba.Id)) continue;

                        if (!combos.TryGetValue(bomba.Id, out int comboDeTodas))
                        {
                            var red = BombWalls.Network(enElCombate, bomba);
                            comboDeTodas = Combo.PercentOfNetwork(red);
                            foreach (var una in red) combos[una.Id] = comboDeTodas;
                        }

                        // It casts it itself, from its cell and at its own grade. Measured in
                        // «tymador-detonador»: bomb -5, summoned at grade 3, casts 13455 at its level 41955,
                        // which is grade 3.
                        var estallido = Resolver(combat, bomba, explosion,
                                                 Math.Max(1, bomba.GradeIndex),
                                                 bomba, AlLanzar, round, depth + 1,
                                                 bomba.CellId, critico: false,
                                                 nearestChainBudget: nearestChainBudget,
                                                 bombasYaEstalladas: bombasYaEstalladas);
                        foreach (var golpe in estallido)
                            if (golpe.NestedDamage && golpe.Caster == bomba && golpe.HechizoOrigen == explosion)
                                golpe.NetworkCombo = comboDeTodas;
                        fuera.AddRange(estallido);

                        foreach (var companera in BombWalls.LasDelMismoMuro(enElCombate, bomba))
                        {
                            cola.Enqueue(companera);
                        }

                        // And THE ONES THE EXPLOSION CATCHES, wall or no wall: «Cuando explota una bomba, si
                        // hay otras bombas del lanzador en la zona de explosion, estas explotaran tambien».
                        // Two bombs side by side do NOT make a wall -- two cells have to be left -- but a
                        // circle of radius two takes the one next to it down all the same.
                        int radio = RadioDeLaExplosion(explosion, Math.Max(1, bomba.GradeIndex));
                        if (radio > 0)
                        {
                            foreach (var cerca in enElCombate)
                            {
                                if (cerca == null || !cerca.IsAlive || cerca == bomba) continue;
                                if (cerca.Invocador != bomba.Invocador) continue;
                                if (!Bombs.Is(cerca.MonsterId)) continue;
                                if (Jondo.Unity.World.Maps.MapGeometry.Distance(
                                        bomba.CellId, cerca.CellId) > radio) continue;
                                cola.Enqueue(cerca);
                            }
                        }
                    }
                    continue;
                }

                // The «make another spell be cast» family, the ones the old road did not resolve. A
                // single block for the six, because they are the same resolution with three
                // parameters: who casts, what it aims at and how many candidates it takes.
                if (Familia.TryGetValue(efecto.EffectId, out var comoVa)
                    && !comoVa.YaLoHaceElCaminoViejo)
                {
                    if (efecto.DiceNum <= 0) continue;
                    if (depth >= HondoMaximo) continue;

                    // A 2960 over fixed cells casts its child at each of those cells, empty or not:
                    // Cara Oculta's 28952 names four cells and on each the child summons one of
                    // Moon's coloured totems (7804-7807). Aimed at the parent's cell and waiting
                    // for someone on the named cells, the totems never came out, and Moon, whose
                    // 200% resistances only drop once they have been pushed onto their glyphs,
                    // could not be hurt.
                    if (efecto.EffectId == 2960 && efecto.Forma == FormaDeCeldasFijas && efecto.CeldasFijas.Count > 0)
                    {
                        if (!CasterQualifies(caster, efecto.TargetMask, estadosAlEmpezar)) continue;
                        bool anyone = efecto.TargetMask.Split(',').All(t => t is "a" or "A" || t.StartsWith("*"));
                        // A row whose one target is its caster ("C", his own conditions met) has
                        // him cast the child at each of its cells wherever he stands, whoever stands
                        // there: the bodies laid round a boss cell by cell, the Cólera de la
                        // Protectora's eight (32972), the Flor Maldita's three (32006), each
                        // Floráculo's own (31936, "C,*F8289"...). Waiting for him on the named
                        // cells, the body was never laid: he stands on one cell only.
                        bool hisOwn = OnlyTheCaster(efecto.TargetMask)
                                      && TheRowIsTheCasters(caster, efecto.TargetMask, estadosAlEmpezar);
                        var reached = new HashSet<Fighter>(
                            AQuien(combat, caster, target, efecto, aimedCell, estadosAlEmpezar, celdasAlEmpezar,
                                   soloAlObjetivo: soloAlObjetivo).Where(f => f != null && f.IsAlive));
                        foreach (int cell in efecto.CeldasFijas)
                        {
                            var on = EnLaCasilla(combat, cell);
                            if (!hisOwn && (on != null ? !reached.Contains(on) : !anyone)) continue;
                            if (efecto.Delay > 0 && string.Equals(trigger, AlLanzar, StringComparison.OrdinalIgnoreCase))
                            {
                                fuera.Add(Pendiente(combat, caster, caster, spell, grade, efecto, round,
                                                    castCell: cell, critico: critical));
                                continue;
                            }
                            fuera.AddRange(Resolver(combat, caster, efecto.DiceNum, Math.Max(1, efecto.DiceSide),
                                                    on, AlLanzar, round, depth + 1, cell, critico: critical,
                                                    nearestChainBudget: nearestChainBudget,
                                                    bombasYaEstalladas: bombasYaEstalladas));
                        }
                        continue;
                    }

                    var candidatos = new List<Fighter>();
                    foreach (var quien in AQuien(combat, caster, target, efecto, aimedCell,
                                                 estadosAlEmpezar, celdasAlEmpezar, soloAlObjetivo: soloAlObjetivo))
                    {
                        if (quien != null && quien.IsAlive) candidatos.Add(quien);
                    }

                    // Effondrement's point sub-cast is still announced on an empty aimed cell
                    // (packet 64). Do not turn a target/template requirement into an empty-cell cast.
                    // Nor is a cell emptied by this very cast left without its sub-cast: the
                    // Sadida's Ronce kills the infected enemy it is aimed at with its blow, and its
                    // 2960 that hits «every infected enemy as well» found nobody alive on the cell
                    // and hit none of them.
                    bool emptiedByTheCast = aimedCell >= 0
                        && Todos(combat).Any(f => f != null && !f.IsAlive && f.CellId == aimedCell)
                        && !Todos(combat).Any(f => f != null && f.IsAlive && f.CellId == aimedCell);
                    // Nor a child cast on an empty named cell whose own 2960 goes at that same
                    // point: Qilby's islet spells (31829-31832) cast their grade 2 on the islet's
                    // centre, which casts his Portal (31456) there -- nobody stands on it, and
                    // without it the players' islets never had a portal.
                    bool onAnEmptyNamedCell = depth > 0 && target == null && efecto.Forma == 'P'
                        && efecto.Tamano <= 1 && EnLaCasilla(combat, aimedCell) == null;
                    // The Kabombz aim at an empty tile. Their splash can hit a fighter next
                    // to it, but the point effect that lays the egg has no fighter to select.
                    // Keep the caster-state checks below, including the limit on laying.
                    bool laysEgg = spell is 31036 or 31069 or 31072 or 31075
                        && efecto.DiceNum is >= 31363 and <= 31366
                        && efecto.Forma == 'P' && aimedCell >= 0 && EnLaCasilla(combat, aimedCell) == null;
                    // A 2960 over a relative zone ('c') casts its child once, at the parent's cell,
                    // when the zone holds anybody it takes: the Titan Zuhul's 33378 g1 has his
                    // Turquoise pair summoned once in his prison, «2 monstres de la zone turquoise
                    // (1 x Reptikal + 1 x Scorpioche) sont également invoqués dans cette prison»
                    // (Dofus pour les noobs), however many he shut in it. Once per prisoner, the
                    // prison held a pair for each. The only 2960 over such a zone in the data.
                    if (efecto.EffectId == 2960 && efecto.Forma == Jondo.Unity.World.Maps.Zone.Relative && candidatos.Count > 1)
                        candidatos.RemoveRange(1, candidatos.Count - 1);

                    if (candidatos.Count == 0 && efecto.EffectId == 2960 && aimedCell >= 0
                        && (ForgelanceCombat.IsActor(combat, caster) || emptiedByTheCast || onAnEmptyNamedCell || laysEgg)
                        && CasterQualifies(caster, efecto.TargetMask, estadosAlEmpezar)
                        && efecto.TargetMask.Split(',').All(t => t is "a" or "A" || t.StartsWith("*")))
                        candidatos.Add(caster);

                    // The cap. With value 0 or 999 there is no cap -- that is how 792, 1160 and 2794 go,
                    // which reach up to eleven children in the captures --; with a small number there is,
                    // and it is respected: 2160 brings out one in 251 of 251 and 2793 with value 6 never
                    // goes above six. It is the best explanation of why 792 and 2792 live together with
                    // the same mask changing only this field, but it is NOT proven: the ten executions of
                    // 2792 in the corpus had a single candidate.
                    // The ones kept are the nearest to the zone's centre, as a zone's targets are taken
                    // outward from it; ties keep the fight's order. The Tower of Bethel's 9451 has the
                    // player end his turn checking "2792 on M, value 1" over the whole board: the one
                    // monster that casts the 6-cell check back is the nearest, which is the guide's «si
                    // aucun monstre n'est à 6PO ou moins». Taken in the fight's order, the check was
                    // made from whichever monster came first, near or far.
                    if (comoVa.TopePorValor && efecto.Value > 0 && efecto.Value < 999
                        && candidatos.Count > efecto.Value)
                    {
                        if (aimedCell >= 0)
                        {
                            var nearestFirst = candidatos
                                .OrderBy(c => Jondo.Unity.World.Maps.MapGeometry.Distance(aimedCell, c.CellId))
                                .ToList();
                            candidatos.Clear();
                            candidatos.AddRange(nearestFirst);
                        }
                        candidatos.RemoveRange(efecto.Value, candidatos.Count - efecto.Value);
                    }

                    if (comoVa.Apunta == Apunta.AlMasCercano && candidatos.Count > 1)
                    {
                        candidatos.Sort((a, b) =>
                        {
                            int da = aimedCell >= 0
                                ? Jondo.Unity.World.Maps.MapGeometry.Distance(aimedCell, a.CellId) : 0;
                            int db = aimedCell >= 0
                                ? Jondo.Unity.World.Maps.MapGeometry.Distance(aimedCell, b.CellId) : 0;
                            return da != db ? da.CompareTo(db) : a.Id.CompareTo(b.Id);
                        });
                        candidatos.RemoveRange(1, candidatos.Count - 1);
                    }

                    foreach (var candidato in candidatos)
                    {
                        // Who casts the child. In 1017, 2792 and their cousins it is the CANDIDATE, and that
                        // is not cosmetic: the child's masks are resolved against him. Measured with the
                        // Forjalanza's spear, whose child carries a «kill the target» with mask C and ends up
                        // killing the spear itself.
                        var origen = combat.TriggeringAttacker != null && combat.TriggeringAttacker.IsAlive
                            ? combat.TriggeringAttacker
                            : caster;
                        var lanzaElHijo = comoVa.LanzaElOrigen ? origen
                                        : comoVa.LanzaElCandidato ? candidato
                                        : caster;

                        // And what it aims at.
                        Fighter aQuien;
                        int aQueCasilla;
                        switch (comoVa.Apunta)
                        {
                            case Apunta.AlOrigen:
                                aQuien = origen;
                                aQueCasilla = origen.CellId;
                                break;

                            case Apunta.AlLanzadorPadre:
                                aQuien = caster;
                                // The child's caster is never its target (97 of 97). On a bearer's
                                // own hook -- an attitude, cast by and on him -- the parent's caster
                                // is the bearer, and the one the blow came from stands for him:
                                // Pikabeto's Paradoja (11273, under DM) hands half of a melee blow
                                // back to its dealer, and Pikmi's 5946 shares it out around him.
                                if (aQuien == candidato
                                    && !string.Equals(trigger, AlLanzar, StringComparison.OrdinalIgnoreCase)
                                    && combat.TriggeringAttacker is { IsAlive: true } source
                                    && source != candidato)
                                    aQuien = source;
                                aQueCasilla = aQuien.CellId;
                                break;

                            case Apunta.ALaCasillaDelPadre:
                                // The parent's cell, and the target is resolved again NOW: there are spells that aim
                                // at an empty cell and plant there the summon the child has to reach. Freezing the
                                // target would leave them doing nothing, silently.
                                aQueCasilla = aimedCell >= 0 ? aimedCell : candidato.CellId;
                                aQuien = EnLaCasilla(combat, aQueCasilla);
                                break;

                            default:
                                aQuien = candidato;
                                aQueCasilla = candidato.CellId;
                                break;
                        }

                        // A child with a delay waits, like any row with one: Conde Kontatrás's
                        // Alternancia casts Medio Tiempo with a delay of one and Medio Tiempo
                        // casts Alternancia back the same way, which is how his odd and even
                        // turns take turns. Cast at once, the two called each other in the same
                        // instant until the chain ran out of depth.
                        // One aimed at the parent's cell keeps that cell, whoever stands on it when
                        // the delay is up: Premonición's 13314 takes the Xelor to the glyph's cell
                        // a turn later, empty or not; Reloj de Bolsillo's 30847 lays its glyph "en
                        // la casilla objetivo". Kept on the fighter who was there, the Xelor went
                        // to his own cell when it was empty and after the enemy when it walked.
                        if (efecto.Delay > 0 && string.Equals(trigger, AlLanzar, StringComparison.OrdinalIgnoreCase))
                        {
                            int? fixedCell = comoVa.Apunta == Apunta.ALaCasillaDelPadre && aimedCell >= 0 ? aQueCasilla : null;
                            fuera.Add(Pendiente(combat, lanzaElHijo,
                                fixedCell.HasValue ? lanzaElHijo : aQuien ?? candidato,
                                spell, grade, efecto, round, castCell: fixedCell, critico: critical));
                            continue;
                        }

                        if (HoldBackUntilBorn(combat, fuera, efecto))
                        {
                            fuera.Add(new Outcome
                            {
                                Sobre = aQuien ?? candidato, Caster = lanzaElHijo, Efecto = efecto, HeldChild = true,
                                HeldCaster = lanzaElHijo, HeldSpell = efecto.DiceNum,
                                HeldGrade = Math.Max(1, efecto.DiceSide), HeldCell = aQueCasilla, HeldCritical = critical,
                                HeldAim = comoVa.Apunta == Apunta.ALaCasillaDelPadre ? null : aQuien,
                                HechizoOrigen = spell, NivelOrigen = grade,
                            });
                            continue;
                        }
                        // A critical cast runs its chain on the critical lists: Virtud's
                        // critical shield is 29723's own critical row, 550% for 1100.
                        fuera.AddRange(Resolver(combat, lanzaElHijo, efecto.DiceNum,
                                                Math.Max(1, efecto.DiceSide),
                                                aQuien, AlLanzar, round, NextDepth(combat, spell, grade, efecto, aQuien, depth),
                                                aQueCasilla, critico: critical,
                                                nearestChainBudget: nearestChainBudget,
                                                bombasYaEstalladas: bombasYaEstalladas));
                        var enganche = MarcaDeEnganche(lanzaElHijo, aQuien ?? candidato, efecto);
                        if (enganche != null) fuera.Add(enganche);
                    }
                    continue;
                }

                // "Invoca al último aliado muerto" brings ONE back per cast, as a summon comes out
                // once: its zone is where he comes back, not a list of whom it is done to. Per
                // fighter reached, Sylargh's Nécromignon (1034 over C10 from 6) brought back as
                // many as stood 6 to 10 from the zombie casting it -- «-4 revives -1» and «-4
                // revives -2» at one turn start -- and none when nobody did; a 1034 over the
                // whole map (2403) one per fighter of the fight.
                if (Resucitar.Contains(efecto.EffectId))
                {
                    if (!CasterQualifies(caster, efecto.TargetMask, estadosAlEmpezar)) continue;
                    var vuelve = Aplicar(combat, caster, caster, spell, grade, efecto, round, aimedCell, sharedHealRoll);
                    if (vuelve != null) fuera.Add(vuelve);
                    continue;
                }

                // A steal is two rows per target: the characteristic's malus on him and its bonus
                // on the caster, both with the steal's uid (see Steals).
                if (Steals.Of(efecto.EffectId) is { } robo)
                {
                    foreach (var sobre in AQuien(combat, caster, target, efecto, aimedCell,
                                                 estadosAlEmpezar, celdasAlEmpezar, soloAlObjetivo: soloAlObjetivo))
                    {
                        fuera.AddRange(Robar(combat, caster, sobre, spell, grade, efecto, round, robo));
                    }
                    continue;
                }

                // "Moves back" and "Moves forward" move WHOEVER CASTS, and the mask is a condition on
                // the target, not a list of recipients: it is met or not met, and the displacement
                // happens ONCE. If it were applied per candidate, a spell that reached three
                // creatures would move the caster three times.
                bool unaSolaVez = efecto.EffectId == Retroceder || efecto.EffectId == Avanzar;

                var hitByIt = AQuien(combat, caster, target, efecto, aimedCell,
                                     estadosAlEmpezar, celdasAlEmpezar,
                                     soloAlObjetivo: soloAlObjetivo,
                                     includeDeadTarget: IsOuginakRageChain(efecto));
                // A swap drawn over an area is made with one fighter, the nearest to its centre,
                // and not with each in turn: the Kèrde struck in melee casts 10791, «8 on C63»
                // over all her side, and «elle échange de place avec le monstre allié le plus
                // proche» (Dofus pour les noobs, «La fin ou le commencement» and «S'armer contre
                // le destin»). Made with every one, the three of them went round the board.
                if (efecto.EffectId == EffectSupport.SwapPositions)
                {
                    int centre = aimedCell >= 0 ? aimedCell : caster.CellId;
                    hitByIt = hitByIt.OrderBy(f => Jondo.Unity.World.Maps.MapGeometry.Distance(centre, f.CellId)).Take(1).ToList();
                }
                // Rows that reach more fighters than the official fight takes, the server choosing (ChosenTargets).
                hitByIt = ChosenTargets.Narrow(spell, efecto, hitByIt, caster);

                foreach (var sobre in hitByIt)
                {
                    var hecho = Aplicar(combat, caster, sobre, spell, grade, efecto, round,
                                        aimedCell, sharedHealRoll);
                    // Keep the attempt even when an immovable target produced no
                    // movement outcome. Never turn this into damage or a client action.
                    if (sobre.TeamId == 1 && efecto.Delay <= 0 && hecho?.Mueve != true
                        && efecto.EffectId is EffectSupport.Push or EffectSupport.Pull or EffectSupport.PushWithoutDamage
                            or EffectSupport.PushToTargetCell or EffectSupport.PullToTargetCell
                            or EffectSupport.SwapPositions or 1021 or 1022
                        && combat.ChallengesFixed.Any(x => x.Id == 1058 || (x.Id == 1064 && caster.TeamId == 0)))
                        fuera.Add(new Outcome { Efecto = efecto, Sobre = sobre, Caster = caster, BlockedChallengeMove = true });
                    if (unaSolaVez)
                    {
                        if (hecho != null) fuera.Add(hecho);
                        break;
                    }
                    if (hecho == null) continue;
                    fuera.Add(hecho);

                    // Drawn in, a fighter whose own attitude marks him for it carries the mark
                    // for the rest of the cast: see MarksOfBeingDrawnIn.
                    if (hecho.Mueve && efecto.EffectId == EffectSupport.Pull && hecho.Sobre != null)
                    {
                        var marks = MarksOfBeingDrawnIn(combat, hecho.Sobre, round, depth);
                        if (marks != null)
                        {
                            fuera.AddRange(marks);
                            hecho.DrawnInAnswered = true;
                        }
                    }

                    // An effect can chain another spell: it is how the attitudes hook on.
                    //
                    // WHO casts the child and WHERE it is aimed come from the table above, the
                    // same way the new path reads it: a 792 is cast BY THE TARGET at itself, a
                    // 1160 by the parent caster AT the target. This used to hand every child to
                    // the parent caster at the parent's aimed cell, and that is how Mosquete's
                    // combo never reached the bomb: 20643 chained 20497 with the Tymador as its
                    // caster and "C" landed on him, not on the bomb; and 20643 itself was judged
                    // on the cell aimed at instead of the bomb's. Measured on the Mosquete
                    // capture: "jwe 300 f3=-16" -- the bomb -- casts 20497 on cell 274, its own.
                    if (hecho.HechizoEncadenado != 0)
                    {
                        // Delayed sub-casts wait like the rest of the family: monster spells
                        // (Conflicto Eterno's imp), Ouginak Rage's 13747 one round later -- it arms
                        // the turn-end removal only for the following turn, so beast form survives
                        // the turn in which it was gained and the whole next turn --, and the
                        // classes' too. El Tiempo Vuela's 13268, which takes its target back, waits
                        // for the caster's next turn: in its capture the three casts of one turn
                        // come out as three 13268 and their jwe 4 right behind his next jzc. Cast
                        // at once, the target went back the moment the spell was cast.
                        if (efecto.Delay > 0 && string.Equals(trigger, AlLanzar, StringComparison.OrdinalIgnoreCase))
                        {
                            var quienLoLanzaraLuego = Familia.TryGetValue(efecto.EffectId, out var comoEsperara)
                                                      && comoEsperara.LanzaElCandidato ? sobre : caster;
                            var delayedTarget = comoEsperara.Apunta == Apunta.AlLanzadorPadre ? caster : sobre;
                            fuera.Add(Pendiente(combat, quienLoLanzaraLuego, delayedTarget, spell, grade, efecto, round,
                                                critico: critical));
                            continue;
                        }

                        var lanzaElHijo = caster;
                        int casillaDelHijo = sobre.CellId;
                        if (Familia.TryGetValue(efecto.EffectId, out var comoEncadena))
                        {
                            if (comoEncadena.LanzaElCandidato) lanzaElHijo = sobre;
                            casillaDelHijo = comoEncadena.Apunta switch
                            {
                                Apunta.AlLanzadorPadre => caster.CellId,
                                Apunta.ALaCasillaDelPadre => aimedCell >= 0 ? aimedCell : sobre.CellId,
                                _ => sobre.CellId,
                            };
                        }
                        if (HoldBackUntilBorn(combat, fuera, efecto))
                        {
                            fuera.Add(new Outcome
                            {
                                Sobre = sobre, Caster = lanzaElHijo, Efecto = efecto, HeldChild = true,
                                HeldCaster = lanzaElHijo, HeldSpell = hecho.HechizoEncadenado,
                                HeldGrade = hecho.GradoEncadenado, HeldCell = casillaDelHijo, HeldCritical = critical,
                                HeldAim = comoEncadena.Apunta switch
                                {
                                    Apunta.AlLanzadorPadre => caster,
                                    Apunta.ALaCasillaDelPadre => null,
                                    _ => sobre,
                                },
                                HechizoOrigen = spell, NivelOrigen = grade,
                            });
                            continue;
                        }
                        var chainedBefore = combat.ChainedFrom;
                        combat.ChainedFrom = lanzaElHijo != caster ? caster : null;
                        try
                        {
                            fuera.AddRange(Resolver(combat, lanzaElHijo, hecho.HechizoEncadenado,
                                                    hecho.GradoEncadenado, sobre, AlLanzar, round,
                                                    NextDepth(combat, spell, grade, efecto, sobre, depth),
                                                    casillaDelHijo, critical,
                                                    nearestChainBudget,
                                                    bombasYaEstalladas: bombasYaEstalladas));
                        }
                        finally { combat.ChainedFrom = chainedBefore; }
                        var enganche = MarcaDeEnganche(lanzaElHijo, sobre,
                            new SpellEffect { EffectId = efecto.EffectId, DiceNum = hecho.HechizoEncadenado,
                                              DiceSide = hecho.GradoEncadenado, Triggers = AlLanzar });
                        if (enganche != null) fuera.Add(enganche);
                    }
                }
            }
            // The rows of THIS spell and grade carry the flag; a chained spell's rows were
            // flagged by its own resolution, on its own list.
            if (deLaListaCritica)
            {
                foreach (var o in fuera)
                {
                    if (o.HechizoOrigen == spell && o.NivelOrigen == grade) o.Critico = true;
                }
            }
            // Every outcome of this spell was cast by this caster, whether the branch that made it
            // said so or not: a child cast by its candidate -- Hell Mina's players, through a 792 --
            // was hooked in the name of the root caster, and its triggers fired as hers.
            foreach (var o in fuera)
            {
                if (o.Caster == null && o.HechizoOrigen == spell && o.NivelOrigen == grade) o.Caster = caster;
                // And aimed at this cell, the one its announcement names.
                if (o.CeldaDelLanzamiento < 0 && o.HechizoOrigen == spell && o.NivelOrigen == grade) o.CeldaDelLanzamiento = aimedCell;
            }
            combat.Telefrags = telefragsDeFuera;
            combat.SwapsOfTheCast = swapsDeFuera;
            combat.ReachedByTheChain = reachedDeFuera;
            combat.TeleportsFallidos = fallidosDeFuera;
            combat.CarriedAtCast = cargadoDeFuera;
            combat.CellsTheCastFound = foundOutside;
            combat.HalosTheCastFound = halosOutside;
            return fuera;
        }

        /// <summary>
        /// The starred tokens of a mask, which are conditions on the CASTER and not on the
        /// target. Read off Pinzas: the pick-up carries "*e3" and the throw "*E3", and 3 is the
        /// state of the one carrying -- the bomb being picked up is not, the bot throwing it
        /// is. The catalogue stars states (10,121 tokens), monster templates (1,163) and life
        /// thresholds (197). A lone "*i" asks for a summoned caster: the Summoning of Jelly
        /// («C,*i», spell 32732) takes a fifth of the life of the summoned jellies only («Les
        /// gelées invoquées ont 20% de PV en moins», Dofus pour les noobs). A lone "*m" asks for a
        /// monster that is nobody's summon: the Glass Crackler (11703) puts his first number on
        /// himself with «c,*m,*e903», and the copies he splits into, given one by him, are not to
        /// be born with the first as well -- they held two and three numbers at a time and split
        /// in two for each. In Ossuary, 29391 distinguishes a character or companion (*h,*d)
        /// from a monster (*m). A starred breed picks the character's tomb. Mixed groups
        /// containing other kinds still pass through.
        /// </summary>
        /// <remarks>
        /// Against the same snapshot as the targets' states when one is given: judged live, the
        /// throw of Pinzas would fire in the very cast that picked the bomb up.
        /// </remarks>
        internal static bool CasterQualifies(Fighter quienLanza, string mascara,
                                             IReadOnlyDictionary<Fighter, HashSet<int>> estados = null)
        {
            if (string.IsNullOrEmpty(mascara) || mascara.IndexOf('*') < 0) return true;
            IReadOnlySet<int> delLanzador = estados != null && estados.TryGetValue(quienLanza, out var alEmpezar)
                ? alEmpezar
                : quienLanza.Buffs.Estados as IReadOnlySet<int> ?? new HashSet<int>(quienLanza.Buffs.Estados);

            bool hasTemplate = false, matchesTemplate = false;
            var trozos = mascara.Split(',').Select(x => x.Trim()).ToList();
            if ((trozos.Contains("*h") || trozos.Contains("*d"))
                && !trozos.Any(x => x.Length == 2 && x[0] == '*' && x != "*h" && x != "*d"))
            {
                bool allowed = quienLanza.IsCompanion ? trozos.Contains("*d")
                    : !quienLanza.IsMonster && !quienLanza.NamedAsSummon && trozos.Contains("*h");
                if (!allowed) return false;
            }
            if (trozos.Contains("*i") && !quienLanza.EsInvocado
                && !trozos.Any(x => x.Length == 2 && x[0] == '*' && x[1] != 'i'))
                return false;
            if (trozos.Contains("*m") && (!quienLanza.IsMonster || quienLanza.NamedAsSummon)
                && !trozos.Any(x => x.Length == 2 && x[0] == '*' && x[1] != 'm'))
                return false;
            foreach (string t in trozos)
            {
                if (t.Length < 3 || t[0] != '*') continue;
                char letra = t[1];
                if (!int.TryParse(t.Substring(2), out int numero)) continue;
                switch (letra)
                {
                    case 'B': if (!quienLanza.IsCharacter || quienLanza.IsCompanion || quienLanza.Breed != numero) return false; break;
                    case 'E': if (!delLanzador.Contains(numero)) return false; break;
                    case 'e': if (delLanzador.Contains(numero)) return false; break;
                    case 'F':
                        hasTemplate = true;
                        matchesTemplate |= quienLanza.IsMonster && quienLanza.MonsterId == numero;
                        break;
                    case 'f': if (quienLanza.IsMonster && quienLanza.MonsterId == numero) return false; break;
                    case 'V': if (!LifeUnder(quienLanza, numero)) return false; break;
                    case 'v': if (LifeUnder(quienLanza, numero)) return false; break;
                }
            }
            return !hasTemplate || matchesTemplate;
        }

        /// <summary>
        /// Where a behaviour spell takes its caster as the fight starts -- the fixed cell of a
        /// teleport (4) it casts on itself -- and the cells round it it lays his body on (a 2960 of
        /// his own whose spell is a 2191), following its casts (792) made on the cast; -1 and none
        /// for a behaviour that does neither. The Cólera de la Protectora's (32881): cell 261 and
        /// the eight round it.
        /// </summary>
        internal static (int Home, List<int> Body) WhereTheBehaviourStands(int spell, int grade)
        {
            int home = -1;
            var body = new List<int>();
            var walked = new HashSet<(int, int)>();
            void Walk(int hechizo, int grado, int hondo)
            {
                if (hondo > 4 || hechizo <= 0 || !walked.Add((hechizo, grado))) return;
                foreach (var e in SpellEffects.De(hechizo, grado))
                {
                    if (!e.Triggers.Split('|').Contains(AlLanzar)) continue;
                    if (e.EffectId == Teletransportar && e.Forma == FormaDeCeldasFijas && e.CeldasFijas.Count > 0)
                    {
                        if (home < 0) home = e.CeldasFijas[0];
                    }
                    else if (e.EffectId == EffectSupport.CastSpell && OnlyTheCaster(e.TargetMask))
                        Walk(e.DiceNum, Math.Max(1, e.DiceSide), hondo + 1);
                    else if (e.EffectId == 2960 && e.Forma == FormaDeCeldasFijas && OnlyTheCaster(e.TargetMask)
                             && SpellEffects.De(e.DiceNum, Math.Max(1, e.DiceSide)).Any(x => x.EffectId == EffectSupport.CreateHitbox))
                        body.AddRange(e.CeldasFijas.Where(c => !body.Contains(c)));
                }
            }
            Walk(spell, grade, 0);
            return (home, body);
        }

        /// <summary>Whether a mask's one target is the caster: "C", and conditions besides it.</summary>
        internal static bool OnlyTheCaster(string mask)
        {
            if (string.IsNullOrEmpty(mask)) return false;
            var tokens = mask.Split(',').Select(t => t.Trim()).ToList();
            return tokens.Contains("C") && !tokens.Any(t => t.Length == 1 && t != "C");
        }

        /// <summary>
        /// Whether a row that puts something on the ground is the caster's to play when its mask names
        /// nobody but him (C): its states and its monster are then his, as they are for a row that
        /// touches him.
        /// </summary>
        /// <remarks>
        /// Of the four wheels of «Ce qui a été» (2050), which change places under each other, only the
        /// one «Síguelo con la Mirada» has marked lays the red glyph to be followed (11696, «2022 on
        /// C,E879»); the ground had no target to judge and each of the four laid its own. The six big
        /// llamas of «Quemadura celestial» (11661, «181 5520 on C,F5447») share one spell the same way,
        /// a row for each to call its own small one. 50000 is no monster: the rows that name it only
        /// draw (31184's glyph). A mask that also names others speaks of whoever the zone or the glyph
        /// catches, and is left to them.
        /// </remarks>
        internal static bool TheRowIsTheCasters(Fighter caster, string mask,
                                                IReadOnlyDictionary<Fighter, HashSet<int>> statesAtTheStart = null)
        {
            if (string.IsNullOrEmpty(mask)) return true;
            var tokens = mask.Split(',').Select(t => t.Trim()).ToList();
            if (!tokens.Contains("C") || tokens.Any(t => t.Length == 1 && t != "C")) return true;
            bool Carries(int state) => statesAtTheStart != null && statesAtTheStart.TryGetValue(caster, out var had)
                ? had.Contains(state) : caster.Buffs.TieneEstado(state);
            bool named = false, isOne = false;
            foreach (string token in tokens)
            {
                bool starred = token.StartsWith('*');
                string own = starred ? token.Substring(1) : token;
                if (own.Length < 2 || !int.TryParse(own.AsSpan(1), out int number)) continue;
                switch (own[0])
                {
                    case 'E' when !starred && !Carries(number): return false;
                    case 'e' when !starred && Carries(number): return false;
                    case 'F' when number != DrawnOnly:
                        named = true;
                        isOne |= caster.IsMonster && caster.MonsterId == number;
                        break;
                }
            }
            return !named || isOne;
        }

        /// <summary>The template number of the rows that only draw; no monster has it.</summary>
        private const int DrawnOnly = 50000;

        /// <summary>
        /// Who an effect reaches, according to its mask.
        ///
        ///   C          whoever casts it
        ///   c          whoever casts it, if he is in the zone
        ///   a, A       those of one's own side -- the caster included -- and those opposite
        ///   g          those of one's own side without the caster
        ///   i, I  j, J the summons, of one's own side and opposite
        ///   l, L       the players, of one's own side and opposite
        ///   m, M       the monsters that are not summons, likewise
        ///   P, p       (on a summon) the caster's, somebody else's
        ///   h          the caster's summoner
        ///   O          the one whose blow set the spell off, wherever he stands
        ///   e&lt;N&gt;      only if he does NOT carry state N
        ///   E&lt;N&gt;      only if he DOES carry it
        ///   F&lt;N&gt; f&lt;N&gt;  only if he is, or is not, monster N
        ///   V&lt;N&gt; v&lt;N&gt;  only with less, or not less, than N % life
        ///   H          the enemy characters, as L
        ///   T, W, U    the telefragged, the teleport that found no cell, the one just summoned
        ///   B&lt;N&gt; b&lt;N&gt;  a character of class N, or anybody who is not one
        ///   PB, pb     with shield points, or without
        ///   R, r       the cast went through a portal, or did not
        ///   K          the one the caster carried as the spell began
        ///   o, u       the one who set the spell off -- u the summon whose coming did -- in the zone
        ///   D, d       the companions, which this build does not field; x an empty cell
        ///
        /// A letter this engine does not read is let through, never fallen back on the target.
        /// </summary>
        /// <summary>
        /// Whether a row of <paramref name="quienLanza"/>'s, aimed at <paramref name="quien"/>'s own
        /// cell, names him -- his side, his kind, his states, as the mask reads them.
        /// </summary>
        internal static bool LeNombra(FightInstance combate, Fighter quienLanza, Fighter quien, SpellEffect efecto,
                                      int desde = -1)
            => AQuien(combate, quienLanza, quien, efecto, desde >= 0 ? desde : quien.CellId).Contains(quien);

        /// <summary>
        /// The spell whose rows are being resolved (Resolver), so that a fighter immune to it is
        /// nobody its rows can name: Otomai's toxin immunity potion (19507) leaves Toxina's
        /// Toxinistrose no hold on its holder, neither a hit nor a poison set to tick
        /// (Fighter.SpellImmunities). Resolver is synchronous, so the thread carries it.
        /// </summary>
        [ThreadStatic] private static int _spellOfTheRows;

        /// <summary>The grade of <see cref="_spellOfTheRows"/>: whether its level goes through prisons (EnLaZona).</summary>
        [ThreadStatic] private static int _gradeOfTheRows;

        private static IEnumerable<Fighter> AQuien(FightInstance combate, Fighter quienLanza,
                                                   Fighter objetivo, SpellEffect efecto,
                                                   int celdaApuntada = -1,
                                                   IReadOnlyDictionary<Fighter, HashSet<int>> estados = null,
                                                   IReadOnlyDictionary<Fighter, int> celdas = null,
                                                   bool soloAlObjetivo = false,
                                                   bool includeDeadTarget = false,
                                                   int lineFrom = -1)
        {
            var named = NamedByTheMask(combate, quienLanza, objetivo, efecto, celdaApuntada, estados, celdas,
                                       soloAlObjetivo, includeDeadTarget, lineFrom);
            // Even map-wide effects such as Diffraction stay in the caster's jail.
            // The central scene still needs to run its staging scripts.
            if (GuildRaidReina.InJailPhase(combate) && quienLanza != null &&
                GuildRaidReina.JailAt(quienLanza.CellId) is { } jail)
                named = named.Where(f => f == null || jail.Cells.Contains(f.CellId));
            int spell = _spellOfTheRows;
            return spell == 0 ? named
                : named.Where(f => f == null || (!f.SpellImmunities.Contains(spell) && !ImmuneToTheSpell(f, spell, combate.RoundNumber)));
        }

        private static IEnumerable<Fighter> NamedByTheMask(FightInstance combate, Fighter quienLanza,
                                                   Fighter objetivo, SpellEffect efecto,
                                                   int celdaApuntada,
                                                   IReadOnlyDictionary<Fighter, HashSet<int>> estados,
                                                   IReadOnlyDictionary<Fighter, int> celdas,
                                                   bool soloAlObjetivo,
                                                   bool includeDeadTarget,
                                                   int lineFrom = -1)
        {
            var mascara = efecto.TargetMask ?? "";

            // Setting one's own glyphs or runes off is the caster's doing, wherever the zone was
            // aimed and wherever he stood as the spell landed: Trashumancia teleports the Feca onto
            // the aimed cell and then sets off the glyphs he lands in, on "a,A" at that cell.
            // Judged where he stood before the jump, it found nobody and no glyph ever went off.
            if (efecto.EffectId is ActivaLosGlifos or ActivaLasRunas)
            {
                if (CasterQualifies(quienLanza, mascara, estados)) yield return quienLanza;
                yield break;
            }
            // Setting the traps of a zone off is the caster's doing too; its mask names whom the
            // zone is aimed at (Busca's "A"), and the traps go off on whoever stands in them.
            if (efecto.EffectId == ActivaLasTrampas)
            {
                yield return quienLanza;
                yield break;
            }

            bool alLanzador = false, aLosMios = false, aLosDeEnfrente = false, aLosOtrosAliados = false;
            bool ownSummonsOnly = false, notOwnSummons = false, alInvocador = false;
            bool alAtacante = false;
            bool soloTelefragueados = false, soloTeleportFallido = false, soloLoInvocado = false;
            bool soloEncerrados = false;

            // The kinds of fighter a letter names, by side: the lower case is the caster's side
            // and the upper case the other one. c is the caster himself, when he stands in the
            // zone.
            bool alLanzadorEnLaZona = false;
            bool aInvocacionesAliadas = false, aInvocacionesEnemigas = false;
            bool aJugadoresAliados = false, aJugadoresEnemigos = false;
            bool aMonstruosAliados = false, aMonstruosEnemigos = false;
            var pideEstado = new List<int>();
            var pideNoEstado = new List<int>();
            var requiredMonsterTemplates = new List<int>();
            var excludedMonsterTemplates = new List<int>();
            var lifeBelow = new List<int>();       // V<n>: life strictly under n% of the maximum
            var lifeNotBelow = new List<int>();    // v<n>: life at n% or above
            var requiredBreeds = new List<int>();  // B<n>: a character of that class
            var excludedBreeds = new List<int>();  // b<n>: anybody who is not one
            bool withShield = false, withoutShield = false;
            bool throughPortal = false, notThroughPortal = false;
            bool theCarried = false, theAttackerInTheZone = false;
            bool theScene = false, theDefenders = false, theAttackers = false;

            foreach (var trozo in mascara.Split(','))
            {
                string t = trozo.Trim();
                if (t.Length == 0) continue;

                // A star puts the condition on the CASTER instead of on the target; those are
                // judged apart, in CasterQualifies.
                if (t[0] == '*') continue;
                if (t == "C") { alLanzador = true; continue; }

                // Sce, Def, Atq: the letters of the fights scripted from their SCENE, a carrier of
                // neither side (FightInstance.SceneStandIn). Sce is the scene, wherever the zone
                // looks, like C; Def and Atq are the defenders' and the attackers' sides. The
                // Santuario's Vigilante watches "EK:Def,A,F8285" and frees itself on "Def,A,F8318";
                // its "Atq,A" ends the fight for the players and "a,A,Atq,Def" is everybody.
                if (t == "Sce") { theScene = true; continue; }
                if (t == "Def") { theDefenders = true; continue; }
                if (t == "Atq") { theAttackers = true; continue; }

                // PB / pb: the target holds shield points, or holds none. Flecha Percutiente
                // writes its two dice so -- 31-34 on "A,pb", 35-39 on "A,PB" -- and its sheet
                // says why: "los daños ... son mayores en los objetivos que tienen escudo".
                if (t == "PB") { withShield = true; continue; }
                if (t == "pb") { withoutShield = true; continue; }

                // R / r: the cast went through a portal, or did not. The Selatrop's sheets say it
                // row by row -- Afrenta "aumenta también el alcance del lanzador si el hechizo se
                // proyecta por un portal" on "C,R", Audacia's step forward "no se aplica si el
                // hechizo se proyecta a través de un portal" on "a,A,r". What projects a cast is
                // the portal network; the fight says whether this one went through it.
                if (t == "R") { throughPortal = true; continue; }
                if (t == "r") { notThroughPortal = true; continue; }

                // K: the one the caster carries -- carried when the spell began, wherever he is
                // when the row lands. Every Pandawa throw names him so: Aguardiente "lanza al
                // objetivo, cura a los aliados y ocasiona daños ... en zona" heals "a,K" and hits
                // "A,K" next to its zone rows, and Vértigo "reduce los daños finales ... de la
                // entidad portada" on "l,m,K".
                if (t == "K") { theCarried = true; continue; }

                // o: whoever set the spell off, like O, but only when the zone covers him.
                // Escudo Elemental "aplica un estado elemental sobre el atacante" through a 1160 on
                // "A,o" in a circle of 63. Inferred from that sheet: no capture shows the two
                // letters apart.
                if (t == "o") { theAttackerInTheZone = true; continue; }

                // u: the summon whose coming set the spell off -- the fight's CI hands it over as
                // the one who set it off. Pacto Bestial's and Caja de Herramientas' rows under CI
                // name it next to "j,P" and "i,P" on the whole map: the new one of the caster's
                // summons, which their sheets say they reach ("presentes y futuras"). Inferred.
                if (t == "u") { theAttackerInTheZone = true; continue; }

                // x: an empty cell. It rides on effects that go to the ground -- Palabra
                // Alquímica's "181 on x" puts its flask there -- and those never ask this method
                // for anybody. Inferred: the two class rows that write it are a summon and a
                // teleport, both aimed at a free cell.
                if (t == "x") continue;

                // D / d: the companions, the controlled fighters that are neither characters nor
                // monsters nor summons. Terraplenado splits its blows between "h,m,d,H,M,D" and
                // "j,J" -- "los daños son mayores sobre las invocaciones" -- so d is no summon;
                // "canEndFight" and the challenge validations cast on "h,d"; Pekegüino's Consuelo
                // counts "cada luchador aliado" on "h,m,d". Inferred. This build fields no
                // companions, so the letters name nobody.
                if (t == "D" || t == "d") continue;

                // B<n> / b<n>: a character of class n, or anybody who is not one -- the case rule
                // of F/f and E/e. Disparos Lejanos gives range on "g,b9" and its sheet says to
                // whom: "a los aliados (excepto ocras)"; Traición casts one spell per enemy class,
                // on "A,B16", "A,B6", "A,B7"...
                if (t.Length > 1 && (t[0] == 'B' || t[0] == 'b') && int.TryParse(t.Substring(1), out int breed))
                {
                    if (t[0] == 'B') requiredBreeds.Add(breed); else excludedBreeds.Add(breed);
                    continue;
                }

                // LOWER CASE AND UPPER CASE ARE NOT THE SAME: "a" is one's own side and "A" the opposite
                // one. Both were in the same bucket, and that did absurd things. Tiro de Repliegue, for
                // instance, carries a 1041 "Moves back" with mask "A" and a 1042 "Moves forward" with
                // "a": not telling them apart both were met, the caster moved two cells back and two
                // forward, and the net displacement was zero. In the log it could be seen as it was,
                // there and back to the same cell.
                //
                // It holds across the whole database: damage effects 96-100 carry only "A" or "a,A" --
                // more than six thousand -- and heal 108 carries "a", "C" or "g".
                if (t == "a") { aLosMios = true; continue; }
                if (t == "A") { aLosDeEnfrente = true; continue; }

                // g: THE OTHER ALLIES -- the caster's side without the caster. It was read as
                // "the allied summons", and the Baliza de Supervivencia's "cura a todos los
                // aliados" healed no Ocra. The catalogue says allies: of the 74 class spells
                // whose sheet describes a bare "g", 62 say "aliados" and one "invocación" --
                // "da 1 PA a los aliados en contacto", "cura a sus aliados alineados con él" --
                // and the spells that "no afectan al lanzador" write "g,A" where the ones that
                // do write "a,A".
                if (t == "g") { aLosOtrosAliados = true; continue; }

                // Multiple uppercase F entries are alternatives. Fulminating Arrow uses this to
                // mark either Cra beacon template while excluding ordinary allies.
                if (t.Length > 1 && t[0] == 'F' &&
                    int.TryParse(t.Substring(1), out int monsterTemplate))
                {
                    requiredMonsterTemplates.Add(monsterTemplate);
                    continue;
                }

                // f<n> is the exclusion, the same case rule as E/e and V/v. Patada's second
                // push -- "A,f3112,f3113,f3114,f5161,f5163,f5162,g", the enemies and the allied
                // summons that are NOT bombs -- was reaching the bombs too, so a bomb got the
                // one-cell push on top of its own ring push.
                if (t.Length > 1 && t[0] == 'f' &&
                    int.TryParse(t.Substring(1), out int excludedTemplate))
                {
                    excludedMonsterTemplates.Add(excludedTemplate);
                    continue;
                }

                // P: a summon has to be THE CASTER'S; p: it has to be somebody else's. Neither
                // letter says anything about a fighter who is not a summon. The whole Tymador
                // kit is written on it -- "a,P,F3112,..." is "las bombas del lanzador" in Patada,
                // Kabúm, Mosquete and Polvo, and "a,A,p,F3112,..." is everybody else's bombs,
                // pushed one cell -- and three cases pin the reading down:
                //
                //   Patada       the caster's bomb takes the ring push of three and NOT the
                //                one-cell push of "a,A,p,F3112": p keeps his own out
                //   Chute        "una invocación del lanzador" is "i,P": a summon, and his
                //   Encendimiento "h,P" lands the +1 AP cost on the bomb's OWNER, who is no
                //                summon at all: P lets him through
                //
                // So it is a condition on summons, not a category of its own.
                if (t == "P") { ownSummonsOnly = true; continue; }
                if (t == "p") { notOwnSummons = true; continue; }

                // h: the caster's side's characters, as CumpleLaMascara reads it -- Terraplenado's
                // "h,m,d,H,M,D" is everybody but the summons, Consuelo counts "cada luchador
                // aliado" on "h,m,d", and Agrupación "obliga a todos los luchadores aliados a
                // desplazarse" on it. It reached only the caster's summoner, which is how a bomb's
                // Encendimiento reaches the Tymador -- the capture's jxm of effect 296 is cast by
                // bomb -9 on the player --, and the summoner is still reached: he is one of them.
                if (t == "h") { alInvocador = true; aJugadoresAliados = true; continue; }

                // THE KINDS, IN TWO CASES. The catalogue pairs a lower-case letter with an
                // upper-case one and the sheets say which side each is:
                //
                //   i / I   the summons. "i,P" is "una invocación del lanzador" (Chute), and
                //           Látigo's "aumenta los PM del objetivo si es una invocación aliada"
                //           carries a bare "i": the lower case is the caster's side. It was
                //           read as both sides, which P happened to narrow in every measured
                //           case.
                //   j / J   also summons: Concentración pays its "daños mayores sobre las
                //           invocaciones" on "J,j", Coraza halves its shield "en las
                //           invocaciones" on "j", Desinvocación "dobla los daños con las
                //           invocaciones" on "J,...,j". What tells j from i is not written
                //           anywhere in the sheets, so they are read alike.
                //   l / L   the players. Caja de Herramientas casts on "l" what it does "al
                //           aliado objetivo" and his summons, Ghulificación puts its state on
                //           "L", and the damage rows that are NOT for summons -- Concentración's
                //           "L,M,l,m,c", Obsolescencia's "l,m,L,M" -- name them next to the
                //           monsters.
                //   m / M   the monsters that are nobody's summon, the other half of those rows.
                //   c       the caster, only when he stands in the zone -- Acumulación's "en el
                //           lanzador" and Vitalidad's "la vitalidad es mayor en el lanzador"
                //           are rows with "c" that the caster gets by casting on himself, and
                //           Flecha Asaltante's "950 mask c" lands on the Ocra in its capture
                //           when he is one cell from the aimed cell, inside its Q1. C reaches
                //           him wherever he is.
                //
                // H, D and their lower cases go with these in the monster spells ("H,M,D",
                // "h,m,d") and are not read: what tells H from L is not written down.
                if (t == "i" || t == "j") { aInvocacionesAliadas = true; continue; }
                if (t == "I" || t == "J") { aInvocacionesEnemigas = true; continue; }
                if (t == "l") { aJugadoresAliados = true; continue; }
                if (t == "L") { aJugadoresEnemigos = true; continue; }

                // H: the enemy CHARACTERS, the monster spells' name for what the class spells
                // write L -- "H,M,D" is characters, monsters and summons, the three kinds of the
                // other side. Hell Mina hands her elements out on a bare "H". The lower case is not
                // read so: h is the caster's summoner, on which the Rogue's bombs stand.
                if (t == "H") { aJugadoresEnemigos = true; continue; }
                if (t == "m") { aMonstruosAliados = true; continue; }
                if (t == "M") { aMonstruosEnemigos = true; continue; }
                if (t == "c") { alLanzadorEnLaZona = true; continue; }

                // O: whoever dealt the blow that set the spell off, wherever he stands, and
                // NOBODY ELSE -- the other letters then say which sides and states of his the
                // effect takes. Read off Remisión's capture: its push is "a,A,O,e3795" on a
                // spell cast at the bearer's own cell, and the one pushed is the Tymador who
                // had just hit him in melee from a cell the zone never touches, the bearer
                // himself untouched. And off Cutícula Repulsiva, whose own pushes carry
                // "a,A,O" under the instant trigger: with nobody attacking at the cast, they
                // push nobody.
                if (t == "O") { alAtacante = true; continue; }

                // T: the ones this spell has just telefragged -- swapped by one of its teleports.
                // Krosmoglob's Finta says it in words: "aumenta los PA de Krosmoglob y de un aliado
                // si han intercambiado su posición mediante una teletransportación", on "a,T".
                // W: the ones a teleport of this spell could not land -- the mirror cell off the
                // board. It is what makes Kontatrás's clock do what the guide says, "if a required
                // symmetric cell does not exist, the fight ends with all characters dead": Época's
                // kill on "A,F3416,W" and Área Temporal's on "A,W". No sheet spells it out.
                if (t == "T") { soloTelefragueados = true; continue; }
                if (t == "W") { soloTeleportFallido = true; continue; }

                // U: the fighter this very cast summoned or brought back -- 192 of the 201 levels
                // that write it also summon or revive. It is applied by the fight to the one that
                // came out (FightHandler), never here: read here, "a,U" became "a" and Tal Kasha's
                // "-1 MP on a,U" drained every fighter on the board each turn.
                if (t == "U") { soloLoInvocado = true; continue; }

                // PR: somebody in a prison, the Reina's jails' -- carrying a jail's marker
                // (GuildRaidReina.Jailed). Let through, it had her end-of-fight check take everybody.
                if (t == "PR") { soloEncerrados = true; continue; }

                if (t.Length > 1 && (t[0] == 'e' || t[0] == 'E') && int.TryParse(t.Substring(1), out int estado))
                {
                    if (t[0] == 'E') pideEstado.Add(estado); else pideNoEstado.Add(estado);
                    continue;
                }

                // LIFE THRESHOLDS. 1,100 uses across the catalogue and, until now, silently
                // ignored -- and an ignored condition is a condition met. That is how the Silver
                // Dofus healed the Ocra to full at the start of EVERY turn: its trigger is
                // "C,V20", the sheet says "cuando el portador tiene menos de un 20% de vida",
                // and the engine never looked.
                //
                // The letter follows the same case rule as F/f and E/e, measured on Ataque Mortal
                // ("danos mayores en objetivos con menos del 50%"): the big die, 54-60, carries
                // V50 and the small one, 43-48, carries v50. So V<n> is life UNDER n percent and
                // v<n> is the complement.
                if (t.Length > 1 && (t[0] == 'V' || t[0] == 'v') && int.TryParse(t.Substring(1), out int pct))
                {
                    if (t[0] == 'V') lifeBelow.Add(pct); else lifeNotBelow.Add(pct);
                }
            }

            // Against the same snapshot as the targets' states: Pinzas carries the pick-up and
            // the throw in one grade, "*e3" and "*E3", and judged live the throw would fire in
            // the very cast that picked the bomb up.
            // A scene's "a" and "A" are read against a carrier of neither side: with Def or Atq
            // there, the side letters are those, and "a" and "A" add nobody.
            if (theDefenders || theAttackers) aLosMios = aLosDeEnfrente = false;

            if (!CasterQualifies(quienLanza, mascara, estados)) yield break;
            if (!SpellHalos.CasterMeets(combate, quienLanza, mascara)) yield break;
            if (soloLoInvocado && !soloAlObjetivo) yield break;
            if (throughPortal && !combate.CastThroughPortal) yield break;
            if (notThroughPortal && combate.CastThroughPortal) yield break;

            var candidatos = new List<Fighter>();

            // K: the one the caster carried as the spell began. Like O, a named fighter: the
            // sides of the mask say whether the row takes him, and the zone is not consulted.
            if (theCarried)
            {
                long carried = combate.CarriedAtCast.Caster == quienLanza.Id && combate.CarriedAtCast.Carried != 0
                    ? combate.CarriedAtCast.Carried
                    : quienLanza.Carrying;
                var llevado = carried != 0 ? combate.Buscar(carried) : null;
                if (llevado == null || !llevado.IsAlive) yield break;
                bool deLosSuyos = llevado.TeamId == quienLanza.TeamId;
                // The kind letters say it too: Vertigo is on "l,m,K", a character or a monster of the
                // carrier's own side. «pandawa-pandikulacion» and «pandawa-camilla» lift enemies, cast it
                // (32176) and put none of its rows on them. Taken for no side at all, it went on whoever
                // he lifted.
                bool algunLado = aLosMios || aLosDeEnfrente || aLosOtrosAliados
                              || aJugadoresAliados || aJugadoresEnemigos || aMonstruosAliados || aMonstruosEnemigos
                              || aInvocacionesAliadas || aInvocacionesEnemigas;
                bool leVale = !algunLado || EsDeLaClase(llevado, deLosSuyos)
                           || (aLosMios && deLosSuyos) || (aLosDeEnfrente && !deLosSuyos)
                           || (aLosOtrosAliados && deLosSuyos && llevado != quienLanza);
                if (!leVale) yield break;
                candidatos.Add(llevado);
                aLosMios = aLosDeEnfrente = aLosOtrosAliados = alLanzador = alInvocador = false;
                alLanzadorEnLaZona = aInvocacionesAliadas = aInvocacionesEnemigas = false;
                aJugadoresAliados = aJugadoresEnemigos = aMonstruosAliados = aMonstruosEnemigos = false;
                theScene = theDefenders = theAttackers = false;
            }

            // An ARMED row going off: it is the bearer's -- or, with an O, the one who set it
            // off's -- and nobody else's. Its sides and its zone were read when it was armed.
            if (soloAlObjetivo)
            {
                var unico = alAtacante || theAttackerInTheZone ? combate.TriggeringAttacker : objetivo;
                if (unico != null && unico.IsAlive) candidatos.Add(unico);
                aLosMios = aLosDeEnfrente = aLosOtrosAliados = alLanzador = alInvocador = alAtacante = false;
                alLanzadorEnLaZona = aInvocacionesAliadas = aInvocacionesEnemigas = false;
                aJugadoresAliados = aJugadoresEnemigos = aMonstruosAliados = aMonstruosEnemigos = false;
                theScene = theDefenders = theAttackers = false;
            }

            // With an O the candidate is the attacker and nobody else; without an attacker at
            // hand -- the cast itself, a turn trigger -- the effect touches no one.
            if (alAtacante)
            {
                var atacante = combate.TriggeringAttacker;
                if (atacante == null || !atacante.IsAlive) yield break;
                bool deLosSuyos = atacante.TeamId == quienLanza.TeamId;
                // "h,O": the attacker, when he is the caster's summoner. Dispersión, the Xelor's
                // cómplice, returns a blow only "si su atacante es su invocador".
                bool leVale = (aLosMios && deLosSuyos) || (aLosDeEnfrente && !deLosSuyos)
                           || (alLanzador && atacante == quienLanza)
                           || (aLosOtrosAliados && deLosSuyos && atacante != quienLanza)
                           || (alInvocador && quienLanza.EsInvocado && atacante.Id == quienLanza.Invocador)
                           || EsDeLaClase(atacante, deLosSuyos);
                if (!leVale) yield break;
                candidatos.Add(atacante);
                aLosMios = aLosDeEnfrente = aLosOtrosAliados = alLanzador = alInvocador = false;
                alLanzadorEnLaZona = aInvocacionesAliadas = aInvocacionesEnemigas = false;
                aJugadoresAliados = aJugadoresEnemigos = aMonstruosAliados = aMonstruosEnemigos = false;
                theScene = theDefenders = theAttackers = false;
            }

            // Whether one of the kind letters names this fighter, on his side.
            bool EsDeLaClase(Fighter quien, bool suyo)
            {
                bool esInvocado = quien.NamedAsSummon;
                bool esMonstruo = quien.IsMonster && !esInvocado;
                bool esJugador = !quien.IsMonster && !esInvocado;
                return (alLanzadorEnLaZona && quien == quienLanza)
                    || (aInvocacionesAliadas && esInvocado && suyo)
                    || (aInvocacionesEnemigas && esInvocado && !suyo)
                    || (aJugadoresAliados && esJugador && suyo)
                    || (aJugadoresEnemigos && esJugador && !suyo)
                    || (aMonstruosAliados && esMonstruo && suyo && quien != quienLanza)
                    || (aMonstruosEnemigos && esMonstruo && !suyo);
            }

            bool algunaClase = alLanzadorEnLaZona || aInvocacionesAliadas || aInvocacionesEnemigas
                            || aJugadoresAliados || aJugadoresEnemigos
                            || aMonstruosAliados || aMonstruosEnemigos;

            if (alLanzador) candidatos.Add(quienLanza);
            if (alInvocador && quienLanza.EsInvocado)
            {
                var invocador = combate.Buscar(quienLanza.Invocador);
                if (invocador != null && invocador.IsAlive && !candidatos.Contains(invocador)) candidatos.Add(invocador);
            }

            if (theScene && TheScene(combate, quienLanza, efecto) is { } escena && !candidatos.Contains(escena))
                candidatos.Add(escena);

            if (!soloAlObjetivo && (aLosMios || aLosDeEnfrente || aLosOtrosAliados || algunaClase
                                    || theDefenders || theAttackers))
            {
                // The zone: the effect says in what SHAPE it takes the ground around the aimed cell --
                // a point, a circle of radius two, a cross -- and it reaches everybody standing on it
                // WHO meets the mask.
                // The telefragged are named by the telefrag, not by the ground: they are the ones
                // who swapped, wherever the swap left them. Read off Reloj de Bolsillo, whose
                // "+100 damage" on "a,T" goes, in the guide, to the character the Count swapped
                // with -- standing by then on the cell the Count left, not where the zone looked.
                var enJuego = soloTelefragueados
                    ? combate.Telefrags.Keys.Select(combate.Buscar).Where(f => f != null && f.IsAlive).ToList()
                    : soloTeleportFallido
                        ? combate.TeleportsFallidos.Select(combate.Buscar).Where(f => f != null && f.IsAlive).ToList()
                        : EnLaZona(combate, quienLanza, objetivo, efecto, celdaApuntada, celdas,
                                   includeDeadTarget, lineFrom);
                foreach (var quien in enJuego)
                {
                    // The one the caster carried as the spell began is no part of a zone that leaves
                    // the carried out, though the throw has set him down in it.
                    if (efecto.LeavesTheCarriedOut && combate.CarriedAtCast.Caster == quienLanza.Id
                        && combate.CarriedAtCast.Carried == quien.Id) continue;

                    bool suyo = quien.TeamId == quienLanza.TeamId;

                    bool leToca = (aLosMios && suyo)
                               || (aLosDeEnfrente && !suyo)
                               || (aLosOtrosAliados && suyo && quien != quienLanza)
                               || (theDefenders && quien.TeamId == FightInstance.Rojos)
                               || (theAttackers && quien.TeamId == FightInstance.Azules)
                               || EsDeLaClase(quien, suyo);
                    if (!leToca) continue;

                    if (!candidatos.Contains(quien)) candidatos.Add(quien);
                }

                // The caster IS one of his own allies: "a" reaches him when he stands in the
                // zone. It used to take him out -- "para eso está la C" -- and that is what
                // left Kabúm without its state: cast at his own cell, its "a" of a cross of two
                // is meant for him first. Measured in the Kabúm capture: the 950 with state 92
                // lands on the caster, cast at 301 with him on 301. The catalogue says the
                // same from the other side: the spells that must not touch their caster --
                // Karadura, Aversión, Silbo, "No afecta al lanzador" -- do not write "a" at
                // all, they write "g,A", the allied summons and the enemies.
            }

            // o: of everybody the zone and the sides named, the one who set the spell off.
            if (theAttackerInTheZone)
            {
                var atacante = combate.TriggeringAttacker;
                candidatos.RemoveAll(c => atacante == null || c != atacante);
            }

            // Without a mask, at the cast's target. But if the mask says something this engine
            // cannot read yet -- "P" the players, "F434" a family of creatures -- it does NOT fall back
            // on the target: it is let through. Falling back on the target, Flecha Voraz hit TWICE.
            if (candidatos.Count == 0 && mascara.Trim().Length == 0)
            {
                candidatos.Add(objetivo ?? quienLanza);
            }

            foreach (var quien in candidatos)
            {
                if (quien == null) continue;
                // Struck down by an earlier row of this cast: no longer anybody's target.
                if (quien != quienLanza && combate.StruckDownThisCast.Contains(quien.Id)) continue;
                // Brought out by an earlier row of this very cast: an immediate row picks among
                // those who were there as it went off. Rows written for the newborn ("U") and
                // delayed ones (a summon's lifetime, 25753's "strike down after a round") reach it.
                if (!soloLoInvocado && efecto.Delay == 0
                    && combate.NewbornsOutOfReach?.Contains(quien.Id) == true) continue;
                IReadOnlySet<int> susEstados = estados != null && estados.TryGetValue(quien, out var alEntrar)
                    ? alEntrar
                    : quien.Buffs.Estados as IReadOnlySet<int> ?? new HashSet<int>(quien.Buffs.Estados);
                bool vale = true;
                if (requiredMonsterTemplates.Count > 0 &&
                    (!quien.IsMonster || !requiredMonsterTemplates.Contains(quien.MonsterId)))
                {
                    vale = false;
                }
                if (quien.IsMonster && excludedMonsterTemplates.Contains(quien.MonsterId)) vale = false;
                if (quien.EsInvocado)
                {
                    // "Del lanzador" seen from a summon means its master's: the Tymobot's Pinzas
                    // carry "a,P,F3112" and pick up the Tymador's bombs, which the bot never
                    // summoned. So a summon casting P reaches what its summoner summoned.
                    long amo = quienLanza.EsInvocado ? quienLanza.Invocador : quienLanza.Id;
                    bool delLanzador = quien.Invocador == amo;
                    if (ownSummonsOnly && !delLanzador) vale = false;
                    if (notOwnSummons && delLanzador) vale = false;
                }
                // A character and P: only the summoner of the summon casting -- Encendimiento's
                // "h,P" from a bomb lands on its Tymador. Anybody else is not the caster's, and
                // let through, he met both of the Eniripsa's ánimo branches, "a,p" for the
                // characters and "a,P,f7371,f7370" for her summons: the bonus twice, +4 AP.
                // And a summoner his summon made cast on himself: the Venerable Durmiente's
                // mount, dying, has him cast 31358 "a,P,F8047" -- P read from the mount.
                else if (ownSummonsOnly && !(quienLanza.EsInvocado && quien.Id == quienLanza.Invocador)
                         && !(quien == quienLanza && combate.ChainedFrom is { EsInvocado: true } summon
                              && summon.Invocador == quien.Id)
                         && !OfTheSameGroup(quienLanza, quien, requiredMonsterTemplates)
                         && !TheSummonerHimself(quienLanza, quien)) vale = false;
                foreach (int estado in pideEstado) if (!susEstados.Contains(estado)) vale = false;
                foreach (int estado in pideNoEstado) if (susEstados.Contains(estado)) vale = false;
                foreach (int pct in lifeBelow) if (!LifeUnder(quien, pct)) vale = false;
                foreach (int pct in lifeNotBelow) if (LifeUnder(quien, pct)) vale = false;

                // A class is a character's: a monster or a summon is of none.
                int clase = quien.IsMonster || quien.EsInvocado ? 0 : quien.Breed;
                if (requiredBreeds.Count > 0 && !requiredBreeds.Contains(clase)) vale = false;
                if (clase != 0 && excludedBreeds.Contains(clase)) vale = false;
                if (withShield && quien.PuntosDeEscudo <= 0) vale = false;
                if (withoutShield && quien.PuntosDeEscudo > 0) vale = false;
                if (soloTelefragueados && !combate.Telefrags.ContainsKey(quien.Id)) vale = false;
                if (soloEncerrados && !GuildRaidReina.Jailed(quien)) vale = false;
                if (soloTeleportFallido && !combate.TeleportsFallidos.Contains(quien.Id)) vale = false;
                if (vale && SpellHalos.TargetMeets(combate, quienLanza, quien, mascara)) yield return quien;
            }
        }

        /// <summary>
        /// Who a row naming the fight's scene ("Sce") reaches: the fighter the fight set to stand for
        /// it (<see cref="FightInstance.SceneStandIn"/>) while he lives. A row that keeps the
        /// scene's counters -- moves one (4070-4073) or asks one (Ct) -- finds somebody even in a
        /// fight no script set a stand-in for: the first living fighter of the caster's side who is
        /// nobody's summon, who then stands for the scene for the rest of the fight. The Archivos de
        /// la Corteza count the forms of their Mandragons on the scene (each form's 4071 under EON
        /// and 4072 under EOFF, 33571 and 33574-33576), and the boss copies a form (33645 grades
        /// 2-5, «Sce,Ct33571>0»), the monsters sharing one cast their Syncrise (33423, «Sce,Ct>1»)
        /// and the lone one summons a companion (33650, «Sce,Ct=1»...) by those counts. With
        /// nobody named by "Sce", every count stayed at nothing: the boss never took a form, so his
        /// Polymorphose (32989, 33750: each element on «*E7321»-«*E7324») did no damage, and no
        /// Syncrise ever lifted the invulnerability (56) the normal mode starts with. The rows that
        /// only put states on the scene are left to the fights that script it.
        /// </summary>
        internal static Fighter TheScene(FightInstance combate, Fighter quienLanza, SpellEffect efecto)
        {
            if (combate.SceneStandIn is { IsAlive: true } escena) return escena;
            if (quienLanza == null || !KeepsTheScenesCounters(efecto)) return null;
            var antes = combate.SceneStandIn;
            var nuevo = NextStandInForTheScene(combate, quienLanza, antes);
            if (nuevo == null) return null;
            combate.SceneStandIn = nuevo;
            if (antes != null) HandTheScenesCountersOver(combate, antes, nuevo);
            Program.LogDebug($"[Fight] Fight #{combate.FightId}: {nuevo.Id} stands for the scene and its counters.");
            return nuevo;
        }

        /// <summary>Whether a row naming the scene moves one of its counters or asks for one.</summary>
        internal static bool KeepsTheScenesCounters(SpellEffect efecto)
            => efecto != null && (Counters.IsRow(efecto.EffectId)
                                  || (efecto.TargetMask ?? "").Split(',').Select(t => t.Trim())
                                         .Any(t => t.Length > 2 && (t[0] is 'C' or 'c') && t[1] == 't' && char.IsDigit(t[2])));

        /// <summary>Whether a mask names the fight's scene.</summary>
        private static bool NamesTheScene(string mascara)
            => !string.IsNullOrEmpty(mascara) && mascara.Split(',').Any(t => t.Trim() == "Sce");

        /// <summary>The first living fighter of that side who is nobody's summon, or of the other side.</summary>
        private static Fighter NextStandInForTheScene(FightInstance combate, Fighter lado, Fighter antes)
            => Todos(combate).Where(f => f != null && f != antes && f.IsAlive && !f.Muriendo && !f.EsInvocado)
                             .OrderBy(f => f.TeamId == lado.TeamId ? 0 : 1)
                             .FirstOrDefault();

        /// <summary>
        /// The scene's stand-in has died: the scene and the counters it keeps go over to the next one
        /// (see <see cref="TheScene"/>). The scene is not killed with him -- it is on neither side --,
        /// and a Mandragon of the Archivos de la Corteza falling took every form's count with it.
        /// Nothing is done for a scene that keeps no counters: its scripted fights handle their own.
        /// </summary>
        internal static void PassTheScene(FightInstance combate, Fighter muerto)
        {
            if (combate == null || muerto == null || combate.SceneStandIn != muerto
                || combate.SceneCounters.Count == 0) return;
            var nuevo = NextStandInForTheScene(combate, muerto, muerto);
            if (nuevo == null) return;
            combate.SceneStandIn = nuevo;
            HandTheScenesCountersOver(combate, muerto, nuevo);
            Program.LogDebug($"[Fight] Fight #{combate.FightId}: {muerto.Id} has fallen; {nuevo.Id} stands for the scene now.");
        }

        /// <summary>The rows of the scene's counters leave the old stand-in for the new one, as they were.</summary>
        private static void HandTheScenesCountersOver(FightInstance combate, Fighter antes, Fighter nuevo)
        {
            var filas = antes.Buffs.Puestos
                .Where(b => Counters.IsRow(b.EffectId)
                            && combate.SceneCounters.Contains(b.EffectId == Counters.Open ? b.HechizoOrigen : b.Dado))
                .ToList();
            foreach (var fila in filas)
            {
                antes.Buffs.QuitarFila(fila);
                nuevo.Buffs.Poner(new Buff
                {
                    EffectId = fila.EffectId, EffectUid = fila.EffectUid, MaxStacks = -1,
                    HechizoOrigen = fila.HechizoOrigen, NivelOrigen = fila.NivelOrigen,
                    Quien = nuevo.Id, Disparador = fila.Disparador, Dispellable = fila.Dispellable,
                    CaducaEnRonda = fila.CaducaEnRonda, EmpiezaEnRonda = fila.EmpiezaEnRonda,
                    Dado = fila.Dado, Cara = fila.Cara, Valor = fila.Valor,
                }, combate.SiguienteEmbrujo);
            }
            if (filas.Count > 0) combate.HasHalosOrCounters = true;
        }

        /// <summary>
        /// "P" is the caster's own party, and a monster of the group is in his: he and his summons.
        /// The Glass Crackler shows it in one cast: Crujiglass Repara (11757) lays state 278 on «a,P»
        /// at grade 4 -- from a copy, the original among them -- and takes it off «a,P» at grade 5.
        /// Cast by the original it has to reach him, or he keeps what saves him from his own «141 on
        /// c,*e278,*E907» and the last of them never dies. The Dorobo's 17326 excludes its own
        /// template from the same letters («a,P,f6396»). Players are left as they were.
        /// </summary>
        private static bool TheSummonerHimself(Fighter caster, Fighter target)
            => target == caster && caster.IsMonster && !caster.EsInvocado;

        /// <summary>
        /// "P" between two monsters placed together, neither of them anybody's summon, when the
        /// target is one that summons the caster's kind: the companion stands in for the summoner he
        /// would have had. The Yomi's and the Yokai's starting spells (669, 668) tell the Tengu
        /// Gélifux they stand -- "950 5332" and "950 5331" on "a,P,F2967" over the whole board --
        /// and his Firuleta del Amor (2683) summons the other one while he carries either state. The
        /// Tengu summons them, and they stand in his groups as well: read as "his summoner" alone, a
        /// Yomi of his own group told him nothing, and he summoned a second Yomi beside it.
        /// Only a row that names its target by template (F), and only towards a monster whose own
        /// spells summon the caster's template: two placed Bakazakos are not each other's summoner
        /// (their Kopi Kaza would share every blow between them), nor are two placed Dobles (their
        /// Sutileza would pull through each other). Inferred from the Tengu's kit: no capture shows it.
        /// </summary>
        private static bool OfTheSameGroup(Fighter caster, Fighter target, List<int> namedTemplates)
            => namedTemplates.Count > 0
               && caster != target && caster.TeamId == target.TeamId
               && caster.IsMonster && !caster.EsInvocado
               && target.IsMonster && !target.EsInvocado
               && caster.MonsterId != target.MonsterId
               && SummonsTheKind(target.MonsterId, caster.MonsterId);

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<(int, int), bool> _summonsTheKind = new();

        /// <summary>
        /// Whether a monster of <paramref name="summoner"/>'s template has a spell that summons
        /// <paramref name="summoned"/>'s on a row of its own that asks the summoner's states
        /// ("*e"/"*E"): the Tengu's Firuleta del Amor picks the Yomi or the Yokai by the state each
        /// one gives him, so one already standing beside him is one he need not summon. A summon
        /// row with no such question belongs to a wave the spell calls as a whole: the Kwoknan's
        /// Kwarmée Kwayal (29789) brings the four Bwaks at once, from the first turn (Dofus pour
        /// les noobs, «Nid du Kwakwa»), and a Bwak placed in his group is not that wave.
        /// </summary>
        internal static bool SummonsTheKind(int summoner, int summoned)
            => summoner > 0 && summoned > 0 && _summonsTheKind.GetOrAdd((summoner, summoned), key =>
            {
                var recipe = Summons.De(key.Item1, 1);
                if (recipe == null) return false;
                foreach (var (spell, grade) in recipe.Hechizos)
                {
                    foreach (var row in SpellEffects.De(spell, Math.Max(1, grade)))
                    {
                        if (EsInvocacion(row.EffectId) && row.DiceNum == key.Item2
                            && AsksTheCastersState(row.TargetMask)) return true;
                    }
                }
                return false;
            });

        private static bool AsksTheCastersState(string mask)
            => !string.IsNullOrEmpty(mask)
               && mask.Split(',').Any(t => t.Length > 2 && t[0] == '*' && (t[1] == 'e' || t[1] == 'E')
                                           && char.IsDigit(t[2]));

        /// <summary>Whether the caster meets the conditions a row puts on him (its starred letters).</summary>
        internal static bool CasterMeets(Fighter caster, SpellEffect row) => CasterQualifies(caster, row.TargetMask, null);

        /// <summary>
        /// Whom a row would reach if <paramref name="caster"/> stood on <paramref name="from"/> and
        /// aimed at <paramref name="aim"/>: this engine's own reading of its mask and its zone
        /// (<see cref="AQuien"/>), for the tactics to weigh a cast before making it. Nothing is
        /// moved or changed; everybody else is where he stands.
        /// </summary>
        internal static List<Fighter> ReachOf(FightInstance fight, Fighter caster, SpellEffect row, int from, int aim)
        {
            var cells = new Dictionary<Fighter, int>();
            Fighter onAim = null;
            foreach (var fighter in Todos(fight))
            {
                if (fighter == null) continue;
                int cell = fighter == caster ? from : fighter.CellId;
                cells[fighter] = cell;
                if (onAim == null && cell == aim && fighter.IsAlive && !fighter.EstaCargado) onAim = fighter;
            }
            try
            {
                return AQuien(fight, caster, onAim, row, aim, null, cells).Where(f => f != null && f.IsAlive).Distinct().ToList();
            }
            catch (Exception)
            {
                // A letter that reads the state of a resolution under way -- the telefragged, the
                // carried -- has none to read outside one: it reaches nobody.
                return new List<Fighter>();
            }
        }

        /// <summary>Whether a fighter is under a percentage of his maximum life.</summary>
        /// <remarks>
        /// Strictly under, in integers, without dividing: a bomb of 945 at 189 is exactly 20% and
        /// is NOT under 20. The maximum is the one of right now, erosion already taken off.
        /// </remarks>
        public static bool LifeUnder(Fighter who, int percent)
        {
            if (who == null || who.MaxHP <= 0) return false;
            return (long)who.CurrentHP * 100 < (long)who.MaxHP * percent;
        }

        /// <summary>Who is standing on a cell, or nobody.</summary>
        internal static Fighter EnLaCasilla(FightInstance combate, int casilla)
        {
            if (casilla < 0) return null;
            foreach (var quien in Todos(combate))
            {
                if (quien != null && quien.IsAlive && !quien.EstaCargado && quien.CellId == casilla
                    && !combate.StruckDownThisCast.Contains(quien.Id)) return quien;
            }
            return null;
        }

        /// <summary>
        /// The fighters the effect's zone covers.
        ///
        /// If it is not known which cell was aimed at -- attitudes and chained spells aim at none -- it falls
        /// back on the usual target, which is what was done before there were zones.
        /// </summary>
        /// <param name="celdas">
        /// Where everybody stood as the spell landed, when the caller took note: a row after a
        /// push or a pull still reaches whoever was in the zone at the cast.
        /// </param>
        private static IEnumerable<Fighter> EnLaZona(FightInstance combate, Fighter quienLanza,
                                                     Fighter objetivo, SpellEffect efecto,
                                                     int celdaApuntada,
                                                     IReadOnlyDictionary<Fighter, int> celdas = null,
                                                     bool includeDeadTarget = false,
                                                     int lineFrom = -1)
        {
            bool fijas = efecto.Forma == FormaDeCeldasFijas && efecto.CeldasFijas.Count > 0;
            if (celdaApuntada < 0 && !fijas)
            {
                if (objetivo != null) yield return objetivo;
                yield break;
            }

            int CeldaDe(Fighter quien)
                => celdas != null && celdas.TryGetValue(quien, out int celda) ? celda : quien.CellId;

            // A line from the caster drawn from where he stood as the cast landed (LineFromWhereHeStood).
            int origen = lineFrom >= 0 ? lineFrom
                : combate.AreaOrigin(quienLanza, celdaApuntada) is var from && from != quienLanza.CellId ? from : CeldaDe(quienLanza);
            var casillas = CasillasDelEfecto(efecto, origen, celdaApuntada, quienLanza.LastFacing);
            // Not across a prison's wall from its origin, unless the level goes through them: the
            // client leaves those cells out of the zone (FightPrisons). Zuhul's blows on «A» no
            // longer reach the two shut in his square, nor theirs the board.
            if (_spellOfTheRows != 0 && casillas.Count > 0)
            {
                casillas = FightPrisons.ZoneWithinTheWalls(combate, _spellOfTheRows, _gradeOfTheRows, origen, casillas);
                if (casillas.Count == 0) yield break;
            }
            if (casillas.Count == 0)
            {
                if (objetivo != null) yield return objetivo;
                yield break;
            }

            var dentro = new HashSet<int>(casillas);
            // A zone that reaches only who is in sight of its centre: the map's blockers and the
            // fighters standing between -- a summon hides a player from the Princesa's Aura.
            var tapan = efecto.SoloEnLineaDeVista ? MapManager.GetLosBlockers(combate.ArenaMapId) : null;
            bool LoVe(Fighter quien)
            {
                if (!efecto.SoloEnLineaDeVista || celdaApuntada < 0) return true;
                int hasta = CeldaDe(quien);
                return Jondo.Unity.World.Maps.MapGeometry.HasLineOfSight(celdaApuntada, hasta,
                    c => (tapan != null && tapan.Contains(c))
                         || Todos(combate).Any(f => f != null && f.IsAlive && f != quien && f.Occupies(c)));
            }
            foreach (var quien in Todos(combate))
            {
                if (quien == null || quien.EstaCargado) continue;
                if (!quien.IsAlive && !(includeDeadTarget && quien == objetivo)) continue;
                // A big body is reached on any of its cells, once.
                bool enLaZona = dentro.Contains(CeldaDe(quien)) || quien.ExtraCells.Any(dentro.Contains);
                if (enLaZona && LoVe(quien)) yield return quien;
            }
        }

        /// <summary>
        /// What a fighter's own attitude does when he is drawn in (MA), when all of it is a state
        /// put on or taken off himself: resolved at once, where the pull happens, and not once the
        /// whole cast has been applied as the other hooks are. The rows after the pull ask for
        /// it. Bolgrot's fires take state 272 when they are pulled (5705), and the astral jump
        /// then has every fire next to the shadow burn her "if it lacks 272" -- the one that
        /// could not be drawn in, «bloquée», as the guide has it. Marked at the end, the fires
        /// the jump had just drawn in were judged without the state: a Salto Doble, whose burn
        /// row every fire on the board casts, killed her off a fire pushed and drawn back.
        /// </summary>
        /// <remarks>
        /// The attitude is either an item's or a summon's spell given as one (Buffs.Actitudes), or
        /// a monster's behaviour spell, cast as it comes in and its MA rows armed on itself
        /// (Buffs.ArmarFilas, its own id as the caster) -- which is how the fires really carry
        /// 5705: with only the first looked at, they were never marked in a real fight, and a
        /// fire pushed off and drawn back beside the shadow burned her in round six. Anything
        /// else under MA -- a row that is not a state on himself, a delay, a hook somebody else
        /// put on him -- leaves it all to the end of the cast, as before.
        /// </remarks>
        private static List<Outcome> MarksOfBeingDrawnIn(FightInstance combat, Fighter drawn, int round, int depth)
        {
            if (drawn == null || !drawn.IsAlive) return null;

            static bool OnBeingDrawnIn(SpellEffect row)
                => row.Disparadores().Any(d => string.Equals(d, AlSerAtraido, StringComparison.OrdinalIgnoreCase));
            static bool IsAMarkOnHimself(SpellEffect row)
                => row.EffectId is EffectSupport.AddState or EffectSupport.RemoveState
                   && row.Delay <= 0
                   && string.Equals((row.TargetMask ?? "").Trim(), "C", StringComparison.Ordinal);

            var answering = new List<(int Spell, int Grade)>();
            foreach (var hook in drawn.Buffs.ActiveSpells)
            {
                if (drawn.Buffs.Actitudes.Contains(hook.Hechizo) || !hook.Vivo(round)) continue;
                var rows = SpellEffects.De(hook.Hechizo, hook.Grado).Where(OnBeingDrawnIn).ToList();
                if (hook.Filas != null) rows = rows.Where(row => hook.Filas.Contains(ArmedRowKey(row))).ToList();
                if (rows.Count == 0) continue;
                // Only his own behaviour, armed whole, at the plain grade, is answered here.
                bool his = hook.Lanzador == 0 || hook.Lanzador == drawn.Id;
                bool whole = hook.Filas == null
                             || SpellEffects.De(hook.Hechizo, hook.Grado).Where(OnBeingDrawnIn)
                                            .All(row => hook.Filas.Contains(ArmedRowKey(row)));
                if (!his || !whole || hook.Critico || !rows.All(IsAMarkOnHimself)) return null;
                if (!answering.Contains((hook.Hechizo, hook.Grado))) answering.Add((hook.Hechizo, hook.Grado));
            }

            foreach (int attitude in drawn.Buffs.Actitudes)
            {
                int grade = drawn.Buffs.GradoDeActitud(attitude);
                var rows = SpellEffects.De(attitude, grade).Where(OnBeingDrawnIn).ToList();
                if (rows.Count == 0) continue;
                if (!rows.All(IsAMarkOnHimself)) return null;
                if (!answering.Contains((attitude, grade))) answering.Add((attitude, grade));
            }
            if (answering.Count == 0) return null;

            var marks = new List<Outcome>();
            foreach (var (spell, grade) in answering)
                marks.AddRange(Resolver(combat, drawn, spell, grade, drawn, AlSerAtraido, round,
                                        depth + 1, drawn.CellId, armar: false));
            return marks;
        }

        /// <summary>
        /// The key an armed row is held by in a hook (Buffs.ArmarFilas): its effect uid, or its
        /// place when it has none.
        /// </summary>
        internal static int ArmedRowKey(SpellEffect row)
            => row.EffectUid != 0 ? row.EffectUid : -1 - (row.EffectId * 31 + row.DiceNum);

        private static IEnumerable<Fighter> Todos(FightInstance combate)
        {
            foreach (var f in combate.Azul) yield return f;
            foreach (var f in combate.Rojo) yield return f;
        }

        /// <summary>
        /// Registers an effect that has to WAIT: a row on the target with trigger "Y" that goes
        /// off at the round the delay points at, and does nothing until then. What it will do
        /// travels in the row -- the effect, the characteristic and the amount, the duration
        /// from then on -- and the turn start applies it and drops the row.
        /// </summary>
        /// <remarks>
        /// Measured on Paso de Cacería (three casts) and the Baliza de Supervivencia (two):
        /// the waiting row carries the activation round both as its expiry and in its f12, the
        /// hidden family, and the dice and value of the effect; at the first turn of that
        /// round the marker goes out as a jwe 3793, the kill as a bare death, and a +1 MP as a
        /// new, visible row that names the waiting one as its parent, and then the waiting
        /// rows fall with their jya.
        /// </remarks>
        private static Outcome Pendiente(FightInstance combate, Fighter quienLanza, Fighter sobre,
                                         int hechizo, int grado, SpellEffect efecto, int ronda,
                                         int caracteristica = 0, int cuanto = 0, int? castCell = null,
                                         bool critico = false)
        {
            int cuando = Empieza(efecto, ronda);
            var espera = sobre.Buffs.Poner(new Buff
            {
                EffectId = efecto.EffectId,
                EffectUid = efecto.EffectUid,
                MaxStacks = efecto.MaxStack,
                Pendiente = true,
                PendingCastCell = castCell,
                // The cast's critical, for what goes off when the delay is up: a waiting sub-cast
                // runs its chain on the critical lists as an immediate one does. Reloj de
                // Bolsillo's delayed blow burnt 30 to 32 after a critical cast, not 36 to 38.
                Critico = critico,
                Caracteristica = caracteristica,
                Cuanto = cuanto,
                Dado = efecto.DiceNum,
                Cara = efecto.DiceSide,
                Valor = efecto.Value,
                Dispellable = efecto.Dispellable,
                Duracion = efecto.Duration,
                HechizoOrigen = hechizo,
                NivelOrigen = grado,
                Quien = quienLanza.Id,
                Disparador = Esperando,
                EmpiezaEnRonda = cuando,
                CaducaEnRonda = cuando,
                Apila = true,
            }, combate.SiguienteEmbrujo);

            return new Outcome
            {
                Sobre = sobre, Caster = quienLanza, Efecto = efecto, Buff = espera,
                HechizoOrigen = hechizo, NivelOrigen = grado,
            };
        }

        /// <summary>The trigger a waiting row is announced with.</summary>
        public const string Esperando = "Y";

        /// <summary>
        /// Applies one row to one fighter and picks up the rows the put replaced, so that the
        /// caller announces them gone -- jya and jwe 514 -- before the new row, the way the
        /// real server does when Espada del Juicio is cast again.
        /// </summary>
        private static Outcome Aplicar(FightInstance combate, Fighter quienLanza, Fighter sobre,
                                       int hechizo, int grado, SpellEffect efecto, int ronda,
                                       int celdaApuntada = -1,
                                       int sharedHealRoll = int.MinValue)
        {
            var hecho = AplicarSinRelevo(combate, quienLanza, sobre, hechizo, grado, efecto, ronda,
                                         celdaApuntada, sharedHealRoll);
            if (hecho?.Buff != null && hecho.Sobre != null && hecho.Sobre.Buffs.Relevados.Count > 0)
            {
                hecho.Relevados = new List<Buff>(hecho.Sobre.Buffs.Relevados);
                hecho.Sobre.Buffs.Relevados.Clear();
            }
            return hecho;
        }

        /// <summary>
        /// Whether the target bears a live "Inmunidad: #1" (1044, CharacterProtectionFromSpell)
        /// naming this spell in its die: the rows of that spell name him no more, as the potions'
        /// <see cref="Fighter.SpellImmunities"/> do (AQuien). Detección de los Protectores (24503)
        /// makes its target immune to itself; the Matriz Turquesa (33090, Zuhul's) gives its
        /// "H,B20" one immune to Guardia (24390).
        /// </summary>
        internal static bool ImmuneToTheSpell(Fighter sobre, int hechizo, int ronda)
            => sobre != null && hechizo > 0
               && sobre.Buffs.Puestos.Any(b => b.EffectId == EffectSupport.SpellImmunity && b.Dado == hechizo
                                               && !b.Pendiente && b.Vivo(ronda));

        private static Outcome AplicarSinRelevo(FightInstance combate, Fighter quienLanza, Fighter sobre,
                                                int hechizo, int grado, SpellEffect efecto, int ronda,
                                                int celdaApuntada = -1,
                                                int sharedHealRoll = int.MinValue)
        {
            // The damage is carried by whoever already carried it; it is not touched here. All of
            // it, not the 91-100 alone: the best element's blow (2822) and the steals (2828,
            // 2890) are dealt by the blows too, and here they also left an empty row on the one
            // hit -- Latigo's "2822 until round 4" on its target's panel.
            if (EsDeDano(efecto.EffectId)) return null;

            if (efecto.EffectId == MataAlObjetivo)
            {
                if (!sobre.IsAlive) return null;

                // "La baliza se destruye 2 turnos después de invocarla": the 141 of her own
                // spell carries a delay of two, and the real server registers it as a waiting
                // row -- jxm 141 with trigger "Y" and the round it goes off in -- and kills her
                // at the first turn of that round, with a bare jwe 103. Applied at once, the
                // beacon died the moment she was born.
                if (efecto.Delay > 0) return Pendiente(combate, quienLanza, sobre, hechizo, grado, efecto, ronda);

                // Dead from here on for the rest of the cast, though the death is applied later.
                combate.StruckDownThisCast.Add(sobre.Id);
                return new Outcome
                {
                    Sobre = sobre,
                    Caster = quienLanza,
                    Efecto = efecto,
                    HechizoOrigen = hechizo,
                    NivelOrigen = grado,
                    Fulmina = true,
                };
            }

            // "Sin efecto adicional" (666) is a marker on the sheet and nothing on the wire: no
            // jxm 666 in any capture, while the panel path sent one that the client had to
            // draw as a row of nothing.
            if (efecto.EffectId == SinEfectoAdicional) return null;

            // "FightInvalidateChallenge" (2877) fails the challenge in its value, on whoever its
            // zone and mask name like any row -- a point on the one the sub-cast was cast on, for
            // the Soplido del Trankitronko's 25972 --, the caster's '*' conditions included:
            // Zuhul's 33698 fails 2165 under "*e7407..*e7412", none of his upgrade states. It is
            // not a row on anybody (no text, not for the fight's panel), and has nothing to last
            // on: 17032 grade 9 and 17613 grade 2 carry a duration of 1.
            if (efecto.EffectId == EffectSupport.InvalidateChallenge)
            {
                if (efecto.Value <= 0) return null;
                return new Outcome
                {
                    Sobre = sobre, Caster = quienLanza, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                    InvalidatesChallenge = efecto.Value,
                };
            }

            if (Halos.IsRow(efecto.EffectId) && efecto.Delay <= 0) return HaloRow(combate, quienLanza, sobre, hechizo, grado, efecto, ronda);
            if (Counters.IsRow(efecto.EffectId) && efecto.Delay <= 0) return CounterRow(combate, quienLanza, sobre, hechizo, grado, efecto, ronda);

            // The portals: laid on the cell (1181), switched off in the zone (1183), gone through
            // by the one standing on one (1182). What each does to the network is the fight's to
            // work out and tell (FightHandler, FightPortals.cs).
            if (efecto.EffectId == ColocaUnPortal)
            {
                if (celdaApuntada < 0) return null;
                return new Outcome
                {
                    Sobre = quienLanza, Caster = quienLanza, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                    PortalAt = celdaApuntada,
                    PortalOccupant = EnLaCasilla(combate, celdaApuntada)?.Id ?? 0,
                };
            }
            if (efecto.EffectId == DesactivaUnPortal)
            {
                if (celdaApuntada < 0) return null;
                var celdas = CasillasDelEfecto(efecto, combate.AreaOrigin(quienLanza, celdaApuntada), celdaApuntada, quienLanza.LastFacing);
                if (celdas.Count == 0) celdas = new List<int> { celdaApuntada };
                return new Outcome
                {
                    Sobre = quienLanza, Caster = quienLanza, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                    PortalsOffAt = celdas,
                };
            }
            if (efecto.EffectId == RetiraLosPortales)
            {
                int centro = celdaApuntada >= 0 ? celdaApuntada : quienLanza.CellId;
                var celdas = CasillasDelEfecto(efecto, combate.AreaOrigin(quienLanza, centro), centro, quienLanza.LastFacing);
                if (celdas.Count == 0) celdas = new List<int> { centro };
                // Only the caster's own portals: Qilby's turn start takes his central portal, his
                // islet spells (31829-31832) the other islets' ones, and the players' «Gameplay
                // joueur» (32121) wipes theirs over the whole map (C63) -- not the central and islet
                // portals Qilby laid for them, which DPLN says stand through each player's turn.
                celdas = celdas.Where(cell => combate.Portales.At(cell)?.Owner == quienLanza.Id).ToList();
                if (celdas.Count == 0) return null;
                return new Outcome
                {
                    Sobre = quienLanza, Caster = quienLanza, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                    PortalsGoneAt = celdas,
                };
            }
            if (efecto.EffectId == AtraviesaLosPortales)
            {
                if (sobre == null || !sobre.IsAlive) return null;
                return new Outcome
                {
                    Sobre = sobre, Caster = quienLanza, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                    Teleportal = true,
                };
            }

            // "Sigue al lanzador" (2184): the bearer walks up to the caster, as far as the die
            // says. Lazo Espiritual's grade 2 is the only class row that goes out ("2184 dn=2 on
            // g,A,E6290", cast by the Osamodas at his own cell at the cast and at every MP he
            // uses), and its capture holds both ends: the summon two cells away steps once into
            // contact (frame 2125), and again when the Osamodas walks one cell away (2140).
            if (efecto.EffectId == SigueAlLanzador)
            {
                if (sobre == null || !sobre.IsAlive || sobre == quienLanza) return null;
                int pasos = efecto.DiceNum > 0 ? efecto.DiceNum : efecto.Value;
                if (pasos <= 0) return null;
                return new Outcome
                {
                    Sobre = sobre, Caster = quienLanza, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                    Follows = pasos,
                };
            }

            if (efecto.EffectId == MarcadorDeGuion
                || (efecto.EffectId == MarcadorDeGuionInmediato && ForgelanceCombat.IsActor(combate, quienLanza)))
            {
                // Right away it is an action, not a row: 202 jwe 3793 in the class captures and
                // not one jxm 3793 with trigger "I". With a delay it waits like the rest.
                if (efecto.Delay > 0) return Pendiente(combate, quienLanza, sobre, hechizo, grado, efecto, ronda);
                return new Outcome
                {
                    Sobre = sobre, Caster = quienLanza, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado, Marcador = true,
                };
            }

            // "Teletransporta o intercambia posiciones": the caster to the aimed cell, swapping
            // with whoever stands there.
            if (efecto.EffectId == TeletransportaOIntercambia)
                return TeletransportarConTelefrag(combate, quienLanza, quienLanza, celdaApuntada, hechizo, grado, efecto);

            // A dream spell's charge: spent with the cast, not put on the target.
            if (efecto.EffectId == ConsumeDreamResource) return null;

            // Turned to the other side until its next turn (see Fighter.TurnsOnTheOtherSide). Where
            // its fight says the side changes for real -- the Flor Maldita, its die's 0 going over
            // and its 1 coming back two rounds on -- it does. The row still goes on the bearer, as
            // any other: it is what the client lists on it.
            if (efecto.EffectId == CambiaDeBando && sobre != null && sobre.IsAlive)
            {
                if (GuildRaidPrincesa.ChangesSideForReal(combate, sobre))
                    combate.SwitchSide(sobre, efecto.DiceNum == 1 ? GuildRaidPrincesa.HomeSideOf(combate, sobre)
                                                                   : 1 - sobre.TeamId);
                else
                    sobre.TurnsOnTheOtherSide = Math.Max(sobre.TurnsOnTheOtherSide, Math.Max(1, efecto.DiceSide));
            }

            // One effect's rows taken off the bearer, by the effect's uid: its #3.
            if (efecto.EffectId == RetiraElEfecto)
            {
                if (sobre == null || efecto.Value == 0) return null;
                if (efecto.Delay > 0) return Pendiente(combate, quienLanza, sobre, hechizo, grado, efecto, ronda);
                var quitados = sobre.Buffs.QuitarDelEfecto(efecto.Value);
                if (quitados.Count == 0) return null;
                return new Outcome
                {
                    Sobre = sobre, Efecto = efecto, HechizoOrigen = hechizo, NivelOrigen = grado,
                    BuffsQuitados = quitados,
                };
            }

            // A spell's cooldown: cut by #3 (1036), raised by #3 (1035), or set to #3 (1045). #1 is
            // the spell; a cut with none is of every spell -- Absolución's "-12 de reactivación" on
            // all its allies.
            if (efecto.EffectId == RecargaMenos || efecto.EffectId == RecargaMas || efecto.EffectId == RecargaFijada)
            {
                if (sobre == null) return null;
                if (efecto.DiceNum <= 0)
                {
                    if (efecto.EffectId != RecargaMenos || sobre.Recarga.Count == 0) return null;
                    foreach (int cual in sobre.Recarga.Keys.ToList())
                        sobre.Recarga[cual] = Math.Max(0, sobre.Recarga[cual] - Math.Max(0, efecto.Value));
                }
                else
                {
                    sobre.Recarga.TryGetValue(efecto.DiceNum, out int queda);
                    sobre.Recarga[efecto.DiceNum] = efecto.EffectId == RecargaFijada ? Math.Max(0, efecto.Value)
                        : efecto.EffectId == RecargaMas ? queda + Math.Max(0, efecto.Value)
                        : Math.Max(0, queda - Math.Max(0, efecto.Value));
                }
                return new Outcome
                {
                    Sobre = sobre, Caster = quienLanza, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado, CambiaLaRecarga = true,
                };
            }

            // "Activa las runas" (2023) and "Activa los glifos" (1026): the caster's own go off on
            // whoever stands on them, now.
            if (efecto.EffectId == ActivaLasRunas || efecto.EffectId == ActivaLosGlifos
                || efecto.EffectId == ActivaLasTrampas)
            {
                return new Outcome
                {
                    Sobre = quienLanza, Caster = quienLanza, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado, ActivaSuelo = efecto.EffectId,
                    EstadosAlActivar = Todos(combate).Where(f => f != null)
                                                     .ToDictionary(f => f.Id, f => new HashSet<int>(f.Buffs.Estados)),
                    GlifosAlActivar = efecto.EffectId == ActivaLosGlifos
                        ? combate.Glifos.Where(g => g.Dueno == quienLanza.Id).ToList()
                        : null,
                    CeldasActivadas = efecto.Forma is Jondo.Unity.World.Maps.Zone.TodoElMapa or Jondo.Unity.World.Maps.Zone.WholeMap
                        ? null
                        : CasillasDelEfecto(efecto, combate.AreaOrigin(quienLanza, celdaApuntada), celdaApuntada >= 0 ? celdaApuntada : quienLanza.CellId, quienLanza.LastFacing),
                };
            }

            // A threshold on the bearer's life, at a percentage of its maximum.
            if (efecto.EffectId == Umbral)
            {
                if (sobre == null || !sobre.IsAlive) return null;
                int porcentaje = efecto.DiceNum != 0 ? efecto.DiceNum : efecto.Value;
                return new Outcome
                {
                    Sobre = sobre, Caster = quienLanza, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                    Buff = sobre.Buffs.Poner(new Buff
                    {
                        EffectId = Umbral, EffectUid = efecto.EffectUid, MaxStacks = efecto.MaxStack,
                        Cuanto = Math.Max(0, porcentaje), HechizoOrigen = hechizo, NivelOrigen = grado,
                        Quien = quienLanza.Id, Disparador = AlLanzar,
                        CaducaEnRonda = Caduca(efecto, ronda), EmpiezaEnRonda = Empieza(efecto, ronda),
                    }, combate.SiguienteEmbrujo),
                };
            }

            // The last ally to fall comes back, as the caster's: the fight brings him.
            if (Resucitar.Contains(efecto.EffectId))
            {
                int vida = DelDado(efecto.DiceNum, efecto.DiceSide, efecto.Value);
                return new Outcome
                {
                    Sobre = quienLanza, Caster = quienLanza, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                    Revive = Math.Clamp(vida, 1, 100), CasillaDeLaInvocacion = celdaApuntada,
                };
            }

            // "Disipa los glifos": the glyphs of whoever the mask names -- the caster, with a
            // "C", in 72 of the 98 rows -- and only the ones his spell in the die laid, when the
            // die names one: Anutrof's 29575, 6537, 8139...
            // Its two siblings take the other marks: 2019 «Dissipe les pièges» the traps and 2024
            // «Dissipe les runes» the runes. A 2018 leaves both: Rainikron's yellow rune (8916
            // grade 1) has her cast grade 6 -- "2018 C" -- at the Minikron, and when it took her
            // runes too, the whole board went blank at the first yellow step.
            if (efecto.EffectId == DisipaLosGlifos || efecto.EffectId == DisipaLasTrampas || efecto.EffectId == DisipaLasRunas)
            {
                if (sobre == null) return null;
                var suyos = combate.Glifos.Where(g => g.Dueno == sobre.Id
                                                   && (efecto.EffectId == DisipaLasTrampas ? g.Tipo == Trampa
                                                       : efecto.EffectId == DisipaLasRunas ? g.Tipo == Runa
                                                       : g.Tipo != Trampa && g.Tipo != Runa && g.Tipo != EffectSupport.PreviewMark)
                                                   && (efecto.DiceNum <= 0 || g.HechizoQueLoPuso == efecto.DiceNum))
                                          .ToList();
                if (suyos.Count == 0) return null;
                foreach (var g in suyos) combate.Glifos.Remove(g);
                return new Outcome
                {
                    Sobre = sobre, Caster = quienLanza, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                    GlifosQuitados = suyos,
                };
            }

            // "Retira los embrujos": every row that can be dispelled -- a dispellable of one --
            // comes off, and with it the states those rows held.
            if (efecto.EffectId == Desembrujar)
            {
                if (sobre == null || !sobre.IsAlive) return null;
                var quitados = sobre.Buffs.QuitarLosDesembrujables();
                if (quitados.Count == 0) return null;
                return new Outcome
                {
                    Sobre = sobre, Caster = quienLanza, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                    BuffsQuitados = quitados,
                };
            }

            if (efecto.EffectId == DesvelaLosInvisibles)
            {
                if (sobre == null || !sobre.IsAlive) return null;
                var invisibles = sobre.Buffs.Puestos
                    .Where(b => b.EffectId == EffectSupport.Visibility && !b.Pendiente).ToList();
                if (invisibles.Count == 0) return null;
                foreach (var fila in invisibles) sobre.Buffs.QuitarFila(fila);
                return new Outcome
                {
                    Sobre = sobre, Caster = quienLanza, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                    BuffsQuitados = invisibles,
                };
            }

            // ─── The 3.8 bosses' cell effects (EffectSupport), laid once a cast on the aimed cell ───

            // A mark that casts nothing and only shows: a prison glyph (4040, "Coloca un glifo
            // prisión") or a preview of where a blow will land (4074, "Coloca una marca de
            // previsualización"). Its value is the mark the client draws, as a glyph's is. The
            // Reina's jails are ';' rows of it, Zuhul's Ébène and Turquoise lines 'c' rows.
            if (efecto.EffectId == EffectSupport.PrisonGlyph || efecto.EffectId == EffectSupport.PreviewMark)
            {
                if (sobre != quienLanza || celdaApuntada < 0) return null;
                var huellaDeLaMarca = CasillasDelEfecto(efecto, combate.AreaOrigin(quienLanza, celdaApuntada), celdaApuntada, quienLanza.LastFacing);
                if (huellaDeLaMarca.Count == 0) huellaDeLaMarca = new List<int> { celdaApuntada };
                var marca = combate.Poner(new Jondo.Unity.World.Fights.Glifo(
                    quienLanza.Id, huellaDeLaMarca, 0, 1, efecto.Value, Caduca(efecto, ronda), efecto.TargetMask,
                    Jondo.Unity.World.Fights.Disparo.AlPonerse));
                marca.Centro = celdaApuntada;
                marca.HechizoQueLoPuso = hechizo;
                marca.GradoQueLoPuso = grado;
                marca.Tipo = efecto.EffectId;
                marca.ZoneShape = efecto.Forma;
                marca.ZoneSize = efecto.Tamano;
                marca.PrisonWalking = efecto.DiceNum;
                marca.PrisonSpells = efecto.DiceSide;
                return new Outcome
                {
                    Sobre = quienLanza, Caster = quienLanza, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                    ShownMark = marca,
                };
            }

            // "Disipa las marcas de previsualización" (2048): the target's preview marks go, only
            // the ones the spell in the die laid when it names one -- 30847 grade 3 takes what its
            // grade 2 laid, 33099 and 33105 what 33103 laid.
            if (efecto.EffectId == EffectSupport.DispelPreviewMarks)
            {
                if (sobre == null) return null;
                var previas = combate.Glifos.Where(g => g.Tipo == EffectSupport.PreviewMark && g.Dueno == sobre.Id
                                                        && (efecto.DiceNum <= 0 || g.HechizoQueLoPuso == efecto.DiceNum))
                                            .ToList();
                if (previas.Count == 0) return null;
                foreach (var g in previas) combate.Glifos.Remove(g);
                return new Outcome
                {
                    Sobre = sobre, Caster = quienLanza, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                    GlifosQuitados = previas,
                };
            }

            // "Disipa los glifos en la casilla objetivo" (2118): the glyphs lying on the aimed
            // cell go, whoever laid them, and only the die's spell's when it names one -- the
            // Puits' 32954 takes the Amalgalma's glyph (its 1165 lays 32827, the die of the 2118).
            // Traps, runes and walls are not glyphs (2019, 2024 and the bombs take those).
            if (efecto.EffectId == EffectSupport.DispelGlyphsOnCell)
            {
                int enLaCasilla = celdaApuntada >= 0 ? celdaApuntada : (sobre ?? quienLanza).CellId;
                var quitados = combate.Glifos.Where(g => g.Cubre(enLaCasilla)
                                                         && g.Tipo != Trampa && g.Tipo != Runa && g.Tipo != EffectSupport.PreviewMark
                                                         && !BombWalls.IsWall(g)
                                                         && (efecto.DiceNum <= 0 || g.Hechizo == efecto.DiceNum
                                                             || g.HechizoQueLoPuso == efecto.DiceNum))
                                             .ToList();
                if (quitados.Count == 0) return null;
                foreach (var g in quitados) combate.Glifos.Remove(g);
                return new Outcome
                {
                    Sobre = sobre ?? quienLanza, Caster = quienLanza, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                    GlifosQuitados = quitados,
                };
            }

            // "Teletransporta a la casilla objetivo" facing a way (4080): the Dards go to their
            // posts off the board (545, 518, 126: the ';' cells of the 2960 that casts it), so the
            // cell need not be ground, only on the map and free. The die's side is the way he
            // faces there: INFERRED from the rows -- 33279/33280/33281 carry 5, 7 and 1, the ways
            // the relative zones of his kill lines are written for at each post (Zone.RelativeCells).
            if (efecto.EffectId == EffectSupport.TeleportFacing)
            {
                if (sobre != quienLanza || celdaApuntada < 0 || !Jondo.Unity.World.Maps.MapGeometry.IsValid(celdaApuntada)) return null;
                if (Todos(combate).Any(f => f != null && f.IsAlive && f != quienLanza && f.Occupies(celdaApuntada))) return null;
                if (efecto.DiceSide is >= 0 and < 8) quienLanza.LastFacing = efecto.DiceSide;
                int desdeDonde = quienLanza.CellId;
                if (desdeDonde == celdaApuntada) return null;
                quienLanza.MoverA(celdaApuntada);
                return new Outcome
                {
                    Sobre = quienLanza, Caster = quienLanza, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                    CasillaDesde = desdeDonde, CasillaHasta = celdaApuntada,
                };
            }

            // "Desactiva la casilla objetivo" (4076) and its way back (4075): the zone's cells are
            // off the board -- nobody walks onto them, nothing is put or sent there -- until a
            // 4075 gives them back. Zuhul's Ruptura Ébano lays the fissures so, the "[!] Cell
            // Manager" and the Titan's preview scripts with it.
            // A 4075 on a cell the board's ground lacks adds it to the board until a 4076 takes it
            // off again (FightInstance.EnabledCells): the Titan Zuhul's Turquoise prison (33376,
            // "4075" over the 3x3 square at the top left of his board, mov=0 on the client's map)
            // «les téléporte hors de la map en haut à gauche» (Dofus pour les noobs). Only given
            // back when taken, the square stayed off the board: nobody was sent into it, the pair
            // was not summoned in it and the kill of 33604 found nobody there.
            if (efecto.EffectId == EffectSupport.DisableCell || efecto.EffectId == EffectSupport.EnableCell)
            {
                if (celdaApuntada < 0) return null;
                var celdas = CasillasDelEfecto(efecto, combate.AreaOrigin(quienLanza, celdaApuntada), celdaApuntada, quienLanza.LastFacing)
                    .Where(Jondo.Unity.World.Maps.MapGeometry.IsValid).ToList();
                if (celdas.Count == 0) celdas.Add(celdaApuntada);
                bool fuera = efecto.EffectId == EffectSupport.DisableCell;
                var tablero = MapManager.GetFightWalkable(combate.ArenaMapId);
                var cambiadas = celdas.Where(c => fuera
                    ? combate.EnabledCells.Remove(c) || combate.DisabledCells.Add(c)
                    : combate.DisabledCells.Remove(c) || (tablero != null && !tablero.Contains(c) && combate.EnabledCells.Add(c))).ToList();
                if (cambiadas.Count == 0) return null;
                return new Outcome
                {
                    Sobre = quienLanza, Caster = quienLanza, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                    CellsSwitched = cambiadas,
                };
            }

            // "CasterCreateHitbox" (2191) and its way back (2193): the zone's cells, round the
            // aimed one, are the caster's body besides his own cell until a 2193 gives them back
            // (EffectSupport.CreateHitbox). Zuhul's 33182, cast on himself at the fight's start,
            // lays fifteen by three cells in front of him; Gargandyas's and the Flor's scripts
            // lay one cell at a time, through the 2960 that casts them on each.
            if (efecto.EffectId == EffectSupport.CreateHitbox || efecto.EffectId == EffectSupport.RemoveHitbox)
            {
                if (celdaApuntada < 0 || !quienLanza.IsAlive) return null;
                var celdas = CasillasDelEfecto(efecto, combate.AreaOrigin(quienLanza, celdaApuntada), celdaApuntada, quienLanza.LastFacing)
                    .Where(Jondo.Unity.World.Maps.MapGeometry.IsValid).Distinct().ToList();
                if (celdas.Count == 0 && Jondo.Unity.World.Maps.MapGeometry.IsValid(celdaApuntada)) celdas.Add(celdaApuntada);
                bool toma = efecto.EffectId == EffectSupport.CreateHitbox;
                var cambiadas = new List<int>();
                foreach (int celda in celdas)
                {
                    if (celda == quienLanza.CellId) continue;
                    bool cambia = toma ? !quienLanza.ExtraCells.Contains(celda) : quienLanza.ExtraCells.Remove(celda);
                    if (!cambia) continue;
                    if (toma) quienLanza.ExtraCells.Add(celda);
                    cambiadas.Add(celda);
                }
                if (cambiadas.Count == 0) return null;
                return new Outcome
                {
                    Sobre = quienLanza, Caster = quienLanza, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                    HitboxCells = cambiadas,
                };
            }

            // "Sigue al objetivo" (2187): the caster walks up to the target with the MP he holds,
            // spending them -- the Prismantique "dépense ses PM pour se rapprocher de l'attaquant
            // puis récupère ses PM de base" (the guide), its DBE's 2187 followed by a +100 % MP
            // (2848); the Posesombra gains 2 MP first (128) and walks next to the nearest one.
            // The die (d1 on the Dragoprismas, 1 to 10 on the Posesombra, up to 999 on the
            // "[!] Suivre l'entité la plus proche" scripts) is not read: no source says what it counts.
            if (efecto.EffectId == EffectSupport.CasterFollowsTarget)
            {
                if (sobre == null || !sobre.IsAlive || sobre == quienLanza || !quienLanza.IsAlive) return null;
                return new Outcome
                {
                    Sobre = sobre, Caster = quienLanza, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                    ApproachesTarget = true,
                };
            }

            if (efecto.EffectId == GlifoDeAura || efecto.EffectId == GlifoDeInicioDeTurno
                || efecto.EffectId == Trampa || efecto.EffectId == Runa
                || efecto.EffectId == GlifoDeFinDeTurno || efecto.EffectId == GlifoCorriente)
            {
                // It is put ONCE per cast, not once for each one the zone catches: the effect's zone is
                // the glyph's FOOTPRINT, not its list of victims.
                if (sobre != quienLanza && celdaApuntada >= 0) return null;
                if (celdaApuntada < 0) return null;
                if (efecto.DiceNum <= 0) return null;

                // The same trap twice on the same spot is one: the Trabucador lays its Aislamiento
                // round itself at the end of every turn (4730), and standing still it piled one
                // on another, each pushing two cells -- «le piège du Tromblion» (Dofus pour les
                // noobs) is one. Its ring leaves out its own cell, so the rule against a trap on a
                // trapped cell never stopped it.
                if (efecto.EffectId == Trampa
                    && combate.Glifos.Any(g => !g.Gastado && g.Tipo == Trampa && g.Dueno == quienLanza.Id
                                               && g.HechizoQueLoPuso == hechizo && g.Centro == celdaApuntada))
                    return null;

                // So is a monster's glyph laid again on the spot where its own still lies: the
                // Protozorreur lays his Infection (4968 -> 4966) under every character who takes
                // damage, and each blow of a round piled one more on the same cell -- twenty in
                // three rounds, every one of them going off on whoever stood there.
                int caducaElGlifo = Caduca(efecto, ronda);
                if (efecto.EffectId == GlifoCorriente && !PlayerSpells.Contains(hechizo)
                    && combate.Glifos.Any(g => !g.Gastado && g.Tipo == GlifoCorriente && g.Dueno == quienLanza.Id
                                               && g.HechizoQueLoPuso == hechizo && g.Centro == celdaApuntada
                                               && (g.CaducaEnRonda < 0 || caducaElGlifo >= 0 && g.CaducaEnRonda >= caducaElGlifo)))
                    return null;

                // A monster's aura laid again where the same one still lies lasts on instead of
                // doubling: Qilby lays his islets' blue glyphs (32143 -> 32144, one round) when the
                // fight starts and again at every turn's end, and the two sets of the first round
                // stood on the same cells, each one counted when a blow through a portal takes the
                // islet's glyph away. A second zone of the same aura is laid on the cells the first
                // left out: the small wheels of «Ce qui sera» (11877) draw theirs with two rows, a
                // straight cross and a diagonal one, a line and the line the other way, and the
                // picture of the guide (Dofus pour les noobs, «La fin... ou le commencement») shows both.
                var huella = CasillasDelEfecto(efecto, combate.AreaOrigin(quienLanza, celdaApuntada), celdaApuntada, quienLanza.LastFacing);
                if (efecto.EffectId == GlifoDeAura && !PlayerSpells.Contains(hechizo)
                    && !ForgelanceCombat.IsActor(combate, quienLanza))
                {
                    var sameAura = combate.Glifos.Where(g => !g.Gastado && g.Tipo == GlifoDeAura && g.Dueno == quienLanza.Id
                                                             && g.Hechizo == efecto.DiceNum
                                                             // The next dark pattern replaces the previous white one.
                                                             && (hechizo != 11773 || g.Color == efecto.Value)
                                                             && g.Grado == Math.Max(1, efecto.DiceSide)
                                                             && g.Centro == celdaApuntada).ToList();
                    if (sameAura.Count > 0)
                    {
                        foreach (var aura in sameAura)
                            if (aura.CaducaEnRonda >= 0 && (caducaElGlifo < 0 || caducaElGlifo > aura.CaducaEnRonda)
                                && (huella.Count == 0 || huella.Any(aura.Cubre)))
                                aura.CaducaEnRonda = caducaElGlifo;
                        huella.RemoveAll(cell => sameAura.Any(aura => aura.Cubre(cell)));
                        if (huella.Count == 0) return null;
                    }
                }

                if (hechizo == ForgelanceCombat.LanceAura && efecto.DiceSide == 2
                    && ForgelanceCombat.IsActor(combate, quienLanza)
                    && MapManager.GetFightWalkable(combate) is { } walkable)
                    huella.RemoveAll(cell => !walkable.Contains(cell));
                if (huella.Count == 0) huella = new List<int> { celdaApuntada };

                var cuando = efecto.EffectId switch
                {
                    // Class auras are applied as they are laid. The lance's blue aura then
                    // updates its buffs on movement without firing a trap sequence.
                    GlifoDeAura when PlayerSpells.Contains(hechizo) || ForgelanceCombat.IsActor(combate, quienLanza)
                        => Jondo.Unity.World.Fights.Disparo.AlPonerse,
                    Trampa => Jondo.Unity.World.Fights.Disparo.AlPisar,
                    GlifoDeInicioDeTurno => Jondo.Unity.World.Fights.Disparo.AlEmpezarElTurno,
                    GlifoDeFinDeTurno => Jondo.Unity.World.Fights.Disparo.AlAcabarElTurno,
                    // Kabahal lays these through child spells. A different spell (19872
                    // or 19931) activates them. They are spent once, even when occupied.
                    // The runic golem also uses a separate spell (20155). A
                    // step or turn start must not debuff it on the same rune again.
                    Runa when quienLanza.MonsterId is 6654 or 6702 => Jondo.Unity.World.Fights.Disparo.AlActivarse,
                    Runa when !PlayerSpells.Contains(hechizo)
                              && (SetsOffItsOwnRunes(hechizo) || SetsOffItsOwnRunes(efecto.DiceNum))
                        => Jondo.Unity.World.Fights.Disparo.AlActivarse,
                    _ => Jondo.Unity.World.Fights.Disparo.AlPisarYAlEmpezar,
                };

                // A class trap with no duration stays until it is stepped on: Desincronización's
                // trap, like the Sram's, carries "duration 0", and read as one round it went away
                // at the Xelor's next turn. A monster's keeps the round: the Trabucador lays its
                // ring again at every turn's end, and kept for good they would pile up behind him.
                int caduca = efecto.EffectId == Trampa && efecto.Duration == 0 && PlayerSpells.Contains(hechizo)
                    ? -1 : Caduca(efecto, ronda);
                var puesto = combate.Poner(new Jondo.Unity.World.Fights.Glifo(
                    quienLanza.Id, huella, efecto.DiceNum, Math.Max(1, efecto.DiceSide),
                    efecto.Value, caduca, efecto.TargetMask, cuando));
                puesto.Centro = celdaApuntada;
                puesto.HechizoQueLoPuso = hechizo;
                puesto.Tipo = efecto.EffectId;
                puesto.ZoneShape = efecto.Forma;
                puesto.ZoneSize = efecto.Tamano;

                return new Outcome
                {
                    Sobre = quienLanza, Caster = quienLanza, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                    Glifo = puesto,
                };
            }

            if (efecto.EffectId == QuitaVida)
            {
                if (sobre == null || !sobre.IsAlive) return null;
                int cuanto = DelDado(efecto.DiceNum, efecto.DiceSide, efecto.Value);
                if (cuanto <= 0) return null;
                return new Outcome
                {
                    Sobre = sobre, Caster = quienLanza, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                    VidaQueSeVa = cuanto, RootCaster = combate.RootCaster,
                };
            }

            if (efecto.EffectId == QuitaPorcentajeDeVida)
            {
                if (sobre == null || !sobre.IsAlive) return null;

                int porciento = efecto.DiceNum != 0 ? efecto.DiceNum : efecto.Value;
                if (porciento <= 0) return null;

                // A delayed row waits for its round, like every other delayed effect. Mutación
                // Inestable (6759), which Capitán Meno hands to his crew, writes 25, 33 and 50 with
                // delays 1, 2 and 3 and a kill at delay 4: all three at the cast killed every
                // monster of his fight before it ever played.
                if (efecto.Delay > 0) return Pendiente(combate, quienLanza, sobre, hechizo, grado, efecto, ronda);

                // On the MAXIMUM, not on what he has left: if it were on what he has left, ninety per
                // cent would never kill anybody however many times it was cast.
                // Except one's own sacrifice, on what one has left: the Sacrogito's spells
                // "sacrifican una parte de la vida del lanzador" -- Berserker 70%, Corte 10% -- and
                // on the maximum Berserker killed him whenever he stood under 70% of his life.
                // And a row whose delay is up, on what is left too: Mutación Inestable's 25, 33 and
                // 50 take a quarter of the maximum each round (75%, 50%, 25%) only that way, and
                // the kill row closes it; on the maximum the third one already killed.
                // Lucrane's Pinsecte halves the target's remaining HP. In the Cave
                // of Toxoliath a second cast otherwise kills even a healthy target.
                // https://www.dofuspourlesnoobs.com/cave-du-toxoliath.html
                const int Pinsecte = 4748;
                int quita = sobre == quienLanza || efecto.Triggers == Esperando || hechizo == Pinsecte
                    ? Math.Max(1, sobre.CurrentHP * porciento / 100)
                    : Math.Max(1, sobre.MaxHP * porciento / 100);

                return new Outcome
                {
                    Sobre = sobre, Caster = quienLanza, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                    Fulmina = false,
                    VidaQueSeVa = quita, RootCaster = combate.RootCaster,
                };
            }

            if (efecto.EffectId == TransfiereVida)
            {
                if (sobre == null || !sobre.IsAlive || !quienLanza.IsAlive) return null;
                if (sobre == quienLanza) return null;

                int porciento = efecto.DiceNum != 0 ? efecto.DiceNum : efecto.Value;
                if (porciento <= 0) return null;

                // From the life the giver HAS LEFT: one cannot give away what one no longer has. And
                // never to the point of killing oneself: he keeps one.
                int cuanto = Math.Min(quienLanza.CurrentHP - 1, quienLanza.CurrentHP * porciento / 100);
                if (cuanto <= 0) return null;

                return new Outcome
                {
                    Sobre = sobre, Caster = quienLanza, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                    VidaTransferida = cuanto,
                };
            }

            if (efecto.EffectId == DevuelvePA)
            {
                int cuantos = efecto.DiceNum != 0 ? efecto.DiceNum : efecto.Value;
                if (cuantos <= 0) return null;

                return new Outcome
                {
                    Sobre = sobre, Caster = quienLanza, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                    Caracteristica = PuntosDeAccion, Cuanto = cuantos,
                };
            }

            if (efecto.EffectId == AcortaLosEfectos)
            {
                int rondas = efecto.DiceNum != 0 ? efecto.DiceNum : efecto.Value;
                if (rondas <= 0 || sobre == null || !sobre.IsAlive) return null;

                // Told whether anything fell or not: the real server sends its jwe 1075 at every
                // cast that carries it, and the client takes the rounds off its own panel.
                var caidos = sobre.Buffs.Acortar(rondas, ronda);
                return new Outcome
                {
                    Sobre = sobre, Caster = quienLanza, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                    EmbrujosCaidos = caidos.Count, RondasAcortadas = rondas,
                    BuffsQuitados = caidos,
                };
            }

            // 2796 is the same "mata al objetivo y reemplaza por la invocación: #1" under another
            // number: the Sadida's Potencia Silvestre and Influencia Vegetal turn an allied tree
            // into a doll with it, the template in the dice and its grade on the side.
            if (efecto.EffectId == MataYReemplaza || efecto.EffectId == MataYReemplazaPorInvocacion)
            {
                if (!sobre.IsAlive) return null;
                if (efecto.DiceNum <= 0) return null;
                if (efecto.Delay > 0) return Pendiente(combate, quienLanza, sobre, hechizo, grado, efecto, ronda);

                return new Outcome
                {
                    Sobre = sobre, Caster = quienLanza, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                    Fulmina = true,
                    Invoca = efecto.DiceNum,
                    EnLaCasillaDelMuerto = true,
                };
            }

            if (EsDobleDelLanzador(efecto.EffectId))
            {
                // A double of the caster on the aimed cell, free and walkable: the Sram's Doble
                // and Conspirador, "un doble controlable que posee las mismas características
                // que el invocador". Put on the board here, as the illusions are; the fight
                // announces it and does what the spell writes for it ("a,U").
                if (celdaApuntada < 0 || sobre != quienLanza) return null;
                // A monster's behaviour (the Doble's Desdoble at the start of the fight) is cast
                // on the caster's own cell, and a cast handed to the victim of a hit (the
                // Shorrokh's 6736 has him cast 6735) aims wherever the hit landed: the double
                // comes out on the nearest free cell.
                if (celdaApuntada == quienLanza.CellId || EnLaCasilla(combate, celdaApuntada) != null)
                {
                    celdaApuntada = CeldaLibreMasCercana(combate, celdaApuntada, null);
                    if (celdaApuntada < 0 || celdaApuntada == quienLanza.CellId) return null;
                }
                var suelo = MapManager.GetFightWalkable(combate);
                if (suelo != null && !suelo.Contains(celdaApuntada)) return null;
                if (EnLaCasilla(combate, celdaApuntada) != null) return null;

                var doble = DobleDe(combate, quienLanza, celdaApuntada);
                combate.Invocar(doble, quienLanza);
                return new Outcome
                {
                    Sobre = quienLanza, Caster = quienLanza, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                    Doble = doble, CasillaDeLaInvocacion = celdaApuntada,
                };
            }

            if (efecto.EffectId == EffectSupport.MonsterIllusions)
                return IlusionesDeMonstruo(combate, quienLanza, sobre, efecto, hechizo, grado, celdaApuntada);

            if (efecto.EffectId == EffectSupport.Illusions)
            {
                // The caster goes to the aimed cell -- a free, walkable one -- and copies of him
                // appear on the cells symmetric to it around the cell he LEFT: the vector from
                // there to the aimed cell, turned a quarter, a half and three quarters. The
                // capture is one sample and fits both readings -- aimed two cells up his own
                // axis, the copies landed two cells down the other three -- and the fixed
                // "two steps down each axis" that was written first put the copies two cells
                // away from a cast aimed one cell away, out of any cross. Turning the aimed
                // vector keeps them at the distance he jumped, in the shape the sheet
                // describes, and the copies go only on cells that are free and walkable, as
                // many as the effect says.
                if (celdaApuntada < 0 || sobre != quienLanza) return null;
                var suelo = MapManager.GetFightWalkable(combate);
                if (suelo != null && !suelo.Contains(celdaApuntada)) return null;
                if (EnLaCasilla(combate, celdaApuntada) != null) return null;

                int origen = quienLanza.CellId;
                quienLanza.MoverA(celdaApuntada);

                var copias = new List<Fighter>();
                int cuantas = Math.Max(1, efecto.DiceNum);
                var (ox, oy) = Jondo.Unity.World.Maps.MapGeometry.CellToPoint(origen);
                var (ax, ay) = Jondo.Unity.World.Maps.MapGeometry.CellToPoint(celdaApuntada);
                int vx = ax - ox, vy = ay - oy;
                // A quarter turn, three quarters, a half: the order the three copies of the
                // capture came out in -- 259, 201, 203 for a jump from 230 to 257.
                foreach (var (dx, dy) in new[] { (-vy, vx), (vy, -vx), (-vx, -vy) })
                {
                    if (copias.Count >= cuantas) break;
                    int celda = Jondo.Unity.World.Maps.MapGeometry.PointToCell(ox + dx, oy + dy);
                    if (celda < 0) continue;
                    if (suelo != null && !suelo.Contains(celda)) continue;
                    if (EnLaCasilla(combate, celda) != null) continue;

                    var copia = new Fighter
                    {
                        Id = combate.SiguienteIdDeInvocado(),
                        Name = "ilusión",
                        CellId = celda,
                        Level = quienLanza.Level,
                        MaxHP = CharacteristicRules.BaseLifeForLevel(quienLanza.Level),
                        SummonCost = 0,
                        JuegaTurno = false,
                        EsIlusion = true,
                        Look = quienLanza.Look,
                        LookBoneId = quienLanza.LookBoneId,
                    };
                    copia.CurrentHP = copia.MaxHP;
                    combate.Invocar(copia, quienLanza);
                    quienLanza.Ilusiones.Add(copia.Id);
                    copias.Add(copia);
                }

                return new Outcome
                {
                    Sobre = quienLanza, Caster = quienLanza, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                    CasillaDesde = origen, CasillaHasta = celdaApuntada,
                    Ilusiones = copias,
                };
            }

            if (efecto.EffectId == EffectSupport.Carry)
            {
                // One at a time, nobody who is already carried or carrying, never oneself.
                if (sobre == quienLanza || quienLanza.Carrying != 0 || sobre.EstaCargado
                    || sobre.Carrying != 0) return null;

                int deDonde = sobre.CellId;
                var put = CarryLink.PickUp(quienLanza, sobre, hechizo, grado, efecto.EffectUid, ronda, combate.SiguienteEmbrujo);

                return new Outcome
                {
                    Sobre = sobre, Caster = quienLanza, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                    Carga = true, CasillaDesde = deDonde, CarryRows = put,
                };
            }

            if (efecto.EffectId == EffectSupport.Throw)
            {
                if (celdaApuntada < 0 || sobre.CarriedBy != quienLanza.Id) return null;
                var suelo = MapManager.GetFightWalkable(combate);
                if (suelo != null && !suelo.Contains(celdaApuntada)) return null;
                if (EnLaCasilla(combate, celdaApuntada) != null) return null;

                int deDonde = quienLanza.CellId;
                var gone = CarryLink.PutDown(quienLanza, sobre);
                sobre.MoverA(celdaApuntada);

                return new Outcome
                {
                    Sobre = sobre, Caster = quienLanza, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                    Lanza = true, CasillaDesde = deDonde, CasillaHasta = celdaApuntada, CarryRows = gone,
                };
            }

            if (efecto.EffectId == EffectSupport.GivesSpell || efecto.EffectId == EffectSupport.TakesSpell)
            {
                // A character's: what is given goes on his bar for the fight, what is taken off it.
                if (sobre == null || sobre.IsMonster || sobre.EsInvocado || efecto.Value <= 0) return null;
                var (dado, suGrado) = SpellCriteria.SpellOfLevel(efecto.Value);
                if (dado <= 0) return null;
                sobre.GrantedSpells.RemoveAll(g => g.Spell == dado);
                if (efecto.EffectId == EffectSupport.GivesSpell)
                {
                    sobre.GrantedSpells.Add((dado, Math.Max(1, suGrado)));
                    sobre.TakenSpells.Remove(dado);
                }
                else sobre.TakenSpells.Add(dado);
                return new Outcome
                {
                    Sobre = sobre, Caster = quienLanza, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                    SpellBarChanged = true,
                };
            }

            if (efecto.EffectId == EffectSupport.ScenePhase)
            {
                // Nothing on the fighter: the fight's own rules bring the phase (FightHandler).
                return new Outcome
                {
                    Sobre = sobre, Caster = quienLanza, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                    ScenePhase = true,
                };
            }

            if (efecto.EffectId == EffectSupport.PlaysStaging)
            {
                // Nothing on the fighter: the board plays the staging (FightHandler).
                return new Outcome
                {
                    Sobre = sobre, Caster = quienLanza, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                    Staging = efecto.DiceNum,
                };
            }

            if (efecto.EffectId == EffectSupport.OutOfPrison)
            {
                // Forced, the jailed being pinned (6630): to the cell, or the free one nearest it.
                if (!sobre.IsAlive) return null;
                // Its die's number names the jail's prison glyph (4040 laid by that spell): while
                // the fight holds one, only who stands on it comes out. The Titan Zuhul's 33384 g3
                // ("4068 33376/157" over the whole board, cast on each one he shut in) took every
                // fighter of the board to 157, the ones never jailed too.
                var carceles = combate.Glifos.Where(g => g.Tipo == EffectSupport.PrisonGlyph
                                                         && efecto.DiceNum > 0 && g.HechizoQueLoPuso == efecto.DiceNum).ToList();
                if (carceles.Count > 0 && !carceles.Any(g => g.Cubre(sobre.CellId))) return null;
                // And out means out: never onto the jail's own cells, which are still ground then.
                int destino = CeldaLibreMasCercana(combate, efecto.DiceSide, sobre, c => carceles.Any(g => g.Cubre(c)));
                if (destino < 0 || destino == sobre.CellId) return null;
                int veniaDe = sobre.CellId;
                sobre.MoverA(destino);
                return new Outcome
                {
                    Sobre = sobre, Caster = quienLanza, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                    CasillaDesde = veniaDe, CasillaHasta = destino,
                };
            }

            if (efecto.EffectId == EffectSupport.EndsTheFight)
            {
                // Nothing on the fighter either: the fight ends once the action that set it off is
                // over (FightHandler.EffectEndedTheFightAsync).
                return new Outcome
                {
                    Sobre = sobre, Caster = quienLanza, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                    EndsTheFight = true,
                };
            }

            if (efecto.EffectId == EffectSupport.EndsTheTurn)
            {
                // Nothing to apply on the fighter: the handler ends the turn once the cast has
                // gone out whole. In the Tymadura capture the jyt follows the last jwe of the
                // cast, with the illusions already placed.
                return new Outcome
                {
                    Sobre = sobre, Caster = quienLanza, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                    AcabaElTurno = true,
                };
            }

            if (efecto.EffectId == EffectSupport.VitalityPercentMalus
                || efecto.EffectId == EffectSupport.VitalityPercentBonus
                || efecto.EffectId == EffectSupport.VitalityPercentBoost
                || efecto.EffectId == EffectSupport.VitalityPercentLoss)
            {
                if (efecto.Delay > 0) return Pendiente(combate, quienLanza, sobre, hechizo, grado, efecto, ronda);
                int porciento = efecto.DiceNum != 0 ? efecto.DiceNum : efecto.Value;
                if (porciento <= 0) return null;

                // Of the MAXIMUM LIFE, base and gear included: the test characters of the
                // captures are naked level-200s at 1,150 life (1,050 of level and the 100 of
                // scrolls), and Vitalidad's 20% goes out as +230 and Último Aliento's -50% as
                // -575. Of the vitality characteristic alone -- 100 -- neither number comes
                // out, and a Yopuka at 1,650 got 120 for his 600 of vitality instead of 330.
                // The panel gets the flat effect, 125 or 153, with the points on it; the sheet
                // gets the vitality hole; the buff carries the points on characteristic 11 so
                // that the sheet refresh finds them, and the handler moves the maximum with it
                // and moves it back when the buff falls.
                // Percentage bonuses use life before combat vitality buffs. In Arbre de vie's
                // capture both successive +100% rows add 630, not 630 then 1260. Likewise
                // the Sacrifiée's +50% and +100% growth must not compound each other, nor the
                // +200% each of Hyakune's eyes takes every turn (20040): a hundred points at birth
                // and two hundred more a turn, not three times what it had.
                int baseLife = efecto.EffectId is EffectSupport.VitalityPercentBonus or EffectSupport.VitalityPercentBoost
                        or EffectSupport.VitalityPercentLoss
                    ? sobre.MaxHP - sobre.Buffs.Puestos.Where(b => !b.Pendiente && b.Caracteristica == VitalityCharacteristic)
                                                     .Sum(b => b.Cuanto)
                    : sobre.MaxHP;
                int puntos = Math.Max(1, baseLife) * porciento / 100;
                if (puntos <= 0) return null;
                if (efecto.EffectId is EffectSupport.VitalityPercentMalus or EffectSupport.VitalityPercentLoss) puntos = -puntos;

                // 1033 never takes the last point; 2845's shares add up, and the one that takes
                // the whole of the life kills.
                bool takesItAll = efecto.EffectId == EffectSupport.VitalityPercentLoss && sobre.MaxHP + puntos <= 0;

                // The row moves his maximum and his life with it, and back when it goes (Fighter.MoveLife).
                int comoSePinta = puntos < 0 ? EffectSupport.VitalityFlatMalus : EffectSupport.VitalityFlatBonus;
                var embrujoDeVida = sobre.Buffs.Poner(new Buff
                {
                    EffectId = comoSePinta,
                    EffectUid = efecto.EffectUid,
                    MaxStacks = efecto.MaxStack,
                    Caracteristica = VitalityCharacteristic,
                    Cuanto = puntos,
                    HechizoOrigen = hechizo,
                    NivelOrigen = grado,
                    Quien = quienLanza.Id,
                    Disparador = AlLanzar,
                    CaducaEnRonda = Caduca(efecto, ronda),
                    EmpiezaEnRonda = Empieza(efecto, ronda),
                    ShareOfLife = !takesItAll,
                }, combate.SiguienteEmbrujo);

                return new Outcome
                {
                    Sobre = sobre, Caster = quienLanza,
                    Efecto = ComoSePinta(efecto, comoSePinta, Math.Abs(puntos)),
                    Buff = embrujoDeVida,
                    Caracteristica = VitalityCharacteristic, Cuanto = puntos,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                };
            }

            if (efecto.EffectId == EscudoPorNivel || efecto.EffectId == EscudoPorVida
                || efecto.EffectId == ShieldPanelEffect)
            {
                int porciento = efecto.DiceNum != 0 ? efecto.DiceNum : efecto.Value;
                if (porciento <= 0) return null;

                // 1020 goes on the CASTER's level and 1039 on the RECEIVER's life. They are two
                // different bases and confusing them gives shields of another order: 150% of the level
                // is 300 points at level 200, and 150% of life would be thousands.
                //
                // And 1040 written in the spell itself is the points, flat: «1000 escudo» on
                // Malefíscof's Nide Joprová, 500 on her Intereses once she is under half her life.
                // 79 spells carry it -- Escudo Espiritual, Yugo Protector, Caballería... -- and it
                // was sent to the panel as a row worth nothing, with no shield behind it.
                int cuanto = efecto.EffectId == ShieldPanelEffect
                    ? porciento
                    : (efecto.EffectId == EscudoPorNivel ? quienLanza.StatLevel : sobre.MaxHP) * porciento / 100;
                if (cuanto <= 0) return null;

                int caduca = Caduca(efecto, ronda);

                // And the panel row, which nothing was sending: the shield held on the server
                // and the client never drew it. Measured on Patada: the bomb gets a jxm of
                // effect 1040 worth the points -- 350, 175% of level 200 -- with the grade and
                // the round it falls, and its sheet gets characteristic 96 at the total. The
                // buff carries no characteristic: the sheet reads the points off the fighter.
                //
                // How many rows live together is the level's maxStack, like any row: Patada is
                // 2 and its second cast adds row 64 next to row 55, both worth 350, sheet at
                // 700; Espada del Juicio is 1 and its second cast drops row 9 for row 13, and
                // the points of the row that went go with it.
                var embrujoDeEscudo = sobre.Buffs.Poner(new Buff
                {
                    EffectId = ShieldPanelEffect,
                    EffectUid = efecto.EffectUid,
                    MaxStacks = efecto.MaxStack,
                    Cuanto = cuanto,
                    HechizoOrigen = hechizo,
                    NivelOrigen = grado,
                    Quien = quienLanza.Id,
                    Disparador = AlLanzar,
                    CaducaEnRonda = caduca,
                    EmpiezaEnRonda = Empieza(efecto, ronda),
                }, combate.SiguienteEmbrujo);
                // A replaced row's points went with it (Buffs.AlIrse, on the fighter), and only
                // then come the new ones: given first, a recast over a row the blows had already
                // emptied took its own points back with the old row and left the new row empty.
                sobre.Escudar(cuanto, caduca);

                return new Outcome
                {
                    Sobre = sobre, Caster = quienLanza,
                    Efecto = ComoSePinta(efecto, ShieldPanelEffect, cuanto),
                    Buff = embrujoDeEscudo,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                    Escudo = cuanto,
                };
            }

            if (efecto.EffectId == SimetricoRespectoAlObjetivo
                || efecto.EffectId == SimetricoRespectoAlLanzador
                || efecto.EffectId == Simetrico)
            {
                // 1104 moves THE CASTER, whomever its row reaches: «teletransporta al lanzador
                // simétricamente con respecto al objetivo», in all of its spells -- Teletransportación,
                // Péndulo, Proyección, Hoja Astral, Éxodo... The row's mask names the target, the
                // pivot. Read as the target moving across its own cell it went nowhere, and the
                // Xelor's Teletransportación did nothing. Cast on a cell (mask C), the cell is the pivot.
                var quienSeMueve = efecto.EffectId == SimetricoRespectoAlObjetivo ? quienLanza : sobre;
                int pivote = efecto.EffectId switch
                {
                    SimetricoRespectoAlLanzador => quienLanza.CellId,
                    SimetricoRespectoAlObjetivo => sobre != quienLanza ? sobre.CellId
                                                 : celdaApuntada >= 0 ? celdaApuntada : sobre.CellId,
                    _ => celdaApuntada >= 0 ? celdaApuntada : quienLanza.CellId,
                };

                int alOtroLado = Jondo.Unity.World.Maps.MapGeometry.Reflejar(quienSeMueve.CellId, pivote);
                return TeletransportarConTelefrag(combate, quienLanza, quienSeMueve, alOtroLado, hechizo, grado, efecto);
            }

            // Back to a cell the fighter stood on: before his last move (1100), when his turn
            // began (1099), when the fight began (784). Kontatrás's Contratiempo sends its target
            // back to its turn-start cell once he is vulnerable ("A,*e56").
            if (EsVueltaAtras(efecto.EffectId))
            {
                // With a delay it waits for its round, and the cell is the one he stands before
                // when it comes: El Tiempo Vuela's 1100 carries a delay of one, «en el siguiente
                // turno», and went off at the cast (FightHandler.ApplyDuePendingAsync plays it).
                if (efecto.Delay > 0) return Pendiente(combate, quienLanza, sobre, hechizo, grado, efecto, ronda);

                // Without a memory of where he was there is nothing to undo, and sending him anywhere
                // would be worse than doing nothing.
                int antes = efecto.EffectId switch
                {
                    AlInicioDelTurno => sobre.CasillaAlEmpezarTurno,
                    AlInicioDelCombate => sobre.CasillaAlEmpezarCombate,
                    _ => sobre.CasillaAnterior,
                };
                return TeletransportarConTelefrag(combate, quienLanza, sobre, antes, hechizo, grado, efecto);
            }

            if (efecto.EffectId == Teletransportar)
            {
                if (celdaApuntada < 0) return null;
                if (sobre.CellId == celdaApuntada) return null;

                // The ground rules. A cell that cannot be stepped on, or that already has somebody on
                // it, leaves the teleport undone: that is better than sending anybody into a hole,
                // which is what happened with pushes before the ground was looked at.
                var pisables = MapManager.GetFightWalkable(combate);
                if (pisables != null && !pisables.Contains(celdaApuntada)) return null;
                if (combate.DisabledCells.Contains(celdaApuntada)) return null;

                foreach (var otro in Todos(combate))
                {
                    if (otro != null && otro.IsAlive && otro.CellId == celdaApuntada
                        && !combate.StruckDownThisCast.Contains(otro.Id)) return null;
                }

                int deDonde = sobre.CellId;
                sobre.MoverA(celdaApuntada);

                return new Outcome
                {
                    Sobre = sobre, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                    CasillaDesde = deDonde, CasillaHasta = celdaApuntada,
                };
            }

            if (efecto.EffectId == IntercambiarPosiciones || efecto.EffectId == IntercambioForzado)
            {
                if (sobre == quienLanza) return null;
                if (sobre.CellId == quienLanza.CellId) return null;

                // Nobody pinned changes places: either side Indesplazable, Pesante or Arraigado
                // (cantBeMoved / cantSwitchPosition) and the swap does not happen, as the
                // teleports' and telefrags' already did not. The Anutrof's Subterráneo swapped
                // with an Indesplazable foe all the same. A forced swap is a boss's: it stays so.
                if (efecto.EffectId == IntercambiarPosiciones && (NoSeDejaMover(sobre) || NoSeDejaMover(quienLanza))) return null;

                // The ground is not looked at here: both cells are already being stood on by somebody,
                // so by definition they can be stood on. And whether they are taken is not looked at
                // either, because both are, and that is precisely why the swap is possible.
                int delObjetivo = sobre.CellId;
                int delLanzador = quienLanza.CellId;

                sobre.MoverA(delLanzador);
                quienLanza.MoverA(delObjetivo);

                return new Outcome
                {
                    Sobre = sobre, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                    CasillaDesde = delObjetivo, CasillaHasta = delLanzador,
                    Tambien = quienLanza,
                    CasillaDesdeDelOtro = delLanzador, CasillaHastaDelOtro = delObjetivo,
                };
            }

            bool hastaLaCasilla = efecto.EffectId == EffectSupport.PushToTargetCell
                                  || efecto.EffectId == EffectSupport.PullToTargetCell;
            if (efecto.EffectId == Empujar || efecto.EffectId == EffectSupport.PushWithoutDamage ||
                efecto.EffectId == EmpujeForzado || efecto.EffectId == TironForzado ||
                efecto.EffectId == Tirar || efecto.EffectId == Retroceder || efecto.EffectId == Avanzar ||
                hastaLaCasilla)
            {
                // How many cells: the die, and if not, the value. "Hasta la casilla objetivo" is
                // as many as separate the one moved from the aimed cell, and the direction is
                // the caster's line, not the aimed cell's: the aimed cell is where it ENDS.
                int cuantas = hastaLaCasilla
                    ? Jondo.Unity.World.Maps.MapGeometry.Distance(sobre.CellId, celdaApuntada)
                    : efecto.DiceNum != 0 ? efecto.DiceNum : efecto.Value;
                if (cuantas <= 0) return null;
                if (efecto.EffectId == Tirar || efecto.EffectId == EffectSupport.PullToTargetCell
                    || efecto.EffectId == TironForzado) cuantas = -cuantas;

                // Through the portals the spell leaves from the way out, and it is from there
                // that it pushes and pulls: Terapia aimed at the portal on 353, out of the one on
                // 371 onto -1 at 411, drew him two cells towards 371 in the client's preview, and
                // two towards the Selatrop on 313 here, to 382.
                int castFrom = combate.ProjectedFrom >= 0 ? combate.ProjectedFrom : quienLanza.CellId;
                int centroDelEmpuje = hastaLaCasilla ? castFrom : celdaApuntada;

                // "Moves back" and "Moves forward" move THE CASTER, not the target. It is what Tiro de
                // Repliegue does, which gives range and takes a step back; the target only serves to
                // know what he moves away from. Measured in its capture: the Cra was on 411, cast at
                // 410 and ended up on 412, moving away from the aimed cell.
                bool alLanzador = efecto.EffectId == Retroceder || efecto.EffectId == Avanzar;
                if (alLanzador)
                {
                    // Cast at his own cell by a hook, what he moves away from or towards is the
                    // one the mask names: the Tanukis' 16707, "A,O" under DM and DR, steps them
                    // back from whoever hit them in melee and forward to whoever hit them from
                    // range. Judged from their own cell, it had no direction and they never moved.
                    if (centroDelEmpuje == quienLanza.CellId && sobre != quienLanza && !hastaLaCasilla)
                        centroDelEmpuje = sobre.CellId;
                    sobre = quienLanza;
                    if (efecto.EffectId == Avanzar) cuantas = -cuantas;
                }

                // UNMOVABLE: he does not move, and therefore does NOT take collision damage EITHER.
                //
                // The difference matters and is easy to get wrong: it is not that the damage is reduced
                // to zero, it is that without displacement there is no crash, even with the wall right
                // at his back. A pushed one lacking room DOES pay; this one does not.
                //
                // The state's number is measured: of the 25 spells whose Spanish description names the
                // Unmovable state, 21 apply 97 and the next candidate comes up in 1. And the 155 spells
                // that set it read by themselves: Remache, Atracción Estabilizadora, Bombinmóvil,
                // Patinaje.
                //
                // Careful: STATE 97 has nothing to do with CHARACTERISTIC 97, which is the life the
                // player is missing. Same number, two different spaces.
                // And the catalogue names the 97 among 22 states with cantBeMoved and 25 with
                // cantBePushed -- Arraigado, Pesadilla, Cénit... -- which the client's own
                // SpellStateData flags; those are read from datos/spell_states.json.
                if (efecto.EffectId != EmpujeForzado && efecto.EffectId != TironForzado &&
                    (sobre.Buffs.TieneEstado(Indesplazable) || SpellStates.PinsInPlace(sobre))) return null;

                // And a creature whose template has no CanBePushed bit is never pushed or pulled,
                // not even by a forced push: Bolgrot's spirit stays put while every astral jump
                // drives the fires one cell. Stepping back or forward is the caster's own move.
                // Except the forced move whose mask names that very creature: it exists only to
                // move it. Moon's totems (6165, "A,F2818") step towards whoever hits them with their
                // element, and their template has no such bit either.
                if (!alLanzador && !IsForcedMoveOf(efecto, sobre) && MonsterFlags.TemplatePinsInPlace(sobre)) return null;

                var ocupadas = new HashSet<int>();
                foreach (var otro in Todos(combate))
                    if (otro != null && otro.IsAlive && !otro.EstaCargado && otro != sobre) { ocupadas.Add(otro.CellId); ocupadas.UnionWith(otro.ExtraCells); }

                int desde = sobre.CellId;
                // The cells that can be stepped on in the arena. They went as null, which means "do not
                // look at the ground", and that is why the piwis ended up in a hole or off the map: the
                // only border left was the edge of the 560-cell grid, which is much larger than a map's
                // floor.
                // A prison's border stops it as an obstacle would (FightPrisons).
                var pisables = FightPrisons.GroundFrom(combate, MapManager.GetFightWalkable(combate), sobre.CellId);
                // Moved since the cast found him -- by one of its blows' hooks, Resonancia's
                // Teleportal, or by one of its own rows -- he is pushed from where he is now, the
                // way the spell found him (FightInstance.CastLanded). Bolaloca pulls 10 and then
                // pushes 10 («attire la cible de 10 cases puis la repousse de 10»): judged from
                // where the pull left him, the push drove him back into the Cuerola every time.
                int judgedFrom = combate.CellsTheCastFound != null
                                 && combate.CellsTheCastFound.TryGetValue(sobre, out int foundOn)
                                 && foundOn != sobre.CellId ? foundOn : -1;
                // AND A BOMB WALL STOPS IT. "Desplazar una entidad a un muro detendra su
                // desplazamiento y le infligira danos", says the class sheet; it steps onto the
                // wall cell and goes no further. Which walls count for THIS fighter is the whole
                // rule -- Kabum, its own bombs, once a turn -- and that lives in BombWalls.
                // And so does a trap that catches him (StoppingCells), and a portal that is on,
                // which takes him (PortalStops).
                var empujon = Jondo.Unity.World.Maps.Zone.Push(
                    centroDelEmpuje, castFrom, desde, cuantas,
                    pisables: pisables, ocupadas: ocupadas,
                    paran: StoppingCells(combate, sobre),
                    judgedFrom: judgedFrom, portal: PortalStops(combate, sobre, efecto));

                sobre.MoverA(empujon.ToCell);
                var (colision, pared, aLaPared, detras) = CollisionOf(combate, quienLanza, sobre, efecto,
                                                                      cuantas, empujon, ronda);

                // It leaves with nothing ONLY if there is no damage either: when the pushed one has not
                // a single free cell he does not move, but he takes the whole blow. Measured: in that
                // case the real server does not send the displacement, only the damage.
                if (empujon.ToCell == desde && colision <= 0)
                {
                    Program.LogDebug($"[Fight] Spell {hechizo} effect {efecto.EffectId} cannot move {sobre.Id} from cell {desde}: the way is blocked.");
                    return null;
                }

                return new Outcome
                {
                    Sobre = sobre, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                    CasillaDesde = desde, CasillaHasta = empujon.ToCell,
                    CollisionDamage = colision,
                    Blocker = pared,
                    CollisionDamageToBlocker = aLaPared,
                    FurtherBlockers = detras,
                    PastThePortal = LeftPastThePortal(empujon),
                };
            }

            if (Invocaciones.Contains(efecto.EffectId))
            {
                // "Summons: #1", with the creature's template in the die. The engine does not bring it
                // onto the board: an identifier has to be handed out, the turn order rebuilt and the
                // client told, and that belongs to whoever drives the fight.
                if (efecto.DiceNum <= 0) return null;
                return new Outcome
                {
                    Sobre = sobre, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                    Invoca = efecto.DiceNum,
                    CasillaDeLaInvocacion = celdaApuntada,
                };
            }

            if (efecto.EffectId == LanzarHechizo || efecto.EffectId == DispararHechizo ||
                efecto.EffectId == NearestTargetExecuteSpell)
            {
                // "Casts the die's spell at the side's grade". It is the attitudes' hook: Amarillo
                // Ocre's grade 1 does nothing by itself, it only says when to cast its grades 2 and 3.
                if (efecto.DiceNum <= 0) return null;
                // A few spells list every candidate and the server picks one (ChosenCasts).
                if ((efecto.EffectId == LanzarHechizo || efecto.EffectId == DispararHechizo)
                    && !ChosenCasts.Allows(combate, hechizo, efecto.DiceNum)) return null;
                return new Outcome
                {
                    Sobre = sobre,
                    Efecto = efecto,
                    HechizoOrigen = hechizo,
                    NivelOrigen = grado,
                    HechizoEncadenado = efecto.DiceNum,
                    GradoEncadenado = efecto.DiceSide > 0 ? efecto.DiceSide : 1,
                };
            }

            // "Desactiva el estado #3": a row that holds the state switched off while it lives.
            // The state is not taken away -- nothing puts it back when the row falls, and in
            // Kontatrás's fight it is back the turn after -- it just stops counting. 952 used to
            // fall into the characteristic path by its catalogue row (characteristic 71), which
            // left a "+56" nobody read and the Count invulnerable for good.
            if (efecto.EffectId == EffectSupport.DisableState)
            {
                int apagado = efecto.Value != 0 ? efecto.Value : efecto.DiceNum;
                if (apagado == 0 || !sobre.IsAlive) return null;
                // Piautre opens the Kolosso until the next turn of the opposing summon
                // that struck it. The boss casts the reaction, but does not count its duration.
                var durationOwner = hechizo == 2523 && apagado == 56 && sobre.MonsterId == 2986
                    && combate.TriggeringAttacker is { EsInvocado: true } attacker
                    && attacker.TeamId != sobre.TeamId ? attacker : quienLanza;
                return new Outcome
                {
                    Sobre = sobre,
                    Efecto = efecto,
                    HechizoOrigen = hechizo,
                    NivelOrigen = grado,
                    Buff = sobre.Buffs.Poner(new Buff
                    {
                        EffectId = efecto.EffectId,
                        EffectUid = efecto.EffectUid,
                        MaxStacks = efecto.MaxStack,
                        Estado = apagado,
                        HechizoOrigen = hechizo,
                        NivelOrigen = grado,
                        Quien = durationOwner.Id,
                        Disparador = AlLanzar,
                        CaducaEnRonda = Caduca(efecto, ronda),
                        EmpiezaEnRonda = Empieza(efecto, ronda),
                    }, combate.SiguienteEmbrujo),
                };
            }

            if (efecto.EffectId == PonerEstado || efecto.EffectId == QuitarEstado)
            {
                int estado = efecto.Value != 0 ? efecto.Value : efecto.DiceNum;
                if (estado == 0) return null;

                // A delayed state goes on -- or comes off -- when its round comes, including
                // the successive growth stages of a player's Sacrifiée.
                if (efecto.Delay > 0)
                    return Pendiente(combate, quienLanza, sobre, hechizo, grado, efecto, ronda);
                var barridos = new List<Buff>();
                // Remove the previous lunar phase and its visible buff as part of the same
                // transition. The authored EON removal rows may still run; they are idempotent.
                if (IsLunarCycle(hechizo, grado) && IsLunarPhaseRow(efecto))
                    for (int previous = 1199; previous <= 1206; previous++)
                        if (previous != estado) barridos.AddRange(sobre.Buffs.QuitarEstadoConEmbrujos(previous));

                // THE COMBO IS NOT JUST ANY STATE, and treating it as one broke three things at once.
                // It is a ladder of mutually exclusive rungs that only a bomb can carry, so here its
                // three rules are imposed before touching anything:
                //
                //   1. ONLY ON A BOMB. Polvora and Mosquete chain the combo spell with masks this
                //      engine cannot narrow -- "P", "h" --, and not knowing whom to aim at it fell
                //      on the caster: the Rogue ended up with Combo IV on his own panel and the bomb
                //      did not go up.
                //   2. ONE RUNG AND NOT TWO. The spell's ladder sets the first one again on every
                //      pass -- its mask excludes 2485 onwards but not 2484 -- and we announced it to
                //      the client before removing it, so the bomb always looked like Combo I however
                //      much the server raised it.
                //   3. NOTHING ABOVE FIFTEEN. "El combo aumenta de 1 a 15 maximo", says the class
                //      sheet. The spell's ladder has eighteen rungs and the bombs reached 18; the
                //      three at the top pay the same as fifteen, so going higher gave nothing and the
                //      client cannot draw them.
                if (Combo.EsPeldano(estado))
                {
                    if (efecto.EffectId == PonerEstado)
                    {
                        if (!Bombs.Is(sobre.MonsterId)) return null;

                        int ahora = Combo.LevelOf(sobre);
                        int sube = Combo.NivelDelPeldano(estado);

                        // NOT DOWN, BUT REPEATING IS FINE. The real server sets the rung it is already on
                        // again before raising it -- measured in «tymador-explobomba resiliente», where frames
                        // 248 and 249 send 2484 and 2485 in a row, with nothing in between -- and refusing it,
                        // our flow stopped looking like theirs exactly where the client draws the Roman
                        // numeral. Really refusing is needed in two cases and only two: going down a rung, and
                        // going past fifteen.
                        if (sube < ahora) return null;
                        if (sube > ahora && ahora >= Combo.Tope) return null;

                        // AND THE OLD ONES ARE ANNOUNCED. Removing them silently is what left the bomb at Combo
                        // I forever: the server raised it -- it can be seen in the log, «-5 is at level 13,
                        // +280%» -- but the client still had rung 1 on because nobody had told it to remove it,
                        // and that is the one it drew.
                        foreach (int viejo in Combo.Ladder())
                        {
                            if (viejo == estado) continue;
                            barridos.AddRange(sobre.Buffs.QuitarEstadoConEmbrujos(viejo));
                        }
                    }
                    // IF IT HAS NOT GONE UP, NOTHING IS SWEPT EITHER. Each rung of the ladder carries a 951
                    // behind it that removes the previous one, and with the cap in place this happened: on
                    // reaching fifteen the 950 of sixteen was refused but its 951 still removed fifteen, the
                    // bomb was left without combo and started again from the bottom. It showed plainly in
                    // the test: twenty-five casts and the bomb at level 9, which is fifteen up, zero, and
                    // nine again.
                    else if (Combo.LevelOf(sobre) == Combo.NivelDelPeldano(estado))
                    {
                        return null;
                    }
                }

                bool estadoNuevo = efecto.EffectId == PonerEstado
                                   && !sobre.Buffs.Puestos.Any(b => b.Estado == estado && b.EffectId == PonerEstado);
                if (efecto.EffectId == PonerEstado) sobre.Buffs.PonerEstado(estado);
                if (efecto.EffectId == QuitarEstado)
                {
                    barridos.AddRange(sobre.Buffs.QuitarEstadoConEmbrujos(estado));
                }
                int estadoPerdido = efecto.EffectId == QuitarEstado && barridos.Any(b => b.Estado == estado)
                                    && !sobre.Buffs.TieneEstado(estado) ? estado : 0;
                IReadOnlyList<Buff> quitados = barridos;

                return new Outcome
                {
                    Sobre = sobre,
                    Efecto = efecto,
                    HechizoOrigen = hechizo,
                    NivelOrigen = grado,
                    EstadoNuevo = estadoNuevo,
                    EstadoPerdido = estadoPerdido,
                    Buff = efecto.EffectId == PonerEstado
                        ? sobre.Buffs.Poner(new Buff
                        {
                            EffectId = efecto.EffectId,
                            EffectUid = efecto.EffectUid,
                            MaxStacks = efecto.MaxStack,
                            Estado = estado,
                            HechizoOrigen = hechizo,
                            NivelOrigen = grado,
                            Quien = quienLanza.Id,
                            Disparador = AlLanzar,
                            CaducaEnRonda = Caduca(efecto, ronda),
                            EmpiezaEnRonda = Empieza(efecto, ronda),

                            // THE RUNG STACKS, and not on a whim: it is what stops a BUFF
                            // NUMBER FROM BEING REUSED. Without it, setting again the rung the
                            // bomb already holds fell into the "this one was already here" branch
                            // of Buffs.Poner, which hands back the same object with the same
                            // number, so the client got buff 1 with state 2484 twice and its
                            // removal once. The real server never reuses a number, not once: in
                            // "tymador-explobomba resiliente" the same bomb carries 2484 as buff
                            // 19 and again as buff 23, and takes BOTH off -- frames 260 and 261 --
                            // before stepping it up. Here the opposite happened, and that is why
                            // the bomb sat on Combo I: the client paints the STATE NAME -- text
                            // 1026062 is "Combo I", 1026067 is "Combo II" -- and one of the two
                            // 2484s nobody had withdrawn stayed on it.
                            //
                            // Stacking leaves no two rungs alive: the sweep above calls
                            // QuitarEstadoConEmbrujos, which takes away EVERY copy of the state.
                            Apila = Combo.EsPeldano(estado),
                        }, combate.SiguienteEmbrujo)
                        : null,
                    BuffsQuitados = quitados,
                };
            }

            if (efecto.EffectId == QuitarEfectosDeHechizo)
            {
                int hechizoQuitado = efecto.Value != 0 ? efecto.Value : efecto.DiceNum;
                if (hechizoQuitado <= 0) return null;

                // AND IF THAT SPELL IS ONE OF THE TARGET OWN PASSIVES, IT IS DISARMED. This is how
                // "1 vez por combate" is written in the data: the Silver Dofus (18672) fires its
                // grade 2 under "C,V20", and that grade carries a 406 on 18672 itself -- take my
                // own effects away, so I never fire again. Buffs alone were being removed and the
                // attitude stayed armed, ready to heal 30% at every turn start spent under 20%.
                if (sobre.Buffs.Actitudes.Remove(hechizoQuitado))
                {
                    Program.LogDebug($"[Fight] {sobre.Id} loses attitude {hechizoQuitado}: " +
                                     $"effect 406 of spell {hechizo} disarms it.");
                }
                // Its grades cast before are gone with their effects: the Burlador de la Muerte's
                // grade 3 (under half his life) takes grade 2's "lose 10% at the turn start" away.
                sobre.Buffs.GradosLanzados.RemoveWhere(g => g.Spell == hechizoQuitado);

                return new Outcome
                {
                    Sobre = sobre,
                    Efecto = efecto,
                    HechizoOrigen = hechizo,
                    NivelOrigen = grado,
                    // A 406 on the very spell being cast takes away what its earlier casts left, not
                    // what this cast has just put: Centinela ends on "406 32475" after its +range
                    // and +damage, and took them away again at once -- its sheet's buff never stayed.
                    // On another spell -- a child of the cast, Flecha Masacrante's 32461 -- it is the
                    // cast clearing its own rows, and they go.
                    BuffsQuitados = hechizoQuitado == combate.CastRootSpell && combate.CastRowsAfter != int.MaxValue
                        ? sobre.Buffs.QuitarDelHechizoAntesDe(hechizoQuitado, combate.CastRowsAfter)
                        : sobre.Buffs.QuitarDelHechizo(hechizoQuitado),
                };
            }

            if (efecto.EffectId == QuitaUnGradoDeUnHechizo)
            {
                int hechizoQuitado = efecto.Value;
                int gradoQuitado = efecto.DiceSide != 0 ? efecto.DiceSide : efecto.DiceNum;
                if (sobre == null || hechizoQuitado <= 0 || gradoQuitado <= 0) return null;
                return new Outcome
                {
                    Sobre = sobre, Caster = quienLanza, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                    BuffsQuitados = sobre.Buffs.QuitarDelHechizo(hechizoQuitado, gradoQuitado),
                };
            }

            if (efecto.EffectId == CuraAlAtacante)
            {
                var atacante = combate.TriggeringAttacker;
                int porciento = efecto.Value != 0 ? efecto.Value : efecto.DiceNum;
                if (atacante == null || !atacante.IsAlive || porciento <= 0 || combate.DanoDelDisparo <= 0) return null;
                return ApplyHealing(combate, quienLanza, atacante, hechizo, grado, efecto, ronda,
                                    combate.DanoDelDisparo * porciento / 100);
            }

            if (efecto.EffectId == Punishment)
            {
                int damage = combate.DanoDelDisparo;
                if (sobre == null || !sobre.IsAlive || damage <= 0 || efecto.DiceNum <= 0) return null;
                var key = (sobre.Id, ronda);
                int already = combate.PunishmentGained.TryGetValue(key, out int gained) ? gained : 0;
                int gain = efecto.DiceSide > 0 ? Math.Min(damage, efecto.DiceSide - already) : damage;
                if (gain <= 0) return null;
                combate.PunishmentGained[key] = already + gain;
                // Its own row, under the trigger it came from so the blows' bonuses add up
                // instead of replacing one another.
                var bonus = new SpellEffect
                {
                    EffectId = efecto.DiceNum, EffectUid = efecto.EffectUid, DiceNum = gain,
                    Duration = Math.Max(1, efecto.Value), Dispellable = efecto.Dispellable,
                    Triggers = efecto.Triggers,
                };
                return AplicarSinRelevo(combate, quienLanza, sobre, hechizo, grado, bonus, ronda);
            }

            if (efecto.EffectId == CuraPorElDanoOcasionado || efecto.EffectId == CuraPorElDanoSufrido)
            {
                int porciento = DelDado(efecto.DiceNum, efecto.DiceSide, efecto.Value);
                // "Sufridos" is the life the blow took, not what it would have: the yokai of «De la
                // mano» heals 150% of each hit behind his 1-life threshold, «plus le Yokai aura de PV,
                // plus vous pourrez taper et plus vous pourrez soigner». The whole blow healed him
                // to his maximum, and so dead, from the first hit.
                int sufrido = efecto.EffectId == CuraPorElDanoSufrido
                    ? combate.VidaQuitadaPorElDisparo ?? combate.DanoDelDisparo
                    : combate.DanoDelDisparo;
                if (sobre == null || !sobre.IsAlive || porciento <= 0 || sufrido <= 0) return null;
                return ApplyHealing(combate, quienLanza, sobre, hechizo, grado, efecto, ronda,
                                    sufrido * porciento / 100);
            }

            if (efecto.EffectId == EffectSupport.ProposesChoice)
            {
                // A character's to answer: the server waits for his kso (FightChoices).
                if (sobre == null || sobre.IsMonster || sobre.IsBot || efecto.Value <= 0) return null;
                return new Outcome
                {
                    Sobre = sobre, Caster = quienLanza, Efecto = efecto,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                    Choice = efecto.Value,
                };
            }

            if (efecto.EffectId == CambiarApariencia || efecto.EffectId == EffectSupport.ChangeAppearance)
            {
                if (efecto.Delay > 0) return Pendiente(combate, quienLanza, sobre, hechizo, grado, efecto, ronda);
                int apariencia = efecto.Value != 0 ? efecto.Value : efecto.DiceNum;
                if (apariencia <= 0) return null;

                var puesto = sobre.Buffs.Poner(new Buff
                {
                    EffectId = efecto.EffectId,
                    EffectUid = efecto.EffectUid,
                    MaxStacks = efecto.MaxStack,
                    Apariencia = apariencia,
                    HechizoOrigen = hechizo,
                    NivelOrigen = grado,
                    Quien = quienLanza.Id,
                    Disparador = AlLanzar,
                    CaducaEnRonda = Caduca(efecto, ronda),
                    EmpiezaEnRonda = Empieza(efecto, ronda),
                }, combate.SiguienteEmbrujo);

                return new Outcome
                {
                    Sobre = sobre,
                    Efecto = efecto,
                    Buff = puesto,
                    Apariencia = apariencia,
                    HechizoOrigen = hechizo,
                    NivelOrigen = grado,
                };
            }

            // The ones that tune a specific spell: basic damage and range, and the rest of the
            // catalogue's category 3 (SpellModifiers). The spell goes in the die and what is added,
            // in the value. A pin is a value even at zero: Bestialidad's "2905 on 13791, value 0"
            // goes out in the molosse capture as a row with no f10, and holds the spell to 0.
            if (Enum.IsDefined(typeof(SpellAspect), efecto.EffectId) && efecto.EffectId != 0)
            {
                var que = (SpellAspect)efecto.EffectId;
                int cuanto = efecto.Value;
                if (efecto.DiceNum <= 0 || (cuanto == 0 && !SpellModifiers.PinsAValue(que))) return null;

                var puesto = sobre.Buffs.Poner(new Buff
                {
                    EffectId = efecto.EffectId,
                    EffectUid = efecto.EffectUid,
                    MaxStacks = efecto.MaxStack,
                    Sobre = que,
                    HechizoAfectado = efecto.DiceNum,
                    Cuanto = cuanto,
                    HechizoOrigen = hechizo,
                    NivelOrigen = grado,
                    Quien = quienLanza.Id,
                    Disparador = AlLanzar,
                    CaducaEnRonda = Caduca(efecto, ronda),
                    EmpiezaEnRonda = Empieza(efecto, ronda),
                }, combate.SiguienteEmbrujo);
                return new Outcome
                {
                    Sobre = sobre, Efecto = efecto, Buff = puesto,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                };
            }

            // "-N de daños recibidos" right away (105 with a roll, 265): a row with the cut
            // in it, read when a blow lands. The catalogue hangs it on characteristic 16 with
            // no sign, so the generic path made a row that cut nothing.
            if (EsReduccionDeDanoRecibido(efecto.EffectId))
            {
                int corte = DelDado(efecto.DiceNum, efecto.DiceSide, efecto.Value);
                if (corte <= 0) return null;
                var fila = sobre.Buffs.Poner(new Buff
                {
                    EffectId = efecto.EffectId,
                    EffectUid = efecto.EffectUid,
                    MaxStacks = efecto.MaxStack,
                    Cuanto = corte,
                    HechizoOrigen = hechizo,
                    NivelOrigen = grado,
                    Quien = quienLanza.Id,
                    Disparador = AlLanzar,
                    CaducaEnRonda = Caduca(efecto, ronda),
                    EmpiezaEnRonda = Empieza(efecto, ronda),
                }, combate.SiguienteEmbrujo);
                return new Outcome
                {
                    Sobre = sobre, Efecto = efecto, Buff = fila,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                };
            }

            // The steals -- points, characteristics, range -- are two rows, and are done in
            // ResolveEffects through Robar: nothing of them reaches this far.

            // Fixed healing uses one roll for the whole zone. Distance falloff changes only that
            // shared base; Intelligence, flat heals and the target's received-healing multiplier
            // are then applied independently. Power and damage bonuses never participate.
            // Rivet (3196) restores 100 or 200 HP even when the character standing on
            // the glyph has high intelligence. Keep normal healing limits and triggers.
            if (efecto.EffectId == EffectSupport.FlatHeal)
                return ApplyHealing(combate, quienLanza, sobre, hechizo, grado, efecto,
                                    ronda, DelDado(efecto.DiceNum, efecto.DiceSide, efecto.Value));

            if (EsCuraFija(efecto.EffectId))
            {
                if (sobre == null || !sobre.IsAlive) return null;

                int baseHeal = sharedHealRoll != int.MinValue
                    ? sharedHealRoll
                    : DelDado(efecto.DiceNum, efecto.DiceSide, efecto.Value);
                baseHeal = ConLosAzares(efecto, quienLanza, sobre, ronda, baseHeal);
                if (baseHeal <= 0) return null;

                // The spell's own basic healing (2935), added to the roll the way 293 is added
                // to a blow's: Coro Estridente's +5, +10, +15 on 25861, the Zurcarák's cards on
                // 12858.
                baseHeal += SpellModifiers.BaseHeal(quienLanza, hechizo, ronda);

                baseHeal = ConLaCaidaDeLaZona(baseHeal, efecto,
                    FalloffCells(efecto, combate.AreaOrigin(quienLanza, celdaApuntada), celdaApuntada, sobre.CellId));

                // The characteristic of the effect's ELEMENT. It is no longer always intelligence: with
                // the five heals active, water scales with chance, air with agility and earth with
                // strength. That is why this was a lookup and not a nailed-in 15.
                // 3002 heals in the caster's best element -- the catalogue's element 5, "the
                // best", which is a question to the caster, the same one 2822 asks for a blow.
                int elementOfHeal = efecto.Element >= 0
                    ? efecto.Element
                    : DatabaseManager.EffectElement(efecto.EffectId);
                if (efecto.EffectId == CuraDelMejorElemento || elementOfHeal == ElementoMejor)
                    elementOfHeal = MejorElementoDe(quienLanza, ronda);
                int healCharacteristic = CharacteristicOfElement(elementOfHeal);

                int intelligence = StatOf(quienLanza, healCharacteristic)
                    + quienLanza.Buffs.De(healCharacteristic, ronda)
                    + PercentOfOwnPoints(quienLanza, healCharacteristic, ronda);
                int flatHeals = quienLanza.Otra(HealsCharacteristic)
                    + quienLanza.Buffs.De(HealsCharacteristic, ronda);
                int receivedMultiplier = sobre.Buffs.Multiplicador(ReceivedHealingPercent, ronda);
                int points = CalculateFixedHeal(baseHeal, intelligence, flatHeals,
                                                receivedMultiplier);
                return ApplyHealing(combate, quienLanza, sobre, hechizo, grado, efecto,
                                    ronda, points);
            }

            // Heals as a percentage of maximum life. The die is the PERCENTAGE, not the points: the
            // Survival Beacon heals seven per cent of the receiver's maximum, and on the wire that
            // already travels resolved into points.
            if (efecto.EffectId == CuraPorcentual)
            {
                if (sobre == null || !sobre.IsAlive) return null;
                int cuanto = efecto.DiceNum != 0 ? efecto.DiceNum : efecto.Value;
                if (cuanto <= 0) return null;

                int puntos = Math.Max(1, sobre.MaxHP * cuanto / 100);
                return ApplyHealing(combate, quienLanza, sobre, hechizo, grado, efecto,
                                    ronda, puntos);
            }

            // The ones that MULTIPLY: "damage taken x110%", "heals received x50%". They touch no
            // characteristic, so they are stored with their percentage in the buff and whoever
            // works out the blow looks them up by their effect number.
            if (DatabaseManager.EsMultiplicador(efecto.EffectId))
            {
                int cuanto = efecto.DiceNum != 0 ? efecto.DiceNum : efecto.Value;
                if (cuanto <= 0) return null;

                var puestoMult = sobre.Buffs.Poner(new Buff
                {
                    EffectId = efecto.EffectId,
                    EffectUid = efecto.EffectUid,
                    MaxStacks = efecto.MaxStack,
                    Cuanto = cuanto,
                    HechizoOrigen = hechizo,
                    NivelOrigen = grado,
                    Quien = quienLanza.Id,
                    Disparador = AlLanzar,
                    CaducaEnRonda = Caduca(efecto, ronda),
                    EmpiezaEnRonda = Empieza(efecto, ronda),
                    Apila = SeApila(efecto),
                }, combate.SiguienteEmbrujo);

                return new Outcome
                {
                    Sobre = sobre, Efecto = efecto, Buff = puestoMult,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                };
            }

            // Invisibility (150) is a flag of one: "jxm 150 f1=1" on a row whose catalogue dice
            // are empty, in the Sram's Invisibilidad capture (frame 10) and in Bruma's (59, 64),
            // with the sheet's 24 at 1 just before it. Rolled as written it came out as nothing,
            // a bare panel row.
            if (efecto.EffectId == EffectSupport.Visibility && efecto.DiceNum == 0 && efecto.Value == 0)
                efecto = ComoSePinta(efecto, efecto.EffectId, 1);

            // And everything else: whatever touches a characteristic, with the sign the catalogue says.
            //
            // The die is ROLLED. In the catalogue, diceNum is the minimum and diceSide the maximum --
            // there are effects of «one or two AP» (1 and 2) and of «two or three» (2 and 3) --, and
            // here the minimum was always taken, so a spell that can remove up to three always
            // removed two. When diceSide is zero, the quantity is fixed and there is nothing to roll.
            // Category 2 is intentionally absent from passive equipment stats. In an
            // actual attack (spell 0), 101 and 127 still roll AP/MP loss and fire the
            // usual loss triggers, including Rasage in the Rasboul dungeon.
            var (caracteristica, signo) = (hechizo, efecto.EffectId) switch
            {
                (0, 101) => (PuntosDeAccion, -1),
                (0, 127) => (PuntosDeMovimiento, -1),
                _ => DatabaseManager.EffectMeta(efecto.EffectId),
            };
            int cantidad = caracteristica != 0 && signo != 0
                ? DelDado(efecto.DiceNum, efecto.DiceSide, efecto.Value) * signo
                : 0;

            // And never more than he has left. It is the same the STEAL points branch a few lines
            // above already did, and it was missing here: that is why a spell could leave a
            // creature without its six movement points at once. Also, what is announced has to be
            // what was really removed, not what was meant to be removed.
            //
            // And a "retira" is ROLLED, point by point, against the target's dodge: what he
            // dodges goes out as a 308/309 and what lands as a "-N PA/PM" row with the N that
            // landed. Nothing rolled, nothing dodged, every removal took every point: that is
            // how it was, and how it is not in the game.
            //
            // A removal that waits is rolled when its round comes (Activate), against the dodge
            // the target has then. Rolled at the cast, a dodge left no waiting row at all: the
            // Cerdo serrano's Flecha Localizadora, «-2 PM» two rounds later, went missing one
            // cast in three.
            int esquivados = 0, efectoEnElCable = 0;
            if (cantidad < 0 && (caracteristica == PuntosDeAccion || caracteristica == PuntosDeMovimiento)
                && EsRetiradaEsquivable(efecto.EffectId) && efecto.Delay <= 0)
            {
                int cuentan = PuntosQueCuentan(combate, sobre, caracteristica, ronda);
                int pedidos = Math.Min(-cantidad, cuentan);
                int maximo = caracteristica == PuntosDeAccion ? sobre.MaxAP : sobre.MaxMP;
                int perdidos = PuntosQuePierde(quienLanza, sobre, caracteristica, pedidos, cuentan, maximo, ronda);
                esquivados = pedidos - perdidos;
                pedidos = perdidos;
                efectoEnElCable = PerdidaEnElCable(caracteristica);
                cantidad = -pedidos;
                if (pedidos == 0)
                {
                    if (esquivados == 0) return null;
                    return new Outcome
                    {
                        Sobre = sobre, Efecto = efecto,
                        HechizoOrigen = hechizo, NivelOrigen = grado, PuntosEsquivados = esquivados,
                    };
                }
            }
            // A flat "-N PA/PM" (168, 169) is a row with the catalogue's own N, not a removal
            // rolled against dodge nor cut to what the target has: Influencia's "-100 PM" goes
            // out as a row of 100 on a monster with three in its capture, and the points in
            // hand simply stop at zero. Cut to what he had, a puch with no MP got no row at all.

            // And if it touches NO characteristic, it is not thrown away either.
            //
            // This is where the empty panel was. This method ended in an "if there is no
            // characteristic, nothing", and with that FOURTEEN whole families disappeared that the
            // real server does announce: the beacons' 1160 and 1163, the chaining 792, the killing
            // 141, 406 that removes a spell's effects, 3793, the heals' 1159, line of sight's 289…
            // all the ones that have Characteristic 0 in the catalogue, which are precisely the class
            // ones. Counted on the Cra captures: of the thirty-two effects the server sends to the
            // panel, fourteen were lost through this line.
            //
            // Now the one that cannot be applied is noted and SENT all the same, with what it carries.
            bool soloPanel = caracteristica == 0 || signo == 0 || cantidad == 0;

            // Characteristics that come LATER wait: "aumenta los PM del lanzador en el siguiente turno"
            // is a 128 with a delay of one, and applied now it was one more step in the turn
            // of the cast and none in the next.
            if (!soloPanel && efecto.Delay > 0)
            {
                return Pendiente(combate, quienLanza, sobre, hechizo, grado, efecto, ronda,
                                 caracteristica, cantidad);
            }

            var embrujo = sobre.Buffs.Poner(new Buff
            {
                EffectId = efecto.EffectId,
                EffectUid = efecto.EffectUid,
                MaxStacks = efecto.MaxStack,
                Caracteristica = soloPanel ? 0 : caracteristica,
                Cuanto = soloPanel ? 0 : cantidad,
                HechizoOrigen = hechizo,
                NivelOrigen = grado,
                Quien = quienLanza.Id,
                Disparador = AlLanzar,
                CaducaEnRonda = Caduca(efecto, ronda),
                EmpiezaEnRonda = Empieza(efecto, ronda),
                Apila = SeApila(efecto),
                // A monster's behaviour (2188) is read back by the AI from the row's own numbers.
                Dado = efecto.EffectId == EffectSupport.MonsterBehaviour || efecto.EffectId == EffectSupport.EntityTurnDuration
                       || efecto.EffectId == EffectSupport.SpellImmunity ? efecto.DiceNum : 0,
                Valor = efecto.EffectId == EffectSupport.MonsterBehaviour ? efecto.Value : 0,
            }, combate.SiguienteEmbrujo);

            return new Outcome
            {
                Sobre = sobre,
                Efecto = efecto,
                Buff = embrujo,
                Caracteristica = soloPanel ? 0 : caracteristica,
                Cuanto = soloPanel ? 0 : cantidad,
                HechizoOrigen = hechizo,
                NivelOrigen = grado,
                SoloParaElPanel = soloPanel,
                PuntosEsquivados = esquivados,
                EfectoEnElCable = efectoEnElCable,
            };
        }

        /// <summary>A halo's row on its bearer, with the numbers both ends read it by (<see cref="Halos"/>).</summary>
        private static Outcome HaloRow(FightInstance combate, Fighter quienLanza, Fighter sobre,
                                       int hechizo, int grado, SpellEffect efecto, int ronda)
        {
            // "403 of halo 0" is the sheet's own (Discordia): the halo that changes hands comes from 33268.
            if (sobre == null || efecto.DiceNum <= 0) return null;
            bool setsTheShape = efecto.EffectId == Halos.SetShape;
            var replaced = new List<Buff>();
            if (setsTheShape)
            {
                // The refresh of a belaura's size names every halo there is. Only the one he carries
                // is put, and only when the size is another; the one before goes.
                var his = sobre.Buffs.Puestos.Where(b => b.Dado == efecto.DiceNum && b.Quien == quienLanza.Id).ToList();
                var shape = his.LastOrDefault(b => b.EffectId == Halos.Shape);
                if (shape == null) return null;
                replaced = his.Where(b => b.EffectId == Halos.SetShape).ToList();
                if ((replaced.LastOrDefault() ?? shape).Cara == efecto.DiceSide) return null;
                foreach (var row in replaced) sobre.Buffs.QuitarFila(row);
            }
            combate.HasHalosOrCounters = true;
            var puesta = sobre.Buffs.Poner(new Buff
            {
                EffectId = efecto.EffectId,
                EffectUid = efecto.EffectUid,
                MaxStacks = efecto.MaxStack,
                HechizoOrigen = hechizo,
                NivelOrigen = grado,
                Quien = quienLanza.Id,
                Disparador = AlLanzar,
                Dispellable = efecto.Dispellable,
                // The size holds until it changes: its row, written with no duration, is not the round's.
                CaducaEnRonda = setsTheShape ? -1 : Caduca(efecto, ronda),
                EmpiezaEnRonda = Empieza(efecto, ronda),
                Dado = efecto.DiceNum, Cara = efecto.DiceSide, Valor = efecto.Value,
            }, combate.SiguienteEmbrujo);
            sobre.Buffs.Relevados.AddRange(replaced);
            return new Outcome { Sobre = sobre, Efecto = efecto, Buff = puesta, HechizoOrigen = hechizo, NivelOrigen = grado };
        }

        /// <summary>
        /// A counter opened on its bearer, or moved: the row with what has been added so far gives way
        /// to one with the new sum (<see cref="Counters"/>).
        /// </summary>
        private static Outcome CounterRow(FightInstance combate, Fighter quienLanza, Fighter sobre,
                                          int hechizo, int grado, SpellEffect efecto, int ronda)
        {
            if (sobre == null) return null;
            bool opens = efecto.EffectId == Counters.Open;
            int counter = opens ? hechizo : efecto.DiceNum;
            // The scene's counters are the scene's: nobody's death or dispel reaches them, and they
            // go with the scene when its stand-in dies (PassTheScene). Put in the name of whoever
            // moved them, they went with the first Mandragon of that form to fall, and a dispel
            // on the stand-in wiped every form's count.
            bool delEscenario = sobre == combate.SceneStandIn && NamesTheScene(efecto.TargetMask);
            long autor = delEscenario ? sobre.Id : quienLanza.Id;
            if (delEscenario) combate.SceneCounters.Add(counter);
            var opened = Counters.Opened(sobre.Buffs, counter, ronda);
            if (opened == null && !opens) opened = OpenedOnItsFirstMove(combate, sobre, counter, efecto, ronda, autor, delEscenario);

            int was = Counters.Of(sobre.Buffs, counter, ronda) ?? 0;
            int now = opens ? efecto.DiceNum : Counters.After(opened, was, efecto.EffectId, efecto.DiceSide, efecto.Value);
            if (!opens && now == was) return null;

            var replaced = sobre.Buffs.Puestos.Where(b => Counters.IsTheSum(b, counter) || (opens && b == opened)).ToList();
            foreach (var row in replaced) sobre.Buffs.QuitarFila(row);
            combate.HasHalosOrCounters = true;

            int sum = opens ? 0 : now - opened.Dado;
            var shown = opens ? efecto
                : efecto.ComoEfecto(sum > 0 ? Counters.Add : Counters.Take, counter, 0, Math.Abs(sum));
            Buff puesta = null;
            if (opens || sum != 0)
            {
                puesta = sobre.Buffs.Poner(new Buff
                {
                    EffectId = shown.EffectId,
                    EffectUid = shown.EffectUid,
                    MaxStacks = -1,
                    HechizoOrigen = hechizo,
                    NivelOrigen = grado,
                    Quien = autor,
                    Disparador = AlLanzar,
                    Dispellable = delEscenario ? Jondo.Unity.World.Fights.Buffs.NeverDispellable
                                : opens ? efecto.Dispellable : opened.Dispellable,
                    CaducaEnRonda = opens ? Caduca(efecto, ronda) : opened.CaducaEnRonda,
                    EmpiezaEnRonda = Empieza(efecto, ronda),
                    Dado = shown.DiceNum, Cara = shown.DiceSide, Valor = shown.Value,
                }, combate.SiguienteEmbrujo);
            }
            else sobre.Buffs.Relevados.Clear();
            sobre.Buffs.Relevados.AddRange(replaced);
            return new Outcome
            {
                Sobre = sobre, Efecto = shown, Buff = puesta, HechizoOrigen = hechizo, NivelOrigen = grado,
                CounterChanged = opens ? null : (counter, now),
                CounterBefore = was,
            };
        }

        /// <summary>
        /// A counter moved before anything opened it opens on that first move, where its own opening
        /// row (the 4070 of the spell that names it) would have put it, or at zero with no bounds
        /// when it has none; the move then counts from there. Nothing casts the opening rows of the
        /// Archivos de la Corteza's form counters (33571 and 33574-33576, grade 1, «4070 0,0,20 on
        /// Sce»), and the Espejo Roto's 33789 has none at all, yet their 4071 and 4072 move them and
        /// their masks ask them («Ct33571>1», «Ct33789=0»). Dropped for want of an opening, every
        /// move was lost. INFERRED from those rows: no capture shows a counter's first move. The
        /// opening row is not announced: only the move is, as the rows that nothing opens show.
        /// </summary>
        private static Buff OpenedOnItsFirstMove(FightInstance combate, Fighter sobre, int counter, SpellEffect efecto,
                                                 int ronda, long autor, bool delEscenario)
        {
            var (apertura, grado) = OpeningRowOf(counter);
            return sobre.Buffs.Poner(new Buff
            {
                EffectId = Counters.Open,
                EffectUid = apertura?.EffectUid ?? 0,
                MaxStacks = -1,
                HechizoOrigen = counter,
                NivelOrigen = Math.Max(1, grado),
                Quien = autor,
                Disparador = AlLanzar,
                Dispellable = delEscenario ? Jondo.Unity.World.Fights.Buffs.NeverDispellable
                            : apertura?.Dispellable ?? efecto.Dispellable,
                CaducaEnRonda = apertura != null ? Caduca(apertura, ronda) : -1,
                EmpiezaEnRonda = ronda,
                Dado = apertura?.DiceNum ?? 0, Cara = apertura?.DiceSide ?? 0, Valor = apertura?.Value ?? 0,
            }, combate.SiguienteEmbrujo);
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, (SpellEffect Row, int Grade)> _openingRows = new();

        /// <summary>The 4070 a counter's own spell opens it with, and its grade; none when it writes none.</summary>
        private static (SpellEffect Row, int Grade) OpeningRowOf(int counter)
            => _openingRows.GetOrAdd(counter, static id =>
            {
                for (int grado = 1; grado <= 20; grado++)
                {
                    var fila = SpellEffects.De(id, grado).FirstOrDefault(row => row.EffectId == Counters.Open);
                    if (fila != null) return (fila, grado);
                }
                return (null, 0);
            });

        /// <summary>
        /// One steal on one target: the points leave him as the characteristic's malus row and
        /// reach the caster as its bonus row, the two with the steal's uid, dice and duration.
        /// Points of action and movement are dodged like a removal -- what is dodged goes out as
        /// a jwe 308/309 -- and never more than he counts with; a characteristic is taken whole.
        /// </summary>
        private static List<Outcome> Robar(FightInstance combate, Fighter quienLanza, Fighter sobre,
                                           int hechizo, int grado, SpellEffect efecto, int ronda,
                                           Steals.Steal robo)
        {
            var fuera = new List<Outcome>();
            if (sobre == null || !sobre.IsAlive || quienLanza == null || sobre == quienLanza) return fuera;

            int cuantos = DelDado(efecto.DiceNum, efecto.DiceSide, efecto.Value);
            if (cuantos <= 0) return fuera;

            int esquivados = 0;
            if (robo.Characteristic == PuntosDeAccion || robo.Characteristic == PuntosDeMovimiento)
            {
                int hay = PuntosQueCuentan(combate, sobre, robo.Characteristic, ronda);
                int pedidos = Math.Min(cuantos, hay);
                if (pedidos <= 0) return fuera;
                int maximo = robo.Characteristic == PuntosDeAccion ? sobre.MaxAP : sobre.MaxMP;
                int perdidos = EsRetiradaEsquivable(efecto.EffectId)
                    ? PuntosQuePierde(quienLanza, sobre, robo.Characteristic, pedidos, hay, maximo, ronda)
                    : pedidos;
                esquivados = pedidos - perdidos;
                cuantos = perdidos;
                if (cuantos == 0)
                {
                    fuera.Add(new Outcome
                    {
                        Sobre = sobre, Caster = quienLanza, Efecto = efecto,
                        HechizoOrigen = hechizo, NivelOrigen = grado, PuntosEsquivados = esquivados,
                    });
                    return fuera;
                }
            }

            Outcome Fila(Fighter portador, int efectoDelCable, int cuanto, int esquivadosAntes)
            {
                var fila = portador.Buffs.Poner(new Buff
                {
                    EffectId = efectoDelCable,
                    EffectUid = efecto.EffectUid,
                    MaxStacks = efecto.MaxStack,
                    Caracteristica = robo.Characteristic,
                    Cuanto = cuanto,
                    Dado = Math.Abs(cuanto),
                    Dispellable = efecto.Dispellable,
                    HechizoOrigen = hechizo,
                    NivelOrigen = grado,
                    Quien = quienLanza.Id,
                    Disparador = AlLanzar,
                    CaducaEnRonda = Caduca(efecto, ronda),
                    EmpiezaEnRonda = Empieza(efecto, ronda),
                }, combate.SiguienteEmbrujo);
                var hecho = new Outcome
                {
                    Sobre = portador, Caster = quienLanza,
                    Efecto = ComoSePinta(efecto, efectoDelCable, Math.Abs(cuanto)),
                    Buff = fila,
                    Caracteristica = robo.Characteristic, Cuanto = cuanto,
                    HechizoOrigen = hechizo, NivelOrigen = grado,
                    PuntosEsquivados = esquivadosAntes,
                    Relevados = new List<Buff>(portador.Buffs.Relevados),
                };
                portador.Buffs.Relevados.Clear();
                return hecho;
            }

            fuera.Add(Fila(sobre, robo.MalusEffect, -cuantos, esquivados));
            fuera.Add(Fila(quienLanza, robo.BonusEffect, cuantos, 0));
            return fuera;
        }

        /// <summary>
        /// Applies an immediate heal or records it as a one-shot buff when the catalogue carries a
        /// delay. A delayed heal is scheduled even while the target is full because it may be hurt
        /// before the activation round; missing-life capping therefore happens only on activation.
        /// </summary>
        private static Outcome ApplyHealing(FightInstance combat, Fighter caster, Fighter target,
                                            int spell, int grade, SpellEffect effect, int round,
                                            int points)
        {
            if (target == null || !target.IsAlive || points <= 0) return null;

            // Through portals a heal grows as a blow does: "los daños y las curas de los
            // hechizos proyectados por portales aumentan" (Portal's own text). INFERRED as the
            // same percent, PortalNetwork.BonusPercent, rounded down as the client does.
            if (combat != null && combat.PortalBonusPercent != 0)
                points = Math.Max(0, DamageCalculator.TimesPercent(points, 100 + combat.PortalBonusPercent));

            // The healer's final heals in percent, the client's DealtHealMultiplier (143) -- a
            // dream's "Aumenta un 20% las curas finales ocasionadas" -- last, as the damage's own.
            int healMultiplier = 100 + caster.Otra(DealtHealMultiplier) + caster.Buffs.De(DealtHealMultiplier, round);
            if (healMultiplier != 100)
                points = Math.Max(0, (int)Math.Round(points * healMultiplier / 100.0));

            if (effect.Delay > 0)
            {
                var pending = target.Buffs.Poner(new Buff
                {
                    EffectId = effect.EffectId,
                    EffectUid = effect.EffectUid,
                    MaxStacks = effect.MaxStack,
                    Cuanto = points,
                    PendingHealPoints = points,
                    HechizoOrigen = spell,
                    NivelOrigen = grade,
                    Quien = caster.Id,
                    Disparador = AlLanzar,
                    CaducaEnRonda = Caduca(effect, round),
                    EmpiezaEnRonda = Empieza(effect, round),
                    Apila = SeApila(effect),
                }, combat.SiguienteEmbrujo);

                return new Outcome
                {
                    Sobre = target,
                    Efecto = effect,
                    Buff = pending,
                    HechizoOrigen = spell,
                    NivelOrigen = grade,
                };
            }

            // An incurable state (76 "Incurable", Aurora, the bosses' phases...) turns every heal away.
            int applied = SpellStates.IsIncurable(target) ? 0 : Math.Min(points, Math.Max(0, target.MaxHP - target.CurrentHP));
            if (applied <= 0) return null;

            target.CurrentHP += applied;
            return new Outcome
            {
                Sobre = target,
                Efecto = effect,
                HechizoOrigen = spell,
                NivelOrigen = grade,
                Cura = applied,
            };
        }

        /// <summary>
        /// Activates every delayed one-shot heal due in this combat. Dead targets are deliberately
        /// skipped: ordinary healing is not a resurrection path. The pending buff is consumed in
        /// either case so it cannot fire again on the next fighter's turn in the same round.
        /// </summary>
        internal static List<DelayedHealOutcome> ActivateDelayedHealing(FightInstance combat, int round)
        {
            var results = new List<DelayedHealOutcome>();
            foreach (var target in Todos(combat))
            {
                foreach (var pending in target.Buffs.TakeDueHealing(round))
                {
                    int healed = 0;
                    if (target.IsAlive && !SpellStates.IsIncurable(target))
                    {
                        healed = Math.Min(pending.PendingHealPoints,
                                          Math.Max(0, target.MaxHP - target.CurrentHP));
                        target.CurrentHP += healed;
                    }

                    results.Add(new DelayedHealOutcome
                    {
                        Target = target,
                        CasterId = pending.Quien,
                        Buff = pending,
                        Healed = healed,
                    });
                }
            }
            return results;
        }

        /// <summary>
        /// Takes every waiting row whose round has come and turns the lasting ones into live
        /// rows: a +1 MP becomes a visible row of the same effect, from this round for its
        /// duration, naming the waiting row as its parent. A kill or a marker leaves nothing
        /// behind for the fight to keep; the caller deals the death and sends the jwe.
        /// </summary>
        internal static List<PendingActivation> ActivateDuePending(FightInstance combat, int round)
        {
            var results = new List<PendingActivation>();
            for (var next = ActivateNextDuePending(combat, round); next != null;
                 next = ActivateNextDuePending(combat, round))
            {
                results.Add(next);
            }
            return results;
        }

        /// <summary>
        /// The first waiting row whose round has come, taken and activated as
        /// <see cref="ActivateDuePending"/> does; null when none is left.
        /// </summary>
        /// <remarks>
        /// One at a time because what one does can cancel the ones behind it. Flecha
        /// Perseguidora's waiting sub-cast (32615) goes first and, with the target in sight,
        /// takes the spell's effects off him -- the 3793 and the "98 de daños de aire" still
        /// waiting: jya 5, 6 and 7 in its capture, and no blow. Taken all at once, the blow
        /// was already out of the 406's reach and went off anyway.
        /// </remarks>
        internal static PendingActivation ActivateNextDuePending(FightInstance combat, int round,
                                                                 Func<Buff, bool> atThisTurn = null)
        {
            foreach (var target in Todos(combat))
            {
                if (target == null) continue;
                var waiting = target.Buffs.TakeFirstDuePending(round, atThisTurn);
                if (waiting != null) return Activate(combat, target, waiting, round);
            }
            return null;
        }

        private static PendingActivation Activate(FightInstance combat, Fighter target, Buff waiting, int round)
        {
            Buff live = null;
            var activation = new PendingActivation { Target = target, CasterId = waiting.Quien, Waiting = waiting };
            if (activation.Replays) return activation;
            if (waiting.EffectId == QuitarEstado)
            {
                return new PendingActivation
                {
                    Target = target, CasterId = waiting.Quien, Waiting = waiting,
                    Quitados = target.Buffs.QuitarEstadoConEmbrujos(waiting.Valor != 0 ? waiting.Valor : waiting.Dado),
                };
            }
            if (waiting.EffectId == PonerEstado && target.IsAlive)
                target.Buffs.PonerEstado(waiting.Valor != 0 ? waiting.Valor : waiting.Dado);

            // A removal of points is rolled now, point by point, against the target's dodge
            // (see Aplicar): what is dodged goes out as such, what lands is the row.
            int cuanto = waiting.Cuanto, esquivados = 0, enElCable = 0;
            if (cuanto < 0 && target.IsAlive && EsRetiradaEsquivable(waiting.EffectId)
                && (waiting.Caracteristica == PuntosDeAccion || waiting.Caracteristica == PuntosDeMovimiento))
            {
                int cuentan = PuntosQueCuentan(combat, target, waiting.Caracteristica, round);
                int pedidos = Math.Min(-cuanto, cuentan);
                var caster = Todos(combat).FirstOrDefault(f => f != null && f.Id == waiting.Quien);
                int maximo = waiting.Caracteristica == PuntosDeAccion ? target.MaxAP : target.MaxMP;
                int perdidos = caster == null ? pedidos
                    : PuntosQuePierde(caster, target, waiting.Caracteristica, pedidos, cuentan, maximo, round);
                esquivados = pedidos - perdidos;
                cuanto = -perdidos;
                enElCable = PerdidaEnElCable(waiting.Caracteristica);
                if (perdidos == 0)
                    return new PendingActivation { Target = target, CasterId = waiting.Quien, Waiting = waiting, PointsDodged = esquivados };
            }

            if (waiting.EffectId != MataAlObjetivo && waiting.EffectId != MarcadorDeGuion
                && !EsDeLaFamiliaDeSublanzar(waiting.EffectId) && !EsDeDano(waiting.EffectId)
                && !EsVueltaAtras(waiting.EffectId) && !EsInvocacion(waiting.EffectId)
                && target.IsAlive)
            {
                live = target.Buffs.Poner(new Buff
                {
                    EffectId = waiting.EffectId,
                    EffectUid = waiting.EffectUid,
                    MaxStacks = waiting.MaxStacks,
                    Caracteristica = waiting.Caracteristica,
                    Cuanto = cuanto,
                    Dado = waiting.Dado,
                    Cara = waiting.Cara,
                    Valor = waiting.Valor,
                    Dispellable = waiting.Dispellable,
                    HechizoOrigen = waiting.HechizoOrigen,
                    NivelOrigen = waiting.NivelOrigen,
                    Quien = waiting.Quien,
                    Disparador = Esperando,
                    EmpiezaEnRonda = round,
                    CaducaEnRonda = waiting.Duracion < 0 ? -1 : round + Math.Max(1, waiting.Duracion),
                    Padre = waiting.Numero,
                    Apila = true,
                    Estado = waiting.EffectId == PonerEstado ? (waiting.Valor != 0 ? waiting.Valor : waiting.Dado) : 0,
                }, combat.SiguienteEmbrujo);
            }
            return new PendingActivation
            {
                Target = target, CasterId = waiting.Quien, Waiting = waiting, Live = live,
                PointsDodged = esquivados, WireEffect = live != null ? enElCable : 0,
            };
        }

        /// <summary>Apply a waiting mutation to its original bearer, without selecting an area again.</summary>
        internal static Outcome ResolvePending(FightInstance combat, Fighter caster, PendingActivation activation, int round)
        {
            if (!activation.Target.IsAlive) return null;
            var waiting = activation.Waiting;
            var row = new SpellEffect
            {
                EffectId = waiting.EffectId, EffectUid = waiting.EffectUid,
                DiceNum = waiting.Dado, DiceSide = waiting.Cara, Value = waiting.Valor,
                Duration = waiting.Duracion, Dispellable = waiting.Dispellable, MaxStack = waiting.MaxStacks,
                Triggers = Esperando,
            };
            var result = Aplicar(combat, caster, activation.Target, waiting.HechizoOrigen,
                                 waiting.NivelOrigen, row, round, activation.Target.CellId);
            if (result != null) result.Critico = waiting.Critico;
            if (result?.Buff != null)
            {
                result.Buff.Padre = waiting.Numero;
                result.Buff.Disparador = Esperando;
            }
            return result;
        }

        /// <summary>
        /// The list of effects that applies, depending on whether it was critical or not.
        ///
        /// A spell carries TWO lists in the database and the critical one is not "the normal one multiplied": it
        /// is a whole other set with its own numbers. Flecha Helada hits 21 to 24 and on a critical 25 to 29;
        /// Tiros Potentes gives 250 power and on a critical 300. If the critical list comes empty -- there are
        /// spells that do not have one -- the usual one is used.
        /// </summary>
        public static IReadOnlyList<SpellEffect> EfectosDeLaTirada(int hechizo, int grado, bool critico)
        {
            if (!critico) return SpellEffects.De(hechizo, grado);
            var criticos = SpellEffects.Criticos(hechizo, grado);
            return criticos.Count > 0 ? criticos : SpellEffects.De(hechizo, grado);
        }

        /// <summary>
        /// The rows of a cast to resolve before its blows: the immediate ones written ahead of
        /// its first damage row that raise this very spell's base damage, directly ("+N de
        /// daños básicos" with the spell in the die) or through the spell they cast.
        /// </summary>
        /// <remarks>
        /// A cast deals its blows first and does the rest after, and these are the rows that
        /// order gets wrong: the real server walks the rows as they are written. Tumulto casts
        /// 13154 on every enemy in its cross, a "+20 de daños básicos" for Tumulto each, and
        /// then hits; in its capture the jxm 293 goes out before the blows, and the enemy takes
        /// 72 where the bare 19 to 21 gives about 50. Dealt first, the bonus only reached the
        /// next cast, which never comes: Tumulto is cast once a turn and the bonus ends with
        /// it. Rayo Oscuro's "+12 per telefrag in the zone" has the same shape (its capture too
        /// puts the 293 before the blows), and 25 spells carry it. None of their sub-casts
        /// moves anybody, so going first changes nothing of who the blows land on.
        /// </remarks>
        public static IReadOnlyList<SpellEffect> BoostsBeforeTheBlows(int spell, IReadOnlyList<SpellEffect> rows)
        {
            var ahead = new List<SpellEffect>();
            if (spell == 0 || rows == null) return ahead;
            int firstBlow = -1;
            for (int i = 0; i < rows.Count && firstBlow < 0; i++)
                if (EsDeDano(rows[i].EffectId) && IsImmediate(rows[i])) firstBlow = i;
            for (int i = 0; i < firstBlow; i++)
            {
                var row = rows[i];
                // The T mask reads the swaps already made in this resolution. Keep these rows
                // with the teleport so Perturbación can apply Telefrag and refund AP.
                if ((row.TargetMask ?? "").Split(',', StringSplitOptions.TrimEntries).Contains("T")) continue;
                if (RaisesTheSpell(spell, row, 0) || SetsUpWithoutMoving(row)) ahead.Add(row);
            }
            return ahead;
        }

        /// <summary>
        /// The rows of a cast to resolve before its blows when it teleports first: every immediate
        /// row written ahead of its first blow, in their order, once one of them is a teleport. Empty
        /// otherwise, and when a row after them reads the swaps (a "T" in its mask), which must stay
        /// in the teleport's own resolution.
        /// </summary>
        /// <remarks>
        /// The game walks a spell's rows top to bottom, and the Xelor's teleport-and-hit spells write
        /// the teleport first: Golpe de Xelor's 1105, then the telefrag's 2160 and 1160 on "T", then
        /// its 97 (as DofusDB lists them, order 0 to 4). Dealt first, a blow that killed its target
        /// left nobody to teleport: no swap, no telefrag, no +2 AP, and Péndulo's circle hit around
        /// the cell he had left. Gelure, Polvo Temporal, Engranaje, Cuentagotas, Distorsión, Golpe de
        /// Xelor and Péndulo have this shape.
        ///
        /// So have the Pandawa's throws: «pandawa-pandikulacion» and «pandawa-camilla» send the 51, what
        /// the end of the carry sets off, the pulls and only then the 99 or the 97. Dealt first, a blow
        /// that killed him killed him on the Pandawa's shoulders, and there was nobody left to throw.
        /// </remarks>
        public static IReadOnlyList<SpellEffect> TeleportsBeforeTheBlows(int spell, IReadOnlyList<SpellEffect> rows)
        {
            var ahead = new List<SpellEffect>();
            if (spell == 0 || rows == null) return ahead;
            int firstBlow = -1;
            for (int i = 0; i < rows.Count && firstBlow < 0; i++)
                if (EsDeDano(rows[i].EffectId) && IsImmediate(rows[i])) firstBlow = i;
            if (firstBlow <= 0) return ahead;

            for (int i = 0; i < firstBlow; i++)
                if (IsImmediate(rows[i])) ahead.Add(rows[i]);
            if (!ahead.Any(row => row.EffectId == EffectSupport.Throw || Teleports(row, 0))) return new List<SpellEffect>();
            for (int i = firstBlow; i < rows.Count; i++)
                if ((rows[i].TargetMask ?? "").Split(',', StringSplitOptions.TrimEntries).Contains("T"))
                    return new List<SpellEffect>();
            return ahead;
        }

        /// <summary>
        /// Whether a row teleports somebody, by itself or through the spell it casts: Polvo Temporal's
        /// "2794 13317" teleports with 13317's grade 2, written ahead of its fire.
        /// </summary>
        private static bool Teleports(SpellEffect row, int depth)
        {
            if (TeleportEffects.Contains(row.EffectId)) return true;
            if (depth >= 3 || row.DiceNum <= 0 || !EsDeLaFamiliaDeSublanzar(row.EffectId)) return false;
            return SpellEffects.De(row.DiceNum, Math.Max(1, row.DiceSide)).Any(child => Teleports(child, depth + 1));
        }

        /// <summary>
        /// Of the spells one trigger of an attitude casts at once, the ones that change the bearer's
        /// place: a sub-cast whose spell swaps or teleports. They go off ahead of the others, which
        /// then take the bearer where he went. Empty when nothing so moves, when everything does,
        /// or when the grade draws at random (a split would draw its rows twice).
        /// </summary>
        /// <remarks>
        /// Nileza's Cohobation (3545) answers a ranged blow ("DR") with 3587, «renvoie 200% des
        /// dégâts ... dans une zone cercle de 2PO autour de sa case d'arrivée», then 3566, which
        /// swaps her with the attacker. Dofus pour les noobs: «Le renvoi de dégâts a toujours lieu
        /// après l'échange de place du Nileza». In written order the circle was drawn around the
        /// cell she was leaving.
        /// </remarks>
        public static IReadOnlyList<SpellEffect> SwapsBeforeTheRest(int spell, int grade, string trigger)
        {
            var none = new List<SpellEffect>();
            var rows = SpellEffects.De(spell, grade);
            if (rows.Count == 0 || rows.Any(row => row.Probabilidad > 0)) return none;
            var fired = rows.Where(row => row.Delay <= 0
                                          && row.Disparadores().Any(t => string.Equals(t, trigger, StringComparison.OrdinalIgnoreCase)))
                            .ToList();
            return Movers(fired);
        }

        /// <summary>
        /// The same split over the rows a hook has armed for one trigger: a monster's behaviour,
        /// Nileza's among them, goes off through its hook and not as an attitude.
        /// </summary>
        public static IReadOnlyList<SpellEffect> SwapsBeforeTheRest(IReadOnlyList<SpellEffect> fired)
        {
            if (fired == null || fired.Any(row => row.Probabilidad > 0)) return new List<SpellEffect>();
            return Movers(fired.Where(row => row.Delay <= 0).ToList());
        }

        private static IReadOnlyList<SpellEffect> Movers(IReadOnlyList<SpellEffect> fired)
        {
            var none = new List<SpellEffect>();
            if (fired.Count < 2) return none;
            var movers = fired.Where(row => EsDeLaFamiliaDeSublanzar(row.EffectId) && row.DiceNum > 0
                                            && SpellEffects.De(row.DiceNum, Math.Max(1, row.DiceSide))
                                                           .Any(child => SwapEffects.Contains(child.EffectId) || Teleports(child, 1)))
                              .ToList();
            return movers.Count == 0 || movers.Count == fired.Count ? none : movers;
        }

        /// <summary>
        /// Of the rows a hook has armed for one trigger, those up to the last that brings somebody
        /// back, when others are written after it: they look at the board with the fallen on their
        /// feet. Empty when none does, when nothing follows, or when the rows draw at random.
        /// </summary>
        /// <remarks>
        /// Vortex starts his turn with 5003, which raises whoever fell, then 5008, which keeps his
        /// clock while a monster is left, then 5060, the end of the phase without it. Read all at
        /// once, a turn in which every monster fell was the end of it, though they were all raised.
        /// </remarks>
        public static IReadOnlyList<SpellEffect> RevivalsBeforeTheRest(IReadOnlyList<SpellEffect> fired)
        {
            var none = new List<SpellEffect>();
            if (fired == null || fired.Any(row => row.Probabilidad > 0)) return none;
            int last = -1;
            for (int i = 0; i < fired.Count; i++)
                if (Revives(fired[i].EffectId) || (EsDeLaFamiliaDeSublanzar(fired[i].EffectId) && fired[i].DiceNum > 0
                    && SpellEffects.De(fired[i].DiceNum, Math.Max(1, fired[i].DiceSide)).Any(child => Revives(child.EffectId)))) last = i;
            return last < 0 || last == fired.Count - 1 ? none : fired.Take(last + 1).ToList();
        }

        private static bool Revives(int effect) => effect is 780 or 1034;

        /// <summary>The swaps: the plain one and the forced one.</summary>
        private static readonly HashSet<int> SwapEffects = new() { 8, IntercambioForzado };

        /// <summary>The teleports: the plain one and the symmetric, back-a-cell and swap-or-teleport ones.</summary>
        private static readonly HashSet<int> TeleportEffects = new()
        {
            EffectSupport.Teleport, 1099, 1100, 1101, 1104, 1105, 1106,
        };

        /// <summary>
        /// An immediate row written ahead of the blows that moves nobody, by itself or by what it
        /// casts: a state, a mark, a sub-cast. Resolved after the blows it was lost whenever they
        /// killed the target. The Sadida's Ronce infects its target and marks it and its caster
        /// (29615, states 263, 5409, 6244) before it hits, and its last row hits «every infected
        /// enemy as well» only for a caster so marked: on a kill, the marks never came and no other
        /// infected enemy was hit. Moving nobody, going first changes nothing of who the blows land on.
        /// </summary>
        private static bool SetsUpWithoutMoving(SpellEffect row)
            => IsImmediate(row) && !EsDeDano(row.EffectId)
               && !MonsterTactics.Spell.MovesByRows(new[] { row }, 0);

        private static bool IsImmediate(SpellEffect row)
            => row.Delay <= 0
               && row.Disparadores().All(t => string.Equals(t, AlLanzar, StringComparison.OrdinalIgnoreCase));

        private static bool RaisesTheSpell(int spell, SpellEffect row, int depth)
        {
            if (!IsImmediate(row)) return false;
            if (row.EffectId == (int)SpellAspect.DanoBase) return row.DiceNum == spell;
            if (depth >= 2 || !EsDeLaFamiliaDeSublanzar(row.EffectId) || row.DiceNum <= 0) return false;
            return SpellEffects.De(row.DiceNum, Math.Max(1, row.DiceSide))
                               .Any(child => RaisesTheSpell(spell, child, depth + 1));
        }

        /// <summary>
        /// The effects of a cast that really run: the rows of the grade with the random ones
        /// drawn ONCE. The blows and the rows of one cast come out of the same draw, so that
        /// Bumerán Pérfido steals in one element and boosts the characteristic of that same
        /// element, which is what its sheet says.
        /// </summary>
        public static IReadOnlyList<SpellEffect> EfectosSorteados(int hechizo, int grado, bool critico)
        {
            var todos = EfectosDeLaTirada(hechizo, grado, critico);
            var fuera = Sortear(todos);
            if (fuera.Count == 0) return todos;
            var quedan = new List<SpellEffect>(todos.Count);
            foreach (var e in todos) if (!fuera.Contains(e)) quedan.Add(e);
            return quedan;
        }

        /// <summary>
        /// The draw of the random effects of a spell: which ones stay OUT of this cast.
        /// </summary>
        /// <remarks>
        /// The catalogue writes one draw per spell level, not one per group: the <c>random</c>
        /// of every random row of a level adds up to 100 in 1,602 of the 1,603 levels that
        /// carry any (Molestia Búlbuca's two rows of 50, Escarainvoc's four of 25, Cara
        /// Oculta's 96 of 4.17; Guerrillero's grade 2 stops at 55.6 and is drawn over what it
        /// has), and the <c>group</c> says which rows come TOGETHER once one of them is
        /// drawn -- the rows of a group always carry the same share.
        /// Bumerán Pérfido is eight rows of 12.5 in four groups -- a life steal and the matching
        /// characteristic, per element -- so each element has a quarter of the draw and brings
        /// its characteristic with it. Group zero is no group: each of its rows stands alone,
        /// which is what Invocación de Arakna's 80/20 needs. Drawn per group, the eight rows of
        /// 12.5 summed to 25 per group and fell through to eight independent rolls, and the
        /// spell mostly did nothing.
        /// </remarks>
        private static HashSet<SpellEffect> Sortear(IReadOnlyList<SpellEffect> efectos)
        {
            var fuera = new HashSet<SpellEffect>();
            var alAzar = new List<SpellEffect>();
            double suma = 0;
            foreach (var efecto in efectos)
            {
                if (efecto.Probabilidad <= 0) continue;
                alAzar.Add(efecto);
                suma += efecto.Probabilidad;
            }
            if (alAzar.Count == 0) return fuera;

            if (Math.Abs(suma - 100.0) < 0.5 || alAzar.Count > 1)
            {
                // One draw over the whole level, weighted by each row's share.
                double tirada = DadoDelSorteo() * suma;
                double acumulado = 0;
                SpellEffect elegido = alAzar[alAzar.Count - 1];
                foreach (var e in alAzar)
                {
                    acumulado += e.Probabilidad;
                    if (tirada <= acumulado) { elegido = e; break; }
                }
                foreach (var e in alAzar)
                {
                    bool conElElegido = e == elegido || (elegido.Sorteo != 0 && e.Sorteo == elegido.Sorteo);
                    if (!conElElegido) fuera.Add(e);
                }
                return fuera;
            }

            // A single random row that is not the whole draw: its own roll.
            if (DadoDelSorteo() * 100.0 > alAzar[0].Probabilidad) fuera.Add(alAzar[0]);
            return fuera;
        }

        /// <summary>
        /// The die behind <see cref="Sortear"/>, one draw in [0, 1) per level drawn. Tests set it to pick
        /// the row they check within their own execution flow, as <see cref="DadoDeRetirada"/> does
        /// for removals: the Kwapa's bombombre turns on 16814's 95% row and stays as it is on its
        /// 5% one, so a test left to the engine's dice failed one run in twenty. Without an
        /// override the fight uses the engine's own random source.
        /// </summary>
        private static readonly AsyncLocal<Func<double>?> _drawDie = new();

        internal static Func<double> DadoDelSorteo
        {
            get => _drawDie.Value ?? SiguienteAzar;
            set => _drawDie.Value = value;
        }

        /// <summary>The fight's own draw again, for a test that borrowed it.</summary>
        internal static void DadoDelSorteoPorDefecto() => _drawDie.Value = null;

        private static readonly Random _azar = new Random();

        /// <summary>
        /// What comes out of an effect's die.
        ///
        /// In the client's catalogue, <c>diceNum</c> is the minimum and <c>diceSide</c> the maximum: there are
        /// effects of «one or two action points» (1 and 2) and of «two or three» (2 and 3). With diceSide at
        /// zero the quantity is fixed, and with both at zero the loose value is used.
        /// </summary>
        private static int DelDado(int minimo, int maximo, int valor)
        {
            if (minimo == 0 && maximo == 0) return valor;
            if (maximo > minimo)
            {
                lock (_azar) return _azar.Next(minimo, maximo + 1);
            }
            return minimo != 0 ? minimo : valor;
        }

        private static double SiguienteAzar()
        {
            lock (_azar) return _azar.NextDouble();
        }

        /// <summary>
        /// The dice behind AP and MP removal, one draw in [0, 1) per point. Tests set it to
        /// decide the outcome within their execution flow; concurrent fights must not consume
        /// that sequence. Without an override the fight uses the engine's own random source.
        /// </summary>
        private static readonly AsyncLocal<Func<double>?> _removalDie = new();

        internal static Func<double> DadoDeRetirada
        {
            get => _removalDie.Value ?? SiguienteAzar;
            set => _removalDie.Value = value;
        }

        /// <summary>The fight's own dice again, for a test that borrowed them.</summary>
        internal static void DadoDeRetiradaPorDefecto() => _removalDie.Value = null;

        /// <summary>
        /// The removal effects that a target can DODGE: "retira PA/PM" (1079, 1080, 101, 127)
        /// and the steals (84, 77). The plain "-N PA/PM" boosts (168, 169) are not rolled: they
        /// are what a spell does to its own caster or what nothing avoids.
        /// </summary>
        internal static bool EsRetiradaEsquivable(int efecto)
            => efecto is 1079 or 1080 or 101 or 127 or 84 or 77;

        /// <summary>The removal effect a landed "retira" is announced as: -N PA (168) or -N PM (169).</summary>
        internal static int PerdidaEnElCable(int caracteristica)
            => caracteristica == PuntosDeAccion ? 168 : 169;

        /// <summary>
        /// The points a fighter counts with right now against a removal: the ones left in his
        /// hand while he plays, and the ones his next turn starts with -- his maximum plus the
        /// live rows -- the rest of the time. It used to be his current points always, which
        /// outside his turn are what he had LEFT when his last turn ended: an Ocra who had spent
        /// six of seven could lose one at most, and the real server's sheet after a removal on
        /// a monster that is not playing reads its maximum less the removal.
        /// </summary>
        internal static int PuntosQueCuentan(FightInstance combate, Fighter sobre, int caracteristica, int ronda)
        {
            bool enSuTurno = combate.CurrentFighter == sobre;
            if (caracteristica == PuntosDeAccion)
                return enSuTurno ? sobre.CurrentAP : Math.Max(0, sobre.MaxAP + sobre.Buffs.De(PuntosDeAccion, ronda));
            return enSuTurno ? sobre.CurrentMP
                : Math.Max(0, sobre.MaxMP + sobre.Buffs.De(PuntosDeMovimiento, ronda) + sobre.MovementPointsFromPercent(ronda));
        }

        /// <summary>
        /// How many of the points a removal asks for are lost, the rest being dodged. One roll
        /// per point, and the target's remaining points go down with each one lost:
        ///
        ///   P(lose the point) = (points left / maximum) × (removal + 2) / (dodge + 2) × 1/2,
        ///                        never under 10 % nor over 90 %
        ///
        /// with the caster's "retira PA/PM" (82/83) against the target's "esquiva PA/PM"
        /// (27/28), each a tenth of wisdom plus what the gear and the live rows say. The
        /// game's own formula, and the reason a "-2 PM" against a well-dodging target is
        /// usually a miss, sometimes a single point, rarely both.
        /// </summary>
        internal static int PuntosQuePierde(Fighter quienLanza, Fighter sobre, int caracteristica,
                                            int pedidos, int cuentan, int maximo, int ronda)
        {
            int retirada = quienLanza.Otra(caracteristica == PuntosDeAccion ? RetiraPA : RetiraPM)
                         + quienLanza.Buffs.De(caracteristica == PuntosDeAccion ? RetiraPA : RetiraPM, ronda);
            int esquiva = sobre.Otra(caracteristica == PuntosDeAccion ? EsquivaPA : EsquivaPM)
                        + sobre.Buffs.De(caracteristica == PuntosDeAccion ? EsquivaPA : EsquivaPM, ronda);
            int perdidos = 0;
            for (int i = 0; i < pedidos && cuentan > 0; i++)
            {
                double p = (double)cuentan / Math.Max(1, maximo)
                         * (Math.Max(0, retirada) + 2.0) / (Math.Max(0, esquiva) + 2.0) * 0.5;
                p = Math.Clamp(p, 0.10, 0.90);
                if (DadoDeRetirada() < p) { perdidos++; cuentan--; }
            }
            return perdidos;
        }

        /// <summary>The catalogue's numbers for the four: retira PA/PM and esquiva PA/PM.</summary>
        public const int RetiraPA = 82;
        public const int RetiraPM = 83;
        public const int EsquivaPA = 27;
        public const int EsquivaPM = 28;

        /// <summary>
        /// Whether what this effect leaves piles up instead of replacing whatever was there.
        ///
        /// What piles up is what fires EVERY TIME SOMETHING HAPPENS, that is what does not have the "on cast"
        /// trigger: the Sentinel takes one range per step, and three steps are three less. What is "on cast"
        /// is refreshed, which is what Flecha Helada does when repeated.
        /// </summary>
        private static bool SeApila(SpellEffect efecto)
        {
            foreach (var d in efecto.Disparadores())
            {
                if (string.Equals(d, AlLanzar, StringComparison.OrdinalIgnoreCase)) return false;
            }
            return true;
        }

        /// <summary>
        /// The round in which an effect drops. A negative duration means "for as long as the fight lasts";
        /// zero, that it is instant and leaves no lasting buff.
        /// </summary>
        private static int Caduca(SpellEffect efecto, int ronda)
            => efecto.Duration < 0 ? -1 : ronda + efecto.Delay + Math.Max(1, efecto.Duration);

        /// <summary>
        /// The round in which an effect starts to count: the cast's plus its delay.
        ///
        /// Checked against the Flecha Castigadora capture, cast in round 4: the buff with delay 1 lives round 5
        /// and drops on entering 6, and the one with delay 2 lives 6.
        /// </summary>
        private static int Empieza(SpellEffect efecto, int ronda) => ronda + efecto.Delay;
    }
}
