using System.Reflection;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;
using Xunit.Abstractions;

namespace Jondo.Unity.Tests.World;

[Collection("Heroes gameplay")]
public sealed class HeroesAiFightTests(ITestOutputHelper output)
{
    [Fact]
    public async Task Worn_companion_enters_with_hero_and_follows_its_control_mode()
    {
        await using var world = await HeroesAiTestWorld.Open(2);
        Companions.Initialize();
        var hero = Assert.IsType<GameSession>(world.Groups.Find(world.Heroes[0])!.Session);
        hero.State.EquipmentItems.Add(20, new Equipment.Item
        {
            Uid = 20, Template = 14961, Position = Equipment.CompanionSlot, Quantity = 1,
            Effects = { new Equipment.ItemEffect(Companions.ItemEffect, 1, 0, 0) },
        });
        var fight = await world.OpenFight();
        var companion = Assert.Single(fight.Azul.Where(f => f.IsCompanion));
        Assert.Equal(hero.CharacterId, companion.CompanionOwner);
        Assert.Equal(world.OriginalMaster, companion.DrivenBy);
        Assert.NotEqual(Assert.Single(fight.Rojo).Id, companion.Id);
        Assert.False(FightHandler.CanAutomateCompanion(fight, companion, world.Pipe.Session, world.Groups));
        Assert.Equal("ok", world.Groups.SetAiPlay(world.Pipe.Session, true));
        Assert.True(FightHandler.CanAutomateCompanion(fight, companion, world.Pipe.Session, world.Groups));
    }

    private static async Task<(FightInstance Fight, Fighter Hero, Fighter Master, Fighter Enemy)> Ready(
        HeroesAiTestWorld world, int spell, bool masterFirst = false, bool fullGrimoire = false)
    {
        var fight = await world.OpenFight();
        var hero = fight.Buscar(world.Heroes[0])!;
        var master = fight.Buscar(world.OriginalMaster)!;
        var enemy = Assert.Single(fight.Rojo);
        Assert.Contains(hero.HechizosDeInvocado, s => s.Spell == spell && s.Grade > 0);
        if (!fullGrimoire) hero.HechizosDeInvocado = hero.HechizosDeInvocado.Where(s => s.Spell == spell).ToArray();
        var grade = Assert.Single(hero.HechizosDeInvocado, s => s.Spell == spell).Grade;
        Assert.NotEmpty(SpellEffects.De(spell, grade));
        Assert.NotNull(Jondo.Unity.Server.DatabaseManager.GetSpellCombatData(spell, grade));

        foreach (var actor in fight.Azul.Concat(fight.Rojo))
        {
            actor.MaxHP = actor.CurrentHP = 10000;
            actor.MaxAP = actor.CurrentAP = 12;
            actor.MaxMP = actor.CurrentMP = 0;
            actor.Strength = actor.Intelligence = actor.Chance = actor.Agility = 400;
            actor.Initiative = 1;
        }
        var cells = MapManager.WalkableCells[HeroesAiTestWorld.RealMap].Order().ToArray();
        int centre = cells.First(c => cells.Count(n => MapGeometry.Distance(c, n) == 1) >= 3);
        hero.CellId = centre;
        enemy.CellId = cells.First(c => MapGeometry.Distance(centre, c) == 1);
        master.CellId = cells.First(c => MapGeometry.Distance(centre, c) == 1 && c != enemy.CellId);
        hero.Initiative = masterFirst ? 1 : 10000;
        master.Initiative = masterFirst ? 10000 : 1;
        fight.TurnOrder.Clear();
        using (SessionContext.Push(world.Pipe.Session))
            await FightHandler.StartFightAsync(fight);
        Assert.Same(masterFirst ? master : hero, fight.CurrentFighter);
        using (await world.Pipe.Session.EnterTurnAsync())
            await FightHandler.HandleCombatConfirmationAsync(world.Pipe.Session,
                new Jondo.Unity.Protocol.Game.FightTurnReadyRequest(false));
        fight.CancelTurnTimer();
        Assert.False(fight.TurnAwaitingConfirmation);
        Assert.Equal(fight.CurrentFighter!.Id, fight.LastAnnouncedTurn.FighterId);
        await world.AwaitTurnStart(fight.CurrentFighter.Id);
        // Opening passives are native too, but are not decisions made by the AI turn.
        world.OpeningCasts = world.Casts(hero.Id);
        world.Events.Clear();
        return (fight, hero, master, enemy);
    }

