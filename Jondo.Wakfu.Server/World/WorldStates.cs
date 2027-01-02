using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.World;

/// <summary>A state that somebody has outside of fights, with what it brings.</summary>
/// <param name="Properties">What it lets its holder do in the worlds.</param>
public sealed record WorldState(int Id, int Level, IReadOnlyList<WorldEffect> Effects, IReadOnlyList<int> Properties)
{
    /// <summary>Whether it comes from what somebody has eaten or drunk: it is of that one alone, and not of those that go with it.</summary>
    public bool Personal { get; init; }
}

/// <summary>The states that players have outside of fights: the client is told of each, and of what it brings.</summary>
public sealed partial class WorldStates(Population population)
{
    /// <summary>What a state does to its holder there: it gives it a property.</summary>
    private const int GivesProperty = 449;

    /// <summary>Any row will do for what puts a state, but the client has to be told of one.</summary>
    public const int AnyRow = 223;

    /// <summary>
    /// The things that let whoever has them go where the others cannot, and the property each gives, by the client's own lists (eKh and
    /// eMa): to jump over gaps, climb cliffs, walk on clouds and swim; and on the island of the Bellaphones to climb the high cliffs with
    /// a hair, to swim with a scale and to fly with a feather. The client looks for the property only, and never for the thing.
    /// </summary>
    internal static IReadOnlyDictionary<int, int> Relics { get; } = new Dictionary<int, int>
    {
        [18103] = 85, [19434] = 105, [20784] = 117, [21599] = 118, [33627] = 10, [33628] = 11, [33629] = 9,
    };

    /// <summary>
    /// Some of the rows of the client that give a property, one for each of those things: which property goes with the effect, and with
    /// the same row for all, the last one would take the others away.
    /// </summary>
    internal static readonly int[] PropertyRows = [117384, 117385, 117386, 117387, 117388, 117389, 117390];

    /// <summary>How deep effects are followed inside others.</summary>
    private const int Deepest = 6;

    /// <summary>
    /// The effects of a state that only say something of its holder: an empty one, those that add to a characteristic and
    /// those of the work (classes fbT, fbf, fbc and fbM of the client). The client is told of them as of effects of the
    /// state: its window of states is made of them, and shows nothing of a state that comes alone (bke.w, bmL.dww).
    /// </summary>
    private static readonly HashSet<int> Shown =
    [
        400, 20, 26, 31, 33, 38, 39, 41, 43, 46, 70, 71, 80, 82, 83, 84, 85, 120, 122, 123, 124, 125, 126, 127, 149, 150, 151, 160, 162, 166,
        171, 173, 175, 177, 180, 183, 184, 185, 191, 193, 235, 236, 819, 875, 918, 988, 991, 1010, 1050, 1051, 1052, 1053, 1054, 1055, 1067,
        1085, 1087, 1090, 1095, 2000, 2001, 2002, 2003, 2004, 2006, 2007, 2008,
    ];

    /// <summary>How the states that last beyond a connection are named among the traits of a character.</summary>
    private const string Lasting = "state:";

    /// <summary>Where the states from items are written down until they end; without it they go with the connection.</summary>
    public IWakfuTraits? Traits { get; set; }

    private long _lastUid = 1L << 40;                    // far from those of the fights

    public TimeProvider Clock { get; init; } = TimeProvider.System;

    public SpellBook? Spells { get; set; }

    /// <summary>Whether a condition holds for a player.</summary>
    public Func<WakfuConnection, string, bool> Holds { get; set; } = (_, _) => true;

    /// <summary>What is written down of a state that no time ends, such as that of a dish, which is there for some fights.</summary>
    private const long Endless = long.MaxValue;

    /// <summary>What is written down is a moment from here on, in milliseconds, and below it the time that is left: the longest there is has a hundred hours.</summary>
    private const long FirstMoment = 100_000_000_000;

    /// <summary>Since when the time that each character plays has not been taken from what it has written down.</summary>
    private readonly Dictionary<long, DateTimeOffset> _playing = [];

    /// <summary>The characters that go with each player, the one it leads among them.</summary>
    private readonly Dictionary<WakfuConnection, HashSet<long>> _with = [];
    private readonly Lock _counting = new();

