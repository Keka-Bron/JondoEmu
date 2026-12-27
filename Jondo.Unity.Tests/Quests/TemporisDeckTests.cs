using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Xunit;
using Deck = Jondo.Unity.Server.Managers.OsatopiaDeck;

namespace Jondo.Unity.Tests.Quests;

public sealed class TemporisDeckTests
{
    private static Deck.Form Form(int i) => new(i, "form "+i, 200+i, 300+i,
        [new(1,1,1,[new(1,0,[3372])]),new(60,2,1,[new(2,0,[3372])]),new(150,3,1,[new(3,0,[3372])])]);
    private static Equipment.Item Bag(int i) => new() { Uid=500+i, Template=i, Position=Equipment.Bag, Quantity=1 };
    private static Fighter Pet(int id, int species, int hp=100) =>
        new() { Id=-species, Invocador=id, MonsterId=species, IsMonster=true, CurrentHP=hp, MaxHP=100 };

    [Theory]
    [InlineData(1,1)]
    [InlineData(59,1)]
    [InlineData(60,2)]
    [InlineData(149,2)]
    [InlineData(150,3)]
    [InlineData(200,3)]
    public void Bar_preserves_six_slots_and_uses_player_level(int level, int rank)
    {
        var team=Enumerable.Range(1,6).Select(Form).Reverse().ToArray();
        var bar=Deck.Layout(team, level);
        Assert.False(bar.WithWeapon);
        Assert.Equal(team.Select((form,index)=>(index,form.Spell)),bar.Bar);
        Assert.Equal(team.Select(form=>(form.Spell,rank)),bar.Spells);
    }

    [Fact]
    public void Seventh_missing_traded_and_duplicate_species_are_rejected()
    {
        var team=Enumerable.Range(1,7).Select(Form).ToArray();
        var bag=Enumerable.Range(1,7).Select(Bag).ToArray();
        Assert.Null(Deck.CheckTeam(team[..6],bag));
        Assert.NotNull(Deck.CheckTeam(team,bag));
        Assert.NotNull(Deck.CheckTeam([team[0],team[1] with { Monster=team[0].Monster }],bag));
        bag[0].Position=0;
        bag[1].Quantity=0;
        Assert.NotNull(Deck.CheckTeam(team[..6],bag));
        Assert.Equal(team[2..6],Deck.Owned(team[..6],bag));
        Assert.Null(Deck.CheckTeam([],bag));
    }

    [Fact]
    public void Two_live_allies_per_owner_and_replacement_after_death()
    {
        Fighter[] actors=[Pet(77,10),Pet(77,11),Pet(88,12),Pet(77,1000)];
        static bool Species(int n)=> n<100;
        Assert.False(Deck.HasRoom(actors,77,12,Species));
        Assert.True(Deck.HasRoom(actors,88,10,Species));
        actors[0].CurrentHP=0;
        Assert.True(Deck.HasRoom(actors,77,12,Species));
        Assert.False(Deck.HasRoom(actors,77,11,Species));
    }

    [Theory]
    [InlineData(false,2)]
    [InlineData(true,5)]
    public void Kroma_picks_one_grade_only(bool active, int grade)
    {
        Deck.RankInfo rank=new(60,2,4661,[new(2,-4811,[4511,3372]),new(5,4811,[4511,3372,4958])]);
        Assert.Equal(grade,rank.Pick(state=>state==4811 && active)!.Grade);
    }

    [Fact]
    public void Altered_inherits_elemental_damage_flee_and_tackle_without_copying_unrelated_stats()
    {
        var owner = new Fighter { Id = 77, EarthDamage = 8, FireDamage = 13, WaterDamage = 5, AirDamage = 17,
                                  NeutralDamage = 22, EarthResPct = 32, WaterResPct = 24 };
        owner.Otras[Tackle.EscapeCharacteristic] = 15;
        owner.Otras[Tackle.TackleCharacteristic] = 9;
        var pet = Pet(77, 7416);
        FightHandler.PreparePlayerAltered(pet, owner, new(5, 0, [4511, 3372, 4958]));
        Assert.Equal((8, 13, 5, 17), (pet.EarthDamage, pet.FireDamage, pet.WaterDamage, pet.AirDamage));
        Assert.Equal(0, pet.NeutralDamage);
        Assert.Equal((16, 12), (pet.EarthResPct, pet.WaterResPct));
        Assert.Equal(15, pet.Otra(Tackle.EscapeCharacteristic));
        Assert.Equal(9, pet.Otra(Tackle.TackleCharacteristic));
        pet.Otras[Tackle.EscapeCharacteristic] = 0;
        Assert.Equal(15, owner.Otra(Tackle.EscapeCharacteristic));
    }

    [Fact]
    public void Only_the_highest_Spiritite_applies_once_and_only_to_spells()
    {
        Assert.Equal(0, OsatopiaSeason.SpirititeTier([29, 399, 406]));
        Assert.Equal(401, OsatopiaSeason.SpirititeTier([401, 400, 29]));
        Assert.Equal(405, OsatopiaSeason.SpirititeTier([404, 405, 405]));
        var hero = new Fighter { Id = 77 };
        hero.Otras[DamagePercentages.Spells] = 15;
        var pet = Pet(77, 7416);
        FightHandler.PreparePlayerAltered(pet, hero, new(5, 0, [4511, 3372, 4958]), 10);
        Assert.Equal(10, pet.Otra(DamagePercentages.Spells));
        Assert.Equal(0, pet.Otra(DamagePercentages.Weapons));
        Assert.Equal(15, hero.Otra(DamagePercentages.Spells));
        var starter = Pet(77, 6987);
        FightHandler.PreparePlayerAltered(starter, hero, new(1, 0, [2987, 3372]));
        Assert.Equal(0, starter.Otra(DamagePercentages.Spells));
    }

    [Fact]
    public void Owner_drives_his_own_summon_with_its_own_points()
    {
        var hero=new Fighter { Id=77, Level=130, MaxHP=800, CurrentHP=610, MaxAP=7, CurrentAP=1, MaxMP=3, CurrentMP=1, Intelligence=75 };
        var monster=Pet(77,7416);
        monster.Autonomous=true;
        FightHandler.PreparePlayerAltered(monster,hero,new(5,0,[4511,3372,4958]));
        Assert.True(monster.ControlledBy(77));
        Assert.False(monster.ControlledBy(88));
        Assert.True(monster.JuegaTurno);
        Assert.False(monster.PlaysOnItsOwn);
        Assert.Equal(7,monster.CurrentAP);
        Assert.Equal(3,monster.CurrentMP);
        Assert.Equal(800,monster.MaxHP);
        Assert.Equal(75,monster.Intelligence);
        Assert.True(monster.Buffs.TieneEstado(4511));
        Assert.Equal(1,hero.CurrentAP);
    }
}
