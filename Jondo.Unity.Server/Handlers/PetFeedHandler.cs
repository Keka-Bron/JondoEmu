using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// Feeding a pet from the client's «Alimentar» window (FeedUI): the resources given are spent,
    /// the pet gains their experience, and its level and characteristics grow (Pets).
    /// </summary>
    /// <remarks>
    /// THE WIRE, read off the client (FeedUI.OnConfirmFeed, efm.xgk): itw { f1 the pet's uid,
    /// f2 each food { f2 its uid, f3 how many } }. No capture has it; the answer is the pet sent
    /// again (iuj, as a legendary pet's food answers), each food's stack as it is left (ivj or ium),
    /// and, for a worn pet that grew, the sheet (kub).
    /// What is refused is let go, as the client refuses it first: a legendary pet («errorOnlyInfuse»),
    /// one at level 100 («errorMaximumExperienceReached»), what is no food («errorResourceIsNotFood»)
    /// and more than fifty foods («errorMaximumResourcesCountReached»), which are the lines of the
    /// window and not the units: one line may be a whole stack.
    /// </remarks>
    public static class PetFeedHandler
    {
        public static async Task FeedAsync(GameSession session, Jondo.Unity.Protocol.Game.ObjectFeedRequest request)
        {
            using var context = SessionContext.Push(session);
            var (petUid, meals) = request;
            string who = SessionContext.State.CharacterName;

            var pet = Equipment.ByUid(session, petUid);
            if (pet == null || !Pets.IsPet(pet.Template))
            {
                Console.WriteLine($"[Pets] {who} feeds {petUid}, which is no pet of his.");
                return;
            }
            if (LegendaryPets.IsLegendary(pet) || Pets.LevelOf(pet.Effects) >= Pets.TopLevel)
            {
                Console.WriteLine($"[Pets] {who}'s pet {petUid} eats no more: legendary or at level {Pets.TopLevel}.");
                return;
            }

            // The foods: his, in the bag, other than the pet, food at all, fifty of them at most, as many units of each as he likes.
            var foods = new List<(Equipment.Item Item, int Quantity)>();
            double gained = 0;
            foreach (var (uid, quantity) in meals.Where(m => m.ObjectUid != 0 && m.Quantity > 0)
                .GroupBy(m => m.ObjectUid).Select(g => (g.Key, g.Sum(m => m.Quantity))))
            {
                var food = Equipment.ByUid(session, uid);
                if (food == null || uid == petUid || food.Position != EquipmentHandler.Bag || quantity > food.Quantity)
                {
                    Console.WriteLine($"[Pets] {who} feeds {quantity} of {uid}, which he has not.");
                    return;
                }
                double worth = LegendaryPets.FoodOf(food.Template) == null ? Pets.ExperienceOfFood(food.Template, quantity) : 0;
                if (worth <= 0)
                {
                    Console.WriteLine($"[Pets] {who} offers item {food.Template}, which is no food.");
                    return;
                }
                foods.Add((food, quantity));
                gained += worth;
            }
            if (foods.Count == 0) return;
            if (foods.Count > Pets.MostFoodsPerFeeding)
            {
                Console.WriteLine($"[Pets] {who} offers more than {Pets.MostFoodsPerFeeding} foods at once.");
                return;
            }

            // Today's Almanax may make it more (its type 30).
            long experience = Almanax.WithBonus(Almanax.BonusType.PetExperience, (long)Math.Floor(gained));

            long characterId = SessionContext.State.CharacterId;
            foreach (var (food, quantity) in foods)
            {
                int left = food.Quantity - quantity;
                if (!DatabaseManager.DestroyCharacterItem(characterId, food.Uid, quantity)) return;
                Equipment.Remove(session, food.Uid, quantity);
                await session.SendAsync(InventoryMessages.StackRemaining(food.Uid, left));
            }

            var fed = Pets.Fed(pet.Template, pet.Effects, experience, out int before, out int after);
            if (!DatabaseManager.UpdateCharacterItem(characterId, pet.Uid, pet.Quantity, Forgemagic.Serialize(fed))) return;
            pet.Effects.Clear();
            pet.Effects.AddRange(fed);
            bool worn = Equipment.IsWorn(pet.Position);
            if (worn) Equipment.RememberWorn(session, pet.Uid, pet.Position, pet.Effects);

            await session.SendAsync(new Jondo.Unity.Protocol.Game.ObjectModifiedEvent(InventoryMessages.FromCatalogue.InventoryItem(pet)));
            if (worn && after != before)
                await CharacteristicsMessages.Live.SendAsync(SessionContext.Current);
            await InventoryMessages.WeighAsync(session);

            Console.WriteLine($"[Pets] {who}'s pet {pet.Template} eats {foods.Sum(f => f.Quantity)} food(s): " +
                              $"+{experience} experience, level {before}" + (after != before ? $" -> {after}." : "."));
        }
    }
}
