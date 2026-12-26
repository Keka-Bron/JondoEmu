using System;
using System.Collections.Generic;
using System.Linq;

namespace Jondo.Unity.World.Fights
{
    public class Fighter
    {
        public long Id { get; set; }
        public string Name { get; set; }
        public int TeamId { get; set; } // 0 = Team Blue (Players), 1 = Team Red (Monsters)
        public int CellId { get; set; }
        public bool IsMonster { get; set; }
        public int MonsterId { get; set; }
        public int GradeIndex { get; set; } = 0;

        /// <summary>
        /// The wave a monster came in with, from 1; zero for whoever was on the board from the start.
        /// It travels in f4 of the monster's block, and the client draws a fighter whose wave is the
        /// current one -- the last jyb -- with gfx 2715 falling on its cell.
        /// </summary>
        public int Wave { get; set; }

        /// <summary>
        /// A character's class, the breed of its record: what the masks' B and b ask. Zero for a
        /// monster or a summon, which are of no class.
        /// </summary>
        public int Breed { get; set; }

        public int Level { get; set; }

        /// <summary>
        /// The last level that adds to what a character can do. Above it are the Omega levels: the
        /// level and the experience go on, and the client shows them, but they give no life, no
        /// points and no strength to a formula. Measured: a character with the experience of
        /// level 354 gets 1,050 base life from the real server, which is 50 + 5 x 200.
        /// </summary>
        public const int MaxLevelWithStats = 200;

        /// <summary>
        /// The level the formulas read: shields per level, pushback damage, what a summon inherits.
        /// A player's Omega levels are left out; <see cref="Level"/> stays the real one, for what
        /// the client draws. A monster keeps its own level, since Omega is a character's thing.
        /// </summary>
        public int StatLevel => ScaledLevel > 0 ? ScaledLevel : IsMonster ? Level : System.Math.Min(Level, MaxLevelWithStats);

        /// <summary>
        /// The level the formulas read instead, when a fight puts one: a dream's dreamer level --
        /// "les effets liés à votre niveau augmentent également avec votre niveau de songeur".
        /// </summary>
        public int ScaledLevel { get; set; }

        public int LookBoneId { get; set; }
        public string Look { get; set; } = "";

        /// <summary>
        /// A tax collector's names, as the ids of the client's TaxCollectorFirstnames and
        /// TaxCollectorNames; zero for every other fighter. A tax collector is fought as a monster
        /// whose block says who it is by its names (f3 { f1 { f1 first, f2 last, f3 monster } })
        /// instead of by its grade, measured in «atacar a recaudador y perder».
        /// </summary>
        public int TaxCollectorFirstName { get; set; }
        public int TaxCollectorLastName { get; set; }

        // Combat Stats
        public int MaxHP { get; set; }
        public int CurrentHP { get; set; }
        public int MaxAP { get; set; }
        public int CurrentAP { get; set; }
        public int MaxMP { get; set; }
        public int CurrentMP { get; set; }
        public int Initiative { get; set; }

        /// <summary>Experience this fighter awards on death (gradeXp from its record).</summary>
        public int XpReward { get; set; }

        // Elemental Stats
        public int Strength { get; set; }
        public int Intelligence { get; set; }
        public int Chance { get; set; }
        public int Agility { get; set; }
        public int Power { get; set; }

        /// <summary>Vitality, base plus equipment. It goes in the sheet; life comes from MaxHP.</summary>
        public int Vitality { get; set; }

        /// <summary>
        /// A character's own points and scrolls in each of his base characteristics (10 to 15), which
        /// his sheet sends apart from what the rest gives: the client's EntityDetailedStat keeps a
        /// baseValue and an additionalValue beside the equipment. Empty for anybody else, whose whole
        /// characteristic goes as equipment.
        /// </summary>
        public Dictionary<int, (int Own, int Scrolled)> BasePoints { get; } = new Dictionary<int, (int, int)>();

        /// <summary>Critical points granted by the equipment, added on top of the spell's own.</summary>
        public int CriticalBonus { get; set; }

        /// <summary>
        /// The damage it deals, in percent, applied last to every blow: 105 with a dream's "5%
        /// damage". "All the bonuses add up first and are multiplied last by the % of damage."
        /// </summary>
        public int DamageDealtPercent { get; set; } = 100;

        /// <summary>
        /// What every spell it casts is modified by, whatever the spell: a dream's "Sorts : +1
        /// Portée maximale" (281), "-1 de relance" (286), "+1 lancer par tour" (290) or "par
        /// cible" (291), "-1 Portée minimale" (295). The rows a buff puts on one spell are its
        /// Buffs'; these hold the whole fight.
        /// </summary>
        public Dictionary<SpellAspect, int> EverySpell { get; } = new Dictionary<SpellAspect, int>();

        /// <summary>The same for its weapon: a dream's "Armes : +1 Portée maximale" (3281) and "+1 lancer(s) par tour" (3290).</summary>
        public Dictionary<SpellAspect, int> WeaponModifiers { get; } = new Dictionary<SpellAspect, int>();

        /// <summary>What <see cref="EverySpell"/> -- or for spell 0, the weapon, <see cref="WeaponModifiers"/> -- holds for an aspect.</summary>
        public int AllSpellsModifier(int spell, SpellAspect aspect)
            => (spell == 0 ? WeaponModifiers : EverySpell).TryGetValue(aspect, out int value) ? value : 0;

