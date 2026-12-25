using System.Runtime.CompilerServices;
using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The jobs of a character: learning and forgetting them, their experience, and which harvests and workshops of its
/// map it can use. The work itself is in Dofus2Harvest, Dofus2Craft, Dofus2Smithmagic and Dofus2Multicraft.
/// </summary>
internal sealed partial class Dofus2Jobs : IDofus2System
{
    private const string Tag = "jobs";

    // InfoMessages.d2o, type 0 then type 1.
    private const int LearntJob = 2, GainedJobExperience = 17;
    internal const int CannotForget = 49;
    private const int CannotLearn = 6, OthersTooLow = 8, EnoughJobs = 9, AlreadyKnown = 11;

    private static readonly ConditionalWeakTable<Dofus2Player, List<Dofus2KnownJob>> Known = [];

    /// <summary>The jobs a character knows, in the order it learnt them.</summary>
    public static List<Dofus2KnownJob> Of(Dofus2Player player) => Known.GetValue(player, p => Dofus2JobStore.Load(p.Character.Id));

    public static Dofus2KnownJob? Of(Dofus2Player player, int job) => Of(player).FirstOrDefault(k => k.Job == job);

    public static int LevelOf(Dofus2Player player, int job) => Of(player, job)?.Level ?? 0;

    /// <summary>What the jobs let one carry: five pods a level, and a thousand more for each at its last level.</summary>
    public static int Pods(Dofus2Player player) => Of(player).Sum(k => 5 * k.Level + (k.Level == Dofus2JobData.MaxLevel ? 1000 : 0));

    public static bool HasTool(Dofus2Player player, int job) => Dofus2JobData.Jobs.TryGetValue(job, out var data)
        && (data.Tools.Count == 0 || player.Inventory.Any(i => i.Position == WeaponSlot && data.Tools.Contains(i.Gid)));

    public const int WeaponSlot = 1;

    internal static NetworkMessage Info(int type, int id, params object[] parameters) => new TextInformationMessage
    {
        MsgType = (uint)type, MsgId = (uint)id, Parameters = parameters.Select(p => p.ToString()!).ToList(),
    };

    // ----- what the client is told of a job -------------------------------------------------------------------

    internal static JobDescription Describe(int job, int level) => new()
    {
        JobId = (uint)job,
        Skills = Dofus2JobData.SkillsOf(job).Where(s => s.LevelMin <= level).Select(s => DescribeSkill(s, level)).OfType<SkillActionDescription>().ToList(),
    };

    private static SkillActionDescription? DescribeSkill(Dofus2Skill skill, int level)
    {
        if (skill.IsGathering)
        {
            var (min, max) = Dofus2JobData.Harvest(level, skill.LevelMin);
            return new SkillActionDescriptionCollect
            {
                SkillId = (uint)skill.Id, Time = (uint)Dofus2JobData.GatheringTime(level), Min = (uint)min, Max = (uint)max,
            };
        }
        if (!skill.IsWorkshop) return null;
        int slots = Dofus2JobData.SlotsAt(level);
        return new SkillActionDescriptionCraftExtended
        {
            SkillId = (uint)skill.Id, MaxSlots = (uint)slots, Probability = (uint)Dofus2JobData.ChanceAt(level),
            ThresholdSlots = (uint)Math.Max(0, slots - 2), OptimumProbability = 100,
        };
    }

    internal static JobExperience ExperienceOf(Dofus2KnownJob job) => new()
    {
        JobId = (uint)job.Job, JobLevel = (uint)job.Level, JobXP = job.Experience,
        JobXpLevelFloor = Dofus2JobData.FloorOf(job.Level), JobXpNextLevelFloor = Dofus2JobData.NextOf(job.Level),
    };

    internal static JobCrafterDirectorySettings SettingsOf(Dofus2KnownJob job) => new()
    {
        JobId = (uint)job.Job, MinSlot = (uint)job.MinSlots, UserDefinedParams = (uint)job.Params,
    };

    /// <summary>The whole list: the client empties its own with the descriptions, so they go first.</summary>
    internal static NetworkMessage[] ListOf(IReadOnlyList<Dofus2KnownJob> jobs) =>
    [
        new JobDescriptionMessage { JobsDescription = jobs.Select(k => Describe(k.Job, k.Level)).ToList() },
        new JobExperienceMultiUpdateMessage { ExperiencesUpdate = jobs.Select(ExperienceOf).ToList() },
        new JobCrafterDirectorySettingsMessage { CraftersSettings = jobs.Select(SettingsOf).ToList() },
    ];

