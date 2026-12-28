using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Characters;

/// <summary>What the client is told when a character knows more: its experience, and the spells of the levels it has gained.</summary>
public sealed class Learning
{
    public SpellBook? Spells { get; set; }

    /// <summary>Whoever has something for a character that has gained levels.</summary>
    public Func<WakfuConnection, WakfuCharacter, Task> Risen { get; set; } = (_, _) => Task.CompletedTask;

    /// <param name="character">With what it already has learned in it, of which <paramref name="earned"/> is new.</param>
    /// <returns>How many levels it has gained.</returns>
    public async Task<int> TellAsync(WakfuConnection client, WakfuCharacter character, long earned)
    {
        int before = Experience.LevelAt(character.Experience - earned), level = Experience.LevelAt(character.Experience);
        await client.SendAsync(new ExperienceGain(character.Id, earned, level - before));
        if (level > before && Spells?.Of(character.Breed, level).Where(spell => spell.FromLevel > before).Select(spell => spell.Id).ToList() is { Count: > 0 } learned)
            await client.SendAsync(new SpellsLearned(character.Id, level, learned));
        if (level > before)
            await Risen(client, character);
        return level - before;
    }
}
