using System;
using System.IO;
using System.Text.Json;
using System.Runtime.CompilerServices;
using System.Linq;
using Jondo.Unity.World.Fights;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Quests;

namespace Jondo.Unity.Server.Managers;

internal static class OsatopiaSeason
{
    // VIII has tradable consumables, distinct from the bound Dofus they grant.
    // Key = wrapper, value = (Dofus, eligible boss templates).
    internal static readonly System.Collections.Generic.Dictionary<int,(int Target,int[] Bosses)> Tempofus = new()
    {
        [25821] = (737, [107, 232]),
        [25822] = (19629, [799, 147, 928]),
        [25823] = (20987, [669, 2995, 792, 797]),
        [25824] = (972, [180, 3460, 669]),
        [25825] = (10907, [3100, 4621]),
        [25826] = (17078, [2960, 230, 226]),
        [25827] = (13344, [289, 5819, 3476]),
        [25828] = (16061, [3652, 3753, 3852, 4278]),
        [25829] = (8072, [780, 670]),
        [25830] = (694, [121, 827]),
        [25831] = (15235, [3618]),
        [25832] = (23237, [6249, 6218, 6326, 6256, 6212, 6204]),
        [25833] = (23408, [6388, 6394]),
        [25834] = (7754, [423]),
        [25835] = (739, [113, 257]),
        [25836] = (7043, [3384, 3391, 3397, 3409, 3416]),
        [25837] = (20286, [5955, 5990, 6014, 6026]),
        [25838] = (6980, [854, 5806]),
        [25839] = (18043, [3534, 4444, 4453, 4460]),
        [25840] = (7112, [6472, 6478, 6490, 6496]),
        [25841] = (7115, [4967]),
        [25842] = (19398, [5100, 5110]),
        [25843] = (7114, [4882, 5319, 4744]),
        [25844] = (8698, [3648, 3726, 3835, 4263]),
        [27328] = (26066, [6654, 6792]),
    };
    private static readonly ILookup<int,int> EggsByBoss =
        Tempofus.SelectMany(x=>x.Value.Bosses.Select(id=>(Boss:id, Item:x.Key))).ToLookup(x=>x.Boss,x=>x.Item);
    private static bool hasEggs;
    internal static bool EggsEnabled => hasEggs && Enabled;
    internal static System.Collections.Generic.IEnumerable<int> Eggs(int monster) => EggsByBoss[monster];
    internal static double EggPercent(bool boosted) => boosted ? 0.6 : 0.3;
    internal static bool DoubleEggs(long character)
    {
        if (!EggsEnabled || character<=0) return false;
        long now=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        return Alterations.Of(character).Any(a=>a.Id==35 && a.UntilMs>now && ActiveDaily(35));
    }
    internal const int DailyQuest = 2456;
    internal sealed record Specimen(int Weight, int Item, int[] States, string Look, int[] Spells, int[] Capture);
    internal sealed record Variant(int Weight, Specimen[] Outcomes);
    internal sealed record Summon(int Monster, int Grade, int[] States);
    internal sealed record Team(int Trainer, Summon[] Summons);
    internal static readonly System.Collections.Generic.Dictionary<int, Team> Teams = new();
    internal const int Wild = 7557;
    private static readonly System.Collections.Generic.Dictionary<int, int> Habitats = new();
    private static readonly System.Collections.Generic.Dictionary<int, Variant[]> Pools = new();
    internal static int WildFor(int area) => Habitats.TryGetValue(Habitat(area), out var id) ? id : 0;
    internal static bool IsWild(int monster) => monster == Wild || Pools.ContainsKey(monster);
    // MapManager maps the historic Champs (444) to the current client
    // subarea 20663. Only the event roster uses the historical identifier.
    internal static int Habitat(int subArea) => subArea == 20663 ? 444 : subArea;
    internal static bool WildArea(int subArea) => WildFor(subArea) == Wild;
    private static Variant[] variants = Array.Empty<Variant>();
    private static readonly ConditionalWeakTable<Fighter, Specimen> revealed = new();
    internal static readonly bool Enabled;

