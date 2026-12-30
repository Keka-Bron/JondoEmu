using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Pets;
using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Server.World;

/// <summary>
/// Who is in each world and whom each one sees. A player hears only of those near enough: they appear as they come
/// into sight, their walks are told while they stay, and they go when they leave it.
/// </summary>
public sealed class Population
{
    /// <summary>
    /// How many cells away somebody comes into sight. The client always fits 768 of its points in the height of its window (afi.bC): that
    /// is up to 17 cells away, or 20 on the widest usual screen. Twice as many leave nobody out at either end of a walk across it.
    /// </summary>
    public const int Sight = 2 * MapBlock.Side;

    /// <summary>And how many until it is out of it: farther, so that whoever is at the edge does not come and go.</summary>
    public const int LostSight = Sight + MapBlock.Side / 2;

    private sealed class Member(WakfuConnection client)
    {
        public WakfuConnection Client { get; } = client;
        public HashSet<Member> Seen { get; } = [];
        public long Id => Client.Character!.Id;
        public Place Place => Client.Character!.Place;
    }

    private readonly Lock _gate = new();
    private readonly Dictionary<WakfuConnection, Member> _members = [];

    /// <summary>The monsters of the worlds, once there is a client's folder to take them from.</summary>
    public MonsterGroups? Monsters { get; set; }

    /// <summary>What else there is to see for somebody who has moved.</summary>
    public Func<WakfuConnection, Task> Looked { get; set; } = _ => Task.CompletedTask;

    public int Count
    {
        get { lock (_gate) return _members.Count; }
    }

    /// <summary>Somebody has its world on screen: it and those around it see each other.</summary>
    public Task EnterAsync(WakfuConnection client)
    {
        lock (_gate)
        {
            if (!_members.TryAdd(client, new Member(client)))
                return Task.CompletedTask;
        }

        return MoveAsync(client, null);
    }

    /// <summary>Whether somebody is in a fight the other is not of: its client takes every jump as one of the fight, and leaves out those of anybody else.</summary>
    public Func<WakfuConnection, long, bool> IsFightingWithout { get; set; } = (_, _) => false;

    /// <summary>Whether two are of one fight: there each sees the other as a fighter, link or no link, and not as somebody of the world.</summary>
    public Func<WakfuConnection, WakfuConnection, bool> AreFighting { get; set; } = (_, _) => false;

    /// <summary>Somebody has moved, its place already the new one; those who saw it leave are told how.</summary>
    public async Task MoveAsync(WakfuConnection client, IToClient? how)
    {
        List<(WakfuConnection To, IToClient What)> news = [];
        lock (_gate)
        {
            if (!_members.TryGetValue(client, out Member? mover))
                return;
            foreach (Member other in _members.Values)
            {
                if (other == mover)
                    continue;
                bool known = mover.Seen.Contains(other), near = InSight(mover.Place, other.Place, known);
                if (near && known && how is ActorTeleport && IsFightingWithout(other.Client, mover.Id))
                    news.AddRange([(other.Client, new ActorDespawn([(ActorKind.Player, mover.Id)])), (other.Client, Spawn(mover))]);
                else if (near && known && how is not null)
                    news.Add((other.Client, how));
                else if (near && !known)
                {
                    mover.Seen.Add(other);
                    other.Seen.Add(mover);
                    news.Add((client, Spawn(other)));
                    news.AddRange(WorldStates.Of(other.Client).Select(each => (client, each)));
                    if (AreFighting(client, other.Client))
                        continue;                               // back in the fight, where the other still has it
                    news.Add((other.Client, Spawn(mover)));
                    news.AddRange(WorldStates.Of(client).Select(each => (other.Client, each)));
                }
                else if (!near && known)
                    Part(mover, other, news);
            }
        }

        await TellAsync(news);
        if (Monsters is { } monsters)
            await monsters.LookAsync(client);
        await Looked(client);
    }