        /// <summary>
        /// Turns this fighter plays on the other side: effect 3107, "Cambia el bando del objetivo"
        /// -- Domi Reversi's, until its next turn. Meanwhile it does not stand for its own side,
        /// and its turn is not played against the side that turned it.
        /// </summary>
        public int TurnsOnTheOtherSide { get; set; }

        /// <summary>
        /// The other cells a big creature's body takes besides its own -- the Flor Maldita's "hitbox
        /// de 4 cases" (DPLN): nobody stands on them, and a blow on any of them is a blow on it, once.
        /// </summary>
        public List<int> ExtraCells { get; } = new List<int>();

        /// <summary>The spells given for the fight (3405), at their grades, on top of his own.</summary>
        public List<(int Spell, int Grade)> GrantedSpells { get; } = new List<(int, int)>();

        /// <summary>The spells taken back (3406): a spell of one use, used.</summary>
        public HashSet<int> TakenSpells { get; } = new HashSet<int>();

        /// <summary>
        /// The monster a character fights as in a dream trial (DreamTrials' incarnation), or 0: its
        /// sheet, look and spells are his for the fight, his class's spells and weapon are not.
        /// </summary>
        public int IncarnatedMonster { get; set; }

        /// <summary>The look he fights with as that monster: its own, or the guardian's he chose.</summary>
        public string IncarnationLook { get; set; } = "";

        /// <summary>The incarnation's own spells, at their grades.</summary>
        public List<(int Spell, int Grade)> IncarnationSpells { get; } = new List<(int, int)>();

        /// <summary>Whether this fighter takes a cell: its own, or one of its body's.</summary>
        public bool Occupies(int cell) => CellId == cell || (ExtraCells.Count > 0 && ExtraCells.Contains(cell));

        /// <summary>
        /// General fixed damage (characteristic 16). It is added at the end of the calculation, after
        /// multiplying by the elemental characteristic and the power.
        /// </summary>
        public int FlatDamage { get; set; }

        /// <summary>
        /// Critical damage (characteristic 86). It is only added when the hit is critical, and it goes
        /// where the fixed damage goes: at the end, not multiplied.
        /// </summary>
        public int CriticalDamage { get; set; }

        /// <summary>
        /// Fixed damage of each element (characteristics 88 to 92: earth, fire, water, air and
        /// neutral). Only that of the element hit with counts.
        /// </summary>
        public int EarthDamage { get; set; }
        public int FireDamage { get; set; }
        public int WaterDamage { get; set; }
        public int AirDamage { get; set; }
        public int NeutralDamage { get; set; }

        /// <summary>
        /// Push damage (characteristic 84) and range (19). The client asks for them to draw the
        /// preview: the displacement one comes from the push and the one of where one can throw,
        /// from the range.
        /// </summary>
        public int PushDamage { get; set; }
        public int Range { get; set; }

        /// <summary>
        /// Everything else on the sheet, by characteristic number: flee, tackle, dodges,
        /// percentage resistances, summons...
        ///
        /// It goes in a dictionary and not in a field for each because there are thirty-odd, they do not
        /// take part in any of the server's calculations and all that is needed is to send them. The
        /// day one of them is used for something —flee against tackle, for example— it is given its
        /// field and taken out of here.
        /// </summary>
        public Dictionary<int, int> Otras { get; } = new Dictionary<int, int>();

        public int Otra(int caracteristica)
            => Otras.TryGetValue(caracteristica, out int valor) ? valor : 0;

        /// <summary>The fixed damage of the element being hit with.</summary>
        public int GetFlatDamageForElement(ElementType element)
        {
            return element switch
            {
                ElementType.Earth => EarthDamage,
                ElementType.Fire => FireDamage,
                ElementType.Water => WaterDamage,
                ElementType.Air => AirDamage,
                ElementType.Neutral => NeutralDamage,
                _ => 0
            };
        }

        // Resistances (% and Flat)
        public int NeutralResPct { get; set; }
        public int EarthResPct { get; set; }
        public int FireResPct { get; set; }
        public int WaterResPct { get; set; }
        public int AirResPct { get; set; }

        public bool IsAlive => CurrentHP > 0;
        public bool IsReady { get; set; }

        /// <summary>
        /// A Koliseo JondoBot: shown as a character of its class, played by the server's tactics.
        /// It has no session and no row in Characters, so its look and sex travel here.
        /// </summary>
        public bool IsBot { get; set; }

        /// <summary>
        /// Where the other side last saw him while he is invisible: the cell he went invisible
        /// on, then each one he casts from. -1 before he ever was. What a JondoBot aims at when
        /// it cannot see him.
        /// </summary>
        public int LastSeenCell { get; set; } = -1;

        /// <summary>
        /// Whether the clients were told he went invisible and not yet that he shows again: what
        /// takes his invisibility away -- its rounds cut short, a dispel, its spell's effects
        /// taken off -- has to tell them, or both sides kept him hidden.
        /// </summary>
        public bool ToldInvisible { get; set; }

        /// <summary>
        /// Where his foes' clients hold him while he is unseen: the cell he vanished on. They are
        /// never told his steps, and a silhouette does not move him -- their turn marker stays
        /// there.
        /// </summary>
        public int HeldByFoesAt { get; set; } = -1;

