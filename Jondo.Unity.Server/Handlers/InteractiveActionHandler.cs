using System;
using System.Net.Sockets;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Protocol;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>Single door for the <c>iwo</c> requests the client sends.</summary>
    public static class InteractiveActionHandler
    {
        public static async Task UseAsync(GameSession session, byte[] payload)
        {
            using var context = SessionContext.Push(session);
            var stream = session.Stream;
            byte[]? iwo = ConnectionProtocol.ReadPayload(payload, Op.Iwo);
            if (iwo == null) return;

            int skillInstanceId = 0;
            int elementId = 0;
            int houseInstance = 0;
            foreach (var field in ProtoMessage.Parse(iwo).Fields)
            {
                if (field.WireType != 0) continue;
                if (field.VarIntValue < 0 || field.VarIntValue > int.MaxValue)
                {
                    Console.WriteLine("[Interactives] iwo request with an out-of-range identifier.");
                    return;
                }
                if (field.FieldNumber == 1) skillInstanceId = (int)field.VarIntValue;
                else if (field.FieldNumber == 2) elementId = (int)field.VarIntValue;
                else if (field.FieldNumber == 3) houseInstance = (int)field.VarIntValue;
            }

            // Inside a dream, the doors are interactives that do not exist on the roleplay map,
            // so they are tried FIRST: the usual registry would not know what to do with them and
            // would leave them as «unknown use».
            if (await DreamHandler.TryDoorAsync(session, elementId)) return;

            long mapId = SessionContext.State.MapId;

            var lectura = Readables.Of(mapId, elementId);

            // A document guarded by a written fight: the first click on Gisgul's book sets the Bwork
            // bibliophile on the reader (1914), and only after the win does the book read.
            if (lectura != null && await ScriptedFightHandler.TryElementAsync(stream, mapId, elementId)) return;

            // It is noted before deciding what it does, and on purpose: there are conversations
            // that depend on having read something, and if this went after the dispatch an element
            // that ends up in «unknown use» -- like the tavern's notice, which is neither a zaap nor
            // a resource nor an objective -- would never leave a trace.
            //
            // UNLESS the reading asks something. Then the note waits for it to be accepted: a notice
            // with an accept button where looking at it were enough to have accepted it would turn
            // the button into decoration.
            bool apuntaAhora = lectura == null || !lectura.Asks;
            if (apuntaAhora && elementId != 0 && SessionContext.State.ElementsUsed.Add(elementId))
            {
                DatabaseManager.RememberElement(GameState.CharacterId, elementId);
            }

            // The staging the element plays when used (MapStagings): the tutorial's resources.
            if (elementId != 0) await Managers.MapStagings.PlayAsync(session, Managers.MapStagings.OfElement(mapId, elementId));

            // Is it something to be read? It goes before quests because a notice is not an
            // objective: the tavern's job offer does not appear in any step of the quest it opens,
            // and it still has to be shown.
            // A spyglass: the sight its skill names, in use with that skill and then its picture, as
            // any reading. The quest that asks for it to be used («Use Dr Seezme's telescope») hears
            // the click after the sight is shown.
            if (lectura is { Views.Length: > 0 })
            {
                var view = lectura.ViewFor(elementId, skillInstanceId);
                if (view == null)
                {
                    Console.WriteLine($"[Readables] Element {elementId} of {mapId} has no sight for instance {skillInstanceId}.");
                    return;
                }
                await Jondo.Protocol.NetworkMessage.WriteFrameAsync(stream, ConnectionProtocol.Push(Op.Iwn,
                    ConnectionProtocol.BuildElementInUse(elementId, view.Value.Skill, SessionContext.State.CharacterId)));
                await ReadingItemHandler.OpenAsync(stream, view.Value.Document);
                Console.WriteLine($"[Readables] Element {elementId} of {mapId} shows document {view.Value.Document} (skill {view.Value.Skill}).");
                await Managers.Quests.OnInteractiveUsedAsync(session, mapId, elementId, skillInstanceId);
                return;
            }

            if (lectura != null)
            {
                // In use by whoever reads it, then the document: iwn and kkt, the order of every
                // reading in the captures.
                await Jondo.Protocol.NetworkMessage.WriteFrameAsync(stream, ConnectionProtocol.Push(Op.Iwn,
                    ConnectionProtocol.BuildElementInUse(elementId, Readables.Skill, SessionContext.State.CharacterId)));

                // A plain document awaits its close button; one that asks closes as the question does.
                if (lectura.Asks)
                    await Jondo.Protocol.NetworkMessage.WriteFrameAsync(stream,
                        ConnectionProtocol.Push(Op.Kkt, Pb.New().Var(2, lectura.DocumentFor(SessionContext.State.CharacterId)).Build()));
                else
                    await ReadingItemHandler.OpenAsync(stream, lectura.DocumentFor(SessionContext.State.CharacterId));

                // And after it, if it asks, the question. After the document because first one reads
                // and then decides, which is the order a person does it in.
                if (lectura.Asks)
                {
                    var respuestas = new System.Collections.Generic.List<long> { lectura.Accept };
                    if (lectura.Decline != 0) respuestas.Add(lectura.Decline);

                    await Jondo.Protocol.NetworkMessage.WriteFrameAsync(stream,
                        ConnectionProtocol.Push(Op.Ios,
                            ConnectionProtocol.BuildNpcQuestion(lectura.Question, respuestas)));
                }

                Console.WriteLine($"[Readables] Document {lectura.DocumentFor(SessionContext.State.CharacterId)} of element " +
                                  $"{elementId} is read{(lectura.Asks ? ", with a question" : "")}.");

                // And a quest that asked to read it (the Dofusarium's statues, the temple's book).
                if (!lectura.Asks)
                {
                    await Managers.Quests.OnReadAsync(session, mapId);
                    // The temple's statue beside the book now offers the way back to Astrub.
                    await InteractiveWaysHandler.RefreshAsync(stream, mapId);
                }
                return;
            }

            // Is it something a quest asks to click? It is looked at BEFORE the registry, because a
            // stele is neither a zaap nor a resource: it is not in the registry and its only reason
            // to exist is the quest. It is what the tutorial capture does -- six clicks on elements
            // 541424-541429 and after each one the client asking «ieo {1629}» --, and what nobody did:
            // until now a click like that fell into the «unknown use» branch.
            // A phoenix: a soul rises, and only then does the quest that asked for it hear of it.
            if (await PhantomHandler.TryPhoenixAsync(stream, mapId, elementId)) return;

            // The time explosives' workshop and places: before the quests, whose objectives they
            // tick only once the right explosive goes off.
            if (await TimeExplosivesHandler.TryAsync(session, mapId, elementId, skillInstanceId)) return;

            if (await Managers.Quests.OnInteractiveUsedAsync(session, mapId, elementId, skillInstanceId))
            {
                // A statue prayed at no longer offers «Rezar».
                if (InteractiveWays.Has(mapId, elementId)) await InteractiveWaysHandler.RefreshAsync(stream, mapId);
                // A way the quest asked to take still takes the character: the mine's cart ticks
                // «get in the cart» and then rides down, as any other use of it does.
                // So does a named way: the statue's «Hacia el territorio de los dioses» (48) is what
                // «La colère des dieux» asks to take, and it leads to the gods' territory
                // (content/interactives/ways.json); a way that leads nowhere, «Rezar», stays put.
                if (InteractiveRegistry.TryResolveUse(mapId, elementId, skillInstanceId, out var way, out var ride))
                {
                    if (ride.Kind == InteractiveActionKind.Teleport)
                        await TeleportHandler.UseAsync(stream, way.Element.Id, ride.SkillId);
                    else if (ride.Kind == InteractiveActionKind.Way)
                        await InteractiveWaysHandler.UseAsync(stream, way, ride);
                }
                return;
            }

            // An element that starts a written fight (npc_fights.json «element»): the Xelorium's
            // old chest ambushes whoever opens it. After the quests, whose objective may be the very
            // click that comes once the fights are won.
            if (await ScriptedFightHandler.TryElementAsync(stream, mapId, elementId)) return;

            // The day's room's altar: the offering's prayer.
            if (await AlmanaxOfferingHandler.OnAltarUsedAsync(stream, mapId, elementId)) return;

            // Something that only speaks (InteractiveMessages): a tombstone's epitaph, a statue, the
            // hourglass that sends you back out. After the quests, which take the element first when
            // it is one of their objectives; as the official server does it: in use, then the message.
            var said = InteractiveMessages.Of(mapId, elementId);
            if (said != null)
            {
                await Jondo.Protocol.NetworkMessage.WriteFrameAsync(stream, ConnectionProtocol.Push(Op.Iwn,
                    ConnectionProtocol.BuildElementInUse(elementId, said.Skill, SessionContext.State.CharacterId)));
                // The lever of a plate gate (gates.json "lever"): it opens the door only while the others
                // stand on the slabs in the room's shape, and says so when they do not.
                if (await Managers.PlateGates.PulledAsync(stream, mapId, elementId, SessionContext.State.CharacterId))
                {
                    Console.WriteLine($"[PlateGates] Lever {elementId} on {mapId} pulled.");
                    return;
                }
                // A puzzle's element answers by what the character carries and has done: the prison's
                // padlock rattles without the lockpick and opens with it (PuzzleCase). With no case
                // that holds it says what the row says.
                string puzzleKey = $"{mapId}:{elementId}";
                var answer = said.Cases.Length > 0 ? PuzzleHandler.Pick(said.Cases, puzzleKey) : null;
                if (answer != null)
                {
                    await PuzzleHandler.PlayAsync(stream, answer, $"element {elementId} of {mapId}", puzzleKey);
                    return;
                }
                if (said.Message != 0)
                    await Jondo.Protocol.NetworkMessage.WriteFrameAsync(stream, ConnectionProtocol.Push(Op.Lqn,
                        ConnectionProtocol.BuildInfoMessage(InfoMessages.Info, said.Message,
                            InteractiveMessages.Fill(said, SessionContext.State.CharacterName, DateTimeOffset.Now))));
                // What it hands over (the urn of Kanniball Village's exit and its spell scroll), once
                // its criterion holds; refused as a passage's criterion is otherwise.
                if (said.Gives.Length > 0) await HandOutAsync(stream, mapId, elementId, said);
                // A lever of an ordered row opens and sends only when the row is complete.
                bool complete = InteractiveMessages.Pull(SessionContext.State.CharacterId, mapId, said);
                if (said.Opens != 0 && complete)
                {
                    await Jondo.Protocol.NetworkMessage.WriteFrameAsync(stream, ConnectionProtocol.Push(Op.Iwf,
                        ConnectionProtocol.BuildElementState(said.OpensCell, said.Opens, said.OpensState)));
                    if (said.Frees.Length + said.Blocks.Length > 0)
                        await Jondo.Protocol.NetworkMessage.WriteFrameAsync(stream,
                            ConnectionProtocol.Push(Op.Jqx, Obstacles(said.Frees, said.Blocks)));
                    if (said.ClosesAfter > 0) _ = ShutLaterAsync(session, mapId, said);
                }
                if (said.Emote != 0) await Emotes.LearnAsync(session, said.Emote);
                Console.WriteLine($"[InteractiveMessages] Element {elementId} on {mapId} says {said.Message}.");
                if (said.ToMap != 0 && complete) await TeleportHandler.ToMapAsync(stream, said.ToMap, said.ToCell);
                return;
            }

            if (!InteractiveRegistry.TryResolveUse(mapId, elementId, skillInstanceId,
                                                   out var interactive, out var action))
            {
                Console.WriteLine($"[Interactives] Unknown use: map {mapId}, element " +
                                  $"{elementId}, instance {skillInstanceId}.");
                return;
            }

            switch (action.Kind)
            {
                case InteractiveActionKind.Zaap:
                    await ZaapTravelHandler.OpenAsync(stream, interactive.Element, action.SkillId);
                    break;
                case InteractiveActionKind.Chest:
                    await ChestHandler.OpenAsync(stream, interactive.Element.Id, action.SkillId);
                    break;
                case InteractiveActionKind.Lottery:
                    await LotteryHandler.DrawAsync(stream, interactive.Element.Id, action.SkillId);
                    break;
                case InteractiveActionKind.Dream:
                    await DreamHandler.ShowAsync(session);
                    break;
                case InteractiveActionKind.DreamDoor:
                    // TryDoorAsync has already been tried further up, before the normal dispatch. If
                    // it gets here, that door does not belong to the room he is in: it may be one of
                    // the other two on the map, or somebody pressing a door with no dream in progress.
                    // Nothing is done, which is better than taking him to a room that is not his.
                    Console.WriteLine($"[Dreams] Door {interactive.Element.Id} clicked and it " +
                                      "leads to no exit of the current room.");
                    break;
                case InteractiveActionKind.Zaapi:
                    await ZaapiTravelHandler.OpenAsync(stream, interactive.Element, action.SkillId);
                    break;
                case InteractiveActionKind.AnomalyExit:
                    await AnomalyHandler.ExitAsync(stream, interactive.Element, action.SkillId);
                    break;
                case InteractiveActionKind.AnomalyClock:
                    await AnomalyHandler.ClockAsync(stream, interactive.Element, action.SkillId);
                    break;
                case InteractiveActionKind.GargandiasWay:
                    await GargandiasHandler.UseAsync(stream, interactive.Element, interactive.Type, action.SkillId);
                    break;
                case InteractiveActionKind.AlmanaxWay:
                    await AlmanaxTempleHandler.UseAsync(stream, interactive.Element, interactive.Type, action.SkillId);
                    break;
                case InteractiveActionKind.Transport:
                    await TransportTravelHandler.OpenAsync(stream, interactive.Element, action.SkillId);
                    break;
                case InteractiveActionKind.Bin:
                    await BinHandler.OpenAsync(stream, interactive.Element.Id, action.SkillId);
                    break;
                case InteractiveActionKind.HouseDoor:
                    await HouseHandler.UseDoorAsync(stream, interactive, action, houseInstance);
                    break;
                case InteractiveActionKind.HouseChest:
                    await HouseHandler.UseChestAsync(stream, interactive, action);
                    break;
                case InteractiveActionKind.GuildChest:
                    await GuildChestHandler.OpenAsync(stream, interactive.Element.Id, action.SkillId);
                    break;
                case InteractiveActionKind.HouseExit:
                    await HouseHandler.LeaveAsync(stream, interactive.Element.Id, action.SkillId);
                    break;
                case InteractiveActionKind.Teleport:
                    await TeleportHandler.UseAsync(stream, interactive.Element.Id, action.SkillId);
                    break;
                case InteractiveActionKind.Gather:
                    await GatheringHandler.GatherAsync(session, interactive.Element.Id, action.SkillId);
                    break;
                case InteractiveActionKind.Workshop:
                    await WorkshopHandler.OpenAsync(session, interactive.Element.Id, action.SkillId);
                    break;
                case InteractiveActionKind.GuildFounding:
                    await GuildHandler.OpenFoundingAsync(stream, interactive.Element.Id, action.SkillId);
                    break;
                case InteractiveActionKind.AllianceFounding:
                    await AllianceHandler.UseTempleAsync(stream, interactive.Element.Id, action.SkillId);
                    break;
                case InteractiveActionKind.Marketplace:
                    await MarketplaceHandler.OpenAsync(interactive.Element.Id, action.SkillId);
                    break;
                case InteractiveActionKind.RaidLantern:
                    await GuildRaidLuminarium.PressAsync(stream, GameState.CharacterId, mapId,
                                                         interactive.Element.Id, action.SkillId);
                    break;
                case InteractiveActionKind.PaddockGate:
                    await BreedingHandler.UseGateAsync(stream, interactive.Element.Id, action.SkillId);
                    break;
                case InteractiveActionKind.Recycle:
                    await RecycleHandler.OpenAtPrismAsync(stream, interactive.Element.Id, action.SkillId);
                    break;
                case InteractiveActionKind.TopTaxCollectors:
                    await TaxCollectorHandler.ShowTopsAsync(stream, interactive.Element.Id, action.SkillId);
                    break;
                case InteractiveActionKind.TimeDetonator:
                    // Dealt with before the quests (TimeExplosivesHandler.TryAsync).
                    break;
                case InteractiveActionKind.AbyssLever:
                    await AbyssalBase.PullAsync(stream, mapId, interactive.Element.Id, action.SkillId);
                    break;
                case InteractiveActionKind.RaidStatue:
                    await GuildRaidExecrabe.PressAsync(stream, GameState.CharacterId, mapId,
                                                       interactive.Element.Id, action.SkillId);
                    break;
                case InteractiveActionKind.RaidManuscript:
                    await GuildRaidSanctuary.TearAsync(stream, GameState.CharacterId, mapId, interactive.Element.Id);
                    break;
                case InteractiveActionKind.RaidFlower:
                    await GuildRaidMonochrome.PressAsync(stream, GameState.CharacterId, mapId,
                                                         interactive.Element.Id, action.SkillId);
                    break;
                case InteractiveActionKind.RaidGardenSquare:
                case InteractiveActionKind.RaidGardenButton:
                    await GuildRaidEnclave.PressAsync(stream, GameState.CharacterId, mapId,
                                                      interactive.Element.Id, action.SkillId);
                    break;
                case InteractiveActionKind.RaidPaperBoat:
                case InteractiveActionKind.RaidCannonBall:
                    await GuildRaidBelladona.PressAsync(stream, GameState.CharacterId, mapId,
                                                        interactive.Element.Id, action.SkillId);
                    break;
                case InteractiveActionKind.RaidChessPiece:
                    await GuildRaidEfedra.PressAsync(stream, GameState.CharacterId, mapId,
                                                     interactive.Element.Id, action.SkillId);
                    break;
                case InteractiveActionKind.TowerRoom:
                    await TravelersTowerHandler.UseRoomAsync(stream, interactive, action);
                    break;
                case InteractiveActionKind.TowerCreator:
                    await TravelersTowerHandler.UseCreatorAsync(stream, interactive, action);
                    break;
                case InteractiveActionKind.TowerPortal:
                    await TravelersTowerHandler.UsePortalAsync(stream, interactive, action);
                    break;
                case InteractiveActionKind.DimensionExit:
                    await TravelersTowerHandler.UseWayBackAsync(stream, interactive, action);
                    break;
                case InteractiveActionKind.FissureModel:
                    await TreasureHuntHandler.LocateFissureAsync(stream, interactive, action);
                    break;
                case InteractiveActionKind.TreasureBox:
                    await TreasureHuntHandler.UseBoxAsync(stream, interactive, action);
                    break;
                case InteractiveActionKind.PlanningTable:
                    await TreasureHuntHandler.OpenPlanningTableAsync(stream, interactive, action);
                    break;
                case InteractiveActionKind.Way:
                    await InteractiveWaysHandler.UseAsync(stream, interactive, action);
                    break;
                default:
                    throw new InvalidOperationException($"Unhandled interactive action: {action.Kind}.");
            }
        }
        /// <summary>
        /// The items an interactive that says something also puts in the bag (InteractiveMessages.Said
        /// .Gives): each one he carries none of, with «Has conseguido» after it (lqn 21), as a quest
        /// element's hand-out. A criterion not met is answered as an item's or a passage's is.
        /// </summary>
        private static async Task HandOutAsync(NetworkStream stream, long mapId, int elementId, InteractiveMessages.Said said)
        {
            if (said.Criterion.Length > 0 && !ItemCriteria.Holds(said.Criterion))
            {
                await Jondo.Protocol.NetworkMessage.WriteFrameAsync(stream, ConnectionProtocol.Push(Op.Lqn,
                    ConnectionProtocol.BuildInfoMessage(InfoMessages.Warning, ItemCriteria.RefusalOf(said.Criterion))));
                Console.WriteLine($"[InteractiveMessages] Element {elementId} on {mapId}: «{said.Criterion}» not met.");
                return;
            }
            bool took = said.UpTo.Count > 0 && InteractiveMessages.Took(SessionContext.State.CharacterId, mapId, elementId);
            foreach (var (item, count) in InteractiveMessages.HandOut(said, Equipment.HowMany, took))
            {
                // a roleplay buff goes on as the official server put it on (Sufokia's 538581: iqx «Desarranjo
                // Sufokiano» 31477, lof 21, kjm), anything else in the bag
                if (!await QuestFollowers.GiveAsync(stream, item, count)) continue;
                await Jondo.Protocol.NetworkMessage.WriteFrameAsync(stream, ConnectionProtocol.Push(Op.Lqn,
                    ConnectionProtocol.BuildSystemMessage(InfoMessages.ItemGained,
                        count.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        item.ToString(System.Globalization.CultureInfo.InvariantCulture))));
                Console.WriteLine($"[InteractiveMessages] Element {elementId} on {mapId} gives {count}x{item}.");
            }
        }

        /// <summary>jrg { f1: state, f2: cell } per cell, walkable being zero and left out (PlateGates).</summary>
        private static byte[] Obstacles(int[] walkable, int[] blocked)
        {
            var list = Pb.New();
            foreach (int cell in walkable) list.Msg(1, Pb.New().Var(2, cell));
            foreach (int cell in blocked) list.Msg(1, Pb.New().Var(1, 1).Var(2, cell));
            return list.Build();
        }

        /// <summary>
        /// The opened element shuts again after its seconds (InteractiveMessages.Said.ClosesAfter): its
        /// state back to zero and the cells it had freed blocked, for whoever is still on the map --
        /// the hidden door 471367 back to state 0 and cell 277 blocked, ten seconds after the piano, on
        /// the official server.
        /// </summary>
        private static async Task ShutLaterAsync(GameSession session, long mapId, InteractiveMessages.Said said)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(said.ClosesAfter));
                if (session.State.MapId != mapId) return;
                await session.SendAsync(ConnectionProtocol.Push(Op.Iwf,
                    ConnectionProtocol.BuildElementState(said.OpensCell, said.Opens, 0)));
                await session.SendAsync(ConnectionProtocol.Push(Op.Jqx, Obstacles(said.Blocks, said.Frees)));
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[InteractiveMessages] Shutting {said.Opens} on {mapId}: {ex.Message}");
            }
        }
    }
}
