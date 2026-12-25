using System.Collections.Concurrent;
using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The crafters' directory: the characters in public mode, by job, with the conditions each has set, for whoever
/// opens its book in a workshop. The lists stay up to date while they are looked at.
/// </summary>
internal sealed partial class Dofus2Jobs
{
    /// <summary>SocialContactCategoryEnum.SOCIAL_CONTACT_CRAFTER.</summary>
    private const uint CrafterContact = 4;

    /// <summary>Who has the directory open, and the job looked at (0 for none yet).</summary>
    private static readonly ConcurrentDictionary<long, (Dofus2Player Reader, int Job)> Readers = new();

    private static bool Consults(Dofus2Player player) => Readers.ContainsKey(player.Character.Id);

    private static void CloseDirectory(Dofus2Player player)
    {
        if (Readers.TryRemove(player.Character.Id, out _) && player.Dialog == WorkshopDialog) player.Dialog = 0;
    }

    private static Task OpenDirectoryAsync(Dofus2Player player)
    {
        Readers[player.Character.Id] = (player, 0);
        player.Dialog = WorkshopDialog;
        return player.Connection.SendAsync(new ExchangeStartOkJobIndexMessage
        {
            Jobs = Dofus2JobData.Jobs.Keys.Where(j => j != Dofus2JobData.BaseJob && Dofus2JobData.SkillsOf(j).Any()).Order().Select(j => (uint)j).ToList(),
        });
    }

    private static bool HandlesDirectory(Dofus2Player player, NetworkMessage message) => message
        is JobCrafterDirectoryDefineSettingsMessage or JobCrafterDirectoryListRequestMessage or JobCrafterDirectoryEntryRequestMessage
        or ContactLookRequestByIdMessage { ContactType: CrafterContact }
        || message is LeaveDialogRequestMessage && Consults(player);

    private static async Task DirectoryAsync(Dofus2Player player, NetworkMessage message)
    {
        switch (message)
        {
            case JobCrafterDirectoryDefineSettingsMessage settings:
                await DefineAsync(player, settings.Settings);
                break;
            case JobCrafterDirectoryListRequestMessage list when Consults(player):
                Readers[player.Character.Id] = (player, (int)list.JobId);
                await player.Connection.SendAsync(new JobCrafterDirectoryListMessage
                {
                    ListEntries = PublicCrafters.Values.Select(p => EntryOf(p, (int)list.JobId)).OfType<JobCrafterDirectoryListEntry>().ToList(),
                });
                break;
            case JobCrafterDirectoryEntryRequestMessage entry when CrafterBy(entry.PlayerId) is { } crafter:
                await player.Connection.SendAsync(new JobCrafterDirectoryEntryMessage
                {
                    PlayerInfo = PlayerOf(crafter), JobInfoList = Of(crafter).Select(JobOf).ToList(), PlayerLook = Dofus2World.LookOf(crafter),
                });
                break;
            case ContactLookRequestByIdMessage look:
                await player.Connection.SendAsync(CrafterBy(look.PlayerId) is { } shown
                    ? new ContactLookMessage
                    {
                        RequestId = look.RequestId, PlayerName = shown.Character.Name, PlayerId = look.PlayerId, Look = Dofus2World.LookOf(shown),
                    }
                    : new ContactLookErrorMessage { RequestId = look.RequestId });
                break;
            case LeaveDialogRequestMessage:
                CloseDirectory(player);
                await player.Connection.SendAsync(new ExchangeLeaveMessage { DialogType = ExchangeDialog, Success = false });
                break;
        }
    }

    private static Dofus2Player? CrafterBy(uint actorId) => PublicCrafters.Values.FirstOrDefault(p => p.ActorId == actorId);

    private static JobCrafterDirectoryListEntry? EntryOf(Dofus2Player player, int job) => Of(player, job) is { } known
        ? new JobCrafterDirectoryListEntry { PlayerInfo = PlayerOf(player), JobInfo = JobOf(known) } : null;

    internal static JobCrafterDirectoryEntryJobInfo JobOf(Dofus2KnownJob known) => new()
    {
        JobId = (uint)known.Job, JobLevel = (uint)known.Level, UserDefinedParams = (uint)known.Params, MinSlots = (uint)known.MinSlots,
    };

    /// <summary>How long a rune shows where its crafter is: the text only says that it does.</summary>
    private static readonly TimeSpan AnnouncedFor = TimeSpan.FromMinutes(10);

    private static readonly ConcurrentDictionary<long, DateTime> Announced = new();

    private static bool IsAnnounced(Dofus2Player player) => Announced.GetValueOrDefault(player.Character.Id) > DateTime.UtcNow;

    /// <summary>A crafter's rune: customers see where it is, as if it stood in a workshop.</summary>
    internal static Task AnnounceAsync(Dofus2Player player, int job)
    {
        Announced[player.Character.Id] = DateTime.UtcNow + AnnouncedFor;
        return TellReadersAsync(player, job, true);
    }

    private static JobCrafterDirectoryEntryPlayerInfo PlayerOf(Dofus2Player player)
    {
        var (x, y) = Dofus2Interactives.PositionOf(player.MapId);
        return new JobCrafterDirectoryEntryPlayerInfo
        {
            PlayerId = (uint)player.ActorId, PlayerName = player.Character.Name, AlignmentSide = Dofus2Alignment.SideOf(player),
            Breed = player.Character.Breed, Sex = player.Character.Sex == 1,
            IsInWorkshop = IsAnnounced(player)
                || ElementsOn(player.MapId).Any(e => e.Skills.Any(s => Dofus2JobData.Skills.TryGetValue(s.Skill, out var skill) && skill.IsWorkshop)),
            WorldX = x, WorldY = y, MapId = (int)player.MapId, SubAreaId = (uint)Dofus2Maps.SubAreaOf(player.MapId),
        };
    }

    /// <summary>The conditions a crafter sets for a job: free or not, who brings the ingredients, and how few of them.</summary>
    private static async Task DefineAsync(Dofus2Player player, JobCrafterDirectorySettings settings)
    {
        const uint everyParameter = 7;
        if (Of(player, (int)settings.JobId) is not { } known) return;
        known.Params = (int)(settings.UserDefinedParams & everyParameter);
        known.MinSlots = (int)Math.Clamp(settings.MinSlot, 0u, 8u);
        Dofus2JobStore.Save(player.Character.Id, known);
        await player.Connection.SendAsync(new JobCrafterDirectorySettingsMessage { CraftersSettings = Of(player).Select(SettingsOf).ToList() });
        if (IsPublic(player)) await TellReadersAsync(player, known.Job, true);
    }

    /// <summary>The owner is told a job of its is in the directory or out of it, and so is whoever is reading that page.</summary>
    private static async Task ListedAsync(Dofus2Player player, int job, bool listed)
    {
        await player.Connection.SendAsync(new JobListedUpdateMessage { AddedOrDeleted = listed, JobId = (uint)job });
        await TellReadersAsync(player, job, listed);
    }

    private static Task UnlistAsync(Dofus2Player player, int job) => TellReadersAsync(player, job, false);

    private static Task TellReadersAsync(Dofus2Player player, int job, bool listed)
    {
        NetworkMessage? message = !listed ? new JobCrafterDirectoryRemoveMessage { JobId = (uint)job, PlayerId = (uint)player.ActorId }
            : EntryOf(player, job) is { } entry ? new JobCrafterDirectoryAddMessage { ListEntry = entry } : null;
        return message is null ? Task.CompletedTask
            : Task.WhenAll(Readers.Values.Where(r => r.Job == job).Select(r => r.Reader.Connection.SendAsync(message)));
    }
}
