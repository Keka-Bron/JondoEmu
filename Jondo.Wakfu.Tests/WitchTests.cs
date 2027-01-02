using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>The Witch of Al Howin: nothing hurts her while one of her four effigies stands, and there are only so many turns to beat them.</summary>
public sealed class WitchTests
{
    private const int Effigy = 2107, Untouchable = 1533;
    private static readonly Place Lair = new(443, -27, 0, 0);

    private static (Fight Fight, Fighter Witch) Meet(string folder, int players, HandClock clock, Func<FightResult, Task> ended)
    {
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(folder);
        Challenger witch = new FightSpells(new SpellBook(folder), kinds).Of(kinds[Fight.Witch], 40, -1, Lair);
        var foe = new Challenger(1, ActorKind.Player, 1, 10, Lair) { Health = 1000, MovementPoints = 3, ActionPoints = 6 };
        var fight = new Fight(1, new Arena(Lair, new WorldMaps(folder)), [witch], [.. Enumerable.Range(1, players).Select(id => foe with { Id = id })], clock, ended) { Lots = new Random(1) };
        return (fight, fight.Fighters[0]);
    }

    /// <summary>The more there are against her, the more her effigies stand.</summary>
    [Theory]
    [InlineData(1, 4)]
    [InlineData(3, 7)]
    public void She_falls_with_the_last_of_her_effigies_and_not_before(int players, int health)
    {
        if (MapTests.Client is not { } folder)
            return;
        (Fight fight, Fighter witch) = Meet(folder, players, new HandClock(), _ => Task.CompletedTask);
        MonsterMind.Play(fight, witch);
        Fighter[] effigies = [.. fight.Fighters.Where(each => each.Who.Breed == Effigy)];
        Assert.Equal(4, effigies.Length);
        Assert.All(effigies, each => Assert.Equal(health, each.Health));
        Assert.NotNull(witch.InState(Untouchable));
        foreach (Fighter effigy in effigies)
        {
            Assert.Equal(0, witch.Hurt(100_000));
            Assert.True(witch.Alive);
            effigy.Hurt(effigy.Health);
        }

        witch.Rest();
        MonsterMind.Play(fight, witch);
        Assert.False(witch.Alive);
    }

    /// <summary>"You have [#1] turns left to defeat the Witch's Effigies."</summary>
    [Fact]
    public async Task Whoever_leaves_them_standing_too_long_has_lost()
    {
        if (MapTests.Client is not { } folder)
            return;
        var clock = new HandClock();
        bool ended = false;
        (Fight fight, Fighter witch) = Meet(folder, 2, clock, _ =>
        {
            ended = true;
            return Task.CompletedTask;
        });
        await fight.StartAsync();
        for (int second = 0; second < 300 && !ended; second++)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(5);
        }

        Assert.True(ended);
        Assert.True(witch.Alive);
        Assert.InRange(fight.Round, Fight.TurnsForEffigies, Fight.TurnsForEffigies + 1);
        Assert.All(fight.Fighters.Where(each => each.Team != witch.Team), each => Assert.False(each.Alive));
    }
}
