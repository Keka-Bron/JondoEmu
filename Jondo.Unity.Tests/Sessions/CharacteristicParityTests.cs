using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Mods;
using Jondo.Unity.Server.Network;
using Jondo.Unity.ServerMods;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Sessions;

[CollectionDefinition("characteristic parity", DisableParallelization = true)]
public sealed class CharacteristicParityCollection;

[Collection("characteristic parity")]
public sealed class CharacteristicParityTests
{
    private static void Add(GameSession session, long uid, int template, int slot, params (int Effect, int Value)[] effects)
    {
        var item = new Equipment.Item { Uid = uid, Template = template, Position = slot };
        item.Effects.AddRange(effects.Select(e => new Equipment.ItemEffect(e.Effect, e.Value, 0, 0)));
        session.State.EquipmentItems[uid] = item;
    }

    private static CharacterCharacteristicDetailedUsable Usable(CharacterCharacteristics sheet, int id)
        => Assert.IsType<CharacterCharacteristicCaseUsable>(sheet.Characteristics.Single(s => s.CharacteristicId == id).CharacteristicCase).Value;
    private static int Total(CharacterCharacteristicDetailedUsable value)
        => value.Base + value.Context + value.Equipment + value.Temporary + value.Additional + value.Alignment;

    private sealed class OneHero(GameSession controller, GameSession hero) : IFightParticipantPolicy
    {
        public IReadOnlyList<ControlledFightParticipant> SelectOpeningParticipants(long openerId, int places)
            => openerId == controller.CharacterId && places > 0 ? [new(hero, openerId)] : [];
        public ControlledFightParticipant? FindParticipant(long id)
            => id == hero.CharacterId ? new(hero, controller.CharacterId) : null;
        public bool ShouldPassTurn(long id) => false;
        public IReadOnlyList<(int Slot, int Spell)> ArrangeControlledBar(int weaponSpell, bool withWeapon,
            IReadOnlyList<(int Slot, int Spell)> bar, IReadOnlyList<(int Spell, int Grade)> spells) => bar;
        public IReadOnlyList<(long Giver, long Recipient)> SelectLootRecipients(IReadOnlyList<long> winners) => [];
        public Task RestoreFollowerPresenceAsync(ICharacterSession session) => Task.CompletedTask;
    }

    [Fact]
    public void Joining_hero_uses_its_own_equipment_and_bar_while_the_controller_is_bound()
    {
        var controller = GameSession.SinSocket();
        var hero = GameSession.SinSocket();
        controller.BindAccount(8_941_780_010, 1);
        hero.BindAccount(controller.AccountId, 1);
        controller.State.CharacterId = 8_941_780_011;
        controller.State.Breed = 5;
        controller.State.SpellBarLevel = 40;
        hero.State.CharacterId = 8_941_780_012;
        hero.State.CharacterLevel = 100;
        hero.State.Breed = 8;
        Add(hero, 1, 0, 0, (118, 72));
        Add(controller, 2, 19986, 1, (96, 60));
        Add(hero, 3, 18017, 1, (96, 30));
        var fight = new FightInstance(987_003, 191105026);
        fight.SetPlacementCells([300, 301], [310]);
        fight.AddPlayer(new Fighter { Id = controller.CharacterId, MaxHP = 100, CurrentHP = 100 });
        using var context = SessionContext.Push(controller);
        var unregister = ServerModHooks.Register<IFightParticipantPolicy>(new OneHero(controller, hero));
        try
        {
            var fighter = Assert.Single(FightHandler.AdmitJoiningParticipants(fight, controller, FightInstance.Azules));
            Assert.Equal(hero.CharacterId, fighter.Id);
            Assert.Equal(controller.CharacterId, fighter.DrivenBy);
            var hit = FightHandler.WeaponFor(controller, fighter);
            Assert.Equal(18017, hit.Template);
            Assert.Equal(30, hit.Data!.BaseDamageMax);
            Assert.Equal(hit.Data.APCost, FightHandler.LimitesDelQueLanza(controller, fighter, 0).Cost);
            Assert.Equal(72, fighter.Strength);
            Assert.Equal(100, fighter.Level);
            Assert.Equal(8, fighter.Breed);
            Assert.Equal(fight.FightId, hero.State.FightId);
            Assert.True(hero.State.IsInFight);
            Assert.Equal(100, hero.State.SpellBarLevel);
            Assert.Equal(40, controller.State.SpellBarLevel);
            Assert.Empty(controller.State.SpellBar);
            Assert.Same(controller, SessionContext.Actual);
        }
        finally { unregister(); }
    }

