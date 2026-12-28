using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Builds;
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

    /// <summary>A Bellaphone has gone further with one of its dragons, which gives it a passive spell.</summary>
    /// <param name="builds">Those that kept a place for the spell from before it had to be earned have it there again.</param>
    public async Task TellLineageAsync(WakfuConnection client, WakfuCharacter character, LineageSheet now, int risen, IEnumerable<Build> builds)
    {
        await client.SendAsync(new LineageNow(character.Id, now));
        if (Spells is not { } spells)
            return;
        int level = Experience.LevelAt(character.Experience);
        int At(int dragon, int less) => now.Levels.GetValueOrDefault(dragon) - (dragon == risen ? less : 0);
        HashSet<int> had = [.. spells.Of(character.Breed, level, dragon => At(dragon, 1)).Select(spell => spell.Id)];
        List<int> learned = [.. spells.Of(character.Breed, level, dragon => At(dragon, 0)).Select(spell => spell.Id).Where(id => !had.Contains(id))];
        if (learned.Count == 0)
            return;
        await client.SendAsync(new SpellsLearned(character.Id, level, learned));
        foreach (Build build in builds.Where(build => build.Passive?.Intersect(learned).Any() == true))
            await client.SendAsync(new DeckNow(character.Id, SpellDeck.Of(spells, character.Breed, level, build, dragon => At(dragon, 0))));
    }
}
