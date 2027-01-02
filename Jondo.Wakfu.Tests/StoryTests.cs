using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.World;
using Xunit;

namespace Jondo.Wakfu.Tests;

/// <summary>The stories we ship: each in a file of its own, over what was worked out for all the quests.</summary>
public sealed class StoryTests
{
    private static string Shipped => new WakfuSettings().ContentFolder;

    [Fact]
    public void The_temple_requires_the_key_and_both_totem_fights_before_the_last_rescue()
    {
        NpcContent people = NpcContent.Load(Shipped);
        var door = Assert.Single(people.Touches, t => t.World == 718 && t.Element == 20662);
        Assert.True(door.Deed.ShareHandIn);
        Assert.Equal(1, door.Deed.Takes[17855]);
        Assert.Equal(2L, door.Deed.Notes["BworkPrison"]);
        var rooms = MonsterArea.Load(Shipped).Where(a => a.World == 718).ToArray();
        Assert.Equal([2798, 2799], Assert.Single(rooms, a => a.X == -154).Monsters);
        Assert.Equal([2809], Assert.Single(rooms, a => a.When.Contains("BworkTotems\") == 1")).Monsters);
        Assert.Equal([2809, 2810, 2809], Assert.Single(rooms, a => a.When.Contains("BworkTotems\") == 2")).Monsters);
        foreach (var (reply, gate, gem) in new[] { (5701, "BworkPrison", 17858), (5702, "BworkTotems", 17857) })
        {
            var deed = people.Deeds[reply];
            Assert.Contains(gate + "\") == 3", deed.When);
            Assert.True(deed.OnlyMissing);
            Assert.Equal(1, deed.Gives[gem]);
        }
    }

    [Fact]
    public void The_Bwork_glyphs_leave_the_inscribed_route_clear_and_punish_a_wrong_step()
    {
        NpcContent people = NpcContent.Load(Shipped);
        Snare glyphs = Assert.Single(people.Snares, s => s.World == 718 && s.Zone == 20619);
        Assert.True(glyphs.AlongPath);
        Assert.Equal(2809, glyphs.Deed.Fight);
        Assert.Equal([2810], glyphs.Deed.With);
        foreach (var (reply, gem) in new[] { (5704, 17860), (5703, 17859) })
        {
            Assert.True(people.Deeds[reply].OnlyMissing);
            Assert.Equal(1, people.Deeds[reply].Gives[gem]);
        }
        if (MapTests.Client is not { } client)
            return;
        var elements = new WorldElements(client);
        Assert.True(glyphs.Covers(new Place(718, 6, 17, 0), elements));
        Assert.False(glyphs.Covers(new Place(718, 6, 17, 1), elements));
        (int X, int Y)[] route = [(5,16),(6,16),(7,16),(7,15),(8,14),(8,13),(9,12),(10,11),
            (11,11),(12,12),(13,13),(13,14),(12,14),(11,15),(11,16),(11,17),(12,18),
            (13,18),(14,19),(15,18),(15,17),(15,16),(15,15),(15,14),(15,13),(15,12)];
        foreach (var (x, y) in route)
            Assert.False(glyphs.Covers(new Place(718, x, y, 0), elements));
    }

