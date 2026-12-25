using System.Collections.Concurrent;
using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The guilds' collectors: hiring one on a map, the words it has for who talks to it, what it gathers from the
/// fights won there, and collecting it. The fights over it are in Dofus2TaxCollectorFights.cs.
/// </summary>
internal sealed partial class Dofus2Guilds
{
    /// <summary>Collectors on the maps, away from the ids of the characters, the monsters and the NPCs.</summary>
    private const int CollectorActors = -20_000_000, PrismActors = -30_000_000;

    /// <summary>Its template and look on the maps ("Recaudador", NPC 1 of the client's data).</summary>
    private const uint CollectorNpc = 1;
    private const string CollectorLook = "{714}";

    private const uint TalkDialog = 1, ExchangeDialog = 5;

    // TaxCollectorErrorReasonEnum and ExchangeErrorEnum.
    private const int NotFound = 1, NotOwned = 2, NoRights = 3, TooMany = 4, AlreadyOne = 5, NotHere = 7, TooPoor = 8;
    private const int Occupied = 2, Overloaded = 5;

    /// <summary>The part of a won fight's experience a collector gathers for its guild, in percent.</summary>
    private const int GatheredPercent = 10;

    /// <summary>A collector's bag open in a member's hands, and what was taken out of it.</summary>
    private sealed record Collection(Dofus2Collector Collector, Dictionary<int, int> Taken);

    private static readonly ConcurrentDictionary<Dofus2Player, Collection> Collections = new();

    // ----- being on the map -----------------------------------------------------------------------------------

    private static bool IsCollector(int actorId) => actorId is < CollectorActors and > PrismActors;

    private static int ActorIdOf(Dofus2Collector collector) => CollectorActors - (int)collector.Id;

    private static Dofus2Collector? CollectorAt(Dofus2Player player, int actorId) =>
        IsCollector(actorId) && Dofus2GuildStore.Collector(CollectorActors - actorId) is { } found && found.MapId == player.MapId ? found : null;

    private static bool IsCollected(Dofus2Collector collector) => Collections.Values.Any(c => c.Collector.Id == collector.Id);

    /// <summary>Minutes left before it can be attacked, 0 when it can, -1 while a member collects it.</summary>
    private static int AttackDelay(Dofus2Collector collector) =>
        IsCollected(collector) ? -1 : (int)Math.Ceiling(Math.Max(0, (collector.SafeUntil - DateTime.UtcNow).TotalMinutes));

    private static GameRolePlayTaxCollectorInformations? ActorOf(Dofus2Collector collector) =>
        Dofus2GuildStore.Guild(collector.GuildId) is not { } guild ? null : new GameRolePlayTaxCollectorInformations
        {
            ContextualId = ActorIdOf(collector), Look = Dofus2Looks.Parse(CollectorLook),
            Disposition = new EntityDispositionInformations { CellId = collector.CellId, Direction = 3 },
            FirstNameId = (uint)collector.FirstName, LastNameId = (uint)collector.LastName,
            GuildIdentity = guild.Informations, GuildLevel = (uint)guild.Level, TaxCollectorAttack = AttackDelay(collector),
        };

    /// <summary>The collector on its map, or again when what is said of it changed.</summary>
    private static async Task ShowCollectorAsync(Dofus2Collector collector)
    {
        if (!InFight(collector) && ActorOf(collector) is { } actor)
            await Dofus2World.BroadcastAsync(collector.MapId, new GameRolePlayShowActorMessage { Informations = actor });
    }

    private static Task HideCollectorAsync(Dofus2Collector collector) =>
        Dofus2World.BroadcastAsync(collector.MapId, new GameContextRemoveElementMessage { Id = ActorIdOf(collector) });

    // ----- the guild's list -----------------------------------------------------------------------------------

    private static long ValueOf(Dofus2Collector collector) =>
        collector.Items.Sum(i => (long)(Dofus2Items.Template(i.Gid)?.Price ?? 0) * i.Quantity);