    [Fact]
    public async Task Repeated_confirmation_saves_each_participants_own_share_after_the_hero_policy_detaches()
    {
        const long account = 8_941_780_020, map = 191105026;
        if (!MapManager.WalkableCells.ContainsKey(map)) MapManager.Initialize();
        var created = new List<long>();
        long Create(string name)
        {
            long id = DatabaseManager.CreateCharacter(account, 1, name, 5, 0, 1,
                [-1, -1, -1, -1, -1], map, 100, 0, 0, []);
            Assert.True(id > 0);
            created.Add(id);
            return id;
        }

        try
        {
            await using var pipe = await ClientPipe.OpenAsync(account, Create("Payout-Main"), map);
            var controller = pipe.Session;
            var hero = GameSession.SinSocket();
            hero.BindAccount(account, 1);
            hero.State.CharacterId = Create("Payout-Hero");
            foreach (var session in new[] { controller, hero })
                using (SessionContext.Push(session)) Assert.True(DatabaseManager.LoadCharacter(session.CharacterId));
            controller.State.Kamas = 70;
            hero.State.Kamas = 13;
            hero.State.StatWisdom = 300;
            hero.State.Experience = ExperienceTable.LevelFloor(101) - 1;
            int points = hero.State.CharacterRemainingPoints;
            var other = GameSession.SinSocket();
            other.State.CharacterId = 8_941_780_021;
            other.State.Kamas = 123;
            using var ambient = SessionContext.Push(other);
            var unregister = ServerModHooks.Register<IFightParticipantPolicy>(new OneHero(controller, hero));
            try
            {
                await FightHandler.InitiateFightFromMobCollision(controller, new MobSpawnManager.MobGroup
                {
                    MobId = -controller.CharacterId,
                    Members = [new() { Monster = new() { Id = 0, Look = "{1}" }, Level = 100 }],
                }, map, arenaMapId: map);
            }
            finally { unregister(); }

            var fight = Assert.IsType<FightInstance>(FightHandler.FightById(controller.State.FightId));
            fight.CancelPlacementTimer();
            try
            {
                Assert.True(hero.State.IsInFight);
                fight.StartFight();
                var monster = Assert.Single(fight.Rojo);
                monster.XpReward = 1000;
                monster.CurrentHP = 0;
                Assert.True(await FightHandler.CheckFightOverAsync(pipe.ToClient, fight));
                FightHandler.PlanRewards(fight);
                var masterShare = Assert.IsType<FightHandler.Reward>(FightHandler.RewardOf(fight, controller.CharacterId));
                var heroShare = Assert.IsType<FightHandler.Reward>(FightHandler.RewardOf(fight, hero.CharacterId));
                Assert.True(heroShare.Xp > masterShare.Xp && masterShare.Xp > 0);
                long masterXp = controller.State.Experience + masterShare.Xp;
                long heroXp = hero.State.Experience + heroShare.Xp;
                var ready = new FightTurnReadyRequest(false);
                await FightHandler.HandleCombatConfirmationAsync(controller, ready);
                await FightHandler.HandleCombatConfirmationAsync(controller, ready);
                Assert.Null(FightHandler.RewardOf(fight, hero.CharacterId));
                Assert.Null(FightHandler.FightById(fight.FightId));
                Assert.Equal(points + 5, hero.State.CharacterRemainingPoints);
                Assert.Equal(101, hero.State.CharacterLevel);

                foreach (var (session, xp, kamas, share) in new[]
                {
                    (controller, masterXp, 70 + masterShare.Kamas, masterShare),
                    (hero, heroXp, 13 + heroShare.Kamas, heroShare),
                })
                {
                    Assert.False(session.State.IsInFight);
                    Assert.Equal((xp, kamas), (session.State.Experience, session.State.Kamas));
                    var reloaded = GameSession.SinSocket();
                    using (SessionContext.Push(reloaded)) Assert.True(DatabaseManager.LoadCharacter(session.CharacterId));
                    Assert.Equal((xp, kamas), (reloaded.State.Experience, reloaded.State.Kamas));
                    Assert.Equal(session.State.CharacterRemainingPoints, reloaded.State.CharacterRemainingPoints);
                    int coins = share.Loot[JondoCoin.TemplateId];
                    Assert.Equal(coins, Equipment.HowMany(session, JondoCoin.TemplateId));
                    Assert.Equal(coins, DatabaseManager.LoadInventory(session.CharacterId).Single(i => i.ItemId == JondoCoin.TemplateId).Quantity);
                }
                Assert.Same(other, SessionContext.Actual);
                Assert.Equal(123, other.State.Kamas);
                Assert.Empty(other.State.EquipmentItems);
            }
            finally
            {
                if (FightHandler.FightById(fight.FightId) == fight)
                    using (SessionContext.Push(controller))
                        await FightHandler.AbandonFromOutsideAsync(fight, controller.CharacterId);
            }
        }
        finally
        {
            foreach (long id in created) DatabaseManager.DeleteCharacter(id, account);
        }
    }

