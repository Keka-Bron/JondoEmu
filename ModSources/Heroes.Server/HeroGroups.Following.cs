using Jondo.Unity.ServerMods;

namespace Heroes.Server;

/// <summary>The heroes who stay where they are when their master walks and changes map, for the accounts that ask for it.</summary>
/// <remarks>
/// A door the group passes together does not split it: those beside their master go into a dungeon with him, through
/// its rooms and out. In a haven bag or a house nobody is left behind. Those on other maps are never moved.
/// </remarks>
internal sealed partial class HeroGroups
{
    // An account's, like the AI play: it holds whoever of the group is played.
    private readonly HashSet<long> _stayAccounts = ReadAccounts(followPreferencesPath, "follow preferences", log);

    /// <summary>
    /// Where the heroes beside a master stood as a fight of his opened, and who went in: the host sets those down on
    /// the master's cell when it ends. Under <see cref="_gate"/>.
    /// </summary>
    private readonly Dictionary<long, (CharacterPosition Place, bool Fought)> _beforeFight = new();

    public bool Follows(long accountId)
    {
        lock (_gate) return !_stayAccounts.Contains(accountId);
    }

    /// <summary>
    /// Keeps the choice and, turned on again, brings every hero to his master; in a fight, once it ends. Called with
    /// the master's turn held.
    /// </summary>
    public async Task<string> SetFollowAsync(ICharacterSession master, bool on)
    {
        lock (_gate)
        {
            if (_stopping || !master.IsInWorld || master.AccountId <= 0 || _byHero.ContainsKey(master.CharacterId)) return "world";
            if (_stayAccounts.Contains(master.AccountId) != on) return "ok";
            var next = new HashSet<long>(_stayAccounts);
            if (on) next.Remove(master.AccountId);
            else next.Add(master.AccountId);
            if (!WriteAccounts(followPreferencesPath, "follow preferences", next)) return "storage";
            _stayAccounts.Clear();
            _stayAccounts.UnionWith(next);
        }
        if (!on || master.IsInFight) return "ok";

        var position = master.Position;
        var away = Of(master.CharacterId).Where(hero => !hero.Session.IsInFight && hero.Session.Position.MapId != position.MapId).ToArray();
        await MasterWalkedAsync(master, [position.CellId]);
        await MoveFollowersAsync(master, 0, away);
        return "ok";
    }

    public IEnumerable<ICompanion> LeftOn(long mapId)
    {
        // Each has his own copy of these: one left there would be drawn in everybody's.
        if (movement.PlaceOf(mapId) == GroupPlace.Private) return [];
        lock (_gate)
            return _byHero.Values.Where(hero => _stayAccounts.Contains(hero.Owner.AccountId) && !hero.Session.IsInFight
                && hero.Session.Position.MapId == mapId && hero.Owner.Position.MapId != mapId).ToArray();
    }

    /// <summary>Into a fight or a dungeon with his master: free, and beside him if he stays where he is.</summary>
    private bool CanJoin(Member hero)
        => !hero.Session.IsInFight
           && (Follows(hero.Owner.AccountId) || hero.Session.Position.MapId == hero.Owner.Position.MapId);

    private void RememberPlaces(IReadOnlyList<Member> ready, int places)
    {
        lock (_gate)
            for (int i = 0; i < ready.Count; i++)
                _beforeFight[ready[i].CharacterId] = (ready[i].Session.Position, i < places);
    }

    /// <summary>
    /// The master has changed map, or is back from a fight, and his heroes stay: only those who may not be left where
    /// they are go with him, and those who fought are seen again where they stood.
    /// </summary>
    private async Task LeaveBehindAsync(ICharacterSession master, long mapLeft)
    {
        long here = master.Position.MapId;
        var going = new List<ICompanion>();
        foreach (var hero in Of(master.CharacterId))
        {
            if (hero.Session.IsInFight) continue;
            bool remembered;
            (CharacterPosition Place, bool Fought) before;
            lock (_gate) remembered = _beforeFight.Remove(hero.CharacterId, out before);
            long at = remembered ? before.Place.MapId : hero.Session.Position.MapId;
            if (at != here)
            {
                // Won, the fight may have taken the master to the dungeon's next room; lost, to his save point.
                bool beside = remembered || at == mapLeft;
                if (before.Fought || beside && (movement.PlaceOf(at) != GroupPlace.Open || movement.PlaceOf(here) == GroupPlace.Together))
                    going.Add(hero);
            }
            else if (before.Fought)
            {
                hero.Session.Position = before.Place;
                await movement.DrawFollowerAsync(master, hero.Session);
            }
        }
        await MoveFollowersAsync(master, mapLeft, going);
    }

    /// <summary>A hero connected again where he was saved.</summary>
    private Task StandAsync(ICharacterSession master, ICompanion hero)
    {
        long at = hero.Session.Position.MapId, here = master.Position.MapId;
        if (at != here)
        {
            var place = movement.PlaceOf(at);
            // Saved in a room of the dungeon his master went on in while he was away.
            if (at <= 0 || place == GroupPlace.Together && movement.PlaceOf(here) == GroupPlace.Together)
                return ArriveAsync(master, hero);
            if (place == GroupPlace.Private) hero.Session.Position = movement.WayOut(hero.Session);
        }
        return movement.DrawFollowerAsync(master, hero.Session);
    }
}
