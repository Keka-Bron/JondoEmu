using System.Text.RegularExpressions;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Crafts;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.World;

/// <summary>
/// The events with time rifts, from the island of the Thirsters to Ereboria: fragments to gather and waves of monsters to beat, rifts that some players
/// open together, a horde out of each and, after some hordes, the archmonsters. How many of each, how often and what they are worth is in the client's
/// own rows of each event.
/// </summary>
public sealed partial class ChallengeHandler
{
    /// <summary>The two things of the ground that the client only lets those touch who take part («IsChallengeUser()»), and how one is seen that can be.</summary>
    internal const int Fragment = 751, Rift = 752, Open = 2;

    /// <summary>
    /// What the fragments leave in the fights: a state of the client called as they are, one level for each that has been gathered. That it is by all of
    /// them together is what the text of the event says; that it is this one of the two of that name, the last one, is ours.
    /// </summary>
    internal const int FragmentState = 6439;

    /// <summary>The client says how many groups of each sort come at a time, and not of how many monsters. Ours: twenty-five in all, those that open a rift.</summary>
    private static readonly (string Groups, int Size)[] Wave = [("usergroupquantitytospawnone", 2), ("usergroupquantitytospawntwo", 3), ("usergroupquantitytospawnthree", 4)];

    /// <summary>Ours: how far from its rift a horde may be.</summary>
    private const int BesideRift = 6;

    private sealed class RiftEvent(int rifts)
    {
        public DateTimeOffset Fragments { get; set; }
        public DateTimeOffset Wave { get; set; }

        /// <summary>The monsters beaten that have opened no rift yet, and the hordes beaten so far.</summary>
        public int Killed { get; set; }
        public int Hordes { get; set; }
        public GrowingResource?[] Rifts { get; } = new GrowingResource?[rifts];
        public HashSet<GrowingResource> Pieces { get; } = [];
        public HashSet<MonsterGroup> Mobs { get; } = [];
        public HashSet<MonsterGroup> Packs { get; } = [];
        public HashSet<MonsterGroup> Bosses { get; } = [];
        public bool BossesHere { get; set; }
        public int BossesLeft { get; set; }

        /// <summary>The accounts that have touched each rift. It is asked from outside the turn of the events: it has a lock of its own.</summary>
        public Dictionary<GrowingResource, HashSet<long>> Touched { get; } = [];
        public int MobsCome, PacksCome, BossesCome, PiecesCome;
    }

    private readonly Dictionary<int, RiftScenes?> _riftScenes = [];
    private string _clientFolder = "";

    private RiftScenes? ScenesOf(Challenge challenge)
    {
        if (!_riftScenes.TryGetValue(challenge.Id, out RiftScenes? scenes))
            _riftScenes[challenge.Id] = scenes = RiftScenes.Of(_clientFolder, challenge.Id);
        return scenes;
    }

    /// <summary>How many players have to touch a rift. Told by a player: they are different accounts, so the heroes of one do not count. One is enough where the server makes the collaborative quests easier.</summary>
    internal int PlayersFor(Challenge challenge) => quests.Rules().EasierCollaboration ? 1 : challenge.PlayersForRift;

    /// <summary>Whether somebody takes part in the challenge of where it is.</summary>
    internal bool TakesPart(WakfuConnection client) => _where.GetValueOrDefault(client) is { Now: { } now } && Suits(now, client);

    /// <summary>What the fragments of an event give to a player in the fights of its territory.</summary>
    internal (int State, int Level)? HelpOf(WakfuConnection client) =>
        _where.GetValueOrDefault(client) is { Now.HasRifts: true, All.Resources: > 0 and var gathered } ? (FragmentState, gathered) : null;

    /// <summary>Somebody has touched something of the ground: whether it stays as it is, for others have to do it too.</summary>
    internal (int Have, int Need)? StillWants(WakfuConnection client, GrowingResource resource)
    {
        if (resource.Kind.Id != Rift || client.Account is not { } account || _where.GetValueOrDefault(client) is not { Now: { } now, Event: { } going })
            return null;
        lock (going.Touched)
        {
            if (!going.Touched.TryGetValue(resource, out var who))
                return null;
            who.Add(account.Id);
            return who.Count < PlayersFor(now) ? (who.Count, PlayersFor(now)) : null;
        }
    }