    [Fact]
    public void A_story_says_who_is_there_and_goes_before_the_rest()
    {
        string folder = Directory.CreateTempSubdirectory("stories").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(folder, "stories"));
            File.WriteAllText(Path.Combine(folder, "quests.json"), """{"goals":{"1":{"reach":5},"2":{"talk":[7]}},"starts":{"10":100},"ends":{}}""");
            File.WriteAllText(Path.Combine(folder, "quest_npcs.json"), """{"npcs":[{"name":"b","kind":7,"world":3,"x":4,"y":4,"altitude":0,"direction":3,"dialog":0}],"replies":{},"endings":[]}""");
            File.WriteAllText(Path.Combine(folder, "stories", "first.json"), """
                {"npcs":[{"name":"a","kind":7,"world":3,"x":1,"y":1,"altitude":0,"direction":3,"dialog":5}],"deeds":{"20":{"when":"IsAchievementRunning(100)","takes":{"30":2},"fight":8,"with":[9,9]}},
                 "touches":[{"element":55,"when":"","deed":{"quests":[101]}}],"goals":{"1":{"kill":[8]}},"areas":[{"name":"den","world":3,"x":0,"y":0,"radius":5,"groups":1,"monsters":[8]}]}
                """);
            NpcContent people = NpcContent.Load(folder);
            Assert.Equal("a", Assert.Single(people.Npcs).Name);
            Assert.Equal([9, 9], people.Deeds[20].With);
            Assert.Contains(101, people.Quests);
            QuestContent quests = QuestContent.Load(folder);
            Assert.Equal((0, 8), (quests.Goals[1].Reach, quests.Goals[1].Kill[0]));
            Assert.Equal((7, 100), (quests.Goals[2].Talk[0], quests.Starts[10]));
            Assert.Equal("den", Assert.Single(MonsterArea.Load(folder)).Name);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>Everybody stands on ground of the client, and whatever is named is one of its own.</summary>
    /// <summary>A reply that ends a goal is said to nobody when no conversation comes to it: whoever has that goal can never finish its quest.</summary>
    [Fact]
    public void Somebody_says_what_each_reply_that_ends_a_goal_answers()
    {
        if (StoryBook.Shipped is not { } book)
            return;
        // Kwismas, the farms' event and the summer one, which nobody gives yet, and the journal of Zulnara, which has no name and gives nothing.
        int[] notYet = [836, 856, 2913, 5460];
        QuestContent content = book.Quests.Content;
        HashSet<int> said = [.. book.People.Npcs.SelectMany(book.OpeningsOf).Select(each => each.Dialog).Concat(book.Routes.Select(route => route.Leaf.Dialog).Where(dialog => dialog != 0)).Distinct().SelectMany(book.From)];
        bool IsSaid(int reply) => book.Holders[reply].Any(said.Contains);
        bool IsDoneOtherwise(int goal) => book.ToGoal[goal].Any() || book.ByScript[goal].Any() || content.Goals.GetValueOrDefault(goal) is { } how && (how.Talk.Count + how.Use.Count + how.Kill.Count + how.Make.Count + how.Reach > 0 || how.World != 0 || how.Quest != 0);
        string[] lost = [.. content.Ends.GroupBy(each => each.Value, each => each.Key).Where(goal => book.Quests.OfGoal.TryGetValue(goal.Key, out Quest? quest) && !notYet.Contains(quest.Id) && !goal.Any(IsSaid) && !IsDoneOtherwise(goal.Key))
            .Select(goal => $"goal {goal.Key} of quest {book.Quests.OfGoal[goal.Key].Id}: reply {string.Join(',', goal)}")];
        Assert.True(lost.Length == 0, string.Join(Environment.NewLine, lost));
    }

    /// <summary>The first file that says it wins, whatever the others say, so two that disagree hide a mistake: a talk that goes astray, or a quest nobody can finish.
    /// What follows a reply holds in every state; what depends on something is told by a deed with its condition, and no reply is in two files then either.</summary>
    [Fact]
    public void No_two_files_say_different_things_of_the_same_reply()
    {
        string[] Disagreeing(string what, IEnumerable<(string File, IReadOnlyDictionary<int, int>? Says)> files) =>
            [.. files.SelectMany(each => (each.Says ?? new Dictionary<int, int>()).Select(pair => (each.File, Reply: pair.Key, To: pair.Value))).GroupBy(each => each.Reply).Where(all => all.Select(each => each.To).Distinct().Count() > 1)
                .Select(all => $"{what} of reply {all.Key}: {string.Join(", ", all.Select(each => $"{each.To} in {Path.GetFileName(each.File)}"))}")];

        QuestContent QuestsOf(string file) => System.Text.Json.JsonSerializer.Deserialize<QuestContent>(File.ReadAllText(file), System.Text.Json.JsonSerializerOptions.Web)!;
        string[] wrong =
        [
            .. Disagreeing("next words", NpcContent.Files(Shipped).Select(file => (file, (IReadOnlyDictionary<int, int>?)NpcContent.Read(file).Replies))),
            .. Disagreeing("goal", NpcContent.Stories(Shipped).Select(file => (file, (IReadOnlyDictionary<int, int>?)QuestsOf(file).Ends))),
            .. Disagreeing("quest", NpcContent.Stories(Shipped).Select(file => (file, (IReadOnlyDictionary<int, int>?)QuestsOf(file).Starts))),
        ];
        Assert.True(wrong.Length == 0, string.Join(Environment.NewLine, wrong));
    }

