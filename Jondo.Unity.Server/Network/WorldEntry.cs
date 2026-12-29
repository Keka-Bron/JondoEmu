using System;
using System.Threading.Tasks;

namespace Jondo.Unity.Server.Network
{
    /// <summary>
    /// Entry initialization combining directly constructed semantic messages,
    /// server-state snapshots and feature hooks.
    /// GameEntryService sends the initial state after selection; map
    /// initialization follows the client's sequence confirmation, with a first-ping fallback.
    /// Initial state and its HAAPI/gift continuation are constructed directly in the same operation.
    /// </summary>
    public static class WorldEntry
    {
        /// <summary>
        /// Initial state after selection: semantic sends, live feature hooks, then
        /// session-owned HAAPI identity and account gifts, without a client wait.
        /// </summary>
        public static async Task<int> SendInitialStateAsync(GameSession session, DbCharacter character)
        {
            using var context = SessionContext.Push(session);
            if (session.Stream == null) throw new InvalidOperationException("World entry requires a connected game session.");
            var initial = new GameEntryInitialMessages(
                Managers.HavenBagStore.RoomsOf(character.Id), Managers.Merkasako.InMenuOrder(Managers.HavenBagAccess.ThemesFor(session.AccountId), session.State.Language),
                session.State, new ProfessionMessages(Handlers.ArtisanHandler.Jobs(), Managers.SkillManager.ForJob),
                Managers.Alignments.Rank(), Managers.ExperienceLimit.Of(character.Id),
                () => AlterationMessages.FromCatalogue.Snapshot(Managers.Alterations.Of(character.Id), DateTime.UtcNow),
                () => ArenaPlayerInformationService.Live.Snapshot(character.Id, character.Level),
                () => GuildRankService.Live.Initial(character.Id),
                () => CharacterSelectionMessages.Selected(session, character),
                () => InventoryMessages.FromCatalogue.Snapshot(session.State),
                () => EntryEnvironmentMessages.Live.Zaaps(character.Id), EntryEnvironmentMessages.Live.Calendar,
                () => EntryInformationMessages.PreviousConnection(session.State.PreviousVisit), AfterSelectionMessages.Live,
                InitialPresentationMessages.Live(character, owner: session),
                hasSpouse: Managers.Marriages.SpouseOf(character.Id) != 0);
            int sent = await initial.SendAsync(session);

            // The jobs this character keeps in the public artisans' list, so that the window's
            // box says so after a relog and the next toggle takes them off rather than on.
            await ProfessionMessages.SendSubscriptionsAsync(session);

            // The initial state's ranks precede guild membership, header and member list so custom
            // member rank ids are available when the client receives its own guild.
            await Handlers.GuildHandler.SendMembershipAtEntryAsync(session);

            // The alliance, if he has one: its ranks and belonging (mbz).
            await Handlers.AllianceHandler.OnWorldEntryAsync(session);

            // His mutual friends who asked to be warned hear he is in.
            await Handlers.FriendsHandler.OnWorldEntryAsync(session);

            // The world's prisms, for the world map (ife): everybody gets them, alliance or not.
            await Handlers.PrismHandler.OnWorldEntryAsync(session);

            // What happened to his tax collectors while he was away (hkx).
            await Handlers.TaxCollectorHandler.OnWorldEntryAsync(session);

            // Inside a dream: restore it, or leave it when there is none to go back to.
            await Handlers.DreamHandler.OnWorldEntryAsync(session);

            // The treasure hunts under way (hhf), as they stand.
            await Handlers.TreasureHuntHandler.OnWorldEntryAsync(session);

            // Inside a house: which one, when the way in was not kept.
            Handlers.HouseHandler.OnWorldEntry(SessionContext.Current.AccountId);

            // The guild's houses, for the guild window's «Casas» tab (jjs).
            await Handlers.HouseHandler.SendGuildHousesAsync(session);

            var sales = Handlers.MarketplaceHandler.SalesHistoryAtEntry(character.Id, session.AccountId);
            if (sales != null) await session.SendAsync(sales);

            await session.SendAsync(CharacteristicsMessages.Live.Snapshot(session));
            sent++;
            Console.WriteLine($"[World] Characteristics sent for {character.Name}: level " +
                              $"{session.State.CharacterLevel}, {session.State.Kamas} kamas.");

            // Keep the continuation after the live hooks and characteristics, without
            // waiting for lqc. That later confirmation triggers map initialization.
            int tail = await GameEntryContinuationMessages.Live.SendAsync(session);
            Console.WriteLine($"[World] Initial state and continuation sent: {sent + tail} directly constructed messages for " +
                              $"{character.Name}.");
            return sent + tail;
        }

        /// <summary>Sends map-entry state, then fresh characteristics, and the known zaaps only when this map taught one.</summary>
        /// <param name="fightToRejoin">
        /// Set when the character is going straight back into a fight. The opening uses
        /// the fight context and arena, followed by the reconnection notice and actors.
        /// </param>
        public static async Task<int> SendMapEntryStateAsync(GameSession session, DbCharacter character, long mapId,
                                                    Jondo.Unity.World.Fights.FightInstance? fightToRejoin = null)
        {
            using var context = SessionContext.Push(session);
            _ = session.Stream ?? throw new InvalidOperationException("Map entry requires a connected game session.");
            int sent = await GameEntryMapMessages.Live.SendAsync(session,
                MapEntryOpeningMessages.Live, fightToRejoin == null
                    ? Jondo.Unity.Protocol.Game.GameContext.RolePlay : Jondo.Unity.Protocol.Game.GameContext.Fight,
                mapId, fightToRejoin == null ? null : SendReconnectionAsync);

            // Snapshot after the map sequence commits the roleplay regeneration timestamp. The
            // official entry sends this second characteristics sheet too, after the map's time.
            await session.SendAsync(CharacteristicsMessages.Live.Snapshot(session));
            sent++;
            // The known zaaps already went in the initial state; every captured entry, fight
            // reconnections included, sends that list once. Here it goes again only when
            // arriving on this map memorised its zaap.
            if (fightToRejoin == null)
                await EntryEnvironmentMessages.SendDiscoveredAsync(session, mapId);

            Task<int> SendReconnectionAsync()
                => EntryInformationMessages.SendFightReconnectionAsync(session, character.Name);

            Console.WriteLine($"[World] Block 3 sent: {sent} messages, map {mapId}, characteristics resent.");
            return sent;
        }
    }
}
