using System;
using System.IO;
using System.Text.Json;
using Il2CppCore.DataCenter;
using Il2CppCore.DataCenter.Metadata.Item;
using Il2CppCore.DataCenter.Metadata.Alterations;
using Il2CppCore.DataCenter.Metadata.Effect;
using Il2CppCore.DataCenter.Metadata.Effect.Instance;
using Il2CppCore.DataCenter.Metadata.Monster;
using Il2CppCore.DataCenter.Metadata.Npc;
using Il2CppCore.DataCenter.Metadata.Spell;
using Il2CppMetadata.Enums;
using Il2CppCore.Localization;
using Il2CppCore.DataCenter.Metadata.Job;
using Il2CppCore.DataCenter.Types;
using Il2CppSystem.Collections.Generic;
using MelonLoader;

namespace JondoFix
{
    // An event client may supply a separate catalogue. Never replace an entry in
    // Unity's current data, and never write the client's asset bundles.
    internal static class OsatopiaCatalogue
    {
        private static readonly string FileName = Environment.GetEnvironmentVariable("JONDO_OSATOPIA_CATALOGUE");
        private static bool finished;
        private static int attempts;
        private static System.Collections.Generic.Dictionary<int,System.Collections.Generic.Dictionary<string,string>> texts;
        private static void RefreshTexts()
        {
            if (texts == null) return;
            var loc = LocalizedStringUtilities.s_localizationAccessor;
            if (loc?.m_integerKeyCache == null) return;
            string language = ModLanguage.Code;
            foreach (var pair in texts)
            {
                var key = 100000000 + pair.Key;
                if (loc.m_integerKeyCache.TryGetValue(key, out _)) continue;
                string text = pair.Value.TryGetValue(language, out var local) || language == "ru" && pair.Value.TryGetValue("en", out local) ? local : pair.Value["fr"];
                loc.m_integerKeyCache.TryAdd(key, text);
            }
        }

        // This podium has no sortable scenery. Unity puts its merged floor and the
        // character meshes in the same transparent queue, covering the speakers.
        // Adjust only these two renderers on this map. Do not edit shared materials.
        private static void DrawDaisBehindActors()
        {
            var map = UnityEngine.GameObject.Find("map_222569484");
            if (map == null) return;
            foreach (var name in new[] { "MergedBackground", "MergedForeground" })
            {
                var layer = map.transform.Find(name);
                if (layer == null) continue;
                var mesh = layer.GetComponent<UnityEngine.MeshRenderer>();
                if (mesh == null) continue;
                int order = name == "MergedBackground" ? -2 : -1;
                if (mesh.sortingOrder != order) mesh.sortingOrder = order;
            }
        }

