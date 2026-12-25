using System.Collections.Concurrent;
using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// Working for others: the public mode that shows a crafter's services in the menu of the characters around, the
/// request from either side, the price, and the two of them at the bench (Dofus2Workshop.cs).
/// </summary>
internal sealed partial class Dofus2Jobs
{
    /// <summary>ExchangeTypeEnum: both the kind of request and the role each one is told.</summary>
    private const int AsCrafter = 12, AsCustomer = 13;

    /// <summary>PaymentTypeEnum.</summary>
    private const int PaidForSuccess = 0, PaidAnyway = 1;

    /// <summary>The characters in public mode, wherever they are.</summary>
    private static readonly ConcurrentDictionary<long, Dofus2Player> PublicCrafters = new();

    internal static bool IsPublic(Dofus2Player player) => PublicCrafters.ContainsKey(player.Character.Id);

    /// <summary>What a character can do for others: the workshops of its jobs, not the bench everyone may use.</summary>
    internal static IEnumerable<Dofus2Skill> ServicesOf(IEnumerable<Dofus2KnownJob> jobs) => jobs
        .SelectMany(j => Dofus2JobData.SkillsOf(j.Job).Where(s => s.LevelMin <= j.Level))
        .Where(s => s.IsWorkshop && !s.IsForAll && !s.IsCrushing && !s.Repair);

    private static HashSet<int> OfferedOn(long mapId, Dofus2Player? leaving) =>
        Around(mapId).Where(p => p != leaving && IsPublic(p)).SelectMany(p => ServicesOf(Of(p))).Select(s => s.Id).ToHashSet();

    /// <summary>
    /// The services of a crafter. The client only takes note of a list that says "enabled", so an empty one is how they
    /// are withdrawn; and it takes that same flag for its own public mode, so each one is told its own state afterwards.
    /// </summary>
    internal static NetworkMessage[] OfferTo(bool viewerIsPublic, uint crafterId, IEnumerable<Dofus2Skill> services) =>
    [
        new JobMultiCraftAvailableSkillsMessage { Enabled = true, PlayerId = crafterId, Skills = services.Select(s => (uint)s.Id).ToList() },
        new JobAllowMultiCraftRequestMessage { Enabled = viewerIsPublic },
    ];

    /// <summary>A crafter's services have changed, or go away with it: its map is told, and which workshops are of use.</summary>
    private static async Task OffersChangedAsync(Dofus2Player player, bool leaving = false)
    {
        if (!IsPublic(player) && leaving) return;
        var services = IsPublic(player) && !leaving ? ServicesOf(Of(player)).ToList() : [];
        foreach (var viewer in Around(player.MapId).Where(p => !leaving || p != player))
        {
            await viewer.Connection.SendAsync(OfferTo(IsPublic(viewer), (uint)player.ActorId, services));
            await RefreshAsync(viewer, leaving ? player : null);
        }
    }

    private static async Task MeetCraftersAsync(Dofus2Player player)
    {
        foreach (var crafter in Around(player.MapId).Where(p => p != player && IsPublic(p)))
            await player.Connection.SendAsync(OfferTo(IsPublic(player), (uint)crafter.ActorId, ServicesOf(Of(crafter))));
        if (IsPublic(player)) await OffersChangedAsync(player);
    }

    private static async Task SetPublicAsync(Dofus2Player player, bool enabled)
    {
        if (enabled && !ServicesOf(Of(player)).Any()) enabled = false;
        bool changed = enabled ? PublicCrafters.TryAdd(player.Character.Id, player) : PublicCrafters.TryRemove(player.Character.Id, out _);
        await player.Connection.SendAsync(new JobAllowMultiCraftRequestMessage { Enabled = enabled });
        if (!changed) return;
        foreach (var job in Of(player).Select(j => j.Job).ToList()) await ListedAsync(player, job, enabled);
        await OffersChangedAsync(player);
        Dofus2Log.Info(Tag, $"character {player.Character.Id} {(enabled ? "offers" : "no longer offers")} its services");
    }

