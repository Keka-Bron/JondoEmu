using System;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Microsoft.Data.Sqlite;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Handlers;

internal static class Church
{
    internal const long Map = 99094023;
    internal const int Priest = 163;
    // The two marks on the carpet beside the priest (cell 330 in content/npcs/official.json).
    internal static bool AtAltar(int first, int second) => (first, second) is (329, 358) or (358, 329);
    private const int Ring = 1501;
    private sealed record Offer(long Character, long Partner, DateTime Until, bool Accepted);
    private static readonly ConditionalWeakTable<GameSession, Offer> Offers = new();
    private static readonly object Gate = new();

    internal static GameSession? Cancel(GameSession session)
    {
        lock (Gate)
        {
            if (!Offers.TryGetValue(session, out var own)) return null;
            Offers.Remove(session);
            if (session.State.OpenDialogueMessage != 7582) return null;
            var other = SessionRegistry.FindByCharacter(own.Partner);
            if (other == null || !Offers.TryGetValue(other, out var theirs)
                || theirs.Partner != own.Character || theirs.Character != own.Partner
                || other.State.OpenDialogueNpcId != Priest || other.State.OpenDialogueMessage != 7582)
                return null;
            Offers.Remove(other);
            return other;
        }
    }

    private static bool Present(GameSession s) =>
        s.IsInWorld && s.MapId == Map && SessionRegistry.StandsOnTheMap(s)
        && s.State.PendingMovementCellId < 0 && s.State.CellId is 329 or 358;

    private static bool Ready(GameSession s) => Present(s) &&
        s.State.GetInventoryCopy().Any(item => item.ItemId == Ring && item.Quantity > 0 && item.Position is 2 or 4);

    private static Task Ask(GameSession session, int question, params long[] replies)
    {
        session.State.OpenDialogueMessage = question;
        return NpcHandler.SendQuestionAsync(session, question, replies);
    }

    internal static async Task OpenAsync(GameSession session, Npcs.Spawn npc)
    {
        if (Cancel(session) is { } waiting) await NpcHandler.CloseAsync(waiting);
        var state = session.State;
        if (state.MapId != Map || !SessionRegistry.StandsOnTheMap(session)) return;
        state.OpenDialogueNpcId = Priest;
        state.OpenDialogueMapId = Map;
        await session.SendAsync(new Game.NpcDialogCreationEvent(Map, checked((int)npc.ContextualId)));
        await Ask(session, 613, 559, Marriages.SpouseOf(session.CharacterId) == 0 ? 518 : 2582, 560, 11039);
    }

    private static Task Notice(GameSession s, string fr, string en, string es, string pt, string ru) =>
        s.SendAsync(InfoMessages.Notice(s.State.Language switch { "fr" => fr, "es" => es, "pt" => pt, "ru" => ru, _ => en }));

    internal static async Task ReplyAsync(GameSession session, long reply)
    {
        var state = session.State;
        if (state.MapId != Map || state.OpenDialogueMapId != Map || !SessionRegistry.StandsOnTheMap(session)
            || !state.LastNpcReplies.Contains(reply) || state.LastNpcQuestion != state.OpenDialogueMessage)
        {
            await NpcHandler.CloseAsync(session);
            return;
        }
        state.LastNpcReplies = Array.Empty<long>();
        switch (reply)
        {
            case 559: await Ask(session, 657); return;
            case 560: await Ask(session, 658); return;
            case 11039: await Ask(session, 10213); return;
            case 518: await ProposeAsync(session); return;
            case 7580: await AcceptAsync(session); return;
            case 2582:
                var partner = Marriages.SpouseOf(session.CharacterId);
                if (partner == 0) break;
                lock (Gate) Offers.AddOrUpdate(session, new(session.CharacterId, partner, DateTime.UtcNow.AddMinutes(2), false));
                await Ask(session, 2950, 2583, 2584, 2585, 2586, 2587, 2588, 2589, 2590);
                return;
            case >= 2583 and <= 2590: await Ask(session, 2951, 2591, 2592); return;
            case 2591: await DivorceAsync(session); return;
        }
        await NpcHandler.CloseAsync(session);
    }

