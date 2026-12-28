using System.Collections.Concurrent;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The cities of the 2.x world: the side a character has sworn to, its alignment value and order, its honour, and
/// the aggressions between Bonta and Brakmar. The sides and the honour go by the rules of the other clients
/// (<see cref="AlignmentBook"/>, <see cref="Honour"/>); this only says them in the 2.x protocol.
/// </summary>
internal static class Dofus2Alignment
{
    private const string Tag = "alignment";

    /// <summary>What the 2.x characters have sworn, and their honour.</summary>
    internal static readonly AlignmentBook Oaths = new(() => Dofus2Ledger.ConnectionString);

    /// <summary>The sides of the client's AlignmentSides.d2o.</summary>
    public const int Neutral = 0, Bonta = 1, Brakmar = 2, Mercenary = 3;

    // Lines of the client's InfoMessages.d2o, type 0. The rest of them are the ones Honour.Settle names.
    private const int GradeUp = 82, GradeDown = 83;

    /// <summary>What attacking somebody without a city, or with the player versus player mode off, costs.</summary>
    private const int NeutralAttackDishonour = 1;

    private static readonly ConcurrentDictionary<(long Winner, long Loser), DateTime> Beaten = new();

    /// <summary>For the tests: who beat whom lately, and when.</summary>
    internal static ConcurrentDictionary<(long Winner, long Loser), DateTime> BeatenLately => Beaten;

    // ----- what the client is told ----------------------------------------------------------------------------

    public static int SideOf(Dofus2Player player) => Oaths.CriterionSide(player.Character.Id);

    /// <summary>The alignment value, 0 to 100, that the finished quests of the city give.</summary>
    public static int ValueOf(Dofus2Player player) =>
        SideOf(player) is var side && side == Neutral ? 0 : Dofus2AlignQuests.ValueOf(side, Dofus2Quests.FinishedOf(player));

    /// <summary>
    /// The rank in the order. This client has the quests of the first three of each; the last two are the later
    /// catalogue's, which only a quest finished by hand reaches.
    /// </summary>
    internal static uint RankOf(Dofus2Player player)
    {
        if (SideOf(player) is var side && side == Neutral) return 0;
        var finished = Dofus2Quests.FinishedOf(player).ToList();
        return (uint)Math.Max(Dofus2AlignQuests.RankOf(side, finished), Alignments.Index().Rank(side, finished));
    }

    /// <summary>What everybody sees of it. The client takes the actor's id from the power to get the level.</summary>
    public static ActorAlignmentInformations Of(Dofus2Player player) => Fill(new ActorAlignmentInformations(), player);

    /// <summary>What the character itself sees: its honour and its player versus player mode too.</summary>
    public static ActorExtendedAlignmentInformations ExtendedOf(Dofus2Player player)
    {
        var alignment = Oaths.Of(player.Character.Id);
        int grade = Math.Max(1, alignment.HonourGrade);
        var infos = Fill(new ActorExtendedAlignmentInformations(), player);
        infos.Honor = (uint)(alignment.Sworn ? alignment.Honour : 0);
        infos.HonorGradeFloor = (uint)Honour.FloorOf(grade);
        infos.HonorNextGradeFloor = (uint)Honour.CeilingOf(grade);
        infos.PvpEnabled = alignment.PvpOn;
        return infos;
    }

    private static T Fill<T>(T infos, Dofus2Player player) where T : ActorAlignmentInformations
    {
        var alignment = Oaths.Of(player.Character.Id);
        infos.AlignmentSide = SideOf(player);
        infos.AlignmentValue = (uint)ValueOf(player);
        infos.AlignmentGrade = (uint)alignment.ShownGrade;
        infos.Dishonor = (uint)alignment.Dishonour;
        infos.CharacterPower = (uint)(player.Level + player.ActorId);
        return infos;
    }

    public static AlignmentRankUpdateMessage Rank(Dofus2Player player, bool verbose = false) =>
        new() { AlignmentRank = RankOf(player), Verbose = verbose };

