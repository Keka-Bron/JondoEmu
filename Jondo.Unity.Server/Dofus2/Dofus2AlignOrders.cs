using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// Leaving an order: its apprenticeships are forgotten and with them its rank, and another may be joined at once;
/// that one cannot be left for a week, as the masters say.
/// </summary>
internal static class Dofus2AlignOrders
{
    private static readonly TimeSpan Wait = TimeSpan.FromDays(7);

    private static IEnumerable<int> QuestsOf(int side) => Dofus2AlignQuests.All.Values.Where(q => q.Side == side && q.Rank > 0).Select(q => q.Quest);

    public static bool HasOrder(Dofus2Player player) =>
        Dofus2Quests.FinishedOf(player).Any(QuestsOf(Dofus2Alignment.SideOf(player)).ToHashSet().Contains);

    public static bool MayLeave(Dofus2Player player) => HasOrder(player) && DateTime.UtcNow - LeftAt(player.Character.Id) >= Wait;

    public static async Task LeaveAsync(Dofus2Player player)
    {
        if (!MayLeave(player)) return;
        foreach (int quest in QuestsOf(Dofus2Alignment.SideOf(player)).ToList()) Dofus2Quests.Undo(player.Character.Id, quest);
        using (var connection = Connect())
        using (var write = connection.CreateCommand())
        {
            write.CommandText = "INSERT OR REPLACE INTO Dofus2OrdersLeft (CharacterId, LeftAt) VALUES ($c, $t);";
            write.Parameters.AddWithValue("$c", player.Character.Id);
            write.Parameters.AddWithValue("$t", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            write.ExecuteNonQuery();
        }
        await Dofus2Quests.SendListAsync(player);
        await Dofus2QuestMarks.RefreshAsync(player);
        await Dofus2Wearing.CheckAsync(player);
    }

    private static DateTime LeftAt(long character)
    {
        using var connection = Connect();
        using var read = connection.CreateCommand();
        read.CommandText = "SELECT LeftAt FROM Dofus2OrdersLeft WHERE CharacterId = $c;";
        read.Parameters.AddWithValue("$c", character);
        return read.ExecuteScalar() is long at ? DateTimeOffset.FromUnixTimeSeconds(at).UtcDateTime : DateTime.MinValue;
    }

    private static SqliteConnection Connect() =>
        Dofus2Ledger.Open("CREATE TABLE IF NOT EXISTS Dofus2OrdersLeft (CharacterId INTEGER PRIMARY KEY, LeftAt INTEGER NOT NULL);");
}