        /// <summary>
        /// The maximum life the clients were last given in his full sheet (its characteristic 0),
        /// or -1 before any: the life refresh is told against it, as the client reads it.
        /// </summary>
        public int LifeTopTold { get; set; } = -1;

        /// <summary>
        /// The tenths of a second this fighter kept from the turn he passed, for his next one
        /// (FightProtocol.SavedAfter). Only a character keeps any.
        /// </summary>
        public int SavedTurnTime { get; set; }

        /// <summary>A bot's sex, for its identity (a character reads it from his row).</summary>
        public int Sex { get; set; }

        /// <summary>A bot's look, built once when it is made.</summary>
        public byte[]? BotLook { get; set; }

        /// <summary>A bot's look without its mount: what a transformation changes the bones of.</summary>
        public byte[]? BotLookOnFoot { get; set; }

        // Spells available to this fighter
        public List<int> SpellIds { get; set; } = new List<int>();

        /// <summary>Grade of each spell (monsters do not always have it at level 1).</summary>
        public Dictionary<int, int> SpellGrades { get; set; } = new Dictionary<int, int>();

        public int AccumulatedMpLoss { get; set; } = 0;
        public int AccumulatedApLoss { get; set; } = 0;

        /// <summary>
        /// The AP and MP this fighter's turn started with, the buffs on it counted; null before his
        /// first. What "per AP / MP used" reads its points against: from the maximum, a point a
        /// glyph took off him before his turn was a point spent, and Bloproyección burnt him for a
        /// step he never took.
        /// </summary>
        public int? APAtTurnStart { get; set; }
        public int? MPAtTurnStart { get; set; }

        /// <summary>
        /// Whether its template lets it tackle: the <c>CanTackle</c> bit (128) of a monster's or a
        /// summon's <c>m_flags</c>. People always can. The training dummies are among the 358
        /// templates without it, and walking away from one never costs a point in the class
        /// captures -- 26 walks out of their contact. See <see cref="Tackle"/>.
        /// </summary>
        public bool TemplateAllowsTackle { get; set; } = true;

        // ─── What limits the casts ──────────────────────────────────────────────

        /// <summary>
        /// The rounds each spell has left before it can be cast again.
        ///
        /// A key that goes in here is NOT DELETED: it goes down to zero and stays. It is what the
        /// real server does, whose jxc keeps naming the spells with a zero round after round.
        /// </summary>
        public Dictionary<int, int> Recarga { get; } = new Dictionary<int, int>();

        /// <summary>Times each spell has been cast in THIS turn.</summary>
        public Dictionary<int, int> LanzadosEsteTurno { get; } = new Dictionary<int, int>();

        /// <summary>Times each spell has been cast on each target in THIS turn.</summary>
        public Dictionary<(int Hechizo, long Objetivo), int> LanzadosPorObjetivo { get; }
            = new Dictionary<(int, long), int>();

        // ─── The summons ────────────────────────────────────────────────────────

        /// <summary>
        /// Whose it is, if someone summoned this one. Zero when it is not.
        ///
        /// A Cra beacon, a glyph or a trap are NOT buffs: they are fighters with their
        /// negative identifier, their cell, their side, their sheet and their turn. In the captures the
        /// server sends them with the same mould as a monster and then they get to play.
        /// </summary>
        public long Invocador { get; set; }

        public bool EsInvocado => Invocador != 0;

        /// <summary>
        /// A monster of the group brought back by a «revive the last ally to fall» (780, 1034): his
        /// reviver's summon for the rest of the fight, but still one of the monsters the players
        /// came to beat. Sylargh killed and brought back by a zombie was dropped from the beaten
        /// as a summon, and the win paid neither his achievement nor his loot.
        /// </summary>
        public bool RevivedGroupMember { get; set; }

        /// <summary>Whether he counts among the monsters a won fight beat: loot, experience, achievements, quests.</summary>
        public bool BeatenAsGroupMember => !EsInvocado || RevivedGroupMember;

        /// <summary>
        /// Whether the letters of a mask take him for a summon (i, j) and not for a monster (m). One of
        /// the group brought back is still a monster: Vortex's clock is kept by «h,m,d,e6611» (5008),
        /// whose 6611 only those who came back ever carry, and his 5003 raises «h,m,d» turn after turn.
        /// </summary>
        public bool NamedAsSummon => EsInvocado && !RevivedGroupMember;

        /// <summary>
        /// The spell it behaves with, its grade's <c>startingSpellId</c> in the creature
        /// table. It is what gives it its behaviour: its effects are 792 hooks —"at the start of
        /// my turn cast my grade 2"— just like the attitudes the dofus give away.
        /// </summary>
        public int HechizoPropio { get; set; }

        /// <summary>
        /// Whether it gets a turn in the carousel.
        ///
        /// Not all summons play. Measured in the captures: the Baliza de Supervivencia
        /// receives its jzc with clock 150 right behind its Cra and closes it on the spot with a jyt;
        /// the Baliza Táctica does NOT receive a single one in the whole fight. The difference is in its
        /// spell: the first has a turn-start hook and the second only reacts
        /// to damage and pushes, so it has nothing to do when its turn would come.
        /// </summary>
        public bool JuegaTurno { get; set; } = true;

