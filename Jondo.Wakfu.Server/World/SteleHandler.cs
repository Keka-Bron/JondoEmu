using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;

namespace Jondo.Wakfu.Server.World;

/// <summary>A stele that has been woken: what it makes of the boss, and what the boss leaves for it.</summary>
public sealed record AwakeStele(int Id, IReadOnlyList<SteleTrial> Trials, IReadOnlyList<SteleReward> Rewards)
{
    internal int Extras { get; init; }
    internal static int BonusOf(int item) => item is >= 31676 and <= 31679 ? 10 * (item - 31675) : 0;
    internal int Bonus => Rewards.Sum(reward => BonusOf(reward.Item));

    /// <summary>How many of its steps have been reached by how hard it is made.</summary>
    internal int Tiers { get; init; }
    internal IEnumerable<SteleReward> Drops => Rewards.Where(reward => BonusOf(reward.Item) == 0);
}

/// <summary>The steles of the dungeons: shows what each one can do, and wakes it for whoever pays.</summary>
public sealed class SteleHandler(ItemHandler items, Travels travels, Population population, Action<string> log, TimeProvider? clock = null)
{
    private const short Awake = 1;

    /// <summary>Keeps how something is in a copy of a world, for whoever comes near it later.</summary>
    public Action<Place, ElementState> Keep { get; init; } = (_, _) => { };

    private IReadOnlyDictionary<int, Stele> _steles = new Dictionary<int, Stele>();

