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
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>
/// The shortcut bars, the use of objects, the ground, living objects, pets and presets: what is sent and what is
/// kept. They need the client's data: without it they check nothing.
/// </summary>
public sealed class Dofus2BelongingsTests
{
    private const int Bag = 63, Cape = 7, Hat = 6;
    private const int AdventurerCape = 2473, AdventurerHat = 2474, AdventurerRing = 2475, AdventurerSet = 5;
    private const int LivingHat = 9234, NutBread = 527, SpellScroll = 684, FoodWithLimit = 1829, LevelScroll = 12333, GreenPet = 13071, GreenPetPotion = 13076;
    private const int CityPotion = 6965, RecallPotion = 548;

    private static long _next = 990_000_000_000 + Environment.ProcessId % 100_000 * 100L;

    private static bool Ready()
    {
        if (Dofus2Maps.FindClient() is not { } client) return false;
        Dofus2Maps.Open(client);
        Dofus2Spells.Open(client);
        Dofus2Items.Open(client);
        Dofus2Monsters.Open(client);
        return true;
    }

    /// <summary>A character on a socket of its own; its rows go with it.</summary>
    private sealed class Someone : IDisposable
    {
        private readonly TcpClient _client = new();
        private readonly List<(ushort Id, byte[] Body)> _frames = [];
        private readonly Dofus2Belongings _system = new();
        private byte[] _rest = [];

        public Dofus2Player Player { get; private set; }

        public Someone(int level = 30)
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            _client.Connect((IPEndPoint)listener.LocalEndpoint);
            Player = new Dofus2Player(new Dofus2Connection(listener.AcceptTcpClient(), "test"),
                new DbCharacter { Id = Interlocked.Increment(ref _next), Name = "Tester", Breed = 8, Level = level });
            listener.Stop();
            (Player.MapId, Player.CellId) = Dofus2Maps.Start;
            Player.Life = Player.MaxLife;
            Player.Connection.Player = Player;
        }

        /// <summary>The same character logged in again: what it has comes from the database.</summary>
        public void Again()
        {
            var old = Player;
            Dofus2CharacterExtras.Drop(old.Character.Id);
            Player = new Dofus2Player(old.Connection, old.Character) { MapId = old.MapId, CellId = old.CellId, Life = old.Life };
            Player.Connection.Player = Player;
        }

        public Dofus2Item Give(int gid, int quantity = 1) =>
            Dofus2Items.Give(Player.Character.Id, Player.Inventory, gid, quantity)!.Value.Item;

        /// <summary>Asks the system and gives back everything it answered, in order.</summary>
        public async Task<List<NetworkMessage>> Ask(NetworkMessage request)
        {
            Assert.True(_system.Handles(Player, request));
            return await Told(() => _system.HandleAsync(Player, request));
        }

        public async Task<List<NetworkMessage>> Told(Func<Task> step)
        {
            await step();
            await Player.Connection.SendAsync(new BasicNoOperationMessage());
            var messages = new List<NetworkMessage>();
            var buffer = new byte[64 * 1024];
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            while (true)
            {
                int read = await _client.GetStream().ReadAsync(buffer, limit.Token);
                Assert.True(read > 0);
                byte[] all = [.. _rest, .. buffer.AsSpan(0, read)];
                _frames.Clear();
                int used = MessageFraming.Unpack(all, _frames);
                _rest = all[used..];
                foreach (var (id, body) in _frames)
                {
                    var message = MessageFraming.Read(id, body)!;
                    if (message is BasicNoOperationMessage) return messages;
                    messages.Add(message);
                }
            }
        }

