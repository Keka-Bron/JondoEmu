using System.Collections.Concurrent;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>Starts the fights players ask for, hands each one what its players do, and settles it when it ends.</summary>
public sealed partial class FightHandler(
    IWakfuCharacters characters, ItemHandler items, QuestHandler quests, Population population, WalkHandler walks, TimeProvider clock, Action<string> log)
{
    /// <summary>How far away somebody can be attacked from: the client asks for no farther than this.</summary>
    private const int Reach = 25;

    /// <summary>With less ground than this nobody could move, let alone take place.</summary>
    private const int LeastGround = Arena.Least;

    /// <summary>How far from the player comes whoever it meets.</summary>
    private const int Beside = 6;

    /// <summary>What the operator of the server has changed, as it stands now.</summary>
    public Func<WakfuRules> Rules { get; set; } = () => new WakfuRules();

    private readonly ConcurrentDictionary<WakfuConnection, Fight> _fights = new();
    private readonly ConcurrentDictionary<int, Fight> _going = new();

    /// <summary>The fight of each one who came to it from the world.</summary>
    private readonly ConcurrentDictionary<long, Fight> _byFighter = new();

    /// <summary>Who waits for the answer of whom: to a duel, or to come to its fight beside somebody.</summary>
    private readonly ConcurrentDictionary<(WakfuConnection Asked, long From), (WakfuConnection From, (int FightId, long Beside)? Join, bool Locks)> _questions = new();
    private readonly ConcurrentDictionary<WakfuConnection, IReadOnlyList<(WakfuCharacter Character, long Earned)>> _gains = new();

    /// <summary>Whose client has the help on the cooking spells open, to be closed once it is out of the fight.</summary>
    private readonly ConcurrentDictionary<WakfuConnection, byte> _larvaHelp = new();

    /// <summary>Those of a fight that is over whom each client still has to let go of, once it has shown all of it.</summary>
    private readonly ConcurrentDictionary<WakfuConnection, ActorDespawn> _partings = new();

    /// <summary>Who is being shown the scene of a victory, with its score, and where.</summary>
    private readonly ConcurrentDictionary<WakfuConnection, (Contest Contest, long Score, long World)> _victories = new();

    /// <summary>Puts somebody somewhere else.</summary>
    public Func<WakfuConnection, Place, Task> GoTo { get; set; } = (_, _) => Task.CompletedTask;
    private int _lastId;

    /// <summary>Who fights and with what; without a client's folder there are no fights.</summary>
    public Challengers? Challengers { get; set; }

    /// <summary>Tells of what is learned.</summary>
    public Learning Learning { get; set; } = new();

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["FightAttackRequest"] = async (client, body) =>
        {
            FightAttackRequest asked = FightAttackRequest.Read(body);
            await AttackAsync(client, asked.TargetId);
            await LockOwnAsync(client, asked.Locks);
        };
        handlers["FightWithActorRequest"] = async (client, body) =>
        {
            (long target, bool locks) = (body.Long(), body.Left > 0 && body.Bool());
            await AttackAsync(client, target);
            await LockOwnAsync(client, locks);
        };
        handlers["FightPlacementRequest"] = (client, body) =>
        {
            FightPlacementRequest wanted = FightPlacementRequest.Read(body);
            return In(client, fight => fight.PlaceAsync(client, wanted.FighterId, wanted.Cell));
        };
        handlers["FightReadyRequest"] = (client, body) =>
            In(client, fight => fight.ReadyAsync(client, FightReadyRequest.Read(body).Ready));
        handlers["FighterPathRequest"] = (client, body) =>
            In(client, fight => fight.WalkAsync(client, FighterPathRequest.Read(body).Path));
        handlers["FightSpellCastRequest"] = (client, body) =>
        {
            FightSpellCastRequest cast = FightSpellCastRequest.Read(body);
            return In(client, fight => fight.CastAsync(client, cast.SpellUid, cast.Target));
        };
        foreach (var (name, skilled) in new[] { ("FightItemUseRequest", false), ("FightSkilledItemUseRequest", true) })
            handlers[name] = (client, body) =>
            {
                FightItemUseRequest use = FightItemUseRequest.Read(body, skilled);
                return In(client, fight => fight.UseItemAsync(client, use.ItemUid, use.Target));
            };
        foreach (var (name, stays) in new[] { ("FightMarkRequest", true), ("FightUnmarkRequest", false) })
            handlers[name] = (client, body) =>
            {
                (Cell cell, byte shape) = (Cell.Read(body), body.Byte());
                return In(client, fight => fight.MarkAsync(client, cell, shape, stays));
            };
        handlers["CellShowRequest"] = (client, body) =>
        {
            Cell cell = Cell.Read(body);
            return In(client, fight => fight.ShowAsync(client, cell));
        };
        handlers["FighterTurnEndRequest"] = (client, _) => In(client, fight => fight.PassAsync(client));
        handlers["FightRecoveryRequest"] = (client, _) => In(client, fight => fight.RecoverAsync(client));
        handlers["LeaveFightRequest"] = handlers["FightGiveUpRequest"] = (client, _) =>
            _going.Values.Any(fight => fight.StopWatching(client)) ? Task.CompletedTask : LeaveAsync(client);
        handlers["FightWatchRequest"] = (client, body) =>
            IsFighting(client) || IsWatching(client) || !_going.TryGetValue(body.Int(), out Fight? fight) ? Task.CompletedTask : fight.WatchAsync(client);
        handlers["FightLeft"] = (client, _) => LeftAsync(client);
        handlers["DuelRequest"] = (client, body) => ChallengeAsync(client, DuelRequest.Read(body));
        handlers["FightRequestAnswer"] = handlers["FightJoinAnswer"] = (client, body) => AnswerAsync(client, FightRequestAnswer.Read(body));
        handlers["SpeedBonusRequest"] = (client, body) =>
        {
            (long who, int bonus) = (body.Long(), body.Int());
            return In(client, fight => fight.TakeBonusAsync(client, who, bonus));
        };
        handlers["SpeedBonusRefusal"] = (client, body) =>
        {
            long who = body.Long();
            return In(client, fight => fight.TakeBonusAsync(client, who, SpeedBonusTaken.None));
        };
        handlers["FightLockRequest"] = (client, body) =>
        {
            bool locked = body.Bool();
            return In(client, fight => fight.LockAsync(client, locked));
        };
        handlers["FightHelpRequest"] = (client, body) =>
        {
            bool calling = body.Bool();
            return In(client, fight => fight.CallAsync(client, calling));
        };
        handlers["FightActionGroupEnd"] = (client, _) => In(client, fight => fight.ShownAsync(client));
        handlers["FightDirectionRequest"] = (client, body) =>
        {
            FightDirectionRequest wanted = FightDirectionRequest.Read(body);
            return In(client, fight => fight.FaceAsync(client, wanted.FighterId, wanted.Direction));
        };
    }

    /// <summary>Whoever goes together with somebody; its locked fights are open to them.</summary>
    public Func<WakfuConnection, IReadOnlyList<WakfuConnection>> PartyOf { get; set; } = client => [client];

    /// <summary>Whether somebody may attack another without asking, and what comes of it for both sides.</summary>
    /// <summary>A fight against a group begins.</summary>
    public Func<MonsterGroup, Task> Begun { get; set; } = _ => Task.CompletedTask;

    /// <summary>Why the way to a group is shut, where it is not for the monsters of the room.</summary>
    public Func<WakfuConnection, string?> WhyShut { get; set; } = _ => null;

    /// <summary>What the steles woken with Powder make of the fight with a group, as they are when it begins.</summary>
    internal Func<MonsterGroup, AwakeSteles?> StelesOf { get; set; } = _ => null;

    public Func<WakfuConnection, MonsterGroup, bool> MayHunt { get; set; } = (_, _) => true;

    /// <summary>Somebody has gone against monsters that live there.</summary>
    public Func<WakfuConnection, MonsterGroup, Task> Hunts { get; set; } = (_, _) => Task.CompletedTask;
    public Func<WakfuConnection, WakfuConnection, bool> MayAttack { get; set; } = (_, _) => false;

    /// <summary>Whether somebody lies dead in the world: until it is back it goes to no fight.</summary>
    public Func<WakfuConnection, bool> IsDead { get; set; } = _ => false;
    public Func<int, IReadOnlyList<WakfuConnection>, IReadOnlyList<WakfuConnection>, Task> Fought { get; set; } = (_, _, _) => Task.CompletedTask;

    /// <summary>What the pact of a player leaves of something found for its own bags, and what it takes apart.</summary>
    public Func<WakfuConnection, int, int, Task<(int Own, int Apart)>> ShareAsync { get; set; } = (_, _, quantity) => Task.FromResult((quantity, 0));

    /// <summary>What the monsters leave besides their own.</summary>
    public IReadOnlyList<WorldLoot> WorldLoots { get; set; } = [];

    /// <summary>What each of the mimics has of what its kind may leave.</summary>
    internal MimicLoot? MimicLoot { get; set; }

    /// <summary>The lists of the client, for what the rifts give of their regions.</summary>
    internal IReadOnlyDictionary<int, LootList> LootLists { get; set; } = new Dictionary<int, LootList>();

    /// <summary>The companions who come along with a player, and what they learn.</summary>
    public Func<WakfuConnection, IReadOnlyList<Challenger>> FollowersOf { get; set; } = _ => [];
    public Func<WakfuConnection, long, long, Task<(long Knew, long Learnt)>> FollowerEarnsAsync { get; set; } = (_, _, _) => Task.FromResult((0L, 0L));

    /// <summary>Somebody has beaten these kinds of monsters, that were of a group of the world or not.</summary>
    /// <summary>A party has stood its ground against a boss that is only scored: in how many rounds, and all it has done to it.</summary>
    internal Func<Challenger[], DungeonRun, int, long, Task>? Scored { get; set; }
    internal Func<IReadOnlyList<(long Character, int Level)>, int, Task> GuildVictory { get; set; } = (_, _) => Task.CompletedTask;
    internal Func<WakfuConnection[], IReadOnlyList<int>, MonsterGroup, Task> GroupBeaten { get; set; } = (_, _, _) => Task.CompletedTask;

    public Func<WakfuConnection, IReadOnlyList<int>, MonsterGroup?, Task> Won { get; set; } = (_, _, _) => Task.CompletedTask;

    /// <summary>A character, of those that a player leads or its heroes, has come out of a fight: whether its side has won, whether it lay on the ground, and what kind it was.</summary>
    internal Action<WakfuConnection, long, bool, bool, FightKind> CameOut { get; set; } = (_, _, _, _, _) => { };

    /// <summary>What else than winning is looked at in the fight against a group.</summary>
    internal Func<MonsterGroup, World.FightWatch?> WatchOf { get; set; } = _ => null;

    /// <summary>How many times over a character learns.</summary>
    public Func<WakfuCharacter, float> FactorOf { get; set; } = _ => 1;

    /// <summary>A hero knows more than its party had been told.</summary>
    public Func<WakfuConnection, WakfuCharacter, Task> HeroWiser { get; set; } = (_, _) => Task.CompletedTask;

    /// <summary>Gives the heroes of somebody the health they can have too.</summary>
    public Func<WakfuConnection, Task> HealHeroes { get; set; } = _ => Task.CompletedTask;

    /// <summary>Keeps what a hero has learned, and says what it knew before.</summary>
    public Func<WakfuConnection, long, long, long> HeroEarns { get; set; } = (_, _, _) => 0;

    public int HealthOf(WakfuConnection client) => client.Character is not { } character ? 0
        : Challengers?.HealthOf(character, client.Builds) ?? CharacterSheet.HealthAt(Experience.LevelAt(character.Experience));

    public (int Now, int Most)? FightHealthOf(WakfuConnection client) =>
        Of(client)?.Fighters.FirstOrDefault(each => each.Id == client.Character?.Id) is { } fighter ? (Math.Max(0, fighter.Health), fighter.MostHealth) : null;

    public bool IsFighting(WakfuConnection client) => _fights.ContainsKey(client);

    /// <summary>Whether the client of somebody is in a fight, or still shows how it has ended: a scene that begins before it is out of it is lost.</summary>
    internal bool IsShowingFight(WakfuConnection client)
    {
        lock (_notices)
            return IsFighting(client) || _notices.ContainsKey(client);
    }

    public bool IsWatching(WakfuConnection client) => _going.Values.Any(fight => fight.IsWatching(client));

    internal Fight? Of(WakfuConnection client) => _fights.GetValueOrDefault(client);

    /// <summary>What a character has asked others, and they it, is no longer waited for.</summary>
    public void ForgetQuestions(WakfuConnection client)
    {
        foreach (var question in _questions.Where(each => each.Key.Asked == client || each.Value.From == client))
            _questions.TryRemove(question);
    }

    /// <summary>Gives up, or is no longer connected.</summary>
    public async Task LeaveAsync(WakfuConnection client)
    {
        Unask(client);
        if (_fights.TryGetValue(client, out Fight? fight) && await fight.LeaveAsync(client) is { } gone)
        {
            _fights.TryRemove(client, out _);
            foreach (Fighter each in fight.Fighters.Where(each => each.Who.Client == client))
                _byFighter.TryRemove(each.Id, out _);
            if (fight.Game is not { Bworkball: > 0 })
                Settle(client, gone, 0);
            FightShare[] shares = [.. fight.Fighters.Where(each => each.Summoner is null).Select(each => ShareOf(each, 0, 0, []))];
            await SayGoneAsync(client, ReportOf(fight, 1 - gone.Team, shares) with
                { Lasted = fight.Lasted, Rounds = fight.Round, Kind = fight.Kind }, fight);
            await ComeBackAsync(client);
            if (IsDeath(client, fight))
                await Lost(client);
        }

        _gains.TryRemove(client, out _);
    }

    /// <summary>What is kept for those whose client has not closed its last fight yet.</summary>
    private readonly Dictionary<WakfuConnection, List<IToClient>> _notices = [];

    /// <summary>Tells somebody something that its client only shows out of fights: those it gets while it closes one are lost.</summary>
    public Task TellAfterwardsAsync(WakfuConnection client, IToClient notice)
    {
        lock (_notices)
            if (_notices.TryGetValue(client, out var waiting))
            {
                waiting.Add(notice);
                return Task.CompletedTask;
            }

        return client.SendAsync(notice);
    }

    /// <summary>Somebody is out of the game, and will not close its last fight.</summary>
    public void Forget(WakfuConnection client)
    {
        lock (_notices)
            _notices.Remove(client);
        if (client.Lost)
            _shutIn.TryRemove(client, out _);
        _larvaHelp.TryRemove(client, out _);
        _partings.TryRemove(client, out _);
        _gains.TryRemove(client, out _);
        _victories.TryRemove(client, out _);
    }

    /// <summary>It neither looks at the fights of others nor waits for an answer any more.</summary>
    private void Unask(WakfuConnection client)
    {
        foreach (Fight seen in _going.Values)
            seen.Forget(client);
        ForgetQuestions(client);
    }

    /// <summary>Somebody has moved: it sees the fights it has come near of, and no longer those it has left behind.</summary>
    public async Task LookAsync(WakfuConnection client)
    {
        if (client.Character is not { } character || IsFighting(client))
            return;
        foreach (Fight fight in _going.Values)
            await fight.LookAsync(client, Population.InSight(character.Place, fight.Middle));
    }

    /// <summary>The client has closed the fight and is in the world again, where everybody is whole.</summary>
    private async Task LeftAsync(WakfuConnection client)
    {
        if (client.Character is null)
            return;
        // Scene 1844 has the moment that closes it, and nothing else in it.
        if (_larvaHelp.TryRemove(client, out _))
            await client.SendAsync(new SceneMoment(1844, 15522));
        if (_partings.TryRemove(client, out ActorDespawn? partings))
            await client.SendAsync(partings);
        if (population.Monsters is { } monsters)
            await monsters.LetGoAsync(client);
        if (_gains.TryRemove(client, out var gains))
            foreach (var (who, earned) in gains)
            {
                await Learning.TellAsync(client, who, earned);
                if (who.Id != client.Character?.Id)
                    await HeroWiser(client, who);
            }
        List<IToClient>? notices;
        lock (_notices)
            _notices.Remove(client, out notices);
        await Rests(client);
        await HealAsync(client);
        foreach (IToClient notice in notices ?? [])
            await client.SendAsync(notice);
        await Back(client);
    }

    /// <summary>The client of somebody has closed a fight, and shows the world again.</summary>
    public Func<WakfuConnection, Task> Back { get; set; } = _ => Task.CompletedTask;

    /// <summary>Somebody is in the world again, and those around see it where the fight has left it.</summary>
    private Task ComeBackAsync(WakfuConnection client) => client.Character is not { Place: var place } character ? Task.CompletedTask
        : population.MoveAsync(client, new ActorTeleport(character.Id, place.X, place.Y, place.Altitude));

    /// <summary>Gives somebody out of a fight all the health it can have.</summary>
    public async Task HealAsync(WakfuConnection client)
    {
        if (client.Character is not { } character || IsFighting(client))
            return;
        int health = HealthOf(client);
        await client.SendAsync(new HealthNow(character.Id, health, health));
        await HealHeroes(client);
    }

    /// <summary>How such a fight has ended: with its scene when it is won, and with why it is lost when it is for the score.</summary>
    private async Task TellScoreAsync(WakfuConnection client, Fight fight, Contest contest, long score, bool won)
    {
        bool seen = won && contest.Victory != 0;
        if (seen)
            _victories[client] = (contest, score, client.Character?.Place.World ?? 0);
        await TellAfterwardsAsync(client, seen ? new SceneMoment(contest.Scene, contest.Victory) : new SceneMoment(contest.Scene, contest.Ends, score));
        if (!won && score < fight.LeastScore)
            await TellAfterwardsAsync(client, StaffCommands.Line(Texts.ScoreMissed(client.Language, fight.LeastScore, score)));
    }

    /// <summary>The client has played the scene of a victory: it puts the score on the sheet, and its player is where the scene has left it.</summary>
    internal async Task ScenePlayedAsync(WakfuConnection client, int moment)
    {
        if (!_victories.TryGetValue(client, out var won) || won.Contest.Victory != moment || !_victories.TryRemove(client, out _) || client.Character is not { } character)
            return;
        // The door of Rushu's room is asked for too, and is open for whoever has beaten him.
        await client.SendAsync(new SceneMoment(won.Contest.Scene, won.Contest.AfterVictory, won.Score, 1, 1));
        var (x, y, altitude) = won.Contest.LeftAt;
        if (character.Place.World == won.World && !IsFighting(client))
            await GoTo(client, character.Place with { X = x, Y = y, Altitude = altitude });
    }

    private Task In(WakfuConnection client, Func<Fight, Task> what) =>
        _fights.TryGetValue(client, out Fight? fight) ? what(fight) : Task.CompletedTask;

    /// <summary>The bosses that are only scored are not attacked by a click: their client has something to do with them, "Fight", and leaves the rest to a scene.</summary>
    internal async Task<bool> TryContestAsync(WakfuConnection client, long target, long action)
    {
        if (population.Monsters?.OfActor(target) is not { } group || Contest.Of(group.Area.Dungeon) is not { } contest || Fight.RunFor(group, client.Run) is null
            || !group.Monsters.Any(m => m.Id == target && m.Kind.Id == contest.Boss && m.Kind.Actions.Any(a => a.Id == action && a is { Kind: MonsterAction.Script, When: "" })))
            return false;
        await AttackAsync(client, target);
        return true;
    }

    // The scythe and the summoner use a scenario action instead of FightAttackRequest.
    internal async Task<bool> TryCryptAttackAsync(WakfuConnection client, long target, long action)
    {
        if (client.Character?.Place.World != 889 || population.Monsters?.OfActor(target) is not { Area: { World: 889, Staged: true } } group
            || !group.Monsters.Any(m => m.Id == target && m.Kind.Actions.Any(a => a.Id == action && a.Kind == 1)))
            return false;
        await AttackAsync(client, target);
        return true;
    }

    internal async Task AttackAsync(WakfuConnection client, long target)
    {
        if (client.Character is not { } character || IsFighting(client) || IsDead(client)
            || Challengers is not { } challengers || population.Monsters is not { } monsters)
            return;
        if (population.Around(client).FirstOrDefault(each => each != client && each.Character?.Id == target) is { } player && !_byFighter.ContainsKey(target))
        {
            if (IsFighting(player) || IsDead(player))
                await StaffCommands.SayAsync(client, Texts.NotNow(client.Language, player.Character!.Name));
            else if (MayAttack(client, player))
                await DuelAsync(client, player, FightKind.Players);
            else
                await StaffCommands.SayAsync(client, Texts.CannotAttack(client.Language, player.Character!.Name));
            return;
        }

        if ((monsters.OfActor(target) is null && !_byFighter.ContainsKey(target)))
            return;
        if (monsters.OfActor(target) is not { } group)
        {
            await JoinAsync(client, target);
            return;
        }

        if (group.Area.When.Length > 0 && quests.QuestionsOf(client)?.Holds(group.Area.When) != true)
        {
            await StaffCommands.SayAsync(client, Texts.RoomNotDone(client.Language));
            return;
        }

        if (!MayHunt(client, group))
        {
            if (group.Area.Dungeon > 0)                  // the client has no words for it, and a click that does nothing tells nobody why
                await StaffCommands.SayAsync(client, WhyShut(client) ?? Texts.RoomNotDone(client.Language));
            return;
        }

        WorldMonster attacked = group.Monsters.First(monster => monster.Id == target);
        if (!character.Place.IsWith(attacked.Place)
            || Math.Max(Math.Abs(character.Place.X - attacked.Place.X), Math.Abs(character.Place.Y - attacked.Place.Y)) > Reach)
        {
            log($"character {character.Id} is too far to attack {target}");
            return;
        }

        IReadOnlyList<IReadOnlyList<int>>? starts = group.Ordeal.Starts is { Count: > 0 } told ? told : null;
        Place At(Place place, int which) => starts is not null && which < starts.Count ? place with { X = starts[which][0], Y = starts[which][1] } : place;
        Func<int, int, bool>? shut = Shut(client, character.Place);
        Func<Cell, bool> taken = walks.TakenUp(client, character.Place);
        bool outdoor = starts is null && group is { After: null, Area: { Dungeon: 0, Placement: null, Staged: false, Ally: 0, When: "" } }
            && character.Place.Copy == 0 && client.Run is null && monsters.Dungeons?.Of(character.Place.World) is null;
        Arena? open = null;
        // Whoever stands on a ledge has no ground around: then it is fought where the other one is.
        if (outdoor && (open = Arena.InTheOpen(character.Place, attacked.Place, group.Monsters.Count, walks.Maps, walks.Rooms, shut, taken)) is null)
        {
            log($"character {character.Id} attacks {target}, and one of them is in a house");
            await StaffCommands.SayAsync(client, Texts.NoGroundToFight(client.Language));
            return;
        }

        Arena arena = starts is not null ? new Arena(At(character.Place, 0), walks.Maps, shut: shut, taken: taken,
                centre: group.Ordeal.Ground is [var x, var y, _] ? (x, y) : null, reach: group.Ordeal.Ground is [_, _, var reach] ? reach : null)
            : open ?? new[] { Arena.Between(character.Place, attacked.Place, walks.Maps, shut, taken), Arena.Between(attacked.Place, character.Place, walks.Maps, shut, taken) }.MaxBy(each => each.Count)!;
        int edge = outdoor ? monsters.Dungeons?.EdgeOf(group.Monsters.Select(each => each.Kind)) ?? 0 : 0;
        if (outdoor)
            log($"a fight in the open on {arena.Count} cells, with {edge} along its edge");
        arena.Rooms = walks.Rooms;
        // Nobody is attacked through a door that is shut.
        if (walks.Barriers(client, character.Place.World) is not null && !(arena.IsFor(character.Place) && arena.IsFor(attacked.Place)))
            return;
        if (arena.Count < LeastGround + group.Monsters.Count || arena.Outdoor && arena.All.Count(arena.MayStart) < 2 * group.Monsters.Count)
        {
            log($"character {character.Id} attacks {target} where there is no ground to fight on");
            await StaffCommands.SayAsync(client, Texts.NoGroundToFight(client.Language));
            return;
        }

        if (starts is null && !arena.Outdoor)
            arena = arena.OnOneSide(character.Place, attacked.Place, walks.Maps, LeastGround + group.Monsters.Count, shut, taken);

        // A room of a dungeon has one ground, and whoever attacks from any side of it goes there; where the cells of the game are known, to those.
        Placement? placement = null;
        RoomDraw? drawnOnce = null;
        if (starts is null && monsters.Dungeons?.FieldOf(group.Area, shut, taken) is { } own && own.Count >= LeastGround + group.Monsters.Count)
        {
            (arena, placement) = (own, group.Area.Placement);
            if (placement is null && group.Area is { Lot: not 0, Field: var (at, _, _) } room)
                drawnOnce = new RoomDraw(room.Lot, at, room.Boss != 0 ? room.Boss : room.Leader);
            arena.Rooms = walks.Rooms;
        }

        // Whoever a stone has brought has a cell of its own where somebody has told it.
        if (group.Guests is [var guest, ..])
            placement = placement?.WithGuest(guest.Kind);

        if (!monsters.Take(group))
            return;
        log($"character {character.Id} attacks {string.Join(", ", group.Monsters.Select(monster => $"{monster.Kind.Id} level {monster.Level}"))}");
        if (group is { After: null, Area.Passing: false })
            await Hunts(client, group);
        var run = Fight.RunFor(group, client.Run);
        // The Black Crow joins the active character via Ush's round-start passive.
        List<Challenger> friends = Fight.SoloEncounter(group) ? [] : [.. FollowersOf(client).Where(each => MayCome(each, group))];
        if (character.Place.World == 953 && starts is { Count: 5 })
        {
            for (int i = 0; i < friends.Count; i++)
                friends[i] = friends[i] with { Place = character.Place with { X = -2 - i / 2, Y = i % 2 == 0 ? 1 : -2, Altitude = 0 } };
        }
        else if (character.Place.World == 948 && starts is { Count: 4 })
        {
            // Keep the party on the floor, off the single-file stairs.
            for (int i = 0; i < friends.Count; i++)
                friends[i] = friends[i] with { Place = character.Place with { X = i % 2 == 0 ? 5 - i / 2 : 9 + i / 2, Y = -15, Altitude = 0 } };
        }
        else if (character.Place.World == 947 && group.Ordeal.Ally == 3700 && starts is not null
            && challengers.KindOf(3700) is { } mercenary)
        {
            for (int i = 0; i < friends.Count; i++)
                friends[i] = friends[i] with { Place = character.Place with { X = -4 + i, Y = -6, Altitude = 0 } };
            foreach (int guardX in new[] { -5, -1 })
            {
                if (friends.Count + 1 >= Fight.MostPlayers)
                    break;
                var cell = character.Place with { X = guardX, Y = -7, Altitude = 0 };
                friends.Add(challengers.Of(new WorldMonster(monsters.NextId(), mercenary, mercenary.MinLevel, cell)) with { FromWave = true });
            }
        }
        else if (character.Place.World == 1098 && group.Ordeal is { Ally: 4152, Rounds: > 0 } && starts is not null)
        {
            // Reserve the lever for Milo. The two guards stand on the corridor side
            // of the lock, leaving the nearby cells free for the player's heroes.
            for (int i = 0; i < friends.Count; i++)
                friends[i] = friends[i] with { Place = character.Place with { X = -17 + i % 2, Y = -2 + i / 2, Altitude = -11 } };
            AddGuard(4152, -15, -3);
            AddGuard(4141, -14, -1);
            AddGuard(4190, -16, -1);

            void AddGuard(int breed, int x, int y)
            {
                if (friends.Count + 1 >= Fight.MostWithAlly || challengers.KindOf(breed) is not { } kind)
                    return;
                var cell = character.Place with { X = x, Y = y, Altitude = -11 };
                friends.Add(challengers.Of(new WorldMonster(monsters.NextId(), kind, kind.MinLevel, cell)) with { FromWave = true });
            }
        }
        else if (starts is null && !group.Ordeal.IsLesson && friends.Count + 1 < Fight.MostWithAlly && group.Area.Ally > 0 && challengers.KindOf(group.Area.Ally) is { } friend
            && (group.Area.AllyWhen.Length == 0 || quests.QuestionsOf(client)?.Holds(group.Area.AllyWhen) == true))
        {
            // The group has its own unique id, distinct from each monster's.
            friends.Add(challengers.Of(new WorldMonster(group.Id, friend, friend.MinLevel, character.Place)) with { FromWave = true });
        }
        group.Steles = StelesOf(group);
        await BeginAsync(new Fight(
            Interlocked.Increment(ref _lastId), arena, [challengers.Sent(challengers.Of(character, client, client.Builds), group.Ordeal) is var me ? me with { Place = At(me.Place, 0) } : me, .. group.Ordeal.Lends is { Count: > 0 } ? friends.Select(each => each.Kind == ActorKind.Player ? challengers.Sent(each, group.Ordeal) : each) : friends],
            [.. challengers.Of(group, run).OrderByDescending(monster => monster.Id == target).Select((monster, which) => challengers.With(monster, group.Ordeal.States ?? []) with { Place = At(monster.Place, which + 1) })],
            clock, EndAsync, startsInPlace: starts is not null, placement: placement, drawnOnce: drawnOnce)
            { Log = log, Elsewhere = Ask, Bonuses = challengers.SpeedBonuses, BonusOf = challengers.SpeedBonus,
                NestLesson = group.Area is { World: 728, Staged: true } && attacked.Kind.Id == Fight.NannyLarva ? challengers.NestLesson : null,
                Against = group, StartedBy = group.After is null ? client : null, Border = challengers.BorderOf(group, edge), Growing = () => GrowingAt(attacked.Place), Laid = challengers.LaidIn(group), DungeonRun = run, Being = challengers.BeingIn, Challenges = challengers.Challenges, Watch = WatchOf(group) });
    }

    private HashSet<(int X, int Y)> GrowingAt(Place place) => [.. walks.Growing(place)];

    /// <summary>A player fights somebody that was not about, and that goes again afterwards.</summary>
    /// <param name="kinds">Who it is, and those at its side.</param>
    /// <param name="after">What happens then, and whether it was won.</param>
    public async Task MeetAsync(WakfuConnection client, IReadOnlyList<int> kinds, Ordeal how, Func<WakfuConnection, bool, Task> after)
    {
        if (client.Character is not { Place: var place } || IsFighting(client) || population.Monsters is not { } monsters)
            return;
        // Keep both teams on the cave floor. Random deployment can put Gobgob behind the cliff.
        Placement? camp = place.World == 1138 && kinds is [4303]
            ? new Placement(1138, 0, false, [(-4, -15), (-3, -15), (-2, -15), (-1, -15), (0, -15), (1, -15)], [(-2, -20)])
                { Start = new Place(1138, -2, -15, -11) }
            : null;
        IReadOnlyList<MonsterGroup> come = await monsters.BringAsync(new MonsterArea(place.World, place.X, place.Y, Beside, 1, kinds)
        {
            Passing = true, Together = true, Ally = how.Ally, Placement = camp,
            // Ush uses his own level, above the usual level-scaling threshold.
            Level = place.World == 954 && kinds is [3603] ? 0 : Experience.LevelAt(client.Character.Experience)
        }, place.Copy);
        foreach (MonsterGroup group in come)
        {
            // Those that the server plays only know how to hit.
            Ordeal asked = client.IsSimulated ? how with { States = null, OwnStates = null, Says = 0 } : how;
            (group.After, group.Health, group.Ordeal) = (after, how.Health, asked);
            await AttackAsync(client, group.Monsters[0].Id);
            if (!group.Fighting)
                await monsters.SendAwayAsync([group]);
        }
    }

    /// <summary>A player plays a game of crates by itself.</summary>
    /// <param name="after">What happens when it ends, and whether every crate was in its place.</param>
    public async Task PuzzleAsync(WakfuConnection client, Puzzle puzzle, Func<WakfuConnection, bool, Task> after)
    {
        if (client.Character is not { } character || IsFighting(client) || Challengers is not { } challengers || population.Monsters is not { } monsters)
            return;
        Place start = character.Place with { X = puzzle.Start[0], Y = puzzle.Start[1], Altitude = (short)puzzle.Start[2] };
        List<WorldMonster> pieces = [];
        for (int i = 0; i < puzzle.Crates.Count; i++)
        {
            if (challengers.KindOf(puzzle.PieceKind(i)) is not { } kind)
                return;
            var cell = puzzle.Crates[i];
            pieces.Add(new WorldMonster(monsters.NextId(), kind, kind.MinLevel, start with { X = cell[0], Y = cell[1], Altitude = (short)cell[2] }));
        }
        if (puzzle.Bworkball > 0)
        {
            if (start.World != 719 || puzzle.Crate != 2783 || pieces.Count != 1)
                return;
            foreach (var (kind, x, y) in Fight.Lineup(puzzle.Bworkball))
            {
                if (challengers.KindOf(kind) is not { } rival)
                    return;
                pieces.Add(new WorldMonster(monsters.NextId(), rival, rival.MinLevel, start with { X = x, Y = y }));
            }
        }
        var group = new MonsterGroup(0, new MonsterArea(start.World, start.X, start.Y, 0, 0, [puzzle.Crate]) { Passing = true }, pieces) { After = after };
        log($"character {character.Id} plays a game with {group.Monsters.Count} crates");
        await BeginAsync(new Fight(Interlocked.Increment(ref _lastId), new Arena(start, walks.Maps, level: true, puzzle.Centre), [challengers.Playing(character, client, puzzle) with { Place = start }],
            [.. challengers.Of(group).Select(each => challengers.With(each, puzzle.CrateStates) with { FromWave = true })], clock, EndAsync, puzzle) { Log = log, Elsewhere = Ask, Bonuses = challengers.SpeedBonuses, BonusOf = challengers.SpeedBonus, Against = group });
    }

    /// <summary>What somebody was doing ends when it goes to fight.</summary>
    public Func<WakfuConnection, Task> Begins { get; set; } = _ => Task.CompletedTask;

    /// <summary>Some players have beaten together the boss of a dungeon, in the competition, in so many turns.</summary>
    public Func<IReadOnlyList<Challenger>, DungeonRun, int, Task> DungeonDone { get; set; } = (_, _, _) => Task.CompletedTask;

    /// <summary>The cells that are closed where a fight breaks out; null where nothing closes any.</summary>
    public Func<Place, Func<int, int, bool>?> ShutAt { get; set; } = _ => null;

    /// <summary>The doors of the dungeon, and what a story keeps shut for that player.</summary>
    private Func<int, int, bool>? Shut(WakfuConnection client, Place place)
    {
        Func<int, int, bool>? doors = ShutAt(place);
        if (walks.Barriers(client, place.World) is not { } barriers)
            return doors;
        HashSet<(int, int)> cells = [.. barriers.Select(cell => (cell.X, cell.Y))];
        return (x, y) => cells.Contains((x, y)) || doors?.Invoke(x, y) == true;
    }

    /// <summary>Some monsters have been beaten, which may have had something for a quest.</summary>
    public Func<WakfuConnection, IReadOnlyList<int>, Task> Found { get; set; } = (_, _) => Task.CompletedTask;

    /// <summary>Somebody is out of a fight, and in the world again.</summary>
    public Func<WakfuConnection, Task> Rests { get; set; } = _ => Task.CompletedTask;

    /// <summary>Somebody has lost against the monsters of the world, where that is the death of it.</summary>
    public Func<WakfuConnection, Task> Lost { get; set; } = _ => Task.CompletedTask;

    /// <summary>Somebody has done something in or about a fight that the laws of the land may speak of.</summary>
    public Func<WakfuConnection, LawKind, Task> Acts { get; set; } = (_, _) => Task.CompletedTask;

    /// <summary>What the laws may say of how a fight has gone, by the rules of the client (fyu, fyw and fys).</summary>
    private async Task JudgeAsync(Fight fight, int winner)
    {
        foreach (Fighter loser in fight.Fighters.Where(each => each.Who.IsPlayer && each.Team != winner).ToList())
            if (loser.Who.Client is { } client && (fight.Kind == FightKind.Duel || fight.StartedBy == client))
                await Acts(client, fight.Kind == FightKind.Duel ? LawKind.LoseDuel : LawKind.LoseStarted);
        foreach (WakfuConnection betrayer in fight.Betrayers)
            await Acts(betrayer, LawKind.KillTeammate);
    }

    /// <summary>Ours: in a dungeon, or for what a story tells, it can be tried again on the spot.</summary>
    private static bool IsDeath(WakfuConnection client, Fight fight) => fight is { IsGame: false, Against: { After: null, Area.Passing: false } } && client.Run is null;

    /// <summary>Somebody has fallen against monsters.</summary>
    public Func<WakfuConnection, Task> Fell { get; set; } = _ => Task.CompletedTask;

    private double Ask(WakfuConnection client, string name, IReadOnlyList<CriterionValue> given) => quests.QuestionsOf(client)?.Answer(name, given) ?? 0;

    private Task EnterFightAsync(WakfuConnection client)
    {
        ForgetQuestions(client);
        // A spectator can join a fight or start a different one. Leave the
        // previous view only after admission succeeds, keeping nearby updates.
        foreach (Fight seen in _going.Values)
            seen.StopWatching(client);
        return Begins(client);
    }

    private async Task BeginAsync(Fight fight)
    {
        foreach (Fighter fighter in fight.Fighters)
        {
            _byFighter[fighter.Id] = fight;
            if (fighter.Who.Client is { } client)
                (_fights[client], client.Walk) = (fight, []);
        }

        foreach (WakfuConnection client in fight.Fighters.Select(fighter => fighter.Who.Client).OfType<WakfuConnection>().Distinct().ToList())
            await EnterFightAsync(client);
        List<WakfuConnection> around = [.. fight.Fighters.Select(fighter => fighter.Who.Client).OfType<WakfuConnection>().SelectMany(population.Around).Distinct()];
        await fight.StartAsync();
        if (fight.Against is { } against)
            await Begun(against);
        if (fight.LeastScore is > 0 and var least)
            foreach (WakfuConnection client in fight.Fighters.Select(fighter => fighter.Who.Client).OfType<WakfuConnection>().Distinct().ToList())
                await StaffCommands.SayAsync(client, Texts.ScoreNeeded(client.Language, least));
        _going[fight.Id] = fight;
        foreach (WakfuConnection client in around)
            await LookAsync(client);
    }

    private static bool MayCome(Challenger follower, MonsterGroup? against) => follower.Companion == 0 || against?.Monsters.Any(each => each.Kind.IsUltimate) != true;

    /// <summary>Comes to the fight of somebody who is still taking place, on its side.</summary>
    private async Task JoinAsync(WakfuConnection client, long beside, int? invitedTo = null)
    {
        if (client.Character is not { } character || Challengers is not { } challengers || !_byFighter.TryGetValue(beside, out Fight? fight))
            return;
        if (invitedTo is not null && invitedTo != fight.Id)
            return;
        int error = !Population.InSight(character.Place, fight.Middle) ? FightJoinError.TooFar : IsDead(client) ? FightJoinError.Locked : 0;
        if (error == 0 && _fights.TryAdd(client, fight))
        {
            IReadOnlyList<WakfuConnection> party = PartyOf(client);
            error = await fight.JoinAsync(challengers.Of(character, client, client.Builds), beside, side => invitedTo == fight.Id || side.Any(party.Contains));
            if (error == 0)
            {
                client.Walk = [];
                await EnterFightAsync(client);
                _byFighter[character.Id] = fight;
                log($"character {character.Id} joins fight {fight.Id}");
                // By the client's rule (fym), whoever leads that side has to be of its group: being let in is not enough.
                if (fight.Kind != FightKind.Duel && await fight.LeaderAsync(beside) is { } first && first != client && !party.Contains(first))
                    await Acts(client, LawKind.JoinUngrouped);
                foreach (Challenger follower in FollowersOf(client).Where(each => MayCome(each, fight.Against)))
                    if (await fight.JoinAsync(follower, character.Id, _ => true) == 0)
                        _byFighter[follower.Id] = fight;
                return;
            }

            _fights.TryRemove(client, out _);
        }

        if (error == FightJoinError.Locked && await fight.LeaderAsync(beside) is { } leader)
        {
            _questions[(leader, character.Id)] = (client, (fight.Id, beside), false);
            await leader.SendAsync(new FightJoinQuestion(character.Id));
        }
        else if (error != 0)
            await client.SendAsync(new FightJoinError(error));
    }

    private async Task ChallengeAsync(WakfuConnection client, DuelRequest asked)
    {
        if (client.Character is not { } character || IsFighting(client) || IsDead(client))
            return;
        if (population.Around(client).FirstOrDefault(each => each != client && each.Character?.Id == asked.TargetId) is not { } target)
        {
            await client.SendAsync(new DuelAnswer(DuelAnswer.NotFound));
            return;
        }

        if (target.StaffMode || IsFighting(target) || IsDead(target))
        {
            await client.SendAsync(new DuelAnswer(DuelAnswer.NotFound));
            return;
        }

        // As the client says it: whoever asks somebody else takes back what it had asked before.
        foreach (var before in _questions.Where(each => each.Value is { Join: null } && each.Value.From == client && each.Key.Asked != target).ToList())
            if (_questions.TryRemove(before))
                await Population.TellAsync([(client, new DuelAnswer(DuelAnswer.AskedAgain)), (before.Key.Asked, new DuelAnswer(DuelAnswer.Withdrawn))]);
        _questions[(target, character.Id)] = (client, null, asked.Locks);
        await target.SendAsync(new DuelInvitation(character.Id, asked.Kind));
        await Acts(client, LawKind.ProposeDuel);
    }

    /// <summary>The player says yes or no to who asked it for a duel, or to come to its fight.</summary>
    private async Task AnswerAsync(WakfuConnection client, FightRequestAnswer answer)
    {
        if (!_questions.TryRemove((client, answer.FromId), out var question))
        {
            if (answer.Accepted)
                await client.SendAsync(new DuelAnswer(DuelAnswer.NoneNow));
            return;
        }

        if (question.Join is { } join)
            await (answer.Accepted ? JoinAsync(question.From, join.Beside, join.FightId) : question.From.SendAsync(new FightJoinError(FightJoinError.Locked)));
        else if (!answer.Accepted)
            await question.From.SendAsync(new DuelAnswer(DuelAnswer.Refused));
        else if (question.From.Character is { } one && client.Character is { } other && !IsNear(one.Place, other.Place))
            await Population.TellAsync([(client, new DuelAnswer(DuelAnswer.NotAvailable)), (question.From, new DuelAnswer(DuelAnswer.NotFound))]);
        else
        {
            await DuelAsync(question.From, client);
            await LockOwnAsync(question.From, question.Locks);
            await LockOwnAsync(client, answer.Locks);
        }
    }

    /// <summary>Somebody has its fights locked by themselves: only its group may come to its side of the one it has just begun. In that of others it changes nothing.</summary>
    private async Task LockOwnAsync(WakfuConnection client, bool wanted)
    {
        if (wanted && client.Character is { } character && _fights.TryGetValue(client, out Fight? fight) && await fight.LeaderAsync(character.Id) == client)
            await fight.LockAsync(client, locked: true, byItself: true);
    }

    /// <summary>Ours: how far apart two can be when a duel begins; nobody is brought from the other side of the world for it.</summary>
    private const int DuelReach = 25;

    private static bool IsNear(Place one, Place other) =>
        one.IsWith(other) && Math.Max(Math.Abs(one.X - other.X), Math.Abs(one.Y - other.Y)) <= DuelReach;

    private async Task DuelAsync(WakfuConnection first, WakfuConnection second, FightKind kind = FightKind.Duel)
    {
        if (first.Character is not { } one || second.Character is not { } other || Challengers is not { } challengers)
            return;
        if (IsFighting(first) || IsFighting(second) || IsDead(first) || IsDead(second) || !Population.InSight(one.Place, other.Place))
        {
            await second.SendAsync(new DuelAnswer(DuelAnswer.NotAvailable));
            return;
        }

        Func<Cell, bool> taken = walks.TakenUp(first, one.Place);
        bool outdoor = one.Place.Copy == 0 && first.Run is null && population.Monsters?.Dungeons?.Of(one.Place.World) is null;
        Arena? arena = outdoor ? Arena.InTheOpen(one.Place, other.Place, 1, walks.Maps, walks.Rooms, taken: taken)
            : new Arena[] { new(one.Place, walks.Maps, taken: taken), new(other.Place, walks.Maps, taken: taken) }.MaxBy(each => each.Count)!;
        if (arena is null || arena.Count < LeastGround)
        {
            await Population.TellAsync([(first, new DuelAnswer(DuelAnswer.NoGround)), (second, new DuelAnswer(DuelAnswer.NoGround))]);
            return;
        }

        arena.Rooms = walks.Rooms;
        if (!outdoor)
            arena = arena.OnOneSide(one.Place, other.Place, walks.Maps, LeastGround, taken: taken);

        log($"character {one.Id} {(kind == FightKind.Duel ? "fights" : "attacks")} character {other.Id}");
        await BeginAsync(new Fight(Interlocked.Increment(ref _lastId), arena, [challengers.Of(one, first, first.Builds)], [challengers.Of(other, second, second.Builds)],
            clock, EndAsync) { Log = log, Elsewhere = Ask, Bonuses = challengers.SpeedBonuses, BonusOf = challengers.SpeedBonus, Kind = kind, StartedBy = first, Growing = () => GrowingAt(one.Place) });
    }

    /// <summary>Gives one of the winners its share of what the monsters leave.</summary>
    /// <returns>What it has had room for.</returns>
    private async Task<IReadOnlyList<(int Item, int Quantity)>> LootAsync(WakfuConnection client, Fighter winner, IReadOnlyList<(Monster Kind, int Level)> beaten, DungeonRun? run, int boss, Fight fight, SharedTries shared)
    {
        List<(int Item, int Quantity)> loot = [];
        // A companion has no bags: what it finds, "an extra chance of obtaining items" by the client's words, is for its player.
        long owner = winner.Who.Companion != 0 && client.Character is { } player ? player.Id : winner.Id;
        AwakeStele? stele = boss != 0 ? run?.Stele : null;
        int better = (100 + Rules().DropBonusPercent) * (100 + Math.Max(0, winner.Stat(FighterStat.MoreLoot))) / 100;
        if (fight.Contest is not null)
            better = better * (100 + Math.Max(0, winner.Stat(FighterStat.DropRate))) / 100;
        long world = client.Character?.Place.World ?? 0;
        IEnumerable<(int Item, int Quantity)> ofThePlace = WorldLoots.Where(each => beaten.Any(monster => each.IsFor(world, monster.Level)) && Random.Shared.NextDouble() < each.Chance * better / 100)
            .SelectMany(each => each.List.Draw(Random.Shared));
        // Ours: the client has what each rift gives of its region, and not when. Each player that has beaten a wave draws once, as it ends.
        IEnumerable<(int Item, int Quantity)> ofTheRift = fight is { RiftBattle: { } rift, WavesBeaten: > 0 } && winner.Who.IsPlayer && LootLists.GetValueOrDefault(rift.Materials) is { } materials
            ? materials.Draw(Random.Shared) : [];
        foreach (var (item, rolled) in Loot.Of(beaten.Select(monster => Loot.As(Loot.As(MimicLoot?.Of(monster.Kind, monster.Level, run) ?? monster.Kind, fight.Against?.Guests), fight.Against?.Steles)), winner.Stat(FighterStat.Prospecting) + fight.Met.Prospecting + (stele?.Bonus ?? 0), Random.Shared,
                     FightRewards.LootRate(winner, run, fight.RewardPercent) * better / 100, run, boss, fight.NextWave is not null, shared, fight.Score, item => quests.MayFall(client, owner, item)).Concat(ofThePlace).Concat(ofTheRift))
        {
            int quantity = quests.LimitDrop(client, owner, item, rolled);
            if (quantity <= 0)
                continue;
            var (own, apart) = await ShareAsync(client, item, quantity);
            // Announced: it is what makes the client show each thing over the head of whichever of its characters has got it (bLo.a and bLA.a).
            if (apart + await items.GiveToAsync(client, owner, item, own) is > 0 and var got)
                loot.Add((item, got));
        }

        return Loot.Report(loot);
    }

    /// <summary>Somebody is where the fight has left it, and knows more than before.</summary>
    /// <returns>What it knew before.</returns>
    private long Settle(WakfuConnection client, Fighter fighter, long earned)
    {
        if (client.Character is not { } character)
            return 0;
        long id = character.Id;
        if (earned > 0)
            characters.Earn(id, earned);
        if (client.Change(was => was.Id != id ? null : was with
        {
            Experience = was.Experience + Math.Max(0, earned),
            Place = was.Place with { X = fighter.Cell.X, Y = fighter.Cell.Y, Altitude = fighter.Cell.Altitude },
            Direction = fighter.Direction,
        }, characters.Keep) is not { } now)
            return character.Experience;
        if (earned > 0)
            Gains(client, now, earned);
        return now.Experience - Math.Max(0, earned);
    }

    /// <summary>
    /// What somebody has learned in a fight is told once its client has closed it, of its heroes as well: it shows who goes
    /// up at once, on the one of the world, and that cannot be while it is still taking the fight away.
    /// </summary>
    private void Gains(WakfuConnection client, WakfuCharacter wiser, long earned) =>
        _gains.AddOrUpdate(client, [(wiser, earned)], (_, others) => [.. others, (wiser, earned)]);

    private static FightShare ShareOf(Fighter fighter, long before, long earned, IReadOnlyList<(int Item, int Quantity)> loot) =>
        fighter.Who.Client?.Character is not { } character ? new FightShare(fighter.Id, fighter.Team, fighter.Who.Breed) { IsPlayer = fighter.Who.Client is not null, Name = fighter.Who.Name, Dead = !fighter.Alive }
        : new FightShare(fighter.Id, fighter.Team, fighter.Who.Breed)
        {
            IsPlayer = true, Loot = loot, OwnerId = character.AccountId, Name = character.Name, Dead = !fighter.Alive, Male = !fighter.Who.Female,
            Experience = earned, TotalExperience = character.Experience,
            LevelBefore = Experience.LevelAt(before), LevelAfter = Experience.LevelAt(character.Experience),
            LoweredLevel = fighter.Who.IsLowered ? fighter.Who.Level : 0,
        };

    /// <summary>The sheet of a fight, with the sides under the numbers its client knows them by.</summary>
    internal static FightReport ReportOf(Fight fight, int winner, IReadOnlyList<FightShare> shares) => new(
        fight.Id, fight.NextNumber(), fight.NumberOf(winner), fight.Fighters[0].Id, [.. shares.Select(share => share with { Team = fight.NumberOf(share.Team) })])
        { FirstTeam = fight.NumberOf(fight.Fighters[0].Team) };

    /// <summary>One player is out of a fight: it sees how it went, and lets go of those it was against when it is through.</summary>
    private async Task SayGoneAsync(WakfuConnection client, FightReport report, Fight fight)
    {
        if (fight.IsAbsent(client))
            return;
        lock (_notices)
            _notices[client] = fight.Game is { Bworkball: > 0 } && client.Character is { Place: var at } player
                ? [new ActorTeleport(player.Id, at.X, at.Y, at.Altitude)] : [];
        if (fight.NestLesson != null || fight.Game is { Kitchen: > 0 })
            _larvaHelp[client] = 0;
        await Population.TellAsync([(client, report), (client, new FightActionsEnd(fight.Id))]);
        if (fight.PartingsFor(client) is { } partings)
            _partings[client] = partings;
        if (fight.Against is { } group)
            population.Monsters!.Hold(group, client);
    }

    private async Task EndAsync(FightResult result)
    {
        Fight fight = result.Fight;
        _going.TryRemove(fight.Id, out _);
        foreach (var question in _questions.Where(each => each.Value.Join?.FightId == fight.Id))
            _questions.TryRemove(question);
        foreach (Fighter fighter in fight.Fighters)
            _byFighter.TryRemove(new KeyValuePair<long, Fight>(fighter.Id, fight));
        MonsterGroup? group = fight.Against;
        int winner = result.Winners.FirstOrDefault()?.Team ?? 1;
        List<Fighter> players = [.. fight.Fighters.Where(fighter => fighter.Who.IsPlayer && !fighter.Gone)];
        bool rift = fight.NextWave is not null;
        var rewards = new FightRewards(result);
        // Minigames award progress through their own callback, without combat drops or kill credit.
        bool scenario = fight.Game is { IsCastuc: true } or { IsCitron: true } or { IsDance: true } or { Kitchen: > 0 } or { Bworkball: > 0 };
        var beaten = rewards.Beaten(id => Challengers?.KindOf(id));
        // Ours, and players like it better: out of a rift with all that was beaten in it, however it ends. In the game a party that falls
        // before the fortieth turn gets no loot and little experience.
        bool won = rift ? beaten.Count > 0 : group is not null && players.Any(fighter => fighter.Team == winner);
        if (won && winner == 0 && fight is { Contest: not null, Score: > 0 } && Scored is not null)
        {
            var party = fight.Fighters.Where(f => f.Team == 0 && f.Summoner == null && f.Who.Companion == 0).ToArray();
            if (party.Length is > 0 and <= 6 &&
                party.All(f => !f.Gone && f.Who.Client is { IsSimulated: false, Character: not null }))
                await Scored([.. party.Select(f => f.Who)], fight.DungeonRun!, result.Rounds, fight.Score);
        }
        log($"fight {fight.Id} ends after {result.Rounds} rounds, {(group is null ? $"won by side {winner}" : won ? "won" : "lost")}{(rift ? $", in wave {fight.Wave}" : "")}");
        int[] levels = [.. fight.Fighters.Where(f => f.Team == 0 && !f.Gone && f.Summoner == null
            && (f.Who.IsPlayer || f.Who.Hero != null)).Select(f => f.Who.Level)];
        long share = !won ? 0 : rift
            ? WakfuRules.More(FightRewards.Share(beaten, Math.Max(1, levels.Length)), fight.RewardPercent - 100)
            : FightRewards.GroupShare(beaten, levels);
        // Worked out before anybody is paid: what one of them earns here must not make the next one learn faster.
        Dictionary<long, float> faster = fight.Fighters.Where(each => each.Summoner is null && !each.Gone && each.Who.Client?.Character is not null)
            .Select(each => each.Who.Hero ?? (each.Who.IsPlayer ? each.Who.Client!.Character : null)).OfType<WakfuCharacter>()
            .DistinctBy(who => who.Id).ToDictionary(who => who.Id, FactorOf);
        Dictionary<WakfuConnection, int> levelOf = players.Where(each => each.Who.Client?.Character is not null).DistinctBy(each => each.Who.Client)
            .ToDictionary(each => each.Who.Client!, each => Experience.LevelAt(each.Who.Client!.Character!.Experience));
        long LearnedBy(Fighter who, DungeonRun? run, bool standing)
        {
            int wisdom = who.Stat(FighterStat.Wisdom) + fight.Met.Wisdom + (result.DungeonBoss != 0 ? run?.Stele?.Bonus ?? 0 : 0);
            long bare = WakfuRules.More(FightRewards.Earned(share, run, standing, rift, who.Stat(FighterStat.FightExperienceBonus)), Math.Max(0, who.Stat(FighterStat.MoreExperience)));
            return WakfuRules.More(WakfuRules.More(bare, Math.Clamp(wisdom, 0, 200)), Rules().ExperienceBonusPercent);
        }

        List<FightShare> shares = [];
        // None for a fight that a story brings, which gives what is its own, nor for a duel. One share for each of those that earn experience: that of a hero goes to
        // the purse of its account, as all are one, and that of a companion to whoever it is of. Simulated players take up their shares and are not paid.
        Fighter[] standing = won && !scenario && !fight.IsGame && group is { After: null }
            ? [.. fight.Fighters.Where(each => each is { Summoner: null, Gone: false, Alive: true, Who.Client.Character: not null } && each.Team == 0)] : [];
        long KamasOf(WakfuConnection client, Func<Fighter, bool> which) => client.IsSimulated ? 0 : WakfuRules.More(
            standing.Where(each => each.Who.Client == client && which(each)).Sum(each => FightRewards.KamasOf(beaten, each.Who.Level, standing.Length)), Rules().KamasBonusPercent);
        var tries = new SharedTries(fight.Fighters.Count(each => each is { Summoner: null, Gone: false } && (each.Who.Hero is not null || each.Who.IsPlayer || each.Who.Companion != 0) && each.Who.Client is { IsSimulated: false, Character: not null }));
        foreach (Fighter fighter in fight.Fighters.Where(each => each.Summoner is null && !each.Gone))
        {
            if (fighter.Who.Client is not { Character: not null } client)
            {
                shares.Add(ShareOf(fighter, 0, 0, []));
                continue;
            }

            var run = rewards.RunOf(client.Run);
            long earned = LearnedBy(fighter, run, fighter.Alive);
            if (fighter.Who.Hero is { } hero)
            {
                earned = ModulatedExperience.Of((long)(earned * faster[hero.Id]), Experience.LevelAt(hero.Experience), fighter.Who.Level, levels.DefaultIfEmpty().Max());
                long knew = HeroEarns(client, hero.Id, earned);
                if (earned > 0)
                    Gains(client, hero with { Experience = knew + earned }, earned);
                shares.Add(new FightShare(fighter.Id, fighter.Team, fighter.Who.Breed)
                {
                    IsPlayer = true, IsHero = true, OwnerId = hero.AccountId, Name = hero.Name, Dead = !fighter.Alive, Male = !fighter.Who.Female,
                    Experience = earned, TotalExperience = knew + earned, LevelBefore = Experience.LevelAt(knew), LevelAfter = Experience.LevelAt(knew + earned),
                    LoweredLevel = fighter.Who.IsLowered ? fighter.Who.Level : 0, Kamas = (int)KamasOf(client, each => each == fighter),
                    Loot = won ? await LootAsync(client, fighter, beaten, run, result.DungeonBoss, fight, tries) : [],
                });
                continue;
            }

            if (!fighter.Who.IsPlayer)
            {
                if (players.Find(each => each.Who.Client == client) is { } leader)
                    earned = Companions.CompanionHandler.LearnsOf(ModulatedExperience.Of((long)(LearnedBy(leader, run, fighter.Alive) * faster.GetValueOrDefault(client.Character.Id, 1)),
                        levelOf[client], leader.Who.Level, levels.DefaultIfEmpty().Max()));
                (long knew, earned) = await FollowerEarnsAsync(client, fighter.Who.Companion, earned);
                shares.Add(new FightShare(fighter.Id, fighter.Team, fighter.Who.Breed)
                {
                    IsPlayer = false, OwnerId = client.Character.AccountId, Experience = earned, TotalExperience = knew + earned,
                    LevelBefore = Experience.LevelAt(knew), LevelAfter = Experience.LevelAt(knew + earned),
                    Loot = won && !scenario && !client.IsSimulated && fighter.Who.Companion != 0 ? await LootAsync(client, fighter, beaten, run, result.DungeonBoss, fight, tries) : [],
                });
                continue;
            }

            earned = ModulatedExperience.Of((long)(earned * faster[client.Character.Id]), Experience.LevelAt(client.Character.Experience), fighter.Who.Level, levels.DefaultIfEmpty().Max());
            earned = scenario ? 0 : earned;
            // The pitch is disconnected from the spectator path. Keep the entry position for the return.
            long before = fight.Game is { Bworkball: > 0 } ? client.Character.Experience : Settle(client, fighter, earned);
            shares.Add(ShareOf(fighter, before, earned, won && !scenario && !client.IsSimulated ? await LootAsync(client, fighter, beaten, run, result.DungeonBoss, fight, tries) : [])
                with { Kamas = (int)KamasOf(client, each => each.Who.Hero is null) });
        }

        foreach (WakfuConnection client in standing.Select(each => each.Who.Client!).Distinct())
            if (shares.Where(each => each.OwnerId == client.Account?.Id).Sum(each => (long)each.Kamas) is > 0 and var kamas)
                await items.PayAsync(client, kamas);

        foreach (Fighter fighter in fight.Fighters.Where(each => each.Summoner is null && each.Who.Client is { IsSimulated: false } && (each.Who.Hero is not null || each.Who.IsPlayer)))
            CameOut(fighter.Who.Client!, fighter.Who.Hero?.Id ?? fighter.Id, !fighter.Gone && fighter.Team == winner, !fighter.Alive, fight.Kind);

        var report = ReportOf(fight, winner, shares) with
        {
            Lasted = result.Lasted, Rounds = result.Rounds, Kind = fight.Kind, Waves = rift ? (fight.Wave, beaten.Count) : null,
            Stasis = fight.DungeonRun is { Dungeon.HasStasis: true } dungeon ? dungeon.Level : 0,
        };
        foreach (WakfuConnection client in players.Select(fighter => fighter.Who.Client!))
        {
            _fights.TryRemove(client, out _);
            await SayGoneAsync(client, report, fight);
            if (fight is { Contest: { } contest, Score: var score })
                await TellScoreAsync(client, fight, contest, score, winner == 0);
        }

        await JudgeAsync(fight, winner);
        if (fight.Kind == FightKind.Players)
        {
            WakfuConnection[] Side(bool ofWinners) => [.. fight.Fighters.Where(fighter => fighter.Who.IsPlayer && fighter.Who.Client?.Character is not null && fighter.Team == winner == ofWinners)
                .Select(fighter => fighter.Who.Client!).Distinct()];
            await Fought(fight.Id, Side(true), Side(false));
        }

        if (group is not null)
        {
            group.SomebodyFell = fight.Fighters.Any(fighter => fighter.Team == winner && fighter.Summoner is null && fighter.Who.Kind == ActorKind.Player && (!fighter.Alive || fighter.Raised));
            await (won || group.After is not null ? population.Monsters!.BeatenAsync(group) : population.Monsters!.FreeAsync(group));
            if (won)
                await population.Monsters!.LeaveBodiesAsync(group);
        }

        int bossLevel = result.DungeonBoss == 0 ? 0 : beaten.FirstOrDefault(m => m.Kind.Id == result.DungeonBoss).Level;
        // The heroes are of a guild as well, and each one earns for it at the level that it plays at.
        Dictionary<long, int> ofOurs = fight.Fighters.Where(p => p is { Summoner: null, Gone: false } && p.Team == winner && (p.Who.IsPlayer || p.Who.Hero is not null))
            .Select(p => (Id: p.Who.Hero?.Id ?? p.Id, p.Who.Level)).DistinctBy(p => p.Id).ToDictionary(p => p.Id, p => p.Level);
        if (won && !fight.IsGame && group != null && beaten.Count > 0)
            await GuildVictory([.. ofOurs.Select(p => (p.Key, p.Value))], bossLevel);

        var facts = new FightFacts(result.Rounds, result.Lasted, fight.Fighters.All(fighter => fighter.Alive || fighter.Who.Client is null || fighter.Summoner is not null))
        {
            Guests = group?.Guests ?? [], Territory = group?.Monsters.FirstOrDefault() is { } first ? population.Monsters?.Territories?.At(first.Home)?.Zone ?? 0 : 0,
        };
        foreach (WakfuConnection client in players.Select(fighter => fighter.Who.Client!))
        {
            await ComeBackAsync(client);
            if (group is not null && !fight.IsGame && fight.Fighters.Any(fighter => fighter.Who.IsPlayer && fighter.Who.Client == client && !fighter.Alive))
                await Fell(client);
            if (!won && IsDeath(client, fight))
                await Lost(client);
            if (group?.After is { } after)
                await after(client, won);
            if (!won || scenario)
                continue;
            await Found(client, [.. beaten.Select(monster => monster.Kind.Id)]);
            var progress = facts with { Levels = ofOurs, Beaten = [.. beaten.Select(m => m.Level)], Boss = bossLevel };
            await quests.BeatenAsync(client, [.. beaten.Select(monster => monster.Kind.Id)], progress);
            await Won(client, [.. beaten.Select(monster => monster.Kind.Id)], group);
            if (group is null)
                continue;
            client.ChangeRun(rewards.CompletedRoom);
            if (result.DungeonBoss != 0)
                await quests.ClearedAsync(client, group.Area.Dungeon, rewards.BossFirst, rewards.BossLast, progress);
        }

        WakfuConnection[] winners = [.. players.Select(fighter => fighter.Who.Client!)];
        if (won && !scenario && group is not null && winners.Length > 0)
            await GroupBeaten(winners, [.. beaten.Select(monster => monster.Kind.Id)], group);
        if (won && rewards.Ranked([.. winners.Select(client => client.Run)]) is { } done)
            await DungeonDone([.. fight.Fighters.Where(each => each is { Summoner: null, Gone: false } && each.Team == winner && (each.Who.IsPlayer || each.Who.Hero is not null))
                .Select(each => each.Who)], done, result.Rounds);
    }
}
