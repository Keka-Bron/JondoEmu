using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Server.Handlers;

namespace Jondo.Unity.Server.Managers;

internal static class KolossiumSouls
{
    internal const int Quest = 2514;
    internal sealed record Capture(int Stone, int Alteration, int Soul, int Marker, int[] Bosses, int Tokens, int Level);
    private sealed record Catalog(Capture[] Captures);
    private static readonly Lazy<Capture[]> Rows = new(() =>
        JsonSerializer.Deserialize<Catalog>(File.ReadAllText(Paths.ContentFile("quests/kolossium_souls.json")),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!.Captures);
    internal static IReadOnlyList<Capture> All => Rows.Value;

    internal static Capture? Match(IEnumerable<Capture> rows, Func<int, bool> active, IReadOnlyDictionary<int,int> beaten)
        => rows.FirstOrDefault(x => active(x.Alteration) && x.Bosses.Any(id => beaten.GetValueOrDefault(id) > 0));

    internal static async Task WonAsync(GameSession session, IReadOnlyDictionary<int,int> beaten)
    {
        if (session.State.Quests is not { } log || !log.Active(Quest) || !log.ObjectiveDone(19272)) return;
        var target = Match(All, id => Alterations.Has(session.CharacterId, id), beaten);
        if (target == null || Equipment.HowMany(session, target.Soul) != 0 ||
            Equipment.HowMany(session, target.Marker) != 0) return;
        if (!await Equipment.GiveAsync(session, target.Soul, 1)) return;
        if (!await Equipment.GiveAsync(session, target.Marker, 1))
        {
            await Equipment.TakeAsync(session, target.Soul, 1);
            return;
        }
        await AlterationHandler.LoseAsync(session, target.Alteration);
    }

    internal static Capture? Carried(GameSession session) => session.State.Quests?.Active(Quest) == true
        ? All.FirstOrDefault(row => Equipment.HowMany(session, row.Soul) > 0 && Equipment.HowMany(session, row.Marker) > 0) : null;

    internal static async Task<bool> TradeAsync(GameSession session)
    {
        if (Carried(session) is not { } target || !await Equipment.TakeAsync(session, target.Soul, 1)) return false;
        if (await Equipment.GiveAsync(session, 31434, target.Tokens)) return true;
        await Equipment.GiveAsync(session, target.Soul, 1);
        return false;
    }

    internal static async Task AbandonAsync(GameSession session)
    {
        if (session.State.Quests?.Active(Quest) != true || Carried(session) != null) return;
        var selected = All.FirstOrDefault(row => Alterations.Has(session.CharacterId, row.Alteration));
        if (selected != null && !await AlterationHandler.LoseAsync(session, selected.Alteration)) return;
        await Quests.AbandonAttemptAsync(session, Quest);
    }
}