    [Theory]
    [InlineData(99, 0, 0, 6)]
    [InlineData(100, 0, 0, 7)]
    [InlineData(200, 0, 0, 7)]
    [InlineData(354, 0, 0, 7)]
    [InlineData(99, 8, 3, 6)]
    [InlineData(100, 8, 3, 7)]
    public void AP_MP_contributions_and_caps_agree_without_hiding_equipment(int level, int apCap, int mpCap, int innate)
    {
        var previous = ServerSettings.Current;
        try
        {
            ServerSettings.UseForTests(new() { MaxActionPoints = apCap, MaxMovementPoints = mpCap });
            var own = GameSession.SinSocket();
            own.State.CharacterLevel = level;
            Add(own, 1, 0, 1, (111, 5), (128, 2), (169, 1), (101, 6), (96, 60));
            var wrong = GameSession.SinSocket();
            wrong.State.CharacterLevel = 1;
            using var context = SessionContext.Push(wrong);
            var combat = own.Combat;
            var sheet = CharacteristicsMessages.Live.Snapshot(own).Stats;
            var ap = Usable(sheet, Stat.ActionPoints);
            var mp = Usable(sheet, Stat.MovementPoints);
            Assert.Equal(innate, ap.Base);
            Assert.Equal(5, ap.Equipment); // Weapon AP cost is not an AP bonus.
            Assert.Equal(1, mp.Equipment); // Signed MP penalty remains negative.
            Assert.Equal(apCap > 0 ? Math.Min(innate + 5, apCap) : innate + 5, Total(ap));
            Assert.Equal(mpCap > 0 ? Math.Min(4, mpCap) : 4, Total(mp));
            Assert.Equal(Total(ap), combat.GetPlayerMaxAp());
            Assert.Equal(Total(mp), combat.GetPlayerMaxMp());
            Assert.Equal(0, combat.GetEquipBonus(Stat.Shield));
            Assert.Same(wrong, SessionContext.Actual);
        }
        finally { ServerSettings.UseForTests(previous); }
    }

