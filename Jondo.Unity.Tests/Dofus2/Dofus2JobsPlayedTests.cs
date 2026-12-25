using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using Jondo.Dofus2.Data;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Dofus2;
using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>The jobs as a client plays them: what it sends goes in by the world, and what it gets comes out of a socket.</summary>
public sealed class Dofus2JobsPlayedTests : IDisposable
{
    private const int Farmer = 28, SwordSmith = 11, SwordMagus = 44;
    private readonly List<Played> _players = [];

    /// <summary>A character that exists only for the test, and what its client has been sent.</summary>
    private sealed class Played : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly TcpClient _client = new();
        private readonly List<NetworkMessage> _got = [];
        public Dofus2Connection Connection { get; }
        public Dofus2Player Player { get; }

        public Played(int number)
        {
            _listener.Start();
            _client.Connect((IPEndPoint)_listener.LocalEndpoint);
            Connection = new Dofus2Connection(_listener.AcceptTcpClient(), "test");
            var character = new DbCharacter { Id = int.MaxValue - 100 - number, Name = "Crafter" + (char)('a' + number), Breed = 8, Level = 100 };
            Clean(character.Id);
            Player = Connection.Player = Dofus2World.Load(Connection, character);
            _ = ReadAsync();
        }

        private async Task ReadAsync()
        {
            var buffer = new byte[4 * 1024 * 1024];
            int filled = 0;
            try
            {
                while (await _client.GetStream().ReadAsync(buffer.AsMemory(filled)) is var read and > 0)
                {
                    filled += read;
                    var frames = new List<(ushort Id, byte[] Body)>();
                    int used = MessageFraming.Unpack(buffer.AsSpan(0, filled), frames);
                    buffer.AsSpan(used, filled - used).CopyTo(buffer);
                    filled -= used;
                    lock (_got) _got.AddRange(frames.Select(f => MessageFraming.Read(f.Id, f.Body)).OfType<NetworkMessage>());
                }
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException or SocketException) { }
        }

        public Task SayAsync(NetworkMessage message) => Dofus2World.HandleAsync(Connection, message);

        /// <summary>The next message of a kind; what came before it is forgotten.</summary>
        public async Task<T> GetAsync<T>(Func<T, bool>? which = null, int seconds = 15) where T : NetworkMessage
        {
            for (var until = DateTime.UtcNow.AddSeconds(seconds); DateTime.UtcNow < until; await Task.Delay(10))
                lock (_got)
                {
                    int index = _got.FindIndex(m => m is T one && (which is null || which(one)));
                    if (index < 0) continue;
                    var found = (T)_got[index];
                    _got.RemoveRange(0, index + 1);
                    return found;
                }
            lock (_got) throw new TimeoutException($"no {typeof(T).Name}; got {string.Join(", ", _got.Select(m => m.GetType().Name))}");
        }

        public async Task GoAsync(long map)
        {
            (Player.MapId, Player.CellId) = (map, Dofus2Maps.NearestWalkable(map, 280));
            await SayAsync(new MapInformationsRequestMessage { MapId = (uint)map });
        }

        public async Task<Dofus2Item> HoldAsync(int gid, int quantity)
        {
            Assert.True(await Dofus2Inventory.GiveAsync(Player, gid, quantity));
            return Player.Inventory.Last(i => i.Gid == gid);
        }

        public async Task WieldToolAsync(int job)
        {
            var tool = await HoldAsync(Dofus2JobData.Jobs[job].Tools.First(Dofus2Items.Exists), 1);
            tool.Position = Dofus2Jobs.WeaponSlot;
        }

        public Task UseAsync(Dofus2Interactives.Element element, int skill) => SayAsync(new InteractiveUseRequestMessage
        {
            ElemId = (uint)element.Id,
            SkillInstanceUid = (uint)Dofus2Interactives.SkillUid(element.Id, element.Skills.ToList().FindIndex(s => s.Skill == skill)),
        });

        public void Dispose()
        {
            Dofus2World.Leave(Connection);
            Connection.Close();
            _client.Dispose();
            _listener.Stop();
            Clean(Player.Character.Id);
        }

