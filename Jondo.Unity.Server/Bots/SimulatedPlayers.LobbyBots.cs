using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.ServerMods;

namespace Jondo.Unity.Server.Bots;

/// <summary>
/// Optional, private-server-only companion service for player-created Dofus dungeon advertisements.
/// Unlike the public Playerbots population, these are short-lived sessions with exclusive leases.
/// Each enters through the regular game connection, joins the real listing and party, and is
/// disconnected when its advertisement, owner, party or dungeon run ends. Only accounts/characters
/// are recycled; no ghost session, listing or party member is left in the world.
/// </summary>
public static partial class SimulatedPlayers
{
    internal static class LobbyBotPolicy
    {
        internal static int Level(int minimum, int ownerLevel, int dungeonLevel)
            => Math.Clamp(Math.Max(Math.Max(minimum, dungeonLevel), ownerLevel - Math.Min(20, ownerLevel / 10)), 1, 200);

        internal static int Needed(int groupSize, int members, int pending)
            => Math.Max(0, Math.Clamp(groupSize, Lobbies.MinGroupSize, Lobbies.MaxGroupSize)
                - Math.Max(0, members) - Math.Max(0, pending));
    }

    private sealed class LobbyBotRoom(Lobbies.Lobby lobby)
    {
        internal readonly Lobbies.Lobby Lobby = lobby;
        internal readonly int Rotation = Interlocked.Increment(ref _roomRotation);
        internal readonly CancellationTokenSource Stop = new();
        internal readonly SemaphoreSlim Gate = new(1, 1);
        internal readonly ConcurrentDictionary<int, LobbyBotLease> Leases = new();
        internal DateTime HumanSlotReservedUntil;
        internal bool HadParty;
        internal bool EnteredDungeon;
        internal DateTime RetryAfter;
    }

    private sealed class LobbyBotLease(int number, SimulatedPlayer bot)
    {
        internal readonly int Number = number;
        internal readonly SimulatedPlayer Bot = bot;
        internal Task Running = Task.CompletedTask;
        internal bool Admitted;
        internal int Releasing;
    }

    private static readonly ConcurrentDictionary<string, LobbyBotRoom> _lobbyRooms = new();
    private static readonly ConcurrentDictionary<int, LobbyBotLease> _lobbyLeases = new();

    internal static int LobbyBotCapacity => ServerSettings.Current.EnableLobbyBots
        ? Math.Clamp(ServerSettings.Current.MaxLobbyBots, 1, 64) : 0;

    internal static void StartLobbyBots(Lobbies.Lobby lobby)
    {
        if (LobbyBotCapacity == 0 || lobby.Type != 1 || lobby.Owner == null || lobby.GroupSize < 2)
            return;
        var room = new LobbyBotRoom(lobby);
        if (!_lobbyRooms.TryAdd(lobby.Uid, room)) return;
        _ = Task.Run(() => ServeLobbyAsync(room));
    }

    internal static bool HasActiveLobbyBots(string uid) => _lobbyRooms.ContainsKey(uid);

    internal static void StopLobbyBots(string uid)
    {
        if (_lobbyRooms.TryGetValue(uid, out var room)) room.Stop.Cancel();
    }

    internal static void StopAllLobbyBots()
    {
        foreach (var room in _lobbyRooms.Values)
        {
            room.Stop.Cancel();
            foreach (var lease in room.Leases.Values) lease.Bot.Disconnect();
        }
    }

    private static bool LobbyOwnerPresent(LobbyBotRoom room, out GameSession? owner)
    {
        owner = SessionRegistry.FindByCharacter(room.Lobby.Owner.CharacterId);
        return owner is { IsInWorld: true }
            && !SimulatedPlayers.IsSimulated(owner.AccountId)
            && ReferenceEquals(Lobbies.ByUid(room.Lobby.Uid), room.Lobby);
    }

    private static bool LobbyRunEnded(LobbyBotRoom room, GameSession owner)
    {
        var party = Parties.Of(owner.CharacterId);
        if (room.HadParty && (party == null || !Parties.IsInParty(owner.CharacterId)))
            return true;
        if (party != null && room.Leases.Values.Any(lease =>
                lease.Admitted && Parties.IsInParty(lease.Bot.CharacterId)))
            room.HadParty = true;
        var dungeon = DungeonManager.OfRoom(owner.State.MapId);
        if (dungeon?.Id == room.Lobby.ActivityId) room.EnteredDungeon = true;
        return room.EnteredDungeon && dungeon?.Id != room.Lobby.ActivityId && !owner.State.IsInFight;
    }

    private static bool TryLeaseNumber(SimulatedPlayer bot, out LobbyBotLease lease)
    {
        lease = new LobbyBotLease(bot.Number, bot);
        return _lobbyLeases.TryAdd(lease.Number, lease);
    }

