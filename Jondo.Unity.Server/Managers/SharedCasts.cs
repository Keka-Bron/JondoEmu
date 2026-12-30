using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Managers;

/// <summary>
/// The casts of a spell that a whole side shares in a round, whoever casts it: maxGlobalCastPerTurn and
/// maxGlobalCastPerTarget of the client, in content/fights/shared_casts.json. Unlike the limits of each fighter, they do
/// not start again with every turn.
/// </summary>
internal sealed class SharedCasts
{
    public const string AuthoredFile = "fights/shared_casts.json";

    private static readonly ConditionalWeakTable<FightInstance, SharedCasts> Ledgers = new();
    private static readonly Lazy<IReadOnlyDictionary<int, (int Total, int Target)>> Spells =
        new(() => Read(Protocol.Game.Wire.GameCodec.JondoVersion));

    private readonly Dictionary<(int Team, int Spell, long Target), int> _counts = new();
    private int _round = -1;

    internal static (int Total, int Target) Limits(int spell) => Spells.Value.GetValueOrDefault(spell);

    /// <summary>The count of a fight, or null for a spell that nobody shares.</summary>
    internal static SharedCasts? For(FightInstance fight, int spell) =>
        Limits(spell).Total > 0 ? Ledgers.GetValue(fight, _ => new SharedCasts()) : null;

    internal bool Allowed(int round, int team, int spell, long target)
    {
        var limit = Limits(spell);
        return _round != round || limit.Total == 0 ||
            (_counts.GetValueOrDefault((team, spell, 0)) < limit.Total &&
             (target == 0 || limit.Target == 0 || _counts.GetValueOrDefault((team, spell, target)) < limit.Target));
    }

    internal void Record(int round, int team, int spell, long target)
    {
        if (_round != round)
        {
            _counts.Clear();
            _round = round;
        }
        var key = (team, spell, 0L);
        _counts[key] = _counts.GetValueOrDefault(key) + 1;
        if (target != 0 && Limits(spell).Target > 0)
            _counts[(team, spell, target)] = _counts.GetValueOrDefault((team, spell, target)) + 1;
    }

    /// <summary>The spells a side has no cast left of in this round.</summary>
    internal static IReadOnlyList<int> SpentBy(FightInstance fight, int team)
        => Ledgers.TryGetValue(fight, out var ledger) && ledger._round == fight.RoundNumber
            ? ledger._counts.Where(c => c.Key.Team == team && c.Key.Target == 0 && c.Value >= Limits(c.Key.Spell).Total)
                            .Select(c => c.Key.Spell).ToList()
            : [];

    /// <summary>The spells that a version of the game limits.</summary>
    internal static IReadOnlyDictionary<int, (int Total, int Target)> Read(string version)
    {
        var spells = new Dictionary<int, (int, int)>();
        try
        {
            using var file = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile(AuthoredFile)));
            foreach (var row in file.RootElement.GetProperty("spells").EnumerateArray())
            {
                if (row.TryGetProperty("from", out var from) && Version.TryParse(version, out var now)
                    && now < Version.Parse(from.GetString()!)) continue;
                spells[row.GetProperty("spell").GetInt32()] = (row.GetProperty("perRound").GetInt32(),
                    row.TryGetProperty("perTarget", out var each) ? each.GetInt32() : 0);
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or KeyNotFoundException or FormatException)
        {
            Program.LogDebug($"[Fight] {AuthoredFile}: {ex.Message}");
        }
        return spells;
    }
}
