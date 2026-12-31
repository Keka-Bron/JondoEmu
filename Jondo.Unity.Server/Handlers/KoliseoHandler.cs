using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Mods;
using Jondo.Unity.Server.Network;
using Jondo.Unity.ServerMods;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Handlers;

/// <summary>Koliseo registration, match propositions and admission to a local PvP fight.</summary>
public static class KoliseoHandler
{
    public readonly record struct Mode(int Index, int TeamSize, bool Open, bool Inner);

    // The fourth (seasonal) card is a 1v1 against a JondoBot. It pays as a Koliseo
    // but leaves the ladder alone. The three standard cards use default settings.
    public const int JondoBotMode = 3;
    public static readonly IReadOnlyList<Mode> Modes = new[]
    {
        new Mode(0, 1, true, true),
        new Mode(1, 2, true, true),
        new Mode(2, 3, true, true),
        new Mode(JondoBotMode, 1, true, false),
    };

    public static int CountOpen() => Modes.Count(mode => mode.Open);

    // The mode table is correlated with the lookup request, including UID zero.
    public static Task SendModesAsync(GameSession session, int uid) => session.SendAsync(ArenaMessages.Modes(), uid);

    public static async Task EnrolPartyAsync(GameSession session, ArenaType type)
    {
        using var actor = SessionContext.Push(session);
        if (Jail.HoldNotice(session) is { } notice)
        {
            await session.SendAsync(InfoMessages.Notice(notice));
            return;
        }
        if (await PlayerPolicies.BlocksActivityAsync(session, PlayerActivity.Koliseo)) return;
        if (await ConquestHandler.HoldsInAsync(session, ConquestHandler.NoKoliseoInAWar)) return;

        var mode = Modes.FirstOrDefault(m => ArenaMessages.TypeFor(m.Index) == type);
        if (!mode.Open) return;
        long id = session.CharacterId;
        int minutes = KoliseoOffers.MinutesLeft(id);
        if (minutes > 0)
        {
            await session.SendAsync(ArenaMessages.StillBanned(minutes));
            return;
        }

        var party = Parties.Of(id);
        // Attached Heroes share their controller's connection and cannot accept a separate offer.
        var members = party != null
            ? Parties.MembersOf(party).Where(member => member == id ||
                SessionRegistry.FindByCharacter(member) is { IsInWorld: true }).ToList()
            : new List<long> { id };
        if (mode.Index == JondoBotMode)
        {
            foreach (long member in members)
            {
                var human = SessionRegistry.FindByCharacter(member);
                if (human == null || !human.IsInWorld || KoliseoOffers.Of(member) != null) continue;
                if (human.State.IsInFight || KoliseoQueue.Waits(member)) continue;
                await StartJondoBotAsync(human);
            }
            return;
        }

        // Check the whole roster before the first enqueue, including parties
        // split across multiple entries. The custom JondoBot encounter is unranked.
        foreach (long member in members)
        {
            var player = member == id ? session : SessionRegistry.FindByCharacter(member);
            if (player == null || !player.IsInWorld) return;
            if (player.State.CharacterLevel < ArenaMessages.MinimumLevel)
            {
                await session.SendAsync(ArenaMessages.BelowMinimumLevel(member == id ? null : player.State.CharacterName));
                return;
            }
            if (member == id) continue;
            int remaining = KoliseoOffers.MinutesLeft(member);
            if (remaining > 0)
            {
                await session.SendAsync(ArenaMessages.StillBanned(remaining));
                return;
            }
        }

        // Parties that fit on one side wait together. Larger groups enrol individually.
        if (members.Count <= mode.TeamSize) KoliseoQueue.EnrolUnit(members, mode.Index);
        else foreach (long member in members) KoliseoQueue.Enrol(member, mode.Index);

        // Refresh the requester's window even if the group was already queued.
        await session.SendAsync(ArenaMessages.Searching);
        await TryMatchAsync(mode.Index, mode.TeamSize);
    }

    public static async Task AnswerOfferAsync(GameSession session, bool accept, int uid)
    {
        using var actor = SessionContext.Push(session);
        long id = session.CharacterId;
        var offer = KoliseoOffers.Of(id);
        if (offer == null) return;
        if (accept && await PlayerPolicies.BlocksActivityAsync(session, PlayerActivity.Koliseo)) accept = false;

        await session.SendAsync(new ArenaFightAnswerResponse(accept), uid);
        if (!accept)
        {
            await CancelAsync(offer, [id]);
            return;
        }
        if (!KoliseoOffers.Accept(offer, id)) return;
        KoliseoOffers.Forget(offer);
        await StartAsync(offer);
    }

