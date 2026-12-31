using System.Collections.Concurrent;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Social;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Bots;

/// <summary>A request for a total number of simulated party members, at a public dungeon door.</summary>
internal sealed record Expedition(WakfuConnection Leader, long Character, Place Start, int Level, int Wanted, long Until)
{
    public volatile bool Cancelled;

    public bool Waiting(PartyHandler parties) => !Cancelled && Environment.TickCount64 < Until
        && Leader is { InWorld: true, Character: { } who } && who.Id == Character && who.Place.IsWith(Start)
        && BotGround.Far(who.Place, Start) <= 6 && parties.Leads(Leader) && parties.Seats(Leader) > 0
        && parties.With(Leader).Count(member => member.IsSimulated) < Wanted;
}

internal sealed partial class SimulatedPlayers
{
    private readonly ConcurrentDictionary<WakfuConnection, Expedition> _queue = new();

    internal async Task<bool> RecruitAsync(WakfuConnection client, string text)
    {
        if (!text.StartsWith(".bots", StringComparison.OrdinalIgnoreCase) || text.Length > 5 && text[5] != ' ')
            return false;
        string argument = text[5..].Trim();
        int count = 5;
        string Say(string en, string es, string fr, string pt, string ru) => Texts.In(client.Language, en, es, fr, pt, ru);
        string reply;
        if (argument.Equals("cancel", StringComparison.OrdinalIgnoreCase))
        {
            if (_queue.TryRemove(client, out var previous))
                previous.Cancelled = true;
            reply = Say("Recruitment cancelled.", "Reclutamiento cancelado.", "Recherche annulée.", "Recrutamento cancelado.",
            "Набор отменен.");
        }
        else if (!settings.Rules().SimulatedPlayers || Ground is null)
            reply = Say("Simulated players are disabled.", "Los bots están desactivados.", "Les bots sont désactivés.", "Os bots estão desativados.",
            "Боты отключены.");
        else if (argument.Length != 0 && (!int.TryParse(argument, out count) || count is < 1 or > 5))
            reply = ".bots [1-5] | .bots cancel";
        else if (!client.InWorld || client.Character is not { Place: { Copy: 0 } here } who || client.IsSimulated
            || !Parties.Leads(client) || Parties.Seats(client) == 0 || fights.IsFighting(client) || fights.IsDead(client))
            reply = Say("Recruit outside the dungeon as the leader of a party with free seats.", "Recluta fuera de la mazmorra como líder de un grupo con plazas libres.",
                "Pour recruter, dirige un groupe avec des places libres et reste hors du donjon.", "Recrute fora do calabouço como líder de um grupo com vagas.",
            "Набирать можно вне подземелья, если вы лидер отряда и в нем есть свободные места.");
        else if (!Travels.Doors(here.World).Any(pair => Math.Abs(pair.Door.X - here.X) <= 6 && Math.Abs(pair.Door.Y - here.Y) <= 6
            && population.Monsters?.Dungeons?.Of(pair.Exit.World) is not null))
            reply = Say("Stand near a dungeon entrance.", "Acércate a la entrada de una mazmorra.",
                "Approche-toi de l'entrée du donjon.", "Aproxime-se da entrada de um calabouço.",
            "Встаньте у входа в подземелье.");
        else if (_queue.ContainsKey(client))
            reply = Say("Already queued. Use .bots cancel to stop.", "Ya estás en la cola. Usa .bots cancel para salir.",
                "Recherche en cours. Tape .bots cancel pour annuler.", "Já está na fila. Use .bots cancel para sair.",
            "Вы уже в очереди. Чтобы выйти, напишите .bots cancel.");
        else
        {
            int level = Math.Min(WakfuRules.MostLevel, (Experience.LevelAt(who.Experience) + 4) / 5 * 5);
            _queue[client] = new Expedition(client, who.Id, here, level, count, Environment.TickCount64 + 90_000);
            reply = Say("Recruiting for 90 seconds. Wait here before entering.", "Reclutando durante 90 segundos. Espera aquí antes de entrar.",
                "Recherche lancée pour 90 secondes. Attends les renforts ici avant d'entrer.", "Recrutando por 90 segundos. Aguarde aqui antes de entrar.",
            "Идет набор: 90 секунд. Подождите здесь, прежде чем входить.");
        }
        await StaffCommands.SayAsync(client, reply);
        return true;
    }

