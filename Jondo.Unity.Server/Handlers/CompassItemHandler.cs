using System;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// The compasses of the bag: effect 1162, «Posiciona la brújula» (the client's ActionId
    /// ChangeCompassByRef), whose second number is a map reference of the client's data. Used, the
    /// compass points there: a flag on the world map at that map's coordinates, and the item stays.
    /// Meriana's compass of «Volver a ver a Dark Vlad, y seguir sin morirse» (14978, reference 186)
    /// points at Bowis' shop in [5,1] (Dofus pour les noobs: «La boussole vous indique alors de vous
    /// rendre en [5,1]»), and 25 other quest items do the same.
    /// </summary>
    /// <remarks>
    /// The flag is the client's lsd { f2: compass type, f4: { f1: x, f2: y } }: its handler (ees,
    /// on lsd) names the flag «flag_srv» and the type, and for type 0, the plain compass, labels it
    /// with the coordinates and pins it on the world map the current subarea belongs to. Type 4 is a
    /// quest's; 1 to 3 are the spouse, the party member and the hunted player, whose other fields
    /// carry who they are.
    /// </remarks>
    public static class CompassItemHandler
    {
        /// <summary>«Posiciona la brújula»: ChangeCompassByRef.</summary>
        public const int CompassByReferenceEffect = 1162;

        /// <summary>The plain compass, lrw's first value.</summary>
        public const int PlainCompass = 0;
        public const int ArchmonsterFairy = 32183;
        private const int FairyUseMilliseconds = 3000;

        /// <summary>A compass used: its flag on the world map. False when the item is no compass.</summary>
        public static async Task<bool> TryUseAsync(GameSession session, Equipment.Item item)
        {
            if (item.Template == ArchmonsterFairy)
            {
                if (!session.IsInWorld || session.State.IsInFight || session.State.FightId != 0
                    || session.State.PendingMovementMapId != 0
                    || session.ArchmonsterFairyUse is { IsCompleted: false })
                {
                    await session.SendAsync(new Game.TextInformationEvent(Game.TextInformationType.TextInformationError,
                        InfoMessages.RequirementsNotMet, []));
                    Program.LogDebug("[Items] Cannot start archmonster fairy use while the character is unavailable or already using one.");
                    return true;
                }
                if (!await ItemUseHandler.CriterionHoldsAsync(session, item)) return true;
                long character = session.CharacterId;
                long presence = session.State.PlatePresenceRevision;
                var audience = session.Map;
                await SessionRegistry.SendToAsync(audience.Recipients(fightId: 0), ConnectionProtocol.Push("hpp",
                    TravelProtocol.BuildDelayedUse(item.Template,
                        DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + FairyUseMilliseconds, character)));
                session.ArchmonsterFairyUse = FinishFairyUseAsync(session, audience, item.Uid, character, presence);
                return true;
            }

            var effects = DatabaseManager.GetItemEffectsData(
                DatabaseManager.GetItemTemplatePossibleEffects(item.Template));
            var compass = effects.FirstOrDefault(e => e.EffectId == CompassByReferenceEffect);
            if (compass == null) return false;
            if (!await ItemUseHandler.CriterionHoldsAsync(session, item)) return true;

            // A flower of another part of the day has had its time: it is swapped for the one of
            // the hour, and that one points.
            if (HourItems.CurrentFor(item.Template, Almanax.Clock()) is int current && current != item.Template)
            {
                if (!await Equipment.TakeAsync(session.Stream!, item.Template, 1)) return true;
                if (!await Equipment.GiveAsync(session.Stream!, current, 1))
                {
                    Program.LogDebug($"[Items] Compass {item.Template}: could not hand over {current}.");
                    return true;
                }
                Program.LogDebug($"[Items] Compass {item.Template} has had its hours: now {current}.");
                compass = DatabaseManager.GetItemEffectsData(DatabaseManager.GetItemTemplatePossibleEffects(current))
                    .FirstOrDefault(e => e.EffectId == CompassByReferenceEffect);
                if (compass == null) return true;
            }

            int reference = compass.DiceSide != 0 ? compass.DiceSide : compass.Value;
            if (!TravelData.TryMapReference(reference, out long mapId, out _)
                || MapManager.GetMapInfo(mapId) is not { } map)
            {
                Program.LogDebug($"[Items] Compass {item.Template}: map reference {reference} unknown.");
                return true;
            }

            await Jondo.Protocol.NetworkMessage.WriteFrameAsync(session.Stream!,
                ConnectionProtocol.Push("lsd", BuildCompass(PlainCompass, map.PosX, map.PosY)));
            Program.LogDebug($"[Items] Compass {item.Template} points at [{map.PosX},{map.PosY}] (map {mapId}).");
            return true;
        }

        private static async Task FinishFairyUseAsync(GameSession session, GameMapAudience audience,
            long uid, long character, long presence)
        {
            try
            {
                await Task.Delay(FairyUseMilliseconds);
                using var context = SessionContext.Push(session);
                using var turn = await session.EnterTurnAsync();
                await SessionRegistry.SendToAsync(audience.Recipients(fightId: 0),
                    ConnectionProtocol.Push("hpq", TravelProtocol.BuildDelayFinished(character)));

                // The revision also detects leaving and returning before the timer expires.
                if (!session.IsInWorld || session.CharacterId != character
                    || session.State.PlatePresenceRevision != presence
                    || session.State.IsInFight || session.State.FightId != 0
                    || !SessionRegistry.TryGet(session.Id, out var connected) || connected != session
                    || Equipment.ByUid(uid) is not { Template: ArchmonsterFairy, Quantity: > 0 } item)
                {
                    Program.LogDebug($"[Items] Archmonster fairy use by {character} was interrupted.");
                    return;
                }
                if (!await ItemUseHandler.CriterionHoldsAsync(session, item)) return;
                var target = MobSpawnManager.NearestArchmonster(session);
                if (!await ItemUseHandler.SpendOneAsync(session, uid)) return;
                if (target == null)
                    await session.SendAsync(new Game.TextInformationEvent(Game.TextInformationType.TextInformationMessage,
                        InfoMessages.NoMonsterDetected, []));
                else
                {
                    await session.SendAsync(ConnectionProtocol.Push("lsd", BuildCompass(PlainCompass, target.PosX, target.PosY)));
                    await session.SendAsync(new Game.TextInformationEvent(Game.TextInformationType.TextInformationMessage,
                        InfoMessages.MonsterDetected, [target.MapId.ToString(System.Globalization.CultureInfo.InvariantCulture)]));
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Items] Archmonster fairy use by {character} failed: {ex}");
            }
        }

        /// <summary>The compass flag (lsd): its type and the world coordinates it points at.</summary>
        public static byte[] BuildCompass(int type, int x, int y)
            => Pb.New()
                .VarIfNotZero(2, type)
                .Msg(4, Pb.New().Var(1, x).Var(2, y))
                .Build();
    }
}