    /// <summary>The offerings that begin these events, by the number of each in its world, with what they begin and where: the lists of the territories ask for them to be full.</summary>
    internal IReadOnlyDictionary<long, (int Protector, Challenge Challenge, long World)> Offerings => _offerings;
    private IReadOnlyDictionary<long, (int Protector, Challenge Challenge, long World)> _offerings = new Dictionary<long, (int, Challenge, long)>();

    [GeneratedRegex(@"^GetIEState\((\d+)\) == 2$")]
    private static partial Regex WhenFull();

    private void ReadOfferings(string clientFolder)
    {
        _clientFolder = clientFolder;
        _offerings = (from each in _territories?.All ?? []
                      from entry in _lists.GetValueOrDefault(each.Protector.Rares) ?? []
                      let full = WhenFull().Match(entry.When.Trim())
                      where full.Success && _all.GetValueOrDefault(entry.Challenge)?.HasRifts == true
                      select (Element: long.Parse(full.Groups[1].Value), each.Protector.Id, Challenge: _all[entry.Challenge], each.World))
            .DistinctBy(each => each.Element).ToDictionary(each => each.Element, each => (each.Id, each.Challenge, each.World));
    }

    /// <summary>Whether the event that an offering begins is going on.</summary>
    internal bool IsHeld(long offering) => _offerings.TryGetValue(offering, out var what) && _zones.TryGetValue(what.Protector, out Zone? zone) && zone.Now?.Id == what.Challenge.Id;

    /// <summary>Told when one of them begins or ends.</summary>
    internal Func<int, Task> RiftsChanged { get; set; } = _ => Task.CompletedTask;

    private static int PointsOf(Challenge challenge, string what) => challenge.Of("scorePer" + what);

    private Score? RiftScore(Zone zone, Challenge challenge, IReadOnlyList<int> kinds, MonsterGroup group)
    {
        if (zone.Event is not { } going)
            return null;
        if (going.Mobs.Remove(group))
        {
            going.Killed += going.BossesHere ? 0 : kinds.Count;
            return new Score { Monsters = kinds.Count, Points = kinds.Count * PointsOf(challenge, "Mob") };
        }

        if (going.Packs.Remove(group))
        {
            going.Hordes++;
            return new Score { Groups = 1, Points = PointsOf(challenge, "Group") };
        }

        if (!going.Bosses.Remove(group))
            return null;
        going.BossesLeft--;
        return new Score { Bosses = 1, Points = PointsOf(challenge, "Boss") };
    }

    private void BeginRifts(Zone zone, Challenge challenge)
    {
        DateTimeOffset now = clock.GetUtcNow();
        zone.Event = new RiftEvent(Math.Max(1, challenge.Of("portalmaxquantitytospawn"))) { Fragments = now, Wave = now };
        zone.Wanted = challenge.Of("nbbosstospawn");
    }

