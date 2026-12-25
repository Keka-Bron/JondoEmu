namespace Jondo.Wakfu.Server.Data;

/// <summary>What an effect does, by the client's numbers: those that a fight knows how to carry out.</summary>
public static class EffectAction
{
    public const int LifeStealHeal = 24, NeutralHeal = 25;
    public const int ActionPointsGain = 33, MovementPointsGain = 43, WakfuPointsGain = 193;
    public const int MovementPointsLoss = 48, ActionPointsLoss = 55;
    public const int AirHeal = 251, EarthHeal = 253, WaterHeal = 258, FireHeal = 259, LightHeal = 1084;

    public const int Push = 300, Pull = 301, TeleportCaster = 302, Approach = 305, Swap = 422;

    /// <summary>More of them, and more to have at every turn, for as long as it lasts.</summary>
    public const int ActionPointsBoost = 31, MovementPointsBoost = 41;

    public const int PutState = 304, TakeState = 321;

    /// <summary>The state itself, as the clients are told of it: no row of the table is one.</summary>
    public const int State = 310;

    /// <summary>These only gather other effects.</summary>
    public const int Group = 330, GroupOnTargets = 345, GroupOnCells = 349, OneAfterAnother = 865, GroupByLevel = 999, GroupByState = 844;

    /// <summary>The element of a heal, or null when it is not one.</summary>
    public static Element? HealElement(int action) => action switch
    {
        LifeStealHeal or NeutralHeal => Element.Neutral,
        FireHeal => Element.Fire,
        EarthHeal => Element.Earth,
        WaterHeal => Element.Water,
        AirHeal => Element.Air,
        LightHeal => Element.Light,
        _ => null,
    };

    /// <summary>Whether it goes by cells, with somebody on them or not; a group says it in its third number.</summary>
    public static bool IsOnCells(SpellEffect effect) => effect.Action switch
    {
        TeleportCaster or Approach or GroupOnCells => true,
        Group => effect.Values.Count > 2 && effect.Values[2].Rounded(1) == 0,
        _ => false,
    };
}
