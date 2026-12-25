using System.Text.Json;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>The spell a monster comes into a fight with (content/dofus2/monster_start_spells.json).</summary>
internal static class Dofus2StartSpells
{
    private static readonly Lazy<IReadOnlyDictionary<int, (int Spell, int Grade, int[] Needs)>> All = new(Read);
    private static readonly Lazy<HashSet<int>> Spells = new(() => [.. All.Value.Values.Select(s => s.Spell)]);

    private static IReadOnlyDictionary<int, (int, int, int[])> Read()
    {
        try
        {
            using var file = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("dofus2/monster_start_spells.json")));
            return file.RootElement.GetProperty("monsters").EnumerateObject().ToDictionary(m => int.Parse(m.Name),
                m => (m.Value.GetProperty("spell").GetInt32(), m.Value.TryGetProperty("grade", out var grade) ? grade.ValueKind == JsonValueKind.String ? OwnGrade : grade.GetInt32() : 1,
                    m.Value.TryGetProperty("needs", out var needs) ? needs.EnumerateArray().Select(n => n.GetInt32()).ToArray() : []));
        }
        catch (Exception ex)
        {
            Dofus2Log.Warn("combat", $"the starting spells of the monsters could not be read: {ex.Message}");
            return new Dictionary<int, (int, int, int[])>();
        }
    }

    internal static IEnumerable<(int Monster, int Spell, int Grade)> Rows => All.Value.Select(m => (m.Key, m.Value.Spell, Math.Max(1, m.Value.Grade)));

    /// <summary>The level of the spell is the monster's own grade.</summary>
    private const int OwnGrade = 0;

    public static Dofus2SpellLevel? Of(int monster, int grade = 1) =>
        All.Value.TryGetValue(monster, out var start) ? Dofus2Spells.Level(start.Spell, start.Grade == OwnGrade ? Math.Max(1, grade) : start.Grade) : null;

    /// <summary>The monsters one of which has to be against it, or nothing would ever undo the spell; none, it always begins.</summary>
    public static int[] Needs(int monster) => All.Value.TryGetValue(monster, out var start) ? start.Needs : [];

    public static bool IsStart(int spell) => Spells.Value.Contains(spell);
}

internal sealed partial class Dofus2Fight
{
    /// <summary>The plant's spell that only eats summons (Carnívora).</summary>
    private const int Carnivorous = 1961;

    /// <summary>A monster comes in and casts its starting spell on itself: no points, no luck and no wait.</summary>
    private void Begin(Dofus2Fighter fighter, List<NetworkMessage> messages)
    {
        // A double has its summoner's kind, but not what that one began with.
        if (fighter.Double || !fighter.Alive || fighter.Kind is not { } kind || Dofus2StartSpells.Of(kind.Id, fighter.Grade) is not { } spell) return;
        if (Dofus2StartSpells.Needs(kind.Id) is { Length: > 0 } needs
            && !_fighters.Any(f => f.Alive && f.Team != fighter.Team && f.Kind is { } foe && needs.Contains(foe.Id))) return;
        Apart(() => Apply(fighter, spell, fighter.Cell, false, messages));
    }

    /// <summary>The fight begins: every monster casts its starting spell before the first turn.</summary>
    internal async Task StartSpellsAsync()
    {
        foreach (var fighter in _fighters) fighter.FirstCell = fighter.Cell;
        foreach (var fighter in _fighters.ToList())
        {
            if (Decided) return;
            var messages = new List<NetworkMessage>();
            Begin(fighter, messages);
            if (messages.Count > 0) await SequenceAsync(fighter, messages);
        }
        if (_newcomers) await SendAsync(TurnList());
        _newcomers = false;
        await SpringAsync();
    }
}