    private static async Task ServeLobbyAsync(LobbyBotRoom room)
    {
        var stop = room.Stop.Token;
        try
        {
            while (!stop.IsCancellationRequested)
            {
                if (!LobbyOwnerPresent(room, out var owner) || LobbyRunEnded(room, owner!))
                    break;

                foreach (var stale in room.Leases.Values.Where(l => l.Bot.Finished).ToArray())
                    await ReleaseLobbyBotAsync(room, stale, stop: CancellationToken.None);

                if (DateTime.UtcNow >= room.HumanSlotReservedUntil
                    && DateTime.UtcNow >= room.RetryAfter
                    && !owner!.State.IsInFight)
                {
                    int pending = room.Leases.Values.Count(l => !l.Admitted);
                    int needed = Lobbies.Read(() => LobbyBotPolicy.Needed(
                        room.Lobby.GroupSize, room.Lobby.Members.Count, pending));
                    if (needed > 0 && _lobbyLeases.Count < LobbyBotCapacity)
                        await AddLobbyBotAsync(room, owner, stop);
                }
                await Task.Delay(900, stop);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception ex) { Journal("[LobbyBots] Room " + room.Lobby.Uid + ": " + ex); }
        finally
        {
            room.Stop.Cancel();
            foreach (var lease in room.Leases.Values.ToArray())
                try { await ReleaseLobbyBotAsync(room, lease, CancellationToken.None); }
                catch (Exception ex) { Journal("[LobbyBots] Cleanup: " + ex.Message); }
            _lobbyRooms.TryRemove(room.Lobby.Uid, out _);
            room.Gate.Dispose();
            room.Stop.Dispose();
        }
    }

    private static int _roomRotation = Random.Shared.Next(10000);
    private static readonly ConcurrentDictionary<int, int> LobbyBreeds = new();

    private static int ReadLobbyBreed(int number)
    {
        if (LobbyBreeds.TryGetValue(number, out var saved)) return saved;
        // A lookup must not allocate 64 accounts on the first advertisement.
        long id = DatabaseManager.AccountIdOf(LoginPrefix + number.ToString("D3"));
        if (id <= 0) return 0;
        var characters = DatabaseManager.GetCharactersByAccountId(id);
        if (characters.Count == 0) return 0;
        int breed = characters[0].Breed;
        LobbyBreeds[number] = breed;
        return breed;
    }

    private static async Task AddLobbyBotAsync(LobbyBotRoom room, GameSession owner, CancellationToken stop)
    {
        // Reserved numbers never overlap the managed population's 1..10,000 accounts.
        // Reusing the same character after disconnection avoids unbounded database growth.
        int[] present = Lobbies.Read(() => room.Lobby.Members.Select(p => p.Breed).ToArray());
        var wanted = PlayerbotPartyComposition.LobbyPreference(SpellTable.ClassBreeds, present, room.Rotation);
        var pool = Enumerable.Range(PlayerbotPopulationOptions.MaximumPopulation + 1, 64)
            .Where(n => !_lobbyLeases.ContainsKey(n))
            .Select(n => (Number: n, Breed: ReadLobbyBreed(n)))
            .OrderBy(c => Random.Shared.Next()).ToArray();
        int number = 0;
        int? bornAs = null;
        int empty = pool.FirstOrDefault(c => c.Breed == 0).Number;
        foreach (int breed in wanted)
        {
            number = pool.FirstOrDefault(c => c.Breed == breed).Number;
            if (number != 0) break;
            if (empty == 0) continue;
            number = empty;
            bornAs = breed;
            break;
        }
        if (number == 0) { room.RetryAfter = DateTime.UtcNow.AddSeconds(3); return; }
        int dungeonLevel = DungeonManager.Get(room.Lobby.ActivityId)?.MinLevel ?? 1;
        int level = LobbyBotPolicy.Level(room.Lobby.MinLevel, owner.State.CharacterLevel, dungeonLevel);
        long account = AccountOf(number);
        if (account <= 0) { room.RetryAfter = DateTime.UtcNow.AddSeconds(15); return; }
        var floor = MobSpawnManager.GetInnerWalkableCells(owner.State.MapId);
        int cell = floor.Count == 0 ? owner.State.CellId : floor[(number * 73) % floor.Count];
        var bot = new SimulatedPlayer(number, account)
        {
            IsPlayerbotManaged = true,
            IsLobbyBot = true,
            LobbyStartingLevel = level,
            LobbyStartingBreed = bornAs,
            LobbyStartingMap = owner.State.MapId,
            LobbyStartingCell = cell,
        };
        if (!TryLeaseNumber(bot, out var lease)) return;
        room.Leases[number] = lease;
        try
        {
            lease.Running = Task.Run(() => bot.RunAsync(stop));
            // Do not admit a fictional member: wait until the normal socket handshake and
            // character selection have actually reached the world.
            for (int i = 0; i < 120 && !stop.IsCancellationRequested
                    && !bot.Finished && bot.Session?.IsInWorld != true; ++i)
                await Task.Delay(250, stop);

            await room.Gate.WaitAsync(stop);
            try
            {
                if (bot.Session is { IsInWorld: true } session
                    && LobbyOwnerPresent(room, out var liveOwner) && liveOwner != null
                    && !LobbyRunEnded(room, liveOwner)
                    && await AdmitLobbyBotAsync(room, bot, session))
                {
                    lease.Admitted = true;
                    return;
                }
            }
            finally { room.Gate.Release(); }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception ex) { Journal("[LobbyBots] Admission: " + ex.Message); }
        room.RetryAfter = DateTime.UtcNow.AddSeconds(8);
        await ReleaseLobbyBotAsync(room, lease, CancellationToken.None);
    }

    private static async Task<bool> AdmitLobbyBotAsync(LobbyBotRoom room, SimulatedPlayer bot, GameSession session)
    {
        var stored = DatabaseManager.GetCharacterById(session.CharacterId);
        if (stored == null || session.CharacterId == 0) return false;
        LobbyBreeds[bot.Number] = stored.Breed;
        if (!PlayerbotPartyComposition.IsHealer(stored.Breed)
            && !Lobbies.Read(() => room.Lobby.Members.Any(p => PlayerbotPartyComposition.IsHealer(p.Breed))))
            return false;
        int level = session.State.CharacterLevel;
        if (level < room.Lobby.MinLevel || level > 200) return false;
        var player = new Lobbies.Player(session.CharacterId, Lobbies.UidOf(session.CharacterId),
            stored.Name, stored.Breed, level, stored.Sex, DateTime.UtcNow);
        var (code, lobby) = Lobbies.Apply(player, room.Lobby.Uid);
        if (code == Lobbies.ApplyCode.Applied)
        {
            var (answered, _, _) = Lobbies.Answer(room.Lobby.Owner.CharacterId, player.Uid, true);
            code = answered == Lobbies.AnswerCode.Accepted ? Lobbies.ApplyCode.Joined : code;
        }
        if (code != Lobbies.ApplyCode.Joined) return false;

        // A listing is not a Dofus party. Form its actual native party as well so the bot can
        // follow its human leader, enter the dungeon and join the same combats.
        var existing = Parties.Of(room.Lobby.Owner.CharacterId);
        if (existing != null && existing.LeaderId != room.Lobby.Owner.CharacterId)
        {
            Lobbies.Leave(player.CharacterId, room.Lobby.Uid);
            return false;
        }
        try
        {
            await PartyHandler.FormAsync(new[] { room.Lobby.Owner.CharacterId, player.CharacterId });
            await LobbyHandler.GeneratedMemberJoinedAsync(lobby, player);
            return true;
        }
        catch
        {
            Lobbies.Leave(player.CharacterId, room.Lobby.Uid);
            throw;
        }
    }

    /// <summary>A real applicant may replace one generated seat in a full room.</summary>
    internal static async Task YieldLobbySeatAsync(string uid)
    {
        if (!_lobbyRooms.TryGetValue(uid, out var room)) return;
        await room.Gate.WaitAsync();
        try
        {
            // Reserve a little time for the human's application, rather than immediately
            // refilling the slot between the removal and the ordinary Apply handler.
            room.HumanSlotReservedUntil = DateTime.UtcNow.AddSeconds(15);
            var bot = room.Leases.Values.Where(b => b.Admitted && b.Releasing == 0)
                .OrderByDescending(b => b.Number).FirstOrDefault();
            if (bot != null) await ReleaseLobbyBotAsync(room, bot, CancellationToken.None);
        }
        finally { room.Gate.Release(); }
    }

    private static async Task ReleaseLobbyBotAsync(LobbyBotRoom room, LobbyBotLease lease, CancellationToken stop)
    {
        if (Interlocked.Exchange(ref lease.Releasing, 1) != 0) return;
        try
        {
            if (lease.Admitted && lease.Bot.CharacterId != 0)
            {
                var (code, lobby, player, member) = Lobbies.Leave(lease.Bot.CharacterId, room.Lobby.Uid);
                if (code == Lobbies.LeaveCode.Ok && member)
                    await LobbyHandler.GeneratedMemberLeftAsync(lobby, player);
                var party = Parties.Of(lease.Bot.CharacterId);
                if (party != null && Parties.IsInParty(lease.Bot.CharacterId))
                    await PartyHandler.PutOutAsync(party, lease.Bot.CharacterId);
            }
        }
        catch (Exception ex) { Journal("[LobbyBots] Exit: " + ex.Message); }
        finally
        {
            lease.Bot.Disconnect();
            try { await lease.Running.WaitAsync(TimeSpan.FromSeconds(5), stop); }
            catch (Exception ex) when (ex is TimeoutException or OperationCanceledException) { }
            room.Leases.TryRemove(lease.Number, out _);
            // Do not lease a number for another room while its old socket might still be alive.
            if (lease.Running.IsCompleted) _lobbyLeases.TryRemove(lease.Number, out _);
            else _ = lease.Running.ContinueWith(completed => _lobbyLeases.TryRemove(lease.Number, out var ignored),
                CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }
}