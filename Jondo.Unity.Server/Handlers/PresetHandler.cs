using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>Character preset actions. Edits apply to the draft until the owner saves it.</summary>
    public static class PresetHandler
    {
        /// <summary>The longest name the window is let keep.</summary>
        private const int MaxNameLength = 64;

        private static bool IsPrimary(int stat) => stat is Stat.Strength or Stat.Vitality or Stat.Wisdom
            or Stat.Chance or Stat.Agility or Stat.Intelligence;

        internal static async Task<bool> TryHandleAsync(GameSession owner, GameRequest request, int uid)
        {
            if (request is not (CharacterPresetCurrentStateRequest or CharacterPresetCreateRequest or PresetRenameRequest
                or PresetSymbolUpdateRequest or PresetSpellUpdateRequest or PresetStatUpdateRequest or PresetEquipmentUpdateRequest
                or PresetSaveRequest or CharacterPresetResetRequest or CharacterPresetInfoRequest or PresetDeleteRequest
                or PresetOutfitUpdateRequest or PresetUseRequest)) return false;
            if (!GameEntryDispatch.IsAllowed(owner, request)) return true;
            using var actor = SessionContext.Push(owner);
            switch (request)
            {
                case CharacterPresetCurrentStateRequest:
                    if (Character(owner) is { } character)
                        await owner.SendAsync(new CharacterPresetCurrentStateResponse(PresetMessages.Live.Card(owner, character, CurrentState(owner), current: true)), uid);
                    break;
                case CharacterPresetCreateRequest create: await CreateAsync(owner, create, uid); break;
                case PresetRenameRequest rename:
                    if (CharacterPresets.ForEdit(owner.CharacterId, rename.PresetUuid) is { } draft)
                    {
                        draft.Name = NameOrDefault(rename.Name);
                        await owner.SendAsync(new PresetRenameResponse(), uid);
                    }
                    break;
                case PresetSymbolUpdateRequest icon:
                    var edited = CharacterPresets.ForEdit(owner.CharacterId, icon.PresetUuid);
                    if (edited != null) edited.Icon = icon.SymbolId;
                    await owner.SendAsync(new PresetSymbolUpdateResponse(edited != null), uid);
                    break;
                case PresetSpellUpdateRequest spells:
                    if (spells.SpellPreset != null && CharacterPresets.ForEdit(owner.CharacterId, spells.PresetUuid) is { } spellDraft)
                    {
                        spellDraft.Spells = new(spells.SpellPreset.SpellPositionsById.ToDictionary(row => row.Key,
                            row => row.Value.Positions.Distinct().Order().ToList()));
                        await owner.SendAsync(new PresetSpellUpdateResponse(true), uid);
                    }
                    break;
                case PresetStatUpdateRequest stats: await PointsAsync(owner, stats, uid); break;
                case PresetEquipmentUpdateRequest item: await PlaceItemAsync(owner, item, uid); break;
                case PresetSaveRequest save: await owner.SendAsync(new PresetSaveResponse(CharacterPresets.Save(owner.CharacterId, save.Uuid)), uid); break;
                case CharacterPresetResetRequest reset: await DiscardAsync(owner, reset.Uuid, uid); break;
                case CharacterPresetInfoRequest update: await UpdateAsync(owner, update.PresetUuid, uid); break;
                case PresetDeleteRequest delete: await owner.SendAsync(new PresetDeleteResponse(CharacterPresets.Delete(owner.CharacterId, delete.PresetUuid)), uid); break;
                case PresetOutfitUpdateRequest outfit: await OutfitAsync(owner, outfit, uid); break;
                case PresetUseRequest use: await EquipAsync(owner, use.PresetUuid, uid); break;
            }
            return true;
        }

        private static DbCharacter? Character(GameSession owner) => DatabaseManager.GetCharacterById(owner.CharacterId);

        // ─── The character's state ──────────────────────────────────────────────

        /// <summary>The character as he is, as a build: what he wears, his points, his bar.</summary>
        private static CharacterPresets.Preset CurrentState(GameSession owner)
        {
            var state = owner.State;
            var preset = new CharacterPresets.Preset { Uuid = Guid.NewGuid().ToString(), Created = CharacterPresets.Now() };
            foreach (var item in state.EquipmentItems.Values)
                if (Equipment.IsWorn(item.Position)) preset.Items[item.Position] = item.Uid;

            preset.Points[Stat.Strength] = state.StatStrength;
            preset.Points[Stat.Vitality] = state.StatVitality;
            preset.Points[Stat.Wisdom] = state.StatWisdom;
            preset.Points[Stat.Chance] = state.StatChance;
            preset.Points[Stat.Agility] = state.StatAgility;
            preset.Points[Stat.Intelligence] = state.StatIntelligence;

            preset.Spells = SpellsOf(FightSpellLayout.Current(state.Breed, state.CharacterLevel, owner.AccountId));
            return preset;
        }

        /// <summary>A bar as the build's spell map: every spell known, with the slots it sits in.</summary>
        private static SortedDictionary<int, List<int>> SpellsOf(FightSpellLayout.Layout layout)
        {
            var spells = new SortedDictionary<int, List<int>>();
            foreach (var (spell, _) in layout.Spells) spells[spell] = new List<int>();
            foreach (var (slot, spell) in layout.Bar)
            {
                if (!spells.TryGetValue(spell, out var slots)) spells[spell] = slots = new List<int>();
                slots.Add(slot);
            }
            return spells;
        }

        /// <summary>The builds, on entering the world (ihb). Empty for a character with none, as a new one gets it.</summary>
        public static async Task SendListAsync(GameSession session)
        {
            using var context = SessionContext.Push(session);
            var character = Character(session);
            if (character == null) return;
            // A window of an earlier connection that was never saved nor reset left its edits
            // behind: they are not on this client's screen, and the next edit and save of that
            // build must not write them.
            CharacterPresets.DiscardAll(character.Id);
            await session.SendAsync(PresetMessages.Live.Snapshot(session, character, CharacterPresets.Of(character.Id)));
        }

        // ─── Creating, saving, deleting ─────────────────────────────────────────

        /// <summary>igp: a new build, empty, a copy of another or of the character as he is.</summary>
        private static async Task CreateAsync(GameSession owner, CharacterPresetCreateRequest request, int uid)
        {
            var character = Character(owner);
            if (character == null) return;

            CharacterPresets.Preset preset;
            switch (request.Origin?.OriginCase)
            {
                case PresetOriginCaseClone clone:
                    var copied = CharacterPresets.Find(owner.CharacterId, clone.Value.PresetUuidToClone);
                    if (copied == null) return;
                    preset = copied.Copy();
                    break;
                case PresetOriginCasePlayer:
                    preset = CurrentState(owner);
                    break;
                default:
                    // Empty: nothing worn, no point spent, the spells he knows on a bar of their own.
                    var state = owner.State;
                    preset = new CharacterPresets.Preset
                    {
                        Spells = SpellsOf(FightSpellLayout.Build(
                            SpellTable.KnownFor(state.Breed, state.CharacterLevel, SpellChoices.Chosen,
                                                LearnedSpells.For(owner.CharacterId, owner.AccountId)),
                            new Dictionary<int, int>())),
                    };
                    break;
            }

            preset.Icon = request.SymbolId;
            preset.Name = NameOrDefault(request.Name);
            var created = CharacterPresets.Create(owner.CharacterId, preset);
            if (created == null)
            {
                Console.WriteLine($"[Presets] {owner.State.CharacterName} could not make another build.");
                return;
            }

            await owner.SendAsync(new CharacterPresetCreateResponse(new CharacterPresetCreateResultSuccess(
                new(PresetMessages.Live.Card(owner, character, created)))), uid);
            Console.WriteLine($"[Presets] {owner.State.CharacterName} made «{created.Name}» ({created.Uuid}).");
        }

        private static string NameOrDefault(string name)
        {
            name = (name ?? "").Trim();
            if (name.Length > MaxNameLength) name = name.Substring(0, MaxNameLength);
            return name.Length == 0 ? "?" : name;
        }

        /// <summary>igo: the window's edits thrown away; ign carries the build as it was.</summary>
        private static async Task DiscardAsync(GameSession owner, string uuid, int uid)
        {
            CharacterPresets.Discard(owner.CharacterId, uuid);
            var character = Character(owner);
            var saved = CharacterPresets.Find(owner.CharacterId, uuid);
            if (character == null || saved == null) return;
            await owner.SendAsync(new CharacterPresetSetResponse(true, PresetMessages.Live.Card(owner, character, saved)), uid);
        }

        /// <summary>
        /// iin: request the saved equipment-set information. The client
        /// requests it when selecting/revisiting a set in the presets window.
        /// Replacing the saved data with CurrentState here silently destroyed
        /// every other set as soon as the player inspected it; only explicit
        /// draft edits + SaveAsync may modify a saved set.
        /// The client also sends it from UpdateCurrentPreset while a build is being edited, and
        /// redraws the build from the answer (OnPresetUpdated): the answer is the build as the
        /// server holds it for the window -- its draft when it has one --, so what the window shows
        /// is what a later save writes.
        /// </summary>
        private static async Task UpdateAsync(GameSession owner, string uuid, int uid)
        {
            var character = Character(owner);
            var shown = CharacterPresets.Held(owner.CharacterId, uuid);
            if (character == null || shown == null) return;
            await owner.SendAsync(new CharacterPresetInfoResponse(true,
                PresetMessages.Live.Card(owner, character, shown)), uid);
        }

        /// <summary>
        /// iha: the points spent, all six each time. Refused when they cost more than the
        /// character's level gives, using the shared preset allocation-cost rules.
        /// </summary>
        private static async Task PointsAsync(GameSession owner, PresetStatUpdateRequest request, int uid)
        {
            var draft = CharacterPresets.ForEdit(owner.CharacterId, request.PresetUuid);
            var character = Character(owner);
            if (draft == null || character == null) return;

            var wanted = new SortedDictionary<int, int>();
            foreach (var (stat, points) in request.StatById)
                if (IsPrimary(stat)) wanted[stat] = points;
            bool fits = Fits(wanted, owner.State.CharacterLevel, owner.State.Breed);
            if (fits) draft.Points = wanted;
            await owner.SendAsync(new PresetStatUpdateResponse(PresetMessages.Live.Sheet(owner, character, draft), fits), uid);
        }

        /// <summary>Whether a distribution costs no more than the level's capital.</summary>
        internal static bool Fits(IReadOnlyDictionary<int, int> points, int level, int breed = 1)
        {
            if (points.Any(pair => pair.Value < 0 || !IsPrimary(pair.Key))) return false;
            int Of(int stat) => points.TryGetValue(stat, out int value) ? value : 0;
            long cost = CharacteristicRules.ComputeDistributionCost(
                Of(Stat.Strength), Of(Stat.Intelligence),
                Of(Stat.Chance), Of(Stat.Agility),
                Of(Stat.Vitality), Of(Stat.Wisdom), breed);
            return cost <= CharacteristicRules.TotalCapitalForLevel(level);
        }

        /// <summary>
        /// ify: an item into a slot of the build, from the character's own bag or body; an item
        /// sits in one slot only. No item (uid 0) empties the slot.
        /// </summary>
        private static async Task PlaceItemAsync(GameSession owner, PresetEquipmentUpdateRequest request, int requestUid)
        {
            var draft = CharacterPresets.ForEdit(owner.CharacterId, request.CharacterPresetUuid);
            var character = Character(owner);
            if (draft == null || character == null) return;
            int position, uid;
            switch (request.ActionCase)
            {
                case PresetEquipmentActionSetItem set: (position, uid) = set.Value; break;
                case PresetEquipmentActionRemoveItem remove: (position, uid) = (remove.Value.Position, 0); break;
                default: return;
            }

            bool placed = Equipment.IsWorn(position);
            if (placed && uid == 0)
            {
                draft.Items.Remove(position);
            }
            else if (placed)
            {
                placed = owner.State.EquipmentItems.TryGetValue(uid, out var item) && !Equipment.IsTaxCollectorPiece(item.Template)
                         && Equipment.MayGoIn(item.Template, position);
                if (placed)
                {
                    foreach (int other in draft.Items.Where(p => p.Value == uid).Select(p => p.Key).ToList())
                        draft.Items.Remove(other);
                    draft.Items[position] = uid;
                }
            }

            await owner.SendAsync(new PresetEquipmentUpdateResponse(PresetMessages.Live.Refresh(owner, character, draft), placed), requestUid);
        }

        /// <summary>
        /// ihg: the outfit a build puts on, picked from the outfits list (OutfitChoiceListUi,
        /// action dfj); an empty one unlinks it. eql::bbag keeps the pair under the request's id,
        /// and eqq::bbfd finds it again by that id on the outfit update response, so this is
        /// the request's answer. INFERRED from the client: no capture links an outfit.
        /// </summary>
        private static async Task OutfitAsync(GameSession owner, PresetOutfitUpdateRequest request, int uid)
        {
            var (outfit, uuid) = request;
            var character = Character(owner);

            CharacterPresets.Preset? preset = null;
            if (character != null && (outfit.Length == 0 || Outfits.Of(character.Id).Exists(o => o.Uuid == outfit)))
                preset = CharacterPresets.SetOutfit(owner.CharacterId, uuid, outfit);

            var look = character != null && preset != null ? PresetMessages.Live.Look(owner, character, preset) : null;
            await owner.SendAsync(new PresetOutfitUpdateResponse(preset != null, look), uid);
        }

        // ─── Putting a build on ─────────────────────────────────────────────────

        /// <summary>
        /// iio: the build put on -- its points if the level affords them, its spells and bar, its
        /// items --, in the capture's order: kub, the variants (hng), the bar (itg), each item
        /// (ivq...), the sheet again and ihq. Not in a fight.
        /// </summary>
        private static async Task EquipAsync(GameSession owner, string uuid, int requestUid)
        {
            var stream = owner.Stream!;
            long accountId = owner.AccountId;
            var preset = CharacterPresets.Find(owner.CharacterId, uuid);
            var state = owner.State;
            if (preset == null) return;
            if (state.IsInFight)
            {
                Console.WriteLine($"[Presets] {state.CharacterName} cannot put a build on in a fight.");
                return;
            }

            // The points.
            if (preset.Points.Count > 0 && Fits(preset.Points, state.CharacterLevel, state.Breed))
            {
                int Of(int stat) => preset.Points.TryGetValue(stat, out int value) ? value : 0;
                state.StatStrength = Of(Stat.Strength);
                state.StatVitality = Of(Stat.Vitality);
                state.StatWisdom = Of(Stat.Wisdom);
                state.StatChance = Of(Stat.Chance);
                state.StatAgility = Of(Stat.Agility);
                state.StatIntelligence = Of(Stat.Intelligence);
                state.CharacterRemainingPoints = CharacteristicRules.TotalCapitalForLevel(state.CharacterLevel)
                    - checked((int)CharacteristicRules.ComputeDistributionCost(state.StatStrength, state.StatIntelligence, state.StatChance,
                                                            state.StatAgility, state.StatVitality, state.StatWisdom, state.Breed));
                DatabaseManager.SaveCharacter(state);
            }
            await CharacteristicsMessages.Live.SendAsync(owner);

            // The spells: each pair's half the build carries, then its bar.
            int changed = 0;
            foreach (int spell in preset.Spells.Keys)
            {
                var pair = SpellTable.PairOf(spell);
                if (pair == null) continue;
                int carried = SpellChoices.Chosen.TryGetValue(pair.Id, out int chosen) ? chosen : pair.Base;
                int grade = SpellTable.GradeFor(spell, state.CharacterLevel);
                if (carried == spell || grade == 0 || !SpellChoices.Choose(spell)) continue;
                await owner.SendAsync(new Jondo.Unity.Protocol.Game.SpellVariantActivationEvent(spell, Effective: true));
                changed++;
            }
            foreach (int slot in SpellChoices.Bar.Keys.ToList()) SpellChoices.RemoveFromBar(slot);
            foreach (var (spell, slots) in preset.Spells)
            {
                foreach (int slot in slots) SpellChoices.PutInBar(slot, spell);
            }
            await ShortcutBarMessages.Live.SendSpellAsync(owner);

            // The items: off what the build does not wear, on what it does.
            var wanted = preset.Items.Where(p => state.EquipmentItems.ContainsKey(p.Value))
                                     .ToDictionary(p => p.Value, p => p.Key);
            int moved = 0;
            foreach (var item in state.EquipmentItems.Values.Where(i => Equipment.IsWorn(i.Position) && !wanted.ContainsKey(i.Uid)).ToList())
                if (await EquipmentHandler.MoveItemAsync(owner, item.Uid, EquipmentHandler.Bag, sheet: false)) moved++;
            foreach (var (uid, position) in wanted)
            {
                if (!state.EquipmentItems.TryGetValue(uid, out var item) || item.Position == position) continue;
                if (await EquipmentHandler.MoveItemAsync(owner, uid, position, sheet: false)) moved++;
            }

            await CharacteristicsMessages.Live.SendAsync(owner);
            // A build put on while placing for a fight: the fight starts with its points and items.
            await FightHandler.RefreshPlacementSheetAsync(stream);

            // The outfit the build puts on, if it has one and it is not the one worn.
            var character = Character(owner);
            if (character != null && preset.Outfit.Length > 0 && preset.Outfit != Outfits.EquippedOf(character.Id)
                && Outfits.Equip(character, preset.Outfit, gid => CosmeticCollection.Has(accountId, gid)))
            {
                state.IsWardrobeDraftLoaded = false;
                await WardrobeHandler.AnnounceAsync(owner);
                await SlotLookHandler.RedrawAsync(owner);
            }

            await owner.SendAsync(new PresetUseResponse(new PresetUseResultCode(PresetUseResultEnum.Ok)), requestUid);
            Console.WriteLine($"[Presets] {state.CharacterName} put on «{preset.Name}»: {changed} variant(s), {moved} item move(s).");
        }
    }
}