    /// <summary>
    /// Who is with a player from now on, the one it leads and its heroes: their potions run down while they are, and those of whoever is no longer among them stand still.
    /// </summary>
    public void Count(WakfuConnection client, IReadOnlyCollection<long> with)
    {
        if (client.IsSimulated)
            return;
        lock (_counting)
        {
            HashSet<long> now = [.. with], before = _with.GetValueOrDefault(client) ?? [];
            foreach (long gone in before.Except(now).Where(each => !_with.Any(other => other.Key != client && other.Value.Contains(each))).ToList())
            {
                Settle(gone);
                _playing.Remove(gone);
            }

            foreach (long come in now.Where(each => !_playing.ContainsKey(each)).ToList())
            {
                _playing[come] = Clock.GetUtcNow();
                Settle(come);
            }

            if (now.Count > 0)
                _with[client] = now;
            else
                _with.Remove(client);
        }
    }

    /// <summary>
    /// Before the time that is played was counted, the moment when a potion was to end was written down, and it ran down for whoever was away. What each still had when
    /// the server begins is what it has from then on, whenever it comes back.
    /// </summary>
    public void Upgrade()
    {
        foreach (var (character, name, value) in Traits?.OfAll(Lasting) ?? [])
            if (value is >= FirstMoment and < Endless && int.TryParse(name[Lasting.Length..].Split(':')[0], out int state) && Spells?.State(state) is { InRealTime: false })
                if (Left(character, state, value) is { } left && left > TimeSpan.Zero)
                    Traits!.Set(character, name, (long)left.TotalMilliseconds);
                else
                    Traits!.Forget(character, name);
    }

    /// <summary>Writes down what everybody has left: with the server stopped at once, no more than what has gone since is given back.</summary>
    public void Settle()
    {
        lock (_counting)
            foreach (long each in _playing.Keys.ToList())
                Settle(each);
    }

    /// <summary>Writes down what the potions of a character have left, by the time it has played; those whose time is over go.</summary>
    private void Settle(long character)
    {
        if (Traits is not { } traits)
            return;
        lock (_counting)
        {
            foreach (var (name, state, _, _, value) in Written(character))
                if (Spells?.State(state) is { InRealTime: false } && value != Endless && Left(character, state, value) is { } left)
                {
                    long ms = (long)left.TotalMilliseconds;
                    if (ms <= 0)
                        traits.Forget(character, name);
                    else if (ms != value)
                        traits.Set(character, name, ms);
                }

            if (_playing.ContainsKey(character))
                _playing[character] = Clock.GetUtcNow();
        }
    }

    /// <summary>How long something written down still lasts; null is with no end.</summary>
    private TimeSpan? Left(long character, int state, long value)
    {
        if (value == Endless)
            return null;
        // That of real time; and of all, before the time that is played was counted (Upgrade).
        if (value >= FirstMoment)
            return DateTimeOffset.FromUnixTimeMilliseconds(value) - Clock.GetUtcNow();
        lock (_counting)
            return TimeSpan.FromMilliseconds(value) - (_playing.TryGetValue(character, out DateTimeOffset since) ? Clock.GetUtcNow() - since : TimeSpan.Zero);
    }

    private static string NameOf(int state, int putBy, int level) => $"{Lasting}{state}:{putBy}:{level}";

    /// <summary>What a character has written down.</summary>
    private List<(string Name, int State, int PutBy, int Level, long Value)> Written(long character)
    {
        List<(string, int, int, int, long)> all = [];
        foreach (var (name, value) in Traits?.Starting(character, Lasting) ?? new Dictionary<string, long>())
            if (name[Lasting.Length..].Split(':') is { Length: 3 } parts && int.TryParse(parts[0], out int state) && int.TryParse(parts[1], out int putBy) && int.TryParse(parts[2], out int level))
                all.Add((name, state, putBy, level, value));
        return all;
    }

    private void WriteDown(long character, SpellState known, int putBy, int level, TimeSpan? left)
    {
        if (Traits is not { } traits || left is null && !(known.OutlivesFights && known.IsSeen))
            return;
        lock (_counting)
        {
            Settle(character);
            foreach (string name in traits.Starting(character, $"{Lasting}{known.Id}:").Keys)
                traits.Forget(character, name);
            traits.Set(character, NameOf(known.Id, putBy, level), left is not { } time ? Endless
                : known.InRealTime ? (Clock.GetUtcNow() + time).ToUnixTimeMilliseconds() : (long)time.TotalMilliseconds);
        }
    }

