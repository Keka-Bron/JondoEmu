using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Jondo.Unity.Core;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Social;

/// <summary>The guilds: who founds them, who is in them, what each rank may do and what they learn.</summary>
public sealed partial class GuildHandler : IAsyncDisposable
{
    /// <summary>What founding one takes, and what changing its name or its blazon does.</summary>
    private const int Charter = 16942, NewBlazon = 25100, NewName = 25101;

    private const int MostMembers = 200, MostRanks = 15, LongestRank = 16, LongestText = 500, OnePage = 9;
    private const long AllRights = 0xFFF_FFFE;

    /// <summary>The numbers of the ranks of a guild follow its own.</summary>
    private const long RanksEach = 1_000;

    private static readonly TimeSpan BetweenLooks = TimeSpan.FromSeconds(20);

    private readonly IWakfuGuilds _store;
    private readonly ItemHandler _items;
    private readonly Population _population;
    private readonly TimeProvider _clock;
    private readonly Action<string> _log;
    private readonly Lock _gate = new();
    private readonly Dictionary<long, Guild> _guilds;
    private readonly ConditionalWeakTable<WakfuConnection, Asked> _asked = [];

    private sealed record Asked(long Guild, WakfuConnection By);
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _learning;
    private long _last;

    public GuildHandler(IWakfuGuilds store, ItemHandler items, Population population, TimeProvider clock, Action<string> log)
    {
        (_store, _items, _population, _clock, _log) = (store, items, population, clock, log);
        _guilds = store.All().Select(guild => guild with { Members = [.. guild.Members.Select(member => member with { Online = false })] }).ToDictionary(guild => guild.Id);
        _last = _guilds.Keys.DefaultIfEmpty().Max();
        _learning = LearnAsync();
    }

