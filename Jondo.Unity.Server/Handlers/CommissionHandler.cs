using System;
using System.Collections.Generic;
using System.Linq;
using Game = Jondo.Unity.Protocol.Game;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>A magus working on somebody else's item, the two of them in one exchange.</summary>
    public sealed class Commission
    {
        public long CrafterId { get; init; }
        public long CustomerId { get; init; }
        public long InviterId { get; init; }
        public int SkillId { get; init; }
        public bool Accepted { get; set; }

        /// <summary>What the customer offers: their stacks and how many of each, in arrival order.</summary>
        public List<(long Uid, int Quantity)> Offer { get; } = new List<(long, int)>();

        public long Payment { get; set; }
        public bool CustomerReady { get; set; }

        /// <summary>A rune went onto the customer's item: the payment is owed.</summary>
        public bool Worked { get; set; }

        /// <summary>The draconic or transcendence rune the customer has been asked about.</summary>
        public WorkshopHandler.RuneProposal? Proposal { get; set; }

        public bool Ended { get; set; }

        /// <summary>One of the two at a time: both of them write here, each from their own connection.</summary>
        public SemaphoreSlim Gate { get; } = new SemaphoreSlim(1, 1);
    }

    /// <summary>
    /// A commission: a magus maging a customer's item at a magus table.
    /// </summary>
    /// <remarks>
    /// ─── What is measured, and from which side ──────────────────────────────────────────────
    ///
    /// The magus' side, whole, in two sessions (Oficios/"envio invitacion a maguear traje-sombrero-
    /// recibo pago-meto runas" and "... zapatos-meto runas"); the customer's, up to accepting, in
    /// "recibo invitacion para que me magueen joya y rechazo y luego acepto":
    ///
    ///   invite   C kbl { f1: other, f2: skill, f3: 10 I am the magus / 11 I am the customer }
    ///            S kgu { f1: other, f2: my role, f3: who invited } + hlm, to each of the two
    ///            S kdv { f1: 3 } when the magus stands too far from the table
    ///   refuse   C kla   S khd { f3: 11 } + hlm
    ///   accept   C kgi   customer S iss (the magus' job) + kgw { magus' level, skill }
    ///                    magus    S keg { skill }
    ///   offer    the magus sees ked { item, f4: true } for what the customer lays down,
    ///            kcl { kamas } for the payment, kgt { f3: ready, f4: customer }
    ///   table    C kgd { f1: ±1, f4: uid }: S keo + kfb onto the table, kfs + ked back
    ///   runes    exactly the magus table's (WorkshopHandler), on the customer's item
    ///   close    C kla   magus S lqs + lqn 594 "Pago" + ivf (when paid), kcl {}, khd, ivx, hlm
    ///
    /// What the customer sees of the magus' work is not captured. It is sent as the mirror of
    /// the magus' side, with the "the other one did it" flag every one of those messages has
    /// (kfb f2, kfs f2, kex f1, ked f4) -- the flag the trade capture shows set on the side of
    /// whoever did NOT do it. The customer's payment is taken from kee, the kamas of a trade.
    ///
    /// The customer pays when the commission closes, if they were ready and a rune went onto
    /// their item: the closing of the second session pays the 5,000 exactly then.
    ///
    /// A rune that closes the item for good (draconic, transcendence) is proposed to the customer
    /// first, in the protocols that have the question: see WorkshopHandler.ProposeRuneAsync.
    /// </remarks>
    public static class CommissionHandler
    {
        private static Task SendAsync(GameSession? session, Game.GameEvent message)
            => session?.SendAsync(message) ?? Task.CompletedTask;

        private static Task RefreshTagsAsync(GameSession session)
#if JONDO_MODERN_PROTOCOL
            => Task.CompletedTask;
#else
            => session.SendAsync(new Game.TagStoragesRefreshEvent([]));
#endif

        /// <summary>Something done as another character: their inventory, their kamas, their database rows.</summary>
        internal static T As<T>(GameSession session, Func<T> action)
        {
            using (SessionContext.Push(session)) return action();
        }

        // ─── Invitation ─────────────────────────────────────────────────────────────────────

        /// <summary>kbl: an invitation, sent by the magus or by the customer.</summary>
        public static async Task InviteAsync(GameSession me, Game.ExchangeMultiCraftRequest request)
        {
            var (target, skillId, role) = request;
            var other = SessionRegistry.FindByCharacter(target);
            if (other == null || !other.IsInWorld || target == me.CharacterId || other.MapId != me.MapId)
            {
                Console.WriteLine($"[Commission] {me.CharacterId} invites {target}, who is not on this map.");
                return;
            }
            if (!SkillManager.TryGet(skillId, out var skill) || !skill.IsForgemagus
                || (role != Game.ExchangeType.MulticraftCrafter && role != Game.ExchangeType.MulticraftCustomer))
            {
                Console.WriteLine($"[Commission] Skill {skillId} with role {role}: only the magus tables take commissions.");
                return;
            }
            if (me.State.Commission != null || other.State.Commission != null)
            {
                Console.WriteLine($"[Commission] {me.CharacterId} or {target} already has one.");
                return;
            }

            // The magus has to stand where the table is: a station on this map with that skill.
            bool atTable = InteractiveRegistry.OnMap(me.MapId)
                .Any(i => i.Actions.Any(a => a.Kind == InteractiveActionKind.Workshop && a.SkillId == skillId));
            if (!atTable)
            {
                await me.SendAsync(new Game.ExchangeErrorEvent(Game.ExchangeError.RequestCharacterToolTooFar));
                Console.WriteLine($"[Commission] No table with skill {skillId} on map {me.MapId}.");
                return;
            }

            bool iAmCrafter = role == Game.ExchangeType.MulticraftCrafter;
            var commission = new Commission
            {
                CrafterId = iAmCrafter ? me.CharacterId : target,
                CustomerId = iAmCrafter ? target : me.CharacterId,
                InviterId = me.CharacterId,
                SkillId = skillId,
            };
            me.State.Commission = commission;
            other.State.Commission = commission;
            me.State.Workshop = null;

            var otherRole = iAmCrafter ? Game.ExchangeType.MulticraftCustomer : Game.ExchangeType.MulticraftCrafter;
            await me.SendAsync(new Game.ExchangeMultiCraftRequestedEvent(target, role, me.CharacterId));
            await RefreshTagsAsync(me);
            await other.SendAsync(new Game.ExchangeMultiCraftRequestedEvent(me.CharacterId, otherRole, me.CharacterId));
            await RefreshTagsAsync(other);
            Console.WriteLine($"[Commission] {me.CharacterId} invites {target} to skill {skillId}, as the " +
                              (iAmCrafter ? "magus." : "customer."));
        }

        /// <summary>kgi: the one invited accepts.</summary>
        /// <returns>False when there is no commission waiting for this character.</returns>
        public static async Task<bool> AcceptAsync(GameSession me)
        {
            var commission = me.State.Commission;
            if (commission == null || commission.Accepted || commission.InviterId == me.CharacterId) return commission != null;

            var crafter = SessionRegistry.FindByCharacter(commission.CrafterId);
            var customer = SessionRegistry.FindByCharacter(commission.CustomerId);
            if (crafter == null || customer == null || !SkillManager.TryGet(commission.SkillId, out var skill))
            {
                await EndAsync(commission);
                return true;
            }

            commission.Accepted = true;
            crafter.State.Workshop = new WorkshopHandler.Bench
            {
                SkillId = commission.SkillId, Magus = true, Commission = commission,
            };

            int job = skill.ParentJobId;
            int level = crafter.State.JobLevel(job);
            long experience = crafter.State.Jobs.TryGetValue(job, out var progress) ? progress.Experience : 0;
            await SendAsync(customer, new Game.JobExperienceOtherPlayerUpdateEvent(new(job, JobExperience.Next(level), level,
                JobExperience.Floor(level), experience), crafter.CharacterId));
            await SendAsync(customer, new Game.ExchangeMultiCraftParticipantStartedEvent(level, commission.SkillId));
            await SendAsync(crafter, new Game.ExchangeMultiCraftSkillStartedEvent(commission.SkillId));
            Console.WriteLine($"[Commission] {me.CharacterId} accepts: magus {crafter.CharacterId} (job {job} " +
                              $"level {level}), customer {customer.CharacterId}, skill {commission.SkillId}.");
            return true;
        }

        // ─── The customer ───────────────────────────────────────────────────────────────────

        /// <summary>kcr from the customer: a stack laid down on the offer, or taken back.</summary>
        /// <returns>False when this character is no customer of an open commission.</returns>
        public static async Task<bool> OfferAsync(GameSession me, int delta, long uid)
        {
            var commission = me.State.Commission;
            if (commission == null || !commission.Accepted || commission.CustomerId != me.CharacterId) return false;

            await commission.Gate.WaitAsync();
            try
            {
                var crafter = SessionRegistry.FindByCharacter(commission.CrafterId);
                var bench = crafter?.State.Workshop;
                if (bench != null && (bench.Item == uid || bench.RuneSlot?.Uid == uid || bench.SignatureSlot?.Uid == uid))
                    return true;   // on the table: the magus decides

                var item = me.State.EquipmentItems.GetValueOrDefault(uid);
                int index = commission.Offer.FindIndex(o => o.Uid == uid);
                int had = index >= 0 ? commission.Offer[index].Quantity : 0;
                int now = item == null || item.Position != Equipment.Bag ? 0 : (int)Math.Clamp((long)had + delta, 0, item.Quantity);
                if (now == had) return true;

                if (now == 0)
                {
                    commission.Offer.RemoveAt(index);
                    await me.SendAsync(new Game.ExchangeObjectRemovedFromBagEvent(checked((int)uid), false));
                    await SendAsync(crafter, new Game.ExchangeObjectRemovedFromBagEvent(checked((int)uid), false));
                }
                else
                {
                    if (index >= 0) commission.Offer[index] = (uid, now);
                    else commission.Offer.Add((uid, now));
                    await me.SendAsync(new Game.ExchangeObjectAddedToBagEvent(WorkshopMessages.Stack(item!, now), false));
                    await SendAsync(crafter, new Game.ExchangeObjectAddedToBagEvent(WorkshopMessages.Stack(item!, now), true));
                }
                await NotReadyAsync(commission, me, crafter);
            }
            finally { commission.Gate.Release(); }
            return true;
        }

        /// <summary>kee from the customer: what they will pay.</summary>
        public static async Task<bool> PaymentAsync(GameSession me, long quantity)
        {
            var commission = me.State.Commission;
            if (commission == null || !commission.Accepted || commission.CustomerId != me.CharacterId) return false;

            await commission.Gate.WaitAsync();
            try
            {
                commission.Payment = Math.Clamp(quantity, 0, me.State.Kamas);
                var crafter = SessionRegistry.FindByCharacter(commission.CrafterId);
                await NotReadyAsync(commission, me, crafter);
                var payment = new Game.ExchangeCraftPaymentModifiedEvent(commission.Payment);
                await me.SendAsync(payment);
                await SendAsync(crafter, payment);
            }
            finally { commission.Gate.Release(); }
            return true;
        }

        /// <summary>kep from the customer: ready, or not.</summary>
        public static async Task<bool> ReadyAsync(GameSession me, bool ready)
        {
            var commission = me.State.Commission;
            if (commission == null || !commission.Accepted || commission.CustomerId != me.CharacterId) return false;

            await commission.Gate.WaitAsync();
            try
            {
                commission.CustomerReady = ready;
                var crafter = SessionRegistry.FindByCharacter(commission.CrafterId);
                var notice = new Game.ExchangeReadyEvent(commission.CustomerReady, me.CharacterId);
                await me.SendAsync(notice);
                await SendAsync(crafter, notice);
            }
            finally { commission.Gate.Release(); }
            return true;
        }

        private static async Task NotReadyAsync(Commission commission, GameSession customer, GameSession? crafter)
        {
            if (!commission.CustomerReady) return;
            commission.CustomerReady = false;
            var notice = new Game.ExchangeReadyEvent(false, customer.CharacterId);
            await customer.SendAsync(notice);
            await SendAsync(crafter, notice);
        }

        // ─── The magus ──────────────────────────────────────────────────────────────────────

        /// <summary>
        /// kgd from the magus: one of the customer's stacks onto the table -- the item, a rune, a
        /// signature -- or back to the offer.
        /// </summary>
        public static async Task MoveAsync(GameSession me, Game.ExchangeObjectMoveFromBagRequest move)
        {
            var commission = me.State.Commission;
            var bench = me.State.Workshop;
            if (commission == null || !commission.Accepted || commission.CrafterId != me.CharacterId
                || bench?.Commission != commission) return;
            var (delta, uid) = move;
            if (delta == 0 || uid <= 0) return;

            await commission.Gate.WaitAsync();
            try
            {
                var customer = SessionRegistry.FindByCharacter(commission.CustomerId);
                if (customer == null) return;
                var item = customer.State.EquipmentItems.GetValueOrDefault((long)uid);
                if (item == null) return;

                if (delta > 0)
                {
                    int index = commission.Offer.FindIndex(o => o.Uid == uid);
                    if (index < 0) return;
                    int quantity = commission.Offer[index].Quantity;
                    var template = Forgemagic.TemplateOf(item.Template);

                    // What goes where: the signature to its slot, a rune to the rune's, and the
                    // item to be maged -- of one of the table's types -- onto the table itself.
                    if (item.Template == Forgemagic.SignatureRune)
                        bench.SignatureSlot = (uid, true);
                    else if (Forgemagic.RuneOf(item.Template) != null || Forgemagic.TranscendenceOf(item.Template) != null
                             || Forgemagic.DracoruneOf(item.Template) != null)
                        bench.RuneSlot = (uid, true);
                    else if (template != null && SkillManager.TryGet(commission.SkillId, out var skill)
                             && (skill.ModifiableItemTypeIds.Contains(template.Type) || me.State.ForgeGod)
                             && bench.Item == 0)
                        bench.Item = uid;
                    else return;

                    if (item.Template != Forgemagic.SignatureRune) await WorkshopHandler.WithdrawRuneProposalAsync(commission);
                    commission.Offer.RemoveAt(index);
                    await me.SendAsync(new Game.ExchangeObjectRemovedFromBagEvent(checked((int)uid), false));
                    await me.SendAsync(WorkshopMessages.Added(WorkshopMessages.Stack(item, quantity)));
                    await SendAsync(customer, new Game.ExchangeObjectRemovedFromBagEvent(checked((int)uid), false));
                    await SendAsync(customer, WorkshopMessages.Added(WorkshopMessages.Stack(item, quantity), remote: true));
                    return;
                }

                // Back to the offer.
                bool signature = bench.SignatureSlot?.Uid == uid;
                if (bench.Item == uid) bench.Item = 0;
                else if (bench.RuneSlot?.Uid == uid && bench.RuneSlot.Value.Customers) bench.RuneSlot = null;
                else if (bench.SignatureSlot?.Uid == uid && bench.SignatureSlot.Value.Customers) bench.SignatureSlot = null;
                else return;
                if (!signature) await WorkshopHandler.WithdrawRuneProposalAsync(commission);

                int back = Math.Max(1, item.Quantity);
                commission.Offer.Add((uid, back));
                await me.SendAsync(WorkshopMessages.Removed(uid));
                await me.SendAsync(new Game.ExchangeObjectAddedToBagEvent(WorkshopMessages.Stack(item!, back), false));
                await SendAsync(customer, WorkshopMessages.Removed(uid, remote: true));
                await SendAsync(customer, new Game.ExchangeObjectAddedToBagEvent(WorkshopMessages.Stack(item!, back), true));
            }
            finally { commission.Gate.Release(); }
        }

        // ─── The end ────────────────────────────────────────────────────────────────────────

        /// <summary>kla from either of the two: the commission ends, paid if it is owed.</summary>
        /// <returns>False when this character has no commission.</returns>
        public static async Task<bool> CloseAsync()
        {
            var commission = SessionContext.Current.State.Commission;
            if (commission == null) return false;
            await EndAsync(commission);
            return true;
        }

        /// <summary>A character leaves -- the map, the game -- in the middle of one.</summary>
        public static async Task AbandonAsync(GameSession session)
        {
            var commission = session.State.Commission;
            if (commission != null) await EndAsync(commission);
        }

        /// <summary>
        /// Closes the commission for both: the payment if it is owed (the customer ready, a rune on
        /// their item), the windows, and each one's bag again.
        /// </summary>
        public static async Task EndAsync(Commission commission)
        {
            await commission.Gate.WaitAsync();
            try
            {
                if (commission.Ended) return;
                commission.Ended = true;
                commission.Proposal = null;

                var crafter = SessionRegistry.FindByCharacter(commission.CrafterId);
                var customer = SessionRegistry.FindByCharacter(commission.CustomerId);
                long paid = 0;
                if (commission.Accepted && commission.CustomerReady && commission.Worked && commission.Payment > 0
                    && crafter != null && customer != null && customer.State.Kamas >= commission.Payment)
                {
                    paid = commission.Payment;
                    As(customer, () => { customer.State.Kamas -= paid; DatabaseManager.SaveCurrentCharacter(); return 0; });
                    As(crafter, () => { crafter.State.Kamas += paid; DatabaseManager.SaveCurrentCharacter(); return 0; });
                }

                foreach (var session in new[] { crafter, customer })
                {
                    if (session == null) continue;
                    session.State.Commission = null;
                    if (session.State.Workshop?.Commission == commission) session.State.Workshop = null;
                }

                if (crafter != null)
                {
                    if (paid > 0)
                    {
                        var amount = paid.ToString(System.Globalization.CultureInfo.InvariantCulture);
                        await crafter.SendAsync(new Game.SystemMessageDisplayEvent(false, 64, ["+", amount]));
                        await crafter.SendAsync(new Game.TextInformationEvent(Game.TextInformationType.TextInformationMessage, 594, ["+", amount]));
                        await crafter.SendAsync(new Game.KamasUpdateEvent(crafter.State.Kamas));
                    }
                    await CloseWindowAsync(crafter, commission);
                }
                if (customer != null)
                {
                    if (paid > 0) await customer.SendAsync(new Game.KamasUpdateEvent(customer.State.Kamas));
                    await CloseWindowAsync(customer, commission);
                }
                Console.WriteLine($"[Commission] Magus {commission.CrafterId} and customer {commission.CustomerId}: " +
                                  (commission.Accepted ? $"closed, {paid} kamas paid." : "invitation withdrawn."));
            }
            finally { commission.Gate.Release(); }
        }

        internal static async Task CloseWindowAsync(GameSession session, Commission commission)
        {
            if (commission.Accepted) await session.SendAsync(new Game.ExchangeCraftPaymentModifiedEvent(0));
            await session.SendAsync(new Game.ExchangeLeaveEvent(false, Game.DialogType.DialogExchange));
            if (commission.Accepted)
                await InventoryMessages.FromCatalogue.SendAsync(session);
            await RefreshTagsAsync(session);
        }

    }
}
