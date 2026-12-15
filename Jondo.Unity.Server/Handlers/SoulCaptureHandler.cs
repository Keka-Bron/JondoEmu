using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// Soul capture at the end of a won fight (Managers.SoulCapture): whoever still carries «Buscador
    /// de almas» and wears an empty soul stone has it spent, and gets the beaten group's souls in
    /// full stones, each told as an item gained.
    /// </summary>
    public static class SoulCaptureHandler
    {
        private static readonly Random _dice = new();

        /// <summary>
        /// Set by the test route «capture»: every capture roll succeeds, so a harness run does not
        /// depend on luck. The stone's level limit still applies.
        /// </summary>
        internal static volatile bool AlwaysSucceeds;

        private static Task WriteAsync(NetworkStream stream, byte[] frame)
            => Jondo.Protocol.NetworkMessage.WriteFrameAsync(stream, frame);

        public static async Task FightEndedAsync(NetworkStream stream, FightInstance fight, bool won)
        {
            if (!won || fight.SoulStoneFight == true) return;
            long who = SessionContext.State.CharacterId;
            var me = fight.Buscar(who);
            if (me == null || !me.Buffs.TieneEstado(SoulCapture.SeekerState)) return;

            var stone = Equipment.InSlot(SoulCapture.Slot);
            if (stone == null) return;
            var (maxLevel, chance) = SoulCapture.PowerOf(stone.Effects);
            if (maxLevel <= 0) return;

            long roleplayMap = fight.RoleplayMapId != 0 ? fight.RoleplayMapId : fight.MapId;
            var dungeon = DungeonHandler.IsBossRoom(roleplayMap) ? DungeonManager.OfRoom(roleplayMap) : null;
            var bossIds = dungeon?.Bosses ?? [];
            var beaten = fight.Rojo.Where(m => m.BeatenAsGroupMember && m.MonsterId > 0).ToList();
            var souls = beaten
                .Where(m => Archimonsters.Is(m.MonsterId) || bossIds.Contains(m.MonsterId))
                .Select(m => new SoulCapture.Soul(m.MonsterId, m.GradeIndex + 1, m.Level,
                    Archimonsters.Is(m.MonsterId), bossIds.Contains(m.MonsterId)))
                .ToList();
            if (souls.Count == 0) return;

            var stones = SoulCapture.Capture(souls, maxLevel, AlwaysSucceeds ? 100 : chance, _dice);
            if (stones.Count == 0)
            {
                Console.WriteLine($"[Souls] {SessionContext.State.CharacterName}'s stone (level {maxLevel}) captures nothing: " +
                                  $"the strongest soul is level {souls.Max(s => s.Level)}.");
                return;
            }

            if (!await ItemUseHandler.SpendOneAsync(SessionContext.Current, stone.Uid)) return;
            foreach (var full in stones) await GrantAsync(stream, full);
            foreach (var monster in souls.Select(s => s.Monster).Distinct())
                foreach (var (item, criterion) in DatabaseManager.GetMonsterSouls(monster))
                {
                    // Only the souls the client's data puts a condition on: the quests' (the
                    // plants of 1951, the four of 328...). The 306 without one stay unhanded until
                    // what they are for is known.
                    if (criterion.Length == 0) continue;
                    if (!FightHandler.SeLoLleva(fight, AsCarried(criterion), monsterId: monster)) continue;
                    if (await Equipment.GiveAsync(SessionContext.Current, item, 1))
                        Console.WriteLine($"[Souls] {SessionContext.State.CharacterName}'s capture of monster {monster} yields item {item}.");
                }
            Console.WriteLine($"[Souls] {SessionContext.State.CharacterName} captures {souls.Count} soul(s) in {stones.Count} stone(s).");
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

            await FightHandler.InitiateFightFromMobCollision(session.Stream, foes, session.MapId,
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
        public static async Task<bool> GrantAsync(NetworkStream stream, SoulCapture.Stone full)
        {
            var item = Equipment.Create(full.Item, 1, full.Effects);
            if (item == null) return false;
            await WriteAsync(stream, ConnectionProtocol.Push(Op.Iua, ConnectionProtocol.BuildItemArrived(3,
                new HavenBagStore.StoredItem
                {
                    Uid = item.Uid,
                    Gid = full.Item,
                    Quantity = 1,
                    Effects = Forgemagic.Serialize(full.Effects),
                })));
            await WriteAsync(stream, ConnectionProtocol.Push(Op.Lqn,
                ConnectionProtocol.BuildSystemMessage(InfoMessages.ItemGained, "1", full.Item.ToString())));
            return true;
        }
    }
}
