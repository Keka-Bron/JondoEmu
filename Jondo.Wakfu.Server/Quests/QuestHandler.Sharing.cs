using System.Collections.Concurrent;
using Jondo.Wakfu.Protocol.Messages;

namespace Jondo.Wakfu.Server.Quests;

/// <summary>Quests that somebody offers to the rest of its party.</summary>
public sealed partial class QuestHandler
{
    /// <summary>What each has been offered: the quest, and by whom.</summary>
    private readonly ConcurrentDictionary<(WakfuConnection Client, int Quest), long> _offered = new();

    /// <summary>Those that go with somebody, itself included.</summary>
    public Func<WakfuConnection, IReadOnlyList<WakfuConnection>> PartyOf { get; set; } = client => [client];

    /// <summary>Offers a quest somebody is doing to the others of its party that can do it.</summary>
    private async Task ShareAsync(WakfuConnection client, int quest)
    {
        if (client.Character is not { } character || Book?.Quests.GetValueOrDefault(quest) is not { } what || QuestionsOf(client)?.IsRunning(quest) != true)
            return;
        List<long> offered = [];
        foreach (WakfuConnection other in PartyOf(client).Where(other => other != client))
        {
            if (other.Character is not { } friend || QuestionsOf(other) is not { } questions || questions.Has(quest) || !questions.Holds(what.When))
                continue;
            _offered[(other, quest)] = character.Id;
            offered.Add(friend.Id);
            await other.SendAsync(new QuestOffered(friend.Id, quest, character.Id));
        }

        await client.SendAsync(new QuestSharedWith(offered));
    }

    public bool IsShared(WakfuConnection client, QuestTakeRequest asked) => _offered.TryGetValue((client, asked.Quest), out long from) && from == asked.CharacterId;

    /// <summary>Somebody takes a quest it has been offered, or does not, and who offered it hears of it.</summary>
    public async Task AnswerAsync(WakfuConnection client, QuestTakeRequest asked)
    {
        if (!_offered.TryRemove((client, asked.Quest), out long from) || client.Character is not { } character)
            return;
        bool takes = asked.Takes && await StartAsync(client, asked.Quest);
        if (PartyOf(client).FirstOrDefault(other => other.Character?.Id == from) is { } friend)
            await friend.SendAsync(new QuestShareAnswered(asked.Quest, character.Id, takes));
    }

    /// <summary>Somebody has gone, with whatever it had been offered.</summary>
    public void Forget(WakfuConnection client)
    {
        foreach (var key in _offered.Keys.Where(key => key.Client == client))
            _offered.TryRemove(key, out _);
    }
}
