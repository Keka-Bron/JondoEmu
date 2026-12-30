using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Quests;

namespace Jondo.Unity.Server.Network;

/// <summary>Viewer-specific declarations and their dynamic-state subset.</summary>
internal static class MapInteractiveMessages
{
    /// <summary>
    /// A variant can enable or disable a scripted element already on this map. The map was
    /// declared before the selection changed, so the spell acknowledgement alone leaves its
    /// old actions in the client. Reuse the normal viewer-specific declarations, restricted to
    /// elements whose active-spell gate depends on the changed pair. Combat maps stay untouched.
    /// </summary>
    internal static async Task RefreshAfterVariantAsync(GameSession session, int leaving, int wanted)
    {
        if (session.State.IsInFight) return;
        using var context = SessionContext.Push(session);
        var affected = NpcFights.OnMap(session.MapId)
            .Where(fight => fight.ActiveSpell != 0
                && (fight.ActiveSpell == leaving || fight.ActiveSpell == wanted))
            .Select(fight => fight.ElementId).ToHashSet();
        await RefreshElementsAsync(session, affected);
    }

    internal static async Task RefreshElementsAsync(GameSession session, IReadOnlySet<int> affected)
    {
        if (affected.Count == 0) return;
        var (elements, states) = Snapshot(session.MapId, session.AccountId);
        foreach (var state in states.Where(state => affected.Contains(state.ElementId)))
            await session.SendAsync(new StatedElementUpdatedEvent(state));
        foreach (var element in elements.Where(element => affected.Contains(element.ElementId)))
            await session.SendAsync(new InteractiveElementUpdatedEvent(element));
    }

