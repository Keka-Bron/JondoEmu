using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

internal static class PlayerCardMessages
{
    internal static PlayerCardResponse Card(DbCharacter character, GameSession? target, IReadOnlyList<PlayerCardTab>? tabs = null)
    {
        var (title, ornament) = Wardrobe.Of(character.Id);
        int aura = Wardrobe.AuraOf(character.Id);
        var card = new CharacterCardInformation(ornament > 0 ? ornament : null, character.Breed, title > 0 ? title : null,
            target is { IsInWorld: true }, character.Level,
            CharacterLookBuilder.Build(target, character, CharacterLookPurpose.Bare), Wardrobe.CardBackgroundOf(character.Id),
            SocialStatusMessages.Gender(character.Sex), character.Name, aura > 0 ? aura : null,
            CharacterLookBuilder.Build(target, character, CharacterLookPurpose.AppearancePreview),
            // The 3.8 client reads the status of every card and fails to open one that has none.
            SocialStatusMessages.Status(target is { IsInWorld: true } ? target.State : null));
        return new(new PlayerCardResponseCaseSuccess(new(tabs ?? [PlayerCardTab.General, PlayerCardTab.Equipment, PlayerCardTab.Ranking],
            CharacterPresets.Now(), card)));
    }

#if !JONDO_MODERN_PROTOCOL
    internal static int SavedAlignmentLevel(int side, IEnumerable<DatabaseManager.QuestRow> rows)
        => Alignments.Index().Level(side - Alignments.Neutral, rows.Where(r => r.Completed).Select(r => r.QuestId));
#endif

    internal static PlayerCardGeneralInformation General(long characterId)
    {
        var alignment = Alignments.Of(characterId);
#if JONDO_MODERN_PROTOCOL
        int level = alignment.Sworn && SessionRegistry.FindByCharacter(characterId) is { IsInWorld: true } target
            ? Alignments.Level(target) : 0;
#else
        int level = 0;
        if (alignment.Sworn)
            level = SessionRegistry.FindByCharacter(characterId) is { IsInWorld: true } target
                ? Alignments.Level(target)
                : SavedAlignmentLevel(alignment.Side, DatabaseManager.LoadQuestProgress(characterId));
#endif

        // The client looks up every displayed job in the levels map, including untrained jobs.
        var owner = DatabaseManager.GetCharacterById(characterId);
        long accountId = owner?.AccountId ?? 0;
        var xp = owner == null ? new() : DatabaseManager.LoadJobExperience(owner.AccountId, owner.ServerId);
        var jobs = ArtisanHandler.Jobs().Where(j => j != WorkshopHandler.BaseJob).Union(xp.Keys).Order()
            .ToDictionary(j => j, j => xp.TryGetValue(j, out long value) ? Managers.JobExperience.LevelOf(value) : 1);
        var shown = Wardrobe.CardJobsOf(characterId).Where(jobs.ContainsKey).ToArray();
        var guild = GuildStore.GuildOf(characterId) is { } g ? GuildStateMessages.Information(g) : null;
        var alliance = AllianceStore.AllianceOf(characterId) is { } a ? MapActorMessages.Alliance(a) : null;
        long spouseId = Marriages.SpouseOf(characterId);
        var spouse = spouseId > 0 && DatabaseManager.GetCharacterById(spouseId) is { } partner
            ? new PlayerCardSpouse(partner.Id, partner.Name) : null;
        var house = accountId == 0 ? null : HouseStore.OwnedBy(accountId).Select(HouseHandler.OwnedOf).FirstOrDefault(h => h != null);
        return new(new(level, alignment.HonourGrade, CharacteristicsMessages.AlignmentSide(alignment.Side)),
            guild == null ? null : new(guild.Id, guild.SocialInformation?.Emblem, guild.Name), jobs, spouse, shown,
            house == null ? null : new(new(house.StreetMapId, house.WorldX, house.SubAreaId, house.WorldY)),
            alliance == null ? null : new(alliance.Uid, alliance.Name, alliance.Emblem), Achievements.PointsOf(characterId));
    }