        private static void Clean(long id)
        {
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            foreach (string table in new[] { "Dofus2Items", "Dofus2Jobs", "Dofus2Progress" })
            {
                using var exists = connection.CreateCommand();
                exists.CommandText = $"SELECT COUNT(*) FROM sqlite_master WHERE name = '{table}';";
                if (Convert.ToInt32(exists.ExecuteScalar()) == 0) continue;
                using var delete = connection.CreateCommand();
                delete.CommandText = $"DELETE FROM {table} WHERE CharacterId = $id;";
                delete.Parameters.AddWithValue("$id", id);
                delete.ExecuteNonQuery();
            }
        }
    }

    private static bool Open()
    {
        if (Dofus2Maps.FindClient() is not { } client) return false;
        Dofus2Maps.Open(client);
        Dofus2Spells.Open(client);
        Dofus2Monsters.Open(client);
        Dofus2Items.Open(client);
        Dofus2Interactives.Open(client);
        Dofus2JobData.Open(client);
        Dofus2Quests.Open(client);
        Dofus2Npcs.Open(client);
        Dofus2Shops.Open();
        Forgemagic.Initialize();
        return true;
    }

    private Played Enter(int number)
    {
        var played = new Played(number);
        _players.Add(played);
        return played;
    }

    public void Dispose() => _players.ForEach(p => p.Dispose());

    private static IEnumerable<long> Maps() => D2oFile.Open(Path.Combine(Dofus2Maps.FindClient()!, "data", "common", "MapPositions.d2o"))
        .ReadAll().Select(p => Convert.ToInt64(p["id"])).Where(Dofus2Maps.Exists);

    /// <summary>The first map with something that offers a skill.</summary>
    private static (long Map, Dofus2Interactives.Element Element) Find(int skill) => Maps()
        .SelectMany(m => Dofus2Interactives.On(m).Where(e => e.Skills.Any(s => s.Skill == skill)).Select(e => (m, e))).First();

    private static (Dofus2Skill Skill, Dofus2Recipe Recipe) Certain(int job) => Dofus2JobData.SkillsOf(job)
        .Where(s => s.IsWorkshop && !s.IsSmithmagic && !s.IsCrushing)
        .SelectMany(s => s.Crafts.Select(g => (s, Dofus2JobsTests.RecipeOf(s, g)!)))
        .First(r => r.Item2 is not null && r.Item2.Ingredients.Count <= 4);

    [Fact]
    public async Task A_teacher_teaches_and_the_job_is_worked_and_forgotten()
    {
        if (!Open()) return;
        var one = Enter(0);
        var teacher = Maps().SelectMany(m => Dofus2Npcs.On(m).Select(n => (Map: m, Npc: n))).First(n => n.Npc.NpcId == 53);
        await one.GoAsync(teacher.Map);
        await one.SayAsync(new NpcGenericActionRequestMessage { NpcId = teacher.Npc.ActorId, NpcActionId = 3, NpcMapId = (int)teacher.Map });
        Assert.Contains(271u, (await one.GetAsync<NpcDialogQuestionMessage>()).VisibleReplies);
        await one.SayAsync(new NpcDialogReplyMessage { ReplyId = 271 });
        Assert.Contains((await one.GetAsync<JobDescriptionMessage>()).JobsDescription, j => j.JobId == Farmer);
        Assert.Equal(1, Dofus2Jobs.LevelOf(one.Player, Farmer));
        await one.SayAsync(new LeaveDialogRequestMessage());

        await Dofus2Jobs.GainAsync(one.Player, Farmer, Dofus2JobData.FloorOf(100));
        Assert.Equal(100u, (await one.GetAsync<JobLevelUpMessage>(m => m.NewLevel == 100)).NewLevel);

        var (skill, recipe) = Certain(Farmer);
        var (map, bench) = Find(skill.Id);
        await one.WieldToolAsync(Farmer);
        await one.GoAsync(map);
        var shown = await one.GetAsync<MapComplementaryInformationsDataMessage>();
        Assert.Contains(shown.InteractiveElements.Single(e => e.ElementId == bench.Id).EnabledSkills, s => s.SkillId == skill.Id);
        await one.UseAsync(bench, skill.Id);
        Assert.Equal(8u, (await one.GetAsync<ExchangeStartOkCraftWithInformationMessage>()).NbCase);
        foreach (var (gid, quantity) in recipe.Ingredients)
        {
            var item = await one.HoldAsync(gid, 2 * quantity);
            await one.SayAsync(new ExchangeObjectMoveMessage { ObjectUID = (uint)item.Uid, Quantity = quantity });
            await one.GetAsync<ExchangeObjectAddedMessage>();
        }
        await one.SayAsync(new ExchangeReplayMessage { Count = 2 });
        await one.GetAsync<ExchangeReplayCountModifiedMessage>(m => m.Count == 2);
        await one.SayAsync(new ExchangeReadyMessage { Ready = true });
        for (int i = 0; i < 2; i++)
            Assert.Equal((uint)recipe.Result, (await one.GetAsync<ExchangeCraftResultWithObjectDescMessage>()).ObjectInfo.ObjectGID);
        Assert.Equal(1, (await one.GetAsync<ExchangeItemAutoCraftStopedMessage>()).Reason);
        Assert.Equal(2, one.Player.Inventory.Where(i => i.Gid == recipe.Result).Sum(i => i.Quantity));
        Assert.DoesNotContain(one.Player.Inventory, i => recipe.Ingredients.ContainsKey(i.Gid));
        await one.SayAsync(new LeaveDialogRequestMessage());
        await one.GetAsync<ExchangeLeaveMessage>();

        // The harvest comes last: the protector of the resource may come out of it.
        var gathers = Dofus2JobData.SkillsOf(Farmer).First(s => s.IsGathering);
        var (field, plant) = Find(gathers.Id);
        await one.GoAsync(field);
        var full = await one.GetAsync<MapComplementaryInformationsDataMessage>();
        Assert.Equal((uint)Dofus2Jobs.Full, full.StatedElements.Single(e => e.ElementId == plant.Id).ElementState);
        await one.UseAsync(plant, gathers.Id);
        Assert.Equal((uint)Dofus2JobData.GatheringTime(100), (await one.GetAsync<InteractiveUsedMessage>()).Duration);
        Assert.Equal((uint)Dofus2Jobs.Busy, (await one.GetAsync<StatedElementUpdatedMessage>()).StatedElement.ElementState);
        await one.GetAsync<InteractiveUseEndedMessage>();
        Assert.Equal((uint)Dofus2Jobs.Gone, (await one.GetAsync<StatedElementUpdatedMessage>()).StatedElement.ElementState);
        Assert.True((await one.GetAsync<DisplayNumericalValueMessage>()).Value > 0);
        Assert.Contains(one.Player.Inventory, i => i.Gid == gathers.Gathers);

        Assert.True(await Dofus2Jobs.ForgetAsync(one.Player, Farmer));
        Assert.Equal((uint)Farmer, (await one.GetAsync<JobUnlearntMessage>()).JobId);
        Assert.Empty(Dofus2JobStore.Load(one.Player.Character.Id));
    }

    [Fact]
    public async Task A_crafter_works_for_a_customer_who_pays()
    {
        if (!Open()) return;
        var (crafter, customer) = (Enter(1), Enter(2));
        await Dofus2Jobs.LearnAsync(crafter.Player, SwordSmith);
        await Dofus2Jobs.GainAsync(crafter.Player, SwordSmith, Dofus2JobData.FloorOf(100));
        await crafter.WieldToolAsync(SwordSmith);
        var (skill, recipe) = Certain(SwordSmith);
        long map = Find(skill.Id).Map;
        await crafter.GoAsync(map);
        await customer.GoAsync(map);

        await crafter.SayAsync(new JobAllowMultiCraftRequestSetMessage { Enabled = true });
        Assert.True((await crafter.GetAsync<JobAllowMultiCraftRequestMessage>()).Enabled);
        var offered = await customer.GetAsync<JobMultiCraftAvailableSkillsMessage>(m => m.Skills.Count > 0);
        Assert.Contains((uint)skill.Id, offered.Skills);

        const int askTheCrafter = 13, onSuccess = 0;
        customer.Player.Progress.Kamas = 500;
        await customer.SayAsync(new ExchangePlayerMultiCraftRequestMessage
        {
            ExchangeType = askTheCrafter, Target = (uint)crafter.Player.ActorId, SkillId = (uint)skill.Id,
        });
        await customer.GetAsync<ExchangeOkMultiCraftMessage>();
        await crafter.GetAsync<ExchangeOkMultiCraftMessage>();
        await crafter.SayAsync(new ExchangeAcceptMessage());
        await crafter.GetAsync<ExchangeStartOkMulticraftCrafterMessage>();
        Assert.Equal(100u, (await customer.GetAsync<ExchangeStartOkMulticraftCustomerMessage>()).CrafterJobLevel);

        foreach (var (gid, quantity) in recipe.Ingredients)
        {
            var item = await customer.HoldAsync(gid, quantity);
            await customer.SayAsync(new ExchangeObjectMoveMessage { ObjectUID = (uint)item.Uid, Quantity = quantity });
            Assert.True((await crafter.GetAsync<ExchangeObjectAddedMessage>()).Remote);
        }
        await customer.SayAsync(new ExchangeItemGoldAddAsPaymentMessage { PaymentType = onSuccess, Quantity = 300 });
        Assert.Equal(300u, (await crafter.GetAsync<ExchangeGoldPaymentForCraftMessage>()).GoldSum);
        await customer.SayAsync(new ExchangeReadyMessage { Ready = true });
        await crafter.SayAsync(new ExchangeReadyMessage { Ready = true });
        await crafter.GetAsync<ExchangeCraftResultWithObjectDescMessage>();
        await customer.GetAsync<ExchangeCraftResultWithObjectDescMessage>();
        await customer.GetAsync<ExchangeClearPaymentForCraftMessage>();
        Assert.Contains(customer.Player.Inventory, i => i.Gid == recipe.Result);
        Assert.DoesNotContain(crafter.Player.Inventory, i => i.Gid == recipe.Result);
        Assert.Equal((300, 200), (crafter.Player.Progress.Kamas, customer.Player.Progress.Kamas));
        await customer.SayAsync(new LeaveDialogRequestMessage());
        await crafter.GetAsync<ExchangeLeaveMessage>();
        Assert.Equal((0u, 0u), (crafter.Player.Dialog, customer.Player.Dialog));
    }

    [Fact]
    public async Task What_the_payment_took_is_not_worked_on_as_well()
    {
        if (!Open()) return;
        var (crafter, customer) = (Enter(1), Enter(2));
        await Dofus2Jobs.LearnAsync(crafter.Player, SwordSmith);
        await Dofus2Jobs.GainAsync(crafter.Player, SwordSmith, Dofus2JobData.FloorOf(100));
        await crafter.WieldToolAsync(SwordSmith);
        var (skill, recipe) = Certain(SwordSmith);
        long map = Find(skill.Id).Map;
        await crafter.GoAsync(map);
        await customer.GoAsync(map);
        await crafter.SayAsync(new JobAllowMultiCraftRequestSetMessage { Enabled = true });

        const int askTheCrafter = 13, paidAnyway = 1;
        await customer.SayAsync(new ExchangePlayerMultiCraftRequestMessage
        {
            ExchangeType = askTheCrafter, Target = (uint)crafter.Player.ActorId, SkillId = (uint)skill.Id,
        });
        await crafter.GetAsync<ExchangeOkMultiCraftMessage>();
        await crafter.SayAsync(new ExchangeAcceptMessage());
        await customer.GetAsync<ExchangeStartOkMulticraftCustomerMessage>();
        var held = new Dofus2Bag();
        foreach (var (gid, quantity) in recipe.Ingredients)
        {
            var item = await customer.HoldAsync(gid, quantity * 2);
            held.Add(item);
            await customer.SayAsync(new ExchangeObjectMoveMessage { ObjectUID = (uint)item.Uid, Quantity = quantity });
        }
        // The other half of the first stack is the price, and that half has gone in the meantime.
        var (first, half) = (held[0], held[0].Quantity / 2);
        await customer.SayAsync(new ExchangeItemObjectAddAsPaymentMessage
        {
            PaymentType = paidAnyway, BAdd = true, ObjectToMoveId = (uint)first.Uid, Quantity = (uint)half,
        });
        first.Quantity = half;
        await customer.SayAsync(new ExchangeReadyMessage { Ready = true });
        await crafter.SayAsync(new ExchangeReadyMessage { Ready = true });
        await customer.GetAsync<ExchangeItemAutoCraftStopedMessage>();
        Assert.DoesNotContain(customer.Player.Inventory, i => i.Gid == recipe.Result);
        Assert.All(held.Skip(1), i => Assert.Contains(i, customer.Player.Inventory));
        Assert.Equal(half, crafter.Player.Inventory.Where(i => i.Gid == first.Gid).Sum(i => i.Quantity));
    }

    [Fact]
    public async Task The_directory_lists_who_works_for_others()
    {
        if (!Open()) return;
        var (crafter, reader) = (Enter(3), Enter(4));
        await Dofus2Jobs.LearnAsync(crafter.Player, SwordSmith);
        await crafter.SayAsync(new JobCrafterDirectoryDefineSettingsMessage
        {
            Settings = new JobCrafterDirectorySettings { JobId = SwordSmith, MinSlot = 2, UserDefinedParams = 5 },
        });
        await crafter.GetAsync<JobCrafterDirectorySettingsMessage>(m => m.CraftersSettings.Single().UserDefinedParams == 5);

        var (map, book) = Find(Dofus2JobData.ConsultDirectory);
        await crafter.GoAsync(map);
        await reader.GoAsync(map);
        await crafter.SayAsync(new JobAllowMultiCraftRequestSetMessage { Enabled = true });
        await reader.UseAsync(book, Dofus2JobData.ConsultDirectory);
        Assert.Contains((uint)SwordSmith, (await reader.GetAsync<ExchangeStartOkJobIndexMessage>()).Jobs);
        await reader.SayAsync(new JobCrafterDirectoryListRequestMessage { JobId = SwordSmith });
        var entry = (await reader.GetAsync<JobCrafterDirectoryListMessage>()).ListEntries.Single(e => e.PlayerInfo.PlayerId == crafter.Player.ActorId);
        Assert.Equal((1u, 2u), (entry.JobInfo.JobLevel, entry.JobInfo.MinSlots));
        await crafter.SayAsync(new JobAllowMultiCraftRequestSetMessage { Enabled = false });
        await reader.GetAsync<JobCrafterDirectoryRemoveMessage>();
    }

    [Fact]
    public async Task A_magus_puts_runes_in_an_item()
    {
        if (!Open()) return;
        var one = Enter(5);
        foreach (int job in new[] { SwordSmith, SwordMagus })
        {
            Assert.True(await Dofus2Jobs.LearnAsync(one.Player, job));
            await Dofus2Jobs.GainAsync(one.Player, job, Dofus2JobData.FloorOf(100));
        }
        await one.WieldToolAsync(SwordMagus);
        var skill = Dofus2JobData.SkillsOf(SwordMagus).First(s => s.IsSmithmagic);
        // A sword with strength, and the smallest strength rune.
        const int strength = 118;
        int sword = Dofus2JobData.SkillsOf(SwordSmith).SelectMany(s => s.Crafts).First(g =>
            Dofus2Items.Template(g) is { Level: > 20 and < 100 } t && t.TypeId == skill.Modifies && t.Effects.Any(e => e.EffectId == strength));
        const int smallStrengthRune = 1519;
        Assert.Equal(strength, Dofus2Jobs.RuneOf(Dofus2Items.Template(smallStrengthRune))?.Effect);

        var (map, bench) = Find(skill.Id);
        await one.GoAsync(map);
        await one.UseAsync(bench, skill.Id);
        await one.GetAsync<ExchangeStartOkCraftWithInformationMessage>();
        var item = await one.HoldAsync(sword, 1);
        var runes = await one.HoldAsync(smallStrengthRune, 5);
        await one.SayAsync(new ExchangeObjectMoveMessage { ObjectUID = (uint)item.Uid, Quantity = 1 });
        await one.GetAsync<ExchangeObjectAddedMessage>();
        await one.SayAsync(new ExchangeObjectMoveMessage { ObjectUID = (uint)runes.Uid, Quantity = 5 });
        await one.GetAsync<ExchangeObjectAddedMessage>();
        await one.SayAsync(new ExchangeReplayMessage { Count = -1 });
        await one.SayAsync(new ExchangeReadyMessage { Ready = true });
        for (int left = 5; left > 0; left--)
        {
            var result = await one.GetAsync<ExchangeCraftResultMagicWithObjectDescMessage>();
            Assert.InRange(result.CraftResult, 1u, 3u);
            Assert.Equal((uint)sword, result.ObjectInfo.ObjectGID);
        }
        await one.GetAsync<ExchangeItemAutoCraftStopedMessage>();
        Assert.DoesNotContain(one.Player.Inventory, i => i.Gid == smallStrengthRune);
        Assert.Contains(one.Player.Inventory, i => i.Gid == sword);
    }

    [Fact]
    public async Task The_crusher_gives_runes_for_an_item()
    {
        if (!Open()) return;
        var one = Enter(6);
        var (map, crusher) = Find(Dofus2JobData.CrushItem);
        await one.GoAsync(map);
        await one.UseAsync(crusher, Dofus2JobData.CrushItem);
        Assert.Equal((uint)Dofus2JobData.CrushItem, (await one.GetAsync<ExchangeStartOkCraftWithInformationMessage>()).SkillId);
        const int gobballHeadgear = 2411;
        var hat = await one.HoldAsync(gobballHeadgear, 1);
        await one.SayAsync(new ExchangeObjectMoveMessage { ObjectUID = (uint)hat.Uid, Quantity = 1 });
        await one.SayAsync(new ExchangeReadyMessage { Ready = true });
        var result = await one.GetAsync<ExchangeCraftResultMessage>();
        Assert.InRange(result.CraftResult, 1u, 2u);
        Assert.DoesNotContain(one.Player.Inventory, i => i.Gid == gobballHeadgear);
        Assert.Equal(result.CraftResult == 2, one.Player.Inventory.Any(i => Dofus2Items.Template(i.Gid)!.TypeId == Forgemagic.RuneType));
    }
}