    /// <summary>The level of a state once it is put on somebody who may be in it: those that add up do so, and some give way to one that is not lower; null when nothing changes.</summary>
    private static int? NextLevel(SpellState known, int? has, int level) => has is not { } before ? Math.Min(level, known.MaxLevel)
        : known.Cumulative ? before < known.MaxLevel || known.RenewedAtMost ? Math.Min(before + level, known.MaxLevel) : null
        : known.Replaceable && Math.Min(level, known.MaxLevel) >= before ? Math.Min(level, known.MaxLevel) : null;

    /// <summary>What sets the rows of the states off in the world, by the client's numbers: a fight is won, a fight is over (before and after its gains), and somebody falls.</summary>
    private const int FightWon = Fights.FightEvent.FightWon, FightEnds = Fights.FightEvent.FightEnds, FightOver = Fights.FightEvent.FightOver, Falls = Fights.FightEvent.Death;

    /// <summary>The level a state still has after some of what its rows wait for; zero when it is gone.</summary>
    private int LevelAfter(SpellState known, int level, IReadOnlyCollection<int> events, Func<string, bool> holds)
    {
        if (known.EndedBy.Any(events.Contains) || events.Contains(FightOver) && !known.OutlivesFights)
            return 0;
        foreach (SpellEffect row in known.Effects.Select(Spells!.Effect).OfType<SpellEffect>()
                     .Where(row => row.Waits && row.IsAt(level) && row.Triggers.Where((_, at) => at is not (2 or 6)).Any(list => list.Any(events.Contains)) && holds(row.Criterion)).ToList())
            foreach (SpellEffect each in Within(row).Where(each => each.Action == EffectAction.TakeState && each.Values.Count > 0 && (int)each.Values[0].Base == known.Id && (each == row || holds(each.Criterion))))
                level = LevelsOf(each, level) is > 0 and var some ? Math.Max(0, level - some) : 0;
        return level;
    }

    /// <summary>How many levels an effect takes from a state; zero is all of them.</summary>
    private static int LevelsOf(SpellEffect takes, int level) => takes.Values.Count > 1 ? Math.Max(0, takes.Values[1].Whole(level)) : 0;

    /// <summary>
    /// A character has come out of a fight: what it had eaten for some fights has one less after one it has won, and what was for that fight alone goes. Its client is told
    /// when it closes the fight (<see cref="AgainAsync"/>).
    /// </summary>
    /// <param name="model">What kind of fight it was, by the client's numbers: some potions only count those with monsters.</param>
    public void Fought(WakfuConnection client, long character, bool won, bool fell, int model)
    {
        if (Traits is not { } traits || Spells is null)
            return;
        List<int> events = [FightEnds, FightOver];
        if (won)
            events.Add(FightWon);
        if (fell)
            events.Add(Falls);
        // Asked before the time is held still: what the conditions look at may wait for it.
        var changed = Written(character).Select(each => (each.Name, each.State, each.PutBy, each.Level, After: Spells.State(each.State) is { } known
            ? LevelAfter(known, each.Level, events, when => Holds(client, FightModel().Replace(when, model.ToString(CultureInfo.InvariantCulture)))) : each.Level))
            .Where(each => each.After != each.Level).ToList();
        lock (_counting)
            foreach (var (name, state, putBy, _, after) in changed)
                if (traits.Of(character, name) is { } value)
                {
                    traits.Forget(character, name);
                    if (after > 0)
                        traits.Set(character, NameOf(state, putBy, after), value);
                }
    }

    [GeneratedRegex(@"GetFightModel\s*\(\s*\)", RegexOptions.IgnoreCase)]
    private static partial Regex FightModel();

    [GeneratedRegex(@"GetTriggeringEffectId\s*\(\s*\)", RegexOptions.IgnoreCase)]
    private static partial Regex TriggeringEffect();

    /// <summary>What an effect of an item sets off besides doing it, which ends what was eaten before: one dish of a kind takes the place of another.</summary>
    private static IReadOnlyList<int> SetOffBy(SpellEffect effect) => effect.Triggers.ElementAtOrDefault(6) ?? [];

    public static bool EndsOthers(SpellEffect effect) => SetOffBy(effect).Count > 0;