    private static async Task Run(HeroesAiTestWorld world)
    {
        Assert.Equal("ok", world.Groups.SetAiPlay(world.Pipe.Session, true));
        await FightHandler.RefreshCompanionAutomationAsync(world.Pipe.Session).WaitAsync(TimeSpan.FromSeconds(20));
    }

    private static async Task ObserveAutomaticHeroTurn(HeroesAiTestWorld world, FightInstance fight,
        Fighter master, Fighter hero)
    {
        Assert.Same(world.Pipe.ToClient, world.Pipe.Session.Stream);
        Assert.True(world.Pipe.Session.IsInWorld);
        Assert.Null(Assert.IsType<GameSession>(world.Groups.Find(hero.Id)!.Session).Stream);
        Assert.Same(master, fight.CurrentFighter);
        using (await world.Pipe.Session.EnterTurnAsync())
            await FightHandler.HandleLiveRequestAsync(world.Pipe.Session,
                new Jondo.Unity.Protocol.Game.FightTurnFinishRequest(false), 1);
        await world.AwaitTurnEnd(master.Id);

        var clock = System.Diagnostics.Stopwatch.StartNew();
        bool observedHero = fight.CurrentFighter?.Id == hero.Id;
        while (clock.Elapsed < TimeSpan.FromSeconds(8))
        {
            observedHero |= fight.CurrentFighter?.Id == hero.Id;
            if (world.Casts(hero.Id) > 0 && fight.CurrentFighter?.Id != hero.Id) break;
            if (fight.TurnAwaitingConfirmation || fight.FinPendiente != 0)
                using (await world.Pipe.Session.EnterTurnAsync())
                    await FightHandler.HandleCombatConfirmationAsync(world.Pipe.Session,
                        new Jondo.Unity.Protocol.Game.FightTurnReadyRequest(false));
            await Task.Delay(10);
        }
        Assert.True(observedHero, "Native turn handoff must reach the attached hero.");
    }

    [Fact]
    public async Task AI_enabled_before_combat_starts_on_native_master_to_hero_handoff_without_explicit_wake()
    {
        await using var world = await HeroesAiTestWorld.Open(2);
        Assert.Equal("ok", world.Groups.SetAiPlay(world.Pipe.Session, true));
        var (fight, hero, master, enemy) = await Ready(world, 31110, masterFirst: true);
        int enemyLife = enemy.CurrentHP;

        // Only normal player packets after this point. No direct scheduler wake is permitted.
        await ObserveAutomaticHeroTurn(world, fight, master, hero);

        int casts = world.Casts(hero.Id, 31110);
        output.WriteLine($"native handoff casts={casts} moves={world.Moves(hero.Id)} damage={enemyLife - enemy.CurrentHP} current={fight.CurrentFighter?.Id} awaiting={fight.TurnAwaitingConfirmation}");
        Assert.True(casts > 0, "AI already ON must wake from the real turn-confirmation path.");
        Assert.True(enemy.CurrentHP < enemyLife);
        Assert.Equal(0, world.Casts(master.Id));
        Assert.NotSame(hero, fight.CurrentFighter);
    }

