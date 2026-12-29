using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Nations;

/// <summary>What comes of breaking the laws of a nation.</summary>
public sealed partial class NationHandler
{
    /// <summary>How many laws the client may say at once, what all of them may cost together, and what changing them again takes from the governor.</summary>
    private const int MostLaws = 40, MostCost = 50, ToChange = 500;

    private IReadOnlyList<NationLaw> _penalties = [];

    /// <summary>The laws of a nation. The client has no place for those it may not have, and always has the locked ones.</summary>
    internal IReadOnlyCollection<long> LawsOf(int nation)
    {
        IReadOnlyList<long> chosen = store.Laws(nation) ?? _firstLaws;
        return _penalties.Count == 0 ? chosen : [.. _penalties.Where(each => each.IsFor(nation) && (each.IsLocked || chosen.Contains(each.Id))).Select(each => (long)each.Id)];
    }

    /// <summary>Whoever governs changes the laws once for nothing after each election.</summary>
    private bool IsFirstChange(int nation, InOffice governor) => store.LawsOfElection(nation) is not { } last || last != governor.Since;

    /// <summary>Whoever governs gives its nation other laws, and pays for them with what it has done for it.</summary>
    private async Task RuleAsync(WakfuConnection client, IReadOnlyCollection<long> asked)
    {
        if (client.Character is not { Nation: not 0 and var nation } character || store.Governor(nation) is not { } governor || governor.CharacterId != character.Id)
            return;
        NationLaw[] laws = [.. _penalties.Where(each => each.IsFor(nation) && (each.IsLocked || asked.Contains(each.Id)))];
        int price = IsFirstChange(nation, governor) ? 0 : ToChange;
        bool same = LawsOf(nation).ToHashSet().SetEquals(laws.Select(each => (long)each.Id));
        if (same || laws.Sum(each => each.Cost) > MostCost || ScoreOf(character) < price)
        {
            log($"character {character.Id} cannot change the laws of nation {nation}");
            if (!same && ScoreOf(character) < price)
                await StaffCommands.SayAsync(client, Texts.NoPointsForLaws(client.Language, price));
            await client.SendAsync(NationsNow);          // its window goes back to those there are
            return;
        }

        if (price > 0)
            await ScoreAsync(client, nation, -price);
        store.SetLaws(nation, [.. laws.Select(each => (long)each.Id)], governor.Since);
        log($"character {character.Id} changes the laws of nation {nation} for {price}");
        foreach (WakfuConnection other in population.Everybody())
            await Population.TellAsync([(other, NationsNow)]);
    }

    /// <summary>Somebody does in the land of a nation what its laws may forbid, whichever its own nation is.</summary>
    public async Task BreakAsync(WakfuConnection client, int nation, LawKind kind)
    {
        if (nation == 0 || client.Character is not { Nation: not 0 } character
            || _penalties.FirstOrDefault(each => each.Kind == kind) is not { } law || !LawsOf(nation).Contains(law.Id))
            return;
        int had = store.ScoresOf(character.Id).GetValueOrDefault(nation), change = law.Points + Math.Max(0, had) * law.Percent / 100;
        log($"character {character.Id} applies law {law.Id} of nation {nation}: {change}");
        await ScoreAsync(client, nation, change);
    }

    internal static LawKind? ElectionLaw(long? governor, long choice, bool standing) =>
        governor is not > 0 ? null : standing ? (choice == governor ? null : LawKind.OneParty)
            : choice == governor ? LawKind.Activism : LawKind.Opposition;

    internal async Task TradeAsync(WakfuConnection one, WakfuConnection other)
    {
        if (one.Character is not { Nation: > 0 } a || other.Character is not { Nation: > 0 } b)
            return;
        var kind = a.Nation == b.Nation ? LawKind.DomesticTrade : LawKind.ForeignTrade;
        await BreakAsync(one, a.Nation, kind);
        await BreakAsync(other, b.Nation, kind);
    }

    /// <summary>The most points with which somebody is an outlaw for a nation, by the client's table of ranks.</summary>
    private const int Outlawed = -51;

    /// <summary>Whether a nation takes somebody for an outlaw: its citizens may attack it, and it cannot open a haven bag there.</summary>
    public bool IsOutlaw(long character, int nation) => nation != 0 && store.ScoresOf(character).GetValueOrDefault(nation) <= Outlawed;

    /// <summary>What somebody has done for its own nation.</summary>
    public int ScoreOf(Characters.WakfuCharacter character) => store.ScoresOf(character.Id).GetValueOrDefault(character.Nation);
}