    private static async Task ProposeAsync(GameSession session)
    {
        var candidates = SessionRegistry.OnMap(Map).Where(other => other.CharacterId != session.CharacterId
            && Ready(other) && AtAltar(session.State.CellId, other.State.CellId)
            && Marriages.SpouseOf(other.CharacterId) == 0).Take(2).ToArray();
        if (!Ready(session) || candidates.Length != 1 || Marriages.SpouseOf(session.CharacterId) != 0)
        {
            await Notice(session, "Placez-vous à deux devant le prêtre, chacun avec son alliance équipée.",
                "Stand together in front of the priest with both rings equipped.",
                "Colocaos juntos delante del sacerdote con los anillos equipados.",
                "Fiquem juntos diante do sacerdote com os dois anéis equipados.",
                "Встаньте вдвоем перед священником, надев каждый свое обручальное кольцо.");
            await NpcHandler.CloseAsync(session);
            return;
        }
        var other = candidates[0];
        lock (Gate) Offers.AddOrUpdate(session, new(session.CharacterId, other.CharacterId, DateTime.UtcNow.AddMinutes(2), false));
        var name = other.State.CharacterName;
        await Notice(session, $"Mariage avec {name}", $"Marriage to {name}", $"Matrimonio con {name}", $"Casamento com {name}", $"Свадьба: {name}");
        await Ask(session, 7582, 7580, 7581);
    }

    private static bool Current(GameSession s, out Offer offer)
        => Offers.TryGetValue(s, out offer!) && offer.Character == s.CharacterId && DateTime.UtcNow < offer.Until;

    private static GameSession? Accept(GameSession session, out bool married)
    {
        married = false;
        lock (Gate)
        {
            if (!Current(session, out var own) || !Ready(session)) return null;
            var other = SessionRegistry.FindByCharacter(own.Partner);
            if (other == null || !Ready(other) || !AtAltar(session.State.CellId, other.State.CellId))
                return null;
            if (!Current(other, out var theirs) || !theirs.Accepted || theirs.Partner != session.CharacterId
                || other.State.OpenDialogueNpcId != Priest || other.State.OpenDialogueMessage != 7582)
            {
                Offers.AddOrUpdate(session, own with { Accepted = true });
                return other;
            }
            using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
            db.Open();
            married = Marriages.Marry(db, session.CharacterId, other.CharacterId);
            Offers.Remove(session);
            Offers.Remove(other);
            return married ? other : null;
        }
    }

    private static async Task AcceptAsync(GameSession session)
    {
        var other = Accept(session, out bool married);
        if (other == null)
        {
            await NpcHandler.CloseAsync(session);
            return;
        }
        if (!married)
        {
            await Ask(session, 7582, 7581);
            await Notice(session, "Attendez la réponse de votre partenaire. Fermez la fenêtre pour annuler.",
                "Waiting for your partner. Close the window to cancel.",
                "Espera a tu pareja. Cierra la ventana para cancelar.",
                "Espere a resposta do seu par. Feche a janela para cancelar.",
                "Дождитесь ответа. Чтобы отменить, закройте окно.");
            var name = session.State.CharacterName;
            await Notice(other, $"{name} souhaite vous épouser. Parlez au prêtre pour répondre.",
                $"{name} wants to marry you. Speak to the priest to answer.",
                $"{name} quiere casarse contigo. Habla con el sacerdote para responder.",
                $"{name} quer se casar com você. Fale com o sacerdote para responder.",
                $"{name} хочет вступить с вами в брак. Поговорите со священником, чтобы ответить.");
            return;
        }
        await Task.WhenAll(AnnounceAsync(session), AnnounceAsync(other));
    }

    private static async Task AnnounceAsync(GameSession session)
    {
        await NpcHandler.CloseAsync(session);
        await session.SendAsync(new Game.SpouseStatusEvent(true));
        await SpouseMessages.SendAsync(session);
        await Notice(session, "Vous êtes mariés !", "You are married!", "¡Os habéis casado!", "Vocês se casaram!", "Вы вступили в брак!");
    }

    private static async Task DivorceAsync(GameSession session)
    {
        long partner = 0;
        lock (Gate)
        {
            if (Current(session, out var offer) && !offer.Accepted)
            {
                Offers.Remove(session);
                using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
                db.Open();
                if (Marriages.Divorce(db, session.CharacterId, offer.Partner, session.State.Kamas))
                {
                    partner = offer.Partner;
                    session.State.Kamas -= Marriages.DivorceFee;
                }
            }
        }
        if (partner == 0)
        {
            if (session.State.Kamas < Marriages.DivorceFee)
                await Notice(session, "Le divorce coûte 50 000 kamas.", "Divorce costs 50,000 kamas.", "El divorcio cuesta 50 000 kamas.",
                    "O divórcio custa 50.000 kamas.",
                    "Развод стоит 50 000 кам.");
            await NpcHandler.CloseAsync(session);
            return;
        }
        await session.SendAsync(new Game.KamasUpdateEvent(session.State.Kamas));
        await SpouseMessages.ClearAsync(session);
        await session.SendAsync(new Game.SpouseStatusEvent(false));
        await Ask(session, 2959);
        if (SessionRegistry.FindByCharacter(partner) is { } other)
        {
            await SpouseMessages.ClearAsync(other);
            await other.SendAsync(new Game.SpouseStatusEvent(false));
        }
    }
}
