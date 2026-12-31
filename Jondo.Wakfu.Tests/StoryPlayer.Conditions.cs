using System.Text.RegularExpressions;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>Finds out what a condition is missing and sees to it.</summary>
internal sealed partial class StoryPlayer
{
    private const int MostTries = 20_000;

    /// <summary>One question of a condition, as it is asked.</summary>
    private sealed record Asked(string Name, double First, string Text, IReadOnlyList<CriterionValue> Given)
    {
        public string Key => $"{Name}({string.Join(',', Given.Select(each => each.Text ?? each.Number.ToString(System.Globalization.CultureInfo.InvariantCulture)))})";
        public int Number => (int)First;
    }

    /// <summary>Changes as few things as it can so that a condition holds.</summary>
    /// <param name="starting">Whether it is before the quest, when anything may have been done already.</param>
    /// <param name="to">Who is talked to.</param>
    private async Task<bool> ArrangeAsync(string when, bool starting, int depth, Npc? to = null)
    {
        if (depth > 3)
            return false;
        if (Solve(when, starting, to) is not { } changes)
            return false;
        foreach (var (what, value) in changes)
            if (!await MakeAsync(what, value, starting, depth))
                return false;
        return to is null ? Holds(when) : Holds(when, to);
    }

    private List<(Asked What, double Value)>? Solve(string when, bool starting, Npc? to)
    {
        PlayerQuestions now = Quests.QuestionsOf(_me)!;
        Dictionary<string, (Asked What, double Value)> seen = [];
        Dictionary<string, double> changed = [];
        bool Try(bool inspectAll = false)
        {
            return Criterion.Holds(when, (name, given) =>
            {
                var asked = new Asked(name, given.Count > 0 ? given[0].Number : 0, given.Select(each => each.Text).FirstOrDefault(each => each is not null) ?? "", given);
                if (!seen.TryGetValue(asked.Key, out var known))
                    seen[asked.Key] = known = (asked, Answer(now, to, name, given));
                return changed.TryGetValue(asked.Key, out double other) ? other : known.Value;
            }, inspectAll);
        }

        if (Try(inspectAll: true))
            return [];
        if (Parts(when) is { Count: > 1 } parts)
        {
            List<(Asked What, double Value)> all = [];
            foreach (string part in parts)
                if (Solve(part, starting, to) is not { } own)
                    return null;
                else
                    all.AddRange(own.Where(each => all.All(other => other.What.Key != each.What.Key)));
            return all;
        }

        double[] numbers = [.. Regex.Matches(when, @"(?<![\w(,])\d+").Select(match => double.Parse(match.Value)).Distinct().Take(10)];
        List<(string Key, double Value)> options = [];
        foreach (var (key, (what, value)) in seen)
            foreach (double other in OptionsOf(what, value, numbers, starting).Distinct().Where(other => other != value))
                options.Add((key, other));
        int tries = 0;
        for (int size = 1; size <= Math.Min(6, options.Count); size++)
            if (Choose(0, size))
                return [.. changed.Select(each => (seen[each.Key].What, each.Value))];
        return null;

        bool Choose(int from, int left)
        {
            if (left == 0)
                return ++tries < MostTries && Try();
            for (int at = from; at <= options.Count - left && tries < MostTries; at++)
            {
                if (!changed.TryAdd(options[at].Key, options[at].Value))
                    continue;
                if (Choose(at + 1, left - 1))
                    return true;
                changed.Remove(options[at].Key);
            }

            return false;
        }
    }

    /// <summary>The conditions that a condition has one beside the other, all of which have to hold.</summary>
    private static List<string> Parts(string when)
    {
        when = when.Trim();
        while (when.StartsWith('(') && Closes(when) == when.Length - 1)
            when = when[1..^1].Trim();
        List<string> parts = [];
        int depth = 0, from = 0;
        foreach (Match word in Regex.Matches(when, @"[()]|\b(and|or|if|then|else)\b|&&|\|\||;", RegexOptions.IgnoreCase))
        {
            depth += word.Value switch { "(" => 1, ")" => -1, _ => 0 };
            if (depth != 0 || word.Value is "(" or ")")
                continue;
            if (word.Value.ToLowerInvariant() is not ("and" or "&&"))
                return [when];
            parts.Add(when[from..word.Index]);
            from = word.Index + word.Length;
        }

        parts.Add(when[from..]);
        return parts;

        static int Closes(string text)
        {
            int depth = 0;
            for (int at = 0; at < text.Length; at++)
                if ((depth += text[at] switch { '(' => 1, ')' => -1, _ => 0 }) == 0)
                    return at;
            return -1;
        }
    }

