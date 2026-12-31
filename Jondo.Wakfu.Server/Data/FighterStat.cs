namespace Jondo.Wakfu.Server.Data;

/// <summary>What a fighter is made of, by the client's own names and numbers.</summary>
public enum FighterStat
{
    Health = 1,
    ActionPoints = 2,
    MovementPoints = 3,
    WakfuPoints = 4,
    Lock = 7,
    Dodge = 8,
    CriticalHit = 9,
    Fumble = 10,
    Range = 11,
    Control = 12,
    KnockOutTurns = 14,
    RearMastery = 16,
    RearResistance = 17,
    HealingMastery = 18,
    ElementalMastery = 20,
    FireMastery = 21,
    WaterMastery = 22,
    EarthMastery = 23,
    AirMastery = 24,
    ElementalResistance = 27,
    FireResistance = 28,
    WaterResistance = 29,
    EarthResistance = 30,
    AirResistance = 31,
    HealingResistance = 32,
    Prospecting = 33,
    Initiative = 35,
    Wisdom = 36,
    DamageInflicted = 48,
    DamageReduction = 49,
    Charge = 50,
    CriticalMastery = 52,
    LifeStolen = 53,

    /// <summary>What each breed gathers in a fight, one after another up to the Foggernaut's.</summary>
    FecaResource = 54,
    FoggernautResource = 69,

    Willpower = 86,
    Block = 87,
    ArmorLimit = 88,
    ArmorErosion = 89,
    StasisMastery = 90,
    StasisResistance = 91,
    VirtualHealth = 92,

    /// <summary>How far one from the other two microbots may be to have rails between them.</summary>
    RailLength = 93,
    CriticalResistance = 95,
    Armor = 97,
    Barrier = 100,
    IndirectDamage = 101,
    NonCriticalMastery = 102,
    MeleeMastery = 103,
    DistanceMastery = 104,
    SingleTargetMastery = 105,
    AreaMastery = 106,
    BerserkMastery = 107,
    LightMastery = 109,
    LightResistance = 110,
    QuadramentalBreeze = 111,

    /// <summary>How much more, in a hundred, the spells of the Huppermage take of its breeze, and how much more they give of it.</summary>
    BreezeSpent = 112,
    BreezeGiven = 113,
    HealsPerformed = 114,

    /// <summary>What there is more, in hundredths, of the luck of what is left. The stasis and the waves of a rift give it too, and those we count by themselves.</summary>
    DropRate = 116,
    OuginakResource = 117,

    /// <summary>What the potions of experience and of loot add, in hundredths, to what is won in a fight.</summary>
    MoreExperience = 118,
    MoreLoot = 119,
    FightExperienceBonus = 118,
    FightLootBonus = 119,
    ArmorGiven = 120,
    ArmorReceived = 121,

    /// <summary>Turns more, or less, that a creature of the Gobgob takes to be ready again.</summary>
    GobgobRecharge = 122,
    StasisPoints = 123,
}
