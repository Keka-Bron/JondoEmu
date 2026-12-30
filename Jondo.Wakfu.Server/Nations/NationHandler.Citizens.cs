using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Bots;
using Jondo.Wakfu.Server.Characters;

namespace Jondo.Wakfu.Server.Nations;

public sealed partial class NationHandler
{
    // One autonomous decision at a time. No client command may opt into this path.
    private readonly SemaphoreSlim _council = new(1, 1);

    internal static string Platform(CitizenProfile profile) => profile.Job switch
    {
        Vocation.Grower => "Des récoltes durables, des forêts vivantes et des réserves de semences.",
        Vocation.Ranger => "Défendre nos frontières et protéger les espèces menacées.",
        Vocation.Trader or Vocation.Artisan => "Des marchés ouverts et des alliances commerciales.",
        Vocation.Poacher => "Moins de restrictions sur la récolte. À chacun sa chance !",
        _ => "Des routes sûres entre les nations et une diplomatie active."
    };

    // Service, local conditions and public opinion matter more than ballot order.
    internal static int Appeal(CitizenProfile voter, long account, long candidate, int merit, bool human,
        bool incumbent, NationSurvey poll, int satisfaction, long election)
    {
        int affinity = new Random(unchecked((int)(account * 7919 + candidate * 104729 + election))).Next(24);
        int score = affinity + Math.Clamp(merit / 100, 0, 20) + (human ? 10 : 0);
        if (!incumbent) return score;
        int approval = poll.Voters == 0 ? 0 : (int)(30L * (poll.Like - poll.Dislike) / poll.Voters);
        return score + approval + (satisfaction - 50) / (voter.Job is Vocation.Grower or Vocation.Ranger ? 2 : 5);
    }

    private int SatisfactionOf(int nation)
    {
        var areas = ProtectorsOf(nation).Select(HoldingOf).Where(h => h.Wishes > 0).ToArray();
        return areas.Length == 0 ? 50 : 100 * areas.Sum(h => h.Granted) / areas.Sum(h => h.Wishes);
    }

    internal async Task ParticipateAsync(WakfuConnection client)
    {
        if (client is not { IsSimulated: true, InWorld: true, Changes: false, Account: { Id: var account },
            Character: { Nation: > 0 and var nation } who } || who.AccountId != account || !CitizenProfile.Delegate(account)
            || !All.Contains(nation) || CitizenProfile.For(account).Nation != nation)
            return;

        await _council.WaitAsync();
        try
        {
            if (!client.InWorld || client.Changes || client.Character?.Id != who.Id) return;
            var profile = CitizenProfile.For(account);
            var governor = store.Governor(nation);
            if (!VotingNow(nation))
            {
                if (governor?.CharacterId == who.Id)
                    await LeadAsync(client, who, governor, profile);
                return;
            }

            var election = ElectionAt(nation);
            int score = ScoreOf(who);
            if (score < ToVote || store.BallotOf(nation, election, account).Cast != null) return;
            var candidates = store.Candidates(nation, election);
            if (score >= ToStand && items.Kamas(account) >= Fee && !store.Suspended(nation, who.Id, election)
                && candidates.All(c => c.CharacterId != who.Id))
            {
                await CommandAsync(client, new NationCommand(NationCommand.Stand, nation, who.Id, Text: Platform(profile)), autonomous: true);
                return;
            }

            // Give humans most of the registration window before the three local delegates vote.
            if (clock.GetUtcNow() < election + TimeSpan.FromHours(28 + profile.Shift) || candidates.Count == 0) return;
            var poll = store.Survey(nation);
            int satisfaction = SatisfactionOf(nation);
            var choice = candidates.Select(c => characters.Find(c.CharacterId))
                .OfType<WakfuCharacter>().Where(c => c.Nation == nation)
                .MaxBy(c => Appeal(profile, account, c.Id, ScoreOf(c), c.AccountId < SimulatedAccounts.First,
                    c.Id == governor?.CharacterId, poll, satisfaction, election.ToUnixTimeSeconds()));
            if (choice != null)
                await CommandAsync(client, new NationCommand(NationCommand.Vote, nation, who.Id, choice.Id), autonomous: true);
        }
        finally { _council.Release(); }
    }

    private async Task LeadAsync(WakfuConnection client, WakfuCharacter leader, InOffice office, CitizenProfile profile)
    {
        int nation = leader.Nation;
        bool first = office.Speech.Length == 0;
        if (first)
        {
            await GovernAsync(client, (id, current) => store.Govern(id, current with { Speech = Platform(profile) }));
            var laws = LawsOf(nation).ToHashSet();
            if (profile.Job == Vocation.Poacher) laws.Remove(7);
            else if (laws.Count < MostLaws) laws.Add(7);
            if (laws.Count < MostLaws) laws.Add(9);
            await RuleAsync(client, laws);
        }
        if (!store.Ministers(nation).ContainsKey(Minister.Deputy))
        {
            var deputy = population.Everybody().Where(c => c.IsSimulated && c.InWorld && !c.Changes &&
                c.Character is { } member && member.Id != leader.Id && member.Nation == nation &&
                CitizenProfile.Delegate(member.AccountId) && !_asked.ContainsKey(member.Id) && ScoreOf(member) >= ToVote &&
                RankOf(member) == 0 && !store.Suspended(nation, member.Id, ElectionAt(nation)))
                .MaxBy(c => ScoreOf(c.Character!));
            if (deputy?.Character is { } selected)
            {
                await NameAsync(client, new NameMinisterRequest(Minister.Deputy, selected.Name));
                if (_asked.TryGetValue(selected.Id, out var invite) && invite == (nation, Minister.Deputy))
                    await AnswerAsync(deputy, Minister.Deputy, true);
            }
        }

        // A partnership requires both governors. Ending one restores the native enemy relation.
        var partner = LinksOf(nation).FirstOrDefault(pair => pair.Value == Allies).Key;
        if (partner != 0)
        {
            if (first && profile.Job == Vocation.Ranger && profile.Caution < 35 &&
                ProtectorsOf(partner).Count() > ProtectorsOf(nation).Count())
                await LinkAsync(client, partner, Enemies);
            return;
        }
        if (store.Links(nation, wanted: true).Count != 0) return;
        var available = All.Where(other => other != nation && !store.Links(other, wanted: false).Values.Contains(Allies)
            && store.Governor(other) != null).ToArray();
        int inviter = available.FirstOrDefault(other => store.Links(other, wanted: true).GetValueOrDefault(nation) == Allies);
        if (inviter != 0 && (profile.Caution >= 25 || ProtectorsOf(nation).Count() < ProtectorsOf(inviter).Count()))
            await LinkAsync(client, inviter, Allies);
        else if (first && available.Length > 0 && profile.Caution >= 35)
            await LinkAsync(client, available.MaxBy(other => ProtectorsOf(other).Count()), Allies);
    }
}