        /// <summary>
        /// The spells a summon casts, each at its grade, for the jyy of whoever controls it.
        /// Empty for anybody who is not a summon.
        /// </summary>
        public IReadOnlyList<(int Spell, int Grade)> HechizosDeInvocado { get; set; }
            = System.Array.Empty<(int, int)>();

        /// <summary>
        /// Whether <paramref name="characterId"/> plays this fighter: himself, or a summon of
        /// his that is his to play. The real server sends the owner a jyj when such a summon's
        /// turn comes, and the owner's jrw and jwh then move and cast it.
        /// </summary>
        public bool ControlledBy(long characterId)
            => Id == characterId || (EsInvocado && Invocador == characterId && !PlaysOnItsOwn)
               || (DrivenBy != 0 && DrivenBy == characterId);

        /// <summary>
        /// For the test harness only: the character whose session plays this fighter by hand --
        /// a JondoBot ally or foe of a team test, and its summons -- through the same jwh and jxy
        /// as his own turns, instead of its own wits. 0 for every fighter of a real fight.
        /// </summary>
        public long DrivenBy { get; set; }

        /// <summary>
        /// A monster on the players' side that one of them plays by hand (<see cref="DrivenBy"/>),
        /// his client told so as for a summon of his -- its bar (jyy) and its turn (jyj) --, without
        /// being one: it does not fall with him nor takes a summon's place. Barnabé in «Barnabé en
        /// el espacio», «contrôlable depuis la màj 2.70» (Dofus pour les noobs).
        /// </summary>
        public bool IsPlayedAlly { get; set; }

        /// <summary>
        /// Whether no blow of its own side hurts it: the bodyguard of «La bande des Toxines»,
        /// «immunisé contre les dommages subis par un allié» (Dofus pour les noobs).
        /// </summary>
        public bool ImmuneToAllies { get; set; }

        /// <summary>
        /// The spells that take no hold on it: nothing of theirs lands, now or on a trigger. The
        /// toxin immunity potion (19507) held into Toxina's fight of «Le piège se referme» leaves
        /// her poison, Toxinistrose, nothing to work on (QuestRules.Antidotes).
        /// </summary>
        public HashSet<int> SpellImmunities { get; } = new();

        /// <summary>
        /// The companion this fighter is (the client's companions table), zero for anybody else: a
        /// creature its master brought by wearing it, played by him by hand as a played ally
        /// (<see cref="DrivenBy"/> is the master), and told to the clients as a companion -- the
        /// fighter's f8 -- and not as a monster.
        /// </summary>
        public int CompanionId { get; set; }
        public long CompanionOwnerId { get; set; }
        public long CompanionOwner => CompanionOwnerId != 0 ? CompanionOwnerId : DrivenBy;

        public bool IsCompanion => CompanionId != 0;

        /// <summary>
        /// A summon with NOTHING TO PLAY: no step to take and no spell of its own. Its turn is
        /// its start-of-turn triggers and then the turn handed on, and nobody gets a jyj for
        /// it. Every other summon is its owner's to play, by hand: the Tymobot (jyj on its
        /// jzc, then the owner's jrw and jwh, in its capture), the Bomba Ambulante, the
        /// Osamodas' animals, the Enutrof's chests. What never gets one in the captures is what
        /// cannot act: both beacons (no MP, no spells), the Xelor's dials, the Pandawa's
        /// barrel. It was the owner's to play here too, which is what put a "pass turn" button
        /// on the beacon's fifteen seconds.
        /// </summary>
        /// <remarks>
        /// A live 2027 row, "Toma el control de la entidad", makes it its owner's whatever it
        /// has to play. Every summon with a step or a spell is his already -- the fight has no
        /// hand of its own for them -- so the row only matters to one that has neither. On
        /// somebody else's fighter it is not honoured: no class spell lays it there.
        /// </remarks>
        public bool PlaysOnItsOwn => EsInvocado && !ControlTaken
                                     && (Autonomous || Dominable
                                         || MaxMP <= 0 && HechizosDeInvocado.Count == 0
                                         || ControlledFromState != 0 && !Buffs.TieneEstado(ControlledFromState));

        /// <summary>
        /// A «maîtrisable» summon of an owner who knows Dominio de Invocaciones: his to play only
        /// while the spell's 2027 row is on it, and on its own when he has switched the spell off.
        /// Without this every summon was his whatever the spell said, and casting it changed nothing.
        /// </summary>
        public bool Dominable { get; set; }

        /// <summary>
        /// Whether this character knows Dominio de Invocaciones, which decides who plays his
        /// «maîtrisable» summons (<see cref="Dominable"/>). Who does not know it plays them as before.
        /// </summary>
        public bool MastersSummons { get; set; }

        /// <summary>
        /// A summon that is never its owner's to play, whatever it has to play: the Chaferfu and
        /// the Chaferfu Lancier, whose sheets do not say «maîtrisable» as the Arakne's do
        /// (Summons.AutonomousSummons).
        /// </summary>
        public bool Autonomous { get; set; }

        /// <summary>
        /// The state from which its owner plays this summon, zero for one that is his from the
        /// start: the Steamer's turrets play on their own, spells and all, until Evolución III
        /// (state 135) hands them to him. Played by hand from their first turn, the arponera
        /// was the Steamer's to aim at Evolución I.
        /// </summary>
        public int ControlledFromState { get; set; }