    internal static (InteractiveElement[] Elements, StatedElement[] States) Snapshot(long mapId, long viewerAccountId)
    {
        var elements = new List<InteractiveElement>();
        var states = new List<StatedElement>();
        var questElements = QuestElementsShown(mapId).ToArray();
        var questIds = questElements.Select(shown => shown.ElementId).ToHashSet();
        foreach (var interactive in InteractiveRegistry.OnMap(mapId))
        {
            if (interactive.Actions.Count == 0 && questIds.Contains(interactive.Element.Id)) continue;
            var (element, state) = Registered(interactive, viewerAccountId);
            elements.Add(element);
            if (state != null) states.Add(state);
        }

        void Add(int elementId, int skillId, int typeId, ResourceState state = ResourceState.Full, int? skillName = null)
        {
            var element = Interactives.ByElementId(mapId, elementId);
            if (element.Id == 0) return;
            elements.Add(Declaration(elementId, typeId,
                [new(skillId, Interactives.SkillInstanceOf(elementId), skillName)], state == ResourceState.Full));
            states.Add(Placement(element, (int)state));
        }

        // An element the registry already offers something to do on keeps that declaration: its
        // click is what the quest hears (Quests.OnInteractiveUsedAsync). A class temple's statue is
        // the way «Hacia el territorio de los dioses» (48) that «La colère des dieux» asks to take;
        // declared a second time, as a bare element with a placement, the client had nothing to
        // offer on it.
        foreach (var (binding, elementId) in questElements)
        {
            // Named repellent props must not fall back to an unnamed action when hidden.
            if (binding.QuestId == CrocuzkoRepellent.Quest && InteractiveRegistry.HasActionsAt(mapId, elementId)) continue;
            if (elements.Any(e => e.ElementId == elementId && e.EnabledSkills.Count > 0))
            {
                // An inspection may share a later passage. Its quest-only declaration had a
                // placement before the route was restored; keep that placement while the
                // pending click explicitly stays on this map, without declaring its skill twice.
                // Ordinary travel objectives keep the passive route's map drawing.
                if (binding.Kind == QuestBindingKind.Click && binding.StayOnMap
                    && binding.Elements.Contains((mapId, elementId))
                    && TeleportManager.TryGet(mapId, elementId, out var route) && route.NpcId == 0
                    && !states.Any(state => state.ElementId == elementId))
                {
                    var source = Interactives.ByElementId(mapId, elementId);
                    if (source.Id != 0) states.Add(Placement(source, (int)ResourceState.Full));
                }
                continue;
            }
            Add(elementId, binding.SkillId, binding.TypeId,
                binding.GivesEach && binding.DepleteOnGather
                    ? Resources.StateOf(mapId, elementId) : ResourceState.Full);
        }
        foreach (int elementId in Readables.OnMap(mapId))
        {
            var reading = Readables.Of(mapId, elementId);
            int type = reading?.Type is int own && own != 0 ? own : QuestBinding.DefaultType;
            if (reading is not { Views.Length: > 0 })
            {
                Add(elementId, Readables.Skill, type);
                continue;
            }
            // A spyglass offers each sight by its own skill, «Look Towards Astrub» (311) and the rest,
            // in place of the bare declaration the registry or a quest gave it: the quest still hears
            // the click (InteractiveActionHandler), whichever sight is picked.
            var spyglass = Interactives.ByElementId(mapId, elementId);
            if (spyglass.Id == 0) continue;
            elements.RemoveAll(e => e.ElementId == elementId);
            states.RemoveAll(s => s.ElementId == elementId);
            elements.Add(Declaration(elementId, type,
                reading.Views.Select((view, i) => new InteractiveElementSkill(view.Skill, Readables.ViewInstance(elementId, i), null)).ToArray(),
                true));
            states.Add(Placement(spyglass, (int)ResourceState.Full));
        }
        // What only speaks when pressed, unless a quest or the registry has declared it already with
        // something to do. A declaration with no skill enabled -- the registry's decor, like the
        // Astrub bank's 515346, which the official server offers «Usar» on -- is replaced.
        foreach (int elementId in InteractiveMessages.OnMap(mapId))
        {
            if (elements.Any(e => e.ElementId == elementId && e.EnabledSkills.Count > 0)) continue;
            elements.RemoveAll(e => e.ElementId == elementId);
            states.RemoveAll(s => s.ElementId == elementId);
            var said = InteractiveMessages.Of(mapId, elementId);
            Add(elementId, said?.Skill ?? InteractiveMessages.Skill, said is { Type: not 0 } ? said.Type : QuestBinding.DefaultType,
                skillName: said is { SkillName: > 0 } && ItemCriteria.Holds(said.Criterion) ? said.SkillName : null);
        }
        // An element whose use starts a written fight (npc_fights.json «element»), while that fight
        // is still to be fought by this character: the Xelorium's old chest, «Old Chest XXIII» on hover.
        foreach (var scripted in NpcFights.OnMap(mapId))
        {
            int elementId = scripted.ElementId;
            if (NpcFights.ForElement(mapId, elementId, SessionContext.State.ElementsUsed.Contains) == null) continue;
            if (elements.Any(e => e.ElementId == elementId && e.EnabledSkills.Count > 0)) continue;
            elements.RemoveAll(e => e.ElementId == elementId);
            states.RemoveAll(s => s.ElementId == elementId);
            Add(elementId, QuestBinding.DefaultSkill, scripted.ElementType != 0 ? scripted.ElementType : QuestBinding.DefaultType);
        }
        // Zuhul's altar on the summit, where the reinforcements are chosen (ZuhulAltar).
        if (mapId == ZuhulAltar.Map && ZuhulAltar.Stands()
            && !elements.Any(e => e.ElementId == ZuhulAltar.Element && e.EnabledSkills.Count > 0))
        {
            elements.RemoveAll(e => e.ElementId == ZuhulAltar.Element);
            states.RemoveAll(s => s.ElementId == ZuhulAltar.Element);
            Add(ZuhulAltar.Element, QuestBinding.DefaultSkill, QuestBinding.DefaultType);
        }
        int altar = AlmanaxOfferingHandler.AltarOn(mapId);
        if (ProtectorBlessingHandler.CanPray(mapId))
        {
            altar = AlmanaxTemple.AltarOf(mapId);
            elements.RemoveAll(e => e.ElementId == altar);
            states.RemoveAll(s => s.ElementId == altar);
            Add(altar, QuestBinding.DefaultSkill, QuestBinding.DefaultType);
        }
        else if (altar != 0 && AlmanaxOfferingHandler.MayPray()) Add(altar, QuestBinding.DefaultSkill, QuestBinding.DefaultType);
        foreach (var (target, state) in InteractiveTriggers.TargetsOn(mapId))
        {
            var element = Interactives.ByElementId(mapId, target.Element);
            if (element.Id == 0) continue;
            states.RemoveAll(s => s.ElementId == target.Element);
            states.Add(Placement(element, state));
        }
        // A named animation target must exist in the client's state service before
        // its first update. Only explicit local openings get the closed state;
        // preserve dynamic placements and the map drawing of other passive routes.
        foreach (int sourceId in InteractiveMessages.OnMap(mapId))
        {
            var said = InteractiveMessages.Of(mapId, sourceId);
            if (said is not { Opens: > 0 } || states.Any(state => state.ElementId == said.Opens)) continue;
            var target = Interactives.ByElementId(mapId, said.Opens);
            if (target.Id != 0 && elements.Any(element => element.ElementId == target.Id))
                states.Add(Placement(target, 0));
        }
        // A linked control is explicitly configured with its reviewed native skill/type.
        // Faces share one window, including the initial placement for a new map visitor.
        foreach (var lever in LinkedPlateCircuits.LeversOn(mapId))
        {
            elements.RemoveAll(element => element.ElementId == lever.Lever);
            states.RemoveAll(state => state.ElementId == lever.Lever);
            Add(lever.Lever, lever.Skill, lever.Type);
        }
        foreach (var face in LinkedPlateCircuits.FacesOn(mapId).Concat(VictoryRespawnGates.FacesOn(mapId)))
            foreach (int id in face.Drawn)
            {
                var native = Interactives.ByElementId(mapId, id);
                if (native.Id == 0) continue;
                if (!elements.Any(element => element.ElementId == id))
                    elements.Add(Declaration(id, Interactives.TypeOfGfx(native.Gfx), [], true));
                states.RemoveAll(state => state.ElementId == id);
                if (LinkedPlateCircuits.TryState(mapId, id, out int faceState)
                    || VictoryRespawnGates.TryState(mapId, id, out faceState)) states.Add(Placement(native, faceState));
            }
        foreach (var binding in Quests.Bindings.OnMap(mapId).Where(b => b.GivesEach && b.DepleteOnGather))
        {
            foreach (var (_, id) in binding.Elements.Where(e => e.MapId == mapId))
            {
                var native = Interactives.ByElementId(mapId, id);
                if (native.Id == 0 || states.Any(state => state.ElementId == id)) continue;
                if (!elements.Any(element => element.ElementId == id))
                    elements.Add(Declaration(id, Interactives.TypeOfGfx(native.Gfx), [], true));
                states.Add(Placement(native, (int)Resources.StateOf(mapId, id)));
            }
        }
        ScriptedElementHarvests.ApplyDeclarations(mapId, elements, states);
        VulkaniaShells.Declare(mapId, elements, states);
        AerafalAuspices.Declare(mapId, elements, states);
        return (elements.ToArray(), states.ToArray());
    }

