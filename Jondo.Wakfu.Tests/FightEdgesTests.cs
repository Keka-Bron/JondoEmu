using System.Net;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Builds;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using Xunit;

namespace Jondo.Wakfu.Tests;

/// <summary>Where a fight and the world meet: what may be changed before it, who is seen during it and what is let go of after it.</summary>
public sealed class FightEdgesTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;

    private readonly CharacterStore _store = new();
    private readonly HandClock _clock = new();
    private WakfuServer _server = null!;

    public Task InitializeAsync()
    {
        _server = new WakfuServer(new WakfuSettings { Address = IPAddress.Loopback, Port = 0 }, new FakeAccounts(), _store.Storage, _ => { }, _clock);
        if (MapTests.Client is { } folder)
            _server.UseClient(folder);
        _server.Start();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        _store.Dispose();
    }

    [Theory]
    [InlineData(3, 4, 9, 5, 2)]
    [InlineData(5, 2, 12, 6, 4)]
    public async Task Starting_a_rift_from_its_activator_uses_the_real_roster(int id, int enemies, int ap, int mp, int artifacts)
    {
        if (MapTests.Client is not { } folder)
            return;
        var rift = Rift.All(folder)[id];
        var switch_ = new WorldElements(folder).Of(rift.World).Values.Single(element => element.Kind == ElementKind.Activable);
        var maps = new WorldMaps(folder);
        var start = maps.Nearest(rift.World, switch_.X, switch_.Y)!.Value;
        var hero = _store.Add(new WakfuCharacter(0, 3, "Belnador", 8, [1, 2], start)
            { IsNew = false, Experience = Experience.Of(rift.Level) })!;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(hero.Id).LongText(hero.Name).ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await SettleAsync(client);
            var connection = _server.Parts.Population.Everybody().Single();
            var before = _server.Parts.Fights.Challengers!.Of(connection.Character!, connection, connection.Builds);
            var action = Activable.All(folder)[int.Parse(switch_.Parameter)].Actions.Single(a =>
                a.Groups.SelectMany(group => group.Steps).Any(step => step.Effect == ActivableEffect.Script && step.Parameters.Count == 0));
            Task Activate() => client.SayAsync("ElementActionRequest", WorldChannel, new WireWriter().Long(switch_.Id).Short((short)action.Id).ToArray());
            if (rift.Ultimate)
            {
                Assert.True(action.TakesItem);
                await Activate();
                await SettleAsync(client);
                Assert.Null(_server.Parts.Fights.Of(connection));
                connection.Belongings!.Add(action.Item, 2, out int left);
                Assert.Equal(0, left);
            }
            await Activate();
            await client.WaitForAsync("FightCreation");
            var fight = _server.Parts.Fights.Of(connection)!;
            Assert.Equal(id, fight.RiftBattle!.Id);
            if (rift.Ultimate)
                Assert.Equal(1, connection.Belongings!.Count(action.Item));
            Assert.Equal(enemies, fight.Fighters.Count(fighter => fighter.Team == 1));
            var fighter = fight.Fighters.Single(each => each.Id == hero.Id);
            Assert.Equal(100, fight.RewardPercent);
            Assert.Equal(1, fight.Wave);
            await Activate();
            await SettleAsync(client);
            Assert.Same(fight, _server.Parts.Fights.Of(connection));
            if (rift.Ultimate)
                Assert.Equal(1, connection.Belongings!.Count(action.Item));
            Assert.Empty(fight.Zones.Where(zone => zone.Row.Kind == "ARTIFACT"));
            // Who comes out is drawn by lot, and some of them take points away or push onto what is to be picked up: the hero is the first to play.
            fighter.Who = fighter.Who with { Initiative = 1_000_000 };
            await fight.ReadyAsync(connection, true);
            Assert.Same(fighter, fight.Current);
            // Both sides have it in their sheets from the first turn, and there is what to pick up.
            Assert.Equal(before.ActionPoints + ap, fighter.MostActionPoints);
            Assert.Equal(before.MovementPoints + mp, fighter.MostMovementPoints);
            Assert.True(fighter.InState(Rift.PartyState) is { Shown: true });
            Assert.All(fight.Fighters.Where(each => each.Team == 1), each => Assert.True(each.InState(Rift.WaveState) is { Shown: true, Level: 1 }));
            Assert.Equal(artifacts, fight.Zones.Count(zone => zone.Row.Kind == "ARTIFACT" && zone.Row.Id < 1613));
        }
    }

    private async Task<(FakeClient Client, WakfuConnection Side)> EnterAsync(long account, string login, string name, int breed = 8)
    {
        long id = _store.Add(new WakfuCharacter(0, account, name, breed, [1, 2], new Place(527, 8, 53, 0)) { IsNew = false, Experience = Experience.Of(40) })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, login);
        await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText(name).ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await SettleAsync(client);
        return (client, _server.Parts.Population.Everybody().Single(each => each.Character!.Id == id));
    }

    private static async Task SettleAsync(FakeClient client)
    {
        await client.SayAsync("PlayedTimeRequest", WorldChannel, []);
        await client.WaitForAsync("PlayedTime");
    }

    /// <summary>All that comes up to a message, that one too.</summary>
    private static async Task<List<(string Name, byte[] Body)>> UpToAsync(FakeClient client, string last)
    {
        ProtocolProfile profile = ProtocolProfile.For("1.94.3");
        Dictionary<int, string> names = profile.ToClient.GroupBy(each => (int)each.Value).ToDictionary(each => each.Key, each => each.First().Key);
        List<(string Name, byte[] Body)> all = [];
        using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (await Frames.ReadFromServerAsync(client.Stream, patience.Token) is { } heard)
        {
            all.Add((names.GetValueOrDefault(heard.Opcode, ""), heard.Body));
            if (all[^1].Name == last)
                return all;
        }

        throw new EndOfStreamException($"the server hung up before {last}");
    }

    private async Task<MonsterGroup> AttackAsync(FakeClient client, WakfuConnection side, int? opponent = null)
    {
        int breed = opponent ?? Monster.All(MapTests.Client!).Values.First(kind => kind.MinLevel is > 0 and < 5).Id;
        MonsterArea area = new(527, side.Character!.Place.X, side.Character.Place.Y, 1, 1, [breed]);
        MonsterGroup group = (await _server.Parts.Population.Monsters!.BringAsync(area))[0];
        await client.SayAsync("FightWithActorRequest", WorldChannel, new WireWriter().Long(group.Monsters[0].Id).Bool(false).ToArray());
        await client.WaitForAsync("FightCreationEnd");
        return group;
    }

    [Fact]
    public async Task Each_breed_can_enter_the_world_and_cast_from_its_own_deck_over_the_wire()
    {
        if (MapTests.Client is not { } folder)
            return;
        var book = new SpellBook(folder);
        int opponent = Monster.All(folder).Values.First(kind => kind.MinLevel is > 0 and < 5).Id;
        foreach (int breed in Breed.All(folder).Keys.Order())
        {
            // FakeAccounts uses the login length as the account ID.
            string login = new('a', breed + 3);
            (FakeClient client, WakfuConnection side) = await EnterAsync(login.Length, login, "Neri" + (char)('a' + breed), breed);
            using (client)
            {
                await AttackAsync(client, side, opponent);
                await client.SayAsync("FightReadyRequest", WorldChannel, new WireWriter().Bool(true).ToArray());
                while (true)                             // whoever is quicker plays first
                {
                    WireReader turn = await client.WaitForAsync("FighterTurnStart");
                    turn.Int();
                    turn.Long();
                    long who = turn.Long();
                    if (who == side.Character!.Id)
                        break;
                    if (_server.Parts.Fights.Of(side)!.Fighters.First(each => each.Id == who).Summoner is null)
                        continue;
                    await SettleAsync(client);           // its creature comes before it, and is played by it too
                    await client.SayAsync("FighterTurnEndRequest", WorldChannel, []);
                }

                await SettleAsync(client);
                Fight fight = Assert.IsType<Fight>(_server.Parts.Fights.Of(side));
                Fighter me = Assert.IsType<Fighter>(fight.FighterOf(side));
                Assert.Same(me, fight.Current);
                DeckSheet deck = SpellDeck.Of(book, breed, 40, side.Builds!.Current);
                Assert.Equal(breed == Lineage.Breed, deck.Passive.Count == 0); // a Bellaphone has to earn its own
                Assert.All(deck.Passive.Where(id => id != 0), id => Assert.Contains(me.Who.Passives, p => p.Id == id));
                var options = from cell in fight.Fighters.Where(f => f.Team != me.Team).Select(f => f.Cell).Concat(fight.Arena.Nearest(me.Cell))
                              from spell in me.Castable
                              where deck.Active.Contains(spell.Id) && fight.CanCast(me, fight.ResolveCast(me, spell, cell), me.Cell, cell)
                              select (spell, cell);
                var (move, at) = options.First();
                var request = new WireWriter().Long(me.Id).Long(move.Uid);
                at.Write(request);
                await client.SayAsync("FightSpellCastRequest", WorldChannel, request.ToArray());
                WireReader cast = await client.WaitForAsync("SpellCast");
                Assert.Equal(fight.Id, cast.Int());
                cast.Raw(8);
                Assert.Equal((me.Id, move.Uid, move.Id), (cast.Long(), cast.Long(), cast.Int()));
                Assert.Equal(move.Level, cast.Short());
                cast.Raw(6); // action number, miss and critical flags
                Assert.Equal(at, Cell.Read(cast));
                await client.WaitForAsync("EffectExecution");
                await client.WaitForAsync("FightActionsEnd");
                if (!fight.Over)
                    await client.SayAsync("FightGiveUpRequest", WorldChannel, []);
                await client.WaitForAsync("FightReport");
                await client.SayAsync("FightLeft", WorldChannel, []);
                await SettleAsync(client);
                Assert.Null(_server.Parts.Fights.Of(side));
            }
        }
    }

    /// <summary>A second build in use, which unlike the first can have another level.</summary>
    private static void PlaySecond(WakfuConnection side)
    {
        side.Builds!.Save(new Build(1, "Lower"));
        side.Builds.Use(1);
    }

    /// <summary>The spells of a build as the client sends them, with nothing else changed.</summary>
    private static byte[] Saves(long character, int index, params int[] active)
    {
        var deck = new WireWriter().Int(active.Length);
        foreach (int spell in active)
            deck.Int(spell);
        deck.Int(0).Int(40).Byte(0);
        byte[] sheet = [0x08, (byte)index, 0x12, 1, (byte)'A', 0x18, .. Enumerable.Repeat((byte)0xFF, 9), 1];
        return new WireWriter().Long(character).Block(sheet).Block([]).Block(deck.ToArray()).Block([]).ToArray();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Legacy_builds_keep_but_cannot_use_locked_bonuses(bool points)
    {
        if (MapTests.Client is not { } folder)
            return;
        (FakeClient client, WakfuConnection side) = await EnterAsync(3, "one", "Belnador");
        using (client)
        {
            var builds = side.Builds!;
            var bags = side.Belongings!;
            var book = new ItemBook(folder);
            var weapon = book.Items.Values.First(item => item.Level is > 1 and <= 40 && item.ActionPoints > 0
                && item.MostSockets == 0 && book.Types.GetValueOrDefault(item.Type)?.Positions.Contains(WornAt.FirstWeapon) == true);
            bags.Add(weapon.Id, 1, out _);
            long uid = bags.In(bags.Bags.Single().Uid).Single(item => item.Kind == weapon.Id).Uid;
            builds.Save(builds.Current with
            {
                Level = 1,
                Points = points ? new Dictionary<int, int> { [2] = 1 } : builds.Current.Points,
                Worn = points ? builds.Current.Worn : new Dictionary<int, long> { [(int)WornAt.FirstWeapon] = uid },
            });
            await AttackAsync(client, side);
            var fighter = _server.Parts.Fights.Of(side)!.FighterOf(side)!;
            Assert.DoesNotContain(fighter.Who.Weapons, spell => spell.Uid == uid);
            var breed = Breed.All(folder)[8];
            Assert.Equal(breed.At(FighterStat.ActionPoints, 1), fighter.Who.ActionPoints);
            Assert.Equal(breed.At(FighterStat.Health, 1), fighter.MostHealth);
            Assert.Equal(1, new WireReader(fighter.Sheet(1, 527).Pack()[^2..]).Short());
            if (points)
                Assert.Equal(1, builds.Current.Points[2]);
            else
                Assert.Equal(uid, builds.Current.Worn[(int)WornAt.FirstWeapon]);

            var sheet = new ProtoWriter().Number(1, 0).Text(2, "Default").Number(3, BuildSheet.OwnLevel);
            await client.SayAsync("BuildSaveRequest", WorldChannel, new WireWriter().Long(side.Character!.Id)
                .Block(sheet.ToArray()).Block([]).Block([]).Block([]).ToArray());
            var reply = await client.WaitForAsync("BuildNow");
            Assert.Equal((side.Character.Id, 0, BuildSaved.Ok), (reply.Long(), reply.Int(), (BuildSaved)reply.Byte()));
            await SettleAsync(client);
            var restored = _server.Parts.Fights.Of(side)!.FighterOf(side)!;
            Assert.Equal(40, restored.Who.Level);
            Assert.Equal(40, new WireReader(restored.Sheet(1, 527).Pack()[^2..]).Short());
            if (points)
                Assert.Equal(breed.At(FighterStat.ActionPoints, 40) + 1, restored.Who.ActionPoints);
            else
                Assert.Contains(restored.Who.Weapons, spell => spell.Uid == uid);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Changing_level_checks_both_sent_and_retained_equipment(bool sendEquipment)
    {
        if (MapTests.Client is not { } folder)
            return;
        (FakeClient client, WakfuConnection side) = await EnterAsync(3, "one", "Belnador");
        using (client)
        {
            long id = side.Character!.Id;
            var book = new ItemBook(folder);
            var hat = book.Items.Values.First(item => item.Type == book.Items[2026].Type
                && item.Level is > 20 and <= 35 && item.MostSockets == 0);
            PlaySecond(side);
            var bags = side.Belongings!;
            bags.Add(hat.Id, 1, out _);
            long uid = bags.In(bags.Bags.Single().Uid).Single(item => item.Kind == hat.Id).Uid;
            async Task<BuildSaved> SaveAsync(int level, bool equip)
            {
                var sheet = new ProtoWriter().Number(1, 1).Text(2, "Lower").Number(3, level);
                var gear = new ProtoWriter().Message(1, new ProtoWriter().Number(1, uid).Number(2, 0)).Number(53, 40);
                await client.SayAsync("BuildSaveRequest", WorldChannel, new WireWriter().Long(id)
                    .Block(sheet.ToArray()).Block(equip ? gear.ToArray() : []).Block([]).Block([]).ToArray());
                var reply = await client.WaitForAsync("BuildNow");
                Assert.Equal((id, 1), (reply.Long(), reply.Int()));
                return (BuildSaved)reply.Byte();
            }

            Assert.Equal(BuildSaved.Ok, await SaveAsync(35, true));
            Assert.Equal(sendEquipment ? BuildSaved.SomeItemsLeftOut : BuildSaved.WrongItems,
                await SaveAsync(20, sendEquipment));
            Assert.Equal(sendEquipment ? 20 : 35, side.Builds!.Current.Level);
            Assert.Equal(!sendEquipment, side.Builds.Current.Worn.ContainsKey(0));
            Assert.Equal(sendEquipment, bags.Find(uid)!.Bag > 0);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Changing_level_checks_both_sent_and_retained_points(bool sendPoints)
    {
        if (MapTests.Client is null)
            return;
        (FakeClient client, WakfuConnection side) = await EnterAsync(3, "one", "Belnador");
        using (client)
        {
            long id = side.Character!.Id;
            PlaySecond(side);
            async Task<BuildSaved> SaveAsync(int level, bool points)
            {
                var sheet = new ProtoWriter().Number(1, 1).Text(2, "Lower").Number(3, level);
                var stats = new ProtoWriter().Number(3, 40).Message(4, new ProtoWriter().Number(1, 2).Number(2, 1));
                await client.SayAsync("BuildSaveRequest", WorldChannel, new WireWriter().Long(id)
                    .Block(sheet.ToArray()).Block([]).Block([]).Block(points ? stats.ToArray() : []).ToArray());
                var reply = await client.WaitForAsync("BuildNow");
                Assert.Equal((id, 1), (reply.Long(), reply.Int()));
                return (BuildSaved)reply.Byte();
            }

            Assert.Equal(BuildSaved.Ok, await SaveAsync(35, true));
            Assert.Equal(BuildSaved.WrongPoints, await SaveAsync(20, sendPoints));
            Assert.Equal(35, side.Builds!.Current.Level);
            Assert.Equal(1, side.Builds.Current.Points[2]);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_lower_build_limits_the_fighter_and_placement_deck(bool lockedSpell)
    {
        if (MapTests.Client is not { } folder)
            return;
        (FakeClient client, WakfuConnection side) = await EnterAsync(3, "one", "Belnador");
        using (client)
        {
            var character = side.Character!;
            var book = new SpellBook(folder);
            var spell = book.Of(8, 20).First(each => !each.IsPassive);
            PlaySecond(side);
            var sheet = new ProtoWriter().Number(1, 1).Text(2, "Lower").Number(3, 20).ToArray();
            var deck = new WireWriter().Int(lockedSpell ? 9 : 1);
            if (lockedSpell)
                for (int i = 0; i < 8; i++)
                    deck.Int(0);
            deck.Int(spell.Id).Int(0).Int(40).Byte(0);
            await client.SayAsync("BuildSaveRequest", WorldChannel, new WireWriter().Long(character.Id).Block(sheet).Block([]).Block(deck.ToArray()).Block([]).ToArray());
            var reply = await client.WaitForAsync("BuildNow");
            Assert.Equal((character.Id, 1), (reply.Long(), reply.Int()));
            Assert.Equal(lockedSpell ? BuildSaved.WrongSpells : BuildSaved.Ok, (BuildSaved)reply.Byte());
            if (lockedSpell)
                return;
            await AttackAsync(client, side);
            var fighter = _server.Parts.Fights.Of(side)!.FighterOf(side)!;
            Assert.Equal(20, fighter.Who.Level);
            Assert.Equal(20, new WireReader(fighter.Sheet(1, 527).Pack()[^2..]).Short());
            Assert.Equal(20, Assert.Single(fighter.Who.Spells).Level);
            Assert.Equal(Breed.All(folder)[8].At(FighterStat.Health, 20), fighter.MostHealth);
            await client.SayAsync("DeckSpellRequest", WorldChannel, new WireWriter().Int(spell.Id).Long(character.Id).Int(0).Int(8).ToArray());
            await client.WaitForAsync("DeckRefused");
            Assert.Equal(40, Experience.LevelAt(side.Character!.Experience));
        }
    }

    [Fact]
    public async Task A_build_can_be_changed_until_the_places_are_taken_and_not_after()
    {
        if (MapTests.Client is not { } folder)
            return;
        (FakeClient client, WakfuConnection side) = await EnterAsync(3, "one", "Belnador");
        using (client)
        {
            long id = side.Character!.Id;
            int[] spells = [.. new SpellBook(folder).Of(8, 40).Where(each => !each.IsPassive).Select(each => each.Id).Take(3)];
            await AttackAsync(client, side);

            async Task<(int Index, BuildSaved Result, bool HasSheets)> SaveAsync(int index, params int[] active)
            {
                await client.SayAsync("BuildSaveRequest", WorldChannel, Saves(id, index, active));
                WireReader now = await client.WaitForAsync("BuildNow");
                Assert.Equal(id, now.Long());
                return (now.Int(), (BuildSaved)now.Byte(), now.Bool());
            }

            Assert.Equal((0, BuildSaved.Ok, true), await SaveAsync(0, spells[0], spells[1]));
            await SettleAsync(client);
            Assert.Equal([spells[0], spells[1]], side.Builds!.Current.Active!.Where(each => each != 0));
            Assert.Equal((0, BuildSaved.TooSoon, true), await SaveAsync(1, spells[2]));     // a second one, at level 40

            await client.SayAsync("FightReadyRequest", WorldChannel, new WireWriter().Bool(true).ToArray());
            await client.WaitForAsync("FighterTurnStart");
            Assert.Equal((0, BuildSaved.InFight, true), await SaveAsync(0, spells[2]));     // and it hears how the build still is
            Assert.Equal([spells[0], spells[1]], side.Builds.Current.Active!.Where(each => each != 0));
        }
    }

    [Fact]
    public async Task Those_it_fought_go_only_when_the_client_has_closed_the_fight()
    {
        if (MapTests.Client is null)
            return;
        (FakeClient client, WakfuConnection side) = await EnterAsync(3, "one", "Belnador");
        using (client)
        {
            MonsterGroup group = await AttackAsync(client, side);
            await client.SayAsync("FightGiveUpRequest", WorldChannel, []);
            List<(string Name, byte[] Body)> end = await UpToAsync(client, "FightReport");
            await client.SayAsync("PlayedTimeRequest", WorldChannel, []);
            end.AddRange(await UpToAsync(client, "PlayedTime"));
            Assert.Contains(end, each => each.Name == "FightEnd");
            // Others may come into sight or go out of it: the player is where the fight has left it.
            bool IsOfThem(byte[] body) => group.Monsters.Any(monster => body.AsSpan().IndexOf(new WireWriter().Long(monster.Id).ToArray()) >= 0);
            Assert.DoesNotContain(end, each => each.Name is "ActorDespawn" or "ActorSpawn" && IsOfThem(each.Body));

            await client.SayAsync("FightLeft", WorldChannel, []);
            await client.SayAsync("PlayedTimeRequest", WorldChannel, []);
            List<(string Name, byte[] Body)> after = await UpToAsync(client, "PlayedTime");
            var gone = new WireReader(after.First(each => each.Name == "ActorDespawn").Body);
            gone.Raw(2);
            Assert.Equal((group.Monsters.Count, (byte)ActorKind.Monster, group.Monsters[0].Id), ((int)gone.Byte(), gone.Byte(), gone.Long()));

            await client.SayAsync("FightLeft", WorldChannel, []);
            await client.SayAsync("PlayedTimeRequest", WorldChannel, []);
            Assert.DoesNotContain(await UpToAsync(client, "PlayedTime"), each => each.Name == "ActorDespawn");
        }
    }

    [Fact]
    public async Task Who_jumps_near_somebody_in_a_fight_goes_and_comes_instead()
    {
        if (MapTests.Client is null)
            return;
        (FakeClient fighting, WakfuConnection side) = await EnterAsync(3, "one", "Belnador");
        (FakeClient other, WakfuConnection mover) = await EnterAsync(5, "other", "Selmaris");
        using (fighting)
        using (other)
        {
            long id = mover.Character!.Id;
            async Task<List<string>> JumpAsync()
            {
                mover.Character = mover.Character! with { Place = mover.Character.Place with { X = mover.Character.Place.X + 1 } };
                Place at = mover.Character.Place;
                await _server.Parts.Population.MoveAsync(mover, new ActorTeleport(id, at.X, at.Y, at.Altitude));
                await fighting.SayAsync("PlayedTimeRequest", WorldChannel, []);
                return [.. (await UpToAsync(fighting, "PlayedTime")).Select(each => each.Name).Where(each => each is "ActorTeleport" or "ActorDespawn" or "ActorSpawn")];
            }

            await SettleAsync(fighting);
            Assert.Equal(["ActorTeleport"], await JumpAsync());
            await AttackAsync(fighting, side);
            await SettleAsync(fighting);
            Assert.Equal(["ActorDespawn", "ActorSpawn"], await JumpAsync());
        }
    }
}
