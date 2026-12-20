using System;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Handlers;

/// <summary>One offering buys a private encounter. All options on an altar share its timer.</summary>
internal static class OfferingHandler
{
    internal static async Task UseAsync(GameSession session, RegisteredInteractive altar, InteractiveAction action)
    {
        using var context = SessionContext.Push(session);
        var element = altar.Element;
        var row = InteractiveMessages.Of(altar.MapId, element.Id);
        if (row == null || session.MapId != altar.MapId || session.State.IsInFight ||
            !row.Offerings.TryGetValue(action.SkillNameId, out var markers) || markers.Length == 0) return;
        try
        {
            await session.SendAsync(InteractiveUseMessages.Started(session, element.Id, action.SkillId));
            if (!PlayerCriteria.Met(row.Criterion, session.MapId) ||
                Equipment.HowMany(session, row.TimerItem) != 0 ||
                row.Offerings.Values.SelectMany(items => items).Any(id => Equipment.HowMany(session, id) > 0) ||
                Equipment.HowMany(session, row.OfferingItem) == 0)
            {
                await session.SendAsync(new TextInformationEvent(TextInformationType.TextInformationError,
                    ItemCriteria.RefusalOf(row.Criterion), []));
                return;
            }

            var source = Equipment.All(session).FirstOrDefault(i => i.Template == row.OfferingItem &&
                i.Position == Equipment.Bag && i.Quantity > 0);
            if (source == null || !Exchange(session, source, row.TimerItem, markers[Random.Shared.Next(markers.Length)])) return;
            if (Equipment.ByUid(session, source.Uid) is { } rest)
                await session.SendAsync(new ObjectQuantityEvent(ObjectOrigin.OriginUndefined, new(checked((int)rest.Uid), rest.Quantity), []));
            else
                await session.SendAsync(new ObjectDeletedEvent(checked((int)source.Uid)));
            await session.SendAsync(InfoMessages.ItemChange(InfoMessages.ItemLost, 1, row.OfferingItem));
            await ItemUseHandler.WeighAsync(session.Stream);
            // «A spirit appears in the Ink Kingdom!» (1302), «... in the Paper Kingdom!» (1303).
            if (row.Message != 0)
                await session.SendAsync(new TextInformationEvent(TextInformationType.TextInformationMessage, row.Message, []));
        }
        finally
        {
            await InteractiveUseMessages.ReleaseAsync(session, element.Id, action.SkillId, element.Cell, altar.Type);
        }
    }

    // One transaction for the debit, the realm timer (effect 805) and the location.
    // The timer is checked again inside the write transaction, including duplicate clicks.
    private static bool Exchange(GameSession session, Equipment.Item source, int timer, int marker)
    {
        if (!Equipment.IsInvisible(timer) || !Equipment.IsInvisible(marker) || timer == marker ||
            ItemLifetimes.MinutesOf(timer) <= 0 ||
            !DatabaseManager.TryGetItemTemplateEffects(timer, out string timerEffects) ||
            !DatabaseManager.TryGetItemTemplateEffects(marker, out string markerEffects)) return false;
        long timerUid = DatabaseManager.NextItemUid(), markerUid = DatabaseManager.NextItemUid();
        long character = session.CharacterId;
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.Parameters.AddWithValue("$c", character);
        cmd.Parameters.AddWithValue("$uid", source.Uid);
        cmd.Parameters.AddWithValue("$gid", source.Template);
        cmd.Parameters.AddWithValue("$bag", Equipment.Bag);
        cmd.Parameters.AddWithValue("$qty", source.Quantity);
        cmd.Parameters.AddWithValue("$timer", timer);
        cmd.Parameters.AddWithValue("$marker", marker);
        cmd.CommandText = (source.Quantity == 1 ? "DELETE FROM CharacterItems " : "UPDATE CharacterItems SET Quantity=Quantity-1 ") +
            "WHERE CharacterId=$c AND Uid=$uid AND Gid=$gid AND Position=$bag AND Quantity=$qty " +
            "AND NOT EXISTS (SELECT 1 FROM CharacterItems WHERE CharacterId=$c AND Gid IN ($timer,$marker))";
        if (cmd.ExecuteNonQuery() != 1) return false;
        cmd.CommandText = "INSERT INTO CharacterItems (CharacterId,Uid,Gid,Position,Quantity,Effects) VALUES " +
            "($c,$tu,$timer,$bag,1,$te),($c,$mu,$marker,$bag,1,$me)";
        cmd.Parameters.AddWithValue("$tu", timerUid);
        cmd.Parameters.AddWithValue("$mu", markerUid);
        cmd.Parameters.AddWithValue("$te", timerEffects);
        cmd.Parameters.AddWithValue("$me", markerEffects);
        if (cmd.ExecuteNonQuery() != 2) return false;
        tx.Commit();

        Equipment.Remove(session, source.Uid, 1);
        Equipment.Add(session, timerUid, timer, 1, Equipment.Bag, timerEffects);
        Equipment.Add(session, markerUid, marker, 1, Equipment.Bag, markerEffects);
        session.State.SetInventory(DatabaseManager.LoadInventory(character));
        return true;
    }
}
