using System.Collections.Concurrent;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.World;

/// <summary>A state that somebody has outside of fights, with what it brings.</summary>
/// <param name="Properties">What it lets its holder do in the worlds.</param>
public sealed record WorldState(int Id, int Level, IReadOnlyList<WorldEffect> Effects, IReadOnlyList<int> Properties);

/// <summary>The states that players have outside of fights: the client is told of each, and of what it brings.</summary>
public sealed class WorldStates(Population population)
{
    /// <summary>What a state does to its holder there: it gives it a property.</summary>
    private const int GivesProperty = 449;

    /// <summary>Any row will do for what puts a state, but the client has to be told of one.</summary>
    public const int AnyRow = 223;

    /// <summary>How deep effects are followed inside others.</summary>
    private const int Deepest = 6;

    private long _lastUid = 1L << 40;                    // far from those of the fights

    public TimeProvider Clock { get; init; } = TimeProvider.System;

    public SpellBook? Spells { get; set; }

    /// <summary>Whether a condition holds for a player.</summary>
    public Func<WakfuConnection, string, bool> Holds { get; set; } = (_, _) => true;

    /// <param name="putBy">The row of the client's table of effects that puts it.</param>
    public async Task PutAsync(WakfuConnection client, int state, int putBy, int level = 1)
    {
        if (client.Character is not { } character || Spells?.State(state) is not { } known)
            return;
        level = Math.Min(level, known.MaxLevel);
        if (known.IsInstant)
        {
            foreach (SpellEffect each in known.Effects.Select(Spells.Effect).OfType<SpellEffect>().Where(each => each.IsAt(level)))
                await DoAsync(client, each, level);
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
        effects.Add(itself with { Effect = itself.Effect with { State = whole } });
        List<int> properties = [];
        foreach (SpellEffect each in known.Effects.Select(Spells.Effect).OfType<SpellEffect>().Where(each => each.Action == GivesProperty && each.Values.Count > 0 && Holds(client, each.Criterion)))
        {
            WorldEffect more = Told(each.Action, each.Id, (int)each.Values[0].Base);
            effects.Add(more with { Effect = more.Effect with { Stays = true, Origin = (EffectOrigin.State, whole) } });
            properties.Add((int)each.Values[0].Base);
        }

        var put = new WorldState(state, level, effects, properties);
        client.States[state] = put;
        foreach (WorldEffect effect in effects)
            await TellAsync(client, effect);
        if (known.SecondsAt(level) is > 0 and var seconds)
            _ = EndLaterAsync(client, put, TimeSpan.FromSeconds(seconds));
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
    public async Task DoAsync(WakfuConnection client, SpellEffect effect, int level)
    {
        if (client.Character is not { } character)
            return;
        foreach (SpellEffect each in Within(effect).Where(each => !each.Waits && Holds(client, each.Criterion)).ToList())
            switch (each.Action)
            {
                case EffectAction.PutState when each.Values.Count > 0:
                    await PutAsync(client, (int)each.Values[0].Base, each.Id, each.Values.Count > 1 ? Math.Max(1, each.Values[1].Whole(level)) : 1);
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
