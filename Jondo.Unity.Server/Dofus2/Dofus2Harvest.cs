using System.Collections.Concurrent;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The harvests: a resource is one for everybody on its map. It is busy while somebody gathers it, gone when it has
/// been, and whole again after its time; and now and then its protector comes out.
/// </summary>
internal sealed partial class Dofus2Jobs
{
    /// <summary>The states of a resource's drawing.</summary>
    internal const int Full = 0, Gone = 1, Busy = 2;

    /// <summary>As in the later version: five minutes to grow back.</summary>
    private static readonly TimeSpan Regrowth = TimeSpan.FromMinutes(5);

    private static readonly ConcurrentDictionary<(long Map, int Element), int> States = new();

    /// <summary>What each character is gathering.</summary>
    private static readonly ConcurrentDictionary<long, Work> Works = new();

    private sealed record Work(long Map, Dofus2Interactives.Element Element, Dofus2Skill Skill);

    internal static int StateOf(long mapId, int element) => States.GetValueOrDefault((mapId, element), Full);

    private static bool IsGathering(Dofus2Player player) => Works.ContainsKey(player.Character.Id);

    private static bool IsHarvest(Dofus2Interactives.Element element) =>
        element.Skills.Any(s => Dofus2JobData.Skills.TryGetValue(s.Skill, out var skill) && skill.IsGathering);

    private static StatedElement Stated(long mapId, Dofus2Interactives.Element element) => new()
    {
        ElementId = (uint)element.Id, ElementCellId = (uint)element.Cell, ElementState = (uint)StateOf(mapId, element.Id),
    };

    private static async Task GatherAsync(Dofus2Player player, Dofus2Interactives.Element element, Dofus2Skill skill)
    {
        var work = new Work(player.MapId, element, skill);
        if (!States.TryAdd((work.Map, element.Id), Busy)) return;
        if (!Works.TryAdd(player.Character.Id, work))
        {
            States.TryRemove((work.Map, element.Id), out _);
            return;
        }
        int time = Dofus2JobData.GatheringTime(skill.IsForAll ? 1 : LevelOf(player, skill.Job));
        // First the harvester's own element: a resource that is no longer usable would stop its client's gesture.
        await Dofus2World.BroadcastAsync(work.Map, new InteractiveUsedMessage
        {
            EntityId = (uint)player.ActorId, ElemId = (uint)element.Id, SkillId = (uint)skill.Id, Duration = (uint)time,
        });
        await ShowStateAsync(work);
        _ = FinishLaterAsync(player, work, TimeSpan.FromMilliseconds(time * 100));
    }

    private static async Task FinishLaterAsync(Dofus2Player player, Work work, TimeSpan time)
    {
        await Task.Delay(time);
        try
        {
            if (!Works.TryRemove(new KeyValuePair<long, Work>(player.Character.Id, work))) return;
            if (!player.InWorld || player.MapId != work.Map || player.Fight is not null)
            {
                await SetStateAsync(work, Full);
                return;
            }
            await player.Connection.SendAsync(new InteractiveUseEndedMessage { ElemId = (uint)work.Element.Id, SkillId = (uint)work.Skill.Id });
            await SetStateAsync(work, Gone);
            _ = GrowBackAsync(work);
            await RewardAsync(player, work.Skill, work.Element.Finds);
        }
        catch (Exception e)
        {
            Dofus2Log.Warn(Tag, $"harvest {work.Skill.Id} on map {work.Map}: {e.Message}");
        }
    }

    private static async Task GrowBackAsync(Work work)
    {
        await Task.Delay(Regrowth);
        await SetStateAsync(work, Full);
    }

    private static async Task SetStateAsync(Work work, int state)
    {
        if (state == Full) States.TryRemove((work.Map, work.Element.Id), out _);
        else States[(work.Map, work.Element.Id)] = state;
        await ShowStateAsync(work);
    }

    /// <summary>Everybody on the map sees the resource as it is now; whether it can be gathered depends on each one.</summary>
    private static async Task ShowStateAsync(Work work)
    {
        var offered = OfferedOn(work.Map, null);
        foreach (var viewer in Around(work.Map))
            await viewer.Connection.SendAsync(
                new StatedElementUpdatedMessage { StatedElement = Stated(work.Map, work.Element) },
                new InteractiveElementUpdatedMessage { InteractiveElement = Announce(viewer, work.Element, offered) });
    }

    private static async Task CancelGatheringAsync(Dofus2Player player)
    {
        if (Works.TryRemove(player.Character.Id, out var work)) await SetStateAsync(work, Full);
    }

    /// <summary>A harvest with the percent the side's conquests add; what is left of a unit is a chance of one more.</summary>
    internal static int WithBonus(int quantity, int percent, double roll)
    {
        double whole = quantity * (100 + percent) / 100.0;
        return (int)whole + (roll < whole - (int)whole ? 1 : 0);
    }

    private static async Task RewardAsync(Dofus2Player player, Dofus2Skill skill, int found)
    {
        int item = found > 0 ? found : skill.Gathers;
        const int obtained = 21, bagFull = 144;
        int level = skill.IsForAll ? 1 : LevelOf(player, skill.Job);
        var (min, max) = Dofus2JobData.Harvest(level, Math.Max(1, skill.LevelMin));
        int quantity = WithBonus(Random.Shared.Next(min, max + 1), Dofus2Guilds.ConquestBonusOf(player), Random.Shared.NextDouble());
        int weight = (Dofus2Items.Template(item)?.Weight ?? 0) * quantity;
        if (Dofus2Items.Weight(player.Inventory) + weight > player.WeightMax)
        {
            await player.Connection.SendAsync(Info(0, bagFull));
            return;
        }
        if (!await Dofus2Inventory.GiveAsync(player, item, quantity)) return;
        await player.Connection.SendAsync(Info(0, obtained, quantity, item));
        await Dofus2QuestWatch.GatheredAsync(player, item, quantity);
        const uint collected = 1;
        await Dofus2World.BroadcastAsync(player.MapId, new DisplayNumericalValueMessage
        {
            EntityId = player.ActorId, Value = quantity, Type = collected,
        });
        if (skill.IsForAll) return;
        await GainAsync(player, skill.Job, Dofus2JobData.GatheringExperience(skill.LevelMin));
        if (ResourceProtectors.Comes(level, Random.Shared)) await ProtectorAsync(player, skill, level);
    }

    /// <summary>The protector of the resource, in the highest grade the job's level reaches.</summary>
    private static async Task ProtectorAsync(Dofus2Player player, Dofus2Skill skill, int jobLevel)
    {
        if (Dofus2Monsters.Kind(ResourceProtectors.ProtectorOf(skill.Gathers)) is not { Grades.Count: > 0 } kind) return;
        int grade = ResourceProtectors.GradeFor(kind.Grades.Select(g => g.Level).ToList(), jobLevel);
        if (Dofus2Monsters.Ambush(player.MapId, player.CellId, kind, grade) is not { } group) return;
        Dofus2Log.Info(Tag, $"character {player.Character.Id}: the protector {kind.Id} comes out on map {player.MapId}");
        await Dofus2Fight.StartAsync(player, group);
    }
}
