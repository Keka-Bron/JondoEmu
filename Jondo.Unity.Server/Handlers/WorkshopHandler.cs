using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// A workshop: the craft station of every craft job, the magus table of smithmagic, and the
    /// grinder that breaks items into runes.
    /// </summary>
    /// <remarks>
    /// ─── The cycle, measured ────────────────────────────────────────────────────────────────
    ///
    /// Open (every workshop capture, the oven, the mill, the alembic, the five magus tables):
    ///
    ///   C iwo { skill instance, element }
    ///   S iwn { f1: 1, element, skill, who }   ivx (with the kamas)   hlm {}   kgq { skill }
    ///   C itr { f3: 2 }                        S ivx   hlm {}
    ///
    /// Craft (the tutorial's ring, the grinder's rune fusion):
    ///
    ///   C kew { f2: result }          S kfb, one per stack the recipe needs
    ///   C kcr { f1: ±n, f2: uid }     S kfb when it enters, kex when it changes, kfs when it leaves
    ///   C kdx { f1: count }           S kgl { f1: count }
    ///   C kep { f1: true, f2: step }  S ium or ivj and kfs for each stack, itf or itu for the
    ///                                   result, kdr { f2 { f4: item }, f3: 2 }, isz on a new level,
    ///                                   irq, iun, and kgl { f1: 1 } after a craft of several
    ///
    /// Runes (two smithmagic sessions, 114 runes), two ways:
    ///
    ///   C kcr { f1: 1, f2: item }       S kfb: the item goes on the table
    ///   C kcj { f1: rune, f3: 1, f6 }   S kfb (the rune), irq when it entered, ivj or ium, kfs,
    ///                                     kdr { f2 { pool change, pool, item }, f3 }, kex, iun, kdb
    ///   C kcr { f1: 1, f2: rune }       S kfb: the rune in its slot
    ///   C kep { f1: true, f2: step }    S irq, ivj, kfs, kdr, kex, iun: the same, without kfb and kdb
    ///
    /// A signature rune laid on the table with kcr goes with the next rune: spent either way, the
    /// item signed only when that rune enters.
    ///
    /// Break (the grinder, skill 181):
    ///
    ///   C iwo                           S iwn, kbv {}
    ///   C kcr { f1: ±n, f2: uid }       S kfb (no float), kfs
    ///   C kbj { f2: true, f3: step }    S kgt { f3: 1, f4: me }, ium per item, ivj or iua per
    ///                                     rune, iun, kfp { per item: its runes, its coefficient }
    ///   C kla                           S khd { f3: 11 }
    ///
    /// Close: C kla   S khd { f3: 11 }, ivx, hlm {}.
    ///
    /// A magus table can also be a commission's (see <see cref="CommissionHandler"/>): then the
    /// item on it is the customer's, a rune or a signature may be theirs too, and every message
    /// the magus gets goes to the customer as well, marked as the other one's doing.
    /// </remarks>
    public static class WorkshopHandler
    {
        /// <summary>What one character has open.</summary>
        public sealed class Bench
        {
            /// <summary>
            /// What has been made at this bench since it was opened, by item: «Fabricar #2 #1 y
            /// cerrar la interfaz» (quest objective type 17) is done when it closes.
            /// </summary>
            public Dictionary<int, int> Made { get; } = new();

            public int ElementId { get; init; }
            public int SkillId { get; init; }

            /// <summary>A magus table: one item on it, and runes instead of recipes.</summary>
            public bool Magus { get; init; }

            /// <summary>The grinder breaking items.</summary>
            public bool Breaker { get; init; }

            /// <summary>A gift-wrapping table: a paper and one thing instead of a recipe (GiftWrapping).</summary>
            public bool Wraps { get; init; }

            /// <summary>An artisans' book: the directory is open.</summary>
            public bool Book { get; init; }

            /// <summary>A commission's table: the item on it is the customer's.</summary>
            public Commission? Commission { get; init; }

            /// <summary>A recycling window: the neutral prism's, or a tax collector's collection.</summary>
            public RecycleHandler.Session? Recycle { get; init; }

            /// <summary>The elements chosen in the draconic rune's window, for the rune on the table.</summary>
            public Forgemagic.DraconicChoice? Draconic { get; set; }

            /// <summary>
            /// The storages switched on in the window beside the bag (<see cref="WorkshopStock"/>): none
            /// at the grinder, the book or on a commission's table.
            /// </summary>
            public IReadOnlyList<Game.ObjectStorage> Sources { get; set; } = [];

            /// <summary>What lies on a craft bench or the grinder: which stack and how many of it.</summary>
            public List<(long Uid, int Quantity)> Slots { get; } = new List<(long, int)>();

            /// <summary>How many times the recipe is to be crafted.</summary>
            public int Count { get; set; } = 1;

            /// <summary>The item on the magus table; zero when there is none.</summary>
            public long Item { get; set; }

            /// <summary>The rune laid on the magus table, and whether it is the customer's.</summary>
            public (long Uid, bool Customers)? RuneSlot { get; set; }

            /// <summary>The signature rune laid on the magus table, and whether it is the customer's.</summary>
            public (long Uid, bool Customers)? SignatureSlot { get; set; }
        }

        /// <summary>The "Base" job: the grinder's fusions and the odd quest recipe. It has no level.</summary>
        public const int BaseJob = 1;

        /// <summary>"Ninguna forjamagia futura": an item that carries it takes no rune.</summary>
        public const int NoMoreSmithmagic = Forgemagic.NoMoreSmithmagic;

        /// <summary>No more crafts at once than this, whatever the client asks.</summary>
        public const int MaxCount = 10000;

        [ThreadStatic] private static Random? _random;
        private static Random Dice => _random ??= new Random();

        public static bool IsOpen => SessionContext.State.Workshop != null;

        private static Task SendAsync(GameSession? recipient, Game.GameEvent message)
            => recipient?.SendAsync(message) ?? Task.CompletedTask;

        // ─── Open and close ─────────────────────────────────────────────────────────────────

        public static async Task OpenAsync(GameSession session, int elementId, int skillId)
        {
            using var context = SessionContext.Push(session);
            if (SessionContext.State.Commission != null)
            {
                Console.WriteLine($"[Workshop] {SessionContext.State.CharacterId} is in a commission; element {elementId} not opened.");
                return;
            }

            if (skillId == Workshops.BookSkill)
            {
                await ArtisanHandler.OpenBookAsync(session, elementId, skillId);
                return;
            }

            if (skillId == Breaking.Skill)
            {
                SessionContext.State.Workshop = new Bench { ElementId = elementId, SkillId = skillId, Breaker = true };
                await session.SendAsync(InteractiveUseMessages.Started(session, elementId, skillId));
                await session.SendAsync(new Game.ExchangeDecraftStartedEvent());
                Console.WriteLine($"[Workshop] Element {elementId} opened to break items.");
                return;
            }

            if (!SkillManager.TryGet(skillId, out var skill))
            {
                Console.WriteLine($"[Workshop] Unknown skill {skillId} on element {elementId}.");
                return;
            }
            // Wrapping a present has no recipe: what it makes is the paper's to say.
            bool wraps = skillId == GiftWrapping.Skill;
            if (!skill.IsForgemagus && !wraps && RecipeManager.ForSkill(skillId).Count == 0)
            {
                Console.WriteLine($"[Workshop] Skill {skillId} has no recipe; element {elementId} not opened.");
                return;
            }

            // A conversation still up is over first. Natacha Manka's «Ahora, utiliza mi material» has
            // no reply, and her workshop is clicked with the bubble still open: the client then shut
            // the bubble for the bench with a kla, and the kla shut the bench it was not meant for.
            if (NpcHandler.IsDialogueOpen) await NpcHandler.CloseAsync(session);

            SessionContext.State.Workshop = new Bench { ElementId = elementId, SkillId = skillId, Magus = skill.IsForgemagus, Wraps = wraps };

            await session.SendAsync(InteractiveUseMessages.Started(session, elementId, skillId));
            await InventoryAsync(session);
            await session.SendAsync(new Game.ExchangeCraftStartedEvent(skillId));

            Console.WriteLine($"[Workshop] Element {elementId} opened with skill {skillId} " +
                              (skill.IsForgemagus ? "(magus table)." : wraps ? "(gift wrapping)." : $"({RecipeManager.ForSkill(skillId).Count} recipes)."));
        }

        public static async Task CloseAsync(GameSession session)
        {
            using var context = SessionContext.Push(session);
            var bench = SessionContext.State.Workshop;
            SessionContext.State.Workshop = null;
            SessionContext.State.DirectoryJob = 0;
            await session.SendAsync(new Game.ExchangeLeaveEvent(false, Game.DialogType.DialogExchange));
            if (bench?.Recycle != null) await RecycleHandler.ClosingAsync(
                session.Stream ?? throw new InvalidOperationException("Recycling requires a connected session."), bench);
            if (bench?.Breaker == true || bench?.Book == true || bench?.Recycle != null) return;   // the grinder's close, the book's and the recycling's is the khd alone
            await InventoryAsync(session);

            // «Fabricar #2 #1 y cerrar la interfaz»: the tutorial's ring (9662, 19254), validated
            // in the capture once the bench is closed.
            if (bench != null && bench.Made.Count > 0)
                await Managers.Quests.OnCraftedAsync(session, bench.Made);
        }

        /// <summary>Nothing open survives a map change; a commission or a trade ends for both.</summary>
        public static void Forget()
        {
            var session = SessionContext.Current;
            RecycleHandler.Abandon(session);
            session.State.Workshop = null;
            session.State.Barter = null;
            if (session.State.Commission != null) _ = CommissionHandler.AbandonAsync(session);
            if (session.State.Trade != null) _ = TradeHandler.AbandonAsync(session);
        }

        /// <summary>itr: the client wants its inventory again. ivx and hlm (empty for whoever has no boxes), twelve of twelve.</summary>
        public static async Task InventoryAsync(GameSession session)
        {
            await InventoryMessages.FromCatalogue.SendAsync(session);
            await InventoryBoxHandler.RefreshAsync(session);
        }

        /// <summary>
        /// itr: the inventory again, with the bank's and the haven bag's items in it as the window has
        /// them switched on. What lay on the bench out of a storage now off goes off it.
        /// </summary>
        public static async Task SourcesAsync(GameSession session, Game.InventorySourceSelectionRequest request)
        {
            using var context = SessionContext.Push(session);
            var bench = session.State.Workshop;
            if (bench == null || request.Context != Game.InventorySourceContext.Craft
                || bench.Breaker || bench.Book || bench.Recycle != null || bench.Commission != null)
            {
                await InventoryAsync(session);
                return;
            }
            bench.Sources = WorkshopStock.Allowed(session, request.AdditionalSources);
            foreach (var slot in bench.Slots.Where(s => Laid(session, bench, s.Uid) == null).ToList())
            {
                bench.Slots.Remove(slot);
                await session.SendAsync(WorkshopMessages.Removed(slot.Uid));
            }
            await StockAsync(session, bench);
        }

        /// <summary>The inventory as the window shows it: the bag, and the storages that are on.</summary>
        private static async Task StockAsync(GameSession session, Bench bench)
        {
            if (bench.Sources.Count == 0)
            {
                await InventoryAsync(session);
                return;
            }
            await session.SendAsync(WorkshopStock.Snapshot(session, bench.Sources));
            await InventoryBoxHandler.RefreshAsync(session);
        }

        /// <summary>The stack that goes by a uid at this bench: the bag's, or the whole entry with the storages on.</summary>
        private static Equipment.Item? Laid(GameSession session, Bench bench, long uid)
            => bench.Sources.Count == 0 ? Equipment.ByUid(session, uid)
             : WorkshopStock.Of(session, bench.Sources).Select(e => e.Whole).FirstOrDefault(i => i.Uid == uid)
               ?? Equipment.ByUid(session, uid);

        /// <summary>The stacks of a template this bench may use, the bag's first.</summary>
        private static IEnumerable<Equipment.Item> StacksOf(GameSession session, Bench bench, int gid)
            => bench.Sources.Count == 0 ? BagStacksOf(session, gid)
             : WorkshopStock.Of(session, bench.Sources).Select(e => e.Whole).Where(i => i.Template == gid);

        private static int StockCount(GameSession session, Bench bench, int gid)
            => (int)Math.Min(int.MaxValue, StacksOf(session, bench, gid).Sum(i => (long)i.Quantity));

        /// <summary>One unit of the item a uid goes by, in the bag: brought from a storage when only they hold it.</summary>
        private static async Task<Equipment.Item?> InHandAsync(GameSession session, Bench bench, long uid)
        {
            if (Equipment.ByUid(session, uid) is { } own || bench.Sources.Count == 0) return Equipment.ByUid(session, uid);
            var (moved, stack) = await WorkshopStock.BringAsync(session, bench.Sources, i => i.Uid == uid, 1);
            if (moved > 0) await StockAsync(session, bench);
            return stack;
        }

        // ─── The craft bench ────────────────────────────────────────────────────────────────

        /// <summary>kew: a recipe picked in the list fills the bench with the stacks it needs.</summary>
        public static async Task SelectRecipeAsync(GameSession session, int result)
        {
            using var actor = SessionContext.Push(session);
            var bench = session.State.Workshop;
            if (bench == null || bench.Magus || bench.Breaker) return;

            if (!CraftHandler.TryResolveRecipe(bench.SkillId, result, out var recipe, out string error))
            {
                Console.WriteLine($"[Workshop] Recipe {result} refused: {error}");
                return;
            }

            await EmptyBenchAsync(session, bench);
            foreach (var ingredient in recipe.Ingredients)
            {
                int left = ingredient.Quantity;
                foreach (var stack in StacksOf(session, bench, ingredient.ItemId))
                {
                    if (left <= 0) break;
                    int take = Math.Min(left, stack.Quantity);
                    bench.Slots.Add((stack.Uid, take));
                    left -= take;
                    await session.SendAsync(WorkshopMessages.Added(WorkshopMessages.Stack(stack, take), solo: true));
                }
            }
            Console.WriteLine($"[Workshop] Recipe {result}: {bench.Slots.Count} stack(s) on the bench.");
        }

        /// <summary>
        /// kcr inside a workshop: a stack onto the bench or the grinder, off it, or onto the magus
        /// table -- the item, a rune in its slot, the signature in its own.
        /// </summary>
        /// <returns>False when no workshop is open, so the chest gets it.</returns>
        public static async Task<bool> MoveAsync(GameSession session, int delta, long uid)
        {
            using var actor = SessionContext.Push(session);
            var bench = session.State.Workshop;
            if (bench == null) return false;
            if (uid == 0 || delta == 0) return true;

            if (bench.Recycle != null)
            {
                await RecycleHandler.MoveAsync(session.Stream!, bench, delta, uid);
                return true;
            }

            if (bench.Magus)
            {
                var onto = delta > 0 ? await InHandAsync(session, bench, uid) : Equipment.ByUid(session, uid);
                await MoveOnTableAsync(session, bench, onto, onto?.Uid ?? uid, delta);
                return true;
            }
            var item = Laid(session, bench, uid);

            // The grinder only takes what gives runes; a craft bench takes anything.
            if (bench.Breaker && delta > 0 && (item == null || !Breaking.Breakable(item.Effects))) return true;

            int index = bench.Slots.FindIndex(s => s.Uid == uid);
            int had = index >= 0 ? bench.Slots[index].Quantity : 0;
            int now = item == null || item.Position != Equipment.Bag ? 0 : (int)Math.Clamp((long)had + delta, 0, item.Quantity);
            if (now == had) return true;

            bool solo = !bench.Breaker;
            if (now == 0)
            {
                bench.Slots.RemoveAt(index);
                await session.SendAsync(WorkshopMessages.Removed(uid));
            }
            else if (index < 0)
            {
                bench.Slots.Add((uid, now));
                await session.SendAsync(WorkshopMessages.Added(WorkshopMessages.Stack(item!, now), solo));
            }
            else
            {
                bench.Slots[index] = (uid, now);
                await session.SendAsync(new Game.ExchangeObjectsModifiedEvent([WorkshopMessages.Stack(item!, now)], false));
            }
            return true;
        }

        /// <summary>kdx: how many times to craft.</summary>
        public static async Task CountAsync(GameSession session, int count)
        {
            var bench = session.State.Workshop;
            if (bench == null || bench.Magus || bench.Breaker) return;

            bench.Count = Math.Clamp(count, 1, MaxCount);
            await session.SendAsync(new Game.ExchangeCraftCountModifiedEvent(bench.Count));
        }

        /// <summary>kep in a workshop: the craft button, or the magus' "apply the rune in the slot".</summary>
        /// <returns>False when no workshop is open, so a trade gets it.</returns>
        public static async Task<bool> CraftAsync(GameSession session, bool ready)
        {
            using var context = SessionContext.Push(session);
            var stream = session.Stream;
            var bench = SessionContext.State.Workshop;
            if (bench == null) return false;
            if (bench.Breaker || !ready) return true;

            if (bench.Recycle != null)
            {
                await RecycleHandler.RecycleAsync(stream, bench);
                return true;
            }

            if (bench.Magus)
            {
                await ApplySlottedRuneAsync(session, bench);
                return true;
            }

            if (bench.Wraps)
            {
                await WrapAsync(session, bench);
                return true;
            }

            // What is on the bench, by template, the signature rune apart: it signs, it is no ingredient.
            var ingredients = new Dictionary<int, int>();
            bool signs = false;
            foreach (var (uid, quantity) in bench.Slots)
            {
                var item = Laid(session, bench, uid);
                if (item == null || item.Position != Equipment.Bag) continue;
                if (item.Template == Forgemagic.SignatureRune) { signs = true; continue; }
                ingredients[item.Template] = ingredients.TryGetValue(item.Template, out int had) ? had + quantity : quantity;
            }

            var recipe = CraftHandler.Match(bench.SkillId, ingredients);
            int jobLevel = recipe == null ? 0 : SessionContext.State.JobLevel(recipe.JobId);
            var template = recipe == null ? null : Forgemagic.TemplateOf(recipe.ResultId);
            int count = bench.Count;
            if (recipe != null)
            {
                foreach (var i in recipe.Ingredients) count = Math.Min(count, StockCount(session, bench, i.ItemId) / i.Quantity);
            }

            string? refusal = recipe == null ? "the ingredients make no recipe of this workshop"
                            : recipe.JobId != BaseJob && jobLevel < recipe.ResultLevel && !SessionContext.State.ForgeGod
                                ? $"job {recipe.JobId} is level {jobLevel}, the recipe asks {recipe.ResultLevel}"
                            : template == null ? $"no template for {recipe.ResultId}"
                            : count <= 0 ? "the bag does not hold one craft's worth"
                            : !CraftAllowed(recipe.ResultId, out string asks) ? $"{recipe.ResultId} asks «{asks}» to be crafted"
                            : null;
            if (refusal != null)
            {
                await session.SendAsync(WorkshopMessages.Impossible());
                Console.WriteLine($"[Workshop] Craft refused: {refusal}.");
                return true;
            }

            // Out of the bag: the stacks on the bench first, then any other of the same template.
            // Today's Almanax may spare some: «ahorran un 15% de ingredientes» (type 10, by job).
            var atWork = Managers.Almanax.Where.AtWork(recipe!.JobId, bench.SkillId);
            int spared = Managers.Almanax.BonusPercent(Managers.Almanax.BonusType.IngredientsSaved, atWork);
            var owed = recipe.Ingredients.GroupBy(i => i.ItemId).ToDictionary(g => g.Key, g =>
            {
                int units = g.Sum(i => i.Quantity) * count;
                return units - Managers.Almanax.ChancesMet(units, spared, Dice);
            });
            int signatures = signs ? Math.Min(count, StockCount(session, bench, Forgemagic.SignatureRune)) : 0;
            if (signatures > 0) owed[Forgemagic.SignatureRune] = signatures;
            if (!await FromTheStoragesAsync(session, bench, owed))
            {
                await session.SendAsync(WorkshopMessages.Impossible());
                await SendPodsAsync(session);
                Console.WriteLine($"[Workshop] Craft of {recipe.ResultId} refused: the storages no longer hold what it takes.");
                return true;
            }
            foreach (var (uid, _) in bench.Slots.ToList())
            {
                // Off the bench first: once a stack is used up the client has dropped it, and a bench
                // removal after that made it mask an item it no longer had («not existing item»).
                await session.SendAsync(WorkshopMessages.Removed(uid));
                var item = Equipment.ByUid(session, uid);
                if (item != null && owed.TryGetValue(item.Template, out int left) && left > 0)
                {
                    int take = Math.Min(left, item.Quantity);
                    if (await ConsumeAsync(session, item, take)) owed[item.Template] = left - take;
                }
            }
            bench.Slots.Clear();
            foreach (var gid in owed.Keys.ToList())
            {
                foreach (var stack in BagStacksOf(session, gid).ToList())
                {
                    if (owed[gid] <= 0) break;
                    int take = Math.Min(owed[gid], stack.Quantity);
                    if (await ConsumeAsync(session, stack, take)) owed[gid] -= take;
                }
            }

            // Nothing is made of what was not spent: a stack the bag shows and the base no longer
            // has was «consumed» in silence, and the craft came out of it all the same.
            if (owed.Values.Any(unspent => unspent > 0))
            {
                await session.SendAsync(WorkshopMessages.Impossible());
                if (bench.Sources.Count > 0) await StockAsync(session, bench);
                await SendPodsAsync(session);
                Console.WriteLine($"[Workshop] Craft of {recipe.ResultId} stopped: some ingredients could not be spent.");
                return true;
            }

            // Into the bag, with the second ones today's Almanax may give: «un 25% de posibilidades de
            // crear un segundo objeto» (type 19, by job or by skill).
            int seconds = signatures == 0
                ? Managers.Almanax.ChancesMet(count, Managers.Almanax.BonusPercent(Managers.Almanax.BonusType.SecondItem, atWork), Dice)
                : 0;
            var (reportEffects, reportUid) = await ProduceAsync(session, recipe.ResultId, template!, count + seconds, signatures);
            await session.SendAsync(WorkshopMessages.Crafted(recipe.ResultId, reportEffects, count + seconds, reportUid));

            long experience = 0;
            if (recipe.JobId != BaseJob)
            {
                int craftXpRatio = JobExperience.CraftCoefficient(template!.CraftXpRatio, recipe.ResultTypeId);
                long currentJobXp = SessionContext.State.JobExperienceOf(recipe.JobId);

                // When batch crafting, gain XP one item at a time to take into account mid-crafting level up
                experience = JobExperience.CraftBatch(currentJobXp, recipe.ResultLevel, craftXpRatio, count, xp => WithJobBonus(recipe.JobId, xp, session.CharacterId));
                await GiveJobExperienceAsync(session, recipe.JobId, experience, bonus: false);
            }

            // The bag's messages count the bag alone: with the storages on, the whole is told again.
            if (bench.Sources.Count > 0) await StockAsync(session, bench);
            await SendPodsAsync(session);

            // "Fabricar 1 objeto": the tutorial earns it right here, after the ring.
            await Managers.Achievements.AfterCraftAsync(session, reportUid == 0 ? 0 : recipe.ResultId, count);

            // And what a quest asks to have made, once the bench is closed (CloseAsync).
            bench.Made.TryGetValue(recipe.ResultId, out int madeHere);
            bench.Made[recipe.ResultId] = madeHere + count + seconds;

            if (bench.Count > 1)
            {
                bench.Count = 1;
                await session.SendAsync(new Game.ExchangeCraftCountModifiedEvent(1));
            }

            Console.WriteLine($"[Workshop] Crafted {count} x {recipe.ResultId} (recipe level {recipe.ResultLevel}, " +
                              $"job {recipe.JobId} level {jobLevel}), +{experience} xp" +
                              (signatures > 0 ? $", {signatures} signed." : "."));
            return true;
        }

        /// <summary>
        /// kep on a gift-wrapping table: one wrapping paper and one other thing, one of each, make
        /// the present the paper names (GiftWrapping), «Envuelto por» its wrapper. Both are spent:
        /// the thing is inside now.
        /// </summary>
        private static async Task WrapAsync(GameSession session, Bench bench)
        {
            for (int i = 0; i < bench.Slots.Count; i++)
            {
                var (uid, quantity) = bench.Slots[i];
                if (await InHandAsync(session, bench, uid) is not { } own || own.Uid == uid) continue;
                await session.SendAsync(WorkshopMessages.Removed(uid));
                bench.Slots[i] = (own.Uid, quantity);
                await session.SendAsync(WorkshopMessages.Added(WorkshopMessages.Stack(own, quantity), solo: true));
            }
            var laid = bench.Slots
                .Select(s => (Item: Equipment.ByUid(session, s.Uid), s.Quantity))
                .Where(s => s.Item != null && s.Item.Position == Equipment.Bag)
                .ToList();
            var paper = laid.Select(s => s.Item).FirstOrDefault(i => GiftWrapping.PresentOf(i!.Template) != 0);
            var content = laid.Select(s => s.Item).FirstOrDefault(i => i != paper);
            int present = paper == null ? 0 : GiftWrapping.PresentOf(paper.Template);
            var template = present == 0 ? null : Forgemagic.TemplateOf(present);

            string? refusal = laid.Count != 2 || laid.Any(s => s.Quantity != 1) ? "a present is one paper and one thing, one of each"
                            : paper == null ? "there is no wrapping paper on the table"
                            : content == null || GiftWrapping.PresentOf(content.Template) != 0 ? "there is nothing to wrap"
                            : template == null ? $"no template for {present}"
                            : null;
            if (refusal != null)
            {
                await session.SendAsync(WorkshopMessages.Impossible());
                Console.WriteLine($"[Workshop] Wrapping refused: {refusal}.");
                return;
            }

            if (!await ConsumeAsync(session, paper!, 1) || !await ConsumeAsync(session, content!, 1))
            {
                await session.SendAsync(WorkshopMessages.Impossible());
                Console.WriteLine("[Workshop] Wrapping stopped: the paper or the thing could not be spent.");
                return;
            }
            foreach (var (uid, _) in bench.Slots.ToList())
                await session.SendAsync(WorkshopMessages.Removed(uid));
            bench.Slots.Clear();

            var effects = Forgemagic.Signed(Forgemagic.Roll(template!, Dice), GiftWrapping.WrappedBy, SessionContext.State.CharacterName);
            var created = Equipment.Create(session, present, 1, effects);
            if (created != null)
                await session.SendAsync(new Game.ObjectsAddedEvent([InventoryMessages.FromCatalogue.InventoryItem(created)]));
            await session.SendAsync(WorkshopMessages.Crafted(present, effects, 1, created?.Uid ?? 0));
            if (bench.Sources.Count > 0) await StockAsync(session, bench);
            await SendPodsAsync(session);
            if (created != null)
                await Managers.Achievements.CountAsync(session, "EC", present);

            bench.Made.TryGetValue(present, out int madeHere);
            bench.Made[present] = madeHere + 1;
            Console.WriteLine($"[Workshop] Wrapped {content!.Template} in paper {paper!.Template}: present {present}.");
        }

        /// <summary>
        /// What a craft puts in the bag. Something that rolls nothing joins a stack of the same
        /// thing (itu), or starts one (itf); anything that rolls is one new item each, each rolled
        /// on its own, and so is anything signed. Returns what kdr reports.
        /// </summary>
        private static async Task<(IReadOnlyList<Equipment.ItemEffect> Effects, long Uid)> ProduceAsync(
            GameSession session, int gid, Forgemagic.Template template, int count, int signatures)
        {
            string name = SessionContext.State.CharacterName;
            // Today's Almanax may make what is crafted in this city better (its type 11).
            int quality = Almanax.BonusPercent(Almanax.BonusType.CraftQuality, Almanax.Where.At(SessionContext.State.MapId));
            if (Forgemagic.Stacks(template) && signatures == 0)
            {
                var effects = Mods.ItemCraftEvents.Effects(gid, template.Type, Forgemagic.Roll(template, Dice));
                string key = Forgemagic.Serialize(effects);
                var stack = BagStacksOf(session, gid).FirstOrDefault(s => Forgemagic.Serialize(s.Effects) == key);
                if (stack != null && Equipment.Rewrite(session, stack, stack.Quantity + count, stack.Effects.ToList()))
                {
                    await session.SendAsync(new Game.ObjectsQuantityEvent([new(checked((int)stack.Uid), stack.Quantity)]));
                    return (effects, stack.Uid);
                }

                var created = Equipment.Create(session, gid, count, effects);
                if (created == null) return (effects, 0);
                await session.SendAsync(new Game.ObjectsAddedEvent([InventoryMessages.FromCatalogue.InventoryItem(created)]));
                return (effects, created.Uid);
            }

            var arrived = new List<Equipment.Item>();
            for (int i = 0; i < count; i++)
            {
                var effects = Forgemagic.Roll(template, Dice, quality);
                if (i < signatures) effects = Forgemagic.Signed(effects, Forgemagic.CraftedBy, name);
                var created = Equipment.Create(session, gid, 1, Mods.ItemCraftEvents.Effects(gid, template.Type, effects));
                if (created != null) arrived.Add(created);
            }
            if (arrived.Count == 0) return (Array.Empty<Equipment.ItemEffect>(), 0);
            await session.SendAsync(new Game.ObjectsAddedEvent(arrived.Select(item => InventoryMessages.FromCatalogue.InventoryItem(item, session.State.Language)).ToArray()));
            return (arrived[0].Effects, arrived[0].Uid);
        }

        // ─── The magus table ────────────────────────────────────────────────────────────────

        /// <summary>
        /// kcr on a magus table: a rune goes into the rune slot, the signature into its own, and
        /// on a table of one's own an item of the table's types onto it.
        /// </summary>
        private static async Task MoveOnTableAsync(GameSession session, Bench bench, Equipment.Item? item, long uid, int delta)
        {
            var customer = bench.Commission == null ? null : SessionRegistry.FindByCharacter(bench.Commission.CustomerId);
            bool solo = bench.Commission == null;

            if (delta < 0)
            {
                if (bench.RuneSlot?.Uid == uid && !bench.RuneSlot.Value.Customers) bench.RuneSlot = null;
                else if (bench.SignatureSlot?.Uid == uid && !bench.SignatureSlot.Value.Customers) bench.SignatureSlot = null;
                else if (bench.Item == uid && bench.Commission == null) bench.Item = 0;
                else return;
                await session.SendAsync(WorkshopMessages.Removed(uid));
                await SendAsync(customer, WorkshopMessages.Removed(uid, remote: true));
                await WithdrawRuneProposalAsync(bench.Commission);
                return;
            }

            if (item == null || item.Position != Equipment.Bag) return;
            if (item.Template == Forgemagic.SignatureRune || Forgemagic.RuneOf(item.Template) != null
                || Forgemagic.TranscendenceOf(item.Template) != null || Forgemagic.DracoruneOf(item.Template) != null)
            {
                bool signature = item.Template == Forgemagic.SignatureRune;
                var slot = signature ? bench.SignatureSlot : bench.RuneSlot;
                if (slot != null)
                {
                    await session.SendAsync(WorkshopMessages.Removed(slot.Value.Uid));
                    await SendAsync(customer, WorkshopMessages.Removed(slot.Value.Uid, remote: true));
                }
                if (signature) bench.SignatureSlot = (uid, false);
                else bench.RuneSlot = (uid, false);
                await session.SendAsync(WorkshopMessages.Added(WorkshopMessages.Stack(item!, 1), solo));
                await SendAsync(customer, WorkshopMessages.Added(WorkshopMessages.Stack(item!, 1), false, remote: true));
                if (!signature) await WithdrawRuneProposalAsync(bench.Commission);
                return;
            }

            // An item to mage: only on a table of one's own; a commission's item is the customer's.
            if (bench.Commission != null) return;
            var template = Forgemagic.TemplateOf(item.Template);
            if (template == null || !SkillManager.TryGet(bench.SkillId, out var skill)
                || (!skill.ModifiableItemTypeIds.Contains(template.Type) && !SessionContext.State.ForgeGod))
            {
                Console.WriteLine($"[Workshop] Item {item.Template} (type {template?.Type}) is not for skill {bench.SkillId}.");
                return;
            }

            if (bench.Item != 0 && bench.Item != uid)
                await session.SendAsync(WorkshopMessages.Removed(bench.Item));
            bench.Item = uid;
            await session.SendAsync(WorkshopMessages.Added(WorkshopMessages.Stack(item!, 1), solo: true));
        }

        /// <summary>kcj: one rune out of the bag, straight onto the item on the magus table.</summary>
        public static async Task RuneAsync(GameSession session, int objectUid, int requestUid)
        {
            using var context = SessionContext.Push(session);
            var bench = SessionContext.State.Workshop;
            if (bench == null || !bench.Magus) return;

            var rune = await InHandAsync(session, bench, objectUid);
            if (rune == null || rune.Position != Equipment.Bag)
            {
                Console.WriteLine("[Workshop] Rune refused: no such rune in the bag.");
                return;
            }
            await ApplyAsync(session, bench, session, rune, requestUid);
            if (bench.Sources.Count > 0) await StockAsync(session, bench);
        }

        /// <summary>
        /// The magus accepted the draconic window: the rune in the slot goes onto the item with the
        /// elements picked there. The client sends this alone, with no ready request behind it.
        /// </summary>
        public static async Task FuseDraconicAsync(GameSession session, Forgemagic.DraconicChoice? choice)
        {
            if (session.State.Workshop is not { Magus: true } bench) return;
            bench.Draconic = choice;
            await ApplySlottedRuneAsync(session, bench);
        }

        /// <summary>kep on a magus table: the rune in the slot goes onto the item.</summary>
        private static async Task ApplySlottedRuneAsync(GameSession session, Bench bench)
        {
            if (bench.RuneSlot is not { } slot) return;
            var owner = slot.Customers && bench.Commission != null
                ? SessionRegistry.FindByCharacter(bench.Commission.CustomerId)
                : session;
            if (owner == null) return;
            var rune = Equipment.ByUid(owner, slot.Uid);
            if (rune == null || rune.Position != Equipment.Bag)
            {
                bench.RuneSlot = null;
                return;
            }
            await ApplyAsync(session, bench, owner, rune, directRequestUid: null);
            if (bench.Sources.Count > 0) await StockAsync(session, bench);
        }

        /// <summary>
        /// What the bag is short of for a craft, brought into it from the storages that are on. The bench is
        /// cleared first, its slots going by uids the items lose on the way, and the window told what
        /// each place holds now.
        /// </summary>
        /// <returns>False when there is not enough: another character of the account was faster.</returns>
        private static async Task<bool> FromTheStoragesAsync(GameSession session, Bench bench, IReadOnlyDictionary<int, int> owed)
        {
            if (bench.Sources.Count == 0) return true;
            var shorts = owed.Select(o => (Gid: o.Key, Units: o.Value - BagCount(session, o.Key))).Where(o => o.Units > 0).ToList();
            if (shorts.Count == 0) return true;

            await EmptyBenchAsync(session, bench);
            bool enough = true;
            foreach (var (gid, units) in shorts)
                enough &= (await WorkshopStock.BringAsync(session, bench.Sources, i => i.Template == gid, units)).Moved >= units;
            await StockAsync(session, bench);
            return enough;
        }

        /// <summary>
        /// A draconic or transcendence rune the customer of a commission is asked about: which rune,
        /// what was picked for it, and the item exactly as it was when the question went out.
        /// </summary>
        public sealed record RuneProposal(string Id, long RuneOwnerId, long RuneUid, long ItemUid, string ItemEffects,
                                          Forgemagic.DraconicChoice? Choice);

        /// <summary>
        /// The answer to that question. Only the customer can say yes, and only to the question
        /// that is still open; either of the two can end it, and the other one is told.
        /// </summary>
        public static async Task AnswerRuneProposalAsync(GameSession session, string proposalId, bool accepted)
        {
            if (session.State.Commission is not { } commission) return;
            bool isCustomer = session.CharacterId == commission.CustomerId;
            if (!isCustomer && accepted) return;

            RuneProposal proposal;
            await commission.Gate.WaitAsync();
            try
            {
                // The magus never got an id: theirs comes empty.
                if (commission.Ended || commission.Proposal is not { } open || (isCustomer && open.Id != proposalId)) return;
                commission.Proposal = null;
                proposal = open;
            }
            finally { commission.Gate.Release(); }

            var crafter = SessionRegistry.FindByCharacter(commission.CrafterId);
            var runeOwner = SessionRegistry.FindByCharacter(proposal.RuneOwnerId);
            var rune = runeOwner == null ? null : Equipment.ByUid(runeOwner, proposal.RuneUid);
            if (accepted && crafter?.State.Workshop is { Magus: true } bench && bench.Commission == commission
                && bench.RuneSlot?.Uid == proposal.RuneUid && rune is { Position: Equipment.Bag })
            {
                await ApplyAsync(crafter, bench, runeOwner!, rune, directRequestUid: null, agreed: proposal);
                return;
            }
            var other = isCustomer ? crafter : SessionRegistry.FindByCharacter(commission.CustomerId);
            await SendAsync(other, new Game.ExchangeRuneProposalCancelledEvent());
        }

        /// <summary>The rune or the item left the table: the question about them is off, for both.</summary>
        internal static async Task WithdrawRuneProposalAsync(Commission? commission)
        {
            if (commission?.Proposal == null) return;
            commission.Proposal = null;
            await SendAsync(SessionRegistry.FindByCharacter(commission.CrafterId), new Game.ExchangeRuneProposalCancelledEvent());
            await SendAsync(SessionRegistry.FindByCharacter(commission.CustomerId), new Game.ExchangeRuneProposalCancelledEvent());
        }

        /// <summary>Puts the question to the customer. The rune waits in its slot, unspent.</summary>
        private static async Task ProposeRuneAsync(GameSession crafter, GameSession customer, Bench bench, GameSession runeOwner,
                                                   Equipment.Item rune, Equipment.Item item, bool draconic,
                                                   Forgemagic.DraconicChoice? choice, int? directRequestUid)
        {
            if (directRequestUid is int uid)
            {
                // Straight from the bag: it takes the slot, so that both see what is being asked.
                if (bench.RuneSlot is { } held)
                {
                    await crafter.SendAsync(WorkshopMessages.Removed(held.Uid));
                    await SendAsync(customer, WorkshopMessages.Removed(held.Uid, remote: true));
                }
                bench.RuneSlot = (rune.Uid, ReferenceEquals(runeOwner, customer));
                await crafter.SendAsync(WorkshopMessages.Added(WorkshopMessages.Stack(rune, 1), false));
                await SendAsync(customer, WorkshopMessages.Added(WorkshopMessages.Stack(rune, 1), false, remote: true));
                await crafter.SendAsync(new Game.ExchangeObjectMoveAndSetReadyResponse(), uid);
            }

            var proposal = new RuneProposal(Guid.NewGuid().ToString("N"), runeOwner.CharacterId, rune.Uid, item.Uid,
                                            Forgemagic.Serialize(item.Effects), choice);
            bench.Commission!.Proposal = proposal;
            await SendAsync(customer, WorkshopMessages.RuneProposal(proposal.Id, draconic, choice));
            Console.WriteLine($"[Workshop] Rune {rune.Template} on {item.Template}: the customer is asked.");
        }

        /// <summary>
        /// One rune on the item on the table, from whichever bag it comes, and the item written in
        /// whichever bag it lives. On a commission's table the customer sees every step too.
        /// </summary>
        private static async Task ApplyAsync(GameSession crafter, Bench bench, GameSession runeOwner,
                                              Equipment.Item rune, int? directRequestUid, RuneProposal? agreed = null)
        {
            using var context = SessionContext.Push(crafter);
            var commission = bench.Commission;
            if (commission != null) await commission.Gate.WaitAsync();
            try
            {
                var customer = commission == null ? null : SessionRegistry.FindByCharacter(commission.CustomerId);
                var itemOwner = commission == null ? crafter : customer;
                if (itemOwner == null || (commission != null && commission.Ended)) return;
                // Whatever the magus does next, the question that was open is about something else.
                if (agreed == null) await WithdrawRuneProposalAsync(commission);

                var item = Equipment.ByUid(itemOwner, bench.Item);
                if (item == null || item.Position != Equipment.Bag)
                {
                    Console.WriteLine("[Workshop] Rune refused: no item on the table.");
                    return;
                }
                var template = Forgemagic.TemplateOf(item.Template);
                bool god = crafter.State.ForgeGod;
                var draconic = Forgemagic.DracoruneOf(rune.Template);
                var chosen = agreed != null ? agreed.Choice : bench.Draconic;
                bench.Draconic = null;
                // The customer said yes to this item as it was shown to them, and to no other.
                if (agreed != null && (item.Uid != agreed.ItemUid || Forgemagic.Serialize(item.Effects) != agreed.ItemEffects))
                {
                    await RefuseSpecialRuneAsync(crafter, customer, item, directRequestUid, rune.Template,
                                                 "the item is not the one the customer agreed to");
                    return;
                }
                // A transcended item still takes a draconic rune; after a draconic rune it takes nothing.
                if (template == null || (!god && item.Effects.Any(e => e.Effect == Forgemagic.DraconicMark
                                                                       || (draconic == null && e.Effect == NoMoreSmithmagic))))
                {
                    Console.WriteLine($"[Workshop] Item {item.Template} takes no rune.");
                    return;
                }

                bool signatureRune = rune.Template == Forgemagic.SignatureRune;
                var transcendence = Forgemagic.TranscendenceOf(rune.Template);
                Forgemagic.Result result;
                // On someone else's item the customer is asked first ("¿Aceptas que el artesano
                // fusione este objeto con una runa de trascendencia?"). A client version whose
                // question is not mapped cannot be asked: there, a rune the customer laid down
                // themselves is their consent, and the magus' own is refused.
                bool asks = commission != null && (draconic != null || transcendence != null)
                            && WorkshopMessages.AsksForRunes;
                if (draconic is { } d)
                {
                    // The rules of what it changes hold for everyone: without a line to turn there is
                    // nothing to do, whoever asks.
                    string? refusal = commission != null && !asks && !ReferenceEquals(runeOwner, customer)
                        ? "a commission takes only the customer's own draconic rune"
                        : Forgemagic.DraconicRefusal(template, item.Effects, d, chosen);
                    if (refusal != null)
                    {
                        await RefuseSpecialRuneAsync(crafter, customer, item, directRequestUid, rune.Template, refusal);
                        return;
                    }
                    if (asks && agreed == null)
                    {
                        await ProposeRuneAsync(crafter, customer!, bench, runeOwner, rune, item, true, chosen, directRequestUid);
                        return;
                    }
                    result = Forgemagic.Turn(item.Effects, d, chosen);
                }
                else if (transcendence is { } t)
                {
                    string? refusal = god ? null
                        : commission != null && !asks && !ReferenceEquals(runeOwner, customer)
                            ? "a commission takes only the customer's own transcendence"
                            : Forgemagic.TranscendenceRefusal(template, item.Effects, t);
                    if (refusal != null)
                    {
                        await RefuseSpecialRuneAsync(crafter, customer, item, directRequestUid, rune.Template, refusal);
                        return;
                    }
                    if (asks && agreed == null)
                    {
                        await ProposeRuneAsync(crafter, customer!, bench, runeOwner, rune, item, false, null, directRequestUid);
                        return;
                    }
                    result = god || Dice.Next(100) < t.Chance
                        ? Forgemagic.Transcend(item.Effects, t)
                        : new Forgemagic.Result
                        {
                            Outcome = Forgemagic.Outcome.Failure, PoolChange = Forgemagic.PoolChange.Same,
                            Pool = Forgemagic.PoolOf(item.Effects), Effects = item.Effects.ToList(),
                        };
                }
                else if (signatureRune)
                {
                    var signed = Forgemagic.Signed(item.Effects, Forgemagic.ModifiedBy, crafter.State.CharacterName);
                    result = new Forgemagic.Result
                    {
                        Outcome = Forgemagic.Outcome.Clean, PoolChange = Forgemagic.PoolChange.Same,
                        Pool = Forgemagic.PoolOf(signed), Effects = signed,
                    };
                }
                else
                {
                    var stat = Forgemagic.RuneOf(rune.Template);
                    if (stat == null)
                    {
                        Console.WriteLine($"[Workshop] {rune.Template} is no rune this table knows.");
                        return;
                    }
                    // Forgegod: every rune goes in clean -- no loss, no cap on an over or an exo,
                    // as many AP of exo as there are runes.
                    result = god
                        ? Forgemagic.Resolve(template, item.Effects, stat.Value, Forgemagic.Outcome.Clean,
                                             new Forgemagic.Odds(1, 0, 0), Dice)
                        : Forgemagic.Apply(template, item.Effects, stat.Value, Dice);
                }

                // The signature laid on the table goes with this rune, and signs only if it entered.
                GameSession? signatureOwner = null;
                Equipment.Item? signature = null;
                if (!signatureRune && bench.SignatureSlot is { } sig)
                {
                    signatureOwner = sig.Customers ? customer : crafter;
                    signature = signatureOwner == null ? null : Equipment.ByUid(signatureOwner, sig.Uid);
                    if (signature != null && result.Succeeded)
                        result = new Forgemagic.Result
                        {
                            Outcome = result.Outcome, PoolChange = result.PoolChange, Pool = result.Pool,
                            Odds = result.Odds, Lost = result.Lost,
                            Effects = Forgemagic.Signed(result.Effects, Forgemagic.ModifiedBy, crafter.State.CharacterName),
                        };
                }

                // 1. The rune enters (kcj only: a slotted rune is already on the table).
                if (directRequestUid.HasValue)
                {
                    await crafter.SendAsync(WorkshopMessages.Added(WorkshopMessages.Stack(rune!, 1), commission == null));
                    await SendAsync(customer, WorkshopMessages.Added(WorkshopMessages.Stack(rune!, 1), false, remote: true));
                }

                // 2. The magus' experience, when it went in.
                int experience = 0;
                if (result.Succeeded && !signatureRune && SkillManager.TryGet(bench.SkillId, out var skill))
                {
                    int level = crafter.State.JobLevel(skill.ParentJobId);
                    experience = JobExperience.Magus(level, template.Level);
                    await GiveJobExperienceAsync(crafter, skill.ParentJobId, experience);
                }

                // 3. The rune is spent, out of whoever's bag it came, and leaves the table -- unless
                // today's Almanax spares it: «un 15% de probabilidad de no consumir ninguna runa»
                // (type 31, by the magus' job).
                long runeUid = rune.Uid;
                int kept = SkillManager.TryGet(bench.SkillId, out var magus)
                    ? Managers.Almanax.BonusPercent(Managers.Almanax.BonusType.RuneKept,
                                                    Managers.Almanax.Where.AtWork(magus.ParentJobId, bench.SkillId))
                    : 0;
                bool runeSpent = (kept > 0 && Dice.Next(100) < kept) || await ConsumeAsync(runeOwner, rune, 1);
                if (!runeSpent)
                {
                    // A rune that could not be spent does nothing to the item.
                    if (!directRequestUid.HasValue) bench.RuneSlot = null;
                    Console.WriteLine($"[Workshop] Rune {rune.Template} could not be spent; the item is left as it was.");
                    return;
                }
                await crafter.SendAsync(WorkshopMessages.Removed(runeUid));
                await SendAsync(customer, WorkshopMessages.Removed(runeUid, remote: true));
                if (!directRequestUid.HasValue) bench.RuneSlot = null;

                // 4. So is the signature laid beside it.
                if (signature != null && signatureOwner != null)
                {
                    long signatureUid = signature.Uid;
                    await ConsumeAsync(signatureOwner, signature, 1);
                    await crafter.SendAsync(WorkshopMessages.Removed(signatureUid));
                    await SendAsync(customer, WorkshopMessages.Removed(signatureUid, remote: true));
                    bench.SignatureSlot = null;
                }

                // 5. The item, in its owner's bag and on both screens. A rune changes the one item
                // on the table: on a stack, the rest keeps its effects as a stack of its own, and
                // the changed one keeps the uid the table shows. Rewriting the whole stack gave
                // every copy the rune's result -- a cape wiped by one failure wiped all four.
                bool changed = Forgemagic.Serialize(result.Effects) != Forgemagic.Serialize(item.Effects);
                var rest = changed && item.Quantity > 1
                    ? Equipment.Create(itemOwner, item.Template, item.Quantity - 1, item.Effects.ToList())
                    : null;
                if (!Equipment.Rewrite(itemOwner, item, rest != null ? 1 : item.Quantity, result.Effects) && rest != null)
                {
                    // The item could not be written: the rest goes back where it came from.
                    DatabaseManager.DestroyCharacterItem(itemOwner.CharacterId, rest.Uid, rest.Quantity);
                    Equipment.Remove(itemOwner, rest.Uid, rest.Quantity);
                    itemOwner.State.SetInventory(itemOwner.State.GetInventoryCopy().Where(i => i.Uid != rest.Uid).ToList());
                    rest = null;
                }
                var craftResult = WorkshopMessages.RuneResult(result, item);
                await crafter.SendAsync(craftResult);
                await crafter.SendAsync(new Game.ExchangeObjectsModifiedEvent([WorkshopMessages.Stack(item!, 1)], false));
                await SendAsync(customer, craftResult);
                await SendAsync(customer, new Game.ExchangeObjectsModifiedEvent([WorkshopMessages.Stack(item!, 1)], true));

                // The owner's bag is told too. kex changes only the table's copy: taken back off
                // the table, the bag showed the item as it was before the first rune (all its
                // lines again) until the table closed and the inventory was sent whole.
                if (rest != null)
                    await itemOwner.SendAsync(new Game.ObjectAddedEvent(Game.ObjectOrigin.OriginUndefined,
                        InventoryMessages.FromCatalogue.InventoryItem(rest, itemOwner.State.Language)));
                if (changed)
                    await itemOwner.SendAsync(new Game.ObjectModifiedEvent(
                        InventoryMessages.FromCatalogue.InventoryItem(item, itemOwner.State.Language)));
                if (ReferenceEquals(runeOwner, crafter) || ReferenceEquals(signatureOwner, crafter))
                    await SendPodsAsync(crafter);
                if (directRequestUid is int uid)
                    await crafter.SendAsync(new Game.ExchangeObjectMoveAndSetReadyResponse(), uid);
                if (commission != null) commission.Worked = true;

                Console.WriteLine($"[Workshop] Rune {rune.Template} on {item.Template}" +
                                  (commission != null ? $" (customer {commission.CustomerId})" : "") +
                                  (god ? " [forgegod]" : "") +
                                  $": {result.Outcome}, pool {result.Pool:0.##} ({result.PoolChange}), odds " +
                                  $"{result.Odds.Clean:P0}/{result.Odds.Partial:P0}/{result.Odds.Failure:P0}" +
                                  (result.Lost.Count > 0 ? ", lost " + string.Join(" ", result.Lost.Select(l => $"{l.Value}x{l.Key}")) : "") +
                                  (signature != null ? (result.Succeeded ? ", signed" : ", signature spent") : "") +
                                  (experience > 0 ? $", +{experience} xp." : "."));
            }
            finally { commission?.Gate.Release(); }
        }

        /// <summary>
        /// A transcendence that cannot go on: "receta fallida", the item as it was, and the rune
        /// left where it was -- nothing is spent on a rune the item refuses.
        /// </summary>
        private static async Task RefuseSpecialRuneAsync(GameSession session, GameSession? customer, Equipment.Item item,
                                                         int? directRequestUid, int runeGid, string why)
        {
            var unchanged = new Forgemagic.Result
            {
                Outcome = Forgemagic.Outcome.Failure, PoolChange = Forgemagic.PoolChange.Same,
                Pool = Forgemagic.PoolOf(item.Effects), Effects = item.Effects.ToList(),
            };
            var craftResult = WorkshopMessages.RuneResult(unchanged, item);
            await session.SendAsync(craftResult);
            await SendAsync(customer, craftResult);
            if (directRequestUid is int uid)
                await session.SendAsync(new Game.ExchangeObjectMoveAndSetReadyResponse(), uid);
            Console.WriteLine($"[Workshop] Rune {runeGid} refused on {item.Template}: {why}.");
        }

        // ─── The grinder ────────────────────────────────────────────────────────────────────

        /// <summary>kbj: everything on the grinder breaks into runes.</summary>
        public static async Task BreakAsync(GameSession session, Game.ExchangeDecraftRequest request)
        {
            using var context = SessionContext.Push(session);
            var stream = session.Stream;
            var bench = SessionContext.State.Workshop;
            if (bench == null || !bench.Breaker || !request.Ready || bench.Slots.Count == 0) return;

            var me = session;
            int focus = request.FocusActionId;
            await session.SendAsync(new Game.ExchangeReadyEvent(true, me.CharacterId));

            var report = new List<Game.ExchangeDecraftResult>();
            var gained = new Dictionary<int, int>();
            int brokenUnits = 0;
            foreach (var (uid, quantity) in bench.Slots.ToList())
            {
                var item = Equipment.ByUid(session, uid);
                if (item == null || item.Position != Equipment.Bag) continue;
                var template = Forgemagic.TemplateOf(item.Template);
                if (template == null) continue;
                int units = Math.Min(quantity, item.Quantity);
                // Spent first: what could not be taken out of the bag gives no runes.
                if (!await ConsumeAsync(me, item, units, inWorkshop: false)) continue;
                brokenUnits += units;
                double coefficient = Breaking.CoefficientOf(item.Template);

                var runes = new Dictionary<int, int>();
                for (int u = 0; u < units; u++)
                    foreach (var (rune, n) in Breaking.Yield(template.Level, item.Effects, coefficient, Dice, focus))
                        runes[rune] = (runes.TryGetValue(rune, out int had) ? had : 0) + n;
                Breaking.Broke(item.Template, units);

                foreach (var (rune, n) in runes) gained[rune] = (gained.TryGetValue(rune, out int had) ? had : 0) + n;
                report.Add(new(checked((int)uid), runes.Select(r => new Game.Rune(r.Key, r.Value)).ToArray(),
                    (float)coefficient, (float)coefficient));
            }
            bench.Slots.Clear();

            foreach (var (rune, n) in gained) await GiveAsync(stream, rune, n);
            await SendPodsAsync(me);
            await session.SendAsync(new Game.ExchangeDecraftResultEvent(report));
            await Managers.Achievements.CountAsync(session, "Eu", 0, brokenUnits, defer: stream == null);   // «¿Y si lo parto?»
            Console.WriteLine($"[Workshop] Broke {report.Count} item(s){(focus != 0 ? $", focus on effect {focus}" : "")}: " +
                              string.Join(", ", gained.Select(g => $"{g.Value} x {g.Key}")) + ".");
        }

        public static Task<bool> GiveAsync(NetworkStream stream, int gid, int quantity)
            => GiveAsync(SessionContext.Current, gid, quantity);

        /// <summary>
        /// Something into the bag outside a craft -- the runes of the grinder, the ingredients of
        /// .receta. What rolls nothing joins a stack of the same thing with the same effects (ivj)
        /// or starts one (iua); what rolls is one item each, each rolled on its own, the way a
        /// craft makes them. False when the item has no template or nothing could be stored.
        /// </summary>
        public static async Task<bool> GiveAsync(GameSession session, int gid, int quantity)
        {
            var template = Forgemagic.TemplateOf(gid);
            if (template == null || quantity <= 0) return false;
            if (Forgemagic.Stacks(template))
            {
                var effects = Forgemagic.Roll(template, Dice);
                string key = Forgemagic.Serialize(effects);
                var stack = BagStacksOf(session, gid).FirstOrDefault(s => Forgemagic.Serialize(s.Effects) == key);
                if (stack != null && Equipment.Rewrite(session, stack, stack.Quantity + quantity, stack.Effects.ToList()))
                {
                    await session.SendAsync(InventoryMessages.StackRemaining(stack.Uid, stack.Quantity));
                    return true;
                }
                return await ArriveAsync(session, gid, quantity, effects);
            }

            bool any = false;
            for (int i = 0; i < quantity; i++)
                any |= await ArriveAsync(session, gid, 1, Forgemagic.Roll(template, Dice));
            return any;
        }

        /// <summary>A new stack in the bag, and the iua that shows it.</summary>
        private static async Task<bool> ArriveAsync(GameSession session, int gid, int quantity, IReadOnlyList<Equipment.ItemEffect> effects)
        {
            var created = Equipment.Create(session, gid, quantity, effects);
            if (created == null) return false;
            await session.SendAsync(new Game.ObjectAddedEvent(Game.ObjectOrigin.OriginUndefined,
                InventoryMessages.FromCatalogue.InventoryItem(created, session.State.Language)));
            return true;
        }

        // ─── Shared ─────────────────────────────────────────────────────────────────────────

        /// <summary>Account and server owning a session's shared professions.</summary>
        internal static (long AccountId, int ServerId) JobOwnerOf(GameSession session)
            => (session.AccountId, session.ServerId > 0 ? session.ServerId : DatabaseManager.DefaultServerId);

        private static readonly object JobGate = new();

        /// <summary>
        /// Adds what a session earns in a job to what its account has, whoever of its characters earned the rest: heroes
        /// who gather at once would each save their own total, and one of the two gains would be lost.
        /// </summary>
        /// <returns>Whether it has gone up a level.</returns>
        internal static bool EarnJobExperience(GameSession session, int jobId, long amount, out long total, out int level)
        {
            var (accountId, serverId) = JobOwnerOf(session);
            lock (JobGate)
            {
                long known = session.State.Jobs.TryGetValue(jobId, out var before) ? before.Experience : 0;
                long stored = DatabaseManager.SaveJobExperience(accountId, serverId, jobId, known);
                if (stored > known) session.State.Jobs[jobId] = new Managers.JobExperience.Progress { JobId = jobId, Experience = stored };
                bool up = session.State.AddJobExperience(jobId, amount, out total, out level);
                DatabaseManager.SaveJobExperience(accountId, serverId, jobId, total);
                return up;
            }
        }

        /// <summary>Experience for a job, its level-up if there is one, and the save.</summary>
        /// <param name="bonus">
        /// Whether the bonuses apply -- the Almanax's and the server's (JobExperienceBonusPercent): they do
        /// to what is earned working, not to a job scroll's fixed figure.
        /// </param>
        public static async Task GiveJobExperienceAsync(GameSession session, int jobId, long amount, bool bonus = true)
        {
            using var context = SessionContext.Push(session);
            if (amount <= 0) return;
            if (bonus) amount = WithJobBonus(jobId, amount, session.CharacterId);
            bool up = EarnJobExperience(session, jobId, amount, out long total, out int level);
            if (up) await SendLevelUpAsync(session, jobId, level);
            await session.SendAsync(new Game.JobExperiencesUpdateEvent([new(jobId, JobExperience.Next(level), level, JobExperience.Floor(level), total)]));
            if (up) await Managers.Achievements.AfterJobLevelAsync(session);
            await SyncJobExperienceAsync(session, [(jobId, total)]);
        }

        /// <summary>
        /// Propagates updated account-shared professions to every other live session (and attached
        /// companion/hero sessions) on the same account and server.
        /// </summary>
        internal static async Task SyncJobExperienceAsync(GameSession source,
            IReadOnlyList<(int JobId, long Experience)> updates, bool notifyLevelUp = true)
        {
            if (updates.Count == 0 || source.AccountId <= 0) return;
            int serverId = source.ServerId > 0 ? source.ServerId : DatabaseManager.DefaultServerId;
            var targets = new HashSet<GameSession>();
            foreach (var candidate in SessionRegistry.All())
            {
                if (!candidate.IsInWorld || !candidate.HasCharacter) continue;
                if (candidate.AccountId == source.AccountId && candidate.ServerId == serverId)
                    targets.Add(candidate);
                foreach (var companion in CompanionSessions.Of(candidate.CharacterId))
                {
                    if (companion.Session is GameSession hero
                        && hero.AccountId == source.AccountId && hero.ServerId == serverId)
                        targets.Add(hero);
                }
            }
            targets.Remove(source);

            foreach (var target in targets)
            {
                var changed = new List<Game.JobExperience>(updates.Count);
                var leveledUp = new List<(int JobId, int Level)>();
                foreach (var (jobId, experience) in updates)
                {
                    int before = target.State.JobLevel(jobId);
                    if (target.State.JobExperienceOf(jobId) == experience) continue;
                    target.State.Jobs[jobId] = new Managers.JobExperience.Progress
                    {
                        JobId = jobId,
                        Experience = experience,
                    };
                    int level = Managers.JobExperience.LevelOf(experience);
                    if (level > before) leveledUp.Add((jobId, level));
                    changed.Add(new Game.JobExperience(jobId, Managers.JobExperience.Next(level), level,
                        Managers.JobExperience.Floor(level), experience));
                }
                if (changed.Count == 0 || !target.IsInWorld || !target.HasTransport) continue;
                try
                {
                    if (notifyLevelUp)
                        foreach (var (jobId, level) in leveledUp)
                            await SendLevelUpAsync(target, jobId, level);
                    await target.SendAsync(new Game.JobExperiencesUpdateEvent(changed.ToArray()));
                    if (leveledUp.Count > 0)
                        await InventoryMessages.WeighAsync(target);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Jobs] Could not sync jobs to {target.State.CharacterName}: {ex.Message}");
                }
            }
        }

        /// <summary>
        /// An amount of experience earned working, with today's Almanax bonus and the server's
        /// JobExperienceBonusPercent applied. Shared by the single grant and by the per-craft batch calculation.
        /// </summary>
        public static long WithJobBonus(int jobId, long amount, long character = 0)
        {
            amount = Managers.Almanax.WithBonus(Managers.Almanax.BonusType.JobExperience, amount, Managers.Almanax.Where.AtWork(jobId));
            return ServerSettings.WithBonus(amount, ServerSettings.Current.JobExperienceBonusPercent + Managers.OsatopiaSeason.JobPercent(character));
        }

        /// <summary>isz: the job's new level and all of its skills, the way the tutorial's ring sends it.</summary>
        public static Task SendLevelUpAsync(GameSession session, int jobId, int level)
        {
            var description = ProfessionMessages.Description(jobId, level, SkillManager.ForJob(jobId));
            return session.SendAsync(new Game.JobLevelUpEvent(description, level));
        }

        /// <summary>
        /// Takes units off a stack in someone's bag and tells them: ium when it goes, ivj when
        /// some are left -- the workshop's ivj, or the plain one the grinder sends.
        /// </summary>
        /// <returns>False when nothing was taken: the base no longer has that many.</returns>
        internal static async Task<bool> ConsumeAsync(GameSession owner, Equipment.Item item, int quantity, bool inWorkshop = true)
        {
            long uid = item.Uid;
            int left = item.Quantity - quantity;
            if (!DatabaseManager.DestroyCharacterItem(owner.CharacterId, uid, quantity)) return false;
            Equipment.Remove(owner, uid, quantity);
            await owner.SendAsync(left > 0 && inWorkshop
                ? new Game.ObjectQuantityEvent(Game.ObjectOrigin.OriginUndefined, new(checked((int)uid), left),
                    [new(left, Game.ObjectStorage.Inventory)])
                : InventoryMessages.StackRemaining(uid, Math.Max(left, 0)));
            return true;
        }

        private static async Task EmptyBenchAsync(GameSession session, Bench bench)
        {
            foreach (var (uid, _) in bench.Slots)
                await session.SendAsync(WorkshopMessages.Removed(uid));
            bench.Slots.Clear();
        }

        private static Task SendPodsAsync(GameSession session)
            => InventoryMessages.WeighAsync(session);

        /// <summary>The bag's stacks of a template, oldest first. Worn items never go into a workshop.</summary>
        private static IEnumerable<Equipment.Item> BagStacksOf(GameSession session, int gid)
            => Equipment.All(session).Where(i => i.Template == gid && i.Position == Equipment.Bag && i.Quantity > 0)
                            .OrderBy(i => i.Uid).ToList();

        private static int BagCount(GameSession session, int gid) => BagStacksOf(session, gid).Sum(i => i.Quantity);

        /// <summary>
        /// Whether the result's own craft criterion holds: the idols of Harmonie Daule's bench ask
        /// «Qa=1660&amp;PO!28444», their blessing under way and none in hand. Most recipes ask nothing.
        /// </summary>
        // Mulic's component recipes are filed under Base. The artisan may
        // be helping another player and need not be the quest holder.
        internal static (int Job, int Tool) MulicRequirements(int resultId) => resultId switch
        {
            9973 or 17442 => (11, 9972),
            9975 or 17443 => (13, 9974),
            9976 or 17444 => (65, 9974),
            _ => (0, 0)
        };

        private static bool CraftAllowed(int resultId, out string criterion)
        {
            // The lotion is made in Ax's secret workshop. Recheck both
            // assistants when crafting, even after the ingredients were placed.
            if (resultId == 10065)
            {
                criterion = "PO!1334&PO!29669";
                var state = SessionContext.State;
                if (state.MapId != 192940036 || !Managers.ItemCriteria.Holds(criterion)) return false;
                var helpers = SessionRegistry.OnMap(state.MapId)
                    .Where(p => p.CharacterId != state.CharacterId && !p.State.IsInFight)
                    .Select(p => p.State.CellId).ToHashSet();
                if (!helpers.Contains(316) || !helpers.Contains(346)) return false;
            }
            var (job, tool) = MulicRequirements(resultId);
            if (job != 0)
            {
                criterion = $"POE{tool}";
                if (!Managers.ItemCriteria.Holds(criterion)) return false;
                int minimum = resultId is 17442 or 17443 or 17444 ? 172 : 155;
                criterion = $"PJ>{job},{minimum - 1}";
                if (!SessionContext.State.ForgeGod && SessionContext.State.JobLevel(job) < minimum) return false;
            }
            criterion = DatabaseManager.GetItemTemplateCriterion(resultId, "craftFeasibleCriterion");
            // «Qo!X» on an objective that wants an item brought reads as that item not carried, as
            // for a soul: the bamboo pieces of «La desglaciación» ask «Qa=582&Qo<3821&Qo!3821&PO!34206»,
            // 3821 being «bring the prototype 11292», shown the whole step long.
            return Managers.ItemCriteria.Holds(SoulCaptureHandler.AsCarried(criterion));
        }
    }
}