        /// <summary>Whether such a summon's bar has gone to its owner since it became his.</summary>
        public bool HandedToOwner { get; set; }

        /// <summary>
        /// Whether a monster is played by a foe for now: a 2027 row laid by its own side's spell
        /// hands it to a player of the other side (FightHandler.SeizeWhatAFoeTookAsync), who plays
        /// it through <see cref="DrivenBy"/> until the row ends.
        /// </summary>
        public bool SeizedByAFoe { get; set; }

        /// <summary>
        /// The character this fighter is the double of (effect 180), or zero: his look and his
        /// identity are what the double shows.
        /// </summary>
        public long DoubleOf { get; set; }

        /// <summary>
        /// The facing of his last walk, or minus one before he has walked: what one who follows
        /// him (2184) ends up facing -- the f2 of the follower's jsj is the one of the leader's
        /// last jsj in both follows of the Osamodas capture, frames 2091/2125 and 2133/2140.
        /// </summary>
        public int LastFacing { get; set; } = -1;

        /// <summary>Whether a live 2027 row hands this fighter to its owner.</summary>
        public bool ControlTaken
            => Buffs.Puestos.Any(b => b.EffectId == Jondo.Unity.World.Combat.EffectSupport.TakesControl && !b.Pendiente);

        /// <summary>Who carries this fighter (effect 50), or zero. A carried fighter shares the carrier's cell and holds no cell of his own.</summary>
        public long CarriedBy { get; set; }

        /// <summary>Whom this fighter carries, or zero.</summary>
        public long Carrying { get; set; }

        public bool EstaCargado => CarriedBy != 0;

        /// <summary>
        /// A copy left by Tymadura: it holds a cell and can tackle, plays no turn, sits in no
        /// carousel, and goes with the first point of damage, with the whole set when its owner
        /// is hit, and at its owner's next turn in any case.
        /// </summary>
        public bool EsIlusion { get; set; }

        /// <summary>
        /// Set while the blow that finishes him is being resolved, so that what goes off on
        /// his death -- his attitudes, the spells hooked on him with an X trigger -- fires once,
        /// with him still standing, and not again from whatever it sets off.
        /// </summary>
        public bool Muriendo { get; set; }

        /// <summary>
        /// The fight's last buff number when his death began to go off. What he put after it, he
        /// put by dying -- a zombie's Zombidule (3608) gives «100 dommages ... pour 2 tours» as it
        /// falls -- and his death does not take it back. Null when he has not died that way.
        /// </summary>
        public int? LastBuffBeforeHisDeath { get; set; }

        /// <summary>The copies this fighter has out, by id. Empty for everybody else.</summary>
        public List<long> Ilusiones { get; } = new List<long>();

        /// <summary>
        /// Whether his copies outlast his own turn start: a monster's (effect 1024, the Chafer
        /// Ronin's Bunshin) stay until they or he are hit; a Tymadura's (1097) go at his turn.
        /// </summary>
        public bool IllusionsOutlastHisTurn { get; set; }

        /// <summary>
        /// Whether his own side still sees him drawn as hidden -- the visibility switch that
        /// goes with the copies -- so that the switch back can be sent even after the last
        /// copy has gone on its own.
        /// </summary>
        public bool HiddenAmongCopies { get; set; }

        /// <summary>
        /// How much of its summoner's capacity this fighter takes up, copied from the template's
        /// <c>summonCost</c> when it is summoned. Zero means it is free: the Rogue's bombs, the
        /// Ocra's beacons and 483 other templates cost nothing at all, and a couple of the
        /// Osamodas' big summons cost two or three on their own.
        ///
        /// Meaningless on anyone who was not summoned, and left at one there so a fighter that
        /// somehow reaches the counter without a template still occupies a slot rather than
        /// silently occupying none.
        /// </summary>
        public int SummonCost { get; set; } = 1;

        /// <summary>
        /// What it carries on it: buffs, states and the attitudes its items give it.
        /// </summary>
        public Buffs Buffs { get; } = new Buffs();

        /// <summary>
        /// A fighter whose shield rows take their points with them when they go, whichever way
        /// they go (Buffs.AlIrse): only a recast that replaced one did, before.
        /// </summary>
        public Fighter()
        {
            Buffs.AlIrse = fila =>
            {
                if (fila.EffectId == ShieldRow) Desescudar(fila.Cuanto);
                if (IsVitalityRow(fila)) MoveLife(-fila.Cuanto, fila.Quien, canKill: true);
            };
            Buffs.AlPonerse = fila =>
            {
                if (IsVitalityRow(fila)) MoveLife(fila.Cuanto, fila.Quien, canKill: !fila.ShareOfLife);
            };
        }

        /// <summary>The characteristic vitality is.</summary>
        private const int VitalityCharacteristic = 11;

        /// <summary>
        /// A row of vitality: the flat 125 and 153, which the percentages (1078, 1033, 2844) are
        /// put as too. Not one still waiting for its round: that one holds no life yet.
        /// </summary>
        public static bool IsVitalityRow(Buff fila)
            => !fila.Pendiente && fila.Caracteristica == VitalityCharacteristic && fila.Cuanto != 0
               && fila.EffectId is Combat.EffectSupport.VitalityFlatBonus or Combat.EffectSupport.VitalityFlatMalus;