    private static async Task ExpireAsync(KoliseoOffers.Offer offer)
    {
        using var quiet = ConsoleLogBuffer.QuietWhile(Bots.SimulatedPlayers.OnlyBots(offer.Everybody));
        await Task.Delay(TimeSpan.FromSeconds(KoliseoOffers.Segundos + 1));
        await OnDeadlineAsync(offer);
    }

    internal static async Task OnDeadlineAsync(KoliseoOffers.Offer offer)
    {
        if (!KoliseoOffers.Close(offer)) return;
        await CancelAsync(offer, KoliseoOffers.WhoDidNotAnswer(offer), alreadyClosed: true);
    }

    private static async Task CancelAsync(KoliseoOffers.Offer offer, List<long> penalized, bool alreadyClosed = false)
    {
        if (!alreadyClosed && !KoliseoOffers.Close(offer)) return;
        var until = DateTime.UtcNow.AddMinutes(KoliseoOffers.Castigo);
        var sessions = new Dictionary<long, GameSession>();
        foreach (long id in offer.Everybody)
        {
            if (KoliseoBots.IsBot(id))
            {
                KoliseoBots.Forget(id);
                continue;
            }
            var session = SessionRegistry.FindByCharacter(id);
            if (penalized.Contains(id))
            {
                KoliseoOffers.Ban(id, until);
                if (session != null)
                    await NotifyAsync(session, ArenaMessages.Sanction(new DateTimeOffset(until).ToUnixTimeSeconds()));
            }
            if (session == null) continue;
            sessions.Add(id, session);
            await NotifyAsync(session, new ArenaFighterStatusEvent(0, 0, false));
        }

        var eligible = sessions.Where(pair => offer.Accepted.Contains(pair.Key) && !penalized.Contains(pair.Key)
            && pair.Value.IsInWorld && !pair.Value.State.IsInFight && pair.Value.CharacterId == pair.Key)
            .Select(pair => pair.Key).ToHashSet();
        var restored = KoliseoQueue.Restore(offer.Mode, offer.Waiting, eligible);
        foreach (var (id, session) in sessions)
            await NotifyAsync(session, restored.Contains(id) ? ArenaMessages.Searching : ArenaMessages.LeftQueue);

        if (offer.Mode != JondoBotMode && Modes.Any(m => m.Index == offer.Mode))
            await TryMatchAsync(offer.Mode, offer.TeamSize);
    }

    private static async Task StartAsync(KoliseoOffers.Offer offer)
    {
        var blue = new List<GameSession>();
        var red = new List<GameSession>();
        var blueBots = new List<Fighter>();
        var redBots = new List<Fighter>();
        foreach (long id in offer.Blue) AddFighter(id, blue, blueBots);
        foreach (long id in offer.Red) AddFighter(id, red, redBots);

        if (blue.Count + blueBots.Count != offer.TeamSize || red.Count + redBots.Count != offer.TeamSize)
        {
            await CancelAsync(offer, [], alreadyClosed: true);
            return;
        }
        long map = blue.Count > 0 ? blue[0].MapId : red[0].MapId;
        await FightHandler.InitiatePvpAsync(blue, red, map, koliseo: true, koliseoMode: offer.Mode,
            blueBots: blueBots, redBots: redBots);
    }

    private static void AddFighter(long id, List<GameSession> sessions, List<Fighter> bots)
    {
        if (KoliseoBots.IsBot(id))
        {
            var spec = KoliseoBots.Of(id);
            if (spec != null) bots.Add(KoliseoBots.BuildFighter(spec));
            KoliseoBots.Forget(id);
            return;
        }
        if (SessionRegistry.FindByCharacter(id) is { IsInWorld: true } session) sessions.Add(session);
    }

    // One disconnected recipient must not prevent delivery to the rest of the match.
    private static async Task NotifyAsync(GameSession session, GameEvent message)
    {
        try { await session.SendAsync(message); }
        catch (Exception ex) when (ex is not GameConversionException)
        {
            Program.LogDebug($"[Koliseo] Could not write to {session.Id}: {ex.Message}");
        }
    }