        internal static void Tick()
        {
            if (string.IsNullOrEmpty(FileName)) return;
            OsatopiaFrames.Tick();
            try { Mobedex.Tick(); } catch(Exception e) { MelonLoader.MelonLogger.Warning("[Mobedex] "+e.Message); }
            if (++attempts % 60 != 1) return;
            OsatopiaModels.Register();
            try
            {
                if (finished) { RefreshTexts(); DrawDaisBehindActors(); return; }
                var npc = DataCenterModule.npcsDataRoot?.objectsById;
                var monsters = DataCenterModule.monstersDataRoot?.objectsById;
                var items = DataCenterModule.itemsDataRoot?.objectsById;
                var types = DataCenterModule.itemTypesDataRoot?.objectsById;
                var recipes = DataCenterModule.recipesDataRoot?.objectsById;
                var alterations = DataCenterModule.alterationsDataRoot?.objectsById;
                if (!(npc?.Count > 0 && monsters?.Count > 0 && items?.Count > 0 &&
                      types?.Count > 0 && recipes?.Count > 0 && alterations?.Count > 0 &&
                      DataCenterModule.spellsDataRoot?.objectsById?.Count > 0 &&
                      DataCenterModule.spellLevelsDataRoot?.objectsById?.Count > 0)) return;
                finished = true;
                using var doc = JsonDocument.Parse(File.ReadAllBytes(FileName));
                var data = doc.RootElement;
                var revision = data.GetProperty("revision").GetString();
                bool starters = revision == "9217317bf5f5320d2cb33336f29e9298cb661544" &&
                    data.GetProperty("season").GetInt32() == 7;
                if (!starters && revision != "086f8d6372a84511006e31d569b79f15efa2b7de")
                    throw new InvalidDataException("Unexpected Osatopia catalogue version");
                texts = data.GetProperty("translations").Deserialize<System.Collections.Generic.Dictionary<int,System.Collections.Generic.Dictionary<string,string>>>();
                OsatopiaIcons.Install(data, starters);
                AddSpells(data);
                Mobedex.Load(data);
                var super = data.GetProperty("superRace");
                var supers = DataCenterModule.monsterSuperRacesDataRoot.objectsById;
                if (!supers.ContainsKey(super.I("id")))
                    supers.Add(super.I("id"), new MonsterSuperRaceData { id = super.I("id"), nameId = super.I("nameId") });
                var races = DataCenterModule.monsterRacesDataRoot.objectsById;
                foreach (var race in data.GetProperty("races").EnumerateArray())
                {
                    if (races.ContainsKey(race.I("id"))) continue;
                    var entry = new MonsterRaceData { id = race.I("id"), nameId = race.I("nameId"),
                        superRaceId = race.I("superRaceId"), monsters = new(), aggressiveImmunityCriterion = "" };
                    foreach (var n in race.GetProperty("monsters").EnumerateArray()) entry.monsters.Add(n.GetUInt32());
                    races.Add(entry.id, entry);
                }
                RefreshTexts();
                foreach (var a in data.GetProperty("alterations").EnumerateArray())
                {
                    int id = a.I("id");
                    if (alterations.ContainsKey(id)) continue;
                    var effect = new AlterationData { id = (uint)id, nameId = (uint)a.I("nameId"),
                        descriptionId = (uint)a.I("descriptionId"), categoryId = (uint)a.I("categoryId"),
                        iconId = (uint)OsatopiaIcons.Alteration(id, a.I("iconId")), isVisible = a.B("isVisible"), criterions = a.S("criteria"),
                        isWebDisplay = a.B("isWebDisplay"), possibleEffects = new() };
                    foreach (var e in a.GetProperty("possibleEffects").EnumerateArray())
                        effect.possibleEffects.Add(new EffectInstanceDice {
                            effectId = (ActionId)e.I("effectId"), baseEffectId = (short)e.I("baseEffectId"),
                            diceNum = e.I("diceNum"), diceSide = e.I("diceSide"), value = e.I("value"),
                            visibleInTooltip = e.B("visibleInTooltip") });
                    alterations.Add(id, effect);
                }
                foreach (var t in data.GetProperty("types").EnumerateArray())
                {
                    int id = t.I("id");
                    if (!types.ContainsKey(id)) types.Add(id, new ItemTypeData {
                        id = id, nameId = t.I("nameId"), superTypeId = t.I("superTypeId"),
                        categoryId = (ItemData.ItemCategoryEnum)t.I("categoryId"),
                        rawZone = t.S("rawZone"), craftXpRatio = t.I("craftXpRatio")
                    });
                }
                bool bestiology = data.TryGetProperty("bestiology", out _);
                void AddItem(JsonElement i)
                {
                    int id = i.I("id");
                    if (items.ContainsKey(id)) return;
                    var item = new ItemData {
                        id = id, nameId = (uint)i.I("nameId"), typeId = (ushort)i.I("typeId"),
                        descriptionId = (uint)i.I("descriptionId"), iconId = OsatopiaIcons.Item(id,i.I("iconId")),
                        level = (byte)i.I("level"), realWeight = (ushort)i.I("realWeight"),
                        itemSetId = (short)i.I("itemSetId"), price = i.GetProperty("price").GetSingle(),
                        exchangeable = i.B("exchangeable"), recipeSlots = (byte)i.I("recipeSlots"),
                        criterions = i.S("criteria"), criterionsTarget = i.S("criteriaTarget"),
                        recipeIds = new(), dropMonsterIds = new(), dropTemporisMonsterIds = new(),
                        possibleEffects = new(), evolutiveEffectIds = new(), favoriteSubAreas = new(),
                        favoriteRecyclingSubareas = new(), resourcesBySubarea = new(),
                        craftVisibleCriterion = "", craftConditionalCriterion = "", craftFeasibleCriterion = "",
                        visibilityCriterion = "", importantNoticeId = ""
                    };
                    if (i.I("typeId") == (starters ? 261 : 293) && data.TryGetProperty("deck", out _))
                        item.usable = true;
                    if (!starters && data.TryGetProperty("tempofus",out _) && i.I("typeId")==226 &&
                        id is (>=25821 and <=25844) or 27328 && i.B("usable"))
                        item.usable = true;
                    if (bestiology && i.I("typeId") == 226 && i.B("usable") &&
                        (starters ? id is >= 27125 and <= 27154 : id is >= 29032 and <= 29095 or 29228 or 29229))
                    {
                        // Each profile has its own adoption certificate range.
                        item.usable = true;
                        item.criterions = "";
                    }
                    foreach (var e in i.GetProperty("possibleEffects").EnumerateArray())
                        item.possibleEffects.Add(new EffectInstanceDice {
                            effectId = (ActionId)e.I("effectId"), baseEffectId = (short)e.I("baseEffectId"),
                            diceNum = e.I("diceNum"), diceSide = e.I("diceSide"), value = e.I("value"),
                            visibleInTooltip = e.B("visibleInTooltip") });
                    items.Add(id, item);
                }
                foreach (var i in data.GetProperty("items").EnumerateArray()) AddItem(i);
                if (bestiology)
                {
                    foreach (var i in data.GetProperty("legacyIngredients").EnumerateArray()) AddItem(i);
                    foreach (var row in data.GetProperty("bestiology").EnumerateArray())
                    {
                        int result = row.I("result");
                        if (recipes.ContainsKey(result)) continue;
                        var output = items[result];
                        var entry = new RecipeData { resultId = result, resultNameId = output.nameId.ToString(),
                            resultTypeId = output.typeId, resultLevel = row.I("level"), jobId = 78,
                            skillId = row.I("skill"), ingredientIds = new(), quantities = new() };
                        foreach (var part in row.GetProperty("ingredients").EnumerateArray())
                        {
                            entry.ingredientIds.Add(part.I("item"));
                            entry.quantities.Add((uint)part.I("count"));
                        }
                        recipes.Add(result, entry);
                    }
                }
                if (!starters && data.TryGetProperty("recipe", out var r) && !recipes.ContainsKey(r.I("resultId")))
                {
                    int result = r.I("resultId");
                    var recipe = new RecipeData { resultId = result, resultNameId = r.I("resultNameId").ToString(),
                        resultTypeId = (uint)r.I("resultTypeId"), resultLevel = r.I("resultLevel"),
                        jobId = r.I("jobId"), skillId = r.I("skillId"), ingredientIds = new(), quantities = new() };
                    foreach (var v in r.GetProperty("ingredientIds").EnumerateArray()) recipe.ingredientIds.Add(v.GetInt32());
                    foreach (var v in r.GetProperty("quantities").EnumerateArray()) recipe.quantities.Add(v.GetUInt32());
                    recipes.Add(result, recipe);
                }
                foreach (var n in data.GetProperty("npcs").EnumerateArray())
                {
                    int id = n.I("id");
                    if (npc.ContainsKey(id)) continue;
                    var row = new NpcData { id = id, nameId = n.I("nameId"), gender = n.I("gender"),
                        look = n.S("look"), tooltipVisible = n.B("tooltipVisible"), defaultSkinId = -1,
                        dialogMessages = Pairs(n, "dialogMessages"), dialogReplies = Pairs(n, "dialogReplies"),
                        actions = new(), animFunList = new(), dialogData = new() };
                    foreach (var v in n.GetProperty("actions").EnumerateArray()) row.actions.Add(v.GetUInt32());
                    npc.Add(id, row);
                }
                foreach (var m in data.GetProperty("monsters").EnumerateArray())
                {
                    int id = m.I("id");
                    if (monsters.ContainsKey(id)) continue;
                    var row = new MonsterData { id = (ushort)id, gfxId = OsatopiaIcons.Portrait(id), nameId = m.I("nameId"), race = (short)m.I("race"),
                        look = m.S("look"), grades = new(), spells = new(), spellGrades = new(), animFunList = new(),
                        drops = new(), temporisDrops = new(), globalDrops = new(), subareas = new(), souls = new(),
                        incompatibleIdols = new(), incompatibleChallenges = new(), characRatios = new(),
                        isBoss = m.B("isBoss"), isQuestMonster = m.B("isQuestMonster"), canPlay = m.B("canPlay"),
                        canTackle = m.B("canTackle"), canBePushed = m.B("canBePushed"), hideInBestiary = true };
                    foreach (var g in m.GetProperty("grades").EnumerateArray())
                        row.grades.Add(new MonsterGradeData { grade = g.I("grade"), monsterId = row.id, level = (ushort)g.I("level"),
                            bonusCharacteristics = new(),
                            lifePoints = g.I("lifePoints"), actionPoints = (short)g.I("actionPoints"),
                            movementPoints = (short)g.I("movementPoints"), gradeXp = g.I("gradeXp"),
                            earthResistance = (short)g.I("earthResistance"), fireResistance = (short)g.I("fireResistance"),
                            airResistance = (short)g.I("airResistance"), waterResistance = (short)g.I("waterResistance"),
                            neutralResistance = (short)g.I("neutralResistance"), startingSpellId = g.I("startingSpellId") });
                    foreach (var spell in m.GetProperty("spells").EnumerateArray())
                    {
                        if (DataCenterModule.spellsDataRoot.objectsById.ContainsKey(spell.GetInt32()))
                            row.spells.Add(spell.GetInt32());
                    }
                    if (row.spells.Count == m.GetProperty("spells").GetArrayLength())
                        foreach (var grade in m.GetProperty("spellGrades").EnumerateArray())
                            row.spellGrades.Add(grade.GetString());
                    monsters.Add(id, row);
                }
                // Reading .name here would cache the boot language before the player selects French.
                MelonLogger.Msg("[Osatopia] Catalogue loaded.");
            }
            catch (Exception ex)
            {
                finished = true;
                texts = null;
                MelonLogger.Error("[Osatopia] " + ex);
            }
        }

