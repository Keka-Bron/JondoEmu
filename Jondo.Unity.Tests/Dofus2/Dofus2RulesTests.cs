using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Dofus2;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>Somebody who has given its password and has no character yet.</summary>
internal sealed class Newcomer : IDisposable
{
    private readonly TcpClient _client = new();
    private readonly List<byte> _pending = [];

    public Dofus2Connection Connection { get; }

    public Newcomer(long account)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        _client.Connect(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
        Connection = new Dofus2Connection(listener.AcceptTcpClient(), "newcomer") { AccountId = account, AccountNickname = "Newcomer" };
        listener.Stop();
    }

    /// <summary>Says something, and hears all there is up to a mark of its own.</summary>
    public async Task<List<NetworkMessage>> AskAsync(NetworkMessage message)
    {
        await Dofus2Game.HandleAsync(Connection, message);
        await Connection.SendAsync(new BasicPongMessage { Quiet = true });
        var heard = new List<NetworkMessage>();
        var buffer = new byte[65536];
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (true)
        {
            var frames = new List<(ushort Id, byte[] Body)>();
            _pending.RemoveRange(0, MessageFraming.Unpack(_pending.ToArray(), frames));
            heard.AddRange(frames.Select(f => MessageFraming.Read(f.Id, f.Body)).OfType<NetworkMessage>());
            if (heard.OfType<BasicPongMessage>().Any()) return heard;
            int read = await _client.GetStream().ReadAsync(buffer, limit.Token);
            Assert.True(read > 0, "the server closed the connection");
            _pending.AddRange(buffer.AsSpan(0, read).ToArray());
        }
    }

    public void Dispose()
    {
        if (Connection.Player is { } player && Dofus2World.Online.Contains(player)) Dofus2World.Leave(Connection);
        Connection.Close();
        _client.Dispose();
    }
}

/// <summary>What the operator of the server changes for Dofus 2.07: each setting where it counts, and the game as it is without any.</summary>
public sealed partial class Dofus2FightOptionsTests
{
    [Fact]
    public async Task Bonuses_raise_what_a_fight_gives()
    {
        if (!await ReadyAsync()) return;
        using var seat = await Seat.OnAsync(_map, 301);
        const int tofu = 98;
        var fight = await AttackAsync(seat, tofu);
        try
        {
            Dofus2Rules.Settings.UseForTests(new Dofus2Rules());
            long plain = (await fight.PrizeOf(seat.Player)).Experience;
            Assert.True(plain > 0);
            Dofus2Rules.Settings.UseForTests(new Dofus2Rules { ExperienceBonusPercent = 150 });
            Assert.Equal(ServerSettings.WithBonus(plain, 150), (await fight.PrizeOf(seat.Player)).Experience);

            // Every thing that can be left is, with a bonus as big as that.
            Dofus2Rules.Settings.UseForTests(new Dofus2Rules { RandomLoot = true, RandomLootChancePercent = 100 });
            var loot = (await fight.PrizeOf(seat.Player)).Loot;
            Assert.True(loot.Values.Sum() >= 2, "random loot leaves two things at least for each monster it favours");
            Assert.All(loot.Keys, gid => Assert.NotNull(Dofus2Items.Template(gid)));
        }
        finally { Dofus2Rules.Settings.UseForTests(null); await EndAsync(fight, seat); }
    }

    [Fact]
    public async Task Hard_monsters_have_three_times_their_life_and_are_twice_as_big()
    {
        if (!await ReadyAsync()) return;
        using var seat = await Seat.OnAsync(_map, 302);
        Dofus2Rules.Settings.UseForTests(new Dofus2Rules { Hardcore = true });
        var fight = await AttackAsync(seat);
        try
        {
            var monster = fight.Monsters.First();
            var grade = Dofus2Monsters.GradeOf(monster.Kind!, monster.Grade);
            Assert.Equal((grade.Life * 3, 200), (monster.MaxLife, monster.Stat("power")));
            Assert.Equal((monster.Kind!.Look.Scales.Count > 0 ? monster.Kind.Look.Scales[0] : 100) * 2, monster.Kind.Shown.Scales[0]);
        }
        finally { Dofus2Rules.Settings.UseForTests(null); await EndAsync(fight, seat); }
    }

    [Fact]
    public async Task Points_have_the_limit_of_the_server_and_a_defeat_may_cost_no_energy()
    {
        if (!await ReadyAsync()) return;
        using var seat = await Seat.OnAsync(_map, 303);
        try
        {
            Assert.Equal((7, 3), (seat.Player.ActionPoints, seat.Player.MovementPoints));
            Dofus2Rules.Settings.UseForTests(new Dofus2Rules { MaxActionPoints = 5, MaxMovementPoints = 2, NoEnergyLoss = true });
            Assert.Equal((5, 2), (seat.Player.ActionPoints, seat.Player.MovementPoints));
            Dofus2Souls.Set(seat.Player, 500);
            await Dofus2Souls.DefeatedAsync(seat.Player, there: true);
            Assert.Equal(500, Dofus2Souls.EnergyOf(seat.Player));
            Assert.False(Dofus2Souls.IsTomb(seat.Player));
        }
        finally { Dofus2Rules.Settings.UseForTests(null); }
    }

