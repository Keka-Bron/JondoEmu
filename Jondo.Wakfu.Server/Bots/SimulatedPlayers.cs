using System.Collections.Concurrent;
using System.Net;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.World;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.Social;

namespace Jondo.Wakfu.Server.Bots;

/// <summary>How long the simulated players take over things; the tests are in more of a hurry.</summary>
internal sealed record BotPace
{
    /// <summary>How many of each hundred come in a town, and not among monsters.</summary>
    public int Towns { get; init; } = 50;
    public TimeSpan? PerCell { get; init; }

    /// <summary>How often the setting is looked at, and at most one comes or goes.</summary>
    public (TimeSpan Least, TimeSpan Most) Coming { get; init; } = (TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4));
    public (TimeSpan Least, TimeSpan Most) Staying { get; init; } = (TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(45));

    /// <summary>Between one thing and the next, out of fights.</summary>
    public (TimeSpan Least, TimeSpan Most) Idling { get; init; } = (TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(22));
    public (TimeSpan Least, TimeSpan Most) BetweenFights { get; init; } = (TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5));

    /// <summary>To think over a turn, or what to say to somebody.</summary>
    public (TimeSpan Least, TimeSpan Most) Thinking { get; init; } = (TimeSpan.FromSeconds(0.8), TimeSpan.FromSeconds(1.6));

    /// <summary>
    /// To take its place in a fight. A client that is still drawing the ground does not show who gets ready meanwhile, and whoever fights
    /// against it would wait for somebody who has said yes long ago.
    /// </summary>
    public (TimeSpan Least, TimeSpan Most) Placing { get; init; } = (TimeSpan.FromSeconds(2.5), TimeSpan.FromSeconds(5));

    /// <summary>To see how a fight has gone, or that it is dead.</summary>
    public (TimeSpan Least, TimeSpan Most) Resting { get; init; } = (TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5));
}

