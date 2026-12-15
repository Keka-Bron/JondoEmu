using System;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Game = Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// Another's haven bag: open to his friends or his guild by the menu's «Compartir» (jau → jaz, as
    /// «hacer accesible merkasako a amigos y gente del gremio» measures it), entered with the jbn
    /// carrying its owner, and the visitor in it with the owner's room and furniture, apart from
    /// every other bag, and without the owner's chest. And no bag at all under level 10.
    /// </summary>
    [Collection("MapManager")]
    public class HavenBagVisitTests : IDisposable
    {
        private const long OwnerAccount = 8_960_000_001, VisitorAccount = 8_960_000_002;
        /// <summary>
        /// The street the bags are entered from: one no other test stands on. 191105026 is shared by
        /// many that run beside these, and what they tell that map came in among the frames read here.
        /// </summary>
        private const long Street = 191106052;
        private readonly long _owner, _visitor;

        public HavenBagVisitTests()
        {
            HavenBagStore.Initialize();
            _owner = DatabaseManager.CreateCharacter(OwnerAccount, 1, "Anfitrion-Saco", 8, 0, 1, new long[] { -1, -1, -1, -1, -1 },
                                                     191105026, 50, 0, 0, Array.Empty<(int, int)>());
            _visitor = DatabaseManager.CreateCharacter(VisitorAccount, 1, "Visita-Saco", 9, 1, 1, new long[] { -1, -1, -1, -1, -1 },
                                                       191105026, 50, 0, 0, Array.Empty<(int, int)>());
        }

        public void Dispose()
        {
            Contacts.Remove(OwnerAccount, VisitorAccount, Contacts.Contact);
            Contacts.Remove(VisitorAccount, OwnerAccount, Contacts.Contact);
            if (_owner > 0) { HavenBagStore.SetShared(_owner, 0); DatabaseManager.DeleteCharacter(_owner, OwnerAccount); }
            if (_visitor > 0) DatabaseManager.DeleteCharacter(_visitor, VisitorAccount);
        }

        [Fact]
        public async Task Typed_sharing_echoes_stored_permissions_only_to_the_owner_and_refuses_visitors()
        {
            await using var host = await ClientPipe.OpenAsync(OwnerAccount, _owner, 191105026);
            await using var guest = await ClientPipe.OpenAsync(VisitorAccount, _visitor, 191105026);
            guest.Session.State.HavenBagOwnerId = _owner;
            var entry = new GameEntryService(host.Session, new GameEntryBackend());
            using var ambient = SessionContext.Push(guest.Session);

            // Only the two supported bits are stored and acknowledged.
            await host.DispatchAsync(new Game.HavenBagPermissionsUpdateRequest(7), entry, -17);
            Assert.Equal(3, (await host.NextEvent<Game.HavenBagPermissionsUpdateEvent>()).Permissions);
            Assert.Equal(3, HavenBagStore.SharedOf(_owner));

            await guest.DispatchAsync(new Game.HavenBagPermissionsUpdateRequest(1), new(guest.Session, new GameEntryBackend()));
            Assert.Equal(3, HavenBagStore.SharedOf(_owner));
            Assert.Equal(0, HavenBagStore.SharedOf(_visitor));
            await guest.Quiet();

            await host.DispatchAsync(new Game.HavenBagPermissionsUpdateRequest(0), entry);
            Assert.Equal(0, (await host.NextEvent<Game.HavenBagPermissionsUpdateEvent>()).Permissions);
            Assert.Equal(0, HavenBagStore.SharedOf(_owner));
            await host.Quiet();
        }

        [Fact]
        public async Task Repeated_furniture_replies_use_the_visited_room_and_current_owner_permissions()
        {
            Merkasako.Initialize();
            long map = Merkasako.MapOfTheme(Merkasako.DefaultTheme);
            int theme = Merkasako.ThemeOfMap(map);
            await using var guest = await ClientPipe.OpenAsync(VisitorAccount, _visitor, map);
            guest.Session.State.HavenBagOwnerId = _owner;
            using var wrong = SessionContext.Push(GameSession.SinSocket());
            try
            {
                HavenBagStore.SaveFurniture(_owner, theme, [new() { Cell = 13, TypeId = 27, Orientation = 2 }]);
                HavenBagStore.SetShared(_owner, HavenBagStore.SharedWithGuild);
                await MerkasakoHandler.SendFurnitureAsync(guest.Session);
                Assert.Equal(Convert.FromHexString("0a06080d101b1802"), await guest.Next(Op.Jbu));
                Assert.Equal(Convert.FromHexString("0802"), await guest.Next(Op.Jaz));
                HavenBagStore.SaveFurniture(_owner, theme, []);
                HavenBagStore.SetShared(_owner, HavenBagStore.SharedWithFriends);
                await MerkasakoHandler.SendFurnitureAsync(guest.Session);
                Assert.Empty(await guest.Next(Op.Jbu));
                Assert.Equal(Convert.FromHexString("0801"), await guest.Next(Op.Jaz));
            }
            finally { HavenBagStore.SaveFurniture(_owner, theme, []); }
        }

        [Fact]
        public void A_bag_is_open_to_mutual_friends_once_shared_with_them()
        {
            Assert.True(_owner > 0 && _visitor > 0);
            Assert.NotNull(MerkasakoHandler.WhyNotVisit(_visitor, VisitorAccount, _owner));

            Contacts.Add(OwnerAccount, VisitorAccount, Contacts.Contact);
            Contacts.Add(VisitorAccount, OwnerAccount, Contacts.Contact);
            Assert.NotNull(MerkasakoHandler.WhyNotVisit(_visitor, VisitorAccount, _owner));   // not shared yet

            HavenBagStore.SetShared(_owner, HavenBagStore.SharedWithGuild);
            Assert.NotNull(MerkasakoHandler.WhyNotVisit(_visitor, VisitorAccount, _owner));   // the guild's, and none
            HavenBagStore.SetShared(_owner, HavenBagStore.SharedWithFriends | HavenBagStore.SharedWithGuild);
            Assert.Equal(3, HavenBagStore.SharedOf(_owner));
            Assert.Null(MerkasakoHandler.WhyNotVisit(_visitor, VisitorAccount, _owner));

            Contacts.Remove(OwnerAccount, VisitorAccount, Contacts.Contact);
            Assert.NotNull(MerkasakoHandler.WhyNotVisit(_visitor, VisitorAccount, _owner));   // friends no more
        }

        [Fact]
        public async Task The_visitor_is_in_the_owner_s_bag_and_only_its_people_see_him()
        {
            if (!MapManager.WalkableCells.ContainsKey(Jail.MapId)) MapManager.Initialize();
            Merkasako.Initialize();
            long bagMap = Merkasako.MapOfTheme(HavenBagStore.ThemeOfRoom(_owner, HavenBagStore.CurrentRoom(_owner)));
            if (bagMap == 0 || MapManager.GetMapInfo(bagMap) == null) return;   // no client data

            Contacts.Add(OwnerAccount, VisitorAccount, Contacts.Contact);
            Contacts.Add(VisitorAccount, OwnerAccount, Contacts.Contact);
            HavenBagStore.SetShared(_owner, HavenBagStore.SharedWithFriends);

            const long street = Street;
            await using var host = await ClientPipe.OpenAsync(OwnerAccount, _owner, street, "Anfitrion-Saco");
            await using var guest = await ClientPipe.OpenAsync(VisitorAccount, _visitor, street, "Visita-Saco");
            host.Session.State.CharacterLevel = 50;
            guest.Session.State.CharacterLevel = 50;

            using (SessionContext.Push(host.Session))
                await MerkasakoHandler.EnterFromOutsideAsync(host.Session, 0);
            Assert.Equal(bagMap, host.Session.State.MapId);
            Assert.Equal(0, host.Session.State.HavenBagOwnerId);

            using (SessionContext.Push(guest.Session))
                await MerkasakoHandler.EnterFromOutsideAsync(guest.Session, _owner);
            Assert.Equal(bagMap, guest.Session.State.MapId);
            Assert.Equal(_owner, guest.Session.State.HavenBagOwnerId);
            Assert.Equal(_owner, MerkasakoHandler.BagOwnerOf(guest.Session.State));

            using (SessionContext.Push(host.Session))
                Assert.Contains(SessionRegistry.OnMap(bagMap), s => s.CharacterId == _visitor);

            // Someone in his own bag of the same theme sees neither of them.
            await using var stranger = await ClientPipe.OpenAsync(8_960_000_003, 8_960_000_103, bagMap, "Otro-Saco");
            using (SessionContext.Push(stranger.Session))
                Assert.DoesNotContain(SessionRegistry.OnMap(bagMap), s => s.CharacterId == _owner || s.CharacterId == _visitor);

            // Not his chest, nor his furniture to place, nor his rooms.
            using (SessionContext.Push(guest.Session))
            {
                await MerkasakoHandler.OpenEditorAsync(guest.Session);
                Assert.False(guest.Session.State.IsHavenBagEditing);
            }

            // The button again: out, where he came from, and no longer the owner's guest.
            using (SessionContext.Push(guest.Session))
                await MerkasakoHandler.EnterFromOutsideAsync(guest.Session, 0);
            Assert.Equal(street, guest.Session.State.MapId);
            Assert.Equal(0, guest.Session.State.HavenBagOwnerId);
        }

        /// <summary>
        /// «Invitar a mi merkasako» (jbb) → the guest's jbh; his yes (jas) → the host's jat and the guest
        /// in the host's bag, shared or not; «Expulsar» (jay) → the guest out, told 0/627.
        /// </summary>
        [Fact]
        public async Task An_invited_guest_comes_in_and_can_be_put_out()
        {
            if (!MapManager.WalkableCells.ContainsKey(Jail.MapId)) MapManager.Initialize();
            Merkasako.Initialize();
            MerkasakoHandler.ForgetInvitations();
            long bagMap = Merkasako.MapOfTheme(HavenBagStore.ThemeOfRoom(_owner, HavenBagStore.CurrentRoom(_owner)));
            Assert.NotNull(MapManager.GetMapInfo(bagMap));

            const long street = Street;
            await using var host = await ClientPipe.OpenAsync(OwnerAccount, _owner, street, "Anfitrion-Saco");
            await using var guest = await ClientPipe.OpenAsync(VisitorAccount, _visitor, street, "Visita-Saco");
            host.Session.State.CharacterLevel = guest.Session.State.CharacterLevel = 50;

            var invite = new Game.HavenBagInvitationRequest(_visitor);
            var hostEntry = new GameEntryService(host.Session, new GameEntryBackend());
            var guestEntry = new GameEntryService(guest.Session, new GameEntryBackend());
            await host.DispatchAsync(invite, hostEntry, -17);
            var offered = await guest.NextEvent<Game.HavenBagInvitationEvent>();
            Assert.Equal(_owner, offered.Host.Id);
            Assert.Equal(MerkasakoHandler.InvitationSeconds, offered.AnswerSeconds);

            await host.DispatchAsync(invite, hostEntry);
            Assert.Equal(477, (await host.NextEvent<Game.TextInformationEvent>()).MessageId);
            await guest.DispatchAsync(new Game.HavenBagInvitationAnswerRequest(false), guestEntry);
            var declined = await host.NextEvent<Game.HavenBagInvitationAnswerEvent>();
            Assert.Equal(_visitor, declined.Guest.Id);
            Assert.False(declined.Accepted);
            Assert.Equal(street, guest.Session.MapId);

            await host.DispatchAsync(invite, hostEntry);
            Assert.Equal(_owner, (await guest.NextEvent<Game.HavenBagInvitationEvent>()).Host.Id);
            await guest.DispatchAsync(new Game.HavenBagInvitationAnswerRequest(true), guestEntry);
            var accepted = await host.NextEvent<Game.HavenBagInvitationAnswerEvent>();
            Assert.Equal(_visitor, accepted.Guest.Id);
            Assert.True(accepted.Accepted);
            Assert.Equal(bagMap, guest.Session.State.MapId);
            Assert.Equal(_owner, guest.Session.State.HavenBagOwnerId);   // in, though the bag is shared with nobody

            using (SessionContext.Push(host.Session))
                await host.DispatchAsync(new Game.HavenBagKickRequest(_visitor), new(host.Session, new GameEntryBackend()));
            Assert.Equal(street, guest.Session.State.MapId);
            Assert.Equal(0, guest.Session.State.HavenBagOwnerId);
        }

        [Fact]
        public async Task Kicking_a_visitor_returns_only_that_guest_and_notifies_both_sessions()
        {
            if (!MapManager.WalkableCells.ContainsKey(Jail.MapId)) MapManager.Initialize();
            Merkasako.Initialize();
            long bag = Merkasako.MapOfTheme(Merkasako.DefaultTheme);
            const long street = Street;
            await using var host = await ClientPipe.OpenAsync(OwnerAccount, _owner, bag, "Host");
            await using var guest = await ClientPipe.OpenAsync(VisitorAccount, _visitor, bag, "Guest");
            guest.Session.State.HavenBagEntryMapId = street;
            var entry = new GameEntryService(host.Session, new GameEntryBackend());
            var kick = new Game.HavenBagKickRequest(_visitor);
            guest.Session.State.HavenBagOwnerId = _owner + 100;
            await host.DispatchAsync(kick, entry);
            Assert.Equal(bag, guest.Session.MapId);
            guest.Session.State.HavenBagOwnerId = _owner;
            await host.DispatchAsync(kick, entry);
            Assert.Equal(bag, host.Session.MapId);
            Assert.Equal(street, guest.Session.MapId);
            Assert.Equal(0, guest.Session.State.HavenBagOwnerId);
            Assert.Equal(_visitor, (await host.NextEvent<Game.ContextRemoveElementEvent>()).ElementId);
            Assert.Equal(628, (await host.NextEvent<Game.TextInformationEvent>()).MessageId);
            await guest.NextEvent<Game.MapChangeOrientationEvent>();
            await guest.NextEvent<Game.ContextDestroyEvent>();
            await guest.NextEvent<Game.ContextCreationEvent>();
            Assert.Equal(street, (await guest.NextEvent<Game.MapCurrentEvent>()).MapId);
            await guest.NextEvent<Game.TimeEvent>();
            await guest.NextEvent<Game.ZaapKnownListEvent>();
            Assert.Equal(627, (await guest.NextEvent<Game.TextInformationEvent>()).MessageId);
        }

        [Fact]
        public async Task Under_level_ten_there_is_no_bag()
        {
            await using var low = await ClientPipe.OpenAsync(8_960_000_004, 8_960_000_104, 191105026, "Bajo-Saco");
            low.Session.State.CharacterLevel = MerkasakoHandler.MinimumLevel - 1;
            using (SessionContext.Push(low.Session))
                await low.DispatchAsync(new Game.HavenBagEnterRequest(0), new(low.Session, new GameEntryBackend()));

            var notice = await low.NextEvent<Game.TextInformationEvent>();
            Assert.Equal((Game.TextInformationType.TextInformationError, 468), (notice.MessageType, notice.MessageId));
            Assert.False(Merkasako.IsHavenBag(low.Session.State.MapId));
        }

        /// <summary>The friends' and the guild's lists show the «Visitar» button from the share.</summary>
        [Fact]
        public void The_guild_list_carries_the_bag_open_to_the_guild()
        {
            var member = new GuildStore.Member { CharacterId = _owner, Rank = 1 };
            Jondo.Unity.Protocol.Game.GuildMember Entry()
            {
                var row = Assert.Single(GuildRosterMessages.Live.Snapshot(new[] { member }).Members);
                var basic = Assert.IsType<Jondo.Unity.Protocol.Game.CharacterComplementCaseCharacterBasicInformation>(row.ComplementCase).Value;
                return Assert.IsType<Jondo.Unity.Protocol.Game.CharacterBasicInformationComplementCaseSocialMember>(basic.ComplementCase).Value.GuildMember!;
            }

            HavenBagStore.SetShared(_owner, HavenBagStore.SharedWithFriends);
            Assert.False(Entry().HavenBagShared);
            HavenBagStore.SetShared(_owner, HavenBagStore.SharedWithGuild);
            Assert.True(Entry().HavenBagShared);
        }
    }
}