    private static TaxCollectorBasicInformations BasicOf(Dofus2Collector collector)
    {
        var (x, y) = Dofus2Interactives.PositionOf(collector.MapId);
        return new TaxCollectorBasicInformations
        {
            FirstNameId = (uint)collector.FirstName, LastNameId = (uint)collector.LastName,
            WorldX = x, WorldY = y, MapId = (int)collector.MapId, SubAreaId = (uint)collector.SubArea,
        };
    }

    private static TaxCollectorInformations InformationsOf(Dofus2Collector collector)
    {
        var defence = DefenceOf(collector);
        var info = defence is { Fighting: false }
            ? new TaxCollectorInformationsInWaitForHelpState { WaitingForHelpInfo = defence.Waiting(DefenceSlots) }
            : new TaxCollectorInformations();
        var (x, y) = Dofus2Interactives.PositionOf(collector.MapId);
        lock (Dofus2Ledger.Gate)
        {
            info.UniqueId = (int)collector.Id;
            info.FirtNameId = (uint)collector.FirstName;
            info.LastNameId = (uint)collector.LastName;
            info.AdditionalInfos = new AdditionalTaxCollectorInformations
            {
                CollectorCallerName = collector.HirerName, Date = (uint)new DateTimeOffset(collector.HiredAt).ToUnixTimeSeconds(),
            };
            info.WorldX = x;
            info.WorldY = y;
            info.SubAreaId = (uint)collector.SubArea;
            info.State = defence is null ? 0 : defence.Fighting ? 2 : 1;
            info.Look = Dofus2Looks.Parse(CollectorLook);
            info.Kamas = (uint)collector.Kamas;
            info.Experience = collector.Experience;
            info.Pods = (uint)Dofus2Items.Weight(collector.Items);
            info.ItemsValue = (uint)Math.Min(ValueOf(collector), uint.MaxValue);
        }
        return info;
    }

    private static TaxCollectorListMessage CollectorsListOf(Dofus2Guild guild)
    {
        var collectors = Dofus2GuildStore.CollectorsOf(guild.Id);
        return new TaxCollectorListMessage
        {
            NbcollectorMax = (uint)guild.MaxCollectors, TaxCollectorHireCost = (uint)Dofus2GuildRules.HireCost(guild.Level),
            Informations = [.. collectors.Select(InformationsOf)],
            FightersInformations = [.. collectors.Select(DefenceOf).OfType<Defence>().Select(d => d.Fighters())],
        };
    }

    // ----- hiring ---------------------------------------------------------------------------------------------

    private static Task RefuseAsync(Dofus2Player player, int reason) =>
        player.Connection.SendAsync(new TaxCollectorErrorMessage { Reason = reason });

    private static async Task HireAsync(Dofus2Player player)
    {
        if (Dofus2GuildStore.Member(player.Character.Id) is not { } member || Dofus2GuildStore.Guild(member.GuildId) is not { } guild)
        {
            await SayAsync(player, 1, 135);
            return;
        }
        if (IsBusy(player)) return;
        var messages = new List<NetworkMessage>();
        // Two members may hire at once, and one map takes one collector: it is looked at and hired in one go.
        var collector = Dofus2Ledger.Together(() => Hire(player, member, guild, messages), player);
        await player.Connection.SendAsync([.. messages]);
        if (collector is null) return;
        Dofus2Log.Info(Tag, $"guild {guild.Id} hires collector {collector.Id} on {collector.MapId}");
        await ShowCollectorAsync(collector);
        await ToGuildAsync(guild.Id,
            new TaxCollectorMovementMessage { HireOrFire = true, BasicInfos = BasicOf(collector), PlayerName = player.Character.Name },
            new TaxCollectorMovementAddMessage { Informations = InformationsOf(collector) });
    }