    /// <summary>A job more, a job less or a level: a public crafter's services change, and without any it stops being one.</summary>
    private static Task ServicesChangedAsync(Dofus2Player player) => !IsPublic(player) ? Task.CompletedTask
        : ServicesOf(Of(player)).Any() ? OffersChangedAsync(player) : SetPublicAsync(player, false);

    private static async Task StopBeingPublicAsync(Dofus2Player player)
    {
        if (!PublicCrafters.TryRemove(player.Character.Id, out _)) return;
        foreach (var job in Of(player).Select(j => j.Job).ToList()) await UnlistAsync(player, job);
    }

    private static bool HandlesMulticraft(NetworkMessage message) =>
        message is JobAllowMultiCraftRequestSetMessage or ExchangePlayerMultiCraftRequestMessage;

    private static Task MulticraftAsync(Dofus2Player player, NetworkMessage message) => message switch
    {
        JobAllowMultiCraftRequestSetMessage mode => SetPublicAsync(player, mode.Enabled),
        ExchangePlayerMultiCraftRequestMessage ask => AskAsync(player, ask.ExchangeType, ask.Target, (int)ask.SkillId),
        _ => Task.CompletedTask,
    };

    // ----- the request ----------------------------------------------------------------------------------------

    private static async Task AskAsync(Dofus2Player asker, int type, uint targetId, int skillId)
    {
        var target = Dofus2World.OnMap(asker.MapId, targetId);
        var (crafter, customer) = type == AsCrafter ? (asker, target) : (target, asker);
        int? error = target is null || target == asker || type is not (AsCrafter or AsCustomer)
                     || !Dofus2JobData.Skills.TryGetValue(skillId, out var skill)
                     || !Dofus2Interactives.On(asker.MapId).Any(e => e.Skills.Any(s => s.Skill == skillId))
                     || crafter != asker && !IsPublic(crafter!)
                     || ServicesOf(Of(crafter!)).All(s => s.Id != skillId) ? RequestImpossible
            : IsBusy(asker) || IsBusy(target) || asker.Fight is not null || target.Fight is not null ? TargetOccupied
            : !HasTool(crafter!, Dofus2JobData.Skills[skillId].Job) ? ToolNotEquipped : null;
        if (error is null)
        {
            var bench = new Bench(crafter!, Dofus2JobData.Skills[skillId], customer, asker);
            if (!Benches.TryAdd(asker.Character.Id, bench)) return;
            if (Benches.TryAdd(target!.Character.Id, bench))
            {
                asker.Dialog = target.Dialog = WorkshopDialog;
                // The other one is told from each side: CraftFrame.processExchangeOkMultiCraftMessage takes the name it asks
                // with from it, and with the asked player's own id there it said "<your own name> invites you".
                await Task.WhenAll(bench.Both.Select(p => p.Connection.SendAsync(new ExchangeOkMultiCraftMessage
                {
                    InitiatorId = (uint)asker.ActorId, OtherId = (uint)(p == asker ? target : asker).ActorId, Role = p == crafter ? AsCrafter : AsCustomer,
                })));
                return;
            }
            Benches.TryRemove(asker.Character.Id, out _);
            error = TargetOccupied;
        }
        await asker.Connection.SendAsync(new ExchangeErrorMessage { ErrorType = error.Value });
    }

    private static async Task AcceptAsync(Bench bench, Dofus2Player player)
    {
        if (bench.Started || bench.Customer is null || player == bench.Asker) return;
        bench.Started = true;
        uint slots = (uint)bench.Slots, skill = (uint)bench.Skill.Id;
        await Task.WhenAll(
            bench.Crafter.Connection.SendAsync(new ExchangeStartOkMulticraftCrafterMessage { MaxCase = slots, SkillId = skill }),
            bench.Customer.Connection.SendAsync(new ExchangeStartOkMulticraftCustomerMessage
            {
                MaxCase = slots, SkillId = skill, CrafterJobLevel = (uint)LevelOf(bench.Crafter, bench.Skill.Job),
            }));
    }

    // ----- the price ------------------------------------------------------------------------------------------

