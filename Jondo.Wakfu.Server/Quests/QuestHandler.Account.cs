using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Quests;

/// <summary>Some rewards the client marks as of the account: the first of its characters that does the quest has them, and no other.</summary>
public sealed partial class QuestHandler
{
    /// <summary>What an account has had of them. The first time, what its characters had done before counts as well.</summary>
    private IReadOnlyList<AccountReward> RewardsOf(long account)
    {
        if (store.RewardsOf(account) is { } known)
            return known;
        if (Book is not { } book)
            return [];
        foreach (WakfuCharacter character in characters.Of(account))
            foreach (var (quest, at) in store.Of(character.Id).Finished)
                foreach (QuestReward reward in book.Quests.GetValueOrDefault(quest)?.Rewards.Where(each => each.OncePerAccount) ?? [])
                    store.Give(account, new AccountReward(reward.Id, character.Id, "", at));
        store.Give(account, new AccountReward(SqliteQuests.Looked, 0, "", Now));
        return store.RewardsOf(account) ?? [];
    }

    /// <summary>Whether a character gets a reward: one of the account, only when none of the others has had it.</summary>
    private async Task<bool> GetsAsync(Doer who, QuestReward reward)
    {
        if (!reward.OncePerAccount || who.Client.Account is not { } account)
            return true;
        AccountReward given = new(reward.Id, who.Character.Id, who.Character.Name, Now);
        if (!store.Give(account.Id, given))
        {
            log($"character {who.Character.Id}: its account has had reward {reward.Id} already");
            return false;
        }

        await who.SendAsync(new AccountRewards([given]));
        return true;
    }

    /// <summary>Tells who comes in what its account has had, for its journal to show it as taken.</summary>
    public async Task TellRewardsAsync(WakfuConnection client)
    {
        if (client is not { Account: { } account, IsSimulated: false } || RewardsOf(account.Id) is not { Count: > 0 } all)
            return;
        Dictionary<long, string> names = characters.Of(account.Id).ToDictionary(each => each.Id, each => each.Name);
        await client.SendAsync(new AccountRewards([.. all.Select(each => each with { Name = names.GetValueOrDefault(each.CharacterId, "") })]));
    }
}
