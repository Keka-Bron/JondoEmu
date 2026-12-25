using System.Globalization;
using Jondo.Dofus2.Protocol;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The gifts an account has waiting, offered in the character list: each goes to the character the player picks.
/// </summary>
internal static class Dofus2Gifts
{
    private const string Tag = "gifts";

    internal sealed record Gift(int Id, string Title, string Text, IReadOnlyList<(int Gid, int Quantity)> Items);

    private static readonly object Gate = Dofus2Ledger.Gate;

    private const string Table =
        "CREATE TABLE IF NOT EXISTS Dofus2Gifts (Id INTEGER PRIMARY KEY AUTOINCREMENT, AccountId INTEGER NOT NULL, " +
        "Title TEXT NOT NULL, Text TEXT NOT NULL, Items TEXT NOT NULL);";

    private static SqliteConnection Connect() => Dofus2Ledger.Open(Table);

    /// <summary>Leaves a gift for an account; it finds it the next time it sees its characters.</summary>
    public static int Offer(long accountId, string title, string text, params (int Gid, int Quantity)[] items)
    {
        lock (Gate)
        {
            using var connection = Connect();
            using var insert = connection.CreateCommand();
            insert.CommandText = "INSERT INTO Dofus2Gifts (AccountId, Title, Text, Items) VALUES ($a, $t, $x, $i) RETURNING Id;";
            insert.Parameters.AddWithValue("$a", accountId);
            insert.Parameters.AddWithValue("$t", title);
            insert.Parameters.AddWithValue("$x", text);
            insert.Parameters.AddWithValue("$i", string.Join(',', items.Select(i => $"{i.Gid}:{i.Quantity}")));
            return Convert.ToInt32(insert.ExecuteScalar(), CultureInfo.InvariantCulture);
        }
    }

    public static List<Gift> Of(long accountId)
    {
        var gifts = new List<Gift>();
        lock (Gate)
        {
            using var connection = Connect();
            using var select = connection.CreateCommand();
            select.CommandText = "SELECT Id, Title, Text, Items FROM Dofus2Gifts WHERE AccountId = $a ORDER BY Id;";
            select.Parameters.AddWithValue("$a", accountId);
            using var reader = select.ExecuteReader();
            while (reader.Read())
                gifts.Add(new Gift(reader.GetInt32(0), reader.GetString(1), reader.GetString(2), ItemsOf(reader.GetString(3))));
        }
        return gifts;
    }

    private static List<(int, int)> ItemsOf(string text) => text.Split(',', StringSplitOptions.RemoveEmptyEntries)
        .Select(p => p.Split(':'))
        .Where(p => p.Length == 2 && int.TryParse(p[0], out _) && int.TryParse(p[1], out _))
        .Select(p => (int.Parse(p[0], CultureInfo.InvariantCulture), int.Parse(p[1], CultureInfo.InvariantCulture)))
        .Where(i => i.Item2 > 0 && Dofus2Items.Exists(i.Item1)).ToList();

    private static bool Take(long accountId, int id)
    {
        lock (Gate)
        {
            using var connection = Connect();
            using var delete = connection.CreateCommand();
            delete.CommandText = "DELETE FROM Dofus2Gifts WHERE Id = $i AND AccountId = $a;";
            delete.Parameters.AddWithValue("$i", id);
            delete.Parameters.AddWithValue("$a", accountId);
            return delete.ExecuteNonQuery() == 1;
        }
    }

    public static StartupActionsListMessage List(long accountId) => new()
    {
        Actions = Of(accountId).Select(g => new StartupActionAddObject
        {
            Uid = (uint)g.Id, Title = g.Title, Text = g.Text, DescUrl = "", PictureUrl = "",
            Items = g.Items.Select(i => new ObjectItemInformationWithQuantity
            {
                ObjectGID = (uint)i.Gid, Quantity = (uint)i.Quantity,
                Effects = Dofus2Items.Template(i.Gid)!.Effects.Where(e => Dofus2Stats.IsCharacteristic(e.EffectId))
                    .Select(e => (ObjectEffect)new ObjectEffectDice
                        { ActionId = (uint)e.EffectId, DiceNum = (uint)Math.Max(0, e.Min), DiceSide = (uint)Math.Max(0, e.Max) }).ToList(),
            }).ToList(),
        }).ToList(),
    };

    /// <summary>The gift leaves the account and its items reach the character, both or neither.</summary>
    internal static bool Attribute(long accountId, int giftId, long characterId) => Dofus2Ledger.Together(() =>
    {
        if (Of(accountId).FirstOrDefault(g => g.Id == giftId) is not { } gift || !Take(accountId, giftId)) return false;
        var bag = Dofus2Items.Load(characterId);
        foreach (var (gid, quantity) in gift.Items) Dofus2Items.Give(characterId, bag, gid, quantity);
        return true;
    });

    /// <summary>
    /// The player gives a gift to one of its characters. No character at all is the window's «later» on every gift:
    /// they stay for the next time.
    /// </summary>
    public static async Task AttributeAsync(Dofus2Connection connection, int giftId, long characterId, bool mine)
    {
        bool done = mine && Attribute(connection.AccountId, giftId, characterId);
        if (done) Dofus2Log.Info(Tag, $"account {connection.AccountId} gives gift {giftId} to character {characterId}");
        await connection.SendAsync(new StartupActionFinishedMessage { Success = done, ActionId = (uint)giftId, AutomaticAction = false });
    }
}
