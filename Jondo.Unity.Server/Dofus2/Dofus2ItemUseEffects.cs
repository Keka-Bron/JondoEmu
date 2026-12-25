using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>What each effect of a used item does (Effects.d2o's numbers).</summary>
internal static class Dofus2ItemUseEffects
{
    /// <summary>This server's own: what a potion says in its name only.</summary>
    public const int ForgetSpell = -1, ForgetJob = -2, ImprovePet = -3;

    private const int Emote = 10, QuestObjective = 30, QuestStart = 34, Heal = 110, Energy = 139, GiveItem = 193, Kamas = 194,
        GiveItems = 209, Box = 222, Firework = 237, Recall = 600, LearnJob = 603, LearnSpell = 604, Experience = 605,
        SpellPoints = 613, JobExperience = 614, Document = 620, Summon = 621, Journey = 826, Fight = 905, Levels = 1049;

    public const int SoulStone = 628;

    /// <summary>The permanent characteristic scrolls: the information line each has, by effect.</summary>
    private static readonly Dictionary<int, int> ScrollLines = new()
    {
        [606] = 9, [607] = 10, [608] = 11, [609] = 12, [610] = 13, [611] = 14,
    };

    private static readonly HashSet<int> Known =
    [
        ForgetSpell, ForgetJob, ImprovePet, Emote, QuestObjective, QuestStart, Heal, Energy, GiveItem, Kamas, GiveItems, Box, Firework, Recall, LearnJob,
        LearnSpell, Experience, SpellPoints, JobExperience, Document, Summon, SoulStone, Journey, Fight, Levels, .. ScrollLines.Keys,
    ];

    public static bool Applies(int effect) => Known.Contains(effect) || Dofus2ItemUseMore.Applies(effect);

    /// <summary>Effects that make sense several times over; one of the others makes a multiple use a single one.</summary>
    public static bool Repeats(int effect) =>
        !Applies(effect) || ScrollLines.ContainsKey(effect) || effect is Heal or Energy or Kamas or Experience or SpellPoints;

    /// <summary>An effect's number: between its two dice, or the fixed one it carries.</summary>
    public static int Roll(Dofus2EffectLine line) =>
        line.Side > line.Num ? Random.Shared.Next(line.Num, line.Side + 1) : line.Num > 0 ? line.Num : line.Value;

    public static void Apply(Dofus2ItemUse.Use use, Dofus2EffectLine line)
    {
        var player = use.Player;
        // Only food and drink can be given to somebody else.
        if (use.Target != player && line.Id is not (Heal or Energy or Firework) && !Dofus2ItemUseMore.OnOthers(line.Id)) return;
        switch (line.Id)
        {
            case Heal: ApplyHeal(use, Roll(line)); break;
            case Energy: ApplyEnergy(use, Roll(line)); break;
            case Kamas:
                int kamas = Roll(line);
                player.Progress.Kamas += kamas;
                use.Gain(45, kamas);
                break;
            case Experience:
                int experience = Roll(line);
                use.Gain(8, experience);
                use.After.Add(() => Dofus2World.GainExperienceAsync(player, experience));
                break;
            case Levels: ApplyLevels(use, Roll(line)); break;
            case SpellPoints:
                int points = Roll(line);
                player.Progress.SpellsPoints += points;
                use.Gain(16, points);
                break;
            case var scroll when ScrollLines.TryGetValue(scroll, out int told): ApplyScroll(use, scroll, told, Roll(line)); break;
            case Emote: ApplyEmote(use, line.Value); break;
            case LearnSpell: ApplySpell(use, Dofus2Spells.OfLevel(line.Value)); break;
            case ForgetSpell: ApplyForget(use, line.Value); break;
            case ImprovePet:
                if (Dofus2Pets.Improve(player, line.Value, use.Messages) is not { } improved) break;
                use.Spent = use.Done = true;
                use.Messages.Add(new ObjectModifiedMessage { Object = improved.ToObjectItem() });
                break;
            case LearnJob: ApplyJob(use, Dofus2JobHooks.Learn, line.Value); break;
            case ForgetJob: ApplyJob(use, Dofus2JobHooks.Forget, line.Value); break;
            case JobExperience: ApplyJobExperience(use, line.Side, line.Value); break;
            case GiveItem: Give(use, line.Num, 1); break;
            case GiveItems: Give(use, line.Value, Math.Max(1, line.Side)); break;
            case Box: ApplyBox(use); break;
            case Recall: Travel(use, Dofus2Interactives.SavePointOf(player), -1); break;
            case Journey:
                if (Doorsteps.TryGetValue(line.Value, out long door)) Travel(use, door, -1);
                else if (TravelData.TryMapReference(line.Value, out long map, out int cell)) Travel(use, map, cell);
                break;
            case Document:
                if (!Dofus2Belongings.HasDocument(line.Num)) break;
                use.Done = true;
                use.Messages.Add(new DocumentReadingBeginMessage { DocumentId = (uint)line.Num });
                break;
            case QuestStart:
                if (!Dofus2Quests.CanStart(player, line.Value)) break;
                use.Done = true;
                use.After.Add(() => Dofus2Quests.StartAsync(player, line.Value));
                break;
            case QuestObjective:
                if (Dofus2Quests.QuestOf(player, line.Value, done: false) is not (> 0 and var quest)) break;
                use.Done = true;
                use.After.Add(() => Dofus2Quests.ValidateObjectiveAsync(player, quest, line.Value));
                break;
            case Firework:
                use.Spent = use.Done = true;
                use.After.Add(() => Dofus2World.BroadcastAsync(player.MapId, new GameRolePlaySpellAnimMessage
                {
                    CasterId = player.ActorId, TargetCellId = (uint)use.Cell, SpellId = (uint)line.Side, SpellLevel = (uint)Math.Max(1, line.Value),
                }));
                break;
            // The monster stands in the second number, in the third for a soul stone.
            case Summon: Call(use, line.Side, line.Num, attack: false); break;
            case SoulStone: Call(use, line.Value, line.Num, attack: false); break;
            case Fight: Call(use, line.Side, line.Num, attack: true); break;
            default: Dofus2ItemUseMore.Apply(use, line); break;
        }
    }

    private static void ApplyHeal(Dofus2ItemUse.Use use, int amount)
    {
        var target = use.Target;
        int healed = Math.Min(amount, target.MaxLife - target.Life);
        if (healed <= 0)
        {
            if (target == use.Player) use.Refuse(0, 225);
            else use.Refuse(0, 234, target.Character.Name);
            return;
        }
        target.Life += healed;
        use.Gain(1, healed);
    }

    private static void ApplyEnergy(Dofus2ItemUse.Use use, int amount)
    {
        int back = Dofus2Souls.Restore(use.Target, amount);
        if (back <= 0)
        {
            if (use.Target == use.Player) use.Refuse(0, 253);
            else use.Refuse(0, 254, use.Target.Character.Name);
            return;
        }
        use.Gain(7, back);
    }

    private static void ApplyLevels(Dofus2ItemUse.Use use, int levels)
    {
        var player = use.Player;
        int level = Math.Min(player.Level + levels, Dofus2Experience.MaxLevel);
        if (level <= player.Level)
        {
            use.Refuse(0, 250);
            return;
        }
        use.Gain(8, Dofus2Experience.Floor(level) - player.Progress.Experience);
        use.After.Add(() => Dofus2World.GainExperienceAsync(player, Dofus2Experience.Floor(level) - player.Progress.Experience));
    }

    private static void ApplyScroll(Dofus2ItemUse.Use use, int effect, int told, int points)
    {
        var player = use.Player;
        var progress = player.Progress;
        switch (effect)
        {
            case 606: progress.Wisdom += points; break;
            case 607: progress.Strength += points; break;
            case 608: progress.Chance += points; break;
            case 609: progress.Agility += points; break;
            case 610: progress.Vitality += points; player.FitLife(); break;
            default: progress.Intelligence += points; break;
        }
        var extras = Dofus2CharacterExtras.Of(player.Character.Id);
        extras.Scrolled[effect] = extras.Scrolled.GetValueOrDefault(effect) + points;
        extras.Save();
        use.Gain(told, points);
    }

    private static void ApplyEmote(Dofus2ItemUse.Use use, int emote)
    {
        if (Dofus2ItemUse.HasEmote(use.Player, emote))
        {
            use.Refuse(1, 58);
            return;
        }
        DatabaseManager.SaveEmote(use.Player.Character.Id, emote);
        use.Spent = use.Done = true;
        use.Messages.Add(new EmoteAddMessage { EmoteId = (uint)emote });
    }

    private static void ApplySpell(Dofus2ItemUse.Use use, int spell)
    {
        if (Dofus2Spells.Level(spell, 1) is null || Dofus2Belongings.SpellsOf(use.Player).Contains(spell))
        {
            use.Refuse(1, 7, spell);
            return;
        }
        Learn(use.Player, spell);
        use.Spent = use.Done = true;
        use.Messages.Add(Dofus2Belongings.Line(0, 3, spell));
        use.After.Add(() => Dofus2World.SendSpellsAsync(use.Player));
    }

    /// <summary>The spell an NPC teaches; nothing happens to one who knows it.</summary>
    public static async Task TeachAsync(Dofus2Player player, int spell)
    {
        if (Dofus2Spells.Level(spell, 1) is null || Dofus2Belongings.SpellsOf(player).Contains(spell)) return;
        Learn(player, spell);
        await player.Connection.SendAsync(Dofus2Belongings.Line(0, 3, spell));
        await Dofus2World.SendSpellsAsync(player);
    }

    private static void Learn(Dofus2Player player, int spell)
    {
        var extras = Dofus2CharacterExtras.Of(player.Character.Id);
        extras.Learnt.Add(spell);
        extras.Save();
        Dofus2ShortcutBars.PutSpell(player, spell);
    }

    /// <summary>One level less of a spell, its points back: level N had cost N - 1.</summary>
    private static void ApplyForget(Dofus2ItemUse.Use use, int potion)
    {
        var progress = use.Player.Progress;
        int spell = Dofus2Belongings.SpellsOf(use.Player).FirstOrDefault(s => Dofus2ItemNames.IsSpell(s, potion) && progress.SpellLevel(s) > 1);
        if (spell == 0) return;
        int points = progress.SpellLevel(spell) - 1;
        progress.SpellLevels[spell] = points;
        progress.SpellsPoints += points;
        use.Spent = use.Done = true;
        use.Messages.Add(Dofus2Belongings.Line(0, 366, spell, points));
        use.After.Add(() => Dofus2World.SendSpellsAsync(use.Player));
    }

    private static void ApplyJob(Dofus2ItemUse.Use use, Func<Dofus2Player, int, Task<bool>>? change, int job)
    {
        if (change is null) return;
        bool forget = change == Dofus2JobHooks.Forget;
        // A job that cannot be learnt or forgotten says why and leaves the item in the bag.
        if (!forget && Dofus2Jobs.Refusal(Dofus2Jobs.Of(use.Player), job) is { } refusal)
        {
            use.Refuse(1, refusal.Message, refusal.Parameters);
            return;
        }
        if (forget && !Dofus2Jobs.CanForget(use.Player, job))
        {
            use.Refuse(1, Dofus2Jobs.CannotForget, job);
            return;
        }
        use.Spent = use.Done = true;
        use.After.Add(() => change(use.Player, job));
    }

    private static void ApplyJobExperience(Dofus2ItemUse.Use use, int job, int amount)
    {
        if (Dofus2JobHooks.Gain is not { } gain || Dofus2JobHooks.LevelOf(use.Player, job) == 0)
        {
            use.Refuse(1, 284);
            return;
        }
        use.Spent = use.Done = true;
        // The gain writes its own line of the chat, with the server's bonus in it.
        use.After.Add(() => gain(use.Player, job, amount));
    }

    /// <summary>An item out of another. A boost goes straight to its slot, as the sweets do.</summary>
    internal static void Give(Dofus2ItemUse.Use use, int gid, int quantity)
    {
        if (Dofus2Items.Template(gid) is not { } template) return;
        use.Spent = use.Done = true;
        use.After.Add(() => Dofus2ItemEffects.IsBoost(template)
            ? Dofus2Boosts.GiveAsync(use.Player, gid)
            : Dofus2Inventory.GiveAsync(use.Player, gid, quantity));
    }

    private static void ApplyBox(Dofus2ItemUse.Use use)
    {
        if (LootBoxes.BoxOf(use.Template.Id) is not { } box) return;
        foreach (var (gid, quantity) in LootBoxes.Open(box.Group, box.Draws, Random.Shared)) Give(use, gid, quantity);
    }

    /// <summary>
    /// The map references whose 3.6 map is not in 2.7.6 (rebuilt temples and cities), by reference: the outdoor
    /// 2.7.6 map at the same coordinates, which for a temple is the one with its door.
    /// </summary>
    internal static readonly Dictionary<int, long> Doorsteps = new()
    {
        [39] = 84675076, [81] = 88212244, [82] = 88080668, [83] = 88083734, [85] = 88086290, [86] = 88080660,
        [87] = 88084245, [88] = 88082201, [89] = 82314240, [90] = 132360, [91] = 88212750, [92] = 88214295,
        [93] = 88081686, [189] = 147769, [243] = 136973, [282] = 143905,
    };

    internal static void Travel(Dofus2ItemUse.Use use, long map, int cell)
    {
        if (!Dofus2Maps.Exists(map)) return;
        use.Spent = use.Done = true;
        use.After.Add(() => Dofus2World.TeleportAsync(use.Player, map, cell >= 0 ? cell : Dofus2Maps.NearestWalkable(map, 280)));
    }

    /// <summary>
    /// Monsters called by an item. Several effects of one item (a full soul stone) make one group, next to the
    /// character; an item that starts a fight attacks at once.
    /// </summary>
    internal static void Call(Dofus2ItemUse.Use use, int monster, int grade, bool attack)
    {
        if (Dofus2Monsters.Kind(monster) is not { } kind) return;
        if (kind.Look.BonesId == 0 || use.Done && !use.Spent) return;
        use.Called ??= [];
        use.Called.Add((kind, Dofus2Monsters.GradeOf(kind, grade).Grade));
        if (use.Called.Count > 1) return;
        use.Spent = use.Done = true;
        use.After.Add(async () =>
        {
            var player = use.Player;
            int cell = Dofus2Ground.FreeCellNear(player.MapId, player.CellId);
            var group = Dofus2Monsters.Summon(player.MapId, cell >= 0 ? cell : player.CellId, use.Called);
            // The group of a full soul stone is for whoever opened it, for a while.
            if (use.Template.TypeId == Dofus2Captures.FullStoneType && use.Item is { } stone && Dofus2Captures.SoulsIn(stone).Count > 0)
                group.Owner = (player.Character.Id, DateTime.UtcNow + Dofus2Captures.OwnersTime);
            if (attack) await Dofus2Fight.StartAsync(player, group);
            else await Dofus2World.BroadcastAsync(player.MapId, new GameRolePlayShowActorMessage { Informations = Dofus2Monsters.Actor(group) });
        });
    }
}
