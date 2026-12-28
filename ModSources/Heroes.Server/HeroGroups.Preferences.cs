using System.Text.Json;
using Jondo.Unity.ServerMods;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Heroes.Server;

internal sealed partial class HeroGroups
{
    private sealed record Profile(bool? Quests = null, bool? Rewards = null, bool? Fights = null,
        bool? Ai = null, bool? Pass = null);
    private sealed record SavedTeam(long Leader, long[] Heroes, long LootTo);
    private sealed record Preferences(Dictionary<long, Profile> Heroes, Dictionary<long, SavedTeam> Last,
        Dictionary<long, Dictionary<string, SavedTeam>> Teams, Dictionary<long, ReserveReward>? Pending = null);
    private sealed record ReserveReward(long Account, long Xp, long Kamas);
    private readonly Dictionary<long, ReserveReward> _pending = new();

    private string? _preferencesPath;
    private readonly Dictionary<long, Profile> _profiles = new();
    private Dictionary<long, Profile> _savedProfiles = new();
    private readonly Dictionary<long, Group> _lastTeams = new();
    private readonly Dictionary<long, Dictionary<string, SavedTeam>> _teams = new();

    // All profile and team mutations run under _gate. Connect rechecks ownership, capacity and online state.
    private Profile Choices(long id) => _profiles.GetValueOrDefault(id) ?? new();

    private bool SharesRewards(long id)
    {
        lock (_gate) return Choices(id).Rewards ?? (!_settings.LinkRewardsToQuests || SharesQuests(id));
    }

    private bool JoinsFights(long id)
    {
        lock (_gate) return Choices(id).Fights ?? _settings.AutoJoinFights;
    }

    private static SavedTeam SaveGroup(Group group) =>
        new(group.ControllerId, group.Heroes.Select(h => h.Id).ToArray(), group.LootTo);

