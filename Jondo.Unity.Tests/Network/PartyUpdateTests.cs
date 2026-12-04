using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Xunit;
using Wire = Jondo.Unity.Tests.Combat.PortalTests.Wire;

namespace Jondo.Unity.Tests.Network
{
    /// <summary>
    /// A member's sheet again (ilw) when he changes maps or goes up a level: the party's lines and
    /// maps showed the level and the place of when the party formed.
    /// </summary>
    [Collection("MapManager")]
    public sealed class PartyUpdateTests
    {
        private const long Account = 8_900_000_041;
        private const long Street = 191105028;   // Astrub [5,-17]

        private static long Create(string name)
            => DatabaseManager.CreateCharacter(Account, 1, name, 8, 0, 1, new long[] { -1, -1, -1, -1, -1 },
                                               Street, 1, 0, 0, Array.Empty<(int, int)>());

        /// <summary>The ilw frames among those drained: (party, member id, his level, his map).</summary>
        private static List<(long Party, long Member, long Level, long Map)> Updates(IEnumerable<(string Op, byte[] Payload)> frames)
            => frames.Where(f => f.Op == "ilw").Select(f =>
            {
                var ilw = ProtoMessage.Parse(f.Payload).Fields;
                var member = ProtoMessage.Parse(ilw.Single(x => x.FieldNumber == 2).BytesValue).Fields;
                var sheet = ProtoMessage.Parse(member.Single(x => x.FieldNumber == 1).BytesValue).Fields;
                var traits = ProtoMessage.Parse(sheet.Single(x => x.FieldNumber == 4).BytesValue).Fields;
                var inParty = ProtoMessage.Parse(traits.Single(x => x.FieldNumber == 2).BytesValue).Fields;
                var info = ProtoMessage.Parse(inParty.Single(x => x.FieldNumber == 1).BytesValue).Fields;
                var where = ProtoMessage.Parse(info.Single(x => x.FieldNumber == 4).BytesValue).Fields;
                return (ilw.Single(x => x.FieldNumber == 1).VarIntValue,
                        member.Single(x => x.FieldNumber == 2).VarIntValue,
                        sheet.Single(x => x.FieldNumber == 3).VarIntValue,
                        where.Single(x => x.FieldNumber == 1).VarIntValue);
            }).ToList();

        [Fact]
        public async Task A_member_who_moves_or_levels_is_sent_again_to_the_party()
        {
            if (!MapManager.Maps.ContainsKey(Street)) MapManager.Initialize();
            if (MapManager.GetMapInfo(Street) == null) return;   // no world data

            long leader = Create("Grupo-Jefe"), member = Create("Grupo-Miembro");
            Assert.True(leader > 0 && member > 0);
            var party = Parties.Create(leader);
            try
            {
                Assert.True(Parties.Invite(party, member, leader) && Parties.Accept(party, member));
                await using var leaderWire = await Wire.Open(leader);
                await using var memberWire = await Wire.Open(member);
                await leaderWire.Drain();
                await memberWire.Drain();

                // He walks onto the street: the leader hears where, he is not told about himself.
                memberWire.Session.State.MapId = Street;
                memberWire.Session.State.CharacterLevel = 12;
                await PartyHandler.MemberMovedAsync(memberWire.Session);
                Assert.Equal((party.Id, member, 12L, Street), Assert.Single(Updates(await leaderWire.Drain())));
                Assert.Empty(Updates(await memberWire.Drain()));

                // He goes up a level: the whole party, him included, whose own line shows it too.
                memberWire.Session.State.CharacterLevel = 13;
                await PartyHandler.MemberLevelledAsync(memberWire.Session);
                Assert.Equal((party.Id, member, 13L, Street), Assert.Single(Updates(await leaderWire.Drain())));
                Assert.Equal((party.Id, member, 13L, Street), Assert.Single(Updates(await memberWire.Drain())));

                // Somebody in no party sends nothing.
                Parties.Leave(party, member);
                await PartyHandler.MemberLevelledAsync(memberWire.Session);
                Assert.Empty(Updates(await leaderWire.Drain()));
            }
            finally
            {
                Parties.Dissolve(party);
                DatabaseManager.DeleteCharacter(leader, Account);
                DatabaseManager.DeleteCharacter(member, Account);
            }
        }
    }
}
