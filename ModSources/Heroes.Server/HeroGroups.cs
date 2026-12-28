using Jondo.Unity.ServerMods;

namespace Heroes.Server;

internal sealed partial class HeroGroups(ICompanionWorld companions, IPartyWorld parties, IMovementWorld movement,
    IQuestWorld questWorld, HeroesSettings initialSettings, Action<string> log, string? aiPreferencesPath = null)
    : ICompanionSessionPolicy, IPartyMembershipPolicy, ITradeRoutingPolicy, ICompanionMovement, IQuestSharingPolicy, IDungeonPartyPolicy
{
    internal sealed class Member(ICharacterSession master, ICharacterSession session) : ICompanion
    {
        public ICharacterSession Owner { get; } = master;
        public long CharacterId => Session.CharacterId;
        public long ControllerId { get; set; } = master.CharacterId;
        public ICharacterSession Session { get; } = session;
        public bool AutoPass { get; set; }
        public long JobLeader { get; set; }
        public Dictionary<int, long>? ObservedJobs { get; set; }
    }

    private sealed record Group(long ControllerId, (long Id, bool AutoPass)[] Heroes, long LootTo, DateTime LeftAt);

    private readonly object _gate = new();
    private readonly Dictionary<long, List<Member>> _byMaster = new();
    private readonly Dictionary<long, Member> _byHero = new();
    private readonly Dictionary<long, long> _lootTo = new();
    private readonly HashSet<long> _partyHeld = new();
    private readonly HashSet<long> _transitioning = new();
    private readonly Dictionary<long, (long Hero, DateTime At)> _switchTo = new();
    private readonly Dictionary<long, Group> _leftBehind = new();
    private bool _stopping;
    private TimeSpan SwitchWaits => TimeSpan.FromMinutes(_settings.SwitchMinutes);
    private TimeSpan GroupWaits => TimeSpan.FromMinutes(_settings.ReconnectMinutes);

    private volatile HeroesSettings _settings = initialSettings.Effective();
    internal void ApplySettings(HeroesSettings settings)
    {
        lock (_gate)
        {
            var previous = _settings;
            _settings = settings.Effective();
            if (_settings.RememberPreferences && !previous.RememberPreferences)
                foreach (var (id, profile) in _savedProfiles) _profiles.TryAdd(id, profile);
            foreach (var member in _byHero.Values)
            {
                member.AutoPass = Choices(member.CharacterId).Pass ?? _settings.AutoPassDefault;
                if (previous.SyncJobXp != _settings.SyncJobXp) StartJobTracking(member);
            }
            SavePreferences();
        }
    }

    public int Max => Math.Clamp(_settings.MaxHeroes, 1, 7);

    public IReadOnlyList<ICompanion> Of(long masterId) => MembersOf(masterId);

    private Member[] MembersOf(long masterId)
    {
        lock (_gate) return _byMaster.TryGetValue(masterId, out var list) ? list.ToArray() : [];
    }

    ICompanion? ICompanionSessionPolicy.Find(long characterId) => Find(characterId);

    internal Member? Find(long characterId)
    {
        lock (_gate) return _byHero.GetValueOrDefault(characterId);
    }

    private ICompanion? Named(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        lock (_gate)
            return _byHero.Values.FirstOrDefault(h => string.Equals(h.Session.CharacterName, name.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    public long LootTo(long masterId)
    {
        lock (_gate) return _lootTo.GetValueOrDefault(masterId);
    }

    public bool SetLootTo(long masterId, long characterId)
    {
        lock (_gate)
        {
            if (_stopping) return false;
            if (characterId == 0 || LootTo(masterId) == characterId)
                _lootTo.Remove(masterId);
            else if (characterId == masterId || Find(characterId)?.ControllerId == masterId)
                _lootTo[masterId] = characterId;
            else
                return false;
            return true;
        }
    }

    public bool SetAutoPass(long masterId, long heroId, bool on)
    {
        lock (_gate)
        {
            if (!_byHero.TryGetValue(heroId, out var hero) || hero.ControllerId != masterId) return false;
            hero.AutoPass = on;
            _profiles[heroId] = Choices(heroId) with { Pass = on };
            SavePreferences();
            return true;
        }
    }

    public bool SharesQuests(long characterId)
    {
        lock (_gate) return Choices(characterId).Quests ?? _settings.QuestSyncDefault;
    }

    public bool SetQuestSync(long masterId, long heroId, bool on)
    {
        lock (_gate)
        {
            if (Find(heroId)?.ControllerId != masterId) return false;
            _profiles[heroId] = Choices(heroId) with { Quests = on };
            if (!on) _questLags.TryRemove(heroId, out _);
            SavePreferences();
            return true;
        }
    }

    public string Connect(ICharacterSession master, long heroId)
    {
        long masterId = master.CharacterId;
        if (heroId == masterId) return "self";
        if (master.IsInFight) return "fight";

        Member hero;
        lock (_gate)
        {
            if (_stopping) return "off";
            if (!master.IsInWorld || _byHero.ContainsKey(masterId)) return "world";
            if (!companions.OwnsCharacter(master, heroId)) return "account";
            if (_transitioning.Contains(heroId) || companions.IsClientOnline(heroId)) return "online";
            if (_byHero.ContainsKey(heroId)) return "already";
            _byMaster.TryGetValue(masterId, out var list);
            if (list != null)
            {
                if (list[0].Owner != master) return "world";
                if (list.Count >= Max) return "full";
            }

            var session = companions.LoadFollower(master, heroId);
            if (session == null) return "missing";
            // The preference still applies when a former controller becomes a Hero again.
            hero = new Member(master, session) { AutoPass = Choices(heroId).Pass ?? _settings.AutoPassDefault };
            StartJobTracking(hero);
            ObserveHarvest(master);
            if (list == null) _byMaster[masterId] = list = [];
            list.Add(hero);
            _byHero.Add(heroId, hero);
            _transitioning.Add(heroId);
        }

        try
        {
            log($"{master.CharacterName} connects {hero.Session.CharacterName} ({heroId}) as a hero.");
            Run(() => ClaimReserveAsync(hero), heroId, "claim reserve rewards");
            if (master.HasClient) Run(() => ArriveAsync(master, hero), heroId, "appear");
            if (_settings.AutoParty) ChangeParty(() => AddFollowerToPartyAsync(master, heroId), heroId);
            companions.NotifyPresence(heroId);
            return "ok";
        }
        finally { EndTransition(heroId); }
    }

    public bool Disconnect(long masterId, long heroId)
    {
        Member hero;
        lock (_gate)
        {
            if (_transitioning.Contains(heroId) || !_byHero.TryGetValue(heroId, out var found)
                || found.ControllerId != masterId || found.Session.IsInFight)
                return false;
            hero = found;
            Detach(hero);
        }
        SaveDetached(hero);
        return true;
    }

    public bool SelectCharacter(long characterId, Func<bool> load)
    {
        Member? hero;
        lock (_gate)
        {
            // Selection reads the saved sheet. Wait for an activation or a save of this
            // character to finish before letting the real session load it.
            while (_transitioning.Contains(characterId)) Monitor.Wait(_gate);
            _transitioning.Add(characterId);
            _byHero.TryGetValue(characterId, out hero);
            if (hero != null) Detach(hero);
        }
        try
        {
            if (hero != null) Save(hero);
            return load();
        }
        finally { EndTransition(characterId); }
    }

    private void EndTransition(long characterId)
    {
        lock (_gate)
        {
            _transitioning.Remove(characterId);
            Monitor.PulseAll(_gate);
        }
    }

    public void MasterLeft(ICharacterSession master) => DisconnectGroup(master.CharacterId, master);

    public void DisconnectAll(long masterId) => DisconnectGroup(masterId, null);

    private void DisconnectGroup(long masterId, ICharacterSession? owner)
    {
        Member[] gone;
        lock (_gate)
        {
            while (true)
            {
                if (!_byMaster.TryGetValue(masterId, out var list))
                {
                    _lootTo.Remove(masterId);
                    if (owner != null && _settings.RestoreTeam && !_stopping)
                    {
                        _lastTeams.Remove(owner.AccountId);
                        SavePreferences();
                    }
                    return;
                }
                // A late disconnect can arrive after a new connection regrouped on this character.
                if (owner != null && list[0].Owner != owner) return;
                if (!list.Any(h => _transitioning.Contains(h.CharacterId)))
                {
                    gone = list.ToArray();
                    break;
                }
                Monitor.Wait(_gate);
            }

            long lootTo = LootTo(masterId);
            if (!_stopping && owner is { AccountId: > 0 })
            {
                _leftBehind[owner.AccountId] = new Group(masterId, gone.Select(h => (h.CharacterId, h.AutoPass)).ToArray(),
                    lootTo, DateTime.UtcNow);
                if (_settings.RestoreTeam) RememberTeam(owner, gone);
            }
            _lootTo.Remove(masterId);
            foreach (var hero in gone) Detach(hero);
        }
        foreach (var hero in gone) SaveDetached(hero);
    }

    public void Regroup(ICharacterSession master)
    {
        // The socketless characters still belong to the fight. Reattach them once it is settled.
        if (master.IsInFight) return;
        Group? group;
        lock (_gate)
        {
            if (_stopping) return;
            _leftBehind.Remove(master.AccountId, out group);
            if (_settings.RestoreTeam && _lastTeams.Remove(master.AccountId, out var saved)
                && group == null && !_byMaster.ContainsKey(master.CharacterId)) group = saved;
        }
        if (group == null || (!_settings.RestoreTeam && DateTime.UtcNow - group.LeftAt > GroupWaits)) return;
        long id = master.CharacterId;
        foreach (var (member, autoPass) in group.Heroes.Prepend((group.ControllerId, false)))
            if (member != id && Connect(master, member) == "ok" && autoPass) SetAutoPass(id, member, true);
        if (group.LootTo != 0) SetLootTo(id, group.LootTo);
    }

    public bool AskSwitch(ICharacterSession master, long heroId)
    {
        lock (_gate)
        {
            var hero = Find(heroId);
            if (_stopping || !master.IsInWorld || hero?.ControllerId != master.CharacterId ||
                master.IsInFight || hero.Session.IsInFight) return false;
            _switchTo[master.AccountId] = (heroId, DateTime.UtcNow);
            return true;
        }
    }

    public bool SwitchPending(long accountId)
    {
        lock (_gate)
        {
            if (!_switchTo.TryGetValue(accountId, out var ask)) return false;
            if (DateTime.UtcNow - ask.At <= SwitchWaits) return true;
            _switchTo.Remove(accountId);
            return false;
        }
    }

    public long TakeSwitch(long accountId)
    {
        lock (_gate)
            return _switchTo.Remove(accountId, out var ask) && DateTime.UtcNow - ask.At <= SwitchWaits ? ask.Hero : 0;
    }

    private void Detach(Member hero)
    {
        _transitioning.Add(hero.CharacterId);
        long masterId = hero.ControllerId;
        _byHero.Remove(hero.CharacterId);
        if (LootTo(masterId) == hero.CharacterId) _lootTo.Remove(masterId);
        var list = _byMaster[masterId];
        list.Remove(hero);
        if (list.Count == 0) _byMaster.Remove(masterId);
    }

    private void SaveDetached(Member hero)
    {
        try { Save(hero); }
        finally { EndTransition(hero.CharacterId); }
    }

    private void Save(Member hero)
    {
        long id = hero.CharacterId;
        SyncJobs(hero);
        Run(() => movement.RemoveActorAsync(hero.Session.Position.MapId, id), id, "leave the map");
        ChangeParty(() => parties.RemovePartyMemberAsync(id), id);
        try { companions.SaveFollower(hero.Session); }
        catch (Exception ex) { log($"{id} could not save: {ex.Message}"); }
        companions.NotifyPresence(id);
    }

    private void ChangeParty(Func<Task> change, long heroId)
    {
        lock (_gate)
            if (_partyHeld.Contains(heroId)) return;
        Run(change, heroId, "update the party");
    }

    private void Run(Func<Task> operation, long heroId, string action)
    {
        try { operation().GetAwaiter().GetResult(); }
        catch (Exception ex) { log($"{heroId} could not {action}: {ex.Message}"); }
    }

    public void Stop()
    {
        Member[] gone;
        lock (_gate)
        {
            _stopping = true;
            while (_transitioning.Count > 0) Monitor.Wait(_gate);
            if (_settings.RestoreTeam)
                foreach (var team in _byMaster.Values) RememberTeam(team[0].Owner, team);
            gone = _byHero.Values.ToArray();
            foreach (var hero in gone) Detach(hero);
            _lootTo.Clear();
            _partyHeld.Clear();
            _profiles.Clear();
            _questLags.Clear();
            _switchTo.Clear();
            _leftBehind.Clear();
        }
        foreach (var hero in gone) SaveDetached(hero);
    }
}