    /// <summary>Hires a collector where the character is and pays for it, or says why not. The caller has the gate.</summary>
    private static Dofus2Collector? Hire(Dofus2Player player, Dofus2GuildMember member, Dofus2Guild guild, List<NetworkMessage> messages)
    {
        int subArea = Dofus2Maps.SubAreaOf(player.MapId);
        var own = Dofus2GuildStore.CollectorsOf(guild.Id);
        int refusal = !member.May(Dofus2GuildRules.HireCollector) ? NoRights
            : own.Count >= guild.MaxCollectors ? TooMany
            : !Dofus2Territories.TakesCollector(player.MapId) ? NotHere
            : own.Any(c => c.SubArea == subArea) || Dofus2GuildStore.CollectorOn(player.MapId) is not null ? AlreadyOne : 0;
        if (refusal != 0) { messages.Add(new TaxCollectorErrorMessage { Reason = refusal }); return null; }

        var now = DateTime.UtcNow;
        var delay = Dofus2GuildRules.HireDelay(guild.Level);
        if (Dofus2GuildStore.LastHire(guild.Id, subArea) is { } last && now - last < delay)
        {
            var again = (last + delay).ToLocalTime();
            messages.Add(Line(1, 167, $"{again.Hour}", $"{again.Minute:00}", $"{(int)delay.TotalMinutes}"));
            return null;
        }
        int cost = Dofus2GuildRules.HireCost(guild.Level);
        if (player.Progress.Kamas < cost) { messages.Add(new TaxCollectorErrorMessage { Reason = TooPoor }); return null; }
        messages.Add(Dofus2Commerce.Pay(player, -cost));
        messages.Add(Line(0, 46, $"{cost}"));
        var (first, name) = Dofus2GuildRules.Names();
        return Dofus2GuildStore.Hire(guild.Id, player.MapId, player.CellId, subArea, first, name, player.Character.Id, player.Character.Name, now);
    }

    // ----- talking to it --------------------------------------------------------------------------------------

    private static async Task TalkAsync(Dofus2Player player, int actorId)
    {
        if (CollectorAt(player, actorId) is not { } collector || InFight(collector) || IsBusy(player)
            || Dofus2GuildStore.Guild(collector.GuildId) is not { } guild) return;
        player.Dialog = TalkDialog;
        bool own = Dofus2GuildStore.Member(player.Character.Id)?.GuildId == guild.Id;
        TaxCollectorDialogQuestionBasicMessage question = own
            ? new TaxCollectorDialogQuestionExtendedMessage
            {
                MaxPods = (uint)guild.Pods, Prospecting = (uint)guild.Prospecting, Wisdom = (uint)guild.Wisdom,
                TaxCollectorsCount = (uint)Dofus2GuildStore.CollectorsOf(guild.Id).Count, TaxCollectorAttack = AttackDelay(collector),
                Kamas = (uint)collector.Kamas, Experience = collector.Experience, Pods = (uint)Dofus2Items.Weight(collector.Items),
                ItemsValue = (uint)Math.Min(ValueOf(collector), uint.MaxValue),
            }
            : new TaxCollectorDialogQuestionBasicMessage();
        question.GuildInfo = guild.Basic;
        await player.Connection.SendAsync(new NpcDialogCreationMessage { MapId = (int)player.MapId, NpcId = actorId }, question);
    }

    // ----- gathering ------------------------------------------------------------------------------------------

    /// <summary>
    /// The collector of a map takes its part of a fight won there, up to what it can carry: its own roll of the
    /// monsters' drops with the guild's prospecting, and experience for the guild. Returns its line of the results.
    /// </summary>
    internal static Task<FightResultListEntry?> GatherAsync(long mapId, IReadOnlyList<(int Monster, int Grade)> beaten, long experience)
    {
        if (Dofus2GuildStore.CollectorOn(mapId) is not { } collector || InFight(collector) || IsCollected(collector)
            || Dofus2GuildStore.Guild(collector.GuildId) is not { } guild) return Task.FromResult<FightResultListEntry?>(null);
        long gained = experience * (100 + guild.Wisdom) / 100 * GatheredPercent / 100;
        var kept = new Dictionary<int, int>();
        bool there = Dofus2Ledger.Together(() =>
        {
            // Its bag may have been opened, or taken away, since it was found.
            if (IsCollected(collector) || Dofus2GuildStore.Collector(collector.Id) is null) return false;
            Dofus2GuildStore.Keep(collector);
            int free = guild.Pods - Dofus2Items.Weight(collector.Items);
            foreach (var (gid, quantity) in Dofus2Inventory.Roll(guild.Prospecting, guild.Level, beaten))
            {
                int weight = Dofus2Items.Template(gid)?.Weight ?? 0;
                int taken = weight <= 0 ? quantity : Math.Min(quantity, Math.Max(0, free) / weight);
                if (taken <= 0 || Dofus2Items.Give(collector.Bag, collector.Items, gid, taken) is null) continue;
                free -= taken * weight;
                kept[gid] = taken;
            }
            collector.Experience += gained;
            Dofus2GuildStore.Save(collector);
            return true;
        });
        if (!there) return Task.FromResult<FightResultListEntry?>(null);
        return Task.FromResult<FightResultListEntry?>(new FightResultTaxCollectorListEntry
        {
            Outcome = GatheredOutcome, Id = ActorIdOf(collector), Alive = true, Level = (uint)guild.Level, GuildInfo = guild.Basic,
            ExperienceForGuild = (int)Math.Min(gained, int.MaxValue),
            Rewards = new FightLoot { Objects = [.. kept.SelectMany(l => new[] { (uint)l.Key, (uint)l.Value })] },
        });
    }

