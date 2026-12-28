using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using Microsoft.Data.Sqlite;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Managers;

// The selected slots reference bag items. They are never permanent learned spells.
// A trade, a sale or a bank transfer cannot leave the original owner with a usable spell.
internal static class OsatopiaDeck
{
    internal const int Slots = 6, MaxLiving = 2;
    internal sealed record Choice(int Grade, int Condition, int[] States);
    internal sealed record RankInfo(int Min, int Rank, int Lock, Choice[] Choices)
    {
        internal Choice? Pick(Func<int, bool> active) => Choices.SingleOrDefault(x =>
            x.Condition == 0 || active(Math.Abs(x.Condition)) == (x.Condition > 0));
    }
    internal sealed record Form(int Item, string Name, int Spell, int Monster, RankInfo[] Grades)
    {
        internal RankInfo At(int level) => Grades.Last(x => x.Min <= Math.Max(1, level));
    }
    private static readonly Dictionary<int,Form> ByItem = new();
    private static readonly Dictionary<int,Form> BySpell = new();
    private static readonly HashSet<int> Species = new();
    internal static bool Active => OsatopiaSeason.Enabled && ByItem.Count > 0;

    internal static bool ValidStarter(Form f)
    {
        if (f.Grades is not [ { Min: 1, Rank: 1, Choices: [{ Grade: 1, Condition: 0 }] } rank ]) return false;
        int state = (f.Item,f.Spell,f.Monster) switch
        {
            (26830,22242,6987) => 2987,
            (26824,22213,6981) => 2974,
            (26828,22233,6985) => 2982,
            (26826,22229,6983) => 2978,
            _ => 0
        };
        return state > 0 && rank.Lock == state+1 && rank.Choices[0].States is [var first,3372] && first == state;
    }

