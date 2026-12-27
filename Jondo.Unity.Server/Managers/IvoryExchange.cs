using Jondo.Unity.Server.Network;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Managers;

/// <summary>The 3.6 client has no light items. Offer the exchange in the champion's
/// dialogue and keep the original shop and transport replies available.</summary>
internal static class IvoryExchange
{
    internal const int Champion = 7913, Coin = 32501;
    internal const long Village = 88213271;

    // The persistent counters include the lights spent on the column. Never
    // reuse that first lot, even when the column has already been lit.
    internal static int Coins(long lights) => lights < 240 ? 0 :
        checked((int)((lights / IvoryColumns.Threshold - 1) * 2));

    internal static bool Available(GameSession session, int npc, long map, long question)
        => npc == Champion && map == Village && question == 60123 &&
           session.State.MapId == Village && IvoryColumns.Active(DateTimeOffset.UtcNow)
           && session.State.ElementsUsed.Contains(IvoryColumns.Plan);

    internal static long[] Balances() => Enumerable.Range(1, 4)
        .Select(i => Achievements.Tally("Iv", i)).ToArray();

    internal static string? Preview(long[] balances)
    {
        int total = balances.Sum(Coins);
        if (total == 0) return null;
        var costs = balances.Select((n, i) => (Amount: Coins(n) / 2 * IvoryColumns.Threshold, i))
            .Where(x => x.Amount > 0).Select(x => $"{x.Amount} ({IvoryColumns.Places[x.i].Name})");
        return $"Champion des dragons • Échanger {string.Join(", ", costs)} Lumières contre {total} pièces draconiques. 120 par région sont réservées. Dialogue ouvert, écris .ivoire {total} pour confirmer.";
    }

    internal static bool Pay(SqliteConnection db, long character, long[] balances, long uid, int previous, string effects)
    {
        if (balances.Length != 4 || uid <= 0 || previous < 0) return false;
        int coins = balances.Sum(Coins);
        if (coins == 0 || previous > int.MaxValue - coins) return false;
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.Parameters.AddWithValue("$c", character);
        cmd.CommandText = @"UPDATE CharacterAchievementCounters SET Count=Count-$cost
            WHERE CharacterId=$c AND Kind='Iv' AND Key=$k AND Count=$before";
        var key = cmd.Parameters.Add("$k", SqliteType.Integer);
        var before = cmd.Parameters.Add("$before", SqliteType.Integer);
        var cost = cmd.Parameters.Add("$cost", SqliteType.Integer);
        for (int i = 0; i < balances.Length; i++)
        {
            int amount = Coins(balances[i]);
            if (amount == 0) continue;
            key.Value = i + 1;
            before.Value = balances[i];
            cost.Value = amount / 2 * IvoryColumns.Threshold;
            if (cmd.ExecuteNonQuery() != 1) return false;
        }
        cmd.Parameters.Clear();
        cmd.Parameters.AddWithValue("$c", character);
        cmd.Parameters.AddWithValue("$uid", uid);
        cmd.Parameters.AddWithValue("$gid", Coin);
        cmd.Parameters.AddWithValue("$qty", coins);
        cmd.Parameters.AddWithValue("$bag", Equipment.Bag);
        if (previous == 0)
        {
            cmd.Parameters.AddWithValue("$effects", effects);
            cmd.CommandText = @"INSERT OR IGNORE INTO CharacterItems(CharacterId,Uid,Gid,Position,Quantity,Effects)
                VALUES($c,$uid,$gid,$bag,$qty,$effects)";
        }
        else
        {
            cmd.Parameters.AddWithValue("$previous", previous);
            cmd.CommandText = @"UPDATE CharacterItems SET Quantity=Quantity+$qty
                WHERE CharacterId=$c AND Uid=$uid AND Gid=$gid AND Position=$bag AND Quantity=$previous";
        }
        if (cmd.ExecuteNonQuery() != 1) return false;
        tx.Commit();
        return true;
    }

    internal static bool Matches(string text, int coins) => coins > 0 &&
        text.Trim().Equals($".ivoire {coins}", StringComparison.OrdinalIgnoreCase);

    internal static async Task<bool> Confirm(GameSession session, string text)
    {
        if (!text.TrimStart().StartsWith(".ivoire ", StringComparison.OrdinalIgnoreCase)) return false;
        using var context = SessionContext.Push(session);
        var state = session.State;
        if (state.OpenDialogueNpcId != Champion || !Available(session, Champion, state.OpenDialogueMapId,
            state.OpenDialogueMessage) || !Matches(text, Balances().Sum(Coins)))
        {
            await session.SendAsync(InfoMessages.Notice("Parle au Champion des dragons en [-2,0] et confirme le montant proposé dans son dialogue ouvert."));
            return true;
        }
        await Redeem(session);
        await Handlers.NpcHandler.CloseAsync(session);
        return true;
    }

    private static async Task Redeem(GameSession session)
    {
        long[] balances = Balances();
        int coins = balances.Sum(Coins);
        if (coins <= 0 || !DatabaseManager.TryGetItemTemplateEffects(Coin, out var effects)) return;
        var existing = Equipment.StackFor(session, Coin, effects);
        long uid = existing?.Uid ?? DatabaseManager.NextItemUid();
        using (var db = new SqliteConnection(DatabaseManager.WorldConnectionString))
        {
            db.Open();
            if (!Pay(db, session.CharacterId, balances, uid, existing?.Quantity ?? 0, effects)) return;
        }
        for (int i = 0; i < balances.Length; i++)
            if (Coins(balances[i]) > 0)
                session.State.AchievementTallies[("Iv", i + 1)] = balances[i] - Coins(balances[i]) / 2 * IvoryColumns.Threshold;
        await Equipment.ShowIvoryCoins(session, existing, uid, coins, effects);
        await session.SendAsync(InfoMessages.Notice($"Champion des dragons • {coins} pièces draconiques reçues."));
    }
}
