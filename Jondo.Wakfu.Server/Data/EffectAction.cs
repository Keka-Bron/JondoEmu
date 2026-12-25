namespace Jondo.Wakfu.Server.Data;

/// <summary>What an effect does, by the client's numbers: those that a fight knows how to carry out.</summary>
public static class EffectAction
{
    public const int LifeStealHeal = 24, NeutralHeal = 25;
    public const int ActionPointsGain = 33, MovementPointsGain = 43, WakfuPointsGain = 193;
    public const int MovementPointsLoss = 48, ActionPointsLoss = 55, WakfuPointsLoss = 194;
    public const int AirHeal = 251, EarthHeal = 253, WaterHeal = 258, FireHeal = 259, LightHeal = 1084;

    public const int Push = 300, Pull = 301, TeleportCaster = 302, Approach = 305, Swap = 422;

    /// <summary>More of them, and more to have at every turn, for as long as it lasts.</summary>
    public const int ActionPointsBoost = 31, MovementPointsBoost = 41, ActionPointsLower = 56, MovementPointsLower = 57;

    /// <summary>One characteristic or another: its third number says which.</summary>
    public const int AnyGain = 39, AnyLoss = 40;

    /// <summary>What takes the blows before health does: so much of it, or by who gives it and who gets it.</summary>
    public const int ArmorGain = 1010, ArmorLoss = 1011, ArmorGift = 1013;

    /// <summary>So much of it and no more, and with their second number the most there can be of it too.</summary>
    public const int SetHealth = 16, SetMovementPoints = 951;

    /// <summary>Room for more, for as long as it lasts; it may bring as much with it.</summary>
    public const int HealthBoost = 20, HealthLower = 21, WakfuPointsBoost = 191, WakfuPointsLower = 192;

    /// <summary>Its health stops there, whatever hits it.</summary>
    public const int LeastHealth = 877;

    public const int SetAirMastery = 560, SetEarthMastery = 561, SetWaterMastery = 562, SetFireMastery = 563;

    public const int Kill = 28, Turn = 303, GoAway = 331, TeleportTarget = 340;

    /// <summary>Nothing by itself: it is there to be seen by others.</summary>
    public const int Nothing = 400, NothingOnCell = 402;

    /// <summary>Takes away an effect that lasts, by its row.</summary>
    public const int Dispel = 421;

    /// <summary>One of the client's marks of what somebody can do in a fight, or cannot.</summary>
    public const int Property = 447;

    /// <summary>These change what set them off: how much it comes to, or what is added to it at the end.</summary>
    public const int ChangeValue = 430, ChangeBonus = 1093;

    public const int Summon = 307, SendAway = 332;

    /// <summary>Leaves something on the ground, and takes it away: one kind of them, or all with a number below zero.</summary>
    public const int LeaveOnGround = 315, ClearGround = 843, ClearKindOnGround = 935, ClearCell = 911;

    public const int PutState = 304, TakeState = 321;

    /// <summary>The state itself, as the clients are told of it: no row of the table is one.</summary>
    public const int State = 310;

    /// <summary>These only gather other effects.</summary>
    public const int Group = 330, GroupOnTargets = 345, GroupOnCells = 349, OneAfterAnother = 865, GroupByLevel = 999, GroupByState = 844;

    /// <summary>The level of those inside comes from a characteristic, from health, from what set it off or by lot.</summary>
    public const int GroupByStat = 913, GroupByHealth = 1047, GroupByCause = 1020, GroupByLot = 1076;

    /// <summary>Those inside do as much as what set it off, or a share of it.</summary>
    public const int GroupWithValue = 1103;

    /// <summary>All inside, with one level for each so many cells between.</summary>
    public const int GroupByDistance = 1080;

    /// <summary>All inside, on the cell that faces this one from the other side of somebody.</summary>
    public const int GroupInSymmetry = 352;

    /// <summary>So many of those inside, by lot.</summary>
    public const int GroupSomeByLot = 341;

    /// <summary>Another spell, cast there and then.</summary>
    public const int CastSpell = 426;

    /// <summary>What set it off falls on somebody else.</summary>
    public const int Redirect = 1000;

    /// <summary>All inside, so many times.</summary>
    public const int GroupTimes = 949;

    /// <summary>Whether it only gathers others, with the six numbers all of those begin with.</summary>
    public static bool Gathers(int action) => action is Group or GroupByLevel or GroupByState or GroupByStat or GroupByHealth or GroupByCause or GroupWithValue;

    /// <summary>What there is room for more of; the second number says whether it comes with it, and the third whether it goes too.</summary>
    public static FighterStat? Boosts(int action) => action switch
    {
        HealthBoost => FighterStat.Health,
        ActionPointsBoost => FighterStat.ActionPoints,
        MovementPointsBoost => FighterStat.MovementPoints,
        WakfuPointsBoost => FighterStat.WakfuPoints,
        _ => null,
    };

    /// <summary>What there is room for less of.</summary>
    public static FighterStat? Lowers(int action) => action switch
    {
        HealthLower => FighterStat.Health,
        ActionPointsLower => FighterStat.ActionPoints,
        MovementPointsLower => FighterStat.MovementPoints,
        WakfuPointsLower => FighterStat.WakfuPoints,
        _ => null,
    };

    /// <summary>The characteristic that is so much, whatever else there is, while the effect lasts.</summary>
    public static FighterStat? Sets(int action) => action switch
    {
        SetFireMastery => FighterStat.FireMastery,
        SetWaterMastery => FighterStat.FireMastery + 1,
        SetEarthMastery => FighterStat.FireMastery + 2,
        SetAirMastery => FighterStat.FireMastery + 3,
        _ => null,
    };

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

    /// <summary>What can be done to something on the ground: marks on it, taking it away, and what gathers others.</summary>
    public static bool IsForAreas(int action) =>
        Gathers(action) || action is PutState or TakeState or ClearGround or Nothing or GroupOnTargets or GroupByLot or GroupByDistance or GroupTimes or OneAfterAnother;

    /// <summary>Whether it goes by cells, with somebody on them or not; a group says it in its third number.</summary>
    public static bool IsOnCells(SpellEffect effect) => effect.Action switch
    {
        TeleportCaster or Approach or GoAway or GroupOnCells or NothingOnCell or LeaveOnGround or Summon
            or ClearKindOnGround or ClearCell or GroupInSymmetry => true,
        GroupSomeByLot => effect.Values.Count > 1 && effect.Values[1].Rounded(1) == 0,
        CastSpell => effect.Values.Count > 1 && effect.Values[1].Rounded(1) == 1,
        ClearGround => !effect.Targets.HasFlag(EffectTargets.EffectArea),
        _ => Gathers(effect.Action) && effect.Values.Count > 2 && effect.Values[2].Rounded(1) == 0,
    };
}
