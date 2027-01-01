using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Jondo.Unity.World.Quests
{
    /// <summary>
    /// How a free-text objective is finished. The text says which, and only the text does.
    /// </summary>
    /// <remarks>
    /// Type 0 is not one thing. Reading the 205 still unbound in the quests this server can hand
    /// out, the French sorts into four verbs and a long tail:
    ///
    ///   Click       "Examiner la stèle", "Utiliser la longue-vue de Matu Vuh", "Fouiller la tombe"
    ///   Talk        "Parler à un vieux de la vieille", "Parler au premier malade"
    ///   Enter       "Pénétrer dans l'antre du Milimilou", "Entrer dans la taverne d'Astrub"
    ///   Beat        "Vaincre le Milimilou"
    ///
    /// and 118 of the 205 that say none of those. Treating them all as "click something" would put
    /// a clickable stele where the quest wanted a conversation.
    /// </remarks>
    public enum QuestBindingKind
    {
        /// <summary>Click one of the elements. The default, and the commonest.</summary>
        Click,

        /// <summary>Talk to the NPC. The catalogue has a type for this; these are the ones it did not use.</summary>
        Talk,

        /// <summary>Arrive on the map. Safe to work out, because the objective carries the map itself.</summary>
        Enter,

        /// <summary>Beat the monster.</summary>
        Beat,

        /// <summary>
        /// Walk on the map: the first walk the character finishes there. The guided tutorial's
        /// 19534 «Desplázate» is done by the server after the client's first jrw and jqi, with no
        /// idw from the client.
        /// </summary>
        Walk,

        /// <summary>
        /// Every objective in <see cref="QuestBinding.AfterObjectives"/> done, of whatever quest:
        /// the tutorial's 19253 «Recolecta los recursos necesarios» closes as 1629's fifth resource
        /// is gathered (ieb 1629 9660, then idz 2502 3187).
        /// </summary>
        Objectives,

        /// <summary>
        /// Gather <see cref="QuestBinding.ItemId"/> on the map: the tutorial's «Recolecta trigo»
        /// closes on the wheat of the jobs room (iwo 541424, iua 289, then ieb 1629 9657).
        /// </summary>
        Gather,

        /// <summary>
        /// Every element of <see cref="QuestBinding.Elements"/> read: «Averigua más información
        /// sobre tu objetivo: los dofus», the Dofusarium's six statues, each a document. Or, with
        /// <see cref="QuestBinding.ItemId"/>, that book of the bag opened: «Hojea el libro que
        /// cuenta la leyenda de Stiff Yob».
        /// </summary>
        Read,

        /// <summary>
        /// Every emote of <see cref="QuestBinding.Emotes"/> played on the map (in any order) while the
        /// items of <see cref="QuestBinding.Wears"/> are worn: «Colócate delante de la estatua
        /// sujetando los dofus Marfil y Ébano», the attitudes the two Dofus give.
        /// </summary>
        Emote,

        /// <summary>
        /// One of <see cref="QuestBinding.Replies"/> chosen in a conversation: «Habla con un
        /// veterano» is done when Noken gets to wishing the character luck, not on «hello».
        /// </summary>
        Reply,

        /// <summary>
        /// An item of the bag used, the one whose effect 30 validates the objective, with what
        /// <see cref="QuestBinding.Requires"/> carried (and spent, if it says so): the sacred urn of
        /// «Leyenda del otoño» fills only with the crypt's earth, the spectre's relic and three
        /// gargoyle belts, which go into it.
        /// </summary>
        Use,

        /// <summary>
        /// Nothing to do: the row only says where the objective stands among its step's others
        /// («anyOrder»), for a type the engine closes on its own (go and see, bring).
        /// </summary>
        Order,

        /// <summary>
        /// Any quest in <see cref="QuestBinding.Quests"/> finishing closes this objective; with
        /// <see cref="QuestBinding.Starts"/> set, starting any of those quests also launches that
        /// quest when the character may take it (Frigost's daily village harvest and craft
        /// meta-quests 1268 and 1269).
        /// </summary>
        Quests,

        /// <summary>
        /// Choosing which of the class's lineages to follow (the last lesson of 3.8's tutorial). A
        /// class without lineages has nothing to choose: its objective closes as soon as it is in hand.
        /// </summary>
        Lineage,
    }

    /// <summary>
    /// What a quest objective is finished by, when the catalogue does not say.
    /// </summary>
    /// <remarks>
    /// 5,670 of the game's 15,547 objectives are type 0, which the client calls "#1" and fills in
    /// with a line of text: "Examiner la stèle d'un vestige dans les pâturages", "Utiliser la
    /// longue-vue de Matu Vuh", "Inspecter la cave". The catalogue gives them no map, no element
    /// and no item — only that text. On Ankama's server something decided when they were done, and
    /// whatever that was never left it.
    ///
    /// It is not the client either. Across the 401 captures there are exactly 16 <c>idw</c> frames
    /// — the client claiming an objective is finished — and all 16 are type 0 and all 16 are from
    /// the guided tutorial. Outside it the client never claims one.
    ///
    /// So this is the join, and it is content: one row says "objective 9817 is finished by clicking
    /// element 504680 on map 153356296". Written by a person, checked by
    /// <c>tools/check_quest_bindings.py</c>, and kept apart from Ankama's catalogue so the two are
    /// never confused.
    /// </remarks>
    public sealed class QuestBinding
    {
        /// <summary>The objective this closes. The join to Ankama's catalogue.</summary>
        public int ObjectiveId { get; init; }

        /// <summary>The quest it belongs to, carried so a bad row can be spotted without a lookup.</summary>
        public int QuestId { get; init; }

        /// <summary>What finishes it. See <see cref="QuestBindingKind"/>.</summary>
        public QuestBindingKind Kind { get; init; } = QuestBindingKind.Click;

        /// <summary>The NPC to talk to for <see cref="QuestBindingKind.Talk"/>, or the
        /// NPC that starts an explicitly bound Beat or Reply objective. For the latter two talking
        /// never completes the fight or reply: it drives the quest marker, and a reply said to
        /// another NPC does not count.</summary>
        public int NpcId { get; init; }

        /// <summary>One of these personal consequences is rolled after a successful click.</summary>
        public IReadOnlyList<QuestClickOutcome> ClickOutcomes { get; init; } = Array.Empty<QuestClickOutcome>();

        /// <summary>The map to arrive on, for <see cref="QuestBindingKind.Enter"/>.</summary>
        public long MapId { get; init; }

        /// <summary>Subareas that can satisfy this arrival, in addition to the named map.</summary>
        public IReadOnlyList<int> EntrySubAreas { get; init; } = Array.Empty<int>();

        /// <summary>Exact native dungeon combat maps for a multi-room beat objective.</summary>
        public IReadOnlyList<long> FightMaps { get; init; } = Array.Empty<long>();

        /// <summary>The monster to beat, for <see cref="QuestBindingKind.Beat"/>.</summary>
        public int MonsterId { get; init; }

        /// <summary>A finished quest that proves the same dungeon victory.</summary>
        public int VictoryQuest { get; init; }

        /// <summary>
        /// For a fight, any of these monsters beaten does it («monsters»): a group of pious of any
        /// colour, «Muéstrale al mercenario que los píos no son peligrosos».
        /// </summary>
        public IReadOnlyList<int> AnyOfMonsters { get; init; } = System.Array.Empty<int>();

        /// <summary>When true, the entire specified encounter must be beaten in one fight, not any one of its members.</summary>
        public bool AllMonsters { get; init; }

        /// <summary>Another complete roster for a beat objective. Never mix members across difficulties.</summary>
        public IReadOnlyList<int> AlternativeMonsters { get; init; } = Array.Empty<int>();

        /// <summary>Whether the specified monster or set of monsters matches the encounter.</summary>
        public bool NamesOneOf(System.Func<int, bool> beaten)
            => MonsterId != 0 ? beaten(MonsterId)
                : AnyOfMonsters.Count > 0 && (AllMonsters
                    ? AnyOfMonsters.All(beaten) || (Kind == QuestBindingKind.Beat
                        && AlternativeMonsters.Count > 0 && AlternativeMonsters.All(beaten))
                    : System.Linq.Enumerable.Any(AnyOfMonsters, beaten));

        /// <summary>
        /// The elements that finish it. Any one of them, not all.
        /// </summary>
        /// <remarks>
        /// A set and not one element because the objectives say so. "Examiner la stèle d'UN vestige
        /// dans les pâturages" — a vestige, not the vestige — and there are two steles in the
        /// pastures. Binding one of the two would send a player who clicked the other one walking
        /// to the far side of the subarea for no reason he could ever work out.
        /// </remarks>
        public IReadOnlyList<(long MapId, int ElementId)> Elements { get; init; }
            = Array.Empty<(long, int)>();

        /// <summary>
        /// With <see cref="GivesEach"/>: the item one element hands over instead of the row's
        /// <see cref="Gives"/> -- each of the four nests of «Le combat des chefs» holds an egg of
        /// its own.
        /// </summary>
        public IReadOnlyDictionary<(long MapId, int ElementId), int> ElementItems { get; init; }
            = new Dictionary<(long, int), int>();

        /// <summary>
        /// With <see cref="GivesEach"/>: the info line one element prints when it hands its item
        /// over, instead of the row's <see cref="Says"/> -- each old chillicle of «La foire aux gobs»
        /// is found somewhere of its own: in the jar (684), the wicker basket (685), under the stool
        /// (686), on the cage (687).
        /// </summary>
        public IReadOnlyDictionary<(long MapId, int ElementId), int> ElementSays { get; init; }
            = new Dictionary<(long, int), int>();

        /// <summary>
        /// With <see cref="GivesEach"/>: what one element wakes up instead of the row's «spawns».
        /// Two of the four eggs of «Épidémiologie» may set a playful puceronde or lucrane on whoever
        /// samples them, fought alone, and the other two never do (Dofus pour les noobs).
        /// </summary>
        public IReadOnlyDictionary<(long MapId, int ElementId), QuestSpawn> ElementSpawns { get; init; }
            = new Dictionary<(long, int), QuestSpawn>();

        /// <summary>What pressing this element brings out: its own «spawns», else the row's, else nothing.</summary>
        public QuestSpawn? SpawnAt(long mapId, int elementId)
            => ElementSpawns.TryGetValue((mapId, elementId), out var own) ? own : RowSpawn;

        /// <summary>The row's own «spawns», or null when it brings out nothing.</summary>
        public QuestSpawn? RowSpawn => SpawnsMonster == 0 ? null
            : new QuestSpawn(SpawnsMonster, SpawnsCount, SpawnsWithAll, SpawnsAttack, SpawnsChance, SpawnsAlone);

        /// <summary>
        /// The skill the element offers. <c>Utiliser</c> unless a row says otherwise.
        /// </summary>
        /// <remarks>
        /// An element with no skill is not clickable at all, so one has to be declared even for
        /// something the player just clicks. The <c>iwo</c> the client sends carries the skill
        /// INSTANCE and not the skill, so the captures cannot say which one Ankama used; 114 is the
        /// client's own generic "Utiliser", it exists in Skills, and it renders in every language.
        /// </remarks>
        public int SkillId { get; init; } = DefaultSkill;

        /// <summary>
        /// What the client is told the element IS. Minus one unless a row says otherwise.
        /// </summary>
        /// <remarks>
        /// Measured, not chosen. <c>datos/tipos_interactivos_3.6.10.10.json</c> is built from the
        /// captures — graphic to the type the server declared for it — and graphic 3518, which is
        /// the stele of Incarnam, appears 32 times and carries -1 every one of them, with no
        /// disagreement between captures. A zaap is 16 and an anomaly vestige is 359; a thing that
        /// exists only for a quest is -1, and that is what goes out.
        /// </remarks>
        public int TypeId { get; init; } = DefaultType;

        /// <summary>
        /// Every MAP of <see cref="Elements"/> needs one of its elements pressed, not just one element
        /// of the list ("all"): the berry bushes of «Arrête-la si tu peux» are inspected one map after
        /// the other, «Sigue la pista de las bayas» being a single objective. A map with two bushes
        /// (the guide does not say which is meant) takes either.
        /// </summary>
        public bool AllMaps { get; init; }

        /// <summary>Every distinct (map, element) must be used. The quest's saved counted field
        /// carries a bit mask, in stable map/element order, so reconnecting does not duplicate progress.</summary>
        public bool AllElements { get; init; }

        /// <summary>Units given by one eligible GivesEach prop; Gives.Count remains the inventory cap.</summary>
        public int EachCount { get; init; } = 1;

        /// <summary>Items the click puts in the bag, if any: template and how many.</summary>
        public IReadOnlyList<(int Item, int Count)> Gives { get; init; }
            = Array.Empty<(int, int)>();

        /// <summary>
        /// Kamas paid once the objective closes, beside the step's own reward: Danathor's 10,000 for
        /// the cake left at Rimaraf's (quest 80), which only that branch of the step earns.
        /// </summary>
        public int GivesKamas { get; init; }

        /// <summary>What has to be carried for the element to respond.</summary>
        /// <remarks>
        /// It is checked before closing anything: without it, «pressing the tap with the lemonade» and
        /// «pressing the tap» are the same, and half the quest skips itself.
        /// </remarks>
        public IReadOnlyList<(int Item, int Count)> Requires { get; init; }
            = Array.Empty<(int, int)>();

        /// <summary>What has to be worn, not just carried, for the element to respond.</summary>
        /// <remarks>
        /// «Esto parece el Sur»: the South totem only comes out of its bush to the Pala del Clan Terra
        /// held as the weapon. A worn item is carried too, so a row may name it in both lists.
        /// </remarks>
        public IReadOnlyList<(int Item, int Count)> Worn { get; init; }
            = Array.Empty<(int, int)>();

        /// <summary>Whether what is required is spent on using it. By default not: carrying it is enough.</summary>
        public bool SpendsRequired { get; init; }

        /// <summary>What is taken from whoever carries it when the objective is done, without asking for it.</summary>
        /// <remarks>
        /// The crow's shape of «Le destin de Kalisthe» (1793): worn up to the crypt's door and gone
        /// inside, but the door opens as well for whoever lost it in a fight on the way.
        /// </remarks>
        public IReadOnlyList<int> Takes { get; init; } = Array.Empty<int>();

        /// <summary>The monster that comes out on pressing it, and how many. Zero when none comes out.</summary>
        /// <remarks>
        /// «Haz salir a la rata de su escondite» is not a decorative sentence: the next objective
        /// is to beat it, and without this there is nothing to fight against. The Rata Nsiosa is in zero
        /// groups of the world because it must not be placed -- it appears when it is made to appear.
        /// </remarks>
        public int SpawnsMonster { get; init; }
        public int SpawnsCount { get; init; } = 1;

        /// <summary>A monster of another kind that comes out with them («spawns»'s «with»), or zero.</summary>
        public int SpawnsWith { get; init; }

        /// <summary>
        /// Every other kind that comes out with them: «with» written as a list, one of each, as the
        /// three sick animals behind the yellow puddle of «Cien por cien natural».
        /// </summary>
        public IReadOnlyList<int> SpawnsWithAll { get; init; } = Array.Empty<int>();

        /// <summary>
        /// Whether what comes out attacks at once («spawns»'s «attacks»): pressing the element starts
        /// the fight instead of leaving a group on the map to be clicked.
        /// </summary>
        public bool SpawnsAttack { get; init; }

        /// <summary>Whether the fight they start is the presser's alone («spawns»'s «alone»), locked to others.</summary>
        public bool SpawnsAlone { get; init; }

        /// <summary>
        /// How many fights against <see cref="MonsterId"/> a beat binding asks for: the three
        /// library rats of «Verdaderas ratas de biblioteca», one objective written as prose. On a
        /// click binding, how many presses: the droppings of the gold quarry balled up three times.
        /// </summary>
        public int Times { get; init; } = 1;

        /// <summary>Count each defeated target in a victory when the binding names one monster.</summary>
        public bool CountPerMonster { get; init; }

        /// <summary>
        /// Whether a beat binding's fight only counts won with no weapon in hand: «Vaincre seul et à
        /// mains nues» of «Cursed Generosity».
        /// </summary>
        public bool Unarmed { get; init; }

        /// <summary>
        /// Whether a beat binding's fight only counts won with nobody else on the character's side,
        /// its own summons aside: «all by yourself».
        /// </summary>
        public bool Alone { get; init; }

        /// <summary>Whether the character must win with another player or a companion.</summary>
        public bool Together { get; init; }

        public bool AllowsFightParty(bool alone) => alone ? !Together : !Alone;

        /// <summary>
        /// A fight the quest wants LOST («lost»): the beat binding ticks when the character loses
        /// to <see cref="MonsterId"/>, and a win leaves it open. Scripted defeats such as being
        /// overpowered and thrown into a cell are written this way.
        /// </summary>
        public bool Lost { get; init; }

        /// <summary>
        /// A fight that advances the quest either way («orDefeat»): winning or losing against
        /// <see cref="MonsterId"/> both close the objective, and <see cref="WinMarks"/> /
        /// <see cref="LoseMarks"/> record which outcome happened so later dialogues can branch on it.
        /// </summary>
        public bool OrDefeat { get; init; }

        /// <summary>
        /// A mark recorded among the character's used elements when this beat binding closes on a win
        /// («winMarks»). Unlike <see cref="Marks"/>, the objective still ticks.
        /// </summary>
        public int WinMarks { get; init; }

        /// <summary>
        /// A mark recorded among the character's used elements when this beat binding closes on a
        /// defeat («loseMarks»), with <see cref="Lost"/> or <see cref="OrDefeat"/>.
        /// </summary>
        public int LoseMarks { get; init; }

        /// <summary>Whether a won fight can close this beat binding.</summary>
        public bool ClosesOnWin => Kind == QuestBindingKind.Beat && !Lost;

        /// <summary>Whether a lost fight can close this beat binding.</summary>
        public bool ClosesOnDefeat => Kind == QuestBindingKind.Beat && (Lost || OrDefeat);

        /// <summary>The quest this element HANDS OUT, when an NPC does not give it.</summary>
        /// <remarks>
        /// There are quests that start by pressing something, not by talking: «Mort au rat» starts at the
        /// notice on the tavern's front. It also changes when the element is seen -- it is
        /// shown while the quest has NOT been taken, which is the opposite of all the others.
        /// On an «enter» row it is the map that hands it out, on arriving: «Des pwinces pas très
        /// charmants» has no giver, «il suffit de franchir la porte» (Dofus pour les noobs).
        /// </remarks>
        public int Starts { get; init; }

        /// <summary>
        /// A quest that starts once this objective is closed. The guided tutorial goes on that way:
        /// arriving at Ganymed's map closes 2545's 19536 (idz 3228) and starts 2502 (ief), with no
        /// NPC or element in between.
        /// </summary>
        public int ThenStarts { get; init; }

        /// <summary>
        /// The quests whose finish closes this objective and, when <see cref="Starts"/> is set,
        /// whose start launches <see cref="Starts"/>, for <see cref="QuestBindingKind.Quests"/>.
        /// </summary>
        public IReadOnlyList<int> Quests { get; init; } = Array.Empty<int>();

        /// <summary>
        /// The item gathered, for <see cref="QuestBindingKind.Gather"/>; the book read, for a
        /// <see cref="QuestBindingKind.Read"/> with no element.
        /// </summary>
        public int ItemId { get; init; }

        /// <summary>
        /// How many of the gathered quest item must be in the inventory before the free-text
        /// objective closes. Usually one; Champallucination needs twenty fungus remains.
        /// A single kill must not count as collecting all twenty.
        /// </summary>
        public int GatherCount { get; init; } = 1;

        /// <summary>
        /// The objectives whose being done closes it, for <see cref="QuestBindingKind.Objectives"/>;
        /// for any other kind, the objectives that have to be done before it can be: the three
        /// seekers of «La esperanza y la tragedia» come after Fécaline's book.
        /// </summary>
        public IReadOnlyList<int> AfterObjectives { get; init; } = Array.Empty<int>();

        /// <summary>
        /// For <see cref="QuestBindingKind.Click"/>, what is asked of whoever presses the element; unmet,
        /// it answers with <see cref="Refuses"/>.
        /// For <see cref="QuestBindingKind.Walk"/>, what has to hold as the walk ends: the four elemental
        /// Dofus worn before the receptacle's statue («Les coûts du sort», 1784).
        /// For <see cref="QuestBindingKind.Objectives"/>, a criterion that has to hold as well (or
        /// alone, with no objectives listed): «¡Maldición!» (1317) puts the three alignments'
        /// errands in one step, and a Bontarian never sees Brakmar's or the neutrals' contact, so
        /// those close as soon as the character's alignment says they are not his.
        /// </summary>
        public string Criterion { get; init; } = "";

        /// <summary>
        /// Select the applicable action when one control has several states. A different
        /// state silently skips this row. The selected row still checks its own costs.
        /// </summary>
        public string When { get; init; } = "";

        public bool AppliesToClick(System.Func<string, bool> holds) => When.Length == 0 || holds(When);

        /// <summary>
        /// Whether an <see cref="QuestBindingKind.Objectives"/> row is met: every objective it waits
        /// for done, and its criterion holding.
        /// </summary>
        public bool Met(Func<int, bool> done, Func<string, bool> holds)
        {
            if (Kind != QuestBindingKind.Objectives) return false;
            if (AfterObjectives.Count == 0 && Criterion.Length == 0) return false;
            foreach (int needed in AfterObjectives)
            {
                if (!done(needed)) return false;
            }
            return Criterion.Length == 0 || holds(Criterion);
        }

        /// <summary>
        /// For <see cref="QuestBindingKind.Walk"/>: the cells a walk has to end on, none for any cell
        /// of the map. In «En la encrucijada de los mundos» Pandawelo comes in when the character
        /// steps onto the Pandasamblea's carpet, not on any step taken there.
        /// </summary>
        public IReadOnlyList<int> Cells { get; init; } = Array.Empty<int>();

        /// <summary>
        /// An objective and a number of minutes: the row only closes its objective once that
        /// objective is done and that long has gone by, as a reply's «waited» does. In «Claro como el
        /// aguardiente» the vat is opened an hour after the brew was put to ferment.
        /// </summary>
        public IReadOnlyList<int> Waited { get; init; } = Array.Empty<int>();

        /// <summary>
        /// Minutes a trail stays warm («within»), or zero for no trail. With it the row's elements
        /// are a trail followed map after map, in the order the row lists the maps: each map's element
        /// hands over its item (<see cref="ElementItems"/>) only while the previous clue is fresh --
        /// the row's <see cref="Requires"/> for the first map, the previous map's item after that --
        /// received less than this many minutes ago, as the client's «DM&lt;2,18322» says it. A
        /// trail gone cold gives nothing more, and a reply's «rearms» starts it over.
        /// </summary>
        /// <remarks>
        /// «L'allégorie de la taverne» (1794): the sheets of paper, the tuft of grass, the tree, and
        /// the White Shadow's cave, whose passage only opens on the Second Clue under two minutes old
        /// (world graph 2.73: «Qo&gt;11699&amp;Qo&lt;11700&amp;PO=18322,1&amp;DM&lt;2,18322»).
        /// </remarks>
        public int Within { get; init; }

        /// <summary>The maps of a trail, in the order they are followed: the order of <see cref="Elements"/>.</summary>
        public IReadOnlyList<long> TrailMaps
            => Elements.Select(e => e.MapId).Distinct().ToArray();

        /// <summary>The item a trail's map hands over: the one its elements carry in <see cref="ElementItems"/>.</summary>
        public int TrailItem(int step)
        {
            var maps = TrailMaps;
            if (step < 0 || step >= maps.Count) return 0;
            foreach (var (mapId, elementId) in Elements)
            {
                if (mapId == maps[step] && ElementItems.TryGetValue((mapId, elementId), out int item)) return item;
            }
            return 0;
        }

        /// <summary>
        /// What pressing that element does to the trail, given how many of a template are carried and
        /// how many whole minutes ago the latest one was received.
        /// </summary>
        public QuestTrail Trail(long mapId, int elementId, Func<int, int> howMany, Func<int, long> minutesSince)
        {
            if (Within <= 0 || !Elements.Contains((mapId, elementId))) return QuestTrail.Off;
            var maps = TrailMaps;
            int step = -1;
            for (int i = 0; i < maps.Count; i++)
                if (maps[i] == mapId) step = i;
            int next = 0;
            while (next < maps.Count && TrailItem(next) != 0 && howMany(TrailItem(next)) > 0) next++;
            if (step < next) return QuestTrail.Followed;
            if (step > next) return QuestTrail.Ahead;
            if (step == 0)
            {
                if (Requires.Count == 0) return QuestTrail.Next;
                foreach (var (item, count) in Requires)
                    if (howMany(item) < count) return QuestTrail.Ahead;
                return Requires.Any(r => minutesSince(r.Item) < Within) ? QuestTrail.Next : QuestTrail.Cold;
            }
            int clue = TrailItem(step - 1);
            return minutesSince(clue) < Within ? QuestTrail.Next : QuestTrail.Cold;
        }

        /// <summary>
        /// Whether the whole trail has been followed and its last clue is still fresh: what an «enter»
        /// row with a trail waits for before the arrival counts.
        /// </summary>
        public bool TrailWarm(Func<int, int> howMany, Func<int, long> minutesSince)
        {
            if (Within <= 0) return true;
            var maps = TrailMaps;
            for (int i = 0; i < maps.Count; i++)
                if (TrailItem(i) == 0 || howMany(TrailItem(i)) <= 0) return false;
            return maps.Count == 0 || minutesSince(TrailItem(maps.Count - 1)) < Within;
        }

        /// <summary>The replies that close it, for <see cref="QuestBindingKind.Reply"/>.</summary>
        public IReadOnlyList<int> Replies { get; init; } = Array.Empty<int>();

        /// <summary>The emotes that close it once all played, for <see cref="QuestBindingKind.Emote"/>.</summary>
        public IReadOnlyList<int> Emotes { get; init; } = Array.Empty<int>();

        /// <summary>The items that must be worn (not in the bag) when the emotes are played.</summary>
        public IReadOnlyList<int> Wears { get; init; } = Array.Empty<int>();

        /// <summary>
        /// Done in any order with the other objectives of its step marked the same («anyOrder»): the
        /// five mercenaries of «Visita de inspección» are visited as the player likes.
        /// </summary>
        public bool AnyOrder { get; init; }

        /// <summary>
        /// A random subset per character: only <see cref="Pick"/> of the row's candidates (its
        /// <see cref="Elements"/> for a click row, its <see cref="PickMaps"/> for an enter or walk row)
        /// are live for a given character, the rest do nothing for the quest («pick»). Zero is the
        /// ordinary row, every candidate counting.
        /// </summary>
        /// <remarks>
        /// «The Hunt Is On!» (2526): five of the nine poacher traps of the map are the live ones for
        /// each character, drawn once per run. «Something Itchy» (2529): three of the six flea maps.
        /// The objective's own count stays as authored; the draw only decides which candidates count
        /// towards it. See <see cref="QuestPicks"/> for how the draw is made.
        /// </remarks>
        public int Pick { get; init; }

        /// <summary>
        /// Rows of one quest that say the same name share one draw («pickGroup»): their candidates
        /// make one pool and <see cref="Pick"/> of it are drawn, whichever rows they belong to. The
        /// poacher of 2526 flees in a random direction, so each direction's row has its one map as
        /// candidate and the group picks the single row that applies. Empty: the row draws alone.
        /// </summary>
        public string PickGroup { get; init; } = "";

        /// <summary>
        /// The maps an «enter» or «walk» row with a «pick» chooses from («maps»): the six flea maps
        /// of 2529. Empty for every other row, which keeps asking for <see cref="MapId"/>.
        /// </summary>
        public IReadOnlyList<long> PickMaps { get; init; } = Array.Empty<long>();

        /// <summary>The name of the draw this row belongs to: its group, or one of its own.</summary>
        public string PickName => PickGroup.Length > 0 ? PickGroup : "o" + ObjectiveId;

        /// <summary>The keys of everything this row can pick from, in the form <see cref="QuestPicks"/> hashes.</summary>
        public IEnumerable<string> PickCandidates()
        {
            foreach (var (map, element) in Elements) yield return QuestPicks.ElementKey(map, element);
            foreach (long map in PickMaps) yield return QuestPicks.MapKey(map);
        }

        /// <summary>
        /// The row's map is not the one the objective carries, on purpose: «Entra en el antro de
        /// Minilubo Albino» carries the graves, where the gravedigger tells the way in, and the lair
        /// is another map. Without the word, a different map is taken for a copying mistake.
        /// </summary>
        public bool OverridesMap { get; init; }

        /// <summary>
        /// A talk whose NPC is gone from the map the objective carries: «Ve a ver a Ripley Scott» sends
        /// the player to a cabin he has vanished from, so arriving there closes it. The engine would
        /// close a talk on its own, so without the word a row on one is taken for a second way to end it.
        /// </summary>
        public bool NpcAway { get; init; }

        /// <summary>
        /// The fight pressing one of its elements starts, for a «beat» row whose monsters are not
        /// on the map («fight»), or null: the Purple Dofus's stele of «Como alma en pena» takes the
        /// character to a labyrinth room as the soulless mummy, to face the age-old minogolem.
        /// </summary>
        public QuestBindingFight? Fight { get; init; }

        /// <summary>
        /// An NPC of the map who comes in once it is done: «Haz salir a la rata de su escondite»
        /// brings the Rata Nsiosa (2912) out, a jsn right after the ieb in «Matarratas»' capture.
        /// </summary>
        public int ShowsNpc { get; init; }

        /// <summary>
        /// The info line the client prints when it is done, or zero: the tavern's cellar says 591
        /// on the first look at the tap and 592 when the lemonade is poured (lqn before the ieb).
        /// </summary>
        public int Says { get; init; }

        /// <summary>
        /// The info line a click answers with when its <see cref="Criterion"/> is not met, or zero: «You
        /// bang with all your might, but it's not enough to ring the bell» (706), the Iop mallet
        /// of «La dernière pierre» (1782) struck with 600 strength or less.
        /// </summary>
        public int Refuses { get; init; }

        /// <summary>
        /// The info line said instead of <see cref="Says"/> while an item is carried
        /// («saysCarrying»), or zeroes: the Bontarian of «A monstruos necios, golpes sordos» thanks
        /// whoever brought her to Bonta's gates for nothing (440), and runs off without paying the
        /// one she signed a debt acknowledgement for (15121, 441).
        /// </summary>
        public (int Item, int Says) SaysCarrying { get; init; }

        /// <summary>The line this binding prints, given what is carried.</summary>
        public int SaysFor(Func<int, int> howMany)
            => SaysCarrying.Says != 0 && howMany(SaysCarrying.Item) > 0 ? SaysCarrying.Says : Says;

        /// <summary>
        /// Elements of the scene that are only used, closing nothing («props»): offered while the
        /// objective is in hand, a use is noted down like any other (afterElement of the NPCs' replies
        /// and of <see cref="AfterElement"/>). The stove of the White Rat's pantry in «Cuisine
        /// raffinée»: «Cliquez donc sur la gazinière pour vérifier la cuisson», and Ramy then asks for
        /// the cheese.
        /// </summary>
        public IReadOnlyList<(long MapId, int ElementId)> Props { get; init; } = Array.Empty<(long, int)>();

        /// <summary>
        /// An element that has to have been used before this row's own are offered, or zero: the
        /// pantry's table, where the cheese is grated and the mice come, only once the stove is
        /// checked.
        /// </summary>
        public int AfterElement { get; init; }

        /// <summary>
        /// For a «beat» row whose element brings its monsters out: the mark its win notes among the
        /// character's used elements instead of ticking it («marks»), negative so it never meets an
        /// element of a map. Pressing the element again with the mark picks the objective up: the
        /// tombs of «Examen de paso» give their soul dust once their ghost is beaten, «Une fois le
        /// combat terminé, recliquez de nouveau sur le tombeau» (Dofus pour les noobs). On a row with
        /// <see cref="Props"/>, the mark a press of any of them notes down: the barrel that already
        /// brought Badmorva out in two earlier quests is clicked again in «S'armer contre le destin».
        /// </summary>
        public int Marks { get; init; }

        /// <summary>
        /// The one action of the element that counts, by its name in SkillNamesDataRoot, or zero
        /// for any: the class temples' statues are a way to Astrub and to the gods' territory too,
        /// and only «Rezar» (104) is the prayer of «Protección divina».
        /// </summary>
        public int SkillName { get; init; }

        /// <summary>Specific interactions required by individual elements of a mixed inspection.</summary>
        public IReadOnlyDictionary<(long MapId, int ElementId), (int SkillName, bool Read)> ElementActions { get; init; }
            = new Dictionary<(long, int), (int, bool)>();

        /// <summary>
        /// The element only hands its items over, the objective stays: the blue pickaxe outside the
        /// quarry is picked up while «Libera a Rathrosk» is to do, and freeing him is his reply.
        /// </summary>
        public bool OnlyGives { get; init; }

        /// <summary>
        /// An explicit negative mark for a click which only spends one required item entry.
        /// The debit and mark commit together before notifications and ShowsNpc, without ticking
        /// the objective. Zero preserves the older OnlyGives behavior.
        /// </summary>
        public int UseMarks { get; init; }

        /// <summary>
        /// The element counts only on a map no monster group stands on: the barracks piano of «Une
        /// voix de crystal» (1912) brings its ghost in once the room has been cleared.
        /// </summary>
        public bool MapCleared { get; init; }

        /// <summary>A completed simple inspection consumes the click without taking an overlapping map passage.</summary>
        public bool StayOnMap { get; init; }

        /// <summary>
        /// Each of the row's elements hands its item over once, up to the count the row gives -- the
        /// four bushes of sea enchalada of «Un parfum de vacances», a leaf each, four in all. With
        /// <see cref="OnlyGives"/> the objective stays; without it, it is done once every element's
        /// item is carried: the three trunks of «Pájaro de mal agüero», a corbac wood each.
        /// </summary>
        public bool GivesEach { get; init; }

        /// <summary>Gather this element as a shared resource that regrows.</summary>
        public bool DepleteOnGather { get; init; }

        /// <summary>Allows one prop to be collected again while the player is below the inventory cap.</summary>
        public bool RepeatGives { get; init; }

        /// <summary>
        /// The odds, in percent, that a <see cref="GivesEach"/> element brings its monster out when
        /// it hands its item over; zero is every time. A dodoune egg wakes a watchful dostrogo one
        /// time in two.
        /// </summary>
        public int SpawnsChance { get; init; }

        /// <summary>
        /// Lots fed to the element one click at a time, or null: the Black Fire Well of «Deux souffles,
        /// une inspiration» hands six Wukin's Thirst on the first look, then each click takes a lot of
        /// five gatherables of any of the realm's four kinds and one Thirst; the objective closes with
        /// the last Thirst («six fois un lot de 5 ressources récoltables au choix», DPLN).
        /// </summary>
        public QuestBindingLots? Lots { get; init; }

        /// <summary>Why this row says what it says. Never read by the server; read by people.</summary>
        public string Why { get; init; } = "";

        /// <summary>The client's generic "Utiliser", skill 114, element action 3.</summary>
        public const int DefaultSkill = 114;

        /// <summary>What the captures declare for a quest-only element. See <see cref="TypeId"/>.</summary>
        public const int DefaultType = -1;
    }

    /// <summary>
    /// The fight a «beat» row's element starts away from the map («fight»): where it is fought,
    /// the monster the character fights as, and where a win or a loss leaves him -- what an NPC's
    /// reply says in content/fights/npc_fights.json, said by an element.
    /// </summary>
    public sealed record QuestBindingFight(long ArenaMapId, int Incarnates, int IncarnationGrade,
                                           bool DefeatFree, long WinMapId, int WinCellId,
                                           long LoseMapId = 0, int LoseCellId = 0, bool? Solo = null);

    /// <summary>
    /// A row's «lots»: the token handed over <paramref name="Count"/> at a time on a first click
    /// without one, then one token and <paramref name="Each"/> items of any of
    /// <paramref name="AnyOf"/> taken per click, the objective closing with the last token.
    /// </summary>
    public sealed record QuestBindingLots(int Token, int Count, int Each, IReadOnlyList<int> AnyOf);

    /// <summary>A single consequence of a completed personal click. Exactly one action per outcome.</summary>
    public sealed record QuestClickOutcome(int Item, int Monster, int Grade, long ToMap, int ToCell)
    {
        public bool Valid => (Item > 0 ? 1 : 0) + (Monster > 0 ? 1 : 0) + (ToMap > 0 ? 1 : 0) == 1
                             && Item >= 0 && Monster >= 0 && ToMap >= 0
                             && (Monster == 0 || Grade >= 1)
                             && (ToMap == 0 || ToCell is >= 0 and < 560);

        public static QuestClickOutcome? Pick(IReadOnlyList<QuestClickOutcome> outcomes, Func<int,int> roll)
        {
            if (outcomes.Count == 0) return null;
            return outcomes[roll(outcomes.Count)];
        }
    }

    /// <summary>What pressing an element of a trail («within») does.</summary>
    public enum QuestTrail
    {
        /// <summary>Not a trail element: the row's other rules apply.</summary>
        Off,
        /// <summary>Its map was followed already: its clue is carried.</summary>
        Followed,
        /// <summary>A map further on than the trail has got: nothing to find there yet.</summary>
        Ahead,
        /// <summary>The previous clue is too old: the trail has gone cold until it is rearmed.</summary>
        Cold,
        /// <summary>The next map of the trail, followed in time: its clue is handed over.</summary>
        Next,
    }

    /// <summary>Every binding there is, indexed the two ways the server asks for them.</summary>
    public sealed class QuestBindingBook
    {
        private readonly Dictionary<int, QuestBinding> _byObjective = new Dictionary<int, QuestBinding>();

        private readonly Dictionary<(long MapId, int ElementId), List<QuestBinding>> _byElement
            = new Dictionary<(long, int), List<QuestBinding>>();

        private readonly Dictionary<long, List<QuestBinding>> _byMap
            = new Dictionary<long, List<QuestBinding>>();

        public int Count => _byObjective.Count;

        /// <summary>How many map-and-element pairs are spoken for.</summary>
        public int ElementCount => _byElement.Count;

        public QuestBinding? Of(int objectiveId)
            => _byObjective.TryGetValue(objectiveId, out var row) ? row : null;

        /// <summary>The trail row («within») of an objective, or null.</summary>
        public QuestBinding? TrailOf(int objectiveId)
            => _trails.TryGetValue(objectiveId, out var row) ? row : null;

        private readonly Dictionary<int, QuestBinding> _trails = new Dictionary<int, QuestBinding>();

        /// <summary>
        /// The bindings a click on that element could close. More than one is allowed on purpose:
        /// nothing says two quests cannot want the same stele examined.
        /// </summary>
        public IReadOnlyList<QuestBinding> At(long mapId, int elementId)
            => _byElement.TryGetValue((mapId, elementId), out var rows)
                ? rows
                : (IReadOnlyList<QuestBinding>)Array.Empty<QuestBinding>();

        /// <summary>Everything bound on a map, for deciding what to declare to a player.</summary>
        public IReadOnlyList<QuestBinding> OnMap(long mapId)
            => _byMap.TryGetValue(mapId, out var rows)
                ? rows
                : (IReadOnlyList<QuestBinding>)Array.Empty<QuestBinding>();

        /// <summary>The «enter» rows that hand their quest out on arriving on that map.</summary>
        public IReadOnlyList<QuestBinding> StartedOn(long mapId)
            => _startedOn.TryGetValue(mapId, out var rows)
                ? rows
                : (IReadOnlyList<QuestBinding>)Array.Empty<QuestBinding>();

        /// <summary>The «quests» rows whose companion quest launches when <paramref name="questId"/> starts.</summary>
        public IReadOnlyList<QuestBinding> StartedByQuest(int questId)
            => _startedByQuest.TryGetValue(questId, out var rows)
                ? rows
                : (IReadOnlyList<QuestBinding>)Array.Empty<QuestBinding>();

        /// <summary>The «quests» rows whose objective closes when <paramref name="questId"/> finishes.</summary>
        public IReadOnlyList<QuestBinding> ClosedByQuest(int questId)
            => _closedByQuest.TryGetValue(questId, out var rows)
                ? rows
                : (IReadOnlyList<QuestBinding>)Array.Empty<QuestBinding>();

        /// <summary>Whether some row is about that reply of a conversation.</summary>
        public bool NamesReply(long reply) => _replies.ContainsKey(reply);

        /// <summary>The objectives whose rows name that reply of a conversation.</summary>
        public IReadOnlyList<int> NamedBy(long reply) => _replies.TryGetValue(reply, out var ids) ? ids : (IReadOnlyList<int>)Array.Empty<int>();

        private readonly Dictionary<long, List<int>> _replies = new Dictionary<long, List<int>>();
        private readonly Dictionary<long, List<QuestBinding>> _startedOn = new Dictionary<long, List<QuestBinding>>();
        private readonly Dictionary<int, List<QuestBinding>> _startedByQuest = new Dictionary<int, List<QuestBinding>>();
        private readonly Dictionary<int, List<QuestBinding>> _closedByQuest = new Dictionary<int, List<QuestBinding>>();

        public void Add(QuestBinding binding)
        {
            if (binding.Pick > 0) IndexPick(binding);
            foreach (int reply in binding.Replies)
            {
                if (!_replies.TryGetValue(reply, out var ids)) _replies[reply] = ids = new List<int>();
                ids.Add(binding.ObjectiveId);
            }
            // An element that only hands over or only takes leaves its objective to the row that
            // closes it: the four pillars of Furyha's rock each take a totem while «Coloca los
            // tótems y sopla en la caracola» is the conch's to close. Reached by its element.
            if (!binding.OnlyGives || !_byObjective.ContainsKey(binding.ObjectiveId))
                _byObjective[binding.ObjectiveId] = binding;
            // A trail («within») may be the row that only hands the clues over, the arrival closing
            // the objective: it is found by its objective all the same, for the reply that rearms it.
            if (binding.Within > 0) _trails[binding.ObjectiveId] = binding;

            if (binding.Kind == QuestBindingKind.Enter && binding.Starts != 0 && binding.MapId != 0)
            {
                if (!_startedOn.TryGetValue(binding.MapId, out var starting))
                    _startedOn[binding.MapId] = starting = new List<QuestBinding>();
                starting.Add(binding);
            }

            if (binding.Kind == QuestBindingKind.Quests && binding.Quests.Count > 0)
            {
                foreach (int sibling in binding.Quests)
                {
                    if (sibling == 0) continue;
                    if (!_closedByQuest.TryGetValue(sibling, out var closing))
                        _closedByQuest[sibling] = closing = new List<QuestBinding>();
                    if (!closing.Contains(binding)) closing.Add(binding);

                    if (binding.Starts != 0)
                    {
                        if (!_startedByQuest.TryGetValue(sibling, out var starting))
                            _startedByQuest[sibling] = starting = new List<QuestBinding>();
                        if (!starting.Contains(binding)) starting.Add(binding);
                    }
                }
            }

            // Map-cleared dialogue objectives also keep the room free of respawned groups
            // while players clear it. They need no fabricated clickable prop.
            if (binding.MapCleared && binding.MapId != 0)
            {
                if (!_byMap.TryGetValue(binding.MapId, out var mapRows))
                    _byMap[binding.MapId] = mapRows = new List<QuestBinding>();
                if (!mapRows.Contains(binding)) mapRows.Add(binding);
            }

            // Only an element to click is the quest's own, drawn and pressed as such; the elements
            // of a «read» binding are the world's readables (the Dofusarium's statues), already there.
            // A beat binding's element brings its monsters out (the old stump of «Restauración rápida»),
            // or takes the character to where they are fought (the Purple Dofus's stele).
            if (binding.Kind != QuestBindingKind.Click
                && !(binding.Kind == QuestBindingKind.Beat && (binding.SpawnsMonster != 0 || binding.Fight != null || binding.ShowsNpc != 0)))
            {
                IndexProps(binding);
                return;
            }

            foreach (var (mapId, elementId) in binding.Elements)
            {
                if (!_byElement.TryGetValue((mapId, elementId), out var here))
                {
                    _byElement[(mapId, elementId)] = here = new List<QuestBinding>();
                }

                here.Add(binding);

                if (!_byMap.TryGetValue(mapId, out var onMap))
                {
                    _byMap[mapId] = onMap = new List<QuestBinding>();
                }

                if (!onMap.Contains(binding)) onMap.Add(binding);
            }

            IndexProps(binding);
        }

        private void IndexProps(QuestBinding binding)
        {
            foreach (var (mapId, elementId) in binding.Props)
            {
                if (!_props.TryGetValue((mapId, elementId), out var here))
                {
                    _props[(mapId, elementId)] = here = new List<QuestBinding>();
                }

                here.Add(binding);

                if (!_byMap.TryGetValue(mapId, out var onMap))
                {
                    _byMap[mapId] = onMap = new List<QuestBinding>();
                }

                if (!onMap.Contains(binding)) onMap.Add(binding);
            }
        }

        /// <summary>Every candidate of each draw, by quest and draw name; sorted so row order never matters.</summary>
        private readonly Dictionary<(int QuestId, string Name), SortedSet<string>> _pools
            = new Dictionary<(int, string), SortedSet<string>>();

        private readonly Dictionary<(int QuestId, string Name), List<QuestBinding>> _pickRows
            = new Dictionary<(int, string), List<QuestBinding>>();

        private void IndexPick(QuestBinding binding)
        {
            var key = (binding.QuestId, binding.PickName);
            if (!_pools.TryGetValue(key, out var pool))
            {
                _pools[key] = pool = new SortedSet<string>(StringComparer.Ordinal);
                _pickRows[key] = new List<QuestBinding>();
            }

            foreach (string candidate in binding.PickCandidates()) pool.Add(candidate);
            _pickRows[key].Add(binding);
        }

        /// <summary>
        /// The candidates picked for this character in one draw of a quest, as <see cref="QuestPicks"/>
        /// keys; empty when no row of the quest draws under that name. <paramref name="runSeed"/> is
        /// <see cref="QuestRun.Seed"/> of the run in hand.
        /// </summary>
        public IReadOnlyList<string> Picked(int questId, string name, long characterId, int runSeed)
            => _pools.TryGetValue((questId, name), out var pool)
                ? QuestPicks.Draw(pool, _pickRows[(questId, name)][0].Pick, characterId, questId, runSeed, name)
                : Array.Empty<string>();

        /// <summary>
        /// Whether a candidate (<see cref="QuestPicks.ElementKey"/> or <see cref="QuestPicks.MapKey"/>) is
        /// one of this character's picks of the draw <paramref name="name"/>. The helper dialogue
        /// criteria and teleports call to ask which of a group's candidates are live. A name no
        /// row draws under says false.
        /// </summary>
        public bool IsPicked(int questId, string name, string candidate, long characterId, int runSeed)
            => Picked(questId, name, characterId, runSeed).Contains(candidate);

        /// <summary>
        /// Whether this row's candidate counts for this character: always for a row that does not
        /// draw, otherwise only when the draw picked it.
        /// </summary>
        public bool Counts(QuestBinding binding, string candidate, long characterId, int runSeed)
            => binding.Pick == 0 || IsPicked(binding.QuestId, binding.PickName, candidate, characterId, runSeed);

        /// <summary>
        /// What is wrong with the draws as authored: a pick of nothing or of more than the pool
        /// holds, rows of one group asking for different counts, a pick with no candidate.
        /// </summary>
        public IReadOnlyList<string> PickProblems()
        {
            var problems = new List<string>();
            foreach (var (key, pool) in _pools)
            {
                var rows = _pickRows[key];
                int pick = rows[0].Pick;
                string where = $"quest {key.QuestId} draw '{key.Name}'";
                if (pool.Count == 0) problems.Add($"{where}: «pick» with no elements or maps to pick from");
                else if (pick > pool.Count) problems.Add($"{where}: pick {pick} of only {pool.Count} candidates");
                if (rows.Any(r => r.Pick != pick)) problems.Add($"{where}: its rows ask for different «pick» counts");
            }

            return problems;
        }

        private readonly Dictionary<(long MapId, int ElementId), List<QuestBinding>> _props
            = new Dictionary<(long, int), List<QuestBinding>>();

        /// <summary>The bindings that have that element as a prop (<see cref="QuestBinding.Props"/>).</summary>
        public IReadOnlyList<QuestBinding> PropAt(long mapId, int elementId)
            => _props.TryGetValue((mapId, elementId), out var rows)
                ? rows
                : (IReadOnlyList<QuestBinding>)Array.Empty<QuestBinding>();
    }

    /// <summary>Reads <c>content/quests/objectives.json</c>.</summary>
    public static class QuestBindingContent
    {
        public const string AuthoredFile = "quests/objectives.json";

        /// <summary>
        /// Reads the file, or gives back an empty book. A missing file is not an error: without it
        /// the free-text objectives simply stay open, which is what happened before it existed.
        /// </summary>
        public static QuestBindingBook Load(string path, Action<string>? complain = null)
        {
            var book = new QuestBindingBook();
            if (!File.Exists(path)) return book;

            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (!doc.RootElement.TryGetProperty("bindings", out var rows)
                    || rows.ValueKind != JsonValueKind.Array)
                {
                    return book;
                }

                foreach (var row in rows.EnumerateArray())
                {
                    var binding = Read(row);
                    if (binding != null) book.Add(binding);
                }

                foreach (string problem in book.PickProblems()) complain?.Invoke($"[Quests] {path}: {problem}");
            }
            catch (Exception ex)
            {
                complain?.Invoke($"[Quests] Could not read {path}: {ex.Message}");
            }

            return book;
        }

        private static QuestBinding? Read(JsonElement row)
        {
            int objective = Int(row, "objective");
            if (objective == 0) return null;

            var elements = new List<(long, int)>();
            var elementItems = new Dictionary<(long, int), int>();
            var elementSays = new Dictionary<(long, int), int>();
            var elementSpawns = new Dictionary<(long, int), QuestSpawn>();
            var elementActions = new Dictionary<(long, int), (int, bool)>();
            if (row.TryGetProperty("elements", out var list) && list.ValueKind == JsonValueKind.Array)
            {
                foreach (var one in list.EnumerateArray())
                {
                    long map = Long(one, "map");
                    int element = Int(one, "element");
                    if (map == 0 || element == 0) continue;
                    elements.Add((map, element));
                    int own = Int(one, "item");
                    if (own != 0) elementItems[(map, element)] = own;
                    int says = Int(one, "says");
                    if (says != 0) elementSays[(map, element)] = says;
                    int actionName = Int(one, "skillName");
                    bool read = one.TryGetProperty("read", out var reading) && reading.ValueKind == JsonValueKind.True;
                    if (actionName != 0 || read) elementActions[(map, element)] = (actionName, read);
                    if (one.TryGetProperty("spawns", out var wakes) && wakes.ValueKind == JsonValueKind.Object
                        && QuestSpawn.Read(wakes) is { } woken)
                        elementSpawns[(map, element)] = woken;
                }
            }

            var props = new List<(long, int)>();
            if (row.TryGetProperty("props", out var propList) && propList.ValueKind == JsonValueKind.Array)
            {
                foreach (var one in propList.EnumerateArray())
                {
                    long map = Long(one, "map");
                    int element = Int(one, "element");
                    if (map != 0 && element != 0) props.Add((map, element));
                }
            }

            var gives = new List<(int, int)>();
            if (row.TryGetProperty("gives", out var items) && items.ValueKind == JsonValueKind.Array)
            {
                foreach (var one in items.EnumerateArray())
                {
                    int item = Int(one, "item");
                    if (item != 0) gives.Add((item, Math.Max(1, Int(one, "count"))));
                }
            }

            // What has to be carried for the element to respond. Without this one cannot
            // write «the tap only works if you carry the lemonade», which is half of the
            // quests that chain buying something with using it somewhere.
            var requires = new List<(int, int)>();
            if (row.TryGetProperty("requires", out var needed) && needed.ValueKind == JsonValueKind.Array)
            {
                foreach (var one in needed.EnumerateArray())
                {
                    int item = Int(one, "item");
                    if (item != 0) requires.Add((item, Math.Max(1, Int(one, "count"))));
                }
            }

            var takes = new List<int>();
            if (row.TryGetProperty("takes", out var taken) && taken.ValueKind == JsonValueKind.Array)
                foreach (var one in taken.EnumerateArray())
                    if (one.ValueKind == JsonValueKind.Number && one.TryGetInt32(out int item) && item > 0) takes.Add(item);

            var worn = new List<(int, int)>();
            if (row.TryGetProperty("worn", out var wornRows) && wornRows.ValueKind == JsonValueKind.Array)
            {
                foreach (var one in wornRows.EnumerateArray())
                {
                    int item = Int(one, "item");
                    if (item != 0) worn.Add((item, Math.Max(1, Int(one, "count"))));
                }
            }

            int spawnMonster = 0, spawnCount = 0, spawnWith = 0;
            var spawnWithAll = new List<int>();
            bool spawnAttacks = false, spawnAlone = false;
            int spawnChance = 0;
            if (row.TryGetProperty("spawns", out var spawn) && spawn.ValueKind == JsonValueKind.Object)
            {
                spawnMonster = Int(spawn, "monster");
                spawnChance = Math.Clamp(Int(spawn, "chance"), 0, 100);
                spawnCount = Math.Max(1, Int(spawn, "count"));
                if (spawn.TryGetProperty("with", out var with) && with.ValueKind == JsonValueKind.Array)
                {
                    foreach (var one in with.EnumerateArray())
                        if (one.ValueKind == JsonValueKind.Number) spawnWithAll.Add(one.GetInt32());
                }
                else
                {
                    spawnWith = Int(spawn, "with");
                    if (spawnWith != 0) spawnWithAll.Add(spawnWith);
                }
                if (spawnWith == 0 && spawnWithAll.Count > 0) spawnWith = spawnWithAll[0];
                spawnAttacks = spawn.TryGetProperty("attacks", out var attacks) && attacks.ValueKind == JsonValueKind.True;
                spawnAlone = spawn.TryGetProperty("alone", out var alone) && alone.ValueKind == JsonValueKind.True;
            }

            int skill = Int(row, "skill");
            bool hasType = row.TryGetProperty("type", out _);

            return new QuestBinding
            {
                ObjectiveId = objective,
                QuestId = Int(row, "quest"),
                Kind = Kind(row),
                NpcId = Int(row, "npc"),
                MapId = Long(row, "map"),
                EntrySubAreas = row.TryGetProperty("entrySubAreas", out var areas) && areas.ValueKind == JsonValueKind.Array
                    ? areas.EnumerateArray().Where(a => a.TryGetInt32(out int id) && id > 0).Select(a => a.GetInt32()).ToArray()
                    : Array.Empty<int>(),
                FightMaps = row.TryGetProperty("fightMaps", out var fightMaps) && fightMaps.ValueKind == JsonValueKind.Array
                    ? fightMaps.EnumerateArray().Where(v => v.TryGetInt64(out _)).Select(v => v.GetInt64()).ToArray()
                    : Array.Empty<long>(),
                MonsterId = Int(row, "monster"),
                VictoryQuest = Int(row, "victoryQuest"),
                AnyOfMonsters = row.TryGetProperty("monsters", out var anyOf) && anyOf.ValueKind == JsonValueKind.Array
                    ? System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Select(
                        System.Linq.Enumerable.Where(anyOf.EnumerateArray(), m => m.ValueKind == JsonValueKind.Number),
                        m => m.GetInt32()))
                    : System.Array.Empty<int>(),
                AlternativeMonsters = Ints(row, "alternativeMonsters"),
                AllMonsters = row.TryGetProperty("allMonsters", out var allMonsters) && allMonsters.ValueKind == JsonValueKind.True,
                ClickOutcomes = ReadClickOutcomes(row),
                Elements = elements,
                Props = props,
                AfterElement = Int(row, "afterElement"),
                Marks = Int(row, "marks"),
                SkillName = Int(row, "skillName"),
                ElementActions = elementActions,
                ElementItems = elementItems,
                ElementSays = elementSays,
                ElementSpawns = elementSpawns,
                Gives = gives,
                GivesKamas = Int(row, "givesKamas"),
                EachCount = Math.Max(1, Int(row, "eachCount")),
                Requires = requires,
                Worn = worn,
                Takes = takes,
                SpendsRequired = row.TryGetProperty("spends", out var spends)
                                 && spends.ValueKind == JsonValueKind.True,
                SpawnsMonster = spawnMonster,
                SpawnsCount = spawnCount,
                SpawnsWith = spawnWith,
                SpawnsWithAll = spawnWithAll,
                SpawnsAttack = spawnAttacks,
                SpawnsAlone = spawnAlone,
                SpawnsChance = spawnChance,
                Times = Math.Max(1, Int(row, "times")),
                CountPerMonster = row.TryGetProperty("countPerMonster", out var countPerMonster)
                    && countPerMonster.ValueKind == JsonValueKind.True,
                Unarmed = row.TryGetProperty("unarmed", out var unarmed) && unarmed.ValueKind == JsonValueKind.True,
                Alone = row.TryGetProperty("alone", out var aloneRow) && aloneRow.ValueKind == JsonValueKind.True,
                Together = row.TryGetProperty("together", out var together) && together.ValueKind == JsonValueKind.True,
                Lost = row.TryGetProperty("lost", out var lost) && lost.ValueKind == JsonValueKind.True,
                OrDefeat = row.TryGetProperty("orDefeat", out var orDefeat) && orDefeat.ValueKind == JsonValueKind.True,
                WinMarks = Int(row, "winMarks"),
                LoseMarks = Int(row, "loseMarks"),
                Starts = Int(row, "starts"),
                ThenStarts = Int(row, "thenStarts"),
                Quests = Ints(row, "quests"),
                AfterObjectives = Ints(row, "afterObjectives"),
                Criterion = row.TryGetProperty("criterion", out var criterion) && criterion.ValueKind == JsonValueKind.String
                    ? criterion.GetString() ?? ""
                    : "",
                Cells = Ints(row, "cells"),
                Waited = Ints(row, "waited"),
                Within = Int(row, "within"),
                Replies = Ints(row, "replies"),
                Emotes = Ints(row, "emotes"),
                Wears = Ints(row, "wears"),
                AnyOrder = row.TryGetProperty("anyOrder", out var anyOrder) && anyOrder.ValueKind == JsonValueKind.True,
                Pick = Math.Max(0, Int(row, "pick")),
                PickGroup = row.TryGetProperty("pickGroup", out var pickGroup) && pickGroup.ValueKind == JsonValueKind.String
                    ? pickGroup.GetString() ?? ""
                    : "",
                PickMaps = row.TryGetProperty("maps", out var pickMaps) && pickMaps.ValueKind == JsonValueKind.Array
                    ? pickMaps.EnumerateArray().Where(v => v.TryGetInt64(out _)).Select(v => v.GetInt64()).ToArray()
                    : Array.Empty<long>(),
                ShowsNpc = Int(row, "showsNpc"),
                Says = Int(row, "says"),
                Refuses = Int(row, "refuses"),
                SaysCarrying = row.TryGetProperty("saysCarrying", out var carrying) && carrying.ValueKind == JsonValueKind.Object
                    ? (Int(carrying, "item"), Int(carrying, "says"))
                    : (0, 0),
                Lots = row.TryGetProperty("lots", out var lots) && lots.ValueKind == JsonValueKind.Object
                       && Int(lots, "token") != 0 && Ints(lots, "anyOf").Count > 0
                    ? new QuestBindingLots(Int(lots, "token"), Math.Max(1, Int(lots, "count")),
                        Math.Max(1, Int(lots, "each")), Ints(lots, "anyOf"))
                    : null,
                OnlyGives = row.TryGetProperty("onlyGives", out var only) && only.ValueKind == JsonValueKind.True,
                UseMarks = Int(row, "useMarks"),
                MapCleared = row.TryGetProperty("mapCleared", out var cleared) && cleared.ValueKind == JsonValueKind.True,
                StayOnMap = row.TryGetProperty("stayOnMap", out var stay) && stay.ValueKind == JsonValueKind.True,
                When = row.TryGetProperty("when", out var when) ? when.GetString() ?? "" : "",
                GivesEach = row.TryGetProperty("givesEach", out var each) && each.ValueKind == JsonValueKind.True,
                DepleteOnGather = row.TryGetProperty("depleteOnGather", out var deplete) && deplete.ValueKind == JsonValueKind.True,
                RepeatGives = row.TryGetProperty("repeatGives", out var repeat) && repeat.ValueKind == JsonValueKind.True,
                AllMaps = row.TryGetProperty("all", out var allMaps) && allMaps.ValueKind == JsonValueKind.True,
                AllElements = row.TryGetProperty("allElements", out var allElements) && allElements.ValueKind == JsonValueKind.True,
                OverridesMap = row.TryGetProperty("overridesMap", out var overrides)
                               && overrides.ValueKind == JsonValueKind.True,
                NpcAway = row.TryGetProperty("npcAway", out var away) && away.ValueKind == JsonValueKind.True,
                ItemId = Int(row, "item"),
                GatherCount = Math.Max(1, Int(row, "count")),
                SkillId = skill == 0 ? QuestBinding.DefaultSkill : skill,
                Fight = row.TryGetProperty("fight", out var fight) && fight.ValueKind == JsonValueKind.Object
                    ? new QuestBindingFight(
                        Long(fight, "arena"),
                        fight.TryGetProperty("incarnates", out var incarnates) && incarnates.ValueKind == JsonValueKind.Object
                            ? Int(incarnates, "monster") : 0,
                        fight.TryGetProperty("incarnates", out var grade) && grade.ValueKind == JsonValueKind.Object
                            ? Math.Max(1, Int(grade, "grade")) : 1,
                        fight.TryGetProperty("defeatFree", out var free) && free.ValueKind == JsonValueKind.True,
                        Long(fight, "winMap"),
                        Int(fight, "winCell"),
                        Long(fight, "loseMap"),
                        Int(fight, "loseCell"),
                        fight.TryGetProperty("solo", out var solo) && solo.ValueKind is JsonValueKind.True or JsonValueKind.False
                            ? solo.GetBoolean() : null)
                    : null,

                // Not `Int(...) == 0 ? default : value`, because -1 IS the default and 0 is a
                // legitimate type: whether the row said anything has to be asked separately.
                TypeId = hasType ? Int(row, "type") : QuestBinding.DefaultType,
                Why = row.TryGetProperty("why", out var why) && why.ValueKind == JsonValueKind.String
                    ? why.GetString() ?? ""
                    : "",
            };
        }

        /// <summary>
        /// The kind a row declares. Click when it says nothing, because it is the commonest and
        /// because the field was added after the first rows were written.
        /// </summary>
        private static IReadOnlyList<QuestClickOutcome> ReadClickOutcomes(JsonElement row)
        {
            if (!row.TryGetProperty("clickOutcomes", out var list) || list.ValueKind != JsonValueKind.Array)
                return Array.Empty<QuestClickOutcome>();
            var result = new List<QuestClickOutcome>();
            foreach (var value in list.EnumerateArray())
            {
                if (value.ValueKind != JsonValueKind.Object) continue;
                var outcome = new QuestClickOutcome(Int(value, "item"), Int(value, "monster"),
                    Math.Max(1, Int(value, "grade")), Long(value, "toMap"), Int(value, "toCell"));
                if (outcome.Valid) result.Add(outcome);
            }
            return result;
        }

        private static QuestBindingKind Kind(JsonElement row)
        {
            if (!row.TryGetProperty("kind", out var value) || value.ValueKind != JsonValueKind.String)
                return QuestBindingKind.Click;

            return (value.GetString() ?? "") switch
            {
                "talk" => QuestBindingKind.Talk,
                "enter" => QuestBindingKind.Enter,
                "beat" => QuestBindingKind.Beat,
                "walk" => QuestBindingKind.Walk,
                "objectives" => QuestBindingKind.Objectives,
                "gather" => QuestBindingKind.Gather,
                "read" => QuestBindingKind.Read,
                "reply" => QuestBindingKind.Reply,
                "emote" => QuestBindingKind.Emote,
                "use" => QuestBindingKind.Use,
                "order" => QuestBindingKind.Order,
                "quests" => QuestBindingKind.Quests,
                "lineage" => QuestBindingKind.Lineage,
                _ => QuestBindingKind.Click,
            };
        }

        private static IReadOnlyList<int> Ints(JsonElement row, string name)
        {
            if (!row.TryGetProperty(name, out var list) || list.ValueKind != JsonValueKind.Array) return Array.Empty<int>();
            var found = new List<int>();
            foreach (var item in list.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out int number)) found.Add(number);
            }
            return found;
        }

        private static int Int(JsonElement row, string name)
            => row.TryGetProperty(name, out var value) && value.TryGetInt32(out int number) ? number : 0;

        private static long Long(JsonElement row, string name)
            => row.TryGetProperty(name, out var value) && value.TryGetInt64(out long number) ? number : 0;
    }

    /// <summary>What pressing an element brings out: a monster, how many, who comes with them, and how.</summary>
    public sealed record QuestSpawn(int Monster, int Count, IReadOnlyList<int> With, bool Attacks, int Chance, bool Alone)
    {
        /// <summary>Reads a «spawns» object; null when it names no monster.</summary>
        public static QuestSpawn? Read(JsonElement spawn)
        {
            int monster = spawn.TryGetProperty("monster", out var m) && m.TryGetInt32(out int id) ? id : 0;
            if (monster == 0) return null;
            int count = spawn.TryGetProperty("count", out var c) && c.TryGetInt32(out int n) ? Math.Max(1, n) : 1;
            int chance = spawn.TryGetProperty("chance", out var p) && p.TryGetInt32(out int odds) ? Math.Clamp(odds, 0, 100) : 0;
            var with = new List<int>();
            if (spawn.TryGetProperty("with", out var w))
            {
                if (w.ValueKind == JsonValueKind.Array)
                {
                    foreach (var one in w.EnumerateArray())
                        if (one.ValueKind == JsonValueKind.Number) with.Add(one.GetInt32());
                }
                else if (w.TryGetInt32(out int single) && single != 0) with.Add(single);
            }
            bool attacks = spawn.TryGetProperty("attacks", out var a) && a.ValueKind == JsonValueKind.True;
            bool alone = spawn.TryGetProperty("alone", out var l) && l.ValueKind == JsonValueKind.True;
            return new QuestSpawn(monster, count, with, attacks, chance, alone);
        }
    }

    /// <summary>
    /// The per-character random pick of a «pick» row: which K of N candidates are live.
    /// </summary>
    /// <remarks>
    /// Deterministic and stateless, so nothing is persisted beyond <see cref="QuestRun.Seed"/>, which
    /// the quest log already saves with the run. Every candidate gets a 64-bit score from a fixed
    /// hash (FNV-1a over the draw's name and the candidate's key, mixed with the character id, the
    /// quest id and the run's seed through SplitMix64) and the K lowest scores win. Not
    /// <c>string.GetHashCode</c> and not <c>System.Random</c>, whose results change between runtime
    /// versions or processes: the draw has to come out the same after a reconnect and a restart.
    /// Scoring each key on its own makes the result independent of the order rows list their
    /// candidates in. A quest taken again gets a fresh seed, hence a fresh draw.
    /// </remarks>
    public static class QuestPicks
    {
        /// <summary>The key of an element candidate.</summary>
        public static string ElementKey(long mapId, int elementId) => mapId + "/" + elementId;

        /// <summary>The key of a map candidate.</summary>
        public static string MapKey(long mapId) => mapId.ToString();

        /// <summary>The <paramref name="pick"/> winners of <paramref name="pool"/>, in key order.</summary>
        public static IReadOnlyList<string> Draw(IEnumerable<string> pool, int pick, long characterId,
            int questId, int runSeed, string name)
        {
            ulong salt = Mix(unchecked((ulong)characterId) ^ Mix(((ulong)(uint)questId << 32) | (uint)runSeed));
            return pool.Distinct()
                .Select(key => (Key: key, Score: Mix(Fnv(name + "\u0001" + key) ^ salt)))
                .OrderBy(x => x.Score).ThenBy(x => x.Key, StringComparer.Ordinal)
                .Take(Math.Max(0, pick))
                .Select(x => x.Key)
                .OrderBy(k => k, StringComparer.Ordinal)
                .ToArray();
        }

        private static ulong Fnv(string text)
        {
            ulong hash = 14695981039346656037UL;
            foreach (char c in text)
            {
                hash = (hash ^ c) * 1099511628211UL;
            }

            return hash;
        }

        private static ulong Mix(ulong x)
        {
            x += 0x9E3779B97F4A7C15UL;
            x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
            x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
            return x ^ (x >> 31);
        }
    }
}