    private static IEnumerable<(QuestBinding Binding, int ElementId)> QuestElementsShown(long mapId)
    {
        foreach (var binding in Quests.Bindings.OnMap(mapId))
        {
            if (!Quests.ShouldSee(binding)) continue;
            bool ready = binding.AfterElement == 0 || SessionContext.State.ElementsUsed.Contains(binding.AfterElement);
            foreach (var (where, elementId) in ready ? binding.Elements.Concat(binding.Props) : binding.Props)
                if (where == mapId && !binding.ElementActions.ContainsKey((where, elementId))
                    && Interactives.ByElementId(mapId, elementId).Id != 0)
                    yield return (binding, elementId);
        }
    }

    internal static async Task RefreshQuestElementAsync(GameSession session, int elementId)
    {
        using var context = SessionContext.Push(session);
        var (elements, states) = Snapshot(session.MapId, session.AccountId);
        foreach (var state in states.Where(state => state.ElementId == elementId))
            await session.SendAsync(new StatedElementUpdatedEvent(state));
        foreach (var element in elements.Where(element => element.ElementId == elementId))
            await session.SendAsync(new InteractiveElementUpdatedEvent(element));
    }

    internal static InteractiveElement Declaration(int elementId, int typeId, IReadOnlyList<InteractiveElementSkill> skills, bool usable, int? ageBonus = null,
        bool onCurrentMap = true)
        => new(elementId, typeId, usable ? skills.ToArray() : [], usable ? [] : skills.ToArray(), onCurrentMap, ageBonus);

    internal static StatedElement Placement(Interactives.Element element, int state) => new(element.Id, element.Cell, state, true);

    /// <summary>
    /// Where a resource stands and how it looks. One that grows on the map next door and only hangs over this
    /// one's border goes with the cell it has there, as not of this map: so the official server sends every such
    /// resource (all 974 that packet captures show, and none of a map's own).
    /// </summary>
    internal static StatedElement Placement(Resources.Resource resource, int state, bool onCurrentMap)
        => new(resource.ElementId, resource.IsCopy ? resource.HomeCell : resource.Cell, state, onCurrentMap && !resource.IsCopy);

