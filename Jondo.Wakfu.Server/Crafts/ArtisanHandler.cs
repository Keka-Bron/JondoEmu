using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Crafts;

/// <summary>The book of those who work for others: who is in it, and for what.</summary>
public sealed class ArtisanHandler(IWakfuCrafts store, Population population, Action<string> log)
{
    private const int OnePage = 13, MostLevel = 200;

    /// <summary>Under this instead of a craft goes whether the account is in the book.</summary>
    public const int Itself = 0;

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["ArtisansRequest"] = (client, body) => ListAsync(client, ArtisansRequest.Read(body));
        handlers["ArtisanRequest"] = (client, body) =>
        {
            if (client.Account is { } account)
                store.SetRule(account.Id, Itself, new ArtisanRule(ArtisanRequest.Read(body).Works, 0));
            return Task.CompletedTask;
        };
        handlers["ArtisanRulesRequest"] = (client, body) =>
        {
            Change(client, ArtisanRulesRequest.Read(body));
            return Task.CompletedTask;
        };
    }

    private void Change(WakfuConnection client, ArtisanRulesRequest asked)
    {
        if (client.Account is not { } account)
            return;
        IReadOnlyDictionary<int, ArtisanRule> rules = store.RulesOf(account.Id);
        foreach (var (craft, level, works) in asked.Rules.Where(rule => rule.Craft != Itself))
        {
            ArtisanRule old = rules.GetValueOrDefault(craft, new ArtisanRule(false, 0));
            store.SetRule(account.Id, craft, new ArtisanRule(works ?? old.Works, Math.Clamp(level ?? old.FromLevel, 0, MostLevel)));
        }
    }

    private Task ListAsync(WakfuConnection client, ArtisansRequest asked)
    {
        List<Artisan> all = [];
        foreach (WakfuConnection other in population.Everybody())
        {
            if (other is not { Account: { } account, Character: { } character } || store.RulesOf(account.Id) is not { } rules || !rules.GetValueOrDefault(Itself).Works)
                continue;
            ArtisanRule rule = rules.GetValueOrDefault(asked.Craft, new ArtisanRule(false, 0));
            int level = CraftExperience.LevelAt(store.Of(account.Id).GetValueOrDefault(asked.Craft));
            if (rule.Works && asked.Level >= rule.FromLevel && level >= asked.Level)
                all.Add(new Artisan(character.Name, other.Spoken, level, client.Guild.Id != 0 && other.Guild.Id == client.Guild.Id, other == client) { Fees = store.FeesOf(account.Id) });
        }

        int from = Math.Clamp(asked.From, 0, Math.Max(0, (all.Count - 1) / OnePage * OnePage));
        log($"{all.Count} can make {asked.Recipe}");
        return client.SendAsync(new Artisans(from, (all.Count + OnePage - 1) / OnePage, [.. all.OrderByDescending(one => one.Level).Skip(from).Take(OnePage)]));
    }
}
