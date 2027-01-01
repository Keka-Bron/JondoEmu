using Jondo.Wakfu.Protocol.Messages;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>
/// The mimics of the dungeons. The client has nearly all of it: one of the enemies goes with a state that nobody sees, and when it is beaten with more of its side
/// left a mimic comes out of it, or six of them five times in a hundred. Which one goes by the level, the dungeon and the stasis, and another state says how it
/// runs, what it takes from afar and when it is gone.
/// </summary>
public sealed partial class Fight
{
    /// <summary>The state of whoever has one inside, and that of the mimics themselves.</summary>
    internal const int HasMimic = 4545, IsMimic = 4546;
    internal const int MimicFamily = 864;

    /// <summary>Those the client leaves out of it (its effect 187343), by their properties in the world.</summary>
    private static readonly int[] _neverMimics = [43, 45, 49];

    /// <summary>
    /// In how many fights of a hundred there is one. The client does not say: the scene of the game's server draws it. By the guides of the players it is 10 with
    /// the least stasis and 20 with the most; that it goes evenly from one to the other is ours.
    /// </summary>
    internal static int MimicsIn(int stasis) => 10 + (int)Math.Round((Data.Stasis.Clamp(stasis) - Data.Stasis.Easy) * 10.0 / (Data.Stasis.Highest - Data.Stasis.Easy));

    /// <summary>Hides one in one of the enemies, whichever it is, when the lot says so.</summary>
    private void HideMimic()
    {
        if (DungeonRun is not { } run || Against is null || Being is not { } being || Kind != FightKind.Monsters || RiftBattle is not null || _lots.Next(100) >= MimicsIn(run.Level))
            return;
        Fighter[] enemies = [.. _fighters.Where(each => each is { Team: 1, Present: true, Summoner: null, Who.Kind: ActorKind.Monster } && !each.Who.WorldProperties.Any(_neverMimics.Contains))];
        if (enemies.Length > 0 && enemies.All(each => each.InState(HasMimic) is null))
            new SpellRun(this, being(HasMimic, 1)).Stand(enemies[_lots.Next(enemies.Length)]);
    }

    /// <summary>Those that went before anybody beat them, which leave nothing.</summary>
    private readonly HashSet<Fighter> _gotAway = [];
    internal bool GotAway(Fighter who) => _gotAway.Contains(who);

    /// <summary>
    /// It comes as if somebody had called it, but it is its own ("controleur = invocation", the third number of its effect, by the client): it does not go with
    /// whoever had it inside, and the fight is not over while there is one. Others have that number too, and go on as they were.
    /// </summary>
    private static bool StaysForIt(Fighter who) => who is { Summoner: not null, Who.Breed: 4189 or 4194 or 4195 or 4196 or 5034 };
}