    private long Now => _clock.GetUtcNow().ToUnixTimeMilliseconds();

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["FoundGuildRequest"] = (client, body) => FoundAsync(client, FoundGuildRequest.Read(body));
        handlers["GuildMoodRequest"] = (client, body) =>
        {
            byte mood = body.Byte();
            if (client.Character is not { } character || Of(client) is not { } guild || guild.Member(character.Id) is not { } member)
                return Task.CompletedTask;
            member = member with { Mood = mood };
            return ChangeAsync(guild.With(member), new GuildMemberChanged(member));
        };
        handlers["GuildInviteRequest"] = (client, body) => InviteAsync(client, body.ShortText());
        handlers["GuildAnswerRequest"] = (client, body) => AnswerAsync(client, body.Bool());
        handlers["GuildExcludeRequest"] = (client, body) => ExcludeAsync(client, body.Long());
        handlers["GuildDisbandRequest"] = (client, _) => DisbandAsync(client);
        handlers["GuildGiveRankRequest"] = (client, body) => GiveRankAsync(client, body.Long(), body.Long());
        handlers["GuildAddRankRequest"] = (client, body) => AddRankAsync(client, body.ShortText(), body.Long());
        handlers["GuildRemoveRankRequest"] = (client, body) => RemoveRankAsync(client, body.Long());
        handlers["GuildChangeRankRequest"] = (client, body) => ChangeRankAsync(client, body.Long(), body.Long(), body.ShortText());
        handlers["GuildMoveRankRequest"] = (client, body) => MoveRankAsync(client, body.Long(), body.Short());
        handlers["GuildDescriptionRequest"] = (client, body) => SayAsync(client, GuildRight.ChangeDescription, body.LongText(),
            (guild, text) => guild with { Description = text }, text => new GuildDescriptionChanged(text));
        handlers["GuildMessageRequest"] = (client, body) => SayAsync(client, GuildRight.ChangeMessage, body.LongText(),
            (guild, text) => guild with { Message = text }, text => new GuildMessageChanged(text));
        handlers["GuildBonusRequest"] = (client, body) => BuyAsync(client, body.Int());
        handlers["GuildLevelRequest"] = (client, body) => BuyAsync(client, body.Int());
        handlers["GuildBlazonRequest"] = (client, body) => RepaintAsync(client, body.Long());
        handlers["GuildNameRequest"] = (client, body) => RenameAsync(client, body.LongText());
        handlers["GuildOpenRequest"] = (_, _) => Task.CompletedTask;                     // its client already has all of it
        handlers["GuildListRequest"] = (client, body) => ListAsync(client, body.Byte(), body.Short());
        handlers["GuildChatRequest"] = (client, body) =>
        {
            body.Long();                                 // its guild
            return Of(client) is { } guild ? ChatHandler.SayAsync(client, ChatRequest.Read(body), (from, text) => new GuildChat(from, text), Here(guild)) : Task.CompletedTask;
        };
    }

    public Guild? Of(WakfuConnection client) => client.Character is { } character ? Of(character.Id) : null;

    public Guild? Of(long character)
    {
        lock (_gate)
            return _guilds.Values.FirstOrDefault(guild => guild.Member(character) is not null);
    }

    public IReadOnlyList<Guild> All
    {
        get
        {
            lock (_gate)
                return [.. _guilds.Values];
        }
    }

    public Guild? Find(long id)
    {
        lock (_gate)
            return _guilds.GetValueOrDefault(id);
    }

    /// <summary>The members who are playing.</summary>
    private IReadOnlyList<WakfuConnection> Here(Guild guild) => [.. _population.Everybody().Where(each => each.Character is { } who && guild.Member(who.Id) is not null)];

    /// <summary>The effects on whoever is in a guild of what it has learnt.</summary>
    public IReadOnlyList<int> EffectsOn(long character) =>
        Of(character) is { } guild ? [.. guild.Bonuses.Where(each => each.Active > 0).Select(each => GuildBonus.All.GetValueOrDefault(each.Id)).Where(each => each?.Kind == GuildBonusKind.Member).Select(each => each!.Value)] : [];

    private GuildMemberSheet SheetOf(WakfuConnection client, long rank) =>
        Fresh(client, new GuildMemberSheet(client.Character!.Id, client.Character.AccountId, client.Character.Name, rank, 0, 0, client.Character.Breed, true));

    private GuildMemberSheet Fresh(WakfuConnection client, GuildMemberSheet member) => member with
    {
        Name = client.Character!.Name, Experience = client.Character.Experience, Breed = client.Character.Breed, Nation = client.Character.Nation,
        Online = true, Languages = client.Spoken.Languages, Community = client.Spoken.Community, LastSeen = Now,
    };

    /// <summary>Some changes for the members, with their times by the clock of their clients: what is learnt would take a year more once that one goes round.</summary>
    private IToClient NewsOf(long guild, IReadOnlyList<GuildChange> changes)
    {
        DateTimeOffset now = _clock.GetUtcNow();
        long ahead = Guild.Ahead(now, GameTime(now.UtcDateTime));
        return new GuildNews(guild, [.. changes.Select(change => change switch
        {
            GuildBonusAdded added => added with { Bonus = added.Bonus.Later(ahead) },
            GuildBonusChanged changed => changed with { Bonus = changed.Bonus.Later(ahead) },
            GuildMemberAdded added => added with { Member = added.Member.Later(ahead) },
            GuildMemberChanged changed => changed with { Member = changed.Member.Later(ahead) },
            _ => change,
        })]);
    }

    /// <summary>Keeps a guild as it is after a change, and tells its members what it was.</summary>
    private async Task ChangeAsync(Guild guild, params IReadOnlyList<GuildChange> changes)
    {
        lock (_gate)
        {
            // A roster update prepared before an award must not revert the treasury.
            if (_guilds.TryGetValue(guild.Id, out var latest))
            {
                if (changes.OfType<GuildBonusAdded>().FirstOrDefault()?.Bonus is { } purchase)
                {
                    int cost = GuildBonus.All[purchase.Id].Cost;
                    if (latest.Bonuses.Any(b => b.Id == purchase.Id) || latest.Points < cost
                        || latest.Bonuses.Count(b => b.Active == 0) >= (Has(latest, GuildBonusKind.TwoAtOnce) ? 2 : 1))
                        return;
                    guild = latest.With(purchase) with { Points = latest.Points - cost };
                }
                else
                    guild = guild with { Points = latest.Points };
                guild = guild with
                {
                    Kamas = latest.Kamas, MoneyMoves = latest.MoneyMoves, Moves = latest.Moves,
                    TotalPoints = latest.TotalPoints, WeekStart = latest.WeekStart, EarnedThisWeek = latest.EarnedThisWeek,
                    Members = [.. guild.Members.Select(m => latest.Member(m.Id) is { } current ? m with { Points = current.Points } : m)],
                };
            }
            _store.Save(guild);
            _guilds[guild.Id] = guild;
        }
        IReadOnlyList<WakfuConnection> here = Here(guild);
        if (changes.Count > 0)
            await Population.TellAsync(here.Select(each => (each, NewsOf(guild.Id, changes))));
        if (changes.Any(change => change is GuildLevelChanged or GuildNameChanged or GuildBlazonChanged))
            foreach (WakfuConnection member in here)
                await ShowAsync(member, guild);
    }

    /// <summary>Keeps something of a guild that is no news for its members.</summary>
    internal bool Transfer(long id, long character, long account, GuildMoneyMove move, int remembered)
    {
        lock (_gate)
        {
            long amount = move.Kamas;
            if (!_guilds.TryGetValue(id, out var guild) || guild.Member(character)?.Account != account
                || amount is 0 or long.MinValue || amount < 0 && (!guild.May(character, GuildRight.TakeMoney) || guild.Kamas < -amount)
                || amount > 0 && guild.Kamas > long.MaxValue - amount)
                return false;
            var next = guild with { Kamas = guild.Kamas + amount, MoneyMoves = [move, .. guild.MoneyMoves.Take(remembered - 1)] };
            if (!_store.Transfer(next, account, amount))
                return false;
            _guilds[id] = next;
            return true;
        }
    }

    public Task KeepAsync(long id, Func<Guild, Guild> how)
    {
        Guild guild;
        lock (_gate)
        {
            if (!_guilds.TryGetValue(id, out Guild? was))
                return Task.CompletedTask;
            guild = how(was);
            _store.Save(guild);
            _guilds[id] = guild;
        }

        return Task.CompletedTask;
    }

    /// <summary>Those around see the guild of somebody, or that it has none.</summary>
    private Task ShowAsync(WakfuConnection client, Guild? guild)
    {
        client.Guild = guild?.Mark ?? GuildMark.None;
        return client.Character is not { } character ? Task.CompletedTask
            : Population.TellAsync(_population.Around(client).Where(each => each != client).Select(each => (each, (IToClient)new GuildSeen(character.Id, character.Nation, client.Guild) { Rank = RankOf(character) })));
    }

    /// <summary>What somebody is in the government of its nation; 0 for nothing.</summary>
    public Func<Characters.WakfuCharacter, long> RankOf { get; set; } = _ => 0;

    /// <summary>What a character is against others, and the orbs it has.</summary>
    public Func<long, (byte Rank, long Orbs)> WorthOf { get; set; } = _ => default;

    /// <summary>What it did at the last election of its nation.</summary>
    public Func<Characters.WakfuCharacter, Ballot> BallotOf { get; set; } = _ => default;

    /// <summary>Somebody is of another nation now, which goes with its guild.</summary>
    public async Task ShowNationAsync(WakfuConnection client)
    {
        await GiveAllAsync(client, Of(client));
        await ShowAsync(client, Of(client));
    }

    private Task GiveAllAsync(WakfuConnection client, Guild? guild) => client.Character is { } character ? GiveAllAsync(client, character, guild) : Task.CompletedTask;

    private async Task GiveAllAsync(WakfuConnection client, Characters.WakfuCharacter character, Guild? guild)
    {
        DateTimeOffset now = _clock.GetUtcNow();
        await client.SendAsync(new OwnGuild(character.Id, character.Nation, guild?.SheetAt(now, GameTime(now.UtcDateTime), client.Language)) { Rank = RankOf(character), Ballot = BallotOf(character), Worth = WorthOf(character.Id) });
        await TellEffectsAsync(client);
    }

    /// <summary>Tells a player what its guild does now for each of its characters, when it is not what its client knows. In a fight that changes nothing: it is told after it.</summary>
    public async Task TellEffectsAsync(WakfuConnection client)
    {
        if (client.Character is not { } own || IsFighting(client))
            return;
        bool any = false;
        foreach (Characters.WakfuCharacter each in HeroesOf(client).Prepend(own))
        {
            IReadOnlyList<int> now = EffectsOn(each.Id);
            if (!client.FromGuild.TryGetValue(each.Id, out var known) || known.SequenceEqual(now))
                continue;
            (any, client.FromGuild[each.Id]) = (true, now);
            await client.SendAsync(new GuildEffects(each.Id, now));
        }

        if (any)
            await HealAsync(client);
    }

    public Func<WakfuConnection, bool> IsFighting { get; set; } = _ => false;

    /// <summary>Gives the characters of a player all the health that they can have now.</summary>
    public Func<WakfuConnection, Task> HealAsync { get; set; } = _ => Task.CompletedTask;

    /// <summary>The moment as the clock the client was given counts it.</summary>
    public Func<DateTime, DateTime> GameTime { get; set; } = now => now;

    /// <summary>The heroes that go with a player.</summary>
    public Func<WakfuConnection, IReadOnlyList<Characters.WakfuCharacter>> HeroesOf { get; set; } = _ => [];

    /// <summary>Somebody has just come in: it gets its guild, and the others hear of it.</summary>
    public async Task ArriveAsync(WakfuConnection client)
    {
        if (client.Greeted || client.Character is not { } character)
            return;
        if (Of(client) is not { } guild)
        {
            if (RankOf(character) != 0)
                await GiveAllAsync(client, null);        // its rank goes with it
            return;
        }

        GuildMemberSheet member = Fresh(client, guild.Member(character.Id)!);
        client.Guild = guild.Mark;
        await GiveAllAsync(client, guild.With(member));
        await ShowMemberAsync(client);
    }

    /// <summary>Gives a player the guild of its character, or the word that it has none.</summary>
    public Task GiveAsync(WakfuConnection client) =>
        GiveAllAsync(client, Of(client) is { } guild ? guild.With(Fresh(client, guild.Member(client.Character!.Id)!)) : null);

    /// <summary>The guild of somebody hears that it is there.</summary>
    public async Task ShowMemberAsync(WakfuConnection client)
    {
        if (Of(client) is { } guild && Fresh(client, guild.Member(client.Character!.Id)!) is var member)
            await ChangeAsync(guild.With(member), new GuildMemberChanged(member));
    }

    public async Task LeaveAsync(WakfuConnection client)
    {
        if (client.Character is not { } character || Of(client) is not { } guild)
            return;
        GuildMemberSheet member = Fresh(client, guild.Member(character.Id)!) with { Online = false };
        await ChangeAsync(guild.With(member), new GuildMemberChanged(member));
    }

    [GeneratedRegex(@"^\p{L}[\p{L}' -]{1,28}\p{L}$")]
    private static partial Regex GoodName();

    private GuildProblem Check(string name, long except = 0)
    {
        if (!GoodName().IsMatch(name) || !NameLetters.IsOneAlphabet(name))
            return GuildProblem.WrongName;
        lock (_gate)
            return _guilds.Values.Any(guild => guild.Id != except && NameLetters.IsAlike(guild.Name, name)) ? GuildProblem.NameTaken : GuildProblem.None;
    }

    private bool IsPainted(long blazon)
    {
        lock (_gate)
            return _guilds.Values.Any(guild => guild.Blazon == blazon);
    }

    private async Task FoundAsync(WakfuConnection client, FoundGuildRequest asked)
    {
        if (client.Character is not { } character || client.Belongings is not { } belongings)
            return;
        string name = asked.Name.Trim();
        GuildProblem problem = Of(client) is not null ? GuildProblem.AlreadyInGuild : Check(name) is var bad and not GuildProblem.None ? bad
            : IsPainted(asked.Blazon) ? GuildProblem.BlazonTaken
            : belongings.Count(Charter) == 0 ? GuildProblem.NoItem : GuildProblem.None;          // the item says that it is free with it
        if (problem != GuildProblem.None)
        {
            await client.SendAsync(new GuildError(problem));
            return;
        }

        await _items.TakeAsync(client, Charter, 1);
        long id = Interlocked.Increment(ref _last), ranks = id * RanksEach;
        var guild = new Guild(id, name, asked.Blazon)
        {
            Ranks = [new GuildRankSheet(ranks + 1, Short(asked.FirstRank), AllRights, 0), new GuildRankSheet(ranks + 2, Short(asked.LastRank), 0, 1)],
            Members = [SheetOf(client, ranks + 1)],
        };
        await ChangeAsync(guild);
        await client.SendAsync(new GuildCreated(name));
        await GiveAllAsync(client, guild);
        await ShowAsync(client, guild);
        _log($"character {character.Id} founds guild {id}");
    }

    private static string Short(string rank) => rank.Trim() is var name && name.Length <= LongestRank ? name : name[..LongestRank];

    private static int RoomIn(Guild guild) =>
        MostMembers + guild.Bonuses.Where(each => each.Active > 0).Select(each => GuildBonus.All.GetValueOrDefault(each.Id)).Where(each => each?.Kind == GuildBonusKind.MoreMembers).Sum(each => each!.Value);

    private async Task InviteAsync(WakfuConnection client, string name)
    {
        if (client.Character is not { } character || Of(client) is not { } guild || !guild.May(character.Id, GuildRight.AddMember) || guild.Members.Count >= RoomIn(guild))
            return;
        if (HeroesOf(client).FirstOrDefault(each => string.Equals(each.Name, name, StringComparison.OrdinalIgnoreCase)) is { } hero)
        {
            await JoinAsync(client, hero, guild);
            return;
        }

        if (_population.Named(name) is not { } other || other == client || other.StaffMode)
        {
            await client.SendAsync(new GuildError(GuildProblem.NotFound));
            return;
        }

        if (Of(other) is not null)
        {
            await client.SendAsync(new GuildError(GuildProblem.OtherInGuild));
            return;
        }

        if (_asked.TryGetValue(other, out _))
        {
            await client.SendAsync(new GuildError(GuildProblem.OtherAsked));
            return;
        }

        _asked.Add(other, new Asked(guild.Id, client));
        await other.SendAsync(new GuildInvitation(character.Name, guild.Name));
    }

    /// <summary>A hero comes in by the word of who plays it: there is nobody else to ask.</summary>
    private async Task JoinAsync(WakfuConnection client, Characters.WakfuCharacter hero, Guild guild)
    {
        if (Of(hero.Id) is not null)
        {
            await client.SendAsync(new GuildError(GuildProblem.OtherInGuild));
            return;
        }

        var member = new GuildMemberSheet(hero.Id, hero.AccountId, hero.Name, guild.FirstRank, 0, hero.Experience, hero.Breed, false) { Nation = hero.Nation, LastSeen = Now };
        await ChangeAsync(guild.With(member), new GuildMemberAdded(member));
        await GiveAllAsync(client, hero, Of(hero.Id));
        _log($"character {hero.Id}, a hero, joins guild {guild.Id}");
    }

    private async Task AnswerAsync(WakfuConnection client, bool yes)
    {
        if (!_asked.TryGetValue(client, out Asked? asked))
            return;
        _asked.Remove(client);
        Guild? guild;
        lock (_gate)
            guild = _guilds.GetValueOrDefault(asked.Guild);
        if (!yes && client.Character is { } who && asked.By.Character is not null)
            await asked.By.SendAsync(new GuildInvitationDeclined(who.Name));
        if (!yes || guild is null || Of(client) is not null || guild.Members.Count >= RoomIn(guild))
            return;
        GuildMemberSheet member = SheetOf(client, guild.FirstRank);
        await ChangeAsync(guild, new GuildMemberAdded(member));
        guild = guild.With(member);
        await ChangeAsync(guild);
        await GiveAllAsync(client, guild);
        await client.SendAsync(new GuildRankOfCharacter(member.Id, guild.Id, member.Rank));
        await ShowAsync(client, guild);
        _log($"character {member.Id} joins guild {guild.Id}");
    }

    /// <summary>Puts a member out, or lets it go by itself; the master cannot go while there is somebody else.</summary>
    private async Task ExcludeAsync(WakfuConnection client, long who)
    {
        if (client.Character is not { } character || Of(client) is not { } guild || guild.Member(who) is not { } member)
            return;
        if (who == character.Id ? member.Rank == guild.MasterRank : !guild.May(character.Id, GuildRight.RemoveMember, who))
        {
            if (who == character.Id && guild.Members.Count == 1)
                await DisbandAsync(client);
            return;
        }

        WakfuConnection? gone = _population.Everybody().FirstOrDefault(each => each.Character?.Id == who);
        await ChangeAsync(guild with { Members = [.. guild.Members.Where(each => each.Id != who)] }, new GuildMemberGone(who));
        if (gone is not null)
            await OutAsync(gone, new GuildLeft(guild.Name, who));
    }

    private async Task OutAsync(WakfuConnection client, IToClient why)
    {
        await client.SendAsync(why);
        await client.SendAsync(new GuildRankOfCharacter(client.Character!.Id, 0, 0));
        await GiveAllAsync(client, null);
        await ShowAsync(client, null);
    }

    private async Task DisbandAsync(WakfuConnection client)
    {
        if (client.Character is not { } character || Of(client) is not { } guild || guild.Member(character.Id)!.Rank != guild.MasterRank)
            return;
        IReadOnlyList<WakfuConnection> here = Here(guild);
        lock (_gate)
            _guilds.Remove(guild.Id);
        _store.Delete(guild.Id);
        foreach (WakfuConnection member in here)
            await OutAsync(member, new GuildDisbanded(guild.Name, member.Character!.Id));
        _log($"guild {guild.Id} is no more");
    }

    private async Task GiveRankAsync(WakfuConnection client, long who, long rank)
    {
        if (client.Character is not { } character || Of(client) is not { } guild || guild.Member(who) is not { } member || guild.Rank(rank) is not { } wanted || member.Rank == rank)
            return;
        GuildMemberSheet own = guild.Member(character.Id)!;
        if (rank == guild.MasterRank)
        {
            if (own.Rank != rank || who == character.Id)
                return;
            GuildRankSheet next = guild.Ranks.Where(each => each.Id != rank).MinBy(each => each.Position)!;      // the old master takes the next one
            own = own with { Rank = next.Id };
            member = member with { Rank = rank };
            await ChangeAsync(guild.With(own).With(member), new GuildMemberChanged(own), new GuildMemberChanged(member));
            await TellRankAsync(own, guild.Id);
        }
        else if (guild.May(character.Id, GuildRight.ChangeRankOfMember, who) && wanted.Position > guild.Rank(own.Rank)!.Position)
        {
            member = member with { Rank = rank };
            await ChangeAsync(guild.With(member), new GuildMemberChanged(member));
        }
        else
            return;
        await TellRankAsync(member, guild.Id);
    }

    private Task TellRankAsync(GuildMemberSheet member, long guild) =>
        _population.Everybody().FirstOrDefault(each => each.Character?.Id == member.Id) is { } there
            ? there.SendAsync(new GuildRankOfCharacter(member.Id, guild, member.Rank)) : Task.CompletedTask;

    /// <summary>Whether a player may touch a rank: it is lower than its own.</summary>
    private static bool MayEdit(Guild guild, long character, GuildRankSheet? rank) =>
        guild.May(character, GuildRight.EditRanks) && (rank is null || rank.Position > guild.Rank(guild.Member(character)!.Rank)!.Position);

    private async Task AddRankAsync(WakfuConnection client, string name, long rights)
    {
        if (client.Character is not { } character || Of(client) is not { } guild || !MayEdit(guild, character.Id, null) || guild.Ranks.Count >= MostRanks || string.IsNullOrWhiteSpace(name))
            return;
        var rank = new GuildRankSheet(guild.Ranks.Max(each => each.Id) + 1, Short(name), rights & AllRights, guild.Ranks.Max(each => each.Position) + 1);
        await ChangeAsync(guild.With(rank), new GuildRankAdded(rank));
    }

    private async Task RemoveRankAsync(WakfuConnection client, long id)
    {
        if (client.Character is not { } character || Of(client) is not { } guild || guild.Rank(id) is not { } rank || id == guild.MasterRank || id == guild.FirstRank || !MayEdit(guild, character.Id, rank))
            return;
        List<GuildMemberSheet> moved = [.. guild.Members.Where(member => member.Rank == id).Select(member => member with { Rank = guild.FirstRank })];
        Guild left = guild with { Ranks = [.. guild.Ranks.Where(each => each.Id != id).Select(each => each.Position > rank.Position ? each with { Position = each.Position - 1 } : each)] };
        foreach (GuildMemberSheet member in moved)
            left = left.With(member);
        await ChangeAsync(left, [.. moved.Select(member => new GuildMemberChanged(member)), new GuildRankGone(id)]);
        foreach (GuildMemberSheet member in moved)
            await TellRankAsync(member, guild.Id);
    }

    private async Task ChangeRankAsync(WakfuConnection client, long id, long rights, string name)
    {
        if (client.Character is not { } character || Of(client) is not { } guild || guild.Rank(id) is not { } rank || string.IsNullOrWhiteSpace(name))
            return;
        bool master = id == guild.MasterRank;
        if (master ? guild.Member(character.Id)!.Rank != id : !MayEdit(guild, character.Id, rank))
            return;
        rank = rank with { Name = Short(name), Rights = master ? AllRights : rights & AllRights };
        await ChangeAsync(guild.With(rank), new GuildRankChanged(rank));
    }

    private async Task MoveRankAsync(WakfuConnection client, long id, int position)
    {
        if (client.Character is not { } character || Of(client) is not { } guild || guild.Rank(id) is not { } rank || !MayEdit(guild, character.Id, rank))
            return;
        List<GuildRankSheet> order = [.. guild.Ranks.OrderBy(each => each.Position)];
        int highest = guild.Rank(guild.Member(character.Id)!.Rank)!.Position + 1;
        order.Remove(rank);
        order.Insert(Math.Clamp(position, highest, order.Count), rank);
        guild = guild with { Ranks = [.. order.Select((each, place) => each with { Position = place })] };
        await ChangeAsync(guild, [.. guild.Ranks.Select(each => new GuildRankMoved(each))]);
    }

    private async Task SayAsync(WakfuConnection client, GuildRight right, string text, Func<Guild, string, Guild> how, Func<string, GuildChange> news)
    {
        if (client.Character is not { } character || Of(client) is not { } guild || !guild.May(character.Id, right) || text.Length > LongestText)
            return;
        await ChangeAsync(how(guild, text), news(text));
    }

    /// <summary>Puts the guild to learn something: a level, or what its level lets it.</summary>
    private async Task BuyAsync(WakfuConnection client, int id)
    {
        if (client.Character is not { } character || Of(client) is not { } guild || !guild.May(character.Id, GuildRight.BuyBonus)
            || GuildBonus.All.GetValueOrDefault(id) is not { } bonus || guild.Points < bonus.Cost || guild.Level < bonus.FromLevel
            || guild.Bonuses.Any(each => each.Id == id) || (bonus.Kind == GuildBonusKind.Level && bonus.Value != guild.Level + 1)
            || guild.Bonuses.Count(each => each.Active == 0) >= (Has(guild, GuildBonusKind.TwoAtOnce) ? 2 : 1))
            return;
        var bought = new GuildBonusSheet(id, Now, 0);
        await ChangeAsync(guild.With(bought) with { Points = guild.Points - bonus.Cost }, new GuildBonusAdded(bought));
        foreach (WakfuConnection member in Here(guild))
            await GiveAllAsync(member, Of(member));                                      // with it the window asks again what may be bought, and with how many points
        _log($"guild {guild.Id} starts to learn {id}");
    }

    private static bool Has(Guild guild, GuildBonusKind kind) => guild.Bonuses.Any(each => each.Active > 0 && GuildBonus.All.GetValueOrDefault(each.Id)?.Kind == kind);

    private async Task LearnAsync()
    {
        using var often = new PeriodicTimer(BetweenLooks);
        try
        {
            await often.EachAsync(LookAsync, _stop.Token);
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>Whatever has been learnt works from now on, and what only lasted a while is over.</summary>
    public async Task LookAsync()
    {
        List<Guild> all;
        lock (_gate)
            all = [.. _guilds.Values];
        foreach (Guild guild in all)
            foreach (GuildBonusSheet each in guild.Bonuses)
            {
                if (GuildBonus.All.GetValueOrDefault(each.Id) is not { } bonus || Of(guild) is not { } now)
                    continue;
                double learning = bonus.Learning * (Has(guild, GuildBonusKind.FasterLearning) ? 0.9 : 1);
                if (each.Active == 0 && Now >= each.Bought + (long)TimeSpan.FromMinutes(learning).TotalMilliseconds)
                {
                    GuildBonusSheet learnt = each with { Active = each.Bought + (long)TimeSpan.FromMinutes(learning).TotalMilliseconds };    // the server may have been off then
                    now = now.With(learnt);
                    List<GuildChange> changes = [new GuildBonusChanged(learnt)];
                    if (bonus.Kind == GuildBonusKind.Level)
                    {
                        now = now with { Level = Math.Max(now.Level, bonus.Value) };
                        changes.Add(new GuildLevelChanged(now.Level));
                    }

                    await ChangeAsync(now, changes);
                    await Population.TellAsync(Here(now).Select(member => (member, (IToClient)new GuildBonusLearnt(each.Id))));
                    await GiveAgainAsync(now.Id);        // there is room for something else, and the window has to ask again
                }
                else if (each.Active > 0 && bonus.Minutes > 0 && Now >= each.Active + (long)TimeSpan.FromMinutes(bonus.Minutes).TotalMilliseconds)
                {
                    now = now with { Bonuses = [.. now.Bonuses.Where(other => other.Id != each.Id)] };
                    await ChangeAsync(now, new GuildBonusGone(each.Id));
                    await GiveAgainAsync(now.Id);
                }
            }
    }

    private async Task GiveAgainAsync(long id)
    {
        if (Find(id) is { } guild)
            foreach (WakfuConnection member in Here(guild))
                await GiveAllAsync(member, Of(member));
        foreach (WakfuConnection each in _population.Everybody())       // somebody may only have a hero in it
            await TellEffectsAsync(each);
    }

    private Guild? Of(Guild guild)
    {
        lock (_gate)
            return _guilds.GetValueOrDefault(guild.Id);
    }

    /// <summary>A character, that its player leads or a hero, has earned points for its guild.</summary>
    public Task EarnAsync(long character, int points)
    {
        if (points <= 0 || Of(character) is not { } guild)
            return Task.CompletedTask;
        return CreditAsync(guild.Id, current => current.Award(new Dictionary<long, int> { [character] = points }, _clock.GetUtcNow()));
    }

    internal async Task VictoryAsync(IReadOnlyList<(long Character, int Level)> participants, int bossLevel)
    {
        foreach (var id in participants.Select(p => Of(p.Character)?.Id).OfType<long>().Distinct().ToArray())
            await CreditAsync(id, guild => guild.Victory(participants, bossLevel, _clock.GetUtcNow()));
    }

    private async Task CreditAsync(long id, Func<Guild, Guild> apply)
    {
        Guild next;
        List<GuildChange> changes = [];
        lock (_gate)
        {
            if (!_guilds.TryGetValue(id, out var current))
                return;
            next = apply(current);
            if (next.Points <= current.Points)
                return;
            _store.Save(next);
            _guilds[id] = next;
            changes.Add(new GuildPointsEarned(next.Points - current.Points));
            changes.AddRange(next.Members.Where(m => m.Points != current.Member(m.Id)?.Points).Select(m => new GuildMemberChanged(m)));
        }
        await Population.TellAsync(Here(next).Select(client => (client, NewsOf(id, changes))));
    }

    private async Task RepaintAsync(WakfuConnection client, long blazon)
    {
        if (client.Character is not { } character || Of(client) is not { } guild || guild.Member(character.Id)!.Rank != guild.MasterRank)
            return;
        if (IsPainted(blazon) || !await _items.TakeAsync(client, NewBlazon, 1))
        {
            await client.SendAsync(new GuildError(GuildProblem.BlazonNotChanged));
            return;
        }

        await ChangeAsync(guild with { Blazon = blazon }, new GuildBlazonChanged(blazon));
        await client.SendAsync(new GuildRepainted());
    }

    private async Task RenameAsync(WakfuConnection client, string name)
    {
        name = name.Trim();
        if (client.Character is not { } character || Of(client) is not { } guild || guild.Member(character.Id)!.Rank != guild.MasterRank)
            return;
        if (Check(name, guild.Id) != GuildProblem.None || !await _items.TakeAsync(client, NewName, 1))
        {
            await client.SendAsync(new GuildError(GuildProblem.NameNotChanged));
            return;
        }

        await ChangeAsync(guild with { Name = name }, new GuildNameChanged(name));
        await client.SendAsync(new GuildRenamed(name));
    }

    /// <summary>The guilds, the best ones first, as on their board.</summary>
    public Task ListAsync(WakfuConnection client, int column = 3, int page = 0)
    {
        List<Guild> all;
        lock (_gate)
            all = [.. _guilds.Values];
        const int byLevelUp = 0, byLevel = 1, byPointsUp = 2;     // or 3; 4 and 5 are of the wars, which there are none of
        IEnumerable<Guild> sorted = column switch
        {
            byLevelUp => all.OrderBy(guild => guild.Level).ThenBy(guild => guild.TotalPoints),
            byPointsUp => all.OrderBy(guild => guild.TotalPoints),
            byLevel => all.OrderByDescending(guild => guild.Level).ThenByDescending(guild => guild.TotalPoints),
            _ => all.OrderByDescending(guild => guild.TotalPoints),
        };
        return client.SendAsync(new GuildList(page, all.Count,
            [.. sorted.Skip(Math.Max(0, page) * OnePage).Take(OnePage).Select(guild => new GuildListed(guild.Mark, guild.Description, guild.TotalPoints))]));
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await _learning;
        _stop.Dispose();
    }
}