    public static async Task LeaveQueueAsync(GameSession session)
    {
        long id = session.CharacterId;
        // The bot card presents an offer immediately. Withdrawing it is not a refusal.
        if (KoliseoOffers.Of(id) is { Mode: JondoBotMode } offer)
        {
            await CancelAsync(offer, []);
            return;
        }
        var (mode, members) = KoliseoQueue.LeaveWithUnit(id);
        if (mode < 0)
        {
            await session.SendAsync(ArenaMessages.LeftQueue);
            return;
        }
        foreach (long member in members)
            if (SessionRegistry.FindByCharacter(member) is { } recipient)
                await NotifyAsync(recipient, ArenaMessages.LeftQueue);
    }

    private static async Task TryMatchAsync(int mode, int teamSize)
    {
        var match = KoliseoQueue.TryMatch(mode, teamSize, out var waiting);
        if (match != null) await OfferAsync(mode, teamSize, match.Value, waiting);
    }

    private static async Task OfferAsync(int mode, int teamSize, (List<long> Blue, List<long> Red) match, IReadOnlyList<KoliseoQueue.Unit> waiting)
    {
        var (blue, red) = match;
        var filling = blue.Concat(red).Where(KoliseoBots.IsBot).ToArray();
        using var quiet = ConsoleLogBuffer.QuietWhile(Bots.SimulatedPlayers.OnlyBots(blue.Concat(red)));
        var players = blue.Concat(red).Select(id => SessionRegistry.FindByCharacter(id))
            .OfType<GameSession>().Where(s => s.IsInWorld).ToArray();
        if (players.Length + filling.Length != teamSize * 2)
        {
            foreach (long bot in filling) KoliseoBots.Forget(bot);
            KoliseoQueue.Restore(mode, waiting, players.Select(player => player.CharacterId).ToHashSet());
            return;
        }
        var offer = KoliseoOffers.Open(mode, teamSize, blue, red, waiting);
        foreach (long bot in filling) KoliseoOffers.Accept(offer, bot);
        var message = ArenaMessages.Offer();
        foreach (var player in players) await NotifyAsync(player, message);
        _ = ExpireAsync(offer);
    }

    /// <summary>
    /// A person who has been waiting is not left to the chance of a simulated player signing up, each of which does it
    /// now and then for a mode drawn at random: after half the owner's time the free ones of a level to meet him
    /// are called to the queue, and at the end of it the places left are taken by JondoBots of his level. As in
    /// every fight with one of those, the ladder does not move. Only with simulated players on: a server
    /// of people alone pairs people.
    /// </summary>
    private static async Task FillAsync(Mode mode)
    {
        int seconds = ServerSettings.Current.KoliseoBotSeconds;
        if (seconds <= 0 || !Bots.SimulatedPlayers.InTheWorld) return;
        static bool IsPerson(long id) => SessionRegistry.FindByCharacter(id) is { } session && !Bots.SimulatedPlayers.IsSimulated(session.AccountId);

        var patience = TimeSpan.FromSeconds(seconds);
        foreach (var (members, waited) in KoliseoQueue.WaitingWith(mode.Index, IsPerson))
            if (waited >= patience / 2 && waited < patience)
                await Bots.SimulatedPlayers.CallToKoliseoAsync(mode.Index, members[0].Profile.Level,
                    mode.TeamSize * 2 - KoliseoQueue.CountIn(mode.Index));
        await TryMatchAsync(mode.Index, mode.TeamSize);

        while (KoliseoQueue.TryFill(mode.Index, mode.TeamSize, patience, IsPerson, level => KoliseoBots.Create(level: level).Id, out var waiting) is { } match)
            await OfferAsync(mode.Index, mode.TeamSize, match, waiting);
    }

    // Retry as the rating window widens with time spent waiting.
    public static async Task TickAsync()
    {
        foreach (var mode in Modes)
        {
            if (!mode.Open || mode.Index == JondoBotMode) continue;
            await FillAsync(mode);
            if (KoliseoQueue.CountIn(mode.Index) < mode.TeamSize * 2) continue;
            int before;
            do
            {
                before = KoliseoQueue.CountIn(mode.Index);
                await TryMatchAsync(mode.Index, mode.TeamSize);
            } while (KoliseoQueue.CountIn(mode.Index) < before && KoliseoQueue.CountIn(mode.Index) >= mode.TeamSize * 2);
        }
    }

    private static async Task StartJondoBotAsync(GameSession human)
    {
        var bot = KoliseoBots.Create(against: human.CharacterId);
        var offer = KoliseoOffers.Open(JondoBotMode, 1, [human.CharacterId], [bot.Id]);
        KoliseoOffers.Accept(offer, bot.Id);
        await NotifyAsync(human, ArenaMessages.Searching);
        await NotifyAsync(human, ArenaMessages.Offer());
        _ = ExpireAsync(offer);
    }
}
