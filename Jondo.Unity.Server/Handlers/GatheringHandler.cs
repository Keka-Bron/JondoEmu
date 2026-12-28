using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.ServerMods;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// Gathering: reaping wheat, felling an ash, fishing, mining.
    ///
    /// ─── The cycle, measured in four captures ───────────────────────────────────────────────
    ///
    /// The client sends ONE single <c>iwo</c> and does not speak again. Everything else is put by
    /// the server, in two bursts separated by exactly three seconds:
    ///
    ///   at once      iwf  the resource goes to «in use»
    ///                iwm  it is declared again with the skill no longer clickable
    ///                iwn  the gesture starts, with its duration
    ///   after 3 s    iwi  the gesture is over
    ///                iua or ivj  the item: iua if it is a new stack, ivj if you already had it
    ///                iun  the pods
    ///                itn  how much was gathered
    ///                irq  the profession experience
    ///                iwf  the resource is left exhausted
    ///                iwm  and it is declared one last time, switched off
    ///
    /// The three seconds are not a round number chosen by us: the <c>iwn</c> sends them in its field
    /// 3 as 30 tenths, and the real time between that message and the <c>iwi</c> measured 2,987,
    /// 2,996, 2,999, 3,008, 3,038, 3,064 and 3,091 milliseconds in the seven captured gatherings.
    ///
    /// ─── How much is gathered ───────────────────────────────────────────────────────────────
    ///
    /// This is NOT in the client. It was looked for in skills.json (sixteen fields, none of
    /// quantity), in InteractivesDataRoot (only id and name), in JobsDataRoot (four fields) and in
    /// CollectablesDataRoot (which is about pets). It is a server rule, like the zaap's cost.
    ///
    /// But the captures leave six measurements, and a simple rule fits all six:
    ///
    ///   Ash wood          resource level   1, profession 200  ->  20, 17, 14
    ///   Pike              resource level  80, profession 200  ->  13, 12
    ///   Perch             resource level 120, profession 200  ->   8
    ///   Wheat             resource level   1, profession   1  ->   4
    ///
    ///   ceiling = max(4, 1 + (profession level − resource level) / 10)
    ///
    /// which gives 20.9 · 13 · 9 · 4, and what is observed always falls between 70 % of that ceiling
    /// and the ceiling. So a number is drawn in that range. It goes up with the profession's level
    /// and down with how demanding the resource is, which is what is seen in the game.
    ///
    /// ─── What is needed to gather ───────────────────────────────────────────────────────────
    ///
    /// A high enough profession level. A level 10 fisherman does not get a perch, which asks for 120,
    /// and here he is not even allowed to try: he is told in the chat and the resource is not
    /// touched. Levels go up by themselves when gathering, and on going up more units are gathered by
    /// the formula above.
    /// </summary>
    public static class GatheringHandler
    {
        /// <summary>The least that is gathered, as a percentage of the ceiling.</summary>
        private const int FloorPercent = 70;

        /// <summary>The ceiling's floor: it does not go below this even with a freshly started profession.</summary>
        private const int MinimumYield = 4;

        /// <summary>
        /// The randomness of the quantity. It is seeded per character and element so that two players
        /// reaping at the same time do not get the same, but without depending on a shared static.
        /// </summary>
        [ThreadStatic] private static Random? _random;

        private static Random Dice => _random ??= new Random();

        /// <summary>The ceiling of units for a profession of this level on this resource.</summary>
        public static int Ceiling(int jobLevel, int resourceLevel)
            => Math.Max(MinimumYield, 1 + (jobLevel - resourceLevel) / 10);

        /// <summary>How much is gathered this time.</summary>
        public static int Roll(int jobLevel, int resourceLevel)
        {
            int techo = Ceiling(jobLevel, resourceLevel);
            int suelo = Math.Max(1, techo * FloorPercent / 100);
            return Dice.Next(suelo, techo + 1);
        }

        /// <summary>
        /// The client has clicked a resource.
        ///
        /// The gesture lasts three seconds and during them the player can leave, so the second burst is
        /// sent from a separate task that first checks he is still where he was. The network thread is
        /// not blocked: blocking it would leave the player unable even to walk.
        /// </summary>
        public static async Task GatherAsync(GameSession session, int elementId, int skillId, int instance)
        {
            if (await StartAsync(session, session, elementId, skillId, instance) is { } started)
                _ = FinishAsync(session, session, started.Harvest, instance, started.JobLevel);
        }

        /// <summary>
        /// A character with no client of his own gathers beside his controller, by the same rules. The turn
        /// taken is the controller's: whatever moves, saves or lets go of the companions holds it too.
        /// </summary>
        internal static async Task<HarvestResult> GatherForAsync(GameSession controller, GameSession follower, int elementId,
                                                                 CancellationToken stop)
        {
            int instance = Interactives.SkillInstanceOf(elementId);
            (Resources.Harvest Harvest, int JobLevel)? started;
            using (await controller.EnterTurnAsync())
            {
                if (stop.IsCancellationRequested) return HarvestResult.Cancelled;
                if (!CanGatherBeside(controller, follower) || !Resources.TryGet(follower.MapId, elementId, out var resource))
                    return HarvestResult.Unavailable;
                started = await StartAsync(follower, controller, elementId, resource.SkillId, instance);
            }
            if (started is not { } harvest) return HarvestResult.Unavailable;
            return await FinishAsync(follower, controller, harvest.Harvest, instance, harvest.JobLevel, stop)
                ? HarvestResult.Harvested : HarvestResult.Cancelled;
        }

        private static bool CanGatherBeside(GameSession controller, GameSession follower)
            => controller.IsInWorld && controller.MapId == follower.MapId
               && !controller.State.IsInFight && !follower.State.IsInFight;

        /// <param name="player">Whose client shows it: the gatherer's own, or his controller's.</param>
        private static async Task<(Resources.Harvest Harvest, int JobLevel)?> StartAsync(GameSession session, GameSession player,
            int elementId, int skillId, int instance)
        {
            using var context = SessionContext.Push(session);
            long mapId = session.MapId;
            if (!Resources.TryGet(mapId, elementId, out var resource) || resource.SkillId != skillId)
            {
                Console.WriteLine($"[Jobs] Unknown resource: map {mapId}, element {elementId}.");
                return null;
            }

            // The level has already been filtered by the jss: a resource beyond him reaches him with
            // the skill switched off and the client does not even let him click it, the same as if it
            // were exhausted. This is the safety net in case an iwo arrives anyway, and it answers
            // with the message the client itself has for this -- «No tienes el nivel de oficio
            // necesario» -- and not with a chat line, which would go out on the general channel.
            int jobLevel = SessionContext.State.JobLevel(resource.JobId);
            if (jobLevel < resource.LevelMin)
            {
                await session.SendAsync(new Game.TextInformationEvent(Game.TextInformationType.TextInformationError, InfoMessages.JobLevelTooLow, []));

                Console.WriteLine($"[Jobs] Job {resource.JobId} level {jobLevel} does not reach " +
                                  $"{resource.LevelMin}; element {elementId} is not gathered. " +
                                  $"They are told: «{InfoMessages.Text(InfoMessages.Warning, InfoMessages.JobLevelTooLow)}»");
                return null;
            }

            // One click on a resource nobody can get to walks the player to the nearest free cell and the
            // client asks all the same: a fish was caught from twenty-five cells away.
            if (!InReach(session.State.CellId, resource))
            {
                await session.SendAsync(new Game.InteractiveUseErrorEvent(elementId));
                Console.WriteLine($"[Jobs] Resource {elementId} on map {mapId}, cell {resource.Cell}, is out of " +
                                  $"reach from cell {session.State.CellId}.");
                return null;
            }

            if (session.State.Harvest != null || Resources.TryHold(resource, session.CharacterId) is not { } harvest)
            {
                // One of his own companions was first: his client offered it to both, and unanswered it would wait
                // for ever on the use it asked for.
                if (session.State.Harvest == null && CompanionSessions.Of(session.CharacterId)
                        .Any(c => ((GameSession)c.Session).State.Harvest?.Resource.StateKey == resource.StateKey))
                    await session.SendAsync(new Game.InteractiveUseErrorEvent(elementId));
                Console.WriteLine($"[Jobs] Resource {elementId} on map {mapId} is not available.");
                return null;
            }

            harvest.Instance = instance;
            session.State.Harvest = harvest;
            try
            {
                await ShowStateAsync(session, resource, instance, ResourceState.Busy);
                await TellTheMapAsync(session, resource, instance);
                await player.SendAsync(new Game.InteractiveUsedEvent(false, elementId, Resources.GatherTenths, skillId, harvest.CharacterId));
                return (harvest, jobLevel);
            }
            catch
            {
                session.State.CancelHarvest();
                throw;
            }
        }

        /// <summary>
        /// Whether a resource can be gathered from a cell: no further than its skill's own «range» in the client's
        /// skills, ten cells for fishing and one for nearly everything else. A diagonal step counts one, so a player
        /// who stops at the corner of a resource still gathers it. A skill the catalogue lacks sets no limit.
        ///
        /// A neighbour's resource drawn over this map's border (the top of a tree growing on the map below) is
        /// measured where it stands, its home cell on that map's grid laid next to this one's, not at the cell the
        /// client clamped it to (559 for a map below, whatever the column). From the edge it hangs over, a tree
        /// just past it is in reach; one growing in the middle of the next map is not.
        /// </summary>
        internal static bool InReach(int cell, Resources.Resource resource)
        {
            if (!SkillManager.TryGet(resource.SkillId, out var skill)) return true;
            var (x, y) = Jondo.Unity.World.Maps.MapGeometry.CellToPoint(cell);
            var (rx, ry) = Jondo.Unity.World.Maps.MapGeometry.CellToPoint(resource.IsCopy ? resource.HomeCell : resource.Cell);
            if (x == int.MinValue || rx == int.MinValue) return false;
            var (dx, dy) = MapOffset(resource.HomeDx, resource.HomeDy);
            return Math.Max(Math.Abs((long)x - rx - dx), Math.Abs((long)y - ry - dy)) <= Math.Max(1, skill.Range)
                || GuildRaidSaltDeposits.OnBank(resource, cell);
        }

        /// <summary>
        /// Where the grid of the map so many maps right and down starts, in this map's point coordinates
        /// (<see cref="Jondo.Unity.World.Maps.MapGeometry.CellToPoint"/>: x = column + (row + 1) / 2,
        /// y = column - row / 2). A map is 14 columns across and 40 rows down: one to the right adds 14 to both,
        /// one below adds 20 to x and takes 20 from y.
        /// </summary>
        internal static (int X, int Y) MapOffset(int across, int down)
        {
            const int width = Jondo.Unity.World.Maps.MapGeometry.MapWidth;
            const int half = Jondo.Unity.World.Maps.MapGeometry.MapHeight / 2;
            return (width * across + half * down, width * across - half * down);
        }

        /// <summary>
        /// Whoever leaves in the middle of gathering (another character taken in hand, the way back to the
        /// character list, a connection gone) gets nothing and the resource is whole again at once. Moving away
        /// cancels it that way, but these leave the client and the map as they are, so both are told here: the one
        /// who gathered that the use is over, everybody that the resource is free.
        /// </summary>
        /// <param name="session">The one gathering.</param>
        /// <param name="tellHimself">False for a connection that is gone.</param>
        internal static async Task StopAsync(GameSession session, bool tellHimself = true)
        {
            if (session.State.Harvest is not { } harvest) return;
            var resource = harvest.Resource;
            session.State.CancelHarvest();
            using var context = SessionContext.Push(session);
            try
            {
                if (tellHimself) await session.SendAsync(InteractiveUseMessages.Ended(resource.ElementId));
                // A quest's site is not one of the map's resources: it declares itself.
                if (!Resources.Is(resource.MapId, resource.ElementId))
                {
                    await QuestHarvests.PublishAsync(resource.MapId, resource.ElementId);
                    return;
                }
                if (tellHimself) await ShowStateAsync(session, resource, harvest.Instance, ResourceState.Full);
                await TellTheMapAsync(session, resource, harvest.Instance);
            }
            catch (Exception ex) { Console.WriteLine($"[Jobs] Element {resource.ElementId} was freed but not announced: {ex.Message}"); }
        }

        // A map transfer must close the client's use before discarding the source map.
        // Clearing the reservation first also makes its delayed completion a no-op.
        internal static async Task CancelAsync(GameSession session)
        {
            if (session.State.Harvest is not { } harvest) return;
            session.State.CancelHarvest();
            await session.SendAsync(InteractiveUseMessages.Ended(harvest.Resource.ElementId));
        }

        /// <summary>
        /// A resource let go by a session that stays on its map, played now by another character: it is shown whole to
        /// everybody there, that client included, by the job of whoever plays it.
        /// </summary>
        internal static async Task ShowReleasedAsync(GameSession session, Resources.Resource resource)
        {
            int instance = Interactives.SkillInstanceOf(resource.ElementId);
            using var context = SessionContext.Push(session);
            if (session.MapId == resource.MapId)
                await ShowStateAsync(session, resource, instance, Resources.StateOf(resource.MapId, resource.ElementId));
            await TellTheMapAsync(session, resource, instance);
        }

        internal static long ExperienceFor(Resources.Resource r, int age, long character = 0) => ServerSettings.WithBonus(
            Managers.Almanax.WithBonus(Managers.Almanax.BonusType.JobExperience,
                ResourceAges.Experience(JobExperience.ForGathering(r.LevelMin), age),
                Managers.Almanax.Where.AtWork(r.JobId, r.SkillId)), ServerSettings.Current.JobExperienceBonusPercent + Managers.OsatopiaSeason.JobPercent(character));

        private static async Task ShowStateAsync(GameSession session, Resources.Resource r, int instance, ResourceState state)
        {
            bool usable = state == ResourceState.Full && session.State.JobLevel(r.JobId) >= r.LevelMin;
            await session.SendAsync(new Game.StatedElementUpdatedEvent(new(r.ElementId, r.Cell, (int)state, false)));
            await session.SendAsync(new Game.InteractiveElementUpdatedEvent(MapInteractiveMessages.Declaration(r.ElementId,
                r.Type, [new(r.SkillId, instance, null)], usable, state == ResourceState.Depleted ? null : Resources.AgeBonusOf(r.MapId, r.ElementId))));
        }

        /// <summary>
        /// The others on the resource's map see what became of it: busy while it is being gathered, then taken, or
        /// whole again. A resource is one for everybody (Resources keeps a single state), so a player who stood there
        /// before still saw it whole and could not gather it. Whether it can be gathered depends on each one's job.
        /// </summary>
        private static async Task TellTheMapAsync(GameSession harvester, Resources.Resource r, int instance)
        {
            // A tree hanging over a neighbour's border is drawn there too, and it is the same tree.
            foreach (var same in Resources.SameOnMaps(r))
                await TellAsync(SessionRegistry.OnMap(same.MapId).Where(s => s != harvester).ToList(), same, instance);
        }

        private static async Task TellAsync(IReadOnlyList<GameSession> viewers, Resources.Resource r, int instance)
        {
            var state = Resources.StateOf(r.MapId, r.ElementId);
            // And those who see the map from one next to it (the open world).
            await OpenWorldView.ForwardAsync(r.MapId, new Game.StatedElementUpdatedEvent(new(r.ElementId, r.Cell, (int)state, false)));
            if (viewers.Count == 0) return;
            await SessionRegistry.SendToAsync(viewers, async viewer =>
            {
                using var scope = SessionContext.Push(viewer);
                await ShowStateAsync(viewer, r, instance, state);
            });
        }

        /// <summary>
        /// When it grows back, everybody on the map sees it whole again, the one who gathered it too: the state was
        /// only checked on asking, so it stayed taken on their screens until the map was loaded again. A haven bag's
        /// resource is left out: every bag of a theme shares the map, and who stands in which bag is the owner's.
        /// </summary>
        private static async Task TellRegrowthAsync(Resources.Resource r, int instance)
        {
            try
            {
                if (Merkasako.IsHavenBag(r.MapId) || Resources.RegrowsAt(r.MapId, r.ElementId) is not { } at) return;
                var wait = at - DateTime.UtcNow;
                if (wait > TimeSpan.Zero) await Task.Delay(wait + TimeSpan.FromMilliseconds(50));
                if (!Resources.Regrown(r.MapId, r.ElementId, at)) return;
                foreach (var same in Resources.SameOnMaps(r))
                    await TellAsync(SessionRegistry.OnMap(same.MapId), same, instance);
                await CriterionActors.CropChangedAsync(r, harvested: false);
            }
            catch (Exception ex) { Console.WriteLine($"[Jobs] Element {r.ElementId} grew back unannounced: {ex.Message}"); }
        }

        /// <summary>The second batch, three seconds later.</summary>
        /// <remarks>
        /// The end of a companion's gesture is not sent to his controller: the client takes any end of a use
        /// for its own character's, and would cut short what he is doing. The gesture carries its duration.
        /// </remarks>
        /// <returns>Whether the resource was gathered.</returns>
        private static async Task<bool> FinishAsync(GameSession session, GameSession player, Resources.Harvest harvest, int instance,
                                                    int jobLevel, CancellationToken stop = default)
        {
            bool gathered = false;
            var resource = harvest.Resource;
            int skillId = resource.SkillId;
            // Cancelled, it ends at once; the resource is let go below, with the turn held.
            await Task.WhenAny(Task.Delay(Resources.GatherTenths * 100, stop));
            using var context = SessionContext.Push(session);
            using var turn = await player.EnterTurnAsync();
            if (stop.IsCancellationRequested || (player != session && !CanGatherBeside(player, session))) session.State.CancelHarvest();
            // Left before it was over (another map, logged out): the others see it whole again once the time is up,
            // unless someone has taken it since, still at it or done (and the map was told so then).
            if (session.State.Harvest != harvest)
            {
                if (Resources.StateOf(resource.MapId, resource.ElementId) == ResourceState.Full) await TellTheMapAsync(session, resource, instance);
                return false;
            }
            try
            {
                if (session.MapId != resource.MapId || session.CharacterId != harvest.CharacterId || !player.IsInWorld) return false;
                // Read before it is spent, which takes it back to nothing.
                int age = Resources.AgeBonusOf(resource.MapId, resource.ElementId) ?? 0;
                long awardXp = ExperienceFor(resource, age, session.CharacterId);
                if (session.State.JobLevel(resource.JobId) < resource.LevelMin)
                {
                    await session.SendAsync(InteractiveUseMessages.Ended(resource.ElementId));
                    await ShowStateAsync(session, resource, instance, ResourceState.Full);
                    return false;
                }

                // A Gigalodón salt deposit gives its one salt to the raid's pool, not to the bag.
                bool deposit = GuildRaidSaltDeposits.IsDeposit(resource);
                int cuantos = deposit ? GuildRaidSaltDeposits.SaltPerDeposit
                    : resource.Yield > 0 ? resource.Yield : ResourceAges.Quantity(Roll(jobLevel, resource.LevelMin), age);
                // Today's Almanax may make the harvest bigger: «La cantidad de mineral que consigan los
                // mineros ... aumentará en un 100%» (type 7, by job or by skill).
                if (!deposit && resource.Yield == 0)
                    cuantos = (int)Managers.Almanax.WithBonus(Managers.Almanax.BonusType.HarvestQuantity, cuantos,
                        Managers.Almanax.Where.AtWork(resource.JobId, skillId));
                long characterId = SessionContext.State.CharacterId;

                await session.SendAsync(InteractiveUseMessages.Ended(resource.ElementId));
                // Commit ownership before crediting anything. A failed notification must never
                // make an already credited resource harvestable again.
                if (!Resources.Spend(harvest)) return false;
                gathered = true;
                _ = TellRegrowthAsync(resource, instance);

                if (deposit)
                {
                    GuildRaidSaltDeposits.IntoThePool(characterId, cuantos);
                    await session.SendAsync(new Game.ObtainedItemEvent(resource.ItemId, cuantos));
                    await GuildRaidHandler.TellRunningStateAsync(characterId);
                    await ShowStateAsync(session, resource, instance, ResourceState.Depleted);
                    Console.WriteLine($"[Raids] {characterId} gathers {cuantos} salt into the raid's pool, map {resource.MapId}.");
                    return true;
                }

                // Into the inventory of whoever gathered it, and into the database, otherwise it is lost
                // on logging out.
                var item = DatabaseManager.AddItemToInventory(characterId, resource.ItemId, cuantos);
                bool pilaNueva = item.Quantity == cuantos;

                // Full inventory refreshes (including workshops) read Equipment, while other
                // handlers read the session inventory. Keep both in step with the stored total.
                SessionContext.State.SetInventory(DatabaseManager.LoadInventory(characterId));
                Equipment.Remove(session, item.Uid, int.MaxValue);
                Equipment.Add(session, item.Uid, item.ItemId, item.Quantity, item.Position, item.RawEffects);
                await CriterionActors.CropChangedAsync(resource, harvested: true);

                if (pilaNueva)
                {
                    await session.SendAsync(new Game.ObjectAddedEvent(Game.ObjectOrigin.OriginUndefined,
                        InventoryMessages.FromCatalogue.InventoryItem(session.State.EquipmentItems[item.Uid])));
                }
                else
                {
                    await session.SendAsync(new Game.ObjectQuantityEvent(Game.ObjectOrigin.OriginUndefined,
                        new(checked((int)item.Uid), item.Quantity), []));
                }

                await session.SendAsync(new Game.InventoryWeightEvent(checked((int)ConnectionProtocol.Carried(session.State)),
                    checked((int)ConnectionProtocol.Capacity(session.State))));
                await session.SendAsync(new Game.ObtainedItemEvent(resource.ItemId, cuantos));

                // The base job has no level (WorkshopHandler.BaseJob): what needs no profession teaches none.
                bool teaches = resource.JobId != WorkshopHandler.BaseJob;
                bool subeNivel = false;
                int nivel = jobLevel;
                long total = 0;
                if (teaches)
                {
                    subeNivel = SessionContext.State.AddJobExperience(resource.JobId, awardXp, out total, out nivel);
                    var (accountId, serverId) = WorkshopHandler.JobOwnerOf(session);
                    long saved = DatabaseManager.SaveJobExperience(accountId, serverId, resource.JobId, total, allowDecrease: false);
                    if (saved > total)
                    {
                        int newLevel = JobExperience.LevelOf(saved);
                        subeNivel |= newLevel > nivel;
                        nivel = newLevel;
                        total = saved;
                        SessionContext.State.Jobs[resource.JobId] = new JobExperience.Progress
                        {
                            JobId = resource.JobId,
                            Experience = total,
                        };
                    }
                }

                // The new level goes before the experience, as the wheat that took the farmer to
                // level 2 sends it: isz, then irq.
                if (subeNivel) await WorkshopHandler.SendLevelUpAsync(session, resource.JobId, nivel);

                if (teaches)
                {
                    await session.SendAsync(new Game.JobExperiencesUpdateEvent([new(resource.JobId, JobExperience.Next(nivel),
                        nivel, JobExperience.Floor(nivel), total)]));
                    await WorkshopHandler.SyncJobExperienceAsync(session, [(resource.JobId, total)]);
                }

                // The job achievements: "Alcanzar el nivel 10 en 1 oficio" and its kind.
                if (subeNivel) await Managers.Achievements.AfterJobLevelAsync(session);

                await ShowStateAsync(session, resource, instance, ResourceState.Depleted);

                // What a quest makes the gathering give besides (HarvestDrops): the contaminated
                // samples of «Crisis sanitaria».
                await Managers.HarvestDrops.OnGatheredAsync(session, resource.ItemId, resource.MapId);

                // A quest that asked for this gathering here (the tutorial's jobs room).
                await Managers.Quests.OnGatheredAsync(session, resource.ItemId, resource.MapId);

                // And maybe the resource's protector, which attacks there and then (ResourceProtectors).
                using (SessionContext.Push(player))
                    await ResourceProtectors.MayComeOutAsync(player.Stream, resource.ItemId, nivel);

                Console.WriteLine($"[Jobs] Job {resource.JobId}: {cuantos} of {resource.ItemId}, " +
                                  $"+{(teaches ? awardXp : 0)} exp, level {nivel}" +
                                  (subeNivel ? " (level up!)" : "") + $", map {resource.MapId}.");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Jobs] Gathering was cut short: {ex.Message}");
            }
            finally
            {
                session.State.CancelHarvest();
                // What the others on the map now see of it: taken, or whole again when the harvest stopped.
                try { await TellTheMapAsync(session, resource, instance); }
                catch (Exception ex) { Console.WriteLine($"[Jobs] The map was not told of element {resource.ElementId}: {ex.Message}"); }
            }
            return gathered;
        }
    }
}
