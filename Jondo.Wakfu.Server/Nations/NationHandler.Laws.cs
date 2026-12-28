using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Nations;

/// <summary>What comes of breaking the laws of a nation.</summary>
public sealed partial class NationHandler
{
    private IReadOnlyList<NationLaw> _penalties = [];

    /// <summary>Somebody does in the land of a nation what its laws may forbid, whichever its own nation is.</summary>
    public async Task BreakAsync(WakfuConnection client, int nation, LawKind kind)
    {
        if (nation == 0 || client.Character is not { Nation: not 0 } character
            || _penalties.FirstOrDefault(each => each.Kind == kind) is not { } law || !(store.Laws(nation) ?? _firstLaws).Contains(law.Id))
            return;
        int had = store.ScoresOf(character.Id).GetValueOrDefault(nation), change = law.Points + Math.Max(0, had) * law.Percent / 100;
        store.AddScore(character.Id, nation, change);
        log($"character {character.Id} applies law {law.Id} of nation {nation}: {change}");
        await client.SendAsync(new CitizenScore(character.Id, store.ScoresOf(character.Id)));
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

    /// <summary>What somebody has done for its own nation.</summary>
    public int ScoreOf(Characters.WakfuCharacter character) => store.ScoresOf(character.Id).GetValueOrDefault(character.Nation);
}
