using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// Soul capture at the end of a won fight: active seekers and eligible archmonster-fight
    /// allies each spend their equipped empty stone and receive one full stone.
    /// </summary>
    public static class SoulCaptureHandler
    {
        private static readonly Random _dice = new();

        /// <summary>
        /// Set by the test route «capture»: every capture roll succeeds, so a harness run does not
        /// depend on luck. The stone's level limit still applies.
        /// </summary>
        internal static volatile bool AlwaysSucceeds;

        // A single small stone can bind only one missing bandit soul for step 903.
        // The monster rows enforce the step, pending objective and inventory checks.
        internal static int BanditSoul(IEnumerable<SoulCapture.Soul> souls, bool seeking,
            Func<int, IEnumerable<(int ObjectId, string Criterion)>> rows,
            Func<int, string, bool> eligible, Random random)
        {
            if (!seeking) return 0;
            var items = new List<int>();
            foreach (int monster in souls.Select(s => s.Monster).Distinct().Where(m => m is 118 or 119 or 153))
                foreach (var (item, criterion) in rows(monster))
                    if (item is >= 34234 and <= 34236 && criterion.Length > 0 && eligible(monster, criterion))
                        items.Add(item);
            return items.Count == 0 ? 0 : items[random.Next(items.Count)];
        }

        // A Hordemon yields a quest item, not a stone that can be released at the
        // arena. Follow the monster's own row (including the not-carried check).
        // One eligible soul per fight, even for groups with several different kinds.
        internal static int HordemonSoul(IEnumerable<SoulCapture.Soul> souls, int power,
            bool seeking, Func<int, IEnumerable<(int ObjectId, string Criterion)>> rows,
            Func<int, string, bool> eligible)
        {
            if (!seeking || power < 190) return 0;
            foreach (int monster in souls.Select(s => s.Monster).Distinct().Where(m => m is >= 3840 and <= 3843))
                foreach (var (item, criterion) in rows(monster))
                    if (item is >= 34225 and <= 34228 && criterion.Length > 0 && eligible(monster, criterion))
                        return item;
            return 0;
        }

        // Any other monster whose own row names a quest item: Lafairé Danlsak (592), the four plants and
        // drops of 1951. None is a guardian or an archmonster, so without this the stone caught nothing.
        // One eligible soul per fight, as with the Hordemons.
        internal static int QuestSoul(IEnumerable<SoulCapture.Soul> souls, bool seeking,
            Func<int, IEnumerable<(int ObjectId, string Criterion)>> rows,
            Func<int, int, string, bool> eligible)
        {
            if (!seeking) return 0;
            foreach (int monster in souls.Select(s => s.Monster).Distinct())
                foreach (var (item, criterion) in rows(monster))
                    if (criterion.Contains('Q') && eligible(monster, item, criterion))
                        return item;
            return 0;
        }

        // Older runs could mark 3829 on a win without a stone. Keep the duel recoverable until
        // Lafairé's handover, after a real capture.
        private static string CaptureCriterion(int monster, int item, string criterion)
            => monster == 2917 && item == 34132 ? "Qa=592&Qo>3828&Qo<3932&PO!34132" : AsCarried(criterion);

        public static async Task<int?> FightEndedAsync(GameSession session, FightInstance fight, bool won)
        {
            if (!won || fight.SoulStoneFight == true) return null;
            using var context = SessionContext.Push(session);
            long who = session.CharacterId;
            var me = fight.Buscar(who);
            if (me == null || me.IsMonster || me.EsInvocado || me.IsCompanion || fight.Gone.Contains(who)) return null;

            var stone = Equipment.InSlot(session, SoulCapture.Slot);
            if (stone == null) return null;
            var (maxLevel, chance) = SoulCapture.PowerOf(stone.Effects);
            if (maxLevel <= 0) return null;

            long roleplayMap = fight.RoleplayMapId != 0 ? fight.RoleplayMapId : fight.MapId;
            var dungeon = DungeonHandler.IsBossRoom(roleplayMap) ? DungeonManager.OfRoom(roleplayMap) : null;
            var bossIds = dungeon?.Bosses ?? [];
            var beaten = fight.Rojo.Where(m => m.BeatenAsGroupMember && !m.EsIlusion && m.MonsterId > 0).ToList();
            var souls = beaten
                .Select(m => new SoulCapture.Soul(m.MonsterId, m.GradeIndex + 1, m.Level,
                    Archimonsters.Is(m.MonsterId), bossIds.Contains(m.MonsterId)))
                .ToList();
            if (souls.Count == 0) return null;

            bool shared = souls.Any(s => s.Archmonster);
            if (!me.Buffs.TieneEstado(SoulCapture.SeekerState)
                && (!shared || !ItemCriteria.Holds("PT=413")
                    || maxLevel != SoulCapture.MinimumPowerFor(souls.Max(s => s.Level))
                    || !fight.Aliados(who).Any(f => !f.IsMonster && !f.EsInvocado && !f.IsCompanion
                        && !fight.Gone.Contains(f.Id) && f.Buffs.TieneEstado(SoulCapture.SeekerState))))
                return null;

            int questItem = HordemonSoul(souls, maxLevel, me.Buffs.TieneEstado(SoulCapture.SeekerState),
                DatabaseManager.GetMonsterSouls, (monster, criterion) =>
                    FightHandler.SeLoLleva(session, fight, AsCarried(criterion), monsterId: monster));
            if (questItem == 0 && !souls.Any(s => s.Guardian || s.Archmonster))
                questItem = BanditSoul(souls, me.Buffs.TieneEstado(SoulCapture.SeekerState),
                    DatabaseManager.GetMonsterSouls, (monster, criterion) =>
                        FightHandler.SeLoLleva(session, fight, AsCarried(criterion), monsterId: monster), _dice);
            // Hordemons and bandits keep their own rules above: a stone too weak for them is refused.
            if (questItem == 0 && !souls.Any(s => s.Guardian || s.Archmonster))
                questItem = QuestSoul(souls.Where(s => s.Monster is not (118 or 119 or 153 or (>= 3840 and <= 3843))),
                    me.Buffs.TieneEstado(SoulCapture.SeekerState), DatabaseManager.GetMonsterSouls,
                    (monster, item, criterion) =>
                        Forgemagic.TemplateOf(item)?.Type is not (SoulCapture.GuardianType or SoulCapture.ArchmonsterType)
                        && FightHandler.SeLoLleva(session, fight, CaptureCriterion(monster, item, criterion), monsterId: monster));
            var stones = SoulCapture.Capture(souls, maxLevel, AlwaysSucceeds ? 100 : chance, _dice, questItem);
            if (stones.Count == 0)
            {
                Console.WriteLine($"[Souls] {session.State.CharacterName}'s stone (level {maxLevel}) captures nothing: " +
                                  $"the strongest soul is level {souls.Max(s => s.Level)}, quest item {questItem}.");
                return null;
            }

            var full = stones.Single();
            var named = full.Souls.SelectMany(s => DatabaseManager.GetMonsterSouls(s.Monster)
                    .Select(row => (Soul: s, row.ObjectId, row.Criterion)))
                .Select(row => (row.Soul, row.Criterion, Template: Forgemagic.TemplateOf(row.ObjectId)))
                .FirstOrDefault(row => row.Template?.Type is SoulCapture.GuardianType or SoulCapture.ArchmonsterType
                    && FightHandler.SeLoLleva(session, fight, AsCarried(row.Criterion), monsterId: row.Soul.Monster));
            if (named.Template != null) full = SoulCapture.WithTemplate(full, named.Template);
            else if (questItem == 0) Console.WriteLine($"[Souls] No eligible named stone template for {string.Join(", ", souls.Select(s => s.Monster))}; " +
                                   $"using legacy stone {full.Item}.");

            if (!fight.TryClaimSoulCapture(who, shared)) return null;
            bool captured = false;
            try
            {
                if (!await ItemUseHandler.SpendOneAsync(session, stone.Uid)) return null;
                if (questItem != 0)
                {
                    if (!await Equipment.GiveAsync(session, questItem, 1)) return null;
                }
                else if (!await GrantAsync(session, full)) return null;
                captured = true;
            }
            finally
            {
                if (!captured) fight.ReleaseSoulCapture(who);
            }

            // Legacy inventories can still have another occupant or a stack in the slot.
            // The equipment path evicts those occupants and equips exactly one stone.
            var replacement = Equipment.All(session).FirstOrDefault(i => i.Template == stone.Template
                    && i.Position == Equipment.Bag && i.Quantity > 0)
                ?? Equipment.All(session).FirstOrDefault(i => i.Template == stone.Template
                    && i.Position == SoulCapture.Slot && i.Quantity > 0);
            if (replacement != null)
            {
                if (!await EquipmentHandler.MoveItemAsync(session, replacement.Uid, SoulCapture.Slot, sheet: false))
                    Console.WriteLine($"[Souls] Could not equip replacement empty soul stone {replacement.Uid}.");
                else Console.WriteLine($"[Souls] Equipped replacement empty soul stone {stone.Template}.");
            }
            else Console.WriteLine($"[Souls] No replacement empty soul stone {stone.Template} available.");

            if (questItem != 0)
            {
                await Quests.OnGatheredAsync(session, questItem, roleplayMap);
                Console.WriteLine($"[Souls] Captured one quest soul for item {questItem}.");
                return questItem;
            }

            foreach (var monster in full.Souls.Select(s => s.Monster).Distinct())
                foreach (var (item, criterion) in DatabaseManager.GetMonsterSouls(monster))
                {
                    if (criterion.Length == 0) continue;
                    if (Forgemagic.TemplateOf(item)?.Type is SoulCapture.GuardianType or SoulCapture.ArchmonsterType) continue;
                    var captureCriterion = CaptureCriterion(monster, item, criterion);
                    if (!FightHandler.SeLoLleva(session, fight, captureCriterion, monsterId: monster)) continue;
                    if (await Equipment.GiveAsync(session, item, 1))
                    {
                        await Quests.OnGatheredAsync(session, item,
                            fight.RoleplayMapId != 0 ? fight.RoleplayMapId : fight.MapId);
                        Console.WriteLine($"[Souls] {session.State.CharacterName}'s capture of monster {monster} yields item {item}.");
                    }
                }
            Console.WriteLine($"[Souls] {session.State.CharacterName} captures {full.Souls.Count} soul(s) in 1 stone ({full.Item}).");
            return full.Item;
        }

        /// <summary>Starts an arena fight from captured dungeon-boss souls, never from archmonsters.</summary>
        public static async Task<bool> TryReleaseAsync(GameSession session, Equipment.Item item)
        {
            var effects = item.Effects.Where(SoulCapture.IsSoulEffect).ToList();
            if (effects.Count == 0) return false;

            var released = new List<(int Monster, int Grade)>();
            foreach (var effect in effects)
            {
                long monster = SoulCapture.MonsterOf(effect);
                int grade = SoulCapture.GradeOf(effect);
                if (monster <= 0 || monster > int.MaxValue || grade == 0
                    || Archimonsters.Is((int)monster) || !DungeonManager.IsBoss((int)monster))
                {
                    Console.WriteLine($"[Souls] {session.State.CharacterName} cannot release soul stone {item.Template}: " +
                                      "it contains something other than dungeon bosses.");
                    return true;
                }
                released.Add(((int)monster, grade));
            }

            if (!MapManager.IsArena(session.MapId))
            {
                Console.WriteLine($"[Souls] {session.State.CharacterName} can release soul stone {item.Template} only in an arena.");
                return true;
            }
            if (MobSpawnManager.ComposeOffMap(released) is not { } foes) return true;
            if (!await ItemUseHandler.SpendOneAsync(session, item.Uid)) return true;

            await FightHandler.InitiateFightFromMobCollision(session, foes, session.MapId,
                arenaMapId: session.MapId, soulStoneFight: true);
            return true;
        }

        /// <summary>
        /// A soul's criterion with «Qo!X» on an objective that wants an item brought (type 3) read as
        /// that item not carried yet. The eight soul rows that use it all pair it with «Qo&lt;X» on the
        /// same objective -- «Qa=1951&amp;Qo&gt;13679&amp;Qo!13680&amp;Qo&lt;13680», 13680 being «bring
        /// 34209 to Jauel», in the same step as 13679 --, so read as «not in hand» it could never hold
        /// while the objective is shown, and the quest asks for the soul right then. Read this way it
        /// is the «PO!» guard the other soul rows carry («Qs=903&amp;Qo&lt;2677&amp;PO!34236»): one soul.
        /// The crafts of quest items read their «craftFeasibleCriterion» the same way (WorkshopHandler).
        /// </summary>
        internal static string AsCarried(string criterion)
            => System.Text.RegularExpressions.Regex.Replace(criterion, @"Qo!(\d+)", m =>
            {
                var objective = Quests.Book?.Objective(int.Parse(m.Groups[1].Value));
                return objective is { TypeId: 3 } && objective.Parameters.Count >= 2
                       && (objective.Parameters.Count < 3 || objective.Parameters[2] <= 1)
                    ? "PO!" + objective.Parameters[1]
                    : m.Value;
            });

        /// <summary>A full stone into the bag, with its souls, and the «you have gained» line.</summary>
        public static async Task<bool> GrantAsync(GameSession session, SoulCapture.Stone full)
        {
            using var context = SessionContext.Push(session);
            var item = Equipment.Create(session, full.Item, 1, full.Effects);
            if (item == null)
            {
                Console.WriteLine($"[Souls] Could not add captured soul stone {full.Item} to the inventory.");
                return false;
            }
            await session.SendAsync(new ObjectAddedEvent(ObjectOrigin.OriginUndefined,
                InventoryMessages.FromCatalogue.InventoryItem(item, session.State.Language)));
            await session.SendAsync(InfoMessages.ItemChange(InfoMessages.ItemGained, 1, full.Item));
            return true;
        }
    }
}