    public Task EnterAsync(Dofus2Player player) => player.Connection.SendAsync(
        [.. ListOf(Of(player)), new JobAllowMultiCraftRequestMessage { Enabled = IsPublic(player) }]);

    // ----- learning and forgetting ----------------------------------------------------------------------------

    /// <summary>Why a job cannot be learnt: the information message of type 1 and its parameters; null when it can.</summary>
    internal static (int Message, object[] Parameters)? Refusal(IReadOnlyList<Dofus2KnownJob> known, int job)
    {
        if (!Dofus2JobData.Jobs.TryGetValue(job, out var data) || job == Dofus2JobData.BaseJob) return (CannotLearn, [job]);
        if (known.Any(k => k.Job == job)) return (AlreadyKnown, []);
        var same = known.Where(k => Dofus2JobData.IsSpecialisation(k.Job) == data.SpecialisationOf > 0).ToList();
        if (data.SpecialisationOf > 0)
        {
            int parent = known.FirstOrDefault(k => k.Job == data.SpecialisationOf)?.Level ?? 0;
            if (parent < Dofus2JobData.LevelForSpecialisation) return (CannotLearn, [job]);
            return same.Count >= Dofus2JobData.MaxJobs ? (EnoughJobs, []) : null;
        }
        if (same.Count >= Dofus2JobData.MaxJobs) return (EnoughJobs, []);
        return same.Any(k => k.Level < Dofus2JobData.LevelForAnother) ? (OthersTooLow, [Dofus2JobData.LevelForAnother]) : null;
    }

    public static bool CanLearn(Dofus2Player player, int job) => Refusal(Of(player), job) is null;

    /// <summary>Whether there is no room for another job of its kind.</summary>
    public static bool IsFull(Dofus2Player player, int job) =>
        Of(player).Count(k => Dofus2JobData.IsSpecialisation(k.Job) == Dofus2JobData.IsSpecialisation(job)) >= Dofus2JobData.MaxJobs;

    public static async Task<bool> LearnAsync(Dofus2Player player, int job)
    {
        var known = Of(player);
        if (Refusal(known, job) is { } refusal)
        {
            await player.Connection.SendAsync(Info(1, refusal.Message, refusal.Parameters));
            return false;
        }
        var learnt = new Dofus2KnownJob { Job = job };
        known.Add(learnt);
        Dofus2JobStore.Save(player.Character.Id, learnt);
        await player.Connection.SendAsync([.. ListOf(known), Info(0, LearntJob, job), Dofus2World.WeightOf(player)]);
        await RefreshAsync(player);
        if (IsPublic(player)) await ListedAsync(player, job, true);
        await ServicesChangedAsync(player);
        Dofus2Log.Info(Tag, $"character {player.Character.Id} learns job {job}");
        return true;
    }

    public static bool CanForget(Dofus2Player player, int job) => CanForget(Of(player), job);

    /// <summary>What a teacher asks for, out of as many stacks as it takes.</summary>
    public static async Task TakeAsync(Dofus2Player player, int gid, int quantity)
    {
        const int lost = 22;
        int left = quantity;
        foreach (var item in player.Inventory.Where(i => i.Gid == gid && Dofus2Boosts.InHand(i)).ToList())
        {
            if (left <= 0) break;
            int part = Math.Min(left, item.Quantity);
            left -= part;
            await Dofus2Inventory.DestroyAsync(player, item.Uid, part);
        }
        if (left < quantity) await player.Connection.SendAsync(Info(0, lost, quantity - left, gid));
    }

    /// <summary>A job whose smithmagic is known stays: the specialisation rests on it.</summary>
    internal static bool CanForget(IReadOnlyList<Dofus2KnownJob> known, int job) => known.Any(k => k.Job == job)
        && !known.Any(k => Dofus2JobData.Jobs.TryGetValue(k.Job, out var data) && data.SpecialisationOf == job);

    public static async Task<bool> ForgetAsync(Dofus2Player player, int job)
    {
        var known = Of(player);
        if (!CanForget(known, job))
        {
            await player.Connection.SendAsync(Info(1, CannotForget, job));
            return false;
        }
        if (IsPublic(player)) await ListedAsync(player, job, false);
        known.RemoveAll(k => k.Job == job);
        Dofus2JobStore.Delete(player.Character.Id, job);
        await player.Connection.SendAsync(new JobUnlearntMessage { JobId = (uint)job }, Dofus2World.WeightOf(player));
        await RefreshAsync(player);
        await ServicesChangedAsync(player);
        await Dofus2Wearing.CheckAsync(player);
        Dofus2Log.Info(Tag, $"character {player.Character.Id} forgets job {job}");
        return true;
    }

