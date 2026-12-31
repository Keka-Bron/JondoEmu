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

    /// <summary>So many hundredths more of what is gathered, of what is learnt by making things, by planting and by gathering, and of all three, in one craft or in all.</summary>
    public const int MoreGathered = 2001, MoreLearntMaking = 2006, MoreLearntPlanting = 2007, MoreLearntGathering = 2008, MoreLearnt = 2005;

    /// <summary>The same for the chance of what is planted to take, and for how fast one makes things, plants and gathers.</summary>
    public const int PlantsBetter = 2000, MakesFaster = 2002, PlantsFaster = 2003, GathersFaster = 2004;

    /// <summary>What takes the blows before health does: so much of it, or by who gives it and who gets it.</summary>
    public const int ArmorGain = 1010, ArmorLoss = 1011, ArmorGift = 1013;

    /// <summary>So much of it and no more, and with their second number the most there can be of it too.</summary>
    public const int SetHealth = 16, SetActionPoints = 950, SetMovementPoints = 951, SetWakfuPoints = 952;

    /// <summary>Room for more, for as long as it lasts; it may bring as much with it.</summary>
    public const int HealthBoost = 20, HealthLower = 21, WakfuPointsBoost = 191, WakfuPointsLower = 192;

    /// <summary>Its health stops there, whatever hits it.</summary>
    public const int LeastHealth = 877;

    public const int SetAirMastery = 560, SetEarthMastery = 561, SetWaterMastery = 562, SetFireMastery = 563, SetElementalMastery = 566;

    /// <summary>What a beast that has had enough does to whoever is after it: it is out of the game.</summary>
    public const int Overrun = 934;

    /// <summary>More rounds for somebody knocked out before it cannot come back, and the fewest it may have left.</summary>
    public const int MoreRoundsDown = 991, FewestRoundsDown = 1003;

    public const int Kill = 28, KnockOut = 830, Turn = 303, GoAway = 331, TeleportTarget = 340;

    /// <summary>Nothing by itself: it is there to be seen by others.</summary>
    public const int Nothing = 400, NothingOnCell = 402;

    /// <summary>Takes away an effect that lasts, by its row.</summary>
    public const int Dispel = 421;

    /// <summary>One of the client's marks of what somebody can do in a fight, or cannot.</summary>
    public const int Property = 447, NoProperty = 446;

    /// <summary>These change what set them off: how much it comes to, or what is added to it at the end.</summary>
    public const int ChangeValue = 430, ChangeBonus = 1093, BreezeGain = 1085;

    public const int Summon = 307, SendAway = 332;

    /// <summary>Somebody new that is like somebody else: the seed of a Bellaphone, a statue of ice and the spirit of a Masqueraider.</summary>
    public const int DoubleOfSeed = 839, DoubleOfIce = 994, DoubleOfMask = 1002;

    /// <summary>The Gobgob: takes in a beaten monster, calls the chosen one and has it back.</summary>
    public const int Capture = 320, SummonCaptive = 324, BackToGobgob = 859;

    /// <summary>The target has from then on as much of a characteristic as the caster has now, or a share of it.</summary>
    public const int CopyOnce = 1001;

    /// <summary>Brings back somebody knocked out, with a share of its health or the least of it.</summary>
    public const int Raise = 196;

    /// <summary>Takes somebody up, and throws it on a cell.</summary>
    public const int Carry = 334, Throw = 333;

    /// <summary>Makes somebody of the other side, or leaves it without anybody to play it, for as long as it lasts.</summary>
    public const int ChangeSide = 1030, PlaysItself = 325;

    /// <summary>
    /// What whoever is played by the server is told to do: with regard to somebody, or to a cell. The client has no names for the kinds; of those its rows give, all
    /// that are for a cell but three say 3, with the way to it looked at before, and "Scared" and what goes back from its enemies say 6.
    /// </summary>
    public const int OrderAboutSomebody = 327, OrderAboutCell = 328, GoThere = 3, KeepAway = 6;

    /// <summary>Another spell to cast by hand while it lasts, in a place of the client's bars.</summary>
    public const int LendSpell = 649;

    /// <summary>Has the spells of a monster instead of its own.</summary>
    public const int SpellsOfMonster = 933;

    /// <summary>As much of a characteristic as there is of another one, whatever that comes to be.</summary>
    public const int CopyStat = 1038;

    /// <summary>More room for health, or less, by a share of it; and more of the most of something else, or less.</summary>
    public const int HealthShare = 986, MostGain = 1201, MostLoss = 1202;

    /// <summary>These only the clients have a use for: who is tied to whom, and how somebody dies.</summary>
    public const int Link = 802, DeathScript = 1099;

    /// <summary>Leaves something on the ground, and takes it away: one kind of them, or all with a number below zero.</summary>
    public const int LeaveOnGround = 315, LeaveThing = 339, LeaveTrap = 308, LeaveForController = 1008, ClearGround = 843, ClearKindOnGround = 935, ClearCell = 911, ClearBlock = 1021;

    /// <summary>What goes with somebody wherever it goes, and what takes all of that away.</summary>
    public const int AuraAround = 314, AuraOn = 338, ClearAuras = 316;

    public const int PutState = 304, TakeState = 321;

    /// <summary>It makes somebody do an emote, or only shows something: the client does it by itself.</summary>
    public const int DoesEmote = 550, OnlyShows = 400;

    /// <summary>The state itself, as the clients are told of it: no row of the table is one.</summary>
    public const int State = 310;

    /// <summary>These only gather other effects.</summary>
    public const int Group = 330, GroupOnTargets = 345, GroupOnCells = 349, OneAfterAnother = 865, GroupByLevel = 999, GroupByState = 844;

    /// <summary>The level of those inside comes from a characteristic, from health, from what set it off or by lot.</summary>
    public const int GroupByStat = 913, GroupByHealth = 1047, GroupByCause = 1020, GroupByLot = 1076;

    /// <summary>The level of those inside comes from what was paid: by what set them off, or for the spell it was of.</summary>
    public const int GroupByCost = 912, GroupBySpellCost = 910;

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

    /// <summary>The same, once for each of the others of the side of the caster; and one with the level that a row of powers of its own gives.</summary>
    public const int GroupForEachAlly = 1041, GroupByPowers = 1101;

    /// <summary>One with a level for each difficulty of the dungeon, and one for the least level of it.</summary>
    public const int GroupByDifficulty = 1100, GroupByDungeon = 1102;

    /// <summary>A share of what set it off falls on somebody else, up to so much, or up to the health there is when it says -1.</summary>
    public const int TakesShare = 401;

    /// <summary>Somebody is played by whoever plays the caster.</summary>
    public const int TakesControl = 207;

    /// <summary>What something on the ground can do, or cannot, by the client's numbers; and something else in its place.</summary>
    public const int AreaProperty = 451, ReplaceThing = 909;

    /// <summary>The spell being cast goes to another cell; and action points that are also movement points.</summary>
    public const int AimElsewhere = 803, ActionIsMovement = 808;

    /// <summary>One turn more in this round; and a turn that starts or ends as if it did not, so that two of them are one.</summary>
    public const int OneMoreTurn = 666, QuietTurn = 667;

    /// <summary>Runs away from the fight; and is left without what its passive spells had put on it.</summary>
    public const int Flee = 342, NoPassives = 982;

    /// <summary>As <see cref="CopyStat"/>, but one for each so many; and so much health as it says.</summary>
    public const int CopyStatBySteps = 1070, FixHealth = 574;

    /// <summary>More room for health, as a share of all that the caster has; and two characteristics that change their values over.</summary>
    public const int HealthBoostByCaster = 250, Exchange = 1049;

    /// <summary>A blow of air, earth, fire or water between two amounts, by lot.</summary>
    public static bool IsBetween(int action) => action is >= 635 and <= 638;

    /// <summary>Whether it only gathers others, with the six numbers all of those begin with.</summary>
    public static bool Gathers(int action) => action is Group or GroupByLevel or GroupByState or GroupByStat or GroupByHealth or GroupByCause or GroupWithValue
        or GroupByCost or GroupBySpellCost;

    /// <summary>What there is room for more of; the second number says whether it comes with it, and the third whether it goes too.</summary>
    public static FighterStat? Boosts(int action) => action switch
    {
        HealthBoost or HealthBoostByCaster => FighterStat.Health,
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
        SetElementalMastery => FighterStat.ElementalMastery,
        570 => FighterStat.WaterResistance,
        571 => FighterStat.FireResistance,
        572 => FighterStat.ElementalResistance,
        573 => FighterStat.HealingMastery,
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
        Gathers(action) || action is PutState or TakeState or ClearGround or AreaProperty or ReplaceThing or Nothing or GroupOnTargets or GroupForEachAlly or GroupByPowers or GroupByLot or GroupSomeByLot or GroupByDistance or GroupTimes or OneAfterAnother;

    public static bool IsDouble(int action) => action is DoubleOfSeed or DoubleOfIce or DoubleOfMask;

    /// <summary>Whether it goes by cells, with somebody on them or not; a group says it in its third number.</summary>
    public static bool IsOnCells(SpellEffect effect) => effect.Action switch
    {
        TeleportCaster or Approach or GoAway or GroupOnCells or NothingOnCell or LeaveOnGround or LeaveThing or LeaveTrap or LeaveForController or ClearBlock or Throw or Summon or SummonCaptive or DoubleOfSeed or DoubleOfIce or DoubleOfMask
            or ClearKindOnGround or ClearCell or GroupInSymmetry or GroupByDistance or GroupByLot or GroupTimes or AimElsewhere => true,
        GroupSomeByLot => effect.Values.Count > 1 && effect.Values[1].Rounded(1) == 0,
        CastSpell => effect.Values.Count > 1 && effect.Values[1].Rounded(1) == 1,
        ClearGround => (effect.Targets & (EffectTargets.EffectArea | EffectTargets.AreasToo | EffectTargets.OwnArea)) == 0,
        _ => Gathers(effect.Action) && effect.Values.Count > 2 && effect.Values[2].Rounded(1) == 0,
    };
}
