using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>The challenges there are, and the states by which each one watches a fight.</summary>
internal sealed class FightChallenges(IReadOnlyList<FightChallenge> all, IReadOnlyDictionary<int, MonsterChallenges> ofMonsters, FightSpells spells)
{
    /// <summary>How many there are in a fight whose monsters say nothing. The client does not know, it only shows those it is told: players of the game count two.</summary>
    internal const int Usually = 2;

    public static FightChallenges From(string clientFolder, FightSpells spells) =>
        new(FightChallenge.All(clientFolder), MonsterChallenges.All(clientFolder), spells);

    public FightSpell StateOf(FightChallenge challenge) => spells.Being(challenge.State, 1);

    /// <param name="monsters">The kinds of monster of the fight.</param>
    /// <param name="fits">How many of the players a condition holds for: each of them makes it more likely (fuS.b of the client).</param>
    /// <param name="below">What draws a number from zero to below another one.</param>
    public IReadOnlyList<FightChallenge> Draw(IReadOnlyCollection<int> monsters, Func<FightChallenge, int> fits, Func<int, int> below)
    {
        List<FightChallenge> drawn = [];
        MonsterChallenges[] special = [.. monsters.Distinct().Select(ofMonsters.GetValueOrDefault).OfType<MonsterChallenges>()];
        foreach (MonsterChallenges one in special)
            for (int more = one.Own; more > 0; more--)
                One(all.Where(each => one.From.Contains(each.Id)));
        for (int more = special.Length > 0 ? special.Max(one => one.Common) : Usually; more > 0; more--)
            One(all.Where(each => each.IsCommon));
        return drawn;

        void One(IEnumerable<FightChallenge> from)
        {
            List<(FightChallenge It, int Weight)> able = [.. from.Where(each => !drawn.Contains(each) && !each.NotAgainst.Any(monsters.Contains)
                    && !drawn.Exists(other => other.NotWith.Contains(each.Id) || each.NotWith.Contains(other.Id)))
                .Select(each => (each, each.Weight * fits(each))).Where(each => each.Item2 > 0)];
            if (able.Count == 0)
                return;
            int at = below(able.Sum(each => each.Weight));
            drawn.Add(able.First(each => (at -= each.Weight) < 0).It);
        }
    }
}

/// <summary>The extra objectives of a fight against monsters: "if you meet these extra objectives, you'll earn an experience and loot bonus".</summary>
public sealed partial class Fight
{
    /// <summary>A monster that wants none of them in its fight.</summary>
    private const int NoChallenges = 99;

    private sealed class Running(FightChallenge what, int wisdom, int prospecting)
    {
        public FightChallenge What { get; } = what;
        public int Wisdom { get; } = wisdom;
        public int Prospecting { get; } = prospecting;
        public FightChallengeStage Stage { get; set; } = FightChallengeStage.Running;
    }

    internal FightChallenges? Challenges { get; init; }

    private readonly List<Running> _challenges = [];

    /// <summary>What the challenges that have been met add to the wisdom and to the prospecting of the winners.</summary>
    internal (int Wisdom, int Prospecting) Met
    {
        get
        {
            List<Running> met = _challenges.FindAll(each => each.Stage == FightChallengeStage.Met);
            return (met.Sum(each => each.Wisdom), met.Sum(each => each.Prospecting));
        }
    }

    internal IReadOnlyList<(int Id, FightChallengeStage Stage)> ChallengesNow => [.. _challenges.Select(each => (each.What.Id, each.Stage))];

    /// <summary>
    /// They are drawn when everybody is in place. The kinds of fight the client marks for them (gaA of fgP) are those against monsters, in
    /// the open world and in dungeons alike; there are none in the lessons, the games, the rifts, nor between players.
    /// </summary>
    private void OfferChallenges()
    {
        if (Challenges is not { } book || Kind != FightKind.Monsters || IsGame || NextWave is not null || Against is { } group && group.Ordeal != default
            || _fighters.Exists(each => each.Has(NoChallenges)))
            return;
        Fighter[] players = [.. _fighters.Where(each => each.Team == 0 && each.Present && each.Summoner is null && each.Who.Kind == ActorKind.Player)];
        if (players.Length == 0)
            return;
        bool Holds(string when, Fighter caster, Fighter target, FightSpell by) =>
            when.Length == 0 || Criterion.Holds(when, new FightQuestions(this, caster, target, target.Cell, by, 1).Answer);
        IReadOnlyList<FightChallenge> drawn = book.Draw([.. _fighters.Where(each => each.Team == 1).Select(each => each.Who.Breed)], challenge =>
        {
            FightSpell by = book.StateOf(challenge);
            return players.Sum(caster => players.Count(target => Holds(challenge.When, caster, target, by)));
        }, Next);
        if (drawn.Count == 0)
            return;
        foreach (FightChallenge challenge in drawn)
        {
            FightSpell by = book.StateOf(challenge);
            List<FightChallengeReward> gives = [.. challenge.Rewards.Where(each => Holds(each.When, players[0], players[0], by))];
            _challenges.Add(new Running(challenge, gives.Sum(each => each.Wisdom), gives.Sum(each => each.Prospecting)));
        }

        TellChallenges();
        // Everybody bears its state: some of what it waits for happens to the players, and some to the monsters.
        foreach (Running one in _challenges.ToList())
            foreach (Fighter fighter in _fighters.Where(each => each.Present).ToList())
                new SpellRun(this, book.StateOf(one.What)).Stand(fighter);
    }

    private void TellChallenges(WakfuConnection? only = null)
    {
        if (_challenges.Count == 0)
            return;
        Tell(new FightChallengesOffered([.. _challenges.Select(each => (each.What.Id, each.Prospecting, each.Wisdom))]), only: only);
        if (only is not null)
            foreach (Running each in _challenges.Where(each => each.Stage != FightChallengeStage.Running))
                Tell(new FightChallengeNow(each.What.Id, each.Stage), only: only);
    }

    /// <summary>Hears of each effect once it has been carried out on somebody, and how much it came to: those that nobody is told of too.</summary>
    internal Action<SpellEffect, Fighter, int>? CarriedOut { get; init; }

    /// <summary>
    /// An effect is carried out: there are some that only say that a challenge is met, or that it is not. A challenge that has none for one of the two has -1 there,
    /// and so have for a row those effects that are in no table, such as what a collision takes: they say nothing.
    /// </summary>
    internal void Hears(SpellEffect effect)
    {
        if (effect.Id <= 0)
            return;
        foreach (Running each in _challenges)
            if (each.What.Failed == effect.Id)
                Settle(each, FightChallengeStage.Failed);
            else if (each.What.Met == effect.Id)
                Settle(each, FightChallengeStage.Met);
    }

    private void Settle(Running challenge, FightChallengeStage stage)
    {
        if (challenge.Stage != FightChallengeStage.Running)
            return;
        challenge.Stage = stage;
        Tell(new FightChallengeNow(challenge.What.Id, stage));
    }

    /// <summary>Those still open when the fight is won are met, but for those that ask for something to be done.</summary>
    private void SettleChallenges(bool won)
    {
        foreach (Running each in _challenges)
            Settle(each, won && each.What.Met <= 0 ? FightChallengeStage.Met : FightChallengeStage.Failed);
    }
}
