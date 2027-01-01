using Jondo.Unity.ServerMods;
﻿using System;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Sockets;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Mods;
using Jondo.Unity.Server.Network;
using Game = Jondo.Unity.Protocol.Game;
using Jondo.Unity.World.Content;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// Talking to an NPC and buying from him.
    ///
    /// All of this is measured from the tournament server's capture, where there are fifty-one vendors
    /// spread over seven maps and the kamas mountain. There are four opcodes for the shop and four for
    /// the dialogue, and the server always answers by PUSH, without pairing request ids:
    ///
    ///   client   iov { f1: action, f2: map, f3: contextual id }    clicked the NPC
    ///
    ///   if the action is 1 or 11 (buy):
    ///   server   kbd { f1 (repeated): the whole catalogue, f2: contextual id }
    ///   client   kea { f1: item, f2: quantity }                    buy
    ///   server   lqn, ivf, iua, iun, kdg, ivf, iun
    ///   client   kla (empty)                                       close
    ///   server   khd { f3: 11 }
    ///
    ///   if the action is 3 (talk):
    ///   server   ioc { f4: map, f5: contextual id }
    ///   server   ios { f1: question, f2 (repeated): the answers }
    ///   client   ioy { f1: the chosen answer }
    ///   server   kld { f1: 1 }  and whatever that answer gives
    ///
    /// The iov's f1 is not a message type: it is the action id of the NPC's template, the same number
    /// that comes in its actions[]. It fits the sixty-five iov of the capture. An NPC that does not
    /// declare the action does not even offer it in the menu.
    /// </summary>
    /// <remarks>
    /// What was here before was 3.6.4.3's and used ilr, ilu, ilq, kjl, kjn, lxh and kns. Not one of
    /// those seven opcodes appears even once in the 3.6.10.10 capture.
    /// </remarks>
    public static class NpcHandler
    {
        /// <summary>Which NPC has the shop open right now, or zero.</summary>
        private static long OpenShop
        {
            get => SessionContext.State.OpenNpcShopId;
            set => SessionContext.State.OpenNpcShopId = value;
        }

        /// <summary>Which vendor it is, to know whether he sells what the client asks for.</summary>
        private static int OpenShopNpc
        {
            get => SessionContext.State.OpenNpcShopNpcId;
            set => SessionContext.State.OpenNpcShopNpcId = value;
        }

        public static bool IsShopOpen => OpenShop != 0;

        /// <summary>
        /// Whether there is an NPC conversation open right now.
        /// </summary>
        /// <remarks>
        /// The kla chain asks it to know whose is the X just pressed. Without this, a conversation's X was
        /// taken by the zaap -- which is that chain's default case -- and a kld with reason 10 went out;
        /// the one for closing a conversation is 1, so the client left the window up and there was no way
        /// out except choosing an answer.
        /// </remarks>
        public static bool IsDialogueOpen => SessionContext.State.OpenDialogueNpcId != 0;

        /// <summary>
        /// What the kamas mountain gives.
        ///
        /// The figure is not in any client data nor in the NPC's template: it is a server constant. In the
        /// capture it was collected three times and all three went up by exactly the same, from zero to
        /// 50,000,000, from 49,999,998 to 99,999,998 and from there to 149,999,998.
        /// </summary>
        private const long KamasMountainReward = 50_000_000L;

        /// <summary>
        /// The answer that pays. 70285 is "Hacerte con esos millones de kamas que no sirven a nadie" and
        /// 70286, the one next to it, leaves without collecting: the server answers the kld and nothing
        /// else.
        /// </summary>
        private const long KamasMountainReply = 70285;

        /// <summary>The most of one item a single purchase takes. A bound of ours: no capture buys near it.</summary>
        internal const long MaxPurchase = 1_000_000;

        /// <summary>
        /// The client has clicked an NPC (iov). Depending on the action, the shop or the dialogue opens.
        /// </summary>
        public static async Task InteractAsync(GameSession session, Game.NpcGenericActionRequest request)
        {
            using var context = SessionContext.Push(session);
            session.State.CloseDocument();
            var stream = session.Stream;
            if (await MarketplaceHandler.ModeAsync(session, request)) return;
            var (action, mapId, contextualId) = request;

            // An alliance's tax collector is talked to with the same iov (action 3, as in «atacar a
            // recaudador y perder») and answers with its own ion.
            if (action == Npcs.Talk && await TaxCollectorHandler.TalkAsync(stream, mapId, contextualId)) return;
            // And a prism, the same way, with its own question (iot).
            if (action == Npcs.Talk && await PrismHandler.TalkAsync(stream, mapId, contextualId)) return;
            // And a divine dimension's portal, which speaks as its NPC (DimensionPortalHandler).
            if (action == Npcs.Talk && await DimensionPortalHandler.TalkAsync(session, mapId, contextualId)) return;
            // And a contributor's statue, whose sign names its contributor (ContributorStatues): the
            // dialogue of the statue's NPC, its one sentence the sign in the player's language. Its
            // «Leave» closes like a tax collector's (TaxCollectorHandler.CloseTalkAsync).
            if (action == Npcs.Talk && ContributorStatues.ByContext(mapId, contextualId) is { } statue)
            {
                session.State.OpenActorDialogue = contextualId;
                await session.SendAsync(new Game.NpcDialogCreationEvent(mapId, checked((int)contextualId)));
                await session.SendAsync(new Game.NpcDialogQuestionEvent(statue.Message, statue.Reply != 0 ? new Game.VisibleReply[] { new(statue.Reply, []) } : [],
                    statue.ReplyText.Count > 0
                        ? [ContributorStatues.Sign(statue, session.State.Language), ContributorStatues.ReplyWords(statue, session.State.Language)]
                        : [ContributorStatues.Sign(statue, session.State.Language)]));
                return;
            }

            var npc = Npcs.Find(mapId, contextualId);
            if (npc == null)
            {
                Console.WriteLine($"[NPC] The client clicks {contextualId} on map {mapId}, " +
                                  "which is nobody here.");
                return;
            }

            if (action == Npcs.Talk && npc.NpcId == IvoryColumns.Joris && await IvoryColumns.Talk(session, mapId)) return;
            if (npc.NpcId == 8025 && mapId == SourceMemoryFlames.Map && !SourceMemoryFlames.CanReachGuira(session))
            {
                Console.WriteLine("[SourceMemory] Guira must be reached through the fire maze before speaking.");
                return;
            }

            // «Intercambiar» on an NPC who swaps things: Gobiere Trokeur's barter, not a shop.
            // «Trocar» (2) opens the same window; an NPC that also sells keeps its «Comprar» (11) for the
            // shop: the dragons' champion answers 2 with the exchange and 11 with its catalogue.
            if (NpcBarterHandler.Barters(npc.NpcId)
                && (action == Npcs.Exchange || action == Npcs.TradeCosmetics && !NpcShops.Sells(npc.NpcId)))
            {
                await NpcBarterHandler.OpenAsync(session, npc.NpcId, npc.ContextualId);
                return;
            }

            if (action == Npcs.Trade || action == Npcs.TradeCosmetics)
            {
                // Hel Munster's native client defaults to his first (trade) action even with
                // the Cours Forestiere objective active. Make the quest conversation reachable
                // through that action only while his interview is actually pending; the next
                // click after the interview opens the usual shop again.
                if (action == Npcs.Trade && npc.NpcId == 176 && mapId == 149946368L
                    && Quests.Log?.Active(1879) == true
                    && Quests.Log.ObjectiveDone(12657) == false)
                {
                    await OpenDialogAsync(session, npc, mapId);
                    return;
                }
                if (action == Npcs.Trade && npc.NpcId == 5595 && mapId == 207619076L
                    && Quests.Log?.Active(2186) == true
                    && !Quests.Log.ObjectiveDone(16624) && Equipment.HowMany(session, 23283) == 0)
                {
                    await OpenDialogAsync(session, npc, mapId);
                    return;
                }
                await OpenShopAsync(session, npc);
                return;
            }

            if (action == Npcs.Talk)
            {
                await OpenDialogAsync(session, npc, mapId);
                return;
            }

            // An estate agent's «Consultar las casas».
            if (action == EstateAgencyHandler.Action)
            {
                await EstateAgencyHandler.OpenAsync(session);
                return;
            }

            Console.WriteLine($"[NPC] Action {action} on NPC {npc.NpcId}, which is not done.");
        }

        /// <summary>The whole catalogue, in one go, which is how the real server sends it.</summary>
        private static async Task OpenShopAsync(GameSession session, Npcs.Spawn npc)
        {
            var subscribedDays = new Lazy<double>(ShopSubscriptionDays);
            var catalogue = NpcShops.CatalogueFor(npc.NpcId,
                criterion => PlayerCriteria.Met(criterion, SessionContext.State.MapId), () => subscribedDays.Value);
            if (OsatopiaSeason.IsSophrie(npc.NpcId))
                catalogue = OsatopiaSeason.CanBuyDiploma(session) ? [27203] : [];
            if (catalogue.Count == 0)
            {
                Console.WriteLine($"[NPC] {npc.NpcId} has no available shop items.");
                return;
            }

            OpenShop = npc.ContextualId;
            OpenShopNpc = npc.NpcId;

            // If this vendor charges in tokens, the client is told which the currency is. Without
            // this f3 does not travel and the client draws the price in kamas, which is the usual.
            var tokenShop = OsatopiaSeason.IsSophrie(npc.NpcId) ? OsatopiaSeason.DiplomaShop() : TokenShops.Of(npc.NpcId);
            await session.SendAsync(ShopCatalogue(npc.ContextualId, catalogue, tokenShop, npc.NpcId));

            string moneda = tokenShop == null ? "kamas" : $"token {tokenShop.TokenGid}";
            Console.WriteLine($"[NPC] Shop of {npc.NpcId}: {catalogue.Count} items, paid in {moneda}.");
        }

        internal static Game.ExchangeNpcShopStartedEvent ShopCatalogue(long seller, IEnumerable<int> gids, TokenShops.Shop? tokens, int npcId)
        {
            Game.ItemMinimalInformation Entry(int gid)
            {
                var price = tokens == null ? NpcShops.PriceOf(npcId, gid) : TokenShops.PriceOf(tokens, gid);
                var effects = Equipment.ParseEffects(NpcShops.EffectsOf(gid)).Select(ItemEffectMessages.FromCatalogue.Effect).OfType<Game.ObjectEffect>().ToArray();
                return new(gid, effects, new Game.ItemMinimalInformationComplementCaseItemToSellInNpcShop(new(price, -1, "")));
            }
            return new(gids.Select(Entry).ToArray(), seller, tokens?.TokenGid ?? 0);
        }

        private static double ShopSubscriptionDays()
            => VeteranRewards.SubscribedDays(DatabaseManager.GetSubscriptionEnd(SessionContext.Current.AccountId),
                                             DateTimeOffset.UtcNow);

        /// <summary>
        /// The dialogue window and its first question.
        ///
        /// If there is a conversation written for this NPC, it opens where it says and with the answers it
        /// says. If not, the usual is done: the template's sentence and ALL its answers at once, which is
        /// what makes Snori Nairb offer thirty-nine.
        /// </summary>
        private static async Task OpenDialogAsync(GameSession session, Npcs.Spawn npc, long mapId)
        {
            var stream = session.Stream;
            if (npc.NpcId == Church.Priest && mapId == Church.Map)
            {
                await Church.OpenAsync(session, npc);
                return;
            }

            // Is it a luminomachine? Then neither template nor written tree: what it says and what it
            // offers come from the light the floor has and the salt the player carries.
            if (npc.NpcId == Luminomachine.NpcId)
            {
                await OpenMachineAsync(stream, npc, mapId);
                return;
            }

            // And the raid chest has no tree either: what it offers depends on whether you bring treasures.
            if (npc.NpcId == RaidChest.NpcId)
            {
                await OpenChestAsync(stream, npc, mapId);
                return;
            }

            // Nor Belladona: her chess, its rules or her spite once beaten (GuildRaidEfedra).
            if (npc.NpcId == Managers.GuildRaidEfedra.Npc)
            {
                await session.SendAsync(new Game.NpcDialogCreationEvent(mapId, checked((int)npc.ContextualId)));
                var (question, replies) = Managers.GuildRaidEfedra.DialogueFor(GameState.CharacterId);
                SessionContext.State.OpenDialogueNpcId = npc.NpcId;
                SessionContext.State.OpenDialogueMapId = mapId;
                SessionContext.State.OpenDialogueMessage = question;
                await PreguntarAsync(session, question, replies);
                return;
            }

            // The kanojedo's master puch: the six levels, and then how many.
            if (npc.NpcId == Kanojedo.MasterNpc)
            {
                await OpenMasterAsync(stream, npc, mapId);
                return;
            }

            // Gargandias's altar and the titan himself (GargandiasHandler).
            if (GargandiasHandler.Owns(npc.NpcId))
            {
                await session.SendAsync(new Game.NpcDialogCreationEvent(mapId, checked((int)npc.ContextualId)));
                var (opening, choices) = GargandiasHandler.Opening(npc.NpcId);
                SessionContext.State.OpenDialogueNpcId = npc.NpcId;
                SessionContext.State.OpenDialogueMapId = mapId;
                SessionContext.State.OpenDialogueMessage = opening;
                await PreguntarAsync(session, opening, choices);
                return;
            }

            // Elmer Zenario: the guild expeditions he sends a guild into (ExpeditionHandler).
            if (ExpeditionHandler.Owns(npc.NpcId))
            {
                await session.SendAsync(new Game.NpcDialogCreationEvent(mapId, checked((int)npc.ContextualId)));
                var (question, replies) = ExpeditionHandler.Opening(session.CharacterId);
                session.State.OpenDialogueNpcId = npc.NpcId;
                session.State.OpenDialogueMapId = mapId;
                session.State.OpenDialogueMessage = question;
                await PreguntarAsync(session, question, replies);
                return;
            }

            // Chantal Inea's oath and Morry Gann's way back to neutral: what they offer is the
            // character's side, fee and last change (AlignmentHandler).
            if (AlignmentHandler.Owns(npc.NpcId))
            {
                await session.SendAsync(new Game.NpcDialogCreationEvent(mapId, checked((int)npc.ContextualId)));
                var (question, replies) = AlignmentHandler.Opening(npc.NpcId);
                SessionContext.State.OpenDialogueNpcId = npc.NpcId;
                SessionContext.State.OpenDialogueMapId = mapId;
                SessionContext.State.OpenDialogueMessage = question;
                await PreguntarAsync(session, question, replies);
                return;
            }

            // Ontoral Zo: what he offers is the day's offering as the character has it
            // (AlmanaxOfferingHandler). Other quests that only ask to come and see him still close.
            if (AlmanaxOfferingHandler.Owns(npc.NpcId))
            {
                await session.SendAsync(new Game.NpcDialogCreationEvent(mapId, checked((int)npc.ContextualId)));
                var (question, replies, texts) = AlmanaxOfferingHandler.Opening();
                // Keep the daily offering and expose the written quest branch alongside it.
                if (question == AlmanaxOfferingHandler.Welcome &&
                    NpcDialogues.For(npc.NpcId, mapId)?.Line(question)?.Choice(51739, c => SeLeOfrece(session, c)) is { } meridia
                    && SeLeOfrece(session, meridia))
                    replies = replies.Append(51739L).ToArray();
                SessionContext.State.OpenDialogueNpcId = npc.NpcId;
                SessionContext.State.OpenDialogueMapId = mapId;
                SessionContext.State.OpenDialogueMessage = question;
                await PreguntarAsync(session, question, replies, lineParameters: texts);
                await Managers.Quests.OnTalkingToAsync(session, npc.NpcId);
                Console.WriteLine($"[NPC] Dialog of {npc.NpcId}: question {question}, {replies.Length} replies (the Almanax).");
                return;
            }

            // The Dispensador de favores of a dream favour opens on what the favour is at.
            if (npc.NpcId == Managers.Dreams.FavorNpc)
            {
                await OpenFavorAsync(session, npc, mapId);
                return;
            }

            // Dhain's treasure quests done on an earlier day come back before his replies are chosen.
            TreasureHuntHandler.BeforeTalkingTo(npc.NpcId);

            // What a quest in progress asked of this NPC by just coming to see him -- a «ve a ver»,
            // an item handed over on a hello -- is done BEFORE he chooses what to say: the old
            // quests' NPC answers the hand-over with the next step's line straight away (Guemado
            // Elwapo's «Gracias por las patatas» as the sacks change hands).
            await Managers.Quests.OnTalkingToAsync(session, npc.NpcId);

            var template = Npcs.TemplateOf(npc.NpcId);
            var escrito = NpcDialogues.For(npc.NpcId, mapId);
            var primera = escrito == null ? null : OpeningFor(escrito);
            // An objective left open behind what is done, and nothing in that greeting leads to it.
            session.State.DialogueBehind = 0;
            session.State.TalkFollowing = new TalkFollowing();
            if (escrito != null && Managers.QuestHoles.Greeting(escrito, primera, mapId) is { } behind)
            {
                (primera, session.State.DialogueBehind) = behind;
                (session.State.OpenDialogueNpcId, session.State.OpenDialogueMapId) = (npc.NpcId, mapId);
            }
            // Or something he was to hand over in a talk already had, which a quest asks for now.
            else if (escrito != null && Managers.QuestHoles.OwedGift(session, escrito, primera) is { } owed) primera = owed;
            // Or the line after something he took, was paid for or gave, when the talk was shut there.
            else if (escrito != null && TalksLeft.LineFor(session, escrito, primera, mapId) is { } left) primera = left;

            if (primera == null && (template == null || template.DialogMessageId == 0))
            {
                Console.WriteLine($"[NPC] {npc.NpcId} has no dialog in its template.");
                return;
            }

            await session.SendAsync(new Game.NpcDialogCreationEvent(mapId, checked((int)npc.ContextualId)));

            long pregunta = primera?.Message ?? template!.DialogMessageId;
            long[] respuestas = primera != null
                ? LasQueTocan(session, primera, escrito, npc.NpcId)
                    .Concat(DialogueResume.Elsewhere(escrito!, primera, npc.NpcId).Select(one => one.Choice.Reply)).Distinct().ToArray()
                : SinArbolEscrito(template!);

            // And if this NPC guards a dungeon's door, his fresh entry options up front.
            //
            // Without this, a guardian without a written tree falls into SinArbolEscrito, which
            // returns THE LAST answer of the template and nothing else: Mawy Ingals declares nineteen
            // and the only thing on screen was "No.". Offer the guardian's independent entry
            // choices; DungeonHandler checks the selected item and reports a refusal in chat.
            long[] puerta = DungeonHandler.DoorReplies(npc.NpcId, mapId);
            // Unless his written tree leads to them in its own words: Tassa opens the inn's cellar
            // after «¿Puedo entrar en la bodega?», not on her «No tengo nada que decirte».
            // Nor when it opens the door with replies of its own (DialogueChoice.Door): Virgil shows the
            // three feathers before he takes the key, and the plain «Darle la llave y entrar.» would
            // let anybody past him.
            if (escrito != null && (puerta.Any(escrito.Offers) || escrito.OpensADoor)) puerta = Array.Empty<long>();
            bool doorOnly = puerta.Length > 0 && escrito == null;
            if (puerta.Length > 0)
            {
                var todas = new List<long>(puerta.Length + respuestas.Length);
                todas.AddRange(puerta);

                // After them, what his written tree says, without repeating any. Without a tree, nothing:
                // the template's last reply SinArbolEscrito falls back on is, at a door, one of the
                // guardian's own follow-ups -- the «Sí.» to his «¿Seguro...?», which agrees to nothing,
                // or Rotabla's «Retourner dans cette salle.», offered to a character who never died
                // in his dungeon. The client's cross closes the window.
                if (escrito != null)
                {
                    foreach (long r in respuestas)
                    {
                        if (!todas.Contains(r)) todas.Add(r);
                    }
                }

                respuestas = todas.ToArray();
            }

            // The keyring only while it can open the door: none in the bag, or this week's entry spent,
            // and the real game does not offer it -- written in the tree or added above. Nor the
            // key without the key.
            respuestas = DungeonHandler.WithoutShutDoors(session, npc.NpcId, mapId, respuestas);

            // A post-boss room's NPC offers its way out up front: the template's last reply was all that
            // showed, and Demena's «Dejarla tranquila...» left the winners with no «Abandonar el bastión.»
            // to pick. A written tree does not change that: Funoroshi's offers his «leave» only to a
            // character on his quest, and every other winner was shut in. One exit reply, not every copy
            // of it (Kardorim has four), and none when the tree already offers one, here or on a line
            // that a reply shown leads to: Dian thanks for the shovel before she asks who goes up.
            long[] exits = DungeonHandler.ExitReplies(npc.NpcId, mapId);
            if (exits.Length > 0 && !LeadsTo(escrito, pregunta, respuestas, exits)) respuestas = respuestas.Prepend(exits[0]).ToArray();

            long resume = DungeonHandler.ResumeReply(npc.NpcId, mapId, session.CharacterId);
            // Not from a keeper who only says to come closer: he opens nothing from there. One whose line
            // has the door but nobody can open it -- no key, no keyring -- still resumes the run.
            bool farOff = respuestas.Length == 0 && DungeonHandler.OnlySaysToComeCloser(escrito, primera);
            if (resume != 0 && !farOff && !respuestas.Contains(resume)) respuestas = respuestas.Append(resume).ToArray();

            // The keeper of a dungeon brings the party to his door, which few written conversations say.
            long call = farOff ? 0 : DungeonHandler.PartyCallReply(session, npc.NpcId, mapId, respuestas);
            if (call != 0) respuestas = respuestas.Append(call).ToArray();

            // And a jailer takes the criminals carried and sells the news of those still out.
            long[] wanted = WantedHandler.OpeningReplies(npc.NpcId, mapId);
            if (wanted.Length > 0) respuestas = wanted.Concat(respuestas.Where(r => !wanted.Contains(r))).ToArray();

            // And a banker offers the bank: his reply in front of the rest, the way the Bontarian
            // banker offers it in frame 74 of the bank capture. See BankHandler.
            var banker = Bankers.Of(npc.NpcId);
            if (banker != null && !Bankers.MayOpen(SessionContext.State.CharacterLevel))
            {
                // Under level 10 he says so, in his own words, and offers no chest.
                if (banker.Refusal != 0) pregunta = banker.Refusal;
                respuestas = respuestas.Where(r => r != banker.Consult).ToArray();
                banker = null;
            }
            else if (banker != null) respuestas = BankHandler.WithTheBankReply(banker, respuestas);

            if (IvoryExchange.Available(session, npc.NpcId, mapId, pregunta)
                && IvoryExchange.Preview(IvoryExchange.Balances(), session.State.Language) is { } preview)
            {
                await session.SendAsync(InfoMessages.Notice(preview));
            }

            // Where the conversation is going is noted. Without this the ioy that comes later cannot be
            // placed: it carries the answer's id and nothing else, not which NPC nor which sentence it
            // came from.
            SessionContext.State.OpenDialogueNpcId = npc.NpcId;
            SessionContext.State.OpenDialogueMapId = mapId;
            SessionContext.State.OpenDialogueMessage = pregunta;

            // A guardian with no written tree and no door reply left -- no key, no keyring -- says his
            // line with nothing to answer, and the client's cross closes it: PreguntarAsync's fallback,
            // his template's last reply, is Rotabla's «Retourner dans cette salle.» again.
            // A sulking NPC's line is no line of his tree: it goes as itself, with the client's own
            // «Marcharte.», not his template's last reply -- Gorco's «¡Yo no hablar a ti!» offered
            // «Tomar el pedazo de papel y darle las gracias al goblin».
            await PreguntarAsync(session, pregunta, respuestas, doorOnly && respuestas.Length == 0 ? null : template,
                                 escrito?.Line(pregunta) ?? primera, banker);

            Console.WriteLine($"[NPC] Dialog of {npc.NpcId}: question {pregunta}, " +
                              $"{Math.Max(respuestas.Length, 1)} replies" +
                              (escrito != null ? $" (written, {escrito.Lines.Count} lines)" : " (from the template)") + ".");
        }

        /// <summary>
        /// A luminomachine's window: what it has left to light and what it costs.
        /// </summary>
        /// <remarks>
        /// The machine has no conversation written anywhere and does not need one: each of its seventy-six
        /// answers says its own thing -- «Dejar 4 sales de las profundidades para iluminar la segunda
        /// franja» -- and the only thing to decide is which ones to show. That is settled by
        /// <see cref="Luminomachine.RepliesFor"/> with two numbers: how much light the floor has and how
        /// much salt whoever asks carries.
        ///
        /// Outside a raid the machine is dead. It is not that it hides: it is on the map and can be talked
        /// to, but there is no instance at all to light, so the only thing it offers is not touching it.
        /// Promising light that cannot be switched on would be worse than keeping quiet.
        /// </remarks>
        private static async Task OpenMachineAsync(NetworkStream stream, Npcs.Spawn npc, long mapId)
        {
            int floor = Luminomachines.FloorOn(mapId);
            int light = floor == 0 ? -1 : Luminomachines.LightOn(GameState.CharacterId, floor);
            // The salt is the raid's pool, not the bag (the guides): what the whole team gathered.
            int salt = (int)Math.Max(0, Managers.GuildRaidManager.SaltOf(GameState.CharacterId));

            await SessionContext.Current.SendAsync(new Game.NpcDialogCreationEvent(mapId, checked((int)npc.ContextualId)));

            long pregunta;
            long[] respuestas;

            if (light < 0)
            {
                pregunta = Luminomachine.LitMessage;
                respuestas = new[] { Luminomachine.DontTouchReply };
            }
            else
            {
                pregunta = Luminomachine.MessageAt(floor, light);
                respuestas = Lista(Luminomachine.RepliesFor(floor, light, salt));
            }

            SessionContext.State.OpenDialogueNpcId = npc.NpcId;
            SessionContext.State.OpenDialogueMapId = mapId;
            SessionContext.State.OpenDialogueMessage = pregunta;

            await PreguntarAsync(SessionContext.Current, pregunta, respuestas);

            Console.WriteLine($"[Luminomachines] Floor {floor}, light {light}, {salt} salts: " +
                              $"question {pregunta}, {respuestas.Length} replies.");
        }

        /// <summary>
        /// What a luminomachine answer does: charge the salt and raise the light.
        /// </summary>
        /// <remarks>
        /// The salt is charged BEFORE touching the light, and if the light has changed in between it is
        /// given back. With eight people on the same floor that is not a theoretical oddity: two who talk
        /// to the same machine at once both see the same offer, and the second to answer would be paying
        /// for a band that is already lit.
        /// </remarks>
        private static async Task MachineReplyAsync(GameSession session, long reply)
        {
            var elegida = Luminomachine.Read(reply);

            await CloseAsync(session);

            // Not touching it, or going off to look for more salt: both leave without paying anything.
            if (elegida == null || !elegida.Value.Buys) return;

            var compra = elegida.Value;
            if (!Managers.GuildRaidManager.SpendSalt(GameState.CharacterId, compra.Cost))
            {
                await session.SendAsync(InfoMessages.Notice(CommandTexts.Get("light.nosalt", compra.Cost)));
                return;
            }

            int luz = Luminomachines.Deposit(GameState.CharacterId, compra.Floor, compra.From, compra.To);
            if (luz < 0)
            {
                Managers.GuildRaidManager.RefundSalt(GameState.CharacterId, compra.Cost);
                await session.SendAsync(InfoMessages.Notice(CommandTexts.Get("light.changed")));
                return;
            }

            await session.SendAsync(InfoMessages.Notice(CommandTexts.Get("light.lit", compra.Floor, luz, compra.Cost)));
            await GuildRaidHandler.TellRunningStateAsync(GameState.CharacterId);
            await Managers.GuildRaidLights.MachineUsedAsync(GameState.CharacterId, compra.Floor);
        }

        /// <summary>
        /// The raid chest: dropping the treasures, getting closer, or turning back.
        /// </summary>
        /// <remarks>
        /// Dropping the treasures only comes up when some are carried, for the same reason as at the
        /// machine. And outside a raid the chest belongs to nobody: there is no score to raise nor raid to
        /// finish, so the only thing it offers is stepping back.
        /// </remarks>
        private static async Task OpenChestAsync(NetworkStream stream, Npcs.Spawn npc, long mapId)
        {
            long who = GameState.CharacterId;
            long score = Managers.RaidChests.ScoreOf(who);
            var traidos = score < 0 ? new Dictionary<int, int>() : Managers.RaidTreasures.InTheBag();

            await SessionContext.Current.SendAsync(new Game.NpcDialogCreationEvent(mapId, checked((int)npc.ContextualId)));

            await PreguntaDelCofreAsync(stream, npc, mapId, score, traidos.Count > 0);

            Console.WriteLine($"[Raids] Chest of map {mapId}: {score} points, " +
                              $"{traidos.Count} kinds of treasure on top.");
        }

        /// <summary>The chest's first screen, which is put up again after dropping.</summary>
        private static async Task PreguntaDelCofreAsync(NetworkStream stream, Npcs.Spawn npc, long mapId,
                                                        long score, bool carrying)
        {
            long[] respuestas = score < 0
                ? new[] { RaidChest.StepBack }
                : Lista(RaidChest.FirstReplies(carrying));

            SessionContext.State.OpenDialogueNpcId = npc.NpcId;
            SessionContext.State.OpenDialogueMapId = mapId;
            SessionContext.State.OpenDialogueMessage = RaidChest.Vibrating;

            await PreguntarAsync(SessionContext.Current, RaidChest.Vibrating, respuestas);
        }

        /// <summary>
        /// What each answer of the chest does.
        /// </summary>
        /// <remarks>
        /// What REALLY leaves the bag is charged, not what was offered: between the window opening and the
        /// answer arriving, a stack may have gone somewhere else, and scoring what was not delivered would
        /// be scoring thin air.
        /// </remarks>
        private static async Task ChestReplyAsync(NetworkStream stream, long reply)
        {
            long who = GameState.CharacterId;
            long mapa = SessionContext.State.OpenDialogueMapId;
            var npc = CofreDelMapa(mapa);

            if (reply == RaidChest.DropTreasures)
            {
                var traidos = Managers.RaidTreasures.InTheBag();
                var entregados = new Dictionary<int, int>();
                foreach (var kv in traidos)
                {
                    if (await Managers.Equipment.TakeAsync(SessionContext.Current, kv.Key, kv.Value))
                    {
                        entregados[kv.Key] = kv.Value;
                    }
                }

                long ahora = Managers.RaidChests.Drop(who, entregados);
                if (ahora >= 0) await GuildRaidHandler.TellRunningStateAsync(who);
                if (entregados.Count == 0 || ahora < 0)
                {
                    await DecirleAsync(CommandTexts.Get("chest.gone"));
                }
                else
                {
                    long cuantos = 0;
                    foreach (var kv in entregados) cuantos += kv.Value;
                    await DecirleAsync(CommandTexts.Get("chest.dropped", cuantos,
                                                                Managers.RaidTreasures.Worth(entregados), ahora));
                }

                // And the window stays up, now without the drop option: the normal thing after emptying
                // the bag is getting closer to the chest, not having to talk to it again.
                if (npc != null)
                {
                    await PreguntaDelCofreAsync(stream, npc, mapa, Managers.RaidChests.ScoreOf(who), false);
                    return;
                }
            }
            else if (reply == RaidChest.Approach)
            {
                SessionContext.State.OpenDialogueMessage = RaidChest.Warning;
                await PreguntarAsync(SessionContext.Current, RaidChest.Warning, Lista(RaidChest.WarningReplies()));
                return;
            }
            else if (reply == RaidChest.TakeAndRun)
            {
                var raid = Managers.GuildRaidManager.RaidOf(who);
                int cual = raid?.RaidId ?? 0;

                await CloseAsync(SessionContext.Current);

                // The Gigalodón comes out for whoever takes the chest (the guides); the raid ends
                // with its fight. Only where there is no Gigalodón to fight does taking it end the raid.
                if (cual == Raids.Gigalodon)
                {
                    await Managers.GuildRaidManager.StartGigalodonAsync(stream, who, mapa);
                    return;
                }

                long guild = raid?.GuildId ?? 0;
                long puntos = await Managers.RaidChests.TakeAsync(who);
                if (puntos <= 0)
                {
                    await DecirleAsync(CommandTexts.Get("chest.taken.none"));
                    return;
                }

                int puesto = Managers.GuildStore.PlaceOf(guild, cual, DateTimeOffset.UtcNow);
                await DecirleAsync(CommandTexts.Get("chest.taken", puntos, puesto,
                                                            Jondo.Unity.World.Content.Raids.Of(cual)?.Name ?? ""));
                return;
            }

            await CloseAsync(SessionContext.Current);
        }

        /// <summary>
        /// The master puch: the first screen, with the six levels.
        /// </summary>
        /// <remarks>
        /// Measured in the Hipermago capture on the Amakna kanojedo: ioc, and an ios with 54965 and the six
        /// level answers, from 200 to 1, in that order.
        /// </remarks>
        private static async Task OpenMasterAsync(NetworkStream stream, Npcs.Spawn npc, long mapId)
        {
            await SessionContext.Current.SendAsync(new Game.NpcDialogCreationEvent(mapId, checked((int)npc.ContextualId)));

            SessionContext.State.OpenDialogueNpcId = npc.NpcId;
            SessionContext.State.OpenDialogueMapId = mapId;
            SessionContext.State.OpenDialogueMessage = Kanojedo.FirstMessage;

            await PreguntarAsync(SessionContext.Current, Kanojedo.FirstMessage, Lista(Kanojedo.LevelReplies));
            Console.WriteLine($"[Kanojedo] The master of map {mapId} offers his six levels.");
        }

        /// <summary>
        /// The Dispensador de favores: his offer while the favour of the room is to be chosen --
        /// 59655 "La suerte te sonríe...", with "Acepto el favor." and "No, gracias." -- and once
        /// it is chosen 59657, "La suerte ya te ha sonreído. No puedo hacerte otro favor por ahora.",
        /// with no reply but the client's own way out. The lines and their replies are his
        /// template's; which goes with which is the tree in content/npcs/dialogues.json.
        /// </summary>
        private static async Task OpenFavorAsync(GameSession session, Npcs.Spawn npc, long mapId)
        {
            var escrito = NpcDialogues.For(npc.NpcId, mapId);
            long pregunta = DreamHandler.FavorPending(session.CharacterId) ? Managers.Dreams.FavorOfferMessage : Managers.Dreams.FavorGivenMessage;
            var linea = escrito?.Line(pregunta);
            long[] respuestas = linea != null ? LasQueTocan(session, linea) : Array.Empty<long>();

            await session.SendAsync(new Game.NpcDialogCreationEvent(mapId, checked((int)npc.ContextualId)));

            session.State.OpenDialogueNpcId = npc.NpcId;
            session.State.OpenDialogueMapId = mapId;
            session.State.OpenDialogueMessage = pregunta;

            await PreguntarAsync(session, pregunta, respuestas, null, linea);
            Console.WriteLine($"[Dreams] The Dispensador de favores says {pregunta}, {respuestas.Length} replies.");
        }

        /// <summary>
        /// What each answer of the master puch does.
        /// </summary>
        /// <remarks>
        /// A level leads to the second screen, whose four «Entrenarte con N» answers carry the parameter
        /// 905 they carry in the capture -- and the back one does not --. A count opens the fight at once:
        /// in the capture, after the ioy come the kld and the same burst as when stepping on a group, with
        /// a group id that was not on the map. And that is how it is done: the group is composed and not
        /// put on the map.
        /// </remarks>
        private static async Task MasterReplyAsync(NetworkStream stream, long reply)
        {
            long mapa = SessionContext.State.OpenDialogueMapId;
            if (mapa == 0) mapa = SessionContext.State.MapId;

            int nivel = Kanojedo.LevelIndexOf(reply);
            if (nivel >= 0)
            {
                var parametros = new Dictionary<long, IReadOnlyList<long>>();
                var cuentas = Kanojedo.CountReplies(nivel);
                for (int i = 0; i < Kanojedo.MostPuchs; i++)
                {
                    parametros[cuentas[i]] = new[] { Kanojedo.ReplyParameter };
                }

                SessionContext.State.OpenDialogueMessage = Kanojedo.MessageFor(nivel);
                await SendQuestionAsync(SessionContext.Current, Kanojedo.MessageFor(nivel), Lista(cuentas), parametros);
                return;
            }

            if (Kanojedo.IsBack(reply))
            {
                SessionContext.State.OpenDialogueMessage = Kanojedo.FirstMessage;
                await PreguntarAsync(SessionContext.Current, Kanojedo.FirstMessage, Lista(Kanojedo.LevelReplies));
                return;
            }

            await CloseAsync(SessionContext.Current);

            var pedido = Kanojedo.ReadCount(reply);
            if (pedido == null) return;

            int level = Kanojedo.LevelAt(pedido.Value.LevelIndex);
            var elegidos = Kanojedo.Pick(level, pedido.Value.Count);
            var grupo = Managers.MobSpawnManager.ComposeOffMap(elegidos);
            if (grupo == null)
            {
                Console.WriteLine($"[Kanojedo] There are no puchs with a grade at level {level}.");
                return;
            }

            Console.WriteLine($"[Kanojedo] Session at level {level} with {elegidos.Count} puch(s): " +
                              string.Join(", ", elegidos.Select(e => e.Monster)) + ".");
            await FightHandler.InitiateFightFromMobCollision(stream, grupo, mapa);
        }

        /// <summary>The chest placed on a map, to ask it again.</summary>
        private static Npcs.Spawn CofreDelMapa(long mapId)
        {
            foreach (var puesto in Npcs.Of(mapId))
            {
                if (puesto.NpcId == RaidChest.NpcId) return puesto;
            }

            return null;
        }

        /// <summary>A list of answers as the array the frame expects.</summary>
        private static long[] Lista(IReadOnlyList<long> respuestas)
        {
            var fuera = new long[respuestas.Count];
            for (int i = 0; i < respuestas.Count; i++) fuera[i] = respuestas[i];
            return fuera;
        }

        /// <summary>An information line, which is where what has no window of its own is told.</summary>
        private static Task DecirleAsync(string text) => SessionContext.Current.SendAsync(InfoMessages.Notice(text));

        /// <summary>
        /// Whether a way out of the room is among the replies shown, or on a line of the written tree one
        /// of them leads to. Only through replies the player is shown: a way out kept for somebody on a
        /// quest does not count for the others.
        /// </summary>
        internal static bool LeadsTo(NpcDialogue? tree, long message, long[] shown, long[] exits)
        {
            if (shown.Any(exits.Contains)) return true;
            if (tree == null) return false;

            var seen = new HashSet<long> { message };
            var ahead = new Queue<long>((tree.Line(message)?.Choices ?? Array.Empty<DialogueChoice>())
                .Where(choice => choice.Next != 0 && shown.Contains(choice.Reply)).Select(choice => choice.Next));
            while (ahead.Count > 0)
            {
                if (!seen.Add(ahead.Peek())) { ahead.Dequeue(); continue; }
                foreach (var choice in tree.Line(ahead.Dequeue())?.Choices ?? Array.Empty<DialogueChoice>())
                {
                    if (exits.Contains(choice.Reply)) return true;
                    if (choice.Next != 0) ahead.Enqueue(choice.Next);
                }
            }
            return false;
        }

        /// <summary>
        /// The room a written line's resume reply goes back to, as the line's «#1», when the line's
        /// text names a map there; null otherwise.
        /// </summary>
        internal static IReadOnlyList<string>? ResumeRoomNamed(GameSession session, long pregunta, Jondo.Unity.World.Content.DialogueLine frase, int npcId)
        {
            if (Managers.LinePlaceholders.KindFor(pregunta, npcId) != Managers.LinePlaceholders.Kind.Map) return null;
            long mapa = session.State.OpenDialogueMapId != 0 ? session.State.OpenDialogueMapId : session.MapId;
            foreach (var choice in frase.Choices)
            {
                if (choice.Door != Jondo.Unity.World.Content.DialogueChoice.ResumeDoor) continue;
                long room = DungeonHandler.ResumeRoomFor(session, choice.Dungeon, mapa, npcId);
                if (room != 0) return new[] { room.ToString(System.Globalization.CultureInfo.InvariantCulture) };
            }
            return null;
        }

        /// <summary>
        /// Sends a question with its answers, and makes sure there is at least one.
        /// </summary>
        /// <remarks>
        /// A DIALOGUE WITH NO ANSWERS CANNOT BE CLOSED. When the list goes empty, the client draws a
        /// «Marcharte.» by itself, and that button does NOT send the ioy: the window stays up and there is
        /// no way out but reconnecting. It shows with the angry Bontarian, who has a message and zero
        /// answers in his template.
        ///
        /// So at least one real answer always goes, because a real answer does send the ioy and then we
        /// answer with the kld that closes. It is here and not in the two places that ask because now
        /// there are two: the first sentence and each of the ones that follow.
        /// </remarks>
        private static async Task PreguntarAsync(GameSession session, long pregunta, long[] respuestas,
                                                 Npcs.Template? plantilla = null,
                                                 Jondo.Unity.World.Content.DialogueLine? frase = null,
                                                 Bankers.Banker? banker = null,
                                                 IReadOnlyList<string>? lineParameters = null)
        {
            // The hours until the daily quests come back: the tired dopeuls' «vuelve dentro de #1 hora/s».
            // It goes first: that #1 is a number, never the character's name.
            if ((lineParameters == null || lineParameters.Count == 0) && frase?.HoursToDailyReset == true)
                lineParameters = new[] { HoursToDailyReset(DateTime.Now).ToString(System.Globalization.CultureInfo.InvariantCulture) };

            // A written line that names the character carries his name (Curro's 20681).
            if ((lineParameters == null || lineParameters.Count == 0) && frase?.NamesTheCharacter == true)
                lineParameters = new[] { SessionContext.State.CharacterName ?? "" };

            // A line that names a map («$map#1», the Source keepers' «mapa#1») names the room its
            // resume reply goes back to: «*un lugar aparece en tu mente: mapa#1 *» before «Regresar a
            // este lugar». Inferred from the texts: no capture shows what the keepers send there.
            if ((lineParameters == null || lineParameters.Count == 0) && frase != null && banker == null)
                lineParameters = ResumeRoomNamed(session, pregunta, frase, plantilla?.Id ?? session.State.OpenDialogueNpcId);

            // Any other line's «#1», read off its own text: the character's name, breed or level
            // (Hal Ylanza's «¡Te doy la bienvenida, #1!» went out with an empty gap). A banker's
            // greeting is his fee and goes its own way below.
            if ((lineParameters == null || lineParameters.Count == 0) && banker == null)
                lineParameters = Managers.LinePlaceholders.For(pregunta,
                    plantilla?.Id ?? SessionContext.State.OpenDialogueNpcId);

            // A written line with nothing to offer this character -- none written, or none his -- gets
            // the client's own «Marcharte.»: his last reply would be somebody else's words, Otomai's
            // apprentice saying «Ir a ver al maestro cazador» when the beast is coming, Chronokwartz
            // «Aceptar el trato» to a Xelor with her cards still to find. Its #1 still goes with it.
            if (respuestas.Length == 0 && frase != null)
            {
                await SendQuestionAsync(session, pregunta, [], lineParameters: lineParameters);
                return;
            }

            if (respuestas.Length == 0)
            {
                // One of his own, if he has any. The client resolves an answer's text from the template
                // OF THE NPC it is talking to, so sending one that NPC does not declare draws a blank
                // button: it is what came out with the angry Brakmarian.
                //
                // And if he has none, nothing is made up: the empty list is sent and the client draws
                // its own «Marcharte.». Getting out of there is the X's job, which is now served.
                respuestas = plantilla != null && plantilla.Replies.Length > 0
                    ? new[] { plantilla.Replies[^1] }
                    : Array.Empty<long>();
            }

            if (respuestas.Length == 0)
            {
                await SendQuestionAsync(session, pregunta, []);
                return;
            }

            // The numbers some answers carry inside, if the written tree says so: those of the choice
            // this character is shown, for a reply the line writes twice. Klasmor's door replies hand
            // «Criptología» over (34, its «!») and go again without it once it is done; the first
            // one's numbers drew the «!» for a quest that could not be taken.
            Dictionary<long, IReadOnlyList<long>>? parametros = null;
            Dictionary<long, IReadOnlyList<IReadOnlyList<long>>>? arguments = null;
            if (frase != null)
            {
                foreach (long respuesta in respuestas)
                {
                    var opcion = frase.Choice(respuesta, choice => SeLeOfrece(session, choice));
                    if (opcion == null || opcion.Parameters.Count == 0) continue;
                    parametros ??= new Dictionary<long, IReadOnlyList<long>>();
                    parametros[opcion.Reply] = opcion.Parameters;
                    if (opcion.ParameterArgs.Count == 0) continue;
                    arguments ??= new Dictionary<long, IReadOnlyList<IReadOnlyList<long>>>();
                    arguments[opcion.Reply] = opcion.ParameterArgs;
                }
            }

            // A banker's greeting says the fee -- "te costará #1 kamas" -- and his bank reply
            // carries effect 196: ios f3 "1397" and f2 { f1: 63535, f3 { f1: 196 } }, frame 74.
            if (banker != null)
            {
                parametros ??= new Dictionary<long, IReadOnlyList<long>>();
                parametros[banker.Consult] = BankHandler.ConsultReplyEffects;

                lineParameters = BankHandler.GreetingParameters(AccountOnServer.Of(session));
            }

            // A line that names somebody -- «Haré esta ofrenda en tu nombre, #1» -- carries the name,
            // and its replies keep what their effects act on (the quest a «?» reply starts).
            await SendQuestionAsync(session, pregunta, respuestas, parametros, arguments, lineParameters);
        }

        internal static Task SendQuestionAsync(GameSession session, long question, long[] replies,
            IReadOnlyDictionary<long, IReadOnlyList<long>>? effects = null,
            IReadOnlyDictionary<long, IReadOnlyList<IReadOnlyList<long>>>? arguments = null,
            IReadOnlyList<string>? lineParameters = null)
        {
            Game.VisibleReply Visible(long reply)
            {
                if (effects == null || !effects.TryGetValue(reply, out var ids)) return new(checked((int)reply), []);
                IReadOnlyList<IReadOnlyList<long>>? args = null;
                arguments?.TryGetValue(reply, out args);
                return new(checked((int)reply), ids.Select((id, i) => new Game.ActionInformation(checked((int)id),
                    args != null && i < args.Count ? args[i].Select(n => checked((int)n)).ToArray() : [])).ToArray());
            }
            session.State.LastNpcQuestion = question;
            session.State.LastNpcReplies = replies.ToList();
            return session.SendAsync(new Game.NpcDialogQuestionEvent(checked((int)question), replies.Select(Visible).ToArray(), lineParameters ?? []));
        }

        /// <summary>The whole hours, rounded up, until the next daily turn (QuestResets), at least one.</summary>
        public static int HoursToDailyReset(DateTime now)
        {
            var next = Jondo.Unity.World.Quests.QuestResets.Daily(now).AddDays(1);
            return Math.Max(1, (int)Math.Ceiling((next - now).TotalHours));
        }

        /// <summary>
        /// The player has closed the window with the X (kla).
        /// </summary>
        /// <remarks>
        /// Without this the X closed nothing. The opcode was not even declared, so the packet fell into the
        /// unknown branch and the server did not answer; the client keeps the window up until the kld
        /// arrives. With the NPCs that offer no answer -- the angry Brakmarian, the angry Bontarian -- that
        /// left the player locked in the conversation with no way out but reconnecting.
        ///
        /// It comes up 192 times in the 401 captures and always empty: it does not say which NPC it comes
        /// from, so whatever was open is closed, which is the only thing there can be.
        /// </remarks>
        public static Task CloseAsync(NetworkStream stream) => CloseAsync(SessionContext.Current);

        /// <summary>
        /// Closes the open conversation, without needing a message from the client.
        /// </summary>
        /// <remarks>
        /// The client does not close the window by itself: in the capture of talking to an NPC it sends
        /// NOTHING at the end, it waits for the server's kld. That is why a conversation the server
        /// considered finished without sending it stayed stuck on screen and the cross did not remove it
        /// either -- it is not that the cross failed, it was also waiting for the kld.
        ///
        /// Any place that ends the conversation on its own needs it, like a dungeon guardian who accepts
        /// the key and puts you inside.
        /// </remarks>
        /// <summary>The reply of a gate statue being talked to: the dialogue closed and the player taken through. False otherwise.</summary>
        private static async Task<bool> StatueGateAsync(GameSession session, long reply)
        {
            var state = session.State;
            if (state.OpenActorDialogue == 0) return false;
            var gate = ContributorStatues.ByContext(state.MapId, state.OpenActorDialogue);
            if (gate == null || gate.Reply == 0 || gate.Reply != reply || gate.ToMap == 0) return false;
            state.OpenActorDialogue = 0;
            await CloseAsync(session);
            if (state.IsInFight) return true;
            Console.WriteLine($"[Statues] {state.CharacterName} goes through {gate.Login}'s gate to map {gate.ToMap}.");
            await TeleportHandler.ToMapAsync(session, gate.ToMap, gate.ToCell);
            return true;
        }

        public static async Task CloseAsync(GameSession session)
        {
            using var context = SessionContext.Push(session);
            var waiting = session.State.OpenDialogueNpcId == Church.Priest ? Church.Cancel(session) : null;
            CerrarConversacion();
            await session.SendAsync(new Game.DialogLeaveEvent(Game.DialogType.DialogDialog));
            await CriterionActors.ReleaseHeldAsync(session);
            if (waiting != null) await CloseAsync(waiting);
        }

        /// <summary>
        /// The answers of a sentence this character should see.
        /// </summary>
        /// <remarks>
        /// An answer that belongs to a quest is not offered to whoever does not carry it, and one that
        /// belongs to a step is not offered before being at that step. The written tree says so; here
        /// only the character's journal is asked.
        /// </remarks>
        /// <summary>
        /// The line a written conversation opens on for this character: by where his quests stand
        /// and by his class (see <see cref="Jondo.Unity.World.Content.DialogueOpening"/>).
        /// </summary>
        internal static DialogueLine? OpeningFor(Jondo.Unity.World.Content.NpcDialogue escrito)
        {
            // An NPC still sulking at a wrong reply says so, with whatever the tree lets answer to it:
            // the guard of the shrine offers a sacrifice there (NpcSulks). Not the reply that began the
            // sulk, which on Rimanda's line would only begin it again.
            if (escrito.SulkLine != 0 && Managers.NpcSulks.Sulking(SessionContext.State.CharacterId, escrito.NpcId))
                return escrito.Line(escrito.SulkLine) is { } sulking
                    ? sulking.WithChoices([.. sulking.Choices.Where(choice => choice.Sulks == 0)])
                    : new DialogueLine { Message = escrito.SulkLine };

            return OpeningsFor(escrito).Select(one => one.Line).FirstOrDefault() ?? escrito.First();
        }

        /// <summary>The openings of a conversation that hold for this character, the one he is greeted with first.</summary>
        internal static IReadOnlyList<(DialogueOpening Opening, DialogueLine Line)> OpeningsFor(Jondo.Unity.World.Content.NpcDialogue escrito)
        {
            var diario = SessionContext.State.Quests;
            return LineFor(escrito, (breed, active, finished, onStep, objectiveDone) =>
                escrito.OpeningsThatHold(breed, active, finished, onStep, objectiveDone,
                                         quest => diario != null && diario.CanStart(quest, out _),
                                         item => Managers.Equipment.HowMany(SessionContext.Current, item) > 0,
                                         criterion => Managers.PlayerCriteria.Met(criterion, SessionContext.State.MapAsked),
                                         SessionContext.State.MapAsked == SessionContext.State.MapId ? SessionContext.State.CellId : -1,
                                         element => SessionContext.State.ElementsUsed.Contains(element)).ToList());
        }

        /// <summary>What an opening or a push comes to for this character, with his journal asked.</summary>
        private static T LineFor<T>(Jondo.Unity.World.Content.NpcDialogue escrito,
            Func<int, Func<int, bool>, Func<int, bool>, Func<int, int, bool>, Func<int, int, bool>, T> pick)
        {
            var diario = SessionContext.State.Quests;
            if (diario == null) return pick(SessionContext.State.Breed, _ => false, _ => false, (_, _) => false, (_, _) => false);
            return pick(SessionContext.State.Breed,
                diario.Active,
                diario.Finished,
                (mision, paso) => diario.Run(mision)?.StepId == paso,
                (mision, objetivo) => diario.ObjectiveDone(objetivo));
        }

        /// <summary>
        /// What an NPC on the character's map says on his own once a step of a quest is done: the
        /// guided tutorial's voice presents the class's god as soon as the first steps are walked.
        /// The capture has idz 3226 and then, with no iov between, ioc and ios 60333.
        /// </summary>
        public static async Task PushAfterStepAsync(GameSession session, int stepId)
        {
            using var context = SessionContext.Push(session);
            var stream = session.Stream;
            long mapId = SessionContext.State.MapId;
            foreach (var puesto in Npcs.Of(mapId))
            {
                var escrito = NpcDialogues.For(puesto.NpcId, mapId);
                if (escrito == null || escrito.Pushes.Count == 0) continue;

                foreach (var push in escrito.Pushes)
                {
                    if (push.AfterStep != stepId) continue;
                    long message = push.Line.MessageFor(SessionContext.State.Breed);
                    if (message == 0) continue;
                    var line = escrito.Line(message) ?? new DialogueLine { Message = message };

                    // The stagings around the line: the tutorial's camera on the god's statue.
                    await Managers.MapStagings.PlayAsync(session, push.StagingsBefore);
                    await session.SendAsync(new Game.NpcDialogCreationEvent(mapId, checked((int)puesto.ContextualId)));
                    SessionContext.State.OpenDialogueNpcId = puesto.NpcId;
                    SessionContext.State.OpenDialogueMapId = mapId;
                    SessionContext.State.OpenDialogueMessage = message;
                    await PreguntarAsync(session, message, LasQueTocan(session, line), Npcs.TemplateOf(puesto.NpcId), line);
                    await Managers.MapStagings.PlayAsync(session, push.Stagings);
                    Console.WriteLine($"[NPC] {puesto.NpcId} speaks after step {stepId}: question {message}.");
                    return;
                }
            }
        }

        /// <summary>
        /// An NPC of the map who walks in now (jsn) and opens his conversation (ioc, ios), as
        /// Ganymed does in the combat room once Master Darmas has been told the fight is won.
        /// </summary>
        /// <summary>Whoever a reply brings in: its «showsNpc» and the «alsoShows» with it.</summary>
        private static async Task ComeInAsync(DialogueChoice choice)
        {
            var session = SessionContext.Current;
            await ComesInAsync(session, choice.ShowsNpc);
            foreach (int npc in choice.AlsoShows) await ComesInAsync(session, npc);
        }

        /// <summary>
        /// Remove every explicitly named placement whose criterion now hides it, for this
        /// character only. A continuing conversation must show its changed scene immediately.
        /// </summary>
        private static async Task HideNpcsAsync(GameSession session, DialogueChoice choice)
        {
            using var context = SessionContext.Push(session);
            long map = session.State.OpenDialogueMapId;
            if (choice.HidesNpcs.Count == 0 || map == 0 || map != session.MapId || session.State.IsInFight)
                return;
            var ids = choice.HidesNpcs.ToHashSet();
            var gone = Npcs.Of(map).Where(s => ids.Contains(s.NpcId) && !Npcs.VisibleNow(s))
                .Select(s => s.ContextualId).Distinct().ToArray();
            foreach (long actor in gone)
                await session.SendAsync(new Game.ContextRemoveElementEvent(actor));
        }

        /// <summary>
        /// An NPC upset into leaving: off the character's map at once, and back on it when the
        /// minutes are over, for a character who waited there. Any other finds it on coming in.
        /// </summary>
        private static async Task WalksOffAsync(GameSession session, long map, int npcId, int minutes)
        {
            foreach (var spawn in Npcs.Of(map).Where(s => s.NpcId == npcId))
                await session.SendAsync(new Game.ContextRemoveElementEvent(spawn.ContextualId));
            _ = ComesBackAsync();

            async Task ComesBackAsync()
            {
                await Task.Delay(TimeSpan.FromMinutes(minutes) + TimeSpan.FromSeconds(1));
                if (!session.IsInWorld || !session.HasTransport || session.MapId != map || session.State.IsInFight) return;
                await ComesInAsync(session, npcId, includeQuestActors: true);
            }
        }

        /// <summary>An NPC of this map comes in, for this character (jsn), without a word.</summary>
        public static async Task ComesInAsync(GameSession session, int npcId, bool includeQuestActors = false)
        {
            using var context = SessionContext.Push(session);
            long mapId = session.MapId;
            var spawn = Npcs.OnMap(mapId).FirstOrDefault(s => s.NpcId == npcId);
            if (spawn == null || (!includeQuestActors && CriterionActors.FollowsQuestState(spawn))) return;
            await session.SendAsync(MapActorMessages.NpcShown(spawn, mapId));
        }

        private static async Task ComesInAndSpeaksAsync(GameSession session, int npcId, long thenLine = 0)
        {
            var stream = session.Stream;
            long mapId = session.MapId;
            // Coming in is appearing: one who hides until then (Ramy in the conduits of the palace's
            // kitchen) stands on the map for nobody before his entrance.
            var spawn = Npcs.OnMap(mapId).FirstOrDefault(s => s.NpcId == npcId)
                        ?? (thenLine != 0 ? Npcs.Of(mapId).FirstOrDefault(s => s.NpcId == npcId) : null);
            if (spawn == null)
            {
                Console.WriteLine($"[NPC] {npcId} was to come in on {mapId} and is not there for this character.");
                return;
            }

            await session.SendAsync(MapActorMessages.NpcShown(spawn, mapId));

            var escrito = NpcDialogues.For(npcId, mapId);
            var line = escrito == null ? null : thenLine != 0 ? escrito.Line(thenLine) : OpeningFor(escrito);
            if (escrito != null && thenLine == 0 && Managers.QuestHoles.Greeting(escrito, line, mapId) is { } behind)
                (line, session.State.DialogueBehind) = behind;
            if (line == null) return;

            await session.SendAsync(new Game.NpcDialogCreationEvent(mapId, checked((int)spawn.ContextualId)));
            SessionContext.State.OpenDialogueNpcId = npcId;
            SessionContext.State.OpenDialogueMapId = mapId;
            SessionContext.State.OpenDialogueMessage = line.Message;
            await PreguntarAsync(session, line.Message, LasQueTocan(session, line, escrito, npcId), Npcs.TemplateOf(npcId), line);
            await Managers.Quests.OnTalkingToAsync(session, npcId);
            Console.WriteLine($"[NPC] {npcId} comes in and speaks: question {line.Message}.");
        }

        /// <summary>
        /// Whether one choice is offered to the character of the session: the filter of
        /// <see cref="LasQueTocan"/> for a single choice, so that a reply a line offers twice --
        /// once for a quest, once for everybody -- is read as the one that was on screen.
        /// </summary>
        internal static bool SeLeOfrece(Jondo.Unity.World.Content.DialogueChoice choice)
            => SeLeOfrece(SessionContext.Current, choice);

        private static bool SeLeOfrece(GameSession session, DialogueChoice choice)
            => ChoiceBlocker(session, choice, session.State.OpenDialogueNpcId) == null;

        internal static string? DialogueDebugBlocker(DialogueChoice choice, int npcId)
            => SessionContext.State.Quests == null
                ? (HasTradeCurrency(choice) ? null : "trade (currency unavailable)")
                : ChoiceBlocker(SessionContext.Current, choice, npcId);

        // A second character, at least an Adepte des Douleurs. The side and
        // order rank are read from the helper's own record.
        private static bool IsRitualAdept(GameSession speaker, GameSession helper)
        {
            if (speaker.CharacterId == helper.CharacterId || helper.State.CellId is not (341 or 343) || helper.State.IsInFight)
                return false;
            return HasRitualRank(helper, "Ps=2&(Pr=26|Pr=27|Pr=28)");
        }

        private static bool HasRitualRank(GameSession helper, string criterion)
        {
            using var context = SessionContext.Push(helper);
            return Managers.PlayerCriteria.Met(criterion, helper.State.MapId);
        }

        // A separate Brakmarian must be standing opposite Oto. Evaluate side and
        // rank in the guard's session rather than using the quest owner's alignment.
        private static bool IsSabineGuard(GameSession speaker, GameSession guard)
        {
            if (speaker.CharacterId == guard.CharacterId || guard.State.CellId != 388 || guard.State.IsInFight)
                return false;
            using var context = SessionContext.Push(guard);
            return Managers.PlayerCriteria.Met("Ps=2&Pa>9", guard.State.MapId);
        }

        internal static string? ChoiceBlocker(GameSession session, DialogueChoice choice, int npcId, bool anywhere = false)
            => Blocker(session, choice, npcId, anywhere) is { } blocker && !Managers.QuestHoles.Reopens(session, choice, npcId) ? blocker : null;

        /// <summary>What a reply asks of this very moment: who stands where on the map, a gate held open.</summary>
        private static string? MomentBlocker(GameSession session, DialogueChoice choice)
        {
            // The quest holder can also be the smithmagus.
            if (choice.Quest == 324 && choice.Reply == 6066 &&
                !SessionRegistry.OnMap(session.State.MapId).Any(p =>
                    p.State.CellId == 330 && !p.State.IsInFight && p.State.JobLevel(44) >= 176))
                return "missing smithmagus";
            if (choice.Quest == 323 && choice.Reply == 63596)
            {
                var circle = SessionRegistry.OnMap(session.State.MapId)
                    .Where(p => p.State.CellId is 341 or 343 && !p.State.IsInFight).ToArray();
                if (!circle.Any(p => HasRitualRank(p, "Ps=2&(Pr=26|Pr=27|Pr=28)")) ||
                    !circle.Any(p => HasRitualRank(p, "Ps=2&(Pr=31|Pr=32|Pr=33)")))
                    return "missing exorcist";
            }
            if (choice.Quest == 320 && choice.Reply == 63926 &&
                !SessionRegistry.OnMap(session.State.MapId).Any(player => IsRitualAdept(session, player)))
                return "missing ritual adept";
            if (choice.Quest == 252 && choice.Reply == 64626 &&
                !SessionRegistry.OnMap(session.State.MapId).Any(player => IsSabineGuard(session, player)))
                return "missing Brakmar guard";
            if (choice.RequiresOpenElement != 0 && !Managers.InteractiveTriggers.TargetsOn(session.State.MapId)
                .Any(target => target.Target.Element == choice.RequiresOpenElement && target.State == Managers.InteractiveTriggers.OpenState))
                return "gate closed";
            if (choice.OtherPlayerCell >= 0 && !SessionRegistry.OnMap(session.State.MapId)
                .Any(other => other.State.CharacterId != session.State.CharacterId &&
                    !other.State.IsInFight && other.State.CellId == choice.OtherPlayerCell))
                return "another player must stand on cell " + choice.OtherPlayerCell;
            return null;
        }

        /// <summary>Why a reply is not offered, or null when it is.</summary>
        /// <param name="anywhere">Asked from afar, as the mark over an NPC is: what hangs on where
        /// the character, somebody else or a gate stands this very moment is taken as met.</param>
        internal static string? Blocker(GameSession session, DialogueChoice choice, int npcId, bool anywhere = false)
        {
            if (!anywhere && MomentBlocker(session, choice) is { } moment) return moment;
            if (Managers.OsatopiaSeason.RequiresDailyReward(choice.StartsQuest, choice.Quest, choice.Completes)
                && Managers.OsatopiaSeason.Enabled && Managers.OsatopiaSeason.DailyReward() == 0)
                return "no scheduled Osatopia reward";
            if (!VulkaniaWager.Available(session, choice)) return "Vulkania wager";
            if (npcId == VulkaniaShells.Thomas && !VulkaniaShells.Available(session, choice))
                return "shell collection unavailable";
            if (!HasTradeCurrency(choice)) return "trade (currency unavailable)";
            if (choice.QualityTrade != null && choice.ResolveTrade(gid => Managers.Equipment.HowMany(session, gid)) == null) return "trade (nothing to trade)";
            var state = session.State;
            var diario = state.Quests;
            if (diario == null) return choice.Always ? null : "quest log unavailable";
            string? blocker = DialogueLine.BlockedBy(choice,
                    diario.Active,
                    diario.Finished,
                    (mision, paso) => diario.Run(mision)?.StepId == paso,
                    (mision, objetivo) => diario.ObjectiveDone(objetivo),
                    elemento => state.ElementsUsed.Contains(elemento));
            if (blocker != null) return blocker;
            if (!choice.ForLevel(state.CharacterLevel)) return $"level {state.CharacterLevel}, minLevel {choice.MinLevel}, belowLevel {choice.BelowLevel}";
            if (choice.Waited.Count == 2 && !diario.WaitedSince(choice.Waited[0], choice.Waited[1])) return $"waited {string.Join(",", choice.Waited)}";
            if (choice.StillWaiting.Count == 2
                && (!diario.ObjectiveDone(choice.StillWaiting[0])
                    || diario.WaitedSince(choice.StillWaiting[0], choice.StillWaiting[1]))) return $"stillWaiting {string.Join(",", choice.StillWaiting)}";
            if (choice.Holds != 0 && Managers.Equipment.HowMany(session, choice.Holds) < choice.HoldsCount) return $"holds {choice.Holds} x{choice.HoldsCount} (have {Managers.Equipment.HowMany(session, choice.Holds)})";
            if (!Managers.Quests.HandsOverEnough(choice.Objectives(), choice.Partial)) return $"objective handover {string.Join(",", choice.Objectives())} (missing items or souls)";
            if (choice.Criterion.Length > 0 && !Managers.PlayerCriteria.Met(choice.Criterion, state.MapAsked)) return $"criterion {choice.Criterion}";
            // The keyring's door only while the keyring can open it, as the guardians' own reply.
            if (choice.Door == Jondo.Unity.World.Content.DialogueChoice.KeyringDoor
                && DungeonHandler.KeyringCannotOpen(session, state.MapAsked, npcId, choice.Dungeon)) return "door keyring unavailable";
            // A resume reply only while there is a room to go back to: the template's is offered the same way.
            if (choice.Door == Jondo.Unity.World.Content.DialogueChoice.ResumeDoor
                && DungeonHandler.ResumeRoomFor(session, choice.Dungeon, state.MapAsked, npcId) == 0)
                return $"door resume (no saved room in dungeon {choice.Dungeon})";
            // A colour dungeon's boss room only for the colours won (the Gelatinous Dimension's puddles).
            if (choice.TeleportsTo != 0 && !Managers.DungeonPuddles.Opens(session.CharacterId, choice.TeleportsTo)) return $"teleport {choice.TeleportsTo} (dungeon conditions)";
            if (!anywhere && choice.Cells.Count > 0 && !choice.Cells.Contains(state.CellId)) return $"cells {string.Join(",", choice.Cells)} (current {state.CellId})";
            if (!anywhere && choice.PlateItem > 0)
            {
                // Check the speaker and every other plate again at reply time. Use persisted
                // inventory for helpers rather than enumerating another session's mutable bag.
                var occupants = SessionRegistry.OnMap(state.MapId)
                    .Where(player => !player.State.IsInFight && choice.Cells.Contains(player.State.CellId))
                    .Select(player => (player.State.CharacterId, player.State.CellId)).ToArray();
                bool Carries(long id) => DatabaseManager.LoadInventory(id)
                    .Any(item => item.ItemId == choice.PlateItem && item.Quantity > 0);
                if (choice.Cells.Count == 0 || !Carries(state.CharacterId) ||
                    choice.Cells.Any(cell => cell != state.CellId && !occupants.Any(person =>
                        person.CellId == cell && person.CharacterId != state.CharacterId && Carries(person.CharacterId))))
                    return "missing player or item on a plate";
            }
            if (!choice.MarksAllow(state.ElementsUsed)) return $"marksBelow {string.Join(",", choice.MarksBelow)} / marksReached {string.Join(",", choice.MarksReached)}";
            if (NotItsTurnYet(choice)) return $"objective not yet revealed: {string.Join(",", choice.Objectives())}";
            if (!ItsQuestIsOpenToHim(choice))
            {
                var quests = choice.StartsQuestOneOf.Count > 0 || choice.AlsoStartsQuests.Count > 0 ? choice.QuestsItStarts()
                    : new[] { choice.StartsQuest != 0 ? choice.StartsQuest : choice.BeforeQuest };
                return "quest unavailable: " + string.Join("; ", quests.Select(q =>
                {
                    var quest = Managers.Quests.Book?.Of(q);
                    return $"{q} (active={diario.Active(q)}, finished={diario.Finished(q)}, criterion={quest?.Criterion ?? "unknown"})";
                }));
            }
            if (choice.RefusedNext == 0 && choice.TakesAll.Any(i => Managers.Equipment.HowMany(session, i) < choice.TakesCount))
                return $"takesAll missing {string.Join(",", choice.TakesAll.Where(i => Managers.Equipment.HowMany(session, i) < choice.TakesCount))} x{choice.TakesCount}";
            if (choice.Takes != 0 && Managers.Equipment.HowMany(session, choice.Takes) < choice.TakesCount)
                return $"takes {choice.Takes} x{choice.TakesCount} (have {Managers.Equipment.HowMany(session, choice.Takes)})";
            return null;
        }

        /// <summary>
        /// Whether the quest a reply hands over, or leads into («beforeQuest»), is one this character
        /// may take: its own start condition, the class of a class quest above all. Saketsú's «Informarte
        /// sobre el culto de Sacrógrito.» is for sacriers; a huppermage was offered the whole talk and
        /// refused the quest at its end.
        /// </summary>
        private static bool ItsQuestIsOpenToHim(Jondo.Unity.World.Content.DialogueChoice choice)
        {
            // A reply that draws one of several quests is open while any of them is: Darwin
            // Chester's volunteer reply, hidden once none of his five hunts can be taken.
            // The same goes for one that hands over several at once.
            if (choice.StartsQuestOneOf.Count > 0 || choice.AlsoStartsQuests.Count > 0) return choice.QuestsItStarts().Any(Managers.Quests.MayTake);
            int quest = choice.StartsQuest != 0 ? choice.StartsQuest : choice.BeforeQuest;
            if (quest == 0) return true;
            var diario = SessionContext.State.Quests;
            return diario == null || diario.CanStart(quest, out _);
        }

        /// <summary>
        /// Whether a reply does an objective its quest has not come to yet. A «completesAll» reply hands
        /// over several, the rest opening one after another as it marks them, and its «completes» names
        /// the last of them: it is offered once any of them is the character's to do. A «completes» left out
        /// of «completesAll» counts as one of them too.
        /// </summary>
        internal static bool NotItsTurnYet(Jondo.Unity.World.Content.DialogueChoice choice)
        {
            if (choice.CompletesAll.Count > 0)
                return choice.CompletesAll.All(Managers.Quests.NotYetRevealed)
                    && (choice.Completes == 0 || Managers.Quests.NotYetRevealed(choice.Completes));
            return Managers.Quests.NotYetRevealed(choice.Completes);
        }

        private static bool HasTradeCurrency(DialogueChoice choice)
            => choice.Trades <= 0 || DialoguePayment(choice).Currency != null;

        private static (IDialogueCurrency? Currency, int Cost) DialoguePayment(DialogueChoice choice)
            => ServerModHooks.All<IDialogueCurrency>()
                .Select(currency => (Currency: currency, Cost: currency.Cost(choice.ExtensionFields)))
                .FirstOrDefault(quote => quote.Cost > 0);

        /// <summary>The replies a line shows, with those already said that are the only way back to what is left of a quest.</summary>
        private static long[] LasQueTocan(GameSession session, DialogueLine linea, NpcDialogue? conversation, int npcId)
        {
            var offered = LasQueTocan(session, linea);
            if (conversation == null) return offered;
            var again = DialogueResume.SaidAgain(conversation, linea, npcId);
            return again.Count == 0 ? offered : offered.Concat(again.Select(choice => choice.Reply)).Distinct().ToArray();
        }

        private static long[] LasQueTocan(GameSession session, DialogueLine linea)
        {
            var diario = session.State.Quests;
            if (diario == null)
                return linea.Choices.Where(HasTradeCurrency).Select(choice => choice.Reply).ToArray();

            var replies = linea.RepliesFor(
                diario.Active,
                diario.Finished,
                (mision, paso) => diario.Run(mision)?.StepId == paso,
                (mision, objetivo) => diario.ObjectiveDone(objetivo),
                elemento => session.State.ElementsUsed.Contains(elemento));

            // Those of a talk that went back for an objective left open, which the journal is past.
            if (session.State.DialogueBehind != 0)
                replies = replies.Concat(linea.Choices.Where(choice => Managers.QuestHoles.Reopens(session, choice, session.State.OpenDialogueNpcId))
                                                      .Select(choice => choice.Reply)).Distinct().ToArray();

            // And the rest of what each choice asks (SeLeOfrece). A reply the line offers twice -- right
            // for one character, wrong for another, as the bridge guardian's answers -- is offered when
            // any of its choices is.
            return replies.Where(r =>
            {
                bool written = false;
                foreach (var choice in linea.Choices)
                {
                    if (choice.Reply != r) continue;
                    written = true;
                    if (SeLeOfrece(session, choice)) return true;
                }

                return !written;
            }).ToArray();
        }

        /// <summary>
        /// What to offer when there is no written conversation for this NPC.
        /// </summary>
        /// <remarks>
        /// <b>A single answer, not the ones the template declares.</b> An NPC declares ALL the answers of
        /// ALL its trees together -- Snori Nairb has thirty-nine -- and sending them at once shows the player
        /// answers of quests he has not started, of stages he has not reached and of three different
        /// conversations mixed together. And none of them leads anywhere either, because without a tree
        /// there is nowhere to lead: any of the thirty-nine closes the window the same.
        ///
        /// So one is offered to say goodbye and that is it. It is less than there was and it is the only
        /// thing that does not lie. What is really needed is the tree, and that is written in the editor.
        /// </remarks>
        private static long[] SinArbolEscrito(Npcs.Template plantilla)
            => plantilla.Replies.Length > 0
                ? new[] { plantilla.Replies[^1] }
                : Array.Empty<long>();

        /// <summary>
        /// What an answer buys: charges the kamas and gives the item.
        /// </summary>
        /// <remarks>
        /// The price is written in the answer's text -- «Ponme una limonada. Toma, 1 kama.» -- and until now
        /// that was all there was: a sentence that did nothing. Pressing it neither gave the item nor
        /// charged, and since the lemonade is what makes the rat come out, the quest was left with no way
        /// to advance.
        ///
        /// It is charged BEFORE giving. The other way round, a failure when subtracting would leave the
        /// item as a gift; this way, the worst that can happen is that it is charged and the delivery
        /// fails, and that is said on the console instead of kept quiet.
        /// </remarks>
        internal static async Task<bool> ComprarAsync(GameSession session, DialogueChoice choice)
        {
            if (GameState.Kamas < choice.BuysPrice)
            {
                Console.WriteLine($"[NPC] Not enough for {choice.BuysItem}: it costs " +
                                  $"{choice.BuysPrice} and they have {GameState.Kamas}.");
                // No capture refuses a payment to an NPC; the client's own «No tienes suficientes
                // kamas para poder realizar esta acción.» says it, where «No tienes el objeto
                // necesario.» used to.
                await session.SendAsync(InfoMessages.Error(InfoMessages.NotEnoughKamas));
                return false;
            }

            if (choice.BuysPrice > 0)
            {
                GameState.Kamas -= choice.BuysPrice;
                DatabaseManager.SaveCurrentCharacter();
                await session.SendAsync(new Game.KamasUpdateEvent(GameState.Kamas));
            }

            // A price with nothing to hand over is a fee: Nacf Virgilio's hundred kamas to be
            // challenged in «Cien por cien natural».
            if (choice.BuysItem == 0)
            {
                if (choice.BuysPrice > 0)
                    await session.SendAsync(InfoMessages.Message(InfoMessages.KamasLost, choice.BuysPrice.ToString(CultureInfo.InvariantCulture)));
                Console.WriteLine($"[NPC] Charged a fee of {choice.BuysPrice} kamas; {GameState.Kamas} left.");
                return true;
            }

            if (!await Managers.Equipment.GiveAsync(session, choice.BuysItem, choice.BuysCount))
            {
                Console.WriteLine($"[NPC] {choice.BuysPrice} kamas charged and " +
                                  $"{choice.BuysCount}x{choice.BuysItem} could not be handed over.");
                return false;
            }

            // What the chat says, as Grobid's lemonade in «Matarratas»' capture: after the kld,
            // lqn 46 with the kamas and lqn 21 with the item.
            if (choice.BuysPrice > 0)
                await session.SendAsync(InfoMessages.Message(InfoMessages.KamasLost, choice.BuysPrice.ToString(CultureInfo.InvariantCulture)));
            await session.SendAsync(InfoMessages.ItemChange(InfoMessages.ItemGained, choice.BuysCount, choice.BuysItem));

            Console.WriteLine($"[NPC] Sold {choice.BuysCount}x{choice.BuysItem} for " +
                              $"{choice.BuysPrice} kamas; {GameState.Kamas} left.");
            return true;
        }

        /// <summary>
        /// The death a reply deals (DialogueChoice.Dies), as a fight lost against monsters
        /// (FightDefeat.cs): the energy and half the life taken, the sheet (kub), «Has perdido N
        /// puntos de energía.», then the saved position. A jailed character stays where he is.
        /// </summary>
        internal static async Task DieAsync(GameSession session)
        {
            var defeat = FightHandler.ApplyDefeat(session.MapId);
            await CharacteristicsMessages.Live.SendAsync(session);
            if (defeat.EnergyLost > 0)
                await session.SendAsync(new Game.TextInformationEvent(Game.TextInformationType.TextInformationMessage,
                    InfoMessages.EnergyLost, [defeat.EnergyLost.ToString(System.Globalization.CultureInfo.InvariantCulture)]));
            if (Managers.Jail.IsJailed(session.CharacterId) || MapManager.GetMapInfo(defeat.SavePointMap) == null) return;
            await TeleportHandler.ToMapAsync(session, defeat.SavePointMap, defeat.SavePointCell);
        }

        /// <summary>What a reply takes all at once (DialogueChoice.TakesAll), each with the chat's «Has perdido».</summary>
        internal static async Task TakeAllAsync(GameSession session, DialogueChoice choice)
        {
            foreach (var (item, quantity) in choice.TakesAll.Select(item => (item, choice.TakesCount)).Concat(choice.TradeCosts))
            {
                // A disguise or a follower among them leaves its slot, and the map draws him without it.
                if (!await Managers.QuestFollowers.TakeAsync(session.Stream, item, quantity)) continue;
                await session.SendAsync(InfoMessages.ItemChange(InfoMessages.ItemLost, quantity, item));
            }
        }

        /// <summary>What a reply hands over (DialogueChoice.Gives), with the chat's line.</summary>
        internal static async Task GiveFromReplyAsync(GameSession session, DialogueChoice choice)
        {
            // The reply's item, then the others it hands over with it, one of each: Gobriel's two
            // stones for whoever wishes him a better life.
            var items = new List<(int Item, int Count)>();
            if (choice.Gives != 0) items.Add((choice.Gives, choice.GivesCount));
            items.AddRange(choice.AlsoGives.Select(i => (i, 1)));
            items.AddRange(choice.GiftStacks);
            // And one of a draw: the Kama Baraka's prize. A zero in it is nothing this time: a Tamiter
            // larva leaves its slime or its jaundice on the hands only now and then, and a curse
            // already carried is not caught twice.
            foreach (int drawn in choice.DrawGifts(Random.Shared))
            {
                bool cursedAlready = Managers.Forgemagic.TemplateOf(drawn)?.Type == Managers.BonusSlots.CurseType
                                     && Managers.Equipment.HowMany(session, drawn) > 0;
                if (drawn != 0 && !cursedAlready) items.Add((drawn, 1));
            }
            // And the kamas it pays: the mulou's 10,000 for a goblin.
            if (choice.GivesKamas > 0)
            {
                await Managers.CharacterRewards.GiveKamasAsync(session.Stream, choice.GivesKamas);
                // A continuing reply returns before any later character save. Its one-time
                // mark is already durable, so persist the purse before sending the next question.
                DatabaseManager.SaveCurrentCharacter();
            }
            foreach (var (item, count) in items)
            {
                bool given = choice.RollsGift && count == 1
                    ? await Managers.Equipment.GiveRolledAsync(session, item)
                    : await Managers.QuestFollowers.GiveAsync(session.Stream, item, count);
                if (!given)
                {
                    Console.WriteLine($"[NPC] Reply {choice.Reply} could not hand over {count}x{item}.");
                    continue;
                }
                await session.SendAsync(InfoMessages.ItemChange(InfoMessages.ItemGained, count, item));
            }
        }

        /// <summary>Whether a reply with no objective of its own gives or keeps something; not one that only takes a ticket for a trip.</summary>
        private static bool SharesTheRest(DialogueChoice choice)
            => choice.Gives != 0 || choice.AlsoGives.Count > 0 || choice.GiftStacks.Count > 0 || choice.GivesOneOf.Count > 0 || choice.GivesKamas > 0
               || ((choice.Takes != 0 || choice.TakesAll.Count > 0) && choice.TeleportsTo == 0 && choice.TeleportPassage == 0);

        /// <summary>What a reply hands to the NPC («takes»), with the «Has perdido» line after it.</summary>
        internal static async Task TakeFromReplyAsync(GameSession session, DialogueChoice choice)
        {
            int quantity = choice.HandInCount(Managers.Equipment.HowMany(session, choice.Takes));
            if (quantity <= 0) return;
            await Managers.QuestFollowers.TakeAsync(session.Stream, choice.Takes, quantity);
            await session.SendAsync(InfoMessages.ItemChange(InfoMessages.ItemLost, quantity, choice.Takes));
        }

        private static async Task StartQuestFromReplyAsync(GameSession session, SharedReply shared)
        {
            var choice = shared.Choice;
            await StartMainQuestFromReplyAsync(session, shared);
            // The quests it hands over with that one, each on its own: what the reply gives and
            // completes belongs to the first.
            foreach (int quest in choice.AlsoStartsQuests)
            {
                if (!Quests.MayTake(quest) || !await Quests.StartAsync(session, quest)) continue;
                await StartSharedQuestAsync(session, shared, quest, completed: false, another: true);
            }
        }

        private static async Task StartMainQuestFromReplyAsync(GameSession session, SharedReply shared)
        {
            var choice = shared.Choice;
            // The objective a reply completes can be the last one of the quest it is written in
            // (handing over to the next quest) or one of the quest it starts.
            var book = Quests.Book;
            var objective = choice.Completes == 0 ? null : book?.Objective(choice.Completes);
            int owner = objective == null ? 0 : book!.Step(objective.StepId)?.QuestId ?? 0;
            if (owner != 0 && owner != choice.StartsQuest)
            {
                await CompleteQuestFromReplyAsync(session, shared, choice.Completes);
                if (await Quests.StartAsync(session, choice.StartsQuest))
                    await StartSharedQuestAsync(session, shared, choice.StartsQuest, completed: false);
                return;
            }

            bool started = await Quests.StartAsync(session, choice.StartsQuest);
            bool completed = choice.Completes != 0
                && await Quests.CompleteByReplyAsync(session, choice.StartsQuest, choice.Completes);
            if (!started) return;
            await StartSharedQuestAsync(session, shared, choice.StartsQuest, completed);
        }

        /// <summary>A quest the reply starts, for the companions: <paramref name="another"/> is one it hands over beside its own.</summary>
        private static async Task StartSharedQuestAsync(GameSession session, SharedReply shared, int quest, bool completed, bool another = false)
        {
            await QuestSharing.ShareQuestActionAsync(async companion =>
            {
                if (!shared.Follows(companion) || !shared.CanPay(companion) || !await Quests.StartAsync(companion, quest)) return;

                await shared.MovedOnAsync(companion);
                if (another) return;
                await shared.GiveAsync(companion);
                if (completed)
                {
                    int objective = shared.Choice.Completes;
                    int stepId = Quests.Book?.Of(quest)?.Steps.FirstOrDefault()?.Id ?? 0;
                    if (Quests.SharedObjective(quest, stepId, objective, out _))
                        await Quests.CompleteByReplyAsync(companion, quest, objective);
                }
            },
            quests: new[] { quest },
            explain: companion => shared.Why(companion, null) ?? QuestSharing.CouldNotStart(companion, quest));
        }

        private static async Task<bool> CompleteQuestFromReplyAsync(GameSession session, SharedReply shared,
                                                                    int objectiveId, bool giveFromReply = false)
        {
            var book = Quests.Book;
            var objective = book?.Objective(objectiveId);
            var step = objective == null ? null : book!.Step(objective.StepId);
            if (!await Quests.CompleteByReplyAsync(session, shared.Choice.Quest, objectiveId)) return false;
            if (step == null) return true;

            await QuestSharing.ShareQuestActionAsync(async companion =>
            {
                if (!Quests.SharedObjective(step.QuestId, step.Id, objectiveId, out _) || !shared.Follows(companion)
                    || !shared.CanPay(companion, objective)) return;
                if (!await Quests.CompleteByReplyAsync(companion, step.QuestId, objectiveId)) return;
                await shared.MovedOnAsync(companion);
                if (giveFromReply) await shared.GiveAsync(companion);
            },
            quests: new[] { step.QuestId },
            explain: companion => shared.Why(companion, objective));
            return true;
        }

        /// <summary>There stops being an open conversation.</summary>
        private static void CerrarConversacion()
        {
            if (SessionContext.State.OpenDialogueNpcId == Church.Priest)
                Church.Cancel(SessionContext.Current);
            SessionContext.State.OpenDialogueNpcId = 0;
            SessionContext.State.OpenDialogueMapId = 0;
            SessionContext.State.OpenDialogueMessage = 0;
            SessionContext.State.DialogueBehind = 0;
            SessionContext.State.TalkFollowing = new TalkFollowing();
            SessionContext.State.LastNpcQuestion = 0;
            SessionContext.State.LastNpcReplies = Array.Empty<long>();
        }

        /// <summary>Goes on from a reply of a talk left half way (<see cref="DialogueResume"/>), doing none of what it did the first time.</summary>
        private static async Task<bool> SayAgainAsync(GameSession session, long reply)
        {
            var state = session.State;
            if (!state.LastNpcReplies.Contains(reply)
                || NpcDialogues.For(state.OpenDialogueNpcId, state.OpenDialogueMapId) is not { } conversation
                || conversation.Line(state.OpenDialogueMessage) is not { } line
                || line.Choice(reply, choice => SeLeOfrece(session, choice)) is not { } chosen || SeLeOfrece(session, chosen)) return false;
            var said = DialogueResume.SaidAgain(conversation, line, state.OpenDialogueNpcId).FirstOrDefault(choice => choice.Reply == reply);
            if (said == null) return false;
            if (said.Next == 0)
            {
                await CloseAsync(session);
                await ComesInAndSpeaksAsync(session, said.ThenNpc, said.ThenLine);
                return true;
            }
            if (conversation.Line(said.Next) is not { } next) return false;

            state.OpenDialogueMessage = next.Message;
            await PreguntarAsync(session, next.Message,
                                 DungeonHandler.WithoutShutDoors(session, state.OpenDialogueNpcId, state.MapId,
                                     LasQueTocan(session, next, conversation, state.OpenDialogueNpcId)),
                                 Npcs.TemplateOf(state.OpenDialogueNpcId), next);
            Console.WriteLine($"[NPC] Reply {reply} said again: the talk goes on at line {next.Message}.");
            return true;
        }

        /// <summary>
        /// The player has chosen an answer (ioy).
        ///
        /// The dialogue always closes, accepted or refused: the kld goes out all four times in the capture
        /// and goes AHEAD of the kamas.
        /// </summary>
        public static async Task ReplyAsync(GameSession session, Game.NpcDialogReplyRequest request)
        {
            using var context = SessionContext.Push(session);
            var stream = session.Stream;
            long reply = request.ReplyId;
            bool Offered(DialogueChoice choice) => SeLeOfrece(session, choice);

            if (session.State.OpenDialogueNpcId == Church.Priest && session.State.OpenDialogueMapId == Church.Map)
            {
                await Church.ReplyAsync(session, reply);
                return;
            }

            if (await ReadingItemHandler.ReplyToNoticeAsync(session, request.ReplyId)) return;

            if (await DungeonHandler.TryResumeAsync(session, reply)) return;
            if (await DungeonHandler.TryCallPartyAsync(session, reply)) return;

            // A dimension's portal: its one reply goes through it.
            if (await DimensionPortalHandler.ReplyAsync(session, reply)) return;
            // A statue that is a gate (ContributorStatues): its one reply takes the player where it leads.
            if (await StatueGateAsync(session, reply)) return;

            // A reply of another of his greetings, on screen because another quest needs it: the talk goes on from there.
            DialogueResume.GoToItsLine(session.State, reply);

            // A reply already said, on screen because the talk was left half way: it only goes on.
            if (await SayAgainAsync(session, reply)) return;

            // A reply that starts a fight (content/fights/npc_fights.json): the tutorial's chafers.
            long talkedOn = SessionContext.State.OpenDialogueMapId != 0 ? SessionContext.State.OpenDialogueMapId : SessionContext.State.MapId;
            // The repeatable gathering sites use the same actual dialogue reply for both outcomes.
            var site = NpcHarvests.At(talkedOn, SessionContext.State.OpenDialogueNpcId);
            if (site != null && site.Reply == reply)
            {
                var choice = NpcDialogues.For(site.Npc, talkedOn)
                    ?.Line(SessionContext.State.OpenDialogueMessage)?.Choice(reply, Offered);
                bool offered = choice != null && Offered(choice) &&
                    SessionContext.State.LastNpcReplies.Contains(reply) && NpcHarvests.Eligible(session,site);
                await CloseAsync(session);
                if (offered) await NpcHarvests.CollectAsync(session,site);
                return;
            }
            var npcFight = NpcFights.For(SessionContext.State.OpenDialogueNpcId, talkedOn, reply);
            // The same reply offered as a step further for one character and a fight for another --
            // the guardian of the bridge of death's right and wrong answers --: the one offered here
            // goes on to a line, so it is the conversation and not the fight.
            if (npcFight != null)
            {
                var offered = NpcDialogues.For(SessionContext.State.OpenDialogueNpcId, SessionContext.State.OpenDialogueMapId)
                                          ?.Line(SessionContext.State.OpenDialogueMessage)?.Choice(reply, Offered);
                if (offered != null && offered.Next != 0 && offered.Criterion.Length > 0) npcFight = null;
                // And a fight that only breaks out now and then: the rest of the times the reply does
                // what its row says (the Branche pérenne lets its twig be broken off).
                else if (offered != null && !npcFight.BreaksOut(Random.Shared.Next)) npcFight = null;
            }
            if (npcFight != null)
            {
                // Only a reply this character is offered: Klaus Konbah's fight of «Eterno descanso»
                // started from a reply sent by hand before the holy water had called him up.
                var fightLine = NpcDialogues.For(SessionContext.State.OpenDialogueNpcId,
                                                 SessionContext.State.OpenDialogueMapId)
                                            ?.Line(SessionContext.State.OpenDialogueMessage);
                var fightChoice = fightLine?.Choice(reply, Offered);
                if (npcFight.WagerKamas != 0 && (fightChoice == null || !session.State.LastNpcReplies.Contains(reply)
                    || session.State.FightId != 0 || session.State.Kamas < npcFight.WagerKamas))
                {
                    await CloseAsync(stream);
                    return;
                }
                if (fightChoice != null && !Offered(fightChoice))
                {
                    Console.WriteLine($"[NPC] Fight reply {reply} is not offered on line {fightLine!.Message} to this character; ignored.");
                    await CloseAsync(stream);
                    return;
                }
                // And what the reply does besides, before the fight takes the character away: «Ve a
                // ver a Klaus Konbah» is done by choosing to defend oneself. The mark it leaves goes
                // with the step it does: the way chosen before the Nordes (2050) is kept for good, and
                // whoever loses that fight takes it up again with the same avatar. A reply that does no
                // step leaves none: Mériana's branch (2039) keeps its twig when its protector comes.
                if (fightChoice != null && fightChoice.Completes != 0)
                {
                    bool advanced = await Managers.Quests.CompleteByReplyAsync(session, fightChoice.Quest, fightChoice.Completes);
                    // A trade attached to a fight reply happens before the first turn.
                    // Throwing the cannonball earns proof even if the sentries win.
                    if (advanced && fightChoice.Takes != 0 && fightChoice.Gives != 0)
                    {
                        await TakeFromReplyAsync(session, fightChoice);
                        await GiveFromReplyAsync(session, fightChoice);
                    }
                    if (fightChoice.Marks != 0 && session.State.ElementsUsed.Add(fightChoice.Marks))
                    {
                        DatabaseManager.RememberElement(session.State.CharacterId, fightChoice.Marks);
                        await Managers.Achievements.AfterMarkAsync(session, fightChoice.Marks);
                    }
                }
                // And the quest it hands over, first: the prince of Wey's «À votre service» starts
                // «Le Pwince Monseigneuw» and the fight against the fat tofu at once, and the fight's
                // first objective has to be in hand when the fight ends.
                if (fightChoice != null && fightChoice.StartsQuestOneOf.Count > 0)
                    fightChoice = fightChoice.Drawn(fightChoice.DrawQuest(Managers.Quests.MayTake));
                if (fightChoice != null && fightChoice.StartsQuest != 0)
                    await Managers.Quests.StartAsync(session, fightChoice.StartsQuest);
                // Or the quest it ends there and then, with nothing paid: Gobatchef's goblins called
                // in for whoever sides with the bworks.
                if (fightChoice != null && fightChoice.Forfeits != 0)
                    await Managers.Quests.ForfeitAsync(session, fightChoice.Forfeits);
                // And its stagings: the tutorial's camera on the Celestial Puch.
                if (fightChoice != null && fightChoice.Stagings.Count > 0)
                    await Managers.MapStagings.PlayAsync(session, fightChoice.Stagings);
                await CloseAsync(session);
                // The fight itself, started as every written fight is: at his level when the row
                // says so, with its incarnation, waves and quest rules, and what it chains to.
                await ScriptedFightHandler.StartAsync(session, npcFight, session.MapId);
                return;
            }

            // Did a luminomachine answer? Neither quests nor written tree: what each of its answers
            // does is said by the answer itself.
            if (SessionContext.State.OpenDialogueNpcId == Luminomachine.NpcId &&
                Luminomachine.Owns(reply))
            {
                await MachineReplyAsync(session, reply);
                return;
            }

            // Belladona: the rules bring her pieces out; the challenge, her game; the rest, goodbye.
            if (SessionContext.State.OpenDialogueNpcId == Managers.GuildRaidEfedra.Npc && Managers.GuildRaidEfedra.Owns(reply))
            {
                if (reply == Managers.GuildRaidEfedra.AskRules)
                {
                    var (question, replies) = await Managers.GuildRaidEfedra.RulesAsync(GameState.CharacterId);
                    SessionContext.State.OpenDialogueMessage = question;
                    await PreguntarAsync(session, question, replies);
                    return;
                }
                await CloseAsync(session);
                if (reply == Managers.GuildRaidEfedra.Challenge)
                    await Managers.GuildRaidEfedra.ChallengeAsync(stream, GameState.CharacterId);
                return;
            }

            // And the same for the raid chest.
            if (SessionContext.State.OpenDialogueNpcId == RaidChest.NpcId && RaidChest.Owns(reply))
            {
                await ChestReplyAsync(stream, reply);
                return;
            }

            // And the kanojedo's master puch.
            if (SessionContext.State.OpenDialogueNpcId == Kanojedo.MasterNpc && Kanojedo.Owns(reply))
            {
                await MasterReplyAsync(stream, reply);
                return;
            }

            // Gargandias's altar and the titan (GargandiasHandler): a reply that moves the player
            // closes first, as every teleporting reply does.
            if (GargandiasHandler.Owns(SessionContext.State.OpenDialogueNpcId))
            {
                var (sentence, choices, then) = await GargandiasHandler.ReplyAsync(stream, SessionContext.State.OpenDialogueNpcId, reply);
                if (sentence == 0)
                {
                    await CloseAsync(session);
                    if (then is { } where) await TeleportHandler.ToMapAsync(session, where.Map, where.Cell);
                    return;
                }
                SessionContext.State.OpenDialogueMessage = sentence;
                    await PreguntarAsync(session, sentence, choices);
                return;
            }

            // Elmer Zenario's expeditions (ExpeditionHandler).
            if (ExpeditionHandler.Owns(session.State.OpenDialogueNpcId))
            {
                var (question, replies) = await ExpeditionHandler.ReplyAsync(session, reply);
                if (question == ExpeditionHandler.Done) return;
                if (question == 0)
                {
                    await CloseAsync(session);
                    return;
                }
                session.State.OpenDialogueMessage = question;
                await PreguntarAsync(session, question, replies);
                return;
            }

            // The alignment's two NPCs (AlignmentHandler).
            if (AlignmentHandler.Owns(SessionContext.State.OpenDialogueNpcId))
            {
                var (question, replies) = await AlignmentHandler.ReplyAsync(stream, SessionContext.State.OpenDialogueNpcId, reply);
                if (question == 0)
                {
                    await CloseAsync(session);
                    return;
                }
                SessionContext.State.OpenDialogueMessage = question;
                    await PreguntarAsync(session, question, replies);
                return;
            }

            // Ontoral Zo's (AlmanaxOfferingHandler).
            // The three replies about Sadida use the regular, criterion-checked dialogue tree.
            if (AlmanaxOfferingHandler.Owns(SessionContext.State.OpenDialogueNpcId)
                && !(SessionContext.State.OpenDialogueMessage == AlmanaxOfferingHandler.Welcome && reply == 51739)
                && SessionContext.State.OpenDialogueMessage is not (39767 or 39768))
            {
                var (question, replies, texts) = await AlmanaxOfferingHandler.ReplyAsync(stream, reply);
                if (question == 0)
                {
                    await CloseAsync(session);
                    return;
                }
                SessionContext.State.OpenDialogueMessage = question;
                    await PreguntarAsync(session, question, replies, lineParameters: texts);
                return;
            }

            // A jailer's: a criminal handed over, or his news paid for.
            var wanted = await WantedHandler.ReplyAsync(stream, SessionContext.State.OpenDialogueNpcId,
                SessionContext.State.OpenDialogueMapId != 0 ? SessionContext.State.OpenDialogueMapId : SessionContext.State.MapId,
                reply);
            if (wanted is { } next)
            {
                if (next.Question == 0)
                {
                    await CloseAsync(session);
                    return;
                }
                SessionContext.State.OpenDialogueMessage = next.Question;
                    await PreguntarAsync(session, next.Question, next.Replies);
                return;
            }

            // The bank's reply: the dialogue closes and the bank opens behind it, frames 79-84 of
            // the bank capture. See BankHandler.
            var banker = Bankers.Of(SessionContext.State.OpenDialogueNpcId);
            if (banker != null && reply == banker.Consult)
            {
                CerrarConversacion();
                await BankHandler.OpenAsync(session);
                return;
            }

            // A post-boss room's NPC (DungeonExitRooms): only his exit replies leave the dungeon.
            var dialogueState = session.State;
            long dungeonExit = !dialogueState.IsInFight && dialogueState.OpenDialogueMapId == dialogueState.MapId
                ? DungeonHandler.ExitForReply(dialogueState.OpenDialogueNpcId, dialogueState.MapId, reply)
                : 0;
            if (dungeonExit != 0)
            {
                // And what the reply does besides, before the door takes the character away: Dramak's
                // «Abandonar el teatro con la sensación de haber cumplido con tu deber.» is «Ve a ver a
                // Dramak» (1425's 7922) as well as the way out, and past the door there is no line left
                // to read it from.
                var exitChoice = NpcDialogues.For(dialogueState.OpenDialogueNpcId, dialogueState.OpenDialogueMapId)
                                             ?.Line(dialogueState.OpenDialogueMessage)?.Choice(reply, Offered);
                if (exitChoice != null && Offered(exitChoice))
                {
                    // What it takes and hands over goes with it too: the Despedazadora's «leave» is
                    // also the one that gives her scarlet tablet. A gift tied to an objective comes
                    // only with that objective, so leaving twice does not give it twice.
                    if (exitChoice.Takes != 0) await TakeFromReplyAsync(session, exitChoice);
                    if (exitChoice.TakesAll.Count > 0) await TakeAllAsync(session, exitChoice);
                    bool earned = exitChoice.Completes == 0
                        || await Managers.Quests.CompleteByReplyAsync(session, exitChoice.Quest, exitChoice.Completes);
                    if (earned && (exitChoice.Gives != 0 || exitChoice.AlsoGives.Count > 0 || exitChoice.GiftStacks.Count > 0
                                   || exitChoice.GivesOneOf.Count > 0 || exitChoice.GivesKamas > 0))
                        await GiveFromReplyAsync(session, exitChoice);
                }
                await CloseAsync(session);
                await TeleportHandler.ToMapAsync(session, dungeonExit);
                return;
            }

            // Does the sentence he is on hand out a quest? It is checked BEFORE going on, because
            // going on changes OpenDialogueMessage, and before CerrarConversacion, which sets it to zero.
            //
            // It goes after choosing and not on reaching the sentence because that is how it is in the
            // capture: the server takes the conversation down to 50071, the player chooses 66788, and
            // only then does the ief with quest 2432 come out.
            // Does this particular answer give a quest? The written tree says so. If there is no tree,
            // the old rule applies: any answer of the sentence the step names.
            var frase = NpcDialogues.For(SessionContext.State.OpenDialogueNpcId,
                                         SessionContext.State.OpenDialogueMapId)
                                    ?.Line(SessionContext.State.OpenDialogueMessage);
            var elegidaAhora = frase?.Choice(reply, Offered);

            // A reply the line has but does not offer this character is not his to choose: the real
            // client only sends what it was shown, so this is somebody sending ids by hand.
            if (elegidaAhora != null && !Offered(elegidaAhora))
            {
                Console.WriteLine($"[NPC] Reply {reply} is not offered on line {frase!.Message} to this character; ignored.");
                await CloseAsync(stream);
                return;
            }

            // What the companions at his step lack for it, out of the team's bags: all of them or nobody,
            // and before the reply has cost anything.
            var shared = elegidaAhora == null ? null : new SharedReply(session, SessionContext.State.OpenDialogueNpcId, elegidaAhora);
            if (shared != null && !await shared.PoolAsync())
            {
                await CloseAsync(session);
                return;
            }

            if (elegidaAhora?.QualityTrade != null)
            {
                elegidaAhora = elegidaAhora.ResolveTrade(gid => Managers.Equipment.HowMany(session, gid));
                if (elegidaAhora == null)
                {
                    await CloseAsync(stream);
                    return;
                }
            }

            if (elegidaAhora != null && SessionContext.State.OpenDialogueNpcId == 1527 && reply is 14855 or 11836)
                await KwismasRace.StopAsync(session);
            if (elegidaAhora != null && SessionContext.State.OpenDialogueNpcId == 1232 && reply == 7608)
                await KwismasOrders.IssueAsync(session, exchange: true);

            // Crocuzko's native sacrificial dance charges energy only after this
            // exact reply has been selected and accepted by the dialogue tree.
            if (elegidaAhora != null && !await CrocuzkoSacrifice.PayForAnswerAsync(session, elegidaAhora))
                return;

            // A reply with a price in energy («spendsEnergy»): the guard of the burning cave.
            if (elegidaAhora is { SpendsEnergy: > 0 }
                && !await CrocuzkoSacrifice.SpendAsync(session, elegidaAhora.SpendsEnergy))
                return;

            // A reply that hands over one of several quests draws it now, among those this character
            // may take, and goes on as if it named that one: Darwin Chester's random hunt.
            if (elegidaAhora != null && elegidaAhora.StartsQuestOneOf.Count > 0)
            {
                int drawn = elegidaAhora.DrawQuest(Managers.Quests.MayTake);
                Console.WriteLine($"[NPC] Reply {reply} draws quest {drawn} out of {string.Join(",", elegidaAhora.StartsQuestOneOf)}.");
                elegidaAhora = elegidaAhora.Drawn(drawn);
            }
            if (shared != null) shared.Choice = elegidaAhora!;

            // What the reply hands over all at once (Nibe Lula's samples): check all of them before
            // charging kamas or leaving any mark, so a refused payment never consumes items or marks.
            if (elegidaAhora != null && elegidaAhora.TakesAll.Count > 0
                && elegidaAhora.TakesAll.Any(i => Managers.Equipment.HowMany(session, i) < elegidaAhora.TakesCount))
            {
                var falta = elegidaAhora.RefusedNext == 0 ? null
                    : NpcDialogues.For(SessionContext.State.OpenDialogueNpcId, SessionContext.State.OpenDialogueMapId)
                                  ?.Line(elegidaAhora.RefusedNext);
                if (falta == null)
                {
                    await CloseAsync(stream);
                    return;
                }
                SessionContext.State.OpenDialogueMessage = falta.Message;
                await PreguntarAsync(session, falta.Message, LasQueTocan(session, falta),
                                     Npcs.TemplateOf(SessionContext.State.OpenDialogueNpcId), falta);
                Console.WriteLine($"[NPC] Reply {reply}: something to hand over is missing; line {falta.Message}.");
                return;
            }

            // A reply that both charges kamas and takes an item must verify the item (and its quest
            // gate, if any) before charging kamas.
            if (elegidaAhora != null && elegidaAhora.Takes != 0
                && (Managers.Equipment.HowMany(session, elegidaAhora.Takes) < elegidaAhora.TakesCount
                    || (elegidaAhora.StartsQuest != 0 && !ItsQuestIsOpenToHim(elegidaAhora))))
            {
                return;
            }

            // A paid passage that leads nowhere from here is not paid for: the reply is wrong for this
            // map (Capitã Isabella Utissier's «Pagar 100 kamas e embarcar.» offered again in Albuera
            // took the kamas and left the character where he was, 2026-11-23).
            if (elegidaAhora != null && elegidaAhora.TeleportPassage != 0 && elegidaAhora.BuysPrice > 0)
            {
                long aqui = SessionContext.State.OpenDialogueMapId != 0 ? SessionContext.State.OpenDialogueMapId : SessionContext.State.MapId;
                if (!TeleportManager.TryGetNpcPassage(aqui, elegidaAhora.TeleportPassage, SessionContext.State.OpenDialogueNpcId, out _))
                {
                    Console.WriteLine($"[NPC] Passage {elegidaAhora.TeleportPassage} does not leave from {aqui}: nothing charged.");
                    await CloseAsync(stream);
                    return;
                }
            }

            if (elegidaAhora != null && SessionContext.State.LastNpcReplies.Contains(reply))
                await FleasterHideAndSeek.OnReplyAsync(session, SessionContext.State.OpenDialogueNpcId, talkedOn, reply);
            if (elegidaAhora != null && SessionContext.State.OpenDialogueNpcId == 7467
                && SessionContext.State.LastNpcReplies.Contains(reply))
                await Minawax.ThrowAsync(session, reply);

            // DPLN «Le serveur est actuellement en cours de maintenance». Selecting
            // the original resets the attempt. The pessimistic second report only
            // repeats the second circuit. Never act on a stale or forged reply.
            if (elegidaAhora != null && SessionContext.State.LastNpcReplies.Contains(reply)
                && Quests.Log?.Active(2109) == true)
            {
                if (elegidaAhora.TeleportsTo == 200802308 && reply is 49945 or 49947 or 49949 or 49951 or 49953 or 49955 or 64264)
                    await Quests.AbandonAttemptAsync(session, 2109);
                else if (reply == 50016 && SessionContext.State.OpenDialogueNpcId == 5138)
                    await Quests.RepeatMarketCircuitAsync(session);
            }

            // Does the answer buy something? Before the quest, takesAll consumption and marks, because
            // a purchase that fails must not leave marks, take items or start the quest.
            bool sinPagar = false;
            if (elegidaAhora != null && (elegidaAhora.BuysItem != 0 || elegidaAhora.BuysPrice > 0))
            {
                sinPagar = !await ComprarAsync(session, elegidaAhora);
                // Unpaid, the conversation stops here: its next line is the one that takes the money
                // («*se embolsa discretamente tu dinero y te indica que pases*»), and following it
                // would hand over for nothing what the reply was buying -- the old chapel's way in.
                // With a refusal line written, it is that line instead: the Turist-A promoter's «no
                // puedo venderte un billete por menos 1000 kamas», with its own replies.
                var unpaidLine = !sinPagar || elegidaAhora.RefusedNext == 0 ? null
                    : NpcDialogues.For(SessionContext.State.OpenDialogueNpcId, SessionContext.State.OpenDialogueMapId)
                                  ?.Line(elegidaAhora.RefusedNext);
                if (unpaidLine != null)
                {
                    SessionContext.State.OpenDialogueMessage = unpaidLine.Message;
                    await PreguntarAsync(session, unpaidLine.Message, LasQueTocan(session, unpaidLine),
                                         Npcs.TemplateOf(SessionContext.State.OpenDialogueNpcId), unpaidLine);
                    Console.WriteLine($"[NPC] Reply {reply}: not enough kamas; line {unpaidLine.Message}.");
                    return;
                }
                if (sinPagar)
                {
                    await CloseAsync(session);
                    return;
                }
            }

            // A door's reply hands them over only once the door has opened, below: Lorkos keeps
            // the two relics with the key, and a door that stays shut -- no key, the week's
            // keyring entry spent -- must not keep them.
            if (elegidaAhora != null && (elegidaAhora.TakesAll.Count > 0 || elegidaAhora.TradeCosts.Count > 0) && elegidaAhora.Door.Length == 0)
                await TakeAllAsync(session, elegidaAhora);

            // The keeper grants a single wish. A different wish sends the player
            // outside with the ingredients and makes the guard fight available again.
            if (elegidaAhora is { Reply: 5544 or 5545 or 5549 } && session.MapId == 38535170
                && session.State.Quests?.ObjectivePending(2680) == true
                && session.State.ElementsUsed.Remove(-445001))
                DatabaseManager.ForgetElements(session.CharacterId, -445001, -445001);

            // The mark the reply leaves («marks»): the heap of filings that has given its handful.
            // Who comes and goes by the mark alone is drawn here, as a quest step draws whom it
            // brings: Maewin the gull bowed to is the goddess at once («Nordalie»), with no step
            // done. One the reply makes speak («thenNpc») is drawn as he comes in to
            // do it, and a scene that names who leaves («hidesNpcs») takes them off itself, below.
            if (elegidaAhora != null && elegidaAhora.Marks != 0 && !SessionContext.State.ElementsUsed.Contains(elegidaAhora.Marks))
            {
                await using var npcChanges = elegidaAhora.ThenNpc == 0 && elegidaAhora.HidesNpcs.Count == 0
                    ? CriterionActors.TrackQuestNpcs(session) : null;
                SessionContext.State.ElementsUsed.Add(elegidaAhora.Marks);
                DatabaseManager.RememberElement(GameState.CharacterId, elegidaAhora.Marks);
                await Quests.RedrawElementsAfterMarkAsync(session, elegidaAhora.Marks);
                await Managers.Achievements.AfterMarkAsync(session, elegidaAhora.Marks);
                if (elegidaAhora.Marks == Managers.AerafalAuspices.LastAudience)
                    await Managers.AerafalAuspices.RewardAsync(session);
                await Managers.NightmareInvestigation.AfterMarkAsync(session, elegidaAhora.Marks);
            }

            // The marks the reply wipes («unmarks»), and who was there by them leaves.
            if (elegidaAhora is { Unmarks.Count: > 0 })
            {
                await using var npcChanges = CriterionActors.TrackQuestNpcs(session);
                foreach (int wiped in elegidaAhora.Unmarks)
                {
                    SessionContext.State.ElementsUsed.Remove(wiped);
                    DatabaseManager.ForgetElements(GameState.CharacterId, wiped, wiped);
                }
            }

            if (elegidaAhora is { OpensGate: > 0 })
                await Managers.InteractiveTriggers.OpenGateAsync(session.State.MapId, elegidaAhora.OpensGate);

            // Explicit opt-in for scenes changed by a persisted mark. This precedes Next,
            // so the actors leave while the original conversation remains open.
            if (elegidaAhora != null && elegidaAhora.HidesNpcs.Count > 0)
                await HideNpcsAsync(session, elegidaAhora);

            // Does the answer touch the dream points? It is the fountain's shop, which has no protocol
            // of its own: it is this same dialogue, and what it buys is written in the answer.
            if (elegidaAhora != null && elegidaAhora.DreamPointsPercent != 0)
            {
                var sueno = Managers.Dreams.De(session.CharacterId);
                var aqui = sueno?.SalaActual;
                if (sueno != null && aqui != null && aqui.FavorTaken)
                {
                    // Once per fountain: his favor was taken here already. It could be asked for
                    // again and again, and 25 points became as many as one had patience for.
                    Console.WriteLine($"[Dreams] The Rey Gob's favor was already taken in room {aqui.Id}.");
                }
                else if (sueno != null)
                {
                    if (aqui != null) aqui.FavorTaken = true;
                    // The dream points, the f11: 25 become 38 in the long capture, 25 x 1.5 rounded up.
                    int antes = sueno.DreamPoints;
                    sueno.DreamPoints = (int)Math.Round(sueno.DreamPoints * elegidaAhora.DreamPointsPercent / 100.0,
                                                        MidpointRounding.AwayFromZero);

                    Console.WriteLine($"[Dreams] Reply {reply} leaves the points from " +
                                      $"{antes} at {sueno.DreamPoints} " +
                                      $"({elegidaAhora.DreamPointsPercent}%).");

                    DreamHandler.Persist(sueno);
                    await DreamHandler.RefrescarEstadoAsync(session);
                }
                else
                {
                    Console.WriteLine($"[Dreams] Reply {reply} touches the points and " +
                                      "there is no dream in progress.");
                }
            }

            // "Acepto el favor.": the conversation ends and the favour's three choices open, in
            // the dream's shop window. See DreamHandler.OfferFavorAsync.
            if (elegidaAhora != null && elegidaAhora.DreamFavor)
            {
                await CloseAsync(session);
                await DreamHandler.OfferFavorAsync(session);
                return;
            }

            // A dream goblin's power: the client's actions his accepting reply carries -- "Dejar
            // que Gobserico extermine a los monstruos de la sala actual por ti", 4037 and 4033.
            // It ends the conversation and is done (DreamHandler.GoblinPowerAsync).
            if (elegidaAhora != null && DreamHandler.CarriesGoblinPower(elegidaAhora.Parameters))
            {
                await CloseAsync(session);
                await DreamHandler.GoblinPowerAsync(session, elegidaAhora.Parameters);
                return;
            }

            // A reply that hands a quest over and ends the conversation closes it first: the
            // tutorial capture has kld, then lqn 54 and ief (60352's «Desplazarte.», 60411's
            // «Unirte al maestro Curro»). One that goes on starts it before the next line.
            // What the reply hands to the NPC: Acidrik's beer.
            // A reply that also starts a quest takes the item once the quest is started: the quest's
            // own start condition may ask for that very item -- Chiflux's bite mark 23191 is «PO=23191»
            // of quest 2175 and goes on the reply that starts it.
            bool takesAfterStart = false;
            if (elegidaAhora != null && elegidaAhora.Takes != 0)
            {
                if (Managers.Equipment.HowMany(session, elegidaAhora.Takes) < elegidaAhora.TakesCount) return;
                if (elegidaAhora.StartsQuest != 0)
                {
                    if (!ItsQuestIsOpenToHim(elegidaAhora)) return;
                    takesAfterStart = true;
                }
                else await TakeFromReplyAsync(session, elegidaAhora);
            }

            // A reply that swears the character to a city: Amayiro's ten swords. The item handover
            // above has already happened, and the switch writes the same alignment row as Chantal's
            // oath, with the sheet and rank updates.
            if (elegidaAhora != null && elegidaAhora.Swears != 0)
                await AlignmentHandler.SwearAsync(stream, elegidaAhora.Swears);

            // A reply that does a conversation objective: before the next line when it goes on,
            // after the window closes when it ends it -- «He neutralizado a la rata.» is kld, then
            // lqn 56 and ied 1633 in the capture.
            int questNpcId = SessionContext.State.OpenDialogueNpcId;
            if (questNpcId == 3816 && elegidaAhora?.Quest == KolossiumSouls.Quest)
            {
                if (reply == 78021 && !await KolossiumSouls.TradeAsync(session)) return;
                if (reply == 78024) await KolossiumSouls.AbandonAsync(session);
            }
            int completesAfterClosing = 0;
            // A «completes» that is one of its own «completesAll» waits behind the others its step
            // lists before it: they go first, so it is open when its turn comes and the reply's gift
            // goes with it (Albert's cakes in «1945»). Those listed after it wait for it in turn, and
            // go behind: Merlan's shattered time, then the three broken glasses (2035).
            bool othersDone = false;
            IReadOnlyList<int> behindIt = Array.Empty<int>();
            if (elegidaAhora != null && elegidaAhora.Completes != 0 && elegidaAhora.CompletesAll.Contains(elegidaAhora.Completes)
                && elegidaAhora.StartsQuest == 0 && !sinPagar)
            {
                behindIt = Quests.ListedBehind(elegidaAhora.Completes, elegidaAhora.CompletesAll);
                foreach (int objective in elegidaAhora.CompletesAll)
                    if (objective != elegidaAhora.Completes && !behindIt.Contains(objective))
                        await CompleteQuestFromReplyAsync(session, shared!, objective);
                othersDone = true;
            }
            if (elegidaAhora != null && elegidaAhora.Completes != 0 && elegidaAhora.StartsQuest == 0 && !sinPagar)
            {
                if (elegidaAhora.Ends && elegidaAhora.TeleportsTo == 0 && elegidaAhora.TeleportPassage == 0)
                    completesAfterClosing = elegidaAhora.Completes;
                else if (await CompleteQuestFromReplyAsync(session, shared!, elegidaAhora.Completes, giveFromReply: true))
                {
                    await GiveFromReplyAsync(session, elegidaAhora);
                    // And whoever comes in as it is said (Abel Hoz at the bank).
                    if (elegidaAhora.ShowsNpc != 0) await ComeInAsync(elegidaAhora);
                }
            }
            else if (elegidaAhora != null && (elegidaAhora.Gives != 0 || elegidaAhora.AlsoGives.Count > 0 || elegidaAhora.GiftStacks.Count > 0
                                              || elegidaAhora.GivesOneOf.Count > 0 || elegidaAhora.GivesKamas > 0))
            {
                await GiveFromReplyAsync(session, elegidaAhora);
            }

            if (completesAfterClosing == 0)
                foreach (int objective in behindIt)
                    await CompleteQuestFromReplyAsync(session, shared!, objective);

            // The other objectives the reply does, all at once: Vey Gana's four slobbers.
            if (elegidaAhora != null && elegidaAhora.CompletesAll.Count > 0 && elegidaAhora.StartsQuest == 0 && !sinPagar && !othersDone)
            {
                foreach (int objective in elegidaAhora.CompletesAll)
                    await CompleteQuestFromReplyAsync(session, shared!, objective);
            }

            // The alteration the reply puts on: Max Ymillán's «Supercaptura» for a medium soul stone.
            if (elegidaAhora != null && elegidaAhora.GivesAlteration != 0 && !sinPagar)
                await AlterationHandler.GainAsync(session, elegidaAhora.GivesAlteration);
            if (elegidaAhora != null && elegidaAhora.SizeOnMap != 0 && !sinPagar)
                await WardrobeHandler.ShowSizeAsync(session, elegidaAhora.SizeOnMap);
            if (elegidaAhora != null && !sinPagar
                && elegidaAhora.ExtensionFields.TryGetValue("givesTitle", out var titleReward)
                && titleReward.ValueKind == System.Text.Json.JsonValueKind.Number
                && titleReward.TryGetInt32(out int titleId)
                && Managers.Titles.All.Contains(titleId))
            {
                Managers.Titles.Grant(session.State.CharacterId, new[] { titleId });
            }

            // And the ones it takes: the captured Kabombz handed to Goblasto.
            if (elegidaAhora != null && !sinPagar)
                foreach (int alteration in elegidaAhora.TakesAlterations)
                    await AlterationHandler.LoseAsync(session, alteration);

            // The trail the reply starts over: Ave Centura's new sheets of paper (25043).
            if (elegidaAhora != null && elegidaAhora.Rearms != 0 && !sinPagar)
                await Managers.Quests.RearmTrailAsync(session, elegidaAhora.Rearms);

            if (elegidaAhora is { Quest: 642 } && questNpcId == 1331 && reply == 81574 && !sinPagar)
                await Managers.Quests.RestartSnowmanContestAsync(session);

            // The spell the reply teaches for good: the Sadida priestess's Nécronyx.
            if (elegidaAhora != null && elegidaAhora.TeachesSpell != 0 && !sinPagar)
                await SpellItemHandler.TeachAsync(session, elegidaAhora.TeachesSpell);

            // What the reply prints in the chat: the orbalantir's visions, its figures turned wrong.
            if (elegidaAhora != null && elegidaAhora.Says != 0 && !sinPagar)
                await session.SendAsync(Managers.InfoMessages.Message(elegidaAhora.Says));

            // Effect 509: the optional third content value selects the quest marker.
            if (elegidaAhora != null && elegidaAhora.Compass.Count >= 2 && !sinPagar)
                await session.SendAsync(CompassItemHandler.PointAt(elegidaAhora.Compass[0], elegidaAhora.Compass[1],
                    elegidaAhora.Compass.Count > 2 && elegidaAhora.Compass[2] == 4 ? Game.CompassType.Quest : Game.CompassType.Simple));
            // A pact of Pandala points it at the next resource of its region (NpcHarvests).
            if (elegidaAhora != null && !sinPagar) await NpcHarvests.PointAsync(session, talkedOn, SessionContext.State.OpenDialogueNpcId, reply);

            if (elegidaAhora != null && !sinPagar && questNpcId == VulkaniaShells.Thomas && reply is 12683 or 12684 or 9129)
                await VulkaniaShells.SettleAsync(session, elegidaAhora.Quest, (int)reply);

            if (elegidaAhora?.Quest == VulkaniaWager.Quest && !sinPagar && questNpcId == VulkaniaWager.Bo)
            {
                if (reply == 13127) await Managers.Quests.RenewWagerAsync(session);
                if (reply is 13135 or 13202) await VulkaniaWager.ClearAsync(session, false);
                if (reply == 13144) await VulkaniaWager.ClearAsync(session, true);
            }

            // A wrong reply the NPC sulks at: Gorco's cauldron.
            if (elegidaAhora != null && elegidaAhora.Sulks > 0)
                Managers.NpcSulks.Start(SessionContext.State.CharacterId, SessionContext.State.OpenDialogueNpcId, elegidaAhora.Sulks, elegidaAhora.WalksOff);
            if (elegidaAhora is { Sulks: > 0, WalksOff: true })
                await WalksOffAsync(session, talkedOn, SessionContext.State.OpenDialogueNpcId, elegidaAhora.Sulks);

            // Somebody who comes in on a reply that does no objective: Vey Gana's «Darle los
            // ingredientes.» draws the country doll out of the barn.
            if (elegidaAhora != null && elegidaAhora.Completes == 0 && elegidaAhora.ShowsNpc != 0)
                await ComeInAsync(elegidaAhora);

            int startsAfterClosing = 0;
            // A quest the reply ends there and then, with nothing paid: the goblin sold to the mulou of
            // «Titi Gobelait le magobelin».
            if (elegidaAhora != null && elegidaAhora.Forfeits != 0 && !sinPagar)
                await Managers.Quests.ForfeitAsync(session, elegidaAhora.Forfeits);

            if (elegidaAhora != null && elegidaAhora.StartsQuest != 0)
            {
                bool closesHere = elegidaAhora.Ends && elegidaAhora.TeleportsTo == 0 && !elegidaAhora.ReturnsHome
                                  && elegidaAhora.TeleportPassage == 0;
                if (closesHere) startsAfterClosing = elegidaAhora.StartsQuest;
                else
                {
                    await StartQuestFromReplyAsync(session, shared!);
                    if (takesAfterStart) await TakeFromReplyAsync(session, elegidaAhora);
                }
            }
            else if (frase == null)
            {
                await Managers.Quests.OnReplyAsync(session, SessionContext.State.OpenDialogueMessage);
            }

            // And an objective that is this very reply: Noken wishing the character luck.
            // A reply that ends the talk and «completes» an objective bound to itself (2520's
            // «Recoger el material», which hands the telekametro): the binding closes it first, and
            // the gift must not be lost for it.
            var closedByReply = await Managers.Quests.OnReplyChosenAsync(session, reply,
                () => shared == null ? Quests.CanShareNpc(questNpcId) : shared.Follows(SessionContext.Current),
                questNpcId, shared);

            // What he has given or kept with no objective of its own, for the companions this talk has moved on.
            if (shared != null && !sinPagar && elegidaAhora is { Completes: 0, StartsQuest: 0 } && SharesTheRest(elegidaAhora))
                await shared.ShareTheRestAsync();

            // And does this NPC guard a dungeon's door? If he goes in, the conversation has ended in a
            // map change and there is nothing more to tell him.
            long dondeHabla = session.State.OpenDialogueMapId;
            if (dondeHabla == 0) dondeHabla = session.MapId;
            // A resume reply that leads to a line is a step of the talk, not the door: the Source
            // keepers show where the run stopped («mapa#1») before «Regresar a este lugar» goes.
            string puertaEscrita = elegidaAhora == null
                                   || (elegidaAhora.Door == Jondo.Unity.World.Content.DialogueChoice.ResumeDoor && elegidaAhora.Next != 0)
                ? "" : elegidaAhora.Door;
            if (await DungeonHandler.AtTheDoorAsync(session, dondeHabla, reply, puertaEscrita,
                    puertaEscrita.Length > 0 ? elegidaAhora!.Dungeon : 0))
            {
                CerrarConversacion();
                if (elegidaAhora != null && elegidaAhora.Door.Length > 0 && elegidaAhora.TakesAll.Count > 0)
                    await TakeAllAsync(session, elegidaAhora);
                // Going in can be what hands a quest over: Klasmor's «Criptología», at Kardorim's
                // crypt. To the companions too: they went in with him, each by his own way in
                // and reached Kardorim without the quest his fight moves.
                if (startsAfterClosing != 0) await Managers.Quests.StartSharedAsync(session, startsAfterClosing);
                return;
            }

            // PortailIncarnam.pcapng: actor 4398, not Anemo, owns the crossing. Keep its destination
            // and exact landing cell in teleports.json, without declaring a fake map interactive.
            // The stagings the reply plays (MapStagings): the tutorial's path to the next island
            // on «Ver cómo se materializa un camino».
            if (elegidaAhora != null && elegidaAhora.Stagings.Count > 0)
                await Managers.MapStagings.PlayAsync(session, elegidaAhora.Stagings);

            if (elegidaAhora != null && elegidaAhora.TeleportPassage != 0)
            {
                if (SessionContext.State.IsInFight || SessionContext.State.MapId != dondeHabla ||
                    !TeleportManager.TryGetNpcPassage(dondeHabla, elegidaAhora.TeleportPassage,
                        SessionContext.State.OpenDialogueNpcId, out var passage))
                {
                    Console.WriteLine($"[NPC] Passage {elegidaAhora.TeleportPassage} does not belong to this dialogue.");
                    return;
                }

                await CloseAsync(session);
                    await TeleportHandler.ToMapAsync(session, passage.DestinationMapId, passage.DestinationCellId);
                return;
            }

            // Food explicitly offered in the Almanax rescue dialogues. It changes no quest,
            // costs nothing, and is only applied after the current reply has been validated.
            if (elegidaAhora is { RestoresLife: true } && !SessionContext.State.IsInFight && !sinPagar)
            {
                Managers.RestingLife.Clear(session.CharacterId);
                await CharacteristicsMessages.Live.SendAsync(session);
            }

            // An emote taught by the reply («teachesEmote»): Shaca's juggling, backstage at Dramak's
            // Theatre, learnt as the character follows her instructions. Learning one he already has
            // does nothing.
            if (elegidaAhora is { TeachesEmote: > 0 })
                await Managers.Emotes.LearnAsync(session, elegidaAhora.TeachesEmote);
            if (elegidaAhora != null)
                foreach (int more in elegidaAhora.TeachesEmotes)
                    await Managers.Emotes.LearnAsync(session, more);
            if (elegidaAhora is { Title: > 0 })
                Managers.Titles.Grant(session.CharacterId, new[] { elegidaAhora.Title });

            // A reply that gets the character killed («dies»): Karon's answer to whoever insists on
            // haggling. The conversation ends and the death is a lost fight's.
            if (elegidaAhora is { Dies: true })
            {
                await CloseAsync(session);
                await DieAsync(session);
                Console.WriteLine($"[NPC] Reply {reply}: the character dies.");
                return;
            }

            // Does this answer move the player? It goes BEFORE following the conversation because an
            // answer that teleports ends it: in the capture the server sends the kld and right after
            // the jru, without another sentence in between.
            if (elegidaAhora != null && (elegidaAhora.TeleportsTo != 0 || elegidaAhora.ReturnsHome))
            {
                long adonde = elegidaAhora.TeleportsTo;
                if (elegidaAhora.ReturnsHome)
                {
                    // Where he came from, which is what was noted on entering. If there is no note -- somebody
                    // who got there on his own, or a freshly started server -- he is left at the well's
                    // entrance instead of being left locked in, which is what used to happen.
                    adonde = Managers.Dreams.DeDondeViene(GameState.CharacterId).Mapa;
                    if (adonde == 0) adonde = Managers.Dreams.MapaDelPozo;
                }

                await CloseAsync(session);

                // Warko's brew: a soul before the map change, so the map he lands on draws him as one.
                if (elegidaAhora.PhantomPhoenix != 0)
                    PhantomHandler.Become(GameState.CharacterId, elegidaAhora.PhantomPhoenix);

                if (adonde == session.MapId)
                {
                    if (await TeleportHandler.ToMapAsync(session, adonde, session.State.CellId) < 0)
                        Console.WriteLine($"[NPC] Reply {reply}: could not reload map {adonde}.");
                }
                else
                    await WorldMoveHandler.TeleportAsync(session, adonde, elegidaAhora.TeleportCell);
                Console.WriteLine($"[NPC] Reply {reply}: leads to map {adonde}.");
                if (elegidaAhora.PhantomPhoenix != 0) await PhantomHandler.TellAsync(SessionContext.Current);

                // The orbalantir's, after the map change: the mutation taken away or given.
                if (elegidaAhora.EndsMutation) await MutationHandler.EndAsync(session);
                if (elegidaAhora.GivesMutation != 0) await MutationHandler.GiveAsync(stream, elegidaAhora.GivesMutation);
                return;
            }

            // Does this answer lead to another sentence? It is the only thing that makes this a
            // conversation instead of a loose question, and only the hand-written tree can say so: the
            // client carries the sentences and the answers but never which goes with which.
            // The choice taken above, not one looked up again: the mark it has just left hides it and
            // its twins alike, and the first of them would be taken -- the bounty hunter's tenth criminal
            // got the line of a paid one with no primaton.
            if (await SeguirLaConversacionAsync(session, reply, elegidaAhora)) return;

            int spokenTo = SessionContext.State.OpenDialogueNpcId;
            long spokenOn = SessionContext.State.OpenDialogueMapId != 0 ? SessionContext.State.OpenDialogueMapId : SessionContext.State.MapId;
            await CloseAsync(session);

            // The NPC goes from the map as the window shuts («leaves»): the larva caught. Only for
            // this character, as the mark the reply left only hides it from him.
            // And whoever goes with him («alsoLeaves»): the dummy the sacurador was healing.
            if (elegidaAhora != null && spokenOn == SessionContext.State.MapId)
            {
                var going = (elegidaAhora.Leaves ? new[] { spokenTo } : Array.Empty<int>()).Concat(elegidaAhora.AlsoLeaves);
                foreach (int npc in going)
                {
                    var gone = Npcs.Of(spokenOn).FirstOrDefault(s => s.NpcId == npc);
                    if (gone != null)
                        await session.SendAsync(new Game.ContextRemoveElementEvent(gone.ContextualId));
                }
            }

            // «Dar uma olhada no que ele tem a oferecer.»: the window shut, the shop opens.
            if (elegidaAhora is { OpensShop: true } && spokenOn == SessionContext.State.MapId)
            {
                var seller = Npcs.Of(spokenOn).FirstOrDefault(s => s.NpcId == spokenTo);
                if (seller != null) await OpenShopAsync(session, seller);
            }

            // Done by the objective's own binding, above: what comes with it goes to them too.
            if (completesAfterClosing != 0 && closedByReply.Contains(completesAfterClosing))
                await shared!.ShareTheRestAsync();

            bool gaveAfterClosing = false;
            if (completesAfterClosing != 0
                && (closedByReply.Contains(completesAfterClosing)
                    || await CompleteQuestFromReplyAsync(session, shared!, completesAfterClosing, giveFromReply: true)))
            {
                await GiveFromReplyAsync(session, elegidaAhora);
                gaveAfterClosing = true;
                // Whoever comes in once it is said and the window is shut: Selim Llenneb back in
                // the vault on «Respaldar a Becky y dirigirte hacia la puerta».
                if (elegidaAhora.ShowsNpc != 0) await ComeInAsync(elegidaAhora);
            }
            if (completesAfterClosing != 0)
                foreach (int objective in behindIt)
                    await CompleteQuestFromReplyAsync(session, shared!, objective);

            // «Lire le parchemin.»: what he hands over to be read, once the window is shut.
            if (elegidaAhora != null && elegidaAhora.Document != 0)
                await ReadingItemHandler.OpenAsync(session, elegidaAhora.Document);

            if (startsAfterClosing != 0)
            {
                await StartQuestFromReplyAsync(session, shared!);
                if (takesAfterStart) await TakeFromReplyAsync(session, elegidaAhora!);
                return;
            }

            // And an NPC who comes in and speaks once this one is done (Darmas, then Ganymed).
            if (elegidaAhora != null && elegidaAhora.ThenNpc != 0)
            {
                await ComesInAndSpeaksAsync(session, elegidaAhora.ThenNpc, elegidaAhora.ThenLine);
                // The same talk goes on, with the companions it had moved on.
                session.State.TalkFollowing = shared!.Talk;
                return;
            }

            if (reply != KamasMountainReply)
            {
                // Only when the closing objective above handed nothing over: Bizcana's follower
                // (15287) is given there and the line would say otherwise.
                if (!gaveAfterClosing) Console.WriteLine($"[NPC] Reply {reply}: gives nothing.");
                return;
            }

            GameState.Kamas += KamasMountainReward;
            DatabaseManager.SaveCurrentCharacter();

            await session.SendAsync(new Game.KamasUpdateEvent(GameState.Kamas));
            await session.SendAsync(InfoMessages.Message(ConnectionProtocol.KamasReceivedMessage, KamasMountainReward.ToString()));

            Console.WriteLine($"[NPC] The mountain of kamas pays {KamasMountainReward}; " +
                              $"they now have {GameState.Kamas}.");
        }

        /// <summary>
        /// If the chosen answer leads to another sentence, sends it and says yes.
        /// </summary>
        /// <remarks>
        /// Returns <c>false</c> when the conversation ends here, which is what happens with every NPC
        /// without a written tree: then the caller closes with the kld as always.
        ///
        /// The ioy does not say which NPC it comes from nor which sentence, so it is placed by the session
        /// state. If it does not fit -- the player has another window open, or none -- it is closed, which is
        /// the safe thing: leaving the window up is leaving it with no way out.
        /// </remarks>
        private static async Task<bool> SeguirLaConversacionAsync(GameSession session, long reply,
                                                                  Jondo.Unity.World.Content.DialogueChoice? chosen = null)
        {
            var estado = session.State;
            if (estado.OpenDialogueNpcId == 0 || reply == 0) return false;

            var conversacion = NpcDialogues.For(estado.OpenDialogueNpcId, estado.OpenDialogueMapId);
            var frase = conversacion?.Line(estado.OpenDialogueMessage);
            var elegida = chosen != null && frase != null && frase.Choices.Contains(chosen) ? chosen : frase?.Choice(reply, choice => SeLeOfrece(session, choice));
            if (elegida == null || elegida.Ends) return false;

            // A conquest role taken (Hal Ylanza): its certificate, or the line that says not yet.
            long next = elegida.Next;
            if (estado.OpenDialogueNpcId is 5175 or 5178 or 5181)
                next = await Managers.Quests.ChangeTiwabbitAsync(session, next, reply);
            if (estado.OpenDialogueNpcId == 5149 && estado.OpenDialogueMapId == 200803330)
                next = AnkabarQuiz.Next(session, estado.OpenDialogueMessage, reply, next);
            if (estado.OpenDialogueNpcId == 7716 && estado.OpenDialogueMapId == 234753031
                && Managers.Quests.Log?.Run(2536) is { } recipe)
                next = Managers.OsavoraRecipe.Next(recipe, estado.OpenDialogueMessage, reply, next, elegida.OtherwiseNext);

            // A reply that goes one way or the other by luck: the Kama Baraka's lever, won or lost.
            if (elegida.Chance > 0 && Random.Shared.Next(100) >= elegida.Chance)
            {
                Console.WriteLine($"[NPC] Reply {reply} loses its draw ({elegida.Chance} %): line {elegida.OtherwiseNext}.");
                next = elegida.OtherwiseNext;
                if (next == 0) return false;
            }

            // The zolla's card game (CardDuels): the hand chosen is kept, the cards turned over
            // decide the round, and asking who has won ends the game.
            long character = estado.CharacterId;
            if (elegida.Hand.Count > 0) Managers.CardDuels.Choose(character, elegida.Hand);
            if ((elegida.Duel && !Managers.CardDuels.Round(character))
                || (elegida.Verdict && !Managers.CardDuels.Won(character)))
            {
                next = elegida.OtherwiseNext;
                if (next == 0) return false;
            }

            if (elegida.KothRole != 0)
            {
                if (await Managers.KothRoles.BecomeAsync(session.Stream, elegida.KothRole, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()))
                    await AllianceHandler.RoleChangedAsync(character);
                else
                {
                    next = elegida.RefusedNext;
                    if (next == 0) return false;
                }
            }

            if (elegida.Trades > 0 || elegida.ExtensionFields.Count > 0)
            {
                var payment = DialoguePayment(elegida);
                if (payment.Cost > 0 || elegida.Trades > 0)
                {
                    long characterId = session.CharacterId;
                    if (payment.Currency?.AdjustBalance(characterId, -payment.Cost) != true)
                    {
                        next = elegida.RefusedNext;
                        if (next == 0) return false;
                    }
                    else if (elegida.Trades > 0)
                    {
                        bool delivered = false;
                        try
                        {
                            delivered = await Managers.Equipment.GiveAsync(session, elegida.Trades, elegida.TradeCount);
                        }
                        finally
                        {
                            if (!delivered) payment.Currency.AdjustBalance(characterId, payment.Cost);
                        }
                    }
                }
            }

            var siguiente = conversacion!.Line(next);
            if (siguiente == null)
            {
                // The editor checks this before saving, so getting here means the file was edited by
                // hand. It is said and closed instead of leaving the player looking at a window that does
                // not respond.
                Console.WriteLine($"[NPC] Reply {reply} of {estado.OpenDialogueNpcId} leads " +
                                  $"to line {next}, which is not written. It closes.");
                return false;
            }

            estado.OpenDialogueMessage = siguiente.Message;
            // Where he goes on from if he leaves now: the line he has come to, which a draw lost makes another.
            TalksLeft.Remember(session, conversacion, estado.OpenDialogueMapId, elegida, siguiente.Message);
            await PreguntarAsync(session, siguiente.Message,
                                 DungeonHandler.WithoutShutDoors(session, estado.OpenDialogueNpcId, estado.MapId,
                                     LasQueTocan(session, siguiente, conversacion, estado.OpenDialogueNpcId)),
                                 Npcs.TemplateOf(estado.OpenDialogueNpcId), siguiente);

            Console.WriteLine($"[NPC] Reply {reply} leads to line {siguiente.Message}, " +
                              $"with {Math.Max(siguiente.Choices.Count, 1)} replies.");
            return true;
        }

        /// <summary>
        /// Buying (kea). The client sends only the item and the quantity: the price is set by the server,
        /// which is the one that sent the catalogue.
        /// </summary>
        public static async Task BuyAsync(GameSession session, Game.ExchangeBuyRequest request)
        {
            using var context = SessionContext.Push(session); // Equipment and the shop state use the ambient owner.
            var (gid, quantity) = request;
            // Quantity is a proto3 scalar: omitted and zero both mean no valid purchase.
            if (gid == 0 || quantity <= 0 || quantity > MaxPurchase)
            {
                if (quantity > MaxPurchase) Console.WriteLine($"[NPC] Purchase of {quantity} x {gid} refused: over {MaxPurchase}.");
                return;
            }

            if (OpenShop == 0)
            {
                Console.WriteLine($"[NPC] Purchase of item {gid} with no shop open.");
                return;
            }

            // And that the vendor is still where the player is.
            //
            // The shop once stayed open on changing map, so one
            // could talk to a vendor, walk three maps away and keep buying from his catalogue from the
            // other side of the world. Looking only at «OpenShop != 0» is not enough: that says there
            // was a shop, not that there is one now.
            //
            // It is checked here and not only on changing map (OpenWindows), on purpose: this does not
            // depend on the way out.
            if (Managers.Npcs.Find(session.MapId, OpenShop) == null)
            {
                Console.WriteLine($"[NPC] Vendor {OpenShopNpc} is not on map " +
                                  $"{session.MapId}: the shop closes.");
                await CloseShopAsync(session);
                return;
            }

            // That the vendor who is open really has it: the catalogue is sent by us, so asking for
            // something else is not a valid purchase.
            bool sophrie = OsatopiaSeason.IsSophrie(OpenShopNpc);
            if (sophrie ? (gid!=27203 || quantity!=1 || !OsatopiaSeason.CanBuyDiploma(session))
                : !NpcShops.CanBuy(OpenShopNpc, gid,
                    criterion => PlayerCriteria.Met(criterion, session.MapId), ShopSubscriptionDays, quantity))
            {
                Console.WriteLine($"[NPC] Vendor {OpenShopNpc} does not sell item {gid}.");
                return;
            }

            // What is paid with here. Without a token shop it is the usual: kamas.
            var tokenShop = sophrie ? OsatopiaSeason.DiplomaShop() : TokenShops.Of(OpenShopNpc);
            long unit = tokenShop == null ? NpcShops.PriceOf(OpenShopNpc, gid) : TokenShops.PriceOf(tokenShop, gid);
            long price;
            try
            {
                price = checked(unit * quantity);
            }
            catch (OverflowException)
            {
                price = -1;
            }
            if (unit < 0 || price < 0 || (tokenShop != null && price > int.MaxValue))
            {
                Console.WriteLine($"[NPC] Purchase of {quantity} x {gid} at {unit} refused: the price does not hold.");
                return;
            }

            // The player's stack of tokens, if he has one. It is looked up by template in the
            // inventory: a token is a resource and stacks, so there is only one.
            long tokenUid = 0;
            int tokenLeft = 0;
            if (tokenShop != null)
            {
                // Out of the live inventory: tokens won after logging in were not in the login's list.
                foreach (var item in Equipment.All(session))
                {
                    if (item.Template != tokenShop.TokenGid || item.Position != Equipment.Bag) continue;
                    tokenUid = item.Uid;
                    tokenLeft = item.Quantity;
                    break;
                }

                if (tokenUid == 0 || tokenLeft < price)
                {
                    Console.WriteLine($"[NPC] Item {gid} costs {price} token(s) of " +
                                      $"{tokenShop.TokenGid} and there are only {tokenLeft}.");
                    return;
                }
            }
            else if (session.State.Kamas < price)
            {
                Console.WriteLine($"[NPC] Item {gid} costs {price} and there are only {session.State.Kamas}.");
                return;
            }

            long uid = NextUid();
            string effects = NpcShops.PurchasedEffects(OpenShopNpc, gid, DateTimeOffset.UtcNow);

            if (tokenShop == null
                ? !DatabaseManager.InsertCharacterItem(uid, session.CharacterId, gid, quantity, Equipment.Bag, effects)
                : !DatabaseManager.BuyWithTokens(session.CharacterId, uid, gid, quantity, effects,
                    tokenUid, tokenShop.TokenGid, (int)price, tokenLeft))
            {
                Console.WriteLine($"[NPC] Item {gid} could not be saved.");
                return;
            }

            Equipment.Add(session, uid, gid, quantity, Equipment.Bag, effects);

            if (tokenShop == null)
            {
                session.State.Kamas -= price;
                DatabaseManager.SaveCurrentCharacter();
            }
            else
            {
                // SQLite has already paid for the item. Bring the session's two inventory views up to date.
                Equipment.Remove(session, tokenUid, (int)price);
                tokenLeft -= (int)price;
                GameState.SetInventory(DatabaseManager.LoadInventory(session.CharacterId));
            }

            // The order is the measured one, and the two rounds of ivf/iun too: the real server sends
            // them identical before and after the kdg. Since both carry the total and not an increment,
            // repeating them throws nothing off.
            static string Number(long value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            List<string> parameters = [Number(gid), Number(uid), Number(quantity), Number(price)];
            var balance = new Game.KamasUpdateEvent(session.State.Kamas);

            if (tokenShop == null)
            {
                await session.SendAsync(new Game.TextInformationEvent(Game.TextInformationType.TextInformationMessage,
                    ConnectionProtocol.PurchaseMessage, parameters));
                await session.SendAsync(balance);
            }
            else
            {
                // The notice of the token purchase and the stack's new total. The ivj carries WHAT IS
                // LEFT, not what was spent: it can be seen in the capture's rune marketplace, where the
                // same stack goes 107 -> 117 -> 217 -> 1217.
                parameters.Add(Number(tokenShop.TokenGid));
                parameters.Add("0");
                await session.SendAsync(new Game.TextInformationEvent(Game.TextInformationType.TextInformationMessage,
                    ConnectionProtocol.TokenPurchaseMessage, parameters));
                await session.SendAsync(new Game.ObjectQuantityEvent(Game.ObjectOrigin.OriginUndefined,
                    new(checked((int)tokenUid), tokenLeft), []));
            }

            await session.SendAsync(new Game.ObjectAddedEvent(Game.ObjectOrigin.OriginUndefined,
                new(Equipment.Bag, false, InventoryMessages.FromCatalogue.Item(gid, Equipment.ParseEffects(effects),
                    quantity, uid, session.State.Language))));
            var weight = new Game.InventoryWeightEvent(checked((int)ConnectionProtocol.Carried(session.State)),
                checked((int)ConnectionProtocol.Capacity(session.State)));
            await session.SendAsync(weight);
            await session.SendAsync(new Game.ExchangeBoughtEvent());
            await session.SendAsync(balance);
            await session.SendAsync(weight);

            Console.WriteLine(tokenShop == null
                ? $"[NPC] Bought item {gid} x{quantity} (uid {uid}) for {price}; " +
                  $"{GameState.Kamas} kamas left."
                : $"[NPC] Bought item {gid} x{quantity} (uid {uid}) for {price} token(s) " +
                  $"of {tokenShop.TokenGid}; {tokenLeft} left.");
        }

        /// <summary>
        /// Selling to the vendor open (kem): the shop's «Vendre» and «Tout vendre»
        /// (NpcStoreUi::OnSellItem, OnSellAllItem), { f2 (repeated): { f1 how many, f2 the uid } },
        /// measured on one sold item, which nothing answered: «UNHANDLED CLIENT PACKET». Each stack
        /// leaves the bag (ivj, or ium for the last), and the vendor pays a tenth of the item's own
        /// price a unit, rounded up (<see cref="NpcShops.BuyBackOf"/>), with the purchase's
        /// lqn 252 and the purse (ivf).
        /// INFERRED: no capture sells, so the frames are the purchase's and the bag's.
        /// A token shop buys nothing back: what it would pay in is not known.
        /// </summary>
        internal static async Task SellAsync(GameSession session, Game.ExchangeObjectsSellRequest request)
        {
            using var actor = SessionContext.Push(session); // Equipment and the database inventory mirror use the current character.

            if (OpenShop == 0 || Managers.Npcs.Find(SessionContext.State.MapId, OpenShop) == null)
            {
                Console.WriteLine($"[NPC] A sale with no vendor open on map {SessionContext.State.MapId}.");
                if (OpenShop != 0) await CloseShopAsync(session);
                return;
            }
            if (OsatopiaSeason.IsSophrie(OpenShopNpc) || TokenShops.Of(OpenShopNpc) != null)
            {
                Console.WriteLine($"[NPC] Vendor {OpenShopNpc} takes tokens and buys nothing back.");
                return;
            }

            long earned = 0;
            int sold = 0;
            foreach (var (wanted, uid) in request.Objects)
            {
                if (uid <= 0 || wanted <= 0) continue;
                var item = Equipment.ByUid(session, uid);
                if (item == null || item.Position != Equipment.Bag
                    || ItemBinding.BlocksTransfer(item.Effects, DateTimeOffset.UtcNow)) continue;
                int quantity = Math.Min(wanted, item.Quantity);
                int left = item.Quantity - quantity;
                if (!DatabaseManager.DestroyCharacterItem(GameState.CharacterId, uid, quantity)) continue;
                Equipment.Remove(session, uid, quantity);

                long price = NpcShops.BuyBackOf(item.Template, quantity);
                GameState.Kamas += price;
                earned += price;
                sold++;

                await session.SendAsync(InventoryMessages.StackRemaining(uid, left));
                static string Number(long value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);
                await session.SendAsync(new Game.TextInformationEvent(Game.TextInformationType.TextInformationMessage,
                    ConnectionProtocol.PurchaseMessage, [Number(item.Template), Number(uid), Number(quantity), Number(price)]));
            }
            if (sold == 0) return;

            DatabaseManager.SaveCurrentCharacter();
            GameState.SetInventory(DatabaseManager.LoadInventory(GameState.CharacterId));

            await session.SendAsync(new Game.KamasUpdateEvent(session.State.Kamas));
            await InventoryMessages.WeighAsync(session);

            Console.WriteLine($"[NPC] Sold {sold} stack(s) to vendor {OpenShopNpc} for {earned}; {GameState.Kamas} kamas.");
        }

        /// <summary>
        /// The shop's close button (empty kla).
        ///
        /// The client sends it TWICE in a row, less than a millisecond apart, and the real server answers a
        /// single khd. That is why it closes at the first and the second falls away by itself: with no shop
        /// open any more, GameNodeProxy takes it to the zaap and that one has nothing open either.
        /// </summary>
        public static Task CloseShopAsync(GameSession session)
        {
            session.State.OpenNpcShopId = 0;
            session.State.OpenNpcShopNpcId = 0;
            return session.SendAsync(new Game.ExchangeLeaveEvent(false, Game.DialogType.DialogExchange));
        }

        /// <summary>
        /// The uid of the item just bought.
        ///
        /// This read MAX(Uid) from the database on every purchase, which handed them out fine but was not
        /// atomic: two purchases at once read the same maximum and return the same number, and the second
        /// overwrites the first's row. Now DatabaseManager hands them out for the whole server, in one go
        /// and with a counter.
        /// </summary>
        private static long NextUid() => DatabaseManager.NextItemUid();
    }
}
