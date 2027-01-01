using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Microsoft.Data.Sqlite;

namespace Jondo.Wakfu.Tests;

/// <summary>The real store on a database that lives in memory for one test.</summary>
internal sealed class CharacterStore : IWakfuCharacters, IDisposable
{
    private readonly SqliteConnection _alive;
    public string Connection => _alive.ConnectionString;
    private readonly SqliteCharacters _store;

    public CharacterStore()
    {
        string connection = $"Data Source=wakfu-{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        _alive = new SqliteConnection(connection);
        _alive.Open();
        _store = new SqliteCharacters(connection);
        Storage = WakfuStorage.In(connection) with { Characters = this };
    }

    /// <summary>All that the server keeps, these characters among it.</summary>
    public WakfuStorage Storage { get; }

    public IReadOnlyList<WakfuCharacter> Of(long accountId) => _store.Of(accountId);

    public WakfuCharacter? Add(WakfuCharacter character) => _store.Add(character);

    public void Save(WakfuCharacter character) => _store.Save(character);

    public void Keep(WakfuCharacter character) => _store.Keep(character);

    public long? Earn(long id, long experience) => _store.Earn(id, experience);

    public bool Delete(long accountId, long characterId) => _store.Delete(accountId, characterId);

    public void Sort(long accountId, IReadOnlyList<long> characterIds) => _store.Sort(accountId, characterIds);

    public IReadOnlyDictionary<int, int> Citizens() => _store.Citizens();

    public WakfuCharacter? Called(string name) => _store.Called(name);

    public bool IsTaken(string name, long except = 0) => _store.IsTaken(name, except);

    public WakfuCharacter? Find(long id) => _store.Find(id);

    public TimeSpan Played(long id) => _store.Played(id);

    public void Play(long id, TimeSpan more) => _store.Play(id, more);

    public void Dispose() => _alive.Dispose();
}
