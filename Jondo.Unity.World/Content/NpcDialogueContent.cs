using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Jondo.Unity.World.Content
{
    /// <summary>One thing the player can say, and where saying it leads.</summary>
    public sealed class DialogueChoice
    {
        internal JsonElement Raw { get; init; }
        /// <summary>The reply's id, out of the ones the NPC's template declares.</summary>
        public long Reply { get => _reply; init => _reply = value; }
        private long _reply;

        /// <summary>The line it leads to. Zero ends the conversation, which is most of them.</summary>
        public long Next { get => _next; init => _next = value; }
        private long _next;

        /// <summary>
        /// This same choice as <paramref name="reply"/> leading to <paramref name="next"/>, with
        /// everything else it says -- quest, conditions, gifts, teleports... -- carried over.
        /// </summary>
        /// <remarks>
        /// For an editor that only moves replies around (the Studio's): building a new choice from
        /// the two fields it edits dropped every other one when the tree was saved.
        /// </remarks>
        public DialogueChoice Leading(long reply, long next)
        {
            var copy = (DialogueChoice)MemberwiseClone();
            copy._reply = reply;
            copy._next = next;
            return copy;
        }

        /// <summary>
        /// The quest this reply belongs to, or zero when it belongs to no quest.
        /// </summary>
        /// <remarks>
        /// Without this the server has no way to hide a reply that has no business being there, and
        /// the result is what the fallback does today: Snori Nairb offers all thirty-nine of his
        /// replies at once, including the ones that only make sense halfway through a quest nobody
        /// has started.
        ///
        /// The rule the two fields express, in the order they are checked:
        ///
        ///   quest only        the quest has to be under way, or finished if <see cref="AfterQuest"/>
        ///   quest and step    it has to be under way AND on that step
        ///   neither           always offered
        /// </remarks>
        public int Quest { get; init; }

        /// <summary>The step of that quest it belongs to. Zero means any step.</summary>
        public int Step { get; init; }

        /// <summary>
        /// The quest this reply hands over, or zero.
        /// </summary>
        /// <remarks>
        /// Separate from <see cref="Quest"/> and it has to be: <see cref="Quest"/> hides a reply
        /// until the quest is under way, and this one is the reply that <em>puts</em> it under way,
        /// so marking it the same would hide the only way of starting it.
        ///
        /// Before this the engine started a quest on any reply of the line the step names, which
        /// meant "no thanks" handed it over too. The capture cannot say which reply is the yes —
        /// the extra field Ankama's replies carry is on 184 of the 429 captured ones and almost
        /// none are quest replies — so it is said here, where a person writing the tree knows.
        /// </remarks>
        public int StartsQuest { get => _startsQuest; init => _startsQuest = value; }
        private int _startsQuest;

        /// <summary>
        /// Quests this reply hands over one of, drawn at random among those the character may take
        /// now («startsQuestOneOf»); none when none of them is open to him.
        /// </summary>
        /// <remarks>
        /// Darwin Chester's «Me presento voluntario» gives one of his five hunts (1294-1298), and
        /// Dofus pour les noobs says the hunt is random («il vous confiera au hasard l'une des cinq
        /// quêtes de chasse qu'il propose»). Each hunt's own criterion asks that none of the others
        /// is under way, and the fifth also wants 1309 finished, so the draw is only among the ones
        /// whose start condition holds: a fixed pick or a reply per hunt would be a substitute.
        /// </remarks>
        public IReadOnlyList<int> StartsQuestOneOf { get => _startsQuestOneOf; init => _startsQuestOneOf = value; }
        private IReadOnlyList<int> _startsQuestOneOf = Array.Empty<int>();

        /// <summary>
        /// Quests this reply hands over together with <see cref="StartsQuest"/> («alsoStartsQuests»):
        /// Rosal's list of ingredients starts the four elemental dragons' quests at once, whose first
        /// steps all name his same line (25623). One of them already taken or done is passed over.
        /// </summary>
        public IReadOnlyList<int> AlsoStartsQuests { get; init; } = Array.Empty<int>();

        /// <summary>
        /// Every quest this reply can hand over: <see cref="StartsQuest"/>, <see cref="AlsoStartsQuests"/>
        /// and <see cref="StartsQuestOneOf"/>.
        /// </summary>
        public IEnumerable<int> QuestsItStarts()
        {
            if (StartsQuest != 0) yield return StartsQuest;
            foreach (int quest in AlsoStartsQuests.Distinct())
                if (quest != 0 && quest != StartsQuest) yield return quest;
            foreach (int quest in StartsQuestOneOf.Distinct())
                if (quest != 0 && quest != StartsQuest) yield return quest;
        }

        /// <summary>
        /// The quest this reply hands over to a character: <see cref="StartsQuest"/> as written, or,
        /// for a «startsQuestOneOf» reply, one drawn at random among the quests
        /// <paramref name="mayTake"/> allows; zero when it allows none.
        /// </summary>
        public int DrawQuest(Func<int, bool> mayTake, Random? random = null)
        {
            if (StartsQuestOneOf.Count == 0) return StartsQuest;
            var open = QuestsItStarts().Where(mayTake).ToList();
            if (open.Count == 0) return 0;
            return open[(random ?? Random.Shared).Next(open.Count)];
        }

        /// <summary>
        /// This same choice handing over <paramref name="quest"/> alone, as a plain «startsQuest»:
        /// the draw of a «startsQuestOneOf» reply settled once, so that everything after it (the
        /// start, the companions sharing it, an objective it does) sees one quest.
        /// </summary>
        public DialogueChoice Drawn(int quest)
        {
            var copy = (DialogueChoice)MemberwiseClone();
            copy._startsQuest = quest;
            copy._startsQuestOneOf = Array.Empty<int>();
            return copy;
        }

        /// <summary>True when the reply is for somebody who has already finished the quest.</summary>
        public bool AfterQuest { get; init; }

        /// <summary>Legacy numeric data, preserved without changing the existing boolean interpretation.</summary>
        public string? OpaqueAfterQuest
            => Raw.ValueKind == JsonValueKind.Object
               && Raw.TryGetProperty("afterQuest", out var value)
               && value.ValueKind == JsonValueKind.Number ? value.GetRawText() : null;

        /// <summary>The objective that has to have been met for the reply to be offered.</summary>
        /// <remarks>
        /// The step is not enough. A single-step quest with four objectives --«Matarratas» is one--
        /// is always on that step, so conditioning by step distinguishes nothing and the innkeeper
        /// offered «He neutralizado a la rata» from minute one, with the rat alive.
        /// </remarks>
        public int AfterObjective { get; init; }

        /// <summary>
        /// Objectives that all have to have been met: «Ya he visitado a varios habitantes del
        /// pueblo» once the five visits of «Un pueblo sobre las nubes» are done, in any order.
        /// </summary>
        public IReadOnlyList<int> AfterObjectives { get; init; } = Array.Empty<int>();

        /// <summary>
        /// The objective that must still be to do for the reply to be offered: Ternette's
        /// «Presentarte.» is said once, while 1632's visit to her is pending.
        /// </summary>
        public int BeforeObjective { get; init; }

        /// <summary>A timed gate on the speaker's map that must still be open when the player replies.</summary>
        public int RequiresOpenElement { get; init; }

        /// <summary>Temporarily open a shared gate on the speaker's map.</summary>
        public int OpensGate { get; init; }

        /// <summary>A second player must be standing here, outside combat, when the reply is chosen.</summary>
        public int OtherPlayerCell { get; init; } = -1;

        /// <summary>Each listed cell must have a player carrying this item, including the speaker.</summary>
        public int PlateItem { get; init; }

        /// <summary>
        /// An objective and a number of minutes: the reply is offered once the objective is done
        /// and that long has gone by. Trimpize's «¿Está listo el péndulo?» hands the pendulum over
        /// three minutes after the materials.
        /// </summary>
        public IReadOnlyList<int> Waited { get; init; } = Array.Empty<int>();

        /// <summary>
        /// The other side of <see cref="Waited"/>: offered while the objective is done but the
        /// minutes have not gone by yet («Bromeas, ¿no?... Dame unos minutos»).
        /// </summary>
        public IReadOnlyList<int> StillWaiting { get; init; } = Array.Empty<int>();

        /// <summary>
        /// A quest neither started nor finished for the reply to be offered: Ternette's «Estoy
        /// impaciente por explorar la isla celeste» leads to 1639 only for whoever has not had it.
        /// </summary>
        public int BeforeQuest { get; init; }

        /// <summary>
        /// The city this reply swears the character to: 1 Bonta, 2 Brakmar, zero none.
        /// </summary>
        public int Swears { get; init; }

        /// <summary>
        /// Replies of the same group are one reply, picked at random each time the line is said:
        /// Azar's four «Lanzar los dados sobre la mesa.» each lead to a different throw.
        /// </summary>
        public int RandomGroup { get; init; }

        /// <summary>The interactive that has to have been used for the reply to be offered.</summary>
        /// <remarks>
        /// «He visto el anuncio que has puesto» cannot exist before having read the notice.
        /// It is not an objective -- the quest has not started yet, this very reply starts it --
        /// so the condition cannot come from the journal: it comes from having pressed the sign.
        /// </remarks>
        public int AfterElement { get; init; }

        /// <summary>
        /// A mark that must NOT be among the character's used elements yet for the reply to be
        /// offered («beforeElement»): a heap of filings gives its handful once, the reply that takes
        /// it leaving that very mark (<see cref="Marks"/>).
        /// </summary>
        public int BeforeElement { get; init; }

        /// <summary>
        /// A mark the reply notes among the character's used elements when chosen («marks»), for
        /// another reply's <see cref="AfterElement"/> or <see cref="BeforeElement"/>. Negative, so it
        /// never meets an element of a map.
        /// </summary>
        public int Marks { get; init; }

        /// <summary>
        /// Marks the reply wipes ("unmarks"): Bonoboru shows himself on the statue's nose by one, and a
        /// wrong answer sends him away until he is looked for again.
        /// </summary>
        public IReadOnlyList<int> Unmarks { get; init; } = Array.Empty<int>();

        /// <summary>
        /// A range of marks and a count («marksBelow»: lowest, highest, count): the reply is offered
        /// while fewer than that many of the character's marks fall in the range. The bounty hunter
        /// of Amakna's militia hands over a primaton for each criminal brought to justice, nine at
        /// most: «Cuando hayas realizado bastantes arrestos, digamos nueve, me habrás convencido».
        /// </summary>
        public IReadOnlyList<int> MarksBelow { get; init; } = Array.Empty<int>();

        /// <summary>
        /// The other side of <see cref="MarksBelow"/> («marksReached»): offered once at least that
        /// many of the character's marks fall in the range -- the hunter's «¡Estoy impresionado!».
        /// </summary>
        public IReadOnlyList<int> MarksReached { get; init; } = Array.Empty<int>();

        /// <summary>Whether the character's marks let the reply through <see cref="MarksBelow"/> and <see cref="MarksReached"/>.</summary>
        public bool MarksAllow(IReadOnlyCollection<int> used)
        {
            if (MarksBelow.Count == 3 && MarksIn(used, MarksBelow) >= MarksBelow[2]) return false;
            if (MarksReached.Count == 3 && MarksIn(used, MarksReached) < MarksReached[2]) return false;
            return true;
        }

        private static int MarksIn(IReadOnlyCollection<int> used, IReadOnlyList<int> range)
        {
            int low = Math.Min(range[0], range[1]), high = Math.Max(range[0], range[1]);
            return used.Count(mark => mark >= low && mark <= high);
        }

        /// <summary>What this reply buys, and for how much. Zero when it buys nothing.</summary>
        /// <remarks>
        /// The price goes in the reply's text --«Ponme una limonada. Toma, 1 kama.»-- and
        /// until now that was all: a sentence. Without this, pressing it neither gave the item nor charged,
        /// and the quest that needs that lemonade could not be finished.
        /// </remarks>
        public int BuysItem { get; init; }
        public int BuysCount { get; init; } = 1;

        /// <summary>
        /// The kamas the reply takes («buyPrice»). Without <see cref="BuysItem"/> it is a fee: Karon's
        /// 4444 kamas to board his junk. Charged with the kamas update and «Has perdido N kamas.»;
        /// short of it, nothing is taken and the reply leads to <see cref="RefusedNext"/>, or the
        /// conversation closes.
        /// </summary>
        public long BuysPrice { get; init; }

        /// <summary>The map this reply moves the player to, or zero when it moves nobody.</summary>
        /// <remarks>
        /// A reply is not always something said: Draconiros' "Join the dream crucible" ends the
        /// conversation with a map change, and the capture shows it as a kld followed straight by
        /// a jru. Without this the reply is offered, chosen, and does nothing at all - which is
        /// the failure this project keeps meeting, the one that raises no error anywhere.
        /// </remarks>
        public long TeleportsTo { get; init; }

        /// <summary>The cell of that map he lands on («cell»); zero leaves it to the map's centre.</summary>
        public int TeleportCell { get; init; }

        /// <summary>A passage key in interactives/teleports.json, owned by this dialogue's NPC on this map.</summary>
        public int TeleportPassage { get; init; }

        /// <summary>
        /// The dungeon door this reply opens, «key», «keyring» or «resume», or empty: the reply goes
        /// in by the dungeon's key or by the keyring, spent and checked as at any guardian's door
        /// (DungeonHandler), or back to the room where the run stopped (<see cref="ResumeDoor"/>).
        /// For the replies the door cannot find by their wording -- Virgil's
        /// «Enseñar las plumas, darle la llave y entrar.» in the first room of Lord Crow's library.
        /// </summary>
        public string Door { get; init; } = "";

        /// <summary>The key door, <see cref="Door"/>.</summary>
        public const string KeyDoor = "key";

        /// <summary>The keyring door, <see cref="Door"/>.</summary>
        public const string KeyringDoor = "keyring";

        /// <summary>
        /// The resume door, <see cref="Door"/>: the reply takes the character back to the room of
        /// the dungeon where the run stopped, the checkpoint DungeonProgress keeps per character and
        /// dungeon. With a <see cref="Next"/> it is a step of the conversation instead, offered only
        /// while there is a room to go back to: the Source keepers' «Retomar la arena donde la
        /// dejaste» shows «*un lugar aparece en tu mente: mapa#1 *» first, and its «Regresar a este
        /// lugar» is the reply that goes.
        /// </summary>
        public const string ResumeDoor = "resume";

        /// <summary>
        /// The dungeon this reply's <see cref="Door"/> opens or resumes, by its id, or zero for the one
        /// whose entrance the conversation is on. Two dungeons can share an entrance and a keeper:
        /// each Source keeper guards an adventure-mode dungeon and its normal-mode twin behind one
        /// door, and the reply's wording («Entrar en la arena (modo aventura)», «Entrar en la arena»)
        /// is not something the server should read.
        /// </summary>
        public int Dungeon { get; init; }

        /// <summary>
        /// The numbers this reply carries inside its own message, for the client to read into
        /// its text. Empty for almost every reply.
        /// </summary>
        /// <remarks>
        /// Measured on the Rey Gob of the Infinite Dreams, whose reply travels as
        /// f2 { f1: 82314, f3 { f1: 4037 }, f3 { f1: 4035 } }. Without them the reply is still
        /// offered, but with an empty hole where its number should be.
        /// </remarks>
        public IReadOnlyList<long> Parameters { get; init; } = Array.Empty<long>();

        /// <summary>
        /// The arguments each of <see cref="Parameters"/> carries, by position: what the client
        /// draws beside the reply is an effect, and some name what they act on. The guided
        /// tutorial's Ganymed offers «Recibir el equipo» with six 193 «Gana x#2 #3» and a 34
        /// «Empieza una misión» whose f2 is the quest, 2511: f3 { f1: 34, f2: [2511] }. Written in
        /// the file as an array, [34, 2511]; a bare number has none.
        /// </summary>
        public IReadOnlyList<IReadOnlyList<long>> ParameterArgs { get; init; } = Array.Empty<IReadOnlyList<long>>();

        /// <summary>
        /// What this reply does to the player's dream points, as a percentage. Zero for the
        /// replies of everybody who is not inside a dream.
        /// </summary>
        /// <remarks>
        /// The Rey Gob of the Infinite Dreams says it in his own words — "Multiplicar los puntos
        /// de sueño por 1,5" — so it is 150 here. It is a percentage and not a factor because
        /// there is no reason to carry a decimal through a JSON file for one NPC.
        ///
        /// He stands at a fountain, one in four, and is not the guide's Faveur Onirique: that is
        /// a room of its own with its own NPC, see <see cref="DreamFavor"/>.
        /// </remarks>
        public int DreamPointsPercent { get; init; }

        /// <summary>
        /// True when this reply opens the dream favour of the room: the Dispensador de favores'
        /// "Acepto el favor.", which ends the conversation on the favour's three choices.
        /// </summary>
        public bool DreamFavor { get; init; }

        /// <summary>
        /// True when the NPC spoken to goes from the map, for this character, as the conversation
        /// closes («leaves»): a Tamiter larva of «La risueña miaumiena» caught. Its placement's
        /// criterion is what keeps it gone afterwards -- the mark the reply leaves, «Ue!mark».
        /// </summary>
        public bool Leaves { get; init; }

        /// <summary>
        /// The emote this reply teaches, or zero («teachesEmote»): Shaca, backstage at Dramak's Theatre,
        /// shows the character how to juggle (emote 29) as he follows her instructions.
        /// </summary>
        public int TeachesEmote { get; init; }

        /// <summary>
        /// More emotes this reply teaches besides <see cref="TeachesEmote"/> («teachesEmotes»): Grizmine's
        /// Roshambo is three emotes (rock, paper, scissors) learnt together.
        /// </summary>
        public IReadOnlyList<int> TeachesEmotes { get; init; } = Array.Empty<int>();

        /// <summary>
        /// The title this reply makes the character's, or zero («title»): the one of the way chosen
        /// before the Nordes in «The End... or the Beginning» (2050), with its aura.
        /// </summary>
        public int Title { get; init; }

        /// <summary>
        /// True when the reply opens the NPC's shop as the conversation closes («shop»): Fifi de
        /// Lificha's «Dar uma olhada no que ele tem a oferecer.» and Tokageko's «Resolver dar uma
        /// olhada na loja desse mercenário.», measured on the official server (packet capture,
        /// 2026-11-20): the dialogue closes, then the shop opens.
        /// </summary>
        public bool OpensShop { get; init; }

        /// <summary>
        /// The mutation item this reply gives, or zero: the Orbalantir de Meriana's «Pensar en Dark
        /// Vlad y tocar las escamas.» takes the player to the epic fight and mutates him (15019).
        /// </summary>
        public int GivesMutation { get; init; }

        /// <summary>True when the reply takes the player's mutation away: the Orbalantir's «Pensar en la casa de Meriana.».</summary>
        public bool EndsMutation { get; init; }

        /// <summary>
        /// The alteration this reply puts on the player, or zero: Max Ymillán's «Supercaptura» (871)
        /// for a medium soul stone, which lets the Crisol's cofrefuertes drop their souls.
        /// </summary>
        public int GivesAlteration { get; init; }

        /// <summary>
        /// How big the reply leaves the character until he leaves the map, as a percentage of his own
        /// size, or zero: Allisterina sees a giant in «Mientras tanto, un renacimiento» (2420).
        /// </summary>
        public int SizeOnMap { get; init; }

        /// <summary>
        /// The alterations this reply takes off the player: Goblasto collecting the four captured
        /// Kabombz looks (758 to 761) of «Un problema de envergadura» (2520).
        /// </summary>
        public IReadOnlyList<int> TakesAlterations { get; init; } = Array.Empty<int>();

        /// <summary>
        /// The spell this reply teaches for good, or zero: the Sadida priestess's Nécronyx (9348) at
        /// the end of «L'arme fatale», whose envoûtement "Retournez voir la prêtresse de Sadida [...]
        /// pour le dissiper et apprendre l'envoûtement de façon définitive" (item 19395).
        /// </summary>
        public int TeachesSpell { get; init; }

        /// <summary>
        /// The phoenix's map when the reply kills the player into a soul, or zero: Warko Linch's brew
        /// in «El cementerio primitivo», which leaves him in the primitive cemetery to find its phoenix
        /// (Managers.Phantoms). Applied with the reply's map change.
        /// </summary>
        public long PhantomPhoenix { get; init; }

        /// <summary>
        /// True when the reply gets the character killed («dies»): the same death as a fight lost
        /// against monsters (FightHandler.ApplyDefeat) -- the energy lost, half the life missing,
        /// and back to the saved position. Karon le Trépasseur's «Insister pour avoir un rabais»
        /// in «Jusqu'à leur dernier soupir»: "si vous marchandez il vous tue" (the guides).
        /// </summary>
        public bool Dies { get; init; }

        /// <summary>The NPC's offered food restores life outside combat ("restoresLife").</summary>
        public bool RestoresLife { get; init; }

        /// <summary>What the reply gives has its effects rolled anew each time ("rolls"), as a thing just made.</summary>
        public bool RollsGift { get; init; }

        /// <summary>The energy this reply costs ("spendsEnergy"), no more than is left; at none, the character dies.</summary>
        public int SpendsEnergy { get; init; }

        /// <summary>
        /// With <see cref="CompletesAll"/>: the reply hands over whatever of its objectives' items is
        /// carried, and is offered as soon as one of them is -- Kaponor's «Toma, esto es lo que he
        /// encontrado», the raft's materials brought one by one.
        /// </summary>
        public bool Partial { get; init; }

        /// <summary>
        /// A quest the reply ends at once, started if need be, with none of its rewards: siding with
        /// the bworks against Gobatchef in «Les Gobelins de la Manufacture».
        /// </summary>
        public int Forfeits { get; init; }

        /// <summary>Other items the reply hands over with <see cref="Gives"/>, one of each.</summary>
        public IReadOnlyList<int> AlsoGives { get; init; } = Array.Empty<int>();

        /// <summary>Additional item stacks with their own quantities.</summary>
        public IReadOnlyList<(int Item, int Count)> GiftStacks { get; init; } = Array.Empty<(int, int)>();

        /// <summary>Kamas the reply pays: the mulou's for the goblin of «Titi Gobelait le magobelin».</summary>
        public long GivesKamas { get; init; }

        /// <summary>
        /// An information message the reply prints in the chat as it is chosen («says»): the id of a
        /// type-0 row of the client's InfoMessagesDataRoot. The orbalantir of Incarnam's militia shows
        /// a vision when its three figures are turned in the wrong order (429-433, «Ultime
        /// réminiscence»), and nothing in a conversation said anything in the chat before.
        /// </summary>
        public int Says { get; init; }

        /// <summary>
        /// The client's document this reply opens as the window shuts («document»), or zero: Narber
        /// hands Tonam's parchment over to be read there and then («Lire le parchemin.», «Les coûts
        /// du sort»), and it stays in the library.
        /// </summary>
        public int Document { get; init; }

        /// <summary>
        /// Where the reply points the compass («compass»: x, y and the flag's type), or empty. Measured
        /// on the official server (packet capture, 2026-11-21): Noh Vomundo's «Agradecer as informações e ir
        /// embora.» (69204) and the travellers' Krosmoglob's «Apontar a bússola em direção à torre
        /// mesmo assim.» (21485), effect 509 «Posiciona a bússola» on the line, answer with the flag at
        /// [-3,10] and [-24,-22], type 4, and nothing else.
        /// </summary>
        public IReadOnlyList<int> Compass { get; init; } = Array.Empty<int>();

        /// <summary>
        /// Minutes the NPC refuses to talk after this reply, or zero: a wrong step at Gorco's
        /// cauldron in «A la leche caliente, batir de repente» has him sulk («Moâ bouder, na !»),
        /// and Dofus pour les noobs has to wait about ten minutes before talking to him again.
        /// While it lasts the NPC opens on its tree's <see cref="NpcDialogue.SulkLine"/>.
        /// </summary>
        public int Sulks { get; init; }

        /// <summary>
        /// Whether the NPC walks off instead of sulking in its place: Talok of «La vengeance du
        /// dernier empereur», answered wrong in his own language, «disparaît et il revient après 5 à
        /// 10 minutes» (Dofus pour les noobs). For that character only, for <see cref="Sulks"/> minutes.
        /// </summary>
        public bool WalksOff { get; init; }

        /// <summary>
        /// A condition on the character, in the client's criterion language, for the reply to be
        /// offered: «PS=1» a woman, «PE=14» who knows the crossed-arms attitude, «Pw>1499» with that
        /// many pods free -- the right answers to the guardian of the bridge of death, which are not
        /// the same for everybody. Empty for none.
        /// </summary>
        public string Criterion { get; init; } = "";

        /// <summary>
        /// Stagings (hpm) the reply plays: the guided tutorial's 901 and 102 on «Ver cómo se
        /// materializa un camino», the path to the next island (Managers.MapStagings).
        /// </summary>
        public IReadOnlyList<int> Stagings { get; init; } = Array.Empty<int>();

        /// <summary>
        /// Only offered to a character standing on one of these cells; empty for anywhere: the
        /// wabbit guardian lets through only whoever has come past his gate.
        /// </summary>
        public IReadOnlyList<int> Cells { get; init; } = Array.Empty<int>();

        /// <summary>True when the reply puts the player back where they came in from.</summary>
        /// <remarks>
        /// Separate from <see cref="TeleportsTo"/> because there is no map to write down: the
        /// destination is wherever this particular player was standing before they went in. In the
        /// capture Draconiros' "Leave the dream plane" answers with a jru to the Astrub inn, which
        /// is not a property of the dream at all - it is where that player had been.
        ///
        /// One sample, so this is an inference rather than a measurement: a fixed destination
        /// would fit the bytes just as well. It is the reading that makes the exit an exit for
        /// everybody instead of only for someone who happened to start in that inn.
        /// </remarks>
        public bool ReturnsHome { get; init; }

        /// <summary>
        /// The conquest role this reply takes, or zero: Hal Ylanza's «Quiero ser explorador.» hands
        /// over the role's certificate and goes on to his «¡Enhorabuena!».
        /// </summary>
        public int KothRole { get; init; }

        /// <summary>
        /// Where a <see cref="KothRole"/> reply leads when the role cannot be changed yet -- «Lo
        /// siento, aún no estás listo para cambiar de rol. Vuelve a verme dentro de unos minutos.»
        /// or where a trade or purchase leads when payment fails, or zero to end the conversation.
        /// </summary>
        public long RefusedNext { get; init; }

        /// <summary>
        /// The odds, in percent, that the reply goes on to its <see cref="Next"/> line, or zero for
        /// always: the Kama Baraka's «Introducir 421 kamas y dar a la palanca.» wins now and then
        /// and loses otherwise. Drawn once, when the next line is chosen.
        /// </summary>
        public int Chance { get; init; }

        /// <summary>Where a <see cref="Chance"/> reply leads when the draw is lost («otherwise»).</summary>
        public long OtherwiseNext { get; init; }

        /// <summary>
        /// The hand of the zolla's card game this reply plays, as stone, paper and scissors cards --
        /// five in all -- or empty: «Jugar con 2 cartas piedra.» then «Jugar con 2 cartas hoja y 1
        /// carta tijeras.». Kept for the next <see cref="Duel"/>.
        /// </summary>
        public IReadOnlyList<int> Hand { get; init; } = Array.Empty<int>();

        /// <summary>
        /// The reply turns the cards over («Volver las cartas.»): the NPC lays a hand of his own and
        /// the round is the character's, on to <see cref="Next"/>, or his, on to
        /// <see cref="OtherwiseNext"/>.
        /// </summary>
        public bool Duel { get; init; }

        /// <summary>
        /// The reply asks who has won the game («¿Quién ha ganado?»): with more rounds won than
        /// lost, on to <see cref="Next"/>; otherwise on to <see cref="OtherwiseNext"/>. The game is
        /// over then.
        /// </summary>
        public bool Verdict { get; init; }

        /// <summary>
        /// Items of which the reply hands over one by default («givesOneOf»): the Kama Baraka's
        /// prize, a zurcarák's ball, a Kerubim potion or a wabbit's paw.
        /// </summary>
        public IReadOnlyList<int> GivesOneOf { get; init; } = Array.Empty<int>();
        public IReadOnlyList<int> GiftWeights { get; init; } = Array.Empty<int>();
        /// <summary>For distinct quest markers, sample this many entries without replacement.</summary>
        public int GiftPicks { get; init; } = 1;

        public IEnumerable<int> DrawGifts(Random random)
        {
            if (GivesOneOf.Count == 0) yield break;
            if (GiftPicks == 1)
            {
                yield return DrawGift(random.Next(GiftRolls));
                yield break;
            }
            int[] pool = GivesOneOf.ToArray();
            random.Shuffle(pool);
            for (int i = 0; i < GiftPicks; i++) yield return pool[i];
        }

        public int GiftRolls => GiftWeights.Count == 0 ? GivesOneOf.Count : GiftWeights.Sum();

        public int DrawGift(int roll)
        {
            if (roll < 0 || roll >= GiftRolls) throw new ArgumentOutOfRangeException(nameof(roll));
            if (GiftWeights.Count == 0) return GivesOneOf[roll];
            for (int i = 0; i < GiftWeights.Count; i++)
            {
                if (roll < GiftWeights[i]) return GivesOneOf[i];
                roll -= GiftWeights[i];
            }
            throw new InvalidDataException("Invalid gift weights.");
        }

        /// <summary>Additional dialogue fields available to server extensions and preserved by the editor.</summary>
        public IReadOnlyDictionary<string, JsonElement> ExtensionFields { get; init; }
            = System.Collections.ObjectModel.ReadOnlyDictionary<string, JsonElement>.Empty;

        /// <summary>The item exchanged for an extension currency.</summary>
        public int Trades { get; init; }
        public int TradeCount { get; init; } = 1;

        /// <summary>
        /// An NPC of the map who comes in and opens his own conversation once this reply has
        /// closed the window, or zero. Master Darmas's «Sobresaltarte al ver aparecer a Ganymed»:
        /// kld, then jsn with Ganymed and his ioc and ios (the tutorial capture).
        /// </summary>
        public int ThenNpc { get; init; }

        /// <summary>
        /// The line <see cref="ThenNpc"/> opens on, instead of his own opening, or zero: the scene of
        /// «Cuisine raffinée», where Ramy comes out of hiding to plead with chef Tonego and the chef
        /// answers him, each taking the word where the other left it.
        /// </summary>
        public long ThenLine { get; init; }

        /// <summary>
        /// The conversation objective of <see cref="Quest"/> this reply does, or zero. «Matarratas»'
        /// capture: Grobid's «He neutralizado a la rata.» carries effect 30 with objective 9771,
        /// «go back and see Grobid», and the quest ends when it is chosen, not on hello. An
        /// objective a reply does is not done on opening the conversation.
        /// </summary>
        public int Completes { get; init; }

        /// <summary>
        /// The objective whose trail («within» in the quest bindings) this reply starts over, or zero:
        /// Ave Centura's new sheets of paper once the White Shadow's trail has gone cold, «It seems
        /// you took too long» (25043) in «L'allégorie de la taverne».
        /// </summary>
        public int Rearms { get; init; }

        /// <summary>
        /// An NPC who comes into the map once <see cref="Completes"/> is done, or zero: Al Etsop
        /// breaks off at «¿Qué pasa, Abel?» and Abel Hoz is there («Ça tombe à l'eau»). His own
        /// placement holds the criterion that keeps him there afterwards.
        /// </summary>
        public int ShowsNpc { get; init; }

        /// <summary>
        /// Others who come in with <see cref="ShowsNpc"/> («alsoShows»): the flying and the swift
        /// blades of «Cabeza de turco», drawn out together by Nibe Lula's diuretic.
        /// </summary>
        public IReadOnlyList<int> AlsoShows { get; init; } = Array.Empty<int>();

        /// <summary>
        /// Other NPCs of the map who go with the one spoken to as the window shuts («alsoLeaves»):
        /// the divinutrof dummy of «Cofrología», which was Riberico all along, gone when the
        /// sacurador is left alone. Their placements' criteria keep them gone afterwards.
        /// </summary>
        public IReadOnlyList<int> AlsoLeaves { get; init; } = Array.Empty<int>();

        /// <summary>
        /// NPC templates whose now-hidden placements leave immediately, before the next sentence
        /// (hidesNpcs). Their own visibility criteria must already be false. Unlike alsoLeaves,
        /// this does not wait for the conversation to close and removes every matching placement.
        /// </summary>
        public IReadOnlyList<int> HidesNpcs { get; init; } = Array.Empty<int>();

        /// <summary>
        /// More objectives of <see cref="Quest"/> this reply does, beside <see cref="Completes"/>:
        /// Vey Gana's «Darle los ingredientes.» hands over the four slobbers, four objectives.
        /// </summary>
        public IReadOnlyList<int> CompletesAll { get; init; } = Array.Empty<int>();

        /// <summary>
        /// An item the NPC hands over with this reply, or zero; when the reply also does an
        /// objective, only once it is done: Kotorra's jam for the five nettles.
        /// </summary>
        private int _gives;
        public int Gives { get => _gives; init => _gives = value; }

        public sealed record Ingredient(int Item, int Upgrade, int Count);
        public sealed record Trade(Ingredient[] Ingredients, int[] Rewards);
        internal Trade? AuthoredTrade { get; init; }
        public Trade? QualityTrade => AuthoredTrade;
        private IReadOnlyList<(int Item, int Count)> _tradeCosts = Array.Empty<(int, int)>();
        public IReadOnlyList<(int Item, int Count)> TradeCosts => _tradeCosts;

        // Resolve on a copy so two characters never share a payment or a grade.
        public DialogueChoice? ResolveTrade(Func<int, int> stock)
        {
            if (QualityTrade is not { } recipe) return this;
            var costs = new List<(int, int)>();
            int improved = 0;
            foreach (var ingredient in recipe.Ingredients)
            {
                if (ingredient.Upgrade > 0 && stock(ingredient.Upgrade) >= ingredient.Count)
                {
                    costs.Add((ingredient.Upgrade, ingredient.Count));
                    improved++;
                }
                else if (stock(ingredient.Item) >= ingredient.Count)
                    costs.Add((ingredient.Item, ingredient.Count));
                else return null;
            }
            var copy = (DialogueChoice)MemberwiseClone();
            copy._tradeCosts = costs;
            copy._gives = recipe.Rewards[improved];
            return copy;
        }

        /// <summary>How many of <see cref="Gives"/>.</summary>
        public int GivesCount { get; init; } = 1;

        /// <summary>
        /// The character's level the reply asks for, or zero: Archi's «Claro, cuenta conmigo.» from
        /// level 10, the level «Eso va a costar un huevo» asks (PL>9).
        /// </summary>
        public int MinLevel { get; init; }

        /// <summary>
        /// The level under which the reply is offered, or zero: «Aún no me noto con fuerzas para una
        /// misión así.», for whoever is not yet level 10.
        /// </summary>
        public int BelowLevel { get; init; }

        /// <summary>
        /// An item the reply hands to the NPC, or zero: offered only to whoever carries one, and
        /// taken when chosen -- «Darle una cerveza a Acidrik.».
        /// </summary>
        public int Takes { get; init; }

        /// <summary>
        /// How many of <see cref="Takes"/>, or of each of <see cref="TakesAll"/>: the meadow's
        /// mercenary asks for ten pieces of larva, the zolla of the old times keeps ten wooden cards
        /// of each kind.
        /// </summary>
        public int TakesCount { get; init; } = 1;

        /// <summary>Hand in every copy of a single item, including excess quest drops.</summary>
        public bool TakesStack { get; init; }

        public int HandInCount(int carried) => TakesStack ? carried : TakesCount;

        /// <summary>
        /// Items the reply hands to the NPC, one of each (or «takesCount»), all or none: Nibe Lula's five contaminated
        /// samples. Without <see cref="RefusedNext"/> it is offered only to whoever carries them all;
        /// with it, it is always offered and leads there when one is missing -- «Faltan una o más
        /// muestras. Tráemelas todas a la vez.».
        /// </summary>
        public IReadOnlyList<int> TakesAll { get; init; } = Array.Empty<int>();

        /// <summary>
        /// An item the character must carry, <see cref="HoldsCount"/> of them, for the reply to be
        /// offered, or zero. Nothing is taken: the objective the reply does hands them over --
        /// Cindy Cato's fifteen boxes of knick-knacks.
        /// </summary>
        public int Holds { get; init; }

        /// <summary>How many of <see cref="Holds"/>.</summary>
        public int HoldsCount { get; init; } = 1;

        /// <summary>Whether a character of that level is offered the reply.</summary>
        public bool ForLevel(int level) => (MinLevel == 0 || level >= MinLevel) && (BelowLevel == 0 || level < BelowLevel);

        /// <summary>Whether any reply of this tree does that objective.</summary>
        internal bool Does(int objectiveId)
            => objectiveId != 0 && (Completes == objectiveId || CompletesAll.Contains(objectiveId));

        /// <summary>Every objective this reply does: <see cref="Completes"/> and <see cref="CompletesAll"/>.</summary>
        public IEnumerable<int> Objectives()
        {
            if (Completes != 0) yield return Completes;
            foreach (int objective in CompletesAll) yield return objective;
        }

        public bool Ends => Next == 0;

        /// <summary>Whether this reply is offered to nobody in particular.</summary>
        public bool Always => Quest == 0;

        /// <summary>
        /// Whether something besides its quest decides who is offered it: a criterion, a level, an
        /// item to carry or hand over, a quest it starts or comes before, an interactive used.
        /// </summary>
        public bool Gated => Criterion.Length > 0 || MinLevel != 0 || BelowLevel != 0 || Holds != 0
                             || Takes != 0 || TakesAll.Count > 0 || StartsQuest != 0 || StartsQuestOneOf.Count > 0
                             || BeforeQuest != 0
                             || AfterElement != 0 || BeforeElement != 0 || MarksBelow.Count > 0 || MarksReached.Count > 0;

        public override string ToString()
        {
            string where = Ends ? "✕" : "→ " + Next;
            if (Quest == 0) return $"{Reply} {where}";
            return Step == 0
                ? $"{Reply} {where} (quest {Quest})"
                : $"{Reply} {where} (quest {Quest} step {Step})";
        }
    }

    /// <summary>One thing the NPC says, and what can be said back.</summary>
    public sealed class DialogueLine
    {
        internal JsonElement Raw { get; init; }
        public IReadOnlyDictionary<string, JsonElement> ExtensionFields { get; init; }
            = System.Collections.ObjectModel.ReadOnlyDictionary<string, JsonElement>.Empty;
        public long Message { get; init; }

        /// <summary>
        /// True when the line names the character -- «¡Has trabajado muy bien, #1!» -- and the
        /// name goes with it, as ios f3: Master Curro's 20681 in the tutorial capture.
        /// </summary>
        public bool NamesTheCharacter { get; init; }

        /// <summary>
        /// True when the line's #1 is the hours left until the daily quests come back
        /// («untilDaily»): the dopeul masters' «Todos mis dopeuls están cansados por ahora, vuelve
        /// dentro de #1 hora/s».
        /// </summary>
        public bool HoursToDailyReset { get; init; }

        public IReadOnlyList<DialogueChoice> Choices { get => _choices; init => _choices = value; }
        private IReadOnlyList<DialogueChoice> _choices = Array.Empty<DialogueChoice>();

        /// <summary>This same line with <paramref name="choices"/>, its own flags carried over.</summary>
        public DialogueLine WithChoices(IReadOnlyList<DialogueChoice> choices)
        {
            var copy = (DialogueLine)MemberwiseClone();
            copy._choices = choices;
            return copy;
        }

        public DialogueChoice? Choice(long reply)
        {
            foreach (var choice in Choices)
            {
                if (choice.Reply == reply) return choice;
            }

            return null;
        }

        /// <summary>
        /// The choice a reply stands for when the line offers it twice (DialogueChoice.Always): the
        /// first one this character is shown, else the first one.
        /// </summary>
        public DialogueChoice? Choice(long reply, Func<DialogueChoice, bool> shown)
        {
            DialogueChoice? first = null;
            foreach (var choice in Choices)
            {
                if (choice.Reply != reply) continue;
                if (shown(choice)) return choice;
                first ??= choice;
            }

            return first;
        }

        /// <summary>
        /// Whether one choice is offered to a character, his quests read through the callbacks:
        /// the filter of <see cref="RepliesFor"/>, one choice at a time.
        /// </summary>
        /// <remarks>
        /// The interactive is checked before anything else, because it holds the same for a reply
        /// that belongs to a quest and for one that starts it -- and the one that starts it is
        /// «Always» in the filter's eyes, so if this came later it would not be checked. Without
        /// <paramref name="objectiveDone"/>, a reply tied to an objective is not offered, which is
        /// the prudent side: better not to see it than to see it too early.
        /// </remarks>
        public static bool Shows(DialogueChoice choice, Func<int, bool> active, Func<int, bool> finished,
                                 Func<int, int, bool> onStep, Func<int, int, bool>? objectiveDone = null,
                                 Func<int, bool>? elementUsed = null)
            => BlockedBy(choice, active, finished, onStep, objectiveDone, elementUsed) == null;

        /// <summary>The first condition hiding this choice, or null when the quest filter lets it through.</summary>
        public static string? BlockedBy(DialogueChoice choice, Func<int, bool> active, Func<int, bool> finished,
                                        Func<int, int, bool> onStep, Func<int, int, bool>? objectiveDone = null,
                                        Func<int, bool>? elementUsed = null)
        {
            if (choice.AfterElement != 0
                && (elementUsed == null || !elementUsed(choice.AfterElement))) return $"afterElement {choice.AfterElement}";
            if (choice.BeforeElement != 0 && elementUsed != null && elementUsed(choice.BeforeElement)) return $"beforeElement {choice.BeforeElement}";

            if (choice.BeforeQuest != 0 && (active(choice.BeforeQuest) || finished(choice.BeforeQuest))) return $"beforeQuest {choice.BeforeQuest}";

            if (choice.Always) return null;

            if (choice.AfterQuest) return finished(choice.Quest) ? null : $"afterQuest {choice.Quest}";

            if (!active(choice.Quest)) return $"quest {choice.Quest} (not active)";
            if (choice.Step != 0 && !onStep(choice.Quest, choice.Step)) return $"quest {choice.Quest}, step {choice.Step}";
            if (choice.BeforeObjective != 0 && objectiveDone != null && objectiveDone(choice.Quest, choice.BeforeObjective))
                return $"beforeObjective {choice.BeforeObjective} (done)";
            // What it does is done: Erty's «Darle la flor» kept coming back after the flower was his.
            // One that does several stays while any of them is left: those it did in part before it took
            // them in their order still have the rest to hand over.
            if (objectiveDone != null && choice.Completes != 0 && objectiveDone(choice.Quest, choice.Completes)
                && !(choice.CompletesAll.Contains(choice.Completes) && choice.CompletesAll.Any(o => !objectiveDone(choice.Quest, o))))
                return $"completes {choice.Completes} (already done)";
            if (objectiveDone != null && choice.CompletesAll.Count > 0
                && choice.CompletesAll.All(o => objectiveDone(choice.Quest, o)))
                return $"completesAll {string.Join(",", choice.CompletesAll)} (already done)";
            if (choice.AfterObjective != 0
                && (objectiveDone == null || !objectiveDone(choice.Quest, choice.AfterObjective)))
                return $"afterObjective {choice.AfterObjective} (not done)";
            if (choice.AfterObjectives.Count > 0
                && (objectiveDone == null || choice.AfterObjectives.Any(o => !objectiveDone(choice.Quest, o))))
                return $"afterObjectives {string.Join(",", choice.AfterObjectives.Where(o => objectiveDone == null || !objectiveDone(choice.Quest, o)))} (not done)";

            return null;
        }

        public long[] Replies()
        {
            var replies = new long[Choices.Count];
            for (int i = 0; i < Choices.Count; i++) replies[i] = Choices[i].Reply;
            return replies;
        }

        /// <summary>
        /// The replies this particular character should be shown.
        /// </summary>
        /// <remarks>
        /// The whole point of <see cref="DialogueChoice.Quest"/>. A reply that belongs to a quest
        /// is not offered to somebody who has not started it, and one that belongs to a step is not
        /// offered before that step is the one in hand — which is what stops a conversation from
        /// showing every answer to every question at once.
        ///
        /// <paramref name="onStep"/> answers "is this quest on that step". It is a callback rather
        /// than the quest log itself so that this file goes on knowing nothing about the server.
        /// </remarks>
        public long[] RepliesFor(Func<int, bool> active, Func<int, bool> finished,
                                 Func<int, int, bool> onStep, Func<int, int, bool>? objectiveDone = null,
                                 Func<int, bool>? elementUsed = null)
        {
            var replies = new List<long>(Choices.Count);
            foreach (var choice in Choices)
            {
                // A reply a quest has its own way through comes first, and the rest of the world's
                // after it: only one of the two is offered (see Choice(reply, shown)).
                if (replies.Contains(choice.Reply)) continue;
                if (Shows(choice, active, finished, onStep, objectiveDone, elementUsed)) replies.Add(choice.Reply);
            }

            // One of each random group, the dice of the line.
            if (Choices.Any(c => c.RandomGroup != 0))
            {
                foreach (var group in Choices.Where(c => c.RandomGroup != 0 && replies.Contains(c.Reply))
                                             .GroupBy(c => c.RandomGroup).ToList())
                {
                    var members = group.ToList();
                    var kept = members[Random.Shared.Next(members.Count)];
                    foreach (var other in members)
                    {
                        if (other != kept) replies.Remove(other.Reply);
                    }
                }
            }

            return replies.ToArray();
        }

        public override string ToString() => $"message {Message}, {Choices.Count} replies";
    }

    /// <summary>
    /// A line an NPC opens with when the character stands somewhere particular in a quest: before
    /// it, on a step of it, after it, or with one of its objectives done -- and per class, when
    /// the line is the god of the character's class.
    /// </summary>
    /// <remarks>
    /// One opening per NPC was not enough for any NPC a quest goes through. The guided tutorial's
    /// Ganymed opens four ways in the capture of it -- 57134 to welcome, 57133 back from the first
    /// fight, 57132 after the second, 60411 once the level is up -- and what decided which was the
    /// character's quests, which is server knowledge. Read in order; the first that holds wins;
    /// none, and the NPC's <see cref="NpcDialogue.Opening"/>.
    /// </remarks>
    public sealed class DialogueOpening
    {
        internal JsonElement Raw { get; init; }
        public IReadOnlyDictionary<string, JsonElement> ExtensionFields { get; init; }
            = System.Collections.ObjectModel.ReadOnlyDictionary<string, JsonElement>.Empty;
        /// <summary>The line, for every class but those in <see cref="ByBreed"/>.</summary>
        public long Message { get; init; }

        /// <summary>The line for a class, by breed id: the Mysterious Voice presents each class's god.</summary>
        public IReadOnlyDictionary<int, long> ByBreed { get; init; } = new Dictionary<int, long>();

        /// <summary>Only while this quest is under way.</summary>
        public int Quest { get; init; }

        /// <summary>And on this step of it.</summary>
        public int Step { get; init; }

        /// <summary>And with this objective of it done.</summary>
        public int Objective { get; init; }

        /// <summary>And with this objective of it still to do: Curro welcomes before he is talked to.</summary>
        public int Pending { get; init; }

        /// <summary>Only to somebody who has neither started nor finished this quest.</summary>
        public int Before { get; init; }

        /// <summary>Only once this quest is finished.</summary>
        public int After { get; init; }

        /// <summary>
        /// Only to somebody who may start this quest now, its criterion met: the prince of Wey's
        /// «ya ewes suficientemente fuewte» for «Suite Woyale» (PL>49), his «vuélvete un poco más
        /// fuewte» for anyone else after «Le Pwince Monseigneuw».
        /// </summary>
        public int CanStart { get; init; }

        /// <summary>
        /// Only to somebody carrying this item: valet Doz's «Oh, ¡una librea! ¡Gracias!» once Pako
        /// Rábano has sewn it, his «no tengo librea adecuada» before.
        /// </summary>
        public int HoldsItem { get; init; }

        /// <summary>
        /// Only to a character who meets this criterion, in the client's language, or empty: the
        /// recruiting captains of Bonta and Brakmar greet a neutral after the duel with the way to
        /// the militia, and someone of either side otherwise.
        /// </summary>
        public string Criterion { get => _criterion; init => _criterion = value; }
        private string _criterion = "";

        /// <summary>Copy this opening, including its original and extension fields.</summary>
        public DialogueOpening Copy() => (DialogueOpening)MemberwiseClone();

        public DialogueOpening WithCriterion(string criterion)
        {
            var copy = (DialogueOpening)MemberwiseClone();
            copy._criterion = criterion;
            return copy;
        }

        /// <summary>
        /// Only to a character standing on one of these cells, or anywhere when empty: the wabbit
        /// guardian greets whoever has come past his gate, and turns away whoever talks to him
        /// from the other side.
        /// </summary>
        public IReadOnlyList<int> Cells { get; init; } = Array.Empty<int>();

        /// <summary>
        /// Only once the character has this element (or mark) among the used ones: the pandawa
        /// warrior's ghost of «Examen de paso» stops challenging whoever has beaten him and only
        /// wanders like a lost soul (its fight leaves the mark).
        /// </summary>
        public int AfterElement { get; init; }

        /// <summary>
        /// Lines of which it opens with one at random, or empty: the horned god's adepts of «El
        /// dragón de las llamas» have four greetings each, every one with its own reply to the same fight.
        /// </summary>
        public IReadOnlyList<long> OneOf { get; init; } = Array.Empty<long>();

        /// <summary>The line for a character of this class.</summary>
        public long MessageFor(int breed)
            => ByBreed.TryGetValue(breed, out long line) ? line
             : OneOf.Count > 0 ? OneOf[Random.Shared.Next(OneOf.Count)] : Message;

        /// <summary>Whether it holds for a character, his quests read through the callbacks.</summary>
        public bool Holds(Func<int, bool> active, Func<int, bool> finished, Func<int, int, bool> onStep,
                          Func<int, int, bool> objectiveDone, Func<int, bool>? canStart = null,
                          Func<int, bool>? carries = null, Func<string, bool>? meets = null, int cell = -1,
                          Func<int, bool>? used = null)
        {
            if (Cells.Count > 0 && !Cells.Contains(cell)) return false;
            if (AfterElement != 0 && (used == null || !used(AfterElement))) return false;
            if (Criterion.Length > 0 && (meets == null || !meets(Criterion))) return false;
            if (CanStart != 0 && (canStart == null || !canStart(CanStart))) return false;
            if (HoldsItem != 0 && (carries == null || !carries(HoldsItem))) return false;
            if (Before != 0 && (active(Before) || finished(Before))) return false;
            if (After != 0 && !finished(After)) return false;
            if (Quest != 0 && !active(Quest)) return false;
            if (Step != 0 && !onStep(Quest, Step)) return false;
            if (Objective != 0 && !objectiveDone(Quest, Objective)) return false;
            if (Pending != 0 && objectiveDone(Quest, Pending)) return false;
            return true;
        }
    }

    /// <summary>
    /// A line the NPC says without being clicked, the moment a step of a quest is done -- the
    /// tutorial's voice presenting the class's god as soon as the first steps are taken (the
    /// capture's idz 3226 is followed by the ioc and the ios, with no iov between).
    /// </summary>
    public sealed class DialoguePush
    {
        /// <summary>The step whose end opens it.</summary>
        public int AfterStep { get; init; }

        /// <summary>The line it opens on, per class as an opening can be.</summary>
        public DialogueOpening Line { get; init; } = new DialogueOpening();

        /// <summary>
        /// Stagings (hpm) played before the line and after it: the tutorial's 912 and 302 around
        /// the voice's presenting the god's statue.
        /// </summary>
        public IReadOnlyList<int> StagingsBefore { get; init; } = Array.Empty<int>();
        public IReadOnlyList<int> Stagings { get; init; } = Array.Empty<int>();
    }

    /// <summary>A whole conversation with one NPC.</summary>
    public sealed class NpcDialogue
    {
        internal JsonElement Raw { get; init; }
        public IReadOnlyDictionary<string, JsonElement> ExtensionFields { get; init; }
            = System.Collections.ObjectModel.ReadOnlyDictionary<string, JsonElement>.Empty;
        /// <summary>The lines it opens with by quest, in order. See <see cref="DialogueOpening"/>.</summary>
        public IReadOnlyList<DialogueOpening> Openings { get => _openings; init => _openings = value; }
        private IReadOnlyList<DialogueOpening> _openings = Array.Empty<DialogueOpening>();

        /// <summary>The lines it opens on by itself when a step ends. See <see cref="DialoguePush"/>.</summary>
        public IReadOnlyList<DialoguePush> Pushes { get; init; } = Array.Empty<DialoguePush>();

        /// <summary>
        /// The line it says, with nothing to answer, while it sulks after a reply that
        /// <see cref="DialogueChoice.Sulks"/>: Gorco's «¡Yo no hablar a ti!». Zero when it never sulks.
        /// </summary>
        public long SulkLine { get; init; }

        /// <summary>
        /// The line it opens with for this character: the first opening that holds, or else
        /// <see cref="First"/>. A line it opens on that is not one of its lines comes back bare,
        /// with no replies -- the client draws its Leave.
        /// </summary>
        public DialogueLine? OpeningFor(int breed, Func<int, bool> active, Func<int, bool> finished,
                                        Func<int, int, bool> onStep, Func<int, int, bool> objectiveDone,
                                        Func<int, bool>? canStart = null, Func<int, bool>? carries = null,
                                        Func<string, bool>? meets = null, int cell = -1,
                                        Func<int, bool>? used = null)
            => OpeningsThatHold(breed, active, finished, onStep, objectiveDone, canStart, carries, meets, cell, used)
                .Select(one => one.Line).FirstOrDefault() ?? First();

        /// <summary>Every opening that holds for this character, the one he is greeted with first.</summary>
        public IEnumerable<(DialogueOpening Opening, DialogueLine Line)> OpeningsThatHold(int breed, Func<int, bool> active, Func<int, bool> finished,
                                        Func<int, int, bool> onStep, Func<int, int, bool> objectiveDone,
                                        Func<int, bool>? canStart = null, Func<int, bool>? carries = null,
                                        Func<string, bool>? meets = null, int cell = -1,
                                        Func<int, bool>? used = null)
        {
            foreach (var opening in Openings)
            {
                if (!opening.Holds(active, finished, onStep, objectiveDone, canStart, carries, meets, cell, used)) continue;
                long message = opening.MessageFor(breed);
                if (message == 0) continue;
                yield return (opening, Line(message) ?? new DialogueLine { Message = message });
            }
        }

        public int NpcId { get; init; }

        /// <summary>Which map this is for. Zero means wherever the NPC stands.</summary>
        public long MapId { get => _mapId; init => _mapId = value; }
        private long _mapId;

        /// <summary>The line it opens with. Zero falls back to the template's.</summary>
        public long Opening { get => _opening; init => _opening = value; }
        private long _opening;

        public IReadOnlyList<DialogueLine> Lines { get => _lines; init => _lines = value; }
        private IReadOnlyList<DialogueLine> _lines = Array.Empty<DialogueLine>();

        /// <summary>Why the tree is as it is («why»): the guide, capture or text it follows. Read by people only.</summary>
        public string Why { get; init; } = "";

        /// <summary>Written by hand («_byHand»), for the tools that write trees to leave alone. Read by people and tools only.</summary>
        public bool ByHand { get; init; }

        /// <summary>Where the tree was taken from («_source»). Read by people only.</summary>
        public string SourceNote { get; init; } = "";

        /// <summary>
        /// This same tree opening on <paramref name="opening"/> with <paramref name="lines"/>: its
        /// map, quest openings, pushes and notes carried over.
        /// </summary>
        public NpcDialogue WithLines(long opening, IReadOnlyList<DialogueLine> lines)
        {
            var copy = (NpcDialogue)MemberwiseClone();
            copy._opening = opening;
            copy._lines = lines;
            return copy;
        }

        /// <summary>This same tree for another map.</summary>
        public NpcDialogue WithMap(long mapId)
        {
            var copy = (NpcDialogue)MemberwiseClone();
            copy._mapId = mapId;
            return copy;
        }

        public NpcDialogue WithOpenings(IReadOnlyList<DialogueOpening> openings)
        {
            var copy = (NpcDialogue)MemberwiseClone();
            copy._openings = openings;
            return copy;
        }

        /// <summary>Whether a reply of this tree does that objective (<see cref="DialogueChoice.Completes"/>).</summary>
        public bool HasReplyFor(int objectiveId)
        {
            // Asked of every NPC of a subarea for every objective under way. Kept with the lines it was read
            // from: a copy with others (WithLines) works out its own.
            var known = _does;
            if (known == null || !ReferenceEquals(known.Lines, _lines))
                _does = known = new(_lines, _lines.SelectMany(line => line.Choices).SelectMany(choice => choice.Objectives()).ToHashSet());
            return known.Objectives.Contains(objectiveId);
        }

        private sealed record WhatItDoes(IReadOnlyList<DialogueLine> Lines, HashSet<int> Objectives);
        private WhatItDoes? _does;

        /// <summary>Whether a line of this tree offers that reply.</summary>
        public bool Offers(long reply)
        {
            foreach (var line in Lines)
            {
                foreach (var choice in line.Choices)
                {
                    if (choice.Reply == reply) return true;
                }
            }
            return false;
        }

        /// <summary>Whether a reply of this tree opens a dungeon door in its own words (<see cref="DialogueChoice.Door"/>).</summary>
        public bool OpensADoor => Lines.Any(line => line.Choices.Any(choice => choice.Door.Length > 0));

        public NpcDialogueKey Key => new NpcDialogueKey(NpcId, MapId);

        public DialogueLine? Line(long message)
        {
            foreach (var line in Lines)
            {
                if (line.Message == message) return line;
            }

            return null;
        }

        /// <summary>The line it starts on, whether or not <see cref="Opening"/> was filled in.</summary>
        public DialogueLine? First()
            => Opening != 0 ? Line(Opening) : (Lines.Count > 0 ? Lines[0] : null);

        public override string ToString()
            => MapId == 0 ? $"npc {NpcId}" : $"npc {NpcId} on map {MapId}";
    }

    /// <summary>
    /// Which conversation this is: one NPC, on one map, or on any of them.
    /// </summary>
    /// <remarks>
    /// The map is in the key because the opening line is per map: the same character standing in
    /// two places has no reason to say the same thing, and the real game does not make it. A
    /// dialogue written with map 0 is the one used wherever nothing more specific was written,
    /// which is what most NPCs will ever need.
    /// </remarks>
    public readonly struct NpcDialogueKey : IEquatable<NpcDialogueKey>
    {
        /// <summary>Map 0: this conversation goes wherever the NPC does.</summary>
        public const long AnyMap = 0;

        public NpcDialogueKey(int npcId, long mapId)
        {
            NpcId = npcId;
            MapId = mapId;
        }

        public int NpcId { get; }

        public long MapId { get; }

        public bool IsForEveryMap => MapId == AnyMap;

        public bool Equals(NpcDialogueKey other) => NpcId == other.NpcId && MapId == other.MapId;
        public override bool Equals(object? obj) => obj is NpcDialogueKey other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(NpcId, MapId);
        public override string ToString() => MapId == 0 ? NpcId.ToString() : $"{NpcId}@{MapId}";
    }

    /// <summary>
    /// Which reply leads to which line: the one thing about an NPC the client has never held.
    /// </summary>
    /// <remarks>
    /// This is the clearest case in the whole project for why the authored layer exists. The client
    /// ships every line an NPC can say and every reply it can be given — 6,467 NPCs' worth — and
    /// <b>nowhere does it say which goes with which</b>. That pairing has always lived on Ankama's
    /// server, so it cannot be extracted, measured or inferred. It has to be decided.
    ///
    /// What it costs not to have it is visible in the game: Snori Nairb has three lines and
    /// thirty-nine replies, and without a tree all thirty-nine are offered at once, under the first
    /// line, in the order the client happened to list them.
    ///
    /// So there is exactly one layer here and it is the authored one. There is no measured layer to
    /// merge underneath, because there is nothing to measure — and that is worth saying out loud
    /// rather than leaving as an empty slot somebody fills in later with a guess.
    /// </remarks>
    public static class NpcDialogueContent
    {
        /// <summary>The authored file, relative to the content root.</summary>
        public const string AuthoredFile = "npcs/dialogues.json";

        /// <summary>A multi-item draw uses an unweighted pool without duplicate IDs.</summary>
        private static int ReadGiftPicks(JsonElement choice)
        {
            if (!choice.TryGetProperty("giftPicks", out var count)) return 1;
            var pool = Numbers(choice, "givesOneOf").ToArray();
            if (!count.TryGetInt32(out int picks) || picks < 1 || picks > pool.Length
                || picks > 1 && (pool.Any(i => i <= 0) || pool.Distinct().Count() != pool.Length
                    || choice.TryGetProperty("giftWeights", out _)))
                throw new InvalidDataException("giftPicks requires enough distinct, positive, unweighted gifts.");
            return picks;
        }

        /// <summary>A list of numbers on a JSON entry, or an empty one.</summary>
        private static int[] ReadGiftWeights(JsonElement choice)
        {
            if (!choice.TryGetProperty("giftWeights", out var weights)) return Array.Empty<int>();
            var result = weights.EnumerateArray().Select(w => w.GetInt32()).ToArray();
            if (result.Length == 0 || result.Length != Numbers(choice, "givesOneOf").Count ||
                result.Any(w => w < 1) || result.Sum(w => (long)w) > int.MaxValue)
                throw new InvalidDataException("Each possible gift requires a positive weight.");
            return result;
        }

        private static IReadOnlyList<long> Numbers(JsonElement element, string name)
        {
            if (!element.TryGetProperty(name, out var list) || list.ValueKind != JsonValueKind.Array)
                return Array.Empty<long>();

            var salen = new List<long>();
            foreach (var item in list.EnumerateArray())
            {
                // TryGetInt64 throws on anything that is not a number, so the kind is asked first.
                if (item.ValueKind == JsonValueKind.Number && item.TryGetInt64(out long valor)) salen.Add(valor);
                else if (item.ValueKind == JsonValueKind.Array && item.GetArrayLength() > 0
                         && item[0].ValueKind == JsonValueKind.Number && item[0].TryGetInt64(out long effect))
                    salen.Add(effect);
            }
            return salen;
        }

        /// <summary>
        /// The arguments of each entry of "params", by position: an entry written as an array,
        /// [34, 2511], is the effect and then what it carries; a bare number carries nothing.
        /// Empty when no entry carries anything, which is nearly always.
        /// </summary>
        private static IReadOnlyList<IReadOnlyList<long>> ParameterArguments(JsonElement element)
        {
            if (!element.TryGetProperty("params", out var list) || list.ValueKind != JsonValueKind.Array)
                return Array.Empty<IReadOnlyList<long>>();

            var args = new List<IReadOnlyList<long>>();
            bool any = false;
            foreach (var item in list.EnumerateArray())
            {
                var these = new List<long>();
                if (item.ValueKind == JsonValueKind.Array)
                {
                    bool first = true;
                    foreach (var part in item.EnumerateArray())
                    {
                        if (first) { first = false; continue; }
                        if (part.ValueKind == JsonValueKind.Number && part.TryGetInt64(out long value)) these.Add(value);
                    }
                }
                if (these.Count > 0) any = true;
                args.Add(these);
            }
            return any ? args : Array.Empty<IReadOnlyList<long>>();
        }

        /// <summary>An opening, or a push's line: the message, per class, and the quest state it holds in.</summary>
        private static DialogueOpening ReadOpening(JsonElement entry, bool push = false)
        {
            var byBreed = new Dictionary<int, long>();
            if (entry.TryGetProperty("byBreed", out var breeds) && breeds.ValueKind == JsonValueKind.Object)
            {
                foreach (var breed in breeds.EnumerateObject())
                {
                    if (int.TryParse(breed.Name, out int id) && breed.Value.ValueKind == JsonValueKind.Number
                        && breed.Value.TryGetInt64(out long line))
                        byBreed[id] = line;
                }
            }

            return new DialogueOpening
            {
                Raw = entry,
                ExtensionFields = ReadExtensions(entry, push ? KnownPushFields : KnownOpeningFields),
                Message = Number(entry, "message"),
                ByBreed = byBreed,
                Quest = (int)Number(entry, "quest"),
                Step = (int)Number(entry, "step"),
                Objective = (int)Number(entry, "objective"),
                Pending = (int)Number(entry, "pending"),
                Before = (int)Number(entry, "before"),
                After = (int)Number(entry, "after"),
                CanStart = (int)Number(entry, "canStart"),
                HoldsItem = (int)Number(entry, "holds"),
                Criterion = entry.TryGetProperty("criterion", out var criterion) && criterion.ValueKind == JsonValueKind.String
                            ? criterion.GetString() ?? "" : "",
                Cells = Numbers(entry, "cells").Select(o => (int)o).ToArray(),
                AfterElement = (int)Number(entry, "afterElement"),
                OneOf = Numbers(entry, "oneOf"),
            };
        }

        private static DialogueOpening[] ReadOpenings(JsonElement entry)
        {
            if (!entry.TryGetProperty("openings", out var list) || list.ValueKind != JsonValueKind.Array)
                return Array.Empty<DialogueOpening>();
            var read = new List<DialogueOpening>();
            foreach (var item in list.EnumerateArray()) read.Add(ReadOpening(item));
            return read.ToArray();
        }

        private static DialoguePush[] ReadPushes(JsonElement entry)
        {
            if (!entry.TryGetProperty("pushes", out var list) || list.ValueKind != JsonValueKind.Array)
                return Array.Empty<DialoguePush>();
            var read = new List<DialoguePush>();
            foreach (var item in list.EnumerateArray())
            {
                int step = (int)Number(item, "afterStep");
                if (step == 0) continue;
                read.Add(new DialoguePush
                {
                    AfterStep = step,
                    Line = ReadOpening(item, push: true),
                    StagingsBefore = Numbers(item, "stagingsBefore").Select(o => (int)o).ToArray(),
                    Stagings = Numbers(item, "stagings").Select(o => (int)o).ToArray(),
                });
            }
            return read.ToArray();
        }

        private static void WriteOpening(Utf8JsonWriter writer, DialogueOpening opening, int afterStep = 0,
                                         IReadOnlyList<int>? stagingsBefore = null, IReadOnlyList<int>? stagings = null)
        {
            writer.WriteStartObject();
            if (afterStep != 0) writer.WriteNumber("afterStep", afterStep);
            if (opening.Message != 0) writer.WriteNumber("message", opening.Message);
            if (opening.Before != 0) writer.WriteNumber("before", opening.Before);
            if (opening.Quest != 0) writer.WriteNumber("quest", opening.Quest);
            if (opening.Step != 0) writer.WriteNumber("step", opening.Step);
            if (opening.Objective != 0) writer.WriteNumber("objective", opening.Objective);
            if (opening.Pending != 0) writer.WriteNumber("pending", opening.Pending);
            if (opening.After != 0) writer.WriteNumber("after", opening.After);
            if (opening.CanStart != 0) writer.WriteNumber("canStart", opening.CanStart);
            if (opening.HoldsItem != 0) writer.WriteNumber("holds", opening.HoldsItem);
            if (opening.Criterion.Length > 0) writer.WriteString("criterion", opening.Criterion);
            WriteIds(writer, "cells", opening.Cells);
            if (opening.AfterElement != 0) writer.WriteNumber("afterElement", opening.AfterElement);
            if (opening.OneOf.Count > 0)
            {
                writer.WriteStartArray("oneOf");
                foreach (long line in opening.OneOf) writer.WriteNumberValue(line);
                writer.WriteEndArray();
            }
            if (opening.ByBreed.Count > 0)
            {
                writer.WriteStartObject("byBreed");
                var breeds = new List<int>(opening.ByBreed.Keys);
                breeds.Sort();
                foreach (int breed in breeds) writer.WriteNumber(breed.ToString(), opening.ByBreed[breed]);
                writer.WriteEndObject();
            }
            WriteIds(writer, "stagingsBefore", stagingsBefore);
            WriteIds(writer, "stagings", stagings);
            WriteExtensions(writer, opening.ExtensionFields, afterStep != 0 ? KnownPushFields : KnownOpeningFields);
            writer.WriteEndObject();
        }

        private static void WriteIds(Utf8JsonWriter writer, string name, IReadOnlyList<int>? ids)
        {
            if (ids == null || ids.Count == 0) return;
            writer.WriteStartArray(name);
            foreach (int id in ids) writer.WriteNumberValue(id);
            writer.WriteEndArray();
        }

        public static ContentStore<NpcDialogueKey, NpcDialogue> Load(string? authoredPath,
                                                                     Action<string>? report = null)
        {
            var store = new ContentStore<NpcDialogueKey, NpcDialogue>();
            if (string.IsNullOrEmpty(authoredPath) || !File.Exists(authoredPath)) return store;

            try
            {
                using var doc = ReadAuthoredFile(authoredPath);
                ReadDocument(doc.RootElement, store, authoredPath, report);
            }
            catch (Exception ex)
            {
                report?.Invoke($"[Content] {Path.GetFileName(authoredPath)} is unreadable: {ex.Message}");
            }

            return store;
        }

        private static JsonDocument ReadAuthoredFile(string path)
        {
            // Avoid transcoding the entire catalogue to UTF-16 and back. Keep the text
            // reader's BOM detection and replacement behavior for other encodings.
            byte[] bytes = File.ReadAllBytes(path);
            if (System.Text.Unicode.Utf8.IsValid(bytes))
                return JsonDocument.Parse(ContentJsonFormatting.WithoutBom(bytes));

            using var reader = new StreamReader(new MemoryStream(bytes));
            return JsonDocument.Parse(reader.ReadToEnd());
        }

        /// <summary>Reads one exact JSON image, rejecting data the editor cannot safely round-trip.</summary>
        public static ContentStore<NpcDialogueKey, NpcDialogue> LoadStrict(byte[] json, string source)
        {
            using var doc = JsonDocument.Parse(ContentJsonFormatting.WithoutBom(json));
            ValidateDocument(doc.RootElement);
            var store = new ContentStore<NpcDialogueKey, NpcDialogue>();
            ReadDocument(doc.RootElement, store, source, null);
            return store;
        }

        private static void ReadDocument(JsonElement root, ContentStore<NpcDialogueKey, NpcDialogue> store,
                                         string source, Action<string>? report)
        {
            var from = Origin.Authored(Path.GetFileName(source));
            if (!root.TryGetProperty("dialogues", out var list)) return;
            foreach (var item in list.EnumerateArray())
            {
                int npcId = (int)Number(item, "npc");
                if (npcId == 0) continue;
                long mapId = Number(item, "map");
                var key = new NpcDialogueKey(npcId, mapId);
                if (item.TryGetProperty("remove", out var gone) && gone.ValueKind == JsonValueKind.True)
                {
                    store.Erase(key, from);
                    continue;
                }
                // Own one tree after the source document is disposed. Its openings, lines,
                // choices and extension values can all keep views into that same copy.
                var entry = item.Clone();
                store.Put(key, new NpcDialogue
                {
                    Raw = entry,
                    NpcId = npcId,
                    ExtensionFields = ReadExtensions(entry, KnownTreeFields),
                    MapId = mapId,
                    Opening = Number(entry, "opening"),
                    Openings = ReadOpenings(entry),
                    Pushes = ReadPushes(entry),
                    SulkLine = Number(entry, "sulkLine"),
                    Lines = ReadLines(entry, report, npcId),
                    Why = Text(entry, "why"),
                    ByHand = entry.TryGetProperty("_byHand", out var byHand) && byHand.ValueKind == JsonValueKind.True,
                    SourceNote = Text(entry, "_source"),
                }, from);
            }
        }

        private static void ValidateDocument(JsonElement root)
        {
            ValidateUniqueProperties(root);
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("dialogues", out var trees)
                || trees.ValueKind != JsonValueKind.Array)
                throw new JsonException("Expected a dialogues array.");

            var keys = new HashSet<NpcDialogueKey>();
            foreach (var tree in trees.EnumerateArray())
            {
                if (tree.ValueKind != JsonValueKind.Object || !tree.TryGetProperty("npc", out var npc)
                    || npc.ValueKind != JsonValueKind.Number || !npc.TryGetInt32(out int npcId) || npcId <= 0)
                    throw new JsonException("Invalid dialogue NPC.");
                if (tree.TryGetProperty("map", out var map)
                    && (map.ValueKind != JsonValueKind.Number || !map.TryGetInt64(out _)))
                    throw new JsonException("Invalid dialogue map.");
                var key = new NpcDialogueKey(npcId, Number(tree, "map"));
                if (!keys.Add(key)) throw new JsonException($"Duplicate dialogue {key}.");
                if (tree.TryGetProperty("remove", out _))
                    throw new JsonException($"Unsupported dialogue removal {key}.");
                ValidateFields(tree, KnownTreeFields, TreeArrays, TreeStrings, TreeBooleans, TreeNullable);
                if (tree.TryGetProperty("openings", out var openings))
                    foreach (var opening in openings.EnumerateArray()) ValidateOpening(opening, false);
                if (tree.TryGetProperty("pushes", out var pushes))
                    foreach (var push in pushes.EnumerateArray()) ValidateOpening(push, true);
                if (!tree.TryGetProperty("lines", out var lines) || lines.ValueKind != JsonValueKind.Array)
                    throw new JsonException($"Missing dialogue lines for {key}.");
                var messages = new HashSet<long>();
                foreach (var line in lines.EnumerateArray())
                {
                    if (line.ValueKind != JsonValueKind.Object || Number(line, "message") <= 0
                        || !messages.Add(Number(line, "message")))
                        throw new JsonException($"Invalid or duplicate dialogue line in {key}.");
                    ValidateFields(line, KnownLineFields, LineArrays, EmptyFields, LineBooleans, EmptyFields);
                    if (!line.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array)
                        throw new JsonException($"Missing choices in {key}.");
                    foreach (var choice in choices.EnumerateArray())
                    {
                        if (choice.ValueKind != JsonValueKind.Object || Number(choice, "reply") <= 0)
                            throw new JsonException($"Invalid reply in {key}.");
                        try
                        {
                            ValidateFields(choice, KnownChoiceFields, ChoiceArrays, ChoiceStrings, ChoiceBooleans, ChoiceNullable);
                            ValidateCounts(choice);
                        }

                        catch (JsonException ex)
                        {
                            throw new JsonException($"Dialogue {key}, line {Number(line, "message")}, reply {Number(choice, "reply")}: {ex.Message}", ex);
                        }
                    }
                }
            }
        }

        private static void ValidateCounts(JsonElement choice)
        {
            if (choice.TryGetProperty("takesStack", out var stack) && stack.ValueKind == JsonValueKind.True
                && (Number(choice, "takes") <= 0 || choice.TryGetProperty("takesCount", out _)
                    || choice.TryGetProperty("takesAll", out _)))
                throw new JsonException("takesStack requires one item in takes and no fixed count.");
            foreach (var name in new[] { "buyCount", "tradeCount", "givesCount", "holdsCount", "takesCount" })
            {
                if (!choice.TryGetProperty(name, out _)) continue;
                long count = Number(choice, name);
                if (count < 1) throw new JsonException($"Invalid {name}.");
                if (count == 1) continue;
                bool hasItem = name switch
                {
                    "buyCount" => Number(choice, "buyItem") != 0,
                    "tradeCount" => Number(choice, "trade") != 0,
                    "givesCount" => Number(choice, "gives") != 0,
                    "holdsCount" => Number(choice, "holds") != 0,
                    _ => Number(choice, "takes") != 0
                        || (choice.TryGetProperty("takesAll", out var items) && items.GetArrayLength() > 0),
                };
                if (!hasItem) throw new JsonException($"{name} has no associated item.");
            }
        }

        private static void ValidateOpening(JsonElement entry, bool push)
        {
            if (entry.ValueKind != JsonValueKind.Object || (push && Number(entry, "afterStep") <= 0))
                throw new JsonException("Invalid dialogue opening or push.");
            ValidateFields(entry, push ? KnownPushFields : KnownOpeningFields, OpeningArrays, OpeningStrings, EmptyFields, EmptyFields);
            if (entry.TryGetProperty("byBreed", out var breeds))
            {
                if (breeds.ValueKind != JsonValueKind.Object) throw new JsonException("Invalid byBreed.");
                foreach (var breed in breeds.EnumerateObject())
                    if (!int.TryParse(breed.Name, out _) || breed.Value.ValueKind != JsonValueKind.Number
                        || !breed.Value.TryGetInt64(out _)) throw new JsonException("Invalid byBreed entry.");
            }
        }

        private static void ValidateUniqueProperties(JsonElement element)
        {
            if (element.ValueKind == JsonValueKind.Array)
            {
                foreach (var child in element.EnumerateArray()) ValidateUniqueProperties(child);
            }
            else if (element.ValueKind == JsonValueKind.Object)
            {
                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (var property in element.EnumerateObject())
                {
                    if (!names.Add(property.Name)) throw new JsonException($"Duplicate property {property.Name}.");
                    ValidateUniqueProperties(property.Value);
                }
            }
        }

        private static void ValidateFields(JsonElement entry, HashSet<string> known, HashSet<string> arrays,
                                           HashSet<string> strings, HashSet<string> booleans, HashSet<string> nullable)
        {
            foreach (var field in entry.EnumerateObject())
            {
                if (!known.Contains(field.Name) || field.Name == "byBreed") continue;
                var value = field.Value;
                if (nullable.Contains(field.Name) && value.ValueKind == JsonValueKind.Null) continue;
                if (field.Name == "qualityTrade")
                {
                    ReadQualityTrade(entry);
                    continue;
                }
                if (arrays.Contains(field.Name))
                {
                    if (value.ValueKind != JsonValueKind.Array) throw new JsonException($"Invalid {field.Name}.");
                    if (field.Name is "lines" or "choices" or "openings" or "pushes") continue;
                    foreach (var item in value.EnumerateArray())
                    {
                        if (field.Name == "giftStacks")
                        {
                            if (item.ValueKind != JsonValueKind.Object
                                || !item.TryGetProperty("item", out var giftItem) || giftItem.ValueKind != JsonValueKind.Number
                                || !giftItem.TryGetInt32(out int giftId) || giftId <= 0
                                || !item.TryGetProperty("count", out var giftCount) || giftCount.ValueKind != JsonValueKind.Number
                                || !giftCount.TryGetInt32(out int quantity) || quantity <= 0)
                                throw new JsonException("Invalid giftStacks entry.");
                        }
                        else if (field.Name == "params" && item.ValueKind == JsonValueKind.Array)
                        {
                            if (item.GetArrayLength() == 0) throw new JsonException("Empty params entry.");
                            foreach (var part in item.EnumerateArray())
                                if (part.ValueKind != JsonValueKind.Number || !part.TryGetInt64(out _))
                                    throw new JsonException("Invalid params entry.");
                        }
                        else if (item.ValueKind != JsonValueKind.Number
                                 || (field.Name == "params" ? !item.TryGetInt64(out _) : !item.TryGetInt32(out _)))
                            throw new JsonException($"Invalid {field.Name} entry.");
                    }
                }
                else if (strings.Contains(field.Name))
                {
                    if (value.ValueKind != JsonValueKind.String) throw new JsonException($"Invalid {field.Name}.");
                }
                else if (booleans.Contains(field.Name))
                {
                    if (field.Name == "afterQuest" && value.ValueKind == JsonValueKind.Number) continue;
                    if (value.ValueKind != JsonValueKind.True && value.ValueKind != JsonValueKind.False)
                        throw new JsonException($"Invalid {field.Name}.");
                }
                else if (value.ValueKind != JsonValueKind.Number
                         || (LongFields.Contains(field.Name) ? !value.TryGetInt64(out _) : !value.TryGetInt32(out _)))
                    throw new JsonException($"Invalid {field.Name}.");
            }
        }

        // Most replies only navigate or advance a quest. Avoid looking up every possible
        // effect on those. Explicit nulls and any other fields need the full reader below.
        private static DialogueChoice? ReadBranch(JsonElement choice, long reply)
        {
            foreach (var field in choice.EnumerateObject())
                if (field.Value.ValueKind == JsonValueKind.Null ||
                    field.Name is not ("reply" or "next" or "quest" or "criterion" or "afterObjective"
                        or "beforeObjective" or "completes" or "params" or "startsQuest" or "beforeQuest"))
                    return null;

            return new DialogueChoice
            {
                Raw = choice,
                Reply = reply,
                Next = Number(choice, "next"),
                Quest = (int)Number(choice, "quest"),
                Criterion = Text(choice, "criterion"),
                AfterObjective = (int)Number(choice, "afterObjective"),
                BeforeObjective = (int)Number(choice, "beforeObjective"),
                Completes = (int)Number(choice, "completes"),
                Parameters = Numbers(choice, "params"),
                ParameterArgs = ParameterArguments(choice),
                StartsQuest = (int)Number(choice, "startsQuest"),
                BeforeQuest = (int)Number(choice, "beforeQuest"),
            };
        }

        private static DialogueLine[] ReadLines(JsonElement entry, Action<string>? report, int npcId)
        {
            if (!entry.TryGetProperty("lines", out var lines) || lines.ValueKind != JsonValueKind.Array)
            {
                return Array.Empty<DialogueLine>();
            }

            var read = new List<DialogueLine>(lines.GetArrayLength());
            foreach (var line in lines.EnumerateArray())
            {
                long message = Number(line, "message");
                if (message == 0)
                {
                    report?.Invoke($"[Content] npc {npcId} has a dialogue line with no message; skipped.");
                    continue;
                }

                var choices = new List<DialogueChoice>();
                if (line.TryGetProperty("choices", out var list) && list.ValueKind == JsonValueKind.Array)
                {
                    choices.EnsureCapacity(list.GetArrayLength());
                    foreach (var choice in list.EnumerateArray())
                    {
                        long reply = Number(choice, "reply");
                        if (reply == 0) continue;
                        choices.Add(ReadBranch(choice, reply) ?? new DialogueChoice
                        {
                            Raw = choice,
                            Reply = reply,
                            Next = Number(choice, "next"),
                            Quest = (int)Number(choice, "quest"),
                            Step = (int)Number(choice, "step"),
                            StartsQuest = (int)Number(choice, "startsQuest"),
                            StartsQuestOneOf = Numbers(choice, "startsQuestOneOf").Select(o => (int)o).ToArray(),
                            AlsoStartsQuests = Numbers(choice, "alsoStartsQuests").Select(o => (int)o).ToArray(),
                            AfterObjective = (int)Number(choice, "afterObjective"),
                            AfterObjectives = Numbers(choice, "afterObjectives").Select(o => (int)o).ToArray(),
                            BeforeObjective = (int)Number(choice, "beforeObjective"),
                            RequiresOpenElement = (int)Number(choice, "requiresOpenElement"),
                            OpensGate = (int)Number(choice, "opensGate"),
                            OtherPlayerCell = choice.TryGetProperty("otherPlayerCell", out var helperCell) ? helperCell.GetInt32() : -1,
                            PlateItem = (int)Number(choice, "plateItem"),
                            Waited = Numbers(choice, "waited").Select(o => (int)o).ToArray(),
                            StillWaiting = Numbers(choice, "stillWaiting").Select(o => (int)o).ToArray(),
                            BeforeQuest = (int)Number(choice, "beforeQuest"),
                            Swears = (int)Number(choice, "swears"),
                            RandomGroup = (int)Number(choice, "random"),
                            AfterElement = (int)Number(choice, "afterElement"),
                            BeforeElement = (int)Number(choice, "beforeElement"),
                            Marks = (int)Number(choice, "marks"),
                            Unmarks = Numbers(choice, "unmarks").Select(o => (int)o).ToArray(),
                            MarksBelow = Numbers(choice, "marksBelow").Select(o => (int)o).ToArray(),
                            MarksReached = Numbers(choice, "marksReached").Select(o => (int)o).ToArray(),
                            BuysItem = (int)Number(choice, "buyItem"),
                            BuysCount = (int)Math.Max(1, Number(choice, "buyCount")),
                            BuysPrice = Number(choice, "buyPrice"),
                            TeleportsTo = Number(choice, "teleport"),
                            TeleportCell = (int)Number(choice, "cell"),
                            TeleportPassage = (int)Number(choice, "passage"),
                            Door = choice.TryGetProperty("door", out var door) && door.ValueKind == JsonValueKind.String
                                   ? door.GetString() ?? "" : "",
                            Dungeon = (int)Number(choice, "dungeon"),
                            Parameters = Numbers(choice, "params"),
                            ParameterArgs = ParameterArguments(choice),
                            DreamPointsPercent = (int)Number(choice, "dreamPointsPercent"),
                            DreamFavor = choice.TryGetProperty("dreamFavor", out var favor)
                                         && favor.ValueKind == JsonValueKind.True,
                            Leaves = choice.TryGetProperty("leaves", out var leaves)
                                     && leaves.ValueKind == JsonValueKind.True,
                            TeachesEmote = (int)Number(choice, "teachesEmote"),
                            TeachesEmotes = Numbers(choice, "teachesEmotes").Select(o => (int)o).ToArray(),
                            Title = (int)Number(choice, "title"),
                            OpensShop = choice.TryGetProperty("shop", out var shop)
                                        && shop.ValueKind == JsonValueKind.True,
                            ReturnsHome = choice.TryGetProperty("teleportBack", out var back)
                                          && back.ValueKind == JsonValueKind.True,
                            AfterQuest = choice.TryGetProperty("afterQuest", out var after)
                                         && after.ValueKind == JsonValueKind.True,
                            KothRole = (int)Number(choice, "kothRole"),
                            RefusedNext = Number(choice, "refused"),
                            Chance = (int)Number(choice, "chance"),
                            OtherwiseNext = Number(choice, "otherwise"),
                            Hand = Numbers(choice, "hand").Select(o => (int)o).ToArray(),
                            Duel = choice.TryGetProperty("duel", out var duel) && duel.ValueKind == JsonValueKind.True,
                            Verdict = choice.TryGetProperty("verdict", out var verdict) && verdict.ValueKind == JsonValueKind.True,
                            GivesOneOf = Numbers(choice, "givesOneOf").Select(o => (int)o).ToArray(),
                            GiftWeights = ReadGiftWeights(choice),
                            GiftPicks = ReadGiftPicks(choice),
                            ExtensionFields = ReadChoiceExtensions(choice),
                            Trades = (int)Number(choice, "trade"),
                            TradeCount = (int)Math.Max(1, Number(choice, "tradeCount")),
                            GivesMutation = (int)Number(choice, "mutation"),
                            GivesAlteration = (int)Number(choice, "givesAlteration"),
                            SizeOnMap = (int)Number(choice, "sizeOnMap"),
                            TakesAlterations = Numbers(choice, "takesAlterations").Select(o => (int)o).ToArray(),
                            TeachesSpell = (int)Number(choice, "teaches"),
                            ThenNpc = (int)Number(choice, "thenNpc"),
                            ThenLine = Number(choice, "thenLine"),
                            Completes = (int)Number(choice, "completes"),
                            Rearms = (int)Number(choice, "rearms"),
                            ShowsNpc = (int)Number(choice, "showsNpc"),
                            AlsoShows = Numbers(choice, "alsoShows").Select(o => (int)o).ToArray(),
                            AlsoLeaves = Numbers(choice, "alsoLeaves").Select(o => (int)o).ToArray(),
                            HidesNpcs = Numbers(choice, "hidesNpcs").Select(o => (int)o).ToArray(),
                            CompletesAll = Numbers(choice, "completesAll").Select(o => (int)o).ToArray(),
                            Gives = (int)Number(choice, "gives"),
                            MinLevel = (int)Number(choice, "minLevel"),
                            BelowLevel = (int)Number(choice, "belowLevel"),
                            Takes = (int)Number(choice, "takes"),
                            TakesStack = choice.TryGetProperty("takesStack", out var stack) && stack.ValueKind == JsonValueKind.True,
                            TakesCount = Math.Max(1, (int)Number(choice, "takesCount")),
                            TakesAll = Numbers(choice, "takesAll").Select(o => (int)o).ToArray(),
                            Holds = (int)Number(choice, "holds"),
                            HoldsCount = Math.Max(1, (int)Number(choice, "holdsCount")),
                            GivesCount = Math.Max(1, (int)Number(choice, "givesCount")),
                            EndsMutation = choice.TryGetProperty("endsMutation", out var ends)
                                           && ends.ValueKind == JsonValueKind.True,
                            PhantomPhoenix = Number(choice, "phantom"),
                            Dies = choice.TryGetProperty("dies", out var dies) && dies.ValueKind == JsonValueKind.True,
                            RestoresLife = choice.TryGetProperty("restoresLife", out var restoresLife) && restoresLife.ValueKind == JsonValueKind.True,
                            RollsGift = choice.TryGetProperty("rolls", out var rolls) && rolls.ValueKind == JsonValueKind.True,
                            Partial = choice.TryGetProperty("partial", out var partial)
                                      && partial.ValueKind == JsonValueKind.True,
                            Forfeits = (int)Number(choice, "forfeits"),
                            SpendsEnergy = (int)Number(choice, "spendsEnergy"),
                            AlsoGives = Numbers(choice, "alsoGives").Select(o => (int)o).ToArray(),
                            GiftStacks = ReadGiftStacks(choice),
                            AuthoredTrade = ReadQualityTrade(choice),
                            GivesKamas = Number(choice, "givesKamas"),
                            Says = (int)Number(choice, "says"),
                            Document = (int)Number(choice, "document"),
                            Compass = Numbers(choice, "compass").Select(o => (int)o).ToArray(),
                            Sulks = (int)Number(choice, "sulks"),
                            WalksOff = choice.TryGetProperty("walksOff", out var walksOff) && walksOff.ValueKind == JsonValueKind.True,
                            Criterion = choice.TryGetProperty("criterion", out var crit) && crit.ValueKind == JsonValueKind.String
                                        ? crit.GetString() ?? "" : "",
                            Stagings = Numbers(choice, "stagings").Select(o => (int)o).ToArray(),
                            Cells = Numbers(choice, "cells").Select(o => (int)o).ToArray(),
                        });
                    }
                }

                read.Add(new DialogueLine
                {
                    Raw = line,
                    Message = message,
                    ExtensionFields = ReadExtensions(line, KnownLineFields),
                    Choices = choices.ToArray(),
                    NamesTheCharacter = line.TryGetProperty("names", out var names) && names.ValueKind == JsonValueKind.True,
                    HoursToDailyReset = line.TryGetProperty("untilDaily", out var daily) && daily.ValueKind == JsonValueKind.True,
                });
            }

            return read.ToArray();
        }

        /// <summary>
        /// The conversation for this NPC here: the one written for this map, or the one written for
        /// all of them, or nothing.
        /// </summary>
        public static NpcDialogue? For(ContentStore<NpcDialogueKey, NpcDialogue> store, int npcId, long mapId)
        {
            if (store.TryGet(new NpcDialogueKey(npcId, mapId), out var here)) return here.Value;
            return store.TryGet(new NpcDialogueKey(npcId, NpcDialogueKey.AnyMap), out var anywhere)
                ? anywhere.Value
                : null;
        }

        /// <summary>
        /// Writes the authored file back out, preserving existing text and using a temporary file.
        /// </summary>
        /// <remarks>
        /// Existing order and formatting are retained, with new trees appended. The write goes
        /// through a temporary file so closing the editor mid-save cannot leave half a JSON file
        /// where the server will look for one.
        /// A zero-length destination is a new file; nonempty invalid content is never replaced.
        /// </remarks>
        public static void Save(string path, IEnumerable<NpcDialogue> dialogues,
                                IEnumerable<string>? comment = null, Action? beforeReplace = null)
        {
            byte[]? originalBytes = ReadExistingFile(path);
            using var original = originalBytes == null || originalBytes.Length == 0
                ? null : JsonDocument.Parse(ContentJsonFormatting.WithoutBom(originalBytes));
            if (original != null) ValidateDocument(original.RootElement);
            var ordered = new List<NpcDialogue>(dialogues);
            ordered.Sort((a, b) =>
            {
                int byNpc = a.NpcId.CompareTo(b.NpcId);
                return byNpc != 0 ? byNpc : a.MapId.CompareTo(b.MapId);
            });

            using var buffer = new MemoryStream();
            using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions
            {
                Indented = true,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            }))
            {
                writer.WriteStartObject();

                if (original != null)
                    foreach (var property in original.RootElement.EnumerateObject())
                        if (property.Name != "_comment" && property.Name != "dialogues")
                        {
                            writer.WritePropertyName(property.Name);
                            property.Value.WriteTo(writer);
                        }

                writer.WritePropertyName("_comment");
                if (comment == null && original != null && original.RootElement.TryGetProperty("_comment", out var rawComment))
                    rawComment.WriteTo(writer);
                else
                {
                    writer.WriteStartArray();
                    foreach (string line in comment ?? DefaultComment) writer.WriteStringValue(line);
                    writer.WriteEndArray();
                }

                writer.WritePropertyName("dialogues");
                writer.WriteStartArray();
                foreach (var dialogue in ordered)
                {
                    writer.WriteStartObject();
                    WriteExtensions(writer, dialogue.ExtensionFields, KnownTreeFields);
                    writer.WriteNumber("npc", dialogue.NpcId);
                    writer.WriteNumber("map", dialogue.MapId);
                    if (dialogue.Opening != 0) writer.WriteNumber("opening", dialogue.Opening);
                    else WriteNullExtension(writer, dialogue.ExtensionFields, "opening");
                    if (dialogue.ByHand) writer.WriteBoolean("_byHand", true);
                    if (dialogue.SulkLine != 0) writer.WriteNumber("sulkLine", dialogue.SulkLine);
                    if (dialogue.SourceNote.Length > 0) writer.WriteString("_source", dialogue.SourceNote);
                    if (dialogue.Openings.Count > 0)
                    {
                        writer.WriteStartArray("openings");
                        foreach (var opening in dialogue.Openings) WriteOpening(writer, opening);
                        writer.WriteEndArray();
                    }
                    if (dialogue.Pushes.Count > 0)
                    {
                        writer.WriteStartArray("pushes");
                        foreach (var push in dialogue.Pushes) WriteOpening(writer, push.Line, push.AfterStep, push.StagingsBefore, push.Stagings);
                        writer.WriteEndArray();
                    }

                    writer.WritePropertyName("lines");
                    writer.WriteStartArray();
                    foreach (var line in dialogue.Lines)
                    {
                        writer.WriteStartObject();
                        WriteExtensions(writer, line.ExtensionFields, KnownLineFields);
                        writer.WriteNumber("message", line.Message);
                        if (line.NamesTheCharacter) writer.WriteBoolean("names", true);
                        if (line.HoursToDailyReset) writer.WriteBoolean("untilDaily", true);

                        writer.WritePropertyName("choices");
                        writer.WriteStartArray();
                        foreach (var choice in line.Choices)
                        {
                            writer.WriteStartObject();
                            writer.WriteNumber("reply", choice.Reply);
                            if (!choice.Ends) writer.WriteNumber("next", choice.Next);
                            else WriteNullExtension(writer, choice.ExtensionFields, "next");
                            if (choice.Quest != 0) writer.WriteNumber("quest", choice.Quest);
                            if (choice.Step != 0) writer.WriteNumber("step", choice.Step);
                            if (choice.StartsQuest != 0) writer.WriteNumber("startsQuest", choice.StartsQuest);
                            if (choice.StartsQuestOneOf.Count > 0)
                            {
                                writer.WriteStartArray("startsQuestOneOf");
                                foreach (int q in choice.StartsQuestOneOf) writer.WriteNumberValue(q);
                                writer.WriteEndArray();
                            }
                            if (choice.AlsoStartsQuests.Count > 0)
                            {
                                writer.WriteStartArray("alsoStartsQuests");
                                foreach (int q in choice.AlsoStartsQuests) writer.WriteNumberValue(q);
                                writer.WriteEndArray();
                            }
                            if (choice.AfterQuest) writer.WriteBoolean("afterQuest", true);
                            else if (choice.OpaqueAfterQuest != null)
                            {
                                writer.WritePropertyName("afterQuest");
                                choice.Raw.GetProperty("afterQuest").WriteTo(writer);
                            }
                            if (choice.AfterObjective != 0)
                                writer.WriteNumber("afterObjective", choice.AfterObjective);
                            else WriteNullExtension(writer, choice.ExtensionFields, "afterObjective");
                            if (choice.AfterObjectives.Count > 0)
                            {
                                writer.WriteStartArray("afterObjectives");
                                foreach (int o in choice.AfterObjectives) writer.WriteNumberValue(o);
                                writer.WriteEndArray();
                            }
                            if (choice.BeforeObjective != 0)
                                writer.WriteNumber("beforeObjective", choice.BeforeObjective);
                            if (choice.RequiresOpenElement != 0)
                                writer.WriteNumber("requiresOpenElement", choice.RequiresOpenElement);
                            if (choice.OpensGate != 0)
                                writer.WriteNumber("opensGate", choice.OpensGate);
                            if (choice.OtherPlayerCell >= 0)
                                writer.WriteNumber("otherPlayerCell", choice.OtherPlayerCell);
                            if (choice.PlateItem != 0)
                                writer.WriteNumber("plateItem", choice.PlateItem);
                            if (choice.Waited.Count > 0)
                            {
                                writer.WriteStartArray("waited");
                                foreach (int o in choice.Waited) writer.WriteNumberValue(o);
                                writer.WriteEndArray();
                            }
                            if (choice.StillWaiting.Count > 0)
                            {
                                writer.WriteStartArray("stillWaiting");
                                foreach (int o in choice.StillWaiting) writer.WriteNumberValue(o);
                                writer.WriteEndArray();
                            }
                            if (choice.BeforeQuest != 0)
                                writer.WriteNumber("beforeQuest", choice.BeforeQuest);
                            if (choice.Swears != 0)
                                writer.WriteNumber("swears", choice.Swears);
                            if (choice.RandomGroup != 0)
                                writer.WriteNumber("random", choice.RandomGroup);
                            if (choice.AfterElement != 0)
                                writer.WriteNumber("afterElement", choice.AfterElement);
                            if (choice.BeforeElement != 0)
                                writer.WriteNumber("beforeElement", choice.BeforeElement);
                            if (choice.Marks != 0)
                                writer.WriteNumber("marks", choice.Marks);
                            foreach (var (key, range) in new[] { ("marksBelow", choice.MarksBelow), ("marksReached", choice.MarksReached) })
                            {
                                if (range.Count == 0) continue;
                                writer.WriteStartArray(key);
                                foreach (int value in range) writer.WriteNumberValue(value);
                                writer.WriteEndArray();
                            }
                            if (choice.BuysItem != 0)
                            {
                                writer.WriteNumber("buyItem", choice.BuysItem);
                                if (choice.BuysCount != 1) writer.WriteNumber("buyCount", choice.BuysCount);
                                if (choice.BuysPrice != 0) writer.WriteNumber("buyPrice", choice.BuysPrice);
                            }
                            else if (choice.BuysPrice != 0)
                                writer.WriteNumber("buyPrice", choice.BuysPrice);
                            if (choice.TeleportsTo != 0)
                                writer.WriteNumber("teleport", choice.TeleportsTo);
                            if (choice.TeleportCell != 0)
                                writer.WriteNumber("cell", choice.TeleportCell);
                            if (choice.TeleportPassage != 0)
                                writer.WriteNumber("passage", choice.TeleportPassage);
                            if (choice.DreamPointsPercent != 0)
                                writer.WriteNumber("dreamPointsPercent", choice.DreamPointsPercent);
                            if (choice.DreamFavor) writer.WriteBoolean("dreamFavor", true);
                            if (choice.Leaves) writer.WriteBoolean("leaves", true);
                            if (choice.TeachesEmote != 0) writer.WriteNumber("teachesEmote", choice.TeachesEmote);
                            if (choice.Title != 0) writer.WriteNumber("title", choice.Title);
                            if (choice.TeachesEmotes.Count > 0)
                            {
                                writer.WriteStartArray("teachesEmotes");
                                foreach (int o in choice.TeachesEmotes) writer.WriteNumberValue(o);
                                writer.WriteEndArray();
                            }
                            if (choice.OpensShop) writer.WriteBoolean("shop", true);
                            if (choice.Parameters.Count > 0)
                            {
                                writer.WriteStartArray("params");
                                for (int i = 0; i < choice.Parameters.Count; i++)
                                {
                                    var args = i < choice.ParameterArgs.Count ? choice.ParameterArgs[i] : null;
                                    if (args == null || args.Count == 0)
                                    {
                                        writer.WriteNumberValue(choice.Parameters[i]);
                                        continue;
                                    }
                                    writer.WriteStartArray();
                                    writer.WriteNumberValue(choice.Parameters[i]);
                                    foreach (long arg in args) writer.WriteNumberValue(arg);
                                    writer.WriteEndArray();
                                }
                                writer.WriteEndArray();
                            }
                            if (choice.ReturnsHome) writer.WriteBoolean("teleportBack", true);
                            if (choice.KothRole != 0) writer.WriteNumber("kothRole", choice.KothRole);
                            if (choice.RefusedNext != 0) writer.WriteNumber("refused", choice.RefusedNext);
                            if (choice.Chance != 0) writer.WriteNumber("chance", choice.Chance);
                            if (choice.OtherwiseNext != 0) writer.WriteNumber("otherwise", choice.OtherwiseNext);
                            if (choice.Hand.Count > 0)
                            {
                                writer.WriteStartArray("hand");
                                foreach (int o in choice.Hand) writer.WriteNumberValue(o);
                                writer.WriteEndArray();
                            }
                            if (choice.Duel) writer.WriteBoolean("duel", true);
                            if (choice.Verdict) writer.WriteBoolean("verdict", true);
                            if (choice.GivesOneOf.Count > 0)
                            {
                                writer.WriteStartArray("givesOneOf");
                                foreach (int o in choice.GivesOneOf) writer.WriteNumberValue(o);
                                writer.WriteEndArray();
                                if (choice.GiftPicks > 1) writer.WriteNumber("giftPicks", choice.GiftPicks);
                                if (choice.GiftWeights.Count != 0)
                                {
                                    writer.WriteStartArray("giftWeights");
                                    foreach (int weight in choice.GiftWeights) writer.WriteNumberValue(weight);
                                    writer.WriteEndArray();
                                }
                            }
                            foreach (var field in choice.ExtensionFields.OrderBy(field => field.Key, StringComparer.Ordinal))
                                if (!KnownChoiceFields.Contains(field.Key))
                                {
                                    writer.WritePropertyName(field.Key);
                                    field.Value.WriteTo(writer);
                                }
                            if (choice.Trades != 0)
                            {
                                writer.WriteNumber("trade", choice.Trades);
                                if (choice.TradeCount != 1) writer.WriteNumber("tradeCount", choice.TradeCount);
                            }
                            if (choice.GivesMutation != 0) writer.WriteNumber("mutation", choice.GivesMutation);
                            if (choice.GivesAlteration != 0) writer.WriteNumber("givesAlteration", choice.GivesAlteration);
                            if (choice.SizeOnMap != 0) writer.WriteNumber("sizeOnMap", choice.SizeOnMap);
                            if (choice.TakesAlterations.Count > 0)
                            {
                                writer.WriteStartArray("takesAlterations");
                                foreach (int alteration in choice.TakesAlterations) writer.WriteNumberValue(alteration);
                                writer.WriteEndArray();
                            }
                            if (choice.TeachesSpell != 0) writer.WriteNumber("teaches", choice.TeachesSpell);
                            if (choice.ThenNpc != 0) writer.WriteNumber("thenNpc", choice.ThenNpc);
                            if (choice.ThenLine != 0) writer.WriteNumber("thenLine", choice.ThenLine);
                            if (choice.Completes != 0) writer.WriteNumber("completes", choice.Completes);
                            if (choice.ShowsNpc != 0) writer.WriteNumber("showsNpc", choice.ShowsNpc);
                            if (choice.Rearms != 0) writer.WriteNumber("rearms", choice.Rearms);
                            if (choice.AlsoShows.Count > 0)
                            {
                                writer.WriteStartArray("alsoShows");
                                foreach (int npc in choice.AlsoShows) writer.WriteNumberValue(npc);
                                writer.WriteEndArray();
                            }
                            if (choice.AlsoLeaves.Count > 0)
                            {
                                writer.WriteStartArray("alsoLeaves");
                                foreach (int npc in choice.AlsoLeaves) writer.WriteNumberValue(npc);
                                writer.WriteEndArray();
                            }
                            if (choice.HidesNpcs.Count > 0)
                            {
                                writer.WriteStartArray("hidesNpcs");
                                foreach (int npc in choice.HidesNpcs) writer.WriteNumberValue(npc);
                                writer.WriteEndArray();
                            }
                            if (choice.CompletesAll.Count > 0)
                            {
                                writer.WriteStartArray("completesAll");
                                foreach (int o in choice.CompletesAll) writer.WriteNumberValue(o);
                                writer.WriteEndArray();
                            }
                            if (choice.Gives != 0) writer.WriteNumber("gives", choice.Gives);
                            if (choice.MinLevel != 0) writer.WriteNumber("minLevel", choice.MinLevel);
                            if (choice.BelowLevel != 0) writer.WriteNumber("belowLevel", choice.BelowLevel);
                            if (choice.Takes != 0) writer.WriteNumber("takes", choice.Takes);
                            if (choice.TakesStack) writer.WriteBoolean("takesStack", true);
                            if ((choice.Takes != 0 || choice.TakesAll.Count > 0) && choice.TakesCount != 1) writer.WriteNumber("takesCount", choice.TakesCount);
                            if (choice.TakesAll.Count > 0)
                            {
                                writer.WriteStartArray("takesAll");
                                foreach (int o in choice.TakesAll) writer.WriteNumberValue(o);
                                writer.WriteEndArray();
                            }
                            if (choice.Holds != 0) writer.WriteNumber("holds", choice.Holds);
                            if (choice.Holds != 0 && choice.HoldsCount != 1) writer.WriteNumber("holdsCount", choice.HoldsCount);
                            if (choice.Gives != 0 && choice.GivesCount != 1) writer.WriteNumber("givesCount", choice.GivesCount);
                            if (choice.EndsMutation) writer.WriteBoolean("endsMutation", true);
                            if (choice.PhantomPhoenix != 0) writer.WriteNumber("phantom", choice.PhantomPhoenix);
                            if (choice.Dies) writer.WriteBoolean("dies", true);
                            if (choice.RestoresLife) writer.WriteBoolean("restoresLife", true);
                            if (choice.RollsGift) writer.WriteBoolean("rolls", true);
                            if (choice.Partial) writer.WriteBoolean("partial", true);
                            if (choice.Forfeits != 0) writer.WriteNumber("forfeits", choice.Forfeits);
                            if (choice.SpendsEnergy != 0) writer.WriteNumber("spendsEnergy", choice.SpendsEnergy);
                            if (choice.AlsoGives.Count > 0)
                            {
                                writer.WriteStartArray("alsoGives");
                                foreach (int o in choice.AlsoGives) writer.WriteNumberValue(o);
                                writer.WriteEndArray();
                            }
                            if (choice.QualityTrade != null)
                            {
                                writer.WritePropertyName("qualityTrade");
                                JsonSerializer.Serialize(writer, choice.QualityTrade, JsonSerializerOptions.Web);
                            }
                            if (choice.GiftStacks.Count > 0)
                            {
                                writer.WriteStartArray("giftStacks");
                                foreach (var (item, count) in choice.GiftStacks)
                                {
                                    writer.WriteStartObject();
                                    writer.WriteNumber("item", item);
                                    writer.WriteNumber("count", count);
                                    writer.WriteEndObject();
                                }
                                writer.WriteEndArray();
                            }
                            if (choice.GivesKamas != 0) writer.WriteNumber("givesKamas", choice.GivesKamas);
                            if (choice.Says != 0) writer.WriteNumber("says", choice.Says);
                            if (choice.Document != 0) writer.WriteNumber("document", choice.Document);
                            if (choice.Compass.Count > 0)
                            {
                                writer.WriteStartArray("compass");
                                foreach (int c in choice.Compass) writer.WriteNumberValue(c);
                                writer.WriteEndArray();
                            }
                            if (choice.Sulks != 0) writer.WriteNumber("sulks", choice.Sulks);
                            if (choice.WalksOff) writer.WriteBoolean("walksOff", true);
                            if (choice.Criterion.Length > 0) writer.WriteString("criterion", choice.Criterion);
                            if (choice.Door.Length > 0) writer.WriteString("door", choice.Door);
                            if (choice.Dungeon != 0) writer.WriteNumber("dungeon", choice.Dungeon);
                            WriteIds(writer, "stagings", choice.Stagings);
                            WriteIds(writer, "cells", choice.Cells);
                            WriteIds(writer, "unmarks", choice.Unmarks);
                            writer.WriteEndObject();
                        }

                        writer.WriteEndArray();
                        writer.WriteEndObject();
                    }

                    writer.WriteEndArray();
                    if (dialogue.Why.Length > 0) writer.WriteString("why", dialogue.Why);
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            string? folder = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);

            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".writing";
            bool created = false;
            try
            {
                byte[] savedBytes = PreserveExplicitDefaults(buffer.ToArray(), ordered);
                savedBytes = ContentJsonFormatting.Preserve(originalBytes, savedBytes,
                    "dialogues", new[] { "npc", "map" }, preserveComment: comment == null);
                using (var candidate = JsonDocument.Parse(ContentJsonFormatting.WithoutBom(savedBytes))) ValidateDocument(candidate.RootElement);
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    created = true;
                    stream.Write(savedBytes);
                }
                beforeReplace?.Invoke();
                byte[]? current = ReadExistingFile(path);
                if ((originalBytes == null) != (current == null)
                    || (originalBytes != null && current != null && !originalBytes.AsSpan().SequenceEqual(current)))
                    throw new IOException($"Dialogue file changed before saving: {path}");
                File.Move(temporary, path, overwrite: true);
            }
            finally
            {
                if (created && File.Exists(temporary)) File.Delete(temporary);
            }
        }

        private static byte[] PreserveExplicitDefaults(byte[] json, IReadOnlyList<NpcDialogue> dialogues)
        {
            var root = JsonNode.Parse(json)!.AsObject();
            var trees = root["dialogues"]!.AsArray();
            bool changed = false;
            for (int i = 0; i < dialogues.Count; i++)
            {
                var tree = dialogues[i];
                var output = trees[i]!.AsObject();
                if (tree.Raw.ValueKind == JsonValueKind.Object && tree.MapId == 0 &&
                    !tree.Raw.TryGetProperty("map", out _))
                {
                    output.Remove("map");
                    changed = true;
                }
                changed |= PreserveDefaults(output, tree.Raw, KnownTreeFields);
                if (output["openings"] is JsonArray openings)
                    for (int j = 0; j < tree.Openings.Count; j++)
                        changed |= PreserveDefaults(openings[j]!.AsObject(), tree.Openings[j].Raw, KnownOpeningFields);
                if (output["pushes"] is JsonArray pushes)
                    for (int j = 0; j < tree.Pushes.Count; j++)
                        changed |= PreserveDefaults(pushes[j]!.AsObject(), tree.Pushes[j].Line.Raw, KnownPushFields);
                var lines = output["lines"]!.AsArray();
                for (int j = 0; j < tree.Lines.Count; j++)
                {
                    var line = tree.Lines[j];
                    var savedLine = lines[j]!.AsObject();
                    changed |= PreserveDefaults(savedLine, line.Raw, KnownLineFields);
                    var choices = savedLine["choices"]!.AsArray();
                    for (int k = 0; k < line.Choices.Count; k++)
                        changed |= PreserveDefaults(choices[k]!.AsObject(), line.Choices[k].Raw, KnownChoiceFields);
                }
            }
            return changed
                ? JsonSerializer.SerializeToUtf8Bytes(root, new JsonSerializerOptions
                {
                    WriteIndented = true,
                    Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                })
                : json;
        }

        private static bool PreserveDefaults(JsonObject output, JsonElement raw, HashSet<string> known)
        {
            if (raw.ValueKind != JsonValueKind.Object) return false;
            bool changed = false;
            foreach (var field in raw.EnumerateObject())
            {
                if (!known.Contains(field.Name) || output.ContainsKey(field.Name)) continue;
                var value = field.Value;
                bool isDefault = value.ValueKind == JsonValueKind.Null
                    || value.ValueKind == JsonValueKind.False
                    || (value.ValueKind == JsonValueKind.String && value.GetString() == "")
                    || (value.ValueKind == JsonValueKind.Array && value.GetArrayLength() == 0)
                    || (value.ValueKind == JsonValueKind.Object && !value.EnumerateObject().Any())
                    || (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long number)
                        && (number == 0 || (number == 1 && field.Name.EndsWith("Count", StringComparison.Ordinal))));
                if (!isDefault) continue;
                output[field.Name] = JsonNode.Parse(value.GetRawText());
                changed = true;
            }
            return changed;
        }

        private static byte[]? ReadExistingFile(string path)
        {
            try { return File.ReadAllBytes(path); }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
        }

        /// <summary>
        /// What is wrong with a dialogue, in words, before it is saved.
        /// </summary>
        /// <remarks>
        /// Checked rather than trusted because the failure is silent and remote: a reply pointing at
        /// a line that is not there leaves the player looking at a window with no way out, on
        /// somebody else's machine, days later. Cheap to check here, expensive to find there.
        /// </remarks>
        public static List<string> Complaints(NpcDialogue dialogue)
        {
            var wrong = new List<string>();
            var known = new HashSet<long>();

            foreach (var line in dialogue.Lines)
            {
                if (!known.Add(line.Message))
                {
                    wrong.Add($"message {line.Message} is written twice; only the first would be used.");
                }
            }

            if (dialogue.Opening != 0 && !known.Contains(dialogue.Opening))
            {
                wrong.Add($"it opens on message {dialogue.Opening}, which is not one of its lines.");
            }

            foreach (long line in dialogue.Openings.SelectMany(opening => opening.OneOf).Where(line => !known.Contains(line)))
            {
                wrong.Add($"it may open on message {line}, which is not one of its lines.");
            }

            foreach (var line in dialogue.Lines)
            {
                // A line with no replies used to be a complaint, and it is not one any more. The
                // client draws its own "Leave" when the list is empty and that button does not
                // answer back — but the X does, with kla, and the server did not use to handle it.
                // It does now, so a line with nothing to say back is a dead end the player can
                // still walk out of.

                // The same reply twice under one line is a mistake, unless the earlier one belongs to
                // a quest: then it is that quest's way through the line, and the later one is the
                // rest of the world's (Tek Abir's «Aquí tienes los 40 kamas.» buys the beer anybody
                // asks for, and Bajofrente's own while «La cerveza compartida» wants it). Or unless
                // the earlier one is offered only to some: the guardian of the bridge of death's
                // right answers depend on the character's sex, attitudes and pods, and the same
                // words lead on for one and into the fight for another.
                var seen = new Dictionary<long, DialogueChoice>();
                foreach (var choice in line.Choices)
                {
                    if (seen.TryGetValue(choice.Reply, out var earlier) && earlier.Always && !earlier.Gated)
                    {
                        wrong.Add($"message {line.Message} offers reply {choice.Reply} twice.");
                    }
                    seen[choice.Reply] = choice;

                    if (!choice.Ends && !known.Contains(choice.Next))
                    {
                        wrong.Add($"reply {choice.Reply} leads to message {choice.Next}, which is " +
                                  "not one of its lines.");
                    }

                    if (choice.RefusedNext != 0 && !known.Contains(choice.RefusedNext))
                    {
                        wrong.Add($"reply {choice.Reply} is refused onto message {choice.RefusedNext}, which is " +
                                  "not one of its lines.");
                    }

                    if (choice.OtherwiseNext != 0 && !known.Contains(choice.OtherwiseNext))
                    {
                        wrong.Add($"reply {choice.Reply} loses its draw onto message {choice.OtherwiseNext}, which is " +
                                  "not one of its lines.");
                    }

                    if (choice.Door.Length > 0 && choice.Door != DialogueChoice.KeyDoor && choice.Door != DialogueChoice.KeyringDoor
                        && choice.Door != DialogueChoice.ResumeDoor)
                    {
                        wrong.Add($"reply {choice.Reply} opens door «{choice.Door}», which is none of " +
                                  $"«{DialogueChoice.KeyDoor}», «{DialogueChoice.KeyringDoor}» and «{DialogueChoice.ResumeDoor}».");
                    }

                    if (choice.Dungeon < 0)
                    {
                        wrong.Add($"reply {choice.Reply} names dungeon {choice.Dungeon}, which is no dungeon id.");
                    }
                    else if (choice.Dungeon != 0 && choice.Door.Length == 0)
                    {
                        wrong.Add($"reply {choice.Reply} names dungeon {choice.Dungeon} and no door to open it by.");
                    }
                }
            }

            return wrong;
        }

        private static readonly HashSet<string> KnownChoiceFields = new(StringComparer.Ordinal)
        {
            "giftPicks", "plateItem", "requiresOpenElement", "opensGate", "otherPlayerCell",
            "afterElement", "afterObjective", "afterObjectives", "afterQuest", "alsoGives", "alsoLeaves", "alsoStartsQuests",
            "alsoShows", "beforeElement", "beforeObjective", "beforeQuest", "belowLevel", "buyCount",
            "buyItem", "buyPrice", "cell", "cells", "chance", "compass", "completes", "completesAll", "criterion", "dies", "document", "door", "dungeon",
            "dreamFavor", "dreamPointsPercent", "duel", "endsMutation", "forfeits", "gives", "givesAlteration",
            "qualityTrade", "giftStacks", "givesCount", "givesKamas", "givesOneOf", "giftWeights", "hand", "hidesNpcs", "holds", "holdsCount", "kothRole", "leaves", "marks",
            "marksBelow", "marksReached", "minLevel", "mutation", "next", "otherwise", "params", "partial",
            "passage", "phantom", "quest", "random", "rearms", "refused", "reply", "restoresLife", "rolls", "says", "shop", "showsNpc", "sizeOnMap", "spendsEnergy", "stagings", "walksOff",
            "startsQuest", "startsQuestOneOf", "step", "stillWaiting", "sulks", "swears", "takes", "takesAll", "takesAlterations", "takesCount", "takesStack", "teaches",
            "teachesEmote", "teachesEmotes", "teleport", "teleportBack", "thenLine", "thenNpc", "title", "trade", "tradeCount", "unmarks", "verdict",
            "waited"
        };

        private static readonly HashSet<string> KnownTreeFields = new(StringComparer.Ordinal)
        {
            "npc", "map", "opening", "openings", "pushes", "sulkLine", "lines", "why", "_byHand", "_source",
        };
        private static readonly HashSet<string> KnownLineFields = new(StringComparer.Ordinal)
        {
            "message", "names", "untilDaily", "choices",
        };
        private static readonly HashSet<string> KnownOpeningFields = new(StringComparer.Ordinal)
        {
            "message", "before", "quest", "step", "objective", "pending", "after", "canStart", "holds",
            "criterion", "cells", "afterElement", "byBreed", "oneOf",
        };
        private static readonly HashSet<string> KnownPushFields = new(KnownOpeningFields, StringComparer.Ordinal)
        {
            "afterStep", "stagingsBefore", "stagings",
        };
        private static readonly HashSet<string> EmptyFields = new(StringComparer.Ordinal);
        private static readonly HashSet<string> LongFields = new(StringComparer.Ordinal)
        {
            "map", "opening", "sulkLine", "message", "reply", "next", "teleport",
            "buyPrice", "refused", "otherwise", "thenLine", "phantom", "givesKamas",
        };
        private static readonly HashSet<string> TreeArrays = new(StringComparer.Ordinal) { "lines", "openings", "pushes" };
        private static readonly HashSet<string> TreeStrings = new(StringComparer.Ordinal) { "why", "_source" };
        private static readonly HashSet<string> TreeBooleans = new(StringComparer.Ordinal) { "_byHand" };
        private static readonly HashSet<string> TreeNullable = new(StringComparer.Ordinal) { "opening" };
        private static readonly HashSet<string> LineArrays = new(StringComparer.Ordinal) { "choices" };
        private static readonly HashSet<string> LineBooleans = new(StringComparer.Ordinal) { "names", "untilDaily" };
        private static readonly HashSet<string> OpeningArrays = new(StringComparer.Ordinal) { "cells", "oneOf", "stagings", "stagingsBefore" };
        private static readonly HashSet<string> OpeningStrings = new(StringComparer.Ordinal) { "criterion" };
        private static readonly HashSet<string> ChoiceArrays = new(StringComparer.Ordinal)
        {
            "params", "afterObjectives", "waited", "stillWaiting", "marksBelow", "marksReached", "hand",
            "givesOneOf", "giftWeights", "takesAlterations", "alsoShows", "alsoLeaves", "completesAll", "takesAll",
            "alsoGives", "giftStacks", "compass", "stagings", "cells", "unmarks", "startsQuestOneOf", "alsoStartsQuests", "teachesEmotes", "hidesNpcs",
        };
        private static readonly HashSet<string> ChoiceStrings = new(StringComparer.Ordinal) { "criterion", "door" };
        private static readonly HashSet<string> ChoiceBooleans = new(StringComparer.Ordinal)
        {
            "afterQuest", "dreamFavor", "leaves", "shop", "teleportBack", "duel", "verdict",
            "endsMutation", "dies", "partial", "restoresLife", "rolls", "walksOff", "takesStack",
        };
        private static readonly HashSet<string> ChoiceNullable = new(StringComparer.Ordinal) { "next", "afterObjective" };

        private static IReadOnlyDictionary<string, JsonElement> ReadExtensions(JsonElement entry, HashSet<string> known)
        {
            Dictionary<string, JsonElement>? result = null;
            foreach (var field in entry.EnumerateObject())
            {
                string name = field.Name;
                if (known.Contains(name) && field.Value.ValueKind != JsonValueKind.Null) continue;
                result ??= new(StringComparer.Ordinal);
                result.Add(name, field.Value);
            }
            return result is null ? System.Collections.ObjectModel.ReadOnlyDictionary<string, JsonElement>.Empty : result;
        }

        private static void WriteExtensions(Utf8JsonWriter writer, IReadOnlyDictionary<string, JsonElement> fields,
                                            HashSet<string> known)
        {
            foreach (var field in fields)
                if (!known.Contains(field.Key))
                {
                    writer.WritePropertyName(field.Key);
                    field.Value.WriteTo(writer);
                }
        }

        private static void WriteNullExtension(Utf8JsonWriter writer, IReadOnlyDictionary<string, JsonElement> fields,
                                               string name)
        {
            if (fields.TryGetValue(name, out var value) && value.ValueKind == JsonValueKind.Null)
                writer.WriteNull(name);
        }

        private static IReadOnlyDictionary<string, JsonElement> ReadChoiceExtensions(JsonElement choice)
        {
            return ReadExtensions(choice, KnownChoiceFields);
        }

        private static DialogueChoice.Trade? ReadQualityTrade(JsonElement choice)
        {
            if (!choice.TryGetProperty("qualityTrade", out var value)) return null;
            var trade = value.Deserialize<DialogueChoice.Trade>(JsonSerializerOptions.Web);
            if (trade?.Ingredients is not { Length: > 0 } || trade.Rewards == null ||
                trade.Ingredients.Any(i => i == null || i.Item <= 0 || i.Upgrade < 0 || i.Count <= 0) ||
                trade.Rewards.Any(i => i <= 0) ||
                trade.Rewards.Length != 1 + trade.Ingredients.Count(i => i.Upgrade > 0) ||
                choice.TryGetProperty("takes", out _) || choice.TryGetProperty("takesAll", out _) ||
                choice.TryGetProperty("gives", out _))
                throw new JsonException("Invalid quality trade.");
            var ids = trade.Ingredients.SelectMany(i => new[] { i.Item, i.Upgrade }).Where(id => id > 0).ToArray();
            if (ids.Distinct().Count() != ids.Length) throw new JsonException("Repeated trade ingredient.");
            return trade;
        }

        private static IReadOnlyList<(int Item, int Count)> ReadGiftStacks(JsonElement choice)
        {
            if (!choice.TryGetProperty("giftStacks", out var stacks) || stacks.ValueKind != JsonValueKind.Array)
                return Array.Empty<(int, int)>();
            return stacks.EnumerateArray()
                .Where(stack => stack.ValueKind == JsonValueKind.Object)
                .Select(stack => (Item: (int)Number(stack, "item"), Count: (int)Number(stack, "count")))
                .Where(stack => stack.Item > 0 && stack.Count > 0)
                .ToArray();
        }

        private static long Number(JsonElement element, string name)
            => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
               && value.TryGetInt64(out long number) ? number : 0;

        /// <summary>
        /// The «_comment» the file at <paramref name="path"/> already has, or null. A save without
        /// a comment of its own keeps it: the Studio's put the short default over the long one.
        /// </summary>
        private static IReadOnlyList<string>? CommentOf(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (!doc.RootElement.TryGetProperty("_comment", out var lines) || lines.ValueKind != JsonValueKind.Array)
                    return null;
                var read = new List<string>();
                foreach (var line in lines.EnumerateArray())
                    if (line.ValueKind == JsonValueKind.String) read.Add(line.GetString() ?? "");
                return read.Count > 0 ? read : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static string Text(JsonElement element, string name)
            => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
               ? value.GetString() ?? "" : "";

        private static readonly string[] DefaultComment =
        {
            "Which reply leads to which line. The one thing about an NPC the client has never held.",
            "",
            "The client ships every line an NPC can say and every reply it can be given, and",
            "nowhere does it say which goes with which - measured across all 6,467 of them. That",
            "pairing has always lived on Ankama's server, so it cannot be extracted or measured.",
            "It has to be decided, and this is where the decision goes.",
            "",
            "  npc      the NPC's id",
            "  map      0 for wherever it stands; a map id to say something different there",
            "  opening  which line it starts on; the first one when left out",
            "  lines    one per thing it says, each with what can be said back",
            "  next     the line that reply leads to; left out, the conversation ends",
            "",
            "Every line needs at least one reply. With an empty list the client draws its own",
            "Leave button, and that button never answers back: the window stays up and there is no",
            "way out but reconnecting.",
        };
    }
}
