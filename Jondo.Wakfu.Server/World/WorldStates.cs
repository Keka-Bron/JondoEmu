using System.Collections.Concurrent;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.World;

/// <summary>A state that somebody has outside of fights, with what it brings.</summary>
/// <param name="Properties">What it lets its holder do in the worlds.</param>
public sealed record WorldState(int Id, IReadOnlyList<WorldEffect> Effects, IReadOnlyList<int> Properties);

/// <summary>The states that players have outside of fights: the client is told of each, and of what it brings.</summary>
public sealed class WorldStates(Population population)
{
    /// <summary>What a state does to its holder there: it gives it a property.</summary>
    private const int GivesProperty = 449;

    private long _lastUid = 1L << 40;                    // far from those of the fights

    public SpellBook? Spells { get; set; }

    /// <summary>Whether a condition holds for a player.</summary>
    public Func<WakfuConnection, string, bool> Holds { get; set; } = (_, _) => true;

    /// <param name="putBy">The row of the client's table of effects that puts it.</param>
    public async Task PutAsync(WakfuConnection client, int state, int putBy)
    {
        if (client.Character is not { } character || Spells?.State(state) is not { } known || client.States.ContainsKey(state))
            return;
        int whole = EffectExecution.StateOf(state, 1);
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

        client.States[state] = new WorldState(state, effects, properties);
        foreach (WorldEffect effect in effects)
        {
            await client.SendAsync(effect);
            await population.TellAroundAsync(client, effect);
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
