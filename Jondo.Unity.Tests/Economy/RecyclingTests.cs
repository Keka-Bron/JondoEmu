using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Economy
{
    /// <summary>
    /// Recycling and the alliance's nugget pot: the client's reckoning, the neutral prism, a tax
    /// collector's collection shared with the pot, and the pot handed out into the banks.
    /// </summary>
    [Collection("forgemagic")]
    public sealed class RecyclingTests
    {
        /// <summary>A resource worth nuggets, favoured in subarea 103.</summary>
        internal const int Resource = 274;

        /// <summary>A resource only bosses drop.</summary>
        internal const int BossDrop = 840;

        /// <summary>A recipe of two base resources: 1673 ×1 and 377 ×3.</summary>
        private const int Crafted = 49;

        private const long CharacterA = 8_930_100_001, AccountA = 8_930_000_001;

        public RecyclingTests()
        {
            if (RecipeManager.Count == 0) RecipeManager.Initialize();
            if (MapManager.GetMapInfo(RecycleHandler.PrismMap) == null) MapManager.Initialize();
            Recycling.Forget();
        }

        internal static double Worth(int gid)
        {
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT json_extract(Data, '$.recyclingNuggets') FROM ItemTemplates WHERE Id = $id;";
            command.Parameters.AddWithValue("$id", gid);
            return Convert.ToDouble(command.ExecuteScalar());
        }

        internal static void ClearBag(long character)
        {
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM CharacterItems WHERE CharacterId = $c;";
            command.Parameters.AddWithValue("$c", character);
            command.ExecuteNonQuery();
        }


        internal static long Var(byte[] body, int field)
            => ProtoMessage.Parse(body).Fields.FirstOrDefault(f => f.FieldNumber == field && f.WireType == 0)?.VarIntValue ?? 0;

        internal static async Task<byte[]> Until(ClientPipe pipe, string opcode)
        {
            while (true)
            {
                var (got, body) = await pipe.NextAny();
                if (got == opcode) return body;
            }
        }

        [Fact]
        public void Nuggets_are_reckoned_as_the_client_estimates_them()
        {
            double resource = Worth(Resource);
            Assert.True(resource > 0);
            Assert.Equal(10 * resource, Recycling.NuggetsOf(Resource, 10, 0), 9);
            // In a subarea it is favoured in: ×1.5.
            Assert.Equal(1.5 * Recycling.NuggetsOf(Resource, 10, 0), Recycling.NuggetsOf(Resource, 10, 103), 9);
            // Only bosses drop it: ×3.
            Assert.Equal(3 * Worth(BossDrop), Recycling.NuggetsOf(BossDrop, 1, 0), 9);
            // An item with a recipe breaks into its base resources, ×1.5.
            Assert.Equal(1.5 * 2 * (1 * Worth(1673) + 3 * Worth(377)), Recycling.NuggetsOf(Crafted, 2, 0), 9);

            Assert.Equal(1.0, Recycling.AdjacencyBonus(0, 0));
            Assert.Equal(1.125, Recycling.AdjacencyBonus(1, 3));
            Assert.Equal((5L, 5L), Recycling.Split(10.9, 50, 50, 1.0));
            // Rounded as the window's total is (Math.Round): 4.3 at 60 % is 2.58, shown and given as 3.
            Assert.Equal((3L, 0L), Recycling.Split(4.3, 60, 0, 1.0));
            Assert.Equal((2L, 2L), Recycling.Split(4.2, 50, 50, 1.0));
        }

        [Fact]
        public async Task The_neutral_prism_turns_resources_into_nuggets_for_the_player()
        {
            ClearBag(CharacterA);
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(AccountA, CharacterA, RecycleHandler.PrismMap, "Recicla");
                using (SessionContext.Push(pipe.Session))
                {
                    Equipment.LoadFrom(pipe.Session);

                    // Under level 50: «No cumples los requisitos».
                    pipe.Session.State.CharacterLevel = 40;
                    await RecycleHandler.OpenAtPrismAsync(pipe.Session, RecycleHandler.PrismElement, RecycleHandler.RecycleSkill);
                    await pipe.NextEvent<InteractiveUsedEvent>();
                    Assert.Equal(RecycleHandler.NotAllowed, (await pipe.NextEvent<TextInformationEvent>()).MessageId);
                    Assert.Null(pipe.Session.State.Workshop);

                    pipe.Session.State.CharacterLevel = 60;
                    var stack = Equipment.Create(pipe.Session, Resource, 20, Array.Empty<Equipment.ItemEffect>())!;
                    await RecycleHandler.OpenAtPrismAsync(pipe.Session, RecycleHandler.PrismElement, RecycleHandler.RecycleSkill);
                    await pipe.NextEvent<InteractiveUsedEvent>();
                    // 60 % to the player, none to his alliance: the 40 % left is destroyed (update 3.3).
                    var opened = await pipe.NextEvent<ExchangeRecycleStartedEvent>();
                    Assert.Equal((60, 0), (opened.PercentToPlayer, opened.PercentToAlliance));
                    Assert.Empty(opened.Items);
                    Assert.Empty(opened.AdjacentSubareasPossessed);
                    Assert.Empty(opened.AdjacentSubareasNotPossessed);

                    int uid = checked((int)stack.Uid);
                    await pipe.DispatchAsync(new ExchangeObjectMoveRequest(8, uid), uid: -5);
                    var added = await pipe.NextEvent<ExchangeObjectsAddedEvent>();
                    Assert.Equal(8, Assert.Single(added.Objects).Item.Quantity);
                    Assert.False(added.Remote);
#if !JONDO_MODERN_PROTOCOL
                    Assert.Null(added.FmPower);
#endif
                    await pipe.TheMoveIsAnsweredAsync(-5);
                    await pipe.DispatchAsync(new ExchangeObjectMoveRequest(12, uid));
                    Assert.Equal(20, Assert.Single((await pipe.NextEvent<ExchangeObjectsModifiedEvent>()).Objects).Item.Quantity);
                    await pipe.TheMoveIsAnsweredAsync();
                    await pipe.DispatchAsync(new ExchangeReadyRequest(false));
                    Assert.False(pipe.FromServer.DataAvailable);
                    Assert.Single(pipe.Session.State.Workshop!.Slots);

                    double whole = Recycling.NuggetsOf(Resource, 20, MapManager.GetMapInfo(RecycleHandler.PrismMap)!.SubAreaId);
                    long expected = Recycling.Split(whole, RecycleHandler.NeutralPrismShare, 0, 1.0).Player;
                    Assert.True(expected > 0 && expected < whole, $"{expected} of {whole}");
                    await pipe.DispatchAsync(new ExchangeReadyRequest(true));
                    await pipe.Until<InventoryWeightEvent>();
                    Assert.Equal(new RecycleResultEvent(0, (int)expected), await pipe.NextEvent<RecycleResultEvent>());
                    var notice = await pipe.NextEvent<TextInformationEvent>();
                    Assert.Equal(RecycleHandler.Recycled, notice.MessageId);
                    Assert.Equal(new[] { expected.ToString(), Recycling.Nugget.ToString() }, notice.Parameters);

                    Assert.Null(Equipment.ByUid(pipe.Session, stack.Uid));
                    Assert.Equal(expected, Equipment.All(pipe.Session).Where(i => i.Template == Recycling.Nugget).Sum(i => i.Quantity));
                }
            }
            finally
            {
                ClearBag(CharacterA);
            }
        }
    }

    /// <summary>
    /// A tax collector's collection recycled half for the pot, and the pot handed out. Among the
    /// alliance tests: it points the alliances at a base of its own.
    /// </summary>
    [Collection("alliances")]
    public sealed class AllianceNuggetsTests : IDisposable
    {
        private const int Resource = RecyclingTests.Resource, BossDrop = RecyclingTests.BossDrop;
        private const long CharacterA = 8_930_100_011, AccountA = 8_930_000_011;
        private readonly string _alliances;

        public AllianceNuggetsTests()
        {
            if (RecipeManager.Count == 0) RecipeManager.Initialize();
            Recycling.Forget();
            _alliances = Path.Combine(Path.GetTempPath(), $"jondo-pepitas-{Guid.NewGuid():N}.db");
            AllianceStore.ConnectionStringOverride = $"Data Source={_alliances}";
        }

        public void Dispose()
        {
            AllianceStore.ConnectionStringOverride = null;
            TestDatabases.ReleasePool(_alliances);
            try { File.Delete(_alliances); } catch (IOException) { }
        }

        private static void ClearBag(long character) => RecyclingTests.ClearBag(character);

        [Fact]
        public void A_failed_prism_debit_rolls_back_the_whole_withdrawal()
        {
            const long owner = 8_930_500_071, prism = 8_930_600_071;
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            AllianceNuggets.Add(owner, 5);
            AllianceNuggets.Collect(owner, 10, new[] { (prism, 1) });
            try
            {
                command.CommandText = $"CREATE TRIGGER fail_nugget_71 BEFORE UPDATE ON PrismNuggets " +
                    $"WHEN OLD.PrismId = {prism} BEGIN SELECT RAISE(ABORT, 'test debit'); END;";
                command.ExecuteNonQuery();
                Assert.False(AllianceNuggets.TryTake(owner, 12));
                Assert.Equal(15, AllianceNuggets.PotOf(owner));
                Assert.Equal(10, AllianceNuggets.RetainedIn(prism));
            }
            finally
            {
                command.CommandText = "DROP TRIGGER IF EXISTS fail_nugget_71;";
                command.ExecuteNonQuery();
                AllianceNuggets.TakeRetained(prism);
                AllianceNuggets.TryTake(owner, AllianceNuggets.PotOf(owner));
            }
        }

        /// <summary>
        /// The alliance's share kept in its prisms by their zones' levels -- the rounding's leftover
        /// to the highest --, taken out loose ones first then prism by prism, and a prism's held
        /// nuggets shared at its war's end: half to the winner, half to the dominant.
        /// </summary>
        [Fact]
        public void The_share_goes_to_the_prisms_and_a_war_shares_it_out()
        {
            const long Alliance = 8_930_500_001, Other = 8_930_500_002;
            const long Low = 8_930_600_001, High = 8_930_600_002;
            void Empty()
            {
                AllianceNuggets.TakeRetained(Low);
                AllianceNuggets.TakeRetained(High);
                foreach (long id in new[] { Alliance, Other }) AllianceNuggets.TryTake(id, AllianceNuggets.PotOf(id));
            }
            Empty();
            try
            {
                AllianceNuggets.Collect(Alliance, 101, new[] { (Low, 50), (High, 150) });
                Assert.Equal(25, AllianceNuggets.RetainedIn(Low));
                Assert.Equal(76, AllianceNuggets.RetainedIn(High));
                Assert.Equal(101, AllianceNuggets.PotOf(Alliance));

                Assert.False(AllianceNuggets.TryTake(Alliance, 102));
                Assert.True(AllianceNuggets.TryTake(Alliance, 30));
                Assert.Equal(0, AllianceNuggets.RetainedIn(Low));
                Assert.Equal(71, AllianceNuggets.RetainedIn(High));

                var (toWinner, toDominant) = AllianceNuggets.ShareOutAfterWar(High, Other, Alliance);
                Assert.Equal((36L, 35L), (toWinner, toDominant));
                Assert.Equal(0, AllianceNuggets.RetainedIn(High));
                Assert.Equal(36, AllianceNuggets.PotOf(Other));
                Assert.Equal(35, AllianceNuggets.PotOf(Alliance));

                // Without prisms it stays loose; a war with nobody else gives the winner all.
                AllianceNuggets.Collect(Other, 4, System.Array.Empty<(long, int)>());
                Assert.Equal(40, AllianceNuggets.PotOf(Other));
                AllianceNuggets.Collect(Alliance, 10, new[] { (Low, 1) });
                Assert.Equal((10L, 0L), AllianceNuggets.ShareOutAfterWar(Low, Alliance, 0));
            }
            finally
            {
                Empty();
            }
        }

        [Fact]
        public async Task A_tax_collector_shares_with_the_pot_which_is_handed_out_into_the_banks()
        {
            long characterB = DatabaseManager.CreateCharacter(8_930_000_002, 1, "Pepitero-Dos", 8, 0, 1,
                new long[] { -1, -1, -1, -1, -1 }, 191105026, 60, 0, 0, Array.Empty<(int, int)>());
            Assert.True(characterB > 0);
            ClearBag(CharacterA);
            try
            {
                var alliance = AllianceStore.Create(CharacterA, "Los Pepiteros", "PEP", 1, 2, 3, 0, 4);
                AllianceStore.Join(characterB, alliance.Id, rank: 3);
                AllianceNuggets.TryTake(alliance.Id, AllianceNuggets.PotOf(alliance.Id));
                Assert.Equal(0, AllianceNuggets.PotOf(alliance.Id));

                await using var a = await ClientPipe.OpenAsync(AccountA, CharacterA, 191105026, "Pepitero-Uno");
                await using var b = await ClientPipe.OpenAsync(8_930_000_002, characterB, 191105026, "Pepitero-Dos");
                long pot;
                using (SessionContext.Push(a.Session))
                {
                    Equipment.LoadFrom(a.Session);
                    const int subArea = 95;
                    Assert.True(await RecycleHandler.OpenForTaxCollectorAsync(a.Session, alliance.Id, subArea,
                        new[] { (Resource, 100), (BossDrop, 2) }));
                    var opened = await a.NextEvent<ExchangeRecycleStartedEvent>();
                    Assert.Equal(2, opened.Items.Count);
                    Assert.Equal((50, 50), (opened.PercentToPlayer, opened.PercentToAlliance));

                    // The boss drop is kept: out of the window, into the bag.
                    int loot = opened.Items.Single(l => l.Item.Gid == BossDrop).Item.Uid;
                    await a.DispatchAsync(new ExchangeObjectMoveRequest(-1, loot));
                    var left = Assert.Single((await a.Until<ExchangeObjectsModifiedEvent>()).Objects).Item;
                    Assert.Equal((loot, 1), (left.Uid, left.Quantity));
                    await a.TheMoveIsAnsweredAsync();
                    await a.DispatchAsync(new ExchangeObjectMoveRequest(-1, loot), uid: 12);
                    Assert.Equal(loot, (await a.Until<ExchangeObjectRemovedEvent>()).ObjectUid);
                    await a.TheMoveIsAnsweredAsync(12);
                    Assert.Equal(2, Equipment.All(a.Session).Where(i => i.Template == BossDrop).Sum(i => i.Quantity));

                    var session = a.Session.State.Workshop!.Recycle!;
                    var (player, toPot) = Recycling.Split(Recycling.NuggetsOf(Resource, 100, subArea), 50, 50, session.Bonus);
                    Assert.True(player > 0 && toPot > 0);
                    await a.DispatchAsync(new ExchangeReadyRequest(true));
                    Assert.Equal(new RecycleResultEvent((int)toPot, (int)player), await a.Until<RecycleResultEvent>());
                    var notice = await a.NextEvent<TextInformationEvent>();
                    Assert.Equal(RecycleHandler.RecycledWithPot, notice.MessageId);
                    Assert.Equal(new[] { player.ToString(), Recycling.Nugget.ToString(), toPot.ToString() }, notice.Parameters);
                    pot = AllianceNuggets.PotOf(alliance.Id);
                    Assert.Equal(toPot, pot);

                    // Closing: nothing left in the window, nothing more given.
                    await a.DispatchAsync(new DialogLeaveRequest());
                    await a.NextEvent<ExchangeLeaveEvent>();
                    Assert.Equal(2, Equipment.All(a.Session).Where(i => i.Template == BossDrop).Sum(i => i.Quantity));

                    // The pot, to the founder, who holds every right.
                    await a.DispatchAsync(new NuggetsListenStartRequest());
                    Assert.Equal(pot, (await a.NextEvent<AllianceNuggetsInformationEvent>()).Quantity);
                    await a.DispatchAsync(new AllianceNuggetsListenStopRequest());
                    Assert.False(a.FromServer.DataAvailable);
                }

                // Empty or overdrawn (including a sum larger than int32): just the unchanged balance.
                await a.DispatchAsync(new AllianceNuggetsDistributionRequest([]));
                Assert.Equal(pot, (await a.NextEvent<AllianceNuggetsInformationEvent>()).Quantity);
                await a.DispatchAsync(new AllianceNuggetsDistributionRequest([new(characterB, int.MaxValue), new(characterB, 1)]));
                Assert.Equal(pot, (await a.NextEvent<AllianceNuggetsInformationEvent>()).Quantity);
                Assert.False(b.FromServer.DataAvailable);

                // B's share is deposited; A is a synthetic member without a bank account and is refunded.
                AllianceNuggets.Add(alliance.Id, 7);
                Assert.Equal(0, AccountOnServer.OfCharacter(CharacterA).AccountId);
                await a.DispatchAsync(new AllianceNuggetsDistributionRequest([
                    new(CharacterA, 2), new(characterB, 5), new(characterB, -1), new(0, 7), new(CharacterA + 1, 1000)]), uid: -9);
                Assert.Equal(pot + 2, (await a.NextEvent<AllianceNuggetsInformationEvent>()).Quantity);
                Assert.Equal(pot + 2, AllianceNuggets.PotOf(alliance.Id));
                var bank = await b.NextEvent<TextInformationEvent>();
                Assert.Equal(RecycleHandler.SharedInBank, bank.MessageId);
                Assert.Equal(new[] { "Pepitero-Dos", "5", "Pepitero-Uno", "Los Pepiteros" }, bank.Parameters);
                Assert.Contains(Bank.ItemsOf(AccountOnServer.Main(8_930_000_002)), i => i.Gid == Recycling.Nugget && i.Quantity == 5);

                // B cannot see the balance until granted view-only rights.
                await b.DispatchAsync(new NuggetsListenStartRequest());
                Assert.False(b.FromServer.DataAvailable);
                var viewer = AllianceStore.CreateRank(alliance.Id, "Viewer", 1, afterRankId: 1);
                viewer.Rights = [AllianceData.SeeNuggets];
                AllianceStore.SaveRank(viewer);
                AllianceStore.SetRank(characterB, viewer.Id);
                await b.DispatchAsync(new NuggetsListenStartRequest());
                Assert.Equal(pot + 2, (await b.NextEvent<AllianceNuggetsInformationEvent>()).Quantity);
                await b.DispatchAsync(new AllianceNuggetsDistributionRequest([new(characterB, 1)]));
                await b.Quiet();
                Assert.Equal(pot + 2, AllianceNuggets.PotOf(alliance.Id));

                await b.DisposeAsync();
                await a.DispatchAsync(new AllianceNuggetsDistributionRequest([new(characterB, 1)]));
                Assert.Equal(pot + 1, (await a.NextEvent<AllianceNuggetsInformationEvent>()).Quantity);
                Assert.Contains(Bank.ItemsOf(AccountOnServer.OfCharacter(characterB)), i => i.Gid == Recycling.Nugget && i.Quantity == 6);
                await a.Quiet();
            }
            finally
            {
                ClearBag(CharacterA);
                DatabaseManager.DeleteCharacter(characterB, 8_930_000_002);
                using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "DELETE FROM BankItems WHERE AccountId = 8930000002;";
                try { command.ExecuteNonQuery(); } catch (SqliteException) { }
            }
        }
    }
}