        /// <summary>
        /// Whether life that went with no blow -- a row of vitality going, a sacrifice, life
        /// given away -- took more than he had: he is held at one point until the server has run
        /// what goes off on his death and takes him down (FightHandler.PendingDeathsAsync), as a
        /// blow would. Left at zero, he stood on the board dead with nobody told.
        /// </summary>
        public bool PendingDeath { get; set; }

        /// <summary>Who that life went to: the death is put down to him.</summary>
        public long PendingDeathBy { get; set; }

        /// <summary>
        /// Life lost with no blow, to <paramref name="by"/>'s doing: all of it, or down to one
        /// point and the death left pending when it was more than he had.
        /// </summary>
        public void LoseLife(int amount, long by)
        {
            if (amount <= 0 || CurrentHP <= 0) return;
            if (CurrentHP > amount) { CurrentHP -= amount; return; }
            CurrentHP = 1;
            PendingDeath = true;
            PendingDeathBy = by;
        }

        /// <summary>
        /// Vitality moves the maximum life AND the life he has: the client counts life as the
        /// maximum less what he has lost, so +230 of vitality on a fighter at 1,150 draws
        /// 1,380 / 1,380 (the Puch under Vitalidad drew 10,932 / 10,932 where the server, which
        /// moved only the maximum, held 9,939). Going, it takes them both back -- and a Yopuka
        /// at 100 who had 1,000 of it and then lost 150 of life dies when it goes.
        /// </summary>
        /// <remarks>
        /// A share put on him never kills: Último Aliento's "-50% de vitalidad máxima" is a share
        /// of a life above zero, and leaves him at one point at the least (Buff.ShareOfLife) --
        /// unless 2845's shares have come to the whole of it (EffectSupport.VitalityPercentLoss).
        /// A flat loss does, and so does life he was given and loses again.
        /// </remarks>
        private void MoveLife(int delta, long by, bool canKill)
        {
            MaxHP = Math.Max(1, MaxHP + delta);
            if (CurrentHP <= 0) return;
            CurrentHP = Math.Min(MaxHP, CurrentHP + delta);
            if (CurrentHP > 0) return;
            CurrentHP = 1;
            if (!canKill) return;
            PendingDeath = true;
            PendingDeathBy = by;
        }

        /// <summary>The row the client draws for a shield, "#1 de escudo", worth its points.</summary>
        public const int ShieldRow = 1040;

        /// <summary>
        /// Whether it has been hit since its previous turn. The attitudes' "DBE" trigger looks at it,
        /// which is where the Ochre Dofus's rule comes from.
        /// </summary>
        public bool LeHanPegado { get; set; }

        /// <summary>
        /// The points for a new turn: the maximum plus whatever the live buffs say. A buff of
        /// points changes the current ones the moment it lands, and from then on it is the
        /// turn start that carries it -- "+1 PA durante 3 turnos" is one more on each of those
        /// turns, and "-2 PA" put on somebody before his turn is two fewer when it starts.
        /// Without the buffs here, both ended with the turn they were cast in.
        /// </summary>
        public void StartTurn(int ronda)
        {
            CurrentAP = Math.Max(0, MaxAP + Buffs.De(CaracteristicaDePuntosDeAccion, ronda));
            CurrentMP = Math.Max(0, MaxMP + Buffs.De(CaracteristicaDePuntosDeMovimiento, ronda) + MovementPointsFromPercent(ronda));
            APAtTurnStart = CurrentAP;
            MPAtTurnStart = CurrentMP;
            AccumulatedMpLoss = 0;
            AccumulatedApLoss = 0;
        }

        /// <summary>
        /// The fight's last buff number when this fighter's last turn ended, or minus one before
        /// its first. A row it put after that -- in somebody else's turn, a reaction to a blow --
        /// has not lived one of its turns yet, and does not fall at the start of the next one
        /// (FightHandler, the sweep): the Kralamoure's Kraken gives him the state of the element
        /// he was hit with, for one turn, and «au prochain tour il invoquera un tentacule».
        /// </summary>
        public int UltimoEmbrujoDeSuTurno { get; set; } = -1;

        /// <summary>
        /// The fight's last buff number when this fighter's last turn started, or minus one before
        /// its first: the rows numbered after it, up to <see cref="UltimoEmbrujoDeSuTurno"/>, were
        /// put during that turn.
        /// </summary>
        public int PrimerEmbrujoDeSuTurno { get; set; } = -1;

        /// <summary>The catalogue's numbers for the two kinds of points.</summary>
        public const int CaracteristicaDePuntosDeAccion = 1;
        public const int CaracteristicaDePuntosDeMovimiento = 23;

        /// <summary>
        /// 135, movementPointsInitialPercent (the 3.8 client's characteristics): the rows of
        /// "+#1 % PM" (2848) and "-#1 % PM" (2849) add that share of his own MP to a turn's.
        /// </summary>
        public const int MovementPointsPercent = 135;

        /// <summary>
        /// The MP his "% PM" rows add to a turn: that share of his own (MaxMP), rounded down.
        /// The Prismantique "récupère ses PM de base" for a turn with its +100 % (the guide).
        /// </summary>
        public int MovementPointsFromPercent(int ronda) => MaxMP * Buffs.De(MovementPointsPercent, ronda) / 100;