    /// <summary>The states among some that something ends as it is eaten.</summary>
    private List<int> EndedBy(WakfuConnection client, IEnumerable<(int State, int Level)> held, SpellEffect row, int but) => SetOffBy(row) is not { Count: > 0 } events ? []
        : [.. held.Where(each => each.State != but && Spells?.State(each.State) is { } known
            && LevelAfter(known, each.Level, events, when => Holds(client, TriggeringEffect().Replace(when, row.Id.ToString(CultureInfo.InvariantCulture)))) < each.Level).Select(each => each.State)];

    /// <summary>The states among some that go as another comes: by what that one sets off, and those it takes away itself, as a flask of wisdom does with the potion.</summary>
    private List<int> ReplacedBy(WakfuConnection client, IReadOnlyList<(int State, int Level)> held, SpellState known, int level) =>
        [.. known.Effects.Select(Spells!.Effect).OfType<SpellEffect>().Where(row => !row.Waits && row.IsAt(level) && Holds(client, row.Criterion)).SelectMany(row => row.Action == EffectAction.TakeState && row.Values.Count > 0
            ? held.Select(each => each.State).Where(each => each == (int)row.Values[0].Base && each != known.Id) : EndedBy(client, held, row, known.Id)).Distinct()];

    /// <summary>What somebody has eaten or drunk, of the one that is played or of a hero.</summary>
    private IReadOnlyList<(int State, int Level)> HeldBy(WakfuConnection client, long who) =>
        client.Character?.Id == who ? [.. client.States.Values.Where(each => each.Personal).Select(each => (each.Id, each.Level))] : LastingOf(who);

    private static int LevelOf(SpellEffect puts, int level) => puts.Values.Count > 1 ? Math.Max(1, puts.Values[1].Whole(level)) : 1;

    /// <summary>What a client is told for somebody who is not a player to be in a state.</summary>
    internal WorldEffect On(long actor, int state, int level)
    {
        var told = new EffectExecution(0, 0, EffectAction.State, AnyRow, actor, actor, state) { Uid = Interlocked.Increment(ref _lastUid) };
        return new WorldEffect(told with { State = EffectExecution.StateOf(state, level), Origin = (EffectOrigin.World, 1) });
    }

    /// <summary>Puts a state at a level, or at the one after that which it has: by itself it might add both up.</summary>
    public async Task RaiseAsync(WakfuConnection client, int state, int level)
    {
        if (client.States.TryGetValue(state, out WorldState? there))
        {
            level = there.Level + 1;
            await TakeAsync(client, state);
        }

        await PutAsync(client, state, AnyRow, level, keeps: true);
    }

    /// <param name="putBy">The row of the client's table of effects that puts it.</param>
    /// <param name="keeps">Whether it is still there for who goes and comes back, as what has been drunk or eaten.</param>
    public async Task PutAsync(WakfuConnection client, int state, int putBy, int level = 1, bool keeps = false) =>
        await PutAsync(client, state, putBy, level, keeps, null, again: false);