    /// <summary>Somebody becomes another character where it is: those around see one go and the other come.</summary>
    public Task ChangeAsync(WakfuConnection client, Action become)
    {
        List<(WakfuConnection To, IToClient What)> news = [];
        lock (_gate)
        {
            long gone = client.Character!.Id;
            become();
            if (_members.TryGetValue(client, out Member? member))
                foreach (Member other in member.Seen)
                    news.AddRange([(other.Client, new ActorDespawn([(ActorKind.Player, gone)])), (other.Client, Spawn(member))]);
        }

        return TellAsync(news);
    }

    /// <summary>Tells something to those who see somebody.</summary>
    public Task TellAroundAsync(WakfuConnection client, IToClient what) =>
        TellAsync(Around(client).Where(other => other != client).Select(other => (other, what)));

    /// <summary>Somebody and all it sees.</summary>
    public IReadOnlyList<WakfuConnection> Around(WakfuConnection client)
    {
        lock (_gate)
            return _members.TryGetValue(client, out Member? center)
                ? [client, .. center.Seen.Select(member => member.Client)]
                : [];
    }

    public IReadOnlyList<WakfuConnection> Everybody()
    {
        lock (_gate)
            return [.. _members.Keys];
    }

    public WakfuConnection? Named(string name)
    {
        lock (_gate)
            return _members.Keys.FirstOrDefault(
                client => string.Equals(client.Character!.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    /// <param name="stays">Whether it only goes to another world, and has to forget who was in this one.</param>
    public async Task LeaveAsync(WakfuConnection client, bool stays = false)
    {
        IReadOnlyList<IToClient> seen = Monsters?.Forget(client) ?? [];
        if (stays)
            await TellAsync(seen.Select(each => (client, each)));
        List<(WakfuConnection To, IToClient What)> news = [];
        lock (_gate)
        {
            if (!_members.Remove(client, out Member? gone))
                return;
            foreach (Member other in gone.Seen.ToList())
                Part(gone, other, news);
        }

        // Whoever is cut off in a fight keeps its place there, and its companions go on seeing it.
        await TellAsync(news.Where(item => stays || item.To != client && !AreFighting(client, item.To)));
    }

    private static void Part(Member one, Member other, List<(WakfuConnection, IToClient)> news)
    {
        one.Seen.Remove(other);
        other.Seen.Remove(one);
        news.Add((one.Client, new ActorDespawn([(ActorKind.Player, other.Id)])));
        news.Add((other.Client, new ActorDespawn([(ActorKind.Player, one.Id)])));
    }

    /// <param name="known">Whether the one already sees the other.</param>
    internal static bool InSight(Place one, Place other, bool known = false) =>
        one.IsWith(other) && Math.Max(Math.Abs(one.X - other.X), Math.Abs(one.Y - other.Y)) <= (known ? LostSight : Sight);

    /// <summary>What a character has done for each nation, for the others to see who is an outlaw.</summary>
    public Func<long, IReadOnlyDictionary<int, int>> ScoresOf { get; set; } = _ => new Dictionary<int, int>();

    private ActorSpawn Spawn(Member member) =>
        new([new SpawnedActor(ActorKind.Player, member.Id, (WorldEntry.SheetOf(member.Client.Character!) with
        {
            Worn = member.Client.Builds?.Seen ?? [],
            LoweredLevel = member.Client.Builds?.Current.Level is int level && level > 0
                && level < Data.Experience.LevelAt(member.Client.Character!.Experience) ? level : 0,
            Outfit = member.Client.Outfit,
            Pet = PetHandler.Of(member.Client).Pet?.Pet,
            Mount = PetHandler.Of(member.Client).Mount?.Pet,
            Rides = member.Client.Rides,
            Guild = member.Client.Guild,
            Pact = member.Client.Pact,
            Scores = member.Client.IsSimulated ? new Dictionary<int, int>() : ScoresOf(member.Id),
            Lineage = WorldEntry.LineageOf(member.Client.Character!, member.Client.Builds),
        }).ForOthers())]);

    public static async Task TellAsync(IEnumerable<(WakfuConnection To, IToClient What)> news)
    {
        foreach (var (to, what) in news)
        {
            try
            {
                await to.SendAsync(what);
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException)
            {
                // Its own link says that it is gone; the others still have to be told.
            }
        }
    }
}
