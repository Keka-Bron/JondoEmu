using Jondo.Unity.Core;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Social;

namespace Jondo.Wakfu.Server.Companions;

/// <summary>The companions of the players: how they come, what they wear, and how they go along to fight.</summary>
public sealed class CompanionHandler(IWakfuCompanions store, IWakfuCharacters characters, IWakfuItems kept, ItemHandler items, PartyHandler parties, Action<string> log)
{
    private const int LongestName = 20;

    /// <summary>What a companion has places for.</summary>
    private static readonly HashSet<WornAt> Places =
    [
        WornAt.Head, WornAt.Shoulders, WornAt.Neck, WornAt.Chest, WornAt.LeftHand, WornAt.RightHand, WornAt.Belt, WornAt.Legs, WornAt.Back,
        WornAt.FirstWeapon, WornAt.SecondWeapon, WornAt.Accessory, WornAt.Pet,
    ];

    public Challengers? Challengers { get; set; }

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["CompanionFollowRequest"] = (client, body) => FollowAsync(client, CompanionRequest.Read(body).Uid);
        handlers["CompanionItemRequest"] = (client, body) => BecomeItemAsync(client, CompanionRequest.Read(body).Uid);
        handlers["CompanionNameRequest"] = (client, body) => NameAsync(client, CompanionNameRequest.Read(body));
        handlers["CompanionUndressRequest"] = (client, body) => UndressAsync(client, CompanionRequest.Read(body).Uid);
        handlers["CompanionWearRequest"] = (client, body) => WearAsync(client, CompanionWearRequest.Read(body));
    }

    private Companion? Find(WakfuConnection client, long uid) => client.Character is { } character ? store.Of(character.AccountId).FirstOrDefault(each => each.Uid == uid) : null;

    private IReadOnlyList<OwnedItem> WornBy(Companion companion) => kept.Of(companion.MemberId);

    /// <summary>What all the companions of a player wear, and how one of those things is kept once it has changed.</summary>
    public IEnumerable<OwnedItem> WornByAll(WakfuConnection client) => client.Character is { } character ? store.Of(character.AccountId).SelectMany(WornBy) : [];

    public void Keep(OwnedItem worn) => kept.Save([worn], []);

    private static IReadOnlyList<(int, ItemSheet)> SheetsOf(IEnumerable<OwnedItem> worn) => [.. worn.Select(item => (item.Place, item.Sheet))];

    private CompanionSheet SheetOf(WakfuConnection client, Companion companion)
    {
        IReadOnlyList<OwnedItem> worn = WornBy(companion);
        return new CompanionSheet(companion.Uid, companion.Kind, companion.Account, companion.Experience, companion.Name)
        {
            Health = Challengers?.Of(companion, client, worn)?.Health ?? 1, Worn = SheetsOf(worn),
        };
    }

    /// <summary>Tells a player whom it has.</summary>
    public async Task ArriveAsync(WakfuConnection client)
    {
        if (client.Character is not { } character || Challengers is null)
            return;
        await TellCompanyAsync(client);
        IReadOnlyList<Companion> all = store.Of(character.AccountId);
        if (all.Count > 0)
            await client.SendAsync(new CompanionList([.. all.Select(each => SheetOf(client, each))]));
    }

    /// <summary>Tells a player the levels of all that its account has.</summary>
    public Task TellCompanyAsync(WakfuConnection client)
    {
        if (client.Character is not { } character)
            return Task.CompletedTask;
        var owned = characters.Of(character.AccountId).ToDictionary(each => each.Id, each => Experience.LevelAt(each.Experience));
        return client.SendAsync(new Company(character.AccountId, character.Id, PointsOf(character.AccountId))
        {
            CharacterLevels = owned.ToDictionary(each => each.Key, each => LevelBracket.Told(each.Value)), Nation = character.Nation, GuildId = client.Guild.Id, GuildName = client.Guild.Name,
        });
    }

    /// <summary>The ranks there are for what an account has altogether.</summary>
    public IReadOnlyList<CompanyRank> Ranks { get; set; } = [];

    public int RankOf(long account) => CompanyRank.Of(Ranks, PointsOf(account));

    private int PointsOf(long account) => CompanyRank.OfCharacter * characters.Of(account).Sum(each => Experience.LevelAt(each.Experience))
        + CompanyRank.OfCompanion * store.Of(account).Sum(each => Experience.LevelAt(each.Experience));

    /// <summary>Whether a player could have a companion: of a kind that is one, and not there yet.</summary>
    public bool HasRoomFor(WakfuConnection client, int kind) =>
        client.Character is { } character && Challengers?.IsCompanion(kind) == true && store.Of(character.AccountId).All(each => each.Kind != kind);

    public async Task AddAsync(WakfuConnection client, int kind, long experience)
    {
        if (client.Character is not { } character)
            return;
        Companion companion = store.Add(character.AccountId, kind, experience, "");
        log($"character {character.Id} has companion {kind} now");
        await client.SendAsync(new CompanionArrives(SheetOf(client, companion)));
    }

    /// <summary>Puts a companion that wears nothing back into the item it came from.</summary>
    private async Task BecomeItemAsync(WakfuConnection client, long uid)
    {
        if (Find(client, uid) is not { } companion || client.Belongings is not { } belongings || items.IsBusy(client) || WornBy(companion).Count > 0 || belongings.FreePlaces < 1
            || items.Book?.Items.Values.FirstOrDefault(item => item.Actions.Any(action => action.Kind == ItemUses.Use.Companion && action.Values.FirstOrDefault() == $"{companion.Kind}")) is not { } item)
            return;
        await parties.StayAsync(client, companion.MemberId);
        store.Drop(uid);
        await client.SendAsync(new CompanionsLeft([.. store.Of(companion.Account).Select(each => SheetOf(client, each))]));
        await items.PutAsync(client, new OwnedItem(0, belongings.Owner, item.Id) { Companion = companion.Experience }, 1);
    }

    private async Task NameAsync(WakfuConnection client, CompanionNameRequest asked)
    {
        string name = asked.Name.Trim();
        if (Find(client, asked.Uid) is not { } companion || name.Length is 0 or > LongestName || !NameLetters.IsOneAlphabet(name) || !name.All(sign => char.IsLetter(sign) || sign is ' ' or '-' or '\''))
            return;
        store.Save(companion with { Name = name });
        await client.SendAsync(new CompanionNamed(asked.Uid, name));
    }

    private async Task WearAsync(WakfuConnection client, CompanionWearRequest asked)
    {
        if (Find(client, asked.Uid) is not { } companion || client is not { Character: { } character, Belongings: { } belongings } || items.IsBusy(client))
        {
            await client.SendAsync(new CompanionWears(asked.Uid, null, Incomplete: true));
            return;
        }

        IReadOnlyList<OwnedItem> before = WornBy(companion);
        Dictionary<int, long> wanted = before.ToDictionary(item => item.Place, item => item.Uid);
        foreach (var (position, item) in asked.Changes)
            if (item is { } uid && Places.Contains((WornAt)position))
                wanted[position] = uid;
            else
                wanted.Remove(position);
        IReadOnlyDictionary<int, long> worn = items.Wearable(companion.MemberId,
            uid => before.FirstOrDefault(item => item.Uid == uid) ?? (items.With(client, uid)?.Find(uid) is { Bag: > 0 } carried ? carried : null), wanted, companion.LevelWith(character.Experience));
        long[] off = [.. before.Select(item => item.Uid).Except(worn.Values)], on = [.. worn.Values.Except(before.Select(item => item.Uid))];
        if (off.Length > belongings.FreePlaces + on.Length)
        {
            await client.SendAsync(new CompanionWears(asked.Uid, null, Incomplete: true));
            return;
        }

        foreach (var (position, uid) in worn)
            if ((before.FirstOrDefault(item => item.Uid == uid) ?? await items.TakeOutAsync(client, uid)) is { } item)
                kept.Save([item with { Owner = companion.MemberId, Bag = OwnedItem.Worn, Place = position, Locked = false }], []);
        await GiveBackAsync(client, before.Where(item => off.Contains(item.Uid)));
        log($"companion {asked.Uid} wears {worn.Count} items");
        await client.SendAsync(new CompanionWears(asked.Uid, SheetsOf(WornBy(companion)), Incomplete: worn.Count < wanted.Count));
    }

    private async Task UndressAsync(WakfuConnection client, long uid)
    {
        if (Find(client, uid) is not { } companion || items.IsBusy(client) || client.Belongings is not { } belongings)
            return;
        IReadOnlyList<OwnedItem> worn = WornBy(companion);
        if (worn.Count > belongings.FreePlaces)
            return;
        await GiveBackAsync(client, worn);
        await client.SendAsync(new CompanionWears(uid, [], Incomplete: false));
    }

    private async Task GiveBackAsync(WakfuConnection client, IEnumerable<OwnedItem> worn)
    {
        foreach (OwnedItem item in worn)
        {
            kept.Save([], [item.Uid]);
            await items.PutAsync(client, item, item.Quantity);
        }
    }

    /// <summary>One of them goes along with its player from now on.</summary>
    /// <summary>Whether somebody lies dead: the client says that nobody can be added then (error.cantAddHero13).</summary>
    public Func<WakfuConnection, bool> IsDead { get; set; } = _ => false;

    /// <summary>By the client (tuto.companions), "you cannot add sidekicks to your group inside dungeons".</summary>
    private async Task FollowAsync(WakfuConnection client, long uid)
    {
        int error = Find(client, uid) is not { } companion ? FollowerAnswer.Unknown : items.IsBusy(client) ? FollowerAnswer.LeaderInFight
            : IsDead(client) ? FollowerAnswer.Dead : client.Run is not null ? FollowerAnswer.BadPlace
            : await parties.FollowAsync(client, companion.MemberId, PartyMember.Pack(SheetOf(client, companion)));
        await client.SendAsync(new FollowerAnswer(error));
    }

    /// <summary>One that went with its player when it left the game goes with it again.</summary>
    /// <returns>False when it is none of its companions.</returns>
    public async Task<bool> ComeBackAsync(WakfuConnection client, long member)
    {
        if (client.Character is not { } character || store.Of(character.AccountId).FirstOrDefault(each => each.MemberId == member) is not { } companion)
            return false;
        await parties.FollowAsync(client, member, PartyMember.Pack(SheetOf(client, companion)));
        return true;
    }

    /// <summary>Those who go to fight beside a player.</summary>
    public IReadOnlyList<Challenger> FightersOf(WakfuConnection client)
    {
        IReadOnlyList<long> following = parties.FollowersOf(client);
        return client.Character is not { } character || following.Count == 0 ? []
            : [.. store.Of(character.AccountId).Where(each => following.Contains(each.MemberId)).Select(each => Challengers?.Of(each, client, WornBy(each))).OfType<Challenger>()];
    }

    /// <summary>
    /// What a companion learns when its player learns so much. The client says it where one manages them (tuto.companions): "150% as much
    /// experience as you do", in the fights and in the environmental quests, and in no other.
    /// </summary>
    internal static long LearnsOf(long player) => player * 150 / 100;

    /// <summary>Its player has done well in an environmental quest: those that go with it learn too.</summary>
    public async Task LearnAsync(WakfuConnection client, long player)
    {
        if (client.Character is not { } character || player <= 0)
            return;
        IReadOnlyList<long> following = parties.FollowersOf(client);
        foreach (Companion each in store.Of(character.AccountId).Where(each => following.Contains(each.MemberId)).ToList())
            await EarnAsync(client, each.Uid, LearnsOf(player));
    }

    /// <summary>
    /// A companion learns from a fight, as far as the end of the level its player is at: it "can never reach a higher level than your
    /// character" (tuto.companions). One that has gone with another character knows more already, and keeps it.
    /// </summary>
    /// <returns>What it knew before, and what it has learnt.</returns>
    public async Task<(long Knew, long Learnt)> EarnAsync(WakfuConnection client, long uid, long earned)
    {
        if (Find(client, uid) is not { } companion || client.Character is not { } character)
            return (0, 0);
        long most = Experience.Of(Experience.LevelAt(character.Experience) + 1) - 1;
        earned = Math.Clamp(earned, 0, Math.Max(0, most - companion.Experience));
        if (earned > 0)
        {
            store.Save(companion with { Experience = companion.Experience + earned });
            await client.SendAsync(new CompanionLearns(companion.Uid, companion.Experience + earned));
        }

        return (companion.Experience, earned);
    }
}