    /// <summary>Adds experience to a job and tells its owner, with the new level when it gains one.</summary>
    public static async Task GainAsync(Dofus2Player player, int job, int amount)
    {
        if (amount <= 0 || Of(player, job) is not { Level: < Dofus2JobData.MaxLevel } known) return;
        await AddAsync(player, known, (int)ServerSettings.WithBonus(amount, ServerSettings.Current.JobExperienceBonusPercent));
    }

    /// <summary>Takes a job the character knows up to a level, with no bonus on the way; one already there stays as it is.</summary>
    public static Task RaiseAsync(Dofus2Player player, int job, int level) =>
        Of(player, job) is { } known && Dofus2JobData.FloorOf(level) - known.Experience is > 0 and var missing
            ? AddAsync(player, known, (int)missing) : Task.CompletedTask;

    private static async Task AddAsync(Dofus2Player player, Dofus2KnownJob known, int amount)
    {
        int job = known.Job, before = known.Level;
        known.Experience = Math.Min(known.Experience + amount, Dofus2JobData.FloorOf(Dofus2JobData.MaxLevel));
        Dofus2JobStore.Save(player.Character.Id, known);
        var messages = new List<NetworkMessage>
        {
            Info(0, GainedJobExperience, amount, job), new JobExperienceUpdateMessage { ExperiencesUpdate = ExperienceOf(known) },
        };
        if (known.Level > before)
        {
            messages.Add(new JobLevelUpMessage { NewLevel = (uint)known.Level, JobsDescription = Describe(job, known.Level) });
            messages.Add(Dofus2World.WeightOf(player));
        }
        await player.Connection.SendAsync([.. messages]);
        if (known.Level > before)
        {
            await SlotsGrewAsync(player, job, before, known.Level);
            await RefreshAsync(player);
            if (IsPublic(player)) await TellReadersAsync(player, job, true);
            await ServicesChangedAsync(player);
        }
    }

    // ----- the elements of the map ----------------------------------------------------------------------------

    /// <summary>Whether this class answers for a skill of the map, and not Dofus2Interactives.</summary>
    internal static bool IsOurs(int skill) => Dofus2JobData.Skills.TryGetValue(skill, out var s)
        && (s.IsGathering || s.IsWorkshop || s.Id == Dofus2JobData.ConsultDirectory);

    /// <summary>
    /// Whether a character finds the skill usable. A workshop is also offered to those who do not work at it while a
    /// crafter in public mode stands on the map: the client only offers its services for skills enabled on an element.
    /// </summary>
    private static bool Usable(Dofus2Player player, Dofus2Interactives.Element element, Dofus2Skill skill, IReadOnlySet<int> offered)
    {
        if (skill.IsGathering && StateOf(player.MapId, element.Id) != Full) return false;
        return CanWork(player, skill) || skill.IsWorkshop && offered.Contains(skill.Id);
    }

    internal static bool CanWork(Dofus2Player player, Dofus2Skill skill) =>
        skill.IsForAll || LevelOf(player, skill.Job) >= Math.Max(1, skill.LevelMin) && HasTool(player, skill.Job);

    private static InteractiveElement Announce(Dofus2Player player, Dofus2Interactives.Element element, IReadOnlySet<int> offered)
    {
        var skills = element.Skills.Select((s, index) => (Usable: IsOurs(s.Skill)
                ? Usable(player, element, Dofus2JobData.Skills[s.Skill], offered) : s.Enabled,
            Skill: new InteractiveElementSkill { SkillId = (uint)s.Skill, SkillInstanceUid = Dofus2Interactives.SkillUid(element.Id, index) })).ToList();
        return new InteractiveElement
        {
            ElementId = (uint)element.Id, ElementTypeId = element.Type,
            EnabledSkills = skills.Where(s => s.Usable).Select(s => s.Skill).ToList(),
            DisabledSkills = skills.Where(s => !s.Usable).Select(s => s.Skill).ToList(),
        };
    }

    private static IEnumerable<Dofus2Interactives.Element> ElementsOn(long mapId) =>
        Dofus2Interactives.On(mapId).Where(e => e.Skills.Any(s => IsOurs(s.Skill)));