        /// <summary>Where it was before the last movement. Minus one if it has not moved.</summary>
        /// <remarks>
        /// Effect 1100 asks for it, «teletransporta a la posición anterior», which undoes the last
        /// displacement. Without this memory the effect has nowhere to send anyone back to, and sending
        /// them to some random place would be worse than doing nothing.
        /// <para>
        /// It is the top of a history, not one cell. In «xelor-recuerdo» the Cómplice walks
        /// 327 → 314 → 300 → 287, and two Recuerdo take it to 300 and then to 314: every cell walked
        /// is one more back, and a return takes its cell off without noting the one it leaves. On
        /// the next turn it walks 314 → 300 → 287, and Recuerdo, Recuerdo, Congelación take it to
        /// 300, 314 and 327 -- the history outlives the turn --, and a second Congelación, with
        /// nothing left, leaves it where it is.
        /// </para>
        /// <para>
        /// Settable from outside only to start it with that one cell: a test's board. The bots'
        /// plans, which play moves on the fighters and take them back, keep and restore the whole
        /// history (<see cref="CellHistory"/>, <see cref="RestoreCellHistory"/>).
        /// </para>
        /// </remarks>
        public int CasillaAnterior
        {
            get => _casillasAnteriores.Count > 0 ? _casillasAnteriores[^1] : -1;
            set
            {
                _casillasAnteriores.Clear();
                if (value >= 0) _casillasAnteriores.Add(value);
            }
        }

        private readonly List<int> _casillasAnteriores = new();

        /// <summary>The cells it stood on before its moves, oldest first: for a plan to put back.</summary>
        public int[] CellHistory() => _casillasAnteriores.ToArray();

        /// <summary>The history as a plan kept it (<see cref="CellHistory"/>).</summary>
        public void RestoreCellHistory(int[] history)
        {
            _casillasAnteriores.Clear();
            _casillasAnteriores.AddRange(history);
        }

        /// <summary>
        /// Back to the cell before the last move (1100): that cell taken off the history, and the
        /// cell it leaves not noted.
        /// </summary>
        public void VolverALaAnterior(int casilla)
        {
            if (_casillasAnteriores.Count > 0 && _casillasAnteriores[^1] == casilla)
                _casillasAnteriores.RemoveAt(_casillasAnteriores.Count - 1);
            CellId = casilla;
        }

        /// <summary>A walk: every cell of the path but its end noted, one move each.</summary>
        public void Andar(IReadOnlyList<int> camino)
        {
            if (camino == null || camino.Count == 0) return;
            for (int i = 0; i < camino.Count - 1; i++)
            {
                if (camino[i] == camino[i + 1]) continue;
                _casillasAnteriores.Add(camino[i]);
            }
            CellId = camino[^1];
        }

        /// <summary>
        /// A monster's behaviour spell -- its grade's startingSpellId -- cast when the fight
        /// begins, or when it joins one. Its triggered rows are armed for good on the fighters they
        /// name. (0, 0) for everybody else.
        /// </summary>
        public (int Spell, int Grade) Conducta { get; set; }

        /// <summary>
        /// Where the fighter stood when his last turn began: effect 1099, "Teletransporta a la
        /// posición de inicio de turno", sends him back there. Minus one before his first turn.
        /// </summary>
        public int CasillaAlEmpezarTurno { get; set; } = -1;

        /// <summary>Where he stood when the fight began: effect 784 sends him back there.</summary>
        public int CasillaAlEmpezarCombate { get; set; } = -1;

        /// <summary>Moves the fighter and remembers where it was.</summary>
        public void MoverA(int casilla)
        {
            if (casilla == CellId) return;
            _casillasAnteriores.Add(CellId);
            CellId = casilla;
        }

        public void TakeDamage(int damage)
        {
            CurrentHP = Math.Max(0, CurrentHP - damage);
        }

        // ─── The shield ─────────────────────────────────────────────────────────

        /// <summary>
        /// Shield points: they are spent before life and are not healed.
        /// </summary>
        /// <remarks>
        /// Two families of effects set them, 401 spells between the two: 1020, which gives a
        /// percentage of the caster's LEVEL, and 1039, a percentage of his LIFE.
        /// The client's catalogue declares them without a characteristic, so they do not come out of the
        /// boosts' generic path: they are needed here.
        ///
        /// It is not life: it is not healed, it does not count for death and it disappears when it expires. Putting it
        /// in CurrentHP would have been shorter and would have left a shielded character healing
        /// up to the shield's cap.
        /// </remarks>
        public int PuntosDeEscudo { get; private set; }

        /// <summary>The round in which the shield drops. Zero when there is no shield.</summary>
        public int EscudoCaducaEnRonda { get; private set; }

        /// <summary>Adds shield. It is added to whatever there was and keeps the furthest expiry.</summary>
        public void Escudar(int cuanto, int caducaEnRonda)
        {
            if (cuanto <= 0) return;

            PuntosDeEscudo += cuanto;
            if (caducaEnRonda > EscudoCaducaEnRonda) EscudoCaducaEnRonda = caducaEnRonda;
        }