    /// <summary>FightOutcomeEnum.RESULT_TAX: the line of the results window under its own title.</summary>
    private const uint GatheredOutcome = 5;

    // ----- collecting -----------------------------------------------------------------------------------------

    private static bool IsCollecting(Dofus2Player player) => Collections.ContainsKey(player);

    private static async Task CollectAsync(Dofus2Player player, int actorId)
    {
        if (CollectorAt(player, actorId) is not { } collector) { await RefuseAsync(player, NotFound); return; }
        if (Dofus2GuildStore.Member(player.Character.Id) is not { } member || member.GuildId != collector.GuildId)
        {
            await RefuseAsync(player, NotOwned);
            return;
        }
        if (!member.May(Dofus2GuildRules.Collect) && !(member.May(Dofus2GuildRules.CollectOwn) && collector.HiredBy == player.Character.Id))
        {
            await RefuseAsync(player, NoRights);
            return;
        }
        if (InFight(collector) || IsBusy(player)) return;
        if (EntryMaps.TryGetValue(player, out long entry) && entry == player.MapId) { await SayAsync(player, 1, 120); return; }
        bool mine;
        lock (Collections) mine = !IsCollected(collector) && Collections.TryAdd(player, new Collection(collector, []));
        if (!mine) { await player.Connection.SendAsync(new ExchangeErrorMessage { ErrorType = Occupied }); return; }
        player.Dialog = ExchangeDialog;
        // The window opens on the exchange's type; the message after it only fills it.
        await player.Connection.SendAsync(new ExchangeStartedMessage { ExchangeType = 8 }); // ExchangeTypeEnum.TAXCOLLECTOR
        ExchangeStartOkTaxCollectorMessage held;
        lock (Dofus2Ledger.Gate)
            held = new ExchangeStartOkTaxCollectorMessage
            {
                CollectorId = ActorIdOf(collector), ObjectsInfos = [.. collector.Items.Select(i => i.ToObjectItem())], GoldInfo = (uint)collector.Kamas,
            };
        await player.Connection.SendAsync(held);
        await ShowCollectorAsync(collector);
    }