    internal static void Load(JsonElement rows, bool starters = false)
    {
        var forms = rows.Deserialize<Form[]>(new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        if (starters && (forms is not { Length: 4 or 151 } || forms.Count(ValidStarter)!=4
            || forms.Select(f=>f.Monster).Distinct().Count()!=forms.Length
            || forms.Any(f=>f.Grades is not [{ Min: 1, Rank: 1, Lock: > 0,
                Choices: [{ Grade: 1, Condition: 0 }] }] || !f.Grades[0].Choices[0].States.Contains(3372))))
            throw new JsonException("Invalid VII starter set");
        foreach (var form in forms ?? throw new JsonException("Missing forms"))
        {
            if (!starters && (!form.Grades.Select(r => r.Min).SequenceEqual(new[]{1,60,150}) ||
                !form.Grades.Select(r => r.Rank).SequenceEqual(new[]{1,2,3}) ||
                form.Grades.Any(r => r.Choices.Length is < 1 or > 2 || r.Lock <= 0 ||
                    r.Choices.Any(c => c.Grade is < 1 or > 6 || !c.States.Contains(3372)) ||
                    (r.Choices.Length == 1 ? r.Choices[0].Condition != 0 :
                        r.Choices[0].Condition == 0 || r.Choices[0].Condition != -r.Choices[1].Condition))))
                throw new JsonException("Invalid summon grades");
            ByItem.Add(form.Item,form);
            BySpell.Add(form.Spell,form);
            Species.Add(form.Monster);
        }
    }

    private static SqliteConnection Open()
    {
        var c = new SqliteConnection(DatabaseManager.WorldConnectionString);
        c.Open();
        return c;
    }

    internal static Form[] Owned(IEnumerable<Form> selected, IEnumerable<Equipment.Item> inventory)
    {
        var available = inventory.Where(i => i.Position == Equipment.Bag && i.Quantity > 0)
            .Select(i => i.Template).ToHashSet();
        return selected.Where(f => available.Contains(f.Item)).DistinctBy(f => f.Monster).Take(Slots).ToArray();
    }

    internal static Form[] Team(GameSession session)
    {
        if (!Active || session == null || session.CharacterId <= 0) return [];
        using var c = Open();
        using var query = c.CreateCommand();
        query.CommandText = "SELECT Item FROM OsatopiaTeam WHERE CharacterId=$c ORDER BY Slot";
        query.Parameters.AddWithValue("$c",session.CharacterId);
        using var rows = query.ExecuteReader();
        var forms = new List<Form>();
        while (rows.Read())
            if (ByItem.TryGetValue(rows.GetInt32(0),out var form)) forms.Add(form);
        return Owned(forms, Equipment.All(session));
    }

    private static void Save(GameSession session, IEnumerable<Form> team)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "DELETE FROM OsatopiaTeam WHERE CharacterId=$c";
        cmd.Parameters.AddWithValue("$c",session.CharacterId);
        cmd.ExecuteNonQuery();
        cmd.CommandText = "INSERT INTO OsatopiaTeam(CharacterId,Slot,Item) VALUES ($c,$s,$i)";
        var slot = cmd.Parameters.Add("$s",SqliteType.Integer);
        var item = cmd.Parameters.Add("$i",SqliteType.Integer);
        int index=0;
        foreach (var f in team)
        {
            slot.Value=index++;
            item.Value=f.Item;
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    /// <summary>Why that team cannot be chosen, as a key of CommandTexts, or null.</summary>
    internal static string? CheckTeam(IReadOnlyCollection<Form> selected, IEnumerable<Equipment.Item> inventory)
    {
        if (selected.Count > Slots) return "alteres.limit";
        if (selected.DistinctBy(x => x.Monster).Count() != selected.Count)
            return "alteres.species";
        if (Owned(selected,inventory).Length != selected.Count) return "alteres.missing";
        return null;
    }

    /// <summary>
    /// The server's texts come in three languages and the session keeps one of those (a Portuguese client's is
    /// English); these exist in Portuguese too, and only the launch still knows that is what the client speaks.
    /// </summary>
    private static async Task Say(GameSession session, string key, params object[] values)
    {
        string language = ClientLaunchRegistry.TryGetByAccount(session.AccountId, out var launch) && launch?.Language == "pt"
            ? "pt" : session.State.Language;
        await session.SendAsync(InfoMessages.Notice(Handlers.CommandTexts.Get(language, key, values)));
    }

    private static async Task Update(GameSession session, Form[] team)
    {
        if (session.CharacterId <= 0) return;
        var state = session.State;
        if (state.IsInFight || state.FightId != 0 || Handlers.FightHandler.FightOf(session.CharacterId) != null)
        {
            await Say(session, "alteres.locked");
            return;
        }
        if (CheckTeam(team,Equipment.All(session)) is { } problem)
        {
            await Say(session, problem, Slots);
            return;
        }
        Save(session,team);
        Console.WriteLine("[Osatopia] Selected " + string.Join(",",team.Select(f=>f.Item)));
        await SayTeam(session,team);
    }

    private static Task SayTeam(GameSession session, Form[] team) => Say(session, "alteres.team", team.Length, Slots,
        string.Join(" · ",team.Select((x,i) => (i+1) + ". " + x.Name)));

    private static readonly Dictionary<int,int> Adoptions = new();

    internal static void LoadAdoptions(JsonElement book, bool seventh = false)
    {
        var recipes = book.EnumerateArray().Where(x => x.GetProperty("skill").GetInt32() == 403)
            .ToDictionary(x => x.GetProperty("result").GetInt32(), x => x.GetProperty("target").GetInt32());
        int expected = seventh ? 30 : 66;
        if (recipes.Count != expected || recipes.Values.Distinct().Count() != expected ||
            recipes.Any(p => !(seventh ? p.Key is >= 27125 and <= 27154 :
                p.Key is >= 29032 and <= 29095 or 29228 or 29229) || !ByItem.ContainsKey(p.Value)))
            throw new JsonException("Invalid Bestiologist adoptions");
        foreach (var pair in recipes) Adoptions.Add(pair.Key, pair.Value);
    }

    // Consume the exact certificate and deliver its form in a single transaction.
    // A stale request or changed stack leaves the certificate untouched.
    internal static bool Redeem(SqliteConnection db, long character, Equipment.Item source,
        int target, string effects, long uid, int previous)
    {
        if (source.Position != Equipment.Bag || source.Quantity <= 0 || previous < 0 ||
            previous == int.MaxValue || source.Uid == uid || uid <= 0 || uid > int.MaxValue) return false;
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.Parameters.AddWithValue("$c", character);
        cmd.Parameters.AddWithValue("$bag", Equipment.Bag);
        cmd.Parameters.AddWithValue("$source", source.Uid);
        cmd.Parameters.AddWithValue("$cert", source.Template);
        cmd.Parameters.AddWithValue("$qty", source.Quantity);
        cmd.CommandText = (source.Quantity == 1 ? "DELETE FROM CharacterItems " :
            "UPDATE CharacterItems SET Quantity=Quantity-1 ") +
            "WHERE CharacterId=$c AND Uid=$source AND Gid=$cert AND Position=$bag AND Quantity=$qty";
        if (cmd.ExecuteNonQuery() != 1) return false;
        cmd.Parameters.AddWithValue("$uid", uid);
        cmd.Parameters.AddWithValue("$target", target);
        cmd.Parameters.AddWithValue("$effects", effects);
        cmd.Parameters.AddWithValue("$old", previous);
        cmd.CommandText = previous == 0
            ? "INSERT INTO CharacterItems (CharacterId,Uid,Gid,Position,Quantity,Effects) VALUES ($c,$uid,$target,$bag,1,$effects)"
            : "UPDATE CharacterItems SET Quantity=Quantity+1 WHERE CharacterId=$c AND Uid=$uid AND Gid=$target AND Position=$bag AND Quantity=$old";
        if (cmd.ExecuteNonQuery() != 1) return false;
        tx.Commit();
        return true;
    }

    private static async Task Adopt(GameSession session, Equipment.Item source, int target, bool bind=false)
    {
        if (session.CharacterId <= 0 || session.State.IsInFight || session.State.FightId != 0 ||
            Handlers.FightHandler.FightOf(session.CharacterId) != null ||
            !DatabaseManager.TryGetItemTemplateEffects(target, out string effects)) return;
        if (bind)
            effects = Forgemagic.Serialize(Equipment.ParseEffects(effects)
                .Where(e=>e.Effect is not (ItemBinding.Account or ItemBinding.ExchangeableOn or ItemBinding.Character))
                .Append(new Equipment.ItemEffect(ItemBinding.Character,0,0,0)));
        var stack = Equipment.StackFor(session, target, effects);
        long uid = stack?.Uid ?? DatabaseManager.NextItemUid();
        using (var db = Open())
            if (!Redeem(db, session.CharacterId, source, target, effects, uid, stack?.Quantity ?? 0)) return;
        Equipment.Remove(session, source.Uid, 1);
        var received = Equipment.Add(session, uid, target, 1, Equipment.Bag, effects);
        session.State.SetInventory(DatabaseManager.LoadInventory(session.CharacterId));
        session.State.ItemsArrived[target] = DateTimeOffset.UtcNow;
        if (Equipment.ByUid(session, source.Uid) == null)
            await session.SendAsync(new Game.ObjectDeletedEvent(checked((int)source.Uid)));
        else
            await session.SendAsync(new Game.ObjectQuantityEvent(Game.ObjectOrigin.OriginUndefined,
                new(checked((int)source.Uid), source.Quantity), []));
        if (stack == null)
            await session.SendAsync(new Game.ObjectAddedEvent(Game.ObjectOrigin.OriginUndefined,
                InventoryMessages.FromCatalogue.InventoryItem(received, session.State.Language)));
        else
            await session.SendAsync(new Game.ObjectQuantityEvent(Game.ObjectOrigin.OriginUndefined,
                new(checked((int)uid), received.Quantity), []));
        await Handlers.ItemUseHandler.WeighAsync(session.Stream);
    }

    private static async Task UseDiploma(GameSession session,Equipment.Item item)
    {
        if (session.State.IsInFight || session.State.FightId!=0 || item.Quantity!=1 || !Titles.HasTitle(346)) return;
        using var db=Open();
        using var tx=db.BeginTransaction();
        using var cmd=db.CreateCommand();
        cmd.Transaction=tx;
        cmd.Parameters.AddWithValue("$c",session.CharacterId);
        cmd.Parameters.AddWithValue("$u",item.Uid);
        cmd.Parameters.AddWithValue("$bag",Equipment.Bag);
        cmd.CommandText="INSERT OR IGNORE INTO CharacterTitles(CharacterId,TitleId) VALUES ($c,346)";
        if (cmd.ExecuteNonQuery()!=1) return;
        cmd.CommandText="DELETE FROM CharacterItems WHERE CharacterId=$c AND Uid=$u AND Gid=27203 AND Quantity=1 AND Position=$bag";
        if (cmd.ExecuteNonQuery()!=1) return;
        tx.Commit();
        Equipment.Remove(session,item.Uid,1);
        session.State.SetInventory(DatabaseManager.LoadInventory(session.CharacterId));
        await session.SendAsync(new Game.ObjectDeletedEvent(checked((int)item.Uid)));
        await InventoryMessages.WeighAsync(session);
    }

    internal static async Task<bool> Use(GameSession session, Equipment.Item item)
    {
        if (!Active || item.Position != Equipment.Bag) return false;
        if (OsatopiaSeason.EggsEnabled && item.Template==27203)
        {
            await UseDiploma(session,item);
            return true;
        }
        if (OsatopiaSeason.EggsEnabled && OsatopiaSeason.Tempofus.TryGetValue(item.Template,out var egg))
        {
            await Adopt(session,item,egg.Target,bind:true);
            return true;
        }
        if (skins && ReverseItem(item.Template) is > 0 and var reverse)
        {
            await Adopt(session, item, reverse);
            return true;
        }
        if (Adoptions.TryGetValue(item.Template, out var target))
        {
            await Adopt(session, item, target);
            return true;
        }
        if (!ByItem.TryGetValue(item.Template,out var form)) return false;
        var team=Team(session);
        await Update(session,team.Contains(form) ? team.Where(f => f != form).ToArray() : [..team,form]);
        return true;
    }

    internal static async Task Request(GameSession session, Game.ForgettableSpellActionRequest request)
    {
        if (!Active || !BySpell.TryGetValue(request.SpellId,out var form)) return;
        var team=Team(session);
        if (request.Action==Game.ForgettableSpellAction.Equip && !team.Contains(form))
            await Update(session,[..team,form]);
        else if (request.Action is Game.ForgettableSpellAction.Remove or Game.ForgettableSpellAction.Forget)
            await Update(session,team.Where(f=>f!=form).ToArray());
    }

    internal static int[] Inventory(GameSession session) => OwnedList(session).Select(f=>f.Item).ToArray();

    internal static bool Select(GameSession session,int[] ids)
    {
        if (ids.Length>Slots || ids.Any(id=>!ByItem.ContainsKey(id)) ||
            session.State.IsInFight || session.State.FightId!=0 ||
            Handlers.FightHandler.FightOf(session.CharacterId)!=null) return false;
        var team=ids.Select(i=>ByItem[i]).ToArray();
        if (CheckTeam(team,Equipment.All(session))!=null) return false;
        Save(session,team);
        return true;
    }

    internal static int[] CollectionForMiaou() => ByItem.Keys.Where(k=>k!=26988).ToArray();

    internal static async Task<bool> Command(GameSession session,string text)
    {
        if (!Active || !text.StartsWith(".alteres",StringComparison.OrdinalIgnoreCase)) return false;
        var args=text.Split(' ',StringSplitOptions.RemoveEmptyEntries);
        if (!args[0].Equals(".alteres",StringComparison.OrdinalIgnoreCase)) return false;
        var owned=OwnedList(session);
        if (args.Length==1)
        {
            await SayTeam(session,Team(session));
            foreach (var page in owned.Chunk(10))
                await Say(session, "alteres.bag", string.Join(" · ",page.Select(x=>x.Item+" "+x.Name)));
            if (ByItem.Count==151)
                await Say(session, "alteres.miaou", owned.Count(x=>x.Item!=26988));
            await Say(session, "alteres.help");
            return true;
        }
        var wanted = new List<Form>();
        if (args.Length!=2 || args[1]!="0")
            foreach (var arg in args.Skip(1))
            {
                if (!int.TryParse(arg,out int item) || !ByItem.TryGetValue(item,out var form))
                {
                    await Say(session, "alteres.unknown");
                    return true;
                }
                wanted.Add(form);
            }
        await Update(session,wanted.ToArray());
        return true;
    }

    private static IEnumerable<Form> OwnedList(GameSession session) =>
        Equipment.All(session).Where(i=>i.Position==Equipment.Bag && i.Quantity>0 && ByItem.ContainsKey(i.Template))
        .Select(i=>ByItem[i.Template]).DistinctBy(f=>f.Item).OrderBy(f=>f.Item);

    internal static FightSpellLayout.Layout Layout(IReadOnlyList<Form> team,int level)
    {
        var layout=new FightSpellLayout.Layout { WithWeapon=false };
        foreach (var form in team)
        {
            layout.Bar.Add((layout.Spells.Count,form.Spell));
            layout.Spells.Add((form.Spell,form.At(level).Rank));
        }
        return layout;
    }

    // The reverse item is received on use and persists the appearance across logins.
    private static readonly (int Base, int Skin, int Enable, int Restore)[] Brutal = [
        (6988,7148,27058,27161), (6984,7149,27162,27163),
        (6982,7150,27164,27165), (6986,7151,27166,27167)
    ];
    private static bool skins;
    internal static void LoadSkins(IEnumerable<int> monsters)
    {
        skins = Brutal.All(pair => monsters.Contains(pair.Skin));
        if (skins) foreach (var pair in Brutal) Species.Add(pair.Skin);
    }

    internal static int Appearance(int monster, Func<int,bool> owns)
    {
        foreach (var pair in Brutal)
            if (pair.Base==monster && owns(pair.Restore)) return pair.Skin;
        return monster;
    }

    internal static int ReverseItem(int item)
    {
        foreach (var pair in Brutal)
        {
            if (item==pair.Enable) return pair.Restore;
            if (item==pair.Restore) return pair.Enable;
        }
        return 0;
    }

    internal static bool IsSpell(int spell) => Active && BySpell.ContainsKey(spell);
    internal static bool IsSpecies(int id) => Active && Species.Contains(id);
    internal static Fighter? LastFallen(IEnumerable<Fighter> dead, long owner) =>
        dead.LastOrDefault(f=>!f.IsAlive && f.Invocador==owner && f.IsMonster && IsSpecies(f.MonsterId));

    internal static bool HasRoom(IEnumerable<Fighter> fighters,long owner,int species,Func<int,bool> isSpecies)
    {
        var live=fighters.Where(f=>f.IsAlive && f.Invocador==owner && isSpecies(f.MonsterId)).ToArray();
        return live.Length<MaxLiving && live.All(f=>f.MonsterId!=species);
    }
    internal static bool Allowed(FightInstance fight, Fighter caster, int spell, out Form? form, out Choice? choice)
    {
        form=null;
        choice=null;
        if (!Active) return true;
        if (OsatopiaSeason.TreatSpell(spell) is { } treat) return OsatopiaSeason.CanFeed(fight,caster,treat);
        if (caster.EsInvocado || caster.IsPlayedAlly || caster.IncarnatedMonster!=0 || caster.Id!=SessionContext.State.CharacterId)
            return !BySpell.ContainsKey(spell);
        var team=Team(SessionContext.Current);
        if (OsatopiaTrainers.Known(spell))
            return team.Length>0 && OsatopiaTrainers.Grade(SessionContext.State.Breed,caster.Level,spell)>0;
        if (!BySpell.TryGetValue(spell,out var selected)) return team.Length==0;
        if (!team.Contains(selected)) return false;
        if (skins)
        {
            int id = Appearance(selected.Monster, token => Equipment.All(SessionContext.Current)
                .Any(i => i.Template==token && i.Position==Equipment.Bag && i.Quantity>0));
            if (id!=selected.Monster) selected = selected with { Monster=id };
        }
        if (!HasRoom(fight.Todos,caster.Id,selected.Monster,Species.Contains)) return false;
        var grade=selected.At(caster.Level);
        if (caster.Buffs.TieneEstado(grade.Lock) || caster.Buffs.TieneEstado(3076)) return false;
        form=selected;
        choice=grade.Pick(id=>caster.Buffs.TieneEstado(id));
        return choice!=null && Summons.De(selected.Monster,choice.Grade)!=null;
    }
}