    /// <summary>Conversations that went to the words of somebody else, or on after a refusal.</summary>
    [Theory]
    [InlineData(5252, 0)] // "No, sorry, other things to do" to the Wa Wabbit
    [InlineData(6348, 2647)] // the loot of the Skrammerzell House, not the purses of Trickree Street
    [InlineData(6349, 2648)]
    [InlineData(10201, 4059)] // Bay Toven speaks of Morfor, not the fisherman
    [InlineData(10204, 4061)]
    [InlineData(10808, 4413)] // Katrina gets her souls and does not speak of a chef in Sufokia
    [InlineData(10863, 4448)] // Billon Stroud, and then Synosore
    [InlineData(10928, 4449)]
    [InlineData(12694, 5407)] // Badd'Luk hears that Vaal'Enthia has been beaten
    [InlineData(14422, 6534)] // Laura goes on about the Ebony Dofus instead of beginning again
    [InlineData(5990, 2476)] // Donalangelo has met the Astrub Knight
    [InlineData(6115, 2538)] // "You need me, don't you?" - "Exactly"
    [InlineData(8651, 3472)] // Jacky talks to his ball or to me
    [InlineData(9853, 3897)] // Ullu gets the last artifact
    [InlineData(10147, 4030)] // three virtues of an Ouginak, the only ones that are
    [InlineData(10148, 4033)]
    [InlineData(11559, 4673)] // the blacksmith of Sufokia, not the Pandawa of the burnt forest
    [InlineData(12103, 5017)] // fate, skill, luck, will and legacy
    [InlineData(12107, 5021)]
    [InlineData(14006, 6262)] // Jenry goes over the tomb, not over the gifts of Kwismas
    [InlineData(14785, 6828)]
    [InlineData(7940, 0)] // without the kamas there is no licence, and no talk of contracts
    [InlineData(8161, 3301)] // "I still have questions": the list again, not the answer to the next one
    [InlineData(9973, 3960)] // Kali says why she waited, and only then sends for the basalt
    [InlineData(9974, 3957)]
    [InlineData(11315, 4584)] // the treasures: with the book or without it, with the leader handed over or not
    [InlineData(11318, 4589)]
    [InlineData(11396, 4616)] // what a Governor does, asked in Bonta, is not the greeting of Brakmar
    [InlineData(11728, 4791)] // each of the five answers to Pandora has hers
    [InlineData(13144, 5729)] // Cyross about the Foggernauts, not Frida Mofette
    [InlineData(13452, 5858)] // the great king of the Lenalds warns whoever has just landed
    [InlineData(14164, 6336)] // the Bworkettes are impressed; Milo has nothing to say there
    public void A_reply_is_answered_by_who_hears_it(int reply, int next) => Assert.Equal(next, NpcContent.Load(Shipped).Replies[reply]);

    /// <summary>What is promised in a talk changes hands with it.</summary>
    [Theory]
    [InlineData(14260, 32350, 1)] // Zulnara lends her journal
    [InlineData(10157, 8224, -1)] // the Ouginak guard smells a Chafer Bone
    [InlineData(5490, 17690, -3)] // the wool for the boots of Katrina Slevastan
    [InlineData(11311, 26583, -1)]
    public void A_reply_gives_or_takes_what_it_says(int reply, int item, int quantity)
    {
        Deed deed = NpcContent.Load(Shipped).Deeds[reply];
        Assert.Equal(quantity, deed.Gives.GetValueOrDefault(item) - deed.Takes.GetValueOrDefault(item));
    }

    /// <summary>Which goals a reply waits for.</summary>
    private static HashSet<int> WaitsFor(string criterion) =>
        [.. System.Text.RegularExpressions.Regex.Matches(criterion, @"(?:!|not)\s*IsAchievementObjectiveComplete\((\d+)\)").Select(match => int.Parse(match.Groups[1].Value))];