    [Fact]
    public async Task Administrator_companion_uses_class_spells_without_staff_or_unearned_common_spells()
    {
        await using var world = await HeroesAiTestWorld.Open(2);
        world.AddAdministratorAccountFixture();
        Assert.Equal("ok", world.Groups.SetAiPlay(world.Pipe.Session, true));
        var (fight, hero, master, enemy) = await Ready(world, 31110, masterFirst: true, fullGrimoire: true);
        Assert.True(AdminSpells.Para(world.Account));
        Assert.Empty(LearnedSpells.Of(hero.Id));
        Assert.All(AdminSpells.Granted, staff => Assert.Contains(staff, hero.HechizosDeInvocado));
        var normal = SpellTable.KnownFor(hero.Breed, hero.Level, learned: [])
            .Select(s => s.SpellId).ToHashSet();
        var unearned = hero.HechizosDeInvocado.Where(s => !normal.Contains(s.Spell) &&
            !AdminSpells.Granted.Contains(s)).Select(s => s.Spell).ToArray();
        Assert.NotEmpty(unearned);
        int enemyLife = enemy.CurrentHP;

        await ObserveAutomaticHeroTurn(world, fight, master, hero);

        int staffCasts = AdminSpells.Granted.Sum(s => world.Casts(hero.Id, s.Spell));
        int normalCasts = normal.Sum(s => world.Casts(hero.Id, s));
        int unearnedCasts = unearned.Sum(s => world.Casts(hero.Id, s));
        output.WriteLine($"admin native handoff role={Jondo.Unity.Server.DatabaseManager.GetAccountRole(world.Account)} classCasts={normalCasts} staffCasts={staffCasts} unearnedCasts={unearnedCasts} moves={world.Moves(hero.Id)} damage={enemyLife - enemy.CurrentHP} doomCasts={world.Casts(hero.Id, AdminSpells.DoomDeMasas)}");
        Assert.Equal(0, staffCasts);
        Assert.Equal(0, unearnedCasts);
        Assert.True(normalCasts > 0, "The admin-owned hero still has to perform actual class actions.");
        Assert.InRange(enemy.CurrentHP, 1, enemyLife - 1);
        Assert.Equal(0, world.Casts(master.Id));
        Assert.All(AdminSpells.Granted, staff => Assert.Contains(staff, hero.HechizosDeInvocado));
    }

    [Theory]
    [InlineData(12, 12781)] // Pandawa: native Explosive Palm.
    [InlineData(2, 31110)]  // Current Osamodas: native Crow Cry, not an obsolete class spell.
    [InlineData(8, 13106)]  // Iop: Pressure.
    [InlineData(7, 25870)]  // Eniripsa: Vampiric Word.
    public async Task Four_real_hero_classes_cast_their_selected_native_spell_and_yield_a_bounded_turn(int breed, int spell)
    {
        await using var world = await HeroesAiTestWorld.Open(breed);
        var (fight, hero, master, enemy) = await Ready(world, spell);
        int enemyLife = enemy.CurrentHP;
        int masterLife = master.CurrentHP;

        await Run(world);

        await world.AwaitTurnEnd(hero.Id);
        int casts = world.Casts(hero.Id, spell);
        Assert.InRange(casts, 1, FightHandler.CompanionAiMaxActions);
        output.WriteLine($"openingCasts={world.OpeningCasts} breed={breed} spell={spell} casts={casts} moves={world.Moves(hero.Id)} damage={enemyLife - enemy.CurrentHP} remainingAP={hero.CurrentAP}");
        Assert.InRange(hero.CurrentAP, 0, hero.MaxAP);
        Assert.InRange(hero.CurrentMP, 0, Math.Max(0, hero.MaxMP +
            hero.Buffs.De(Fighter.CaracteristicaDePuntosDeMovimiento, fight.RoundNumber)));
        Assert.True(enemy.CurrentHP < enemyLife, $"Breed {breed} must perform an actual native attack.");
        Assert.Equal(masterLife, master.CurrentHP);
        Assert.Empty(master.LanzadosEsteTurno);
        Assert.NotSame(hero, fight.CurrentFighter);
        Assert.False(hero.IsBot);
        Assert.True(hero.IsPlayedAlly);
        Assert.Equal(world.OriginalMaster, hero.DrivenBy);
    }

    [Fact]
    public async Task Osamodas_full_native_grimoire_plays_a_bounded_twelve_AP_six_MP_turn()
    {
        await using var world = await HeroesAiTestWorld.Open(2);
        var (fight, hero, master, enemy) = await Ready(world, 31110, fullGrimoire: true);
        Assert.True(hero.HechizosDeInvocado.Count >= 22);
        hero.MaxMP = hero.CurrentMP = 6;
        int life = enemy.CurrentHP;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await Run(world);
        await world.AwaitTurnEnd(hero.Id);
        clock.Stop();
        int casts = world.Casts(hero.Id);
        Assert.InRange(casts, 1, FightHandler.CompanionAiMaxActions);
        Assert.InRange(hero.CurrentAP, 0, hero.MaxAP);
        Assert.InRange(hero.CurrentMP, 0, Math.Max(0, hero.MaxMP +
            hero.Buffs.De(Fighter.CaracteristicaDePuntosDeMovimiento, fight.RoundNumber)));
        Assert.NotSame(hero, fight.CurrentFighter);
        Assert.Empty(master.LanzadosEsteTurno);
        Assert.True(enemy.CurrentHP < life || fight.Azul.Any(f => f.Invocador == hero.Id && f.IsAlive));
        output.WriteLine($"openingCasts={world.OpeningCasts} Osa full grimoire spells={hero.HechizosDeInvocado.Count} casts={casts} moves={world.Moves(hero.Id)} damage={life - enemy.CurrentHP} summons={fight.Azul.Count(f => f.Invocador == hero.Id)} remainingAP={hero.CurrentAP} remainingMP={hero.CurrentMP} elapsedMs={clock.ElapsedMilliseconds}");
    }