    /// <summary>What a question might be answered besides what it is now; nothing for what nobody can change.</summary>
    private IEnumerable<double> OptionsOf(Asked what, double value, double[] numbers, bool starting)
    {
        bool own = what.Name is "isachievementobjectivecomplete" ? _quest.Goals.Any(goal => goal.Id == what.Number) : what.Number == _quest.Id;
        IEnumerable<double> around = numbers.SelectMany(number => new[] { number, number + 1, number - 1 }).Append(0).Where(number => number >= 0).Order();
        return what.Name switch
        {
            "isachievementcomplete" or "isachievementrunning" or "isachievementactive" => own ? [] : [value == 0 ? 1 : 0],
            "isachievementobjectivecomplete" => own ? value == 0 && !starting ? [1] : [] : [value == 0 ? 1 : 0],
            "isbreed" or "isbreedid" or "hasemote" or "hasequipmentid" or "isday" => [value == 0 ? 1 : 0],
            "getnationid" => numbers.Where(number => number is >= 0 and <= 100),
            "getreallevel" or "getlevel" => around.Where(number => number is > 0 and <= Experience.MaxLevel && number >= _quest.Level),
            "getachievementvariable" or "getitemquantity" or "getkamascount" => around,
            "getbellaphonelineagelevel" when starting => [1, 2],
            "getpvpstate" => [0, 1, 2],
            _ => [],
        };
    }

    private async Task<bool> MakeAsync(Asked what, double value, bool starting, int depth)
    {
        int number = what.Number;
        void Note(string text)
        {
            if (!starting)
                _notes.Add(text);
        }

        switch (what.Name)
        {
            case "isachievementcomplete":
                if (value != 0)
                    Finish(number);
                else if (_book.Quests.Quests.GetValueOrDefault(number) is { } undone)
                    Log.Forget(undone);
                Note($"quest {number} was taken for {(value != 0 ? "done" : "not done")}");
                break;
            case "isachievementrunning" or "isachievementactive":
                if (_book.Quests.Quests.GetValueOrDefault(number) is not { } other)
                    return false;
                Log.Forget(other);
                if (value != 0)
                    Log.Started[number] = 1;
                _arranged.Add(number);
                Note($"quest {number} was taken for {(value != 0 ? "running" : "not running")}");
                break;
            case "isachievementobjectivecomplete" when _quest.Goals.FirstOrDefault(goal => goal.Id == number) is { } mine:
                return await ReachAsync(mine, depth + 1);
            case "isachievementobjectivecomplete":
                if (value == 0)
                    Log.Goals.Remove(number);
                else
                {
                    if (_book.Quests.OfGoal.GetValueOrDefault(number) is { } owner)
                    {
                        Log.Started.TryAdd(owner.Id, 1);
                        TakeForDone(owner, number);
                    }
                    Log.Goals.Add(number);
                }

                Note($"goal {number} of another quest was taken for {(value != 0 ? "done" : "not done")}");
                break;
            case "getachievementvariable" when starting:
                Quests.Note(_me, what.Text, (long)value);
                break;
            case "getachievementvariable":
                bool Noted() => Log.Variables.GetValueOrDefault(what.Text) == (long)value;
                if (value != 0 && StoryBook.Digs.TryGetValue(what.Text, out var dig))
                    return await HarvestAsync(dig.World, dig.Collect, Noted);
                foreach (Route route in _book.Routes.Where(route => route.Leaf.Notes.Any(note => note.Value == (long)value && string.Equals(note.Key, what.Text, StringComparison.OrdinalIgnoreCase)))
                             .OrderByDescending(route => Holds(route.When)).Take(4).ToList())
                    if (await SetOffAsync(route, false, depth + 1, Noted))
                        return true;
                if (_book.Quests.Content.Counters.Keys.Any(name => string.Equals(name, what.Text, StringComparison.OrdinalIgnoreCase)))
                {
                    Quests.Note(_me, what.Text, (long)value); // it counts what the goal before it has already taken for done
                    return true;
                }

                Try($"nothing makes {what.Text} {value}");
                return false;
            case "getnationid":
                _me.Character = _me.Character! with { Nation = (int)value };
                _server.Store.Save(_me.Character);
                Note($"of nation {value}");
                break;
            case "getreallevel" or "getlevel":
                _me.Character = _me.Character! with { Experience = Experience.Of((int)value) };
                _server.Store.Save(_me.Character);
                Note($"of level {value}");
                break;
            case "isbreed" or "isbreedid":
                int breed = what.Given.Select(each => each.Text is { } name ? Array.FindIndex(BreedNames, each => each == name) + 1 : (int)each.Number).FirstOrDefault();
                if (value == 0)
                    breed = breed == 8 ? 9 : 8;
                if (breed is < 1 or > 20)
                    return false;
                _me.Character = _me.Character! with { Breed = breed };
                _server.Store.Save(_me.Character);
                Note($"of breed {breed}");
                break;
            case "getitemquantity":
                if (_me.Belongings!.Count(number) is var had && had > value)
                    await Quests.HandOverAsync(_me, new Dictionary<int, int> { [number] = had - (int)value });
                else
                    await ObtainAsync(number, (int)value, depth + 1);
                break;
            case "getbellaphonelineagelevel":
                for (int step = 0; step < value; step++)
                    Log.Started[5815 + (number - 1) * 3 + step] = Log.Finished[5815 + (number - 1) * 3 + step] = 1;
                break;
            case "hasequipmentid" when value != 0:
                await ObtainAsync(number, 1, depth + 1);
                if (_me.Belongings!.Bags.SelectMany(bag => _me.Belongings.In(bag.Uid)).FirstOrDefault(each => each.Kind == number) is not { } piece)
                    return false;
                Jondo.Wakfu.Server.Builds.Build wears = _me.Builds!.Current;
                _me.Builds.Save(wears with { Worn = new Dictionary<int, long>(wears.Worn) { [(int)new Jondo.Wakfu.Server.Data.ItemBook(_book.Client).Types[_book.Items[number].Type].Positions.First()] = piece.Uid } });
                Note($"wears {number}");
                break;
            case "getkamascount":
                await CommandAsync($".kamas {(long)value - _server.Store.Storage.Items.Kamas(_me.Account!.Id)}");
                break;
            case "hasemote" when value != 0:
                await Quests.LearnEmoteAsync(_me, number);
                Note($"emote {number} was learnt");
                break;
            case "isday":
                DateTimeOffset now = _server.Clock.GetUtcNow();
                _server.Clock.Ahead += TimeSpan.FromHours((value != 0 ? 12 : 23) - now.Hour);
                break;
            case "getpvpstate":
                _me.Pact = (Jondo.Wakfu.Protocol.Messages.Pact)(byte)value;
                Note($"with pact {value}");
                break;
            default:
                return false;
        }

        _server.Store.Storage.Quests.Save(_me.Character!.Id, Log);
        return true;
    }