    [Fact]
    public void Multiple_general_sets_bonus_slots_scrolls_and_alterations_feed_combat_and_owner_sheet()
    {
        var own = GameSession.SinSocket();
        const long character = 8_941_780_001;
        own.State.CharacterId = character;
        own.State.CharacterLevel = 200;
        own.State.Breed = 8;
        own.State.StaffApReduction = 11;
        own.State.StatStrength = 20; own.State.ScrolledStrength = 10;
        own.State.StatVitality = 30; own.State.ScrolledVitality = 5;
        // Two pieces each from sets 1 and 3: +15 strength/vitality, +5 intelligence.
        Add(own, 1, 2411, 0, (118, 7), (125, 30));
        Add(own, 2, 2414, 1);
        Add(own, 3, 2410, 2);
        Add(own, 4, 2413, 3);
        Add(own, 5, 0, BonusSlots.BoostFood, (124, 25));
        Add(own, 6, 0, Equipment.Bag, (118, 999));
        var wrong = GameSession.SinSocket();
        wrong.State.CharacterId = character + 10;
        wrong.State.Breed = 5;
        wrong.State.CharacterLevel = 40;
        wrong.State.SpellBarLevel = 40;
        wrong.State.StaffApReduction = 99;
        using var context = SessionContext.Push(wrong);
        try
        {
            Assert.NotNull(Alterations.Gain(character, 625, DateTime.UtcNow)); // +50 initiative.
            var combat = own.Combat;
            var sheet = CharacteristicsMessages.Live.Snapshot(own).Stats;
            CharacterCharacteristicDetailed Detail(int id) => Assert.IsType<CharacterCharacteristicCaseDetailed>(
                sheet.Characteristics.Single(s => s.CharacteristicId == id).CharacteristicCase).Value;
            Assert.Equal(22, combat.GetEquipBonus(Stat.Strength));
            Assert.Equal(45, combat.GetEquipBonus(Stat.Vitality));
            Assert.Equal(25, combat.GetEquipBonus(Stat.Wisdom));
            Assert.Equal(1130, combat.GetPlayerMaxHp());
            Assert.Equal(107, combat.GetPlayerInitiative());
            Assert.Equal(Detail(Stat.Strength).Equipment, combat.GetEquipBonus(Stat.Strength));
            Assert.Equal(Detail(Stat.LifePoints).Base + Detail(Stat.Vitality).Base
                + Detail(Stat.Vitality).Additional + Detail(Stat.Vitality).Equipment, combat.GetPlayerMaxHp());
            Assert.Equal(Detail(Stat.Initiative).Base + Detail(Stat.Initiative).Temporary, combat.GetPlayerInitiative());

            var fighter = FightHandler.BuildPlayerFighter(own, new FightInstance(987_001, 191105026));
            Assert.Equal(character, fighter.Id);
            Assert.Equal(8, fighter.Breed);
            Assert.Equal(200, fighter.Level);
            Assert.Equal(1130, fighter.MaxHP);
            Assert.Equal(52, fighter.Strength);
            Assert.Equal(107, fighter.Initiative);
            Assert.Equal(13, fighter.Otras[82]); // 25 wisdom plus the participant's staff adjustment.
            Assert.Equal(200, own.State.SpellBarLevel);
            Assert.Equal(40, wrong.State.SpellBarLevel);
            own.State.EquipmentItems.Remove(2);
            Assert.Equal(1125, own.Combat.GetPlayerMaxHp());
            Assert.Equal(97, own.Combat.GetPlayerInitiative());
            Assert.Equal(1130, combat.GetPlayerMaxHp()); // A captured calculation is detached.
            Assert.Same(wrong, SessionContext.Actual);
        }
        finally { Alterations.Lose(character, 625); Alterations.Forget(character); }
    }

    [Fact]
    public void Mutation_grade_replaces_human_equipment_and_caps_in_owner_and_actual_fighter()
    {
        var previous = ServerSettings.Current;
        try
        {
            ServerSettings.UseForTests(new() { MaxActionPoints = 2, MaxMovementPoints = 2 });
            var own = GameSession.SinSocket();
            own.State.CharacterId = 8_941_780_002;
            own.State.CharacterLevel = 200;
            own.State.StatVitality = 900;
            Add(own, 1, 0, 0, (111, 10), (125, 1000));
            var mutation = new Equipment.Item { Uid = 2, Position = Mutations.Slot };
            mutation.Effects.Add(new(Mutations.TransformsInto, 0, 3577, 1));
            own.State.EquipmentItems[2] = mutation;
            using var context = SessionContext.Push(GameSession.SinSocket());
            var sheet = CharacteristicsMessages.Live.Snapshot(own).Stats;
            var fighter = FightHandler.BuildPlayerFighter(own, new FightInstance(987_002, 191105026));
            Assert.Equal(3577, fighter.IncarnatedMonster);
            Assert.Equal((10000, 4, 4), (fighter.MaxHP, fighter.MaxAP, fighter.MaxMP));
            Assert.Equal(4, Total(Usable(sheet, Stat.ActionPoints)));
            Assert.Equal(4, Total(Usable(sheet, Stat.MovementPoints)));
        }
        finally { ServerSettings.UseForTests(previous); }
    }
}