        private static void AddSpells(JsonElement data)
        {
            // The Unity client only knows public combat states. The server verifies
            // species ownership, grade and current actor. Omit only the redundant
            // archived species tag from that creature's own client-side preview.
            var speciesTags = new System.Collections.Generic.Dictionary<int, string>();
            if (data.TryGetProperty("deck", out var forms))
            {
                foreach (var form in forms.EnumerateArray())
                {
                    var species = form.I("monster");
                    var tag = form.GetProperty("grades")[0].GetProperty("choices")[0].GetProperty("states")[0].GetInt32();
                    foreach (var monster in data.GetProperty("monsters").EnumerateArray())
                        if (monster.I("id")==species)
                            foreach (var id in monster.GetProperty("spells").EnumerateArray())
                                speciesTags[id.GetInt32()] = "HS=" + tag;
                }
            }
            var spells = DataCenterModule.spellsDataRoot.objectsById;
            var levels = DataCenterModule.spellLevelsDataRoot.objectsById;
            foreach (var s in data.GetProperty("spells").EnumerateArray())
            {
                var id = s.I("id");
                if (spells.ContainsKey(id)) continue;
                var spell = new SpellData {
                    id = (ushort)id, nameId = s.I("nameId"), descriptionId = s.I("descriptionId"),
                    typeId = (ushort)s.I("typeId"), iconId = (short)OsatopiaIcons.Spell(id,s.I("iconId")),
                    spellLevels = new(), boundScriptUsageData = new(), criticalHitBoundScriptUsageData = new(),
                    scriptParams = s.S("scriptParams"), scriptParamsCritical = s.S("scriptParamsCritical"),
                    scriptId = (byte)s.I("scriptId"), scriptIdCritical = (byte)s.I("scriptIdCritical"),
                    verboseCast = s.B("verboseCast"), adminName = s.S("adminName") };
                foreach (var n in s.GetProperty("spellLevels").EnumerateArray()) spell.spellLevels.Add(n.GetUInt32());
                spells.Add(id, spell);
            }
            foreach (var l in data.GetProperty("levels").EnumerateArray())
            {
                var id = l.I("id");
                if (levels.ContainsKey(id)) continue;
                var level = new SpellLevelData {
                    id = id, spellId = l.I("spellId"), grade = l.I("grade"), spellBreed = (ushort)l.I("spellBreed"),
                    apCost = (short)l.I("apCost"), minRange = (byte)l.I("minRange"), range = (byte)l.I("range"),
                    minPlayerLevel = (short)l.I("minPlayerLevel"), castInLine = l.B("castInLine"),
                    castInDiagonal = l.B("castInDiagonal"), castTestLos = l.B("castTestLos"),
                    needTakenCell = l.B("needTakenCell"), needFreeCell = l.B("needFreeCell"),
                    criticalHitProbability = (short)l.I("criticalHitProbability"), maxStack = (sbyte)l.I("maxStack"),
                    maxCastPerTurn = (sbyte)l.I("maxCastPerTurn"), maxCastPerTarget = (byte)l.I("maxCastPerTarget"),
                    minCastInterval = (byte)l.I("minCastInterval"), initialCooldown = (sbyte)l.I("initialCooldown"),
                    globalCooldown = (sbyte)l.I("globalCooldown"), rangeCanBeBoosted = l.B("rangeCanBeBoosted"),
                    statesCriterion = l.S("statesCriterion"), effects = new(), criticalEffect = new(),
                    previewZones = new(), playAnimation = l.B("playAnimation") };
                // Only advertise the fight states for the equipped consumable.
                // The server checks its slot and the wild opponent before payment.
                if (data.TryGetProperty("treats",out var treats))
                    foreach (var treat in treats.EnumerateArray())
                        if (treat.I("spell")==l.I("spellId"))
                            level.statesCriterion = treat.B("kroma") ? "" : "HS!5166";
                if (speciesTags.TryGetValue(l.I("spellId"), out var tag))
                {
                    var criterion = l.S("statesCriterion");
                    if (criterion == tag) level.statesCriterion = "";
                    else if (criterion.StartsWith(tag + "&", StringComparison.Ordinal))
                        level.statesCriterion = criterion.Substring(tag.Length + 1);
                }
                foreach (var e in l.GetProperty("effects").EnumerateArray()) level.effects.Add(SpellEffect(e));
                foreach (var e in l.GetProperty("criticalEffect").EnumerateArray()) level.criticalEffect.Add(SpellEffect(e));
                levels.Add(id, level);
            }
        }