    /// <summary>A goal of another quest was done, and so were those of the same one that it waits for: or their part of the story would come again.</summary>
    private void TakeForDone(Quest owner, int goal)
    {
        if (owner.Goals.FirstOrDefault(each => each.Id == goal) is not { } what || !Log.Goals.Add(goal) || what.Before.Contains(" or ", StringComparison.OrdinalIgnoreCase) || what.Before.Contains("||"))
            return;
        foreach (Match before in Regex.Matches(what.Before, @"(?<!not\s*|!\s*)IsAchievementObjectiveComplete\((\d+)\)", RegexOptions.IgnoreCase))
            TakeForDone(owner, int.Parse(before.Groups[1].Value));
    }

    /// <summary>The other quests that were given to it so as to go on.</summary>
    private readonly HashSet<int> _arranged = [];

    private long Now => _server.Clock.GetUtcNow().ToUnixTimeMilliseconds();

    /// <summary>A quest was done some time ago, and so were those it comes after.</summary>
    private void Finish(int quest)
    {
        if (Log.Finished.ContainsKey(quest) || quest == _quest.Id)
            return;
        (Log.Started[quest], Log.Finished[quest]) = (Now, Now);  // those of each day would be new again if it was long ago
        if (_book.Quests.Quests.GetValueOrDefault(quest) is not { } what)
            return;
        Log.Goals.UnionWith(what.Goals.Select(goal => goal.Id));
        if (!what.When.Contains(" or ", StringComparison.OrdinalIgnoreCase) && !what.When.Contains("||"))
            foreach (Match before in Regex.Matches(what.When, @"(?<!not\s*|!\s*)IsAchievementComplete\((\d+)\)", RegexOptions.IgnoreCase))
                Finish(int.Parse(before.Groups[1].Value));
    }

    private static readonly string[] BreedNames =
        ["feca", "osamodas", "enutrof", "sram", "xelor", "ecaflip", "eniripsa", "iop", "cra", "sadida", "sacrier", "pandawa", "roublard", "zobal", "ouginak", "steamer", "soul", "eliotrope", "huppermage", "bellaphone"];
}