    /// <summary>What has to come by now: it is looked at with everything else of the territories, once a second.</summary>
    private async Task MindRiftsAsync(Zone zone, Challenge challenge, RiftEvent going)
    {
        if (_territories is not { } territories || population.Monsters is not { } monsters || _fields is not { } fields)
            return;
        DateTimeOffset now = clock.GetUtcNow();
        long world = territories.LandOf(zone.Protector).World;
        IReadOnlyList<Place> Ground() => zone.Ground ??= territories.Of(world).FirstOrDefault(each => each.Protector.Id == zone.Protector.Id).Ground ?? [];
        bool news = false;
        List<IToClient> scenes = [];
        RiftScenes? script = ScenesOf(challenge);

        async Task<IReadOnlyList<MonsterGroup>> BringAsync(int groups, int size, int leader, IReadOnlyList<int> kinds, IReadOnlyList<Place> ground)
        {
            var come = await monsters.BringAsync(new MonsterArea(world, zone.Protector.X, zone.Protector.Y, 0, groups, kinds)
            {
                Name = $"Challenge {challenge.Id}", Ground = ground, Passing = true, Leader = leader, Smallest = size, Biggest = size, Mixed = true,      // which has them come whole
            });
            zone.Left.UnionWith(come);
            news |= come.Count > 0;
            return come;
        }

        IReadOnlyList<int> mobs = [.. new[] { "trashbreedid", "trashbreedid1", "trashbreedid2" }.Select(challenge.Of).Where(breed => breed > 0)];
        IReadOnlyList<int> With(int leader) => territories.With(leader) is { Count: > 0 } own && challenge.Of("trashbreedid") == 0 ? own : mobs;

        if (!going.BossesHere && now >= going.Fragments)
        {
            going.Fragments = now + TimeSpan.FromMilliseconds(Math.Max(1000, challenge.Of("fragspawninterval")));
            var fresh = await fields.ScatterAsync(Fragment, Open, Ground(), challenge.Of("fragquantitytospawn") - going.Pieces.Count, _dice);
            going.Pieces.UnionWith(fresh);
            zone.Resources.UnionWith(fresh);
            going.PiecesCome = going.Pieces.Count;
            news = true;
        }

        if (now >= going.Wave)
        {
            going.Wave = now + TimeSpan.FromMilliseconds(Math.Max(1000, challenge.Of("mobspawninterval")));
            int most = challenge.Of("trashMaxQuantityToSpawn");
            foreach (var (groups, size) in Wave)
            {
                // Some may fall where there is no room for them, and a wave that is short of some would open no rift.
                int left = Math.Min(challenge.Of(groups), Math.Max(0, most - going.Mobs.Sum(group => group.Monsters.Count)) / size);
                for (int tries = 10; left > 0 && tries > 0; tries--)
                {
                    var come = await BringAsync(left, size, 0, mobs, Ground());
                    going.Mobs.UnionWith(come);
                    left -= come.Count;
                }
            }
            going.MobsCome = going.Mobs.Sum(group => group.Monsters.Count);
        }

        int each = Math.Max(1, challenge.Of("nbmobforportalspawn"));
        for (int slot = 0; slot < going.Rifts.Length && !going.BossesHere && going.Killed >= each; slot++)
        {
            if (going.Rifts[slot] is not null || (await fields.ScatterAsync(Rift, Open, Ground(), 1, _dice)).FirstOrDefault() is not { } rift)
                continue;
            going.Killed -= each;
            going.Rifts[slot] = rift;
            lock (going.Touched)
                going.Touched[rift] = [];
            zone.Resources.Add(rift);
            if (script is not null)
                scenes.Add(new SceneMoment(challenge.Id, script.Rifts[Math.Min(slot, script.Rifts.Count - 1)], AsLong(rift.Place)));
            news = true;
            log($"territory {zone.Protector.Id}: a rift comes at {rift.Place}");
        }

        for (int slot = 0; slot < going.Rifts.Length; slot++)
        {
            if (going.Rifts[slot] is not { } rift)
                continue;
            bool opened;
            lock (going.Touched)
                opened = going.Touched[rift].Count >= PlayersFor(challenge);
            if (!opened)
                continue;
            going.Rifts[slot] = null;
            lock (going.Touched)
                going.Touched.Remove(rift);
            zone.Resources.Remove(rift);
            await fields.ClearAsync([rift]);
            news = true;
            int[] leaders = [.. new[] { "portalbreedid", "portalbreedid1", "portalbreedid2" }.Select(challenge.Of).Where(breed => breed > 0)];
            int leader = leaders.Length > 0 ? leaders[_dice.Next(leaders.Length)] : 0;
            async Task<MonsterGroup?> HordeAsync(IReadOnlyList<Place> ground) => (await BringAsync(1, MonsterArea.Horde, leader, With(leader), ground)).FirstOrDefault();
            // A rift can be where there is no room for so many: then they are elsewhere in the territory.
            if (!going.BossesHere && leader > 0 && (await HordeAsync([.. Ground().Where(cell => Math.Max(Math.Abs(cell.X - rift.Place.X), Math.Abs(cell.Y - rift.Place.Y)) <= BesideRift)])
                ?? await HordeAsync(Ground())) is { } pack)
            {
                going.Packs.Add(pack);
                going.PacksCome = going.Packs.Count;
                if (script is not null)
                    scenes.Add(new SceneMoment(challenge.Id, script.Horde, AsLong(pack.Monsters[0].Place), pack.Monsters[0].Id));
                log($"territory {zone.Protector.Id}: a horde comes out of the rift at {rift.Place}");
            }

            if (script is not null)
                scenes.Add(Marks(challenge, script, going));
        }

        if (!going.BossesHere && going.Hordes >= Math.Max(1, challenge.Of("nbportalgroupforbossspawn")))
        {
            going.BossesHere = true;                     // from then on no more fragments, says the client; nor rifts, which is ours
            GrowingResource[] gone = [.. going.Pieces, .. going.Rifts.OfType<GrowingResource>()];
            going.Pieces.Clear();
            Array.Clear(going.Rifts);
            zone.Resources.ExceptWith(gone);
            await fields.ClearAsync(gone);
            int boss = challenge.Of("bossbreedid");
            going.Bosses.UnionWith(await BringAsync(Math.Max(1, zone.Wanted), MonsterArea.Horde, boss, With(boss), Ground()));
            (going.BossesLeft, going.BossesCome, zone.Wanted) = (going.Bosses.Count, going.Bosses.Count, Math.Max(1, going.Bosses.Count));
            going.BossesHere = going.Bosses.Count > 0;   // with none it is not over: they are called again
            if (script is not null)
            {
                scenes.Add(Marks(challenge, script, going));
                if (going.Bosses.FirstOrDefault()?.Monsters[0] is { } first)
                    scenes.Add(new SceneMoment(challenge.Id, script.Bosses, AsLong(first.Place), first.Id));
            }
            log($"territory {zone.Protector.Id}: {going.Bosses.Count} archmonsters of challenge {challenge.Id} come");
            news = true;
        }

        foreach (WakfuConnection client in zone.Inside)
            if (Suits(challenge, client))
            {
                if (news)
                    await SendAsync(client, CountsOf(zone, client));
                foreach (IToClient scene in scenes)
                    await SendAsync(client, scene);
            }
    }

