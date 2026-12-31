using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Bots;
using Jondo.Wakfu.Server.Characters;

namespace Jondo.Wakfu.Server.Nations;

public sealed partial class NationHandler
{
    /// <summary>Whether the simulated players may stand, vote and govern; null until somebody says.</summary>
    internal Func<bool>? BotsGovern { get; set; }

    private bool IsSimulated(long character) => characters.Find(character) is { AccountId: >= SimulatedAccounts.First };

    /// <summary>
    /// Ours: who wins an election. The simulated ones only fill a post that nobody wants: any person who stands goes before them, whatever the
    /// votes, and whoever governs already is not put out by them.
    /// </summary>
    internal Standing? WinnerOf(IReadOnlyList<Standing> candidates, InOffice? old) =>
        candidates.FirstOrDefault(each => !IsSimulated(each.CharacterId))
        ?? (BotsGovern?.Invoke() == false || (old is not null && !IsSimulated(old.CharacterId)) ? null : candidates.FirstOrDefault());

    /// <summary>A simulated governor goes as soon as they are not to govern, and its ministers with it.</summary>
    private async Task VacateAsync(int nation)
    {
        if (BotsGovern?.Invoke() != false || store.Governor(nation) is not { } governor || !IsSimulated(governor.CharacterId))
            return;
        await EndGovernmentAsync(nation, governor.CharacterId, "the simulated players may not");
    }

    /// <summary>A nation is left with nobody that governs it, nor ministers, until the next election.</summary>
    private async Task EndGovernmentAsync(int nation, long governor, string why)
    {
        long[] all = [governor, .. store.Ministers(nation).Values];
        store.Dissolve(nation);
        store.Govern(nation, null);
        log($"character {governor} does not govern nation {nation} any more: {why}");
        await TellNationsAsync();
        await TellAsync(nation, language => GovernmentOf(nation, language));
        foreach (long who in all)
            await RankedAsync(who);
    }

    /// <summary>What somebody says to its nation. The words of the simulated ones are ours, so each reads them in its own language.</summary>
    private string SaidBy(long character, string said, string language) =>
        said.Length > 0 && characters.Find(character) is { AccountId: >= SimulatedAccounts.First and var account } ? Platform(CitizenProfile.For(account), language) : said;

    // One autonomous decision at a time. No client command may opt into this path.
    private readonly SemaphoreSlim _council = new(1, 1);

    internal static string Platform(CitizenProfile profile, string language) => profile.Job switch
    {
        Vocation.Grower => Texts.In(language, "Lasting harvests, living forests and seeds in store.", "Cosechas duraderas, bosques vivos y reservas de semillas.",
            "Des récoltes durables, des forêts vivantes et des réserves de semences.", "Colheitas duradouras, florestas vivas e reservas de sementes.",
            "Долгие урожаи, живые леса и запас семян."),
        Vocation.Ranger => Texts.In(language, "Defend our borders and protect the species in danger.", "Defender nuestras fronteras y proteger las especies amenazadas.",
            "Défendre nos frontières et protéger les espèces menacées.", "Defender nossas fronteiras e proteger as espécies ameaçadas.",
            "Защищать наши границы и беречь исчезающие виды."),
        Vocation.Trader or Vocation.Artisan => Texts.In(language, "Open markets and trade alliances.", "Mercados abiertos y alianzas comerciales.",
            "Des marchés ouverts et des alliances commerciales.", "Mercados abertos e alianças comerciais.",
            "Открытые рынки и торговые союзы."),
        Vocation.Poacher => Texts.In(language, "Fewer limits on what may be gathered. To each their chance!", "Menos restricciones a la recolección. ¡Que cada cual pruebe suerte!",
            "Moins de restrictions sur la récolte. À chacun sa chance !", "Menos restrições à coleta. Cada um com a sua sorte!",
            "Меньше ограничений на сбор. Пусть каждый попытает удачу!"),
        _ => Texts.In(language, "Safe roads between the nations and an active diplomacy.", "Caminos seguros entre las naciones y una diplomacia activa.",
            "Des routes sûres entre les nations et une diplomatie active.", "Caminhos seguros entre as nações e uma diplomacia ativa.",
            "Безопасные дороги между нациями и деятельная дипломатия.")
    };

    // Service, local conditions and public opinion matter more than ballot order.
    internal static int Appeal(CitizenProfile voter, long account, long candidate, int merit,
        bool incumbent, NationSurvey poll, int satisfaction, long election)
    {
        int affinity = new Random(unchecked((int)(account * 7919 + candidate * 104729 + election))).Next(24);
        int score = affinity + Math.Clamp(merit / 100, 0, 20);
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
        if (BotsGovern?.Invoke() == false || client is not { IsSimulated: true, InWorld: true, Changes: false, Account: { Id: var account },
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
            // Between people they have no say, and nobody has to beat them.
            if ((governor is not null && !IsSimulated(governor.CharacterId)) || candidates.Any(c => !IsSimulated(c.CharacterId))) return;
            if (score >= ToStand && items.Kamas(account) >= Fee && !store.Suspended(nation, who.Id, election)
                && candidates.All(c => c.CharacterId != who.Id))
            {
                await CommandAsync(client, new NationCommand(NationCommand.Stand, nation, who.Id, Text: Platform(profile, client.Language)), autonomous: true);
                return;
            }

            // Ours: people have most of the two days to stand before the three local delegates vote.
            if (clock.GetUtcNow() < election + TimeSpan.FromHours(28 + profile.Shift) || candidates.Count == 0) return;
            var poll = store.Survey(nation);
            int satisfaction = SatisfactionOf(nation);
            var choice = candidates.Select(c => characters.Find(c.CharacterId))
                .OfType<WakfuCharacter>().Where(c => c.Nation == nation)
                .MaxBy(c => Appeal(profile, account, c.Id, ScoreOf(c),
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
            await GovernAsync(client, (id, current) => store.Govern(id, current with { Speech = Platform(profile, client.Language) }));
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
                store.Governor(partner) is { } ally && IsSimulated(ally.CharacterId) &&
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
