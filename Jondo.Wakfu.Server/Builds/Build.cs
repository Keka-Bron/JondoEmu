using Jondo.Wakfu.Protocol.Messages;

namespace Jondo.Wakfu.Server.Builds;

/// <summary>One way of playing a character: what it wears, the spells at hand and where its points go.</summary>
public sealed record Build(int Index, string Name)
{
    /// <summary>The level it is played at; -1 is the character's own.</summary>
    public int Level { get; init; } = BuildSheet.OwnLevel;
    public int LevelAt(int characterLevel) => Level > 0 ? Math.Min(Level, characterLevel) : characterLevel;
    public int Icon { get; init; }

    /// <summary>It is the one of its bracket of levels, which a character has by itself once it gets there.</summary>
    public bool IsFixed { get; init; }

    /// <summary>Everybody has it, and it keeps its level: that of its bracket, or for the first one the own level.</summary>
    public bool Stays => IsFixed || Index == 0;
    internal int LevelToStay => IsFixed ? Level : BuildSheet.OwnLevel;

    /// <summary>The number of the item at each position.</summary>
    public IReadOnlyDictionary<int, long> Worn { get; init; } = new Dictionary<int, long>();

    /// <summary>The spells the player has chosen; null until it does, and then the first of its breed go.</summary>
    public IReadOnlyList<int>? Active { get; init; }
    public IReadOnlyList<int>? Passive { get; init; }
    public int Mechanic { get; init; }

    /// <summary>The points in each characteristic.</summary>
    public IReadOnlyDictionary<int, int> Points { get; init; } = new Dictionary<int, int>();

    public BuildSheet Sheet => new(Index, Name, Level, Icon) { IsFixed = IsFixed };
    public EquipmentSheet Equipment => new(Index, Level) { Worn = Worn };
    public AptitudeSheet Aptitudes => new(Index, Level) { Points = Points };
}

/// <summary>Where the builds are kept.</summary>
public interface IWakfuBuilds
{
    /// <summary>The builds of a character by their numbers, and which one it plays.</summary>
    (IReadOnlyList<Build> Builds, int InUse) Of(long characterId);

    void Save(long characterId, Build build);
    void Delete(long characterId, int index);
    void Use(long characterId, int index);

    /// <summary>The build that a character goes back to when it leaves the dungeon that has lowered it; null when there is none.</summary>
    int? Before(long characterId);

    /// <summary>Marks the builds of the brackets of a character as copies of its own one.</summary>
    /// <returns>True the first time.</returns>
    bool MarkCopied(long characterId) => false;
    void Remember(long characterId, int? index);
}