    /// <summary>At most one new login per population tick. Each level bracket reuses its own volunteers.</summary>
    private bool TryRecruit(int most, CancellationToken stop)
    {
        foreach (var trip in _queue.Values.OrderBy(each => each.Until))
        {
            if (!trip.Waiting(Parties))
            {
                _queue.TryRemove(new KeyValuePair<WakfuConnection, Expedition>(trip.Leader, trip));
                continue;
            }
            if (_here.Values.Any(each => each.Player.Joining(trip)))
                continue;
            if (_here.Count >= most || _crowd is not null && _here.Keys.Count(key => key < WorldCrowd.First) >= WorldCrowd.Regular)
            {
                _here.Where(each => each.Key < WorldCrowd.First && !each.Value.Player.Reserved)
                    .OrderBy(each => each.Value.Player.Adventurer).FirstOrDefault().Value.Player?.LeaveSoon();
                return true;
            }
            int slot = Enumerable.Range(1000 + trip.Level * 10, 10).FirstOrDefault(number => !_here.ContainsKey(number));
            if (slot == 0)
                continue;
            var player = new SimulatedPlayer(this, SimulatedAccounts.First + slot, trip);
            _here[slot] = (player, Task.Run(() => player.RunAsync(stop), CancellationToken.None));
            return true;
        }
        return false;
    }
}

internal sealed partial class SimulatedPlayer
{
    private volatile bool _joined;
    private long _lostAt, _doorAt;
    private int _joinedFight = -1;

    public bool Joining(Expedition trip) => ReferenceEquals(expedition, trip) && !_joined;

    private async Task<TimeSpan?> FollowAsync(BotGround ground, Expedition trip)
    {
        _joined = true;
        var leader = trip.Leader;
        if (leader.Character is not { } who || who.Id != trip.Character || !all.Parties.With(_me).Contains(leader) || !all.Parties.Leads(leader))
            return null;

        var wait = TimeSpan.FromMilliseconds(650);
        Place here = _me.Character!.Place;
        if (!here.IsWith(who.Place))
        {
            if (_lostAt == 0)
                _lostAt = In(TimeSpan.FromSeconds(45));
            if (IsTime(_lostAt))
                return null;
            if (leader.InWorld && leader.Run is { } run && run.Dungeon.World == who.Place.World && IsTime(_doorAt))
            {
                _doorAt = In(TimeSpan.FromSeconds(3));
                return await ThroughAsync(ground, here, who.Place.World, run.Level, run.Competitive) ?? wait;
            }
            return wait;
        }
        _lostAt = 0;
        if (all.Fights.Of(leader) is { IsPlacing: true, Against: { After: null } } fight && _joinedFight != fight.Id
            && Population.InSight(here, fight.Middle))
        {
            _joinedFight = fight.Id;
            await SayAsync("FightAttackRequest", new WireWriter().Long(who.Id).Int(who.Place.X).Int(who.Place.Y).Short(who.Place.Altitude));
            return wait;
        }
        if (BotGround.Far(here, who.Place) > 4 && ground.Towards(here, who.Place, 2) is { } path)
            return await WalkAsync(path) + wait;
        return wait;
    }

    private async Task<TimeSpan?> ThroughAsync(BotGround ground, Place here, long world, int stasis = 0, bool competitive = false)
    {
        var (door, exit) = all.Travels.Doors(here.World).Where(pair => pair.Exit.World == world)
            .MinBy(pair => Math.Max(Math.Abs(pair.Door.X - here.X), Math.Abs(pair.Door.Y - here.Y)));
        if (door is null)
            return null;
        Place at = here with { X = door.X, Y = door.Y };
        if (BotGround.Far(here, at) > 5)
            return await ApproachAsync(ground, here, at, 4);
        await SayAsync("TeleporterUseRequest", new WireWriter().Long(door.Id).Int(exit.Id).Bool(competitive).Int(stasis));
        return TimeSpan.FromSeconds(2);
    }
}