    public void Furnish(Dofus2Player player, MapComplementaryInformationsDataMessage map)
    {
        var offered = OfferedOn(player.MapId, null);
        foreach (var element in ElementsOn(player.MapId))
        {
            int index = map.InteractiveElements.FindIndex(e => e.ElementId == element.Id);
            if (index >= 0) map.InteractiveElements[index] = Announce(player, element, offered);
            if (IsHarvest(element)) map.StatedElements.Add(Stated(player.MapId, element));
        }
    }

    /// <summary>Tells one client again what it can use on its map: a tool, a level or a job has changed.</summary>
    public static async Task RefreshAsync(Dofus2Player player, Dofus2Player? leaving = null)
    {
        if (!player.InWorld || player.Fight is not null) return;
        var offered = OfferedOn(player.MapId, leaving);
        var updates = ElementsOn(player.MapId)
            .Select(e => (NetworkMessage)new InteractiveElementUpdatedMessage { InteractiveElement = Announce(player, e, offered) }).ToArray();
        if (updates.Length > 0) await player.Connection.SendAsync(updates);
    }

    /// <summary>The tool in hand has changed.</summary>
    public static Task ToolChangedAsync(Dofus2Player player) => Of(player).Count > 0 ? RefreshAsync(player) : Task.CompletedTask;

    private static IEnumerable<Dofus2Player> Around(long mapId) =>
        Dofus2World.Online.Where(p => p.InWorld && p.Fight is null && p.MapId == mapId).ToList();

    public async Task<bool> UseAsync(Dofus2Player player, int elementId, uint skillInstance)
    {
        if (Dofus2Interactives.On(player.MapId).FirstOrDefault(e => e.Id == elementId) is not { } element) return false;
        long index = skillInstance - (long)Dofus2Interactives.SkillUid(elementId, 0);
        if (index < 0 || index >= element.Skills.Count || !IsOurs(element.Skills[(int)index].Skill)) return false;
        var skill = Dofus2JobData.Skills[element.Skills[(int)index].Skill];
        if (player.Fight is not null || IsBusy(player)) return true;
        if (!CanWork(player, skill))
        {
            const int notMyJob = 2, levelTooLow = 3, needsTool = 85;
            int level = LevelOf(player, skill.Job);
            await player.Connection.SendAsync(Info(1, level == 0 ? notMyJob : level < skill.LevelMin ? levelTooLow : needsTool));
            return true;
        }
        if (skill.IsGathering) await GatherAsync(player, element, skill);
        else
        {
            await player.Connection.SendAsync(new InteractiveUsedMessage
            {
                EntityId = (uint)player.ActorId, ElemId = (uint)elementId, SkillId = (uint)skill.Id, Duration = 0,
            });
            if (skill.Id == Dofus2JobData.ConsultDirectory) await OpenDirectoryAsync(player);
            else await OpenWorkshopAsync(player, skill);
            await player.Connection.SendAsync(new InteractiveUseEndedMessage { ElemId = (uint)elementId, SkillId = (uint)skill.Id });
        }
        return true;
    }

    /// <summary>In any window or exchange that a harvest or a workshop cannot be used from.</summary>
    internal static bool IsBusy(Dofus2Player player) => player.Dialog != 0 || IsGathering(player) || BenchOf(player) is not null
        || Consults(player) || Dofus2Trades.Busy(player) || Dofus2Duels.Busy(player);

    // ----- the messages ---------------------------------------------------------------------------------------

    public bool Handles(Dofus2Player player, NetworkMessage message) => HandlesDirectory(player, message)
        || HandlesMulticraft(message) || HandlesBench(player, message);

    public Task HandleAsync(Dofus2Player player, NetworkMessage message) =>
        HandlesDirectory(player, message) ? DirectoryAsync(player, message)
        : HandlesMulticraft(message) ? MulticraftAsync(player, message)
        : BenchAsync(player, message);

    public async Task MapShownAsync(Dofus2Player player) => await MeetCraftersAsync(player);

    public async Task LeaveMapAsync(Dofus2Player player)
    {
        await CancelGatheringAsync(player);
        await CloseBenchAsync(player);
        CloseDirectory(player);
        await OffersChangedAsync(player, leaving: true);
    }

    public async Task ForgetAsync(Dofus2Player player)
    {
        await LeaveMapAsync(player);
        await StopBeingPublicAsync(player);
    }
}
