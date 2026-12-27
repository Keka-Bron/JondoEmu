using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Jondo.Unity.Server.Network;
using Microsoft.Data.Sqlite;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Managers;

// The ten archived achievements are missing from the 3.6 achievement UI.
// Store their IDs in a separate counter namespace and announce each award.
internal static class OsatopiaTrack
{
    internal sealed record Step(int Badge, int Score, int Item, int Special, int Kroma,
        int Proof, int Opponent, int[] Areas);
    private static Step[] steps = [];
    private static readonly Dictionary<int, int> opponents = new();

    internal static void Load(JsonElement rows)
    {
        var list = rows.Deserialize<Step[]>(new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        if (list == null || !list.Select(s => s.Score).SequenceEqual(new[] { 40, 190, 610, 1170, 1850 }))
            throw new JsonException("Invalid Tempoton track");
        int[] normal = [28727, 28761, 28787, 28809, 28842];
        int[] badges = [2906, 2914, 2928, 2942, 2956];
        for (int i = 0; i < list.Length; i++)
        {
            var step = list[i];
            if (step.Badge != badges[i] || step.Item != normal[i] || step.Kroma != normal[i] + 150 ||
                step.Proof != 29356 + i || step.Opponent != 7718 - i || step.Special != 7777 + i ||
                step.Areas is not { Length: > 0 })
                throw new JsonException("Invalid Tempoton reward");
            foreach (var area in step.Areas) opponents.Add(area, step.Opponent);
        }
        steps = list;
    }

    internal static int Opponent(int area) => opponents.GetValueOrDefault(area);

    internal static bool Pay(SqliteConnection db, long character, Step step, bool kroma, long uid, string effects)
    {
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.Parameters.AddWithValue("$c", character);
        cmd.Parameters.AddWithValue("$badge", step.Badge);
        cmd.Parameters.AddWithValue("$key", kroma ? step.Special : step.Badge);
        cmd.Parameters.AddWithValue("$bag", Equipment.Bag);
        cmd.Parameters.AddWithValue("$need", kroma ? step.Proof : 20763);
        cmd.Parameters.AddWithValue("$count", kroma ? 1 : step.Score);
        cmd.CommandText = "INSERT INTO CharacterAchievementCounters(CharacterId,Kind,Key,Count) " +
            "SELECT $c,'Ot',$key,1 WHERE (SELECT SUM(Quantity) FROM CharacterItems " +
            "WHERE CharacterId=$c AND Gid=$need AND Position=$bag)>=$count " +
            (kroma ? "AND EXISTS (SELECT 1 FROM CharacterAchievementCounters WHERE CharacterId=$c AND Kind='Ot' AND Key=$badge AND Count=1) " : "") +
            "ON CONFLICT(CharacterId,Kind,Key) DO NOTHING";
        if (cmd.ExecuteNonQuery() != 1) return false;
        cmd.Parameters.AddWithValue("$uid", uid);
        cmd.Parameters.AddWithValue("$gid", kroma ? step.Kroma : step.Item);
        cmd.Parameters.AddWithValue("$effects", effects);
        cmd.CommandText = "INSERT INTO CharacterItems(CharacterId,Uid,Gid,Position,Quantity,Effects) VALUES($c,$uid,$gid,$bag,1,$effects)";
        if (cmd.ExecuteNonQuery() != 1) return false;
        tx.Commit();
        return true;
    }

    internal static async Task CheckAsync(GameSession session)
    {
        if (!OsatopiaSeason.Enabled || steps.Length == 0 || session.CharacterId <= 0) return;
        int score = Equipment.HowMany(session, 20763);
        foreach (var step in steps)
        {
            if (Achievements.Tally("Ot", step.Badge) == 0 && score >= step.Score)
                await Grant(step, false);
            if (Achievements.Tally("Ot", step.Badge) != 0 && Achievements.Tally("Ot", step.Special) == 0 &&
                Equipment.HowMany(session, step.Proof) > 0)
                await Grant(step, true);
        }

        async Task Grant(Step step, bool kroma)
        {
            int gid = kroma ? step.Kroma : step.Item;
            if (!DatabaseManager.TryGetItemTemplateEffects(gid, out var effects)) return;
            long uid = DatabaseManager.NextItemUid();
            using (var db = new SqliteConnection(DatabaseManager.WorldConnectionString))
            {
                db.Open();
                if (!Pay(db, session.CharacterId, step, kroma, uid, effects)) return;
            }
            session.State.AchievementTallies[("Ot", kroma ? step.Special : step.Badge)] = 1;
            var item = Equipment.Add(session, uid, gid, 1, Equipment.Bag, effects);
            session.State.SetInventory(DatabaseManager.LoadInventory(session.CharacterId));
            session.State.ItemsArrived[gid] = DateTimeOffset.UtcNow;
            await session.SendAsync(new Game.ObjectAddedEvent(Game.ObjectOrigin.OriginUndefined,
                InventoryMessages.FromCatalogue.InventoryItem(item, session.State.Language)));
            await session.SendAsync(InfoMessages.ItemChange(InfoMessages.ItemGained, 1, gid));
        }
    }
}
