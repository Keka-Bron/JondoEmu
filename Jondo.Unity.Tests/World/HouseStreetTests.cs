using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// A house whose door crosses a map edge: Astrub's small house, door 514820, stands on
    /// 188743683 ([1,-19]) and on 188744195 ([2,-19]). It is one house, kept under the lower map,
    /// and its owner bought it at one of the two doors: from every room inside, from the door and
    /// in his lists it is the same house, with the same rooms, chests, codes and place.
    /// </summary>
    /// <remarks>In the MapManager collection, as every test that loads the maps and the houses.</remarks>
    [Collection("MapManager")]
    public class HouseStreetTests
    {
        private const int DoorElement = 514820;
        private const long KeptUnder = 188743683, BoughtAt = 188744195;
        private const long Hall = 192021505, SecondRoom = 191889409;

        private static bool Load()
        {
            if (!MapManager.WalkableCells.ContainsKey(Hall)) MapManager.Initialize();
            Interactives.Initialize();
            Houses.Initialize();
            InteractiveRegistry.Initialize();
            return Houses.TryGetDoor(BoughtAt, DoorElement, out var door) && door.IsOwnable
                && Houses.CanonicalMapOf(BoughtAt, DoorElement) == KeptUnder
                && door.InteriorMapId == Hall && Houses.HallOf(SecondRoom) == Hall;
        }

        private static RegisteredInteractive DoorOf(Houses.Door door)
        {
            var interactive = new RegisteredInteractive(door.MapId, new Interactives.Element(door.ElementId, door.Cell, door.Gfx), Houses.DoorType);
            foreach (int skill in Houses.OwnableDoorSkills)
                interactive.Add(InteractiveActionKind.HouseDoor, skill, HouseHandler.DoorSkillInstance(door.ElementId, skill));
            return interactive;
        }

        private static InteractiveAction Skill(RegisteredInteractive interactive, int skill)
            => interactive.Actions.Single(a => a.SkillId == skill);

        /// <summary>Whatever a developer's base keeps on the house is put aside for the test and put back after it.</summary>
        private static List<(string Table, object?[] Row)> Save()
        {
            HouseStore.Of(KeptUnder, DoorElement, Houses.FirstInstance);   // the tables
            StorageStacks.EnsureTables();
            var saved = new List<(string, object?[])>();
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            foreach (long map in new[] { KeptUnder, BoughtAt })
            {
                foreach (var (table, where) in new[]
                {
                    ("Houses", "MapId = $m AND ElementId = $e"),
                    ("HouseChestCodes", "MapId = $m AND ElementId = $e"),
                    ("StorageItems", "substr(Storage, 1, length($p)) = $p"),
                })
                {
                    using var read = connection.CreateCommand();
                    read.CommandText = $"SELECT * FROM {table} WHERE {where};";
                    read.Parameters.AddWithValue("$m", map);
                    read.Parameters.AddWithValue("$e", DoorElement);
                    read.Parameters.AddWithValue("$p", $"house:{map}:{DoorElement}");
                    using var reader = read.ExecuteReader();
                    while (reader.Read())
                    {
                        var row = new object?[reader.FieldCount];
                        reader.GetValues(row!);
                        saved.Add((table, row));
                    }
                }
            }
            return saved;
        }

        private static void Forget()
        {
            HouseStore.Forget(KeptUnder, DoorElement);
            HouseStore.Forget(BoughtAt, DoorElement);
        }

        private static void Restore(List<(string Table, object?[] Row)> saved)
        {
            Forget();
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            foreach (var (table, row) in saved)
            {
                using var insert = connection.CreateCommand();
                insert.CommandText = $"INSERT INTO {table} VALUES ({string.Join(", ", row.Select((_, i) => "$v" + i))});";
                for (int i = 0; i < row.Length; i++) insert.Parameters.AddWithValue("$v" + i, row[i] ?? System.DBNull.Value);
                insert.ExecuteNonQuery();
            }
        }

        private sealed class RecordingCodec : IGameCodec
        {
            internal readonly List<GameFrame> Frames = [];
            public byte[] Encode(GameFrame frame)
            {
                lock (Frames) Frames.Add(frame);
                return new GameCodec().Encode(frame);
            }
            public GameFrame Decode(System.ReadOnlySpan<byte> packet) => throw new System.InvalidOperationException("Not decoded here.");
            internal T[] All<T>() { lock (Frames) return Frames.Select(f => f.Content).OfType<T>().ToArray(); }
        }

        private static MapExtendedCoordinates ListedAt(HouseAccountEvent list)
            => Assert.IsType<HouseInformationCaseHouseAccount>(Assert.Single(list.Houses).InformationCase).Value.Coordinates;

        [Fact]
        public async Task A_house_bought_at_its_second_door_is_the_same_house_from_every_room()
        {
            if (!Load()) return;
            Assert.True(Houses.TryGetDoor(BoughtAt, DoorElement, out var door));
            var street = MapManager.GetMapInfo(BoughtAt)!;
            int houseId = Houses.HouseIdOf(BoughtAt, DoorElement);
            Assert.Equal(houseId, Houses.HouseIdOf(KeptUnder, DoorElement));

            const long account = 8_840_000_151, character = 8_840_100_151;
            var saved = Save();
            Forget();
            var codec = new RecordingCodec();
            await using var pipe = await ClientPipe.OpenAsync(account, character, BoughtAt, "Owner", codec);
            var session = pipe.Session;
            var state = session.State;
            state.Kamas = door.Price + 1_000_000;
            try
            {
                // ── Bought from the street door of [2,-19].
                var interactive = DoorOf(door);
                using (SessionContext.Push(session))
                    await HouseHandler.UseDoorAsync(session, interactive, Skill(interactive, Houses.BuySkill), Houses.FirstInstance);
                Assert.True(await HouseHandler.ConfirmPurchaseAsync(session, door.Price));

                var bought = HouseStore.Of(BoughtAt, DoorElement, Houses.FirstInstance);
                Assert.Equal(account, bought.AccountId);
                Assert.Equal(KeptUnder, bought.MapId);          // one key, whichever door
                Assert.Equal(BoughtAt, bought.Street);          // placed where it was bought
                Assert.Equal(account, HouseStore.Of(KeptUnder, DoorElement, Houses.FirstInstance).AccountId);
                var listed = ListedAt(codec.All<HouseAccountEvent>().Last());
                Assert.Equal((BoughtAt, street.PosX, street.PosY), (listed.MapId, listed.WorldX, listed.WorldY));

                // ── In, and up to the second room: the same house as from the hall.
                using (SessionContext.Push(session))
                    await HouseHandler.UseDoorAsync(session, interactive, Skill(interactive, Houses.EnterSkill), Houses.FirstInstance);
                Assert.Equal(Hall, state.MapId);
                var fromTheHall = HouseHandler.HouseOf(state);
                Assert.Equal((KeptUnder, DoorElement, Houses.FirstInstance), fromTheHall);
                state.MapId = SecondRoom;
                Assert.Equal(fromTheHall, HouseHandler.HouseOf(state));

                // «MI CASA» > «Vender» reads the inside of the house: its place, rooms and chests,
                // as the door's window and the account list say them.
                var inside = MapHouseMessages.Inside(session);
                Assert.NotNull(inside);
                Assert.Equal(houseId, inside!.CurrentHouse.HouseId);
                var here = Assert.IsType<HouseInformationCaseHouseInside>(inside.CurrentHouse.InformationCase).Value;
                Assert.Equal(new MapCoordinates(street.PosX, street.PosY), here.Coordinates);
                Assert.Equal(door.Rooms, here.HouseInformation.RoomsCount);
                Assert.True(here.HouseInformation.RoomsCount > 0);
                Assert.Equal(Houses.ChestCountOf(Hall), here.HouseInformation.ChestsCount);
                Assert.True(here.HouseInformation.ChestsCount > 0);

                // ── A chest code set in the second room is the house's, found from either door.
                var (room, chest) = new[] { SecondRoom, Hall }
                    .SelectMany(m => Houses.ChestsIn(m).Select(c => (Room: m, Id: c.Id))).First();
                state.MapId = room;
                var chestInteractive = InteractiveRegistry.OnMap(room).Single(i => i.Element.Id == chest);
                await HouseHandler.UseChestAsync(session, chestInteractive, Skill(chestInteractive, Houses.ChestLockSkill));
                Assert.Equal(HouseHandler.DialogKind.ChestCode, state.HouseDialog!.Kind);
                Assert.True(await HouseHandler.ChangeCodeAsync(session, "4321"));
                Assert.Equal("4321", HouseStore.ChestCodeOf(BoughtAt, DoorElement, Houses.FirstInstance, chest));
                Assert.Equal("4321", HouseStore.ChestCodeOf(KeptUnder, DoorElement, Houses.FirstInstance, chest));

                // ── Sold from inside (jan f4): no door window, the house he stands in.
                state.MapId = SecondRoom;
                Assert.False(await HouseHandler.SetSaleAsync(session, 2_000_000, true, Houses.FirstInstance));   // not inside: nothing
                int lists = codec.All<HouseAccountEvent>().Length;
                Assert.True(await HouseHandler.SetSaleAsync(session, 2_000_000, true, Houses.FirstInstance, isInside: true));
                Assert.Equal(2_000_000, HouseStore.Of(BoughtAt, DoorElement, Houses.FirstInstance).Price);
                Assert.Equal(new HouseSellingUpdateEvent(houseId, 2_000_000, Houses.FirstInstance), codec.All<HouseSellingUpdateEvent>().Last());
                // The client names the house of that message by the account list sent with it: [2,-19].
                var afterSale = codec.All<HouseAccountEvent>();
                Assert.Equal(lists + 1, afterSale.Length);
                listed = ListedAt(afterSale.Last());
                Assert.Equal((BoughtAt, street.PosX, street.PosY), (listed.MapId, listed.WorldX, listed.WorldY));

                // ── And taken off sale from inside.
                Assert.True(await HouseHandler.SetSaleAsync(session, 0, false, Houses.FirstInstance, isInside: true));
                Assert.Equal(0, HouseStore.Of(KeptUnder, DoorElement, Houses.FirstInstance).Price);
                Assert.Equal(new HouseSellingUpdateEvent(houseId, 0, Houses.FirstInstance), codec.All<HouseSellingUpdateEvent>().Last());
                listed = ListedAt(codec.All<HouseAccountEvent>().Last());
                Assert.Equal(BoughtAt, listed.MapId);

                // Another copy is not his to sell from in here.
                Assert.False(await HouseHandler.SetSaleAsync(session, 2_000_000, true, Houses.FirstInstance + 1, isInside: true));
            }
            finally
            {
                Restore(saved);
            }
        }

        /// <summary>
        /// A house saved before a door was one house, under the door map it was bought at: it moves
        /// to the map it is kept under with its code and its chest codes, and that door map stays
        /// as its street.
        /// </summary>
        [Fact]
        public void A_house_saved_under_its_second_door_moves_and_keeps_its_street()
        {
            if (!Load()) return;
            const long account = 8_840_000_152;
            const int chest = 514823;
            var saved = Save();
            Forget();
            try
            {
                using (var connection = new SqliteConnection(DatabaseManager.WorldConnectionString))
                {
                    connection.Open();
                    using var insert = connection.CreateCommand();
                    insert.CommandText = @"
                        INSERT INTO Houses (MapId, ElementId, Instance, AccountId, Price, AccessCode) VALUES ($m, $e, 1, $a, 0, '1234');
                        INSERT INTO HouseChestCodes (MapId, ElementId, Instance, ChestElementId, Code) VALUES ($m, $e, 1, $c, '9876');";
                    insert.Parameters.AddWithValue("$m", BoughtAt);
                    insert.Parameters.AddWithValue("$e", DoorElement);
                    insert.Parameters.AddWithValue("$a", account);
                    insert.Parameters.AddWithValue("$c", chest);
                    insert.ExecuteNonQuery();
                }

                HouseStore.Initialize();

                var house = HouseStore.Of(BoughtAt, DoorElement, Houses.FirstInstance);
                Assert.Equal(KeptUnder, house.MapId);
                Assert.Equal(account, house.AccountId);
                Assert.Equal("1234", house.AccessCode);
                Assert.Equal(BoughtAt, house.StreetMapId);
                Assert.Equal(BoughtAt, house.Street);
                Assert.Equal("9876", HouseStore.ChestCodeOf(KeptUnder, DoorElement, Houses.FirstInstance, chest));
                Assert.Contains(HouseStore.OwnedBy(account), h => h.MapId == KeptUnder && h.ElementId == DoorElement);
            }
            finally
            {
                Restore(saved);
            }
        }
    }
}
