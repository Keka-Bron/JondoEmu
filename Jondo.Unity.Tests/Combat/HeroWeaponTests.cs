using System.Collections.Generic;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// A hero played from its master's session (Heroes mod) hit with its bare fist whatever it held:
    /// the weapon was read only for the character in session. Its own hand is read now, out of the
    /// base; a monster's never is.
    /// </summary>
    [Collection("MapManager")]
    public class HeroWeaponTests
    {
        private const long Master = 9_970_511;
        private const long Hero = 9_970_512;
        private const int Sword = 44;

        private static (FightInstance Fight, Fighter Hero, Fighter Monster) Board()
        {
            var hero = new Fighter
            {
                Id = Hero, Name = "H", CellId = 300, Level = 200, MaxHP = 5000, CurrentHP = 5000,
                MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6, Strength = 100,
            };
            var monster = new Fighter
            {
                Id = -1, Name = "M", IsMonster = true, CellId = 301, Level = 50, MaxHP = 50000, CurrentHP = 40000,
                MaxAP = 6, CurrentAP = 6, MaxMP = 3, CurrentMP = 3, MonsterId = 494,
            };
            var fight = new FightInstance(4108, 990_004_512);
            fight.AddPlayer(hero); hero.CellId = 300;
            fight.AddMonster(monster); monster.CellId = 301;
            return (fight, hero, monster);
        }

        [Fact]
        public async Task A_hero_played_from_its_masters_session_hits_with_its_own_weapon()
        {
            var hand = FightHandler.ArmaEnLaMano;
            var held = FightHandler.ArmaDeLaBase;
            var asked = new List<long>();
            var session = GameSession.SinSocket();
            session.State.CharacterId = Master;
            try
            {
                FightHandler.ArmaEnLaMano = id => { asked.Add(id); return null; };
                FightHandler.ArmaDeLaBase = id => id == Hero ? Sword : 0;
                using (SessionContext.Push(session))
                {
                    var (fight, hero, monster) = Board();

                    await FightHandler.HurtAsync(null, fight, hero, 0, 0, monster, 301);

                    Assert.Contains(Hero, asked);
                    Assert.Equal(Sword, FightHandler.ArmaEquipada(hero));
                    Assert.Equal(0, FightHandler.ArmaEquipada(monster));
                }
            }
            finally
            {
                FightHandler.ArmaEnLaMano = hand;
                FightHandler.ArmaDeLaBase = held;
            }
        }

        [Fact]
        public async Task A_monster_hitting_bare_handed_is_never_looked_up()
        {
            var hand = FightHandler.ArmaEnLaMano;
            var asked = new List<long>();
            var session = GameSession.SinSocket();
            session.State.CharacterId = Master;
            try
            {
                FightHandler.ArmaEnLaMano = id => { asked.Add(id); return null; };
                using (SessionContext.Push(session))
                {
                    var (fight, hero, monster) = Board();

                    await FightHandler.HurtAsync(null, fight, monster, 0, 0, hero, 300);

                    Assert.DoesNotContain(monster.Id, asked);
                }
            }
            finally
            {
                FightHandler.ArmaEnLaMano = hand;
            }
        }
        /// <summary>
        /// The client checks the weapon cell's range with the item in its own weapon slot, the
        /// master's: on a hero's turn the hero's weapon goes there (the master's to the bag), and
        /// back on the master's turn. Each step sends only what changes.
        /// </summary>
        [Fact]
        public void A_heros_turn_shows_its_own_weapon_in_the_masters_client_and_gives_it_back()
        {
            const long Dagger = 1001, Bow = 2001, HeroB = Hero + 1;
            var bow = new Jondo.Unity.Server.Managers.Equipment.Item { Uid = Bow, Template = 2522, Position = 1 };
            var added = new List<long>();
            Jondo.Unity.Protocol.Game.ObjectItemInventory AsMessage(Jondo.Unity.Server.Managers.Equipment.Item item)
            {
                added.Add(item.Uid);
                return null!;
            }
            static string Show(IEnumerable<Jondo.Unity.Protocol.Game.GameEvent> messages)
                => string.Join(" ", System.Linq.Enumerable.Select(messages, m => m switch
                {
                    Jondo.Unity.Protocol.Game.ObjectMovementEvent move => $"move {move.ObjectUid}>{move.Position}",
                    Jondo.Unity.Protocol.Game.ObjectDeletedEvent gone => $"delete {gone.ObjectUid}",
                    Jondo.Unity.Protocol.Game.ObjectAddedEvent => "add",
                    _ => m.GetType().Name,
                }));

            // The hero with the bow: the master's dagger to the bag, the bow in slot 1.
            var (step, now) = FightHandler.HeroWeaponSwap(null, Dagger, Hero, bow, AsMessage);
            Assert.Equal("move 1001>63 add", Show(step));
            Assert.Equal(new List<long> { Bow }, added);
            Assert.Equal(new FightHandler.HeroWeaponShown(Hero, Bow, Dagger), now);

            // His turn again: nothing to send.
            (step, var again) = FightHandler.HeroWeaponSwap(now, Dagger, Hero, bow, AsMessage);
            Assert.Empty(step);
            Assert.Same(now, again);

            // Another hero, bare-handed: the bow goes, the dagger stays in the bag.
            (step, now) = FightHandler.HeroWeaponSwap(now, 0, HeroB, null, AsMessage);
            Assert.Equal("delete 2001", Show(step));
            Assert.Equal(new FightHandler.HeroWeaponShown(HeroB, 0, Dagger), now);

            // The master's turn: his dagger back in slot 1.
            (step, now) = FightHandler.HeroWeaponSwap(now, Dagger, 0, null, AsMessage);
            Assert.Equal("move 1001>1", Show(step));
            Assert.Null(now);

            // A bare-handed master: the bow is only added, then taken away.
            (step, now) = FightHandler.HeroWeaponSwap(null, 0, Hero, bow, AsMessage);
            Assert.Equal("add", Show(step));
            (step, now) = FightHandler.HeroWeaponSwap(now, 0, 0, null, AsMessage);
            Assert.Equal("delete 2001", Show(step));
            Assert.Null(now);

            // Nothing swapped and the master plays: nothing to send.
            (step, now) = FightHandler.HeroWeaponSwap(null, Dagger, 0, null, AsMessage);
            Assert.Empty(step);
            Assert.Null(now);
        }
    }
}
