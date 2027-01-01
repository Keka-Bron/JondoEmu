using Jondo.Ascension;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Bots;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.ServerMods;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Mods;

internal sealed class AscensionMod : IServerMod
{
    internal const string Id = "ascension";
    internal const int Level = 200, Mount = 33028;
    internal static bool Enabled => ServerModLoader.Running?.ModOf(Id) is AscensionMod;
    internal static readonly int[] Companions = [14962, 15710, 15393, 15160, 14966, 14961, 14965];

    public void Initialize(IServerModHost host)
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        Install(db);
        host.Log("Ascension enabled: level 200 seed in Services for 10,000 ogrines.");
    }

    internal static void Install(SqliteConnection db)
    {
        // A private template leaves every native potion and Temporis reward intact.
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            INSERT OR IGNORE INTO ItemTemplates(Id,NameId,Type,Data)
            SELECT $g,$n,12,json_set(Data,'$.id',$g,'$.nameId',$n,'$.descriptionId',$d,
              '$.iconId',$i,'$.possibleEffects.Array',json('[]'),'$.m_flags',1,'$.price',0,
              '$.realWeight',0,'$.criterions','','$.importantNoticeId','')
            FROM ItemTemplates WHERE Id=34351;
            SELECT COUNT(*) FROM ItemTemplates WHERE Id=$g AND NameId=$n AND Type=12
              AND json_extract(Data,'$.iconId')=$i;
            """;
        cmd.Parameters.AddWithValue("$g", AscensionText.Gid);
        cmd.Parameters.AddWithValue("$n", AscensionText.NameKey);
        cmd.Parameters.AddWithValue("$d", AscensionText.DescriptionKey);
        cmd.Parameters.AddWithValue("$i", AscensionText.Icon);
        if (Convert.ToInt32(cmd.ExecuteScalar()) != 1) throw new InvalidDataException("Ascension template unavailable or occupied.");
    }

    internal static ShopArticle Offer(string language)
    {
        var text = AscensionText.For(language);
        return new ShopArticle
        {
            Id = AscensionText.ArticleId, Key = "jondo_ascension_seed", Name = text.Name,
            Description = text.Description, ShortDescription = text.Name, CategoryIds = ["962","967"],
            ImageUrl = ClientPorts.HaapiUrl + "/ascension/seed.png",
            OgrinePrice = 10000, MaxQuantity = 1, PurchaseAlone = true, Enabled = true,
            Deliveries = [new ShopDelivery { Kind = "item", Gid = AscensionText.Gid, Name = text.Name, Quantity = 1, AccountBound = true }]
        };
    }

    internal static Outfitter.Element Element(int breed) => breed switch
    {
        1 or 2 or 5 or 7 or 10 or 14 or 15 => Outfitter.Element.Intelligence,
        3 or 12 or 16 => Outfitter.Element.Chance,
        4 or 9 or 13 or 18 => Outfitter.Element.Agility,
        _ => Outfitter.Element.Strength
    };

    internal static int Pet(Outfitter.Element element) => element switch
    {
        Outfitter.Element.Intelligence => 2074, Outfitter.Element.Chance => 2075,
        Outfitter.Element.Agility => 2076, _ => 2077
    };

    // Prefer efficient damage of the same element as the outfit. Keep the primary
    // ability on ties so that utility pairs (summons, movement, buffs) stay usable.
    internal static List<(int Pair, int Spell)> Loadout(int breed)
    {
        int element = Element(breed) switch
        {
            Outfitter.Element.Strength => 1, Outfitter.Element.Intelligence => 2,
            Outfitter.Element.Chance => 3, _ => 4
        };
        double Rank(int id)
        {
            int grade = id > 0 ? SpellTable.GradeFor(id, Level) : 0;
            if (grade <= 0) return -1;
            var data = DatabaseManager.GetSpellCombatData(id, grade);
            if (data == null || data.Element != element || data.BaseDamageMax <= 0) return 0;
            return (data.BaseDamageMin + data.BaseDamageMax) / (2d * Math.Max(1, data.APCost))
                + Math.Min(8, data.MaxRange) * .15;
        }
        return SpellTable.PairsOf(breed)
            .Select(p => (p.Id, Choice: new[] { p.Base, p.Variant }.Select(id => (Id: id, Score: Rank(id)))
                .OrderByDescending(x => x.Score).First()))
            .Where(x => x.Choice.Score >= 0).OrderByDescending(x => x.Choice.Score)
            .Select(x => (x.Id, x.Choice.Id)).ToList();
    }

    internal sealed record Reward(long Uid, int Gid, int Position, string Effects);

    internal static List<Reward> Rewards(int breed, Random random)
    {
        var element = Element(breed);
        var plan = PlayerbotStarterKit.PlanFor(Level, element);
        var rewards = new List<Reward>();
        void Add(int gid, int slot)
        {
            if (!DatabaseManager.TryGetItemTemplateEffects(gid, out _)) throw new InvalidDataException($"Missing reward {gid}");
            var effects = Gifts.ApplyBinding(DatabaseManager.FreshEffectsOf(gid), DateTimeOffset.UtcNow, null, true);
            rewards.Add(new(DatabaseManager.NextItemUid(), gid, slot, effects));
        }
        foreach (var (slot, piece) in plan.Slots) Add(piece.Gid, slot);
        if (rewards.Count < 8 || !Rides.IsRide(Mount)) throw new InvalidDataException("Incomplete Ascension equipment");
        Add(Mount, Equipment.Bag);
        Add(Pet(element), Equipment.Bag);
        Add(Companions[random.Next(Companions.Length)], Equipment.Bag);
        return rewards;
    }

    internal static bool Redeem(SqliteConnection db, long character, long uid, int breed, int remaining,
        long floor, IReadOnlyList<Reward> rewards, IReadOnlyList<(int Pair, int Spell)> spells)
    {
        if (floor <= 0 || spells.Count == 0 || rewards.Count < 11) return false;
        using var tx = db.BeginTransaction();
        int Run(string sql, params (string Name, object Value)[] parameters)
        {
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = sql;
            cmd.Parameters.AddWithValue("$c", character);
            foreach (var (key, value) in parameters) cmd.Parameters.AddWithValue(key, value);
            return cmd.ExecuteNonQuery();
        }
        if (Run("UPDATE Characters SET Level=200,Experience=$xp,RemainingPoints=$p WHERE Id=$c AND Breed=$b AND Level BETWEEN 1 AND 199 AND Experience<$xp",
            ("$xp",floor),("$p",remaining),("$b",breed)) != 1) return false;
        if (Run("DELETE FROM CharacterItems WHERE CharacterId=$c AND Uid=$u AND Gid=$g AND Position=63 AND Quantity=1",
            ("$u",uid),("$g",AscensionText.Gid)) != 1 &&
            Run("UPDATE CharacterItems SET Quantity=Quantity-1 WHERE CharacterId=$c AND Uid=$u AND Gid=$g AND Position=63 AND Quantity>1",
            ("$u",uid),("$g",AscensionText.Gid)) != 1) return false;
        foreach (var reward in rewards)
        {
            if (reward.Position != Equipment.Bag)
                Run("UPDATE CharacterItems SET Position=63 WHERE CharacterId=$c AND Position=$slot", ("$slot",reward.Position));
            Run("INSERT INTO CharacterItems(CharacterId,Uid,Gid,Position,Quantity,Effects) VALUES($c,$u,$g,$slot,1,$fx)",
                ("$u",reward.Uid),("$g",reward.Gid),("$slot",reward.Position),("$fx",reward.Effects));
        }
        Run("DELETE FROM CharacterSpellChoices WHERE CharacterId=$c; DELETE FROM CharacterSpellBar WHERE CharacterId=$c;");
        int slot = 0;
        foreach (var (pair, spell) in spells)
        {
            Run("INSERT INTO CharacterSpellChoices(CharacterId,PairId,SpellId) VALUES($c,$p,$s)",("$p",pair),("$s",spell));
            Run("INSERT INTO CharacterSpellBar(CharacterId,Slot,SpellId) VALUES($c,$i,$s)",("$i",slot++),("$s",spell));
        }
        Run("INSERT OR REPLACE INTO CharacterSpellBarLevel(CharacterId,Level) VALUES($c,200)");
        tx.Commit();
        return true;
    }

    internal static async Task Consume(GameSession session, Equipment.Item seed)
    {
        var state = session.State;
        if (!Enabled || seed.Position != Equipment.Bag || state.CharacterLevel >= Level || state.IsInFight ||
            state.Trade != null || state.SpectatingFightId != 0 || !ExperienceTable.IsLoaded || !SpellTable.IsLoaded)
        {
            await session.SendAsync(InfoMessages.Notice(AscensionText.For(state.Language).Refused));
            return;
        }
        int remaining = Math.Max(0, CharacteristicRules.TotalCapitalForLevel(Level) - CommandHandler.SpentCapital(state));
        long floor = ExperienceTable.LevelFloor(Level);
        var rewards = Rewards(state.Breed, Random.Shared);
        var spells = Loadout(state.Breed);
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        if (!Redeem(db, state.CharacterId, seed.Uid, state.Breed, remaining, floor, rewards, spells)) return;
        state.Experience = floor;
        state.CharacterRemainingPoints = remaining;
        Equipment.LoadFrom(session);
        SpellChoices.LoadFrom(state.CharacterId);
        await CommandHandler.SetLevelAsync(session, Level);
        await InventoryMessages.FromCatalogue.SendAsync(session);
        var character = DatabaseManager.GetCharacterById(state.CharacterId);
        if (character != null)
        {
            await MapPresenceService.Live.RefreshAsync(session, character, includeMap: false);
            await session.SendAsync(WardrobeMessages.LookChanged(session, character));
        }
    }
}