    public void UseClient(string folder) => _steles = Stele.All(folder);

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["SteleRequest"] = (client, body) => WakeAsync(client, SteleRequest.Read(body));
        // The window of a dungeon asks from anywhere for what its stele has this month; whoever is not beside it only gets to look.
        handlers["StelePreviewRequest"] = (client, body) => _steles.TryGetValue(body.Int(), out Stele? stele) ? client.SendAsync(SheetOf(OfMonth(stele), null)) : Task.CompletedTask;
    }

    public Task ShowAsync(WakfuConnection client) =>
        Beside(client) is not { } element || Of(element) is not { } stele ? Task.CompletedTask
            : client.SendAsync(SheetOf(stele, client.Run?.Stele));

    private WorldElement? Beside(WakfuConnection client) =>
        client.Character is null ? null : travels.Near(client).FirstOrDefault(element => element.Kind == ElementKind.Stele);

    private Stele? Of(WorldElement element) => int.TryParse(element.Parameter, out int id) && _steles.TryGetValue(id, out var stele)
        ? OfMonth(stele) : null;

    private Stele OfMonth(Stele stele) => Monthly(stele, (clock ?? TimeProvider.System).GetUtcNow());

    // Share one reproducible layout across instances. The official monthly seed is not public.
    internal static Stele Monthly(Stele stele, DateTimeOffset date)
    {
        if (!stele.Rotates || stele.Tiers.Count < 2)
            return stele;
        // The pool of a stele has just as many as all its tiers show together: it is dealt among them.
        var pool = stele.Pool.DistinctBy(reward => reward.Id).OrderBy(reward => reward.Id).ToArray();
        if (pool.Length < stele.Tiers.Count)
            return stele;
        var month = GameCalendar.Day(date);
        var random = new Random((month.Year * 12 + month.Month) * 1009 + stele.Id);
        random.Shuffle(pool);
        var tiers = stele.Tiers.OrderBy(tier => tier.Weight).ToArray();
        return stele with { Tiers = tiers.Select((tier, index) => tier with
        {
            Choose = pool.Where((_, at) => at % tiers.Length == index).Take(tier.Choices).ToArray(),
        }).ToArray() };
    }

    internal static SteleSheet SheetOf(Stele stele, AwakeStele? awake)
    {
        SteleRewardSheet Sheet(SteleReward reward) => new(reward.Id, reward.Item, reward.Quantity, awake?.Rewards.Any(each => each.Id == reward.Id) == true);
        return new(stele.Id, [.. stele.Tiers.Select(tier => new SteleTierSheet(tier.Id, tier.Weight, Always: [.. tier.Always.Select(Sheet)], Choose: [.. tier.Choose.Select(Sheet)]))],
            [.. (awake?.Trials ?? []).Select(trial => trial.Id)], awake is not null);
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<(long World, long Copy), byte> _waking = new();

    internal static AwakeStele? Select(Stele stele, SteleRequest asked)
    {
        if (asked.SteleId != stele.Id || asked.Trials.Count == 0
            || asked.Trials.Distinct().Count() != asked.Trials.Count
            || asked.Rewards.Distinct().Count() != asked.Rewards.Count)
            return null;
        SteleTrial[] trials = [.. stele.Trials.Where(trial => asked.Trials.Contains(trial.Id))];
        if (trials.Length != asked.Trials.Count)
            return null;
        int weight = trials.Sum(trial => trial.Weight);
        var tiers = stele.Tiers.Where(tier => tier.Weight <= weight).OrderByDescending(tier => tier.Weight).ToArray();
        if (tiers.Length == 0)
            return null;
        List<SteleReward> rewards = [];
        HashSet<int> chosen = [];
        foreach (var tier in tiers)
        {
            var picks = tier.Choose.Where(reward => asked.Rewards.Contains(reward.Id)).ToArray();
            if ((tier.Choose.Count > 0 && picks.Length == 0) || picks.Length > tier.Choices || picks.Any(pick => !chosen.Add(pick.Id)))
                return null;
            rewards.AddRange(tier.Always);
            rewards.AddRange(picks);
        }
        return chosen.Count == asked.Rewards.Count ? new AwakeStele(stele.Id, trials, rewards)
        {
            Tiers = tiers.Length, Extras = chosen.Count - tiers.Count(tier => tier.Choose.Count > 0),
        } : null;
    }

    internal static Dictionary<int, int>? Cost(Stele stele, int extras)
    {
        if (stele.Prices.Count == 0 || (extras > 0 && stele.Prices.Count < 2))
            return null;
        var activation = stele.Prices[0];
        Dictionary<int, int> cost = new() { [activation.Item] = activation.Quantity };
        if (extras > 0)
        {
            var extra = stele.Prices[1];
            long total = cost.GetValueOrDefault(extra.Item) + (long)extra.Quantity * extras;
            if (total is <= 0 or > int.MaxValue)
                return null;
            cost[extra.Item] = (int)total;
        }
        return cost;
    }

    /// <summary>What its row asks of the run, and nothing else: only those of the competitive dungeons ask for a level.</summary>
    internal static bool Accepts(Stele stele, DungeonRun run) => stele.When.Trim() switch
    {
        "" => true,
        "GetInstanceLevelMax() > 0" => run.Competitive,
        _ => false,
    };

    private async Task WakeAsync(WakfuConnection client, SteleRequest asked)
    {
        if (client is not { Character: { } character, Belongings: { } belongings, Run: { Stele: null } run } || items.IsBusy(client)
            || Beside(client) is not { } element || Of(element) is not { } stele || stele.Id != asked.SteleId
            || !Accepts(stele, run) || travels.Fighting(client)
            || run.Dungeon.World != character.Place.World)
        {
            log($"character {client.Character?.Id} cannot wake stele {asked.SteleId}");
            return;
        }

        var key = (character.Place.World, character.Place.Copy);
        if (!_waking.TryAdd(key, 0))
            return;
        try
        {
            if (client.Run != run || Select(stele, asked) is not { } awake
                || Cost(stele, awake.Extras) is not { } cost
                || cost.Any(price => price.Value <= 0 || belongings.Count(price.Key) < price.Value))
                return;
            List<ItemChange> changes = [];
            foreach (var (item, quantity) in cost)
            {
                if (belongings.Take(item, quantity) is not { } paid)
                    return;
                changes.AddRange(paid);
            }
            ElementState now = Scenery.AsMade(element) with { State = Awake };
            var players = population.Everybody().Where(each => each.Character?.Place.IsWith(character.Place) == true
                && each.Run?.Dungeon.Id == run.Dungeon.Id).ToArray();
            foreach (var each in players)
                each.ChangeRun(own => own.Dungeon.Id == run.Dungeon.Id ? own with { Stele = awake } : null);
            Keep(character.Place, now);
            await Population.TellAsync([(client, new InventoryChanges(changes, Announced: true))]);
            log($"character {character.Id} wakes stele {stele.Id}");
            await Population.TellAsync(players.Select(each => (each, (IToClient)new ElementChanges(now))));
            await Population.TellAsync(players.Select(each => (each, (IToClient)SheetOf(stele, awake))));
        }
        finally
        {
            _waking.TryRemove(key, out _);
        }
    }
}