    /// <summary>The sheet, the order and the wings again, for the player and for those on its map.</summary>
    public static async Task RefreshAsync(Dofus2Player player)
    {
        await player.Connection.SendAsync(
            Dofus2World.StatsOf(player, player.Life, player.ActionPoints, player.MovementPoints), Rank(player));
        await Dofus2World.ShowAgainAsync(player);
        await Dofus2Wearing.CheckAsync(player);
    }

    // ----- joining and leaving a city -------------------------------------------------------------------------

    /// <summary>Whether it may join a city, or leave its own: neutral ones at any time, the others after the lock.</summary>
    public static bool MayChange(Dofus2Player player) =>
        Alignments.MayChange(Oaths.Of(player.Character.Id), DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

    public static bool IsClean(Dofus2Player player) => Oaths.Of(player.Character.Id).Dishonour == 0;

    /// <summary>Which of the ten fees becoming neutral costs, from what the character did for its city.</summary>
    public static int LeaveStep(Dofus2Player player) => Alignments.LeaveStep(ValueOf(player));

    /// <summary>Joins a city, or none; its rank, honour and PvP mode start again.</summary>
    public static async Task SwearAsync(Dofus2Player player, int side)
    {
        if (side is not (Neutral or Bonta or Brakmar) || side == SideOf(player)) return;
        Oaths.Set(player.Character.Id, side + Alignments.Neutral, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        Dofus2Log.Info(Tag, $"character {player.Character.Id} is now of side {side}");
        await RefreshAsync(player);
    }

    /// <summary>
    /// The button of the alignment tab. A fight goes on with what everybody had when it started, and nobody hides
    /// its wings while it has dishonour (the client's own notice says so).
    /// </summary>
    public static async Task SetPvpAsync(Dofus2Player player, bool on)
    {
        if (player.Fight is not null || SideOf(player) == Neutral) return;
        if (!on && !IsClean(player))
        {
            await player.Connection.SendAsync(new TextInformationMessage
                { MsgType = 1, MsgId = DishonourForbids, Parameters = [] });
            return;
        }
        Oaths.SetPvp(player.Character.Id, on);
        await RefreshAsync(player);
    }

    // ----- aggressions ----------------------------------------------------------------------------------------

    /// <summary>One of the two of an aggression, as the client's menu weighs it.</summary>
    public readonly record struct Party(int Side, int Level, int Dishonour);

    /// <summary>
    /// The client's own rule for offering "Assault" (PlayerMenuMaker.allowAgression): never one's own city, a
    /// neutral only against the dishonoured, nobody of level 100 or less against one more than fifty levels above,
    /// and on a map that does not allow aggressions only against the dishonoured.
    /// </summary>
    public static bool MayAttack(Party attacker, Party target, bool mapAllows)
    {
        if (attacker.Side == target.Side && attacker.Side != Mercenary) return false;
        if (attacker.Side == Neutral && target.Dishonour == 0) return false;
        if (attacker.Level <= 100 && attacker.Level + 50 < target.Level) return false;
        return mapAllows || target.Dishonour > 0;
    }

    private static Party PartyOf(Dofus2Player player) => new(SideOf(player), player.Level, Oaths.Of(player.Character.Id).Dishonour);

    /// <summary>
    /// One character assaults another: there is no answer to wait for. It puts the attacker's player versus player
    /// mode on, and is worth a point of dishonour when the target has no city or has its own mode off.
    /// </summary>
    public static async Task AttackAsync(Dofus2Player source, Dofus2Player target)
    {
        if (!MayAttack(PartyOf(source), PartyOf(target), Dofus2Maps.AllowsAggression(source.MapId))) return;
        bool fair = Oaths.Of(target.Character.Id).PvpOn || PartyOf(target).Dishonour > 0;
        if (SideOf(source) != Neutral)
        {
            Oaths.SetPvp(source.Character.Id, true);
            if (!fair)
            {
                Oaths.AddHonour(source.Character.Id, 0, NeutralAttackDishonour);
                await source.Connection.SendAsync(Line(Honour.DishonourGained, NeutralAttackDishonour));
            }
        }
        // The client takes both names from the actors of the map, so this goes before the fight takes them off it.
        await Dofus2World.BroadcastAsync(source.MapId,
            new GameRolePlayAggressionMessage { AttackerId = (uint)source.ActorId, DefenderId = (uint)target.ActorId });
        await Dofus2Fight.StartAggressionAsync(source, target);
    }

    /// <summary>What an aggression left one of its fighters: the honour it won or lost, and the grade it had.</summary>
    public sealed record Outcome(Honour.Change Change, int GradeBefore);

    /// <summary>
    /// The honour of a finished aggression, between fighters of the two cities with their mode on, worked out and
    /// kept. Nobody else wins or loses any.
    /// </summary>
    public static Dictionary<long, Outcome> Settle(IEnumerable<Dofus2Player> winners, IEnumerable<Dofus2Player> losers, bool attackersWon)
    {
        static List<(int Side, Honour.Fighter Fighter)> Sworn(IEnumerable<Dofus2Player> players) => players
            .Select(p => (Player: p, Alignment: Oaths.Of(p.Character.Id)))
            .Where(p => p.Alignment.PvpOn)
            .Select(p => (SideOf(p.Player), new Honour.Fighter(p.Player.Character.Id, p.Player.Level, p.Alignment.Side,
                p.Alignment.Honour, p.Alignment.Dishonour))).ToList();

        var won = Sworn(winners);
        var lost = Sworn(losers).Where(l => won.All(w => w.Side != l.Side)).Select(l => l.Fighter).ToList();
        var now = DateTime.UtcNow;
        var changes = Honour.Settle(won.Select(w => w.Fighter).ToList(), lost, attackersWon,
            (winner, loser) => Beaten.TryGetValue((winner, loser), out var when) && now - when < Honour.Lately);
        foreach (var (pair, when) in Beaten)
            if (now - when >= Honour.Lately) Beaten.TryRemove(new KeyValuePair<(long, long), DateTime>(pair, when));
        foreach (var (_, winner) in won)
            foreach (var loser in lost) Beaten[(winner.Id, loser.Id)] = now;

        var outcomes = new Dictionary<long, Outcome>();
        foreach (var change in changes)
        {
            outcomes[change.Id] = new Outcome(change, Oaths.Of(change.Id).HonourGrade);
            Oaths.AddHonour(change.Id, change.Honour, change.Dishonour);
        }
        if (changes.Count > 0)
            Dofus2Log.Info(Tag, string.Join(", ", changes.Select(c => $"{c.Id} {c.Honour:+0;-0;0} honour {c.Dishonour:+0;-0;0} dishonour")));
        return outcomes;
    }

    /// <summary>The honour line of the results window.</summary>
    public static FightResultPvpData ResultOf(Dofus2Player player, Outcome? outcome)
    {
        var alignment = Oaths.Of(player.Character.Id);
        int grade = Math.Max(1, alignment.HonourGrade);
        return new FightResultPvpData
        {
            Grade = (uint)alignment.HonourGrade, MinHonorForGrade = (uint)Honour.FloorOf(grade), MaxHonorForGrade = (uint)Honour.CeilingOf(grade),
            Honor = (uint)alignment.Honour, HonorDelta = outcome?.Change.Honour ?? 0,
            Dishonor = (uint)alignment.Dishonour, DishonorDelta = outcome?.Change.Dishonour ?? 0,
        };
    }

    /// <summary>What the chat says of it once back on the map: the honour, and the grade when it moved.</summary>
    public static IEnumerable<NetworkMessage> LinesOf(Dofus2Player player, Outcome? outcome)
    {
        if (outcome is null) yield break;
        if (outcome.Change.Message > 0) yield return Line(outcome.Change.Message, outcome.Change.Amount);
        int grade = Oaths.Of(player.Character.Id).HonourGrade;
        if (grade != outcome.GradeBefore) yield return Line(grade > outcome.GradeBefore ? GradeUp : GradeDown, grade);
    }

    /// <summary>"Your dishonour does not let you do this", among the error messages.</summary>
    private const int DishonourForbids = 83;

    private static TextInformationMessage Line(int message, int value) =>
        new() { MsgType = 0, MsgId = (uint)message, Parameters = [value.ToString()] };
}
