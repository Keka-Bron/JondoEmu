using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.World.Quests;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>Single door for the <c>iwo</c> requests the client sends.</summary>
    public static class InteractiveActionHandler
    {
        internal static bool CanPullHideoutLever(long map, int element, int breed) => (map, element) switch
        {
            (214436864, 539675) => breed is 4 or 13 or 3,  // Sram, Rogue, Enutrof
            (214436866, 539677) => breed is 10 or 5 or 14, // Sadida, Xelor, Masqueraider
            (214436868, 539698) => breed is 2 or 18 or 12, // Osamodas, Ouginak, Pandawa
            _ => true,
        };

        // [−14,−9] Map artwork: logs, fish, meat, grain and herbs respectively.
        internal static int CauldronStationJob(int element) => element switch
        {
            539599 => 2,
            539605 => 36,
            539609 => 41,
            539612 => 28,
            539615 => 26,
            _ => 0,
        };

        private static int KainStationJob(int element) => element switch
        {
            539704 => 63, // jewelmagus
            539705 => 26, // alchemist
            539706 => 24, // miner
            _ => 0,
        };

        public static async Task UseAsync(GameSession session, InteractiveUseRequest request)
        {
            using var context = SessionContext.Push(session);
            var (skillInstanceId, elementId, specificInstanceId) = request;
            if (skillInstanceId < 0 || elementId < 0 || specificInstanceId is < 0)
            {
                Console.WriteLine("[Interactives] Use request with a negative identifier.");
                return;
            }

            long mapId = session.MapId;
            bool resolved = InteractiveRegistry.TryResolveUse(mapId, elementId, skillInstanceId,
                                                             out var interactive, out var action);
            if (resolved)
            {
                if (action.Kind == InteractiveActionKind.PassageMarker) return;
                elementId = interactive.Element.Id;
            }
            if (mapId == PandamoniumRitual.Map && elementId == PandamoniumRitual.Statue
                && PandamoniumRitual.Refusal(session, DateTimeOffset.UtcNow) is { } message)
            {
                await session.SendAsync(new TextInformationEvent(TextInformationType.TextInformationMessage,
                    InfoMessages.FreeText, [CommandTexts.Get(session.State.Language, message)]));
                return;
            }
            if (resolved && action.Kind == InteractiveActionKind.Offering)
            {
                await OfferingHandler.UseAsync(session, interactive, action);
                return;
            }
            // The rock is a real multi-action recipe, not a generic quest-prop click.
            if (resolved && action.Kind == InteractiveActionKind.RepellentRecipe)
            {
                await CrocuzkoRepellent.UseAsync(session, interactive, action);
                return;
            }
            // A door's destination belongs to the dream, not the roleplay map. Resolve an
            // omitted element ID first, but let the active room consume the click before scenery.
            if ((!resolved || action.Kind == InteractiveActionKind.DreamDoor) &&
                await DreamHandler.TryDoorAsync(session, elementId, skillInstanceId)) return;
            // A contradictory selection is not a click on the registered element. Refuse it
            // before remembering the click or firing a staging. Content-only elements still run.
            // A spyglass's sights are instances of their own (Readables.ViewInstance), not the element's skill.
            bool sight = elementId != 0 && Readables.Of(mapId, elementId)?.ViewFor(elementId, skillInstanceId) != null;
            if (!resolved && !sight && (elementId == 0 || InteractiveRegistry.HasActionsAt(mapId, elementId) ||
                Interactives.ByElementId(mapId, elementId).Id == 0 ||
                (skillInstanceId != 0 && skillInstanceId != Interactives.SkillInstanceOf(elementId))))
            {
                Console.WriteLine($"[Interactives] Unresolved selection: map {mapId}, element {elementId}, instance {skillInstanceId}.");
                return;
            }

            // The thieves' hideout shares its first floors with Gromeo's investigation.
            // Anyone of a suitable class can pull a lever for another player. Only the
            // jewel hunt needs the first two locks, the library conceals the final room.
            int lever = (mapId, elementId) switch
            {
                (214436864, 523134) => 539675,
                (214436866, 523137) => 539677,
                (214436868, 539074) => 539698,
                _ => 0,
            };
            if (lever != 0 && (lever == 539698 || session.State.Quests?.ObjectivePending(2666) == true)
                && !InteractiveTriggers.TargetsOn(mapId).Any(t =>
                    t.Target.Element == lever && t.State == InteractiveTriggers.OpenState)) return;
            if (!CanPullHideoutLever(mapId, elementId, session.State.Breed)) return;

            // The three stations may be operated by one artisan or by several.
            // Only a qualified pull opens its own timed trigger. Check all three
            // before the quest can consume the crystal and reagents at the square.
            if (mapId == 214435842)
            {
                int job = KainStationJob(elementId);
                if (job != 0 && session.State.JobLevel(job) < 116) return;
                if (elementId == 539597)
                {
                    var active = new HashSet<int>();
                    foreach (var (target, state) in InteractiveTriggers.TargetsOn(mapId))
                        if (state == InteractiveTriggers.OpenState && KainStationJob(target.Element) != 0)
                            active.Add(target.Element);
                    if (active.Count != 3) return;
                }
            }

            // The five trades can be supplied by the same character or by helpers.
            if (mapId == 148112899)
            {
                int job = CauldronStationJob(elementId);
                if (job != 0 && session.State.JobLevel(job) < 158) return;
                if (elementId == 501591)
                {
                    var jobs = new HashSet<int>();
                    foreach (var (target, state) in InteractiveTriggers.TargetsOn(mapId))
                        if (state == InteractiveTriggers.OpenState && CauldronStationJob(target.Element) is > 0 and var artisan)
                            jobs.Add(artisan);
                    if (jobs.Count != 5) return;
                }
            }

            if (await VulkaniaShells.TryGatherAsync(session, mapId, elementId)) return;
            if (await AerafalAuspices.TryUseAsync(session, mapId, elementId)) return;

            // A configured encounter harvest owns its click before any quest/scenery credit.
            if (await ScriptedElementHarvests.TryUseAsync(session, mapId, elementId)) return;

            // Optional linked cooperative controls own only their explicitly configured
            // native levers. They acknowledge/release every pull and never tick a quest.
            if (await LinkedPlateCircuits.TryUseAsync(session, mapId, elementId)) return;

            var lectura = Readables.Of(mapId, elementId);
            var said = InteractiveMessages.Of(mapId, elementId)?.ForPlayer(c => ItemCriteria.Holds(c));
            // A quest interior can share an owned house's street door (1730).
            // Only Enter can inspect the lock or return to the quest map.
            // Let the usual instance and owner checks handle all other uses.
            if (resolved && action.Kind == InteractiveActionKind.HouseDoor && said is { ToMap: > 0 })
            {
                if (action.SkillId != Houses.EnterSkill)
                {
                    await HouseHandler.UseDoorAsync(session, interactive, action, specificInstanceId ?? 0);
                    return;
                }
                if (said.Criterion.Length == 0 || !ItemCriteria.Holds(said.Criterion)) said = null;
            }
            session.State.CloseDocument();

            // The Maimane pedestal also teaches an emote. Before its book is unlocked
            // keep the normal pedestal interaction, including the first quest click.
            if (said is { Emote: > 0 } && lectura is { Criterion.Length: > 0 }
                && !ItemCriteria.Holds(lectura.Criterion)) lectura = null;

            if (lectura is { Criterion.Length: > 0 } && !ItemCriteria.Holds(lectura.Criterion))
            {
                await session.SendAsync(new TextInformationEvent(TextInformationType.TextInformationError,
                    ItemCriteria.RefusalOf(lectura.Criterion), []));
                return;
            }

            // A document guarded by a written fight: the first click on Gisgul's book sets the Bwork
            // bibliophile on the reader (1914), and only after the win does the book read.
            if (lectura != null && NpcFights.ForElement(mapId, elementId, session.State.ElementsUsed.Contains) is { } guard)
            {
                await ScriptedFightHandler.StartAsync(session, guard, mapId);
                return; // Even an unavailable encounter must not unlock its book.
            }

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
                await Managers.MapStagings.PlayAsync(session, Managers.MapStagings.OfElement(mapId, elementId));
                await session.SendAsync(InteractiveUseMessages.Started(session, elementId, view.Value.Skill));
                await ReadingItemHandler.OpenAsync(session, view.Value.Document);
                Console.WriteLine($"[Readables] Element {elementId} of {mapId} shows document {view.Value.Document} (skill {view.Value.Skill}).");
                await Managers.Quests.OnInteractiveUsedAsync(session, mapId, elementId, skillInstanceId);
                return;
            }

            if (lectura != null)
            {
                await ReadingItemHandler.ReadElementAsync(session, elementId, lectura);
                return;
            }

            // Record scenery clicks too: later dialogue and quest props depend on them.
            if (session.State.ElementsUsed.Add(elementId)) DatabaseManager.RememberElement(session.CharacterId, elementId);
            await Managers.MapStagings.PlayAsync(session, Managers.MapStagings.OfElement(mapId, elementId));

            // Is it something a quest asks to click? It is looked at BEFORE the registry, because a
            // stele is neither a zaap nor a resource: it is not in the registry and its only reason
            // to exist is the quest. It is what the tutorial capture does -- six clicks on elements
            // 541424-541429 and after each one the client asking «ieo {1629}» --, and what nobody did:
            // until now a click like that fell into the «unknown use» branch.
            // A phoenix: a soul rises, and only then does the quest that asked for it hear of it.
            if (await PhantomHandler.TryPhoenixAsync(session, mapId, elementId)) return;

            // The time explosives' workshop and places: before the quests, whose objectives they
            // tick only once the right explosive goes off.
            if (await TimeExplosivesHandler.TryAsync(session, mapId, elementId, skillInstanceId)) return;

            // An explicit guard owns its original use before the quest sees it. A failed
            // start must not turn a guarded pile into a free objective completion.
            // Other scripted fights retain their existing dispatch order below.
            if (NpcFights.ForElement(mapId, elementId, session.State.ElementsUsed.Contains)
                is { BeforeQuest: true } questGuard)
            {
                await ScriptedFightHandler.StartAsync(session, questGuard, mapId);
                return;
            }

            // Only an objective pending BEFORE this use can opt into its follow-up fight.
            // The completion callback also covers OnlyGives, so it is not proof of a tick.
            var pendingAfterClick = new HashSet<int>();
            foreach (var fight in NpcFights.OnMap(mapId))
                if (fight.ElementId == elementId && fight.AfterClickObjective > 0
                    && session.State.Quests?.ObjectivePending(fight.AfterClickObjective) == true)
                    pendingAfterClick.Add(fight.AfterClickObjective);
            QuestBinding? inspectedBinding = null;
            QuestBinding? acceptedInspection = null;
            bool stayOnMap = false, inspectionCompleted = false;
            if (await Managers.Quests.OnInteractiveUsedAsync(session, mapId, elementId, skillInstanceId,
                binding => { stayOnMap = binding.StayOnMap; inspectionCompleted = true; inspectedBinding = acceptedInspection = binding; },
                binding => { stayOnMap = binding.StayOnMap; acceptedInspection = binding; },
                () => stayOnMap = true))
            {
                if (session.MapId == mapId && acceptedInspection != null &&
                    MapStagings.OfInspection(mapId, elementId, acceptedInspection.QuestId, acceptedInspection.ObjectiveId) is { } scene)
                {
                    await MapStagings.PlayAsync(session, scene.Stagings);
                    if (scene.Message > 0)
                        await session.SendAsync(new TextInformationEvent(TextInformationType.TextInformationMessage, scene.Message, []));
                    if (inspectionCompleted)
                    {
                        await MapStagings.PlayAsync(session, scene.CompletedStagings);
                        if (scene.ThenNpc > 0 && Npcs.OnMap(mapId).FirstOrDefault(n => n.NpcId == scene.ThenNpc) is { } speaker)
                            await NpcHandler.InteractAsync(session, new(Npcs.Talk, mapId, checked((int)speaker.ContextualId)));
                    }
                }
                // An inspection can also reveal a native scene opening. Play only that
                // physical consequence after its objective has validated, including when
                // StayOnMap suppresses travel; do not replay hand-outs or other effects.
                if (inspectionCompleted && said is { Opens: > 0 } &&
                    (said.Criterion.Length == 0 || ItemCriteria.Holds(said.Criterion)))
                    await OpenAsync(session, mapId, said,
                        InteractiveMessages.Pull(session.CharacterId, mapId, said));
                // A statue prayed at no longer offers «Rezar».
                if (InteractiveWays.Has(mapId, elementId)) await InteractiveWaysHandler.RefreshAsync(session, mapId);
                // A content opt-in owns only the objective this very click closed. Re-check
                // the real journal after CloseAsync and the normal fight criterion after the tick.
                // No opt-in changes ordinary inspections; retries keep the existing path below.
                if (inspectedBinding is { OnlyGives: false }
                    && pendingAfterClick.Contains(inspectedBinding.ObjectiveId)
                    && session.State.Quests?.ObjectiveDone(inspectedBinding.ObjectiveId) == true
                    && NpcFights.ForElement(mapId, elementId, session.State.ElementsUsed.Contains) is { } afterClick
                    && afterClick.AfterClickObjective == inspectedBinding.ObjectiveId)
                {
                    await ScriptedFightHandler.StartAsync(session, afterClick, mapId);
                    return;
                }
                // A way the quest asked to take still takes the character: the mine's cart ticks
                // «get in the cart» and then rides down, as any other use of it does.
                // So does a named way: the statue's «Hacia el territorio de los dioses» (48) is what
                // «La colère des dieux» asks to take, and it leads to the gods' territory
                // (content/interactives/ways.json); a way that leads nowhere, «Rezar», stays put.
                if (resolved && !stayOnMap)
                {
                    if (action.Kind == InteractiveActionKind.Teleport)
                        await TeleportHandler.UseAsync(session, interactive.Element.Id, action.SkillId);
                    else if (action.Kind == InteractiveActionKind.Way)
                        await InteractiveWaysHandler.UseAsync(session, interactive, action);
                }
                return;
            }

            // An element that starts a written fight (npc_fights.json «element»): the Xelorium's
            // old chest ambushes whoever opens it. After the quests, whose objective may be the very
            // click that comes once the fights are won.
            if (await ScriptedFightHandler.TryElementAsync(session, mapId, elementId)) return;

            // Zuhul's altar: the reinforcements for the summit's fight (ZuhulAltar).
            if (await ZuhulAltarHandler.OnUsedAsync(session, mapId, elementId)) return;

            // The Protector's four prayers are independent of the daily offering.
            bool protectorPrayer = await ProtectorBlessingHandler.TryRecordAsync(session, mapId, elementId);
            // Preserve the ordinary daily prayer, including when both quests are active.
            if (await AlmanaxOfferingHandler.OnAltarUsedAsync(session, mapId, elementId)) return;
            if (protectorPrayer)
            {
                await session.SendAsync(InteractiveUseMessages.Started(session, elementId, Jondo.Unity.World.Quests.QuestBinding.DefaultSkill));
                await InteractiveUseMessages.ReleaseAsync(session, elementId, Jondo.Unity.World.Quests.QuestBinding.DefaultSkill,
                    AlmanaxTemple.AltarCell, Jondo.Unity.World.Quests.QuestBinding.DefaultType);
                return;
            }

            if (resolved && action.Kind == InteractiveActionKind.MapTrigger)
            {
                await session.SendAsync(InteractiveUseMessages.Started(session, elementId, action.SkillId));
                await InteractiveTriggers.ActivateAsync(mapId, elementId);
                await session.SendAsync(InteractiveUseMessages.Ended(elementId));
                return;
            }

            // Something that only speaks (InteractiveMessages): a tombstone's epitaph, a statue, the
            // hourglass that sends you back out. After the quests, which take the element first when
            // it is one of their objectives; as the official server does it: in use, then the message.
            // The bowl on Zamodasse can grant a key or lead to the red zaap.
            // Keep the handout first when both are eligible.
            if (said is { Gives.Length: > 0, Criterion.Length: > 0 }
                && !ItemCriteria.Holds(said.Criterion)
                && TeleportManager.TryGet(mapId, elementId, out var passage)
                && passage.Criterion.Length > 0 && ItemCriteria.Holds(passage.Criterion))
            {
                await TeleportHandler.UseAsync(session, elementId, action.SkillId);
                return;
            }
            if (said != null)
            {
                if (said.DepositMark != 0)
                {
                    if (said.DepositMark >= 0 || said.Takes.Length != 1 || said.Gives.Length != 0
                        || string.IsNullOrWhiteSpace(said.Criterion) || !ItemCriteria.Holds(said.Criterion)) return;
                    var (item, quantity) = said.Takes[0];
                    if (await Equipment.TakeAndRememberUseAsync(session, item, quantity, said.DepositMark))
                        await session.SendAsync(InteractiveUseMessages.Started(session, elementId, said.Skill));
                    return;
                }
                if (said.ShowsNpc > 0 && said.Criterion.Length > 0 && !ItemCriteria.Holds(said.Criterion))
                {
                    await session.SendAsync(new TextInformationEvent(TextInformationType.TextInformationError,
                        ItemCriteria.RefusalOf(said.Criterion), []));
                    return;
                }
                await session.SendAsync(InteractiveUseMessages.Started(session, elementId, said.Skill));
                // The lever of a plate gate (gates.json "lever"): it opens the door only while the others
                // stand on the slabs in the room's shape, and says so when they do not.
                if (await Managers.PlateGates.PulledAsync(session, mapId, elementId))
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
                    await PuzzleHandler.PlayAsync(session, answer, $"element {elementId} of {mapId}", puzzleKey);
                    return;
                }
                if (said.Message != 0)
                    await session.SendAsync(new TextInformationEvent(TextInformationType.TextInformationMessage, said.Message,
                        InteractiveMessages.Fill(said, session.State.CharacterName, DateTimeOffset.Now)));
                // What it hands over (the urn of Kanniball Village's exit and its spell scroll), once
                // its criterion holds; refused as a passage's criterion is otherwise.
                if (said.Gives.Length > 0) await HandOutAsync(session, mapId, elementId, said);
                // A lever of an ordered row opens and sends only when the row is complete.
                bool complete = InteractiveMessages.Pull(SessionContext.State.CharacterId, mapId, said);
                await OpenAsync(session, mapId, said, complete);
                if (complete && said.ShowsNpc > 0 && said.RevealMark < 0)
                {
                    if (session.State.ElementsUsed.Add(said.RevealMark))
                    {
                        DatabaseManager.RememberElement(session.CharacterId, said.RevealMark);
                        // The reveal mark changes visibility without a quest tick to draw the actor.
                        await NpcHandler.ComesInAsync(session, said.ShowsNpc, includeQuestActors: true);
                    }
                    await InteractiveUseMessages.ReleaseAsync(session, elementId, said.Skill,
                        Interactives.ByElementId(mapId, elementId).Cell, said.Type);
                }
                if (said.Emote != 0) await Emotes.LearnAsync(session, said.Emote);
                if (said.Stagings.Length > 0 && (said.Criterion.Length == 0 || ItemCriteria.Holds(said.Criterion)))
                    await MapStagings.PlayAsync(session, said.Stagings);
                Console.WriteLine($"[InteractiveMessages] Element {elementId} on {mapId} says {said.Message}.");
                if (said.ToMap != 0 && complete) await TeleportHandler.ToMapAsync(session, said.ToMap, said.ToCell);
                return;
            }

            if (!resolved)
            {
                Console.WriteLine($"[Interactives] Unknown use: map {mapId}, element " +
                                  $"{elementId}, instance {skillInstanceId}.");
                return;
            }

            switch (action.Kind)
            {
                case InteractiveActionKind.Zaap:
                    await ZaapTravelHandler.OpenAsync(session, interactive.Element, action.SkillId);
                    break;
                case InteractiveActionKind.Chest:
                    await ChestHandler.OpenAsync(session, interactive.Element.Id, action.SkillId);
                    break;
                case InteractiveActionKind.Lottery:
                    await LotteryHandler.DrawAsync(session, interactive.Element.Id, action.SkillId);
                    break;
                case InteractiveActionKind.Dream:
                    await DreamHandler.ShowAsync(session, action.SkillId);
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
                    await ZaapiTravelHandler.OpenAsync(session, interactive.Element, action.SkillId);
                    break;
                case InteractiveActionKind.AnomalyExit:
                    await AnomalyHandler.ExitAsync(session, interactive.Element, action.SkillId);
                    break;
                case InteractiveActionKind.AnomalyClock:
                    await AnomalyHandler.ClockAsync(session, interactive.Element, action.SkillId);
                    break;
                case InteractiveActionKind.GargandiasWay:
                    await GargandiasHandler.UseAsync(session, interactive.Element, interactive.Type, action.SkillId);
                    break;
                case InteractiveActionKind.AlmanaxWay:
                    await AlmanaxTempleHandler.UseAsync(session, interactive.Element, interactive.Type, action.SkillId);
                    break;
                case InteractiveActionKind.Transport:
                    await TransportTravelHandler.RideAsync(session, interactive.Element, action.SkillId);
                    break;
                case InteractiveActionKind.Bin:
                    await BinHandler.OpenAsync(session, interactive.Element.Id, action.SkillId);
                    break;
                case InteractiveActionKind.HouseDoor:
                    await HouseHandler.UseDoorAsync(session, interactive, action, specificInstanceId ?? 0);
                    break;
                case InteractiveActionKind.HouseChest:
                    await HouseHandler.UseChestAsync(session, interactive, action);
                    break;
                case InteractiveActionKind.GuildChest:
                    await GuildChestHandler.OpenAsync(session, interactive.Element.Id, action.SkillId);
                    break;
                case InteractiveActionKind.HouseExit:
                    await HouseHandler.LeaveAsync(session, interactive.Element.Id, action.SkillId);
                    break;
                case InteractiveActionKind.Teleport:
                    await TeleportHandler.UseAsync(session, interactive.Element.Id, action.SkillId);
                    break;
                case InteractiveActionKind.Gather:
                    await GatheringHandler.GatherAsync(session, interactive.Element.Id, action.SkillId, action.SkillInstanceId);
                    break;
                case InteractiveActionKind.Workshop:
                    await WorkshopHandler.OpenAsync(session, interactive.Element.Id, action.SkillId);
                    break;
                case InteractiveActionKind.GuildFounding:
                    await GuildHandler.OpenFoundingAsync(session, interactive.Element.Id, action.SkillId);
                    break;
                case InteractiveActionKind.AllianceFounding:
                    await AllianceHandler.UseTempleAsync(session, interactive.Element.Id, action.SkillId);
                    break;
                case InteractiveActionKind.Marketplace:
                    await MarketplaceHandler.OpenAsync(session, interactive.Element.Id, action.SkillId);
                    break;
                case InteractiveActionKind.RaidLantern:
                    await GuildRaidLuminarium.PressAsync(session, interactive.Element.Id, action.SkillId);
                    break;
                case InteractiveActionKind.PaddockGate:
                    await BreedingHandler.UseGateAsync(session, interactive.Element.Id, action.SkillId);
                    break;
                case InteractiveActionKind.Recycle:
                    await RecycleHandler.OpenAtPrismAsync(session, interactive.Element.Id, action.SkillId);
                    break;
                case InteractiveActionKind.TopTaxCollectors:
                    await TaxCollectorHandler.ShowTopsAsync(session, interactive.Element.Id, action.SkillId);
                    break;
                case InteractiveActionKind.TimeDetonator:
                    // Dealt with before the quests (TimeExplosivesHandler.TryAsync).
                    break;
                case InteractiveActionKind.AbyssLever:
                    await AbyssalBase.PullAsync(session, mapId, interactive.Element.Id, action.SkillId);
                    break;
                case InteractiveActionKind.RaidStatue:
                    await GuildRaidExecrabe.PressAsync(session, interactive.Element.Id, action.SkillId);
                    break;
                case InteractiveActionKind.RaidMureineHole:
                    await GuildRaidManager.StartMureineFromHoleAsync(session, interactive.Element.Id);
                    break;
                case InteractiveActionKind.RaidManuscript:
                    await GuildRaidSanctuary.TearAsync(session, interactive.Element.Id);
                    break;
                case InteractiveActionKind.RaidFlower:
                    await GuildRaidMonochrome.PressAsync(session, interactive.Element.Id, action.SkillId);
                    break;
                case InteractiveActionKind.RaidGardenSquare:
                case InteractiveActionKind.RaidGardenButton:
                    await GuildRaidEnclave.PressAsync(session, interactive.Element.Id, action.SkillId);
                    break;
                case InteractiveActionKind.RaidPaperBoat:
                case InteractiveActionKind.RaidCannonBall:
                    await GuildRaidBelladona.PressAsync(session, interactive.Element.Id, action.SkillId);
                    break;
                case InteractiveActionKind.RaidChessPiece:
                    await GuildRaidEfedra.PressAsync(session, interactive.Element.Id, action.SkillId);
                    break;
                case InteractiveActionKind.TowerRoom:
                    await TravelersTowerHandler.UseRoomAsync(session, interactive, action);
                    break;
                case InteractiveActionKind.TowerCreator:
                    await TravelersTowerHandler.UseCreatorAsync(session, interactive, action);
                    break;
                case InteractiveActionKind.TowerPortal:
                    await TravelersTowerHandler.UsePortalAsync(session, interactive, action);
                    break;
                case InteractiveActionKind.DimensionExit:
                    await TravelersTowerHandler.UseWayBackAsync(session, interactive, action);
                    break;
                case InteractiveActionKind.FissureModel:
                    await TreasureHuntHandler.LocateFissureAsync(session, interactive, action);
                    break;
                case InteractiveActionKind.TreasureBox:
                    await TreasureHuntHandler.UseBoxAsync(session, interactive, action);
                    break;
                case InteractiveActionKind.PlanningTable:
                    await TreasureHuntHandler.OpenPlanningTableAsync(session, interactive, action);
                    break;
                case InteractiveActionKind.Way:
                    await InteractiveWaysHandler.UseAsync(session, interactive, action);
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
        internal static async Task HandOutAsync(GameSession session, long mapId, int elementId, InteractiveMessages.Said said)
        {
            if (said.Criterion.Length > 0 && !ItemCriteria.Holds(said.Criterion))
            {
                await session.SendAsync(new TextInformationEvent(TextInformationType.TextInformationError, ItemCriteria.RefusalOf(said.Criterion), []));
                Console.WriteLine($"[InteractiveMessages] Element {elementId} on {mapId}: «{said.Criterion}» not met.");
                return;
            }
            if (said.AfterElement != 0 && !session.State.ElementsUsed.Contains(said.AfterElement)) return;
            var gifts = InteractiveMessages.HandOut(said, gid => Equipment.HowMany(session, gid));
            if (gifts.Length == 0) return;
            if (session.State.Kamas < said.KamasCost)
            {
                await session.SendAsync(new TextInformationEvent(TextInformationType.TextInformationError, InfoMessages.NotEnoughKamas, []));
                return;
            }

            // A handcrafted quest recipe is a genuine trade: no ingredient is spent unless
            // the resulting item can be given, and every ingredient is available at once.
            // Verify all before taking any; repeated clicks while carrying the result do
            // nothing. Ordinary message interactives have no Takes and remain unchanged.
            foreach (var (ingredient, quantity) in said.Takes)
                if (Equipment.HowMany(session, ingredient) < quantity)
                {
                    Console.WriteLine($"[InteractiveMessages] Element {elementId} on {mapId}: missing {quantity}x{ingredient}.");
                    return;
                }
            if (said.UpTo.Count > 0 && InteractiveMessages.Took(SessionContext.State.CharacterId, mapId, elementId, said.RespawnSeconds))
                return;
            foreach (var (ingredient, quantity) in said.Takes)
                if (!await Equipment.TakeAsync(session, ingredient, quantity)) return;

            bool handedOut = false;
            foreach (var (item, count) in gifts)
            {
                // a roleplay buff goes on as the official server put it on (Sufokia's 538581: iqx «Desarranjo
                // Sufokiano» 31477, lof 21, kjm), anything else in the bag
                if (!await QuestFollowers.GiveAsync(session.Stream, item, count)) continue;
                await session.SendAsync(InfoMessages.ItemChange(InfoMessages.ItemGained, count, item));
                Console.WriteLine($"[InteractiveMessages] Element {elementId} on {mapId} gives {count}x{item}.");
                handedOut = true;
            }
            if (handedOut && said.KamasCost > 0)
            {
                session.State.Kamas -= said.KamasCost;
                CharacterRewards.Save();
                await session.SendAsync(new KamasUpdateEvent(session.State.Kamas));
            }
        }

        /// <summary>The scene opening shared by an ordinary use and a successful quest inspection.</summary>
        private static async Task OpenAsync(GameSession session, long mapId, InteractiveMessages.Said said, bool complete)
        {
            if (said.Opens == 0 || !complete ||
                (said.Criterion.Length > 0 && !ItemCriteria.Holds(said.Criterion))) return;
            await session.SendAsync(new StatedElementUpdatedEvent(new(said.Opens, said.OpensCell, said.OpensState, true)));
            if (said.Frees.Length + said.Blocks.Length > 0)
                await session.SendAsync(Obstacles(said.Frees, said.Blocks));
            if (said.ClosesAfter > 0) _ = ShutLaterAsync(session, mapId, said);
        }

        /// <summary>jrg { f1: state, f2: cell } per cell, walkable being zero and left out (PlateGates).</summary>
        private static MapObstacleUpdateEvent Obstacles(int[] walkable, int[] blocked) => new([
            ..walkable.Select(cell => new MapObstacle(cell, MapObstacleState.ObstacleOpened)),
            ..blocked.Select(cell => new MapObstacle(cell, MapObstacleState.ObstacleClosed))]);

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
                var opening = new object();
                session.State.TimedDoors[said.Opens] = opening;
                await Task.Delay(TimeSpan.FromSeconds(said.ClosesAfter));
                using var turn = await session.EnterTurnAsync();
                if (session.MapId != mapId || session.State.TimedDoors.GetValueOrDefault(said.Opens) != opening) return;
                session.State.TimedDoors.Remove(said.Opens);
                await session.SendAsync(new StatedElementUpdatedEvent(new(said.Opens, said.OpensCell, 0, true)));
                await session.SendAsync(Obstacles(said.Blocks, said.Frees));
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[InteractiveMessages] Shutting {said.Opens} on {mapId}: {ex.Message}");
            }
        }
    }
}
