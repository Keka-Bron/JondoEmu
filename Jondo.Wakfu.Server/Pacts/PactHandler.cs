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
    public static readonly TimeSpan Settling = TimeSpan.FromSeconds(10);
    internal static readonly TimeSpan Channel = TimeSpan.FromSeconds(20);
    internal const int PlunderRoom = 200;

    /// <summary>What is left of the bar of the client when it is over here, for what is said then to come before its end.</summary>
    private static readonly TimeSpan Hurry = TimeSpan.FromMilliseconds(300);
    private readonly ConcurrentDictionary<WakfuConnection, object> _channels = new();
    private readonly ConcurrentDictionary<WakfuConnection, object> _pending = new();
    internal static readonly TimeSpan Convoking = TimeSpan.FromMinutes(4), Active = TimeSpan.FromMinutes(10), Resting = TimeSpan.FromMinutes(30);
    private const int LevelsBelow = 50;

    private static (double Gain, double Share) TermsOf(Pact pact) => pact switch
    {
        Pact.Cautious => (1.25, 0.2),
        Pact.Opportunist => (1.5, 1),
        _ => (1, 0),
    };

    private readonly ConcurrentDictionary<long, PactLedger> _ledgers = new();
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
                scenery.Changed[(altar.Id, 0)] = Scenery.AsMade(altar) with { State = (short)AltarState.Inactive };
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
        store.Save(ledger);
        _ledgers[ledger.Account] = ledger;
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
        await client.SendAsync(BagOf(account.Id));
        if (client.Character is { } character)
            await TellWorthAsync(client, character.Id);
        if (_altars.Values.Where(altar => altar.State != AltarState.Inactive).ToList() is { Count: > 0 } awake)
            await client.SendAsync(new AltarsNow(awake));
    }

    /// <summary>What a character is against others, and the orbs it has.</summary>
    public (byte Rank, long Orbs) WorthOf(long character) => ((byte)RankOf(character), items.Orbs(character));

    /// <summary>Tells a player that of one of its characters.</summary>
    public Task TellWorthAsync(WakfuConnection client, long character)
    {
        if (client.IsSimulated)
            return Task.CompletedTask;
        (byte rank, long orbs) = WorthOf(character);
        return client.SendAsync(new OwnWorth(character, rank, orbs));
    }

    public void Forget(WakfuConnection client)
    {
        _pending.TryRemove(client, out _);
        _channels.TryRemove(client, out _);
    }

    /// <summary>Whoever goes away leaves what it was doing at an altar. A pact that is being chosen goes on: its client waits for it.</summary>
    public Task StopAsync(WakfuConnection client) =>
        _channels.TryRemove(client, out _) ? client.SendAsync(ActionTakes.Stops) : Task.CompletedTask;

    /// <summary>A pact is chosen where they are offered, and it takes a while to be so.</summary>
    private async Task ChooseAsync(WakfuConnection client, Pact pact)
    {
        object token = new();
        if (client is not { Character: { } character, Account: { } account } || !Enum.IsDefined(pact) || pact == client.Pact || IsFighting(client)
            || !scenery.IsBeside(character.Place, ElementKind.PactBoard) || !_pending.TryAdd(client, token))
            return;
        await client.SendAsync(new PactPending(pact));
        _ = SettleAsync();

        async Task SettleAsync()
        {
            if (pact != Pact.None)
                await Task.Delay(Settling, clock);
            if (!_pending.TryRemove(new(client, token)) || client.Character is not { } now)
                return;
            try
            {
                lock (_writing)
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
        if (client is not { Pact: not Pact.None, Account: { } account } || quantity <= 0 || items.Book?.Items.GetValueOrDefault(item) is not { } kind || !kind.CanBeTraded)
            return (quantity, 0);
        var (own, apart) = Allocate(client.Pact, quantity, Random.Shared.NextDouble());
        if (apart == 0)
            return (own, 0);
        var accepted = Add(account.Id, new Dictionary<int, int> { [item] = apart }, PactBag.Room);
        if (accepted.Count == 0)
            return (quantity, 0);                        // no room for it there: it is found as without a pact
        await client.SendAsync(new PactGives(accepted));
        return (own, accepted.GetValueOrDefault(item));
    }

    internal static (int Own, int Apart) Allocate(Pact pact, int quantity, double roll)
    {
        (double gain, double share) = TermsOf(pact);
        double all = quantity * gain, whole = all * share;
        int apart = (int)Math.Min(int.MaxValue, Math.Floor(whole) + (roll < whole - Math.Floor(whole) ? 1 : 0));
        return ((int)Math.Round(all - whole), apart);
    }

    internal static Dictionary<int, int> Deposit(Dictionary<int, int> bag, IReadOnlyDictionary<int, int> news, int capacity)
    {
        Dictionary<int, int> accepted = [];
        foreach (var (item, quantity) in news)
        {
            if (quantity <= 0 || (bag.Count >= capacity && !bag.ContainsKey(item)))
                continue;
            int current = bag.GetValueOrDefault(item);
            int added = Math.Min(quantity, int.MaxValue - current);
            if (added <= 0)
                continue;
            accepted[item] = added;
            bag[item] = current + added;
        }
        return accepted;
    }

    private Dictionary<int, int> Add(long account, IReadOnlyDictionary<int, int> news, int capacity)
    {
        lock (_writing)
        {
            PactLedger ledger = LedgerOf(account);
            var all = new Dictionary<int, int>(ledger.Items);
            var accepted = Deposit(all, news, capacity);
            if (accepted.Count > 0)
                Keep(ledger with { Items = all });
            return accepted;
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
        await client.SendAsync(BagOf(account.Id));
    }

    /// <summary>Somebody does something at an altar.</summary>
    public Task<bool> UseAsync(WakfuConnection client, WorldElement element, int action)
    {
        const int convokes = 0, takesOut = 31;
        if (element.Kind != ElementKind.PactAltar || !_altars.TryGetValue(element.Id, out Altar altar)
            || client is not { Account: { } account, Character: { } character })
            return Task.FromResult(false);

        bool ready = action == convokes && altar.State == AltarState.Inactive
            || action == takesOut && altar.State == AltarState.Active && !_used.ContainsKey((element.Id, account.Id));
        bool Eligible() => client.Pact != Pact.None && client.Character?.Id == character.Id && client.Account?.Id == account.Id
            && client.Character.Place == character.Place && character.Place.World == altar.World
            && Math.Max(Math.Abs(element.X - character.Place.X), Math.Abs(element.Y - character.Place.Y)) <= 6
            && !IsFighting(client) && !items.IsBusy(client) && LedgerOf(account.Id) is var ledger
            && (ledger.Items.Count > 0 || action == takesOut && ledger.Secured.Count > 0);
        object token = new();
        if (ready && Eligible() && _channels.TryAdd(client, token))
            _ = FinishAsync();
        return Task.FromResult(true);

        async Task FinishAsync()
        {
            try
            {
                await client.SendAsync(ActionTakes.Begins(Channel));
                await Task.Delay(Channel - Hurry, clock);
                if (!_channels.TryRemove(new(client, token)))
                    return;
                if (!Eligible() || _altars[element.Id] != altar)
                {
                    await client.SendAsync(ActionTakes.Stops);
                    return;
                }

                if (action == convokes)
                {
                    if (_altars.TryUpdate(element.Id, altar with { State = AltarState.Convoking }, altar))
                        await WakeAsync(element.Id);
                    return;
                }

                if (!_used.TryAdd((element.Id, account.Id), true))
                    return;
                Dictionary<int, int> secured;
                lock (_writing)
                {
                    var ledger = LedgerOf(account.Id);
                    secured = new(ledger.Secured);
                    Deposit(secured, ledger.Items, int.MaxValue);
                    Keep(ledger with { Items = [], Secured = secured });
                }
                await client.SendAsync(new PactBagEmptied());
                foreach (var (item, quantity) in secured)
                    if (client.Character?.Id == character.Id)
                        await WithdrawAsync(client, account.Id, item, quantity);
                await client.SendAsync(BagOf(account.Id));
                var left = LedgerOf(account.Id).Secured;
                if (left.Count > 0)
                {
                    _used.TryRemove((element.Id, account.Id), out _);
                    await client.SendAsync(ActionTakes.Stops);   // at the end of its bar the client would take the altar for used
                }
                else
                    await client.SendAsync(new AltarUsed(element.Id));
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException)
            {
                log($"Altar {element.Id}: {e.Message}");
            }
        }
    }

    private PactBag BagOf(long account)
    {
        var ledger = LedgerOf(account);
        var visible = new Dictionary<int, int>(ledger.Items);
        Deposit(visible, ledger.Secured, int.MaxValue);
        return new PactBag(visible);
    }

    private async Task TakeAsync(WakfuConnection client, int item, int quantity)
    {
        if (client.Account is not { } account || IsFighting(client) || items.IsBusy(client))
            return;
        await WithdrawAsync(client, account.Id, item, quantity);
        await client.SendAsync(BagOf(account.Id));
    }

    private async Task WithdrawAsync(WakfuConnection client, long account, int item, int quantity)
    {
        IReadOnlyList<ItemChange> news;
        lock (_writing)
        {
            var ledger = LedgerOf(account);
            int available = ledger.Secured.GetValueOrDefault(item);
            if (client.Belongings is not { } belongings || quantity <= 0 || available < quantity)
                return;
            news = belongings.Add(item, quantity, out int left);
            if (left == quantity)
                return;
            var remaining = new Dictionary<int, int>(ledger.Secured);
            int rest = available - quantity + left;
            if (rest == 0)
                remaining.Remove(item);
            else
                remaining[item] = rest;
            Keep(ledger with { Secured = remaining });
        }
        await client.SendAsync(new InventoryChanges(news, Announced: true));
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
        ElementState shown = scenery.Changed[(id, 0)] = Scenery.AsMade(element) with { State = (short)state };
        await Population.TellAsync(population.Everybody().SelectMany(client => client.Character?.Place.World == world
            ? new (WakfuConnection, IToClient)[] { (client, new AltarsNow(now)), (client, new ElementChanges(shown)) } : [(client, new AltarsNow(now))]));
    }

    /// <summary>Some players have beaten others: what the pacts of these had is theirs, and all are worth something else.</summary>
    public async Task FoughtAsync(int fight, IReadOnlyList<WakfuConnection> winners, IReadOnlyList<WakfuConnection> losers)
    {
        if (winners.Count == 0 || losers.Count == 0)
            return;
        await RobAsync(winners, losers);
        IReadOnlyList<MeritRecord> before, after;
        lock (_merits)
        {
            before = store.Ladder();
            MeritRecord Own(WakfuConnection client) => before.FirstOrDefault(each => each.Character == client.Character!.Id) ?? new MeritRecord(client.Character!.Id);
            double won = winners.Average(each => Own(each).Merit), lost = losers.Average(each => Own(each).Merit);
            int gain = Merit.Gain(won, lost), size = Math.Min(MeritEntry.Sizes - 1, Math.Max(winners.Count, losers.Count));
            foreach (WakfuConnection client in winners)
                store.Save(After(Own(client), client.Character!, gain, size, wins: true));
            foreach (WakfuConnection client in losers)
                store.Save(After(Own(client), client.Character!, -gain / 2, size, wins: false));
            after = store.Ladder();
        }

        MeritChange[] changes = [.. winners.Concat(losers).Select(client => new MeritChange(client.Character!.Id, In(before, client.Character.Id), In(after, client.Character.Id)))];
        foreach (WakfuConnection client in winners.Concat(losers))
        {
            await Population.TellAsync([(client, new MeritReport(fight, changes))]);
            if (client.Character is { } character)
                await TellWorthAsync(client, character.Id);  // as it is now: another gain may have come meanwhile
        }
    }

    /// <summary>What a fight gives and what a prize gives are added to the same record, each on its own thread.</summary>
    private readonly Lock _merits = new();

    /// <summary>A player is worth more for what it has done in a battle.</summary>
    public Task HonourAsync(WakfuConnection client, long merit)
    {
        if (client.Character is not { } character)
            return Task.CompletedTask;
        lock (_merits)
        {
            MeritRecord before = store.Ladder().FirstOrDefault(each => each.Character == character.Id) ?? new MeritRecord(character.Id);
            int now = (int)Math.Min(int.MaxValue, before.Merit + merit);
            store.Save(before with
            {
                Merit = now, Best = Math.Max(before.Best, now), Last = clock.GetUtcNow(), Name = character.Name, Breed = character.Breed, Sex = character.Sex, Nation = character.Nation, Level = LevelOf(character),
            });
        }

        return TellWorthAsync(client, character.Id);     // its rank goes by it
    }

    /// <summary>Who leaves its nation loses the merit and the orbs that it has won with it.</summary>
    public async Task ForgetAsync(WakfuConnection client)
    {
        if (client.Character is not { } character)
            return;
        lock (_merits)
            if (store.Ladder().FirstOrDefault(each => each.Character == character.Id) is { } record)
                store.Save(record with { Merit = 0, Streak = 0, Nation = 0 });
        if (client.Belongings?.Count(Merit.Orb) is > 0 and var carried)
            await items.TakeAsync(client, Merit.Orb, carried);  // such as those bought in the market, which are still things
        if (items.Orbs(character.Id) is > 0 and var orbs)
            await items.PayOrbsAsync(client, character.Id, -orbs);
        else
            await TellWorthAsync(client, character.Id);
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
        if (heirs.Count == 0)
            return;
        heirs = [.. heirs.Shuffle()];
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
                    var accepted = Add(heirs[i].Account!.Id, share, PlunderRoom);
                    if (accepted.Count > 0)
                        await Population.TellAsync([(heirs[i], new PactGives(accepted))]);
                }
            }
        }
    }

    private static int PlaceOf(IReadOnlyList<MeritRecord> ladder, long character) =>
        ladder.Index().Where(each => each.Item.Character == character).Select(each => each.Index).DefaultIfEmpty(-1).First();

    /// <summary>The rank of a character among all those who have fought others.</summary>
    public int RankOf(long character) => In(store.Ladder(), character).Rank;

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
