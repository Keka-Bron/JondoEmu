using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

internal static class PlayerCardMessages
{
    internal static PlayerCardResponse Card(DbCharacter character, GameSession? target)
    {
        var (title, ornament) = Wardrobe.Of(character.Id);
        int aura = Wardrobe.AuraOf(character.Id);
        var card = new CharacterCardInformation(ornament > 0 ? ornament : null, character.Breed, title > 0 ? title : null,
            target is { IsInWorld: true }, character.Level,
            CharacterLookBuilder.Build(target, character, CharacterLookPurpose.Bare), Wardrobe.CardBackgroundOf(character.Id),
            SocialStatusMessages.Gender(character.Sex), character.Name, aura > 0 ? aura : null,
            CharacterLookBuilder.Build(target, character, CharacterLookPurpose.AppearancePreview));
        return new(new PlayerCardResponseCaseSuccess(new([PlayerCardTab.General, PlayerCardTab.Equipment, PlayerCardTab.Ranking],
            CharacterPresets.Now(), card)));
    }

    internal static PlayerCardGeneralInformation General(long characterId)
    {
        var alignment = Alignments.Of(characterId);
        int level = alignment.Sworn && SessionRegistry.FindByCharacter(characterId) is { IsInWorld: true } target
            ? Alignments.Level(target) : 0;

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

    internal static PlayerCardEquipmentInformation Gear(long characterId)
    {
        var gear = new Dictionary<int, PresetEquipment>();
        foreach (var item in Equipment.WornItemsOf(characterId))
        {
            if (InvisibleItems.Conceal(item.Template, item.Uid)) continue;
            gear[item.Position] = new(item.Template, checked((int)item.Uid),
                ItemEffectMessages.FromCatalogue.Effects(item.Effects, itemId: item.Template));
        }
        var cosmetics = Wardrobe.AppearanceOf(characterId).ToDictionary(item => item.Slot,
            item => new PlayerCardCosmeticInformation(item.Gid, !item.Hidden));
        var stats = new Dictionary<int, PresetCharacteristicsDetails>();
        if (SessionRegistry.FindByCharacter(characterId) is { IsInWorld: true } target)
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
        return new(entries);
    }
}