    [Theory]
    [InlineData(68420097, 795, 3259, 2900, EventMode.Off, EventMode.On)]          // Nowel
    [InlineData(68420098, 1452, 8990, 9094, EventMode.On, EventMode.Off)]         // Vulkania
    public async Task Nobody_sails_to_an_event_that_is_shut(long map, int npc, int message, int reply, EventMode nowel, EventMode vulkania)
    {
        if (!await ReadyAsync()) return;
        using var seat = await Seat.OnAsync(map, 304);
        seat.Player.Progress.Kamas = 1000;                                         // the boat to Vulkania asks for ten
        try
        {
            Dofus2Rules.Settings.UseForTests(new Dofus2Rules());
            Assert.Contains(reply, Dofus2Npcs.RepliesFor(seat.Player, npc, message));
            Dofus2Rules.Settings.UseForTests(new Dofus2Rules { Nowel = nowel, Vulkania = vulkania });
            Assert.DoesNotContain(reply, Dofus2Npcs.RepliesFor(seat.Player, npc, message));

            // On its calendar it is open in its days and shut in the others.
            Dofus2Rules.Settings.UseForTests(new Dofus2Rules { Nowel = EventMode.Auto, Vulkania = EventMode.Auto });
            int season = npc == 795 ? SeasonalEvents.Kwismas : SeasonalEvents.Vulkania;
            var days = Enumerable.Range(0, 365).Select(d => new DateTime(2026, 1, 1).AddDays(d)).ToList();
            foreach (bool open in new[] { true, false })
            {
                var day = days.First(d => SeasonalEvents.OnTheCalendar(season, d) == open);
                Dofus2Events.Today = () => day;
                Assert.Equal(open, Dofus2Npcs.RepliesFor(seat.Player, npc, message).Contains(reply));
            }
        }
        finally { Dofus2Rules.Settings.UseForTests(null); Dofus2Events.Today = () => DateTime.Now; }
    }

    [Fact]
    public async Task The_monsters_of_an_event_go_out_only_where_and_when_they_may()
    {
        if (!await ReadyAsync()) return;
        const int frigost = 54172969;
        try
        {
            Dofus2Rules.Settings.UseForTests(new Dofus2Rules { EventMonsterChance = 100 });
            Assert.Null(Dofus2Events.GuestOf(frigost, Random.Shared));
            Dofus2Rules.Settings.UseForTests(new Dofus2Rules { EventMonsters = true, EventMonsterChance = 100 });
            Assert.Contains(Dofus2Events.GuestOf(frigost, Random.Shared)!.Id, new[] { 2819, 3117, 3118, 3119 });
            Assert.Null(Dofus2Events.GuestOf(Dofus2Maps.Start.MapId, Random.Shared));
            Dofus2Rules.Settings.UseForTests(new Dofus2Rules { EventMonsters = true, EventMonsterChance = 100, Nowel = EventMode.Off });
            Assert.Null(Dofus2Events.GuestOf(frigost, Random.Shared));
        }
        finally { Dofus2Rules.Settings.UseForTests(null); }
    }

    [Fact]
    public async Task A_new_character_begins_with_what_the_operator_says_and_everybody_is_welcome()
    {
        if (!await ReadyAsync()) return;
        using var seat = await Seat.OnAsync(_map, 305);
        try
        {
            Dofus2Rules.Settings.UseForTests(new Dofus2Rules { StartingLevel = 60, StartingKamas = 777, CharactersPerAccount = 1, WelcomeMessage = "Welcome to the server" });
            long account = 990_100_000L + Random.Shared.Next(1_000_000);
            using var maker = new Newcomer(account);
            string Name() => "Prueba" + string.Concat(Enumerable.Range(0, 7).Select(_ => (char)('a' + Random.Shared.Next(26))));
            var heard = await maker.AskAsync(new CharacterCreationRequestMessage { Name = Name(), Breed = 8, Colors = [-1, -1, -1, -1, -1] });
            Assert.Equal(CharacterCreationResultEnum.OK, One<CharacterCreationResultMessage>(heard).Result);
            var made = Assert.Single(Dofus2Game.Characters(maker.Connection));
            try
            {
                Assert.Equal(60, made.Level);
                Assert.Equal((777L, Dofus2Experience.Floor(60)), (Dofus2Progress.Of(made).Kamas, Dofus2Progress.Of(made).Experience));
                heard = await maker.AskAsync(new CharacterCreationRequestMessage { Name = Name(), Breed = 8, Colors = [-1, -1, -1, -1, -1] });
                Assert.Equal(CharacterCreationResultEnum.ERR_TOO_MANY_CHARACTERS, One<CharacterCreationResultMessage>(heard).Result);
                heard = await maker.AskAsync(new CharacterSelectionMessage { Id = Dofus2Ids.Of(made.Id) });
                heard.AddRange(await maker.AskAsync(new GameContextCreateRequestMessage()));
                Assert.Contains(heard.OfType<TextInformationMessage>(), t => t.Parameters.Contains("Welcome to the server"));
            }
            finally { DatabaseManager.DeleteCharacter(made.Id, account); }
        }
        finally { Dofus2Rules.Settings.UseForTests(null); }
    }

    [Fact]
    public void What_makes_no_sense_is_brought_back_and_a_file_keeps_it_all()
    {
        var odd = new Dofus2Rules { ExperienceBonusPercent = -1, StartingLevel = 900, CharactersPerAccount = 0, WelcomeMessage = null!, Nowel = (EventMode)9, SimulatedPlayersMax = 0 };
        Assert.Equal(new Dofus2Rules { StartingLevel = 200, CharactersPerAccount = 1, SimulatedPlayersMax = 1 }, odd.Sound());
        var kept = new Dofus2Rules { DropBonusPercent = 40, KamasBonusPercent = 7, Vulkania = EventMode.Auto, Hardcore = true, WelcomeMessage = "¡Hola!", SimulatedPlayers = true };
        Assert.Equal(kept, Dofus2Rules.Settings.Read(GameSettings<Dofus2Rules>.Write(kept)));
        Assert.Equal(new Dofus2Rules(), Dofus2Rules.Settings.Read("{}"));
    }
}