    /// <summary>Takes items out of the collector, all of them without a list, as many as the character can carry.</summary>
    private static async Task TakeAsync(Dofus2Player player, List<(long Uid, int Quantity)>? wanted, bool onlyKnown = false)
    {
        if (!Collections.TryGetValue(player, out var open)) return;
        var messages = new List<NetworkMessage>();
        var carriedOff = new List<(int Gid, int Quantity)>();
        bool heavy = false;
        Dofus2Ledger.Together(() =>
        {
            Dofus2GuildStore.Keep(open.Collector);
            var items = open.Collector.Items;
            wanted ??= items.Where(i => !onlyKnown || player.Inventory.Any(o => o.Gid == i.Gid)).Select(i => (i.Uid, i.Quantity)).ToList();
            int free = player.WeightMax - Dofus2Items.Weight(player.Inventory);
            foreach (var (uid, asked) in wanted)
            {
                if (items.FirstOrDefault(i => i.Uid == uid) is not { } item) continue;
                int weight = Dofus2Items.Template(item.Gid)?.Weight ?? 0, quantity = Math.Min(asked, item.Quantity);
                int carried = weight <= 0 ? quantity : Math.Min(quantity, Math.Max(0, free) / weight);
                heavy |= carried < quantity;
                if (carried <= 0) continue;
                free -= carried * weight;
                var (stack, created) = Dofus2Items.Receive(player.Character.Id, player.Inventory, item, carried);
                Dofus2Commerce.Take(items, item, carried);
                carriedOff.Add((item.Gid, carried));
                messages.Add(item.Quantity > 0 ? new StorageObjectUpdateMessage { Object = item.ToObjectItem() }
                    : new StorageObjectRemoveMessage { ObjectUID = (uint)item.Uid });
                messages.Add(created ? new ObjectAddedMessage { Object = stack.ToObjectItem() }
                    : new ObjectQuantityMessage { ObjectUID = (uint)stack.Uid, Quantity = (uint)stack.Quantity });
            }
        }, player);
        foreach (var (gid, quantity) in carriedOff) open.Taken[gid] = open.Taken.GetValueOrDefault(gid) + quantity;
        if (messages.Count > 0) messages.Add(Dofus2World.WeightOf(player));
        if (heavy) messages.Add(new ExchangeErrorMessage { ErrorType = Overloaded });
        if (messages.Count > 0) await player.Connection.SendAsync([.. messages]);
    }

    private static async Task TakeKamasAsync(Dofus2Player player, long wanted)
    {
        if (wanted <= 0 || !Collections.TryGetValue(player, out var open)) return;
        var collector = open.Collector;
        NetworkMessage[]? messages = Dofus2Ledger.Together(() =>
        {
            long taken = Math.Min(wanted, collector.Kamas);
            if (taken == 0) return null;
            Dofus2GuildStore.Keep(collector);
            collector.Kamas -= taken;
            Dofus2GuildStore.Save(collector);
            return (NetworkMessage[])[new StorageKamasUpdateMessage { KamasTotal = (int)collector.Kamas }, Dofus2Commerce.Pay(player, taken)];
        }, player);
        if (messages is not null) await player.Connection.SendAsync(messages);
    }

    /// <summary>The bag is closed: the collector goes with what is left in it, and its experience to the guild.</summary>
    private static async Task EndCollectingAsync(Dofus2Player player)
    {
        if (!Collections.TryRemove(player, out var done)) return;
        var collector = done.Collector;
        player.Dialog = 0;
        await player.Connection.SendAsync(new ExchangeLeaveMessage { DialogType = ExchangeDialog, Success = true });
        if (!Dofus2GuildStore.Remove(collector)) return;
        await HideCollectorAsync(collector);
        var place = BasicOf(collector);
        await ToGuildAsync(collector.GuildId,
            new ExchangeGuildTaxCollectorGetMessage
            {
                CollectorName = $"{Base36(collector.FirstName)},{Base36(collector.LastName)}", WorldX = place.WorldX, WorldY = place.WorldY,
                MapId = place.MapId, SubAreaId = place.SubAreaId, UserName = player.Character.Name, Experience = collector.Experience,
                // The client reads the item's template in the place of its unique id (ChatFrame).
                ObjectsInfos = [.. done.Taken.Select(t => new ObjectItemQuantity { ObjectUID = (uint)t.Key, Quantity = (uint)t.Value })],
            },
            new TaxCollectorMovementRemoveMessage { CollectorId = (int)collector.Id });
        if (Dofus2GuildStore.Guild(collector.GuildId) is { } guild) await GainAsync(guild, collector.Experience);
    }

    /// <summary>The client reads the collectors' two names in base 36, there and nowhere else.</summary>
    internal static string Base36(int value)
    {
        const string digits = "0123456789abcdefghijklmnopqrstuvwxyz";
        string text = "";
        do { text = digits[value % 36] + text; value /= 36; } while (value > 0);
        return text;
    }
}
