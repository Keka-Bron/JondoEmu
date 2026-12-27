using System.Collections.Concurrent;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Pacts;

/// <summary>
/// The demonic pacts: finding more for being fair game to whoever has one too, a bag of its own for that until it is
/// taken out at an altar, and what each character is worth against others.
/// </summary>
public sealed class PactHandler(IWakfuPacts store, ItemHandler items, Scenery scenery, Population population, TimeProvider clock, Action<string> log)
{
    /// <summary>The client's own times and shares: of what is found, what each pact adds and how much of it all goes to its bag.</summary>
    public static readonly TimeSpan Settling = TimeSpan.FromSeconds(20);
    internal static readonly TimeSpan Convoking = TimeSpan.FromMinutes(4), Active = TimeSpan.FromMinutes(10), Resting = TimeSpan.FromMinutes(30);
    private const int LevelsBelow = 50;

    private static (double Gain, double Share) TermsOf(Pact pact) => pact switch
    {
        Pact.Cautious => (1.25, 0.2),
        Pact.Opportunist => (1.5, 1),
        _ => (1, 0),
    };

    private readonly ConcurrentDictionary<long, PactLedger> _ledgers = new();
    private readonly ConcurrentDictionary<WakfuConnection, Pact> _choosing = new();
    private readonly Dictionary<long, (long World, WorldElement Element)> _places = [];
    private readonly ConcurrentDictionary<long, Altar> _altars = new();
    private readonly ConcurrentDictionary<(long Altar, long Account), bool> _used = new();
    private readonly Lock _writing = new();

    public Func<long, (long Id, string Name)> GuildOf { get; set; } = _ => default;
    public Func<WakfuConnection, IReadOnlyList<WakfuConnection>> PartyOf { get; set; } = client => [client];
    public Func<WakfuConnection, bool> IsFighting { get; set; } = _ => false;

