using System;
using System.Linq;
using System.Net.Sockets;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// A mutation given and taken away: the item in the mutation slot and everything it changes on
    /// the client -- the spells, the bar, the look, the sheet (<see cref="Mutations"/>).
    /// </summary>
    /// <remarks>
    /// Both sequences are the orbalantir's, measured in «orbalantir de meriana-teleport a todas las
    /// peleas epicas». Given, right after the map change: iua into the slot, hms, itg, lqn 21
    /// «Has conseguido» with 1 and the item, iun, kmb and kub. Taken away: hod { f1 17 }, hms and
    /// itg already the character's own, ium, kmb, kub, iun and lqn 22 «Has perdido» with 1 and the
    /// item.
    /// </remarks>
    public static class MutationHandler
    {
        /// <summary>Applies cave mutations on arrival and removes quest mutations outside their maps.</summary>
        internal static async Task UpdateMapMutationAsync(GameSession session)
        {
            using var context = SessionContext.Push(session);
            int current = Equipment.InSlot(Mutations.Slot)?.Template ?? 0;
            int expected = session.MapId switch
            {
                64227328 when CanEnterIncarnationCave(608) => 11897,
                64228352 when CanEnterIncarnationCave(609) => 11898,
                _ => 0,
            };
            if (expected != 0 && current != expected)
                await GiveAsync(session.Stream, expected);
            else if (expected == 0 && (current is 11897 or 11898
                     || (current == 17811 && session.MapId is not (149946372 or 149947396 or 149948420))
                     || (current == 11404 && session.MapId is not (59244544 or 59245568))))
                await EndAsync(session);
        }

        private static bool CanEnterIncarnationCave(int quest)
            => Quests.Log is { } log && (log.Active(quest) || log.Finished(quest));

        /// <summary>
        /// Mutates the character in session with the mutation item <paramref name="template"/>:
        /// whatever mutation he had goes, the new one comes. False when the item makes no mutation
        /// or he is fighting.
        /// </summary>
        public static async Task<bool> GiveAsync(NetworkStream stream, int template)
        {
            var me = SessionContext.State;
            if (me.IsInFight || me.FightId != 0) return false;
            if (!DatabaseManager.TryGetItemTemplateEffects(template, out string json)
                || Mutations.Of(Equipment.ParseEffects(json)) == null)
            {
                Console.WriteLine($"[Mutations] Item {template} makes no mutation.");
                return false;
            }

            // One at a time: the old one goes quietly, the new one's messages say everything.
            foreach (var old in Equipment.All.Where(i => i.Position == Mutations.Slot).ToList())
                await AlterationHandler.RemoveSlotItemAsync(SessionContext.Current, old);

            var placed = await BonusItemHandler.PlaceAsync(stream, template, new[] { Mutations.Slot });
            if (placed == null) return false;
            var mutation = Mutations.Current();

            await SpellHandler.SendSpellsAndBarAsync(SessionContext.Current);
            await WriteAsync(stream, ConnectionProtocol.Push(Op.Lqn,
                ConnectionProtocol.BuildSystemMessage(InfoMessages.ItemGained, "1", template.ToString())));
            await ItemUseHandler.WeighAsync(stream);
            await LookChangedAsync(SessionContext.Current);
            await CharacteristicsMessages.Live.SendAsync(SessionContext.Current);

            Console.WriteLine($"[Mutations] {me.CharacterName} mutates into monster {mutation?.Monster} " +
                              $"(grade {mutation?.Grade}) with item {template}.");
            return true;
        }

        /// <summary>The character in session's mutation taken away. False when he has none.</summary>
        public static async Task<bool> EndAsync(GameSession session)
        {
            using var context = SessionContext.Push(session);
            var item = Equipment.InSlot(Mutations.Slot);
            if (item == null) return false;
            if (!AlterationHandler.TakeSlotItem(session, item)) return false;
            Mutations.Current();

            await session.SendAsync(new AlignmentRankUpdateEvent(Mutations.EndedMark));
            await SpellHandler.SendSpellsAndBarAsync(session);
            await session.SendAsync(InventoryMessages.StackRemaining(item.Uid, 0));
            await LookChangedAsync(session);
            await CharacteristicsMessages.Live.SendAsync(session);
            await InventoryMessages.WeighAsync(session);
            await session.SendAsync(new TextInformationEvent(TextInformationType.TextInformationMessage,
                InfoMessages.ItemLost, ["1", item.Template.ToString()]));

            Console.WriteLine($"[Mutations] {session.State.CharacterName} is himself again (item {item.Template}).");
            return true;
        }

        /// <summary>The character's look as it is now (kmb), to him and to whoever is on his map.</summary>
        internal static async Task LookChangedAsync(GameSession session)
        {
            var character = DatabaseManager.GetCharacterById(session.CharacterId);
            if (character == null) return;
            var look = new ContextRefreshEntityLookEvent(CharacterLookBuilder.SemanticMapLook(character), session.CharacterId);
            await session.SendAsync(look);
            await SessionRegistry.BroadcastToMapAsync(session.MapId, look, session.Id);
        }

        private static Task WriteAsync(NetworkStream stream, byte[] frame)
            => Jondo.Protocol.NetworkMessage.WriteFrameAsync(stream, frame);
    }
}