    internal void LoadPreferences(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory)) return;
        _preferencesPath = Path.Combine(directory, "teams.json");
        if (!File.Exists(_preferencesPath)) return;
        try
        {
            var saved = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(_preferencesPath));
            if (saved is not { Heroes: not null, Last: not null, Teams: not null }) throw new JsonException();
            _savedProfiles = saved.Heroes;
            if (_settings.RememberPreferences)
                foreach (var (id, profile) in _savedProfiles) _profiles[id] = profile;
            foreach (var (account, team) in saved.Last)
                _lastTeams[account] = new(team.Leader, team.Heroes.Select(id => (id, false)).ToArray(), team.LootTo, DateTime.UtcNow);
            foreach (var (account, teams) in saved.Teams) _teams[account] = teams;
            if (saved.Pending != null)
                foreach (var (id, reward) in saved.Pending) _pending[id] = reward;
        }
        catch (Exception ex)
        {
            log($"Cannot load Heroes preferences. The file will be preserved. {ex.Message}");
            _preferencesPath = null;
        }
    }

    private bool SavePreferences()
    {
        if (_preferencesPath == null) return false;
        if (!_settings.RememberPreferences && !_settings.RestoreTeam && _teams.Count == 0 && !File.Exists(_preferencesPath))
            return true;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_preferencesPath)!);
            // A preset that stops remembering choices must preserve the last saved ones.
            if (_settings.RememberPreferences) _savedProfiles = new(_profiles);
            var data = new Preferences(_savedProfiles,
                _lastTeams.ToDictionary(pair => pair.Key, pair => SaveGroup(pair.Value)), _teams, _pending);
            File.WriteAllText(_preferencesPath + ".tmp", JsonSerializer.Serialize(data));
            File.Move(_preferencesPath + ".tmp", _preferencesPath, true);
            return true;
        }
        catch (Exception ex) { log($"Could not save hero preferences. {ex.Message}"); return false; }
    }

    private void RememberTeam(ICharacterSession master, IEnumerable<Member> members)
    {
        _lastTeams[master.AccountId] = new(master.CharacterId, members.Select(h => (h.CharacterId, false)).ToArray(),
            LootTo(master.CharacterId), DateTime.UtcNow);
        SavePreferences();
    }

    // Bank rewards for an explicitly named team. Offline character records are never
    // opened for payment. Connect checks ownership again before loading the recipient.
    private long[] Reserves(GameSession master, IReadOnlyList<long> winners)
    {
        lock (_gate)
        {
            if (!_teams.TryGetValue(master.AccountId, out var saved) || !saved.TryGetValue("reserve", out var team)) return [];
            return team.Heroes.Prepend(team.Leader).Distinct().Where(id => id != master.CharacterId &&
                !winners.Contains(id) && Find(id) == null && !companions.IsClientOnline(id) && SharesRewards(id))
                .Take(Max).ToArray();
        }
    }

    private void BankRewards(Settlement settlement, long xp, long kamas)
    {
        var settings = settlement.Settings;
        long addXp = settings.SyncMissedFightXp ? Owed(xp, 0, settings.XpPercent) : 0;
        long addKamas = settings.SyncMissedFightKamas ? Owed(kamas, 0, settings.KamasPercent) : 0;
        if (addXp == 0 && addKamas == 0) return;
        long account = settlement.Master.Session.AccountId;
        lock (_gate)
        {
            foreach (long id in settlement.Reserves)
            {
                if (Find(id) != null || companions.IsClientOnline(id) || !SharesRewards(id)) continue;
                var old = _pending.GetValueOrDefault(id) ?? new(account, 0, 0);
                if (old.Account != account || old.Xp > long.MaxValue - addXp || old.Kamas > long.MaxValue - addKamas) continue;
                _pending[id] = new(account, old.Xp + addXp, old.Kamas + addKamas);
            }
            SavePreferences();
        }
    }

    private async Task ClaimReserveAsync(Member member)
    {
        if (member.Session is not GameSession hero) return;
        ReserveReward? reward;
        lock (_gate)
        {
            if (!_pending.TryGetValue(hero.CharacterId, out reward) || reward.Account != hero.AccountId
                || reward.Xp > long.MaxValue - hero.State.Experience || reward.Kamas > long.MaxValue - hero.State.Kamas) return;
            _pending.Remove(hero.CharacterId);
            if (!SavePreferences()) { _pending[hero.CharacterId] = reward; return; }
        }
        using var context = SessionContext.Push(hero);
        await CharacterRewards.GiveKamasAsync(hero.Stream!, reward.Kamas);
        bool up = await CharacterRewards.GiveExperienceAsync(hero.Stream!, reward.Xp, false, true);
        CharacterRewards.Save();
        if (up) await Achievements.AfterLevelAsync(hero);
    }

    private static bool CanConfigure(ICharacterSession? master, ModCommandRequest request) =>
        master is { IsInWorld: true, IsInFight: false } && master.AccountId == request.AccountId
        && master.CharacterId == request.CharacterId && master.CharacterId > 0;

    internal string ConfigureHero(ICharacterSession? master, ModCommandRequest request)
    {
        if (!CanConfigure(master, request)) return "Choose a character outside combat.";
        var args = request.Arguments.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        const string help = ".hsync NAME quests|rewards|fights|ai|pass on|off|default";
        if (args.Length is not (1 or 3)) return help;
        lock (_gate)
        {
            var hero = _byMaster.GetValueOrDefault(request.CharacterId)?.Find(h =>
                string.Equals(h.Session.CharacterName, args[0], StringComparison.OrdinalIgnoreCase));
            if (hero == null || hero.Session.IsInFight) return "Choose one of your idle heroes.";
            long id = hero.CharacterId;
            var p = Choices(id);
            if (args.Length == 3)
            {
                if (args[2] is not ("on" or "off" or "default")) return help;
                bool? on = args[2] == "default" ? null : args[2] == "on";
                switch (args[1])
                {
                    case "quests":
                        p = p with { Quests = on };
                        if (!(on ?? _settings.QuestSyncDefault)) _questLags.TryRemove(id, out _);
                        break;
                    case "rewards": p = p with { Rewards = on }; break;
                    case "fights": p = p with { Fights = on }; break;
                    case "ai": p = p with { Ai = on }; break;
                    case "pass": p = p with { Pass = on }; hero.AutoPass = on ?? _settings.AutoPassDefault; break;
                    default: return help;
                }
                _profiles[id] = p;
                if (_settings.RememberPreferences && !SavePreferences()) return "Applied for this session. Could not save.";
            }
            return $"{hero.Session.CharacterName} · quests {SharesQuests(id)} · rewards {SharesRewards(id)} · fights {JoinsFights(id)} · AI {ShouldPlayAutomatically(id)} · pass {hero.AutoPass}";
        }
    }

    internal string ManageTeam(ICharacterSession? master, ModCommandRequest request)
    {
        if (master == null || !CanConfigure(master, request)) return "Choose a character outside combat.";
        var args = request.Arguments.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        const string help = ".heroteam list | save NAME | load NAME | remove NAME";
        SavedTeam team;
        lock (_gate)
        {
            if (!_teams.TryGetValue(master.AccountId, out var saved)) _teams[master.AccountId] = saved = new();
            if (args is ["list"]) return saved.Count == 0 ? help : string.Join(", ", saved.Keys.Order());
            if (args.Length != 2 || args[1].Length > 24 || !args[1].All(c => char.IsLetterOrDigit(c) || c is '-' or '_'))
                return help;
            string name = args[1];
            if (args[0] == "save")
            {
                if (saved.Count >= 20 && !saved.ContainsKey(name)) return "Remove a team first (20 maximum).";
                saved[name] = new(master.CharacterId, MembersOf(master.CharacterId).Select(h => h.CharacterId).ToArray(),
                    LootTo(master.CharacterId));
                return SavePreferences() ? $"Saved {name}." : "Could not save the team to disk.";
            }
            if (args[0] == "remove")
            {
                if (!saved.Remove(name)) return "Team not found.";
                return SavePreferences() ? $"Removed {name}." : "Could not save the change to disk.";
            }
            if (args[0] != "load" || !saved.TryGetValue(name, out team!)) return help;
        }

        // Add missing members without kicking an active hero or switching the played character.
        int joined = 0, skipped = 0;
        foreach (long id in team.Heroes.Prepend(team.Leader).Distinct())
        {
            if (id == master.CharacterId || Find(id)?.ControllerId == master.CharacterId) continue;
            if (Connect(master, id) == "ok") joined++;
            else skipped++;
        }
        if (LootTo(master.CharacterId) != team.LootTo) SetLootTo(master.CharacterId, team.LootTo);
        return $"{joined} joined, {skipped} unavailable. Existing heroes stayed connected.";
    }
}