    [Fact]
    public async Task Eniripsa_heals_a_wounded_ally_with_the_native_team_mask_and_never_overheals()
    {
        const int spell = 13187;
        await using var world = await HeroesAiTestWorld.Open(7);
        var (_, hero, master, enemy) = await Ready(world, spell);
        master.CurrentHP = 1000;
        int enemyLife = enemy.CurrentHP;
        await Run(world);

        await world.AwaitTurnEnd(hero.Id);
        Assert.True(world.Casts(hero.Id, spell) > 0);
        output.WriteLine($"Eniripsa native heals={world.Casts(hero.Id, spell)} restoredHP={master.CurrentHP - 1000}");
        Assert.Equal(master.MaxHP, master.CurrentHP);
        Assert.Equal(enemyLife, enemy.CurrentHP);
        Assert.InRange(hero.CurrentAP, 0, hero.MaxAP);
        Assert.Empty(master.LanzadosEsteTurno);
    }

    [Fact]
    public async Task Osamodas_summons_on_a_free_cell_and_its_controlled_descendants_inherit_only_hero_AI()
    {
        const int spell = 31115;
        await using var world = await HeroesAiTestWorld.Open(2);
        var (fight, hero, master, enemy) = await Ready(world, spell);
        Assert.NotNull(Summons.De(8070, 3));
        var occupied = fight.Azul.Concat(fight.Rojo).Where(f => f.IsAlive).Select(f => f.CellId).ToHashSet();
        await Run(world);

        await world.AwaitTurnEnd(hero.Id);
        var summon = Assert.Single(fight.Azul, f => f.Invocador == hero.Id && f.IsAlive);
        Assert.Equal(8070, summon.MonsterId);
        Assert.DoesNotContain(summon.CellId, occupied);
        Assert.True(FightHandler.CanAutomateCompanion(fight, summon, world.Pipe.Session, world.Groups));
        Assert.False(FightHandler.CanAutomateCompanion(fight, master, world.Pipe.Session, world.Groups));
        Assert.Equal(1, FightHandler.UsedSummonCapacity(fight, hero));
        Assert.Equal(1, FightHandler.SummonLimitFor(hero, fight.RoundNumber));
        Assert.False(FightHandler.FitsTheSummonLimit(fight, hero, 8070, 3));
        Assert.Same(summon, fight.CurrentFighter);
        int lifeBeforeSummon = enemy.CurrentHP;
        using (SessionContext.Push(world.Pipe.Session))
            await FightHandler.ConfirmAsync(world.Pipe.ToClient);
        fight.CancelTurnTimer();
        await FightHandler.RefreshCompanionAutomationAsync(world.Pipe.Session).WaitAsync(TimeSpan.FromSeconds(20));
        await world.AwaitTurnEnd(summon.Id);
        Assert.True(world.Casts(summon.Id) > 0, "The controlled Osamodas summon must execute its native spell.");
        Assert.True(enemy.CurrentHP < lifeBeforeSummon);
        Assert.InRange(summon.CurrentAP, 0, summon.MaxAP);
        Assert.InRange(summon.CurrentMP, 0, Math.Max(0, summon.MaxMP +
            summon.Buffs.De(Fighter.CaracteristicaDePuntosDeMovimiento, fight.RoundNumber)));
        output.WriteLine($"Osa summons={world.Casts(hero.Id, spell)} summonCasts={world.Casts(summon.Id)} summonMoves={world.Moves(summon.Id)} damage={lifeBeforeSummon - enemy.CurrentHP}");

        var companion = new Fighter { Id = -8_900_422, CompanionId = 1, CompanionOwnerId = hero.Id,
            IsPlayedAlly = true, DrivenBy = master.Id, MaxHP = 100, CurrentHP = 100 };
        fight.AddPlayer(companion);
        Assert.True(FightHandler.CanAutomateCompanion(fight, companion, world.Pipe.Session, world.Groups));
        companion.CompanionOwnerId = master.Id;
        Assert.False(FightHandler.CanAutomateCompanion(fight, companion, world.Pipe.Session, world.Groups));

        var child = new Fighter { Id = -8_900_421, Invocador = summon.Id, DrivenBy = master.Id,
            MaxHP = 100, CurrentHP = 100, MaxMP = 3 };
        fight.AddPlayer(child);
        Assert.True(FightHandler.CanAutomateCompanion(fight, child, world.Pipe.Session, world.Groups));
        child.Invocador = master.Id;
        Assert.False(FightHandler.CanAutomateCompanion(fight, child, world.Pipe.Session, world.Groups));
        child.Invocador = child.Id;
        Assert.False(FightHandler.CanAutomateCompanion(fight, child, world.Pipe.Session, world.Groups));

        Assert.Equal("ok", world.Groups.SetAiPlay(world.Pipe.Session, false));
        Assert.False(FightHandler.CanAutomateCompanion(fight, summon, world.Pipe.Session, world.Groups));
    }

