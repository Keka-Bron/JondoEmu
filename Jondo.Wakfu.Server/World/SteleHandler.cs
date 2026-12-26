using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;

namespace Jondo.Wakfu.Server.World;

/// <summary>A stele that has been woken: what it makes of the boss, and what the boss leaves for it.</summary>
public sealed record AwakeStele(int Id, IReadOnlyList<SteleTrial> Trials, IReadOnlyList<SteleReward> Rewards);

/// <summary>The steles of the dungeons: shows what each one can do, and wakes it for whoever pays.</summary>
public sealed class SteleHandler(ItemHandler items, Travels travels, Population population, Action<string> log)
{
    private const short Awake = 1;

    private IReadOnlyDictionary<int, Stele> _steles = new Dictionary<int, Stele>();

    public void UseClient(string folder) => _steles = Stele.All(folder);

    public void AddTo(Dictionary<string, WakfuHandler> handlers) =>
        handlers["SteleRequest"] = (client, body) => WakeAsync(client, SteleRequest.Read(body));

    public Task ShowAsync(WakfuConnection client) =>
        Beside(client) is not { } element || Of(element) is not { } stele ? Task.CompletedTask
            : client.SendAsync(SheetOf(stele, client.Run?.Stele));

    private WorldElement? Beside(WakfuConnection client) =>
        client.Character is null ? null : travels.Near(client).FirstOrDefault(element => element.Kind == ElementKind.Stele);

    private Stele? Of(WorldElement element) => int.TryParse(element.Parameter, out int id) ? _steles.GetValueOrDefault(id) : null;

    private static SteleSheet SheetOf(Stele stele, AwakeStele? awake)
    {
        SteleRewardSheet Sheet(SteleReward reward) => new(reward.Id, reward.Item, reward.Quantity, awake?.Rewards.Any(each => each.Id == reward.Id) == true);
        return new(stele.Id, [.. stele.Tiers.Select(tier => new SteleTierSheet(tier.Id, tier.Weight, [.. tier.Always.Select(Sheet)], [.. tier.Choose.Select(Sheet)]))],
            [.. (awake?.Trials ?? []).Select(trial => trial.Id)], awake is not null);
    }

    private async Task WakeAsync(WakfuConnection client, SteleRequest asked)
    {
        if (client is not { Character: { } character, Belongings: { } belongings, Run: { Stele: null } run } || items.IsBusy(client)
            || Beside(client) is not { } element || Of(element) is not { } stele || stele.Id != asked.SteleId
            || (stele.When.Contains("GetInstanceLevelMax") && !run.Competitive))
        {
            log($"character {client.Character?.Id} cannot wake stele {asked.SteleId}");
            return;
        }

        SteleTrial[] trials = [.. stele.Trials.Where(trial => asked.Trials.Contains(trial.Id))];
        int weight = trials.Sum(trial => trial.Weight);
        SteleReward[] rewards = [.. stele.Tiers.Where(tier => tier.Weight <= weight)
            .SelectMany(tier => tier.Always.Concat(tier.Choose.Where(reward => asked.Rewards.Contains(reward.Id)).Take(tier.Choices)))];
        if (trials.Length == 0 || stele.Prices.FirstOrDefault(price => belongings.Count(price.Item) >= price.Quantity) is not { Quantity: > 0 } paid)
            return;
        await items.TakeAsync(client, paid.Item, paid.Quantity);
        var awake = new AwakeStele(stele.Id, trials, rewards);
        ElementState now = Scenery.AsMade(element) with { State = Awake };
        log($"character {character.Id} wakes stele {stele.Id} with {string.Join(", ", trials.Select(trial => trial.State))}");
        foreach (WakfuConnection each in population.Everybody().Where(each => each.Character?.Place.IsWith(character.Place) == true))
        {
            if (each.Run is { } its)
                each.Run = its with { Stele = awake };
            await Population.TellAsync([(each, new ElementChanges(now))]);
        }

        await client.SendAsync(SheetOf(stele, awake));
    }
}
