using System.Collections.Concurrent;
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
public sealed class WorldStates(Population population)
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

    /// <summary>The moment as the clock the client was given counts it (WorldEntry.ClockOf).</summary>
    public Func<DateTime, DateTime> GameTime { get; set; } = now => now;

    public SpellBook? Spells { get; set; }

    /// <summary>Whether a condition holds for a player.</summary>
    public Func<WakfuConnection, string, bool> Holds { get; set; } = (_, _) => true;

    /// <param name="putBy">The row of the client's table of effects that puts it.</param>
    /// <param name="keeps">Whether it is still there for who goes and comes back, as what has been drunk or eaten.</param>
    public async Task PutAsync(WakfuConnection client, int state, int putBy, int level = 1, bool keeps = false) =>
        await PutAsync(client, state, putBy, level, keeps, null);

    private async Task PutAsync(WakfuConnection client, int state, int putBy, int level, bool keeps, TimeSpan? left)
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
            if (!known.Replaceable || there.Level > level)
                return;
            await TakeAsync(client, state);
        }

        int whole = EffectExecution.StateOf(state, level);
        WorldEffect Told(int kind, int row, int value) => new(new EffectExecution(0, 0, kind, row, character.Id, character.Id, value) { Uid = Interlocked.Increment(ref _lastUid) });
        List<WorldEffect> effects = [];
        WorldEffect itself = Told(EffectAction.State, putBy, state);
        TimeSpan? time = known.SecondsAt(level) is > 0 and var seconds ? left ?? TimeSpan.FromSeconds(seconds) : null;
        (long, long)? lasts = time is { } still
            ? (new DateTimeOffset(GameTime(Clock.GetUtcNow().UtcDateTime - (TimeSpan.FromSeconds(known.SecondsAt(level)) - still)), TimeSpan.Zero).ToUnixTimeMilliseconds(), (long)still.TotalMilliseconds)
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
        if (keeps && time is { } kept)
            Traits?.Set(character.Id, $"{Lasting}{state}:{putBy}:{level}", (Clock.GetUtcNow() + kept).ToUnixTimeMilliseconds());
        foreach (WorldEffect effect in effects)
            await TellAsync(client, effect);
        if (time is { } lasting)
            _ = EndLaterAsync(client, put, lasting);
    }

    /// <summary>
    /// Somebody is in a world: it gets back what it had when it left and has not ended. What it has had since it came in
    /// its client keeps from world to world, and telling it again would have it announced again.
    /// </summary>
    public async Task ArriveAsync(WakfuConnection client)
    {
        if (client.Character is not { } character)
            return;
        foreach (var (name, until) in Traits?.Starting(character.Id, Lasting) ?? new Dictionary<string, long>())
        {
            string[] parts = name[Lasting.Length..].Split(':');
            if (parts.Length != 3 || !int.TryParse(parts[0], out int state) || !int.TryParse(parts[1], out int putBy) || !int.TryParse(parts[2], out int level))
                continue;
            TimeSpan left = DateTimeOffset.FromUnixTimeMilliseconds(until) - Clock.GetUtcNow();
            if (left <= TimeSpan.Zero)
                Traits!.Forget(character.Id, name);
            else if (!client.States.ContainsKey(state))
                await PutAsync(client, state, putBy, level, true, left);
        }
    }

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
        [.. (Traits?.Starting(character, Lasting) ?? new Dictionary<string, long>()).Where(each => DateTimeOffset.FromUnixTimeMilliseconds(each.Value) > Clock.GetUtcNow())
            .Select(each => each.Key[Lasting.Length..].Split(':')).Where(parts => parts.Length == 3).Select(parts => (int.Parse(parts[0]), int.Parse(parts[2])))];

    /// <summary>A hero eats or drinks something: it takes it to its fights, and shows it once it is played.</summary>
    /// <returns>False when that would leave nothing in it.</returns>
    public bool Keep(WakfuConnection client, long hero, SpellEffect effect, int level)
    {
        bool any = false;
        foreach (SpellEffect each in Within(effect).Where(each => !each.Waits && each.Values.Count > 0 && Holds(client, each.Criterion)))
        {
            int state = (int)each.Values[0].Base;
            if (Traits is not { } traits || Spells?.State(state) is not { } known || each.Action is not (EffectAction.PutState or EffectAction.TakeState))
                continue;
            int at = Math.Min(each.Action == EffectAction.PutState && each.Values.Count > 1 ? Math.Max(1, each.Values[1].Whole(level)) : 1, known.MaxLevel);
            if (each.Action == EffectAction.PutState && known.IsInstant)
            {
                foreach (SpellEffect more in known.Effects.Select(Spells.Effect).OfType<SpellEffect>().Where(more => more.IsAt(at)))
                    any |= Keep(client, hero, more, at);
                continue;
            }

            bool has = LastingOf(hero).Any(there => there.State == state), better = LastingOf(hero).Any(there => there.State == state && there.Level > at);
            if (each.Action == EffectAction.PutState ? known.SecondsAt(at) <= 0 || (has && (better || !known.Replaceable)) : !has)
                continue;
            foreach (string name in traits.Starting(hero, $"{Lasting}{state}:").Keys)
                traits.Forget(hero, name);
            if (each.Action == EffectAction.PutState)
                traits.Set(hero, $"{Lasting}{state}:{each.Id}:{at}", (Clock.GetUtcNow() + TimeSpan.FromSeconds(known.SecondsAt(at))).ToUnixTimeMilliseconds());
            any = true;
        }

        return any;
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
            switch (each.Action)
            {
                case EffectAction.PutState when each.Values.Count > 0:
                    await PutAsync(client, (int)each.Values[0].Base, each.Id, each.Values.Count > 1 ? Math.Max(1, each.Values[1].Whole(level)) : 1, keeps);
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

    public async Task TakeAsync(WakfuConnection client, params int[] states)
    {
        if (client.Character is { } character && Traits is { } traits)
            foreach (int state in states)
                foreach (string name in traits.Starting(character.Id, $"{Lasting}{state}:").Keys)
                    traits.Forget(character.Id, name);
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