    [Fact]
    public async Task Master_and_disconnected_heroes_remain_manual_even_when_the_account_is_enabled()
    {
        await using var world = await HeroesAiTestWorld.Open(2);
        var (fight, hero, master, enemy) = await Ready(world, 31110, masterFirst: true);
        int enemyLife = enemy.CurrentHP;
        await Run(world);
        Assert.Same(master, fight.CurrentFighter);
        Assert.Empty(master.LanzadosEsteTurno);
        Assert.Empty(hero.LanzadosEsteTurno);
        Assert.Equal(enemyLife, enemy.CurrentHP);
        Assert.False(FightHandler.CanAutomateCompanion(fight, master, world.Pipe.Session, world.Groups));
        Assert.True(FightHandler.CanAutomateCompanion(fight, hero, world.Pipe.Session, world.Groups));
        world.Groups.MasterLeft(world.Pipe.Session);
        Assert.False(FightHandler.CanAutomateCompanion(fight, hero, world.Pipe.Session, world.Groups));
    }

    [Fact]
    public async Task Duplicate_wakes_share_one_worker_and_OFF_while_waiting_does_not_pass_the_turn()
    {
        await using var world = await HeroesAiTestWorld.Open(2);
        var (fight, hero, _, enemy) = await Ready(world, 31110);
        int life = enemy.CurrentHP;
        await fight.Turno.WaitAsync();
        Task first;
        try
        {
            Assert.Equal("ok", world.Groups.SetAiPlay(world.Pipe.Session, true));
            first = FightHandler.RefreshCompanionAutomationAsync(world.Pipe.Session);
            var second = FightHandler.RefreshCompanionAutomationAsync(world.Pipe.Session);
            Assert.Same(first, second);
            Assert.Equal("ok", world.Groups.SetAiPlay(world.Pipe.Session, false));
        }
        finally { fight.Turno.Release(); }
        await first.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Same(hero, fight.CurrentFighter);
        Assert.Empty(hero.LanzadosEsteTurno);
        Assert.Equal(life, enemy.CurrentHP);
        Assert.False(world.Groups.ShouldPassTurn(hero.Id));
    }

