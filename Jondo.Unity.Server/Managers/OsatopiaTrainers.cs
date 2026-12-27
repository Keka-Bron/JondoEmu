using System.Text.Json;

namespace Jondo.Unity.Server.Managers;

internal static class OsatopiaTrainers
{
    internal sealed record Rank(int Min, int Grade);
    internal sealed record Skill(int Spell, int Breed, bool Initial, Rank[] Ranks)
    {
        internal int At(int level) => Ranks.LastOrDefault(r=>r.Min<=level)?.Grade ?? 0;
    }

    private static readonly Dictionary<int,Skill> Skills = new();

    internal static void Load(JsonElement root,int season)
    {
        if (!root.TryGetProperty("trainers",out var rows)) return;
        var levels = root.GetProperty("levels").EnumerateArray().ToLookup(x=>x.GetProperty("spellId").GetInt32());
        foreach (var row in rows.EnumerateArray())
        {
            int spell=row.GetProperty("id").GetInt32(), breed=row.GetProperty("breedId").GetInt32();
            var ranks=levels[spell].Select(x=>new Rank(x.GetProperty("minPlayerLevel").GetInt32(),
                x.GetProperty("grade").GetInt32())).OrderBy(x=>x.Min).ThenBy(x=>x.Grade).ToArray();
            if (ranks.Length==0 || breed<1 || breed>20 || row.GetProperty("isHidden").GetBoolean())
                throw new JsonException("Invalid trainer spell");
            Skills.Add(spell,new(spell,breed,row.GetProperty("isInitialSpell").GetBoolean(),ranks));
        }
        var groups=Skills.Values.GroupBy(x=>x.Breed);
        if (Skills.Count!=(season==7?77:105) || groups.Count()!=(season==7?18:19) ||
            groups.Any(g=>g.Count(x=>x.Initial)!=1))
            throw new JsonException("Incomplete trainer catalogue");
    }

    internal static bool Known(int spell) => Skills.ContainsKey(spell);
    internal static int Grade(int breed,int level,int spell) =>
        Skills.TryGetValue(spell,out var skill) && skill.Breed==breed && !skill.Initial ? skill.At(level) : 0;

    internal static IEnumerable<(int Spell,int Grade)> Bar(int breed,int level) =>
        Skills.Values.Where(x=>x.Breed==breed && !x.Initial && x.At(level)>0)
            .Select(x=>(x.Spell,x.At(level)));

    internal static int Passive(int breed,IEnumerable<(int Spell,int Grade)> bar) =>
        bar.Any(x=>Known(x.Spell)) ? Skills.Values.FirstOrDefault(x=>x.Breed==breed && x.Initial)?.Spell ?? 0 : 0;
}