    private static SceneMoment Marks(Challenge challenge, RiftScenes script, RiftEvent going) =>
        new(challenge.Id, script.Again, [.. going.Rifts.OfType<GrowingResource>().Select(each => AsLong(each.Place))]);

    /// <summary>A cell as the scripts of the client take it (amg.gm).</summary>
    internal static long AsLong(Place cell) => (cell.X + 131071L) << 28 | (cell.Y + 131071L) << 10 | (cell.Altitude + 511L);

    /// <summary>What the client counts of one of these events, by its names; null for what is a number of its own.</summary>
    private long? CountOfRifts(Zone zone, RiftEvent going, Score own, string name) => name switch
    {
        "nbMobPlayer" => own.Monsters,
        "nbMobGlobal" => zone.All.Monsters,
        "nbMobLeft" => going.Mobs.Sum(group => group.Monsters.Count),
        "nbMobSpawned" => going.MobsCome,
        "nbGroupPlayer" => own.Groups,
        "nbGroupGlobal" => zone.All.Groups,
        "nbGroupLeft" => going.Packs.Count,
        "nbGroupSpawned" => going.PacksCome,
        "nbBossPlayer" => own.Bosses,
        "nbBossGlobal" => zone.All.Bosses,
        "nbBossLeft" => going.Bosses.Count,
        "nbBossSpawned" => going.BossesCome,
        "nbResourcePlayer" => own.Resources,
        "nbResourceGlobal" => zone.All.Resources,
        "nbResourceLeft" => going.Pieces.Count,
        "nbResourceSpawned" => going.PiecesCome,
        "nbPortalSpawned" => going.Rifts.Count(rift => rift is not null),
        "playerScore" => own.Points,
        "portalPos1" or "portalPos2" or "portalPos3" or "portalPos4" => going.Rifts.ElementAtOrDefault(name[^1] - '1') is { } rift ? AsLong(rift.Place) : 0,
        _ => null,
    };
}