    public void UseClient()
    {
        if (scenery.Elements is not { } elements)
            return;
        foreach (long world in elements.Worlds())
            foreach (WorldElement altar in elements.Of(world).Values.Where(each => each.Kind == ElementKind.PactAltar))
            {
                _places[altar.Id] = (world, altar);
                _altars[altar.Id] = new Altar(world, AltarState.Inactive, clock.GetUtcNow());
                scenery.Changed[altar.Id] = Scenery.AsMade(altar) with { State = (short)AltarState.Inactive };
            }
    }

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["PactRequest"] = (client, body) => ChooseAsync(client, (Pact)body.Byte());
        handlers["MeritPageRequest"] = (client, body) => PageAsync(client, MeritPageRequest.Read(body));
        handlers["MeritSearchRequest"] = (client, body) => SearchAsync(client, body.LongText());
        handlers["MeritPapersRequest"] = (client, body) => PapersAsync(client, body.Long());
        handlers["PactRecycleRequest"] = (client, _) => ThrowAwayAsync(client);
        handlers["PactTakeRequest"] = (client, body) => TakeAsync(client, body.Int(), body.Int());
    }

    private PactLedger LedgerOf(long account) => _ledgers.GetOrAdd(account, store.Of);

    private void Keep(PactLedger ledger)
    {
        _ledgers[ledger.Account] = ledger;
        store.Save(ledger);
    }

    /// <summary>What the client has to know before it shows its character.</summary>
    public async Task ComeAsync(WakfuConnection client)
    {
        if (client.Account is not { } account)
            return;
        PactLedger ledger = LedgerOf(account.Id);
        client.Pact = ledger.Pact;
        await client.SendAsync(new OwnPact(ledger.Pact, ledger.Since));
    }

    public async Task ArriveAsync(WakfuConnection client)
    {
        if (client.Account is not { } account || client.Greeted)
            return;
        await client.SendAsync(new PactBag(LedgerOf(account.Id).Items));
        if (_altars.Values.Where(altar => altar.State != AltarState.Inactive).ToList() is { Count: > 0 } awake)
            await client.SendAsync(new AltarsNow(awake));
    }

    public void Forget(WakfuConnection client) => _choosing.TryRemove(client, out _);

    /// <summary>A pact is chosen where they are offered, and it takes a while to be so.</summary>
    private async Task ChooseAsync(WakfuConnection client, Pact pact)
    {
        if (client is not { Character: { } character, Account: { } account } || !Enum.IsDefined(pact) || pact == client.Pact || IsFighting(client)
            || !scenery.IsBeside(character.Place, ElementKind.PactBoard) || !_choosing.TryAdd(client, pact))
            return;
        await client.SendAsync(new PactPending(pact));
        _ = SettleAsync();

        async Task SettleAsync()
        {
            await Task.Delay(Settling, clock);
            if (!_choosing.TryRemove(client, out _) || client.Character is not { } now)
                return;
            try
            {
                Keep(LedgerOf(account.Id) with { Pact = pact, Since = clock.GetUtcNow() });
                client.Pact = pact;
                log($"character {now.Id} has the pact {pact}");
                await client.SendAsync(new OwnPact(pact, clock.GetUtcNow()));
                var seen = new PactOf(now.Id, pact);
                await client.SendAsync(seen);
                await population.TellAroundAsync(client, seen);
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException)
            {
                // It has gone meanwhile; the pact is kept.
            }
        }
    }

    /// <summary>Whether somebody may attack another out of the blue.</summary>
    public bool MayAttack(WakfuConnection one, WakfuConnection other) =>
        one is { Pact: not Pact.None, Character: { } attacker } && other is { Pact: not Pact.None, Character: { } target }
        && attacker.AccountId != target.AccountId && !PartyOf(one).Contains(other) && LevelOf(attacker) >= LevelOf(target) - LevelsBelow;

    private static int LevelOf(WakfuCharacter character) => Experience.LevelAt(character.Experience);

    /// <summary>Puts apart what the pact of somebody takes of what it has found, and adds what it gives.</summary>
    /// <returns>How many are left for its own bags, and how many have gone to that of the pact.</returns>
    public async Task<(int Own, int Apart)> ShareAsync(WakfuConnection client, int item, int quantity)
    {
        if (client is not { Pact: not Pact.None, Account: { } account } || quantity <= 0 || items.Book?.Items.GetValueOrDefault(item) is not { } kind || !kind.CanBeTraded
            || LedgerOf(account.Id).Items is var bag && bag.Count >= PactBag.Room && !bag.ContainsKey(item))
            return (quantity, 0);
        (double gain, double share) = TermsOf(client.Pact);
        double all = quantity * gain, whole = all * share;
        int apart = (int)whole + (Random.Shared.NextDouble() < whole - (int)whole ? 1 : 0);
        if (apart > 0)
        {
            Dictionary<int, int> news = new() { [item] = apart };
            Add(account.Id, news);
            await client.SendAsync(new PactGives(news));
        }

        return ((int)Math.Round(all - whole), apart);
    }

    private void Add(long account, IReadOnlyDictionary<int, int> news)
    {
        lock (_writing)
        {
            PactLedger ledger = LedgerOf(account);
            var all = new Dictionary<int, int>(ledger.Items);
            foreach (var (item, quantity) in news)
                all[item] = all.GetValueOrDefault(item) + quantity;
            Keep(ledger with { Items = all });
        }
    }

    private Dictionary<int, int> Empty(long account)
    {
        lock (_writing)
        {
            PactLedger ledger = LedgerOf(account);
            Keep(ledger with { Items = [] });
            return ledger.Items;
        }
    }

    private async Task ThrowAwayAsync(WakfuConnection client)
    {
        if (client.Account is not { } account || IsFighting(client))
            return;
        Empty(account.Id);
        await client.SendAsync(new PactBagEmptied());
    }

    /// <summary>Somebody does something at an altar.</summary>
    public async Task<bool> UseAsync(WakfuConnection client, WorldElement element, int action)
    {
        const int convokes = 0, takesOut = 31;
        if (element.Kind != ElementKind.PactAltar || !_altars.TryGetValue(element.Id, out Altar altar) || client is not { Account: { } account, Character: { } character })
            return false;
        if (client.Pact == Pact.None || LedgerOf(account.Id).Items.Count == 0 || IsFighting(client))
            return true;
        if (action == convokes && altar.State == AltarState.Inactive)
        {
            log($"character {character.Id} convokes the altar {element.Id}");
            _ = WakeAsync(element.Id);
        }
        else if (action == takesOut && altar.State == AltarState.Active && _used.TryAdd((element.Id, account.Id), true))
        {
            Dictionary<int, int> taken = Empty(account.Id);
            await client.SendAsync(new PactBagEmptied());
            Dictionary<int, int> left = [];
            foreach (var (item, quantity) in taken)
                if (quantity - await items.GiveAsync(client, item, quantity, waits: false) is > 0 and var rest)
                    left[item] = rest;
            if (left.Count > 0)
            {
                Add(account.Id, left);
                await client.SendAsync(new PactGives(left));
                _used.TryRemove((element.Id, account.Id), out _); // the rest can be taken once there is room for it
            }
            else
                await client.SendAsync(new AltarUsed(element.Id));
            log($"character {character.Id} takes {taken.Count - left.Count} kinds of things out of its pact");
        }

        return true;
    }

    /// <summary>Takes some of one thing out of the pact, beside an altar that is awake.</summary>
    private async Task TakeAsync(WakfuConnection client, int item, int quantity)
    {
        const int reach = 6;
        if (client is not { Account: { } account, Character.Place: var here } || IsFighting(client) || quantity <= 0 || LedgerOf(account.Id).Items.GetValueOrDefault(item) is var there && there < quantity
            || !_altars.Any(each => each.Value.State == AltarState.Active && _places[each.Key] is var (world, altar) && world == here.World && Math.Max(Math.Abs(altar.X - here.X), Math.Abs(altar.Y - here.Y)) <= reach))
        {
            log($"character {client.Character?.Id} cannot take {quantity} of {item} out of its pact");
            return;
        }

        Dictionary<int, int> all = Empty(account.Id);
        int got = await items.GiveAsync(client, item, quantity, waits: false);
        all[item] = there - got;
        Add(account.Id, all.Where(each => each.Value > 0).ToDictionary());
        await client.SendAsync(new PactBag(LedgerOf(account.Id).Items));
    }

    /// <summary>An altar goes through all its states, which everybody hears of, and is quiet again.</summary>
    private async Task WakeAsync(long altar)
    {
        foreach ((AltarState state, TimeSpan lasts) in new[] { (AltarState.Convoking, Convoking), (AltarState.Active, Active), (AltarState.Resting, Resting), (AltarState.Inactive, TimeSpan.Zero) })
        {
            await BecomeAsync(altar, state, lasts);
            await Task.Delay(lasts, clock);
        }

        foreach ((long Altar, long Account) used in _used.Keys.Where(each => each.Altar == altar).ToList())
            _used.TryRemove(used, out _);
    }

    private async Task BecomeAsync(long id, AltarState state, TimeSpan lasts)
    {
        (long world, WorldElement element) = _places[id];
        Altar now = _altars[id] = new Altar(world, state, clock.GetUtcNow() + lasts);
        ElementState shown = scenery.Changed[id] = Scenery.AsMade(element) with { State = (short)state };
        await Population.TellAsync(population.Everybody().SelectMany(client => client.Character?.Place.World == world
            ? new (WakfuConnection, IToClient)[] { (client, new AltarsNow(now)), (client, new ElementChanges(shown)) } : [(client, new AltarsNow(now))]));
    }

    /// <summary>Some players have beaten others: what the pacts of these had is theirs, and all are worth something else.</summary>
    public async Task FoughtAsync(int fight, IReadOnlyList<WakfuConnection> winners, IReadOnlyList<WakfuConnection> losers)
    {
        if (winners.Count == 0 || losers.Count == 0)
            return;
        await RobAsync(winners, losers);
        IReadOnlyList<MeritRecord> before = store.Ladder();
        MeritRecord Own(WakfuConnection client) => before.FirstOrDefault(each => each.Character == client.Character!.Id) ?? new MeritRecord(client.Character!.Id);
        double won = winners.Average(each => Own(each).Merit), lost = losers.Average(each => Own(each).Merit);
        int gain = Merit.Gain(won, lost), size = Math.Min(MeritEntry.Sizes - 1, Math.Max(winners.Count, losers.Count));
        foreach (WakfuConnection client in winners)
            store.Save(After(Own(client), client.Character!, gain, size, wins: true));
        foreach (WakfuConnection client in losers)
            store.Save(After(Own(client), client.Character!, -gain / 2, size, wins: false));
        IReadOnlyList<MeritRecord> after = store.Ladder();
        MeritChange[] changes = [.. winners.Concat(losers).Select(client => new MeritChange(client.Character!.Id, In(before, client.Character.Id), In(after, client.Character.Id)))];
        foreach (WakfuConnection client in winners.Concat(losers))
            await Population.TellAsync([(client, new MeritReport(fight, changes))]);
    }

    private MeritRecord After(MeritRecord record, WakfuCharacter character, int change, int size, bool wins)
    {
        int merit = Math.Max(0, record.Merit + change);
        short streak = (short)(wins ? record.Streak + 1 : 0);
        int[] Counted(int[] fights, bool one) => !one ? fights : [.. fights.Select((many, of) => of == 0 || of == size ? many + 1 : many)];
        return record with
        {
            Merit = merit, Best = Math.Max(record.Best, merit), Streak = streak, BestStreak = Math.Max(record.BestStreak, streak), Last = clock.GetUtcNow(),
            Won = Counted(record.Won, wins), Lost = Counted(record.Lost, !wins),
            Name = character.Name, Breed = character.Breed, Sex = character.Sex, Nation = character.Nation, Level = LevelOf(character),
        };
    }

    private async Task RobAsync(IReadOnlyList<WakfuConnection> winners, IReadOnlyList<WakfuConnection> losers)
    {
        List<WakfuConnection> heirs = [.. winners.Where(each => each is { Pact: not Pact.None, Account: not null }).DistinctBy(each => each.Account!.Id)];
        foreach (WakfuConnection client in losers.Where(each => each is { Pact: not Pact.None, Account: not null }))
        {
            if (Empty(client.Account!.Id) is not { Count: > 0 } prize)
                continue;
            await Population.TellAsync([(client, new PactBagEmptied())]);
            for (int i = 0; i < heirs.Count; i++)
            {
                Dictionary<int, int> share = prize.Select(each => (each.Key, Many: each.Value / heirs.Count + (i < each.Value % heirs.Count ? 1 : 0)))
                    .Where(each => each.Many > 0).ToDictionary(each => each.Key, each => each.Many);
                if (share.Count > 0)
                {
                    Add(heirs[i].Account!.Id, share);
                    await Population.TellAsync([(heirs[i], new PactGives(share))]);
                }
            }
        }
    }

    private static int PlaceOf(IReadOnlyList<MeritRecord> ladder, long character) =>
        ladder.Index().Where(each => each.Item.Character == character).Select(each => each.Index).DefaultIfEmpty(-1).First();

    private static (int Merit, int Place, byte Rank) In(IReadOnlyList<MeritRecord> ladder, long character) =>
        PlaceOf(ladder, character) is var place and >= 0 ? (ladder[place].Merit, place, Merit.RankOf(ladder[place].Merit, place)) : (0, -1, (byte)0);

    private MeritEntry EntryOf(MeritRecord record, int place) => new(record.Character, record.Name)
    {
        Nation = record.Nation, Merit = record.Merit, Level = (short)record.Level, Breed = (short)record.Breed, Sex = (byte)record.Sex, Guild = GuildOf(record.Character).Id,
        Place = place, Rank = Merit.RankOf(record.Merit, place), BestRank = Math.Max(Merit.RankOf(record.Merit, place), Merit.RankOf(record.Best, -1)),
        Streak = record.Streak, BestStreak = record.BestStreak, Won = record.Won, Lost = record.Lost, Last = record.Last,
    };

    private Task PageAsync(WakfuConnection client, MeritPageRequest asked)
    {
        List<MeritEntry> all = [.. store.Ladder().Select(EntryOf).Where(entry => (asked.Nation <= 0 || entry.Nation == asked.Nation)
            && (asked.Breed is not { } breed || entry.Breed == breed) && (asked.Guild is not { } guild || entry.Guild == guild))];
        int page = Math.Clamp(asked.Page, 0, Math.Max(0, (all.Count - 1) / MeritPage.Size));
        return client.SendAsync(new MeritPage(all.Count, page, [.. all.Skip(page * MeritPage.Size).Take(MeritPage.Size)]));
    }

    private Task SearchAsync(WakfuConnection client, string name)
    {
        List<MeritEntry> found = [.. store.Ladder().Select(EntryOf).Where(entry => entry.Name.Contains(name, StringComparison.OrdinalIgnoreCase)).Take(MeritPage.Size)];
        return client.SendAsync(new MeritPage(found.Count, 0, found));
    }

    private Task PapersAsync(WakfuConnection client, long character)
    {
        IReadOnlyList<MeritRecord> ladder = store.Ladder();
        return PlaceOf(ladder, character) is var place and >= 0 ? client.SendAsync(new MeritPapers(EntryOf(ladder[place], place))) : Task.CompletedTask;
    }
}
