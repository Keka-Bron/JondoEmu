using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Characters;

/// <summary>A character as it is kept. The appearance stays as the client packed it: only the client draws it.</summary>
public sealed record WakfuCharacter(long Id, long AccountId, string Name, int Breed, byte[] Appearance, Place Place)
{
    public long Experience { get; init; }

    /// <summary>One of the eight ways to look, counted as the client counts them.</summary>
    public int Direction { get; init; }

    public int Nation { get; init; }

    /// <summary>Its place in the list of the account.</summary>
    public int Order { get; init; }

    /// <summary>True until it enters the world for the first time.</summary>
    public bool IsNew { get; init; } = true;

    /// <summary>What it may change of itself before it is played again, by <see cref="Jondo.Wakfu.Protocol.Messages.LookChange"/>; 0 is nothing.</summary>
    public int Change { get; init; }

    private const int SexField = 12;

    /// <summary>1 is a woman; its look says so.</summary>
    public byte Sex
    {
        get
        {
            try
            {
                return (byte)(new Jondo.Wakfu.Protocol.Wire.ProtoReader(Appearance).Number(SexField) ?? 0);
            }
            catch (InvalidDataException)
            {
                return 0;
            }
        }
    }
}

/// <summary>Where the characters are kept.</summary>
public interface IWakfuCharacters
{
    IReadOnlyList<WakfuCharacter> Of(long accountId);

    /// <summary>Keeps a new character and gives it its number; null when the name is taken.</summary>
    WakfuCharacter? Add(WakfuCharacter character);

    /// <summary>Writes the whole of it down, with what it knows: only for whoever decides that. What goes on while it is played goes by the next two.</summary>
    void Save(WakfuCharacter character);

    /// <summary>Writes it down except what it knows, which another may be adding to at this moment.</summary>
    void Keep(WakfuCharacter character);

    /// <summary>Adds to what it knows.</summary>
    /// <returns>All that it knows now; null when there is no such character.</returns>
    long? Earn(long id, long experience);

    /// <summary>Whether somebody is called so, or in a way that passes for it in another alphabet.</summary>
    /// <param name="except">One of them that may be: the character that wants the name.</param>
    bool IsTaken(string name, long except = 0);

    /// <summary>Who is called so, whatever its capitals; null when nobody is.</summary>
    WakfuCharacter? Called(string name);

    /// <summary>False when the account has no such character.</summary>
    bool Delete(long accountId, long characterId);

    void Sort(long accountId, IReadOnlyList<long> characterIds);

    /// <summary>How many characters are of each nation.</summary>
    IReadOnlyDictionary<int, int> Citizens();

    /// <summary>One of them, of whatever account.</summary>
    WakfuCharacter? Find(long id);

    /// <summary>How long one has been played, before now.</summary>
    TimeSpan Played(long id);

    void Play(long id, TimeSpan more);
}
