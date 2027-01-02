using Jondo.Wakfu.Protocol.Messages;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>
/// The Witch of Al Howin, as her spells tell it: she calls four effigies that look like her, and nothing hurts her while they stand; she changes their places, pushes her
/// enemies away and takes their steps, and when the last one falls so does she (1556, "Death Counter"). "You have [#1] turns left to defeat the Witch's Effigies": after them,
/// her Soul Explosion kills everybody.
/// </summary>
public sealed partial class Fight
{
    public const int Witch = 2096;

    private const int Effigies = 3069, Alone = 3070, NoSteps = 3071, Away = 3072, SoulExplosion = 3075, Shuffle = 3086;
    private const int Lair = 1455, TurnsLeft = 11190, TooLate = 11192;

    /// <summary>Ours: the client does not say how many they are, only that she could call the effigies again after four.</summary>
    internal const int TurnsForEffigies = 4;

    /// <summary>Whether a moment of a scene is only a notice on the screen of who is in the fight, which takes nothing from it.</summary>
    internal static bool IsNotice(int scene, int moment) => scene == Lair && moment is (TurnsLeft or TooLate);

    private int _effigiesCame;

    /// <summary>A turn of hers: her six points are what her spells cost in it.</summary>
    internal void PlayWitch(Fighter witch)
    {
        bool Try(int id, Cell at) => !Over && witch.Present && witch.Castable.FirstOrDefault(each => each.Id == id) is { } spell && Cast(witch, spell, at);
        if (!_fighters.Exists(each => each.Summoner == witch && each.Present))
        {
            if (!Try(Effigies, witch.Cell))
            {
                Try(Alone, witch.Cell);
                return;
            }

            _effigiesCame = _round;
        }

        int left = _effigiesCame + TurnsForEffigies - _round;
        Tell(left > 0 ? new SceneMoment(Lair, TurnsLeft, left) : new SceneMoment(Lair, TooLate, 0));
        if (left <= 0 && Try(SoulExplosion, witch.Cell))
            return;
        Try(Shuffle, witch.Cell);
        Try(Away, witch.Cell);
        foreach (Fighter foe in _fighters.Where(each => each.Team != witch.Team && each.Present && each.MovementPoints > 0).OrderBy(each => Arena.Distance(each.Cell, witch.Cell)).ToList())
            Try(NoSteps, foe.Cell);
    }
}