    /// <param name="again">Whether it is there already, and only its client has to hear of it.</param>
    private async Task PutAsync(WakfuConnection client, int state, int putBy, int level, bool keeps, TimeSpan? left, bool again)
    {
        if (client.Character is not { } character || Spells?.State(state) is not { } known)
            return;
        level = Math.Min(level, known.MaxLevel);
        if (known.IsInstant)
        {
            foreach (SpellEffect each in known.Effects.Select(Spells.Effect).OfType<SpellEffect>().Where(each => each.IsAt(level)))
                await DoAsync(client, each, level, keeps);
            return;
        }

        if (client.States.TryGetValue(state, out WorldState? there))
        {
            int? next = keeps ? NextLevel(known, there.Level, level) : known.Replaceable && there.Level <= level ? level : null;
            if (next is null)
                return;
            level = next.Value;
            await TakeAsync(client, state);
        }

        if (keeps && !again && ReplacedBy(client, HeldBy(client, character.Id), known, level) is { Count: > 0 } replaced)
            await TakeAsync(client, [.. replaced]);

        int whole = EffectExecution.StateOf(state, level);
        WorldEffect Told(int kind, int row, int value) => new(new EffectExecution(0, 0, kind, row, character.Id, character.Id, value) { Uid = Interlocked.Increment(ref _lastUid) });
        List<WorldEffect> effects = [];
        WorldEffect itself = Told(EffectAction.State, putBy, state);
        TimeSpan? time = known.SecondsAt(level) is > 0 and var seconds ? left ?? TimeSpan.FromSeconds(seconds) : null;
        (long, long)? lasts = time is { } still
            ? ((Clock.GetUtcNow() - (TimeSpan.FromSeconds(known.SecondsAt(level)) - still)).ToUnixTimeMilliseconds(), (long)still.TotalMilliseconds)
            : null;
        effects.Add(itself with { Effect = itself.Effect with { State = whole, Lasts = lasts, Origin = (EffectOrigin.World, 1) } });
        List<int> properties = [];
        foreach (SpellEffect each in known.Effects.Select(Spells.Effect).OfType<SpellEffect>().Where(each => each.Action == GivesProperty && each.Values.Count > 0 && Holds(client, each.Criterion)))
        {
            WorldEffect more = Told(each.Action, each.Id, (int)each.Values[0].Base);
            effects.Add(more with { Effect = more.Effect with { Stays = true, Origin = (EffectOrigin.State, whole) } });
            properties.Add((int)each.Values[0].Base);
        }

        foreach (SpellEffect each in known.Effects.Select(Spells.Effect).OfType<SpellEffect>().Where(each => Shown.Contains(each.Action) && !each.Waits && each.IsAt(level) && Holds(client, each.Criterion)))
        {
            WorldEffect more = Told(each.Action, each.Id, each.Values.Count > 0 ? each.Values[0].Whole(level) : 0);
            effects.Add(more with { Effect = more.Effect with { Stays = true, Origin = (EffectOrigin.State, whole) } });
        }

        var put = new WorldState(state, level, effects, properties) { Personal = keeps };
        client.States[state] = put;
        // Written down before it is told: whoever is cut off at that moment has used up the potion all the same.
        if (keeps && !again)
            WriteDown(character.Id, known, putBy, level, time);
        foreach (WorldEffect effect in effects)
            if (!again || !IsBrought(effect))
                await TellAsync(client, effect);
            else
            {
                await client.SendAsync(new WorldEffectKept(effect.Effect));
                await population.TellAroundAsync(client, effect);
            }
        if (time is { } lasting)
            _ = EndLaterAsync(client, put, lasting);
    }

    /// <summary>Somebody is in a world: it gets back what it had when it left and has not ended, and sees what it has had since it came in.</summary>
    public async Task ArriveAsync(WakfuConnection client)
    {
        if (client.Character is not { } character)
            return;
        lock (_counting)
            Count(client, [character.Id, .. _with.GetValueOrDefault(client) ?? []]);
        await ShowAsync(client);
        foreach (var (name, state, putBy, level, value) in Written(character.Id))
        {
            TimeSpan? left = Left(character.Id, state, value);
            if (left <= TimeSpan.Zero)
                Traits!.Forget(character.Id, name);
            else if (!client.States.ContainsKey(state))
                await PutAsync(client, state, putBy, level, true, left, again: true);
        }
    }

    /// <summary>
    /// Tells a client again what the states of its character bring. It keeps the states, but takes what comes from them away each time that it works its character out
    /// anew, as when it comes into another world or plays another build (eKt.f, bes.a and fek.c: all that is of a state of the world), and its bar of bonuses is made of that alone.
    /// </summary>
    public static Task ShowAsync(WakfuConnection client) => ShowAsync(client, _ => true);

    private static async Task ShowAsync(WakfuConnection client, Func<EffectExecution, bool> which)
    {
        foreach (WorldEffect effect in client.States.Values.SelectMany(state => state.Effects.Where(each => IsBrought(each) && which(each.Effect))))
            await client.SendAsync(new WorldEffectKept(effect.Effect));
    }

    /// <summary>Whether it is something that a state brings, and not the state.</summary>
    private static bool IsBrought(WorldEffect effect) => effect.Effect.Origin is { Kind: EffectOrigin.State };

    /// <summary>Somebody is in a world: its client has forgotten in the last one what its things let it do.</summary>
    public Task RelicsAgainAsync(WakfuConnection client)
    {
        client.Relics.Clear();
        return RelicsAsync(client);
    }

    /// <summary>Tells the client of somebody what the things it has let it do, when it does not know yet.</summary>
    public async Task RelicsAsync(WakfuConnection client)
    {
        if (client is not { Character: { } character, Belongings: { } belongings, IsSimulated: false })
            return;
        foreach (var (at, (thing, property)) in Relics.Index())
            if (belongings.Count(thing) > 0 && client.Relics.TryAdd(thing, 0))
                await client.SendAsync(new WorldEffect(new EffectExecution(0, 0, GivesProperty, PropertyRows[at], character.Id, character.Id, property)
                {
                    Uid = Interlocked.Increment(ref _lastUid), Stays = true, Origin = (EffectOrigin.World, 1),
                }));
    }