    /// <summary>The client offers a reply while the goal it ends is still open, so one that waits for another goal ends that of another talk.</summary>
    [Fact]
    public void A_reply_ends_the_goal_it_waits_for()
    {
        if (MapTests.Client is not { } client)
            return;
        // the resources of Charles-Henri are the third of three goals there, and the zeppelin is asked about whatever the Lenalds are doing;
        // the black egg is given whether or not Milo has been told of the battery, and its page waits for the right goal
        int[] either = [9094, 13472, 14844];
        IReadOnlyDictionary<int, int> ends = QuestContent.Load(Shipped).Ends;
        string[] wrong = [.. Dialog.All(client).Values.SelectMany(dialog => dialog.Replies).Where(reply => !either.Contains(reply.Id) && ends.GetValueOrDefault(reply.Id) != 0)
            .Where(reply => WaitsFor(reply.Criterion) is { Count: > 0 } open && !open.Contains(ends[reply.Id])).Select(reply => $"reply {reply.Id} ends {ends[reply.Id]} and waits for {string.Join(',', WaitsFor(reply.Criterion))}").Distinct()];
        Assert.True(wrong.Length == 0, string.Join(Environment.NewLine, wrong));
    }

    /// <summary>A page chooses its replies when it opens. The one after the reply that ends a goal is already open by then; one further on that only offers what waits for that goal would offer nothing.</summary>
    [Fact]
    public void No_talk_runs_out_of_words_because_it_has_ended_its_goal()
    {
        if (MapTests.Client is not { } client)
            return;
        NpcContent people = NpcContent.Load(Shipped);
        IReadOnlyDictionary<int, Dialog> dialogs = Dialog.All(client);
        List<string> stuck = [];
        foreach ((int first, int goal) in QuestContent.Load(Shipped).Ends.Where(each => each.Value != 0))
        {
            HashSet<int> seen = [people.Replies.GetValueOrDefault(first)];
            var pages = new Queue<int>(seen.Where(dialogs.ContainsKey).SelectMany(page => dialogs[page].Replies).Select(reply => people.Replies.GetValueOrDefault(reply.Id)));
            while (pages.TryDequeue(out int page))
            {
                if (!seen.Add(page) || !dialogs.TryGetValue(page, out Dialog? dialog))
                    continue;
                if (dialog.Replies.Count > 0 && dialog.Replies.All(reply => WaitsFor(reply.Criterion).Contains(goal)))
                    stuck.Add($"reply {first} ends goal {goal}, and page {page} waits for it");
                foreach (DialogReply reply in dialog.Replies)
                    pages.Enqueue(people.Replies.GetValueOrDefault(reply.Id));
            }
        }

        Assert.True(stuck.Count == 0, string.Join(Environment.NewLine, stuck));
    }