    // Reading a card must never run the login path or replace the viewer as the active session.
    private static GameSession? StoredSheet(long id, IReadOnlyList<Equipment.Item> worn)
    {
        using var db = new Microsoft.Data.Sqlite.SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var query = db.CreateCommand();
        query.CommandText = """
            SELECT Level, Breed, Sex, Vitality, Wisdom, Strength, Intelligence, Chance, Agility,
                   ScrolledVitality, ScrolledWisdom, ScrolledStrength, ScrolledIntelligence, ScrolledChance, ScrolledAgility
            FROM Characters WHERE Id = $id;
            """;
        query.Parameters.AddWithValue("$id", id);
        using var r = query.ExecuteReader();
        if (!r.Read()) return null;

        var target = GameSession.SinSocket();
        var state = target.State;
        state.CharacterId = id;
        state.CharacterLevel = r.GetInt32(0);
        state.Breed = r.GetInt32(1);
        state.Sex = r.GetInt32(2);
        state.StatVitality = r.GetInt32(3);
        state.StatWisdom = r.GetInt32(4);
        state.StatStrength = r.GetInt32(5);
        state.StatIntelligence = r.GetInt32(6);
        state.StatChance = r.GetInt32(7);
        state.StatAgility = r.GetInt32(8);
        state.ScrolledVitality = r.GetInt32(9);
        state.ScrolledWisdom = r.GetInt32(10);
        state.ScrolledStrength = r.GetInt32(11);
        state.ScrolledIntelligence = r.GetInt32(12);
        state.ScrolledChance = r.GetInt32(13);
        state.ScrolledAgility = r.GetInt32(14);
        foreach (var item in worn) state.EquipmentItems[item.Uid] = item;
        return target;
    }

    internal static PlayerCardEquipmentInformation Gear(long characterId)
    {
        var gear = new Dictionary<int, PresetEquipment>();
        var worn = Equipment.WornItemsOf(characterId);
        foreach (var item in worn)
        {
            if (InvisibleItems.Conceal(item.Template, item.Uid)) continue;
            gear[item.Position] = new(item.Template, checked((int)item.Uid),
                ItemEffectMessages.FromCatalogue.Effects(item.Effects, itemId: item.Template));
        }
        var cosmetics = Wardrobe.AppearanceOf(characterId).ToDictionary(item => item.Slot,
            item => new PlayerCardCosmeticInformation(item.Gid, !item.Hidden));
        var stats = new Dictionary<int, PresetCharacteristicsDetails>();
        var target = SessionRegistry.FindByCharacter(characterId) is { IsInWorld: true } live
            ? live : StoredSheet(characterId, worn);
        if (target != null)
        {
            foreach (var entry in CharacteristicsMessages.Live.Snapshot(target).Stats.Characteristics)
            {
                PresetCharacteristicsDetails? details = entry.CharacteristicCase switch
                {
                    CharacterCharacteristicCaseDetailed d => new(0, 0, d.Value.Additional, d.Value.Base,
                        null, d.Value.Equipment + d.Value.Temporary),
                    CharacterCharacteristicCaseUsable u => new(0, 0, 0, u.Value.Base, null, u.Value.Equipment + u.Value.Temporary),
                    CharacterCharacteristicCaseValue v => new(0, 0, 0, checked((int)v.Value.Total), null, 0),
                    _ => null,
                };
                if (details != null) stats[entry.CharacteristicId] = details;
            }
        }
        // EquipmentViewData always reads the characteristics message, even for an offline player.
        return new(gear, cosmetics, new(stats));
    }

    internal static PlayerCardRankingInformation Ranks(long characterId)
    {
        var entries = new List<PlayerCardRankingEntry>();
        var xp = Ladders.Experience(0).FirstOrDefault(row => row.Who.Id == characterId);
        if (xp != null) entries.Add(new(new PlayerCardRankingEntryCaseExperience(new(xp.Experience, xp.Rank))));
        var achievements = Ladders.Achievement(0).FirstOrDefault(row => row.Who.Id == characterId);
        if (achievements != null) entries.Add(new(new PlayerCardRankingEntryCaseAchievements(new(achievements.Points, achievements.Rank))));
#if !JONDO_PROTOCOL_3_8_1_2
        var dream = Ladders.Dreams(0).FirstOrDefault(row => row.Who.Id == characterId);
        if (dream != null)
            entries.Add(new(new PlayerCardRankingEntryCaseDreams(new(dream.Turn, dream.Waves, dream.Rank, dream.Intensity))));
        var modes = new List<PlayerCardArenaRanking>();
        for (int mode = 0; mode < 3; mode++)
        {
            var standing = Ladders.Koliseo(mode).FirstOrDefault(row => !row.Remote && row.Who.Id == characterId);
            if (standing != null)
                modes.Add(new(ArenaMessages.TypeFor(mode), standing.Rating, standing.Rank, standing.WinRate));
        }
        if (modes.Count != 0) entries.Add(new(new PlayerCardRankingEntryCaseArena(new(modes))));
#endif
        return new(entries);
    }
}
