using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// The alterations window, kept current: what is listed on entering the world, set, lost, and
    /// counted down at the end of each fight, with the bonus slots' items beside them.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The real server's end of a fight, in the larva race and every class capture: jyg, jxo, the whole
    /// list (lzp) with the counts already brought down, each bonus slot item that changed (iuj), and for
    /// every alteration spent its lzo and «Has perdido la alteración» (info 1665); the kub comes after,
    /// without what was lost. A mutation spent at the end of its fight goes with an ium.
    /// </para>
    /// <para>
    /// The timed ones end on the clock: the heartbeat (kqo, every five seconds) looks, outside a fight,
    /// for the ones whose date has come.
    /// </para>
    /// </remarks>
    public static class AlterationHandler
    {
        private static readonly AlterationSnapshotService Snapshots = new(AlterationMessages.FromCatalogue, new SnapshotBackend());

        /// <summary>The list asked for on entering the world (lzh): every alteration (lzp).</summary>
        public static Task ListAsync(GameSession session) => Snapshots.ListAsync(session);

        /// <summary>An alteration set on whoever is in session: lzs. Null when the client does not know it.</summary>
        public static async Task<Alterations.Active?> GainAsync(NetworkStream stream, int alteration, long untilMs = 0)
        {
            var now = DateTime.UtcNow;
            var active = Alterations.Gain(SessionContext.State.CharacterId, alteration, now, untilMs);
            if (active == null)
            {
                Console.WriteLine($"[Alterations] Alteration {alteration} is not in the client's data.");
                return null;
            }
            await WriteAsync(stream, ConnectionProtocol.Push(Op.Lzs, AlterationProtocol.BuildSet(active, now)));
            return active;
        }

        /// <summary>
        /// An alteration set on a character by someone else's doing -- a raid fragment found in a fight
        /// --: stored, and told to the character if he is connected.
        /// </summary>
        public static async Task GainForAsync(long characterId, int alteration, long untilMs = 0)
        {
            var now = DateTime.UtcNow;
            var active = Alterations.Gain(characterId, alteration, now, untilMs);
            if (active == null) return;
            var session = SessionRegistry.FindByCharacter(characterId);
            if (session != null)
                await session.SendAsync(ConnectionProtocol.Push(Op.Lzs, AlterationProtocol.BuildSet(active, now)));
        }

        /// <summary>An alteration taken from whoever is in session: lzo and info 1665. False when he did not have it.</summary>
        public static async Task<bool> LoseAsync(NetworkStream stream, int alteration)
        {
            var gone = Alterations.Lose(SessionContext.State.CharacterId, alteration);
            if (gone == null) return false;
            await TellLostAsync(stream, gone, DateTime.UtcNow);
            return true;
        }

        /// <summary>Consume the traveller's access alteration before opening its grate.</summary>
        public static async Task<bool> LoseAsync(GameSession session, int alteration)
        {
            var gone = Alterations.Lose(session.CharacterId, alteration);
            if (gone == null) return false;
            await session.SendAsync(new Jondo.Unity.Protocol.Game.AlterationRemovedEvent(AlterationMessages.FromCatalogue.Entry(gone, DateTime.UtcNow)));
            await session.SendAsync(new Jondo.Unity.Protocol.Game.TextInformationEvent(Jondo.Unity.Protocol.Game.TextInformationType.TextInformationMessage,
                InfoMessages.AlterationLost, [gone.Id.ToString()]));
            return true;
        }

        /// <summary>Alterations taken from a character by someone else's doing: the raid's fragments when it closes.</summary>
        public static async Task LoseForAsync(long characterId, IEnumerable<int> alterations)
        {
            var session = SessionRegistry.FindByCharacter(characterId);
            var now = DateTime.UtcNow;
            foreach (int alteration in alterations)
            {
                var gone = Alterations.Lose(characterId, alteration);
                if (gone == null || session == null) continue;
                await session.SendAsync(ConnectionProtocol.Push(Op.Lzo, AlterationProtocol.BuildLost(gone, now)));
                await session.SendAsync(Lost(gone.Id));
            }
        }

        /// <summary>
        /// One fight over for whoever is in session, before his kub: the list with the counts brought
        /// down, the bonus slots' items, and what was spent.
        /// </summary>
        public static Task AfterFightAsync(GameSession session, bool won) => Snapshots.AfterFightAsync(session, won);

        /// <summary>How often the server's own clock looks at every character in the world.</summary>
        public static readonly TimeSpan ClockPeriod = TimeSpan.FromSeconds(30);

        private static Timer? _clock;
        private static int _ticking;
        private static readonly object _clockLock = new();

        /// <summary>
        /// Starts the server's own clock, once: every <see cref="ClockPeriod"/> the same look as the
        /// heartbeat's, for each character in the world. The client's kqo is not to be counted on: a
        /// client left in the background sends none for hours, and a marker, a follower or an
        /// alteration whose time is up stayed until it came back to the front.
        /// </summary>
        public static void EnsureClock()
        {
            if (_clock != null) return;
            lock (_clockLock)
                _clock ??= new Timer(_ => _ = TickAllAsync(), null, ClockPeriod, ClockPeriod);
        }

        /// <summary>One turn of the clock: each session in the world, in its own turn, as a packet would be.</summary>
        internal static async Task TickAllAsync()
        {
            if (Interlocked.Exchange(ref _ticking, 1) == 1) return;
            try
            {
                foreach (var session in SessionRegistry.All())
                {
                    if (!session.IsInWorld || session.Stream == null || session.State.IsInFight) continue;
                    try
                    {
                        using var turn = await session.EnterTurnAsync();
                        if (session.IsInWorld && session.Stream != null) await TickAsync(session);
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[Alterations] The clock could not look at {session.State.CharacterId}: {ex.Message}");
                    }
                }
            }
            finally
            {
                Interlocked.Exchange(ref _ticking, 0);
            }
        }

        /// <summary>
        /// The heartbeat's look at the clock: the timed alterations whose date has come, lost, and the
        /// sheet again if they gave something. Not in a fight, whose sheet is another.
        /// </summary>
        public static async Task TickAsync(GameSession session)
        {
            using var context = SessionContext.Push(session);
            var me = session.State;
            if (me.CharacterId == 0 || me.IsInFight || me.FightId != 0) return;
            var stream = session.Stream ?? throw new InvalidOperationException("Alteration feature hooks require a connected game session.");

            // The rooms not to linger in: the curse the time spent in them has earned.
            await LingeringRooms.CheckAsync(stream, me.CharacterId, me.MapId);

            var now = DateTime.UtcNow;
            var expired = Alterations.Expire(me.CharacterId, now);

            // And the bonus slots' items that count minutes, a perlequín's flavour, whose end has come.
            long seconds = new DateTimeOffset(now).ToUnixTimeSeconds();
            var ended = Equipment.All.Where(i => BonusSlots.IsBonusSlot(i.Position))
                                     .Where(i => (BonusSlots.EndsAt(i.Effects) is > 0 and var end && end <= seconds)
                                                 // And the followers whose minutes are up: the pingwobble digests its fish.
                                                 || FollowerLifetimes.Ended(i, seconds))
                                     .ToList();
            foreach (var item in ended) await RemoveSlotItemAsync(session, item);

            // And whatever else is held for so long only (items/lifetimes.json), wherever it lies: the
            // marker of a group beaten or a jar emptied wears off, and what it hid comes back.
            if (ItemLifetimes.Any)
            {
                var worn = Equipment.All.Where(i => !ended.Contains(i) && ItemLifetimes.Ended(i, seconds)).ToList();
                var changedTemplates = new HashSet<int>();
                foreach (var item in worn)
                {
                    if (!TakeSlotItem(session, item)) continue;
                    changedTemplates.Add(item.Template);
                    await WriteAsync(stream, ConnectionProtocol.Push(Op.Ium, ConnectionProtocol.BuildItemGone(item.Uid)));
                    if (ItemLifetimes.RenewalOf(item.Template) is not { } renewal || !ItemCriteria.Holds(renewal.Criterion))
                        continue;
                    int drawn = renewal.GivesOneOf[Random.Shared.Next(renewal.GivesOneOf.Length)];
                    if (await Equipment.GiveAsync(stream, drawn, 1)) changedTemplates.Add(drawn);
                }
                if (changedTemplates.Count > 0)
                    await CriterionActors.RefreshAsync(session, changedTemplates);
            }

            if (expired.Count == 0 && ended.Count == 0) return;
            foreach (var gone in expired) await TellLostAsync(stream, gone, now);
            if (ended.Count > 0 || expired.Any(GivesCharacteristics))
                await CharacteristicsMessages.Live.SendAsync(session);
        }

        /// <summary>
        /// The candy rule: no two candies' effects at once. What a candy left -- the boost food in its
        /// slot, a «Golosina» alteration -- goes before another candy's comes, as the new one takes its
        /// place.
        /// </summary>
        internal static async Task DropCandyEffectsAsync(NetworkStream stream)
        {
            long character = SessionContext.State.CharacterId;
            foreach (var item in Equipment.All.Where(i => i.Position == BonusSlots.BoostFood).ToList())
                await RemoveSlotItemAsync(SessionContext.Current, item);

            foreach (var active in Alterations.Of(character).Where(a => AlterationCatalogue.IsCandy(a.Id)))
                await LoseAsync(stream, active.Id);
        }

        /// <summary>Whether an alteration moves any characteristic, which is when its loss needs a new kub.</summary>
        internal static bool GivesCharacteristics(Alterations.Active active)
            => AlterationCatalogue.Of(active.Id)?.Effects
                   .Any(e => EffectTable.TryGet(e.Effect, out var what) && what.Characteristic != 0 && e.Sheet != 0)
               ?? false;

        /// <summary>
        /// The bonus slots' items, one fight on: iuj with the count one fewer, or ium when it reaches
        /// zero.
        /// </summary>
        private static async Task CountSlotsDownAsync(GameSession session, bool won)
        {
            using var context = SessionContext.Push(session);
            bool redraw = false;
            foreach (var item in Equipment.All.Where(i => BonusSlots.IsBonusSlot(i.Position)).ToList())
            {
                var counted = BonusSlots.CountDown(item.Effects, won, Forgemagic.TemplateOf(item.Template)?.Type ?? 0);
                if (counted == null) continue;

                var (effects, isSpent) = counted.Value;
                if (isSpent && item.Position == Mutations.Slot)
                {
                    // A mutation spent gives the character back his spells, look and sheet.
                    await MutationHandler.EndAsync(session);
                    continue;
                }
                if (isSpent)
                {
                    if (SlotLooks.ChangesTheLook(item.Effects)) redraw = true;
                    await RemoveSlotItemAsync(session, item);
                    continue;
                }
                if (!Equipment.Rewrite(item, item.Quantity, effects)) continue;
                Equipment.RememberWorn(item.Uid, item.Position, item.Effects);
                await session.SendAsync(new ObjectModifiedEvent(InventoryMessages.FromCatalogue.InventoryItem(item)));
            }
            // A follower or a disguise gone: the others on his map see him without it.
            if (redraw) await SlotLookHandler.RedrawAsync(session);
        }

        /// <summary>A bonus slot's item gone: out of the base, the bag, the sheet's cache, and the client (ium).</summary>
        /// <remarks>
        /// With the bag's weight behind it, as a mutation taken away has it: the client takes the item
        /// out of its list on the ium, but only draws the row of icons up top again on the iun. Without
        /// it a curse worn off or a disguise handed back stayed drawn there until the next weight.
        /// </remarks>
        internal static async Task RemoveSlotItemAsync(GameSession session, Equipment.Item item)
        {
            if (!TakeSlotItem(session, item)) return;
            await session.SendAsync(InventoryMessages.StackRemaining(item.Uid, 0));
            await InventoryMessages.WeighAsync(session);
        }

        /// <summary>A bonus slot's item out of the base, the bag and the sheet's cache, without telling the client.</summary>
        internal static bool TakeSlotItem(GameSession session, Equipment.Item item)
        {
            if (!DatabaseManager.DestroyCharacterItem(session.CharacterId, item.Uid, item.Quantity)) return false;
            using var context = SessionContext.Push(session);
            Equipment.Remove(item.Uid, item.Quantity);
            Equipment.RememberWorn(item.Uid, Equipment.Bag, (string?)null);
            SlotLooks.Current();
            return true;
        }

        private static async Task TellLostAsync(NetworkStream stream, Alterations.Active gone, DateTime now)
        {
            await WriteAsync(stream, ConnectionProtocol.Push(Op.Lzo, AlterationProtocol.BuildLost(gone, now)));
            await WriteAsync(stream, Lost(gone.Id));
        }

        /// <summary>«Has perdido la alteración «$alteration{0}»» (info 1665), the alteration its parameter.</summary>
        private static byte[] Lost(int alteration)
            => ConnectionProtocol.Push(Op.Lqn,
                ConnectionProtocol.BuildSystemMessage(InfoMessages.AlterationLost, alteration.ToString()));

        private static Task WriteAsync(NetworkStream stream, byte[] frame)
            => Jondo.Protocol.NetworkMessage.WriteFrameAsync(stream, frame);

        private sealed class SnapshotBackend : IAlterationSnapshotBackend
        {
            public DateTime UtcNow => DateTime.UtcNow;
            public IReadOnlyList<Alterations.Active> Of(long characterId) => Alterations.Of(characterId);
            public IReadOnlyList<Alterations.Active> Expire(long characterId, DateTime nowUtc) => Alterations.Expire(characterId, nowUtc);
            public (IReadOnlyList<Alterations.Active> Listed, IReadOnlyList<Alterations.Active> Spent) CountFight(long characterId, bool won)
                => Alterations.CountFight(characterId, won);

            public async Task RefreshSlotsAsync(GameSession session, bool won)
            {
                await SlotLookHandler.TellTakenOffAsync(session);
                await CountSlotsDownAsync(session, won);
            }

            public Task TellLostAsync(GameSession session, Alterations.Active active, DateTime nowUtc)
                => AlterationHandler.TellLostAsync(StreamOf(session), active, nowUtc);

            private static NetworkStream StreamOf(GameSession session)
                => session.Stream ?? throw new InvalidOperationException("Alteration feature hooks require a connected game session.");
        }
    }
}
