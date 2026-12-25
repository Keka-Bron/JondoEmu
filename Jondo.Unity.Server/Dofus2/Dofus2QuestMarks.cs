using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The marks over the NPCs' heads: a quest one would give, or an objective one would validate, for the character
/// that looks. They follow the conditions of the NPCs' dialogs, so a mark never promises what the talk does not give.
/// </summary>
internal static class Dofus2QuestMarks
{
    /// <summary>The NPC as the character sees it. One whose dialog has nothing to do with quests carries no mark.</summary>
    public static GameRolePlayActorInformations Actor(Dofus2Player player, Dofus2Npcs.Npc npc)
    {
        var plain = (GameRolePlayNpcInformations)Dofus2Npcs.Actor(npc);
        if (!Dofus2Npcs.HasQuests(npc)) return plain;
        return new GameRolePlayNpcWithQuestInformations
        {
            ContextualId = plain.ContextualId, Look = plain.Look, Disposition = plain.Disposition,
            NpcId = plain.NpcId, Sex = plain.Sex, SpecialArtworkId = plain.SpecialArtworkId,
            QuestFlag = FlagOf(player, npc),
        };
    }

    internal static GameRolePlayNpcQuestFlag FlagOf(Dofus2Player player, Dofus2Npcs.Npc npc)
    {
        var (start, validate) = Dofus2Npcs.QuestsOf(player, npc);
        return new GameRolePlayNpcQuestFlag
        {
            QuestsToStartId = start.Select(q => (uint)q).ToList(), QuestsToValidId = validate.Select(q => (uint)q).ToList(),
        };
    }

    /// <summary>After a quest, or what one asks for, has changed: the marks of the map again.</summary>
    public static async Task RefreshAsync(Dofus2Player player)
    {
        if (!player.InWorld || player.Fight is not null) return;
        await Dofus2AlignQuests.MovedAsync(player);
        await Dofus2AlignSpots.CheckAsync(player);
        // Those a quest brings or takes away.
        var (come, gone) = Dofus2Npcs.Turnover(player);
        foreach (var npc in gone) await player.Connection.SendAsync(new GameContextRemoveElementMessage { Id = npc.ActorId });
        foreach (var npc in come) await player.Connection.SendAsync(new GameRolePlayShowActorMessage { Informations = Actor(player, npc) });
        var npcs = Dofus2Npcs.OnScreen(player).Where(Dofus2Npcs.HasQuests).ToList();
        if (npcs.Count == 0) return;
        var flags = npcs.Select(n => (Npc: n, Flag: FlagOf(player, n))).ToList();
        var marked = flags.Where(f => f.Flag.QuestsToStartId.Count + f.Flag.QuestsToValidId.Count > 0).ToList();
        await player.Connection.SendAsync(new MapNpcsQuestStatusUpdateMessage
        {
            MapId = (int)player.MapId,
            NpcsIdsWithQuest = marked.Select(m => m.Npc.ActorId).ToList(), QuestFlags = marked.Select(m => m.Flag).ToList(),
            NpcsIdsWithoutQuest = npcs.Select(n => n.ActorId).Except(marked.Select(m => m.Npc.ActorId)).ToList(),
        });
        // The client gives every NPC of that message the first one's mark; showing them again sets each one's own.
        if (marked.Count < 2) return;
        foreach (var (npc, _) in marked)
            await player.Connection.SendAsync(new GameRolePlayShowActorMessage { Informations = Actor(player, npc) });
    }
}