    private static Payment? PriceOf(Bench bench, int type) => type switch
    {
        PaidForSuccess => bench.OnSuccess, PaidAnyway => bench.Always, _ => null,
    };

    private static async Task PayKamasAsync(Bench bench, Dofus2Player customer, int type, uint kamas)
    {
        if (PriceOf(bench, type) is not { } price) return;
        long other = bench.Always.Kamas + bench.OnSuccess.Kamas - price.Kamas;
        price.Kamas = Math.Clamp(kamas, 0, Math.Max(0, customer.Progress.Kamas - other));
        if (!bench.Skill.IsSmithmagic) await UnreadyAsync(bench);
        await bench.SendAsync(new ExchangeGoldPaymentForCraftMessage { OnlySuccess = type == PaidForSuccess, GoldSum = (uint)price.Kamas });
    }

    private static async Task PayItemAsync(Bench bench, Dofus2Player customer, ExchangeItemObjectAddAsPaymentMessage message)
    {
        if (PriceOf(bench, message.PaymentType) is not { } price || message.Quantity == 0) return;
        if (customer.Inventory.FirstOrDefault(i => i.Uid == message.ObjectToMoveId && i.Position == Dofus2Items.Bag) is not { } item) return;
        var stake = price.Items.FirstOrDefault(s => s.Item == item);
        int quantity = (int)Math.Min(message.Quantity, int.MaxValue);
        quantity = message.BAdd ? Math.Min(quantity, item.Quantity - bench.Staked(item)) : -Math.Min(quantity, stake?.Quantity ?? 0);
        if (quantity == 0) return;
        bool added = stake is null, onSuccess = message.PaymentType == PaidForSuccess;
        if (stake is null) price.Items.Add(stake = new Stake(customer, item));
        stake.Quantity += quantity;
        if (stake.Quantity == 0) price.Items.Remove(stake);
        if (!bench.Skill.IsSmithmagic) await UnreadyAsync(bench);
        await bench.SendAsync(stake.Quantity == 0
            ? new ExchangeRemovedPaymentForCraftMessage { OnlySuccess = onSuccess, ObjectUID = (uint)item.Uid }
            : added ? new ExchangeItemPaymentForCraftMessage { OnlySuccess = onSuccess, Object = Described(item, stake.Quantity) }
            : new ExchangeModifiedPaymentForCraftMessage { OnlySuccess = onSuccess, Object = Described(item, stake.Quantity) });
    }

    /// <summary>Hands one of the two prices over, once for a whole series, and empties it.</summary>
    private static async Task PayAsync(Bench bench, Payment price, bool forSuccess)
    {
        if (bench.Customer is not { } customer || price.Kamas == 0 && price.Items.Count == 0) return;
        const int kamasWon = 45, kamasLost = 46, obtained = 21, lost = 22;
        var crafter = bench.Crafter;
        var (won, given) = (new List<NetworkMessage>(), new List<NetworkMessage>());
        Dofus2Ledger.Together(() =>
        {
            long kamas = Math.Min(price.Kamas, customer.Progress.Kamas);
            if (kamas > 0)
            {
                given.AddRange([Dofus2Commerce.Pay(customer, -kamas), Info(0, kamasLost, kamas)]);
                won.AddRange([Dofus2Commerce.Pay(crafter, kamas), Info(0, kamasWon, kamas)]);
            }
            foreach (var stake in price.Items.Where(s => s.Holds()))
            {
                won.AddRange([Put(crafter, stake.Item, stake.Quantity), Info(0, obtained, stake.Quantity, stake.Item.Gid)]);
                given.AddRange([Consume(customer, stake.Item, stake.Quantity), Info(0, lost, stake.Quantity, stake.Item.Gid)]);
            }
        }, customer, crafter);
        price.Kamas = 0;
        price.Items.Clear();
        await crafter.Connection.SendAsync([.. won, Dofus2World.WeightOf(crafter)]);
        await customer.Connection.SendAsync([.. given, Dofus2World.WeightOf(customer)]);
        await bench.SendAsync(new ExchangeClearPaymentForCraftMessage { PaymentType = forSuccess ? PaidForSuccess : PaidAnyway });
    }
}