    internal static (InteractiveElement Element, StatedElement? State) Registered(RegisteredInteractive interactive, long viewerAccountId)
    {
        bool gathering = Resources.TryGet(interactive.MapId, interactive.Element.Id, out var resource);
        var resourceState = gathering ? Resources.StateOf(interactive.MapId, interactive.Element.Id) : ResourceState.Full;
        bool withinReach = !gathering || Resources.WithinReach(interactive.MapId, interactive.Element.Id);
        bool usable = !gathering || resourceState == ResourceState.Full && withinReach;
        long viewer = SessionContext.State.CharacterId;
        long map = interactive.MapId;
        int elementId = interactive.Element.Id;
        var enigma = interactive.Actions.FirstOrDefault(a => a.Kind is InteractiveActionKind.RaidFlower
            or InteractiveActionKind.RaidGardenSquare or InteractiveActionKind.RaidGardenButton
            or InteractiveActionKind.RaidPaperBoat or InteractiveActionKind.RaidCannonBall or InteractiveActionKind.RaidChessPiece);
        if (enigma != null)
        {
            bool offered = enigma.Kind switch
            {
                InteractiveActionKind.RaidFlower => GuildRaidMonochrome.Offers(viewer, map, elementId),
                InteractiveActionKind.RaidPaperBoat or InteractiveActionKind.RaidCannonBall => GuildRaidBelladona.Offers(viewer, map, elementId),
                InteractiveActionKind.RaidChessPiece => GuildRaidEfedra.Offers(viewer, map, elementId),
                _ => GuildRaidEnclave.Offers(viewer, map, elementId),
            };
            if (!offered)
                return (Declaration(elementId, Interactives.TypeOfGfx(interactive.Element.Gfx), [], true), null);
            usable = enigma.Kind switch
            {
                InteractiveActionKind.RaidFlower => GuildRaidMonochrome.Usable(viewer, map, elementId),
                InteractiveActionKind.RaidPaperBoat or InteractiveActionKind.RaidCannonBall => GuildRaidBelladona.Usable(viewer, map, elementId),
                InteractiveActionKind.RaidChessPiece => GuildRaidEfedra.Usable(viewer, map, elementId),
                _ => GuildRaidEnclave.Usable(viewer, map, elementId),
            };
        }

        var visible = CrocuzkoRepellent.VisibleActions(interactive)
            ?? TravelersTowerHandler.VisibleActions(interactive, viewer)
            ?? TimeExplosivesHandler.VisibleActions(interactive, viewer)
            ?? TreasureHuntHandler.VisibleActions(interactive)
            ?? InteractiveWaysHandler.VisibleActions(interactive)
            ?? HouseHandler.VisibleActions(interactive, viewerAccountId);
        var skills = visible.Select(action => new InteractiveElementSkill(action.SkillId, action.SkillInstanceId,
            action.SkillNameId == 0 ? null : action.SkillNameId)).ToArray();
        var declaration = Declaration(elementId, interactive.Type, skills, usable, gathering ? Resources.AgeBonusOf(map, elementId) : null,
            onCurrentMap: !gathering || !resource.IsCopy);

        if (VictoryRespawnGates.IsGateElement(map, elementId))
            return (declaration, VictoryRespawnGates.TryState(map, elementId, out int victoryState)
                ? Placement(interactive.Element, victoryState) : null);

        if (LinkedPlateCircuits.IsGateElement(map, elementId))
            return (declaration, LinkedPlateCircuits.TryState(map, elementId, out int linkedState)
                ? Placement(interactive.Element, linkedState) : null);

        // A gate that also offers a passage still needs its open/closed placement.
        if (PlateGates.IsGateElement(map, elementId)) return (declaration, Placement(interactive.Element, PlateGates.StateOf(map, elementId)));
        if (interactive.Actions.Count == 0)
        {
            if (AbyssalBase.IsDoorOrLight(map, elementId)) return (declaration, Placement(interactive.Element, AbyssalBase.StateOf(map, elementId)));
            return (declaration, null);
        }

        // Passive routes, dream doors and counters are declared without an invented
        // dynamic placement; otherwise the client cannot attach them to its map data.
        if (interactive.Actions.Any(action => action.Kind is InteractiveActionKind.Teleport or InteractiveActionKind.HouseExit
            or InteractiveActionKind.Dream or InteractiveActionKind.DreamDoor or InteractiveActionKind.Marketplace
            or InteractiveActionKind.TowerRoom or InteractiveActionKind.TowerCreator or InteractiveActionKind.TowerPortal
            or InteractiveActionKind.DimensionExit or InteractiveActionKind.FissureModel or InteractiveActionKind.TreasureBox
            or InteractiveActionKind.Way or InteractiveActionKind.TimeDetonator)) return (declaration, null);

        int state = interactive.Actions.Any(action => action.Kind == InteractiveActionKind.RaidStatue)
            ? GuildRaidExecrabe.StateFor(viewer, map, elementId)
            : interactive.Actions.Any(action => action.Kind == InteractiveActionKind.RaidLantern)
                ? GuildRaidLuminarium.StateFor(viewer, map, elementId)
                : (int)(gathering && !usable ? resourceState : ResourceState.Full);
        return (declaration, gathering ? Placement(resource, state, true) : Placement(interactive.Element, state));
    }
}