        private static EffectInstanceDice SpellEffect(JsonElement e)
        {
            var zone = e.S("rawZone");
            var args = zone.Substring(1).Split(',');
            return new EffectInstanceDice {
                effectId = (ActionId)e.I("effectId"), effectUid = e.I("effectUid"),
                baseEffectId = (short)(e.I("baseEffectId") > 0 ? e.I("baseEffectId") : e.I("effectId")),
                spellId = e.I("spellId"), effectElement = (sbyte)e.I("effectElement"),
                diceNum = e.I("diceNum"), diceSide = e.I("diceSide"), value = e.I("value"),
                order = e.I("order"), dispellable = (byte)e.I("dispellable"),
                duration = (sbyte)e.I("duration"), triggers = e.S("triggers"), targetMask = e.S("targetMask"),
                visibleInTooltip = e.B("visibleInTooltip"), visibleInFightLog = e.B("visibleInFightLog"),
                zoneDescr = new SpellZoneDescr { shape = (SpellZoneShape)zone[0], param1 = byte.Parse(args[0]),
                    param2 = args.Length > 1 ? byte.Parse(args[1]) : (byte)0, cellIds = new(), includeCarried = true } };
        }

        private static int I(this JsonElement el, string key) => el.GetProperty(key).GetInt32();
        private static string S(this JsonElement el, string key) => el.GetProperty(key).GetString() ?? "";
        private static bool B(this JsonElement el, string key) => el.GetProperty(key).GetBoolean();
        private static List<WrappedIntList> Pairs(JsonElement n, string key)
        {
            var pairs = new List<WrappedIntList>();
            foreach (var pair in n.GetProperty(key).EnumerateArray())
            {
                var p = new WrappedIntList { values = new() };
                p.values.Add(pair[0].GetInt32());
                p.values.Add(pair[1].GetInt32());
                pairs.Add(p);
            }
            return pairs;
        }
    }
}
