using System;
using System.Threading.Tasks;
using Jondo.Unity.Server.Network;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// Every window a character can have open -- a conversation, a shop, a workshop, a marketplace, a
    /// chest, a trade... -- and the close each one waits for.
    /// </summary>
    /// <remarks>
    /// The client never shuts one of them by itself: it waits for the server's close, and only the one
    /// of its own kind. A window forgotten here on a map change stayed up there, and as long as the
    /// client believes it is talking no door, workshop or NPC of any map answers a click.
    /// </remarks>
    internal static class OpenWindows
    {
        /// <summary>In the order the close button takes them, when more than one is open.</summary>
        private static readonly Func<GameSession, Task<bool>>[] Closes =
        {
            session => When(session.State.TravelWindow != null, () => ZaapTravelHandler.CloseAsync(session)),
            ReadingItemHandler.CloseAsync,
            TaxCollectorHandler.CloseExchangeAsync,
            PrismHandler.CloseCrystalWindowAsync,
            _ => CommissionHandler.CloseAsync(),
            _ => TradeHandler.CloseAsync(),
            NpcBarterHandler.CloseAsync,
            session => When(session.State.Marketplace != null, () => MarketplaceHandler.CloseAsync(session)),
            session => When(session.State.Workshop != null, () => WorkshopHandler.CloseAsync(session)),
            session => When(BankHandler.IsOpenFor(session), () => BankHandler.CloseAsync(session)),
            HouseHandler.CloseDialogAsync,
            EstateAgencyHandler.CloseAsync,
            StorageHandler.CloseAsync,
            session => When(session.State.IsChestOpen, () => ChestHandler.CloseAsync(session)),
            session => When(session.State.OpenNpcShopId != 0, () => NpcHandler.CloseShopAsync(session)),
            session => When(session.State.OpenDialogueNpcId != 0, () =>
            {
                // A dimension portal's conversation is noted as an actor's too: one window, one close.
                session.State.OpenActorDialogue = 0;
                return NpcHandler.CloseAsync(session);
            }),
            TaxCollectorHandler.CloseTalkAsync,
        };

        /// <summary>The close button (kla): the window in front. False when none is open.</summary>
        internal static async Task<bool> CloseFrontAsync(GameSession session)
        {
            using var actor = SessionContext.Push(session);
            foreach (var close in Closes)
                if (await close(session)) return true;
            return false;
        }

        /// <summary>
        /// The character leaves his map: all that is open is closed, there and here. Every way of changing
        /// map calls it before the map changes, since setting it (<see cref="SessionState.MapId"/>) forgets
        /// most windows.
        /// </summary>
        internal static async Task CloseAllAsync(GameSession session)
        {
            using var actor = SessionContext.Push(session);
            var owed = session.State.ClosesOwed.ToArray();
            session.State.ClosesOwed.Clear();
            session.State.WindowsLeftBehind = false;
            foreach (var close in owed) await session.SendAsync(close);
            foreach (var close in Closes) await close(session);
        }

        /// <summary>
        /// The new map is asked for: the last chance for what a way out did not close. What has been
        /// opened since, for this map, stays.
        /// </summary>
        internal static Task CloseLeftBehindAsync(GameSession session)
            => session.State.WindowsLeftBehind ? CloseAllAsync(session) : Task.CompletedTask;

        /// <summary>
        /// The map changed with windows still open: the ones the state is about to forget are written down
        /// as owed, and the rest are marked as the old map's. <see cref="CloseAllAsync"/> settles both.
        /// </summary>
        internal static void LeftBehind(SessionState state)
        {
            void Owe(bool open, Game.GameEvent close) { if (open) state.ClosesOwed.Add(close); }
            var exchange = new Game.ExchangeLeaveEvent(false, Game.DialogType.DialogExchange);

            Owe(state.TravelWindow != null, new Game.DialogLeaveEvent(Game.DialogType.DialogTeleporter));
            Owe(state.HouseDialog is { Answered: false }, new Game.DialogLeaveEvent(HouseHandler.TypeOf(state.HouseDialog)));
            Owe(state.Storage != null || state.BankMapId != 0 || state.IsChestOpen || state.Marketplace != null, exchange);
            Owe(state.NoticeOffer.HasValue, new Game.DialogLeaveEvent(Game.DialogType.DialogDialog));
            Owe(state.DocumentOpen && !state.NoticeOffer.HasValue, new Game.DialogLeaveEvent(Game.DialogType.DialogBook));

            state.WindowsLeftBehind |= state.ClosesOwed.Count > 0 || state.OpenDialogueNpcId != 0 || state.OpenActorDialogue != 0
                || state.OpenNpcShopId != 0 || state.Workshop != null || state.Barter != null || state.Trade != null
                || state.Commission != null || state.EstateFilter != null || state.OpenPrismCrystals != 0
                || !string.IsNullOrEmpty(state.TaxCollectorExchange);
        }

        private static async Task<bool> When(bool open, Func<Task> close)
        {
            if (open) await close();
            return open;
        }
    }
}