    [Fact]
    public void Everything_the_stories_name_is_in_the_client()
    {
        if (MapTests.Client is not { } client)
            return;
        var maps = new WorldMaps(client);
        var elements = new WorldElements(client);
        IReadOnlyDictionary<int, Quest> quests = Quest.All(client);
        HashSet<int> goals = [.. quests.Values.SelectMany(quest => quest.Goals).Select(goal => goal.Id)], monsters = [.. Monster.All(client).Keys], items = [.. new ItemBook(client).Items.Keys];
        IReadOnlyDictionary<int, Dialog> dialogs = Dialog.All(client);
        HashSet<int> replies = [.. dialogs.Values.SelectMany(dialog => dialog.Replies).Select(reply => reply.Id)];
        // The stands of the jellies in the Gelax Show, where nobody walks: the client's own scene lights each of them there (scenario 1575).
        // And the little stage of Gnat in Astrub, which is where the client's own goal (5894) looks for him.
        HashSet<(long, int, int, int)> stands = [(554, -7, 4, 1), (554, -5, 4, 1), (554, -3, 4, 1), (527, 5, -12, 2)];
        List<string> wrong = [];
        foreach (string file in NpcContent.Stories(Shipped))
        {
            string story = Path.GetFileNameWithoutExtension(file);
            void Check(bool right, string what)
            {
                if (!right) wrong.Add($"{story}: {what}");
            }

            NpcContent people = NpcContent.Read(file);
            foreach (Npc npc in people.Npcs ?? [])
            {
                Check(maps.CanStand(new Place(npc.World, npc.X, npc.Y, npc.Altitude)) || stands.Contains((npc.World, npc.X, npc.Y, npc.Altitude)) || npc.Dialogs.Append(npc.Dialog).Any(dialog => dialogs.GetValueOrDefault(dialog)?.Replies.Any(reply => reply.Criterion.Contains($"GetX(\"target\") == {npc.X} ")) == true), $"{npc.Name} has no ground at {npc.World} {npc.X} {npc.Y} {npc.Altitude}");
                Check(monsters.Contains(npc.Kind), $"{npc.Name} is of no kind");
                foreach (int dialog in npc.Dialogs.Concat(npc.Actions.Values).Concat(npc.Says.Select(each => each.Dialog)).Append(npc.Dialog).Where(dialog => dialog != 0))
                    Check(dialogs.ContainsKey(dialog), $"{npc.Name} says {dialog}");
            }

            foreach (var (reply, next) in people.Replies ?? new Dictionary<int, int>())
                Check(replies.Contains(reply) && (next == 0 || dialogs.ContainsKey(next)), $"reply {reply} to {next}");
            foreach (int reply in people.Deeds.Keys)
                Check(replies.Contains(reply), $"reply {reply} does something");
            foreach (Deed deed in people.Deeds.Values.Concat(people.Welcomes.Select(each => each.Deed)).Concat(people.Snares.Select(each => each.Deed)).Concat(people.Touches.Select(each => each.Deed)).Concat(people.Uses.Select(each => each.Deed)).Concat((people.Npcs ?? []).SelectMany(npc => npc.Acts.Values)).SelectMany(deed => deed.All))
            {
                Check(deed.Goals.All(goals.Contains) && deed.Quests.All(quests.ContainsKey), $"goals {string.Join(',', deed.Goals)} quests {string.Join(',', deed.Quests)}");
                Check(deed.Dialog == 0 || dialogs.ContainsKey(deed.Dialog), $"dialog {deed.Dialog}");
                Check(deed.OneOf == 0 || quests.Values.Any(quest => quest.Category == deed.OneOf), $"one of {deed.OneOf}");
                if (deed.Puzzle is { } puzzle)
                {
                    long where = (people.Npcs ?? []).Where(npc => npc.Acts.Values.SelectMany(act => act.All).Contains(deed)).Select(npc => npc.World)
                        .Concat(people.Snares.Where(snare => snare.Deed.All.Contains(deed)).Select(snare => snare.World))
                        .Concat(people.Touches.Where(t => t.Deed.All.Contains(deed) && elements.Of(t.World).ContainsKey(t.Element)).Select(t => t.World))
                        .Concat(people.Welcomes.Where(welcome => welcome.Deed.All.Contains(deed)).Select(welcome => welcome.World)).First();
                    Check(puzzle.Crates.Concat(puzzle.Targets).Concat(puzzle.Fetch).Append(puzzle.Start).All(cell => maps.CanStand(new Place(where, cell[0], cell[1], (short)cell[2]))) && puzzle.Crates.Count >= puzzle.Targets.Count
                        && monsters.Contains(puzzle.Crate), $"the crates of {where}");
                }

                Check((deed.Fight == 0 || monsters.Contains(deed.Fight)) && deed.With.All(monsters.Contains), $"fight {deed.Fight}");
                Check(deed.Takes.Keys.Concat(deed.Gives.Keys).All(items.Contains), $"items {string.Join(',', deed.Takes.Keys.Concat(deed.Gives.Keys))}");
                Check(deed.Travel is not [var world, var x, var y, var altitude] || maps.CanStand(new Place(world, x, y, (short)altitude)), $"travel {string.Join(',', deed.Travel)}");
            }

            foreach (ItemTouch use in people.Uses)
                Check(items.Contains(use.Item) && use.When.Length > 0, $"using {use.Item}");
            foreach (Find find in people.Finds)
                Check(find.Monsters.All(monsters.Contains) && items.Contains(find.Item) && find.Percent is > 0 and <= 100 && find.When.Length > 0, $"find {find.Item}");
            foreach (Snare snare in people.Snares)
                if (snare.Zone != 0)
                    Check(elements.Of(snare.World).GetValueOrDefault(snare.Zone) is { Kind: ElementKind.ZoneTrigger or ElementKind.Trigger, Cells.Count: > 0 }, $"missing trigger zone {snare.Zone}");
                else
                    Check(maps.Nearest(snare.World, snare.X, snare.Y, Math.Max(2, snare.Reach)) is not null, $"nobody walks to {snare.World} {snare.X} {snare.Y}");
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }
}