    [Fact]
    public async Task An_ineligible_account_wake_cannot_overwrite_the_eligible_hero_controllers_wake()
    {
        await using var world = await HeroesAiTestWorld.Open(2);
        var (fight, hero, master, enemy) = await Ready(world, 31110);
        long foreignId = world.AddForeign();
        await using var other = await ClientPipe.OpenAsync(world.OwnerOf(foreignId), foreignId,
            HeroesAiTestWorld.Map, "QaAi-OtherController");
        var foreignFighter = new Fighter { Id = foreignId, Breed = 9, Level = 200,
            CurrentHP = 10000, MaxHP = 10000, CurrentAP = 12, MaxAP = 12, Initiative = 0 };
        fight.AddPlayer(foreignFighter);
        foreignFighter.CellId = MapManager.WalkableCells[HeroesAiTestWorld.RealMap]
            .First(c => MapGeometry.Distance(c, hero.CellId) > 5 &&
                fight.Azul.Concat(fight.Rojo).All(f => f == foreignFighter || f.CellId != c));
        other.Session.State.IsInFight = true;
        other.Session.State.FightId = fight.FightId;
        Assert.Same(hero, fight.CurrentFighter);

        // Warm the actual scheduler at OFF. Holding its gate below controls the interleaving,
        // not its policy or actions: both legitimate client wakes arrive before it can dequeue.
        await FightHandler.RefreshCompanionAutomationAsync(world.Pipe.Session);
        object table = typeof(FightHandler).GetField("_companionAi", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        object?[] found = [fight, null];
        Assert.True((bool)table.GetType().GetMethod("TryGetValue")!.Invoke(table, found)!);
        object runner = found[1]!;
        object gate = runner.GetType().GetField("Gate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(runner)!;
        int life = enemy.CurrentHP;
        Task worker;
        try
        {
            lock (gate)
            {
                Assert.Equal("ok", world.Groups.SetAiPlay(world.Pipe.Session, true));
                worker = FightHandler.RefreshCompanionAutomationAsync(world.Pipe.Session);
                var ineligibleWake = FightHandler.RefreshCompanionAutomationAsync(other.Session);
                Assert.Same(worker, ineligibleWake);
            }
            await worker.WaitAsync(TimeSpan.FromSeconds(20));
            await world.AwaitTurnEnd(hero.Id);
            Assert.True(world.Casts(hero.Id, 31110) > 0);
            Assert.True(enemy.CurrentHP < life);
            Assert.Equal(0, world.Casts(master.Id));
            Assert.Equal(0, world.Casts(foreignId));
            output.WriteLine($"queued controllers=2 workers=1 heroCasts={world.Casts(hero.Id, 31110)} foreignCasts={world.Casts(foreignId)}");
        }
        finally
        {
            other.Session.State.IsInFight = false;
            other.Session.State.FightId = 0;
        }
    }

    [Fact]
    public async Task OFF_after_a_committed_action_restores_manual_casting_without_autopass()
    {
        const int spell = 31110;
        await using var world = await HeroesAiTestWorld.Open(2);
        var (fight, hero, _, enemy) = await Ready(world, spell);
        Assert.Equal("ok", world.Groups.SetAiPlay(world.Pipe.Session, true));
        var worker = FightHandler.RefreshCompanionAutomationAsync(world.Pipe.Session);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (hero.LanzadosEsteTurno.GetValueOrDefault(spell) == 0)
            await Task.Delay(1, timeout.Token);
        Assert.Equal("ok", world.Groups.SetAiPlay(world.Pipe.Session, false));
        await worker.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Same(hero, fight.CurrentFighter);
        Assert.False(world.Groups.ShouldPassTurn(hero.Id));
        int before = hero.LanzadosEsteTurno.GetValueOrDefault(spell);
        int hp = enemy.CurrentHP;
        await FightHandler.RefreshCompanionAutomationAsync(world.Pipe.Session);
        Assert.Equal(before, hero.LanzadosEsteTurno.GetValueOrDefault(spell));
        using (SessionContext.Push(world.Pipe.Session))
            await FightHandler.CastAsync(world.Pipe.ToClient, fight, enemy.CellId, spell);
        Assert.Equal(before + 1, hero.LanzadosEsteTurno.GetValueOrDefault(spell));
        Assert.True(enemy.CurrentHP < hp);
        Assert.InRange(hero.CurrentAP, 0, hero.MaxAP);
    }

    [Fact]
    public async Task A_wake_for_a_turn_that_changed_before_the_lock_cannot_cast_in_the_next_turn()
    {
        await using var world = await HeroesAiTestWorld.Open(2);
        var (fight, hero, _, enemy) = await Ready(world, 31110);
        int life = enemy.CurrentHP;
        await fight.Turno.WaitAsync();
        Task worker;
        try
        {
            Assert.Equal("ok", world.Groups.SetAiPlay(world.Pipe.Session, true));
            worker = FightHandler.RefreshCompanionAutomationAsync(world.Pipe.Session);
            fight.NextTurn();
            Assert.True(fight.TurnAwaitingConfirmation);
        }
        finally { fight.Turno.Release(); }
        await worker.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(hero.LanzadosEsteTurno);
        Assert.Equal(life, enemy.CurrentHP);
    }
}