        public void Dispose()
        {
            Player.Connection.Close();
            _client.Dispose();
            using var connection = new SqliteConnection(Dofus2Ledger.ConnectionString);
            connection.Open();
            foreach (string table in new[] { "Dofus2Items", "Dofus2Shortcuts", "Dofus2Presets", "Dofus2Extras", "Dofus2Progress" })
            {
                using var delete = connection.CreateCommand();
                delete.CommandText = $"DELETE FROM {table} WHERE CharacterId = $id;";
                delete.Parameters.AddWithValue("$id", Player.Character.Id);
                try { delete.ExecuteNonQuery(); } catch (SqliteException) { /* a table this test never made */ }
            }
        }
    }

    private static bool Says(IEnumerable<NetworkMessage> told, uint type, uint line) =>
        told.OfType<TextInformationMessage>().Any(t => t.MsgType == type && t.MsgId == line);

    // ----- shortcut bars --------------------------------------------------------------------------------------

    [Fact]
    public async Task The_spell_bar_keeps_what_was_moved_and_takes_the_spells_of_the_next_levels()
    {
        if (!Ready()) return;
        using var one = new Someone(level: 1);
        Dofus2ShortcutBars.Fill(one.Player);
        var bar = Dofus2ShortcutBars.Content(one.Player, 1).Shortcuts;
        // The blow first: the client shows it as the weapon, or as the fists.
        Assert.Equal([0, .. Dofus2Spells.Known(8, 1)], bar.Cast<ShortcutSpell>().OrderBy(s => s.Slot).Select(s => (int)s.SpellId));
        Assert.Equal(0u, bar[0].Slot);

        var told = await one.Ask(new ShortcutBarSwapRequestMessage { BarType = 1, FirstSlot = 0, SecondSlot = 40 });
        Assert.Equal(0u, Assert.Single(told.OfType<ShortcutBarRemovedMessage>()).Slot);
        Assert.Equal(40u, Assert.Single(told.OfType<ShortcutBarRefreshMessage>()).Shortcut.Slot);
        told = await one.Ask(new ShortcutBarRemoveRequestMessage { BarType = 1, Slot = 1 });
        Assert.Single(told.OfType<ShortcutBarRemovedMessage>());

        one.Again();
        Dofus2ShortcutBars.Fill(one.Player);
        Assert.Equal(bar.Count - 1, Dofus2ShortcutBars.Content(one.Player, 1).Shortcuts.Count);
        Assert.Contains(Dofus2ShortcutBars.Content(one.Player, 1).Shortcuts, s => s.Slot == 40);

        one.Player.Character.Level = 30;
        Dofus2ShortcutBars.Fill(one.Player);
        int opened = Dofus2Spells.Known(8, 30).Count - Dofus2Spells.Known(8, 1).Count;
        Assert.True(opened > 0);
        Assert.Equal(bar.Count - 1 + opened, Dofus2ShortcutBars.Content(one.Player, 1).Shortcuts.Count);
    }

    /// <summary>The bar of a character of before the blow had its place, with its class's spells of level 30 where these slots say.</summary>
    private static List<(int Slot, int Spell)> BarFrom(Someone one, Func<int, int, int> slotOf)
    {
        var known = Dofus2Spells.Known(8, 30);
        using (var connection = Dofus2Ledger.Open())
        {
            void Run(string sql)
            {
                using var command = connection.CreateCommand();
                command.CommandText = sql;
                command.ExecuteNonQuery();
            }
            long id = one.Player.Character.Id;
            _ = Dofus2CharacterExtras.Of(id);
            Dofus2ShortcutBars.Content(one.Player, 1);
            Run($"INSERT OR REPLACE INTO Dofus2Extras (CharacterId, BarLevel, Scrolled, Learnt) VALUES ({id}, 30, '', '');");
            for (int i = 0; i < known.Count; i++)
                Run($"INSERT INTO Dofus2Shortcuts (CharacterId, Bar, Slot, Kind, Value, Gid) VALUES ({id}, 1, {slotOf(i, known.Count)}, 4, {known[i]}, 0);");
        }
        one.Again();
        Dofus2ShortcutBars.Fill(one.Player);
        return [.. Dofus2ShortcutBars.Content(one.Player, 1).Shortcuts.Cast<ShortcutSpell>().Select(s => ((int)s.Slot, (int)s.SpellId))];
    }

    [Fact]
    public async Task A_bar_of_before_gets_the_blow_and_only_what_the_server_laid_gives_way()
    {
        if (!Ready()) return;
        var known = Dofus2Spells.Known(8, 30);
        // Nobody has touched it: all of it one place on.
        using (var one = new Someone())
        {
            var bar = BarFrom(one, (i, _) => i);
            Assert.Equal((0, 0), bar[0]);
            Assert.Equal(known.Select((s, i) => (i + 1, s)), bar.Skip(1));
            // Taken off by its player, it does not come back.
            await one.Ask(new ShortcutBarRemoveRequestMessage { BarType = 1, Slot = 0 });
            one.Again();
            Dofus2ShortcutBars.Fill(one.Player);
            Assert.DoesNotContain(Dofus2ShortcutBars.Content(one.Player, 1).Shortcuts.Cast<ShortcutSpell>(), s => s.SpellId == 0);
        }
        // One moved by hand: that one and the others stay, and only the first spell leaves its place.
        using (var one = new Someone())
        {
            var bar = BarFrom(one, (i, n) => i == n - 1 ? 40 : i);
            Assert.Contains((0, 0), bar);
            Assert.Contains((40, known[^1]), bar);
            Assert.Contains((known.Count - 1, known[0]), bar);
            for (int i = 1; i < known.Count - 1; i++) Assert.Contains((i, known[i]), bar);
        }
        // The first place is what its player put there: the blow goes to the first free one.
        using (var one = new Someone())
        {
            var bar = BarFrom(one, (i, n) => n - 1 - i);
            Assert.Contains((0, known[^1]), bar);
            Assert.Contains((known.Count, 0), bar);
        }
    }

    [Fact]
    public async Task The_general_bar_takes_items_smileys_and_emotes_and_refuses_what_the_character_has_not()
    {
        if (!Ready()) return;
        using var one = new Someone();
        var bread = one.Give(NutBread, 2);
        await one.Ask(new ShortcutBarAddRequestMessage { BarType = 0, Shortcut = new ShortcutObjectItem { Slot = 3, ItemUID = (int)bread.Uid, ItemGID = NutBread } });
        await one.Ask(new ShortcutBarAddRequestMessage { BarType = 0, Shortcut = new ShortcutSmiley { Slot = 4, SmileyId = 1 } });
        await one.Ask(new ShortcutBarAddRequestMessage { BarType = 0, Shortcut = new ShortcutEmote { Slot = 5, EmoteId = 1 } });
        var told = await one.Ask(new ShortcutBarAddRequestMessage { BarType = 0, Shortcut = new ShortcutObjectItem { Slot = 6, ItemUID = (int)bread.Uid + 1, ItemGID = NutBread } });
        Assert.IsType<ShortcutBarAddErrorMessage>(Assert.Single(told));
        told = await one.Ask(new ShortcutBarAddRequestMessage { BarType = 1, Shortcut = new ShortcutSpell { Slot = 6, SpellId = 1 } });
        Assert.IsType<ShortcutBarAddErrorMessage>(Assert.Single(told));

        one.Again();
        var kept = Dofus2ShortcutBars.Content(one.Player, 0).Shortcuts;
        Assert.Equal([3u, 4u, 5u], kept.Select(s => s.Slot));
        Assert.Equal((int)bread.Uid, Assert.IsType<ShortcutObjectItem>(kept[0]).ItemUID);

        // The last one eaten: the shortcut stays, without an item.
        await one.Ask(new ObjectDeleteMessage { ObjectUID = (uint)bread.Uid, Quantity = 2 });
        Assert.Equal(0, Assert.IsType<ShortcutObjectItem>(Dofus2ShortcutBars.Content(one.Player, 0).Shortcuts[0]).ItemUID);
        var next = one.Give(NutBread);
        Dofus2ShortcutBars.Follow(one.Player);
        Assert.Equal((int)next.Uid, Assert.IsType<ShortcutObjectItem>(Dofus2ShortcutBars.Content(one.Player, 0).Shortcuts[0]).ItemUID);
    }

    // ----- use ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Bread_heals_and_is_not_eaten_when_there_is_nothing_to_heal()
    {
        if (!Ready()) return;
        using var one = new Someone();
        var bread = one.Give(NutBread, 5);
        var told = await one.Ask(new ObjectUseMessage { ObjectUID = (uint)bread.Uid });
        Assert.True(Says(told, 0, 225));
        Assert.Equal(5, bread.Quantity);

        one.Player.Life = one.Player.MaxLife - 60;
        told = await one.Ask(new ObjectUseMultipleMessage { ObjectUID = (uint)bread.Uid, Quantity = 5 });
        Assert.Equal(one.Player.MaxLife, one.Player.Life);
        Assert.Equal(3, bread.Quantity);
        Assert.Equal("60", Assert.Single(told.OfType<TextInformationMessage>()).Parameters[0]);
        Assert.Equal(3u, Assert.Single(told.OfType<ObjectQuantityMessage>()).Quantity);
        Assert.Single(told.OfType<CharacterStatsListMessage>());
    }

    [Fact]
    public async Task An_item_is_refused_in_a_fight_and_when_its_conditions_are_not_met()
    {
        if (!Ready()) return;
        using var one = new Someone(level: 60);
        var scroll = one.Give(SpellScroll);
        one.Player.Fight = Dofus2Fight.Of(one.Player.MapId, new Dofus2Fighter
        {
            Id = one.Player.ActorId, Team = 0, Look = new EntityLook(), Level = 60, Cell = one.Player.CellId, Life = 100, MaxLife = 100, Player = one.Player,
        });
        Assert.True(Says(await one.Ask(new ObjectUseMessage { ObjectUID = (uint)scroll.Uid }), 1, 91));
        one.Player.Fight = null;

        // Under level 50 only.
        var level = one.Give(LevelScroll);
        Assert.True(Says(await one.Ask(new ObjectUseMessage { ObjectUID = (uint)level.Uid }), 1, 1));
        Assert.Equal(1, level.Quantity);

        // A hat is worn, not used.
        var hat = one.Give(AdventurerHat);
        Assert.True(Says(await one.Ask(new ObjectUseMessage { ObjectUID = (uint)hat.Uid }), 1, 230));
    }

    [Fact]
    public async Task Scrolls_give_spell_points_characteristics_and_levels()
    {
        if (!Ready()) return;
        using var one = new Someone();
        int points = one.Player.Progress.SpellsPoints, intelligence = one.Player.Progress.Intelligence;
        await one.Ask(new ObjectUseMessage { ObjectUID = (uint)one.Give(SpellScroll).Uid });
        Assert.Equal(points + 1, one.Player.Progress.SpellsPoints);
        Assert.DoesNotContain(one.Player.Inventory, i => i.Gid == SpellScroll);

        // Good for ten points and no more: its own condition.
        var food = one.Give(FoodWithLimit, 12);
        for (int i = 0; i < 12; i++) await one.Ask(new ObjectUseMessage { ObjectUID = (uint)food.Uid });
        Assert.Equal(intelligence + 10, one.Player.Progress.Intelligence);
        Assert.Equal(2, food.Quantity);

        await one.Ask(new ObjectUseMessage { ObjectUID = (uint)one.Give(LevelScroll).Uid });
        Assert.Equal(31, one.Player.Level);
    }

    [Fact]
    public async Task City_and_recall_potions_take_the_character_away()
    {
        if (!Ready()) return;
        using var one = new Someone();
        // The potion does not work in Incarnam, where the character starts.
        one.Player.MapId = Dofus2ItemUseEffects.Doorsteps[81];
        var told = await one.Ask(new ObjectUseMessage { ObjectUID = (uint)one.Give(CityPotion).Uid });
        Assert.True(one.Player.MapId == Dofus2ItemUseEffects.Doorsteps[189], string.Join(" ", told.Select(m => m is TextInformationMessage t ? $"{t.MsgType}/{t.MsgId}" : m.GetType().Name)));
        await one.Ask(new ObjectUseMessage { ObjectUID = (uint)one.Give(RecallPotion).Uid });
        Assert.Equal(Dofus2Interactives.SavePointOf(one.Player), one.Player.MapId);
        Assert.DoesNotContain(one.Player.Inventory, i => i.Gid is CityPotion or RecallPotion);
        Assert.All(Dofus2ItemUseEffects.Doorsteps.Values, map => Assert.True(Dofus2Maps.Exists(map), $"{map}"));
    }

    // ----- what is worn ---------------------------------------------------------------------------------------

    [Fact]
    public async Task Wearing_two_pieces_of_a_set_tells_its_bonus_and_taking_one_off_ends_it()
    {
        if (!Ready()) return;
        using var one = new Someone();
        var (cape, hat) = (one.Give(AdventurerCape), one.Give(AdventurerHat));
        await one.Ask(new ObjectSetPositionMessage { ObjectUID = (uint)cape.Uid, Position = Cape, Quantity = 1 });
        var told = await one.Ask(new ObjectSetPositionMessage { ObjectUID = (uint)hat.Uid, Position = Hat, Quantity = 1 });
        var set = Assert.Single(told.OfType<SetUpdateMessage>());
        Assert.Equal((uint)AdventurerSet, set.SetId);
        Assert.Equal([(uint)AdventurerCape, (uint)AdventurerHat], set.SetObjects.Order());
        Assert.NotEmpty(set.SetEffects);

        told = await one.Ask(new ObjectSetPositionMessage { ObjectUID = (uint)hat.Uid, Position = Bag, Quantity = 1 });
        Assert.Empty(Assert.Single(told.OfType<SetUpdateMessage>()).SetEffects);
    }

    [Fact]
    public async Task One_ring_of_a_stack_goes_on_and_a_second_alike_does_not()
    {
        if (!Ready()) return;
        using var one = new Someone();
        var stack = one.Give(AdventurerRing);
        stack.Quantity = 3;
        Dofus2Items.Update(stack);
        await one.Ask(new ObjectSetPositionMessage { ObjectUID = (uint)stack.Uid, Position = 2, Quantity = 1 });
        Assert.Equal(2, stack.Quantity);
        var worn = Assert.Single(one.Player.Inventory, i => i.Position == 2);
        Assert.Equal(1, worn.Quantity);
        Assert.IsType<ObjectErrorMessage>(Assert.Single(await one.Ask(new ObjectSetPositionMessage { ObjectUID = (uint)stack.Uid, Position = 4, Quantity = 1 })));
        await one.Ask(new ObjectSetPositionMessage { ObjectUID = (uint)worn.Uid, Position = 4, Quantity = 1 });
        Assert.Equal(4, worn.Position);
    }

    // ----- the ground -----------------------------------------------------------------------------------------

    [Fact]
    public async Task What_is_dropped_lies_on_the_map_until_somebody_stops_on_it()
    {
        if (!Ready()) return;
        using var one = new Someone();
        using var other = new Someone();
        var bread = one.Give(NutBread, 5);
        await one.Ask(new ObjectDropMessage { ObjectUID = (uint)bread.Uid, Quantity = 2 });
        Assert.Equal(3, bread.Quantity);
        var lying = Dofus2Ground.ListOf(one.Player.MapId)!;
        int cell = (int)lying.Cells[lying.ReferenceIds.IndexOf(NutBread)];
        Assert.NotEqual(one.Player.CellId, cell);

        other.Player.CellId = cell;
        var told = await other.Told(() => Dofus2Ground.PickUpAsync(other.Player));
        Assert.Equal(2u, Assert.Single(told.OfType<ObjectAddedMessage>()).Object.Quantity);
        Assert.DoesNotContain((uint)cell, Dofus2Ground.ListOf(one.Player.MapId)?.Cells ?? []);

        told = await one.Ask(new ObjectDropMessage { ObjectUID = (uint)bread.Uid, Quantity = 4 });
        Assert.Equal(4, Assert.IsType<ObjectErrorMessage>(Assert.Single(told)).Reason);
    }

    // ----- living objects and pets ----------------------------------------------------------------------------

    [Fact]
    public async Task A_living_object_joins_the_worn_hat_eats_changes_skin_and_leaves()
    {
        if (!Ready()) return;
        using var one = new Someone(level: 60);
        var (hat, living, food) = (one.Give(AdventurerHat), one.Give(LivingHat), one.Give(2411));
        Assert.True(Says(await one.Ask(new ObjectSetPositionMessage { ObjectUID = (uint)living.Uid, Position = Hat, Quantity = 1 }), 1, 161));
        await one.Ask(new ObjectSetPositionMessage { ObjectUID = (uint)hat.Uid, Position = Hat, Quantity = 1 });
        var told = await one.Ask(new ObjectSetPositionMessage { ObjectUID = (uint)living.Uid, Position = Hat, Quantity = 1 });
        Assert.Equal((uint)hat.Uid, Assert.Single(told.OfType<ObjectModifiedMessage>()).Object.ObjectUID);
        Assert.DoesNotContain(living, one.Player.Inventory);
        Assert.Equal(LivingHat, Dofus2LivingObjects.LivingOn(hat));

        // Hungry since the day before.
        Dofus2ItemEffects.Set(hat, Dofus2ItemEffects.LastMeal, Dofus2ItemEffects.Now() - 24 * 60);
        Dofus2ItemEffects.Set(hat, Dofus2ItemEffects.LivingExperience, 9);
        told = await one.Ask(new ObjectFeedMessage { ObjectUID = (uint)hat.Uid, FoodUID = (uint)food.Uid, FoodQuantity = 1 });
        Assert.Single(told.OfType<ObjectModifiedMessage>());
        Assert.DoesNotContain(food, one.Player.Inventory);
        Assert.Equal(2, Dofus2LivingObjects.LevelOf(Dofus2ItemEffects.Get(hat, Dofus2ItemEffects.LivingExperience)));

        int look = Dofus2LivingObjects.SkinOf(hat);
        await one.Ask(new LivingObjectChangeSkinRequestMessage { LivingUID = (uint)hat.Uid, LivingPosition = Hat, SkinId = 2 });
        Assert.Equal(look + 1, Dofus2LivingObjects.SkinOf(hat));
        await one.Ask(new LivingObjectChangeSkinRequestMessage { LivingUID = (uint)hat.Uid, LivingPosition = Hat, SkinId = 3 });
        Assert.Equal(look + 1, Dofus2LivingObjects.SkinOf(hat));

        await one.Ask(new LivingObjectDissociateMessage { LivingUID = (uint)hat.Uid, LivingPosition = Hat });
        Assert.Equal(0, Dofus2LivingObjects.LivingOn(hat));
        Assert.Equal(2, Dofus2ItemEffects.Get(Assert.Single(one.Player.Inventory, i => i.Gid == LivingHat), Dofus2ItemEffects.Skin));
    }

    [Fact]
    public async Task One_meal_feeds_one_pet_of_a_stack()
    {
        if (!Ready()) return;
        using var one = new Someone();
        var pets = one.Give(GreenPet, 3);
        var food = one.Give(Enumerable.Range(1, 14000).First(g => Dofus2Items.Exists(g) && Dofus2Pets.Eats(GreenPet, g)), 2);
        Dofus2ItemEffects.Set(pets, Dofus2ItemEffects.LastFood, 0);
        var told = await one.Ask(new ObjectFeedMessage { ObjectUID = (uint)pets.Uid, FoodUID = (uint)food.Uid, FoodQuantity = 1 });
        Assert.Equal((2, 0), (pets.Quantity, Dofus2ItemEffects.Get(pets, Dofus2ItemEffects.LastFood)));
        var fed = Assert.Single(one.Player.Inventory, i => i.Gid == GreenPet && i != pets);
        Assert.Equal((1, food.Gid), (fed.Quantity, Dofus2ItemEffects.Get(fed, Dofus2ItemEffects.LastFood)));
        Assert.Equal((uint)fed.Uid, Assert.Single(told.OfType<ObjectAddedMessage>()).Object.ObjectUID);
    }

    [Fact]
    public async Task An_improvement_potion_works_once_on_the_pet_it_is_for()
    {
        if (!Ready()) return;
        using var one = new Someone();
        var potion = one.Give(GreenPetPotion, 2);
        Assert.True(Says(await one.Ask(new ObjectUseMessage { ObjectUID = (uint)potion.Uid }), 1, 230));
        var pet = one.Give(GreenPet);
        var told = await one.Ask(new ObjectUseMessage { ObjectUID = (uint)potion.Uid });
        Assert.Equal((uint)pet.Uid, Assert.Single(told.OfType<ObjectModifiedMessage>()).Object.ObjectUID);
        Assert.Equal(1, Dofus2ItemEffects.Get(pet, Dofus2ItemEffects.Improved));
        Assert.Equal(1, potion.Quantity);
        await one.Ask(new ObjectUseMessage { ObjectUID = (uint)potion.Uid });
        Assert.Equal(1, potion.Quantity);
    }

    [Fact]
    public void An_improved_pet_that_grows_gives_a_tenth_more_than_the_same_pet_as_it_was()
    {
        if (!Ready()) return;
        var templates = Enumerable.Range(1, 14000).Where(g => Dofus2Items.Exists(g)).ToList();
        var pairs = from potion in templates.Where(g => Dofus2Items.Template(g)!.TypeId is 116 or 122)
                    from pet in templates.Where(g => Pets.IsPet(g) && Dofus2ItemNames.IsPetOf(g, potion))
                    select (potion, pet);
        var (used, grown) = pairs.First();
        using var one = new Someone();
        var item = one.Give(grown);
        var plain = Pets.Fed(grown, Pets.Fresh(grown), 100_000, out _, out _).Where(e => Dofus2Pets.Grows(grown, e.Effect)).ToList();
        Assert.NotEmpty(plain);
        item.Effects.Clear();
        item.Effects.AddRange(Pets.Fed(grown, Pets.Fresh(grown), 100_000, out _, out _).Select(e => (e.Effect, (int)e.Value)));
        Assert.NotNull(Dofus2Pets.Improve(one.Player, used));
        foreach (var line in plain) Assert.Equal((int)(line.Value * 110 / 100), Assert.Single(item.Effects, e => e.EffectId == line.Effect).Value);
    }

    // ----- presets --------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_preset_is_saved_put_on_again_changed_and_thrown_away()
    {
        if (!Ready()) return;
        using var one = new Someone();
        var (cape, hat) = (one.Give(AdventurerCape), one.Give(AdventurerHat));
        foreach (var (item, slot) in new[] { (cape, Cape), (hat, Hat) })
            await one.Ask(new ObjectSetPositionMessage { ObjectUID = (uint)item.Uid, Position = (uint)slot, Quantity = 1 });
        var told = await one.Ask(new InventoryPresetSaveMessage { PresetId = 2, SymbolId = 4, SaveEquipment = true });
        Assert.Equal(2, Assert.Single(told.OfType<InventoryPresetUpdateMessage>()).Preset.Objects.Count);
        Assert.Equal(1u, Assert.Single(told.OfType<InventoryPresetSaveResultMessage>()).Code);
        await one.Ask(new ShortcutBarAddRequestMessage { BarType = 0, Shortcut = new ShortcutObjectPreset { Slot = 0, PresetId = 2 } });

        foreach (var item in new[] { cape, hat })
            await one.Ask(new ObjectSetPositionMessage { ObjectUID = (uint)item.Uid, Position = Bag, Quantity = 1 });
        one.Again();
        Assert.Equal(4u, Assert.Single(Dofus2Presets.All(one.Player)).SymbolId);
        told = await one.Ask(new InventoryPresetUseMessage { PresetId = 2 });
        Assert.Equal(1u, Assert.Single(told.OfType<InventoryPresetUseResultMessage>()).Code);
        Assert.Equal([Hat, Cape], one.Player.Inventory.Select(i => i.Position).Order());

        told = await one.Ask(new InventoryPresetItemUpdateRequestMessage { PresetId = 2, Position = Hat, ObjUid = 0 });
        Assert.Equal(0u, Assert.Single(told.OfType<InventoryPresetItemUpdateMessage>()).PresetItem.ObjGid);
        await one.Ask(new ObjectDeleteMessage { ObjectUID = (uint)one.Player.Inventory.Single(i => i.Gid == AdventurerCape).Uid, Quantity = 1 });
        told = await one.Ask(new InventoryPresetUseMessage { PresetId = 2 });
        var result = Assert.Single(told.OfType<InventoryPresetUseResultMessage>());
        Assert.Equal((2u, (uint)Cape), (result.Code, Assert.Single(result.UnlinkedPosition)));

        told = await one.Ask(new InventoryPresetDeleteMessage { PresetId = 2 });
        Assert.Equal(1u, Assert.Single(told.OfType<InventoryPresetDeleteResultMessage>()).Code);
        Assert.Single(told.OfType<ShortcutBarRemovedMessage>());
        Assert.Empty(Dofus2Presets.All(one.Player));
    }

    [Fact]
    public async Task Coming_in_sends_both_bars_and_the_presets()
    {
        if (!Ready()) return;
        using var one = new Someone();
        var told = await one.Told(() => Dofus2World.SendCharacterStateAsync(one.Player.Connection));
        Assert.Equal([0u, 1u], told.OfType<ShortcutBarContentMessage>().Select(b => b.BarType));
        Assert.Single(told.OfType<InventoryContentAndPresetMessage>());
    }
}