        /// <summary>
        /// Takes points off the shield: what a replaced shield row was worth, when a spell that
        /// does not stack is cast again and its old row goes. Never below zero -- a shield
        /// already eaten by blows has nothing left to give back.
        /// </summary>
        public void Desescudar(int cuanto)
        {
            if (cuanto <= 0) return;
            PuntosDeEscudo = Math.Max(0, PuntosDeEscudo - cuanto);
            if (PuntosDeEscudo == 0) EscudoCaducaEnRonda = 0;
        }

        /// <summary>
        /// Puts a hit into the shield first and returns what reaches life.
        /// </summary>
        public int PasarPorElEscudo(int dano, int noCuentan = 0)
        {
            if (dano <= 0 || PuntosDeEscudo <= 0) return dano;

            // The points that may not take this one: the shield the same cast has just given
            // (Trance's, paid for with the very life it would soak up).
            int aguanta = Math.Min(Math.Max(0, PuntosDeEscudo - noCuentan), dano);
            PuntosDeEscudo -= aguanta;
            return dano - aguanta;
        }

        /// <summary>Removes the shield if its time to drop has come.</summary>
        public void CaducarElEscudo(int ronda)
        {
            if (PuntosDeEscudo <= 0) return;
            if (EscudoCaducaEnRonda == 0 || ronda < EscudoCaducaEnRonda) return;

            PuntosDeEscudo = 0;
            EscudoCaducaEnRonda = 0;
        }

        // ─── Erosion ────────────────────────────────────────────────────────────

        /// <summary>
        /// The MAXIMUM life points lost for good in this fight.
        ///
        /// Each hit does not only take life: it also takes a pinch of the cap. With a thousand life and
        /// a hit of a hundred with fifteen per cent erosion, one ends up at 900/985: the hundred
        /// of damage come out of the current life and fifteen out of the cap.
        ///
        /// It is kept apart from <see cref="MaxHP"/> —which is already going down— because there are effects that
        /// hit BASED ON what is eroded: Represalias's 1092 does twenty per cent of
        /// what one has eroded.
        /// </summary>
        public int VidaErosionada { get; private set; }

        /// <summary>The catalogue's characteristic 75: the percentage that erodes.</summary>
        public const int CaracteristicaDeErosion = 75;

        /// <summary>
        /// The erosion everybody starts with, as a percentage of every hit taken off the maximum.
        /// </summary>
        /// <remarks>
        /// Ten for players and monsters alike. Measured on the Ocra capture, whose sheet carries a
        /// 75 worth 10, and on the damage blocks themselves: 977 of the 986 in the captures carry
        /// an f5, and a hit of 413 on a monster carries 41. The sheet we send to the client
        /// already said ten; the server side said zero, so nobody ever eroded and no hit ever
        /// carried its f5.
        /// </remarks>
        public const int ErosionBase = 10;

        /// <summary>
        /// Erodes for a hit and returns how much cap has been lost.
        ///
        /// <paramref name="porciento"/> is the receiver's erosion, which comes from his
        /// characteristic 75 plus whatever has been put on him.
        /// </summary>
        public int Erosionar(int dano, int porciento)
        {
            if (dano <= 0 || porciento <= 0) return 0;

            int pierde = dano * porciento / 100;
            // It does not erode below half the starting cap, which is where the game
            // cuts it. The starting cap is the current one plus whatever has already been lost.
            int original = MaxHP + VidaErosionada;
            int cabe = Math.Max(0, (original / 2) - VidaErosionada);
            pierde = Math.Min(pierde, cabe);
            if (pierde <= 0) return 0;

            VidaErosionada += pierde;
            MaxHP -= pierde;
            if (CurrentHP > MaxHP) CurrentHP = MaxHP;
            return pierde;
        }

        /// <summary>
        /// The characteristic an element's damage grows with. Neutral goes with strength, as earth
        /// does: the 3.6 client reads characteristic 10 for both (gvq.bmcb). It took the highest of
        /// the four, and a punch with 1,283 chance and 105 strength hit 80 to 94 for its 6-7.
        /// </summary>
        public int GetStatForElement(ElementType element)
        {
            return element switch
            {
                ElementType.Earth => Strength,
                ElementType.Fire => Intelligence,
                ElementType.Water => Chance,
                ElementType.Air => Agility,
                ElementType.Neutral => Strength,
                _ => 0
            };
        }

        /// <summary>
        /// The highest percentage resistance a character takes blows with: the client's own
        /// DofusConstants.MaxResistCharacter, 50. A player with 60 % from his gear took a tenth
        /// less than he should have.
        /// </summary>
        public const int MaxResistCharacter = 50;

        /// <summary>
        /// Whether the 50 % applies: a player's character, or a bot playing one. Not a monster, a
        /// summon or a double (no class), nor a character fighting as a monster, whose sheet is
        /// the monster's.
        /// </summary>
        public bool IsCharacter => !IsMonster && Breed > 0 && IncarnatedMonster == 0;

        /// <summary>A percentage resistance as a blow reads it: a character's stops at 50, below has no floor.</summary>
        public int CappedResistance(int percent)
            => IsCharacter ? Math.Min(percent, MaxResistCharacter) : percent;

        public int GetResPctForElement(ElementType element)
        {
            return element switch
            {
                ElementType.Neutral => NeutralResPct,
                ElementType.Earth => EarthResPct,
                ElementType.Fire => FireResPct,
                ElementType.Water => WaterResPct,
                ElementType.Air => AirResPct,
                _ => 0
            };
        }
    }
}
