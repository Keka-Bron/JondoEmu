using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Builds;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Quests;
using Microsoft.Data.Sqlite;

namespace Jondo.Wakfu.Server.Shop;

public sealed partial class ShopWallet
{
    private static readonly (WornAt Slot, int Kind)[] AscensionSet =
    [
        (WornAt.Head,31837), (WornAt.Shoulders,31894), (WornAt.Neck,31840),
        (WornAt.Chest,31846), (WornAt.LeftHand,31849), (WornAt.RightHand,31868),
        (WornAt.Belt,31854), (WornAt.Legs,31843), (WornAt.Back,31852),
        (WornAt.FirstWeapon,32475), (WornAt.SecondWeapon,32497)
    ];

    internal static bool ConsumeSeed(SqliteConnection db, SqliteTransaction tx, long account, long id, long before)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.Parameters.AddWithValue("$a", account);
        cmd.Parameters.AddWithValue("$h", id);
        cmd.CommandText = """
            UPDATE ShopSeeds SET UsedBy=$h WHERE Account=$a AND UsedBy IS NULL AND Ticket=(
                SELECT s.Ticket FROM ShopSeeds s JOIN ShopSeedClaims c USING(Account,Ticket) WHERE s.Account=$a AND s.UsedBy IS NULL ORDER BY s.rowid LIMIT 1)
            """;
        if (cmd.ExecuteNonQuery() != 1)
            return false;
        cmd.CommandText = """
            UPDATE WakfuCharacters SET Experience=$xp
            WHERE Id=$h AND AccountId=$a AND Experience=$old AND Experience<$xp
            """;
        cmd.Parameters.AddWithValue("$old", before);
        cmd.Parameters.AddWithValue("$xp", Experience.Of(WakfuRules.MostLevel));
        return cmd.ExecuteNonQuery() == 1;
    }

    // ShopSeeds is the ledger. A reward is a view of one unclaimed receipt, including older purchases.
    // 9710 is the client icon used by the shop. Never mint the unrelated plantable resource.
    internal const int SeedIcon = 9710;

    internal int InventorySeeds(WakfuConnection client)
    {
        if (!Ascension || client.Account is not { IsSimulated: false } account ||
            client.Character?.AccountId != account.Id) return 0;
        using var db = Open();
        return ClaimedSeeds(db, account.Id);
    }

    internal static int ClaimedSeeds(SqliteConnection db, long account)
    {
        using var cmd = db.CreateCommand();
        cmd.Parameters.AddWithValue("$a", account);
        cmd.CommandText = """
            SELECT count(*) FROM ShopSeeds s JOIN ShopSeedClaims c USING(Account,Ticket)
            WHERE s.Account=$a AND s.UsedBy IS NULL
            """;
        return (int)Math.Min(short.MaxValue, (long)cmd.ExecuteScalar()!);
    }

    private const long SeedBase = 1L << 44;
    internal IReadOnlyList<Prize> PendingSeeds(WakfuConnection client)
    {
        if (!Ascension || client.Account is not { IsSimulated: false } account ||
            client.Character is not { } hero || hero.AccountId != account.Id) return [];
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.Parameters.AddWithValue("$a", account.Id);
        cmd.CommandText = """
            SELECT s.rowid FROM ShopSeeds s LEFT JOIN ShopSeedClaims c USING(Account,Ticket)
            WHERE s.Account=$a AND s.UsedBy IS NULL AND c.Ticket IS NULL ORDER BY s.rowid
            """;
        List<Prize> result = [];
        using var rows = cmd.ExecuteReader();
        while (rows.Read())
            result.Add(new Prize(SeedBase + rows.GetInt64(0), hero.Id, PrizeOrigin.Staff, SeedIcon, [(SeedIcon, 1)]));
        return result;
    }

    internal bool ClaimSeed(long account, long id)
    {
        if (!Ascension || id <= SeedBase) return false;
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.Parameters.AddWithValue("$a", account);
        cmd.Parameters.AddWithValue("$id", id - SeedBase);
        cmd.CommandText = """
            INSERT OR IGNORE INTO ShopSeedClaims(Account,Ticket)
            SELECT Account,Ticket FROM ShopSeeds WHERE Account=$a AND rowid=$id AND UsedBy IS NULL
            """;
        return cmd.ExecuteNonQuery() == 1;
    }

    internal (long Seeds, long Ogrines) Stock(long account)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.Parameters.AddWithValue("$a", account);
        cmd.CommandText = """
            SELECT (SELECT count(*) FROM ShopSeeds WHERE Account=$a AND UsedBy IS NULL),
                   coalesce((SELECT Amount FROM ShopBalances WHERE Account=$a),0)
            """;
        using var row = cmd.ExecuteReader();
        row.Read();
        return (row.GetInt64(0), row.GetInt64(1));
    }

    internal async Task<bool> ShowBalanceAsync(WakfuConnection client, bool remind)
    {
        if (client.Account is not { IsSimulated: false } account || client.Character?.AccountId != account.Id)
            return false;
        var (seeds, ogrines) = Stock(account.Id);
        if (remind && (!Ascension || seeds == 0)) return true;
        string message = $"Solde partagé du compte : {ogrines} ogrines.";
        if (Ascension && seeds > 0)
        {
            int pending = PendingSeeds(client).Count;
            message += $" Graine(s) d’ascension : {seeds}.";
            if (pending > 0) message += $" À récupérer dans Récompenses : {pending} (Graine de Wakfuli).";
            if (seeds > pending) message += " Inventaire > Objets du compte : Graine de Wakfuli. Tapez .ascension sur le personnage choisi.";
        }
        await StaffCommands.SayAsync(client, message);
        return true;
    }

    internal async Task<bool> AscendAsync(WakfuConnection client, string said, ItemHandler items, BuildHandler builds, QuestHandler quests, Companions.CompanionHandler companions, bool busy)
    {
        if (!Ascension || client.Account is not { IsSimulated: false } account || client.Character is not { } hero ||
            hero.AccountId != account.Id || client.Belongings is not { } bags || client.Builds is not { } gear ||
            items.Book is not { } book || items.Effects is not { } effects || builds.Spells is not { } spells)
            return false;
        async Task<bool> Reply(string text)
        {
            await StaffCommands.SayAsync(client, text);
            return true;
        }

        long stock = Stock(account.Id).Seeds;
        if (stock == 0)
            return await Reply("Aucune graine d’ascension disponible sur ce compte.");
        if (PendingSeeds(client).Count == stock)
            return await Reply("Récupérez votre graine d’ascension dans les récompenses (icône Graine de Wakfuli), puis tapez .ascension.");
        int level = WakfuRules.MostLevel;
        if (!said.Trim().Equals(".ascension confirmer", StringComparison.OrdinalIgnoreCase))
            return await Reply($"{stock} graine(s). Passage définitif de {hero.Name} au niveau {level}, remplacement du deck et de l’équipement actif. Tapez .ascension confirmer pour accepter.");
        if (busy || items.IsBusy(client) || client.Changes || gear.Current.Level > 0 || gear.Current.IsFixed || !client.InWorld)
            return await Reply("Revenez hors combat et hors échange, sur votre build de niveau réel.");
        if (hero.Experience >= Experience.Of(level))
            return await Reply("Ce personnage a déjà atteint le niveau maximum.");

        var current = gear.Current;
        var worn = current.Worn.ToDictionary();
        foreach (var piece in AscensionSet)
            worn.Remove((int)piece.Slot);
        var previous = bags.Equipment.Where(x => current.Worn.Values.Contains(x.Uid) && !worn.Values.Contains(x.Uid)
            && !gear.All.Any(other => other.Index != current.Index && other.Worn.Values.Contains(x.Uid))).ToArray();
        var slots = bags.Bags.Where(b => book.Bags[b.Kind].Types.Count == 0)
            .SelectMany(b => Enumerable.Range(0, book.Bags[b.Kind].Size).Except(bags.In(b.Uid).Select(x => x.Place))
                .Select(p => (Bag:b.Uid, Place:p))).ToArray();
        if (slots.Length < previous.Length + 3)
            return await Reply($"Libérez {previous.Length + 3} places dans vos sacs pour vos objets et vos récompenses.");

        var lineage = builds.LineagesOf(hero);
        var known = spells.Of(hero.Breed, level, lineage).Where(s => !s.IsPassive).ToArray();
        var elements = known.Select(s => s.Element).Where(e => ItemEffects.Four.Contains(e)).Union(ItemEffects.Four).ToArray();
        List<OwnedItem> made = [];
        foreach (var (slot, id) in AscensionSet)
        {
            var kind = book.Items[id];
            int Marks(int action) => elements.Take(effects.ElementsOf(kind, action)).Sum(element => 1 << (int)element);
            var part = new OwnedItem(bags.NextUid(), hero.Id, id)
            {
                Bag = OwnedItem.Worn, AccountBound = true, Locked = true,
                Damage = Marks(Bonuses.SomeMastery), Resistance = Marks(Bonuses.SomeResistance),
                Sockets = kind.MostSockets == 0 ? [] : [.. Enumerable.Range(0, SocketRolls.Count(kind, Random.Shared))
                    .Select(_ => new Socket(SocketRolls.Colour(Random.Shared)))]
            };
            worn.Add((int)slot, part.Uid);
            made.Add(part);
        }
        if (items.Wearable(hero.Id, uid => made.FirstOrDefault(x => x.Uid == uid) ?? bags.Find(uid), worn, level).Count != worn.Count)
            return await Reply("Équipement incompatible. La graine est conservée.");

        var signs = PreviewCatalog.Categories.Single(c => c.Name == "Compagnons").Keys.Select(k => PreviewCatalog.Find(k)!.Item).Where(i => i > 0).ToArray();
        var missing = signs.Where(id => book.Items[id].Actions.Any(a => a.Kind == ItemUses.Use.Companion &&
            int.TryParse(a.Values.FirstOrDefault(), out int kind) && companions.HasRoomFor(client, kind))).ToArray();
        if (missing.Length > 0) signs = missing;
        List<OwnedItem> stored = [];
        foreach (var old in previous)
            stored.Add(old with { Bag = slots[stored.Count].Bag, Place = slots[stored.Count].Place });
        foreach (int kind in new[] { 18682, 12128, signs[Random.Shared.Next(signs.Length)] })
            stored.Add(new OwnedItem(bags.NextUid(), hero.Id, kind)
            {
                Bag = slots[stored.Count].Bag, Place = slots[stored.Count].Place, Locked = true, AccountBound = true,
                Pet = book.Pets.GetValueOrDefault(kind)?.Born
            });

        double Score(Spell spell) => spell.Effects.Select(spells.Effect).OfType<SpellEffect>()
            .Where(e => e.Action is >= 1 and <= 5 && !e.Critical && e.Values.Count > 0 && e.IsAt(level))
            .Sum(e => Math.Abs((double)e.Values[0].Whole(level))) / Math.Max(1, spell.Cast.Cost(FighterStat.ActionPoints, level))
            + spell.Cast.MaxRange.Whole(level) * 0.1;
        var next = hero with { Experience = Experience.Of(level) };
        var updated = current with
        {
            Worn = worn,
            Active = [.. known.OrderByDescending(Score)
                .Take(SpellDeck.PlacesFor(hero.Breed, level, false)).Select(s => s.Id)],
            Passive = null
        };
        bool saved;
        using var db = Open();
        using (var tx = db.BeginTransaction())
        {
            saved = ConsumeSeed(db, tx, account.Id, hero.Id, hero.Experience) &&
                SqliteItems.Replace(db, tx, previous, [.. made, .. stored]);
            if (saved)
            {
                SqliteBuilds.Save(db, tx, hero.Id, updated);
                tx.Commit();
            }
        }
        if (!saved)
            return await Reply("Inventaire ou progression modifiés. Vérifiez votre personnage avant de réessayer.");
        client.Character = next;
        client.Belongings = items.Of(next);
        await client.SendAsync(new AccountItemChanged(new AccountItemChange(SeedIcon, -1)));
        client.Builds = items.BuildsOf(next, client.Belongings);
        await quests.Learning.TellAsync(client, next, next.Experience - hero.Experience);

        // The native level-up animation recalculates characteristics with the old equipment.
        // Send the new build after that transition. The database transaction is already closed.
        await Task.Delay(TimeSpan.FromMilliseconds(2500));
        if (client.Lost || client.Character?.Id != hero.Id)
            return true;
        await client.SendAsync(new InventoryChanges([.. stored.Select(x => new ItemPut(x.Sheet, x.Bag, x.Place, Quiet:false))], Announced:true));
        await client.SendAsync(new DeckNow(hero.Id, SpellDeck.Of(spells, hero.Breed, level, updated, lineage)));
        await builds.TellAgainAsync(client);
        await quests.HealAsync(client);
        return await Reply($"{hero.Name} a atteint le niveau {level}. Vos points restent à répartir.");
    }
}
