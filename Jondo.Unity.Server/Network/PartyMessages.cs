using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

internal static class PartyMessages
{
    // Capture the roster together, but never hold the party lock during character or stat lookups.
    internal static PartyJoinEvent Snapshot(Parties.Party party)
    {
        long leader;
        long[] members;
        lock (party.Gate)
        {
            leader = party.LeaderId;
            members = party.Members.ToArray();
        }
        // The invitation sequence sends pending guests separately, after the initial roster.
        return new(members.Select(Member).ToArray(), [], leader, PartyType.Classical, true, party.Id, Parties.MaxMembers);
    }

    internal static PartyInvitationDetailsEvent? Details(Parties.Party party, long viewer)
    {
        long leader, host;
        long[] members;
        KeyValuePair<long, long>[] pending;
        lock (party.Gate)
        {
            if (!party.Members.Contains(viewer) && !party.Pending.ContainsKey(viewer)) return null;
            leader = party.LeaderId;
            host = party.Pending.GetValueOrDefault(viewer, leader);
            members = party.Members.ToArray();
            pending = party.Pending.ToArray();
        }
        var guests = pending.Select(pair => Guest(pair.Key, pair.Value)).OfType<PartyGuest>().ToArray();
        string hostName = SessionRegistry.FindByCharacter(host)?.State.CharacterName
            ?? DatabaseManager.GetCharacterById(host)?.Name ?? "";
        return new(PartyType.Classical, members.Select(Member).ToArray(), party.Id, guests, leader, hostName);
    }

    internal static PartyGuest? Guest(long id, long host)
    {
        var character = DatabaseManager.GetCharacterById(id);
        if (character == null) return null;
        var status = SocialStatusMessages.Status(SessionRegistry.FindByCharacter(id)?.State, online: true);
        return new(CharacterLookBuilder.SemanticLook(character), character.Name, id, host, status, [], character.Breed);
    }

    internal static Character Member(long id)
    {
        var character = DatabaseManager.GetCharacterById(id);
        var session = SessionRegistry.FindByCharacter(id) ?? CompanionSessions.SessionOf(id);
        if (character == null)
            return new(id, new CharacterComplementCaseCharacterBasicInformation(new(
                session?.State.CharacterName ?? "", session?.State.CharacterLevel, new CharacterBasicInformationComplementCaseNone())));

        CharacterBaseInformationComplementCase complement = session == null
            ? new CharacterBaseInformationComplementCaseNone()
            : new CharacterBaseInformationComplementCasePartyMemberInformation(Information(session));
        var traits = new CharacterBaseInformation(SocialStatusMessages.Gender(character.Sex), complement);
        // A roster without the portrait can leave the client's party window hidden.
        var portrait = new CharacterLook(CharacterLookBuilder.SemanticLook(character), character.Breed, "", "",
            new CharacterLookComplementCaseBaseInformation(traits));
        return new(id, new CharacterComplementCaseCharacterBasicInformation(new(character.Name,
            session?.State.CharacterLevel ?? character.Level, new CharacterBasicInformationComplementCaseCharacterLook(portrait))));
    }

    private static PartyMemberInformation Information(GameSession session)
    {
        // Equipment and combat calculations must run as the depicted member, not the viewer.
        using var member = SessionContext.Push(session);
        var state = session.State;
        var stats = session.Combat;
        var map = MapManager.GetMapInfo(state.MapId);
        var fighter = state.IsInFight ? FightHandler.FightOf(session.CharacterId)?.Buscar(session.CharacterId) : null;
        int maxLife = Math.Max(1, fighter?.MaxHP ?? stats.GetPlayerMaxHp());
        int life = fighter == null ? RestingLife.LifeAt(session.CharacterId, maxLife, DateTime.UtcNow)
            : Math.Clamp(fighter.CurrentHP, 0, maxLife);
        Equipment.Bonuses().TryGetValue(Stat.Prospecting, out long bonus);
        int prospecting = 100 + state.TotalChance / 10 + (int)bonus;
        return new(SocialStatusMessages.Status(state), [], map == null ? null : Coordinates(state.MapId, map), null,
            new PartyUpdateCommonsInformation(ConnectionProtocol.RegenerationRate, prospecting, life, maxLife), stats.GetPlayerInitiative());
    }

    internal static MapExtendedCoordinates Coordinates(long mapId, MapInfo? map)
        => new(mapId, map?.PosX ?? 0, map?.SubAreaId ?? 0, map?.PosY ?? 0);
}