    // Run after all static collection initializers, including the consumable
    // table, so none of them can overwrite what the catalogue just supplied.
    static OsatopiaSeason() => Enabled = HasCatalogue();

    private static bool HasCatalogue()
    {
        var path = Environment.GetEnvironmentVariable("JONDO_OSATOPIA_CATALOGUE");
        if (string.IsNullOrEmpty(path)) return false;
        using var data = JsonDocument.Parse(File.ReadAllBytes(path));
        var revision = data.RootElement.GetProperty("revision").GetString();
        if (revision == "9217317bf5f5320d2cb33336f29e9298cb661544" &&
            data.RootElement.GetProperty("season").GetInt32() == 7)
        {
            var root = data.RootElement;
            OsatopiaDeck.Load(root.GetProperty("deck"), starters: true);
            OsatopiaTrainers.Load(root,7);
            if (root.GetProperty("deck").GetArrayLength() == 151)
            {
                var maps = root.GetProperty("monsters").EnumerateArray().ToDictionary(x => x.GetProperty("id").GetInt32());
                OsatopiaDeck.LoadSkins(maps.Keys);
                var seventhItems = root.GetProperty("deck").EnumerateArray().Select(x => x.GetProperty("item").GetInt32()).ToHashSet();
                foreach (var row in root.GetProperty("regions").EnumerateObject())
                {
                    var id = int.Parse(row.Name, System.Globalization.CultureInfo.InvariantCulture);
                    var table = row.Value.Deserialize<Variant[]>(new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                    if (table is not [{ Weight: 100 }] || table[0].Outcomes.Length is < 6 or > 14 ||
                        table[0].Outcomes.Sum(o => o.Weight) is < 99990 or > 100010 ||
                        table[0].Outcomes.Any(o => o.Weight <= 0 || !seventhItems.Contains(o.Item) || o.Spells.Length != 3 ||
                            o.States.Length != 1 || !o.Capture.SequenceEqual(new[]{50,60,70,80,90,100,100})))
                        throw new InvalidDataException($"Invalid VII encounter {id}");
                    Pools.Add(id,table);
                    foreach (var area in maps[id].GetProperty("subareas").EnumerateArray())
                        Habitats.Add(area.GetInt32(),id);
                }
                if (Pools.Count != 21 || Habitats.Count != 180 ||
                    Pools.Values.SelectMany(p => p[0].Outcomes).Select(o => o.Item).Distinct().Count() != 115)
                    throw new InvalidDataException("Incomplete VII encounters");
                OsatopiaDeck.LoadAdoptions(root.GetProperty("bestiology"), seventh: true);
                OsatopiaTrack.LoadSeventh(root.GetProperty("tempotons"));
            }
            return true;
        }
        if (revision != "086f8d6372a84511006e31d569b79f15efa2b7de")
            return false;
        OsatopiaTrainers.Load(data.RootElement,8);
        var parsed = data.RootElement.GetProperty("variants").Deserialize<Variant[]>(
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        if (parsed is not { Length: 2 } || parsed.Sum(x => x.Weight) != 100 ||
            parsed.Any(x => x.Weight <= 0 || x.Outcomes.Length != 7 || x.Outcomes.Sum(o => o.Weight) != 100 ||
                x.Outcomes.Any(o => o.Weight <= 0 || o.Spells.Length != 3 || o.Capture.Length != 7 ||
                    o.Capture[0] != 50 || o.Item <= 0 || o.States.Length == 0)))
            throw new InvalidDataException("Invalid Incarnam capture table");
        var teams = data.RootElement.GetProperty("teams").Deserialize<Team[]>(
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        foreach (var team in teams ?? throw new InvalidDataException("Missing Osatopia teams"))
            Teams.Add(team.Trainer,team);
        if (data.RootElement.TryGetProperty("deck", out var deck)) OsatopiaDeck.Load(deck);
        if (data.RootElement.TryGetProperty("bestiology", out var book)) OsatopiaDeck.LoadAdoptions(book);
        if (data.RootElement.TryGetProperty("milestones", out var milestones)) OsatopiaTrack.Load(milestones);
        var wild = data.RootElement.GetProperty("monsters").EnumerateArray()
            .Single(m => m.GetProperty("id").GetInt32() == Wild);
        var areas = wild.GetProperty("subareas").EnumerateArray().Select(a => a.GetInt32()).ToArray();
        if (!areas.Order().SequenceEqual(new[] {442,443,444,445,449,450,778}))
            throw new InvalidDataException("Invalid Incarnam habitats");
        Pools.Add(Wild, parsed);
        foreach (var area in areas) Habitats.Add(area, Wild);
        if (data.RootElement.TryGetProperty("regions", out var regions))
        {
            var monsters = data.RootElement.GetProperty("monsters").EnumerateArray()
                .ToDictionary(m => m.GetProperty("id").GetInt32());
            foreach (var row in regions.EnumerateObject())
            {
                var id = int.Parse(row.Name, System.Globalization.CultureInfo.InvariantCulture);
                var pool = row.Value.Deserialize<Variant[]>(new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (pool is not { Length: 2 } || pool.Sum(v => v.Weight) is < 99 or > 100 ||
                    pool.Any(v => v.Weight <= 0 || v.Outcomes.Length is < 5 or > 11 ||
                        v.Outcomes.Sum(o => o.Weight) is < 91 or > 100 ||
                        v.Outcomes.Any(o => o.Weight <= 0 || o.Spells.Length != 3 || o.Capture.Length != 7 ||
                            o.Capture[0] != 50 || o.Item <= 0 || o.States.Length == 0)) ||
                    pool[0].Outcomes.Any(o => pool[1].Outcomes.Count(k =>
                        k.States.Contains(4958) && k.States[0] == o.States[0]) != 1))
                    throw new InvalidDataException($"Invalid regional capture table {id}");
                Pools.Add(id, pool);
                foreach (var area in monsters[id].GetProperty("subareas").EnumerateArray())
                    Habitats.Add(area.GetInt32(), id);
            }
        }
        if (data.RootElement.TryGetProperty("treats",out var foods))
        {
            var entries = foods.Deserialize<Treat[]>(new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (entries is not {Length:7} || entries.Any(row => !ValidTreat(row)) ||
                entries.Select(row => row.Item).Distinct().Count()!=7 ||
                parsed.SelectMany(v => v.Outcomes).Any(o => !o.Capture.SequenceEqual(new[]{50,60,70,80,90,100,100})) ||
                parsed.SelectMany(v => v.Outcomes).GroupBy(o => o.States[0]).Any(g =>
                    g.Count()!=2 || g.Count(o => o.States.Contains(4958))!=1))
                throw new InvalidDataException("Invalid capture bonuses");
            treats = entries;
        }
        if (data.RootElement.TryGetProperty("tempofus", out var eggs))
        {
            if (!eggs.EnumerateArray().Select(e=>e.GetInt32()).SequenceEqual(Tempofus.Keys.Order()) ||
                !Tempofus.Keys.All(id=>data.RootElement.GetProperty("items").EnumerateArray().Any(row=>
                    row.GetProperty("id").GetInt32()==id && row.GetProperty("typeId").GetInt32()==226)))
                throw new InvalidDataException("Incomplete VIII Tempofus catalogue");
            hasEggs=true;
        }
        variants = parsed;
        return true;
    }

    internal static T Draw<T>(T[] choices, Func<T,int> weight, int roll)
    {
        return DrawWeighted(choices, weight, roll, 100);
    }

    internal static T DrawWeighted<T>(T[] choices, Func<T,int> weight, int roll, int total)
    {
        if (total <= 0 || (uint)roll >= (uint)total) throw new ArgumentOutOfRangeException(nameof(roll));
        foreach (var choice in choices)
            if ((roll -= weight(choice)) < 0) return choice;
        throw new InvalidDataException("Incomplete Osatopia roll");
    }

    // Reveal once per fight, never separately for each receiving player.
    internal static void Reveal(Fighter wild)
    {
        if (!Enabled || !Pools.TryGetValue(wild.MonsterId, out var pool)) return;
        var variant = Draw(pool, v => v.Weight, Random.Shared.Next(pool.Sum(v => v.Weight)));
        // VII stores fractional percentages. Draw over the actual sum to
        // retain the rounding of the archived table, including its last entry.
        int total = variant.Outcomes.Sum(o => o.Weight);
        var form = DrawWeighted(variant.Outcomes, v => v.Weight, Random.Shared.Next(total), total);
        wild.Look = form.Look;
        wild.LookBoneId = int.Parse(form.Look.Trim('{','}').Split('|')[0]);
        wild.SpellIds = form.Spells.ToList();
        foreach (var state in form.States) wild.Buffs.PonerEstado(state);
        revealed.Add(wild, form);
    }

    internal sealed record Treat(int Item, int Spell, int Tier, bool Kroma);
    private static Treat[] treats = [];
    // The effect belongs to a fighter in this fight. Kroma changes the living
    // specimen for the whole party, while the capture bonus belongs to the caster.
    private static readonly ConditionalWeakTable<FightInstance,
        System.Collections.Concurrent.ConcurrentDictionary<long, int>> used = new();

    internal static bool ValidTreat(Treat row) => (row.Item,row.Spell,row.Tier,row.Kroma) is
        (29338,28342,1,false) or (29339,28343,2,false) or (29340,28344,3,false) or
        (29341,28345,4,false) or (29109,27991,5,false) or (29377,28482,5,false) or
        (29337,28323,6,true);

    internal static long? ItemSeason(string op, bool eighth) => eighth ? op switch
    {
        "SC" => 5,
        "ST" => 7,
        _ => null
    } : null;
    internal static long? ItemSeason(string op) => ItemSeason(op, variants.Length != 0);

    internal static Treat? TreatSpell(int spell)
        => treats.Length == 0 ? null : Array.Find(treats, r => r.Spell == spell);

    internal static Treat? WornTreat(GameSession session)
    {
        if (treats.Length == 0 || session == null) return null;
        var item = Equipment.All(session).FirstOrDefault(i =>
            i.Position == RideCapture.ConsumableSlot && i.Quantity > 0);
        return item == null ? null : Array.Find(treats, r => r.Item == item.Template);
    }

    internal static bool ValidTarget(Treat treat, bool alive, bool kroma)
        => !treat.Kroma || (alive && !kroma);

    internal static bool CanFeed(FightInstance fight, Fighter caster, Treat treat)
    {
        if (caster.EsInvocado || caster.IsPlayedAlly || caster.IsMonster || caster.IncarnatedMonster != 0 ||
            caster.Id != SessionContext.State.CharacterId || WornTreat(SessionContext.Current) != treat ||
            (used.TryGetValue(fight, out var record) && record.ContainsKey(caster.Id))) return false;
        return fight.Todos.Any(w => revealed.TryGetValue(w, out var wild) &&
            ValidTarget(treat, w.IsAlive, wild.States.Contains(4958)));
    }

    internal static async System.Threading.Tasks.Task<bool> FeedAsync(
        FightInstance fight, Fighter caster, Treat treat)
    {
        if (!CanFeed(fight,caster,treat)) return false;
        var owner = SessionContext.Current;
        var item = Equipment.All(owner).FirstOrDefault(i => i.Position == RideCapture.ConsumableSlot &&
            i.Template == treat.Item && i.Quantity > 0);
        if (item == null) return false;
        var record = used.GetOrCreateValue(fight);
        if (!record.TryAdd(caster.Id,treat.Tier)) return false;
        int left = item.Quantity - 1;
        if (!DatabaseManager.DestroyCharacterItem(owner.CharacterId,item.Uid,1))
        {
            record.TryRemove(caster.Id,out _);
            return false;
        }
        Equipment.Remove(owner,item.Uid,1);
        if (treat.Kroma)
        {
            foreach (var target in fight.Todos)
            {
                if (!target.IsAlive || !revealed.TryGetValue(target,out var old) || old.States.Contains(4958)) continue;
                var replacement = Pools[target.MonsterId].SelectMany(v=>v.Outcomes).Single(o =>
                    o.States.Contains(4958) && o.States[0] == old.States[0]);
                target.Buffs.PonerEstado(4958);
                revealed.Remove(target);
                revealed.Add(target,replacement);
            }
        }
        await owner.SendAsync(InventoryMessages.StackRemaining(item.Uid,left));
        await InventoryMessages.WeighAsync(owner);
        Console.WriteLine($"[Osatopia] Treat {treat.Item} grade {treat.Tier} stack {left}.");
        return true;
    }

    internal static int RollCapture(Specimen form, int tier, int roll)
    {
        if ((uint)tier >= (uint)form.Capture.Length || (uint)roll >= 100)
            throw new ArgumentOutOfRangeException();
        // Kroma must be used before the kill. Already dead ordinary
        // specimens do not turn into guaranteed rewards retroactively.
        if (tier == 6 && !form.States.Contains(4958)) tier = 0;
        return roll < form.Capture[tier] ? form.Item : 0;
    }

    internal static int Capture(FightInstance fight, Fighter wild, long owner)
    {
        if (!revealed.TryGetValue(wild, out var form)) return 0;
        int tier = 0;
        if (used.TryGetValue(fight,out var record)) record.TryGetValue(owner,out tier);
        return RollCapture(form,tier,Random.Shared.Next(100));
    }
    // Each successive Spiritite replaces the previous alteration with the
    // cumulative percentage. Never add two tiers, even on a migrated save.
    internal static int SpirititeTier(System.Collections.Generic.IEnumerable<int> active)
        => active.Where(id => id is >= 400 and <= 405).DefaultIfEmpty(0).Max();

    internal static int SpellBonus(long owner)
    {
        if (!Enabled || variants.Length == 0 || owner <= 0) return 0;
        int tier = SpirititeTier(Alterations.Of(owner).Select(a => a.Id));
        if (tier == 0 || AlterationCatalogue.Of(tier) is not { } entry) return 0;
        foreach (var effect in entry.Effects)
            if (effect.Effect == 2812 && effect.Sheet is > 0 and <= 30)
                return (int)effect.Sheet;
        return 0;
    }

    internal static bool RequiresDailyReward(int starts, int quest, int objective)
        => starts == DailyQuest || quest == DailyQuest && objective == 18595;

    internal static bool IsSophrie(int npc) => npc==6777 && Enabled && variants.Length>0;

    // The old voucher grants the 3.6 diploma (27203). Offer that diploma
    // directly and keep the one-per-character check on the server.
    internal static bool CanBuyDiploma(GameSession session)
        => session.MapId==218105856 && DailyReward()==49 &&
           Alterations.Of(session.CharacterId).Any(a=>a.Id==49 && a.UntilMs>DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) &&
           Titles.Knows(session.CharacterId,346)==false && !Equipment.All(session).Any(i=>i.Template==27203 && i.Quantity>0);

    internal static TokenShops.Shop DiplomaShop() => new() { TokenGid=27068, Prices={ [27203]=100 } };

    internal static int DailyReward()
    {
        if (!Enabled || variants.Length == 0) return 0;
        var calendar = Environment.GetEnvironmentVariable("JONDO_OSATOPIA_CALENDAR");
        string day = QuestResets.Daily(QuestLog.Clock()).ToString("yyyy-MM-dd",
            System.Globalization.CultureInfo.InvariantCulture);
        return Calendar(calendar ?? "",day,ServerSettings.Current.OsatopiaDailyRotation,AlterationCatalogue.Of);
    }

    internal static int Calendar(string dates,string day,int[]? rotation,Func<int,AlterationCatalogue.Definition?> lookup)
    {
        if (dates.Split(',').Any(entry=>entry.StartsWith(day+"=",StringComparison.Ordinal)))
            return ScheduledReward(dates,day,lookup);
        if (rotation is not { Length: >0 } || !DateOnly.TryParseExact(day,"yyyy-MM-dd",
            System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out var date)) return 0;
        int offset=date.DayNumber-new DateOnly(2023,9,26).DayNumber;
        int id=rotation[(offset%rotation.Length+rotation.Length)%rotation.Length];
        return ScheduledReward(day+"="+id,day,lookup);
    }

    internal static int ExperiencePercent(long character)
    {
        if (!Enabled || variants.Length==0 || character<=0) return 0;
        long now=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        int result=0;
        foreach (var active in Alterations.Of(character))
            if (active.Id is >=32 and <=34 && active.UntilMs>now && AppliesToOwner(character,active.Id)
                && ActiveDaily(active.Id))
                result=Math.Max(result,50+25*(active.Id-32));
        return result;
    }

    internal static (int Item, int Chance) DailyDrop(int id) => id switch
    {
        36 => (27091, 100),
        37 => (27092, 5),
        38 => (29338, 5),
        39 => (29339, 5),
        40 => (29340, 10),
        41 => (29109, 5),
        42 => (29341, 5),
        43 => (8815, 10), // Local estimate: smallest fixed purse (1,000 kamas).
        44 => (27093, 5),
        47 => (27100, 25),
        48 => (27094, 5),
        _ => default
    };

    internal static int RollItem(int id, int roll)
    {
        if ((uint)roll>=100) throw new ArgumentOutOfRangeException(nameof(roll));
        var (item,chance)=DailyDrop(id);
        return roll<chance ? item : 0;
    }

    // An expired entry may still be cached until the next character update.
    private static bool ActiveDaily(int id) =>
        ScheduledReward("now="+id, "now", AlterationCatalogue.Of)==id;

    internal static int JobPercent(long character)
    {
        if (!Enabled || variants.Length==0 || character<=0) return 0;
        long now=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        int result=0;
        foreach (var active in Alterations.Of(character))
            if (active.Id is 45 or 46 && active.UntilMs>now && ActiveDaily(active.Id))
                result=Math.Max(result,active.Id==45 ? 50 : 25);
        return result;
    }

    // One roll for this winner, never one per monster. Keep the bonus personal
    // when the rest of the party pools its drops.
    internal static void RollDaily(GameSession session, System.Collections.Generic.Dictionary<int,int> loot,
        System.Collections.Generic.Dictionary<int,int>? own, Random random)
    {
        long character=session.CharacterId;
        if (!Enabled || variants.Length==0 || character<=0) return;
        long now=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        foreach (var active in Alterations.Of(character))
        {
            if (active.UntilMs<=now || DailyDrop(active.Id).Item==0 || !ActiveDaily(active.Id)) continue;
            // The Super Sablé replaces the single replenishable biscuit. Neither
            // variant stacks, even if a normal one already rolled for this fight.
            if (active.Id==36)
            {
                if (loot.ContainsKey(27091) || Equipment.All(session).Any(i =>
                    i.Quantity>0 && i.Template is 23025 or 27091)) continue;
                if (loot.Remove(23025)) own?.Remove(23025);
            }
            int item=RollItem(active.Id,active.Id==36 ? 0 : random.Next(100));
            if (item==0) continue;
            loot.TryGetValue(item,out int n);
            loot[item]=n+1;
            if (own==null) continue;
            own.TryGetValue(item,out int count);
            own[item]=count+1;
        }
    }

    internal static int ScheduledReward(string calendar, string day,
        Func<int, AlterationCatalogue.Definition?> lookup)
    {
        foreach (var entry in calendar.Split(','))
        {
            var pair = entry.Split('=');
            if (pair.Length != 2 || pair[0] != day || !int.TryParse(pair[1], out int id)) continue;
            if (id is <29 or >49) return 0;
            var bonus = lookup(id);
            if (bonus == null || bonus.Id != id || bonus.Category != 9) return 0;
            if (id is 45 or 46)
                return bonus.Criterion=="" && bonus.Effects.Count==1 &&
                    bonus.Effects[0].Effect==2869 && bonus.Effects[0].DiceNum==1440 &&
                    bonus.Effects[0].Value==(id==45 ? 150 : 125) ? id : 0;
            if (id>34)
            {
                var (item,_) = DailyDrop(id);
                if (bonus.Criterion!="" || bonus.Effects.Count!=1 ||
                    bonus.Effects[0].Effect!=AlterationCatalogue.Expiry ||
                    Alterations.CountOf(bonus.Effects[0])!=1440) return 0;
                if (id==49) return hasEggs && Titles.HasTitle(346) &&
                    DatabaseManager.GetItemTemplateType(27203)==200 ? id : 0;
                if (id==35) return EggsEnabled && Tempofus.All(pair=>
                    DatabaseManager.GetItemTemplateType(pair.Key)==226 &&
                    DatabaseManager.GetItemTemplateType(pair.Value.Target)==23) ? id : 0;
                if (item==0) return 0;
                if (id==43) return variants.Length!=0 && DatabaseManager.GetItemTemplateType(item)==216 &&
                    DatabaseManager.GetItemEffectsData(DatabaseManager.GetItemTemplatePossibleEffects(item))
                        .Any(e=>e.EffectId==194 && e.DiceNum==1000 && e.DiceSide==0) ? id : 0;
                if (id is 37 or 44 or 47 or 48 && LootBoxes.BoxOf(item)==null) return 0;
                if (id is >=38 and <=42 && !treats.Any(t=>t.Item==item)) return 0;
                return id;
            }
            if (id>=32)
            {
                string area=id==32?"":id==33?"Mt=0":"Mt=1";
                return bonus.Criterion==area && bonus.Effects.Count==1 &&
                    bonus.Effects[0].Effect==2867 && bonus.Effects[0].DiceNum==1440 &&
                    bonus.Effects[0].Value==150+25*(id-32) ? id : 0;
            }
            // Do not debit five Osatons for a stale catalogue or an unsupported effect.
            var (criterion, value) = id switch { 30 => ("Mt=0", 150), 31 => ("Mt=1", 200), _ => ("", 125) };
            return bonus.Criterion == criterion && bonus.Effects.Count == 2 &&
                   bonus.Effects.Any(e => e.Effect == 176 && e.Sheet == value) &&
                   bonus.Effects.Any(e => e.Effect == AlterationCatalogue.Expiry && Alterations.CountOf(e) == 1440)
                ? id : 0;
        }
        return 0;
    }

    // Mt checks the owner's roleplay map, even while a fight uses a separate arena.
    internal static bool MatchesArea(int bonus, bool? dungeon) => bonus switch
    {
        30 or 33 => dungeon == false,
        31 or 34 => dungeon == true,
        _ => true
    };

    internal static bool AppliesToOwner(long characterId, int bonus)
    {
        if (bonus is not (30 or 31 or 33 or 34) || !Enabled || variants.Length == 0) return true;
        var owner = SessionContext.Current;
        if (owner.CharacterId != characterId) owner = SessionRegistry.FindByCharacter(characterId);
        long map = owner?.State is { IsInFight: true, RoleplayMapId: > 0 } state ? state.RoleplayMapId : owner?.MapId ?? 0;
        return MatchesArea(bonus, map > 0 && DungeonManager.IsLoaded ? DungeonManager.OfRoom(map) != null : null);
    }

    internal static bool RefreshOnArrival(long characterId)
        => Enabled && variants.Length != 0 && (Alterations.Has(characterId, 30) || Alterations.Has(characterId, 31));

    internal static async System.Threading.Tasks.Task GrantAsync(GameSession session, int id)
    {
        long end = DateTimeOffset.UtcNow.AddHours(24).ToUnixTimeMilliseconds();
        await Handlers.AlterationHandler.GainAsync(session, id, end);
        await CharacteristicsMessages.Live.SendAsync(session);
    }
}
