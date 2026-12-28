using System.Text.Json;
using Jondo.Unity.ServerMods;

namespace Heroes.Server;

internal sealed partial class HeroGroups
{
    // Account preference, not a character flag: changing the played character never makes
    // the new master eligible, and disconnecting a follower removes its eligibility at once.
    private readonly HashSet<long> _aiPlayAccounts = ReadAiPreferences(aiPreferencesPath, log);

    public bool AiPlayEnabled(long accountId)
    {
        lock (_gate) return !_stopping && _settings.AllowAi && _aiPlayAccounts.Contains(accountId);
    }

    public string SetAiPlay(ICharacterSession master, bool enabled, long expectedMasterId = 0)
    {
        lock (_gate)
        {
            if (enabled && !_settings.AllowAi) return "off";
            if (_stopping || !master.IsInWorld || !master.HasClient || master.AccountId <= 0) return "world";
            if (master.CharacterId <= 0 || expectedMasterId > 0 && master.CharacterId != expectedMasterId
                || _byHero.ContainsKey(master.CharacterId)
                || _transitioning.Contains(master.CharacterId)) return "master";
            if (_aiPlayAccounts.Contains(master.AccountId) == enabled) return "ok";

            var next = new HashSet<long>(_aiPlayAccounts);
            if (enabled) next.Add(master.AccountId);
            else next.Remove(master.AccountId);
            if (!WriteAiPreferences(next)) return "storage";
            _aiPlayAccounts.Clear();
            _aiPlayAccounts.UnionWith(next);
            return "ok";
        }
    }

    public bool ShouldPlayAutomatically(long characterId)
    {
        lock (_gate)
            return !_stopping && _settings.AllowAi && _byHero.TryGetValue(characterId, out var hero)
                && hero.CharacterId != hero.ControllerId && !hero.AutoPass
                && !hero.Session.HasClient
                && _byMaster.TryGetValue(hero.ControllerId, out var group) && group.Contains(hero)
                && (Choices(characterId).Ai ?? _aiPlayAccounts.Contains(hero.Session.AccountId));
    }

    private static HashSet<long> ReadAiPreferences(string? path, Action<string> writeLog)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return [];
        try
        {
            return (JsonSerializer.Deserialize<long[]>(File.ReadAllText(path)) ?? [])
                .Where(id => id > 0).ToHashSet();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            writeLog($"Heroes AI preferences could not be read ({ex.GetType().Name}); automation stays off.");
            return [];
        }
    }

    private bool WriteAiPreferences(HashSet<long> accounts)
    {
        if (string.IsNullOrEmpty(aiPreferencesPath)) return true;
        string temporary = aiPreferencesPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            string? directory = System.IO.Path.GetDirectoryName(aiPreferencesPath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.WriteAllText(temporary, JsonSerializer.Serialize(accounts.OrderBy(id => id).ToArray()));
            File.Move(temporary, aiPreferencesPath, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log($"Heroes AI preferences could not be saved ({ex.GetType().Name}); the previous setting is kept.");
            return false;
        }
        finally
        {
            try { if (File.Exists(temporary)) File.Delete(temporary); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
