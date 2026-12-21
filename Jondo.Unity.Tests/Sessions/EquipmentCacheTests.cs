using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Tests.Sessions
{
    /// <summary>
    /// The older worn-item cache and the shared equipment contribution rules.
    /// </summary>
    /// <remarks>
    /// Both combat and owner sheets now use EquipmentItems through Equipment.BonusesOf. The
    /// older cache is still maintained for legacy consumers, independently of that calculation.
    /// </remarks>
    public class EquipmentCacheTests
    {
        [Fact]
        public void Moving_an_item_updates_and_removes_its_cached_bonuses()
        {
            var session = GameSession.SinSocket();
            using (SessionContext.Push(session))
            {
                const long uid = 123456;
                Equipment.Add(session, uid, template: 1, quantity: 1, Equipment.Bag,
                    "[[111,3,0,0],[128,2,0,0]]");

                Assert.True(Equipment.Move(session, uid, 0));
                Equipment.RememberWorn(session, uid, 0, Equipment.ByUid(session, uid)!.Effects);

                var worn = session.State.GetEquippedItemsCopy();
                Assert.Equal(0, worn[uid].Slot);
                Assert.Equal(3, worn[uid].Stats[111]);
                Assert.Equal(2, worn[uid].Stats[128]);

                Assert.True(Equipment.Move(session, uid, Equipment.Bag));
                Equipment.RememberWorn(session, uid, Equipment.Bag, Equipment.ByUid(session, uid)!.Effects);

                Assert.DoesNotContain(uid, session.State.GetEquippedItemsCopy());
            }
        }

        [Fact]
        public void A_weapon_s_damage_is_no_characteristic_of_the_same_number()
        {
            // Effect 96 is a weapon's water damage and characteristic 96 the shield: the Hacha Jazo's
            // «46 a 60 de daños de agua» put its wearer behind 60 points of shield every fight.
            var session = GameSession.SinSocket();
            using (SessionContext.Push(session))
            {
                const long uid = 888_096;
                Equipment.Add(session, uid, template: 14289, quantity: 1, 1, "[[96,0,46,60],[125,350,0,0]]");
                Equipment.RememberWorn(session, uid, 1, Equipment.ByUid(session, uid)!.Effects);

                Assert.Equal(0, session.Combat.GetEquipBonus(EffectEngine.ShieldCharacteristic));
                Assert.Equal(350, session.Combat.GetEquipBonus(11));
            }
        }

        [Fact]
        public void The_fight_counts_the_sets_worn_as_the_sheet_does()
        {
            // Flidever's three sets, worn without their pieces' own effects: what is left is the sets'.
            // The fight knew only one set, written by hand, and fought with 8 AP and 4,400 life where
            // the sheet said 10 and 4,550.
            if (!ItemSets.TryGetItems(957, out _)) return;   // no set data
            var worn = new (long Uid, int Template, int Slot)[]
            {
                (957_000, 17997, 0), (957_001, 18018, 1), (957_004, 17998, 4),
                (458_002, 19977, 2), (458_003, 19976, 3), (458_006, 19978, 6),
            };
            var session = GameSession.SinSocket();
            using (SessionContext.Push(session))
            {
                foreach (var (uid, template, slot) in worn)
                {
                    Equipment.Add(session, uid, template, quantity: 1, slot, "[]");
                    session.State.AddInventoryItem(new Jondo.Unity.Server.PlayerItem { Uid = uid, ItemId = template, Quantity = 1, Position = slot });
                    Equipment.RememberWorn(session, uid, slot, Equipment.ByUid(session, uid)!.Effects);
                }

                var sheet = Equipment.Bonuses(session);
                Assert.NotEmpty(sheet);
                foreach (var (characteristic, value) in sheet)
                    Assert.Equal(value, session.Combat.GetEquipBonus(characteristic));
            }
        }

        [Fact]
        public void Moving_an_item_moves_it_in_the_session_s_older_list_too()
        {
            // An equip from the client went through Equipment and the base only, and the login's
            // list kept the hammer in the bag: the hit read the hand off it and went out as a punch.
            var session = GameSession.SinSocket();
            using (SessionContext.Push(session))
            {
                const long uid = 555_001;
                Equipment.Add(session, uid, template: 18018, quantity: 1, Equipment.Bag, "[[100,0,52,60]]");
                session.State.AddInventoryItem(new Jondo.Unity.Server.PlayerItem { Uid = uid, ItemId = 18018, Quantity = 1, Position = Equipment.Bag });

                Assert.True(Equipment.Move(session, uid, 1));

                Assert.Equal(1, session.State.GetInventoryItem(uid)!.Position);
                Assert.Equal(18018, Equipment.InSlot(session, 1)!.Template);
            }
        }

        [Fact]
        public void A_weapon_counts_as_held_only_in_the_weapon_slot()
        {
            // «Vaincre seul et à mains nues»: a weapon in the bag leaves the hands bare.
            var session = GameSession.SinSocket();
            using (SessionContext.Push(session))
            {
                const long uid = 654322;
                Equipment.Add(session, uid, template: 1, quantity: 1, 35, "[]");
                Assert.False(Equipment.HoldsWeapon(session));
                Equipment.Add(session, uid + 1, template: 2, quantity: 1, Equipment.WeaponSlot, "[]");
                Assert.True(Equipment.HoldsWeapon(session));
            }
        }

        [Fact]
        public void A_slot_in_the_bag_is_not_worn_however_low_its_number()
        {
            // The rule the three writers of this cache used to disagree on. Two of them called
            // anything from 0 to 62 "worn", so an item parked in slot 35 counted towards combat
            // stats at login and stopped counting the moment it was moved — the same item, two
            // answers, depending on nothing the player did.
            var session = GameSession.SinSocket();
            using (SessionContext.Push(session))
            {
                const long uid = 654321;
                Equipment.Add(session, uid, template: 1, quantity: 1, 35, "[[111,9,0,0]]");
                Equipment.RememberWorn(session, uid, 35, Equipment.ByUid(session, uid)!.Effects);

                Assert.DoesNotContain(uid, session.State.GetEquippedItemsCopy());
                Assert.False(Equipment.IsWorn(35));
            }
        }

        [Fact]
        public void An_item_nothing_is_known_about_leaves_a_worn_slot_alone()
        {
            // Being told "this uid is now in slot 0" without knowing what it is must not blank the
            // entry: Equipment.LoadFrom swallows its own exception, so an inventory that failed to
            // read leaves Items empty while the cache is already full from character selection.
            // Writing an empty entry there would strip the stats of gear still being worn.
            var session = GameSession.SinSocket();
            using (SessionContext.Push(session))
            {
                const long uid = 777;
                Equipment.Add(session, uid, template: 1, quantity: 1, 0, "[[111,4,0,0]]");
                Equipment.RememberWorn(session, uid, 0, Equipment.ByUid(session, uid)!.Effects);
                Assert.Equal(4, session.State.GetEquippedItemsCopy()[uid].Stats[111]);

                Equipment.RememberWorn(session, uid, 0, (System.Collections.Generic.IEnumerable<Equipment.ItemEffect>?)null);
                Assert.Equal(4, session.State.GetEquippedItemsCopy()[uid].Stats[111]);

                // But an unknown item leaving a worn slot is still forgotten, which is the case
                // that would otherwise let somebody fight in stats they had taken off.
                Equipment.RememberWorn(session, uid, Equipment.Bag, (System.Collections.Generic.IEnumerable<Equipment.ItemEffect>?)null);
                Assert.DoesNotContain(uid, session.State.GetEquippedItemsCopy());
            }
        }
    }
}