/// <summary>
/// The players that the server plays by itself (<see cref="WakfuRules.SimulatedPlayers"/>). Each has an account and a
/// character of its own and comes in by the port as a client does, so that everything of the server treats it as
/// another player; what it sees to decide it takes from the server, as a client does from its screen. How many there
/// are drifts between half of the most and all of it. Until the setting is on there is nothing but a look at it.
/// </summary>
internal sealed partial class SimulatedPlayers(
    WakfuSettings settings, SimulatedAccounts accounts, Population population, FightHandler fights, WakfuStorage storage, ItemHandler items, Action<string> log) : IAsyncDisposable
{
    /// <summary>One in so many times the number wanted changes, and by how much at most.</summary>
    private const int Drift = 8, Step = 2;

    /// <summary>How often the log hears of them, whatever happens.</summary>
    private static readonly TimeSpan Between = TimeSpan.FromMinutes(5);

    /// <summary>How long those that are leaving are waited for.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentDictionary<int, (SimulatedPlayer Player, Task Playing)> _here = new();
    private readonly Random _dice = new();
    private Task _living = Task.CompletedTask;
    private long _toldAt, _brokeAt;
    private int _told = -1, _fights, _wins;

    internal Battles.BattleHandler? Battles { get; init; }
    private static readonly int[] Reserve = [5, 10, 15, 20, 24, 25, 29, 30];
    private long _nextCall;
    internal Nations.PrisonHandler? Prisons { get; init; }
    internal Crafts.CraftHandler? Crafts { get; init; }
    internal Nations.NationHandler? Council { get; init; }
    internal Trade.MarketHandler? Market { get; init; }

    public BotPace Pace { get; set; } = new();

    /// <summary>Tells whose doings are those of the task that calls it, from then on.</summary>
    public required Action<WakfuConnection> Minding { get; init; }
    internal Companions.CompanionHandler? Companions { get; init; }

    internal long Escort(WakfuConnection bot, Random random)
    {
        if (bot is not { IsSimulated: true, Character: { } hero } || Companions?.Challengers is not { } roster)
            return 0;
        var store = storage.Companions;
        var companion = store.Of(hero.AccountId).FirstOrDefault(c => roster.IsCompanion(c.Kind));
        if (companion is null && items.Book is { } book)
        {
            var kinds = Shop.PreviewCatalog.Categories.Single(c => c.Name == "Compagnons").Keys
                .SelectMany(key => book.Items[Shop.PreviewCatalog.Find(key)!.Item].Actions)
                .Where(a => a.Kind == ItemUses.Use.Companion).Select(a => ItemUses.NumbersOf(a).FirstOrDefault())
                .Where(roster.IsCompanion).Distinct().ToArray();
            if (kinds.Length > 0)
                companion = store.Add(hero.AccountId, kinds[random.Next(kinds.Length)], hero.Experience, "");
        }
        return companion?.Uid ?? 0;
    }

    public required PartyHandler Parties { get; init; }
    public required Residents Residents { get; init; }
    public required QuestHandler Quests { get; init; }
    public required Travels Travels { get; init; }
    public Place StartPlace => settings.Start;

    /// <summary>What the operator lets them do, as it is now.</summary>
    internal WakfuRules Rules => settings.Rules();

    // Party reserves have their own account range, outside the 200 ambient slots.
    public static bool IsAdventurer(long account) => account - SimulatedAccounts.First is > 0 and <= 200
        && (account - SimulatedAccounts.First) % 5 is 0 or 4;

    public required Looks.LooksHandler Looks { get; init; }
    internal IReadOnlyList<Protocol.Messages.WornPiece> Seen(Characters.WakfuCharacter who) => items.Seen(who);
    private WorldCrowd? _crowd;
    private WorldCrowd? _available;
    public int Walking => _crowd?.Walking ?? 0;
    public long Walks => _crowd?.Walks ?? 0;
    public Population Population => population;
    public FightHandler Fights => fights;
    public WakfuStorage Storage => storage;
    public SimulatedAccounts Accounts => accounts;
    public ProtocolProfile Profile { get; } = ProtocolProfile.For(settings.ClientVersion);
    public IPEndPoint Server { get; } = new(settings.Address.Equals(IPAddress.Any) ? IPAddress.Loopback
        : settings.Address.Equals(IPAddress.IPv6Any) ? IPAddress.IPv6Loopback : settings.Address, settings.Port);

    /// <summary>Where they walk and who they are; nobody comes before the client's folder is there to say it.</summary>
    public BotGround? Ground { get; private set; }
    public BotMaker? Maker { get; private set; }

    /// <summary>How many are in the world, or on their way in or out of it.</summary>
    public int Count => _here.Count;

    /// <summary>The fights with monsters they have been through, and how many of them they have won.</summary>
    public (int Fought, int Won) Record => (_fights, _wins);

    public void UseClient(string folder, WorldMaps maps, Territories territories, WorldElements elements, AbilityBook abilities)
    {
        Maker = new BotMaker(folder, storage, items, abilities, fights);
        Ground = new BotGround(maps, territories, elements, population);
        _available = new WorldCrowd(this, maps, territories, elements);
    }

    public void Start() => _living = Task.Run(() => LiveAsync(_stop.Token));

    public static TimeSpan Some((TimeSpan Least, TimeSpan Most) time) => time.Least + (time.Most - time.Least) * Random.Shared.NextDouble();

    private async Task LiveAsync(CancellationToken stop)
    {
        int wanted = 0;
        long nextLogin = 0, report = 0;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                WakfuRules rules = settings.Rules();
                Market?.TendStalls(rules is { SimulatedPlayers: true, SimulatedTrade: true });
                int total = rules.SimulatedPlayers && Ground is not null ? Math.Clamp(rules.SimulatedPlayersMax, 0, 10000) : 0;
                foreach (var (number, gone) in _here.Where(each => each.Value.Playing.IsCompleted))
                {
                    _crowd?.Return(number);
                    _here.TryRemove(number, out _);
                }
                if (total > 200 && _available is { } crowd)
                {
                    _crowd = crowd;
                    foreach (var (number, active) in _here)
                        if (number >= WorldCrowd.First + total - WorldCrowd.Regular)
                            active.Player.LeaveUnlessNeeded();
                    crowd.Grow(total - WorldCrowd.Regular, stop);
                    crowd.Tick();
                    if (Environment.TickCount64 >= report)
                    {
                        report = Environment.TickCount64 + (long)Between.TotalMilliseconds;
                        log($"PlayerBots: {Walking + Count} total, {Walking} roaming, {Count} sessions, {Walks} walks, {_wins}/{_fights} wins");
                    }
                    if (Environment.TickCount64 < nextLogin)
                    {
                        await Task.Delay(45, stop);
                        continue;
                    }
                    nextLogin = Environment.TickCount64 + 550;
                }
                else if (_crowd is { } previous)
                {
                    foreach (var (number, active) in _here)
                        if (number >= WorldCrowd.First)
                            active.Player.LeaveUnlessNeeded();
                    previous.Clear();
                    _crowd = null;
                }
                int most = _crowd is null ? total : WorldCrowd.Regular + WorldCrowd.Rotating;
                wanted = _crowd is not null ? most : most == 0 ? 0 : wanted == 0 ? _dice.Next((most + 1) / 2, most + 1)
                    : Math.Clamp(wanted + (_dice.Next(Drift) == 0 ? _dice.Next(-Step, Step + 1) : 0), (most + 1) / 2, most);
                if (most >= 10 && rules.SimulatedBattles && Battles != null && Environment.TickCount64 >= _nextCall)
                {
                    _nextCall = Environment.TickCount64 + 7500;
                    foreach (var (seat, slot) in Reserve.Index())
                        if (_here.TryGetValue(slot, out var active) && !active.Player.Reserved && active.Player.Duty == null &&
                            Battles.Volunteer(seat) != null)
                            active.Player.LeaveSoon();
                }
                if (most == 0)
                    _queue.Clear();
                if (_here.Count > most)
                    foreach (var (player, _) in _here.OrderByDescending(each => each.Key).Take(_here.Count - most).Select(each => each.Value))
                        player.LeaveUnlessNeeded();
                else if (most > 0 && !TryRecruit(most, stop))
                {
                    if (_here.Count > wanted)
                        _here.Values.Where(each => !each.Player.Reserved).OrderBy(each => each.Player.Adventurer)
                            .ThenBy(_ => _dice.Next()).FirstOrDefault().Player?.LeaveSoon();
                    else if (_here.Count < wanted)
                        Bring(most, stop);
                }
                if (_crowd is null)
                    Tell();
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                break;
            }
            catch (Exception e)
            {
                Break(e);
            }

            try
            {
                await Task.Delay(_crowd is null ? Some(Pace.Coming) : TimeSpan.FromMilliseconds(45), stop);
            }
            catch (OperationCanceledException)
            {
            }
        }
    }

    private void Bring(int most, CancellationToken stop)
    {
        int normal = _crowd is null ? most : WorldCrowd.Regular;
        int[] free = [.. Enumerable.Range(1, normal).Where(number => !_here.ContainsKey(number))];
        int number;
        if (_crowd is not null && _here.Keys.Count(key => key < WorldCrowd.First) >= normal)
        {
            if (_crowd.Promote() is not { } slot)
                return;
            number = slot;
        }
        else if (free.Length > 0)
            number = _here.IsEmpty && most >= 5 ? 5 : free[_dice.Next(free.Length)];
        else
            return;
        WakfuRules rules = settings.Rules();
        var duty = normal >= 10 && rules.SimulatedBattles ? Battles?.Volunteer(Array.IndexOf(Reserve, number)) : null;
        var player = new SimulatedPlayer(this, duty?.Account ?? CitizenProfile.Identity(number, normal, rules)) { Duty = duty };
        _here[number] = (player, Task.Run(() => player.RunAsync(stop), CancellationToken.None));
    }

    /// <summary>A line now and then with how many there are, instead of one for each thing they do.</summary>
    private void Tell()
    {
        if (_here.Count == _told || _toldAt != 0 && System.Diagnostics.Stopwatch.GetElapsedTime(_toldAt) < Between)
            return;
        if (_told < 0 && _here.IsEmpty)
            return;                                      // they have never been on
        (_told, _toldAt) = (_here.Count, System.Diagnostics.Stopwatch.GetTimestamp());
        log($"{_told} simulated players in the world, {_wins} fights won of {_fights}");
    }

    public void Fought(bool won)
    {
        Interlocked.Increment(ref _fights);
        if (won)
            Interlocked.Increment(ref _wins);
    }

    /// <summary>Something of theirs has gone wrong: it is told, but not once for each of them.</summary>
    public void Break(Exception e)
    {
        long before = Interlocked.Read(ref _brokeAt), now = System.Diagnostics.Stopwatch.GetTimestamp();
        if ((before == 0 || System.Diagnostics.Stopwatch.GetElapsedTime(before, now) > TimeSpan.FromMinutes(1)) && Interlocked.CompareExchange(ref _brokeAt, now, before) == before)
            log($"a simulated player has broken: {e}");
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await _living;
        try
        {
            await Task.WhenAll(_here.Values.Select(each => each.Playing)).WaitAsync(Patience);
        }
        catch (TimeoutException e)
        {
            Break(e);                                    // the server goes down all the same
            return;
        }

        _here.Clear();
        _stop.Dispose();
    }
}
