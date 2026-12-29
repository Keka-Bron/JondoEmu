using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Server.Builds;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;

namespace Jondo.Wakfu.Server.Quests;

/// <summary>Each character of a player has quests of its own, but what the player does counts for all those that are with it.</summary>
public sealed partial class QuestHandler
{
    /// <summary>Who a quest is of: the character a player leads, or one of the heroes that go along with it.</summary>
    private sealed class Doer(WakfuConnection client, WakfuCharacter? hero, QuestLog quests, ItemHandler items)
    {
        private readonly WakfuCharacter _first = hero ?? client.Character!;
        private readonly Lazy<Belongings?> _bags = new(() => hero is null ? client.Belongings : items.Of(hero));

        public WakfuConnection Client { get; } = client;
        public QuestLog Quests { get; } = quests;
        public bool IsHero => hero is not null;

        /// <summary>All those that are together as they were when this began: what one of them has just been given does not make the next one learn faster.</summary>
        public IReadOnlyList<WakfuCharacter> Before { get; init; } = [];

        /// <summary>It knows more as it goes on, and so it is another one each time.</summary>
        public WakfuCharacter Character
        {
            get => hero ?? Client.Character ?? _first;
            set => hero = value;
        }

        /// <summary>Whether its player still plays with it.</summary>
        public bool IsHere => IsHero || Client.Character?.Id == _first.Id;

        public Task SendAsync(IToClient message) => Client.SendAsync(message);

        public int Level => Experience.LevelAt(Character.Experience);
        public Belongings? Bags => _bags.Value;
        public CharacterBuilds? Builds => hero is null ? Client.Builds : items.BuildsOf(hero, Bags);
    }

    /// <summary>The heroes that are with a player, where it is.</summary>
    public Func<WakfuConnection, IReadOnlyList<WakfuCharacter>> HeroesOf { get; set; } = _ => [];

    /// <summary>Keeps what a hero has learned.</summary>
    public Func<WakfuConnection, long, long, long> HeroEarns { get; set; } = (_, _, _) => 0;

    /// <summary>A hero knows more than its party had been told.</summary>
    public Func<WakfuConnection, WakfuCharacter, Task> HeroWiser { get; set; } = (_, _) => Task.CompletedTask;

    private Doer? LeaderOf(WakfuConnection client) => client is { Character: not null, Quests: { } quests } ? new Doer(client, null, quests, items) : null;

    private IEnumerable<Doer> HeroesWith(WakfuConnection client)
    {
        if (Book is null)
            return [];
        IReadOnlyList<WakfuCharacter> team = TeamOf(client);
        return [.. team.Skip(1).Select(hero => new Doer(client, hero, client.HeroQuests.GetOrAdd(hero.Id, store.Of), items) { Before = team })];
    }

    private IEnumerable<Doer> DoersOf(WakfuConnection client) => LeaderOf(client) is { } leader ? [leader, .. HeroesWith(client)] : [];

    private IEnumerable<Doer> DoersOf(WakfuConnection client, Func<long, bool>? whose) => DoersOf(client).Where(who => whose?.Invoke(who.Character.Id) != false);

    /// <summary>The character a player leads, and then the heroes that are with it.</summary>
    internal IReadOnlyList<WakfuCharacter> TeamOf(WakfuConnection client) => client.Character is { } leader ? [leader, .. HeroesOf(client)] : [];

    /// <summary>
    /// Whether something that monsters only leave under conditions may fall to one of the characters of a player. Of those that are
    /// for a quest we know which one: only who is at it, and still wants some, gets it.
    /// </summary>
    internal bool MayFall(WakfuConnection client, long character, int item) => !content.Drops.TryGetValue(item, out string? when)
        || (DoersOf(client, id => id == character).FirstOrDefault() is { } who && QuestionsOf(who)?.Holds(when) == true);

    // Each monster rolls before any of the fight's rewards reach the bags.
    internal int LimitDrop(WakfuConnection client, long character, int item, int rolled)
    {
        if (!content.DropLimits.TryGetValue(item, out int limit))
            return rolled;
        var bags = DoersOf(client, id => id == character).FirstOrDefault()?.Bags;
        return bags is null ? 0 : RemainingDrop(limit, bags.Count(item), rolled);
    }

    internal static int RemainingDrop(int limit, int held, int rolled) => Math.Min(rolled, Math.Max(0, limit - held));

    /// <summary>
    /// What a story gives for a quest is for the heroes as well: such things are of each character, and no client can hand them over.
    /// Only for those the same step is open to, and who pay for it with their own when it asks for something.
    /// </summary>
    /// <param name="criterion">What the step asks for; without anything nobody can tell which of the heroes are at it.</param>
    internal async Task GiveHeroesAsync(WakfuConnection client, World.Deed deed, string criterion)
    {
        int[] kinds = [.. deed.Gives.Keys.Where(item => items.Book?.Items.GetValueOrDefault(item)?.IsForQuests == true)];
        if (kinds.Length == 0 || criterion.Length == 0)
            return;
        foreach (Doer hero in HeroesWith(client).Where(hero => QuestionsOf(hero)?.Holds(criterion) == true).ToArray())
        {
            if (deed.Pays > 0 || (deed.Takes.Count > 0 && !await HandOverAsync(hero, deed.Takes)))
                continue;
            foreach (int item in kinds)
                if (deed.Gives[item] - (deed.OnlyMissing ? hero.Bags?.Count(item) ?? 0 : 0) is > 0 and var missing)
                    await items.GiveToAsync(client, hero.Character.Id, item, missing);
        }
    }

    /// <summary>What each hero that is with a player answers for itself, by its number.</summary>
    internal IReadOnlyDictionary<long, T> AskHeroes<T>(WakfuConnection client, Func<PlayerQuestions, T> what)
    {
        Dictionary<long, T> answers = [];
        foreach (Doer hero in HeroesWith(client))
            if (QuestionsOf(hero) is { } questions)
                answers[hero.Character.Id] = what(questions);
        return answers;
    }
}