    /// <summary>
    /// The client of somebody has closed a fight: what it has eaten or drunk goes again with the time it has left. With the end of
    /// what a fight says of the same state the client takes away the one of the world too.
    /// </summary>
    public async Task AgainAsync(WakfuConnection client)
    {
        await ShedAsync(client, [.. client.States.Values.Where(state => state.Personal).Select(state => state.Id)]);
        await ArriveAsync(client);
    }

    /// <summary>What somebody who is not played now has eaten or drunk, and still lasts. Its client is told when it is played.</summary>
    public IReadOnlyList<(int State, int Level)> LastingOf(long character) =>
        [.. Written(character).Where(each => !(Left(character, each.State, each.Value) <= TimeSpan.Zero)).Select(each => (each.State, each.Level))];

    /// <summary>A hero eats or drinks something: it takes it to its fights, and shows it once it is played.</summary>
    /// <returns>False when that would leave nothing in it.</returns>
    public bool Keep(WakfuConnection client, long hero, SpellEffect effect, int level)
    {
        bool any = false;
        foreach (SpellEffect each in Within(effect).Where(each => !each.Waits && Holds(client, each.Criterion)))
        {
            foreach (int over in EndedBy(client, LastingOf(hero), each, 0))
                Forget(hero, over);
            if (each.Values.Count == 0)
                continue;
            int state = (int)each.Values[0].Base;
            if (Traits is not { } traits || Spells?.State(state) is not { } known || each.Action is not (EffectAction.PutState or EffectAction.TakeState))
                continue;
            int at = Math.Min(LevelOf(each, level), known.MaxLevel);
            if (each.Action == EffectAction.PutState && known.IsInstant)
            {
                foreach (SpellEffect more in known.Effects.Select(Spells.Effect).OfType<SpellEffect>().Where(more => more.IsAt(at)))
                    any |= Keep(client, hero, more, at);
                continue;
            }

            int? has = LastingOf(hero).Where(there => there.State == state).Select(there => (int?)there.Level).FirstOrDefault();
            if (each.Action == EffectAction.TakeState)
            {
                if (has is null)
                    continue;
                Forget(hero, state);
            }
            else
            {
                TimeSpan? time = known.SecondsAt(at) is > 0 and var seconds ? TimeSpan.FromSeconds(seconds) : null;
                if (time is null && !(known.OutlivesFights && known.IsSeen) || NextLevel(known, has, at) is not { } next)
                    continue;
                foreach (int gone in ReplacedBy(client, LastingOf(hero), known, next))
                    Forget(hero, gone);
                WriteDown(hero, known, each.Id, next, time);
            }

            any = true;
        }

        return any;
    }

    private void Forget(long character, int state)
    {
        if (Traits is { } traits)
            foreach (string name in traits.Starting(character, $"{Lasting}{state}:").Keys)
                traits.Forget(character, name);
    }

    /// <summary>How much of what has been played a server that is killed gives back at most.</summary>
    private static readonly TimeSpan BetweenSettlings = TimeSpan.FromMinutes(1);

    public Func<WakfuConnection, bool> IsFighting { get; init; } = _ => false;

    /// <summary>
    /// Every so often writes down what everybody has left, and tells the clients what their states bring: one that has taken it away by itself, as after a build that is
    /// changed and not saved, says nothing of it. What is drawn on somebody is left out, for it would be drawn again.
    /// </summary>
    public async Task WatchAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(BetweenSettlings, Clock);
        try
        {
            await timer.EachAsync(async () =>
            {
                Settle();
                foreach (WakfuConnection client in population.Everybody().Where(each => !each.IsSimulated && !each.States.IsEmpty && !IsFighting(each)))
                    try
                    {
                        await ShowAsync(client, effect => Spells?.Effect((int)effect.EffectUid)?.IsPictured != true);
                    }
                    catch (Exception e) when (e is IOException or ObjectDisposedException)
                    {
                        // It has gone meanwhile.
                    }
            }, stop);
        }
        catch (OperationCanceledException)
        {
            Settle();
        }
    }

    private async Task EndLaterAsync(WakfuConnection client, WorldState put, TimeSpan time)
    {
        await Task.Delay(time, Clock);
        if (client.States.TryGetValue(put.Id, out WorldState? there) && ReferenceEquals(there, put))
            await TakeAsync(client, put.Id);
    }

    private async Task TellAsync(WakfuConnection client, IToClient what)
    {
        await client.SendAsync(what);
        await population.TellAroundAsync(client, what);
    }

    /// <summary>Those an effect gathers, or itself.</summary>
    private IEnumerable<SpellEffect> Within(SpellEffect effect, int deep = Deepest) =>
        !EffectAction.Gathers(effect.Action) || deep == 0 ? [effect] : Spells?.Within(effect).SelectMany(each => Within(each, deep - 1)) ?? [];

    /// <summary>Whether an effect changes something of somebody who is in no fight: there everybody has all its health.</summary>
    public bool DoesSomething(SpellEffect effect) => Within(effect).Any(each => each.Action is EffectAction.PutState or EffectAction.TakeState);

    /// <summary>What the states of somebody add up to for its work: one of the actions of <see cref="EffectAction"/> that say in which craft, or in all.</summary>
    public int ForWork(WakfuConnection client, int action, int craft) => client.States.Values.Sum(state => (Spells?.State(state.Id)?.Effects ?? [])
        .Select(Spells!.Effect).OfType<SpellEffect>().Where(each => each.IsAt(state.Level) && Holds(client, each.Criterion)).SelectMany(each => Within(each))
        .Sum(each => each.ForWork(action, craft, state.Level)));

    /// <summary>Whether an effect takes a state away, by itself or by what it puts.</summary>
    public bool Ends(SpellEffect effect, int state) => Within(effect).Any(each => each.Values.Count > 0 && (each.Action == EffectAction.TakeState && (int)each.Values[0].Base == state
        || each.Action == EffectAction.PutState && Spells?.State((int)each.Values[0].Base) is { IsInstant: true } brief && brief.Effects.Select(Spells.Effect).OfType<SpellEffect>().Any(inner => Ends(inner, state))));

    /// <summary>Carries out on somebody what an item, or a state that does not stay, does in the world.</summary>
    public async Task DoAsync(WakfuConnection client, SpellEffect effect, int level, bool keeps = false)
    {
        if (client.Character is not { } character)
            return;
        foreach (SpellEffect each in Within(effect).Where(each => !each.Waits && Holds(client, each.Criterion)).ToList())
        {
            if (keeps && EndedBy(client, HeldBy(client, character.Id), each, 0) is { Count: > 0 } over)
                await TakeAsync(client, [.. over]);
            switch (each.Action)
            {
                case EffectAction.PutState when each.Values.Count > 0:
                    await PutAsync(client, (int)each.Values[0].Base, each.Id, LevelOf(each, level), keeps);
                    break;
                case EffectAction.TakeState when each.Values.Count > 0:
                    await TakeAsync(client, (int)each.Values[0].Base);
                    break;
                case EffectAction.DoesEmote or EffectAction.OnlyShows:
                    await TellAsync(client, new WorldEffect(new EffectExecution(0, 0, each.Action, each.Id, character.Id, character.Id, each.Values.Count > 0 ? (int)each.Values[0].Base : 0)
                    {
                        Uid = Interlocked.Increment(ref _lastUid),
                    }));
                    break;
            }
        }
    }

    public async Task TakeAsync(WakfuConnection client, params int[] states)
    {
        if (client.Character is { } character)
            foreach (int state in states)
                Forget(character.Id, state);
        await ShedAsync(client, states);
    }

    /// <summary>Takes states from what a client shows, such as when it goes on as somebody else: what lasts stays written down.</summary>
    public async Task ShedAsync(WakfuConnection client, params int[] states)
    {
        foreach (int state in states)
            if (client.States.TryRemove(state, out WorldState? gone) && client.Character is { } character)
                foreach (WorldEffect effect in gone.Effects.Reverse())
                {
                    var ends = new WorldEffectEnds(character.Id, effect.Effect.Uid);
                    await client.SendAsync(ends);
                    await population.TellAroundAsync(client, ends);
                }
    }

    /// <summary>What somebody has to be told of a player it has just seen.</summary>
    public static IEnumerable<IToClient> Of(WakfuConnection client) => client.States.Values.SelectMany(state => state.Effects);
}
