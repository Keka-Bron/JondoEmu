using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Unity.Server.Mods;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.ServerMods;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using static Jondo.Unity.Server.Network.NetworkEnvelope;
using static Jondo.Protocol.NetworkMessage;
using Jondo.Unity.Protocol;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Handlers
{
    public static partial class FightHandler
    {
        private static ConcurrentDictionary<long, FightInstance> _activeFights = new ConcurrentDictionary<long, FightInstance>();
        private static long _nextFightId = 1000;

        /// <summary>How many fights are open right now. The server window draws it.</summary>
        public static int CombatesEnCurso => _activeFights.Count;

        /// <summary>Iop's Bond (French) / Jump: its movement follows the cast animation.</summary>
        internal const int BondSpell = 13107;

        /// <summary>
        /// How long the client gets to show Bond's jump before the teleport lands. The cast frame
        /// starts the animation; without this pause the movement arrives in the same sequence and
        /// can cut it off. This is the test value for that hypothesis, not a measured duration.
        /// </summary>
        internal const int BondAnimationMilliseconds = 500;
        /// <summary>
        /// Whether a quest's fight is played alone (Keka-Bron/JondoEmu#209): when it says so
        /// (<paramref name="solo"/> true), or, saying nothing (null), when its board places one
        /// player only. Caporale Mynerve's tower top (153356292) flags a single cell on the players'
        /// side, and «Le combat se lance et s'effectue seul» (Dofus pour les noobs, «Mise à
        /// l'épreuve»); of the 448 fights of npc_fights.json, the 20 on such a board are all solo
        /// by the guides. False for any other fight.
        /// </summary>
        /// <param name="board">
        /// The map whose placement says it: the arena the fight names, or else the one it starts
        /// on -- not the arena the server picks for it, which flags none (Mynerve's is 153885696).
        /// </param>
        internal static bool PlayedAlone(bool? solo, long board)
            => solo ?? (Managers.MapPlacements.Of(board) is { } own && own.Blue.Count == 1);

        /// <summary>
        /// Used by monster attacks, aggression and scripted encounters to open their fight.
        /// Builds the FightInstance from real mob data and sends the opening; the board follows on map load.
        /// </summary>
        public static async Task InitiateFightFromMobCollision(GameSession session, MobSpawnManager.MobGroup mobGroup, long mapId,
                                                               long mobContextId = 0, FightRules rules = null,
                                                               long arenaMapId = 0,
                                                               IReadOnlyList<MobSpawnManager.MobMember>? allies = null,
                                                               bool alliesMustLive = false,
                                                               long winMapId = 0, int winCellId = 0, int winMarks = 0,
                                                               long alliesPlayedBy = 0, bool? soulStoneFight = false,
                                                               bool defeatFree = false, bool? solo = false,
                                                               long loseMapId = 0, int loseCellId = 0,
                                                               Managers.NpcFights.StartCells? startCells = null,
                                                               int loseMarks = 0, int protectedAlly = 0,
                                                               int surviveUntilRound = 0,
                                                               bool invulnerableEnemies = false, int wagerKamas = 0,
                                                               bool allowCompanion = false, int peopleCap = 0,
                                                               bool questFight = false, bool tactical = false)
        {
            var state = session.State;
            long yo = session.CharacterId;
            // In somebody else's dream only its owner starts the fights; a guest joins them.
            if (rules == null && await DreamHandler.GuestMayNotFightAsync(session)) return;
            // A soul fights nobody, nor is he attacked (Managers.Phantoms).
            if (PhantomHandler.CannotFight(yo) || EpicMode.IsDead(yo)) return;

            // A group already being fought went off the map with a kmu: it is nobody's to attack
            // a second time. Its fight is joined by its swords (kay), not by clicking the group.
            if (IsGroupFighting(mobGroup.MobId))
            {
                Program.LogDebug($"[Fight] Group {mobGroup.MobId} is already being fought; no second fight.");
                return;
            }

            // If this player had a fight left hanging from before, his is removed and only his.
            // There was an _activeFights.Clear() here: starting a fight wiped those of ALL the
            // other players on the server. The normal end of a fight already removes it by itself
            // (TryRemove further down, when sending the result), so this is just the safety net in
            // case one was left loose.
            RemovePreviousFights(yo);

            long fightId = System.Threading.Interlocked.Increment(ref _nextFightId);
            // A board the fight is sent to on purpose -- a quest's arena -- rather than the map's own.
            bool namedArena = arenaMapId > 0;
            long abyssBossArena = Managers.GuildRaidManager.AbyssBossArenaOf(mapId, mobGroup);
            if (arenaMapId <= 0) arenaMapId = abyssBossArena;
            if (arenaMapId <= 0) arenaMapId = Managers.GuildRaidGuardians.ArenaOf(mobGroup, mapId);
            if (arenaMapId <= 0) arenaMapId = MapManager.ResolveArenaMapId(mapId);
            var fight = new FightInstance(fightId, mapId, arenaMapId) { OpenerId = yo };
            // Refuse an unaffordable wager before consuming quest setup or admitting any heroes.
            if (wagerKamas != 0 && !fight.TryStake(wagerKamas, state.Kamas)) return;
            fight.SoulStoneFight = soulStoneFight;
            // The waves a quest's fight brings in by the clock (NpcFights «waves»).
            if (TakeNextWaves(yo) is { Count: > 0 } waves)
            {
                fight.TimedWaves.AddRange(waves);
                fight.NextWaveRound = FirstRound + waves[0].Turns;
            }

            // In a kanojedo the fight follows the training rulebook: no challenges, no loot and
            // the puch does not disappear on winning. The map decides -- where the master puch is --
            // and not the monster, because the bag that gets hit and the one the master composes
            // are the same creatures and it makes no difference which way you go in.
            if (Managers.Kanojedo.IsDojo(mapId)) fight.Reglas = FightRules.Entrenamiento;
            // A dream's room has the dream's clocks and no challenges.
            if (Managers.Dreams.IsDreamMap(mapId)) fight.Reglas = FightRules.EnUnSueno;
            if (rules != null) fight.Reglas = rules;

            // The group's contextual id IS its MobId, the same one that travels in the jss and the
            // jpv and the same one the client sends back when clicking it. The mobContextId parameter
            // is unnecessary since both packets hand out the same number; it stays for outside callers.
            fight.DefenderLeaderId = mobGroup.MobId;
            fight.PlayerTurn = mobGroup.PlayerTurn;

            // THE PLACEMENT CELLS COME FROM GetFightWalkable, not from the seeding filter.
            //
            // GetInnerWalkableCells is a SURFACE filter: it keeps only the cells whose twelve
            // neighbours within radius 2 are all walkable and that are far from the edge, which is
            // what is needed to place a monster group on a roleplay map and not what is needed to
            // place two teams in an arena. In arena 188752387, 2 of its 77 cells pass, and its only
            // safety net -- "if none are left, use them all" -- does not fire because 2 is not zero.
            // That gives 1 blue cell and 1 red, and the five monsters end up stacked on the same one.
            //
            // Incarnam worked by chance: there the filter leaves 0 of 65, the net fires and the 65
            // are used.
            //
            // Measured over the 15,360 maps: with the seeding filter, 7,388 stay below 8 red cells
            // and 987 are left with ONE. With GetFightWalkable, 15,354 have the 8. It is also the set
            // the rest of the fight already relies on -- moving and line of sight ask this same one --.
            //
            // The ToList copy is not cosmetic: GetFightWalkable returns MapManager's live HashSet,
            // and GeneratePlacementCells would get the map's data for good.
            //
            // Drawn anew for each fight, as the real game's change from one to the next on a map
            // (PlacementLayout), and ahead of it: the one its preview has shown (TakePlacement).
            var (attackers, defenders) = TakePlacement(mapId, arenaMapId);
            fight.SetPlacementCells(attackers, defenders);

            // A raid arena that flags its own placement is placed as its map says when the group
            // fits its side: the Reina's two cells in each of her jails, the chess's four, the
            // Gigalodón's. The guardians' arenas have one blue cell, for the guardian alone.
            if (Managers.GuildRaidStagings.PlacementOf(arenaMapId) is { } marked
                && marked.Red.Count > 0 && marked.Blue.Count >= mobGroup.Members.Count)
            {
                fight.SetPlacementCells(marked.Red, marked.Blue);
                if (arenaMapId == abyssBossArena || fight.Reglas == FightRules.GigalodonEscape)
                    fight.PeopleCap = Math.Min(marked.Red.Count, Managers.GuildRaidManager.AbyssBossPeopleCap);
            }
            // And a quest's arena that flags its own placement is placed as its map marks it, when
            // both sides fit (MapPlacements): the Laberinto de las almas puts the soulless mummy on
            // the maze's one way in and the age-old minogolem in its corner. Drawn like any other
            // map, the mummy stood halfway along the maze and the minogolem beside its only path.
            // Named by its row or the room's own, the board is placed the same: the four Riders of
            // «Entretemps, une renaissance» (2420) and the Balista of the Cra temple (2449) stand on
            // the very cells their boards flag (Dofus pour les noobs' pictures).
            else if ((namedArena || questFight) && Managers.MapPlacements.Fitting(arenaMapId, 1 + (allies?.Count ?? 0),
                                                                  mobGroup.Members.Count) is { } own)
            {
                fight.SetPlacementCells(own.Blue, own.Red);
            }

            // A board that leaves a side no cell to stand on is placed on its own walkable cells.
            var boardWalkable = MapManager.GetFightWalkable(arenaMapId);
            if (UsablePlacement(fight.BluePlacementCells, fight.RedPlacementCells, boardWalkable) is { } usable)
            {
                LogBoardWithoutPlacementOnce(arenaMapId);
                fight.SetPlacementCells(usable.Blue, usable.Red);
            }

            // A temporal anomaly's guardian is fought by four at most.
            if (Managers.AnomalyPlaces.ByRoom(mapId) != null) fight.PeopleCap = Managers.AnomalyPlaces.PeopleCap;
            if (peopleCap > 0) fight.PeopleCap = Math.Min(peopleCap, CapOf(fight));
            // A quest's fight played alone has one place per side.
            if (PlayedAlone(solo, namedArena ? arenaMapId : mapId)) fight.PeopleCap = 1;
            var policy = FightParticipants.Policy;
            var participants = policy?.SelectOpeningParticipants(yo, CapOf(fight) - 1);

            state.IsInFight = true;
            state.CurrentFightMobId = mobGroup.MobId;

            // Build the player's full stats before adding fighters to the initiative order.
            var playerFighter = BuildPlayerFighter(session, fight);
            playerFighter.CellId = fight.BluePlacementCells.FirstOrDefault();
            fight.AddPlayer(playerFighter);
            if (policy != null && participants is { Count: > 0 })
                AdmitOpeningParticipants(fight, session, policy, participants);

            // Build Monster Fighters from real MobGroup data.
            // Fighter IDs for monsters MUST be sequential negative numbers per fight (-1, -2, -3...)
            long monsterSeqId = -1;
            int redIdx = 0;

            // And the companion he wears, played by him too (FightCompanions.cs).
            if (AddCompanion(session, fight, playerFighter, monsterSeqId, allowCompanion) != null) monsterSeqId--;
            foreach (var hero in TodosLosCombatientes(fight).Where(f => _controlledCharacters.TryGetValue(f, out _)).ToArray())
                if (AddHeroCompanion(fight, hero, monsterSeqId) != null) monsterSeqId--;

            // Monsters on the player's side, played by the AI against the other side: the tutorial's
            // Master Darmas, fighter -1 before the chafers in the capture.
            // Or played by the character himself, when the fight says so: Barnabé (IsPlayedAlly).
            var besideHim = new List<Fighter>();
            foreach (var ally in allies ?? Array.Empty<MobSpawnManager.MobMember>())
            {
                var beside = BuildMonsterFighter(ally, monsterSeqId--, 0);
                if (OsatopiaSeason.Enabled)
                    PrepareOsatopiaDuel(beside, besideHim);
                besideHim.Add(beside);
                if (alliesPlayedBy != 0)
                {
                    beside.DrivenBy = alliesPlayedBy;
                    beside.IsPlayedAlly = true;
                    // In G.O. pardi ! the client controls Mel Chiow. A zero
                    // capacity greys out Arrivée de Balt Azaw even when its
                    // three-turn cooldown is over. He summons one Wa Mage.
                    if (beside.MonsterId == 3222)
                        beside.Otras[CaracteristicaDeInvocaciones] = 1;
                    beside.HechizosDeInvocado = beside.SpellIds
                        .Select(spell => (spell, Math.Max(1, beside.SpellGrades.TryGetValue(spell, out int grade) ? grade : 1)))
                        .ToList();
                }
                fight.AddPlayer(beside);
            }
            fight.AlliesMustLive = alliesMustLive && allies is { Count: > 0 };
            if (protectedAlly > 0 && besideHim.Any(ally => ally.MonsterId == protectedAlly))
            {
                fight.ProtectedAlly = protectedAlly;
                fight.SurviveUntilRound = surviveUntilRound;
            }
            fight.DefeatFree = defeatFree;
            fight.Tactical = tactical;
            fight.WinMapId = winMapId;
            fight.WinCellId = winCellId;
            fight.LoseMapId = loseMapId;
            fight.LoseCellId = loseCellId;
            fight.WinMarks = winMarks;
            fight.LoseMarks = loseMarks;
            fight.WinItems = mobGroup.WinItems ?? Array.Empty<int>();

            // A companion occupies a player place when determining the size of a modular group.
            int players = fight.CombatSlotsIn(FightInstance.Azules);
            var inFront = new List<Fighter>();
            foreach (var member in MobSpawnManager.MembersFor(mobGroup, players))
            {
                long monFighterId = monsterSeqId--;
                int monCellId = (fight.RedPlacementCells.Count > redIdx)
                    ? fight.RedPlacementCells[redIdx++]
                    : CasillaDeColocacionSobrante(fight, fight.RedPlacementCells.FirstOrDefault());

                var monster = BuildMonsterFighter(member, monFighterId, monCellId);
                if (rules is Managers.IvoryTrial trial)
                    Managers.Dreams.ScaleTo(monster, monster.MonsterId is 163 or 166 ? Math.Min(160, trial.Level) : trial.Level);
                if (OsatopiaSeason.Enabled && OsatopiaSeason.IsWild(monster.MonsterId)) OsatopiaSeason.Reveal(monster);
                if (OsatopiaSeason.Enabled)
                    PrepareOsatopiaDuel(monster, inFront);
                if (invulnerableEnemies && fight.SurviveUntilRound > 0)
                    monster.Buffs.PonerEstado(InvulnerableState);
                inFront.Add(monster);
                fight.AddMonster(monster);
            }
            if (fight.Reglas is Managers.IvoryTrial ivory)
                ivory.Marked.UnionWith(inFront.OrderBy(_ => Random.Shared.Next()).Take(3).Select(x => x.Id));
            // The two trainers watch the duel. Native 14819 normally calls the plush,
            // cancels the trainer's turns and protects it. Here the two plush fighters
            // are placed explicitly so the client gets control from the first round.
            if (besideHim.Count == 1 && besideHim[0].MonsterId is >= 5919 and <= 5923
                && inFront.Count == 2 && inFront[0].MonsterId is >= 5924 and <= 5927 or 5931
                && inFront[1].MonsterId is >= 5919 and <= 5923)
            {
                var trainer = inFront[0];
                trainer.Conducta = default;
                foreach (var watcher in new[] { playerFighter, trainer })
                {
                    for (int spell = 14812; spell <= 14816; spell++) watcher.Buffs.QuitarActitud(spell);
                    watcher.Buffs.PonerEstado(InvulnerableState);
                    watcher.Buffs.PonerEstado(95);
                }
                // The data for the summoned templates give zero base life. INFERRED
                // fixed duel life, independent of the character's own vitality.
                foreach (var plush in new[] { besideHim[0], inFront[1] })
                    plush.CurrentHP = plush.MaxHP = 100;
                // Zero-life templates were excluded when AddMonster built the initiative order.
                fight.UpdateTurnOrder();
            }
            StandWhereTheirBehaviourTakesThem(fight, inFront);

            // And where a quest's fight says each one starts (npc_fights «playerCell», «allyCells»,
            // a monster's «cell»), over the board's placement.
            if (startCells != null) PinStartCells(fight, playerFighter, besideHim, inFront, startCells, boardWalkable);

            // A quest's own rules on top of the data: Kuatinbe's Pandasiman, the Yokai Nana lent.
            ApplyRules(fight, playerFighter, TakeNextRules(yo));

            // On a dream's last room this is the Fin du rêve: its first wave at its level.
            DreamHandler.OnFightCreated(playerFighter.Id, fight);

            // In La Source's adventure mode, its monsters at the level of the strongest character.
            Managers.AdventureScaling.OnFightCreated(fight);

            // In the Gigalodón's abyss, the darkness of the floor makes its monsters stronger.
            Managers.GuildRaidDarkness.Boost(fight, yo);

            // In an Audacia or Bravura expedition, the guardian holds his modifier from the start.
            Managers.ExpeditionModifiers.OnFightCreated(fight);

            // The Santuario's guardians are fought by four players at most; its corridor alone,
            // its monsters with their protectors' bonuses, and its tower by eight.
            Managers.GuildRaidGuardians.OnFightCreated(fight);
            Managers.GuildRaidEnclave.OnFightCreated(fight);
            Managers.GuildRaidEfedra.OnFightCreated(fight);
            Managers.GuildRaidReina.OnFightCreated(fight);
            Managers.GuildRaidPrincesa.OnFightCreated(fight);
            Managers.GuildRaidSanctuary.OnFightCreated(fight);
            Managers.GuildRaidWillorque.OnFightCreated(fight);
            Managers.Gargandias.OnFightCreated(fight);
            Managers.MonsterHalfLife.OnFightCreated(fight);

            // A tax collector or a prism attacked: the fight learns whose it is, and its fighter
            // what it is.
            TaxCollectorHandler.OnFightCreated(fight);
            PrismHandler.OnFightCreated(fight);

            // All refusals precede the debit. Save on the roleplay map, before entering the arena.
            if (wagerKamas != 0)
            {
                state.Kamas -= wagerKamas;
                DatabaseManager.SaveCharacter(state);
            }
            _activeFights[fightId] = fight;
            Program.LogDebug($"[FightHandler] Fight #{fightId} created on map {mapId}:");
            Program.LogDebug($"  Team 0 (Players): {fight.Azul.Count} fighters (Leader ID: {fight.ChallengerLeaderId})");
            Program.LogDebug($"  Team 1 (Monsters): {fight.Rojo.Count} fighters (Context ID: {fight.DefenderLeaderId})");
            foreach (var m in fight.Rojo)
            {
                Program.LogDebug($"    - Monster ID {m.MonsterId} (Fighter ID {m.Id}, Level {m.Level}, HP {m.MaxHP}, BoneId {m.LookBoneId})");
            }

            // To the fight map, and placement is NOT sent here.
            //
            // In the capture the server first does a whole map change -- kub, jru, lqu, hjk, lva --
            // and waits; the client answers with ijm and kmv, and only then do the jxg, the kba and
            // the rest arrive. Sending it before, the client is still on the surface map, has no
            // fight context and swallows it without a word: in the log placement can be seen going
            // out and on screen nothing happens.
            // Where he is standing on the roleplay map, BEFORE the line below sends him to the
            // arena. It used to be stored afterwards, and by then the saved cell was already the
            // arena's cell: at the end of the fight he was sent back to a cell that on the roleplay
            // map often DOES NOT EXIST -- in the Incarnam workshop, 189 on a map whose 42 cells go
            // from 244 to 414 -- and the client drew him nowhere.
            int casillaDeRol = state.CellId;
            EnterArena(session, fight, playerFighter, fight.RoleplayMapId, casillaDeRol);
            fight.ForgetPreparation(yo);

            // NOT announced to the roleplay map with a jsd, and that is measured now.
            //
            // What a bystander receives when somebody beside him starts a fight is in «entrar a
            // combate con listo automatico y entrada automatica siguiendo a lider de grupo»,
            // frames 131-141: no jsd, but a kmu for the group and one for the attacker, then the
            // swords (hpy), the count of fights on the map (jqz) and the teams (kae). Sent by
            // AfterFightOpenedAsync below; see FightJoin.cs.

            // Without saving the character: the fight map is an instance map and leaving it written
            // on the sheet would send him back there on logging in again, to a place there is no way
            // out of.
            //
            // That is not enough, mind: anything else that saves the character while the fight lasts --
            // buying, collecting kamas, raising characteristics -- writes it anyway, and since the end of
            // the fight is not done yet, the character stays trapped in the arena. That is why
            // <see cref="LeaveFight"/> sends him back, and the exit to the menu calls it.
            if (wagerKamas > 0)
                await session.SendAsync(new Game.KamasUpdateEvent(state.Kamas));
            await SendFightEntryAsync(session, fight);

            // When the placement countdown runs out it starts all the same. The client keeps it by
            // itself -- the real server sends not one timer between the cells and the ready button --
            // so here only the deadline is needed.
            //
            // This had three holes and all three were of the same kind: it wrote to the socket without
            // the lock, so its burst could interleave with that of whoever was serving the client and
            // split a frame in half; it sat for 45 seconds with no way of stopping it, so it survived
            // the disconnection and ended up writing to a closed socket; and it collected nothing, so
            // that failure was lost without a trace.
            //
            // The place to store the timer already existed -- FightInstance.PlacementTimerCts -- and
            // CancelPlacementTimer() is called from four places, but NOBODY ever assigned it: a null
            // was being cancelled. That was the missing half.
            StartPlacementCountdown(session, fight, fight.Reglas.RelojDeColocacion * 100);

            // And now the rest of the world: his side and theirs before his board, the swords for
            // the map, the ilh for his party and the members who follow him in. See FightJoin.cs.
            await OpenFightOnMapAsync(fight, mobGroup, casillaDeRol);
        }

        private static void RemovePreviousFights(long characterId, FightInstance? joining = null)
        {
            foreach (var (id, previous) in _activeFights)
                if (previous != joining && previous.EquipoDe(characterId) >= 0) _activeFights.TryRemove(id, out _);
        }

        // A Koliseo team can arrive from several maps. Keep each participant's return point
        // independently of the shared arena and the opener's roleplay map.
        private static void EnterArena(GameSession session, FightInstance fight, Fighter fighter, long map, int cell)
        {
            var state = session.State;
            state.MapId = fight.MapId;
            state.CellId = fighter.CellId;
            state.FightId = fight.FightId;
            state.RoleplayMapId = map;
            state.RoleplayCellId = cell;
            fight.DeDondeVenian[session.CharacterId] = (map, cell);
        }

        /// <summary>Starts a fight's placement deadline.</summary>
        /// <remarks>
        /// It was written out inside <see cref="InitiateFightFromMobCollision"/> with the forty-five
        /// seconds put in the line. The koliseo has its own -- sixty, which is the 592 of the capture's
        /// kaa -- and a challenge has none, so the deadline becomes a parameter and whoever wants no
        /// clock simply does not call it.
        /// </remarks>
        private static void StartPlacementCountdown(GameSession owner, FightInstance fight, int timeoutMs)
        {
            long characterId = owner.CharacterId;
            var cuentaAtras = new System.Threading.CancellationTokenSource();
            fight.CancelPlacementTimer();
            fight.PlacementTimerCts = cuentaAtras;

            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(timeoutMs, cuentaAtras.Token);
                }
                catch (OperationCanceledException) { return; }
                catch (ObjectDisposedException) { return; }

                // The same locks the turn clock and what comes from the client use. Without them,
                // pressing «ready» right as the deadline ran out started the fight twice.
                try
                {
                    using var turn = await owner.EnterTurnAsync();
                    using var context = SessionContext.Push(owner);
                    await InTurnAsync(fight, async () =>
                    {
                        if (fight.PlacementTimerCts != cuentaAtras || FightById(fight.FightId) != fight ||
                            fight.State != Jondo.Unity.World.Fights.FightState.Placement) return;

                        Program.LogDebug($"[Fight] Placement time ran out for fight #{fight.FightId}.");
                        if (owner.CharacterId == characterId && IsParticipant(fight, characterId))
                            await DeclareReadyAsync(fight, characterId);

                        // Whoever came in later and has not pressed ready is not waited for either.
                        await StartWhoeverIsLeftAsync(fight);
                    });
                }
                catch (Exception ex)
                {
                    Program.LogDebug($"[Fight] The placement countdown choked: {ex.Message}");
                }
            });
        }


        /// <summary>Where the player came from on entering the fight, to send him back there.</summary>

        /// <summary>
        /// Takes the character out of the fight and sends him back to the surface map.
        ///
        /// It is needed because the end of the fight is not done yet: without this, whoever goes into
        /// a fight stays saved on the arena map, which is an instance, and on logging into the game
        /// again he appears in a place there is no way out of.
        /// </summary>
        public static void LeaveFight(GameSession session)
        {
            // Only HIS. It used to wipe the pending ending and stop the clock of the whole server,
            // so anybody going back to the character screen left somebody else's fight hanging and
            // with no clock.
            var mio = FightOf(session.CharacterId);
            if (mio != null)
            {
                mio.FinPendiente = 0;
                mio.CancelTurnTimer();

                // And the placement countdown, otherwise it stays alive for 45 seconds and ends up
                // writing to a socket that is no longer there.
                mio.CancelPlacementTimer();
            }

            var suyo = session.State;
            if (suyo.RoleplayMapId == 0) return;

            suyo.IsInFight = false;
            suyo.FightId = 0;
            BackToRoleplayMap(session);

            // ONLY this player's fight. There was an _activeFights.Clear() here, which took down
            // everybody else's fights: when one finished his, the rest had their fight vanish
            // halfway through the screen.
            // Not one he gave up and that goes on without him (Gone): it is the others' still.
            long quien = suyo.CharacterId;
            foreach (var par in _activeFights)
            {
                bool esSuyo = par.Value.EquipoDe(quien) >= 0 && !par.Value.Gone.Contains(quien);
                if (esSuyo) _activeFights.TryRemove(par.Key, out _);
            }

            Program.LogDebug("[Fight] Out of the fight; the character goes back to the surface map.");
        }

        /// <summary>
        /// Puts the character back on the map he left to fight, and saves him there. Nothing
        /// happens when he did not leave one.
        /// </summary>
        /// <remarks>
        /// Split out of <see cref="LeaveFight"/> because the socket teardown needs this half and
        /// not the other: a client closed in the middle of a fight -- killed, crashed, the cable
        /// -- was saved ON THE ARENA, since only the kqq of "back to the character list" went
        /// through LeaveFight. The next login then loaded the tactical map with the fight's music
        /// and the roleplay monsters spawned on it, and a zaap was the only way out. The fight
        /// itself is left alone here: in a challenge the other player is still in it.
        /// </remarks>
        public static void BackToRoleplayMap(GameSession session)
        {
            var suyo = session.State;
            if (suyo.RoleplayMapId == 0) return;

            suyo.MapId = suyo.RoleplayMapId;
            // And always on a cell that EXISTS on the map he goes back to, as the other four
            // teleports of this emulator do -- the zaap, the door, .teleport and the haven bag --,
            // which all go through here. The line above already stores the good cell, so this
            // normally changes nothing; it exists for the sheets already stored with an arena cell
            // from before this fix, which would otherwise enter the world invisible until taking a
            // step.
            if (suyo.RoleplayCellId != 0)
            {
                suyo.CellId = MapManager.GetNearestWalkableCell(suyo.MapId, suyo.RoleplayCellId);
            }

            DatabaseManager.SaveCharacter(suyo);

            suyo.RoleplayMapId = 0;
            suyo.RoleplayCellId = 0;
        }

        /// <summary>
        /// The fight waiting for the client to ask for the map's actors, or null.
        ///
        /// It is there so that a fight's jrh is answered with placement instead of with the map's
        /// normal jss.
        /// </summary>
        internal static FightInstance? PendingPreparation(GameSession session)
        {
            var fight = FightById(session.State.FightId);
            if (!session.State.IsInFight || fight == null || !IsParticipant(fight, session.CharacterId)) return null;

            // Per fighter: in a challenge there are two clients asking for theirs, and one already
            // having placement says nothing about the other.
            if (fight.HasPrepared(session.CharacterId)) return null;

            return fight.State == Jondo.Unity.World.Fights.FightState.Placement ? fight : null;
        }

        // Caveau 6631 grade 3 targets its own caster. The four grades of
        // Épitaphe's follow-up (6637) put one distinct state on the tomb
        // per stele reached at turn end. Count those states on that tomb.
        internal static bool RoyalTombReleased(FightInstance fight)
            => (fight.RoleplayMapId is 163840002 or 178521090) && fight.Todos.Any(tomb => tomb.TeamId == 1 &&
                tomb.MonsterId == 4383 && tomb.IsAlive && tomb.Buffs.TieneEstado(278)
                && tomb.Buffs.TieneEstado(277) && tomb.Buffs.TieneEstado(276)
                && tomb.Buffs.TieneEstado(341));

        /// <summary>
        /// The jrk of a fight: the map it is drawn on, named after the map it was started from (an
        /// arena has no subarea or coordinates of its own), or after itself when that one is unknown.
        /// </summary>
        private static (int SubArea, int X, int Y) FightMapLabel(FightInstance fight)
        {
            var place = MapManager.GetMapInfo(fight.RoleplayMapId) ?? MapManager.GetMapInfo(fight.MapId);
            return (place?.SubAreaId ?? 0, place?.PosX ?? 0, place?.PosY ?? 0);
        }

        private static Game.FightMapInformation FightMapSnapshot(FightInstance fight)
        {
            var (subArea, x, y) = FightMapLabel(fight);
            return new(subArea, fight.MapId, new Game.FightMapInformationPositionCaseCoords(new(x, y)));
        }

        /// <summary>
        /// Sets up the fight of an accepted challenge: one player on each side.
        /// </summary>
        /// <remarks>
        /// The one on the left goes to the blue team and the challenged one to the red, which is the
        /// only thing that makes this a duel and not two allies with nobody in front.
        ///
        /// The preparation phase is not touched: the engine already starts on «everybody ready» and not
        /// on a timer, so a duel starts when both press the button.
        /// </remarks>
        public static Task<bool> InitiateDuelAsync(GameSession challenger, GameSession target,
                                                   long mapId, int duelId = 0)
            => InitiatePvpAsync(new List<GameSession> { challenger },
                                new List<GameSession> { target }, mapId, duelId);

        /// <summary>
        /// Sets up a fight of PEOPLE against people: one against one or three against three.
        /// </summary>
        /// <remarks>
        /// A challenge is the one-against-one case and the koliseo is the same fight with more people
        /// on each side. Each fighter is built from the participant's own session.
        /// </remarks>
        public static async Task<bool> InitiatePvpAsync(IReadOnlyList<GameSession> blue,
                                                        IReadOnlyList<GameSession> red,
                                                        long mapId, int pvpId = 0,
                                                        bool koliseo = false, int koliseoMode = -1,
                                                        IReadOnlyList<Fighter>? blueBots = null,
                                                        IReadOnlyList<Fighter>? redBots = null,
                                                        FightRules? rules = null)
        {
            // Koliseo JondoBots fill sides with no session behind them; somebody real still fights.
            blueBots ??= Array.Empty<Fighter>();
            redBots ??= Array.Empty<Fighter>();
            if (blue.Count + blueBots.Count == 0 || red.Count + redBots.Count == 0) return false;
            if (blue.Count + red.Count == 0) return false;
            foreach (var sesion in blue) if (sesion.State.CharacterId == 0) return false;
            foreach (var sesion in red) if (sesion.State.CharacterId == 0) return false;

            // The fight is identified by the CHALLENGE's id, which is what the capture does: the
            // 494 of the hqc reappears in the kam, in both kae and in the ilh.
            long fightId = pvpId != 0
                ? pvpId
                : System.Threading.Interlocked.Increment(ref _nextFightId);
            // The koliseo has its own arenas and does not fight in the one the roleplay map would
            // get. One is chosen at random among those with room for this team size: the duel ones
            // are small -- 37 of 85 with a single cell per side -- and a three against three does
            // not fit there. Without the arenas file, the usual one.
            var arenaKoliseo = koliseo ? Managers.KoliseoMaps.PickFor(blue.Count + blueBots.Count) : null;
            long arenaMapId = arenaKoliseo?.MapId ?? MapManager.ResolveArenaMapId(mapId);

            var fight = new FightInstance(fightId, mapId, arenaMapId)
            {
                OpenerId = !koliseo && blue.Count > 0 ? blue[0].CharacterId : 0,
                Reglas = rules ?? (koliseo ? FightRules.Koliseo : FightRules.Desafio),
                KoliseoMode = koliseo ? koliseoMode : -1,
            };

            if (arenaKoliseo != null)
            {
                // The koliseo ones bring their real cells, marked in the client itself and
                // checked against the real server's kba. No splitting a list in half.
                fight.SetPlacementCells(arenaKoliseo.Blue, arenaKoliseo.Red);
                Program.LogDebug($"[Koliseo] Arena {arenaKoliseo.MapId} «{arenaKoliseo.Name}», " +
                                 $"{arenaKoliseo.Capacity} per side.");
            }
            else
            {
                // The same cells as an ordinary fight -- the fight-walkable ones, not the seeding
                // filter's two of seventy-seven -- and the same next placement, the one shown.
                var (attackers, defenders) = TakePlacement(mapId, arenaMapId);
                fight.SetPlacementCells(attackers, defenders);
            }

            // Who the fight is against, which is what the entry's kmu names. In a challenge it is
            // a person and not a group of creatures.
            fight.DefenderLeaderId = red.Count > 0 ? red[0].State.CharacterId : redBots[0].Id;

            var todos = new List<(GameSession Sesion, bool Azul)>();
            foreach (var sesion in blue) todos.Add((sesion, true));
            foreach (var sesion in red) todos.Add((sesion, false));

            foreach (var (sesion, retador) in todos)
            {
                RemovePreviousFights(sesion.CharacterId);
                int casillaDeRol = sesion.State.CellId;
                long mapaDeRol = sesion.MapId;
                var luchador = BuildPlayerFighter(sesion, fight);
                if (retador) fight.AddPlayer(luchador);
                else fight.AddOpponent(luchador);

                EnterArena(sesion, fight, luchador, mapaDeRol, casillaDeRol);
                sesion.State.IsInFight = true;
                sesion.State.CurrentFightMobId = 0;
            }

            // The JondoBots, after the people: placed like them, ready from the start.
            foreach (var bot in blueBots) fight.AddPlayer(bot);
            foreach (var bot in redBots) fight.AddOpponent(bot);

            _activeFights[fightId] = fight;

            // Each duelist receives their own transition off the roleplay map.
            foreach (var (sesion, _) in todos)
                await SendFightEntryAsync(sesion, fight);

            // Both sides with their person before the board, as both views of the challenge
            // show (frames 30-31 of «aceptar desafio», 31-32 of «enviar desafio»), and the swords
            // for the map. The koliseo stands on no map and gets only the first.
            {
                var primero = todos[0].Sesion;
                int suCasilla = fight.DeDondeVenian.TryGetValue(primero.State.CharacterId, out var origen)
                    ? origen.Casilla
                    : 0;
                await OpenFightOnMapAsync(fight, null, suCasilla);
            }

            // And the clock, only in the koliseo: there the capture sends the kaa's f5 and here the
            // same has to run out as the client shows. Each his own, because each has his socket
            // and his fight in progress.
            if (koliseo)
            {
                foreach (var (sesion, _) in todos)
                {
                    StartPlacementCountdown(sesion, fight, fight.Reglas.RelojDeColocacion * 100);
                }
            }

            Console.WriteLine($"[{(koliseo ? "Koliseo" : "PvP")}] Fight #{fightId} on map " +
                              $"{arenaMapId}: {blue.Count + blueBots.Count} against {red.Count + redBots.Count}" +
                              (blueBots.Count + redBots.Count > 0 ? $", {blueBots.Count + redBots.Count} JondoBot(s)." : "."));
            return true;
        }

        /// <summary>
        /// A character fighter's look, class and sex: from his row, or -- a Koliseo JondoBot has
        /// none -- from the fighter itself.
        /// </summary>
        private static (byte[] Look, int Breed, int Sex) CharacterLookOf(Fighter fighter)
        {
            if (fighter.IsBot) return (fighter.BotLook ?? Array.Empty<byte>(), fighter.Breed, fighter.Sex);
            var ficha = DatabaseManager.GetCharacterById(fighter.Id);
            byte[] look = !string.IsNullOrEmpty(fighter.IncarnationLook)
                ? ConnectionProtocol.MonsterLook(fighter.IncarnationLook, false).Build()
                : ficha != null
                    ? Managers.CharacterLookBuilder.BuildLook(ficha, session: SessionRegistry.PlayerOrCompanion(ficha.Id))
                    : Array.Empty<byte>();
            return (look, ficha?.Breed ?? 0, ficha?.Sex ?? 0);
        }

        /// <summary>A fighter's full sheet for the jxb, person or creature.</summary>
        internal static Network.Pb BloqueDe(FightInstance fight, Fighter fighter)
        {
            if (fighter.DoubleOf != 0) return DoubleBlock(fight, fighter, CurrentFightLook(fight, fighter));
            if (fighter.IsMonster)
            {
                return Network.FightProtocol.FighterBlock(
                    fighter.CellId, FacingOf(fight, fighter), fighter.Id, FullSheetOf(fighter),
                    NormalFightLook(fighter),
                    IdentityOf(fighter),
                    isMonster: true, wave: fighter.Wave, alive: fighter.IsAlive, team: fighter.TeamId,
                    summoner: SummonerOf(fighter), companion: fighter.IsCompanion);
            }

            var (look, breed, sex) = CharacterLookOf(fighter);
            return Network.FightProtocol.FighterBlock(
                fighter.CellId, FacingOf(fight, fighter), fighter.Id, FullSheetOf(fighter), look,
                Network.FightProtocol.PlayerIdentity(breed, fighter.Name, sex, fighter.Level),
                isMonster: false, alive: fighter.IsAlive, team: fighter.TeamId, scrolls: ScrollsOf(fighter));
        }

        /// <summary>
        /// Every fighter's jxb block, each once: in play order -- the order of the jzu, which the
        /// client's carousel is indexed against -- and then whoever the turn order has not caught
        /// up with. Still used for live updates such as a new wave.
        /// </summary>
        private static Game.FightSynchronizeEvent LiveBoard(FightInstance fight)
            => new(FightersInPlayOrder(fight).Select(fighter => BoardFighter(fight, fighter, ongoing: true, tellLife: true)).ToArray());

        private static IEnumerable<Fighter> FightersInPlayOrder(FightInstance fight)
        {
            var listed = new HashSet<long>();
            foreach (var fighter in fight.TurnOrder.Concat(TodosLosCombatientes(fight)))
            {
                if (fighter == null || !listed.Add(fighter.Id)) continue;
                yield return fighter;
            }
        }

        /// <summary>
        /// The sheet the character's state gives a fighter: life, points, initiative, the
        /// characteristics, what the gear adds, and what follows from them (RellenarLaFicha).
        /// Nothing else is touched -- no camouflage taken off, no quest incarnation used up --,
        /// so it can be worked out again during the placement (RefreshPlacementSheetAsync).
        /// </summary>
        private static Fighter SheetFromState(GameSession session)
        {
            var state = session.State;
            var stats = session.Combat;
            int fuerza = state.TotalStrength + stats.GetEquipBonus(10);
            int inteligencia = state.TotalIntelligence + stats.GetEquipBonus(15);
            int suerte = state.TotalChance + stats.GetEquipBonus(13);
            int agilidad = state.TotalAgility + stats.GetEquipBonus(14);

            var playerFighter = new Fighter
            {
                Id = session.CharacterId,
                Name = state.CharacterName,
                // The class the masks' B and b ask about.
                Breed = state.Breed,
                TeamId = 0,
                Level = state.CharacterLevel > 0 ? state.CharacterLevel : 40,
                // Same source as the jxx we send to the client. There used to be a custom formula
                // here that only looked at BASE vitality: the server believed the character had
                // 305 HP while the client displayed 514, because equipped items (the Emerald
                // Dofus gives +200) were only added on one side. The result: the character died
                // "in the background" after 8 turns with a full health bar on screen.
                MaxHP = stats.GetPlayerMaxHp(),
                // And for the same reason, the points: base plus equipment, from the same place the
                // sheet the player sees comes from. They were written here as 6 and 3, so a character
                // with +4 AP and +2 MP from equipment saw 10 and 5 on screen and then fought with 6 and 3.
                MaxAP = stats.GetPlayerMaxAp(),
                MaxMP = stats.GetPlayerMaxMp(),
                // The same initiative the sheet shows, and from the same place.
                //
                // It added only the INVESTED points and characteristic 44's bonus, so the elementals
                // the equipment gives did not count. And they are nearly all of it: on the test
                // character the equipment gives +730 strength and +760 agility, and neither counted.
                // Opposite, a monster DOES add its five base characteristics, so Pioch el Arenil got
                // more initiative than a level 200 and played first. Measured in the log: fight #1002,
                // nine fighters, «first -8», which is exactly the last one in the carousel.
                //
                // The comment that was here said exactly this -- that ignoring the items made the piwi
                // play first -- and fixed only half: it put in the initiative bonus and left out the
                // four elementals.
                Initiative = stats.GetPlayerInitiative(),
                Strength = fuerza,
                Intelligence = inteligencia,
                Chance = suerte,
                Agility = agilidad,
                // Power from the gear (characteristic 25). It feeds straight into damage.
                Power = stats.GetEquipBonus(25),
                // Critical hit from the gear (characteristic 18): the Turquoise Dofus gives +10.
                CriticalBonus = stats.GetEquipBonus(18),
                // The damage added at the end, without multiplying: general, critical and each
                // element's.
                FlatDamage = stats.GetEquipBonus(16),
                CriticalDamage = stats.GetEquipBonus(86),
                EarthDamage = stats.GetEquipBonus(88),
                FireDamage = stats.GetEquipBonus(89),
                WaterDamage = stats.GetEquipBonus(90),
                AirDamage = stats.GetEquipBonus(91),
                NeutralDamage = stats.GetEquipBonus(92),
                // The percentage resistances per element (characteristics 33 to 37). They were missing:
                // these five Fighter fields were only touched by the monster code and the summon code, so
                // for the player they stayed at zero and the fight panel showed 0% everywhere. And it was
                // not only cosmetic: the same zero reached the damage calculation, so the character took
                // the hits with no resistance at all.
                EarthResPct = stats.GetEquipBonus(33),
                FireResPct = stats.GetEquipBonus(34),
                WaterResPct = stats.GetEquipBonus(35),
                AirResPct = stats.GetEquipBonus(36),
                NeutralResPct = stats.GetEquipBonus(37),
                // Push (84 on equipment, which the client draws as 85) and range (19).
                PushDamage = stats.GetEquipBonus(84),
                Vitality = state.TotalVitality + stats.GetEquipBonus(11),
                Range = stats.GetEquipBonus(19),
                LookBoneId = 744,
                IsMonster = false
            };
            playerFighter.CurrentHP = playerFighter.MaxHP;
            playerFighter.CurrentAP = playerFighter.MaxAP;
            playerFighter.CurrentMP = playerFighter.MaxMP;
            // His own points and his scrolls, which the sheet sends apart from the equipment.
            playerFighter.BasePoints[10] = (state.StatStrength, state.ScrolledStrength);
            playerFighter.BasePoints[11] = (state.StatVitality, state.ScrolledVitality);
            playerFighter.BasePoints[13] = (state.StatChance, state.ScrolledChance);
            playerFighter.BasePoints[14] = (state.StatAgility, state.ScrolledAgility);
            playerFighter.BasePoints[15] = (state.StatIntelligence, state.ScrolledIntelligence);
            RellenarLaFicha(session, playerFighter);
            return playerFighter;
        }

        /// <summary>
        /// Build the participant's fighter from their own session, including socketless heroes.
        /// </summary>
        /// <remarks>
        /// The cell is not set here. Whoever puts him in a team decides it, since that is what knows
        /// whether he goes to the blue side or the red.
        /// </remarks>
        public static Fighter BuildPlayerFighter(GameSession session, FightInstance fight)
        {
            var state = session.State;
            // A quest's curse comes back with every fight (RecurringCurses), and the sheet is read with it.
            Managers.RecurringCurses.CastForFight(session);
            var playerFighter = SheetFromState(session);
            // The life he has, not the whole of it: what a defeat left missing comes back with
            // the regeneration, and the fight takes what is there (FightDefeat.cs).
            playerFighter.CurrentHP = Managers.RestingLife.LifeAt(session.CharacterId, playerFighter.MaxHP,
                                                                   DateTime.UtcNow);
            // What his sheet was built from, to carry over a change made while placing
            // (RefreshPlacementSheetAsync); the item attitudes are added to it further down.
            BuiltFrom.AddOrUpdate(playerFighter, new PlacementSheet(SheetFromState(session), new List<int>()));

            // In a dream's room, the dream's bonuses: they are the dream's and they apply to its
            // fights, not to the character outside them -- to every one of its people, the owner
            // and whoever came with him ("Les compagnons et les invocations profiteront également
            // de ces bonus"); only the owner got them.
            // A camouflage lasts «hasta que entres en algún combate» (SlotLookHandler).
            SlotLookHandler.TakeOffForFight(session);

            // A mutated character fights as his monster, at its grade (Mutations).
            if (Managers.Mutations.Current(session) is { } mutation)
                Incarnate(playerFighter, mutation.Monster, 0, mutation.Grade - 1);
            // Or the one a quest's fight makes him, at the template's own sheet: the Entrenador of
            // «Barnabé en el espacio» (NpcFights).
            var questIncarnation = TakeNextIncarnation(session.CharacterId);
            if (questIncarnation is { } asked && !Incarnate(playerFighter, asked.Monster, 0, asked.Grade - 1, asked.ActionPoints))
                questIncarnation = null;

            var dream = Managers.Dreams.De(session.CharacterId);
            if (dream?.SalaActual?.MapaDeLaSala != fight.RoleplayMapId) dream = DreamHandler.DreamOf(fight);
            if (dream != null)
            {
                // A trial that makes him a monster does it first: its bonuses go on that sheet.
                if (Managers.DreamTrials.Of(dream) is { Incarnation: > 0 } trial)
                    Incarnate(playerFighter, trial.Incarnation, IncarnationLevel(dream));
                var applied = Managers.Dreams.ApplyTo(playerFighter, dream);
                if (applied.Count > 0)
                    Program.LogDebug($"[Dreams] Bonuses in the fight: {string.Join(", ", applied)}.");
                // And his level-bound effects at the dreamer's level: summons, push damage, shields.
                playerFighter.ScaledLevel = Managers.Dreams.DreamerLevel(dream);
            }

            // The attitudes his items give him: the six dofus and the trophies each give a
            // "spell" through their effect 1175, and those are the ones that do things at the start
            // of the turn or on taking a hit. That is where, without writing anything of its own, the
            // Ochre Dofus's action point comes from.
            playerFighter.Buffs.Vaciar();
            if (questIncarnation is { Invulnerable: true })
                playerFighter.Buffs.PonerEstado(InvulnerableState);

            // And the class's own, in the order the real server casts them before the first
            // turn: the initial spells of his choices, the items' attitudes, the class passive
            // last. See ClassPassives for what is measured and what is read off the names.
            // None of them for a monster he fights as: it brings its own start (Incarnate).
            if (playerFighter.IncarnatedMonster == 0)
            {
                var suyos = Managers.FightSpellLayout.ForFight(session).Spells;
                var propios = Managers.ClassPassives.ForFight(state.Breed, suyos, state.CharacterLevel);
                playerFighter.MastersSummons = suyos.Any(s => s.Spell is
                    Managers.Summons.SummonMastery or Managers.Summons.SummonFreedom);
                int trainer = OsatopiaTrainers.Passive(state.Breed, suyos);
                int pasivo = trainer > 0 ? trainer : Managers.ClassPassives.PassiveOf(state.Breed);
                if (trainer>0) propios.Clear();
                foreach (var (hechizo, grado) in propios)
                {
                    if (hechizo != pasivo) playerFighter.Buffs.PonerActitud(hechizo, grado);
                }
                // From the first round: what an item's spell waits on with a delay is "not before
                // round 1 + delay". Prismausente "se vuelve invisible ... al principio de su primer
                // turno" and its "406 under TB, delay 1" takes the item away at the second; Amarillo
                // Ocre's AP "si no ha sufrido ningun ataque desde su turno anterior" waits on the
                // second turn too. Read as no wait at all, Prismausente was gone at once and
                // Prismapoyo's three turns -- 10%, 35%, 50% -- all went off on the first.
                foreach (int hechizo in Managers.SpellEffects.ActitudesDelEquipo(session.CharacterId))
                {
                    playerFighter.Buffs.PonerActitud(hechizo, givenInRound: 1);
                    if (BuiltFrom.TryGetValue(playerFighter, out var builtFrom)) builtFrom.ItemAttitudes.Add(hechizo);
                }
                // And his alterations' (an uchronic elixir's state for the anomalies).
                foreach (int hechizo in Managers.Alterations.FightAttitudes(session.CharacterId))
                {
                    playerFighter.Buffs.PonerActitud(hechizo);
                }

                // At the grade his level gives it: the passives grow with the character -- the
                // Pandawa's power when carrying is +10% at grade 1 and +50% at grade 6, from level
                // 187 ("este bonus cambia con el nivel del pandawa"). Put at grade 1, every
                // character fought with his first passive.
                if (pasivo != 0)
                    playerFighter.Buffs.PonerActitud(pasivo, Managers.SpellTable.PassiveGrade(pasivo, state.CharacterLevel));

                // And a Beliade's belaura, of the lineage he follows: after the passive that opens its counters.
                if (Managers.Lineages.For(session.CharacterId, state.Breed) is { } lineage)
                    foreach (var (hechizo, grado) in Managers.Lineages.StartingAt(lineage.Current, lineage.Level))
                        playerFighter.Buffs.PonerActitud(hechizo, grado);
            }

            // And the dream's passives, cast on him the same way (see Dreams.PassiveEffect).
            if (dream != null)
            {
                foreach (var bonus in dream.Ganados)
                {
                    if (bonus.Efecto == Managers.Dreams.PassiveEffect && bonus.Valor > 0)
                        playerFighter.Buffs.PonerActitud(bonus.Valor);
                }

                // And what its trial gives every fighter: NILEZAFF's Cohobación.
                Managers.Dreams.AsTrialWants(playerFighter, dream, monstersSide: false);
            }

            if (playerFighter.Buffs.Actitudes.Count > 0)
            {
                Program.LogDebug($"[Fight] Team attitudes: " +
                                 string.Join(", ", playerFighter.Buffs.Actitudes));
            }

            return playerFighter;
        }

        /// <summary>The sheet a fighter was built from, and the item attitudes it gave him.</summary>
        private sealed record PlacementSheet(Fighter Sheet, List<int> ItemAttitudes);

        /// <summary>Each character fighter's <see cref="PlacementSheet"/>, gone with the fighter.</summary>
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Fighter, PlacementSheet> BuiltFrom = new();

        /// <summary>
        /// A change to the character's sheet while the fight is still being placed -- points spent
        /// or given back, an item put on or taken off -- carried over to his fighter, which was
        /// built when he came in. Without it the fight started with the sheet he came in with: all
        /// the capital put in intelligence during the placement was back at 100 once it began.
        /// </summary>
        /// <remarks>
        /// Only the difference between the sheet he was built from and the one he has now is
        /// added, field by field. What the fight itself put on top -- a dream's bonuses, a trial's
        /// -- stays where it is. A character who fights as a monster (a mutation, a quest's or a
        /// trial's incarnation) fights with the monster's sheet, so nothing of his own is carried.
        /// Once the fight has begun, nothing is carried either.
        /// </remarks>
        public static async Task RefreshPlacementSheetAsync(GameSession session)
        {
            if (!session.State.IsInFight) return;
            var fight = FightOf(session.CharacterId);
            if (fight == null || fight.State != FightState.Placement) return;
            var fighter = fight.Buscar(session.CharacterId);
            if (fighter == null || fighter.IsMonster || fighter.IncarnatedMonster != 0) return;
            if (!BuiltFrom.TryGetValue(fighter, out var before)) return;

            var now = SheetFromState(session);
            int lifeGained = now.MaxHP - before.Sheet.MaxHP;
            fighter.MaxHP += lifeGained;
            fighter.CurrentHP = Math.Clamp(fighter.CurrentHP + lifeGained, 1, Math.Max(1, fighter.MaxHP));
            fighter.MaxAP += now.MaxAP - before.Sheet.MaxAP;
            fighter.MaxMP += now.MaxMP - before.Sheet.MaxMP;
            fighter.CurrentAP = fighter.MaxAP;
            fighter.CurrentMP = fighter.MaxMP;
            fighter.Initiative += now.Initiative - before.Sheet.Initiative;
            fighter.Strength += now.Strength - before.Sheet.Strength;
            fighter.Intelligence += now.Intelligence - before.Sheet.Intelligence;
            fighter.Chance += now.Chance - before.Sheet.Chance;
            fighter.Agility += now.Agility - before.Sheet.Agility;
            fighter.Vitality += now.Vitality - before.Sheet.Vitality;
            fighter.Power += now.Power - before.Sheet.Power;
            fighter.CriticalBonus += now.CriticalBonus - before.Sheet.CriticalBonus;
            fighter.FlatDamage += now.FlatDamage - before.Sheet.FlatDamage;
            fighter.CriticalDamage += now.CriticalDamage - before.Sheet.CriticalDamage;
            fighter.EarthDamage += now.EarthDamage - before.Sheet.EarthDamage;
            fighter.FireDamage += now.FireDamage - before.Sheet.FireDamage;
            fighter.WaterDamage += now.WaterDamage - before.Sheet.WaterDamage;
            fighter.AirDamage += now.AirDamage - before.Sheet.AirDamage;
            fighter.NeutralDamage += now.NeutralDamage - before.Sheet.NeutralDamage;
            fighter.EarthResPct += now.EarthResPct - before.Sheet.EarthResPct;
            fighter.FireResPct += now.FireResPct - before.Sheet.FireResPct;
            fighter.WaterResPct += now.WaterResPct - before.Sheet.WaterResPct;
            fighter.AirResPct += now.AirResPct - before.Sheet.AirResPct;
            fighter.NeutralResPct += now.NeutralResPct - before.Sheet.NeutralResPct;
            fighter.PushDamage += now.PushDamage - before.Sheet.PushDamage;
            fighter.Range += now.Range - before.Sheet.Range;
            foreach (int characteristic in now.Otras.Keys.Union(before.Sheet.Otras.Keys).ToList())
            {
                int change = now.Otras.GetValueOrDefault(characteristic) - before.Sheet.Otras.GetValueOrDefault(characteristic);
                if (change != 0) fighter.Otras[characteristic] = fighter.Otras.GetValueOrDefault(characteristic) + change;
            }

            // The items' attitudes (the dofus and the trophies): the ones of an item taken off
            // go, the ones of an item put on come.
            var attitudes = Managers.SpellEffects.ActitudesDelEquipo(session.CharacterId).ToList();
            foreach (int gone in before.ItemAttitudes.Except(attitudes)) fighter.Buffs.QuitarActitud(gone);
            foreach (int come in attitudes.Except(before.ItemAttitudes)) fighter.Buffs.PonerActitud(come, givenInRound: 1);

            BuiltFrom.AddOrUpdate(fighter, new PlacementSheet(now, attitudes));

            // And everybody in the fight sees him again with it, as when he came in.
            await ATodosAsync(fight, PlacementAppearance(fight, fighter));
            Program.LogDebug($"[Fight] {fighter.Name}'s sheet changed while placing: {fighter.MaxHP} life, " +
                             $"{fighter.MaxAP} AP, {fighter.MaxMP} MP, strength {fighter.Strength}, " +
                             $"intelligence {fighter.Intelligence}, chance {fighter.Chance}, agility {fighter.Agility}.");
        }

        /// <summary>
        /// ONE player's entry into the fight: he leaves the roleplay map and loads the arena's.
        /// </summary>
        /// <remarks>
        /// Both duelists receive this opening: the orientation, life and known zaaps belong to
        /// the recipient, even when the other duelist initiated the fight.
        ///
        /// The order is not for show. The kmp with f1 at one goes BEFORE telling it to load the map:
        /// it is what makes the client ask for the fight with an ijm instead of asking for an ordinary
        /// map with a jrh. Without it, it loads the board and stays in normal map mode.
        /// </remarks>
        /// <param name="joining">
        /// For somebody coming into a fight that is already there: no jsd and no kmu in front.
        /// Measured in the two joins that were recorded from the joiner's side -- «meterse en
        /// combate de otra persona» frames 1-7 and the follow capture 143-151 -- whose entry
        /// starts straight at the kml.
        /// </param>
        internal static async Task SendFightEntryAsync(GameSession session, FightInstance fight,
                                                     bool joining = false)
        {
            await OpenWindows.CloseAllAsync(session);
            if (!joining)
            {
                await session.SendAsync(new Game.MapChangeOrientationEvent(session.CharacterId, Game.Direction.East));
                await session.SendAsync(new Game.ContextRemoveElementEvent(fight.DefenderLeaderId));
            }
            await session.SendAsync(new Game.ContextDestroyEvent());
            await session.SendAsync(new Game.ContextCreationEvent(Game.GameContext.Fight));
            await session.SendAsync(new Game.MapCurrentEvent(fight.MapId));
            await session.SendAsync(ServerTimeMessages.Snapshot());

            // The client stops roleplay regeneration on receipt without reading the payload.
            // See docs/populated-unmapped-fields.md#fight-entry-updatelifepointsevent--kuq-tags-14.
            await session.SendAsync(new Game.UpdateLifePointsEvent());
            // No known-zaap list here: no captured fight start sends one (hjk goes at world
            // entry and when a zaap is memorised).

            Program.LogDebug($"[Fight] Fight #{fight.FightId} on map {fight.MapId}. " +
                             "Waiting for the client to ask for the actors.");
        }

        /// <summary>
        /// Sends the placement board privately, under the loading session's turn and the fight turn.
        /// </summary>
        internal static async Task SendPreparationAsync(GameSession session, FightInstance fight)
        {
            // The six dragon potions expire on entering combat, before the first turn.
            int dragon = Managers.DragonTransformations.Current(session.CharacterId);
            if (dragon != 0) await AlterationHandler.LoseAsync(session, dragon);

            // Before anything else, where each one is. In the capture eight kmk come one after another
            // -- one per fighter -- right after loading the map and BEFORE the fight is announced. They
            // are what put people on the board; without them the client has a fight with fighters who
            // are on no cell.
            foreach (var fighter in fight.Todos)
                await session.SendAsync(new Game.EntitiesDispositionEvent([PlacementSpot(fight, fighter)]));

            // How many challenges are chosen in this fight. It goes here, after the kmk and before the
            // first jxg, which is where the real server puts it; and it goes TWICE, with the same
            // number, because the original repeats it after the cells. The empty kwk only goes with
            // the first one.
            // Challenges are about fighting monsters: they give a bonus on their loot. In a challenge
            // between players there is no loot to multiply, and the capture does not carry a single one.
            if (fight.Reglas.HayRetos) await ChallengeHandler.SendCountAsync(session, fight, primeraVez: true);

            // First of all, telling it THERE IS A FIGHT HERE. Without the kam the client has no fight
            // to hang what comes after on, and it can be seen blowing up in its own log when the jwq
            // reaches it, walking a list of fighters that does not exist. With the tactical map already
            // loaded and nothing drawn on it, which is exactly what used to happen.
            await session.SendAsync(new Game.FightPingsEvent(new Dictionary<int, int>(), new Dictionary<long, int>()));

            // A challenge is announced differently, and this is measured in «enviar desafio y el otro
            // acepta»: its kam arrives «f3=challenged f5=id f6=challenger», WITHOUT a type and without
            // a list of monsters, because there are none in front.
            var monsters = fight.Reglas.EnfrenteHayMonstruos && fight.TaxCollectorUuid == null
                ? fight.Rojo.Where(f => f.IsMonster).Select(f => f.MonsterId).ToArray() : [];
            // The f6 is who OPENED the fight, whoever receives it: the follower of the follow
            // capture gets Leader there (frame 162), the joiner of the sword capture Duel (17),
            // and in the challenge both views name the challenger. It was the receiver, which was
            // right only for the one who attacked.
            var type = FightTypeOf(fight);
            await session.SendAsync(new Game.FightStartingEvent(false, type, monsters, checked((int)fight.FightId), fight.ChallengerLeaderId));

            // And its kaa is six bytes with no countdown. In a challenge there is no placement clock:
            // it is not hidden, the real server simply sends none -- the fight starts when both press
            // ready and not when a time runs out.
            // The koliseo does have a clock: its kaa in the capture carries f5=592. The challenge does not.
            //
            // And the countdown is what is LEFT of it: 442 for the follower 0.7 s in, 403 for the
            // fourth player of the dungeon capture 4.6 s in. Whoever comes in late must not be
            // shown a full placement the server will not wait for.
            int timeLeft = fight.Reglas.KaaConCuentaAtras
                ? Math.Max(1, fight.PlacementDecisecondsLeft(fight.Reglas.RelojDeColocacion, DateTime.UtcNow)) : 0;
            await session.SendAsync(new Game.FightJoinEvent(false, true, timeLeft, type));

            // Each with HIS look, read from his own sheet.
            //
            // There was another bug here of the same kind as the shared placement one, and it only
            // shows with two people on the same side or looking from the other: the look was built with
            // «character», which is the sheet of WHOEVER RECEIVES the frames, and it was given to
            // everybody on the blue team. Against monsters it made no difference -- only the watcher was
            // on blue -- but in a challenge, from the challenged player's client, the challenger was drawn
            // with the challenged player's breed, sex and head. In a three against three koliseo it would
            // be the three teammates cloned.
            foreach (var fighter in fight.Todos)
                await session.SendAsync(PlacementAppearance(fight, fighter));

            int miBando = fight.EquipoDe(session.CharacterId);
            await session.SendAsync(new Game.FightPlacementPossiblePositionsEvent(
                new(fight.BluePlacementCells.ToArray(), fight.RedPlacementCells.ToArray()), TeamIdentity(miBando)));

            // And again how many challenges, with the same number. It is not a slip of the capture:
            // the real server sends it twice, here and before the kaa, in the seven captures that have
            // challenges.
            if (fight.Reglas.HayRetos)
            {
                await ChallengeHandler.SendCountAsync(session, fight);
                await ChallengeHandler.SendPlacementChoicesAsync(session, fight);
            }

            // After the cells, which is where the capture puts them: who is in the fight and the four
            // options.
            //
            // ONE kae, for the receiver's own side, with its leader and no members: every board of
            // the captures has exactly that -- the follow capture's 168, the sword capture's 23
            // (the red side, f6 = 1), the dungeon one's 184, both views of the challenge and the
            // koliseo. The member lists travel in the kae BEFORE the board (AfterFightOpenedAsync
            // and the join), which is what the two per-person kae here were standing in for: with
            // a party on one side they named a second leader for it.
            await session.SendAsync(TeamUpdate(fight, miBando, withMembers: false));

            // Each side's options with their state, the attackers' and, when the other side is
            // people, theirs too: both challenge captures show the kau with f1 = 1 (frames 29, 43).
            foreach (int side in fight.Reglas.EnfrenteHayMonstruos
                         ? new[] { FightInstance.Azules } : new[] { FightInstance.Azules, FightInstance.Rojos })
            {
                foreach (int option in Network.FightProtocol.FightOptions)
                {
                    await session.SendAsync(OptionUpdate(fight, side, option, fight.OptionOn(side, option)));
                }
            }

            await session.SendAsync(PlacementTurnList(fight));
            await session.SendAsync(new Game.FightEffectsRefreshEvent([]));
            await session.SendAsync(FightMapSnapshot(fight));

            // The list of challenges does NOT go here: the client asks for it (kwr) when the player
            // presses READY with challenges still to choose. See ChallengeHandler.SettingsAsync.

            Program.LogDebug($"[Fight] Preparation of fight #{fight.FightId}: " +
                             $"{fight.Azul.Count} against {fight.Rojo.Count}, " +
                             $"{fight.BluePlacementCells.Count} blue cells and " +
                             $"{fight.RedPlacementCells.Count} red.");
        }

        /// <summary>
        /// Which way one faces: towards the enemy in front of him.
        ///
        /// In the capture the player comes out with orientation 5 and the poutch with 1, which is
        /// exactly facing each other on the cells they occupied; they are not constants. It is worked
        /// out from the centre of the opposing side, so it changes with the quadrant one gets placed in.
        ///
        /// The grid is diagonal -- each row goes down half a cell and odd rows are shifted -- so first the
        /// cell is turned into diamond coordinates and then the sign of the difference is looked at.
        ///
        /// The table that was here was TURNED TWO STEPS and that is why the character stood looking to
        /// one side instead of at the creature. The good one comes from two places that agree:
        ///
        ///   - From the geometry. On the diamond, x = (row - row%2)/2 + column and
        ///     y = (row + row%2)/2 - column. Lowering y with the row fixed is raising the column, that
        ///     is going to the RIGHT of the screen; raising x with the column fixed is going down a row,
        ///     that is going DOWN. And WorldMoveHandler.FacingFor says right is 0, down 2, left 4 and up
        ///     6. So -y = 0, +x = 2, +y = 4, -x = 6.
        ///
        ///   - From the captures. The player comes out facing 5 from 285 and from 271 with the poutch
        ///     on 270, and 3 from 284 with the four poutchs down to the right. All three come out with
        ///     this table and none with the old one.
        /// </summary>
        private static int FacingFrom(int cell, IEnumerable<Fighter> enemies)
        {
            int count = 0, sumX = 0, sumY = 0;
            foreach (var enemy in enemies)
            {
                var (ex, ey) = Diamond(enemy.CellId);
                sumX += ex; sumY += ey; count++;
            }
            if (count == 0) return MonsterFacing;

            var (x, y) = Diamond(cell);
            int dx = (sumX / count) - x;
            int dy = (sumY / count) - y;

            // The eight directions, by the sign of each axis.
            if (dx > 0 && dy == 0) return 2;   // abajo
            if (dx > 0 && dy > 0) return 3;    // down and to the left
            if (dx == 0 && dy > 0) return 4;   // izquierda
            if (dx < 0 && dy > 0) return 5;    // up and to the left
            if (dx < 0 && dy == 0) return 6;   // up
            if (dx < 0 && dy < 0) return 7;    // up and to the right
            if (dx == 0 && dy < 0) return 0;   // derecha
            if (dx > 0 && dy < 0) return 1;    // down and to the right
            return MonsterFacing;
        }

        /// <summary>The cell in diamond coordinates, which is how the board is laid out.</summary>
        private static (int X, int Y) Diamond(int cell)
        {
            int row = cell / 14;
            int col = cell % 14;
            int x = (row - (row % 2)) / 2 + col;
            int y = (row + (row % 2)) / 2 - col;
            return (x, y);
        }

        /// <summary>Facing the opposing side, which is what the real server does.</summary>
        private static int FacingOf(FightInstance fight, Fighter fighter)
            => FacingFrom(fighter.CellId, fighter.TeamId == 0 ? fight.Rojo : fight.Azul);

        /// <summary>When there is nobody to face, the one the monsters carry in the capture.</summary>
        private const int MonsterFacing = 1;

        /// <summary>
        /// The sheet that travels during placement.
        ///
        /// In the capture nearly every characteristic goes with its slot set and no number inside: the
        /// real values do not arrive until the fight starts. Here the same is sent, with the action and
        /// movement points, which are the only ones the client draws in this phase.
        /// </summary>
        private static List<(int Characteristic, long Base, long Gear)> PlacementSheetOf(Fighter fighter)
            => FullSheetOf(fighter);

        /// <summary>
        /// A fighter's sheet, so that the regression guard can compare it with the real server's. The
        /// game does not use it.
        /// </summary>
        public static List<(int Characteristic, long Base, long Gear)> FichaParaLaGuardia(Fighter fighter)
            => FullSheetOf(fighter, told: false);

        /// <summary>"Daños sufridos x#1%" (damage taken x#1%), the multiplier Represalias sets.</summary>
        private const int DanoSufridoPorCiento = 1163;

        /// <summary>Multiplier on the final damage dealt. Its base is 100.</summary>
        private const int DanoFinalInfligidoCaracteristica = 107;

        // The characteristics that go into the damage formula, with the catalogue's numbers.
        private const int PotenciaCaracteristica = 25;
        private const int CriticoCaracteristica = 18;
        private const int DanoFijoCaracteristica = 16;
        private const int DanoCriticoCaracteristica = 86;

        /// <summary>A characteristic ready to go into a jxw, with its three slots.</summary>
        private static (int Characteristic, long Base, long Gear, long Buff) Refresco(
            Fighter ficha, int caracteristica, int ronda, bool enSuTurno = true)
        {
            var (suBase, suEquipo, suEmbrujo) = HuecosDeFicha(ficha, caracteristica, ronda, enSuTurno);
            return (caracteristica, suBase, suEquipo, suEmbrujo);
        }

        /// <summary>
        /// What a characteristic is worth RIGHT NOW, buffs included, to send it on its own.
        ///
        /// The points go apart -- they are what he has left to play this turn -- and the rest comes from
        /// what the sheet has plus whatever has been put on top, which is exactly the same count the
        /// full sheet at the start of the fight does.
        /// </summary>
        private static (long Base, long Equipo, long Embrujo) HuecosDeFicha(Fighter ficha,
                                                                            int caracteristica,
                                                                            int ronda,
                                                                            bool enSuTurno = true)
        {
            // The points are what he has left to play this turn, and they go in their own mould. And
            // outside his turn, what his next one starts with: after a removal on a monster
            // that is not playing, the real server's sheet reads its maximum less the removal
            // ("f5{f1=23 f2{f2=2}}" for three MP and one lost), not what it had left.
            if (caracteristica == ActionPointsCharacteristic)
                return (enSuTurno ? ficha.CurrentAP : Math.Max(0, ficha.MaxAP + ficha.Buffs.De(ActionPointsCharacteristic, ronda)), 0, 0);
            if (caracteristica == MovementPointsCharacteristic)
                return (enSuTurno ? ficha.CurrentMP : Math.Max(0, ficha.MaxMP + ficha.Buffs.De(MovementPointsCharacteristic, ronda)), 0, 0);

            // The shield is the points the fighter holds, in the base hole: "f5{f1=96 f2{f2=350}}"
            // in the Patada capture, and 700 after the second Patada.
            if (caracteristica == Managers.EffectEngine.ShieldCharacteristic) return (ficha.PuntosDeEscudo, 0, 0);

            // THIS IS WHERE THE PREVIEW HOLE WAS.
            //
            // This was a list written BY HAND -- first two cases, then thirteen -- in parallel with the full
            // sheet sent when the fight starts. And the problem was never which ones were missing, but that
            // it was a separate list: the full sheet has fifty-three entries and the copy always fell
            // short. Whatever was not in it fell into ficha.Otra(), which returns zero, and since the jxw
            // sends the ABSOLUTE value, the zero overwrote on the client the good number that had already
            // reached it.
            //
            // What it cost, measured on our own traffic log: damage multiplier 107 comes out at 100 in the
            // initial sheet, and fifty-six milliseconds later a jxw overwrote it with 10 -- effect 1171 adds
            // ten to it and here the base came out zero --. The client estimates the hit by MULTIPLYING by
            // it, so the preview came out divided by ten. And the same with the other ten multipliers and
            // with element damage 88 to 92, which the last batch did not cover either.
            //
            // Now the value is looked up in THE SAME sheet that was sent, so the two cannot drift apart
            // again: whatever is added there is covered here without touching anything.
            int buff = ficha.Buffs.De(caracteristica, ronda);
            foreach (var (cual, suBase, suEquipo) in FullSheetOf(ficha, conTraza: false, told: false))
            {
                if (cual == caracteristica) return (suBase, suEquipo, buff);
            }

            // These stats are absent from the initial sheet, but a refresh still replaces
            // the entire entry. Keep the fighter's existing contribution when the buff ends too.
            int gear = caracteristica switch
            {
                Stat.Heals or Stat.WithdrawActionPoints or Stat.WithdrawMovementPoints => ficha.Otra(caracteristica),
                84 => ficha.PushDamage,
                _ => 0,
            };
            return (0, gear, buff);
        }

        /// <summary>
        /// One of a fighter's damage percentages as the blow reads it: the base of 100, what his
        /// gear moves it by and what his states do (DamagePercentages). Never below zero.
        /// </summary>
        private static int PercentageOf(Fighter fighter, int characteristic, int round)
            => Math.Max(0, 100 + ConBonos(fighter, characteristic, fighter.Otra(characteristic), round));

        /// <summary>
        /// The TOTAL of a characteristic: what the fighter already carries -- base, scrolls and
        /// equipment, worked out when he was set up -- plus whatever the spells have put on him while
        /// the fight lasts.
        ///
        /// Buffs drop by themselves when their round comes, so the bonus is withdrawn without doing
        /// anything else, and since they live in the fight's fighter and not in the character, nothing
        /// stays stuck on going back to roleplay.
        /// </summary>
        private static int ConBonos(Fighter quien, int caracteristica, int loQueYaTiene, int ronda)
        {
            if (caracteristica <= 0) return loQueYaTiene;
            return loQueYaTiene + quien.Buffs.De(caracteristica, ronda);
        }

        /// <summary>
        /// The target's percentage resistance to an element as the blow reads it: what he carries,
        /// plus the rows on him of that element's resistance (33 to 37) and of every element's (101).
        /// The blow read only what he carries: the Giant Kralamoure's Vulnérabilité de la Tourbière,
        /// «-900 % resistencia» on 101, was put on him and changed nothing, and he took one point a
        /// blow at 900 % for the whole fight.
        /// </summary>
        internal static int ResistenciaDeLaVictima(Fighter target, Jondo.Unity.World.Fights.ElementType element, int round)
        {
            int ofTheElement = element switch
            {
                Jondo.Unity.World.Fights.ElementType.Earth => 33,
                Jondo.Unity.World.Fights.ElementType.Fire => 34,
                Jondo.Unity.World.Fights.ElementType.Water => 35,
                Jondo.Unity.World.Fights.ElementType.Air => 36,
                _ => 37,
            };
            // A character's total stops at 50 % (Fighter.MaxResistCharacter): gear and spells together.
            return target.CappedResistance(target.GetResPctForElement(element)
                                           + target.Buffs.De(ofTheElement, round)
                                           + target.Buffs.De(EveryElementResistance, round));
        }

        /// <summary>Characteristic 101, «% resistencia» on every element (effects 1076 and 1077).</summary>
        private const int EveryElementResistance = 101;

        /// <summary>
        /// The target's flat reduction to an element, 54 to 58 (Earth, Fire, Water, Air and
        /// NeutralElementReduction in the client's StatId), with the rows on him: taken off the blow
        /// before its percentage resistance (ham.bndh, gvq.bmci).
        /// </summary>
        internal static int ReduccionFijaDeLaVictima(Fighter target, Jondo.Unity.World.Fights.ElementType element, int round)
        {
            int cual = element switch
            {
                Jondo.Unity.World.Fights.ElementType.Earth => 54,
                Jondo.Unity.World.Fights.ElementType.Fire => 55,
                Jondo.Unity.World.Fights.ElementType.Water => 56,
                Jondo.Unity.World.Fights.ElementType.Air => 57,
                _ => 58,
            };
            return ConBonos(target, cual, target.Otra(cual), round);
        }

        /// <summary>98, DamagePercentSpell: a % added to the characteristics for a spell's blow (hal.bncy).</summary>
        private const int DanoPorCientoHechizos = 98;

        /// <summary>103, WeaponPower: the same for a weapon's blow (hal.bncy).</summary>
        private const int PotenciaDeArmas = 103;

        /// <summary>31, WeaponDamagePercent: a multiplier on the blow and its flat bonuses (hal.bnde).</summary>
        private const int DanoPorCientoArmas = 31;

        /// <summary>87, CriticalDamageReduction: the target's, taken off a critical blow (ham.bndh).</summary>
        private const int ReduccionCritica = 87;

        /// <summary>197, the characteristic of "#1% de daños" (4041) in the Effects table: a percentage of all he deals.</summary>
        internal const int AllDamagePercent = 197;

        /// <summary>The characteristic that feeds each element in the damage formula.</summary>
        private static int CaracteristicaDelElemento(Jondo.Unity.World.Fights.ElementType elemento)
            => elemento switch
            {
                Jondo.Unity.World.Fights.ElementType.Earth => 10,       // fuerza
                Jondo.Unity.World.Fights.ElementType.Fire => 15,        // inteligencia
                Jondo.Unity.World.Fights.ElementType.Water => 13,       // suerte
                Jondo.Unity.World.Fights.ElementType.Air => 14,         // agilidad
                _ => 10,                                                // neutral goes with strength
            };

        /// <summary>
        /// A number from 0 to 100 with decimals, for loot chances.
        ///
        /// It comes from the same Random as everything else and with the same lock. Drop percentages
        /// carry real decimals -- the red piwi boss's bag of lemons drops at 3% -- so rounding to an
        /// integer would change what drops.
        /// </summary>
        private static double TirarPorcentaje()
        {
            lock (_dado) return _dado.NextDouble() * 100.0;
        }

        /// <summary>
        /// The critical roll: a number from zero to ninety-nine against the percentage.
        /// </summary>
        private static bool TirarCritico(int porciento)
        {
            if (porciento <= 0) return false;
            if (porciento >= 100) return true;
            lock (_dado) return _dado.Next(100) < porciento;
        }

        /// <summary>
        /// A monster as it fights: its grade's life, points, characteristics, resistances and
        /// dodges, standing on a cell. What a fight puts on the board -- and what a dream's
        /// bestiary shows before the fight, from this same method so the two never disagree.
        /// </summary>
        /// <param name="grade">
        /// The grade's sheet when a rule changed it, instead of the world's: an adventure fight's
        /// monster brought to the strongest character's level (Managers.AdventureScaling).
        /// </param>
        internal static Fighter BuildMonsterFighter(MobSpawnManager.MobMember member, long monFighterId, int monCellId,
                                                    MonsterGradeStats? grade = null)
        {
            int boneId = 1;
            string look = member.Monster?.Look ?? "";
            if (!string.IsNullOrEmpty(look))
            {
                string stripped = look.Trim('{', '}');
                string[] parts = stripped.Split('|');
                if (parts.Length > 0 && int.TryParse(parts[0], out int parsedBone))
                {
                    boneId = parsedBone;
                }
            }

            int monLevel = member.Level > 0 ? member.Level : 1;
            int monsterId = member.Monster?.Id ?? 0;
            int gradeIdx = member.GradeIndex;

            var dbStats = grade ?? DatabaseManager.GetMonsterGradeStats(monsterId, gradeIdx);

            var monsterFighter = new Fighter
            {
                Id = monFighterId,
                Name = $"Monster_{monsterId}",
                Look = look,
                TeamId = 1,
                CellId = monCellId,
                IsMonster = true,
                MonsterId = monsterId,
                GradeIndex = gradeIdx,
                Level = dbStats?.Level ?? monLevel,
                MaxHP = dbStats?.LifePoints ?? (40 + (monLevel * 8)),
                MaxAP = dbStats?.ActionPoints ?? 6,
                MaxMP = dbStats?.MovementPoints ?? 3,
                Initiative = dbStats != null ? (dbStats.Agility + dbStats.Strength + dbStats.Intelligence + dbStats.Chance + dbStats.Wisdom) : (50 + monLevel),
                Strength = dbStats?.Strength ?? (5 + monLevel),
                Intelligence = dbStats?.Intelligence ?? (5 + monLevel / 2),
                Chance = dbStats?.Chance ?? (5 + monLevel / 2),
                Agility = dbStats?.Agility ?? (5 + monLevel / 2),
                NeutralResPct = dbStats?.NeutralResistance ?? Math.Min(50, monLevel / 3),
                EarthResPct = dbStats?.EarthResistance ?? Math.Min(50, monLevel / 4),
                FireResPct = dbStats?.FireResistance ?? Math.Min(50, monLevel / 4),
                WaterResPct = dbStats?.WaterResistance ?? Math.Min(50, monLevel / 4),
                AirResPct = dbStats?.AirResistance ?? Math.Min(50, monLevel / 4),
                LookBoneId = boneId,
                // Not the spells its template gives level 0 at this grade: they are not its own
                // there. Toxina (5187) holds Rassemblement du gang twice, 10116 at levels 40-80
                // («1,40;2,60;3,80;0,100...») and 10115 from 100 («0,40;0,60;0,80;1,100...»);
                // both were kept, the absent one at a made-up grade 1.
                SpellIds = dbStats?.SpellIds.Where(s => !dbStats.SpellsAbsentAtGrade.Contains(s)).ToList() ?? new List<int>(),
                SpellGrades = dbStats?.SpellGrades ?? new Dictionary<int, int>(),
                // gradeXp from the monster template: the experience it awards on death, the
                // same figure the client shows when hovering over the group.
                XpReward = dbStats?.GradeXp ?? 0
            };
            // Hardcore (the server's settings): three times the life and the characteristics.
            if (ServerSettings.Current.Hardcore)
            {
                int factor = ServerSettings.HardcoreStatsFactor;
                monsterFighter.MaxHP *= factor;
                monsterFighter.Strength *= factor;
                monsterFighter.Intelligence *= factor;
                monsterFighter.Chance *= factor;
                monsterFighter.Agility *= factor;
                monsterFighter.Initiative *= factor;
            }
            monsterFighter.CurrentHP = monsterFighter.MaxHP;
            monsterFighter.Otras[Fighter.CaracteristicaDeErosion] = Fighter.ErosionBase;
            monsterFighter.CurrentAP = monsterFighter.MaxAP;
            monsterFighter.CurrentMP = monsterFighter.MaxMP;

            // What it dodges and what it removes: the grade's own dodge plus a tenth of its
            // wisdom for the one, a tenth of its wisdom for the other.
            int sabiduriaDelBicho = dbStats?.Wisdom ?? 0;
            monsterFighter.Otras[Managers.EffectEngine.EsquivaPA] = (dbStats?.PaDodge ?? 0) + sabiduriaDelBicho / 10;
            monsterFighter.Otras[Managers.EffectEngine.EsquivaPM] = (dbStats?.PmDodge ?? 0) + sabiduriaDelBicho / 10;
            monsterFighter.Otras[Managers.EffectEngine.RetiraPA] = sabiduriaDelBicho / 10;
            monsterFighter.Otras[Managers.EffectEngine.RetiraPM] = sabiduriaDelBicho / 10;

            // Escape and tackle: a tenth of its agility, and the grade's own bonus on top. That is
            // the sheet of every plain monster the captures fight -- 492 at agility 44, 48, 52 and
            // 56 carries 4, 4, 5 and 5 of each, the Dopeul's 3286 at 800 carries 80 -- and the
            // same tenth the client gives a player (Translations 1113698). Whether it tackles at
            // all is its template's.
            SetTackleSheet(monsterFighter, dbStats?.Agility ?? 0,
                           dbStats?.TackleEvadeBonus ?? 0, dbStats?.TackleBlockBonus ?? 0);
            monsterFighter.TemplateAllowsTackle = Managers.MonsterFlags.AllowsTackle(monsterId);

            // The spells that are born waiting: their grade's InitialCooldown, as a player's are.
            // 75 bosses' spells could be cast on the first turn that the game holds back.
            foreach (int hechizo in monsterFighter.SpellIds)
            {
                int suGrado = monsterFighter.SpellGrades.TryGetValue(hechizo, out int gg) ? gg : 1;
                int espera = BornWaiting(hechizo, suGrado);
                if (espera > 0) monsterFighter.Recarga[hechizo] = espera;
            }

            // Its behaviour: the grade's startingSpellId, a SpellLevels.Id, held as an attitude the
            // way a summon holds its own spell -- cast when the fight starts, fired at every turn
            // start and turn end, every hit. It is where a boss keeps what makes him one: Conde
            // Kontatrás's Carrillón makes him invulnerable, drops the glyph that kills whoever
            // stands in line and alternates his odd and even turns. 157 of the 209 bosses have
            // one; none of them was ever cast.
            monsterFighter.Conducta = Managers.SpellCriteria.SpellOfLevel(dbStats?.StartingSpellLevelId ?? 0);

            return monsterFighter;
        }

        /// <summary>
        /// The cells a fight on this arena is placed from: the fight-walkable ones, or the inner
        /// walkable ones of the map when it has none.
        /// </summary>
        internal static List<int> PlacementGround(long arenaMapId)
        {
            var enCombate = MapManager.GetFightWalkable(arenaMapId);
            return enCombate != null && enCombate.Count > 0
                ? new List<int>(enCombate)
                : MobSpawnManager.GetInnerWalkableCells(arenaMapId);
        }

        /// <summary>
        /// Where the monsters of a fight on this map will stand, in the order of the group: the
        /// red placement cells, computed the way a fight computes them.
        /// </summary>
        public static IReadOnlyList<int> DefenderPlacement(long mapId) => Placement(mapId).Defenders;

        /// <summary>
        /// Both teams' placement cells for the next fight on this map: what its preview (L, the kaz)
        /// shows and what that fight will have.
        /// </summary>
        public static (List<int> Attackers, List<int> Defenders) Placement(long mapId)
        {
            var (attackers, defenders) = NextPlacement(mapId, MapManager.ResolveArenaMapId(mapId));
            return (attackers.ToList(), defenders.ToList());
        }

        /// <summary>The next fight's placement on each arena, drawn ahead and kept until a fight takes it.</summary>
        private static readonly ConcurrentDictionary<long, (List<int> Attackers, List<int> Defenders)> _nextPlacement = new();

        /// <summary>
        /// The placement the next fight on this arena will have. It is drawn anew for every fight
        /// (PlacementLayout), but ahead of it: the preview shows the cells the fight will really
        /// use, and a new draw only after a fight has taken them. Drawn at the start of the fight,
        /// the preview showed one placement -- the fixed one -- and the fight had another. A dream's
        /// room keeps its fixed one, which its bestiary tells beforehand.
        /// </summary>
        internal static (List<int> Attackers, List<int> Defenders) NextPlacement(long mapId, long arenaMapId)
        {
            if (Managers.Dreams.IsDreamMap(mapId)) return Drawn(mapId, arenaMapId, null);
            // A dungeon room's fight is placed on its board's own cells, the same every time, as
            // the game does: the ones the client marks in the board's cellsData[] (DungeonPlacements).
            if (Managers.DungeonManager.IsRoom(mapId) && Managers.DungeonPlacements.Of(mapId, arenaMapId) is { } official)
                return (official.Blue, official.Red);
            // A room with no board of its own (most boss rooms, the expeditions) is fought on itself,
            // on the cells it flags: drawn at random, the fight landed on the map's edge, among the
            // scenery, where nobody could see it.
            if (Managers.DungeonManager.IsRoom(mapId) && arenaMapId == mapId
                && Managers.MapPlacements.Of(mapId) is { } own
                && own.Blue.Count >= PlacementLayout.PerTeam && own.Red.Count >= PlacementLayout.PerTeam)
                return (own.Blue, own.Red);
            // A dungeon map that is none of its rooms -- the exit where Sombra's soul is fought -- fights
            // on a room's board, and on that board's own cells too.
            if (Managers.DungeonPlacements.OnBoard(arenaMapId) is { } board) return (board.Blue, board.Red);
            return _nextPlacement.GetOrAdd(arenaMapId, arena => Drawn(mapId, arena, Random.Shared));
        }

        /// <summary>
        /// A monster whose behaviour takes it to a cell of its side's placement and lays its body
        /// round it (EffectEngine.WhereTheBehaviourStands) starts the fight on that cell, and the rest
        /// of its group on the side's other cells, off that body.
        /// </summary>
        /// <remarks>
        /// The Cólera de la Protectora (32881) teleports to cell 261 at the back of her board and lays
        /// her «hitbox» on the eight cells round it; Dofus pour les noobs' placement picture has her
        /// there already, her Charbosaures in front. Her board's monster cells begin 246, 260, 261,
        /// two of her body's and her own: a Charbosaure placed on 261 left her teleport undone, and
        /// her body was short of the cells they stood on.
        /// </remarks>
        internal static void StandWhereTheirBehaviourTakesThem(FightInstance fight, IReadOnlyList<Fighter> monsters)
        {
            var side = fight.RedPlacementCells;
            if (side == null || side.Count == 0) return;
            foreach (var boss in monsters)
            {
                if (boss.Conducta.Spell == 0) continue;
                var (home, body) = Managers.EffectEngine.WhereTheBehaviourStands(boss.Conducta.Spell, boss.Conducta.Grade);
                if (home < 0 || !side.Contains(home)) continue;
                var claimed = new HashSet<int>(body) { home };
                if (monsters.FirstOrDefault(m => m != boss && m.CellId == home) is { } onHome) onHome.CellId = boss.CellId;
                boss.CellId = home;
                foreach (var other in monsters)
                {
                    if (other == boss || !claimed.Contains(other.CellId)) continue;
                    int free = side.FirstOrDefault(c => !claimed.Contains(c) && !monsters.Any(m => m.CellId == c), -1);
                    if (free >= 0) other.CellId = free;
                }
            }
        }

        /// <summary>A fight takes its arena's next placement; the one after is drawn when next asked for.</summary>
        internal static (List<int> Attackers, List<int> Defenders) TakePlacement(long mapId, long arenaMapId)
        {
            var placement = NextPlacement(mapId, arenaMapId);
            _nextPlacement.TryRemove(arenaMapId, out _);
            return placement;
        }

        private static (List<int> Attackers, List<int> Defenders) Drawn(long mapId, long arenaMapId, Random? dice)
        {
            var fight = new FightInstance(0, mapId, arenaMapId);
            fight.GeneratePlacementCells(PlacementGround(arenaMapId), dice!);
            return (fight.BluePlacementCells.ToList(), fight.RedPlacementCells.ToList());
        }

        /// <summary>The same numbers datos/characteristics.json uses.</summary>
        private const int ActionPointsCharacteristic = 1;
        private const int VitalityCharacteristicId = 11;
        private const int MovementPointsCharacteristic = 23;

        /// <summary>Plain range, the one that adds to ALL spells.</summary>
        private const int AlcanceCaracteristica = 19;
        private const int LifeCharacteristic = 0;

        /// <summary>
        /// The rest of the character's sheet: what plays no part in any of the server's calculations but
        /// the client draws, and which went ALL at zero.
        ///
        /// Two of these are noticed playing: dodge and lock. With 170 agility one must have 17 dodge,
        /// which is plenty for a piwi not to lock you; sending zero, the client believed you were locked
        /// and warned that you would lose points by moving.
        ///
        /// The bases are the usual ones -- dodge and lock come from agility, the dodges from wisdom, at a
        /// tenth -- and the equipment part is set by GetEquipBonus, which since it adds per
        /// characteristic and with sign already knows all of these: 752 adds dodge and 754 subtracts it,
        /// 160 adds AP dodge and 162 subtracts it, and so on.
        /// </summary>
        private static void RellenarLaFicha(GameSession session, Fighter quien)
        {
            var state = session.State;
            var stats = session.Combat;
            void Poner(int caracteristica, int baseDelPersonaje)
                => quien.Otras[caracteristica] = baseDelPersonaje + stats.GetEquipBonus(caracteristica);

            const int PorCadaDiez = 10;
            int agilidad = quien.Agility;
            int sabiduria = state.TotalWisdom + stats.GetEquipBonus(12);

            Poner(78, agilidad / PorCadaDiez);    // huida
            Poner(79, agilidad / PorCadaDiez);    // placaje
            Poner(27, sabiduria / PorCadaDiez);   // action point dodge
            Poner(28, sabiduria / PorCadaDiez);   // movement point dodge
            // Retira PA: a tenth of wisdom, plus the gear's 410/411; MP reduction likewise, 412/413.
            // And what a game master gave himself with ".stats retpa|retpm".
            Poner(82, sabiduria / PorCadaDiez + state.StaffApReduction);
            Poner(83, sabiduria / PorCadaDiez + state.StaffMpReduction);
            Poner(12, state.TotalWisdom);         // wisdom
            Poner(49, 0);                         // flat heals
            Poner(26, 0);                         // summons
            Poner(50, 0);                         // reflect
            // TEN, NOT ZERO. The sheet sent to the client already said (75, base 10) -- see
            // FullSheetOf -- while the server kept its own copy at zero: the client showed 10%
            // erosion and the server never eroded anybody, and every damage block on a player
            // went out without its f5. The one byte that told our hits apart from the real ones.
            Poner(75, Fighter.ErosionBase);       // erosion
            Poner(101, 0);                        // % damage resistance
            Poner(102, 0);
            Poner(95, 0); Poner(96, 0); Poner(97, 0);
            // The flat reductions, one per element (Earth to NeutralElementReduction in the client's
            // StatId): what a blow of that element loses before the percentage.
            foreach (int cual in new[] { 54, 55, 56, 57, 58 }) Poner(cual, 0);
            // What a blow's damage reads besides (DamageCalculator): the % bonus of spells (98) and
            // of weapons (103), the weapon damage percent (31) and the critical reduction (87).
            foreach (int cual in new[] { DanoPorCientoHechizos, PotenciaDeArmas, DanoPorCientoArmas, ReduccionCritica })
                Poner(cual, 0);
            // Push: 84 is the DAMAGE done by pushing and 85 the RESISTANCE to being pushed. They
            // were swapped: push damage was sent in the resistance slot, and that is why the sheet
            // showed 130 in the resistance column.
            Poner(84, 0);
            Poner(85, 0);
            // The damage percentages, as the gear moves their base of 100 (DamagePercentages).
            foreach (int percentage in Managers.DamagePercentages.All) Poner(percentage, 0);
        }

        /// <summary>
        /// The eleven damage multipliers, which the real server ALWAYS sends at a hundred.
        ///
        /// They are the reason the damage preview did not show. The client estimates the hit by
        /// multiplying by them, and whatever does not arrive is worth zero: any calculation multiplied
        /// by zero over a hundred gives zero, and a zero is not drawn. The player's real sheet carries
        /// all eleven, all with base one hundred, and so does the monster's.
        /// </summary>
        private static readonly int[] Multiplicadores =
            { 107, 150, 120, 121, 122, 123, 124, 125, 141, 142, 143 };

        /// <summary>
        /// The fighter's sheet, with the default characteristics in the real jxb's order.
        ///
        /// It used to send twenty-one. The missing ones were not decoration: besides the eleven
        /// multipliers, 85 was missing -- fixed push, which is exactly what feeds the DISPLACEMENT preview
        /// of spells that push -- and range.
        ///
        /// The same one is sent in placement and in the fight. The real server does too: in the
        /// placement jxg the player carries his values and only the monster goes with the slots empty.
        /// </summary>
        /// <param name="conTraza">
        /// The [FICHA] line of the log. It is off when the one asking is ValorDeFicha, which calls this
        /// once for each characteristic a buff moves: with the trace on it filled the log with copies of
        /// the same sheet several times per turn.
        /// </param>
        /// <param name="told">
        /// Whether the sheet goes out whole: then its life top is the one the clients hold from now
        /// on (see RefrescarLaVidaAsync). A lookup of one of its numbers sends none of it.
        /// </param>
        private static List<(int Characteristic, long Base, long Gear)> FullSheetOf(Fighter fighter,
                                                                                   bool conTraza = true,
                                                                                   bool told = true)
        {
            if (told) fighter.LifeTopTold = fighter.MaxHP;
            int Own(int characteristic) => fighter.BasePoints.TryGetValue(characteristic, out var p) ? p.Own : 0;
            int Scrolled(int characteristic) => fighter.BasePoints.TryGetValue(characteristic, out var p) ? p.Scrolled : 0;
            var summonCharacteristic = SummonCharacteristicFor(fighter);
            var ficha = new List<(int, long, long)>
            {
                (ActionPointsCharacteristic, fighter.MaxAP, 0),
                (MovementPointsCharacteristic, fighter.MaxMP, 0),
                // The five percentage resistances, IN THE RIGHT-HAND SLOT.
                //
                // They went in the left one -- the invested points one -- and the real server sends them
                // in the equipment one: measured on the jxb of «combate contra 4 poutchs», where all
                // five come out as f7 and none as f2. Put in the wrong slot, the client reads zero
                // where there is something.
                (37, 0, fighter.NeutralResPct),
                (33, 0, fighter.EarthResPct),
                (35, 0, fighter.WaterResPct),
                (36, 0, fighter.AirResPct),
                (34, 0, fighter.FireResPct),
                (58, 0, fighter.Otra(58)), (54, 0, fighter.Otra(54)), (56, 0, fighter.Otra(56)),
                (57, 0, fighter.Otra(57)), (55, 0, fighter.Otra(55)),
                // Push and critical resistance are used by the damage preview.
                (85, 0, fighter.Otra(85)),
                (ReduccionCritica, 0, fighter.Otra(ReduccionCritica)),
                (101, 0, fighter.Otra(101)),
                (27, 0, fighter.Otra(27)), (28, 0, fighter.Otra(28)), (93, 3, 0),
                (79, 0, fighter.Otra(79)), (78, 0, fighter.Otra(78)),

                // The WHOLE life, the player's as well.
                //
                // For a while only the life the level gives was sent, because with the sheet half
                // done -- twenty-one characteristics -- the client mixed ours with what it knew of the
                // items and the bar came out doubled. With the full sheet it no longer mixes: it keeps
                // ours, and sending only the level's left the character with 1,050 life in the middle
                // of the fight.
                // The maximum he has now, less his vitality, which goes in its own 11: the client
                // draws the top of the bar as characteristic 0 less the erosion (102) PLUS the total
                // of vitality (hl.ndu in the 3.6.10.11 client, read with Ghidra over the REA IL2CPP
                // seeds; hl.ndt adds 97 and 102 for the life he has). Sent whole in 0 with 11 at
                // zero, the bar was right and the sheet showed no vitality; sent whole in 0 with 11
                // filled, the character went into a fight with 7,856 life where he has 4,453 --
                // his 3,403 vitality twice. The sum, and so the life refresh told against it
                // (LifeTopTold), is the same maximum either way.
                (LifeCharacteristic, fighter.MaxHP - fighter.Vitality, 0),

                // A character's own points in the base slot and the rest in the equipment's, less
                // his scrolls, which go in their own slot (ScrollsOf, FightProtocol.SheetEntry).
                (10, Own(10), fighter.Strength - Own(10) - Scrolled(10)),
                (11, Own(11), fighter.Vitality - Own(11) - Scrolled(11)),
                (13, Own(13), fighter.Chance - Own(13) - Scrolled(13)),
                (14, Own(14), fighter.Agility - Own(14) - Scrolled(14)),
                (15, Own(15), fighter.Intelligence - Own(15) - Scrolled(15)),
                (16, 0, fighter.FlatDamage),
                (18, 0, fighter.CriticalBonus),
                (19, 0, fighter.Range),
                (25, 0, fighter.Power),
                (CaracteristicaDeInvocaciones, summonCharacteristic.Base,
                 summonCharacteristic.Gear),
                (50, 0, fighter.Otra(50)), (75, Fighter.ErosionBase, fighter.Otra(75) - Fighter.ErosionBase),
                // 84, push damage, went here. The real server DOES NOT SEND IT: its sheet has 53
                // entries and 84 is in none of them, while 85 -- push resistance -- is. And we put it
                // right at position 33, which is where the elemental damages start (88 to 92), so
                // it was an entry the client does not expect, placed right in front of the five
                // that feed the damage preview.
                (88, 0, fighter.EarthDamage),
                (89, 0, fighter.FireDamage),
                (90, 0, fighter.WaterDamage),
                (91, 0, fighter.AirDamage),
                (92, 0, fighter.NeutralDamage),
                (95, 0, fighter.Otra(95)), (96, 0, fighter.Otra(96)),

                // 97 is the life he is missing, and it is the ONLY way the client has of knowing the life
                // of the character it controls: it works out the others' by itself from the hits.
                // It was nailed at zero, so the player's bar stayed full the whole fight.
                // It also goes here so that a reconnection to a fight in progress draws the right life.
                // Against the top in the 0 above, and its f8 empty: the client takes that one off
                // the life itself, not off the top -- with the erosion in it, every list sent again
                // mid-fight (a summon, a death, a refresh) drew each bar that much under the server's.
                (Network.FightProtocol.TemporaryLifeMalus,
                 fighter.CurrentHP - fighter.MaxHP, 0),
                (102, 0, fighter.Otra(102)),
            };

            // Critical damage belongs to the attacker. Keep it separate from the target's resistance.
            if (fighter.CriticalDamage != 0)
                ficha.Add((DanoCriticoCaracteristica, 0, fighter.CriticalDamage));

            // At a hundred, and the eight damage percentages with what the gear moves them by.
            foreach (int cual in Multiplicadores) ficha.Add((cual, 100, fighter.Otra(cual)));

            // TRACE of the sheet: it is WHAT THE CLIENT SEES to work out its damage preview. If
            // power, damages and elementals come out there with their right numbers and the preview
            // still shows only the base damage, then the one not doing the calculation is the
            // client, and what else it expects has to be looked at.
            //
            // Only the one of the character the player controls: the monsters' would fill the log
            // and is not the one being measured.
            if (conTraza && !fighter.IsMonster)
            {
                var interesan = new[] { 10, 11, 13, 14, 15, 16, 18, 19, 25, 84, 88, 89, 90, 91, 92 };
                var pintado = new List<string>();
                foreach (var (cual, baseV, extra) in ficha)
                {
                    if (Array.IndexOf(interesan, cual) < 0) continue;
                    pintado.Add($"{cual}={baseV}+{extra}");
                }
                Program.LogDebug($"[SHEET] {fighter.Id}: " + string.Join(" ", pintado));
            }

            return ficha;
        }

        /// <summary>
        /// A monster's look in a fight: the whole of it when its look string is known -- colours,
        /// bones, scale, skins, as on the map (ConnectionProtocol.MonsterLook) and as the real
        /// server sends it in jxg and jxb, 213 times with the scale in the fight captures --, the
        /// bones alone otherwise.
        /// </summary>
        /// <remarks>
        /// A summon goes by its bone, as its jwe 181 draws it (<see cref="Managers.Summon.PlantillaDelAspecto"/>):
        /// its look string is the one its template's referral leads to, and that can be another
        /// creature altogether -- the Syncro's «{8139}» leads to the Cuadrabz solitario's, the
        /// Cómplice's «{8146}» to the Ídolo tecnomágico's --, which is what a reconnection drew.
        /// </remarks>
        private static byte[] MonsterLook(Fighter fighter)
        {
            if (string.IsNullOrEmpty(fighter.Look) || (fighter.EsInvocado && fighter.DoubleOf == 0 && fighter.LookBoneId > 0))
            {
                var look = Network.Pb.New().Var(2, 3).VarIfNotZero(3, fighter.LookBoneId);
                int scale = fighter.EsInvocado && fighter.DoubleOf == 0
                    ? Managers.Summons.De(fighter.MonsterId, fighter.GradeIndex)?.LookScale ?? 0 : 0;
                if (scale > 0) look.Packed(5, new long[] { scale });
                return look.Build();
            }
            return ConnectionProtocol.MonsterLook(fighter.Look,
                ServerSettings.Current.Hardcore && fighter.TaxCollectorFirstName == 0).Build();
        }

        /// <summary>
        /// Who a monster-side fighter is: a tax collector by its names, any other monster by its
        /// grade, its template and its level. A monster's grade is kept from zero and a summon's
        /// from one, as its template's grades number them (Summons.Characteristics).
        /// </summary>
        private static Network.Pb IdentityOf(Fighter fighter)
            => fighter.IsCompanion
                ? Network.FightProtocol.CompanionIdentity(fighter.CompanionOwner,
                      DatabaseManager.GetCharacterById(fighter.CompanionOwner)?.Name ?? "", fighter.CompanionId, fighter.Level)
                : fighter.TaxCollectorFirstName > 0
                ? Network.FightProtocol.TaxCollectorIdentity(fighter.TaxCollectorFirstName,
                                                             fighter.TaxCollectorLastName, fighter.MonsterId)
                : Network.FightProtocol.MonsterIdentity(fighter.EsInvocado ? fighter.GradeIndex : fighter.GradeIndex + 1,
                                                        fighter.MonsterId, fighter.Level);

        /// <summary>
        /// A character's scrolls per characteristic, which every sheet of his carries in their own
        /// slot (FightProtocol.SheetEntry's additional) and FullSheetOf leaves out of the equipment's.
        /// Null for a fighter with none.
        /// </summary>
        internal static IReadOnlyDictionary<int, long>? ScrollsOf(Fighter? fighter)
            => fighter == null || fighter.BasePoints.Count == 0
                ? null
                : fighter.BasePoints.ToDictionary(p => p.Key, p => (long)p.Value.Scrolled);

        /// <summary>Whose summon a fighter is, for its sheet's f1; zero for anybody else.</summary>
        private static long SummonerOf(Fighter fighter) => fighter.EsInvocado ? fighter.Invocador : 0;

        /// <summary>
        /// A double (180) in a legacy fighter block:
        /// dressed as the character it copies, as an illusion is for the other side
        /// (<see cref="Network.FightProtocol.BuildIllusion"/>), and its owner's summon by the sheet.
        /// </summary>
        /// <remarks>
        /// Not the jwe 180's named identity (<see cref="Network.FightProtocol.DoubleIdentity"/>):
        /// the block's creature case has room only for a tax collector (f1) and a monster (f2 {
        /// grade, template, level }), and the double's f2 { name, level } read there made its
        /// level the template -- a level-200 Sram's double came back from a jxb as monster 200,
        /// the «Dragopavo pelirrojo salvaje», in the turn bar and on hovering it.
        /// </remarks>
        private static Network.Pb DoubleBlock(FightInstance fight, Fighter doble, byte[] look)
        {
            var original = fight.Todos.FirstOrDefault(f => f.Id == doble.DoubleOf);
            var ficha = original != null && original.IsBot ? null : DatabaseManager.GetCharacterById(doble.DoubleOf);
            int breed = ficha?.Breed ?? original?.Breed ?? 0;
            int sex = ficha?.Sex ?? original?.Sex ?? 0;
            return Network.FightProtocol.FighterBlock(
                doble.CellId, FacingOf(fight, doble), doble.Id, FullSheetOf(doble), look,
                Network.FightProtocol.PlayerIdentity(breed, doble.Name, sex, doble.Level),
                isMonster: false, alive: doble.IsAlive, team: doble.TeamId, summoner: SummonerOf(doble));
        }

        /// <summary>The current transformation also travels on reconnection and spectator snapshots.</summary>
        internal static byte[] CurrentFightLook(FightInstance fight, Fighter fighter)
        {
            byte[] normal = NormalFightLook(fighter);
            return AppearanceLook(normal, fighter.Buffs.AparienciaEn(fight.RoundNumber)) ?? normal;
        }

        private static byte[] AppearanceLook(byte[] normal, int appearance)
        {
            if (appearance == 0) return normal;
            string full = Managers.Cosmetics.AppearanceLook(appearance);
            if (!string.IsNullOrEmpty(full)) return ConnectionProtocol.MonsterLook(full, false).Build();
            int bones = Managers.Cosmetics.AppearanceBones(appearance);
            return bones > 0 ? Network.FightProtocol.WithRootBones(normal, bones) : null;
        }

        /// <summary>
        /// The normal look the fighter had on entering this fight; <paramref name="onFoot"/>, the
        /// same without its mount.
        /// </summary>
        private static byte[] NormalFightLook(Fighter fighter, bool onFoot = false)
        {
            // A double (180) wears the look of the character it copies.
            if (fighter.IsMonster && fighter.DoubleOf == 0) return MonsterLook(fighter);
            if (fighter.IsBot) return (onFoot ? fighter.BotLookOnFoot : null) ?? fighter.BotLook ?? Array.Empty<byte>();

            // A monster he fights as (FightIncarnation): its look, or the guardian's he chose.
            if (!string.IsNullOrEmpty(fighter.IncarnationLook))
                return ConnectionProtocol.MonsterLook(fighter.IncarnationLook, false).Build();

            var character = DatabaseManager.GetCharacterById(fighter.DoubleOf != 0 ? fighter.DoubleOf : fighter.Id);
            return character != null
                ? Managers.CharacterLookBuilder.BuildLook(character, onFoot: onFoot, session: SessionRegistry.PlayerOrCompanion(character.Id))
                : Array.Empty<byte>();
        }

        /// <summary>
        /// Announces a transformation through fight action 149. Appearance zero brings back the normal
        /// look; the others keep colours, skins, scale and pets and replace only the root's bones --
        /// the character's, on foot. Mounted, the root is the mount: a JondoBot Zobal putting on a mask
        /// got the mask's bones on its dragoturkey, and the client drew nothing at all.
        /// </summary>
        internal static async Task AnnounceAppearanceAsync(FightInstance fight, Fighter fighter, int appearance)
        {
            var look = LiveAppearance(fighter, onFoot: appearance != 0 || Managers.ForgelanceCombat.Is(fighter));
            if (look == null) return;

            if (Managers.ForgelanceCombat.Is(fighter) && appearance is 0 or 2061 or 2062)
            {
                var skins = look.Skins.Where(s => s != ForgelanceCombat.LanceSkin).ToList();
                if (appearance == ForgelanceCombat.ArmedAppearance || !fighter.Buffs.TieneEstado(ForgelanceCombat.Disarmed))
                    skins.Add(ForgelanceCombat.LanceSkin);
                look = look with { Bones = appearance == ForgelanceCombat.GuardAppearance ? 7156 : 1, Skins = skins.ToArray() };
            }
            else if (appearance != 0)
            {
                var transformed = BoardLookWithAppearance(look, appearance);
                if (ReferenceEquals(look, transformed) && string.IsNullOrEmpty(fighter.IncarnationLook))
                {
                    Program.LogDebug($"[Fight] Appearance {appearance} has no compatible " +
                                     "bones; the look is not changed.");
                    return;
                }
                look = transformed;
            }

            var packet = new Game.GameActionFightEvent(fighter.Id, FightProtocol.LookChanged, new Game.FightActionCaseChangeLook(new(fighter.Id, look)));
            await ATodosAsync(fight, packet);
            Program.LogDebug($"[Fight] Look of {fighter.Id}: " +
                             (appearance == 0 ? "normal" : $"appearance {appearance}"));
        }

        internal static async Task HandleLiveRequestAsync(GameSession session, Game.GameRequest request, int uid)
        {
            if (!GameEntryDispatch.IsAllowed(session, request) || !session.State.IsInFight) return;
            using var context = SessionContext.Push(session);
            long characterId = session.CharacterId;
            var fight = FightById(session.State.FightId);
            if (fight == null) return;
            int turn = fight.TurnNumber;
            await InTurnAsync(fight, async () =>
            {
                if (!StillParticipating(session, characterId, fight)) return;
                if (await FinishPendingFightAsync(session, fight) || fight.State != FightState.Ongoing) return;
                if (WaitingForWithdrawal(fight))
                {
                    if (request is Game.GameActionFightCastRequest or Game.GameActionFightCastOnTargetRequest)
                        await session.SendAsync(CastRefusal.NotNow);
                    return;
                }
                switch (request)
                {
                    case Game.FightTurnFinishRequest pass when turn == fight.TurnNumber && !(pass.IsAfk && ControlApi.LongTestTurns)
                        && fight.CurrentFighter?.ControlledBy(session.CharacterId) == true:
                        await PassTurnAsync(session, fight);
                        break;
                    case Game.GameActionFightCastRequest cast:
                        await CastAsync(session, fight, cast.Cell, cast.SpellId, CastRefusal.Tell(session));
                        break;
                    case Game.GameActionFightCastOnTargetRequest cast when cast.TargetId != 0
                        && fight.Buscar(cast.TargetId) is { IsAlive: true } target:
                        await CastAsync(session, fight, target.CellId, cast.SpellId, CastRefusal.Tell(session));
                        break;
                    case Game.GameActionFightCastOnTargetRequest:
                        await session.SendAsync(CastRefusal.CellNotValid);
                        break;
                    case Game.SurrenderVoteCastRequest ballot:
                        await SurrenderBallotAsync(session, fight, ballot.Vote);
                        break;
                    case Game.SurrenderInfoRequest:
                        await SurrenderOptionsAsync(session, fight, uid);
                        break;
                }
            });
        }

        /// <summary>
        /// Runs <paramref name="action"/> as the only one touching <paramref name="fight"/>. Taken
        /// where the work comes in -- a packet, a clock, somebody joining or leaving from outside --
        /// and never inside it: the lock is not reentrant.
        /// </summary>
        internal static async Task InTurnAsync(FightInstance fight, Func<Task> action)
        {
            await fight.Turno.WaitAsync();
            try { await action(); }
            finally { fight.Turno.Release(); }
        }

        /// <summary>Typed combat movement. The caller owns the session turn; this entry owns the fight turn.</summary>
        internal static async Task HandleMovementAsync(GameSession session, Jondo.Unity.Protocol.Game.MapMovementRequest request)
        {
            using var context = SessionContext.Push(session);
            if (!session.State.IsInFight) return;
            var fight = FightOf(session.CharacterId);
            if (fight == null) return;
            await InTurnAsync(fight, async () =>
            {
                // A fight clock may finish it while this request waits for the fight turn.
                if (!session.State.IsInFight || !ReferenceEquals(FightOf(session.CharacterId), fight)) return;
                if (await FinishPendingFightAsync(session, fight)) return;
                if (WaitingForWithdrawal(fight)) return;
                if (session.Stream == null) throw new InvalidOperationException("Combat movement requires a connected game session.");
                await WalkAsync(session, fight, request);
            });
        }

        // The packet loop holds the session turn; acquire the fight turn second, just as the clocks do.
        internal static async Task HandleCombatConfirmationAsync(GameSession session, Game.GameRequest request)
        {
            long characterId = session.CharacterId;
            if (!session.State.IsInFight || FightById(session.State.FightId) is not { } fight) return;
            int turn = fight.TurnNumber;
            await InTurnAsync(fight, async () =>
            {
                if (!StillParticipating(session, characterId, fight)) return;
                if (fight.FinPendiente != 0 && EndingIsNotItsToShow(session, fight)) return;
                using var context = SessionContext.Push(session); // Legacy ending and turn effects.
                switch (request)
                {
                    case Game.GameActionAcknowledgementRequest acknowledgement:
                        await AcuseAsync(fight, acknowledgement.ActionId);
                        break;
                    case Game.FightTurnReadyRequest:
                        // As before, the arrival acknowledges the prompt; older senders may omit the flag.
                        if (!await FinishPendingFightAsync(session, fight) && turn == fight.TurnNumber)
                            await ConfirmAsync(session, fight);
                        break;
                }
            });
        }

        /// <summary>
        /// A simulated player answers every prompt at once, with nothing to draw, and goes on to end
        /// its turn. While a real client stands in the fight, none of that shows the ending: it waits
        /// for that client's own answer, so the last cast -- a bot's or its summon's killing blow
        /// included -- is played on its screen first.
        /// </summary>
        private static bool EndingIsNotItsToShow(GameSession session, FightInstance fight)
            => Jondo.Unity.Server.Bots.SimulatedPlayers.IsSimulated(session.AccountId) && HasRealClientIn(fight);

        /// <summary>Whether a player on a real client is still in this fight (not a simulated player).</summary>
        internal static bool HasRealClientIn(FightInstance fight)
        {
            foreach (var f in fight.Azul.Concat(fight.Rojo))
            {
                if (f.IsMonster || f.EsInvocado || fight.Gone.Contains(f.Id)) continue;
                var other = SessionRegistry.FindByCharacter(f.Id);
                if (other is { HasTransport: true } && other.State.FightId == fight.FightId
                    && !Jondo.Unity.Server.Bots.SimulatedPlayers.IsSimulated(other.AccountId)) return true;
            }
            return false;
        }

        private static async Task<bool> FinishPendingFightAsync(GameSession session, FightInstance fight)
        {
            if (fight.FinPendiente == 0) return false;
            if (EndingIsNotItsToShow(session, fight)) return true;
            fight.FinPendiente = 0;
            Program.LogDebug("[Fight] The ending was waiting for the acknowledgement and something else arrived; it is shown.");
            await EndFightAsync(fight);
            return true;
        }

        /// <summary>
        /// The client attacks a group of monsters (hqa).
        ///
        ///   f1: the group's contextual id, the same negative it travels with in the jss
        ///
        /// A successful attack opens placement directly.
        /// </summary>
        internal static async Task AttackAsync(GameSession session, Game.AttackMonsterRequest request)
        {
            long groupId = request.MonsterGroupId;
            if (groupId == 0 || !session.IsAuthenticated || !session.HasCharacter || !session.IsInWorld
                || session.State.IsInFight || session.State.SpectatingFightId != 0) return;
            using var context = SessionContext.Push(session); // Group visibility and tutorial quest criteria.
            if (await DreamHandler.GuestMayNotFightAsync(session)) return;
            if (await PlayerPolicies.BlocksActivityAsync(session, PlayerActivity.Fight, notify: session.Stream != null)) return;
            if (PhantomHandler.CannotFight(session.CharacterId)) return;

            long here = session.MapId;
            var group = MobSpawnManager.GetMobsForMap(here).Find(g => g.MobId == groupId);
            if (group == null)
            {
                Program.LogDebug($"[Fight] The client attacks {groupId} on map {here}, " +
                                 "which is no group here.");
                return;
            }

            if (FightOfGroup(groupId) is { } taken)
            {
                // Two parties clicked the same group, or the client still drew it: the second is
                // told why he is not fighting it, as by its swords -- too late once placement is
                // over, the attackers' side full, closed or kept to its party. While it would take
                // him, its swords are on the map to join it by.
                var shown = WhyNotWithTheAttackers(taken, session.CharacterId);
                if (shown is { } reason) await session.SendAsync(new Game.FightChallengeJoinRefuseEvent(reason));
                Program.LogDebug($"[Fight] Group {groupId} of map {here} is already being fought (#{taken.FightId})" +
                                 (shown is { } told ? $", told {told}." : "."));
                return;
            }

            // A group he is not shown is not there for him (monsters/groups.json "criterion").
            if (!MobSpawnManager.SeenBy(group, here))
            {
                Program.LogDebug($"[Fight] Group {groupId} of map {here} is not seen by {session.CharacterId}: " +
                                 $"{group.Criterion}.");
                return;
            }

            // Reject an early double-click before the tutorial's Puch or Gobball objective is active.
            // The client would otherwise enter placement while still following its previous step.
            if (!Managers.TutorialCombatGate.CanAttack(here, group.Members.Select(m => m.Monster?.Id ?? 0), Managers.Quests.Log))
            {
                Program.LogDebug($"[Tutorial] Premature attack {groupId} on {here}: waiting for its quest step.");
                await session.SendAsync(new Game.TextInformationEvent(Game.TextInformationType.TextInformationMessage,
                    Managers.InfoMessages.FreeText, [CommandTexts.Get("tutorial.fight.later")]));
                return;
            }

            var beside = group.Allies.Count > 0 ? MobSpawnManager.ComposeMembers(group.Allies) : null;
            await InitiateFightFromMobCollision(session, group, here, groupId, allies: beside);
        }

        /// <summary>
        /// The session of the player who plays this fighter, when it is a summon of his and he
        /// is connected; null for a player himself, for a monster, and for a summon whose owner
        /// is a monster or is away. The away case is what makes a summon fall back to passing
        /// its turn on its own.
        /// </summary>
        private static GameSession? Dueno(FightInstance fight, Fighter fighter)
        {
            if (fighter == null) return null;
            // An ally the character plays, as a summon of his: Barnabé.
            if (fighter.IsPlayedAlly && fighter.DrivenBy != 0) return SessionRegistry.FindByCharacter(fighter.DrivenBy);
            if (!fighter.EsInvocado) return null;
            var owner = fight.Buscar(fighter.Invocador);
            if (owner == null || owner.IsMonster) return null;
            return SessionRegistry.FindByCharacter(PlayerOf(owner));
        }

        /// <summary>
        /// The client responsible for this fighter and their summons.
        /// </summary>
        private static long PlayerOf(Fighter fighter)
            => fighter.IsPlayedAlly && fighter.DrivenBy != 0 ? fighter.DrivenBy : fighter.Id;

        /// <summary>
        /// The client a character's own news go to: his, or that of whoever plays him. A hero has no
        /// client of his own, so a wait that changed in the middle of the fight -- the round Paradoja
        /// lays on the Xelor's Cómplice and Esfera, the summons Pacto Bestial gives back to the
        /// Osamodas, an ally's spell with a global cooldown -- was told to nobody: his player's client
        /// went on offering a spell the server refused without a word, or kept shut one that was ready,
        /// until his turn ended.
        /// </summary>
        private static GameSession? ClientPlaying(Fighter fighter) => SessionRegistry.FindByCharacter(PlayerOf(fighter));

        /// <summary>
        /// Makes a fighter playable by <paramref name="by"/>: his bar and his turns go there
        /// (<see cref="PlayedAllyBar"/>), and his casts are his class's spells at their grades.
        /// A summon keeps the bar it came out with: it has no spells of its own besides it, and
        /// Dramak's Pantin, handed to a player, came with an empty bar and no Desenlace (30669).
        /// </summary>
        internal static void AssignAllyController(Fighter fighter, long by)
        {
            fighter.DrivenBy = by;
            fighter.IsPlayedAlly = true;
            if (fighter.SpellIds.Count == 0 && fighter.HechizosDeInvocado is { Count: > 0 }) return;
            fighter.HechizosDeInvocado = fighter.SpellIds
                .Select(spell => (spell, Math.Max(1, fighter.SpellGrades.TryGetValue(spell, out int grade) ? grade : 1)))
                .ToList();
        }

        /// <summary>
        /// The bar of an ally <paramref name="me"/> plays (jyy). A monster's -- Barnabé's -- is a
        /// summon's. A character's is a character's, his class's spells and the
        /// weapon on slot 0, with <paramref name="me"/> as who plays him in f4.
        /// </summary>
        internal static byte[] PlayedAllyBar(Fighter played, long me)
        {
            if (!played.IsCharacter)
                return Network.FightProtocol.BuildSummonSpellBar(played.Id, me, played.HechizosDeInvocado);
            var (spells, bar, withWeapon) = PlayedCharacterLayout(played);
            return Network.FightProtocol.BuildSpellBar(played.Id, spells, bar, withWeapon, controllerId: me);
        }

        private static (IReadOnlyList<(int Spell, int Grade)> Spells, IReadOnlyList<(int Slot, int Spell)> Bar,
            bool WithWeapon) PlayedCharacterLayout(Fighter played)
        {
            if (_controlledCharacters.TryGetValue(played, out var controlled))
                return WithWhatTheFightGave(played, controlled);

            return (played.HechizosDeInvocado, played.HechizosDeInvocado
                .Select((spell, i) => (Slot: i + 1, spell.Spell))
                .Prepend((0, Network.FightProtocol.HechizoCuerpoACuerpo)).ToArray(), true);
        }

        /// <summary>
        /// Whose end-of-fight numbers a fighter's deeds go to: his own when he is a person,
        /// his summoner's when he is that person's summon, nobody's for a monster.
        /// </summary>
        private static Jondo.Unity.World.Fights.FightStatistics StatisticsBehind(FightInstance fight,
                                                                                Fighter fighter)
        {
            if (fighter == null) return null;
            if (!fighter.IsMonster && !fighter.EsInvocado) return fight.StatisticsOf(fighter.Id);
            if (!fighter.EsInvocado) return null;
            var owner = fight.Buscar(fighter.Invocador);
            return owner != null && !owner.IsMonster ? fight.StatisticsOf(owner.Id) : null;
        }

        /// <summary>
        /// What goes off when a fighter dies, fired while he is still standing: his attitudes
        /// under X and the spells hooked on him with an X trigger. Called by whoever is about
        /// to take his last point of life, BEFORE taking it -- the Tymobot's passive casts
        /// 20683 under X and the capture has that cast before the 103, and Polvo's "explode if
        /// destroyed" needs a bomb that can still cast its explosion. The explosion's own 141
        /// comes back through here for the same bomb, which is what the flag is for: the
        /// second time round nothing fires, the blow is simply taken.
        /// </summary>
        /// <returns>Whether he is still alive once everything of his has gone off.</returns>
        private static async Task<bool> AlMorirAsync(NetworkStream stream, FightInstance fight, Fighter quien,
                                                     Fighter asesino = null)
        {
            if (quien == null || !quien.IsAlive) return false;
            if (quien.Muriendo) return true;
            // Somebody dies in his place: the blow is not dealt, he stays standing.
            if (await SacrificedForAsync(stream, fight, quien)) return false;
            quien.Muriendo = true;
            quien.LastBuffBeforeHisDeath = fight.UltimoEmbrujo;
            var antes = fight.TriggeringAttacker;
            fight.TriggeringAttacker = asesino ?? antes;
            try
            {
                await ActitudesAsync(stream, fight, quien, Managers.EffectEngine.AlMorir);
                await EngancheAsync(stream, fight, quien, Managers.EffectEngine.AlMorir);
                // And another fighter's attitude that waits on this one's death: Grohlum's
                // Bravura (23884) holds "792 on g under X", so a fallen ally of hers casts its
                // grade 2 and takes the enemies lined up with it.
                if (quien.IsAlive) await ActitudesQueLoVigilanAsync(stream, fight, quien, Managers.EffectEngine.AlMorir);
                // And the death by this kind of blow: "D|XD" is how the data writes "on a blow,
                // the last one too" -- Perfusion's heal, the Xelor sphere's riposte (DS|XDS).
                if (fight.GolpeMortal is { } clases)
                    foreach (var clase in clases.ToList())
                    {
                        if (!quien.IsAlive) break;
                        await DispararAsync(stream, fight, quien, "X" + clase);
                    }
                if (quien.IsAlive) await DyingInAHaloAsync(stream, fight, quien);
            }
            finally
            {
                fight.TriggeringAttacker = antes;
                // Still standing is the usual end: what fires on a death goes off BEFORE the blow
                // takes the life. The mark of where his death began stays for that blow's cleanup.
                if (quien.IsAlive) quien.Muriendo = false;
            }
            return quien.IsAlive;
        }

        /// <summary>
        /// The ally a quest's fight names (<see cref="FightInstance.SacrificeAlly"/>) dies in the
        /// place of the player a blow was about to kill, and the fight is won: the bodyguard of
        /// «La bande des Toxines», «le garde du corps vous sauvera en se sacrifiant lui-même au
        /// dernier moment» (Dofus pour les noobs); then «Cuando pensabas haber ganado este
        /// combate...» (855). True when he did: the caller does not deal the blow.
        /// </summary>
        internal static async Task<bool> SacrificedForAsync(NetworkStream stream, FightInstance fight, Fighter quien)
        {
            if (fight.SacrificeAlly == 0 || fight.Sacrificed || quien.IsMonster || quien.EsInvocado) return false;
            var guard = TodosLosCombatientes(fight).FirstOrDefault(f => f != null && f.IsAlive && !f.EsInvocado
                && f.IsMonster && f.MonsterId == fight.SacrificeAlly && f.TeamId == quien.TeamId);
            if (guard == null) return false;

            fight.Sacrificed = true;
            guard.CurrentHP = 0;
            await FallsAsync(stream, fight, guard.Id, guard);
            await CaenSusInvocadosAsync(stream, fight, guard);
            fight.RebuildTurnOrderOnFighterDeath();
            if (fight.WonByEffect < 0) fight.WonByEffect = quien.TeamId;
            Program.LogDebug($"[Fight] Fight #{fight.FightId}: {guard.Id} dies in the place of {quien.Id}; the fight is won.");
            return true;
        }

        /// <summary>A blow landed: written down for whoever dealt it and for whoever took it.</summary>
        private static void AnotarElGolpe(FightInstance fight, Fighter author, Fighter victim, int amount,
                                          bool fromTurnTrigger = false, bool push = false, int spell = -1, int weaponTemplate = 0)
        {
            if (amount <= 0) return;

            if (victim != null && !victim.IsMonster && !victim.EsInvocado)
                fight.StatisticsOf(victim.Id).DamageTaken += amount;

            var dealt = StatisticsBehind(fight, author);
            if (dealt == null) return;
            // Hurting your own side counts for nobody.
            if (victim != null && victim.TeamId == author.TeamId) return;

            if (author.EsInvocado) dealt.SummonDamage += amount;
            else if (push) dealt.PushDamage += amount;
            else if (fromTurnTrigger) dealt.TriggerDamage += amount;
            else if (fight.CurrentDamageSource == Jondo.Unity.World.Fights.DamageSource.Glyph) dealt.GlyphDamage += amount;
            else dealt.DirectDamage += amount;

            if (spell >= 0) NoteBestHit(fight, author, spell, amount, fromTurnTrigger, weaponTemplate);
        }

        /// <summary>A heal landed: given by one, received by the other.</summary>
        private static void AnotarLaCura(FightInstance fight, Fighter author, Fighter target, int amount)
        {
            if (amount <= 0) return;
            var given = StatisticsBehind(fight, author);
            if (given != null) given.HealsGiven += amount;
            if (target != null && !target.IsMonster && !target.EsInvocado)
                fight.StatisticsOf(target.Id).HealsReceived += amount;
        }

        /// <summary>The enemies of this person's side that have fallen, summons not counted.</summary>
        private static int EnemigosCaidos(FightInstance fight, long characterId)
        {
            var yo = fight.Buscar(characterId);
            if (yo == null) return 0;
            return fight.Bando(yo.TeamId == FightInstance.Azules ? FightInstance.Rojos : FightInstance.Azules)
                        .Count(f => f != null && !f.IsAlive && f.BeatenAsGroupMember && !f.EsIlusion);
        }

        /// <summary>
        /// A spell's global cooldown, laid on the caster's allies: the client's SpellLevels
        /// GlobalCooldown, -1 for the spell's own interval and more than 0 for that many rounds.
        /// Two Fecas cannot both cast Tregua in a row, and a dream spell cast by one of the dream's
        /// people waits for all of them ("tous les sorts ont un intervalle de relance global").
        /// A monster's lays it on the monsters of its side the same way: Kabaal's Menace Creciente
        /// (19791, global 3) is one rune for the whole room, then none for three turns. A player's
        /// leaves the monsters on his side alone, and a monster's the players.
        /// An ally already waiting longer keeps his wait. Returns the allies whose wait changed.
        /// </summary>
        internal static List<Fighter> ApplyGlobalCooldown(FightInstance fight, Fighter caster, int spell, int globalCooldown, int interval)
        {
            var changed = new List<Fighter>();
            int rounds = globalCooldown < 0 ? interval : globalCooldown;
            if (spell == 0 || globalCooldown == 0 || rounds <= 0) return changed;
            foreach (var ally in fight.Aliados(caster.Id))
            {
                if (ally == null || ally == caster || ally.IsMonster != caster.IsMonster) continue;
                if (ally.Recarga.TryGetValue(spell, out int waiting) && waiting >= rounds) continue;
                ally.Recarga[spell] = rounds;
                changed.Add(ally);
            }
            return changed;
        }

        /// <summary>The cast limits of whoever is casting: a summon's own grade, a player's by level.</summary>
        /// <summary>
        /// Where a fighter reaches with a spell now, as the cast measures it: its grade's range,
        /// the buffs aimed at the spell, the equipment and characteristic when the range can be
        /// boosted, and the spell's modifiers; and whether it wants a free cell. For the test
        /// harness, to stage a cast where it is legal (ControlApiTest.cs).
        /// </summary>
        /// <summary>
        /// For the test harness: a fighter walked to a cell by the fight's own walk, as a monster
        /// walks -- tackles, and whatever lies on the ground it crosses: traps, glyphs, bomb walls.
        /// </summary>
        internal static Task<bool> TestWalkAsync(GameSession session, FightInstance fight, Fighter who, int to)
        {
            var walkable = Managers.FightPrisons.GroundFrom(fight, MapManager.GetFightWalkable(fight), who.CellId) ?? new HashSet<int>();
            // A big body's cells too, as the player's own walk (WalkAsync) keeps him off them.
            var occupied = fight.Todos.Where(f => f.IsAlive && f != who).SelectMany(f => f.ExtraCells.Prepend(f.CellId)).ToHashSet();
            // The path finder lets its target be taken; the walk does not end on anybody.
            if (occupied.Contains(to)) return Task.FromResult(false);
            var path = Jondo.Unity.World.Maps.MapGeometry.FindShortestPath(who.CellId, to, walkable, occupied);
            return path.Count < 2 ? Task.FromResult(false) : MonsterWalkAsync(session, fight, who, path);
        }

        /// <summary>The grade a fighter casts a spell at, as the cast reads it (for the test harness).</summary>
        internal static int CastingGradeOf(GameSession session, Fighter caster, int spell) => LimitesDelQueLanza(session, caster, spell).Grade;

        internal static (int Min, int Max, bool FreeCell, bool TakenCell) ReachOf(GameSession session, FightInstance fight, Fighter caster, int spell)
        {
            var limites = LimitesDelQueLanza(session, caster, spell);
            int minimo = limites.AlcanceMinimo
                       + caster.Buffs.DelHechizo(spell, Jondo.Unity.World.Fights.SpellAspect.AlcanceMinimo, fight.RoundNumber);
            int maximo = spell == 0 ? limites.AlcanceMaximo
                       : ReachBeforeModifiers(caster, spell, limites.AlcanceMaximo, limites.Flags, fight.RoundNumber);
            var (min, max) = Managers.SpellModifiers.Range(caster, spell, minimo, maximo, fight.RoundNumber);
            // The cell as the cast will judge it: a modifier can ask for a free cell (299), as the
            // Sram's traps do.
            var (needFree, needTaken) = Managers.SpellModifiers.Cells(caster, spell, limites.NeedFreeCell, limites.NeedTakenCell, fight.RoundNumber);
            return (min, max, needFree, needTaken);
        }

        internal static LimitesDelHechizo LimitesDelQueLanza(GameSession session, Fighter caster, int spell)
            => spell == 0 ? WeaponLimits(caster, WeaponFor(session, caster).Data)
                          : SpellLimits(EquipmentOwner(session, caster), caster, spell);

        private static LimitesDelHechizo SpellLimits(GameSession? owner, Fighter caster, int spell)
        {
            if (caster.IncarnatedMonster != 0)
            {
                foreach (var (suyo, grado) in IncarnationCasts(caster))
                {
                    if (suyo == spell) return LimitesDeGrado(spell, grado);
                }
            }
            if (caster.EsInvocado || caster.IsPlayedAlly)
            {
                foreach (var (suyo, grado) in caster.HechizosDeInvocado)
                {
                    if (suyo == spell) return LimitesDeGrado(spell, grado);
                }
            }
            // A personal monster loan has the grade selected for this fighter at fight start.
            foreach (var (granted, grade) in caster.GrantedSpells)
                if (granted == spell && Managers.MonsterLentSpells.UsesPersonalGrade(spell))
                    return LimitesDeGrado(spell, grade);
            // The grade announced in the fight bar is authoritative for equipment-lent spells.
            // Some spells have higher grades reserved for their own triggered sub-casts.
            // Never use another character's equipment while resolving a summoned/AI caster.
            if (owner != null)
            {
                foreach (var (lent, grade) in Managers.ItemLentSpells.OfWornItems(owner))
                {
                    if (lent == spell) return LimitesDeGrado(spell, grade);
                }
            }
            return LimitesDe(spell, caster.Level);
        }

        /// <summary>
        /// What hitting with the weapon in hand costs and what limits it: the weapon's own data,
        /// as the client draws it. They were the bare hand's -- 3 AP, any range, no cap, no
        /// critical of its own --, so the Arco de vueloceronte cost 3 and could be fired all turn,
        /// where its sheet and the real server say 5 AP, 5 to 10 cells, once a turn and 10% of
        /// critical ("GASTA PA -5" in both of its captured hits). Without a weapon it is still the
        /// bare hand.
        /// </summary>
        private static LimitesDelHechizo WeaponLimits(Fighter caster, SpellCombatData? arma)
        {
            if (arma == null) return LimitesDe(0, caster.Level);
            // And its diagonal: the Hacha Jazo's 1 to 1 "en línea" and "en diagonal" takes in the four
            // diagonal neighbours, which the client offers and the range check refused at two steps.
            int flags = arma.CastInDiagonal ? Managers.SpellLevelFlags.CastInDiagonal : 0;
            return new LimitesDelHechizo(arma.APCost, 0, 1, arma.MaxCastPerTurn, 0, 0, 0,
                                         arma.CriticalHitProbability, arma.MinRange, arma.MaxRange,
                                         Flags: flags);
        }

        private static readonly ConcurrentDictionary<long, (bool People, long Until)> _peopleIn = new();

        /// <summary>
        /// Whether somebody real -- not a monster, not a simulated player -- fights in this fight:
        /// then its lines are logged even when a bot's turn writes them (ConsoleLogBuffer.Quiet).
        /// Asked on every line, so it is known for a couple of seconds at a time.
        /// </summary>
        internal static bool HasPeople(long fightId)
        {
            long now = Environment.TickCount64;
            if (_peopleIn.TryGetValue(fightId, out var known) && known.Until > now) return known.People;
            bool people;
            try
            {
                people = _activeFights.TryGetValue(fightId, out var fight)
                    && fight.Todos.Any(f => !f.IsMonster && SessionRegistry.FindByCharacter(f.Id) is { Quiet: false });
            }
            catch (InvalidOperationException)
            {
                people = true;   // its teams were changing: better a line too many than one missing
            }
            if (_peopleIn.Count > 1000) _peopleIn.Clear();
            _peopleIn[fightId] = (people, now + 2000);
            return people;
        }

        /// <summary>The fight this character is in, or null. Anybody may ask, not only his session.</summary>
        public static FightInstance? FightOf(long characterId)
        {
            if (characterId == 0) return null;

            foreach (var combate in _activeFights.Values)
            {
                // One he gave up goes on without him: he is no longer in it (Gone).
                if (combate.Gone.Contains(characterId)) continue;
                foreach (var f in combate.Azul) if (f.Id == characterId) return combate;
                foreach (var f in combate.Rojo) if (f.Id == characterId) return combate;
            }
            return null;
        }

        // ─── Coming back into a fight ───────────────────────────────────────────
        //
        // A client closed in the middle of a fight -- the game killed, the cable, a crash -- leaves
        // its fighter in the fight and the fight running (NetworkMessage drops what is written to
        // the dead socket). The real server offers the way back at the next login, and these are
        // the pieces, measured in the two reconnection captures:
        //
        //   kvi  kvd   the character list and an EMPTY kvd behind it: "do not stop here"
        //   kwb        the client's answer, also empty: "go on then"
        //   kva ...    the world entry as always, blocks 1 and 2 untouched
        //   kml kmp(1) jru(arena) lqu lqn(184 name) lva hms itg lru      block 3, fight flavour
        //   ijm kmv    the client asks for the board, as at any fight entry
        //   ...        during the placement: the preparation again, from scratch
        //              during the fight: ResumeForOneAsync below
        //
        // What is NOT measured is a way of saying no: the "decir que no" of the second capture
        // leaves no trace on the wire and the fight simply continues, so there is none here.

        /// <summary>
        /// The fight a character of this account would be put straight back into: running, not
        /// over, and the character still alive in it. Null when the login is an ordinary one.
        /// </summary>
        public static FightInstance? FightToRejoin(long characterId, bool includeControlled = false)
        {
            var fight = FightOf(characterId);
            if (fight == null || fight.State == Jondo.Unity.World.Fights.FightState.Ended) return null;
            var mine = fight.Buscar(characterId);
            if (mine == null || !mine.IsAlive) return null;
            // A controlled character's fight resumes through its controller's character.
            return includeControlled || !mine.IsPlayedAlly || mine.DrivenBy == 0 || mine.DrivenBy == characterId
                ? fight : null;
        }

        /// <summary>
        /// Puts the freshly selected session into its fight: the map is the arena, and the place
        /// he left is what the database just loaded, since the teardown saved him there.
        /// </summary>
        public static void RejoinState(FightInstance fight)
        {
            var suyo = Network.SessionContext.State;

            // Where he came from is the FIGHT's memory, not the database's: whatever saved the
            // character while he was fighting saved him on the arena, and the first rejoin sent
            // him back to the arena at the end of the fight, monsters spawning around him.
            if (fight.DeDondeVenian.TryGetValue(suyo.CharacterId, out var origen))
            {
                suyo.RoleplayMapId = origen.Mapa;
                suyo.RoleplayCellId = origen.Casilla;
            }
            else
            {
                suyo.RoleplayMapId = fight.RoleplayMapId;
                suyo.RoleplayCellId = suyo.MapId == fight.RoleplayMapId ? suyo.CellId : 0;
            }
            suyo.MapId = fight.MapId;
            suyo.IsInFight = true;
            suyo.FightId = fight.FightId;
            suyo.CurrentFightMobId = fight.DefenderLeaderId;
            suyo.FightRejoinPending = true;

            // During the placement the preparation goes out again from scratch, and so does the
            // ready button: the capture shows him pressing it a second time.
            if (fight.State == Jondo.Unity.World.Fights.FightState.Placement)
            {
                fight.ForgetPreparation(suyo.CharacterId);
                fight.ForgetReady(suyo.CharacterId);
            }

            Program.LogDebug($"[Fight] {suyo.CharacterName} goes back into fight #{fight.FightId} " +
                             $"({fight.State}), map {fight.MapId}.");
        }

        /// <summary>
        /// A player turns a fight down from the character screen: his fighter falls, whoever is
        /// still in the fight sees him fall the way a surrender is seen, and his session is put
        /// back where he left the map. A fight with nobody left to watch it is dropped.
        /// </summary>
        /// <remarks>
        /// Not measured on the wire -- the second reconnection capture's "decir que no" leaves
        /// no trace and the fight simply goes on -- so this is the surrender sequence of
        /// AbandonAsync sent to the OTHERS, from outside the fight. The surrender sequence is
        /// not sent to the one leaving: he is at the character screen.
        /// </remarks>
        public static async Task AbandonFromOutsideAsync(FightInstance fight, long characterId)
        {
            var suyo = Network.SessionContext.State;
            if (fight.DeDondeVenian.TryGetValue(characterId, out var origen))
            {
                suyo.MapId = origen.Mapa;
                suyo.CellId = origen.Casilla;
            }
            else if (suyo.MapId == fight.MapId && fight.RoleplayMapId != fight.MapId)
            {
                suyo.MapId = fight.RoleplayMapId;
                suyo.CellId = MapManager.GetNearestWalkableCell(fight.RoleplayMapId, TeleportHandler.MapCentre);
            }
            suyo.IsInFight = false;
            suyo.FightId = 0;
            suyo.RoleplayMapId = 0;
            suyo.RoleplayCellId = 0;
            DatabaseManager.SaveCurrentCharacter();

            var quitter = fight.Buscar(characterId);
            if (quitter == null) return;

            var others = Publico(fight).Where(sesion => sesion.State.CharacterId != characterId).ToList();
            var seeing = others.Concat(WatchingNow(fight)).ToList();
            (Fighter Carrier, Fighter Load)? letGo = null;
            if (fight.State == Jondo.Unity.World.Fights.FightState.Ongoing && quitter.IsAlive)
            {
                if (fight.CurrentFighter == quitter) PararElReloj(fight);
                await EpicMode.LostAsync(fight, [quitter]);
                var author = (fight.CurrentFighter ?? quitter).Id;
                quitter.CurrentHP = 0;
                RecordLifetimeStatistics(fight, quitter, Managers.CharacterStatistics.FightOutcome.Abandoned);
                var timeline = FightTimeline(fight);
                // A carry he was part of ends with him (FallsAsync), told to the others alone too.
                var carrier = fight.Buscar(quitter.CarriedBy);
                var load = fight.Buscar(quitter.Carrying);
                var apart = CarryLink.PutDown(carrier ?? quitter, carrier != null ? quitter : load);
                if (carrier != null) letGo = (carrier, quitter);
                else if (load != null) letGo = (quitter, load);
                foreach (var otro in seeing)
                {
                    await otro.SendAsync(new Game.SequenceStartEvent(Game.SequenceType.CharacterDeath));
                    if (carrier != null) await otro.SendAsync(CombatActions.Drop(carrier.Id, quitter.Id, carrier.CellId));
                    await otro.SendAsync(new Game.GameActionFightEvent(quitter.Id, Network.FightProtocol.Died,
                        new Game.FightActionCaseDeath(new Game.FightActionDeath(quitter.Id))));
                    if (load != null) await otro.SendAsync(CombatActions.Drop(quitter.Id, load.Id, quitter.CellId));
                    foreach (var (who, row) in apart)
                        await otro.SendAsync(new Game.FightEffectRemovedEvent(who.Id, row.Numero));
                    await otro.SendAsync(timeline);
                    await otro.SendAsync(new Game.SequenceEndEvent(fight.SiguienteAccion(), author));
                }
            }
            else
            {
                quitter.CurrentHP = 0;
            }

            Program.LogDebug($"[Fight] {characterId} gives up fight #{fight.FightId} from " +
                             $"the character screen; {others.Count} person(s) left inside.");

            if (others.Count == 0)
            {
                // Dropped, it never comes to an end that settles it: he gave it up, fallen or not, for his heroes too.
                await EpicMode.LostAsync(fight, fight.Todos.Where(f => f.Id == characterId || f.DrivenBy == characterId));
                fight.CancelTurnTimer();
                fight.CancelPlacementTimer();
                _activeFights.TryRemove(fight.FightId, out _);
                await FightOffTheMapAsync(fight);
                return;
            }

            // The others' fight goes on, or ends if he was the last of his side.
            var primero = others[0];
            using (SessionContext.Push(primero))
            {
                // What the carry gave goes with it, such as the Pandawa's Vertigo on his ally.
                if (letGo is { } two) await CarryEndedAsync(primero.Stream, fight, two.Carrier, two.Load);
                await CheckFightOverAsync(primero.Stream, fight);
            }
        }

        /// <summary>
        /// The running fight this session still owes the board of, once its client has asked for
        /// it with ijm/kmv. Null for a placement (that goes through PendingPreparation) and for
        /// everybody else.
        /// </summary>
        internal static FightInstance? PendingResume(GameSession session)
        {
            var state = session.State;
            if (!state.FightRejoinPending || !state.IsInFight || state.SpectatingFightId != 0) return null;
            var fight = FightById(state.FightId);
            return fight != null && fight.State == FightState.Ongoing && IsParticipant(fight, session.CharacterId)
                ? fight : null;
        }

        /// <summary>
        /// The ongoing board, privately to the returning participant under both turns.
        /// </summary>
        /// <remarks>
        /// The order is the one of the capture at 30.8 s, frame for frame:
        ///
        ///   ijq kam kaa jxg(each) jyy kmk(everybody) [jxu] jxb jzc [kwu] jxz kau jzu jwq jrk
        ///
        /// with the jzc carrying what is left of the turn in progress (f6), the jwq carrying
        /// every live buff, and the kmk everybody where they stand NOW. The jxu holds the marks on
        /// the ground and the buffs, which the jwq then tells again (see <see cref="FightResume"/>).
        ///
        /// Then one of two things, which is where the two reconnections of the second capture
        /// differ:
        ///
        ///   the turn is in progress (30.8 s)    nothing more; the client gets no jxh and sends no
        ///                                       jwz, its clock just runs down
        ///   a turn is waiting to be confirmed   jxh, so that the client answers jwz and the turn
        ///   (61.1 s)                            opens through the usual confirmation path
        ///
        /// A fight whose only player was away parks in the second state, because nobody was
        /// there to confirm; a challenge is in the first, because the other player kept it going.
        /// </remarks>
        internal static async Task ResumeForOneAsync(GameSession session, FightInstance fight)
        {
            if (PendingResume(session) != fight) return;
            long me = session.CharacterId;
            session.State.FightRejoinPending = false;

            await session.SendAsync(new Game.FightPingsEvent(new Dictionary<int, int>(), new Dictionary<long, int>()));

            var monsters = fight.Reglas.EnfrenteHayMonstruos && fight.TaxCollectorUuid == null
                ? fight.Rojo.Select(f => f.MonsterId).ToArray() : [];
            var type = FightTypeOf(fight);
            await session.SendAsync(new Game.FightStartingEvent(false, type, monsters, checked((int)fight.FightId), me));
            // Preserve both mapped participant join flags. Without the first, the client came
            // back to the placement phase (Ready instead of Pass). There is no countdown.
            await session.SendAsync(new Game.FightJoinEvent(IsTeamPhase: true, IsFightStarted: true,
                TimeMaxBeforeFightStart: 0, FightType: fight.Reglas.KaaConCuentaAtras ? type : Game.FightType.Challenge));

            var fighters = TodosLosCombatientes(fight).ToArray();
            // The dead are shown and synchronized too, but no longer occupy cells.
            foreach (var fighter in fighters)
                await session.SendAsync(new Game.FightFighterShowEvent(BoardFighter(fight, fighter, ongoing: true)));

            var character = DatabaseManager.GetCharacterById(me);
            var spellLayout = Managers.FightSpellLayout.ForFight(session, character?.Breed ?? 0);
            await session.SendAsync(SpellBar(me, me, spellLayout.Spells, spellLayout.Bar, spellLayout.WithWeapon));

            // And the bar of every summon of his he plays, as on summoning it: without it his
            // client no longer had them in hand.
            foreach (var summon in fighters)
            {
                if (!summon.IsAlive || !(summon.EsInvocado || summon.IsPlayedAlly) || !summon.JuegaTurno
                    || !summon.ControlledBy(me)) continue;
                await session.SendAsync(SpellCooldowns(summon.Id, summon));
                await session.SendAsync(summon.IsPlayedAlly ? PlayedAllyContext(summon, me) : SummonContext(summon, me));
            }

            await session.SendAsync(new Game.EntitiesDispositionEvent(fighters.Where(f => f.IsAlive)
                .Select(f => PlacementSpot(fight, f)).ToArray()));
            await session.SendAsync(new Game.FightSynchronizeEvent(FightersInPlayOrder(fight)
                .Select(f => BoardFighter(fight, f, ongoing: true, tellLife: true)).ToArray()));
            await session.SendAsync(FightResume(fight, me));

            if (ResumedTurn(fight) is { } turn)
            {
                if (fight.CurrentFighter is { } current && current.ControlledBy(me))
                    await ShowWeaponOfAsync(session, current);
                await session.SendAsync(turn);
            }

            if (fight.Reglas.HayRetos) await ChallengeHandler.SendFinalListAsync(session, fight);

            await session.SendAsync(new Game.FightNewRoundEvent(0, fight.RoundNumber));
            await session.SendAsync(OptionUpdate(fight, FightInstance.Azules, FightInstance.OptionSecret,
                fight.OptionOn(FightInstance.Azules, FightInstance.OptionSecret)));
            await session.SendAsync(FightTimeline(fight));
            await session.SendAsync(FightBuffSnapshot(fight));
            await session.SendAsync(FightMapSnapshot(fight));

            // His own cooldowns, which the fight-start burst would have given him.
            await session.SendAsync(SpellCooldowns(me, fight.Buscar(me)));

            // And the Koliseo's leave button, which a new client has greyed out again.
            await SendSurrenderStateAsync(session, fight);

            if (fight.TurnAwaitingConfirmation && fight.CurrentFighter != null)
                await session.SendAsync(new Game.FightIsTurnReadyEvent());

            Program.LogDebug($"[Fight] {session.State.CharacterName} has the board of " +
                             $"fight #{fight.FightId} again: round {fight.RoundNumber}, " +
                             $"turn of {fight.CurrentFighter?.Id}" +
                             (fight.TurnAwaitingConfirmation ? ", waiting for their jwz." : "."));
        }

        /// <summary>
        /// The fight as it stands for a client that comes back into it (jxu): the marks on the
        /// ground -- glyphs, traps, walls, portals -- as his side may see them, every live buff,
        /// the round and when it started.
        /// </summary>
        /// <remarks>
        /// Without the marks, when one laid before he came back then went -- its owner killed, its
        /// rounds over -- his client was told to take off a mark it never had and stopped the
        /// fight's sequence there: «FightUnmarkCellsStep - Trying to remove an unknown mark (5).
        /// Aborting.» in its Player.log, a second after «The 1 glyph(s) of -9 go with him» in a
        /// fight of the Astrub quarry, -9's glyph laid before the client came back.
        /// From then on it acknowledged nothing -- no jti, no jwz, every turn opened after the
        /// 20 s wait -- and on its screen his spells and his end of turn did nothing; restarting
        /// the game put him back in, until the next mark of before went.
        ///
        /// They cannot go as the jwe that lays one during the fight: outside a spell being cast the
        /// client (3.6.10.11, fmc.bgng) looks the mark's own effect up in its spell and reads the
        /// triggered spell's id as the wrong integer type, so it throws and draws nothing.
        ///
        /// The official jxu also carries how often each effect has gone off and every fighter's
        /// cooldowns; neither is told here (his own cooldowns go out apart).
        /// </remarks>
        private static Game.FightResumeEvent FightResume(FightInstance fight, long me)
        {
            int side = fight.EquipoDe(me);
            if (side < 0) side = fight.Todos.FirstOrDefault(f => f != null && f.ControlledBy(me))?.TeamId ?? -1;
            return new(MarksSeenBy(fight, side).ToArray(), FightBuffSnapshot(fight).Effects, fight.RoundNumber,
                checked((int)new DateTimeOffset(fight.StartedAt).ToUnixTimeSeconds()));
        }

        /// <summary>
        /// Every mark on the board as it was laid, for a client of <paramref name="side"/>: a trap
        /// its owner's foes have not seen go off stays theirs alone, as when it was laid.
        /// </summary>
        internal static IEnumerable<Game.FightMark> MarksSeenBy(FightInstance fight, int side)
            => MarksLaidBy(fight, side).Select(mark => ((Game.FightActionCaseMarkCells)mark.Payload).Value.Mark);

        private static IEnumerable<Game.GameActionFightEvent> MarksLaidBy(FightInstance fight, int side)
        {
            foreach (var mark in fight.Glifos.ToList())
            {
                if (mark.Gastado || mark.QuitadaAvisada || mark.Casillas.Count == 0) continue;
                var owner = fight.Buscar(mark.Dueno);
                if (mark.SoloParaSuBando && owner?.TeamId != side) continue;
                int cell = mark.Centro >= 0 ? mark.Centro : mark.Casillas.First();
                if (Managers.BombWalls.IsWall(mark))
                {
                    foreach (int wall in mark.Casillas) yield return CombatMarks.Wall(mark, wall);
                    continue;
                }
                if (mark.Tipo == Managers.EffectEngine.ColocaUnaTrampa)
                {
                    yield return CombatMarks.Trap(mark, cell, mark.HechizoQueLoPuso, mark.GradoQueLoPuso);
                    continue;
                }
                if (CombatMarks.IsShownOnly(mark))
                {
                    if (CombatMarks.Shown(mark) is { } shown) yield return shown;
                    continue;
                }
                bool aura = Managers.ForgelanceCombat.IsAura(fight, mark)
                    || mark.Tipo == GlifoDeAura && mark.HechizoQueLoPuso == Managers.ForgelanceCombat.Holmgang
                       && Managers.ForgelanceCombat.Is(owner);
                yield return aura ? CombatMarks.Aura(mark, mark.GradoQueLoPuso)
                    : CombatMarks.Glyph(mark, cell, mark.HechizoQueLoPuso, mark.GradoQueLoPuso);
            }
            foreach (var portal in fight.Portales.All)
                yield return CombatMarks.Portal(portal);
        }

        private static IEnumerable<(Fighter Target, Buff Buff)> LiveBuffs(FightInstance fight)
        {
            foreach (var target in TodosLosCombatientes(fight))
            {
                if (target == null || !target.IsAlive) continue;
                foreach (var buff in target.Buffs.Puestos)
                    if (buff.Vivo(fight.RoundNumber)) yield return (target, buff);
            }
        }

        internal static Task HandlePlacementPositionAsync(GameSession session, Jondo.Unity.Protocol.Game.FightPlacementPositionRequest request)
            => InPlacementTurnAsync(session, fight => ChangePlacementCellAsync(session, fight, request));

        private static async Task ChangePlacementCellAsync(GameSession session, FightInstance fight,
            Jondo.Unity.Protocol.Game.FightPlacementPositionRequest request)
        {
            var (who, newCell) = request;
            if (newCell == 0) return;

            // On whichever team. It was only looked for on blue, so in a challenge the challenged
            // player could not reposition: his request fell here without a word.
            var player = fight.Buscar(session.CharacterId);
            if (player == null) return;

            // An ally named, by his menu's «Cambiar de sitio», or the cell of one picked: a swap.
            var named = who != 0 && who != player.Id ? fight.Buscar(who) : null;
            // Not one's own hero named with the cell he is on: that is the click that picks him up. The
            // client's controller (fjv) takes a click whose pointer moved a little for a drag, sends it on
            // release with the cell he never left, and only then marks him. It waits for no answer.
            if (named != null && named.CellId == newCell && IsHisToPlace(fight, player, named)) return;
            var ally = named ?? fight.Todos.FirstOrDefault(o => o != player && o.IsAlive && o.CellId == newCell);
            if (ally != null && ally.IsAlive && ally.TeamId == player.TeamId && ally.CellId == newCell)
            {
                await OfferSwapAsync(fight, player, ally);
                return;
            }

            // Named with a cell of his side he does not stand on: whoever leads picks up an ally nobody
            // else plays (master Darmas in the tutorial) and puts him there. The player himself stays:
            // he was the one that moved.
            if (who != 0 && who != player.Id)
            {
                await PlaceAllyAsync(fight, player, fight.Buscar(who), newCell);
                return;
            }

            // And each on the cells of HIS side. It was always checked against the blue ones, which
            // against monsters is the same since there is only one person on blue.
            bool esAzul = fight.Azul.Contains(player);
            var suyas = esAzul ? fight.BluePlacementCells : fight.RedPlacementCells;
            if (!suyas.Contains(newCell))
            {
                Program.LogDebug($"[Fight] Cell {newCell} is not one of the " +
                                 $"{(esAzul ? "blue" : "red")} ones; no placing there.");
                return;
            }

            int oldCell = player.CellId;
            if (oldCell == newCell) return;

            fight.ChangePlacementCell(player.Id, newCell);
            if (player.CellId == newCell) ForgetSwapsOf(fight, player.Id);

            // The kmk says WHERE EACH ONE IS; it is not "this cell is freed". Everybody's position is
            // sent, which is what the real server does.
            //
            // I got this badly wrong the first time. In the capture, when the player repositioned a
            // kmk came out with two entries and one carried -1, so I read it as "the cell left goes
            // with nobody". But -1 is NOT nobody: it is the identifier of the FIRST MONSTER. That fight
            // had a single monster and it was exactly on that cell, so both readings fitted the same
            // bytes. Sent as "nobody", the client understood that monster -1 moved to the cell the
            // player had just left, and a piwi could be seen chasing him around the board.
            await SendPlacementDispositionsAsync(fight);

            Program.LogDebug($"[Fight] The player moves to cell {newCell} (coming from {oldCell}).");
        }

        internal static Task HandleReadyAsync(GameSession session, Jondo.Unity.Protocol.Game.FightReadyRequest request)
            => InPlacementTurnAsync(session, fight => request.IsReady ? DeclareReadyAsync(fight, session.CharacterId) : Task.CompletedTask);

        internal static Task HandleChallengeAsync(GameSession session, Game.GameRequest request)
            => InPlacementTurnAsync(session, async fight =>
            {
                if (!fight.Reglas.HayRetos) return;
                // The chooser is the character who opened this fight, even if the party leader joined later.
                if (request is (Game.ChallengeReadyRequest or Game.ChallengeSelectionRequest or Game.ChallengeValidateRequest)
                    && session.CharacterId != fight.OpenerId) return;
                switch (request)
                {
                    case Game.ChallengeReadyRequest: await ChallengeHandler.OpenAsync(session, fight); break;
                    case Game.ChallengeSelectionRequest select: await ChallengeHandler.MarkAsync(fight, select.ChallengeId); break;
                    case Game.ChallengeValidateRequest validate: await ChallengeHandler.ValidateAsync(session, fight, validate.ChallengeId); break;
                    case Game.ChallengeBonusChoiceRequest bonus: await ChallengeHandler.SettingsAsync(session, bonus); break;
                }
            });

        internal static Task ShowChallengeTargetAsync(GameSession session, Game.ChallengeTargetsRequest request)
            => InParticipantTurnAsync(session, fight => ChallengeWatcher.ShowTargetAsync(session, fight, request.ChallengeId));

        private static Task InPlacementTurnAsync(GameSession session, Func<FightInstance, Task> action,
            bool finishPendingFight = true)
            => InParticipantTurnAsync(session, async fight =>
            {
                if (fight.FinPendiente != 0)
                {
                    if (finishPendingFight) await FinishPendingFightAsync(session, fight);
                    return;
                }
                if (fight.State == FightState.Placement) await action(fight);
            });

        private static async Task InParticipantTurnAsync(GameSession session, Func<FightInstance, Task> action)
        {
            if (!session.IsAuthenticated || !session.HasCharacter || !session.IsInWorld || !session.State.IsInFight) return;
            long characterId = session.CharacterId;
            var fight = FightOf(characterId);
            if (fight == null) return;
            await InTurnAsync(fight, async () =>
            {
                // The request belongs to this instance even if the character joined another fight while waiting.
                if (!session.IsInWorld || !StillParticipating(session, characterId, fight)) return;
                using var context = SessionContext.Push(session); // Legacy end/start handlers still read player state.
                await action(fight);
            });
        }

        private static bool IsParticipant(FightInstance fight, long characterId)
            => !fight.Gone.Contains(characterId) && fight.EquipoDe(characterId) >= 0;

        private static bool StillParticipating(GameSession session, long characterId, FightInstance fight)
            => session.CharacterId == characterId && session.State.IsInFight && session.State.FightId == fight.FightId
                && ReferenceEquals(FightById(fight.FightId), fight) && IsParticipant(fight, characterId);

        // Called under the fight turn, including when the placement clock readies the opener.
        private static async Task DeclareReadyAsync(FightInstance fight, long characterId)
        {
            if (fight.State != Jondo.Unity.World.Fights.FightState.Placement)
            {
                Program.LogDebug("[Fight] A ready (kaq) with the fight already going; ignored.");
                return;
            }

            Program.LogDebug("[Fight] The player declares themselves ready (kaq).");

            // The members of his party with the automatic ready on are ready with him, BEFORE
            // the count of who is ready is made: fight 488 of the follow capture starts on the
            // leader's click with both kah side by side. See ReadyAlongWith in FightJoin.cs.
            var alongWith = ReadyAlongWith(fight, characterId);
            bool allReady = fight.MarkFighterReady(characterId);

            // No lqg + lqt here any more. That pair used to go out at every fight start as "the
            // switch that stops the client from regenerating life". Measured across the 400
            // captures it is the opposite of a fight switch: 203 lqg, every one followed by its lqt,
            // and only THREE anywhere near the messages that open a fight. Where they cluster is
            // behind look changes -- lxc, lwz, the emotes -- and behind world events: the footprint
            // of a regeneration being RE-EVALUATED, an empty "regen ends" and an empty "regen
            // begins at the default rate", which is what a server does when you sit down or stand
            // up. So sending it at fight start was starting the roleplay regeneration inside the
            // fight: the damage landed on the client's own bar and the bar climbed back one point at
            // a time towards the WORLD maximum ("2400/2386", above a maximum the erosion had already
            // lowered). The real server sends nothing at fight start. What the pair means is still an
            // inference; that it does not belong at fight start is measured.

            // Acknowledged, which is the only thing the real server answers to ready.
            //
            // To EVERYBODY, not just whoever pressed it. The kah is what draws the two crossed swords
            // over the portrait, and since it was sent only through the socket of whoever declared
            // himself ready, the other never found out: on his screen the rival was still unmarked.
            await ATodosAsync(fight, new Jondo.Unity.Protocol.Game.FightHumanReadyStateEvent(characterId, true));
            foreach (long otro in alongWith)
            {
                await ATodosAsync(fight, new Jondo.Unity.Protocol.Game.FightHumanReadyStateEvent(otro, true));
            }

            if (allReady) await StartFightAsync(fight);
        }

        /// <summary>
        /// Starts the fight for real, with the burst the real server sends after ready:
        ///
        ///   kai   placement is over
        ///   jyy   the spell bar
        ///   jxz   which round it is
        ///   jxc   the cooldowns
        ///   jto   opens
        ///   jxb   ALL the fighters with the full sheet
        ///   jwi   closes
        ///   jxh   "confirm to me", and the client answers jwz
        ///
        /// The kai is the cut between the two phases: placement goes before it and the fight after.
        /// </summary>
        internal static async Task StartFightAsync(FightInstance fight)
        {
            // Once per fight, whether started by a ready, the placement clock or another caller.
            if (!fight.TryClaimStart()) return;

            // An adventure fight's monsters at the level of the strongest of the people who fight,
            // now that they are known: a join to an ordinary group rebuilds nothing during placement,
            // and this start's jxb carries every sheet whole. Before the start, which keeps the
            // turn list the scaled initiatives give.
            Managers.AdventureScaling.Apply(fight);

            if (fight.State != Jondo.Unity.World.Fights.FightState.Ongoing) fight.StartFight();
            if (fight.Reglas.PagaElKoliseo) await UpdateHallCountAsync();
            fight.CancelPlacementTimer();

            // A dimension dungeon's boss is fought in waves, as many monsters each as the first
            // now that the people who fight are known.
            PlanDimensionWaves(fight);

            // And the spells a monster of the fight lends its enemies (MonsterLentSpells): the
            // Crujidor de hielo's Grieta, before the bursts that carry each bar.
            Managers.MonsterLentSpells.OnFightStarts(fight);
            StartDebugArena(fight);

            // On Zuhul's summit the launch spends a Revancha for each reinforcement a fighter bears,
            // before the bursts that carry the fighters' attitudes (ZuhulAltar).
            if (fight.RoleplayMapId == Managers.ZuhulAltar.Map)
                foreach (var sesion in Publico(fight))
                    await ZuhulAltarHandler.SpendAtLaunchAsync(sesion, fight);

            // The placement is over: the swords go from the map (hpr). Nobody joins any more.
            await SwordsGoneAsync(fight);

            // And a defended fight's alliance sees it go from waiting to fighting.
            await AllianceFights.StartedAsync(fight);
            await TaxCollectorHandler.FightStartedAsync(fight);

            // Fill shared choice slots once, before any participant receives the end of placement.
            if (fight.Reglas.HayRetos) await ChallengeHandler.FillMissingAsync(fight);

            // And the whole burst to each one from his own context. It is sent whole and separately,
            // instead of splitting «this to everybody and this to whoever», because the order the
            // capture carries -- kai, jyy, jxz, jxc, jto, jxb, jwi, jxh -- mixes fight frames with
            // frames of whoever is watching, and splitting it would leave a client receiving the jxb
            // out of its own sequence.
            ControlledCharactersBornWaiting(fight);
            await ACadaUnoAsync(fight, session => ArrancarParaUnoAsync(session, fight));

            // And what happens on the board before the first turn, once, behind everybody's burst.
            await BoardStartsAsync(fight);
        }

        /// <summary>
        /// What happens on the board between the opening bursts and the first turn: the passives
        /// and attitudes, the raids' own starts, and the first turn asked for -- ONCE a fight, from
        /// the context of the first person in it, as the fight's other once-a-fight steps run.
        /// </summary>
        /// <remarks>
        /// It closed each person's burst, so it ran once per person: with two, every attitude was
        /// cast and applied twice, the Guardián laid sixteen glyphs, the turn was asked for twice,
        /// and the second person saw the first's run before his own kai.
        /// </remarks>
        private static async Task BoardStartsAsync(FightInstance fight)
        {
            var first = Publico(fight).FirstOrDefault();
            if (first == null) return;
            try
            {
                using (SessionContext.Push(first))
                {
                    var stream = first.Stream;
                    if (Coffiot.IsPuzzle(fight) && !Coffiot.EnoughPlayers(fight))
                    {
                        await LoseAtOnceAsync(stream, fight);
                        return;
                    }

                    if (Coffiot.IsPuzzle(fight)) await Coffiot.ClearSpawnCellsAsync(fight);
                    await CascadaDePasivosAsync(stream, fight);

                    // The Reina's jails: their monsters and Floráculos, the cages closed.
                    await Managers.GuildRaidReina.OnFightStartedAsync(stream, fight);

                    // The Princesa's Flor Maldita in the middle of her board.
                    await Managers.GuildRaidPrincesa.OnFightStartedAsync(stream, fight);

                    // A fight a raid's enigma says is lost from its start -- a wrong protector of the
                    // Enclave's -- ends here, before the first turn.
                    if (Managers.GuildRaidEnclave.LostFromTheStart(fight))
                    {
                        await LoseAtOnceAsync(stream, fight);
                        return;
                    }

                    // Belladona's chess: the players turned into its pieces, its glyphs laid.
                    await Managers.GuildRaidEfedra.OnFightStartedAsync(stream, fight);

                    // A dimension dungeon's timeline shows its waves from the first turn.
                    await FirstDimensionWaveAsync(fight);

                    // What was put so far was put as the fight began (AguantaSuTurno).
                    fight.CloseTheStart();
                    await AskToConfirmAsync(first, fight);
                }
            }
            catch (Exception ex)
            {
                Program.LogDebug($"[Fight] The board of fight #{fight.FightId} failed to start: {ex.Message}");
            }
        }

        /// <summary>The starting burst, as ONE of the people in the fight sees it.</summary>
        private static async Task ArrancarParaUnoAsync(GameSession session, FightInstance fight)
        {
            long me = session.CharacterId;
            var character = DatabaseManager.GetCharacterById(me);
            ActivityJournal.Current.Write("fight.started", session.AccountId, me,
                new
                {
                    fightId = fight.FightId,
                    mapId = fight.MapId,
                    roleplayMapId = fight.RoleplayMapId,
                    monsters = fight.Rojo.Count,
                });

            // Achievement challenges are evaluated per person, after the shared choices and before kai.
            if (fight.Reglas.HayRetos) await ChallengeHandler.ImposeAsync(session, fight);

            await session.SendAsync(new Game.FightStartEvent());

            // And the final list, which goes between the kai and the jyy.
            if (fight.Reglas.HayRetos) await ChallengeHandler.SendFinalListAsync(session, fight);

            // The spells fought with are the SAME the character has outside the fight, and with the
            // same guts: the usual hms carries f1 { f1: grade, f3: spell, f4: 1 } and the jyy repeats
            // it in its f6. It used to be read from the shortcut bar, which can be half filled, and
            // that is why the client showed every spell during placement -- its own, from before --
            // and went blank at the start of the turn, when our short list finally reached it.
            var spellLayout = Managers.FightSpellLayout.ForFight(session, character?.Breed ?? 0);
            var spells = spellLayout.Spells;

            await session.SendAsync(SpellBar(me, me, spells, spellLayout.Bar, spellLayout.WithWeapon));

            await session.SendAsync(new Game.FightNewRoundEvent(0, FirstRound));

            // The challenges that point out an enemy do it here, after the jyy, which is where the
            // three kwm of the captures come out.
            if (fight.Reglas.HayRetos) await ChallengeWatcher.FightStartedAsync(session, fight);

            // The spells that are BORN with a cooldown: their grade's InitialCooldown. In the Paso de
            // Cacería capture the fight's first jxc carries {370:1, 373:1, 32469:1}, and in the
            // database those three are exactly the ones with InitialCooldown at one.
            // On whichever team, for the same reason: in a challenge the watcher can be on red and
            // was left without his initial cooldowns.
            var yoMismo = fight.Buscar(me);
            if (yoMismo != null) BornWithInitialCooldowns(session, yoMismo, spells);

            await session.SendAsync(SpellCooldowns(me, yoMismo));

            // And the bar of each ally he plays, as a summon's comes when it is summoned: Barnabé's.
            foreach (var played in fight.Azul.Where(f => f.IsPlayedAlly && f.ControlledBy(me)).ToList())
            {
                await session.SendAsync(SpellCooldowns(played.Id, played));
                await session.SendAsync(PlayedAllyContext(played, me));
            }

            await session.SendAsync(new Game.SequenceStartEvent(Game.SequenceType.FightStart));

            // Everybody's full sheets. This is where the life, the level and the resistances that
            // travelled empty during placement arrive.
            // Each with HIS face and HIS identity, and a creature only whoever really is one.
            //
            // Here were the two halves of what was seen when a challenge started. The blue team was
            // built with «character» -- the sheet of whoever receives -- for ALL its members, so the
            // teammate was drawn with one's own face. And the red team was announced entirely as a
            // monster, with a monster identity and id zero: that is what turned the person in front
            // into a question mark as soon as the fight started, after having looked fine during
            // placement.
            // In PLAY ORDER, the same order as the jzu: the real fight-start jxb lists the first
            // player first, and the client indexes its carousel against that.
            var everyone = FightersInPlayOrder(fight).Select(fighter => BoardFighter(fight, fighter, ongoing: true,
                tellLife: true)).ToArray();
            await session.SendAsync(new Game.FightSynchronizeEvent(everyone));
            await session.SendAsync(new Game.SequenceEndEvent(fight.SiguienteAccion(), me));

            Program.LogDebug($"[Fight] Fight #{fight.FightId} starts: " +
                             $"{everyone.Length} fighters, first {fight.CurrentFighter?.Id}.");

            // What he carries for every spell -- a dream's "Sorts : +1 Portée maximale" -- for his
            // client to draw and allow.
            if (yoMismo != null)
                await SendEverySpellModifiersAsync(session.SendAsync, fight, yoMismo, spells.Select(s => s.Spell));

            // And those of each character he plays, a hero of the Heroes mod: his client draws and
            // allows the hero's spells from them as it does his own.
            foreach (var played in fight.Azul.Concat(fight.Rojo)
                         .Where(f => f.IsPlayedAlly && f.IsCharacter && f.ControlledBy(me)).ToList())
                await SendEverySpellModifiersAsync(session.SendAsync, fight, played,
                    PlayedCharacterLayout(played).Spells.Select(s => s.Spell));

            // In an arena fight the client greys its leave button out until the server unlocks
            // giving up, and nothing did: against JondoBots there was no way out but losing. The
            // kme it then sends is the one AbandonAsync already answers.
            // And in one of people the same button opens the surrender window -- leave alone, or
            // vote with the team to give up (KoliseoSurrender) --: the 2v2 capture's ltm "0801"
            // before the first round, with the button's f2 on top. Without it the button stayed
            // grey the whole fight and there was no way out.
            await SendSurrenderStateAsync(session, fight);

            // The board's own start -- the passives, the raids' and the first turn -- follows
            // everybody's burst, once (BoardStartsAsync).
        }

        /// <summary>
        /// The spells a fighter is BORN waiting for: their grade's InitialCooldown, at the grade he
        /// casts them at (<see cref="LimitesDelQueLanza"/>: a monster he fights as at its spells'
        /// own grades, a played character at his own).
        /// </summary>
        private static void BornWithInitialCooldowns(GameSession session, Fighter fighter, IEnumerable<(int Spell, int Grade)> spells)
        {
            foreach (var (hechizo, _) in spells)
            {
                int espera = LimitesDelQueLanza(session, fighter, hechizo).EsperaInicial;
                if (espera > 0) fighter.Recarga[hechizo] = espera;
            }
        }

        /// <summary>
        /// Each character played from another one's client -- a hero of the Heroes mod, put in at
        /// the opening or behind a player who joined -- born waiting for his spells as a player is.
        /// </summary>
        /// <remarks>
        /// A player gets his initial cooldowns in his own burst (<see cref="ArrancarParaUnoAsync"/>),
        /// which runs only for the sessions <see cref="Publico"/> finds; a hero's session is no
        /// registered one, so he started with none and could cast Teleportation (13249) in round one.
        /// Done once, before the bursts, so the jxc his controller gets for him already carries them.
        /// </remarks>
        private static void ControlledCharactersBornWaiting(FightInstance fight)
        {
            foreach (var fighter in fight.Azul.Concat(fight.Rojo).ToList())
            {
                if (!fighter.IsPlayedAlly || !fighter.IsCharacter
                    || !_controlledCharacters.TryGetValue(fighter, out var controlled))
                    continue;
                BornWithInitialCooldowns(controlled.Session, fighter, controlled.Layout.Spells);
            }
        }

        private static Game.FightSpellCooldownEvent SpellCooldowns(long id, Fighter? fighter)
            => new(RecargasDe(fighter).Select(row => new Game.FightSpellCooldown(row.Spell, row.Rounds)).ToArray(), id);

        /// <summary>
        /// His waits in the middle of a round, with a round's for each spell his side has no cast left of
        /// (<see cref="Managers.SharedCasts"/>): the client's bar counts what each fighter casts, not what his
        /// side does, and went on offering a spell an ally had spent for both. Only to who has yet to play in
        /// this round: the waits told as his turn ends take it off again, and the next round has its own casts.
        /// </summary>
        private static Game.FightSpellCooldownEvent WaitsInThisRound(FightInstance fight, Fighter fighter)
        {
            var waits = RecargasDe(fighter).ToDictionary(row => row.Spell, row => row.Rounds);
            foreach (int spell in Managers.SharedCasts.SpentBy(fight, fighter.TeamId))
                if (SharesInThisRound(fight, fighter, spell)) waits[spell] = Math.Max(1, waits.GetValueOrDefault(spell));
            return new(waits.Select(row => new Game.FightSpellCooldown(row.Key, row.Value)).ToArray(), fighter.Id);
        }

        private static bool SharesInThisRound(FightInstance fight, Fighter fighter, int spell)
            => fight.TurnOrder.IndexOf(fighter) >= fight.CurrentTurnIndex
               && (fighter.HechizosDeInvocado?.Any(known => known.Spell == spell) == true
                   || fighter.IsCharacter && Managers.SpellTable.PairsOf(fighter.Breed).Any(pair => pair.Base == spell || pair.Variant == spell));

        private static Game.FightActorContextEvent SpellBar(long actorId, long controllerId,
            IReadOnlyList<(int Spell, int Grade)> spells, IEnumerable<(int Slot, int Spell)> bar, bool withWeapon,
            Game.SpellType spellType = Game.SpellType.Unknown1)
        {
            var items = new List<Game.SpellItem>(spells.Count + (withWeapon ? 1 : 0));
            if (withWeapon) items.Add(new(1, 0, Game.SpellType.Unknown2));
            items.AddRange(spells.Select(spell => new Game.SpellItem(spell.Grade, spell.Spell, spellType)));
            return new(actorId, controllerId, items,
                bar.Select(slot => new Game.Shortcut(slot.Slot, new Game.ShortcutCaseShortcutSpell(new(slot.Spell)))).ToArray());
        }

        private static Game.FightActorContextEvent PlayedAllyContext(Fighter played, long controllerId)
        {
            if (!played.IsCharacter) return SummonContext(played, controllerId);
            var (spells, bar, withWeapon) = PlayedCharacterLayout(played);
            return SpellBar(played.Id, controllerId, spells, bar, withWeapon);
        }

        private static Game.FightActorContextEvent SummonContext(Fighter summon, long controllerId)
            => SpellBar(summon.Id, controllerId, summon.HechizosDeInvocado,
                summon.HechizosDeInvocado.Select((spell, slot) => (slot, spell.Spell)), false, Game.SpellType.Unknown6);

        /// <summary>
        /// A fight lost at once: the side with the players dies inside one sequence, as giving up
        /// does (AbandonAsync), and the result screen follows the client's acknowledgement.
        /// </summary>
        internal static Task LoseAtOnceAsync(NetworkStream stream, FightInstance fight) => SideFallsAsync(stream, fight, players: true);

        /// <summary>
        /// A side of a fight falls at once -- the players' or the one against them --, inside one
        /// sequence as giving up does, and the result screen follows the client's acknowledgement.
        /// </summary>
        internal static async Task SideFallsAsync(NetworkStream stream, FightInstance fight, bool players)
        {
            var player = TodosLosCombatientes(fight).FirstOrDefault(f => f != null && !f.IsMonster && !f.EsInvocado);
            var side = player == null ? new List<Fighter>() : players ? fight.Aliados(player.Id) : fight.Enemigos(player.Id);
            await FallTogetherAsync(stream, fight, side, players ? "players'" : "other");
        }

        /// <summary>
        /// A side falls at once, inside one sequence as giving up does: everyone of it still
        /// standing dies, and the result screen follows the client's acknowledgement.
        /// </summary>
        private static async Task FallTogetherAsync(NetworkStream stream, FightInstance fight, List<Fighter> side,
                                                    string which)
        {
            var losers = side.Where(f => f.IsAlive).ToList();
            if (losers.Count == 0)
            {
                // Nobody of it is left standing -- the blow that ended it was the side's last
                // one, as when the player had already died and the ally who had to live fell
                // after him --: the fight is over the usual way. Returning here left it
                // waiting for an end nobody would send.
                await CheckFightOverAsync(stream, fight);
                return;
            }
            var author = (fight.CurrentFighter ?? losers[0]).Id;
            PararElReloj(fight);

            await ATodosAsync(fight, new Game.SequenceStartEvent(Game.SequenceType.CharacterDeath));
            foreach (var loser in losers)
            {
                RecordGroupDeath(fight, loser);
                await FallsAsync(stream, fight, loser.Id, loser);
            }
            await ReenviarLaListaAsync(stream, fight);

            int closure = fight.SiguienteAccion();
            await ATodosAsync(fight, new Game.SequenceEndEvent(closure, author));
            await ATodosAsync(fight, new Game.FightIsTurnReadyEvent());
            Program.LogDebug($"[Fight] Fight #{fight.FightId}: the {which} side falls at once.");
            await CheckFightOverAsync(stream, fight, closure, alreadyAsked: true);
        }

        // The group sequence already includes summons. Record each death as in
        // CaenSusInvocadosAsync without sending a second death for those summons.
        internal static void RecordGroupDeath(FightInstance fight, Fighter fighter)
        {
            fighter.CurrentHP = 0;
            if (!fight.Muertos.Contains(fighter)) fight.Muertos.Add(fighter);
        }

        private const int FirstRound = 1;

        /// <summary>
        /// What a fighter carries for every spell (<see cref="Fighter.EverySpell"/>), told to the
        /// client the way the real server tells it: one hnd per spell, the weapon left out, for
        /// each modifier the hnd has a number for. Measured in the long dream capture: once the
        /// dream's "+1 alcance máximo" (281) was gained, every fight opened with 29 hnd
        /// "f2 1, f3 1, f4 12" right after the jxb, one for each of the jyy's 30 entries but the
        /// weapon's, in the jyy's order. The cast interval's (286) has no number and stays the
        /// server's alone, as a buff's does.
        /// </summary>
        internal static async Task SendEverySpellModifiersAsync(Func<Game.ApplySpellModifierEvent, Task> send, FightInstance fight,
                                                                Fighter who, IEnumerable<int> spells)
        {
            foreach (var (kind, action, spell, total) in EverySpellModifiers(fight, who, spells))
                await send(CombatActions.Modifier(who.Id, kind, spell, total, action));
        }

        private static IEnumerable<(int Kind, int Action, int Spell, int Total)> EverySpellModifiers(
            FightInstance fight, Fighter who, IEnumerable<int> spells)
        {
            var aspects = who.EverySpell.Where(m => m.Value != 0).Select(m => m.Key).ToList();
            if (aspects.Count == 0) yield break;
            var list = spells.Where(s => s != 0).Distinct().ToList();
            foreach (var aspect in aspects)
            {
                if (Managers.SpellModifiers.OnTheWire(aspect) is not { } wire) continue;
                foreach (int spell in list)
                    yield return (wire.Kind, wire.Action, spell, Managers.SpellModifiers.Total(who, spell, aspect, fight.RoundNumber));
            }
        }

        /// <summary>
        /// Whether giving up is open from the first turn: a Koliseo fight where this character is
        /// the only person, everybody else a JondoBot or a summon. With somebody else in it the
        /// abandonment would reach nobody but whoever leaves (see AbandonAsync).
        /// </summary>
        internal static bool CanGiveUpAtOnce(FightInstance fight, long characterId)
        {
            if (fight == null || fight.KoliseoMode < 0) return false;
            var people = fight.Azul.Concat(fight.Rojo)
                              .Where(f => f != null && !f.EsInvocado && !f.IsBot && !f.IsMonster)
                              .ToList();
            return people.Count == 1 && people[0].Id == characterId;
        }


        /// <summary>
        /// Ask the clients to confirm that they have played the preceding sequences, before opening the turn.
        /// </summary>
        private static async Task AskToConfirmAsync(GameSession session, FightInstance fight)
        {
            var next = fight.CurrentFighter;
            if (next == null) return;

            // Every participant can confirm; spectators observe the prompt without holding the turn.
            await ATodosAsync(fight, new Game.FightIsTurnReadyEvent());

            // And if no client answers at all, the turn still opens: after a summon its player
            // drives had passed its turn, the client sent no jwz and the fight stood still for good.
            _ = AwaitTheOthersAsync(ClockOwner(session, fight, next), fight, NobodyConfirmedWaitMs, "No client confirmed");
        }

        // The player controlling this turn may not be the last one to confirm. For an
        // unattended turn (including a monster), keep the participant driving the fight.
        private static GameSession ClockOwner(GameSession session, FightInstance fight, Fighter fighter)
        {
            var controller = fighter.EsInvocado || fighter.IsPlayedAlly ? Dueno(fight, fighter)
                : fighter.IsMonster ? null : ClientPlaying(fighter);
            return controller != null && StillParticipating(controller, controller.CharacterId, fight) ? controller : session;
        }

        // Called only by delayed work. Packet handlers already hold the session turn.
        private static async Task AfterDelayAsync(GameSession owner, FightInstance fight, int delayMs,
            Func<Task> action, CancellationToken cancellation = default)
        {
            long characterId = owner.CharacterId, fightId = fight.FightId;
            try
            {
                await Task.Delay(delayMs, cancellation);
                using var turn = await owner.EnterTurnAsync();
                await InTurnAsync(fight, async () =>
                {
                    if (cancellation.IsCancellationRequested || fight.FightId != fightId || !StillParticipating(owner, characterId, fight)
                        || fight.State != FightState.Ongoing || fight.FinPendiente != 0) return;
                    await action();
                });
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            catch (Exception ex) { Program.LogDebug($"[Fight] Delayed action for {characterId} in #{fightId} failed: {ex.Message}"); }
        }

        /// <summary>
        /// Stopping ONE fight's turn clock.
        ///
        /// It was a static CancellationTokenSource, one for the whole server, so the second player to
        /// start a turn cancelled the first one's clock: only the last had a turn cut-off, and for the
        /// others, if they walked away from the keyboard, the fight never moved on. The right piece
        /// already existed unused -- FightInstance.TurnTimerCts -- and only dead code from the previous
        /// version touched it.
        /// </summary>
        private static void PararElReloj(FightInstance? fight) => fight?.CancelTurnTimer();

        /// <summary>
        /// The player's turn clock, and the lock that keeps it from writing over anybody.
        ///
        /// The turn NEVER ended: the client draws the countdown the jzc tells it, reaches zero and keeps
        /// counting into the negatives, because on the server's side there was nobody to take the turn
        /// away. There was a timer -- StartTurnTimer --, but it hung from a handler nobody calls, from
        /// 3.6.4.3's fight code, and on top of that it sent opcodes that do not exist in this version.
        ///
        /// The deadline is the SAME one that travels in the jzc, not a separate constant: there was one
        /// of 300 tenths living alongside the 400 actually sent, and it would have cut the turn ten
        /// seconds before what the client shows.
        ///
        /// It acts from a pool thread, so it takes the same locks as what comes from the client: the
        /// session's that armed it and the fight's (FightInstance.Turno). Under the session's alone a
        /// clock armed from one player's session passed the turn while the player whose turn it was
        /// cast from his own.
        /// </summary>
        internal static Task RunTurnClockAsync(GameSession owner, FightInstance fight, Fighter quien, int decimas)
        {
            PararElReloj(fight);

            // A monster gets no clock: it plays by itself and hands over the turn itself. A summon a
            // player is playing gets one, like the player: 150 tenths in the captures.
            if ((quien.IsMonster && Dueno(fight, quien) == null) || decimas <= 0) return Task.CompletedTask;

            var reloj = new System.Threading.CancellationTokenSource();
            fight.TurnTimerCts = reloj;

            int round = fight.RoundNumber, turn = fight.TurnNumber;
            return AfterDelayAsync(owner, fight, decimas * 100, async () =>
            {
                // Deaths and summons can move the active fighter to another slot mid-turn.
                if (fight.TurnTimerCts != reloj || fight.TurnNumber != turn || fight.RoundNumber != round
                    || fight.CurrentFighter != quien || WaitingForWithdrawal(fight)) return;
                Program.LogDebug($"[Fight] {quien.Id} ran out of time; the turn is passed.");
                await PassTurnAsync(owner, fight);
            }, reloj.Token);
        }

        /// <summary>
        /// Whether the client that plays this character is connected. A summon's owner is asked
        /// in <see cref="TurnDeciseconds"/> itself; a monster and a JondoBot have no client to wait for.
        /// </summary>
        private static bool HisClientIsThere(Fighter fighter)
            => fighter.IsMonster || fighter.EsInvocado || fighter.IsBot
               || SessionRegistry.FindByCharacter(PlayerOf(fighter)) != null;

        /// <summary>
        /// His client is gone while the fight waits on him -- his own turn, or one of a summon he
        /// plays --: what is left of that turn is cut to the length of a turn nobody plays.
        /// </summary>
        /// <remarks>
        /// On a test server a character's turn is the harness hour (<see cref="HarnessTurnDeciseconds"/>).
        /// A client closed in the middle of its turn left the fight waiting that hour, and the next
        /// hour on every turn of his after it; a dungeon's boss group stayed "already being fought"
        /// for everybody else all that time. The fight goes on without him (SessionTeardown), at
        /// the real game's pace, and he can still come back to it.
        /// </remarks>
        internal static async Task HisClientLeftAsync(GameSession session)
        {
            long me = session.CharacterId;
            var fight = me > 0 ? FightById(session.State.FightId) : null;
            if (fight == null || fight.State != Jondo.Unity.World.Fights.FightState.Ongoing) return;

            using var turn = await session.EnterTurnAsync();
            await InTurnAsync(fight, () =>
            {
                if (!StillParticipating(session, me, fight) || fight.State != FightState.Ongoing || fight.FinPendiente != 0
                    || WaitingForWithdrawal(fight)) return Task.CompletedTask;
                var current = fight.CurrentFighter;
                var announced = fight.LastAnnouncedTurn;
                if (current == null || !announced.Announced || announced.FighterId != current.Id
                    || announced.Round != fight.RoundNumber)
                    return Task.CompletedTask;

                var player = current.EsInvocado ? fight.Buscar(current.Invocador) : current;
                if (player == null || player.IsMonster || PlayerOf(player) != me) return Task.CompletedTask;

                var now = DateTime.UtcNow;
                int unplayed = current.EsInvocado ? Network.FightProtocol.SummonTurnDeciseconds
                                                  : TurnDeciseconds(fight, current, harness: false);
                if (announced.RemainingDeciseconds(now) <= unplayed) return Task.CompletedTask;

                fight.LastAnnouncedTurn = announced with { Deciseconds = unplayed, StartedUtc = now, Carried = 0 };
                _ = RunTurnClockAsync(session, fight, current, unplayed);
                Program.LogDebug($"[Fight] {me}'s client left in the turn of {current.Id}: " +
                                 $"{unplayed} tenths left of it.");
                return Task.CompletedTask;
            });
        }

        /// <summary>
        /// How long a turn waits for the clients that have not confirmed it once one has: one whose
        /// window froze or that is gone must not hold the fight up for good.
        /// </summary>
        private const int ConfirmationWaitMs = 10_000;

        /// <summary>
        /// How long a turn waits when no client has confirmed it at all: longer, as a client may
        /// still be playing out the last turn's blows, but not for ever.
        /// </summary>
        private const int NobodyConfirmedWaitMs = 20_000;

        /// <summary>
        /// The people whose clients confirm the turns: those of the fight connected to it.
        /// </summary>
        private static IEnumerable<long> AwaitedConfirmations(FightInstance fight)
            => TodosLosCombatientes(fight)
                .Where(f => !f.IsMonster && !f.EsInvocado && !f.IsPlayedAlly && !fight.Gone.Contains(f.Id))
                .Select(f => f.Id)
                .Where(id => SessionRegistry.FindByCharacter(id)?.State.FightId == fight.FightId)
                .ToList();

        /// <summary>
        /// The turn waits for the clients still drawing; if they have not answered in
        /// <see cref="ConfirmationWaitMs"/>, it opens all the same, under the same locks as a jwz.
        /// </summary>
        internal static Task AwaitTheOthersAsync(GameSession owner, FightInstance fight,
            int waitMs = ConfirmationWaitMs, string who = "Not every client")
        {
            int round = fight.RoundNumber, slot = fight.TurnSlot, turn = fight.TurnNumber;
            var fighter = fight.CurrentFighter;
            return AfterDelayAsync(owner, fight, waitMs, async () =>
            {
                if (fighter == null || fight.CurrentFighter != fighter || fight.RoundNumber != round || fight.TurnSlot != slot
                    || fight.TurnNumber != turn || !fight.TurnAwaitingConfirmation) return;
                Program.LogDebug($"[Fight] {who} confirmed the turn of {fighter.Id} in {waitMs / 1000} s; it opens without them.");
                await OpenTurnAsync(owner, fight, fighter);
            });
        }

        // Only a real reply counts toward the quorum. Timeouts and completed choices resume
        // directly at OpenTurnAsync. All three paths already own the fight turn.
        internal static Task ConfirmAsync(GameSession session, FightInstance fight)
        {
            var fighter = fight.CurrentFighter;
            if (fighter == null || fight.State != FightState.Ongoing || fight.FinPendiente != 0
                || !fight.TurnAwaitingConfirmation || !IsParticipant(fight, session.CharacterId)) return Task.CompletedTask;

            // Every client has to have shown what came before: the first to answer waits for the
            // others, and only if they never do does the turn open without them.
            if (!fight.ConfirmTurn(fight.RoundNumber, fight.TurnSlot, fighter.Id, session.CharacterId, AwaitedConfirmations(fight)))
            {
                _ = AwaitTheOthersAsync(ClockOwner(session, fight, fighter), fight);
                return Task.CompletedTask;
            }
            return OpenTurnAsync(session, fight, fighter);
        }

        private static async Task OpenTurnAsync(GameSession session, FightInstance fight, Fighter fighter)
        {
            if (WaitForHero(fight, fighter)) return;

            // In a challenge both clients answer and the work of opening the turn is a single one.
            // The second jwz is let go without doing anything: otherwise expired summons are undone
            // twice and the points are given back twice.
            if (!fight.AtenderElTurnoUnaVez(fight.RoundNumber, fight.TurnSlot, fighter.Id)) return;

            // A choice he has left unanswered is made for him before he plays.
            using var context = SessionContext.Push(session); // Turn effects still use legacy handlers.
            var stream = session.Stream;
            await ChooseBeforeHisTurnAsync(session, fight, fighter);

            int duration = TurnDeciseconds(fight, fighter,
                harness: Network.ControlApi.LongTestTurns && HisClientIsThere(fighter));

            // A turn of his, or of a summon he drives, for the per-turn averages of the end.
            if (!fighter.IsMonster || Dueno(fight, fighter) != null)
            {
                var suyas = StatisticsBehind(fight, fighter);
                if (suyas != null) suyas.TurnsPlayed++;
            }

            // To both. It is what switches on the turn clock, and since it went out only through the
            // socket of whoever confirmed, the other was left with the fight started and no countdown.
            // And what he kept of the turn he passed (FightProtocol.SavedAfter): in the f4, and on
            // the clock.
            int carried = KeepsTurnTime(fighter) ? fighter.SavedTurnTime : 0;

            // A turn played twice a round (4059) came into the timeline or left it: the list again
            // first, so the turn below finds its entry.
            if (fight.TakeTimelineChange()) await ReenviarLaListaAsync(stream, fight);

            // A turret that has become its Steamer's since: its bar, before any turn starts.
            await HandOverWhatBecameHisAsync(fight);

            await ATodosAsync(fight, new Game.FightTurnEvent(fighter.Id, duration,
                fight.PlayingAdditional?.Id ?? "", carried, TurnTimeOverrideDeciseconds: null, fight.CurrentTurnIndex));
            fight.LastAnnouncedTurn = new FightInstance.AnnouncedTurn(
                fighter.Id, fight.CurrentTurnIndex, fight.RoundNumber, duration, DateTime.UtcNow, carried);

            // The portals this turn brings back, right behind the jzc (FightPortals.cs).
            await PortalsAtTurnStartAsync(fight, fighter);

            // A summon whose time is up dies here too, at the first turn of its round -- in
            // the capture the beacon comes out in round 28 and her death arrives at the start
            // of the player's turn in the 30 -- through the waiting row of the 141 her own
            // spell hung on her, in ApplyDuePendingAsync below. It used to be a hand-measured
            // table and a bare jwe 103 outside any sequence, which the 3.6.10.10 client does
            // not apply: the beacon died on the server and stayed on the screen, and her cell
            // could not be aimed at.

            // Delayed one-shot heals, before the ordinary expiry sweep can remove their temporary
            // panel entry.
            //
            // "At the start of their round" would be the tidy sentence and it is not what happens:
            // this runs from ConfirmAsync, which fires at the start of EVERY fighter's turn, and
            // the heal activates on the first of those where round >= EmpiezaEnRonda. So it lands
            // on whichever turn happens to open the round -- which can be an enemy's. It matches
            // how the rest of the delayed effects here already behave, and there is no capture of
            // a delayed heal to say whether Ankama does the same.
            await ApplyDelayedHealingAsync(stream, fight);

            // And the rest of what was waiting for this round: kills, markers, points.
            await ApplyDuePendingAsync(stream, fight);
            if (fight.State != Jondo.Unity.World.Fights.FightState.Ongoing) return;

            // The expired buffs drop before the points are given back, so that what is given back is
            // what really belongs to this round. And each one has to be announced with its jya, which
            // is how the client removes them from the panel: by number, one by one.
            // ALL the buffs, not only those of whoever plays: the ones the player put on a piwi drop
            // all the same, and until now only whoever was starting his turn was swept.
            //
            // But only the rows whose CASTER is the one starting his turn: that is when the real
            // server drops them, not at the first turn of the round. It matters whenever the
            // caster is not first in the order: a "-2 PA" put on a monster that plays before
            // its caster fell at the monster's turn start, before it could cost him a thing.
            // The rows of a summon fall at the summon's turn; those of one that never plays
            // -- a bomb -- at its owner's; and those of a caster no longer in the fight, at
            // anybody's, as before. Measured on the rounds a monster opens: thirteen rows of
            // the player fall at his own turn against one at the monster's, and fifty-seven
            // rows of summons at the summon's.
            // The states held before the sweep, for the glyphs fired under him further down: kept
            // aside here, and in force only while those glyphs fire (StatesBeforeTheSweep), so the
            // hooks of the states that fall now still see them gone.
            var statesBeforeTheSweep = (fighter.Id, new HashSet<int>(fighter.Buffs.Estados));
            var caducados = TurnStartSweep(fight, fighter);
            // The ones of them that fell at this very start: the turn-start hooks below read them
            // as held too (TurnStartHooksAsync).
            var statesThatFellNow = (fighter.Id, new HashSet<int>(statesBeforeTheSweep.Item2.Except(fighter.Buffs.Estados)));

            if (caducados.Count > 0)
            {
                // And wrapped in their sequence. The notices went loose, bare, and the 3.6.10.10
                // client only applies what reaches it inside an open jto -- it is what it later
                // acknowledges with its jti --, so it was swallowing them: the buff dropped on the
                // server and stayed drawn on the panel forever. Measured over the captures: 5,091 of
                // the 5,098 real jya go inside a sequence; of ours, none.
                await ATodosAsync(fight, new Game.SequenceStartEvent(Game.SequenceType.Triggered));

                foreach (var (quien, caido) in caducados)
                {
                    // If the buff touched a spell's RANGE, its modifier is withdrawn first. The hnk is
                    // exactly that: the withdrawal. It is not the declaration that goes with the hnd,
                    // which is how it was first implemented and why giving range did nothing -- it was put
                    // on and taken off in the same burst --. Measured with a clock on «ocra-disparos
                    // lejanos»: on casting 68 hnd go out and ZERO hnk; on expiring 68 hnk and ZERO hnd. And
                    // in «ocra-tiro de repliegue» the 60 hnk live alone, right in front of the 61 jya.
                    // Every modifier of a spell the same way (SpellModifiers): while other rows still
                    // hold it, the new total goes out as an hnd -- Dépouille's base damage steps down
                    // 60, 40, 20 in its capture -- and the last one takes it away with the hnk.
                    if (caido.HechizoAfectado != 0 && Managers.SpellModifiers.OnTheWire(caido.Sobre) is { } alCable)
                    {
                        if (Managers.SpellModifiers.Holds(quien, caido.HechizoAfectado, caido.Sobre, fight.RoundNumber))
                        {
                            await ATodosAsync(fight, CombatActions.Modifier(quien.Id, alCable.Kind, caido.HechizoAfectado, Managers.SpellModifiers.Total(quien, caido.HechizoAfectado, caido.Sobre, fight.RoundNumber), alCable.Action));
                        }
                        else
                        {
                            await ATodosAsync(fight, CombatActions.RemoveModifier(quien.Id, alCable.Kind, caido.HechizoAfectado, alCable.Action));
                        }
                    }

                    await ATodosAsync(fight, new Game.FightEffectRemovedEvent(quien.Id, caido.Numero));

                    if (caido.EffectId == Jondo.Unity.World.Combat.EffectSupport.Visibility
                        && await VisibleOtraVezAsync(fight, quien, quien))
                        await DispararAsync(stream, fight, quien, Managers.EffectEngine.AlVolverseVisible);

                    if (caido.Apariencia != 0)
                    {
                        await AnnounceAppearanceAsync(fight, quien, quien.Buffs.AparienciaEn(fight.RoundNumber));
                    }

                    // A shield row gone means its points are gone (Buffs.AlIrse took them off the
                    // fighter), and the sheet says so. Not the whole shield by the round: another
                    // caster's row that ends this same round lives on until his own turn.
                    if (caido.EffectId == Managers.EffectEngine.ShieldPanelEffect)
                    {
                        await ATodosAsync(fight, new Game.SequenceStartEvent(Game.SequenceType.Triggered));
                        await FichaATodosAsync(fight, quien.Id,
                            Refresco(quien, Managers.EffectEngine.ShieldCharacteristic, fight.RoundNumber));
                        await ATodosAsync(fight, new Game.SequenceEndEvent(fight.SiguienteAccion(), quien.Id));
                    }

                    // And HERE WAS THE HOLE: the panel row was deleted and the characteristic was not
                    // given back.
                    //
                    // The engine expires the buff fine -- Buffs.Barrer takes it out and ValorDeFicha
                    // already returns the right number -- but that number did not go out on the wire, so
                    // the client kept the last one it received: +250 power and -3 range nailed in, with
                    // the buff panel empty. And it survived fights, because nobody ever corrected it.
                    //
                    // The real server sends the sheet after EVERY jya. Measured in
                    // «ocra-tiros potentes», frames #205 to #222, with this very spell:
                    //     jya 289 -> jxw characteristic 19 (range) back to zero
                    //     jya 290 -> jxw characteristic 25 (power)
                    //     jya 291 -> jxw characteristic 84 (push damage)
                    //     jya 292 -> jxw characteristic 18 (critical %)
                    // The pattern repeats in 787 restored sheets in the Ocra and Combate folders.
                    //
                    // AP and MP do not go this way: those are given back as points, which is what
                    // GivePointsBackAsync does right below.
                    if (caido.Caracteristica != 0 &&
                        caido.Caracteristica != ActionPointsCharacteristic &&
                        caido.Caracteristica != MovementPointsCharacteristic)
                    {
                        await FichaATodosAsync(fight, quien.Id,
                            Refresco(quien, caido.Caracteristica, fight.RoundNumber));
                    }
                }

                await ATodosAsync(fight, new Game.SequenceEndEvent(fight.SiguienteAccion(), fighter.Id));

                Program.LogDebug($"[Fight] {caducados.Count} buff(s) drop: " +
                                 string.Join(", ", caducados.ConvertAll(c => $"{c.Caido.Numero} of {c.Quien.Id}")));

                // A state that fell with its row sets off what waits on it going (EOFF<n>), as
                // when a spell takes it away: Protozorror, Tal Kasha and their kind turn on it.
                var yaSalto = new HashSet<(long, int)>();
                foreach (var (quien, caido) in caducados)
                {
                    if (caido.Estado == 0 || caido.EffectId != Jondo.Unity.World.Combat.EffectSupport.AddState) continue;
                    if (quien.Buffs.TieneEstado(caido.Estado) || !yaSalto.Add((quien.Id, caido.Estado))) continue;
                    await DispararAsync(stream, fight, quien, Managers.EffectEngine.AlQuitarseElEstado(caido.Estado));
                }
                foreach (var deUno in caducados.GroupBy(c => c.Quien))
                    foreach (var vuelve in EstadosQueVuelven(deUno.Key, deUno.Select(c => c.Caido)))
                        await DispararAsync(stream, fight, deUno.Key, vuelve);
            }

            // A halo switched off for a round is on again, a size gone back.
            await SyncHalosAsync(stream, fight);

            // A row of vitality that ran out may have taken more life than was left.
            await PendingDeathsAsync(stream, fight);
            if (await CheckFightOverAsync(stream, fight)) return;

            fighter.StartTurn(fight.RoundNumber);

            // Where this turn starts, for effect 1099; and no "end the turn" left over from
            // somebody else's -- a monster's 1031 used to end the next player's turn at his
            // first cast. A monster that never takes a turn has no turn's start to go back to: the
            // white glyph of «Quemadura celestial» (11662, end of turn) brings the player back to
            // the middle, and the small Llamas stay where they were pushed, turn after turn (Dofus
            // pour les noobs, «Dans la gueule du dragon»).
            fighter.CasillaAlEmpezarTurno = Managers.MonsterStillness.TurnStartOf(fighter);
            if (fighter.CasillaAlEmpezarCombate < 0) fighter.CasillaAlEmpezarCombate = fighter.CellId;
            fight.EndTurnRequested = false;

            // And the wall can stop anybody again: the once-only limit is PER TURN, and in the
            // capture it is seen resetting at every jzc.
            fight.WallHitThisTurn.Clear();

            // Whatever was put on the ground under his feet. It goes before giving him back his
            // points because a glyph that removes AP or MP has to bite into those of the turn that
            // starts, not those of the previous one.
            // Without firing the newborn ones: whoever is starting the turn eats them anyway on
            // the line below, and with the 307 that belongs to them instead of the 306.
            await ReconciliarLosMurosAsync(stream, fight, fireOnBirth: false);
            await QuitarLosGlifosCaducadosAsync(fight, fighter, stream);
            fight.StatesBeforeTheSweep = statesBeforeTheSweep;
            try { await DispararLosGlifosAsync(stream, fight, fighter, alPisar: false); }
            finally { fight.StatesBeforeTheSweep = null; }
            if (await EffectEndedTheFightAsync(stream, fight)) return;

            // AND IF IT KILLED HIM, THE TURN STILL HAS TO MOVE ON. This returned bare, and a
            // bare return from here leaves the fight dead in the water: nobody starts the clock,
            // nobody sends "your turn", and for a monster MonsterTurnAsync never runs either, so
            // there is nothing left that could ever end the turn. Measured in the log --
            // "-2 empieza el turno en el glifo 12 [...] 78 de dano [...] -2 se queda sin vida" and
            // then not one more line for a minute, until the player gave up and quit.
            //
            // Same trap as the beacon two hundred lines below: the way out of a turn is
            // PassTurnAsync, and it has to be taken explicitly.
            if (!fighter.IsAlive)
            {
                Program.LogDebug($"[Fight] {fighter.Id} dies on starting their turn; " +
                                 $"the turn is passed.");
                if (!await CheckFightOverAsync(stream, fight)) await PassTurnAsync(session, fight);
                return;
            }
            // The glyph under him may have killed others in its area, the last of a side among
            // them.
            if (await CheckFightOverAsync(stream, fight)) return;

            await GivePointsBackAsync(stream, fight, fighter);

            // The sheets for expired buffs, and then the ones that give AP/MP back, can leave the
            // client holding an old characteristic 97 -- and the server has given no life back at
            // all. Closing the handover with the authoritative value keeps the bar pinned to
            // CurrentHP.
            await RefrescarLaVidaAsync(stream, fight, fighter, fighter);

            // Belladona's chess ends as her fourth turn begins (GuildRaidEfedra).
            if (await Managers.GuildRaidEfedra.QueenTurnAsync(stream, fight, fighter)) return;
            if (await DebugTurnAsync(stream, fight, fighter)) return;

            if (fight.Reglas is Managers.IvoryTrial ivory)
            {
                ivory.Refresh(fight, InvulnerableState);
                if (fighter.Id == fight.OpenerId && fighter.IsAlive)
                {
                    if (ivory.InCircle(fighter.CellId))
                    {
                        ivory.PoisonUntil = fight.RoundNumber + 2;
                        await IvoryRangeAsync(fight, fighter);
                    }
                    int damage = Math.Clamp(EventSettings.Current.IvoryPoisonBase, 0, 1000);
                    if (damage > 0 && fight.RoundNumber < ivory.PoisonUntil)
                    {
                        await UnGolpeAsync(stream, fight, fighter, 0, new Managers.SpellEffect { EffectId = 100 },
                            0, fighter, damage, 0, false, 0, fromTurnTrigger: true);
                        await RefrescarLaVidaAsync(stream, fight, fighter, fighter);
                        if (!fighter.IsAlive) return;
                    }
                }
            }
            // The Flor Maldita's purple glyph, at its turn in the Princesa's phase II.
            await Managers.GuildRaidPrincesa.OnTurnStartAsync(stream, fight, fighter);

            // Where he starts from and with how many MP: it is what is needed to judge, at the end,
            // the position challenges and the spend-exactly-one-MP one. It goes AFTER giving back
            // the points.
            ChallengeWatcher.TurnStarted(fight, fighter);
            if (fighter.IncarnatedMonster == 8350) await DofousseProgress.Turn(fight, fighter, true);
            await ChallengeWatcher.EnemyTurnStartedAsync(fight, fighter);
            await ChallengeWatcher.AllyTurnStartedAsync(fight, fighter);

            // His copies, if any, go before anything else of his turn: jto 6, the switch back
            // to visible, one 1029 each, jwi -- right behind the jzc in the capture. A monster's
            // (1024, Bunshin) stay: only a hit takes them away.
            if (!fighter.IllusionsOutlastHisTurn) await DesvanecerLasIlusionesAsync(stream, fight, fighter);

            // And now the "start of turn" attitudes: this is where the Ochre Dofus checks whether he
            // has been hit since his previous turn.
            await TurnStartHooksAsync(stream, fight, fighter, statesThatFellNow);
            await DispararAsync(stream, fight, fighter, Managers.EffectEngine.AfterTheTurnBegan);

            // A poison can kill here, at the start of its victim's turn -- a JondoBot Sram's
            // Arsénico does. Nothing looked: the dead player was handed his turn and the fight
            // stood until his clock ran out.
            if (!fighter.IsAlive || !fight.SigueVivo(FightInstance.Azules) || !fight.SigueVivo(FightInstance.Rojos))
            {
                Program.LogDebug($"[Fight] {fighter.Id} starts the turn and somebody falls to what fires " +
                                 $"on starting it.");
                if (await CheckFightOverAsync(stream, fight)) return;
                // A dream's next wave came in instead: whoever is standing plays on.
                if (!fighter.IsAlive)
                {
                    await PassTurnAsync(session, fight);
                    return;
                }
            }

            // The two combos the Tymador hands his bombs each turn are no longer dealt here:
            // they are what his class passive does at turn start -- 20488, "La Astucia del
            // Tymador": 20683 for the state that doubles his walls, then 20577 whose two 792
            // climb the ladder on every bomb of his -- and the passive is an attitude of his
            // like any other since ClassPassives. Dealt here on top, every bomb climbed four.

            // The "you can play now" only goes if whoever plays is one this client controls. In a
            // monster's turn that step does not exist.
            //
            // A summon's turn is its owner's to play: the jyj goes to his socket and to nobody
            // else. Measured on the Osamodas capture, where every jzc of an animal is followed
            // by a jyj and then by the owner's jrw and jwh.
            // A summon with nothing to play -- a beacon -- has no owner to hand the turn to:
            // no jyj, and the turn goes on below.
            var owner = fighter.PlaysOnItsOwn ? null : Dueno(fight, fighter);
            if (!fighter.IsMonster)
            {
                // To his own client alone. Sent to everybody, every other person in a fight of
                // several -- a koliseo, a duel, a group against monsters -- and every spectator
                // got "you can play now" on somebody else's turn, its "pass your turn" button
                // with it. A controlled ally's turn goes to the controller's client.
                var his = fighter.IsPlayedAlly ? owner
                        : fighter.IsBot ? null : SessionRegistry.FindByCharacter(fighter.Id);
                // And the weapon of whoever plays in that client's weapon slot: a hero's own, the
                // master's back on his turn (FightHeroWeapon).
                if (his != null)
                {
                    await ShowWeaponOfAsync(his, fighter);
                    await his.SendAsync(new Game.FightTurnStartPlayingEvent());
                }
            }
            else if (owner != null)
            {
                await owner.SendAsync(new Game.FightTurnStartPlayingEvent());
            }

            Program.LogDebug($"[Fight] Turn of {fighter.Id} ({(fighter.IsMonster ? "monster" : "player")}), " +
                             $"{duration} tenths, position {fight.CurrentTurnIndex}.");

            // And the clock, with the SAME duration the client has just been told.
            if (!WaitingForWithdrawal(fight))
                _ = RunTurnClockAsync(ClockOwner(session, fight, fighter), fight, fighter, duration + carried);

            // The monster plays by itself: there is nobody to press for it. And a summon with nothing
            // to play hands the turn on at once: what its own spell does at turn start has gone
            // out above, and the monsters' wits find no step and no spell -- the beacon's
            // capture, jzc, its cast, jyt, jxh, a quarter of a second. A summon that CAN act is
            // its owner's to play by hand, always; an AI for it would be an option the player
            // switches on, and nothing of that is measured.
            // A fight's own monster whose template does not play (no CanPlay): what fires at its
            // turn start has gone out above, and the turn is handed on. Furyha (4074) stands
            // still while the astral shadow holds out; the delayed rows of her own spell (5778)
            // move her at round 31. Played by the monsters' wits, she walked from round 2 and
            // struck down the spirits and the shadow.
            if (fighter.IsMonster && !fighter.EsInvocado && !fighter.IsPlayedAlly && fighter.MonsterId > 0
                && !Managers.MonsterFlags.AllowsPlay(fighter.MonsterId))
            {
                Program.LogDebug($"[Fight] {fighter.Id} (template {fighter.MonsterId}) does not play: the turn is passed.");
                await PassTurnAsync(session, fight);
                return;
            }

            if (fight.WinOnFall is >= 5919 and <= 5923 && fight.AlliesMustLive
                && fight.TurnOrder.Any(p => p.MonsterId is >= 5919 and <= 5923 && p.IsAlive)
                && fighter.MonsterId is not (>= 5919 and <= 5923))
            {
                await PassTurnAsync(session, fight);
                return;
            }

            // "Turno cancelado" (140): a live row of it and this turn is lost, handed on at once.
            if (fighter.Buffs.Puestos.Any(b => b.EffectId == Managers.EffectEngine.TurnoCancelado
                                               && b.Vivo(fight.RoundNumber) && !b.Pendiente))
            {
                Program.LogDebug($"[Fight] {fighter.Id} loses the turn: turn cancelled.");
                await PassTurnAsync(session, fight);
                return;
            }

            // Policy-driven auto-pass still sends the normal start-of-turn events above.
            if (fighter.IsPlayedAlly && FightParticipants.Policy?.ShouldPassTurn(fighter.Id) == true)
            {
                Program.LogDebug($"[Fight] Auto-passing the turn of controlled ally {fighter.Id}.");
                await PassTurnAsync(session, fight);
                return;
            }

            // Turned to the other side (Domi Reversi, 3107): this turn is played for the side that
            // turned it, so not against it, and then it is its own again. Nothing of how the real
            // server plays it for that side is captured: it plays nothing.
            if (fighter.TurnsOnTheOtherSide > 0)
            {
                fighter.TurnsOnTheOtherSide--;
                Program.LogDebug($"[Fight] {fighter.Id} plays this turn on the other side: it is passed.");
                await PassTurnAsync(session, fight);
                return;
            }

            // A kanojedo's puch is a dummy and plays nothing: its one spell is the client's debug
            // Matanza, "matar a todo el mundo", kept out of reach by its zero AP. A Zurcarák's
            // "+3 PA" to everybody gave one the points, and it killed the player.
            if (fighter.IsMonster && !fighter.EsInvocado && Managers.Kanojedo.IsPuch(fighter.MonsterId))
            {
                Program.LogDebug($"[Fight] {fighter.Id} is a kanojedo puch: it plays nothing.");
                await PassTurnAsync(session, fight);
                return;
            }

            // Opted-in companion characters and their controlled summons use the same validated
            // player actions as their controller. The runner reacquires session then fight locks.
            var aiController = owner ?? (fighter.DrivenBy != 0 ? SessionRegistry.FindByCharacter(fighter.DrivenBy) : null);
            if (aiController != null && CanAutomateCompanion(fight, fighter, aiController, FightParticipants.Policy))
            {
                _ = RefreshCompanionAutomationAsync(aiController);
                return;
            }

            // A monster's summon plays itself, as its summoner does: nobody's client plays it.
            // Handed on at once before, whatever it could do.
            var invocador = fighter.EsInvocado ? fight.Buscar(fighter.Invocador) : null;
            bool deUnMonstruo = invocador is { IsMonster: true } || invocador is { IsBot: true };
            if (fighter.DrivenBy != 0 && !fighter.PlaysOnItsOwn)
            {
                // A team test's JondoBot, or a summon of one: the harness plays it through its
                // session's jwh and jxy, as a player plays his turn. Nothing to do until it does.
            }
            else if (fighter.IsBot || (fighter.IsMonster && (!fighter.EsInvocado || fighter.PlaysOnItsOwn || deUnMonstruo)))
            {
                // A Koliseo JondoBot plays like a monster: nobody's client plays it, and neither
                // its summons.
                await MonsterTurnAsync(session, fight, fighter);
            }
            else if (fighter.EsInvocado && owner != null)
            {
                // Played by its owner, from his client: the clock is running and his jrw, jwh
                // and jxy come in as for himself. Nothing to do here until they do.
            }
            else if (fighter.EsInvocado)
            {
                // And a beacon hands over the turn AT ONCE: its spell has already done its part in the
                // start-of-turn attitudes and it has nothing else to play.
                //
                // This is where the fight hung. This called EndTurnAsync, which is the OLD generation of
                // packets -- jwk, jwu, juu -- and the 3.6.10.10 client does not understand it: the
                // beacon's turn never ended, the player could not pass it either and there was nothing
                // left but to abandon the fight. The right turn pass is PassTurnAsync, the same one the
                // monsters use.
                await PassTurnAsync(session, fight);
            }
        }

        /// <summary>
        /// A monster that a 2027 row of its own side's spell hands to the other side: Dramak's
        /// Pantins (3483), whose «Manipulado por otro» (30668) lays state 2130 and «Toma el control
        /// de la entidad» on them at their threshold, so that a player walks one up to Dramak and
        /// casts its Desenlace (30669), which strips his invulnerability. The AI played it before:
        /// it cast Desenlace on the player and died. It goes to the nearest person of the other side
        /// (<see cref="SeizerOf"/>); while the row lasts he plays it as
        /// an ally of his (<see cref="AssignAllyController"/>), its bar and its turns his, and when the row
        /// ends the monster plays on its own again.
        /// </summary>
        internal static async Task SeizeWhatAFoeTookAsync(FightInstance fight)
        {
            foreach (var monster in TodosLosCombatientes(fight).ToList())
            {
                if (monster == null || !monster.IsMonster) continue;
                var summoner = monster.EsInvocado ? fight.Buscar(monster.Invocador) : null;
                var row = monster.Buffs.Puestos.FirstOrDefault(b => b.EffectId == Jondo.Unity.World.Combat.EffectSupport.TakesControl && !b.Pendiente);
                bool taken = monster.IsAlive && row != null && summoner is not { IsMonster: false };
                if (!taken)
                {
                    if (!monster.SeizedByAFoe) continue;
                    monster.SeizedByAFoe = false;
                    monster.DrivenBy = 0;
                    monster.IsPlayedAlly = false;
                    Program.LogDebug($"[Fight] {monster.Id} plays on its own again.");
                    continue;
                }
                if (monster.SeizedByAFoe || monster.IsPlayedAlly) continue;

                long foe = SeizerOf(fight, monster);
                var session = foe != 0 ? SessionRegistry.FindByCharacter(foe) : null;
                if (session == null) continue;
                AssignAllyController(monster, foe);
                monster.SeizedByAFoe = true;
                await ChallengeWatcher.AreaControlTakenAsync(fight, monster);
                // Not the spell that laid the row: it is what its threshold casts, not a move of his.
                monster.HechizosDeInvocado = monster.HechizosDeInvocado.Where(h => h.Spell != row!.HechizoOrigen).ToList();
                await session.SendAsync(SpellCooldowns(monster.Id, monster));
                await session.SendAsync(PlayedAllyContext(monster, foe));
                Program.LogDebug($"[Fight] {monster.Id} is played by a foe now: its bar goes to him.");
            }
        }

        /// <summary>
        /// Who plays a monster its side handed over (<see cref="SeizeWhatAFoeTookAsync"/>): the
        /// person of the other side standing nearest to it, «le personnage le plus proche du Pantin
        /// prend son contrôle» (Dofus pour les noobs, «Théâtre de Dramak»); zero when none is left.
        /// </summary>
        internal static long SeizerOf(FightInstance fight, Fighter monster)
            => TodosLosCombatientes(fight)
                .Where(f => f is { IsMonster: false, IsBot: false, EsInvocado: false, IsPlayedAlly: false }
                            && f.IsAlive && f.TeamId != monster.TeamId)
                .OrderBy(f => Jondo.Unity.World.Maps.MapGeometry.Distance(f.CellId, monster.CellId))
                .FirstOrDefault()?.Id ?? 0;

        /// <summary>
        /// Hands a summon that has become its owner's in the fight -- a turret reaching Evolución
        /// III (Fighter.ControlledFromState), a «maîtrisable» one Dominio de Invocaciones hands
        /// over -- to his client, once: its cooldowns and its bar
        /// (jxc, jyy), as a summon of his is handed over when it comes out. Before a turn starts
        /// and not with its jyj: sent between its jzc and its jyj, the client cast with it but
        /// never let its turn be passed, and the clock ran out. One that goes back to its own
        /// (back to Evolución II) is handed over again when it next becomes his.
        /// </summary>
        internal static async Task HandOverWhatBecameHisAsync(FightInstance fight)
        {
            await SeizeWhatAFoeTookAsync(fight);

            foreach (var summon in TodosLosCombatientes(fight))
            {
                // And a «maîtrisable» summon, which Dominio de Invocaciones hands over after it is
                // born, and back again each time it is switched on (Fighter.Dominable): handed
                // nothing at birth, its owner could not play its turn.
                if (summon == null || summon.ControlledFromState == 0 && !summon.Dominable) continue;
                bool his = summon.IsAlive && !summon.PlaysOnItsOwn;
                if (!his) { summon.HandedToOwner = false; continue; }
                if (summon.HandedToOwner) continue;
                summon.HandedToOwner = true;

                var summoner = fight.Buscar(summon.Invocador);
                long jugador = summoner != null ? PlayerOf(summoner) : summon.Invocador;
                var owner = SessionRegistry.FindByCharacter(jugador);
                if (owner == null) continue;
                await owner.SendAsync(SpellCooldowns(summon.Id, summon));
                await owner.SendAsync(SummonContext(summon, jugador));
                Program.LogDebug($"[Fight] {summon.Id} is {summon.Invocador}'s to play now: its bar goes to him.");
            }
        }

        /// <summary>
        /// Announces delayed heals activated by the effect engine and removes their temporary buff
        /// entry from the client. The engine has already capped and applied HP before this method
        /// writes any packet.
        /// </summary>
        private static async Task ApplyDelayedHealingAsync(NetworkStream stream, FightInstance fight)
        {
            var due = Managers.EffectEngine.ActivateDelayedHealing(fight, fight.RoundNumber);
            if (due.Count == 0) return;

            long sequenceOwner = fight.CurrentFighter?.Id ?? 0;
            await ATodosAsync(fight, new Game.SequenceStartEvent(Game.SequenceType.Triggered));

            foreach (var result in due)
            {
                var caster = fight.Buscar(result.CasterId);
                long sourceId = caster?.Id ?? result.CasterId;

                if (result.Healed > 0)
                {
                    await ATodosAsync(fight, CombatActions.Heal(sourceId, result.Healed, result.Target.Id));
                    AnotarLaCura(fight, caster, result.Target, result.Healed);
                    if (caster != null)
                    {
                        await ChallengeWatcher.HealedAsync(fight, caster, result.Target);
                    }
                    await RefrescarLaVidaAsync(stream, fight, result.Target, caster);
                }

                await ATodosAsync(fight, new Game.FightEffectRemovedEvent(result.Target.Id, result.Buff.Numero));
                Program.LogDebug($"[Fight] Delayed heal from {sourceId} to {result.Target.Id}: " +
                                 $"{result.Healed} HP at round {fight.RoundNumber}.");
            }

            await ATodosAsync(fight, new Game.SequenceEndEvent(fight.SiguienteAccion(), sequenceOwner));
        }

        /// <summary>
        /// The waiting rows whose round has come, at their caster's turn start in that round: the
        /// kill of a beacon goes out as a death, the script marker as its jwe, a +1 MP as a live
        /// row that names the waiting one, and then every waiting row falls with its jya. The
        /// order and the frames are those of the Baliza de Supervivencia and Paso de Cacería
        /// captures.
        /// </summary>
        /// <remarks>
        /// A delay is counted in its caster's turns, as a duration is (<see cref="LeTocaCaer"/>):
        /// the row goes off at his turn start, at his owner's for a summon that never plays, and
        /// at anybody's once he is gone. Gone off at whichever turn opened the round, the Xelor's
        /// delayed rows came early for whoever plays before him: Borroso's "+2 PA" landed while
        /// its "-2 PA" was still on (none lost, then two given), El Tiempo Vuela and Premonición
        /// moved their fighters before the Xelor's turn.
        /// </remarks>
        internal static async Task ApplyDuePendingAsync(NetworkStream stream, FightInstance fight)
        {
            var starting = fight.CurrentFighter;
            Func<Jondo.Unity.World.Fights.Buff, bool> atThisTurn = starting == null ? null
                : waiting => ItsCastersTurnHasCome(fight, starting, waiting.Quien);

            // Taken one at a time: what one does -- a 406 from a waiting sub-cast -- can still
            // cancel the ones behind it (see EffectEngine.ActivateNextDuePending).
            var first = Managers.EffectEngine.ActivateNextDuePending(fight, fight.RoundNumber, atThisTurn);
            if (first == null) return;
            var due = new List<Managers.PendingActivation>();

            long sequenceOwner = fight.CurrentFighter?.Id ?? 0;
            await ATodosAsync(fight, new Game.SequenceStartEvent(Game.SequenceType.Triggered));

            for (var result = first; result != null;
                 result = Managers.EffectEngine.ActivateNextDuePending(fight, fight.RoundNumber, atThisTurn))
            {
                due.Add(result);
                var caster = fight.Buscar(result.CasterId) ?? result.Target;
                var waiting = result.Waiting;

                if (result.PointsDodged > 0 || result.Live?.Cuanto < 0)
                    await ChallengeWatcher.RemovalAsync(fight, caster, result.Target, waiting.Caracteristica,
                        result.Live?.Cuanto ?? 0, result.PointsDodged);

                // A waiting removal is rolled when its round comes: what was dodged goes out first,
                // as at the cast, and one dodged whole is nothing more than that.
                if (result.PointsDodged > 0)
                {
                    await ATodosAsync(fight, CombatActions.PointsDodged(caster.Id, waiting.Caracteristica == ActionPointsCharacteristic ? ActionPointsCharacteristic : MovementPointsCharacteristic, result.Target.Id, result.PointsDodged));
                    Program.LogDebug($"[POINTS] {result.Target.Id} dodges {result.PointsDodged} point(s) of the waiting " +
                                     $"effect {waiting.EffectId} of spell {waiting.HechizoOrigen}.");
                }

                if (result.Replays)
                {
                    var applied = Managers.EffectEngine.ResolvePending(fight, caster, result, fight.RoundNumber);
                    if (applied != null)
                        await AplicarEfectosAsync(stream, fight, caster, waiting.HechizoOrigen, waiting.NivelOrigen,
                            result.Target, Managers.EffectEngine.Esperando, result.Target.CellId,
                            preparedEffects: new List<Managers.Outcome> { applied });
                }
                else if (result.Kills)
                {
                    if (!result.Target.IsAlive) continue;
                    Program.LogDebug($"[Fight] The delay is up: {caster.Id} strikes down {result.Target.Id} " +
                                     $"with spell {waiting.HechizoOrigen} in round {fight.RoundNumber}.");
                    await UnGolpeAsync(stream, fight, caster, waiting.HechizoOrigen,
                                       new Managers.SpellEffect { EffectId = waiting.EffectId, EffectUid = waiting.EffectUid },
                                       0, result.Target, 0, 0, false, 0, fulmina: true);
                }
                else if (result.Quitados != null)
                {
                    foreach (var quitado in result.Quitados)
                    {
                        await ATodosAsync(fight, new Game.FightEffectRemovedEvent(result.Target.Id, quitado.Numero));
                    }
                }
                else if (result.Summons)
                {
                    // The summon's own row, without its wait, cast again where it was cast.
                    var rows = Managers.SpellEffects.De(waiting.HechizoOrigen, waiting.NivelOrigen);
                    var row = rows.FirstOrDefault(e => e.EffectUid == waiting.EffectUid && waiting.EffectUid != 0)
                              ?? rows.FirstOrDefault(e => e.EffectId == waiting.EffectId && e.DiceNum == waiting.Dado);
                    if (row == null || !caster.IsAlive) continue;
                    row = row.Copia();
                    row.Delay = 0;
                    int where = waiting.PendingCastCell ?? caster.CellId;
                    Program.LogDebug($"[Fight] The delay is up: {caster.Id} summons {waiting.Dado} on {where}, from spell " +
                                     $"{waiting.HechizoOrigen}, in round {fight.RoundNumber}.");
                    await AplicarEfectosAsync(stream, fight, caster, waiting.HechizoOrigen, waiting.NivelOrigen, null,
                                              Managers.EffectEngine.AlLanzar, celdaApuntada: where,
                                              tirada: new List<Managers.SpellEffect> { row });
                }
                else if (result.Casts)
                {
                    if (!result.Target.IsAlive) continue;
                    Program.LogDebug($"[Fight] The delay is up: {caster.Id} casts {waiting.Dado} " +
                                     $"(grade {Math.Max(1, waiting.Cara)}) on {result.Target.Id}, from spell " +
                                     $"{waiting.HechizoOrigen}, in round {fight.RoundNumber}.");
                    // A child aimed at the parent's cell goes off on that cell, whoever stands there
                    // now (EffectEngine.Pendiente's castCell): Premonición takes the Xelor to the
                    // glyph, Reloj de Bolsillo lays its glyph where it was cast. Off the bearer's
                    // cell, the Xelor went to his own cell, and the glyph followed the enemy.
                    var aimedAt = waiting.PendingCastCell is int fixedCell ? VictimAt(fight, caster, fixedCell) : result.Target;
                    int aimedCell = waiting.PendingCastCell ?? result.Target.CellId;
                    if (waiting.PendingCastCell.HasValue && Managers.ForgelanceCombat.IsActor(fight, caster))
                    {
                        int grade = Math.Max(1, waiting.Cara);
                        await AnnounceForgelanceChildAsync(fight, caster, waiting.Dado, grade, aimedCell, aimedAt);
                        await AplicarEfectosAsync(stream, fight, caster, waiting.Dado, grade, aimedAt,
                            Managers.EffectEngine.AlLanzar, aimedCell, waiting.Critico, orderedForgelance: true);
                    }
                    else if (Managers.PlayerSpells.Contains(waiting.Dado))
                    {
                        // Its blows in their order with the rest, as a hook's: handed whole to the
                        // engine they were taken for the root's blows, dealt already, and dropped --
                        // Reloj de Arena's 99 in a circle of 2, two rounds on, hit nobody.
                        int cara = Math.Max(1, waiting.Cara);
                        var filas = Managers.EffectEngine.EfectosDeLaTirada(waiting.Dado, cara, waiting.Critico);
                        if (filas.Any(f => Managers.EffectEngine.EsDeDano(f.EffectId)))
                        {
                            await LanzarPorOrdenAsync(stream, fight, caster, waiting.Dado, cara, aimedAt,
                                                      aimedCell, Managers.EffectEngine.AlLanzar, filas,
                                                      waiting.Critico);
                        }
                        else
                        {
                            await AplicarEfectosAsync(stream, fight, caster, waiting.Dado, cara,
                                                      aimedAt, Managers.EffectEngine.AlLanzar, aimedCell, waiting.Critico);
                        }
                    }
                    else
                    {
                        // A wait of a monster's behaviour spell is its behaviour still: what it arms is
                        // for good -- the Princesa's Aura, cast a round late, every turn start after.
                        bool deSuConducta = waiting.DeConducta
                                            || (caster.Conducta.Spell != 0 && caster.Conducta.Spell == waiting.HechizoOrigen);
                        // On the parent's cell too: Menace Creciente (19791) lays the arm's rune and,
                        // a turn later, 19792 sets off the runes round that cell; cast on the caster's
                        // own cell it found none, and the arm came out only when someone stepped on it.
                        await LanzarPorOrdenAsync(stream, fight, caster, waiting.Dado, Math.Max(1, waiting.Cara),
                                                  aimedAt, aimedCell, Managers.EffectEngine.AlLanzar,
                                                  Managers.EffectEngine.EfectosSorteados(waiting.Dado, Math.Max(1, waiting.Cara), waiting.Critico),
                                                  waiting.Critico, conducta: deSuConducta);
                    }
                }
                else if (result.Marks)
                {
                    await ATodosAsync(fight, CombatActions.Script(caster.Id, FightProtocol.ScriptMarker, waiting.NivelOrigen, result.Target.CellId, waiting.HechizoOrigen, waiting.Valor, false));
                }
                else if (result.Hits)
                {
                    await DelayedBlowAsync(stream, fight, result);
                }
                else if (result.Live != null)
                {
                    await ChallengeWatcher.MidSpecialEffectAppliedAsync(fight, result.Target, waiting.HechizoOrigen);
                    if (result.Live.EffectId == World.Combat.EffectSupport.AddState)
                    {
                        await ChallengeWatcher.MidSpecialStateAddedAsync(fight, result.Target, result.Live.Estado);
                        await ChallengeWatcher.LateSpecialStateAddedAsync(fight, result.Target, result.Live.Estado);
                    }

                    // A landed removal goes out as the loss it turned out to be, as at the cast.
                    int effect = result.WireEffect != 0 ? result.WireEffect : waiting.EffectId;
                    int dice = result.WireEffect != 0 ? -result.Live.Cuanto : waiting.Dado;
                    int side = result.WireEffect != 0 ? 0 : waiting.Cara;
                    if (effect == result.Live.EffectId)
                        result.Live.AnnouncedParameters = (dice, side, waiting.Valor);
                    var (categoria, boost) = DatabaseManager.EffectFamily(effect);
                    int familia = Network.FightProtocol.FamiliaDelEmbrujo(effect, categoria, boost);
                    await ATodosAsync(fight, CombatActions.Buff(
                        result.Target.Id, caster.Id, result.Live.Numero, effect, waiting.EffectUid, waiting.Valor, dice,
                        side, waiting.HechizoOrigen, Managers.EffectEngine.Esperando, result.Live.CaducaEnRonda, waiting.Dispellable, familia, waiting.NivelOrigen, critical: waiting.Critico));
                    Program.LogDebug($"[Fight] The delay of buff {waiting.Numero} on {result.Target.Id} is up: " +
                                     $"effect {waiting.EffectId}" +
                                     (waiting.Caracteristica != 0 ? $", characteristic {waiting.Caracteristica} {waiting.Cuanto:+#;-#;0}" : "") +
                                     $" as {result.Live.Numero}, until round {result.Live.CaducaEnRonda}.");
                }
            }

            await ATodosAsync(fight, new Game.SequenceEndEvent(fight.SiguienteAccion(), sequenceOwner));

            // And the waiting rows fall, in their own sequence, whether what they waited for
            // happened or not: the beacon's 141 falls after her death in the capture.
            await ATodosAsync(fight, new Game.SequenceStartEvent(Game.SequenceType.TurnStart));
            foreach (var result in due)
            {
                await ATodosAsync(fight, new Game.FightEffectRemovedEvent(result.Target.Id, result.Waiting.Numero));
            }
            await ATodosAsync(fight, new Game.SequenceEndEvent(fight.SiguienteAccion(), sequenceOwner));
        }

        /// <summary>
        /// Dominio de Invocaciones switched on (state 2131) hands every «maîtrisable» summon its owner
        /// brings out to him: its 18647 marks it (2132) and gives it the control row (2027, 2130).
        /// </summary>
        /// <remarks>
        /// The spell's own row does it «under CI», when he summons, but with «*e2131» on it, his
        /// state the spell itself puts: read when he summons, with the spell on, it never held,
        /// and every summon after the first cast played on its own. In the game «afecta también a
        /// las siguientes invocaciones». The rows' own guards (e2132, e2130) keep it from doing
        /// anything twice.
        /// </remarks>
        private static async Task DominioAlInvocarAsync(NetworkStream stream, FightInstance fight, Fighter dueno, Fighter nuevo)
        {
            if (!nuevo.Dominable || !dueno.Buffs.TieneEstado(DominioActivo)) return;
            await AplicarEfectosAsync(stream, fight, dueno, DominioEnLasInvocaciones, 1, dueno,
                                      Managers.EffectEngine.AlLanzar, dueno.CellId, armar: false);
        }

        /// <summary>Dominio de Invocaciones switched on, and the sub-cast that hands the summons over.</summary>
        private const int DominioActivo = 2131, DominioEnLasInvocaciones = 18647;

        /// <summary>
        /// A blow its delay held back, dealt when its round comes: the row it was cast with,
        /// rolled now, from its caster as he stands now. Espada del Juicio's second blow, 48 to 52
        /// of water, which its capture deals right after the 3793 marker at the first turn of the
        /// round two after the cast. A caster no longer in the fight deals nothing.
        /// </summary>
        private static async Task DelayedBlowAsync(NetworkStream stream, FightInstance fight,
                                                   Managers.PendingActivation result)
        {
            var waiting = result.Waiting;
            var caster = fight.Buscar(result.CasterId);
            if (caster == null || !result.Target.IsAlive) return;

            int grade = Math.Max(1, waiting.NivelOrigen);
            var row = Managers.EffectEngine.EfectosDeLaTirada(waiting.HechizoOrigen, grade, waiting.Critico)
                          .FirstOrDefault(f => waiting.EffectUid != 0 && f.EffectUid == waiting.EffectUid)
                      ?? new Managers.SpellEffect
                      {
                          EffectId = waiting.EffectId, EffectUid = waiting.EffectUid,
                          DiceNum = waiting.Dado, DiceSide = waiting.Cara, Value = waiting.Valor,
                      };
            int element = Managers.EffectEngine.ElementOfTheBlow(row, caster, fight.RoundNumber);
            int rolled = TirarElDado(row);

            Program.LogDebug($"[Fight] The delay is up: {caster.Id} hits {result.Target.Id} with effect " +
                             $"{row.EffectId} of spell {waiting.HechizoOrigen} ({rolled} on the dice) " +
                             $"in round {fight.RoundNumber}.");
            await UnGolpeAsync(stream, fight, caster, waiting.HechizoOrigen, row, element, result.Target,
                               rolled, 0, waiting.Critico, fromTurnTrigger: true);
            await RefrescarLaVidaAsync(stream, fight, result.Target, caster);
        }

        /// <summary>
        /// The hooks of a turn start (TB): the fighter's attitudes, those that watch him, the hooks
        /// on him and his summons that never play. Their state conditions (E, e) on him read the
        /// states that fell at this very start (<paramref name="statesThatFellNow"/>, taken around
        /// <see cref="TurnStartSweep"/>) as still held.
        /// </summary>
        /// <remarks>
        /// Tiama's behaviour (client 3.8, spell 32768) walks a cycle of one-turn states, Flujo,
        /// Marea Menguante, Reflejo and Remolino (7312-7315): its hook at every turn start casts
        /// grade 4, whose «C,E7312» to «C,E7315» branches pull, push, send back or swap, and each
        /// branch puts the next state for one turn. A state put at one start falls at the next
        /// one, in the sweep that runs before these hooks, so no branch ever matched again and the
        /// cycle stopped after its first pull. The glyphs of a turn start already read them so
        /// (StatesBeforeTheSweep, Karnhell's climb); the hooks of the same start do now too.
        /// </remarks>
        internal static async Task TurnStartHooksAsync(NetworkStream stream, FightInstance fight, Fighter fighter,
                                                       (long Id, HashSet<int> States)? statesThatFellNow)
        {
            var before = fight.StatesBeforeTheSweep;
            fight.StatesBeforeTheSweep = statesThatFellNow;
            try
            {
                await ActitudesAsync(stream, fight, fighter, Managers.EffectEngine.AlEmpezarElTurno);
                await ActitudesQueLoVigilanAsync(stream, fight, fighter, Managers.EffectEngine.AlEmpezarElTurno);
                await EngancheAsync(stream, fight, fighter, Managers.EffectEngine.AlEmpezarElTurno);
                fighter.LeHanPegado = false;
                await NonPlayingSummonsAnswerAsync(stream, fight, fighter, Managers.EffectEngine.AlEmpezarElTurno);
            }
            finally { fight.StatesBeforeTheSweep = before; }
        }

        /// <summary>
        /// What falls as <paramref name="quienEmpieza"/>'s turn starts, on everybody: the rows whose
        /// round has come and whose caster this is (<see cref="LeTocaCaer"/>). Returned for their
        /// jya, which the turn start sends. The hooks that last as their rows' own duration
        /// (<see cref="Jondo.Unity.World.Fights.Buffs.ActiveSpell.FallsAtItsCastersTurn"/>) fall
        /// here too, by the same rule; unlike a buff, nothing is sent for them.
        /// </summary>
        /// <remarks>
        /// A hook armed outside its caster's turn is not held through his next one as
        /// <see cref="AguantaSuTurno"/> holds a row: it falls at his turn start in its round.
        /// </remarks>
        internal static List<(Fighter Quien, Jondo.Unity.World.Fights.Buff Caido)> TurnStartSweep(FightInstance fight,
                                                                                                   Fighter quienEmpieza)
        {
            var caducados = new List<(Fighter Quien, Jondo.Unity.World.Fights.Buff Caido)>();
            if (quienEmpieza == null) return caducados;
            foreach (var quien in TodosLosCombatientes(fight))
            {
                AguantaSuTurno(fight, quienEmpieza, quien);
                foreach (var caido in quien.Buffs.Barrer(fight.RoundNumber, embrujo => LeTocaCaer(fight, quienEmpieza, embrujo)))
                {
                    caducados.Add((quien, caido));
                }
                // Held through its caster's turn (ActiveSpell.HeldThroughItsCastersTurn): that turn
                // is over at the next start, and at his own it is held once more.
                quien.Buffs.ActiveSpells.RemoveAll(enganche => enganche.FallsAtTheNextStart
                                                              && enganche.Lanzador != quienEmpieza.Id);
                foreach (var enganche in quien.Buffs.ActiveSpells)
                {
                    if (!enganche.HeldThroughItsCastersTurn || enganche.CaducaEnRonda != fight.RoundNumber
                        || enganche.Lanzador != quienEmpieza.Id) continue;
                    enganche.HeldThroughItsCastersTurn = false;
                    enganche.FallsAtTheNextStart = true;
                }
                quien.Buffs.ActiveSpells.RemoveAll(enganche => enganche.FallsAtItsCastersTurn
                                                              && !enganche.FallsAtTheNextStart
                                                              && enganche.CaducaEnRonda >= 0
                                                              && enganche.CaducaEnRonda <= fight.RoundNumber
                                                              && ItsCastersTurnHasCome(fight, quienEmpieza, enganche.Lanzador));
            }
            return caducados;
        }

        /// <summary>
        /// A row its caster put after his last turn ended -- a reaction to a blow in somebody
        /// else's turn -- lives through his next one and falls once it is over, at the next turn
        /// start of anybody else (<see cref="LeTocaCaer"/>). Falling at the next, it never lived one
        /// of his turns: the Kralamoure's Kraken gave him the state of the element he was hit with
        /// «for one turn», and it was swept at his turn start, before he could summon the tentacle
        /// it allows (Dofus pour les noobs: «au prochain tour il invoquera un tentacule de
        /// l'élément dans lequel vous l'avez tapé»). Nor does it wait for his turn after: in the
        /// Troll fair's knife throwing, the rows the player puts on the targets in another's turn
        /// fall at the turn start that follows his own, all nine of them, and kept a round more a
        /// trap's lost movement points would have followed its victim into his next turn.
        /// </summary>
        internal static void AguantaSuTurno(FightInstance fight, Fighter quienEmpieza, Fighter portador)
        {
            foreach (var embrujo in portador.Buffs.Puestos)
            {
                if (WhoseTurnCountsIt(fight, embrujo.Quien) != quienEmpieza.Id || embrujo.Pendiente) continue;
                bool sinceHisLastTurn = embrujo.Numero > quienEmpieza.UltimoEmbrujoDeSuTurno;
                // Put as the fight began, before anybody's turn, the row counts its rounds whole and
                // lives its caster's turn of the last one, whatever his place in the order. Klim's
                // Galuchat gives the players Peau lisse «pour 2 tours» at the start, and «au tour 3,
                // il sera effectif uniquement à partir du monstre qui joue son tour après le Klime»
                // (Dofus pour les noobs, «Salons privés de Klime»). Counted as put in the first
                // round before his turn, it fell after his second turn: the monsters after him made
                // the players Pacifist in round 2.
                bool putAtTheStart = embrujo.Numero <= fight.LastBuffOfTheStart;

                // Put in this round before his turn -- a glyph of his at the start of a turn
                // ahead of his -- the row lives his turn of this round as its first. Counted from
                // the next round it lived one of his turns more, and the Gorgouille's glyph,
                // «up to 4 AP» to whoever starts his turn on it, took 4 more: the row of the turn
                // before was still on, its caster playing after the player (Dofus pour les
                // noobs, «Antre du Dragon Cochon»). Not a row put at this turn's own start: a
                // delayed one coming on as his turn opens the round -- Precipitación's «-3 PA» to
                // the ally, in the ally's next turn -- is his, of this turn.
                // Not a row a summon put in its summoner's turn, the one its own follows: Agony's
                // Malakite Crystals switch their invulnerability off «for one turn» (12126's 952)
                // as her Radiation IV reaches them at her turn start, and counted from their own
                // turn right after hers it was back before any player could hit them -- the guide
                // has them vulnerable for the turn, the only way to wake her (Dofus pour les noobs).
                bool putInHisSummonersTurn = quienEmpieza.EsInvocado
                    && fight.Buscar(quienEmpieza.Invocador) is { } invocador
                    && invocador.PrimerEmbrujoDeSuTurno >= fight.LastBuffBeforeThisRound
                    && embrujo.Numero > invocador.PrimerEmbrujoDeSuTurno
                    && embrujo.Numero <= invocador.UltimoEmbrujoDeSuTurno;
                if (sinceHisLastTurn && !putAtTheStart && !embrujo.CountsHisTurnThisRound && !putInHisSummonersTurn
                    && embrujo.Numero > fight.LastBuffBeforeThisRound
                    && embrujo.Numero <= fight.LastBuffBeforeThisTurn
                    && embrujo.EmpiezaEnRonda == fight.RoundNumber
                    && embrujo.CaducaEnRonda > fight.RoundNumber)
                {
                    embrujo.CaducaEnRonda--;
                    embrujo.CountsHisTurnThisRound = true;
                }

                if (embrujo.CaducaEnRonda == fight.RoundNumber
                    && (embrujo.CountsHisTurnThisRound || putAtTheStart
                        || (quienEmpieza.UltimoEmbrujoDeSuTurno >= 0 && sinceHisLastTurn)))
                    embrujo.CaeAlAcabarSuTurno = true;
            }
        }

        /// <summary>
        /// Whether an expired row falls at THIS turn start: at its caster's, at its owner's when
        /// the caster is a summon that never plays, and at anybody's when the caster is gone
        /// or nobody in particular. See the sweep in ConfirmAsync for the measurement.
        /// </summary>
        internal static bool LeTocaCaer(FightInstance fight, Fighter quienEmpieza, Jondo.Unity.World.Fights.Buff embrujo)
        {
            // The Syncro casts its own one-turn growth lock, but takes its turn
            // after the Xelor. Release an expired lock when the owner plays again.
            // Keep the separate per-spell Telefrag states on their usual clocks.
            if (embrujo.Estado == 306 && embrujo.HechizoOrigen == 13270 &&
                fight.Buscar(embrujo.Quien) is { MonsterId: 3958, EsInvocado: true } syncro &&
                syncro.Invocador == quienEmpieza.Id) return true;
            // Kept through its caster's turn (AguantaSuTurno): it falls at whoever's start comes next.
            if (embrujo.CaeAlAcabarSuTurno) return WhoseTurnCountsIt(fight, embrujo.Quien) != quienEmpieza.Id;
            return ItsCastersTurnHasCome(fight, quienEmpieza, embrujo.Quien);
        }

        /// <summary>
        /// Whose turn a row's duration counts in: its caster's, or his owner's when he is a summon
        /// that never plays. A Dathura Bud hatches as a player starts his turn next to it and makes
        /// Dathura invulnerable «for one turn» (12006's 950, duration 1); counted from her turn
        /// start in the next round, the player's next turn still found her invulnerable, while the
        /// guide has her vulnerable again once her own turn is over (Dofus pour les noobs).
        /// </summary>
        private static long WhoseTurnCountsIt(FightInstance fight, long casterId)
            => fight.Buscar(casterId) is { EsInvocado: true, JuegaTurno: false, IsAlive: true } summon
                ? summon.Invocador
                : casterId;

        /// <summary>
        /// Whether <paramref name="quienEmpieza"/>'s turn start is the one at which what
        /// <paramref name="casterId"/> put falls: his own, his owner's when he is a summon that
        /// never plays, anybody's when he is gone or nobody in particular.
        /// </summary>
        private static bool ItsCastersTurnHasCome(FightInstance fight, Fighter quienEmpieza, long casterId)
        {
            if (casterId == 0 || casterId == quienEmpieza.Id) return true;
            var quienLoPuso = fight.Buscar(casterId);
            if (quienLoPuso == null || !quienLoPuso.IsAlive) return true;
            if (quienLoPuso.EsInvocado && !quienLoPuso.JuegaTurno) return quienLoPuso.Invocador == quienEmpieza.Id;
            return false;
        }

        /// <summary>
        /// The points given back at the start of the turn.
        ///
        /// Without this, whoever spent his points stayed at zero forever: the server did give them back
        /// internally (Fighter.StartTurn) but told nobody, and the client kept drawing the last thing
        /// it got.
        ///
        /// It is wrapped as in the capture: a jto of 7 with the two sheets inside, first the movement
        /// points and then the action points, each in its jto/jwi of 3.
        ///
        /// What is NOT copied from the capture is the content. There both sheets go with an empty slot,
        /// because that server sends in that block the turn's MODIFIER and emptying it amounts to
        /// "nothing is missing any more". This emulator encodes something else: it puts in the ABSOLUTE
        /// value (see BuildFighterSheet, which with zero writes an empty f2 and with a number puts it in
        /// f5). Copying the empty slot as it was, the client understood zero and the turn started with
        /// 0 AP and 0 MP. So here go the maximums, which is what this encoding means.
        /// </summary>
        private static async Task GivePointsBackAsync(NetworkStream stream, FightInstance fight, Fighter fighter)
        {
            await ATodosAsync(fight, new Game.SequenceStartEvent(Game.SequenceType.TurnEnd));

            foreach (var (characteristic, value) in new[]
                     {
                         (MovementPointsCharacteristic, (long)fighter.CurrentMP),
                         (ActionPointsCharacteristic, (long)fighter.CurrentAP),
                     })
            {
                await ATodosAsync(fight, new Game.SequenceStartEvent(Game.SequenceType.Triggered));
                await FichaATodosAsync(fight, fighter.Id, (characteristic, value, 0L, 0L));
                await ATodosAsync(fight, new Game.SequenceEndEvent(fight.SiguienteAccion(), fighter.Id));
            }

            await ATodosAsync(fight, new Game.SequenceEndEvent(fight.SiguienteAccion(), fighter.Id));
        }

        /// <summary>
        /// Walking in a fight (jrw).
        ///
        ///   server  jto   opens the walk sequence
        ///           jsj   the whole path, the way its last step faces, and who moves
        ///           jxw   the MP left, inside its own jto 3 / jwi 3
        ///           jwe   f14 129, the steps spent, negative
        ///           jwi   closes it, and the client acknowledges with a jti
        ///
        /// with a jwe 104 and its losses in front of any stretch that leaves an enemy's contact:
        /// see <see cref="WalkPathAsync"/>. The client sends only the corners of the path; the
        /// jsj gives back every cell, which is what the client animates.
        /// </summary>
        internal static async Task WalkAsync(GameSession controller, FightInstance fight,
            Jondo.Unity.Protocol.Game.MapMovementRequest request)
        {
            if (fight.State != Jondo.Unity.World.Fights.FightState.Ongoing) return;

            var walker = fight.CurrentFighter;
            if (walker == null || !walker.ControlledBy(controller.CharacterId)) return;
            using var context = SessionContext.Push(controller); // Movement can trigger legacy spell effects.
            var stream = controller.Stream;

            // A chess piece does not walk: it moves by its spell (GuildRaidEfedra).
            if (!Managers.GuildRaidEfedra.MayWalk(fight, walker)) return;

            var corners = request.KeyCells.Select(key => key & 0xFFF).ToList();
            if (corners.Count < 2) return;
            int facing = request.KeyCells[^1] >> 12;

            int destination = corners[^1];

            // In a fight it sends the ARENA's list of cells, not the walking one: the outer ring of
            // a fight map is not walkable even if it is on the normal map.
            // And a prison's border is crossed neither way (Managers.FightPrisons).
            var pisables = Managers.FightPrisons.GroundFrom(fight, MapManager.GetFightWalkable(fight), walker.CellId);
            if (pisables != null && !pisables.Contains(destination)) return;
            if (pisables == null && !MapManager.IsCellWalkable(fight.MapId, destination)) return;

            // Who is in the way, so as not to walk through them or end up on top of them.
            var ocupadas = new HashSet<int>();
            foreach (var otro in fight.Azul) if (otro.IsAlive && otro != walker) { ocupadas.Add(otro.CellId); ocupadas.UnionWith(otro.ExtraCells); }
            foreach (var otro in fight.Rojo) if (otro.IsAlive && otro != walker) { ocupadas.Add(otro.CellId); ocupadas.UnionWith(otro.ExtraCells); }
            // And the cells taken off the board (4076): no path crosses them.
            ocupadas.UnionWith(fight.DisabledCells);
            if (ocupadas.Contains(destination)) return;

            // The WHOLE path, cell by cell.
            //
            // This is where the infinite movement points were. The client does not send the path:
            // it sends only the VERTICES, one for each change of direction. Walking ten cells in a
            // straight line is two vertices, and here «vertices minus one» was charged, that is ONE
            // point for ten cells. Crossing the map cost whatever turning cost.
            var camino = Jondo.Unity.World.Maps.MapGeometry.ExpandPath(corners, pisables, ocupadas);
            if (camino.Count < 2) return;

            int steps = camino.Count - 1;
            if (steps > walker.CurrentMP) return;

            // The walk itself, tackles paid on the way: see FightTackle.cs. What comes back is
            // what was really walked, shorter than asked when a tackle leaves too few MP.
            var walked = await WalkPathAsync(fight, walker, camino, facing, stream);
            steps = walked.Count - 1;
            camino = walked;
            destination = walker.CellId;

            Program.LogDebug($"[Fight] Walks to cell {destination}: {steps} step(s), " +
                             $"{walker.CurrentMP} MP and {walker.CurrentAP} AP left.");

            // And whatever reacts to walking, ONCE PER CELL. The Sentinel takes one range and two
            // percent of ranged damage on every step, not on every move: walking three cells at
            // once costs three, not one.
            await StepsWalkedAsync(stream, fight, walker, steps);

            // And whatever was put on the ground where he ended up. It goes AFTER walking and the
            // triggers: first he arrives, and once on his new cell whatever was there goes off.
            //
            // The wall goes on its own because it charges PER CELL, not per move: the whole path
            // is walked again and every cell of it that belongs to a wall is charged.
            await WalkThroughTheWallsAsync(stream, fight, walker, camino);
            if (!walker.IsAlive)
            {
                // Walking into your own wall can now kill you, so this is a real way for a fight
                // to end, and it was ending nowhere: the check only ran after a cast, after a
                // monster turn and on quitting.
                if (!await CheckFightOverAsync(stream, fight)) await TurnOfTheDeadPassesAsync(controller, fight);
                return;
            }

            await ReconciliarLosMurosAsync(stream, fight);
            await WalkThroughTheHalosAsync(stream, fight, walker, camino);
            await DispararLosGlifosAsync(stream, fight, walker, alPisar: true, skipWalls: true);
            if (await EffectEndedTheFightAsync(stream, fight)) return;
            // Not only his own death: the trap he walked into hits its whole area, and a Sram
            // stepping on his own trap killed the last enemy with the fight still waiting for
            // the end of his turn to notice.
            if (!await CheckFightOverAsync(stream, fight)) await TurnOfTheDeadPassesAsync(controller, fight);
        }

        /// <summary>
        /// The one whose turn it is died in it, by his own hand -- a monster taken over by a foe
        /// that blew itself up (the Cascasuario's 2174), a trap or wall walked into -- with the
        /// fight still on: the turn passes at once, as it does for one dying on starting it. Left
        /// waiting, it ran down its clock: a taken monster is no longer its taker's once dead, so
        /// his «Pasar turno» was refused. True when it passed.
        /// </summary>
        internal static async Task<bool> TurnOfTheDeadPassesAsync(GameSession session, FightInstance fight)
        {
            if (fight.State != Jondo.Unity.World.Fights.FightState.Ongoing || fight.FinPendiente != 0) return false;
            if (fight.CurrentFighter is not { IsAlive: false } dead) return false;
            Program.LogDebug($"[Fight] {dead.Id} died in their own turn; the turn is passed.");
            await PassTurnAsync(session, fight);
            return true;
        }

        /// <summary>
        /// An effect of the action just over ended the fight (3402): the side it was not won for
        /// falls at once, as giving up does. True when it did.
        /// </summary>
        internal static async Task<bool> EffectEndedTheFightAsync(NetworkStream stream, FightInstance fight)
        {
            int winner = fight.WonByEffect;
            if (winner < 0) return false;
            fight.WonByEffect = -1;
            if (fight.FinPendiente != 0) return true;
            var player = TodosLosCombatientes(fight).FirstOrDefault(f => f != null && !f.IsMonster && !f.EsInvocado);
            Program.LogDebug($"[Fight] An effect ends fight #{fight.FightId}, won by team {winner}.");
            await SideFallsAsync(stream, fight, players: player == null || player.TeamId != winner);
            return true;
        }

        /// <summary>
        /// The glyphs whose time is up at this turn start go, each with its jwe 310: the ones of
        /// the fighter starting it once their round has come -- or of the summon of his that never
        /// plays -- and those of a caster who is gone. Not the bomb walls, which are the bombs'
        /// business (ReconciliarLosMurosAsync).
        /// </summary>
        /// <remarks>
        /// In their own action sequence, as the expired buffs above them. Sent loose -- after the
        /// buffs' jwi, before the next jto --, the 3.6 client swallowed them: a Feca's glyphs
        /// dropped on the server and stayed painted on the board for the rest of the fight.
        /// </remarks>
        internal static async Task QuitarLosGlifosCaducadosAsync(FightInstance fight, Fighter quienEmpieza,
                                                                NetworkStream stream = null)
        {
            bool EsSuTiempo(Jondo.Unity.World.Fights.Glifo g)
            {
                if (g.Dueno == quienEmpieza.Id) return true;
                var dueno = fight.Buscar(g.Dueno);
                return dueno != null && dueno.EsInvocado && !dueno.JuegaTurno && dueno.Invocador == quienEmpieza.Id;
            }
            bool SinDueno(Jondo.Unity.World.Fights.Glifo g)
                => !Managers.BombWalls.IsWall(g) && fight.Buscar(g.Dueno) is not { IsAlive: true };

            var caidos = fight.QuitarLosGlifosCaducados(g => !Managers.BombWalls.IsWall(g) && EsSuTiempo(g), SinDueno);
            if (caidos.Count == 0) return;

            await MarksGoneAsync(fight, quienEmpieza, caidos);
            foreach (var caido in caidos)
                Program.LogDebug($"[Fight] Glyph {caido.Id} of {caido.Dueno} drops at the start of {quienEmpieza.Id}'s turn.");
            await AurasQueCaenAsync(stream, fight, caidos);
        }

        /// <summary>The aura glyph effect: given while one stands in it.</summary>
        private const int GlifoDeAura = 1091;

        /// <summary>Whether a glyph is a monster's aura, whose gifts go with the one who leaves it.</summary>
        private static bool EsAuraDeMonstruo(Jondo.Unity.World.Fights.Glifo glifo)
            => glifo.Tipo == GlifoDeAura && !Managers.PlayerSpells.Contains(glifo.HechizoQueLoPuso);

        /// <summary>
        /// What a monster's aura gave a fighter goes when he is no longer on it: the rows of the
        /// aura's spell, and the states they held -- with their EOFF.
        /// </summary>
        /// <summary>
        /// Whether the fighter already carries what this monster aura gives: he stands in a copy
        /// of the same spell he was counted in, and its rows are still on him.
        /// </summary>
        private static bool YaDentroDelAura(FightInstance fight, Glifo glifo, Fighter quien)
            => quien.Buffs.LlevaDelHechizo(glifo.Hechizo)
               && fight.Glifos.Any(g => EsAuraDeMonstruo(g) && g.Hechizo == glifo.Hechizo
                                        && g.Dentro.Contains(quien.Id) && g.Cubre(quien.CellId));

        /// <summary>
        /// A monster's aura gives at once to whoever already stands in it as it is laid, not only
        /// to one who steps in or starts a turn there. Qu'Tan lays his (3941) under himself at the
        /// end of his turn: its state 168 is what lets a fallen portal lift his invulnerability,
        /// and as he never stepped in, he never had it and could not be hurt.
        /// </summary>
        private static async Task AuraOnThoseAlreadyInItAsync(NetworkStream stream, FightInstance fight,
                                                              Glifo glifo)
        {
            var dentro = TodosLosCombatientes(fight)
                .Where(f => f != null && f.IsAlive && glifo.Cubre(f.CellId)).ToList();
            foreach (var quien in dentro)
            {
                if (!quien.IsAlive || glifo.Gastado || !GlyphCatches(fight, glifo, quien, false)) continue;
                if (YaDentroDelAura(fight, glifo, quien))
                {
                    glifo.Dentro.Add(quien.Id);
                    continue;
                }
                await FireOneGlyphAsync(stream, fight, glifo, quien, alPisar: false);
            }
        }

        private static async Task SalirDeLasAurasAsync(NetworkStream stream, FightInstance fight, Fighter quien)
        {
            foreach (var aura in fight.Glifos.Where(g => EsAuraDeMonstruo(g)
                                                         && g.Dentro.Contains(quien.Id)
                                                         && !g.Cubre(quien.CellId)).ToList())
            {
                await FueraDelAuraAsync(stream, fight, aura, quien);
            }
        }

        /// <summary>
        /// A monster aura that drops takes back what it gave to whoever stood in it: the
        /// Globiluz's glyph lasts a round, and the light it gave Sombra's Silueta went on after
        /// it, so Sombra stayed open with no glyph on the board.
        /// </summary>
        private static async Task AurasQueCaenAsync(NetworkStream stream, FightInstance fight,
                                                    IEnumerable<Jondo.Unity.World.Fights.Glifo> caidos)
        {
            foreach (var aura in caidos.Where(EsAuraDeMonstruo).ToList())
            {
                foreach (long id in aura.Dentro.ToList())
                {
                    var quien = fight.Buscar(id);
                    if (quien != null && quien.IsAlive) await FueraDelAuraAsync(stream, fight, aura, quien);
                }
                aura.Dentro.Clear();
            }
        }

        private static async Task FueraDelAuraAsync(NetworkStream stream, FightInstance fight,
                                                    Jondo.Unity.World.Fights.Glifo aura, Fighter quien)
        {
            aura.Dentro.Remove(quien.Id);
            // Out of one copy but still in another of the same spell: what it gave stays.
            if (fight.Glifos.Any(g => g != aura && EsAuraDeMonstruo(g) && g.Hechizo == aura.Hechizo
                                      && g.Dentro.Contains(quien.Id) && g.Cubre(quien.CellId)))
                return;
            // The aura's own grade only: what it cast on with a duration of its own stays. Rainikron's
            // direction glyph (8918 grade 2) casts grade 3, a state for the round, and the Minikron's
            // step dispels the glyph right after landing on it -- taken with it, the yellow rune never
            // saw the state that tells it which way to send him.
            var quitados = quien.Buffs.QuitarDelHechizo(aura.Hechizo, aura.Grado);
            // But not a state it put with no end (the small Llamas' 890).
            quitados.AddRange(quien.Buffs.QuitarEstadosSinFinDelHechizo(aura.Hechizo));
            foreach (var quitado in quitados)
            {
                await ATodosAsync(fight, new Game.FightEffectRemovedEvent(quien.Id, quitado.Numero));
            }
            foreach (int estado in quitados.Where(q => q.Estado != 0 && q.EffectId == Jondo.Unity.World.Combat.EffectSupport.AddState)
                                           .Select(q => q.Estado).Distinct())
            {
                if (!quien.Buffs.TieneEstado(estado))
                    await DispararAsync(stream, fight, quien, Managers.EffectEngine.AlQuitarseElEstado(estado));
            }
            foreach (var vuelve in EstadosQueVuelven(quien, quitados))
                await DispararAsync(stream, fight, quien, vuelve);
            Program.LogDebug($"[Fight] {quien.Id} leaves aura {aura.Id}: {quitados.Count} buff(s) removed.");
        }

        /// <summary>
        /// Fires whatever is put on the ground under a fighter.
        /// </summary>
        /// <remarks>
        /// A single path for the four families -- aura glyph, turn-start glyph, trap and rune --,
        /// because the only thing that tells them apart is the moment, and the moment is this
        /// parameter. What they do is always the same: cast the spell they carry inside, with its
        /// grade, on behalf of whoever put it there.
        ///
        /// The trap is spent when it fires; the glyph stays until it expires. And sweeping happens at
        /// the end, not during the walk, because firing a glyph can move whoever stepped on it and leave
        /// him on top of another.
        /// </remarks>
        internal static async Task DispararLosGlifosAsync(NetworkStream stream, FightInstance fight,
                                                         Fighter quien, bool alPisar,
                                                         bool byDisplacement = false,
                                                         bool skipWalls = false)
        {
            if (alPisar)
            {
                await SyncForgelanceProximityAsync(stream, fight);
                await SyncHalosAsync(stream, fight);
            }
            if (quien == null || !quien.IsAlive || fight.Glifos.Count == 0) return;

            // A monster's aura gives while one stands in it: whoever has walked, been pushed or
            // been thrown out of it loses what it gave -- the Globiluz's light on Sombra's
            // Silueta, Tanukui's geoglyph on himself.
            if (alPisar) await SalirDeLasAurasAsync(stream, fight, quien);

            var saltan = alPisar ? fight.LosQuePisa(quien.CellId) : fight.LosQueEmpiezan(quien.CellId);
            if (saltan.Count == 0) return;

            foreach (var glifo in saltan)
            {
                // The walls have already charged cell by cell along the path, which is how they
                // charge. Firing them again here would charge the last cell twice.
                if (skipWalls && Managers.BombWalls.IsWall(glifo)) continue;
                if (!GlyphCatches(fight, glifo, quien, byDisplacement)) continue;
                // A monster's aura gives once to whoever stands in it, not once per cell of it he
                // walks, per turn he starts in it, or per copy of it he stands in: Solar's Nadir
                // aura (9439 laying 9443, -4 range with no end of its own) took 4 more at every
                // step and every turn start inside it, down to -14, and nothing reached him.
                if (EsAuraDeMonstruo(glifo) && YaDentroDelAura(fight, glifo, quien))
                {
                    glifo.Dentro.Add(quien.Id);
                    continue;
                }

                await FireOneGlyphAsync(stream, fight, glifo, quien, alPisar);
                if (!quien.IsAlive) break;
            }

            var caidos = fight.BarrerLosGlifos();
            foreach (var caido in caidos) await MarcaQuitadaAsync(fight, caido);
            await AurasQueCaenAsync(stream, fight, caidos);
            if (caidos.Count > 0)
            {
                Program.LogDebug($"[Fight] {caidos.Count} glyph(s) swept away.");
            }
        }

        /// <summary>
        /// What reacts to <paramref name="steps"/> cells walked, once per cell: the attitudes as
        /// well as the hooks. The gear's Guarda Campestre is an attitude -- its "+8 potencia por
        /// cada PM" under CCMPARR and its "used MP this turn" state under CMPARR --, and with only
        /// the hooks fired the turn-end heal of one who had not moved came to whoever had walked.
        /// </summary>
        internal static async Task StepsWalkedAsync(NetworkStream stream, FightInstance fight, Fighter walker, int steps)
        {
            for (int paso = 0; paso < steps; paso++)
            {
                await ActitudesAsync(stream, fight, walker, Managers.EffectEngine.AlAndar);
                await ActitudesAsync(stream, fight, walker, Managers.EffectEngine.AlUsarUnPM);
                await EngancheAsync(stream, fight, walker, Managers.EffectEngine.AlAndar);
                await EngancheAsync(stream, fight, walker, Managers.EffectEngine.AlUsarUnPM);
            }
        }

        /// <summary>
        /// Whether this glyph goes off under this fighter.
        /// </summary>
        /// <remarks>
        /// The general rule is that your own does not catch you: it is what keeps a Feca from
        /// burning himself on his own glyph walking over it, and what makes dropping one under an
        /// enemy worth doing instead of being suicide.
        ///
        /// A BOMB WALL DOES NOT WORK LIKE THAT. Whose it is means nothing there -- the class sheet
        /// calls the victim "una entidad", and Kabum exists precisely to shield "al lanzador y a
        /// sus aliados" from it -- so the wall keeps its own three rules, which live next to the
        /// walls themselves in <see cref="Managers.BombWalls.Catches"/>.
        /// </remarks>
        public static bool GlyphCatches(FightInstance fight, Jondo.Unity.World.Fights.Glifo glifo,
                                        Fighter quien, bool byDisplacement)
        {
            if (Managers.BombWalls.IsWall(glifo))
                return Managers.BombWalls.Catches(fight, glifo, quien, byDisplacement);

            // Its owner too, when its mask reaches his side or him -- "a", "c", "C": Cil's glyphs are
            // written for him to stand on. The bomb walls, with no mask, never catch the Rogue.
            if (glifo.Dueno != quien.Id) return true;
            foreach (var trozo in (glifo.Mascara ?? "").Split(','))
            {
                string t = trozo.Trim();
                if (t == "a" || t == "c" || t == "C") return true;
            }
            return false;
        }

        /// <summary>
        /// The cells of the traps that would go off under <paramref name="who"/>. Walked or pushed,
        /// he stops on the first of them he enters and the trap goes off there: «el efecto se
        /// interrumpe si se activa una trampa, un glifo o un portal durante el desplazamiento», as
        /// the client words it, and the Sram's sheet builds its trap networks on it -- a push into
        /// the first trap sets off the next. Checked only where the walk ended, a trap crossed on
        /// the way went off on nobody.
        /// </summary>
        internal static HashSet<int> TrapCells(FightInstance fight, Fighter? who)
        {
            var cells = new HashSet<int>();
            if (fight == null) return cells;
            foreach (var glifo in fight.Glifos)
            {
                if (glifo.Cuando != Jondo.Unity.World.Fights.Disparo.AlPisar || !glifo.SeDisparaAlPisar) continue;
                // Nobody named: every live trap's cells, whoever they would catch.
                if (Managers.BombWalls.IsWall(glifo) || who != null && !GlyphCatches(fight, glifo, who, byDisplacement: false)) continue;
                cells.UnionWith(glifo.Casillas);
            }
            return cells;
        }

        /// <summary>
        /// Spells the client casts on an empty cell though their level wants it occupied
        /// (needTakenCell), and the effects they leave out there. The Turbine (13874): aimed at an
        /// empty cell it pulls toward it and evolves the turrets around, without the cross of fire
        /// it deals around a target (99). Its level wants an occupied cell, the client offers the
        /// empty ones, and the server refused them: the spell did nothing.
        /// </summary>
        internal static readonly IReadOnlyDictionary<int, int[]> EmptyCellCasts = new Dictionary<int, int[]>
        {
            [13874] = new[] { 99 },
        };

        /// <summary>Whether a spell's rows at this grade lay a trap (effect 400).</summary>
        internal static bool LaysATrap(int spell, int grade)
            => Managers.SpellEffects.De(spell, grade).Any(e => e.EffectId == Managers.EffectEngine.ColocaUnaTrampa);

        /// <summary>A walk cut on the first cell of it that a trap catching the walker covers.</summary>
        internal static IReadOnlyList<int> StopAtTheTrap(FightInstance fight, Fighter walker, IReadOnlyList<int> path)
        {
            if (fight.Glifos.Count == 0 || path == null) return path;
            var traps = TrapCells(fight, walker);
            if (traps.Count == 0) return path;
            for (int i = 1; i < path.Count; i++)
            {
                if (traps.Contains(path[i])) return path.Take(i + 1).ToList();
            }
            return path;
        }

        /// <summary>
        /// A class spell's aura (<see cref="Jondo.Unity.World.Fights.Disparo.AlPonerse"/>) applied
        /// once, as it is laid: its caster's own rows on him -- Reloj de Bolsillo's turn-end 2794 on
        /// the Xelor, frame 2216 of its capture --, and the rest from its centre when the glyph's
        /// mask names anybody in it -- Inestabilidad's state 96 on the allies inside, frames 44-45.
        /// Premonición's and Reloj de Bolsillo's "a,A,F50000" name nobody: they mark the ground.
        /// </summary>
        private static async Task ApplyTheLaidAuraAsync(NetworkStream stream, FightInstance fight, Fighter dueno,
                                                        Jondo.Unity.World.Fights.Glifo glifo)
        {
            var filas = Managers.SpellEffects.De(glifo.Hechizo, glifo.Grado);
            if (filas.Count == 0 || !dueno.IsAlive) return;

            bool nombraAAlguien = TodosLosCombatientes(fight).Any(f => f != null && f.IsAlive && glifo.Cubre(f.CellId)
                && Managers.EffectEngine.CumpleLaMascara(dueno, f, glifo.Mascara));
            var tirada = nombraAAlguien ? filas : filas.Where(EsDelLanzador).ToList();
            if (tirada.Count == 0) return;

            int centro = glifo.Centro >= 0 ? glifo.Centro : glifo.Casillas.FirstOrDefault();
            await AplicarEfectosAsync(stream, fight, dueno, glifo.Hechizo, glifo.Grado, dueno,
                                      Managers.EffectEngine.AlLanzar, celdaApuntada: centro, tirada: tirada);
        }

        /// <summary>A row for the caster himself: "C" and no other kind letter beside it.</summary>
        private static bool EsDelLanzador(Managers.SpellEffect fila)
        {
            var trozos = (fila.TargetMask ?? "").Split(',').Select(t => t.Trim()).ToList();
            return trozos.Contains("C") && !trozos.Any(t => t.Length == 1 && t != "C");
        }

        /// <summary>
        /// A rune set off with nobody on it: its spell cast by its owner on its own cell, in a
        /// sequence of his. What it does to whoever stands there finds nobody; what it does over
        /// the whole map or round the cell still lands.
        /// </summary>
        private static async Task FireEmptyRuneAsync(NetworkStream stream, FightInstance fight,
                                                     Jondo.Unity.World.Fights.Glifo glifo, Fighter dueno)
        {
            int celda = glifo.Centro >= 0 ? glifo.Centro : glifo.Casillas.FirstOrDefault();
            Program.LogDebug($"[Fight] Empty rune {glifo.Id} of {glifo.Dueno} on {celda} goes off: casts spell " +
                             $"{glifo.Hechizo} grade {glifo.Grado}.");
            await ATodosAsync(fight, new Game.SequenceStartEvent(Game.SequenceType.GlyphTrap));
            var antes = fight.CurrentDamageSource;
            var tipoAntes = fight.CurrentGlyphType;
            fight.CurrentDamageSource = Jondo.Unity.World.Fights.DamageSource.Glyph;
            fight.CurrentGlyphType = glifo.Tipo;
            try
            {
                var tirada = Managers.EffectEngine.EfectosSorteados(glifo.Hechizo, glifo.Grado, false);
                tirada = await BoostsFirstAsync(stream, fight, dueno, glifo.Hechizo, glifo.Grado, null, celda, false, tirada);
                await HurtAsync(stream, fight, dueno, glifo.Hechizo, glifo.Grado, null, celdaApuntada: celda, tirada: tirada);
                await AplicarEfectosAsync(stream, fight, dueno, glifo.Hechizo, glifo.Grado, null,
                                          Managers.EffectEngine.AlLanzar, celdaApuntada: celda, tirada: tirada);
            }
            finally
            {
                fight.CurrentDamageSource = antes;
                fight.CurrentGlyphType = tipoAntes;
            }
            await ATodosAsync(fight, new Game.SequenceEndEvent(fight.SiguienteAccion(), dueno.Id));
        }

        /// <summary>
        /// A monster's glyph its owner sets off («Activa los glifos», 1026): it goes off where it
        /// lies, on whoever stands in it, or, with nobody there, on its own cell. Bolgrot's Fuego
        /// lays glyphs at the start of his turn and sets them off at the next, each bringing out a
        /// fire (5704 grade 4, a summon of 4043) on its empty cell; set off only under their owner,
        /// as a class one is, they were dispelled one turn after another and no fire ever came out.
        /// The Pyramid's curse (7869) sets off the glyph of 8139, which brings its last fallen ally
        /// back, the same way.
        /// </summary>
        private static async Task FireMonsterGlyphWhereItLiesAsync(NetworkStream stream, FightInstance fight,
                                                                   Jondo.Unity.World.Fights.Glifo glifo, Fighter dueno)
        {
            if (!dueno.IsAlive) return;
            var encima = TodosLosCombatientes(fight).Where(f => f != null && f.IsAlive && glifo.Cubre(f.CellId)).ToList();
            if (encima.Count == 0)
            {
                await FireEmptyRuneAsync(stream, fight, glifo, dueno);
                return;
            }
            foreach (var quien in encima)
            {
                if (!quien.IsAlive || !GlyphCatches(fight, glifo, quien, false)) continue;
                await FireOneGlyphAsync(stream, fight, glifo, quien, alPisar: false);
            }
        }

        /// <summary>A class spell's turn glyph (401, 402): it takes whoever it caught, alone.</summary>
        private static bool EsGlifoDeTurnoDeClase(Jondo.Unity.World.Fights.Glifo glifo)
            => (glifo.Tipo == 401 || glifo.Tipo == 402) && !Managers.BombWalls.IsWall(glifo)
               && Managers.PlayerSpells.Contains(glifo.HechizoQueLoPuso);

        /// <summary>
        /// A monster's turn glyph whose spell draws the glyph's own shape again, every row of it:
        /// that shape is the glyph's, not a blast round whoever stands on it, and it takes the one
        /// it caught alone, as a class one does. The Blops' Blifo lays a cross of five cells that
        /// casts 7176, a cross too: aimed at a Blop ending its turn on one arm, the cross burnt the
        /// player next to it, off the glyph. Dofus pour les noobs (Clos des Blops): «Si un
        /// personnage termine son tour dedans, il subit 60 de dégâts». 92 of the 97 monster turn
        /// glyphs draw their own shape or a single cell; the five that draw something else (a
        /// ring, a wider square) keep their zone round the one caught.
        /// </summary>
        internal static bool EsGlifoDeTurnoConSuForma(Jondo.Unity.World.Fights.Glifo glifo)
        {
            if ((glifo.Tipo != 401 && glifo.Tipo != 402) || Managers.BombWalls.IsWall(glifo)
                || glifo.ZoneShape == 'P') return false;
            var filas = Managers.SpellEffects.De(glifo.Hechizo, glifo.Grado)
                .Where(e => e.Disparadores().All(d => string.Equals(d, Managers.EffectEngine.AlLanzar, StringComparison.OrdinalIgnoreCase)))
                .ToList();
            return filas.Count > 0
                   && filas.All(e => e.Forma == glifo.ZoneShape && e.Tamano == glifo.ZoneSize && e.TamanoMinimo == 0);
        }

        /// <summary>The hooks of a turn end (TE), the counterpart of <see cref="TurnStartHooksAsync"/>.</summary>
        internal static async Task TurnEndHooksAsync(NetworkStream stream, FightInstance fight, Fighter ending)
        {
            await ActitudesAsync(stream, fight, ending, Managers.EffectEngine.AlAcabarElTurno);
            await ActitudesQueLoVigilanAsync(stream, fight, ending, Managers.EffectEngine.AlAcabarElTurno);
            await EngancheAsync(stream, fight, ending, Managers.EffectEngine.AlAcabarElTurno);
            await NonPlayingSummonsAnswerAsync(stream, fight, ending, Managers.EffectEngine.AlAcabarElTurno);
        }

        /// <summary>The turn-end glyphs (402) under whoever ends his turn, each one that catches him.</summary>
        internal static async Task TurnEndGlyphsAsync(NetworkStream stream, FightInstance fight, Fighter ending)
        {
            if (!ending.IsAlive) return;
            foreach (var glifo in fight.LosQueAcaban(ending.CellId))
            {
                if (!GlyphCatches(fight, glifo, ending, false)) continue;
                await FireOneGlyphAsync(stream, fight, glifo, ending, alPisar: false);
                if (!ending.IsAlive) break;
            }
        }

        /// <summary>
        /// Fires ONE glyph on ONE fighter: tells the client, hits, and applies the rest.
        /// </summary>
        /// <remarks>
        /// Down the same road as any other cast, AND THERE ARE TWO OF THEM. Only
        /// AplicarEfectosAsync used to be called here, and that half does not hit: the damage of a
        /// root cast is applied by HurtAsync, and the effect engine does not even produce an
        /// outcome for it -- measured on the Muro de Fuego, six damage-99 effects and ZERO
        /// outcomes. So a glyph that should hurt did nothing at all, neither the bomb wall nor a
        /// trap nor the Feca glyph.
        ///
        /// AND LET IT SHOW, which is not announcing the cast: the real server does not announce
        /// it. The four wall spells appear 143 times in the Rogue captures and all 143 sit inside
        /// a jwe f14 = 401; not one inside an f14 = 300. What it sends is "this fighter was caught
        /// by that glyph" -- 306 on entering, 307 on starting the turn on it -- and the blow right
        /// behind, both inside a sequence opened IN THE NAME OF WHOEVER STEPPED ON IT. Without
        /// that notice the client got the damage on its own and drew none of it.
        /// </remarks>
        private static async Task FireOneGlyphAsync(NetworkStream stream, FightInstance fight,
                                                    Jondo.Unity.World.Fights.Glifo glifo,
                                                    Fighter quien, bool alPisar, int celda = -1,
                                                    bool setOffByItsOwner = false)
        {
            var dueno = fight.Buscar(glifo.Dueno) ?? quien;

            // A trap goes off at ITS CENTRE, wherever in it it was stepped on: the 306 of the
            // Sram captures names the cell the trap was aimed at -- Deriva laid on 217 over five
            // cells, "306 f1 217" -- and its spell is thrown from there, which is what gives its
            // push a direction. Aimed at the cell of whoever stepped in, a push had none and
            // moved nobody, and the zone missed the enemies around the centre.
            if (celda < 0)
                celda = glifo.Tipo == Managers.EffectEngine.ColocaUnaTrampa && glifo.Centro >= 0 ? glifo.Centro : quien.CellId;

            // And it is spent the moment it goes off, before anything it does: its own push can
            // put the victim back on one of its cells, and it went off twice. In the captures
            // the 310 that takes it away comes right behind the 306, ahead of the blow.
            if (glifo.SeGastaAlDispararse) glifo.Gastado = true;

            // What the sheet calls "haber sufrido los efectos del muro durante su turno": it is
            // written down here, and only a displacement ever reads it.
            if (Managers.BombWalls.IsWall(glifo)) fight.WallHitThisTurn.Add(quien.Id);

            Program.LogDebug($"[Fight] {quien.Id} {(alPisar ? "steps on" : glifo.Cuando == Jondo.Unity.World.Fights.Disparo.AlAcabarElTurno ? "ends the turn on" : "starts the turn on")} " +
                             $"glyph {glifo.Id} of {glifo.Dueno}: casts spell " +
                             $"{glifo.Hechizo} grade {glifo.Grado}.");

            // A rune laid and stepped on by one spell (13723, which lays it under its target and then
            // changes places with it) goes off inside that spell's sequence. In one of its own, with
            // nothing to play for a mark it does not know yet, client 3.8 waits for ever.
            bool ownSequence = !fight.LaidInThisSequence(glifo);
            if (ownSequence) await ATodosAsync(fight, new Game.SequenceStartEvent(Game.SequenceType.GlyphTrap));

            // A trap the other side never saw: shown to it now, where it goes off, before it does
            // -- told to go off unseen, the client "tries to trigger an unknown mark" and to remove
            // one it never had.
            if (glifo.SoloParaSuBando)
            {
                int centro = glifo.Centro >= 0 ? glifo.Centro : glifo.Casillas.FirstOrDefault();
                int otro = dueno.TeamId == FightInstance.Azules ? FightInstance.Rojos : FightInstance.Azules;
                await ASuBandoAsync(fight, otro, CombatMarks.Trap(glifo, centro, glifo.HechizoQueLoPuso, glifo.GradoQueLoPuso));
                glifo.SoloParaSuBando = false;
            }
            await ATodosAsync(fight, CombatActions.GlyphTriggered(dueno.Id, glifo.Id, celda, quien.Id, walkedIn: alPisar));
            if (glifo.Hechizo == 16649 || glifo.HechizoQueLoPuso == 16648)
                await ChallengeWatcher.AreaTrapTriggeredAsync(fight);

            // A trap leaves the board as it goes off, not after its blows: the sweeps that follow
            // find it spent and say nothing more (MarcaQuitadaAsync tells the client once).
            if (glifo.SeGastaAlDispararse) await MarcaQuitadaAsync(fight, glifo);

            // Whatever it does counts as glyph damage on its owner's end screen, and a trap's
            // blows are a trap's (DT).
            var antes = fight.CurrentDamageSource;
            var tipoAntes = fight.CurrentGlyphType;
            fight.CurrentDamageSource = Jondo.Unity.World.Fights.DamageSource.Glyph;
            fight.CurrentGlyphType = glifo.Tipo;
            try
            {
                var tirada = Managers.EffectEngine.EfectosSorteados(glifo.Hechizo, glifo.Grado, false);
                tirada = await BoostsFirstAsync(stream, fight, dueno, glifo.Hechizo, glifo.Grado, quien,
                                                celda, false, tirada);

                // A class spell's turn glyph takes the one it caught and nobody else, however wide
                // its rows' zones, and its caster's own rows only when he is that one: in
                // Inestabilidad's capture the enemy starting his turn on it goes back alone (frames
                // 354-355) and no 3620 reaches the Xelor, whose own trigger of it sends him back and
                // puts the 3620 that keeps it from going off again (frames 101-122).
                bool soloElQueCae = EsGlifoDeTurnoDeClase(glifo) || EsGlifoDeTurnoConSuForma(glifo);
                // A monster's aura gives to whoever is in it, judged from the glyph's centre: the
                // Globiluz's light (4105) is a ring of 1-3 round him. Thrown round the Silueta who
                // stepped in, it missed her -- a ring leaves its centre out -- lit Sombra standing
                // outside, closed him again and was never taken back.
                int desde = -1;
                if (EsAuraDeMonstruo(glifo))
                {
                    soloElQueCae = true;
                    // Unless it was a line run from its caster ("l"): its aimed cell is only where
                    // the line points. Rainikron's direction glyphs (8918-8921) aim at the board's
                    // corners and lie next to the Minikron; judged from the corner, their state
                    // reached nobody on the glyph.
                    desde = glifo.Centro >= 0 && glifo.ZoneShape != 'l' ? glifo.Centro : -1;
                }
                // Set off by its owner (Trashumancia, Posicion Defensiva), a glyph that hurts goes off
                // over its ground: "danos inmediatos a todos los enemigos en su interior". Cast on the
                // Feca alone it hurt the Feca, and nobody inside. A glyph that only moves (the
                // Xelor's) still takes its activator alone, as its capture has it.
                if (soloElQueCae && setOffByItsOwner
                    && Managers.SpellEffects.De(glifo.Hechizo, glifo.Grado).Any(e => Managers.EffectEngine.EsDeDano(e.EffectId)))
                    soloElQueCae = false;
                if (soloElQueCae && quien != dueno) tirada = tirada.Where(f => !EsDelLanzador(f)).ToList();
                // And a monster's takes him only through the rows whose mask names him: a Blop that
                // ends his turn on his fellow's Blifo is no enemy of it, and does not burn.
                if (soloElQueCae && !EsGlifoDeTurnoDeClase(glifo))
                    // A row of a single cell is the caught fighter's own, wherever on the glyph he is:
                    // judged from the centre, only the one standing there got it. Lunorbe's ray (14065)
                    // gave nobody its state 1279, and of the eight elementals on the curse of Crâ's
                    // glyph (7205, an aura drawn cell by cell) only the first had the state 445 its
                    // arrow ends its chains on.
                    tirada = tirada.Where(f => Managers.EffectEngine.LeNombra(
                        fight, dueno, quien, f, f.Forma == 'P' ? -1 : desde)).ToList();

                await HurtAsync(stream, fight, dueno, glifo.Hechizo, glifo.Grado, quien,
                                celdaApuntada: celda, tirada: tirada, soloAlObjetivo: soloElQueCae);

                // And the rest of what it does INSIDE the same sequence, as the blows: in the
                // captures every row a trap sets off -- its sub-casts, its rows, its pushes -- comes
                // between the 306 and the sequence's end. Closed before them, Desincronización's
                // three teleports went out loose, the client applied none and the fight hung.
                if (quien.IsAlive)
                {
                    await AplicarEfectosAsync(stream, fight, dueno, glifo.Hechizo, glifo.Grado,
                                              quien, Managers.EffectEngine.AlLanzar,
                                              celdaApuntada: celda, tirada: tirada, soloAlObjetivo: soloElQueCae);
                }
            }
            finally
            {
                fight.CurrentDamageSource = antes;
                fight.CurrentGlyphType = tipoAntes;
            }

            if (ownSequence) await ATodosAsync(fight, new Game.SequenceEndEvent(fight.SiguienteAccion(), quien.Id));
            if (!quien.IsAlive) return;

            if (glifo.SeGastaAlDispararse) glifo.Gastado = true;
            if (EsAuraDeMonstruo(glifo) && quien.IsAlive)
                glifo.Dentro.Add(quien.Id);
        }

        /// <summary>
        /// One hit per MP spent inside a wall, cell by cell along the path just walked.
        /// </summary>
        /// <remarks>
        /// The class sheet is explicit, and it is the one limit walking does not share with being
        /// pushed: "No obstante, caminar en el muro no se ve afectado por este limite de una vez
        /// por turno, por lo que esto inflige danos POR CADA PM que esta entidad consuma en el
        /// muro." Walking three cells of a wall is three hits, not one.
        ///
        /// The rule is Ankama own text; THE SHAPE IS INFERENCE and worth saying so. In the class
        /// captures nobody ever walks through a bomb wall -- every one of the 246 wall triggers is
        /// either a 307 at turn start or a 306 from the wall being raised or from a displacement --
        /// so there is no measurement of what a multi-cell walk looks like on the wire. What goes
        /// out here is one 306 plus its blow per crossed cell, each naming the cell it crossed,
        /// which is the same shape as the single one that IS measured.
        /// </remarks>
        private static async Task WalkThroughTheWallsAsync(NetworkStream stream, FightInstance fight,
                                                           Fighter walker, IReadOnlyList<int> camino)
        {
            if (walker == null || camino == null || camino.Count < 2) return;

            for (int paso = 1; paso < camino.Count; paso++)
            {
                if (!walker.IsAlive) return;

                foreach (var muro in fight.Glifos
                             .Where(g => Managers.BombWalls.IsWall(g) && g.Cubre(camino[paso]))
                             .ToList())
                {
                    if (!GlyphCatches(fight, muro, walker, byDisplacement: false)) continue;

                    await FireOneGlyphAsync(stream, fight, muro, walker, alPisar: true,
                                            celda: camino[paso]);
                    if (!walker.IsAlive) return;
                }
            }
        }

        /// <summary>
        /// Bomb walls: what lies between two lined-up bombs of the same Rogue.
        /// </summary>
        /// <remarks>
        /// It goes the same way as glyphs and at the same two moments -- on stepping in and on starting
        /// the turn inside -- because it is what the class sheet says it is: «Se trata de un glifo en el
        /// suelo que no bloquea los desplazamientos ni las líneas de visión. Una entidad que se
        /// desplace en el muro o entre en él sufrirá daños, incluso si empieza su turno en el
        /// interior» (a glyph on the ground that blocks neither movement nor line of sight; an entity
        /// moving in the wall or entering it takes damage, even if it starts its turn inside).
        ///
        /// But it is NOT a stored <c>Glifo</c>: a wall is a function of where the bombs are, so it is
        /// worked out on the fly. A bomb that dies takes its wall with it without anybody having to
        /// remember to delete it, and one pushed onto the line raises it on the spot.
        ///
        /// It is cast in the Rogue's name, and hits with half of the combos of the bombs holding it up,
        /// added up (<see cref="Managers.Combo.PercentOfWall"/>).
        /// </remarks>
        private static async Task ReconciliarLosMurosAsync(NetworkStream stream, FightInstance fight,
                                                           bool fireOnBirth = true)
        {
            var justBorn = new List<Jondo.Unity.World.Fights.Glifo>();
            // What OUGHT to be on the ground right now, cell by cell.
            var toca = new Dictionary<int, (Fighter Dueno, int Hechizo)>();
            foreach (var dueno in TodosLosCombatientes(fight).ToList())
            {
                if (dueno == null || !dueno.IsAlive || dueno.IsMonster || dueno.EsInvocado) continue;

                foreach (var muro in Managers.BombWalls.Of(TodosLosCombatientes(fight), dueno))
                {
                    if (!Managers.BombWalls.WallSpell.TryGetValue(muro.Template, out int hechizo))
                        continue;
                    foreach (int casilla in muro.Cells) toca[casilla] = (dueno, hechizo);
                }
            }

            // The walls that are laid down. They are recognised by their spell: no glyph of anything
            // else casts one of the four.
            var puestos = fight.Glifos
                .Where(g => Managers.BombWalls.WallSpell.Values.Contains(g.Hechizo))
                .ToList();

            foreach (var sobra in puestos.Where(g => !g.Casillas.Any(toca.ContainsKey)).ToList())
            {
                fight.Glifos.Remove(sobra);
                await ATodosAsync(fight, CombatActions.GlyphGone(sobra.Dueno, sobra.Id));
                Program.LogDebug($"[Wall] Glyph {sobra.Id} of {sobra.Dueno} drops.");
            }

            var yaCubiertas = puestos.Where(g => fight.Glifos.Contains(g))
                                     .SelectMany(g => g.Casillas)
                                     .ToHashSet();

            foreach (var (casilla, quien) in toca)
            {
                if (yaCubiertas.Contains(casilla)) continue;

                var glifo = fight.Poner(new Jondo.Unity.World.Fights.Glifo(
                    quien.Dueno.Id, new[] { casilla }, quien.Hechizo, MuroGrado,
                    Network.FightProtocol.GlyphRed, caducaEnRonda: 0, mascara: "",
                    cuando: Jondo.Unity.World.Fights.Disparo.AlPisarYAlEmpezar));

                await ATodosAsync(fight, CombatMarks.Wall(glifo, casilla));

                Program.LogDebug($"[Wall] Glyph {glifo.Id} of {quien.Dueno.Id} on cell " +
                                 $"{casilla} with spell {quien.Hechizo}.");
                justBorn.Add(glifo);
            }

            // AND WHOEVER WAS ALREADY STANDING THERE GETS HIT ON THE SPOT. "Una entidad que se
            // desplace en el muro O ENTRE EN EL sufrira danos", says the sheet, and having a wall
            // raised under your feet is entering it without moving. Measured in "glifo de bombas
            // sismobomba": frames 105 to 109 lay the five cells of the wall down and frame 110 is
            // a jwe f14 = 306 on -4, who was standing on one; 112 is its death. Same at 438-445.
            //
            // Nothing happened here: the wall got painted and sat waiting for somebody to walk.
            // That was the only one of the four cases that worked.
            if (!fireOnBirth) return;

            foreach (var born in justBorn)
            {
                if (!fight.Glifos.Contains(born)) continue;

                foreach (var standing in TodosLosCombatientes(fight).ToList())
                {
                    if (standing == null || !standing.IsAlive) continue;
                    if (!born.Cubre(standing.CellId)) continue;
                    if (!GlyphCatches(fight, born, standing, byDisplacement: false)) continue;

                    await FireOneGlyphAsync(stream, fight, born, standing, alPisar: true);
                }
            }
        }

        /// <summary>
        /// The grade a wall hits with. The four wall spells have three, and no capture says which one
        /// the real server uses, so the highest goes and it is said so.
        /// </summary>
        private const int MuroGrado = 3;

        /// <summary>
        /// Casting a spell (jwh).
        ///
        /// The order is the one of the level 50 poutch capture, and it is not the one there was:
        ///
        ///   server   jto   opens
        ///            jwe   f14 300, what is cast and where
        ///            jto   opens a sequence of 3 just for the sheet
        ///            jxw   the action points the caster has left
        ///            jwi   closes it
        ///            jwe   f14 102, the action points spent
        ///            jwe   f14 89..100 for each one taking damage
        ///            jwe   f14 103 for each one left without life, AT THE END
        ///            jwi   closes
        ///
        /// What does NOT go: a sheet (jxw) with the life of whoever takes the hit. The real server does
        /// not send it -- the client subtracts the life from the hit itself -- and sending it applied it
        /// on the spot: the creature fell dead before either the spell or the damage was seen.
        ///
        /// If the jwh carries no spell it is a weapon hit, and then the type of the first jwe is 303.
        /// </summary>
        /// <param name="refused">Told why a cast is refused (<see cref="CastRefusal"/>); null when nobody asked for it.</param>
        internal static async Task CastAsync(GameSession controller, FightInstance fight, int cell, int spell,
                                             Func<Game.TextInformationEvent, Task>? refused = null)
        {
            if (fight == null || fight.State != Jondo.Unity.World.Fights.FightState.Ongoing) return;
            refused ??= static _ => Task.CompletedTask;

            var caster = fight.CurrentFighter;
            if (caster == null || !caster.ControlledBy(controller.CharacterId))
            {
                Program.LogDebug($"[Fight] Spell {spell} is asked for in the turn of {caster?.Id}, whom {controller.CharacterId} does not play.");
                await refused(CastRefusal.NotNow);
                return;
            }

            if (cell == 0 || !MapGeometry.IsValid(cell))
            {
                await refused(CastRefusal.CellNotValid);
                return;
            }
            using var context = SessionContext.Push(controller); // Downstream effects and turn handling still use the requesting client.
            var stream = controller.Stream;
            var owner = EquipmentOwner(controller, caster);
            if (!OsatopiaDeck.Allowed(fight, caster, spell, out var form, out var variant))
            {
                Program.LogDebug($"[Osatopia] Refused spell {spell} before paying AP.");
                await refused(CastRefusal.NotNow);
                return;
            }

            // A summon casts at the grade its template opens, which the level lookup cannot
            // give: monster spells have no player level and would all resolve to the top grade.
            // A summon casts its own spells, never its owner's. With the client and the fight out
            // of step -- the owner's client still on his turn, the fight on his summon's -- his
            // Invocación de Chaferloko came out of his Arakna at grade 0 and summoned for her.
            if ((caster.EsInvocado || caster.IsPlayedAlly) && spell != 0 && !GivenToThePlayed(caster, spell)
                && (caster.HechizosDeInvocado == null || !caster.HechizosDeInvocado.Any(h => h.Spell == spell)))
            {
                Program.LogDebug($"[Fight] {caster.Id} does not have spell {spell}; it is not cast.");
                await refused(CastRefusal.NotHis);
                return;
            }

            // A character fighting as a monster casts what it has and what the fight gave him:
            // neither his class's spells nor his weapon. A dream's spell is the dream's.
            if (caster.IncarnatedMonster != 0 && !Managers.DreamSpells.IsDreamSpell(spell)
                && !IncarnationCasts(caster).Any(h => h.Spell == spell))
            {
                Program.LogDebug($"[Fight] {caster.Id} fights as monster {caster.IncarnatedMonster}, which has no spell {spell}.");
                await refused(CastRefusal.NotHis);
                return;
            }

            // A dream spell is cast at the grade its reward taught, and only while the dream fought
            // in holds it -- by any of its people (see DreamSpells). The usual lookup took the
            // highest grade, one of the spell's own sub-casts: Psst Psst did nothing at its grade
            // 3 and Palma Ancestral killed outright at its grade 2.
            Managers.Dreams.Sueno? dreamOfTheSpell = null;
            int dreamGrade = 0;
            if (spell != 0 && !caster.EsInvocado && Managers.DreamSpells.IsDreamSpell(spell))
            {
                dreamOfTheSpell = DreamHandler.DreamOf(fight);
                var held = dreamOfTheSpell == null ? null : Managers.DreamSpells.Held(dreamOfTheSpell, spell);
                if (held == null)
                {
                    Program.LogDebug($"[Fight] Dream spell {spell}: the dream of this fight does not hold it.");
                    await refused(CastRefusal.NotHis);
                    return;
                }
                dreamGrade = held.Value.Grade;
            }

            // A spell of one use, used (3406): not again until the fight gives it again.
            if (caster.TakenSpells.Contains(spell) && !caster.GrantedSpells.Any(g => g.Spell == spell))
            {
                Program.LogDebug($"[Fight] {caster.Id} has used spell {spell} up.");
                await refused(CastRefusal.NotNow);
                return;
            }

            // A piece of Belladona's chess casts only its move, where it reaches, and the blessing (GuildRaidEfedra).
            if (!Managers.GuildRaidEfedra.MayCast(fight, caster, spell, cell))
            {
                Program.LogDebug($"[Fight] {caster.Id} is a chess piece; spell {spell} at {cell} is not its move.");
                await refused(CastRefusal.CellNotValid);
                return;
            }

            // A domestication spell, the one a capture net gives, is cast once a fight (RideCapture).
            if (!Managers.RideCapture.MayCast(fight, caster, spell))
            {
                Program.LogDebug($"[Fight] {caster.Id} has cast domestication spell {spell} already in this fight.");
                await refused(CastRefusal.NotNow);
                return;
            }

            int trainerGrade = owner == null ? 0 : OsatopiaTrainers.Grade(owner.State.Breed, caster.Level, spell);
            if (spell == WithdrawSpell && !MayWithdraw(fight, caster))
            {
                await refused(CastRefusal.NotNow);
                return;
            }
            var weapon = spell == 0 ? WeaponFor(controller, caster) : default;
            var limites = spell == 0 ? WeaponLimits(caster, weapon.Data) :
                spell == WithdrawSpell ? LimitesDeGrado(spell, 1) :
                trainerGrade>0 ? LimitesDeGrado(spell,trainerGrade) :
                form != null ? LimitesDeGrado(spell, form.At(caster.Level).Rank) :
                dreamGrade > 0 ? LimitesDeGrado(spell, dreamGrade) : SpellLimits(owner, caster, spell);
            int cost = limites.Cost, spellLevel = limites.LevelId, grade = limites.Grade;

            // RANGE, which was not checked anywhere along the live path: anything could be cast at
            // any distance. That is why the buffs that give range seemed to do nothing -- it is not
            // that they did not add up, there was no limit to extend.
            //
            // Two things add up: characteristic 19, which is plain range, and the adjustments
            // pointing at THIS spell in particular, which is what Disparos Lejanos does.
            //
            // If the spell carries no maximum range in the database, nothing is checked: a missing
            // piece of data must not prevent casting. But a spell whose level row is there and says
            // 0 has a range: its own cell, the self spells' (Vellocino de Oro, a circle around the
            // caster). Taking that 0 for "no data" let them be cast at any distance -- the harness
            // set one off from a cell away.
            if (limites.AlcanceMaximo > 0 || spell != 0 && limites.LevelId > 0)
            {
                // Along a diagonal, as the client counts it for a spell cast diagonally.
                int lejos = Jondo.Unity.World.Maps.MapGeometry.CastDistance(caster.CellId, cell,
                    (limites.Flags & Managers.SpellLevelFlags.CastInDiagonal) != 0,
                    (limites.Flags & Managers.SpellLevelFlags.ProportionalDiagonal) != 0);

                int minimo = limites.AlcanceMinimo
                           + caster.Buffs.DelHechizo(spell, Jondo.Unity.World.Fights.SpellAspect.AlcanceMinimo,
                                                     fight.RoundNumber);
                // The EQUIPMENT's range was missing. Only what the buffs give was added here
                // -- Buffs.De(19) -- so a character with range on his items did not see it anywhere:
                // characteristic 19 is sent to the client in the sheet, and the server ignored it
                // when checking whether the spell reaches.
                //
                // Minimum range is NOT touched: 19 extends how far you reach, not from where.
                // A weapon's range is its own and nothing makes it longer but a dream's "Armes :
                // +1 Portée maximale", which SpellModifiers.Range adds.
                int maximo = spell == 0 ? limites.AlcanceMaximo
                           : ReachBeforeModifiers(caster, spell, limites.AlcanceMaximo, limites.Flags, fight.RoundNumber);

                // Range TRACE: where each addend comes from. With this it can be seen at a glance
                // whether what fails is the equipment, the generic buff or the one aimed at this spell.
                Program.LogDebug($"[RANGE] spell {spell} at {lejos} cells. " +
                                 $"minimum {minimo} = base {limites.AlcanceMinimo} + buff " +
                                 $"{caster.Buffs.DelHechizo(spell, Jondo.Unity.World.Fights.SpellAspect.AlcanceMinimo, fight.RoundNumber)}. " +
                                 $"maximum {maximo} = base {limites.AlcanceMaximo} + equipment {caster.Range} + " +
                                 $"characteristic {caster.Buffs.De(AlcanceCaracteristica, fight.RoundNumber)} " +
                                 $"(counted only if boostable: {(limites.Flags & Managers.SpellLevelFlags.RangeCanBeBoosted) != 0}) + buff " +
                                 $"{caster.Buffs.DelHechizo(spell, Jondo.Unity.World.Fights.SpellAspect.AlcanceMaximo, fight.RoundNumber)}");

                // And the rest of the spell's modifiers: 294/295 take range away, 2905/2906 pin it.
                (minimo, maximo) = Managers.SpellModifiers.Range(caster, spell, minimo, maximo, fight.RoundNumber);

                if (lejos < minimo || lejos > maximo)
                {
                    Program.LogDebug($"[Fight] Spell {spell} does not reach: {lejos} cells, " +
                                     $"and its range is {minimo} to {maximo}.");
                    await refused(CastRefusal.OutOfReach(minimo, maximo, lejos));
                    return;
                }
            }

            // And along its lines, when its level asks for them (CastInLine, CastInDiagonal): the
            // client offers no other cell, but a jwh asking for one went through -- Rayo Oscuro,
            // Tañido and Congelación were cast off their line from any diagonal cell.
            if (spell != 0 && !Managers.SpellLevelFlags.OnItsLines(limites.Flags, caster.CellId, cell))
            {
                Program.LogDebug($"[Fight] Spell {spell}: cell {cell} is off its lines from {caster.CellId}.");
                await refused(CastRefusal.OffItsLines(limites.Flags));
                return;
            }

            // And it must SEE the cell when its level says so (CastTestLos), the weapon always: the
            // client never offers a cell behind a wall or a fighter, and nothing here stopped a
            // jwh that asked for one -- a driven JondoBot, the harness, a forged message cast
            // straight through walls. A 289 on the spell switches the test off (Epílogo, unarmed).
            bool needsSight = spell == 0 || (limites.Flags & Managers.SpellLevelFlags.CastTestLos) != 0;
            if (needsSight && cell != caster.CellId
                && !Managers.SpellModifiers.Holds(caster, spell, Jondo.Unity.World.Fights.SpellAspect.LineOfSightOff, fight.RoundNumber)
                && !BoardOf(fight).Sees(caster.CellId, cell))
            {
                Program.LogDebug($"[Fight] Spell {spell}: cell {cell} is out of sight from {caster.CellId}.");
                await refused(CastRefusal.OutOfSight);
                return;
            }
            // And not through a prison's wall, unless its level goes through them (FightPrisons):
            // the client offers no such cell (FightState.wmx).
            if (!Managers.FightPrisons.MayCast(fight, spell, grade, caster.CellId, cell))
            {
                Program.LogDebug($"[Fight] Spell {spell}: a prison's wall stands between {caster.CellId} and {cell}.");
                await refused(CastRefusal.OutOfSight);
                return;
            }
            if (cost <= 0) cost = DefaultCastCost;
            // The spell's own modifiers of its AP cost: 285 takes off, 296 adds -- the weapon's too, a
            // trial's «Las armas tienen: -1 PA».
            cost = Managers.SpellModifiers.ApCost(caster, spell, cost, fight.RoundNumber);
            if (cost > caster.CurrentAP)
            {
                Program.LogDebug($"[Fight] Spell {spell} costs {cost} AP and {caster.Id} has {caster.CurrentAP}.");
                await refused(CastRefusal.NoPoints(caster.CurrentAP, cost));
                return;
            }

            // The level's condition on the caster's states, and the states that keep him from
            // casting at all (preventsSpellCast): a carrying Pandawa throws and does nothing else,
            // «excepto los que le permiten lanzar a la entidad». Only the monsters' and the
            // JondoBots' casts asked this; a player's went through whatever he carried.
            // Not a player's domestication spell: it asks for one of the net states (HS=7105|7106|7107|
            // 7114) that the client's initial spell 32711 puts on the net's wearer, and nothing here
            // casts it, so the capture net «Arrête-la si tu peux» asks for could never be used. The net
            // being worn is what lets him cast it (RideCapture.MayCast: once a fight). Only those
            // net states are taken as held: the rest of the condition, and a state that keeps him
            // from casting at all, still count.
            var treat = OsatopiaSeason.TreatSpell(spell);
            if (treat != null && (cell != caster.CellId || cost != 1))
            {
                await refused(CastRefusal.CellNotValid);
                return;
            }
            // State 5012 describes this trainer's most recent dead Altered. It
            // isn't a persistent buff and the client-only display row can't grant it.
            bool leash = spell==27644 && trainerGrade>0 && OsatopiaDeck.Active;
            var fallen = leash ? OsatopiaDeck.LastFallen(fight.Muertos,caster.Id) : null;
            if (leash && (fallen==null || !OsatopiaDeck.HasRoom(fight.Todos,caster.Id,fallen.MonsterId,
                    OsatopiaDeck.IsSpecies)))
            {
                await refused(CastRefusal.NotNow);
                return;
            }
            bool netCast = owner != null && Managers.RideCapture.IsDomestication(spell)
                           && Managers.RideCapture.SpellOfEquippedNet(owner) == spell;
            Func<int, bool>? netStates = leash ? state => state==5012 : treat != null
                ? state => state == (treat.Kroma ? 5161 : 5118)
                : netCast
                ? state => Managers.SpellCriteria.Requires(Managers.SpellCriteria.Of(spell, grade), state)
                : null;
            if (spell != 0 && !Managers.SpellCriteria.Allows(caster, spell, grade, netStates))
            {
                Program.LogDebug($"[Fight] Spell {spell} is not for the caster's states now " +
                                 $"(condition \"{Managers.SpellCriteria.Of(spell, grade)}\", states {string.Join(",", caster.Buffs.Estados)}).");
                await refused(CastRefusal.NotNow);
                return;
            }

            // Aimed at a portal that is on, the spell comes out of the network's last portal and
            // lands where the caster's aim leads from there (FightPortals.cs): whoever stands THERE
            // is its target, and what the cell has to be is judged there too.
            var proyeccion = spell != 0
                ? Projection(fight, caster, cell, Managers.SpellEffects.De(spell, grade), limites.Flags)
                : null;
            if (proyeccion is { } alOtroLado)
            {
                Program.LogDebug($"[Portal] {caster.Id} casts {spell} at the portal on {cell}: through " +
                                 $"{string.Join(", ", alOtroLado.Chain.Select(p => p.Id))}, it lands on {alOtroLado.Cell}.");
                bool seeing = needsSight && !Managers.SpellModifiers.Holds(caster, spell,
                    Jondo.Unity.World.Fights.SpellAspect.LineOfSightOff, fight.RoundNumber);
                if (RefusedBeyondThePortals(fight, alOtroLado.Chain, alOtroLado.Cell, seeing) is { } beyond)
                {
                    Program.LogDebug($"[Fight] Spell {spell}: beyond the portals, cell {alOtroLado.Cell} takes no cast.");
                    await refused(beyond);
                    return;
                }
                cell = alOtroLado.Cell;
            }

            // Portal, Errancia and Exilio want a cell with no portal on it, wherever they land. The
            // client offers none, and cast anyway they spent their AP and laid nothing.
            if ((limites.Flags & Managers.SpellLevelFlags.NeedCellWithoutPortal) != 0 && fight.Portales.At(cell) != null)
            {
                Program.LogDebug($"[Fight] Spell {spell} wants a cell without a portal and cell {cell} has one.");
                await refused(CastRefusal.CellTaken);
                return;
            }

            // Nor a trap on a cell a trap already holds: «solo en las casillas libres», says the
            // Sram's sheet, and the portals' and the runes' «sin trampas» read the same. Laid
            // there, two traps stood one on top of the other.
            if (LaysATrap(spell, grade) && TrapCells(fight, null).Contains(cell))
            {
                Program.LogDebug($"[Fight] Spell {spell} lays a trap and cell {cell} already holds one.");
                await refused(CastRefusal.CellTaken);
                return;
            }

            var victim = VictimAt(fight, caster, cell);

            // What the cell has to be. Imantación wants somebody on it ("ocupada"), Tymadura
            // wants it empty ("libre"); cast on the wrong kind of cell, the client would not
            // even have offered it, and the server must not do the work either. A modifier
            // switches either (314/297 occupied, 299 free).
            var (needFree, needTaken) = Managers.SpellModifiers.Cells(caster, spell, limites.NeedFreeCell,
                                                                      limites.NeedTakenCell, fight.RoundNumber);
            if (needTaken && victim == null && !EmptyCellCasts.ContainsKey(spell))
            {
                Program.LogDebug($"[Fight] Spell {spell} wants an occupied cell and cell {cell} is empty.");
                await refused(CastRefusal.CellNotValid);
                return;
            }
            if (needFree && victim != null)
            {
                Program.LogDebug($"[Fight] Spell {spell} wants a free cell and on cell {cell} there is {victim.Id}.");
                await refused(CastRefusal.CellTaken);
                return;
            }
            long aQuien = victim?.Id ?? 0;
            var sharedCasts = Managers.SharedCasts.For(fight, spell);
            if (sharedCasts != null && !sharedCasts.Allowed(fight.RoundNumber, caster.TeamId, spell, aQuien))
            {
                Program.LogDebug($"[Fight] Global cast limit reached for spell {spell} on team {caster.TeamId}.");
                await refused(CastRefusal.NotNow);
                return;
            }

            // What prevents casting it again. None of this existed: any spell could be repeated
            // while action points were left, and 35 of the Cra's 44 have a per-turn cap, 13 a
            // per-target cap and 9 rounds of cooldown.
            if (caster.Recarga.TryGetValue(spell, out int leFalta) && leFalta > 0)
            {
                Program.LogDebug($"[Fight] Spell {spell} still has {leFalta} round(s) " +
                                 $"of cooldown; it is not cast.");
                await refused(CastRefusal.NotNow);
                // His client offered it: what it knows of the waits is old.
                if (ClientPlaying(caster) is { } his) await his.SendAsync(WaitsInThisRound(fight, caster));
                return;
            }

            caster.LanzadosEsteTurno.TryGetValue(spell, out int esteTurno);
            int porTurno = Managers.SpellModifiers.CastsPerTurn(caster, spell, limites.PorTurno, fight.RoundNumber);
            if (porTurno > 0 && esteTurno >= porTurno)
            {
                Program.LogDebug($"[Fight] Spell {spell} has already been cast {esteTurno} " +
                                 $"time(s) this turn, and the cap is {porTurno}.");
                await refused(CastRefusal.NotNow);
                return;
            }

            // The per-target cap is counted against whoever is on the aimed cell. AREA spells,
            // which touch several, count short here: the engine's list of those affected would be
            // needed, and that is not hooked up yet.
            caster.LanzadosPorObjetivo.TryGetValue((spell, aQuien), out int sobreEse);
            int porObjetivo = Managers.SpellModifiers.CastsPerTarget(caster, spell, limites.PorObjetivo, fight.RoundNumber);
            if (aQuien != 0 && porObjetivo > 0 && sobreEse >= porObjetivo)
            {
                Program.LogDebug($"[Fight] Spell {spell} has already been cast {sobreEse} " +
                                 $"time(s) on {aQuien}, and the cap is {porObjetivo}.");
                await refused(CastRefusal.NotNow);
                return;
            }

            // Is it a critical? It is rolled once per cast, against the sum of what the spell
            // brings and what the character carries. In the database, Flecha Helada has ten critical
            // of its own, and the Cra carries 47; the client draws 57% in its tooltip, which is
            // exactly the sum. Before, this was nailed to "false" and not a single critical came out,
            // not even by chance.
            // The EQUIPMENT's critical was lost entirely: a zero was passed as the base, so only the
            // spell's and the buffs' counted. The log said it out loud: «20 % = 20 of the spell + 0
            // of the character», with a character wearing 16. There is no risk of counting it twice:
            // CriticalBonus is only the equipment and Buffs.De(18) only the buffs.
            int probabilidadCritico = limites.CriticoPropio +
                ConBonos(caster, CriticoCaracteristica, caster.CriticalBonus, fight.RoundNumber) +
                Managers.SpellModifiers.Critical(caster, spell, fight.RoundNumber);
            bool critico = AlwaysCritical.ContainsKey(caster.Id) || TirarCritico(probabilidadCritico);
            bool sramBonusAtRoll = critico && caster.Buffs.ActiveSpells.Any(h => h.Hechizo == SramCriticalBonus);
            if (critico)
            {
                Program.LogDebug($"[Fight] CRITICAL! with spell {spell} " +
                                 $"({probabilidadCritico}% = {limites.CriticoPropio} from the spell + " +
                                 $"{ConBonos(caster, CriticoCaracteristica, 0, fight.RoundNumber)} from the character).");
            }

            // ONE DRAW FOR THE WHOLE CAST: Bumerán Pérfido steals in one element and boosts
            // that element's characteristic, out of the same throw of the dice. Drawn before the
            // capacity is weighed: Invocación de Arakne summons the Arakne (80%) OR the Arakne
            // Mayor (20%), and counted both, one summon of capacity 1 was refused with none out.
            if ((form != null || leash) && (!MapGeometry.IsValid(cell) || !PisableEnCombate(fight,cell) ||
                TodosLosCombatientes(fight).Any(f => f != null && f.IsAlive && f.Occupies(cell))))
            {
                await refused(CastRefusal.CellTaken);
                return;
            }
            var tirada = spell != 0 && form == null && treat == null ? Managers.EffectEngine.EfectosSorteados(spell, grade, critico) : null;

            // The capacity refusal and AP mutation stay in one tested operation. Previously the
            // capacity guard ran much later, when the effect was applied and AP was already gone.
            IEnumerable<SpellEffect> castEffects = tirada ?? (IEnumerable<SpellEffect>)Array.Empty<SpellEffect>();
            if (!await TryPayCastCostAsync(
                    fight, caster, castEffects, cost,
                    controller.SendAsync, cell))
            {
                return;
            }

            if (treat != null && !await OsatopiaSeason.FeedAsync(fight,caster,treat))
            {
                caster.CurrentAP += cost;
                await refused(CastRefusal.NotNow);
                return;
            }
            sharedCasts?.Record(fight.RoundNumber, caster.TeamId, spell, aQuien);
            caster.LanzadosEsteTurno[spell] = esteTurno + 1;
            // He spent AP (CAP): Rey del Silencio's "792 on A" waits on its bearer doing so.
            if (cost > 0) await DispararAsync(stream, fight, caster, "CAP");
            // A capture net's spell spends the net and marks the wild rides it reaches (RideCapture).
            if (owner != null && Managers.RideCapture.IsDomestication(spell))
                await Managers.RideCapture.CastAsync(owner, fight, caster, spell, cell);
            if (aQuien != 0) caster.LanzadosPorObjetivo[(spell, aQuien)] = sobreEse + 1;
            // Casting gives an invisible one away: his enemies see where the spell came from.
            if (Managers.MonsterTactics.IsInvisible(caster)) caster.LastSeenCell = caster.CellId;

            // Versatile (do not repeat an action) and the two about finishing off before changing target.
            await ChallengeWatcher.CastAsync(fight, caster, spell, victim,
                                             esteTurno + 1);
            await ChallengeWatcher.MidSpecialForbiddenSpellCastAsync(fight, caster, spell);
            int intervalo = Managers.SpellModifiers.CastInterval(caster, spell, limites.Intervalo, fight.RoundNumber);
            if (intervalo > 0) caster.Recarga[spell] = intervalo;
            // Each ally whose wait it set is told, as the cooldown effects tell their bearer (jxc).
            foreach (var ally in ApplyGlobalCooldown(fight, caster, spell, limites.GlobalCooldown, intervalo))
            {
                var hisSession = ClientPlaying(ally);
                if (hisSession != null)
                    await hisSession.SendAsync(WaitsInThisRound(fight, ally));
            }
            // And the last cast his side had of a spell it shares: the client does not count those.
            if (sharedCasts != null && Managers.SharedCasts.SpentBy(fight, caster.TeamId).Contains(spell))
                foreach (var one in fight.TurnOrder.Where(f => f.TeamId == caster.TeamId && f.IsAlive && SharesInThisRound(fight, f, spell)).ToList())
                    if (ClientPlaying(one) is { } hisClient) await hisClient.SendAsync(WaitsInThisRound(fight, one));

            // A dream spell with charges spends one: its effect 4004, "Consomme #3 ressource de
            // songe". The dream's bar is told at once, the last charge taking the spell off it.
            if (dreamOfTheSpell != null && Managers.DreamSpells.HasCharges(spell)
                && Managers.DreamSpells.Consume(dreamOfTheSpell, spell))
            {
                DreamHandler.Persist(dreamOfTheSpell);
                await DreamHandler.SendStateToOwnerAsync(dreamOfTheSpell);
            }

            await ATodosAsync(fight, new Game.SequenceStartEvent(spell == 0 ? Game.SequenceType.Weapon : Game.SequenceType.Spell));

            // A weapon's blow always counts its hits this turn (f4 f2, 1 or 2 in every capture); a
            // punch counts nothing.
            int armaDelGolpe = weapon.Template;
            await CastToAllAsync(fight, caster, spell, spellLevel, armaDelGolpe, chained: false,
                CombatActions.Cast(caster.Id, aQuien, cell, spell, spellLevel, critico,
                    targetCount: porObjetivo > 0 ? sobreEse + 1 : 0,
                    turnCount: porTurno > 0 || armaDelGolpe != 0 ? esteTurno + 1 : 0,
                    weapon: armaDelGolpe, noTarget: victim == null, portals: proyeccion?.Chain.Select(p => p.Id).ToArray()));

            // The sheet goes in its own sequence, as in the capture, not loose in the middle.
            await ATodosAsync(fight, new Game.SequenceStartEvent(Game.SequenceType.Triggered));
            await FichaATodosAsync(fight, caster.Id,
                (ActionPointsCharacteristic, (long)caster.CurrentAP, 0L, 0L));
            await ATodosAsync(fight, new Game.SequenceEndEvent(fight.SiguienteAccion(), caster.Id));

            await ATodosAsync(fight, CombatActions.Points(caster.Id, Network.FightProtocol.SpentActionPoints, caster.Id, -cost));
            var cuenta = StatisticsBehind(fight, caster);
            int daboAntes = cuenta?.OwnDamage ?? 0;
            if (cuenta != null) cuenta.ActionPointsSpent += cost;

            // Cast on an empty cell, what it does there and no more: the Turbine pulls and evolves
            // without its cross of fire (EmptyCellCasts).
            if (victim == null && tirada != null && EmptyCellCasts.TryGetValue(spell, out var notOnEmpty))
                tirada = tirada.Where(row => !notOnEmpty.Contains(row.EffectId)).ToList();

            // Through a portal the cast says so to its masks' R and r, and its damage and healing
            // grow with the network it crossed.
            int castFrom = caster.CellId;
            bool unseenBefore = Managers.MonsterTactics.IsInvisible(caster);
            if (proyeccion is { } throughThePortals) fight.Project(caster.Id, throughThePortals.Chain, cell);
            else fight.EndProjection();
            fight.CastLanded = spell != 0 ? new FightInstance.CastSnapshot(caster.Id, spell, CellsOfEverybody(fight)) : null;
            try
            {
                if (treat != null)
                {
                    caster.CurrentAP += cost;
                    await ATodosAsync(fight, CombatActions.Points(caster.Id,111,caster.Id,cost));
                    Console.WriteLine($"[Osatopia] Treat refund {cost} AP, now {caster.CurrentAP}.");
                }
                else if (leash)
                {
                    await ResucitarAsync(stream, fight, caster, spell, grade, 1034, 100, cell,
                        elCaido: fallen, altered: true);
                }
                else if (form != null && variant != null)
                {
                    var summoned = await InvocarAsync(stream, fight, caster, form.Monster, variant.Grade, cell, altered: variant);
                    if (summoned != null)
                    {
                        caster.Buffs.PonerEstado(form.At(caster.Level).Lock);
                        Console.WriteLine($"[Osatopia] Spell {spell} grade {grade} creature {form.Monster} form {variant.Grade} controlled {summoned.ControlledBy(caster.Id)} abilities {summoned.HechizosDeInvocado.Count} AP left {caster.CurrentAP}.");
                    }
                }
                else if (await DebugSpellAsync(stream, fight, caster, spell, victim, cell))
                {
                    // The arena resolved the spell. Still settle the cast, turn and rewards below.
                }
                else if (Managers.ForgelanceCombat.Is(caster) && spell != 0)
                {
                    // The Forgelance's retrieval and script actions precede its damage in the captures.
                    await AplicarEfectosAsync(stream, fight, caster, spell, grade, victim,
                        Managers.EffectEngine.AlLanzar, cell, critico, tirada, orderedForgelance: true);
                }
                else
                {
                    await CastEffectsAsync(stream, fight, caster, spell, grade, victim, cell, critico, tirada, weapon);

                    // A weapon's own: what its hit does besides the damage.
                    if (weapon.Data != null) await WeaponSideLinesAsync(stream, fight, caster, victim, cell, critico, weapon.Data);
                }
            }
            finally
            {
                fight.EndProjection();
                fight.CastLanded = null;
            }

            await GivenAwayAsync(fight, caster, castFrom, unseenBefore);

            // Cast through a portal (PST): the Selatrop's passive gives him its +2% after every one,
            // behind what the spell did -- Extinción's capture, frame 13.
            if (proyeccion != null && caster.IsAlive)
                await DispararAsync(stream, fight, caster, Managers.EffectEngine.AlProyectarPorUnPortal);

            // A critical hit (CC) is what the Zurcarák's Buena Estrella and Destino wait on --
            // "si el objetivo realiza un golpe crítico" -- on whoever landed it.
            if (critico && caster.IsAlive)
                await CriticalHitAsync(stream, fight, caster, sramBonusAtRoll);

            // The AP that bought damage, for the "per AP" of the end screen.
            if (cuenta != null && cuenta.OwnDamage > daboAntes) cuenta.ActionPointsOnDamage += cost;

            int cierre = fight.SiguienteAccion();
            await ATodosAsync(fight, new Game.SequenceEndEvent(cierre, caster.Id));

            Program.LogDebug($"[Fight] Casts spell {spell} (grade {grade}, level row {spellLevel}) at cell " +
                             $"{cell} for {cost} AP; {caster.CurrentAP} left.");

            if (await EffectEndedTheFightAsync(stream, fight)) return;
            if (await CheckFightOverAsync(stream, fight, cierre)) return;
            if (spell == WithdrawSpell) await OfferWithdrawalAsync(controller, fight);

            if (await TurnOfTheDeadPassesAsync(controller, fight)) return;

            // A chess piece's move: on its cell, it is placed (GuildRaidEfedra).
            await Managers.GuildRaidEfedra.AfterCastAsync(stream, fight, caster);

            // "Hace pasar de turno" (1031): the turn ends right behind the cast, as the jyt of
            // the Tymadura capture does, with the illusions already placed.
            if (fight.EndTurnRequested)
            {
                fight.EndTurnRequested = false;
                await PassTurnAsync(controller, fight);
            }
        }

        /// <summary>
        /// The grade a summon is born at: the die side of the row that summons it, "Invoca: #1"
        /// with the template in the die and the grade beside it.
        /// </summary>
        /// <remarks>
        /// It was the summoning spell's grade, and the two part more often than not. Conquista is
        /// grade 2 and summons the Yopuka strategist at grade 1, the only one whose
        /// startingSpellId is its spell: born at 2, the strategist had no spell, and so neither
        /// its damage return nor the 141 that kills the strategist already on the board -- "solo
        /// puede haber un único estratega yopuka por equipo". Over the 482 summons of the
        /// captures with their row, the wire carries the die side in 473 and the spell's grade
        /// against it in 9, which are the Osamodas' four creatures whose rows ask for grade 2
        /// of templates that only have a grade 1 (see <see cref="Managers.Summons.De"/>).
        /// </remarks>
        private static int GradoDeLaInvocacion(Managers.Outcome c, int hechizo, int grado)
        {
            if (c.Efecto != null && c.Efecto.DiceSide > 0) return c.Efecto.DiceSide;
            return (c.HechizoOrigen, c.NivelOrigen) == (hechizo, grado) ? grado : c.NivelOrigen;
        }

        /// <summary>
        /// Brings a summon onto the board: a Cra beacon, a glyph, a trap.
        ///
        /// It is not a buff, it is a FIGHTER. It is handed a negative identifier, its sheet is built
        /// from the creature's template, it is put on the summoner's side and it enters the turn order.
        /// And its behaviour is not written here: it comes from its grade's <c>startingSpellId</c>,
        /// which is a spell full of 792 triggers -- "at the start of my turn cast my grade 2" --, the
        /// same machinery as the dofus attitudes. That is why the Survival Beacon heals itself and the
        /// Tactical one pushes by itself without a line written about either.
        /// </summary>
        /// <summary>A creature brought onto the board by a fighter, as its summon, at a cell or the nearest free one.</summary>
        internal static Task<Fighter> SummonAsync(NetworkStream stream, FightInstance fight, Fighter summoner,
                                                  int template, int grade, int cell)
            => InvocarAsync(stream, fight, summoner, template, grade, cell);

        /// <summary>
        /// A summon made one of its side's own: it counts for the fight's end and plays in the order by
        /// its initiative, the list sent again.
        /// </summary>
        internal static async Task PromoteSummonAsync(NetworkStream stream, FightInstance fight, Fighter summon)
        {
            if (summon == null || !summon.EsInvocado) return;
            summon.Invocador = 0;
            fight.RebuildTurnOrderKeepingCurrent();
            await ReenviarLaListaAsync(stream, fight);
        }

        /// <summary>A fighter moved to a cell, or the free one nearest it, as a teleport the board sees.</summary>
        internal static async Task TeleportNearAsync(FightInstance fight, Fighter who, int cell)
        {
            int to = Occupied(fight, cell) ? CasillaLibreCerca(fight, cell) : cell;
            if (to < 0 || to == who.CellId) return;
            who.MoverA(to);
            CarriedFollows(fight, who);
            await ATodosAsync(fight, CombatActions.Teleport(who.Id, who.Id, to));
        }

        /// <summary>A fighter healed up to his whole life, as a heal of the author's.</summary>
        internal static async Task HealFullyAsync(NetworkStream stream, FightInstance fight, Fighter who, Fighter author)
        {
            int missing = who.MaxHP - who.CurrentHP;
            if (missing <= 0 || !who.IsAlive) return;
            who.CurrentHP = who.MaxHP;
            await ATodosAsync(fight, CombatActions.Heal(author.Id, missing, who.Id));
            await RefrescarLaVidaAsync(stream, fight, who, author);
        }

        /// <summary>What a spell left on a fighter, taken off, each row's end told to the board.</summary>
        internal static async Task RemoveSpellRowsAsync(FightInstance fight, Fighter who, int spell)
        {
            foreach (var row in who.Buffs.QuitarDelHechizo(spell))
                await ATodosAsync(fight, new Game.FightEffectRemovedEvent(who.Id, row.Numero));
        }

        /// <summary>
        /// Puts a summon's spells on their grade's InitialCooldown, the wait they are born with.
        /// </summary>
        internal static void SpellsBornWaiting(Fighter summon)
        {
            foreach (var (spell, grade) in summon.HechizosDeInvocado)
            {
                int wait = BornWaiting(spell, Math.Max(1, grade));
                if (wait > 0) summon.Recarga[spell] = wait;
            }
        }

        /// <summary>The wait that says a spell can be cast once and never again: 63 rounds, a whole fight.</summary>
        private const int OncePerFight = 63;

        /// <summary>
        /// How many rounds a monster's spell is born waiting: its grade's InitialCooldown, except for
        /// a spell that locks itself for the rest of the fight when cast (1045 on itself, 63 rounds)
        /// and is born with that same wait. The lock is the once-a-fight rule and is only worth
        /// something if the first cast is possible: Darkli Moon's four totem spells (298 to 301)
        /// were all born at 63 and so none came out -- the real Darkli summons all four over the fight.
        /// Not when another grade of the same spell lifts that lock (1045 on it below 63): then the
        /// monster's own script says when the spell is free, and the born wait is that script's lock.
        /// Darkli's 302 frees one totem per turn by casting its grade 1 («1045 to 0»); born free as
        /// well, his first wave had one totem too many, cast on his first two turns.
        /// </summary>
        internal static int BornWaiting(int spell, int grade)
        {
            int wait = LimitesDeGrado(spell, grade).EsperaInicial;
            if (wait < OncePerFight) return wait;
            bool SetsItsWait(int g, Func<int, bool> to) => Managers.SpellEffects.De(spell, g).Any(
                e => e.EffectId == Managers.EffectEngine.RecargaFijada && e.DiceNum == spell && to(e.Value));
            if (!SetsItsWait(grade, v => v >= OncePerFight)) return wait;
            for (int other = 1; Managers.SpellEffects.De(spell, other).Count > 0; other++)
                if (other != grade && SetsItsWait(other, v => v < wait)) return wait;
            return 0;
        }

        private static async Task<Fighter> InvocarAsync(NetworkStream stream, FightInstance fight,
                                               Fighter quienInvoca, int plantilla, int grado,
                                               int celdaApuntada,
                                               int efectoQueInvoca = Network.FightProtocol.Invoca,
                                               int windFragmentLife = 0,
                                               OsatopiaDeck.Choice? altered = null)
        {
            // The Ritual has five fixed arm positions. A player on the rune
            // controls the arms and an existing arm is boosted there. Neither
            // case may also create a duplicate in an adjacent free cell.
            if (quienInvoca.MonsterId == 6654 && plantilla == 6689
                && fight.Todos.Any(f => f.IsAlive && f.CellId == celdaApuntada))
                return null;

            // Jeanne already faces the authored hostile elemental in her cave.
            // Her native opening must not add an unrelated allied family.
            if (Managers.WindElemental.InitialElementalAlreadyPlaced(fight, quienInvoca, plantilla))
                return null;

            var receta = Managers.Summons.De(plantilla, grado);
            if (receta == null)
            {
                Program.LogDebug($"[Fight] There is no template {plantilla} grade {grado}; nothing is summoned.");
                return null;
            }

            // A summon that summons once it has fallen does so in its owner's name: Jamamutación
            // "mata al jamajam para reemplazarlo por la invocación osamodas del invocador", and the
            // creature came out as the dead jamajam's, nobody's.
            if (quienInvoca.EsInvocado && !quienInvoca.IsAlive && fight.Buscar(quienInvoca.Invocador) is { IsAlive: true } dueno)
                quienInvoca = dueno;

            // The Treasure summons each of its chests once (Managers.TreasureFight).
            if (Managers.TreasureFight.AlreadyOut(fight, quienInvoca, plantilla))
            {
                Program.LogDebug($"[Fight] Chest {plantilla} already stands; the Treasure summons it no more.");
                return null;
            }

            // A replacement can still summon: its recall runs before this effect is applied.
            if (plantilla == Managers.ForgelanceCombat.Lance && Managers.ForgelanceCombat.Is(quienInvoca)
                && Managers.ForgelanceCombat.OwnLance(fight, quienInvoca) != null)
            {
                Program.LogDebug($"[Fight] Fighter {quienInvoca.Id} still has an Immortal Lance on the board.");
                return null;
            }

            // Bombs answer to their own cap and to nothing else: they cost no capacity, so the
            // check below would never stop them however many were already out.
            if (EsBomba(plantilla) &&
                ActiveBombCount(fight, quienInvoca) >= MaxBombsOnBoard)
            {
                Program.LogDebug($"[Fight] Fighter {quienInvoca.Id} already has {MaxBombsOnBoard} " +
                                 $"bomb(s) on the board; template {plantilla} was not summoned.");
                return null;
            }

            // Keep a defensive check for delayed or chained summon effects. Immediate casts have
            // already crossed the preflight in CastAsync, before paying AP.
            int limit = SummonLimitFor(quienInvoca, fight.RoundNumber);
            int active = UsedSummonCapacity(fight, quienInvoca);
            if (limit > 0 && receta.SummonCost > 0 && active + receta.SummonCost > limit)
            {
                // Delayed effects can fire during somebody else's turn. Only a character's own
                // capacity warrants a warning, delivered to the client playing that character.
                if (!quienInvoca.IsMonster && !quienInvoca.EsInvocado && !quienInvoca.IsCompanion && !quienInvoca.IsBot
                    && ClientPlaying(quienInvoca) is { } recipient && StillParticipating(recipient, PlayerOf(quienInvoca), fight))
                    await SendSummonLimitWarningAsync(recipient.SendAsync, limit);

                Program.LogDebug($"[Fight] Fighter {quienInvoca.Id} already controls {active} " +
                                 $"summon(s), at capacity {limit}; template {plantilla} was not summoned.");
                return null;
            }

            // Whoever is dying on the aimed cell leaves it: what his death summons takes his
            // place -- a Sadida's doll turns back into its tree where it stood, «se volverán a
            // convertir en árbol cuando mueran». Counted there, the tree came out next door.
            int deseada = celdaApuntada >= 0 ? celdaApuntada : quienInvoca.CellId;
            bool soloElQueMuere = MapGeometry.IsValid(deseada) && PisableEnCombate(fight, deseada)
                                  && TodosLosCombatientes(fight).Where(f => f != null && f.IsAlive && f.Occupies(deseada)).All(f => f.Muriendo);
            int celda = soloElQueMuere ? deseada : CasillaLibreCerca(fight, deseada);
            if (celda < 0)
            {
                Program.LogDebug($"[Fight] There is no free place to summon {plantilla}.");
                return null;
            }

            var invocado = new Fighter
            {
                Id = fight.SiguienteIdDeInvocado(),
                Name = $"invocado {plantilla}",
                CellId = celda,
                IsMonster = true,
                MonsterId = plantilla,
                SummonCost = receta.SummonCost,
                Look = receta.Look,

                // AND THE BONE, which nothing was filling in. A summon carried its look STRING
                // and no bone number, so every packet built out of MonsterLook came out as
                // f3 { f2 = 3 } with nothing to draw -- which is exactly what a bomb growing
                // looked like on the wire: "1a06 1003 2a02be01", the scale on its own and no
                // f3 in sight. The real one is "1a08 1003 189a0c 2a0169": bone 1562, scale 105.
                //
                // The number is the one already resolved for the summon packet: what the look
                // string names between its braces, not what that number points at.
                LookBoneId = receta.PlantillaDelAspecto,
                HechizoPropio = receta.HechizoPropio,
            };
            invocado.Otras[Fighter.CaracteristicaDeErosion] = Fighter.ErosionBase;

            // Its grade, points, resistances, life and characteristics, which it went without:
            // every summon hit with its spells' bare dice. See Summons.Characteristics.
            // And whether it gets a turn, and with what: the Survival Beacon plays -- it heals
            // itself -- and the Tactical one does not, it only reacts to what happens around it;
            // that is why in the captures the first plays and the second does not appear even once
            // in the carousel.
            Managers.Summons.Characteristics(invocado, receta, quienInvoca);
            if (altered != null)
                PreparePlayerAltered(invocado, quienInvoca, altered, OsatopiaSeason.SpellBonus(quienInvoca.Id));
            if (windFragmentLife > 0)
            {
                // These fragments become independent monsters, not summons. The
                // native Jeanne-mediated chain is replaced by the local death split.
                invocado.GradeIndex = Math.Max(0, receta.Grado - 1);
                invocado.MaxHP = invocado.CurrentHP = windFragmentLife;
                invocado.HechizoPropio = 0;
            }

            // The spells it is born waiting on, as a placed monster's are: their grade's
            // InitialCooldown. The Hamrack's Bandazo (682) waits 4 and blows up on its 4th turn;
            // without the wait it was cast on the first and the Hamrack died before anyone could
            // use it.
            SpellsBornWaiting(invocado);

            // In a dream, its people's summons fight with its bonuses too: "Les compagnons et les
            // invocations profiteront également de ces bonus".
            if (quienInvoca.TeamId == FightInstance.Azules && DreamHandler.DreamOf(fight) is { } dreamOfTheSummoner)
                Managers.Dreams.ApplyTo(invocado, dreamOfTheSummoner);

            // And a trial's rules on it: FONSOCAC's life for the monsters' summons, NILEZAFF's spell for all.
            if (DreamHandler.DreamOf(fight) is { } dreamOfTheFight)
                Managers.Dreams.AsTrialWants(invocado, dreamOfTheFight, EsDelBandoDeLosMonstruos(fight, quienInvoca));

            fight.Invocar(invocado, quienInvoca);
            await ChallengeWatcher.AreaSummonedAsync(fight, quienInvoca, invocado);

            await ATodosAsync(fight, SummonEvent(fight, quienInvoca, invocado, efectoQueInvoca, receta.Grado));

            // And after it, the list of fighters again: it is what registers the summon in the
            // client and puts it in the carousel.
            await ReenviarLaListaAsync(stream, fight);

            // And its spells to whoever plays it: an empty jxc and a jyy of its own, in the
            // owner's socket only. Measured on the Tymobot and on the Osamodas' animals: the
            // jyy carries the summon in f3 and the owner in f4, the spells at their grades,
            // and no melee entry. Without it the owner's client has nothing to cast with when
            // the summon's turn comes.
            // And a summon of his with steps but no spell gets them too, the bar empty: the
            // Xelor's Cómplice, "jxc f4=-5" and "jyy f3=-5 f4=owner" in its capture. Without
            // them the owner's client did not take it in hand, and its turn ran its fifteen
            // seconds out with nobody able to move it or pass it.
            if (invocado.JuegaTurno && !invocado.PlaysOnItsOwn)
            {
                // A controlled ally's summon goes to the same client as the ally.
                long jugador = PlayerOf(quienInvoca);
                await ACadaUnoAsync(fight, async sesion =>
                {
                    if (sesion.State.CharacterId != jugador) return;
                    await sesion.SendAsync(SpellCooldowns(invocado.Id, invocado));
                    await sesion.SendAsync(SummonContext(invocado, jugador));
                    await SendEverySpellModifiersAsync(sesion.SendAsync, fight,
                                                       invocado, receta.Hechizos.Select(h => h.Spell));
                });
            }

            Program.LogDebug($"[Fight] {quienInvoca.Id} summons template {plantilla} grade " +
                             $"{receta.Grado} as {invocado.Id} on cell {celda} with " +
                             $"{invocado.MaxHP} life and spell {receta.HechizoPropio}.");

            // Its spell becomes its attitude, and it is cast on the spot so that its triggers and
            // its countdown are in place.
            if (windFragmentLife == 0 && receta.HechizoPropio != 0 && EsDelBandoDeLosMonstruos(fight, quienInvoca))
            {
                // A monster's summon brings its spell as a monster does: cast, its rows armed.
                invocado.Conducta = (receta.HechizoPropio, receta.GradoDelHechizoPropio);
                await LanzarLaConductaAsync(stream, fight, invocado);
            }
            else if (windFragmentLife == 0 && receta.HechizoPropio != 0)
            {
                // From this round: what it waits on with a delay counts its turns from here.
                invocado.Buffs.PonerActitud(receta.HechizoPropio,
                    grado: receta.GradoDelHechizoPropio,
                    givenInRound: fight.RoundNumber);
                await AplicarEfectosAsync(stream, fight, invocado, receta.HechizoPropio,
                                          receta.GradoDelHechizoPropio,
                                          invocado, Managers.EffectEngine.AlLanzar, celda, armar: false);
            }

            // And in Osavora it carries the scene's season, as everybody there does: the season's
            // spell put it on every fighter («a,A») when the fight began, before this one was
            // there. The Bzzeggs the Kabombz lay need it: their 31031 casts 31032 when they die, and
            // its rows cast nothing unless the egg carries a season, so no egg killed by the
            // Bzzegg Supervisor ever burst and his phase two never came.
            await LaTemporadaParaElQueLlegaAsync(fight, invocado);

            // And if it is a bomb, it is born at Combo I. One, not two: measured in «tymador-explobomba
            // resiliente», where the three bombs get ONE combo the round they come out and TWO
            // every round after. And that one comes out of its own spell: Encendimiento's
            // 1017 hands La Astucia del Tymador back to its summoner, whose 792 casts the
            // ladder on the bomb -- "20577 by the Rogue, 20497 by the bomb, state 2484" at the
            // birth of every bomb in the sismobomba capture, nothing more. Giving it another
            // one here on top, as was done before the chain resolved, had every bomb born at
            // II. The rung is only given by hand when the chain left the bomb without one.
            if (EsBomba(plantilla))
            {
                if (Managers.Combo.LevelOf(invocado) == 0)
                {
                    await UnComboAsync(stream, fight, quienInvoca, invocado);
                }
                Program.LogDebug($"[Combo] Bomb {invocado.Id} is born at level " +
                                 $"{Managers.Combo.LevelOf(invocado)}.");
            }

            // And if a wall went up with it, let it be seen.
            await ReconciliarLosMurosAsync(stream, fight);
            if (plantilla == Managers.ForgelanceCombat.Lance && Managers.ForgelanceCombat.Is(quienInvoca))
                await SyncForgelanceProximityAsync(stream, fight);
            return invocado;
        }

        /// <summary>
        /// A double (180) put on the board by the engine, told as "sram-doble" has it: the jwe 180
        /// with the owner's look, name and level (frame 16), the list again (jzu, 17), and to
        /// the owner alone an empty jxc (18) and a jyy with no spell in it (31) -- it walks and
        /// does not attack, and it is his to play.
        /// </summary>
        private static async Task AnunciarElDobleAsync(NetworkStream stream, FightInstance fight,
                                                       Fighter dueno, Fighter doble)
        {
            await ATodosAsync(fight, SummonEvent(fight, dueno, doble, FightProtocol.InvocaUnDoble, 0, isDouble: true));
            await ReenviarLaListaAsync(stream, fight);
            await ACadaUnoAsync(fight, async sesion =>
            {
                // A hero's double goes to the client that plays the hero, as any summon of his.
                if (sesion.State.CharacterId != PlayerOf(dueno)) return;
                await sesion.SendAsync(SpellCooldowns(doble.Id, doble));
                await sesion.SendAsync(SummonContext(doble, PlayerOf(dueno)));
            });
            Program.LogDebug($"[Combat] {dueno.Id} summons its double {doble.Id} on cell {doble.CellId} " +
                             $"with {doble.MaxHP} life, {doble.MaxAP} AP and {doble.MaxMP} MP.");
        }

        /// <summary>
        /// The jwe 300 of a spell set off by another. A summon's carries two f4 -- itself and
        /// its summoner -- and no f8, the shape of the bomb's ladder casts in "tymador-explobomba
        /// resiliente" (frames 262 and 264); a person's carries the ordinary cast block.
        /// </summary>
        /// <param name="celda">
        /// The cell the chained cast was aimed at when it was resolved, or minus one for the
        /// target's cell now.
        /// </param>
        private static async Task AnunciarElEncadenadoAsync(FightInstance fight, Fighter quien,
                                                            Fighter sobre, int hechizo, int grado, int celda = -1)
        {
            var limites = LimitesDeGrado(hechizo, Math.Max(1, grado));
            if (limites.LevelId <= 0) return;

            // A chained cast carries no f8: 18,526 of the casts in the class captures that no
            // jwh asked for have none, against 3,171 of 3,171 asked for that have it -- the 737
            // left are the casts a fight or a monster makes of its own, not chained ones.
            if (quien.EsInvocado)
                await ATodosAsync(fight, CombatActions.Cast(quien.Id, quien.Id, quien.CellId, hechizo, limites.LevelId,
                    false, chained: true, summoner: quien.Invocador));
            else await CastToAllAsync(fight, quien, hechizo, limites.LevelId, 0, chained: true,
                CombatActions.Cast(quien.Id, sobre.Id, celda >= 0 ? celda : sobre.CellId, hechizo, limites.LevelId, false, chained: true));
        }

        /// <summary>
        /// One combo on one bomb: the cast, the rung, and the bomb growing.
        /// </summary>
        /// <remarks>
        /// The ladder alone was never enough. The server climbed it right -- the log says so, and
        /// our jxm for the rung is byte for byte the real one -- but on screen the bomb stayed on
        /// Combo I and stayed the same size, because the two things the client actually redraws
        /// off were missing:
        ///
        ///   1. THE BOMB CASTING ON ITSELF. Measured in "tymador-explobomba resiliente": one
        ///      jwe f14 = 300 naming 20497 per combo granted (frames 108, 247, 262, 423, 441...),
        ///      and, when the rung moves, a second one naming the grade of 20500 that pays for it
        ///      (250, 264, 425, 443...).
        ///   2. THE LOOK. A jwe f14 = 149 with a bigger scale, at the tail of the step (259, 283,
        ///      439, 462...). See <see cref="Managers.Combo.SizeOf"/> for where the number comes
        ///      from -- it is derived from the 1060 buffs, not a table.
        /// </remarks>
        private static async Task UnComboAsync(NetworkStream stream, FightInstance fight,
                                               Fighter dueno, Fighter bomba)
        {
            int antes = Managers.Combo.LevelOf(bomba);
            int tamanoAntes = Managers.Combo.SizeOf(bomba, fight.RoundNumber);

            var escalera = LimitesDeGrado(Managers.Combo.LadderSpell, 1);
            if (escalera.LevelId > 0)
            {
                await ATodosAsync(fight, CombatActions.Cast(bomba.Id, bomba.Id, bomba.CellId, Managers.Combo.LadderSpell, escalera.LevelId, false, chained: true, summoner: dueno.Id));
            }

            await AplicarEfectosAsync(stream, fight, bomba, Managers.Combo.LadderSpell, 1,
                                      bomba, Managers.EffectEngine.AlLanzar, bomba.CellId);

            // The 20500 behind the rung, and the look, go out from AplicarEfectosAsync itself
            // now: every chained cast is announced there, and every cast that moves a bomb's
            // size redraws it.
            _ = antes; _ = tamanoAntes;
        }

        /// <summary>
        /// What raises each bomb's combo at the start of its Rogue's turn. Measured --
        /// "tymador-explobomba resiliente", three bombs over eight rounds, two each every round
        /// after the one they are born in -- and dealt by his class passive, whose 20577 carries
        /// exactly two ladder casts.
        /// </summary>
        internal const int CombosPorTurno = 2;

        /// <summary>
        /// One's cooldowns, for the jxc. ALL the ones ever set are named, even those already at zero:
        /// it is what the real server does, whose jxc keeps listing the same spells round after round
        /// with a zero next to them.
        /// </summary>
        /// <summary>
        /// For the test harness (ControlApiTest.cs): a fighter's turn as it began -- every point
        /// back, every spell ready again, each told to the board -- and the other side whole again.
        /// </summary>
        internal static async Task FreshTurnAsync(NetworkStream stream, FightInstance fight, Fighter who, bool keepBoard = false,
                                                  bool withoutSummons = false)
            => await InASequenceAsync(fight, who.Id, async () =>
            {
                if (withoutSummons) await DismissSummonsAsync(stream, fight, who);
                await FreshTurnStepsAsync(stream, fight, who, keepBoard);
            });

        /// <summary>
        /// For the test harness: the fighter's summons taken off the board as the engine takes off
        /// any that die -- told dead, their rows and states gone with them -- so that a scenario
        /// starts from none (a Tymador's three bombs, an Osamodas's creatures).
        /// </summary>
        private static async Task DismissSummonsAsync(NetworkStream stream, FightInstance fight, Fighter who,
                                                      Func<Fighter, bool> which = null)
        {
            var mine = TodosLosCombatientes(fight).Where(f => f.EsInvocado && f.IsAlive && f.Invocador == who.Id
                                                             && (which == null || which(f))).ToList();
            foreach (var summon in mine)
            {
                // Its own "on dying" first, as any death runs it: the Forgelance's lance gives its
                // owner back Armado that way (Lanza Mortal, 23279), a bomb does nothing.
                await AlMorirAsync(stream, fight, summon, who);
                if (!summon.IsAlive) continue;
                summon.CurrentHP = 0;
                await FallsAsync(stream, fight, who.Id, summon);
                await CaenSusInvocadosAsync(stream, fight, summon);
            }
            if (mine.Count > 0)
            {
                fight.RebuildTurnOrderOnFighterDeath();
                await ReenviarLaListaAsync(stream, fight);
            }
        }

        /// <summary>
        /// Work told to the board inside a sequence of its own (jto ... jwi): the client plays a
        /// fight's actions only inside one, and a lone teleport or heal was never drawn.
        /// </summary>
        internal static async Task InASequenceAsync(FightInstance fight, long author, Func<Task> work)
        {
            await ATodosAsync(fight, new Game.SequenceStartEvent(Game.SequenceType.Triggered));
            await work();
            await ATodosAsync(fight, new Game.SequenceEndEvent(fight.SiguienteAccion(), author));
        }

        /// <summary>
        /// For the test harness: one fighter struck down as a blow strikes down -- its "on dying"
        /// first (a Sadida's doll turns back into its tree), told dead, its summons with it.
        /// </summary>
        internal static Task TestKillAsync(NetworkStream stream, FightInstance fight, Fighter victim, Fighter killer)
            => DefeatAsync(stream, fight, victim, killer);

        // A scripted instant defeat still runs death triggers, removes summons and updates the turn order.
        internal static async Task DefeatAsync(NetworkStream stream, FightInstance fight, Fighter victim, Fighter killer)
        {
            await InASequenceAsync(fight, killer.Id, async () =>
            {
                if (!await AlMorirAsync(stream, fight, victim, killer) || !victim.IsAlive) return;
                victim.CurrentHP = 0;
                await FallsAsync(stream, fight, killer.Id, victim);
                await CaenSusInvocadosAsync(stream, fight, victim);
            });
            fight.RebuildTurnOrderOnFighterDeath();
            await ReenviarLaListaAsync(stream, fight);
            await AlMatarAsync(stream, fight, killer, victim);
        }

        /// <summary>
        /// For the test harness, after a kill: the fight ends if a side has nobody left, and a
        /// fighter killed in its own turn passes it. Without this a rehearsal whose last fighters
        /// were struck down stayed "Ongoing" with nobody to play, and its characters could not
        /// leave it.
        /// </summary>
        internal static async Task<bool> TestSettleAfterAKillAsync(GameSession session, FightInstance fight)
        {
            if (await CheckFightOverAsync(session.Stream, fight)) return true;
            await TurnOfTheDeadPassesAsync(session, fight);
            return false;
        }

        /// <summary>
        /// For the test harness: every fighter down to a share of his life, told as a blow the
        /// board sees -- a heal tried on a board at full life shows nothing.
        /// </summary>
        internal static async Task TestHurtAsync(NetworkStream stream, FightInstance fight, int percent)
        {
            await InASequenceAsync(fight, fight.CurrentFighter?.Id ?? 0, async () =>
            {
                foreach (var f in fight.Todos.Where(x => x.IsAlive).ToList())
                {
                    int target = Math.Max(1, f.MaxHP * percent / 100);
                    int amount = f.CurrentHP - target;
                    if (amount <= 0) continue;
                    f.CurrentHP = target;
                    await ATodosAsync(fight, CombatActions.PushDamage(f.Id, f.Id, amount));
                    await RefrescarLaVidaAsync(stream, fight, f, f);
                }
            });
        }

        /// <summary>«Coloca una runa»: a Huppermage's rune on the ground.</summary>
        private const int RunaDelSuelo = 2022;

        /// <summary>For the test harness: the fighters whose every cast is critical (an item's "on a critical" trigger to provoke).</summary>
        internal static readonly System.Collections.Concurrent.ConcurrentDictionary<long, bool> AlwaysCritical = new();

        internal enum ForceWinResult { Started, NoFight, NotOngoing, AlreadyEnding, NoLivingAlly }

        /// <summary>Force the current participant's side to win under the fight's turn lock.</summary>
        internal static async Task<ForceWinResult> ForceWinAsync(GameSession session, NetworkStream stream)
        {
            var state = session.State;
            if (!session.IsAuthenticated || !session.IsInWorld || !state.IsInFight || state.SpectatingFightId != 0)
                return ForceWinResult.NoFight;
            long characterId = session.CharacterId;
            var fight = FightById(state.FightId);
            if (fight == null) return ForceWinResult.NoFight;

            var result = ForceWinResult.NoFight;
            await InTurnAsync(fight, async () =>
            {
                if (!session.IsInWorld || !state.IsInFight || state.FightId != fight.FightId
                    || session.CharacterId != characterId || FightById(fight.FightId) != fight
                    || !IsParticipant(fight, characterId)) return;
                if (fight.FinPendiente != 0) { result = ForceWinResult.AlreadyEnding; return; }
                if (fight.State != FightState.Ongoing || fight.CurrentFighter == null)
                {
                    result = ForceWinResult.NotOngoing;
                    return;
                }
                int team = fight.EquipoDe(characterId);
                if (!fight.SigueVivo(team)) { result = ForceWinResult.NoLivingAlly; return; }
                using var context = SessionContext.Push(session);
                PararElReloj(fight);
                await FinishTeamAsync(stream, fight, team, skipWaves: true);
                result = ForceWinResult.Started;
            });
            return result;
        }

        /// <summary>For the test harness: finish the given team's current wave.</summary>
        internal static async Task TestFinishAsync(NetworkStream stream, FightInstance fight, int winners)
            => await FinishTeamAsync(stream, fight, winners, skipWaves: false);

        private static async Task FinishTeamAsync(NetworkStream stream, FightInstance fight, int winners, bool skipWaves)
        {
            // Inside a sequence: a death told outside one is a NullReference in the client (its
            // fight sequence handler has nothing open to put it in).
            await InASequenceAsync(fight, fight.CurrentFighter?.Id ?? 0, async () =>
            {
                foreach (var loser in fight.Todos.Where(f => f.IsAlive && f.TeamId != winners
                             && (skipWaves || !f.EsInvocado)).ToList())
                {
                    if (!loser.IsAlive) continue;
                    loser.CurrentHP = 0;
                    await FallsAsync(stream, fight, loser.Id, loser);
                    await CaenSusInvocadosAsync(stream, fight, loser);
                }
            });
            fight.RebuildTurnOrderOnFighterDeath();
            await CheckFightOverAsync(stream, fight, skipWaves: skipWaves);
        }

        internal static async Task IvoryRangeAsync(FightInstance fight, Fighter who)
        {
            if(who.Id!=fight.OpenerId || !who.IsAlive || fight.Reglas is not Managers.IvoryTrial trial
                || !trial.InCircle(who.CellId))return;
            if(trial.Penalty is { } current && who.Buffs.Puestos.Contains(current))
            {
                current.CaducaEnRonda=fight.RoundNumber+2;
                current.CaeAlAcabarSuTurno=false;
                return;
            }
            var row=who.Buffs.Poner(new Buff
            {
                EffectId=116,Caracteristica=19,Cuanto=-2,Quien=who.Id,
                Disparador=Managers.EffectEngine.AlLanzar,CaducaEnRonda=fight.RoundNumber+2,
                EmpiezaEnRonda=fight.RoundNumber,CountsHisTurnThisRound=false,
            },fight.SiguienteEmbrujo);
            trial.Penalty=row;
            var (family,boost)=DatabaseManager.EffectFamily(row.EffectId);
            await InASequenceAsync(fight, who.Id, () => ATodosAsync(fight, CombatActions.Buff(
                who.Id, who.Id,row.Numero,row.EffectId,row.EffectUid,2,0,
                0,0,row.Disparador,row.CaducaEnRonda,0,Network.FightProtocol.FamiliaDelEmbrujo(row.EffectId,family,boost),1,false)));
        }

        /// <summary>
        /// A state on a fighter as a spell's 950 leaves it, its row told to the board: for the test
        /// harness, and for the scene's season on whoever comes in late. A negative count of rounds
        /// is for the whole fight.
        /// </summary>
        internal static async Task GiveStateAsync(FightInstance fight, Fighter who, int state, int rounds)
        {
            var row = who.Buffs.Poner(new Buff
            {
                EffectId = Jondo.Unity.World.Combat.EffectSupport.AddState, Estado = state, Cuanto = state, Quien = who.Id,
                Disparador = Managers.EffectEngine.AlLanzar, CaducaEnRonda = rounds < 0 ? -1 : fight.RoundNumber + rounds,
                EmpiezaEnRonda = fight.RoundNumber,
            }, fight.SiguienteEmbrujo);
            who.Buffs.PonerEstado(state);
            var (categoria, boost) = DatabaseManager.EffectFamily(row.EffectId);
            await InASequenceAsync(fight, who.Id, () => ATodosAsync(fight, CombatActions.Buff(
                who.Id, who.Id, row.Numero, row.EffectId, row.EffectUid, state, 0,
                0, 0, row.Disparador, row.CaducaEnRonda, 0, Network.FightProtocol.FamiliaDelEmbrujo(row.EffectId, categoria, boost), 1, false)));
            Program.LogDebug($"[Fight] State {state} on {who.Id} until round {row.CaducaEnRonda}.");
        }

        /// <summary>For the harness's refreshes: the rows every fighter held the first time the fight was refreshed.</summary>
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<FightInstance, Dictionary<long, List<Buff>>> RowsAtTheStart = new();

        /// <summary>For the harness's refreshes: the hooks every fighter held the first time the fight was refreshed.</summary>
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<FightInstance, Dictionary<long, List<Jondo.Unity.World.Fights.Buffs.ActiveSpell>>> HooksAtTheStart = new();

        /// <summary>For the harness's refreshes: who stood in whose halo the first time the fight was refreshed.</summary>
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<FightInstance, HashSet<(int Halo, long Caster, long Inside)>> InsideAtTheStart = new();

        /// <summary>
        /// Whether a spell at a grade is one of a fighter's attitudes at the grade he holds it
        /// (Buffs.GradoDeActitud): the rows and hooks of it a clean board keeps.
        /// </summary>
        private static bool AttitudeAtItsGrade(Fighter fighter, int spell, int grade)
            => fighter.Buffs.Actitudes.Contains(spell) && Math.Max(1, grade) == fighter.Buffs.GradoDeActitud(spell);

        private static async Task FreshTurnStepsAsync(NetworkStream stream, FightInstance fight, Fighter who, bool keepBoard)
        {
            // A clean board: what earlier spells left -- effects, states, a range moved, marks on
            // the ground -- would judge the next spell by the last one's doing. Unless the board
            // is kept on purpose, for the spells that answer to it.
            // The rows of the fighters' attitudes stay: a class passive's, the initial spells', a
            // summon's own spell's -- rules of the fight, not what a spell left. Wiped, the Xelor
            // lost the telefrag states his passive gives (24941) and his syncro never grew. And so
            // do the rows the fight started with, which the passives' chains leave under their
            // children's names: the Pandawa's Sobrio is 24037's, cast by La Jarrita de Pandawa.
            // An attitude's rows at the grade he holds it, though, not at its other grades: those
            // are cast by what happened since -- a counter coming to a value, a spell that hands
            // something over, a portal gone through -- and are what a spell left. The Beliade's
            // passive (33268) answers her belaura's size (counter 33276) with its grade 2, the
            // shape and state 7289 at size 1, and Discordia hands the belaura over through its
            // grades 3 and 5, switching hers off (404) with states 7277 and 7434. The counter's
            // sum went with the board and those stayed: a belaura of size 1 with the counter back
            // at 2, or one switched off, and every spell that asks for either refused or short of
            // its belaura rows. Those of the start stay whatever their grade, as before.
            var atTheStart = RowsAtTheStart.GetValue(fight, f => f.Todos.ToDictionary(x => x.Id, x => x.Buffs.Puestos.ToList()));
            var hooksAtTheStart = HooksAtTheStart.GetValue(fight, f => f.Todos.ToDictionary(x => x.Id, x => x.Buffs.ActiveSpells.ToList()));
            var insideAtTheStart = InsideAtTheStart.GetValue(fight, f => f.InsideHalos.ToHashSet());
            // Whoever is carried is set down beside his carrier, as a throw: a Pandawa left
            // carrying by an earlier try can cast nothing but his throws.
            if (!keepBoard)
                foreach (var carrier in fight.Todos.Where(f => f.IsAlive && f.Carrying != 0).ToList())
                {
                    var carried = fight.Buscar(carrier.Carrying);
                    int down = MapGeometry.GetNeighbors(carrier.CellId).Where(c => !Occupied(fight, c) && MapGeometry.IsValid(c)
                                                                                  && (MapManager.GetFightWalkable(fight)?.Contains(c) ?? true))
                                          .DefaultIfEmpty(-1).First();
                    if (carried == null || down < 0) continue;
                    var states = CarryLink.PutDown(carrier, carried);
                    carried.MoverA(down);
                    await ATodosAsync(fight, CombatActions.Throw(carrier.Id, carried.Id, down));
                    await CarryRowsGoneAsync(fight, states);
                }
            // A clean board is the fight's start, when no Forgelance has his lance out: one an
            // earlier try left goes as a death takes it -- its "on dying" gives him back Armado --,
            // or the Armado restored below stands beside a lance on the ground, every throw is
            // let through and its lance refused ("still has an Immortal Lance on the board").
            if (!keepBoard)
                foreach (var owner in fight.Todos.Where(f => f.IsAlive && Managers.ForgelanceCombat.Is(f)).ToList())
                    await DismissSummonsAsync(stream, fight, owner, f => f.MonsterId == Managers.ForgelanceCombat.Lance);
            if (!keepBoard)
            foreach (var fighter in fight.Todos.Where(f => f.IsAlive).ToList())
            {
                var started = atTheStart.TryGetValue(fighter.Id, out var his) ? his : new List<Buff>();
                // And what an earlier try left waiting on a trigger goes with its rows: Pacto
                // Bestial's "on summoning" sacrificed every creature the summons' tries brought
                // out after it. The attitudes' and the start's stay, as their rows do.
                var hooked = hooksAtTheStart.TryGetValue(fighter.Id, out var hisHooks) ? hisHooks : new List<Jondo.Unity.World.Fights.Buffs.ActiveSpell>();
                fighter.Buffs.ActiveSpells.RemoveAll(h => !AttitudeAtItsGrade(fighter, h.Hechizo, h.Grado) && !hooked.Contains(h));
                // A bomb left on the board keeps its combo -- its rung's state, the rung's % and
                // size, the tier's look --: what it is, not what a spell left. Wiped, it stood
                // on with no rung and no «Combo I» drawn over it.
                bool bomb = fighter.EsInvocado && EsBomba(fighter.MonsterId);
                foreach (var row in fighter.Buffs.Puestos.Where(r => !AttitudeAtItsGrade(fighter, r.HechizoOrigen, r.NivelOrigen) && !started.Contains(r)
                                                                     && !(bomb && Managers.Combo.HoldsTheCombo(r.HechizoOrigen))).ToList())
                    if (fighter.Buffs.QuitarFila(row))
                        await ATodosAsync(fight, new Game.FightEffectRemovedEvent(fighter.Id, row.Numero));
                // And what he started with and a spell took off -- Tranka's Borracho putting the
                // Pandawa's Sobrio away -- back as it was: a clean board is the fight's start.
                foreach (var row in started.Where(r => !fighter.Buffs.Puestos.Contains(r) && (r.CaducaEnRonda < 0 || r.CaducaEnRonda >= fight.RoundNumber)))
                {
                    fighter.Buffs.Restaurar(row);
                    var (categoria, boost) = DatabaseManager.EffectFamily(row.EffectId);
                    // As the row was first told: the effect's value and dice -- a state's number is
                    // its value, and a row told without one broke the client's description of it.
                    await ATodosAsync(fight, CombatActions.Buff(
                        fighter.Id, row.Quien, row.Numero, row.EffectId, row.EffectUid, row.Valor != 0 || row.Dado != 0 ? row.Valor : row.Estado != 0 ? row.Estado : row.Cuanto, row.Dado,
                        row.Cara, row.HechizoOrigen, row.Disparador, row.CaducaEnRonda, row.Dispellable, Network.FightProtocol.FamiliaDelEmbrujo(row.EffectId, categoria, boost), row.NivelOrigen, row.Critico));
                }
            }
            foreach (var mark in keepBoard ? new List<Glifo>() : fight.Glifos.ToList())
            {
                fight.Glifos.Remove(mark);
                await MarcaQuitadaAsync(fight, mark);
            }
            // And who stands in whose halo as at the start, as the rows coming in gave him are:
            // whoever came in since lost them with the board, whoever went out has them back.
            // Then as everybody stands now (client 3.8; nothing on a board without halos): a
            // belaura switched back on is come into again, with what its enter spell gives.
            if (!keepBoard)
            {
                fight.InsideHalos.Clear();
                fight.InsideHalos.UnionWith(insideAtTheStart);
                await SyncHalosAsync(stream, fight);
            }
            // The character whole again too: between turns the Puchs hit back.
            await HealFullyAsync(stream, fight, who, who);
            int ap = who.MaxAP - who.CurrentAP, mp = who.MaxMP - who.CurrentMP;
            who.CurrentAP = who.MaxAP;
            who.CurrentMP = who.MaxMP;
            if (ap > 0) await ATodosAsync(fight, CombatActions.Points(who.Id, 111, who.Id, Math.Abs(ap)));
            if (mp > 0) await ATodosAsync(fight, CombatActions.Points(who.Id, 128, who.Id, Math.Abs(mp)));
            // Room for every summon the class has: a bare test character holds one, and the
            // Osamodas' grown creatures take two places each (summonCost 2).
            who.Otras[CaracteristicaDeInvocaciones] = Math.Max(who.Otra(CaracteristicaDeInvocaciones), 30);
            foreach (int spell in who.Recarga.Keys.ToList()) who.Recarga[spell] = 0;
            who.LanzadosEsteTurno.Clear();
            who.LanzadosPorObjetivo.Clear();
            await SessionContext.Current.SendAsync(SpellCooldowns(who.Id, who));
            foreach (var other in fight.Todos.Where(f => f.TeamId != who.TeamId && f.IsAlive).ToList())
            {
                await HealFullyAsync(stream, fight, other, other);
                // Points to lose: a Puch has none, and a spell that takes AP or MP had nothing to take.
                int gainAp = Math.Max(6, other.MaxAP) - other.CurrentAP, gainMp = Math.Max(3, other.MaxMP) - other.CurrentMP;
                other.MaxAP = Math.Max(6, other.MaxAP);
                other.MaxMP = Math.Max(3, other.MaxMP);
                other.CurrentAP = other.MaxAP;
                other.CurrentMP = other.MaxMP;
                if (gainAp > 0) await ATodosAsync(fight, CombatActions.Points(other.Id, 111, other.Id, Math.Abs(gainAp)));
                if (gainMp > 0) await ATodosAsync(fight, CombatActions.Points(other.Id, 128, other.Id, Math.Abs(gainMp)));
            }
            // The fighters' sheets again: points given to a fighter outside its turn do not move
            // what the client shows of it (its panel kept a Puch's 0 AP and -1 MP), and the client
            // rebuilds each fighter's info from a jxb.
            await ATodosAsync(fight, LiveBoard(fight));
        }

        private static IEnumerable<(int Spell, int Rounds)> RecargasDe(Fighter? quien)
        {
            if (quien == null) yield break;
            foreach (var par in quien.Recarga) yield return (par.Key, par.Value);
        }

        /// <summary>
        /// Leaves the spell noted on whoever carries it, if it still has something to do.
        ///
        /// "Something to do" is having effects with a trigger other than "on cast". It is noted until
        /// the round in which the longest-lasting buff it put expires, which is what decides how long
        /// the spell stays alive.
        /// </summary>
        /// <remarks>
        /// The chained spells hook too, each at its own grade: Furor's cast leaves nothing of
        /// 13156 to fire later, it is 28604 at grade 3 -- reached through two 1160s -- that
        /// carries the "1160 under TE" of the decay, and the capture registers that row on the
        /// Yopuka (jxm 38, trigger TE, activation the round after). Read off the root spell
        /// alone, the decay never existed. A hook is put on whoever the spell left a row on, for
        /// as long as its longest row, from the round of the cast.
        /// </remarks>
        /// <param name="incluirElPropio">Whether the spell fired itself is hooked, or only what it chained.</param>
        /// <param name="critico">Whether the cast was critical: the hook fires with the critical lists.</param>
        /// <param name="throughPortal">Whether the cast went through portals: the hook's rows go off as its rows would.</param>
        /// <param name="offATrigger">Whether this ran off a trigger: each occurrence hooks once more, up to the spell's cap.</param>
        /// <param name="inItsCastersTurn">
        /// Whether the cast is made in its caster's own turn. Only then does a hook of its rows' own
        /// duration last up to his turn in its last round
        /// (<see cref="Jondo.Unity.World.Fights.Buffs.ActiveSpell.FallsAtItsCastersTurn"/>): a
        /// reaction in somebody else's turn falls at its last round's start, as before, which
        /// is where a buff of the same reaction, shortened by <see cref="AguantaSuTurno"/>, is gone
        /// too -- the Kílerat's poison on a hit, three ticks and not four.
        /// </param>
        /// <param name="afterItsCastersTurn">
        /// Whether the cast is made in somebody else's turn after the caster has played this round.
        /// A buff of such a cast is held through his next turn (<see cref="AguantaSuTurno"/>), and so
        /// is a hook of its rows' own duration
        /// (<see cref="Jondo.Unity.World.Fights.Buffs.ActiveSpell.HeldThroughItsCastersTurn"/>).
        /// </param>
        /// <param name="ofAnAura">
        /// Whether a monster's aura casts it: its «no limit» rows wait for as long as their bearer
        /// stands in it, as leaving it takes them back (<see cref="FueraDelAuraAsync"/>). The curse of
        /// Crâ's glyph (7205 grade 2, «792 under EON342, trigger duration 63») gave them to the next
        /// round, and an elemental swapped onto it a turn earlier never ended the arrow's row.
        /// </param>
        /// <summary>
        /// Whether a row a behaviour's hook set off listens for its own trigger rounds rather than
        /// for good: the behaviour's rows are the monster's for the whole fight, but a spell one of
        /// them casts when it goes off says how long it lasts. Pushed or pulled, the Royal
        /// Pingwin casts 2610, «786 under D, trigger duration 1» -- whoever hits him is healed by
        /// the blow until his next turn. Kept for good, one push in round one healed every later
        /// blow of the fight.
        /// </summary>
        private static bool CountsItsRoundsOffATrigger(Managers.SpellEffect fila, bool offATrigger)
            => offATrigger && fila != null && Managers.EffectEngine.CountsItsTriggerRounds(fila);

        internal static void EngancharLoPendiente(List<Managers.Outcome> consecuencias,
                                                  int hechizo, int grado, long lanzador, int ronda,
                                                  bool incluirElPropio = true, bool critico = false,
                                                  bool conducta = false, bool throughPortal = false,
                                                  bool offATrigger = false, int celda = -1,
                                                  bool inItsCastersTurn = true, bool afterItsCastersTurn = false,
                                                  bool ofAnAura = false)
        {
            // Off a trigger, every occurrence is a cast of its own, and what it hooks piles up to
            // the spell's maxStack (-1: no cap) once per bearer: Remanencia's "por cada PM que
            // utilice" hooks 30846 at grade 2 on every step, and five steps walked are five
            // returns at the end of the turn. Refreshed instead, the five were one.
            var apilados = new HashSet<(Fighter, int)>();
            int ApilarHasta(Fighter quien, int cual, int enGrado)
            {
                if (!offATrigger || !apilados.Add((quien, cual))) return 0;
                var filas = Managers.SpellEffects.De(cual, enGrado);
                return filas.Count > 0 ? filas[0].MaxStack : 0;
            }

            // A monster spell's rows armed by the engine, one hook per bearer, caster and spell,
            // holding just those rows. The behaviour spell's rows are the monster's for good, and
            // so are those of the spells it chains: the Princesa's Aura (32010, chained by her
            // starting spell) waits on her every turn start, not on the next one alone.
            foreach (var grupo in consecuencias.Where(c => c.FilaArmada && c.Sobre != null)
                                               .GroupBy(c => (c.Sobre, c.HechizoOrigen, c.NivelOrigen, Quien: c.Caster?.Id ?? lanzador)))
            {
                bool deConducta = conducta;
                int hasta = ronda + 1;
                // The latest round a row's own duration reaches: a hook lasting just that falls as
                // that row would as a buff, at its caster's turn start in that round.
                int byOwnDuration = -1;
                // The latest round a row's delay and its trigger rounds reach. Its delay is counted in
                // rounds from the cast, whoever's turn it came in: what it waits for is already
                // its due, and a hook lasting just that is not held through its caster's next turn
                // as the rows of a cast after his turn are. 33170 g2, the end of Zuhul's Ébène
                // rupture, is «792 33357-2 under TB, delay 1, trigger duration 1» -- the cycle
                // starting again with the Matrix --; the rupture ends when the second Vestige dies,
                // in a player's turn after Zuhul's. Held through his turn of the round after next,
                // the hook went off at that turn start too, and the Matrix came twice in a row (the
                // live summit fight, rounds 7 and 8): a second square laid while the first stood.
                int byADelay = -1;
                bool alternating =grupo.Any(c => Managers.EffectEngine.IsAnAlternatingHook(c.Caster, grupo.Key.HechizoOrigen, grupo.Key.NivelOrigen, c.Efecto));
                foreach (var c in grupo)
                {
                    // The row of an alternating clock that casts the next spell waits as a buff of
                    // its own; it does not stretch the hook that answers the blows.
                    if (alternating && c.Efecto is { Delay: > 0 }) continue;
                    int suya = Managers.EffectEngine.CaducidadDeLaFila(c.Efecto, ronda,
                                                                       deConducta && !CountsItsRoundsOffATrigger(c.Efecto, offATrigger)
                                                                       && !Managers.EffectEngine.IsAnAlternatingHook(c.Caster, grupo.Key.HechizoOrigen, grupo.Key.NivelOrigen, c.Efecto));
                    if (ofAnAura && grupo.Key.HechizoOrigen == hechizo && grupo.Key.NivelOrigen == grado
                        && Managers.EffectEngine.WaitsWithNoLimit(c.Efecto)) suya = -1;
                    if (suya < 0) { hasta = -1; break; }
                    // A monster row with no duration of its own and a delay waits for its round:
                    // Solar's Zenith (9437, cast by Aurora's hook) casts Twilight three turns later,
                    // "792 9438 under TB, delay 3". Held for the round after the cast only, the hook
                    // fell first, and he stayed in Zenith, invulnerable, for the rest of the fight.
                    if (c.Efecto is { Duration: 0, Delay: > 0 } delayed)
                    {
                        int waited = ronda + delayed.Delay
                                     + (Managers.EffectEngine.CountsItsTriggerRounds(delayed) ? delayed.TriggerDuration : 1);
                        suya = Math.Max(suya, waited);
                        byADelay = Math.Max(byADelay, waited);
                    }
                    hasta = Math.Max(hasta, suya);
                    // A row's trigger duration is a duration of its own too, when it is a real count
                    // and the row is on its caster: the Sacurador's Tact, cast in his turn, is «when I
                    // am hit, Tica» until his next turn. Falling at the round's start, it was off
                    // before any enemy played. Not a row put on somebody else: a Blop's projection
                    // poison on one still to play burns on his turn this round and on no later one.
                    if (c.Efecto != null && (c.Efecto.Duration > 0
                                             || (Managers.EffectEngine.CountsItsTriggerRounds(c.Efecto)
                                                 && grupo.Key.Sobre.Id == grupo.Key.Quien)))
                        byOwnDuration = Math.Max(byOwnDuration, suya);
                    if (!alternating && c.HookUntil is { } targetTurn) hasta = Math.Max(hasta, targetTurn);
                }
                // And for as long as what the same cast left on that bearer, as a player spell's
                // hook lives: Master Cuerbok's Caparazón de Alas puts its look, -12 AP and -5 MP on
                // him for two turns, and its rows with no duration of their own -- 400 returned
                // when hit, its grade 2 cast at the start of his turn -- went with the round of
                // the cast, so his next turn under the shell hurt nobody (Dofus pour les noobs:
                // «quand il commence son tour sous l'effet de ce sort, il inflige 135 de dégâts»).
                // Those rows fall at their caster's turn start too, and so does a hook lasting as
                // they do: Aguja's poison lasts as its 2328, and the second tick was lost on an
                // enemy who plays before the Xelor.
                int byTheRowsLeft = -1;
                bool rowsForGood = false;
                foreach (var c in consecuencias)
                {
                    if (c.Buff == null || c.Sobre != grupo.Key.Sobre || c.HechizoOrigen != grupo.Key.HechizoOrigen
                        || c.NivelOrigen != grupo.Key.NivelOrigen) continue;
                    if (c.Buff.CaducaEnRonda < 0) { rowsForGood = true; continue; }
                    byTheRowsLeft = Math.Max(byTheRowsLeft, c.Buff.CaducaEnRonda);
                }
                // A hook that is only there to take the spell's own rows off lasts as they do, for good
                // when they have no end: Vertigo's three rows (32176) are -1s, and their "406 32176 under
                // EOFF8" fell a round after the lift. Whoever was carried longer kept its -50% for the
                // rest of the fight.
                if (rowsForGood && grupo.All(c => Managers.EffectEngine.TakesItsOwnSpellOff(c.Efecto, grupo.Key.HechizoOrigen))) hasta = -1;

                // A behaviour's spell cast again and again by its hooks: King Dazahk's Impatience
                // (10346) casts its grade 3 at each of his turn starts, and only at its third level
                // (state 695) does that grade do anything -- MP, damage and state 697 for two rounds,
                // and 10347 armed under M and PMD on "C,*E695". The same cast takes 695 off (406 on
                // 10332), so a hook for good, reading the mask again when he was pushed, never went
                // off, and nothing could get under his resistances. A cast whose conditions held
                // and that left rows for some rounds hooks for as long as they last, its mask taken
                // as it was; a later cast that did nothing does not stretch that hook for good.
                // Only a cast off a hook: the behaviour's own first cast is for good whatever it
                // leaves for a round. Funoroshi's 16760 puts 1883 on him until round two, and every
                // turn-end hook of his -- the barrels' black glyphs -- fell with it.
                var yaArmado = grupo.Key.Sobre.Buffs.ActiveSpells.FirstOrDefault(
                    e => e.Filas != null && e.Hechizo == grupo.Key.HechizoOrigen && e.Grado == grupo.Key.NivelOrigen
                         && e.Lanzador == grupo.Key.Quien);
                if (deConducta && offATrigger && hasta < 0
                    && grupo.All(c => c.Efecto != null && c.Efecto.Duration == 0
                                      && !Managers.EffectEngine.WaitsForeverOnDeath(c.Efecto)))
                {
                    bool held = grupo.All(c => c.CasterConditionsHeld);
                    if (!held && yaArmado is { CaducaEnRonda: >= 0 }) continue;
                    if (held && byTheRowsLeft >= 0)
                    {
                        hasta = Math.Max(ronda + 1, byTheRowsLeft);
                        foreach (var c in grupo)
                            if (c.HookUntil is { } targetTurn) hasta = Math.Max(hasta, targetTurn);
                        if (yaArmado is { CaducaEnRonda: < 0 }) yaArmado.CaducaEnRonda = hasta;
                    }
                }
                if (hasta >= 0 && !alternating) hasta = Math.Max(hasta, byTheRowsLeft);
                // Ilyzaelle's return casts 25127 at grade 2. Unlike the immunity
                // for one turn, this row must still hear TR25124 when her second
                // life threshold breaks. The threshold itself is spent once.
                if (grupo.Key.Sobre.MonsterId == 4967 && grupo.Key.Quien == grupo.Key.Sobre.Id
                    && grupo.Key.HechizoOrigen == 25127 && grupo.Key.NivelOrigen == 2
                    && grupo.Any(c => c.Efecto?.Triggers == "TR25124"
                                      && Managers.EffectEngine.WaitsWithNoLimit(c.Efecto)))
                    hasta = -1;
                // Taken off again later in the same cast: the rows are armed once the cast is
                // done, so a 406 on that spell further down -- from a child, by somebody else --
                // found nothing to take. The Bworker's Hunt (8676) gives him 3 MP at his next
                // turn start and casts its grade 2 back from every enemy at his side, whose 406
                // takes the Hunt away: at their contact he does not get the MP.
                int lastRow = consecuencias.FindLastIndex(c => grupo.Contains(c));
                if (consecuencias.Skip(lastRow + 1).Any(c => c.Sobre == grupo.Key.Sobre && TakesTheSpellAway(c, grupo.Key.HechizoOrigen)))
                    continue;
                // A hook for some rounds goes off without the caster's states in its masks
                // (WithoutCasterStates): they are judged now, and a row whose states did not hold
                // is not armed. The Crocantería boss's 12291 arms 12292 at the grade of the element
                // he was hit with, each grade summoning its pepita when he is moved "C,*E1088" (the
                // first phase), "C,*E1089" (the second)...; a fire hit in the second phase armed
                // the first grade too, and every push brought out two pepitas.
                var armables = grupo.Where(c => hasta < 0 || c.CasterConditionsHeld).ToList();
                if (armables.Count == 0) continue;
                // Harebourg's alternating clock phases replace each other's damage reaction.
                // The next phase is scheduled separately as a delayed buff.
                if (grupo.Key.Sobre.MonsterId == 3416 && grupo.Key.Sobre.Id == grupo.Key.Quien
                    && grupo.Key.HechizoOrigen is 3647 or 3648)
                {
                    int previousPhase = grupo.Key.HechizoOrigen == 3647 ? 3648 : 3647;
                    grupo.Key.Sobre.Buffs.ActiveSpells.RemoveAll(hook => hook.Hechizo == previousPhase
                                                                        && hook.Lanzador == grupo.Key.Quien);
                }
                if (deConducta && hasta < 0 && grupo.Key.Sobre.Id == grupo.Key.Quien && !offATrigger)
                    Managers.EffectEngine.NoteBehaviourHook(grupo.Key.Sobre, grupo.Key.HechizoOrigen, grupo.Key.NivelOrigen);
                else if (offATrigger && grupo.Key.Sobre.Id == grupo.Key.Quien)
                    Managers.EffectEngine.GiveTheChainItsGoOffsBack(grupo.Key.Sobre, grupo.Key.HechizoOrigen, grupo.Key.NivelOrigen);
                grupo.Key.Sobre.Buffs.ArmarFilas(grupo.Key.HechizoOrigen, grupo.Key.NivelOrigen, hasta, grupo.Key.Quien,
                                                 ronda, armables.Select(c => ClaveDeFila(c.Efecto)), critico,
                                                 fallsAtItsCastersTurn: (inItsCastersTurn || afterItsCastersTurn) && hasta >= 0
                                                                        && (hasta == byOwnDuration || hasta == byTheRowsLeft),
                                                 heldThroughItsCastersTurn: !inItsCastersTurn && afterItsCastersTurn
                                                                            && hasta != byADelay,
                                                 ofTheBehaviour: deConducta);
            }

            // Every spell this cast ran that still has rows under a trigger, AT ITS GRADE: one
            // spell can run at two grades in one cast, and only the grade that has the rows is
            // hooked, and only on who that grade left something on. Doble's 12966 runs at grade
            // 1 on the double -- "cast 12964 at the end of the turn", which swaps it with the
            // Sram and kills its caster -- and at grade 2 on the Sram, a state and nothing else.
            // Keyed by the spell alone, the Sram was hooked at grade 1 too: at the end of his
            // turn he cast 12964 at himself and died of it (sram-doble capture: 12964 is cast by
            // the double, in its own second turn).
            var conAlgoPendiente = new HashSet<(int Spell, int Grade)>();
            void Anotar(int cual, int enGrado)
            {
                if (cual == 0 || conAlgoPendiente.Contains((cual, enGrado))) return;
                // A monster spell's rows are armed one by one, above.
                if (!Managers.PlayerSpells.Contains(cual)) return;
                foreach (var efecto in Managers.SpellEffects.De(cual, enGrado))
                {
                    foreach (var d in efecto.Disparadores())
                    {
                        if (!string.Equals(d, Managers.EffectEngine.AlLanzar, StringComparison.OrdinalIgnoreCase))
                        {
                            conAlgoPendiente.Add((cual, enGrado));
                            return;
                        }
                    }
                }
            }
            if (incluirElPropio) Anotar(hechizo, grado);
            foreach (var c in consecuencias)
            {
                if (!incluirElPropio && (c.HechizoOrigen, c.NivelOrigen) == (hechizo, grado)) continue;
                Anotar(c.HechizoOrigen, c.NivelOrigen);
            }
            if (conAlgoPendiente.Count == 0) return;

            // A child that left nothing on anybody is hooked on its target, in its caster's name,
            // for as long as its waiting rows say.
            foreach (var marca in consecuencias)
            {
                if (!marca.EnganchePendiente || marca.FilaArmada || marca.Sobre == null) continue;
                if (!conAlgoPendiente.Contains((marca.HechizoOrigen, marca.NivelOrigen))) continue;
                bool yaTieneFilas = consecuencias.Any(c => c.Buff != null && c.Sobre == marca.Sobre
                                                        && c.HechizoOrigen == marca.HechizoOrigen
                                                        && c.NivelOrigen == marca.NivelOrigen);
                if (yaTieneFilas) continue;
                int byItsRows = Managers.EffectEngine.CaducidadDelEnganche(marca.HechizoOrigen, marca.NivelOrigen, ronda);
                int until = marca.HookUntil is { } untilTheirTurn && byItsRows >= 0
                    ? Math.Max(untilTheirTurn, byItsRows)
                    : byItsRows;
                marca.Sobre.Buffs.Enganchar(marca.HechizoOrigen, marca.NivelOrigen, until,
                    marca.Caster?.Id ?? lanzador, ronda, critico, throughPortal,
                    ApilarHasta(marca.Sobre, marca.HechizoOrigen, marca.NivelOrigen), celda);
            }

            foreach (var (cual, enGrado) in conAlgoPendiente)
            {
                var hasta = new Dictionary<Fighter, int>();
                foreach (var c in consecuencias)
                {
                    if (c.Buff == null || c.Sobre == null || c.HechizoOrigen != cual || c.NivelOrigen != enGrado) continue;
                    int cuando = c.Buff.CaducaEnRonda;
                    if (!hasta.TryGetValue(c.Sobre, out int ya) || cuando < 0 || (ya >= 0 && cuando > ya))
                    {
                        hasta[c.Sobre] = cuando;
                    }
                }

                foreach (var (quien, cuando) in hasta)
                {
                    // Not twice: a child that armed its waiting rows on him above, from inside the
                    // chain, is his already. Aguja's 30842 arms its "TB" poison and leaves its 2328
                    // too, and hooked again off that row the poison burnt twice a turn.
                    if (consecuencias.Any(c => c.FilaArmada && c.Sobre == quien && c.HechizoOrigen == cual
                                               && c.NivelOrigen == enGrado)) continue;
                    // Its caster is the one who cast it on THIS bearer, as the rows say.
                    long quienLoLanzo = lanzador;
                    foreach (var c in consecuencias)
                    {
                        if (c.HechizoOrigen == cual && c.NivelOrigen == enGrado && c.Sobre == quien && c.Caster != null) { quienLoLanzo = c.Caster.Id; break; }
                    }
                    // As long as those rows, which fall at their caster's turn start: not at the
                    // round's first trigger on him. Remanencia's hook went at the turn start of an
                    // enemy quicker than the Xelor, its 6135 still on him.
                    quien.Buffs.Enganchar(cual, enGrado, cuando, quienLoLanzo, ronda, critico, throughPortal,
                                          ApilarHasta(quien, cual, enGrado), celda,
                                          fallsAtItsCastersTurn: inItsCastersTurn);
                }
            }
        }

        /// <summary>The key an armed row is held by: its effect uid, or its place when it has none.</summary>
        private static int ClaveDeFila(Managers.SpellEffect fila) => Managers.EffectEngine.ArmedRowKey(fila);

        /// <summary>Whether this outcome is a 406 taking <paramref name="spell"/>'s effects off its bearer.</summary>
        private static bool TakesTheSpellAway(Managers.Outcome c, int spell)
            => c.Efecto is { } row && row.EffectId == Jondo.Unity.World.Combat.EffectSupport.RemoveSpellEffects
               && (row.Value != 0 ? row.Value : row.DiceNum) == spell;

        /// <summary>
        /// An armed "cast a spell" row (792) under a trigger goes off at most its value's times a
        /// turn, when that value is a real count (1 to 998; 0 and 999 are no cap). The Sadida
        /// temple's Horlemars (15021) shrink their glyph by one on each blow they take, "792 15057
        /// under D, value 2", and the guide has it: «il n'est pas possible de le réduire de plus de
        /// 2 par tour». Without the cap, one turn of blows took any glyph down to the skull.
        /// </summary>
        private static List<Managers.SpellEffect> WithinTheTurnCap(FightInstance fight, Fighter quien,
                                                                  Jondo.Unity.World.Fights.Buffs.ActiveSpell enganche,
                                                                  List<Managers.SpellEffect> armadas)
        {
            var turn = (fight.RoundNumber, fight.TurnSlot);
            return armadas.Where(f =>
            {
                if (f.EffectId != Jondo.Unity.World.Combat.EffectSupport.CastSpell || f.Value <= 0 || f.Value >= 999)
                    return true;
                var key = (quien.Id, enganche.Hechizo, enganche.Grado, ClaveDeFila(f));
                int times = fight.CappedHookGoOffs.TryGetValue(key, out var held) && held.Turn == turn ? held.Times : 0;
                if (times >= f.Value) return false;
                fight.CappedHookGoOffs[key] = (turn, times + 1);
                return true;
            }).ToList();
        }

        /// <summary>The rows of an armed hook that wait on this trigger.</summary>
        private static List<Managers.SpellEffect> FilasArmadas(Jondo.Unity.World.Fights.Buffs.ActiveSpell enganche,
                                                              string disparador)
        {
            var lista = enganche.Critico
                ? Managers.EffectEngine.EfectosDeLaTirada(enganche.Hechizo, enganche.Grado, true)
                : Managers.SpellEffects.De(enganche.Hechizo, enganche.Grado);
            bool turnTrigger = string.Equals(disparador, Managers.EffectEngine.AlEmpezarElTurno, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(disparador, Managers.EffectEngine.AlAcabarElTurno, StringComparison.OrdinalIgnoreCase);
            return lista.Where(f => enganche.Filas.Contains(ClaveDeFila(f))
                                 && f.RespondeA(disparador))
                        .Select(f => enganche.CaducaEnRonda >= 0 ? WithoutCasterStates(f) : f)
                        .Select(f => enganche.CaducaEnRonda >= 0 ? WithoutStatesTheSpellSets(f, lista) : f)
                        .Select(f => turnTrigger ? WithoutTheAttacker(f) : f)
                        .ToList();
        }

        /// <summary>
        /// A row armed on the one who hit, going off at a turn's start or end, without its O: it
        /// named the attacker when it was armed, and he is the bearer now. Toxoliat's Toxmosis
        /// (4796) casts 4795 on whoever hits him, and its per-MP poison (1137 on "A,O" under TE)
        /// looked for an attacker at the end of that turn, found none, and never bit.
        /// </summary>
        private static Managers.SpellEffect WithoutTheAttacker(Managers.SpellEffect row)
        {
            var parts = (row.TargetMask ?? "").Split(',');
            var kept = parts.Where(p => p.Trim() != "O").ToArray();
            if (kept.Length == parts.Length) return row;
            var copy = row.Copia();
            copy.TargetMask = string.Join(",", kept);
            return copy;
        }

        /// <summary>
        /// A row of a hook for some rounds, without the bearer's state conditions on states the same
        /// spell level puts on: they held when the cast picked its targets, and that is what they
        /// ask. Gay Mober's Golosfulgor (2545) puts Fonso Cacnoob (93) and Pacette Foinoube (94) on a
        /// player, and arms 2551 "under TE" on «L,e94» -- somebody who does not carry 94 yet. Read
        /// again at the end of his turn, with 94 already there, the mask held nothing, 2551 never
        /// went off and nothing could take Golosorak's invulnerability away.
        /// </summary>
        private static Managers.SpellEffect WithoutStatesTheSpellSets(Managers.SpellEffect row,
                                                                      IReadOnlyList<Managers.SpellEffect> level)
        {
            var sets = new HashSet<int>();
            foreach (var other in level)
                if (other.EffectId == Jondo.Unity.World.Combat.EffectSupport.AddState && other.Value > 0)
                    sets.Add(other.Value);
            if (sets.Count == 0) return row;
            var parts = (row.TargetMask ?? "").Split(',');
            var kept = parts.Where(p => !IsSetHere(p.Trim(), sets)).ToArray();
            if (kept.Length == parts.Length) return row;
            var copy = row.Copia();
            copy.TargetMask = string.Join(",", kept);
            return copy;

            static bool IsSetHere(string part, HashSet<int> sets)
                => part.Length > 1 && part[0] is 'E' or 'e' && int.TryParse(part.AsSpan(1), out int state) && sets.Contains(state);
        }

        /// <summary>
        /// A row of a hook for some rounds, without the caster's states in its mask: they held when
        /// it was armed, and that is what they ask. King Dazahk's third Impatience (10346 grade 3)
        /// arms 10347 under M and PMD for two rounds on "C,*E695", and the same cast swaps 695 for
        /// 697; read again as he was pushed, the mask found 695 gone, nothing took his resistance
        /// off, and he could not be killed.
        /// </summary>
        private static Managers.SpellEffect WithoutCasterStates(Managers.SpellEffect row)
        {
            var parts = (row.TargetMask ?? "").Split(',');
            var kept = parts.Where(p => !IsCasterState(p.Trim())).ToArray();
            if (kept.Length == parts.Length) return row;
            var copy = row.Copia();
            copy.TargetMask = string.Join(",", kept);
            return copy;

            static bool IsCasterState(string part)
                => part.Length > 2 && part[0] == '*' && part[1] is 'E' or 'e' && part.Skip(2).All(char.IsDigit);
        }

        /// <summary>
        /// What a cast does, once paid and announced: the rows that raise the spell first, then
        /// its blows, then what it leaves behind -- the AP Flecha Helada steals, its three turns
        /// of basic damage, Disparos Lejanos's range... The tests cast through it as a player does.
        /// </summary>
        internal static async Task CastEffectsAsync(NetworkStream stream, FightInstance fight, Fighter caster,
                                                    int spell, int grade, Fighter victim, int cell, bool critico,
                                                    IReadOnlyList<Managers.SpellEffect> tirada, WeaponHit weapon = default)
        {
            // Bond's animation starts with the cast frame above. Give it the floor before the
            // teleport row moves the caster, or the jump is cut off before it is seen.
            if (spell == BondSpell)
                await Task.Delay(BondAnimationMilliseconds);

            // Whom he carried as the spell began, for its rows after the throw (the masks' K).
            var carriedBefore = fight.CarriedAtCast;
            fight.CarriedAtCast = (caster.Id, caster.Carrying);
            var statesBefore = fight.StatesAtCast;
            fight.StatesAtCast = StatesOfEverybody(fight, caster, spell, grade, Managers.EffectEngine.AlLanzar);
            try
            {
                tirada = await BoostsFirstAsync(stream, fight, caster, spell, grade, victim, cell, critico, tirada);
                int blowsAt;
                (tirada, blowsAt) = await TeleportsFirstAsync(stream, fight, caster, spell, grade, victim, cell, critico, tirada);
                await HurtAsync(stream, fight, caster, spell, grade, victim, blowsAt, critico, tirada, weapon: weapon);
                await AplicarEfectosAsync(stream, fight, caster, spell, grade, victim,
                                          Managers.EffectEngine.AlLanzar, cell, critico, tirada);
            }
            finally { fight.CarriedAtCast = carriedBefore; fight.StatesAtCast = statesBefore; }
        }

        /// <summary>
        /// A cast that teleports before it hits resolves those rows first, in their order (see
        /// <see cref="Managers.EffectEngine.TeleportsBeforeTheBlows"/>). Returns the draw without them,
        /// and where the blows land: on the target where the teleport left him, as when he survives.
        /// </summary>
        internal static async Task<(IReadOnlyList<Managers.SpellEffect> Remaining, int BlowsAt)> TeleportsFirstAsync(
            NetworkStream stream, FightInstance fight, Fighter caster, int spell, int grade,
            Fighter target, int cell, bool critico, IReadOnlyList<Managers.SpellEffect> tirada)
        {
            var first = Managers.EffectEngine.TeleportsBeforeTheBlows(spell, tirada);
            if (first.Count == 0) return (tirada, cell);
            await AplicarEfectosAsync(stream, fight, caster, spell, grade, target,
                                      Managers.EffectEngine.AlLanzar, cell, critico, first);
            int blowsAt = target != null && target.IsAlive && target.CellId != cell ? target.CellId : cell;
            return (tirada.Where(row => !first.Contains(row)).ToList(), blowsAt);
        }

        /// <summary>
        /// A cast's rows that raise the spell itself and are written before its blows, resolved
        /// ahead of them (see <see cref="Managers.EffectEngine.BoostsBeforeTheBlows"/>). Returns
        /// the draw without them, for the blows and the rest of the rows.
        /// </summary>
        internal static async Task<IReadOnlyList<Managers.SpellEffect>> BoostsFirstAsync(
            NetworkStream stream, FightInstance fight, Fighter caster, int spell, int grade,
            Fighter target, int cell, bool critico, IReadOnlyList<Managers.SpellEffect> tirada)
        {
            var first = Managers.EffectEngine.BoostsBeforeTheBlows(spell, tirada);
            if (first.Count == 0) return tirada;
            await AplicarEfectosAsync(stream, fight, caster, spell, grade, target,
                                      Managers.EffectEngine.AlLanzar, cell, critico, first);
            return tirada.Where(row => !first.Contains(row)).ToList();
        }

        /// <summary>
        /// A monster spell's rows done in the order they are written: the blows through HurtAsync and
        /// the rest through the engine, a run of each at a time. Arm spells like Kabaal's are
        /// "952 on his invulnerability, then the blow, then 406": dealt before the 952, the blow
        /// landed on an invulnerable boss and nothing could ever hurt him.
        /// </summary>
        internal static async Task LanzarPorOrdenAsync(NetworkStream stream, FightInstance fight, Fighter caster,
                                                      int hechizo, int grado, Fighter objetivo, int celda,
                                                      string disparador, IReadOnlyList<Managers.SpellEffect> filas,
                                                      bool critico = false, int rondaDelEnganche = -1,
                                                      bool soloAlObjetivo = false, bool conducta = false)
        {
            filas = Managers.EffectEngine.SelectLunarPhaseRows(caster, hechizo, grado, filas);

            // A delayed blow is no blow at the cast: the engine registers it to wait.
            bool EsGolpe(Managers.SpellEffect f)
                => Managers.EffectEngine.EsDeDano(f.EffectId)
                   && f.RespondeA(disparador)
                   && !Managers.EffectEngine.IsDelayedBlow(f, disparador);

            // Who stood on the aimed cell when the spell went off. A row before the blows that
            // moves him does not make the blows miss: they land where he went, as after a
            // teleport (TeleportsFirstAsync). The Crisol's Berserkofre's «Daemp» is "push 2,
            // -100 power, 26 to 30 fire": the power came off him and the fire hit the empty cell.
            bool targetOnTheCell = objetivo != null && objetivo.CellId == celda;

            // What the summon runs bring out is kept from this cast's later rows: they pick among
            // the fighters there as it went off (EffectEngine.AQuien, NewbornsOutOfReach).
            var bornOutside = fight.BornOfTheCast;
            var born = new HashSet<long>();
            if (caster != null)
                fight.BornOfTheCast = new FightInstance.CastNewborns(caster.Id, hechizo, grado, born);
            var statesBefore = fight.StatesAtCast;
            fight.StatesAtCast = StatesOfEverybody(fight, caster, hechizo, grado, disparador);
            try
            {
            int i = 0;
            while (i < filas.Count)
            {
                bool golpes = EsGolpe(filas[i]);
                // A run of summons is a run of its own: the rows after it are resolved once the
                // creatures are on the board, so that they can name them (Piojoporojo's fleas get
                // their states from a 792 whose mask reads "F<template>"; resolved in the same
                // pass as the summons, it found nobody).
                bool invoca = !golpes && Managers.EffectEngine.EsInvocacion(filas[i].EffectId);
                var tanda = new List<Managers.SpellEffect>();
                while (i < filas.Count && EsGolpe(filas[i]) == golpes
                       && (golpes || Managers.EffectEngine.EsInvocacion(filas[i].EffectId) == invoca))
                {
                    tanda.Add(filas[i++]);
                    // A state somebody's hook waits on closes the run: the hook answers once its
                    // run is over, and the rows after it must see what it did. The Yenaparda's Mort
                    // Sûre (7222) puts 859 on its target, then casts its grade 4, whose kill reads
                    // 858 on the dog ("A,*E858") -- and 858 is what the hook on 859 gives him. In one
                    // run with the 950, grade 4 read the dog before the hook went off: no bite killed.
                    if (!golpes && i < filas.Count && SomebodyWaitsOnTheState(fight, tanda[^1])) break;
                }

                if (golpes)
                {
                    int blowsAt = targetOnTheCell && objetivo.IsAlive && objetivo.CellId != celda ? objetivo.CellId : celda;
                    await HurtAsync(stream, fight, caster, hechizo, grado, objetivo, blowsAt, critico, tirada: tanda,
                                    disparador: disparador, soloAlObjetivo: soloAlObjetivo);
                }
                else
                {
                    // So do the rows after a swap that took him off it: Vientraumatismo's "swap, then
                    // Pesante on the target" put the state on the empty-of-foes cell the caster now holds.
                    // What goes on the ground -- a mark, a summon -- stays on the aimed cell.
                    bool follows = targetOnTheCell && objetivo.IsAlive && objetivo.CellId != celda
                                   && !tanda.Any(f => Managers.EffectEngine.VaAlSuelo(f.EffectId));
                    var before = invoca
                        ? TodosLosCombatientes(fight).Where(f => f != null).Select(f => f.Id).ToHashSet()
                        : null;
                    await AplicarEfectosAsync(stream, fight, caster, hechizo, grado, objetivo, disparador,
                                              follows ? objetivo.CellId : celda,
                                              critico, tirada: tanda, rondaDelEnganche: rondaDelEnganche,
                                              soloAlObjetivo: soloAlObjetivo, conducta: conducta);
                    if (before != null)
                        born.UnionWith(TodosLosCombatientes(fight)
                                       .Where(f => f != null && !before.Contains(f.Id)).Select(f => f.Id));
                }
                if (!caster.IsAlive && !conducta) break;
            }
            }
            finally { fight.BornOfTheCast = bornOutside; fight.StatesAtCast = statesBefore; }
        }

        /// <summary>
        /// Whether a state row's state is one some fighter's hook or attitude goes off on ("EON" of
        /// that state): see <see cref="LanzarPorOrdenAsync"/>, which ends its run there.
        /// </summary>
        private static bool SomebodyWaitsOnTheState(FightInstance fight, Managers.SpellEffect fila)
        {
            if (fila.EffectId != Jondo.Unity.World.Combat.EffectSupport.AddState || fila.Value <= 0) return false;
            string onIt = Managers.EffectEngine.AlPonerseElEstado(fila.Value);
            bool Listens(int spell, int grade)
                => Managers.SpellEffects.De(spell, grade).Any(f => f.Disparadores().Any(
                       d => string.Equals(d, onIt, StringComparison.OrdinalIgnoreCase)));
            foreach (var f in TodosLosCombatientes(fight))
            {
                if (f == null || !f.IsAlive) continue;
                if (f.Buffs.ActiveSpells.Any(e => e.Vivo(fight.RoundNumber) && Listens(e.Hechizo, e.Grado))) return true;
                if (f.Buffs.Actitudes.Any(a => Listens(a, f.Buffs.GradoDeActitud(a)))) return true;
            }
            return false;
        }

        /// <summary>
        /// A monster's behaviour spell, cast when the fight begins or when it comes in: a cast
        /// like any other on the wire, and its triggered rows armed for good on whoever they name.
        /// </summary>
        /// <summary>
        /// A fight in Osavora: its scene carries the week's season, its first monster stands for the
        /// scene -- the rows of the seasons' reactions aim at "Sce" --, and casts on everybody its
        /// «Temporada de …», the way a scene's spell would be (OsavoraFights).
        /// </summary>
        private static async Task LaTemporadaDeOsavoraAsync(NetworkStream stream, FightInstance fight)
        {
            int subArea = fight.RoleplayMapId > 0 ? DatabaseManager.SubAreaOfMap(fight.RoleplayMapId) : 0;
            int season = Managers.OsavoraFights.SetTheScene(fight, subArea);
            if (season == 0) return;
            var monster = fight.Azul.Concat(fight.Rojo).FirstOrDefault(f => f != null && f.IsAlive && f.MonsterId > 0);
            if (monster == null) return;
            fight.SceneStandIn ??= monster;
            await LanzarLaConductaAsync(stream, fight, monster, (season, 1));
        }

        /// <summary>
        /// What the scene casts through its monsters ahead of the attitudes and of their own behaviour
        /// (OpeningSpells). A spell the running world lacks has no rows and is not cast.
        /// </summary>
        internal static async Task TheOpeningSpellsAsync(NetworkStream stream, FightInstance fight)
        {
            foreach (var monster in fight.Azul.Concat(fight.Rojo).Where(f => f != null && f.IsMonster).ToList())
                foreach (var spell in Managers.OpeningSpells.Of(monster.MonsterId))
                    if (Managers.SpellEffects.De(spell.Spell, spell.Grade).Count > 0)
                        await LanzarLaConductaAsync(stream, fight, monster, spell);
        }

        /// <summary>The scene's season on a fighter who comes into an Osavora fight once it has begun.</summary>
        internal static async Task LaTemporadaParaElQueLlegaAsync(FightInstance fight, Fighter quien)
        {
            foreach (int estado in fight.SceneStates.Where(Managers.OsavoraFights.IsSeason).ToList())
                if (quien.IsAlive && !quien.Buffs.TieneEstado(estado))
                    await GiveStateAsync(fight, quien, estado, -1);
        }

        /// <summary>
        /// The player spell of the anomaly place whose guardian is in this fight, cast on every
        /// player as a starting spell: its turn-start rows are armed for the whole fight.
        /// </summary>
        internal static async Task LoDelGuardianParaLosJugadoresAsync(NetworkStream stream, FightInstance fight)
        {
            var luchadores = fight.Azul.Concat(fight.Rojo).Where(f => f != null).ToList();
            var lugar = luchadores.Where(f => f.IsMonster)
                                  .Select(f => Managers.AnomalyPlaces.ByGuardian(f.MonsterId))
                                  .FirstOrDefault(p => p?.PlayerSpell != null);
            if (lugar?.PlayerSpell is not { } hechizo) return;
            foreach (var jugador in luchadores.Where(f => !f.IsMonster && !f.EsInvocado && f.IsAlive))
                await LanzarLaConductaAsync(stream, fight, jugador, hechizo);
        }

        internal static int RitualGrade(int players) => players switch { <= 4 => 1, 5 => 2, _ => 3 };

        internal static async Task LanzarLaConductaAsync(NetworkStream stream, FightInstance fight, Fighter quien,
                                                         (int Spell, int Grade)? otra = null)
        {
            var (hechizo, grado) = otra ?? quien.Conducta;
            // The Ritual's 19797 grants 2357, 2358 or 2359. These select the
            // number of black runes for loot 4 / 5 / 6+, independent of level.
            // Grade 4 is a separate behaviour and has no loot state.
            if (quien.MonsterId == 6654 && hechizo == 19797 && grado is >= 1 and <= 3)
                grado = RitualGrade(fight.Azul.Count(f => f != null && !f.EsInvocado));
            if (hechizo == 0 || !quien.IsAlive) return;
            int nivelId = LimitesDeGrado(hechizo, grado).LevelId;

            await ATodosAsync(fight, new Game.SequenceStartEvent(Game.SequenceType.Spell));
            await ATodosAsync(fight, CombatActions.Cast(quien.Id, quien.Id, quien.CellId, hechizo, nivelId, critical: false));

            var filas = Managers.EffectEngine.EfectosSorteados(hechizo, grado, false);
            await LanzarPorOrdenAsync(stream, fight, quien, hechizo, grado, quien, quien.CellId,
                                      Managers.EffectEngine.AlLanzar, filas, conducta: true);

            await ATodosAsync(fight, new Game.SequenceEndEvent(fight.SiguienteAccion(), quien.Id));
            Program.LogDebug($"[Fight] {quien.Id} casts its behaviour spell {hechizo} (grade {grado}).");
        }

        /// <summary>
        /// The rows of a summoning spell written for the one it brought out -- "U" in their mask --
        /// done on it now that it is on the board: Tal Kasha's revived get their mark, Kumijo's
        /// Kitsunebis their states.
        /// </summary>
        private static async Task AplicarLoDelInvocadoAsync(NetworkStream stream, FightInstance fight, Fighter caster,
                                                            int hechizo, int grado, Fighter invocado, bool conducta = false,
                                                            int desdeFila = 0, int hastaFila = int.MaxValue)
        {
            if (invocado == null || hechizo == 0 || !invocado.IsAlive) return;
            // 6671 pairs each possible spider with a different grade of the
            // split-on-death spell. Only arm the family that was rolled.
            if (hechizo is 6671 or 6673 or 6675) conducta = true;
            var filas = Managers.SpellEffects.De(hechizo, grado)
                .Where((f, i) => i >= desdeFila && i < hastaFila
                                 && (hechizo != 6671 || f.DiceNum != 6672 || ArakneFamily(invocado.MonsterId, f.DiceSide))
                                 && (f.TargetMask ?? "").Split(',').Any(t => t.Trim() == "U")
                                 && f.Disparadores().Any(d => string.Equals(d, Managers.EffectEngine.AlLanzar, StringComparison.OrdinalIgnoreCase)))
                .ToList();
            if (filas.Count == 0) return;
            await LanzarPorOrdenAsync(stream, fight, caster, hechizo, grado, invocado, invocado.CellId,
                                      Managers.EffectEngine.AlLanzar, filas, soloAlObjetivo: true, conducta: conducta);
        }

        /// <summary>
        /// The child held back for a newborn that comes before some of the rows the spell writes
        /// for it ("U"), and that child's row: those later rows wait until it is cast. The Kwapa's
        /// 16741 casts 16747, which turns a water bombombre without state 1901 into the one that
        /// takes a fighter to Nagate's islet, and only then gives the newborn its 1901. Done at
        /// birth, the 1901 came first and no bombombre ever turned.
        /// </summary>
        private static (Managers.Outcome Hijo, int Fila) HijoRetenidoParaElNacido(List<Managers.Outcome> consecuencias,
                                                                                 Managers.Outcome nacimiento)
        {
            var filas = Managers.SpellEffects.De(nacimiento.HechizoOrigen, nacimiento.NivelOrigen);
            for (int i = consecuencias.IndexOf(nacimiento) + 1; i < consecuencias.Count; i++)
            {
                var hijo = consecuencias[i];
                if (!hijo.HeldChild || hijo.HechizoOrigen != nacimiento.HechizoOrigen
                    || hijo.NivelOrigen != nacimiento.NivelOrigen || hijo.Efecto == null) continue;
                int fila = -1;
                for (int f = 0; f < filas.Count && fila < 0; f++)
                    if (ReferenceEquals(filas[f], hijo.Efecto)
                        || filas[f].EffectId == hijo.Efecto.EffectId && filas[f].DiceNum == hijo.Efecto.DiceNum
                           && filas[f].DiceSide == hijo.Efecto.DiceSide && filas[f].TargetMask == hijo.Efecto.TargetMask)
                        fila = f;
                if (fila >= 0) return (hijo, fila);
            }
            return (null, -1);
        }

        /// <summary>
        /// Preserve only already-armed, non-expired rows which survive death (dispellable 3/4).
        /// Keep their original caster, grade, critical list, timing and counts: re-arming would
        /// refresh the hook. A mixed hook loses only its transient rows.
        /// </summary>
        internal static void KeepDeathPersistentHooks(Fighter fighter, int round)
        {
            foreach (var hook in fighter.Buffs.ActiveSpells.ToList())
            {
                if (!hook.Vivo(round) || hook.Filas is not { Count: > 0 })
                {
                    fighter.Buffs.ActiveSpells.Remove(hook);
                    continue;
                }
                var rows = hook.Critico
                    ? Managers.EffectEngine.EfectosDeLaTirada(hook.Hechizo, hook.Grado, true)
                    : Managers.SpellEffects.De(hook.Hechizo, hook.Grado);
                var persistent = rows.Where(row => row.Dispellable >= Jondo.Unity.World.Fights.Buffs.DispellableByStrongDispelOnly)
                                     .Select(ClaveDeFila).ToHashSet();
                hook.Filas.IntersectWith(persistent);
                if (hook.Filas.Count == 0) fighter.Buffs.ActiveSpells.Remove(hook);
            }
        }

        /// <summary>A state's coming for its going, and its going for its coming (EON and EOFF); null for any other trigger.</summary>
        internal static string EstadoContrario(string disparador)
        {
            if (string.IsNullOrEmpty(disparador)) return null;
            if (disparador.StartsWith("EOFF", StringComparison.Ordinal) && int.TryParse(disparador.AsSpan(4), out int quitado))
                return Managers.EffectEngine.AlPonerseElEstado(quitado);
            if (disparador.StartsWith("EON", StringComparison.Ordinal) && int.TryParse(disparador.AsSpan(3), out int puesto))
                return Managers.EffectEngine.AlQuitarseElEstado(puesto);
            return null;
        }

        /// <summary>The Zombi state a fighter brought back carries: 74, which the dungeons' spells read.</summary>
        private const int EstadoZombi = 74;

        /// <summary>
        /// Everybody of the caster's side a revival drawn over the whole board brings back, in the
        /// order they fell; empty for any other row, which brings back the last one alone.
        /// </summary>
        /// <remarks>
        /// Vortex's 5003 («780 on h,m,d, C63») and Tal Kasha's 8082 («780 on a,A, C63») against the
        /// «C» or the single cell of the rest. Dofus pour les noobs on Vortex: «il va ressusciter
        /// tous les monstres que vous tuez», «vous tuez tous les monstres ressuscités directement
        /// chaque tour»; on Tal Kasha: «au prochain tour le monstre est ressuscité par Tal Kasha
        /// exactement là où il est mort». With one a turn, whoever fell beside another never came
        /// back, and a wave killed at one go was over without its second death.
        /// </remarks>
        internal static List<Fighter> TodosLosCaidos(FightInstance fight, Fighter quien, Managers.SpellEffect fila)
        {
            if (fila == null || fila.Forma != Jondo.Unity.World.Maps.Zone.Circulo || fila.Tamano < 63
                || fila.TargetMask is null or "C" or "c") return new List<Fighter>();
            return fight.Muertos.Where(m => !m.IsAlive && m.TeamId == quien.TeamId && m.IsMonster && m != quien
                                            && Managers.EffectEngine.CumpleLaMascara(quien, m, fila.TargetMask)).ToList();
        }

        /// <summary>
        /// "Invoca al último aliado muerto" (780, 1034): the last of the caster's side to fall comes
        /// back as his summon, with the life the die says, on the aimed cell or the nearest free
        /// one, in the Zombi state -- which is what Tal Kasha's glyphs, Vórtex's corruption and
        /// Sylargh's zombie wait on (EON74). Then what the spell writes for him ("U").
        /// </summary>
        private static async Task ResucitarAsync(NetworkStream stream, FightInstance fight, Fighter quien,
                                                 int hechizo, int grado, int efecto, int porcentaje, int celda,
                                                 Managers.SpellEffect fila = null, bool conducta = false,
                                                 Fighter elCaido = null, bool altered = false)
        {
            var muerto = elCaido ?? fight.Muertos.LastOrDefault(m => !m.IsAlive && m.TeamId == quien.TeamId
                                                          && m.IsMonster && m != quien);
            if (muerto == null)
            {
                Program.LogDebug($"[Fight] {quien.Id} wants to revive somebody and none of its side has fallen.");
                return;
            }
            int centro = celda >= 0 ? celda : quien.CellId;
            // A row whose zone has a hole in the middle brings him back in its ring, not on the
            // aimed cell: Sylargh's Nécromignon (3607, 1034 in C10 from 6) -- «La réinvocation
            // s'effectue toujours à exactement 6PO de son invocateur ... la règle de la priorité
            // horaire» (Dofus pour les noobs). Left next to its reviver, his zombie could never
            // die 5 to 10 cells from him, and his invulnerability never lift.
            int donde = elCaido == null && fila != null && fila.TamanoMinimo > 0 && Jondo.Unity.World.Maps.Zone.IsKnown(fila.Forma)
                ? PrimeraDelAnillo(Jondo.Unity.World.Maps.Zone.Casillas(fila.Forma, fila.Tamano, quien.CellId, centro,
                                                                        fila.TamanoMinimo),
                                   centro, c => !Occupied(fight, c) && PisableEnCombate(fight, c))
                : -1;
            if (donde < 0)
                donde = celda >= 0 && !Occupied(fight, celda) && PisableEnCombate(fight, celda)
                    ? celda : CasillaLibreCerca(fight, centro);
            if (donde < 0) return;

            fight.Muertos.Remove(muerto);
            // The states death does not take come back with him: a 3 or a 4 of the catalogue
            // (Buffs.DispellableByStrongDispelOnly), where his death takes the 1s and 2s. Vortex's
            // Eye keeps its clock so: the dying monster's 5001 has the Auroraire (3833) cast 5000,
            // «950 22x on a,E233» -- the state of the hour it fell at, a 3 --, the Auroraire's
            // 4996 puts the star (234, a 3) on whoever fell at the hour it reaches, and the
            // behaviour 5002, cast on the revived monster again, reads the hour for its buff
            // («Les monstres réanimés obtiennent le buff de l'heure à laquelle ils ont été
            // éliminés», Dofus pour les noobs) and the star for the second death, which brings him
            // back as an inert corpse (6611). Wiped with the rest, no revived monster had either.
            var delCadaver = muerto.Buffs.Puestos
                .Where(b => b.Estado != 0 && b.EffectId == Jondo.Unity.World.Combat.EffectSupport.AddState
                            && b.Dispellable >= Jondo.Unity.World.Fights.Buffs.DispellableByStrongDispelOnly
                            && (b.CaducaEnRonda < 0 || b.CaducaEnRonda > fight.RoundNumber))
                .GroupBy(b => b.Estado).Select(g => g.Last())
                .ToList();
            muerto.Buffs.Vaciar();
            // Keep only armed rows the native catalogue says survive death. Tal Kasha's
            // persistent EON74 must still hear the zombie state below; transient hooks, such
            // as Sylargh's old Necromignon, still go before the revival re-arms them.
            KeepDeathPersistentHooks(muerto, fight.RoundNumber);
            muerto.Muriendo = false;
            muerto.LastBuffBeforeHisDeath = null;
            if (!muerto.EsInvocado) muerto.RevivedGroupMember = true;
            muerto.Invocador = quien.Id;
            muerto.CellId = donde;
            muerto.CurrentHP = Math.Max(1, muerto.MaxHP * porcentaje / 100);
            muerto.CurrentAP = muerto.MaxAP;
            muerto.CurrentMP = muerto.MaxMP;
            fight.RebuildTurnOrderKeepingCurrent();
            await ChallengeWatcher.LateSpecialEnemyResurrectedAsync(fight, muerto);

            await ATodosAsync(fight, SummonEvent(fight, quien, muerto, efecto, muerto.GradeIndex + 1));
            await ReenviarLaListaAsync(stream, fight);

            if (!altered)
            {
                var zombi = muerto.Buffs.Poner(new Jondo.Unity.World.Fights.Buff
                {
                    EffectId = Jondo.Unity.World.Combat.EffectSupport.AddState, Estado = EstadoZombi,
                    HechizoOrigen = hechizo, NivelOrigen = grado, Quien = quien.Id, Disparador = Managers.EffectEngine.AlLanzar,
                    CaducaEnRonda = -1, EmpiezaEnRonda = fight.RoundNumber,
                }, fight.SiguienteEmbrujo);
                muerto.Buffs.PonerEstado(EstadoZombi);
                await ATodosAsync(fight, CombatActions.Buff(
                    muerto.Id, quien.Id, zombi.Numero, Jondo.Unity.World.Combat.EffectSupport.AddState, 0, EstadoZombi, 0,
                    0, hechizo, Managers.EffectEngine.AlLanzar, -1, 0, 2, grado));
            }

            foreach (var estado in delCadaver)
            {
                var puesto = muerto.Buffs.Poner(estado, fight.SiguienteEmbrujo);
                muerto.Buffs.PonerEstado(estado.Estado);
                await ATodosAsync(fight, CombatActions.Buff(
                    muerto.Id, estado.Quien, puesto.Numero, puesto.EffectId, puesto.EffectUid, estado.Estado, 0,
                    0, estado.HechizoOrigen, puesto.Disparador, puesto.CaducaEnRonda, 0, 2, Math.Max(1, estado.NivelOrigen)));
            }

            Program.LogDebug($"[Fight] {quien.Id} revives {muerto.Id} (template {muerto.MonsterId}) on cell " +
                             $"{donde} with {muerto.CurrentHP}/{muerto.MaxHP}" +
                             (delCadaver.Count > 0 ? $", keeping states {string.Join(",", delCadaver.Select(b => b.Estado))}." : "."));

            if (altered)
            {
                await RevisarLosRecuentosAsync(stream, fight);
                return;
            }
            await DispararAsync(stream, fight, muerto, Managers.EffectEngine.AlPonerseElEstado(EstadoZombi));
            // Brought back by its reviver's behaviour (Sylargh's Nécromignon, off his Chambranle),
            // what the revival writes for him is that behaviour too, for good: the 3691 it casts on
            // him hooks his own Nécromignon, «le prochain monstre qui joue va réinvoquer un monstre»
            // at every turn start of his, not at the first alone.
            await AplicarLoDelInvocadoAsync(stream, fight, quien, hechizo, grado, muerto, conducta);
            await RevisarLosRecuentosAsync(stream, fight);
        }

        /// <summary>
        /// The first free cell of a ring, the «priorité horaire» way: the nearest band first, and in
        /// it from the centre's right («les monstres éliminés sont réinvoqués à leur droite»)
        /// clockwise as the screen shows it. -1 when none is free.
        /// </summary>
        internal static int PrimeraDelAnillo(IEnumerable<int> zona, int centro, Func<int, bool> libre, double from = 0)
        {
            if (!MapGeometry.IsValid(centro)) return -1;
            foreach (int c in PorPrioridadHoraria(zona, centro, from))
                if (libre(c)) return c;
            return -1;
        }

        /// <summary>
        /// Where a summon comes out: on the aimed cell, or in the ring of a row whose zone has a hole
        /// in the middle. Crocoburio's three Forces (10800, 10801 and 10802, 181 in C63
        /// from 15) appear 15 cells away and walk to him: «elle soigne Crocoburio si elle se retrouve
        /// à son càc» (Dofus pour les noobs). Born beside him they healed him and were gone before the
        /// player could plant the sword. A character's too when the fight makes him summon: the Queen
        /// of Thieves' Bonbombes (4691, 181 in C63 from 2) «seront toujours invoqués à 2PO de votre
        /// personnage», and no class's spell has such a zone. The order is that guide's picture: the
        /// cell two away up and to the right, then «dans le sens des aiguilles d'une montre».
        /// </summary>
        internal static int OutsideTheHole(FightInstance fight, Fighter summoner, Managers.SpellEffect row, int aimed)
        {
            if (row.TamanoMinimo <= 0 || !Jondo.Unity.World.Maps.Zone.IsKnown(row.Forma)) return aimed;
            int centre = aimed >= 0 ? aimed : summoner.CellId;
            int cell = PrimeraDelAnillo(Jondo.Unity.World.Maps.Zone.Casillas(row.Forma, row.Tamano, fight.AreaOrigin(summoner, centre), centre, row.TamanoMinimo),
                                        centre, c => !Occupied(fight, c) && PisableEnCombate(fight, c), UpAndToTheRight);
            return cell >= 0 ? cell : aimed;
        }

        /// <summary>The cells of a zone in «priorité horaire»: the nearest band first, each clockwise.</summary>
        internal static IEnumerable<int> PorPrioridadHoraria(IEnumerable<int> zona, int centro, double from = 0)
            => zona.Where(MapGeometry.IsValid).Distinct()
                   .OrderBy(c => MapGeometry.Distance(centro, c))
                   .ThenBy(c => (AnguloEnPantalla(centro, c) - from + 2 * Math.PI + 1e-9) % (2 * Math.PI));

        /// <summary>The board's line that goes up and to the right, as <see cref="AnguloEnPantalla"/> measures it.</summary>
        private static readonly double UpAndToTheRight = 2 * Math.PI - Math.Atan2(1, 2);

        /// <summary>
        /// The angle from one cell to another on the screen, from three o'clock clockwise, in
        /// [0, 2π): rows are half a cell high and the odd ones shifted half a cell to the right.
        /// </summary>
        private static double AnguloEnPantalla(int desde, int hacia)
        {
            int fila0 = desde / MapGeometry.MapWidth, fila1 = hacia / MapGeometry.MapWidth;
            int x0 = 2 * (desde % MapGeometry.MapWidth) + (fila0 & 1);
            int x1 = 2 * (hacia % MapGeometry.MapWidth) + (fila1 & 1);
            // A half cell across is twice a half row down.
            double a = Math.Atan2(fila1 - fila0, 2.0 * (x1 - x0));
            return a < 0 ? a + 2 * Math.PI : a;
        }

        /// <summary>
        /// The triggers that carry a mask, on everybody who waits on one: "EK:&lt;mask&gt;" when the
        /// one who just died is what the mask names -- Tejossus's ally Xa, Cil's summon -- seen
        /// from the one waiting.
        /// </summary>
        private static async Task DispararLosDeUnaMuerteAsync(NetworkStream stream, FightInstance fight, Fighter muerto)
        {
            foreach (var quien in TodosLosCombatientes(fight).ToList())
            {
                if (quien == null || !quien.IsAlive) continue;
                foreach (var disparador in DisparadoresQueEspera(quien).Where(d => d.StartsWith("EK:")).ToList())
                {
                    if (!Managers.EffectEngine.CumpleLaMascara(quien, muerto, disparador.Substring(3))) continue;
                    var antes = fight.TriggeringAttacker;
                    fight.TriggeringAttacker = muerto;
                    await DispararAsync(stream, fight, quien, disparador);
                    fight.TriggeringAttacker = antes;
                }
            }
            await RevisarLosRecuentosAsync(stream, fight);
        }

        /// <summary>
        /// "EC:&lt;op&gt;&lt;n&gt;:&lt;mask&gt;": the count of fighters a mask names, compared -- "EC:=0:g" is
        /// "no allies left", Tejossus alone. Goes off when it comes true, once, and again only
        /// after it has been false.
        /// </summary>
        private static async Task RevisarLosRecuentosAsync(NetworkStream stream, FightInstance fight)
        {
            var todos = TodosLosCombatientes(fight).Where(f => f != null && f.IsAlive).ToList();
            foreach (var quien in todos)
            {
                foreach (var disparador in DisparadoresQueEspera(quien).Where(d => d.StartsWith("EC:")).ToList())
                {
                    var partes = disparador.Split(':', 3);
                    if (partes.Length < 3 || partes[1].Length < 2) continue;
                    char op = partes[1][0];
                    if (!int.TryParse(partes[1].Substring(1), out int n)) continue;
                    int cuantos = todos.Count(f => Managers.EffectEngine.CumpleLaMascara(quien, f, partes[2]));
                    bool cumple = op switch { '=' => cuantos == n, '>' => cuantos > n, '<' => cuantos < n, _ => false };
                    var clave = (quien.Id, disparador);
                    if (!cumple) { fight.RecuentosCumplidos.Remove(clave); continue; }
                    if (!fight.RecuentosCumplidos.Add(clave)) continue;
                    await DispararAsync(stream, fight, quien, disparador);
                }
            }
        }

        /// <summary>Every trigger a fighter's armed rows, hooks and attitudes wait on.</summary>
        private static IEnumerable<string> DisparadoresQueEspera(Fighter quien)
        {
            var vistos = new HashSet<string>();
            IEnumerable<Managers.SpellEffect> Filas(int hechizo, int grado) => Managers.SpellEffects.De(hechizo, grado);
            foreach (var enganche in quien.Buffs.ActiveSpells.ToList())
            {
                foreach (var fila in Filas(enganche.Hechizo, enganche.Grado))
                {
                    if (enganche.Filas != null && !enganche.Filas.Contains(ClaveDeFila(fila))) continue;
                    foreach (var d in fila.Disparadores()) if (vistos.Add(d)) yield return d;
                }
            }
            foreach (int actitud in quien.Buffs.Actitudes.ToList())
                foreach (var fila in Filas(actitud, quien.Buffs.GradoDeActitud(actitud)))
                    foreach (var d in fila.Disparadores()) if (vistos.Add(d)) yield return d;
        }

        /// <summary>Whether a fighter is on the monsters' side: a monster, or the summon of one.</summary>
        private static bool EsDelBandoDeLosMonstruos(FightInstance fight, Fighter quien)
        {
            var raiz = quien;
            for (int i = 0; i < 8 && raiz != null && raiz.EsInvocado; i++) raiz = fight.Buscar(raiz.Invocador);
            return raiz != null && raiz.IsMonster;
        }

        /// <summary>
        /// Fires whatever a fighter has pending for this moment: the spells he carries that react to
        /// what has just happened.
        /// </summary>
        /// <remarks>
        /// Fired for every trigger the engine names -- turn start, turn end, when hit, on
        /// death, per step walked -- and not only for the steps, which is all it was wired to
        /// for a long while: a spell hooked with an X effect, Polvo's "explode if destroyed",
        /// never went off. The effects come from whoever cast the spell, with the bearer as
        /// the target, which is who the mask letters were written for.
        /// </remarks>
        internal static async Task EngancheAsync(NetworkStream stream, FightInstance fight,
                                                Fighter quien, string disparador)
        {
            if (quien == null) return;
            if (disparador == "EOFF1882" || disparador == Managers.EffectEngine.CuandoMePegan)
                await ChallengeWatcher.SpecialTriggerAsync(fight, quien, disparador);
            quien.Buffs.BarrerEnganches(fight.RoundNumber);
            if (quien.MonsterId == 107 && disparador == "EOFF56")
                ChallengeWatcher.MinaVulnerable(fight);

            // Inside ONE sequence of the bearer's, opened when the first frame goes out, the
            // way the attitudes do: the client applies nothing that arrives outside an open
            // jto. Furor's decay went out bare after the jyt -- jya, jwe 406, jxm -- and the
            // client kept Furor II on the panel for good. The real server wraps a turn
            // trigger's casts so: "jyt -6, jto{-6,3}, jwe 300 13155, ..., jya, jwi" in the
            // Sentencia capture.
            await DentroDeUnaSecuenciaAsync(fight, quien, async () =>
            {
                var goneOffBySpell = new Dictionary<(int Spell, int Grade), int>();
                foreach (var enganche in new List<Jondo.Unity.World.Fights.Buffs.ActiveSpell>(quien.Buffs.ActiveSpells))
                {
                    // A spell he holds as an attitude fires as one, in ActitudesAsync; hooked as well,
                    // its rows went off twice -- a boss's behaviour spell, cast at the start, left a
                    // row on him and was hooked on top.
                    if (quien.Buffs.Actitudes.Contains(enganche.Hechizo)) continue;

                    // A spell's rows armed on him by several casters go off no more times than its
                    // level's stack cap (SpellLevels.MaxStack): every Tower of Bethel monster casts
                    // Aquazomb (9450, cap 1) at the start and each hooks its turn-end check on every
                    // player, and the guide's penalty is «2PM et 1PO», not that once per monster.
                    // The other casters' hooks stay, so the rule outlives the one that went off.
                    if (!WithinTheStackCap(fight, enganche, disparador, goneOffBySpell)) continue;

                    // Not from what a hook of the same spell for the same trigger on the same
                    // bearer, still resolving, has set off: a reaction does not answer itself
                    // (FightInstance.HooksResolving). Another bearer's still does: the zombie
                    // a Zombidule kills explodes in turn, «des réactions en chaîne en plaçant le
                    // Sylargh proche de plusieurs monstres Zombi» (Dofus pour les noobs).
                    var resolvingKey = (enganche.Hechizo, disparador, quien.Id);

                    if (fight.HooksResolving.TryGetValue(resolvingKey, out int resolving) && resolving > 0) continue;

                    // Its rows go off as the cast that put it: through portals or not, to the
                    // masks' R and r (Extinción's poison).
                    bool castThroughPortal = fight.CastThroughPortal;
                    fight.CastThroughPortal = enganche.ThroughPortal;
                    fight.HooksResolving[resolvingKey] = resolving + 1;
                    try
                    {
                        await FireHookAsync(stream, fight, quien, disparador, enganche);
                    }
                    finally
                    {
                        fight.CastThroughPortal = castThroughPortal;
                        if (--fight.HooksResolving[resolvingKey] <= 0) fight.HooksResolving.Remove(resolvingKey);
                    }
                }
            });
        }

        /// <summary>
        /// Whether an armed hook may still go off on this trigger under its spell level's stack cap,
        /// counting it when it does. Only the engine's armed rows (<c>Filas</c>), one hook per
        /// caster: a class spell's hook keeps its own stacking (ActiveSpell.Veces).
        /// </summary>
        private static bool WithinTheStackCap(FightInstance fight, Jondo.Unity.World.Fights.Buffs.ActiveSpell enganche,
                                              string disparador, Dictionary<(int Spell, int Grade), int> goneOff)
        {
            if (enganche.Filas == null || !enganche.Vivo(fight.RoundNumber)) return true;
            var rows = Managers.SpellEffects.De(enganche.Hechizo, enganche.Grado);
            int cap = rows.Count > 0 ? rows[0].MaxStack : 0;
            if (cap <= 0 || FilasArmadas(enganche, disparador).Count == 0) return true;
            var key = (enganche.Hechizo, enganche.Grado);
            int times = goneOff.TryGetValue(key, out int n) ? n : 0;
            if (times >= cap) return false;
            goneOff[key] = times + 1;
            return true;
        }

        /// <summary>One hook of <paramref name="quien"/>'s going off on <paramref name="disparador"/>: see <see cref="EngancheAsync"/>.</summary>
        private static async Task FireHookAsync(NetworkStream stream, FightInstance fight, Fighter quien,
                                                string disparador, Jondo.Unity.World.Fights.Buffs.ActiveSpell enganche)
        {
            if (enganche.Filas != null)
            {
                if (!enganche.Vivo(fight.RoundNumber)) return;
                var armadas = WithinTheTurnCap(fight, quien, enganche, FilasArmadas(enganche, disparador));
                if (armadas.Count == 0) return;
                var suLanzador = (enganche.Lanzador != 0 ? fight.Buscar(enganche.Lanzador) : null) ?? quien;
                // A monster's hook for good is its behaviour going on: what it arms is for good too --
                // the Reina's phase II, off her threshold, waits on her Pommeau's and Lame's deaths
                // however many rounds later they come.
                bool suyoParaSiempre = enganche.CaducaEnRonda < 0 && EsDelBandoDeLosMonstruos(fight, suLanzador);
                // A hook the behaviour re-arms every turn, for that turn (a row counting its own
                // trigger rounds), is the behaviour going on too, though not for good: what its
                // cast leaves waiting is the behaviour's when it comes. Zuhul V's 33185 casts 33186
                // at his turn end, whose wait (33147) lays the Ruptura Ébano: 33148, whose «EK» rows
                // count the two Vestigios' deaths (33169) and end it (33170 g2: 406 on 33148, Zuhul's
                // state 56 and the Dard's 7390 off). Not the behaviour's, they were armed for the
                // round after only, the Vestigios died later, and Zuhul kept 56 for good.
                bool susEsperasDeConducta = !suyoParaSiempre && enganche.OfTheBehaviour
                                            && EsDelBandoDeLosMonstruos(fight, suLanzador);
                long waitsBefore = fight.BehaviourWaitsOf;
                if (susEsperasDeConducta) fight.BehaviourWaitsOf = suLanzador.Id;
                try
                {
                    // What swaps him goes first, and the rest finds him where he went: Nileza's
                    // reflection is drawn around the cell she lands on (EffectEngine.SwapsBeforeTheRest).
                    var swapsFirst = Managers.EffectEngine.SwapsBeforeTheRest(armadas);
                    if (swapsFirst.Count == 0) swapsFirst = Managers.EffectEngine.RevivalsBeforeTheRest(armadas);
                    var tandas = swapsFirst.Count == 0
                        ? new List<IReadOnlyList<Managers.SpellEffect>> { armadas }
                        : new List<IReadOnlyList<Managers.SpellEffect>> { swapsFirst, armadas.Where(row => !swapsFirst.Contains(row)).ToList() };
                    for (int t = 0; t < tandas.Count; t++)
                    {
                        var tanda = tandas[t];
                        if (t > 0 && !quien.IsAlive) break;
                        await LanzarPorOrdenAsync(stream, fight, suLanzador, enganche.Hechizo, enganche.Grado, quien,
                                                  quien.CellId, disparador, tanda, enganche.Critico,
                                                  rondaDelEnganche: enganche.PuestoEnRonda, soloAlObjetivo: true,
                                                  conducta: suyoParaSiempre);
                    }
                }
                finally { fight.BehaviourWaitsOf = waitsBefore; }
                return;
            }
            // Once for every time it was hooked in its round (ActiveSpell.Veces), while it is still on.
            for (int vez = 0; vez < Math.Max(1, enganche.Veces); vez++)
            {
                if (vez > 0 && !quien.Buffs.ActiveSpells.Contains(enganche)) break;
                await FireClassHookOnceAsync(stream, fight, quien, disparador, enganche);
            }
        }

        /// <summary>A class spell's hook going off once: its rows under the trigger, re-aimed at its bearer.</summary>
        private static async Task FireClassHookOnceAsync(NetworkStream stream, FightInstance fight, Fighter quien,
                                                         string disparador, Jondo.Unity.World.Fights.Buffs.ActiveSpell enganche)
        {
            var lanzador = (enganche.Lanzador != 0 ? fight.Buscar(enganche.Lanzador) : null) ?? quien;

            // Its rows under this trigger, in their order: the blows through HurtAsync, the
            // rest through the engine. Arsénico's "3793, then 98 under TB" is its marker and
            // then its 27 air damage at the start of the target's turn, as in its capture;
            // handed whole to the engine, the damage row was dropped as a root blow -- the
            // cast had dealt it already, at the wrong time.
            var todas = enganche.Critico
                ? Managers.EffectEngine.EfectosDeLaTirada(enganche.Hechizo, enganche.Grado, true)
                : Managers.SpellEffects.De(enganche.Hechizo, enganche.Grado);
            var suyas = todas.Where(f => f.RespondeA(disparador))
                             .ToList();
            if (suyas.Count == 0) return;
            if (suyas.Any(f => Managers.EffectEngine.EsDeDano(f.EffectId)))
            {
                await LanzarPorOrdenAsync(stream, fight, lanzador, enganche.Hechizo, enganche.Grado, quien,
                                          quien.CellId, disparador, suyas, enganche.Critico,
                                          rondaDelEnganche: enganche.PuestoEnRonda);
                return;
            }
            // What it casts "at the parent's cell" goes where the spell was hooked, not where its
            // bearer stands now: Reloj de Bolsillo's 2794 burns the glyph's circle (frame 2327).
            int celda = enganche.Celda >= 0 && suyas.All(f => Managers.EffectEngine.CastsAtTheParentCell(f.EffectId))
                ? enganche.Celda
                : quien.CellId;
            await AplicarEfectosAsync(stream, fight, lanzador, enganche.Hechizo, enganche.Grado,
                                      quien, disparador, celda, critico: enganche.Critico,
                                      rondaDelEnganche: enganche.PuestoEnRonda,
                                      soloAlObjetivo: suyas.All(Managers.EffectEngine.ActsOnItsBearer));
        }

        /// <summary>
        /// Runs <paramref name="cuerpo"/> with a sequence of <paramref name="quien"/>'s owed to
        /// the clients: the jto goes out right before the first frame the body sends and the
        /// jwi after the body, and nothing at all when the body sends nothing. Nested: a
        /// sequence already owed opens first and closes last.
        /// </summary>
        private static async Task DentroDeUnaSecuenciaAsync(FightInstance fight, Fighter quien, Func<Task> cuerpo)
        {
            bool abierta = false;
            var debidaAntes = fight.SequenceToOpen;
            Func<Task> abrir = null;
            abrir = async () =>
            {
                if (abierta) return;
                abierta = true;
                if (debidaAntes != null) await debidaAntes();
                await ATodosAsync(fight, new Game.SequenceStartEvent(Game.SequenceType.Triggered));
            };
            fight.SequenceToOpen = abrir;

            await cuerpo();

            if (abierta)
            {
                if (fight.SequenceToOpen == abrir) fight.SequenceToOpen = null;
                await ATodosAsync(fight, new Game.SequenceEndEvent(fight.SiguienteAccion(), quien.Id));
            }
            else if (fight.SequenceToOpen == abrir)
            {
                fight.SequenceToOpen = debidaAntes;
            }
        }

        /// <summary>Everybody in the fight. It lives in the fight itself since the sides have names.</summary>
        private static IEnumerable<Fighter> TodosLosCombatientes(FightInstance fight) => fight.Todos;

        /// <summary>Where everybody stands now, by id: the cells a cast lands on (<see cref="FightInstance.CastLanded"/>).</summary>
        private static Dictionary<long, int> CellsOfEverybody(FightInstance fight)
        {
            var cells = new Dictionary<long, int>();
            foreach (var fighter in fight.Todos)
                if (fighter != null) cells[fighter.Id] = fighter.CellId;
            return cells;
        }

        /// <summary>The states everybody carries as a cast lands (<see cref="FightInstance.StatesAtCast"/>).</summary>
        private static FightInstance.StateSnapshot StatesOfEverybody(FightInstance fight, Fighter caster, int spell, int grade, string trigger)
        {
            if (caster == null || spell == 0) return null;
            var states = new Dictionary<long, HashSet<int>>();
            foreach (var fighter in fight.Todos)
                if (fighter != null) states[fighter.Id] = new HashSet<int>(fighter.Buffs.Estados);
            return new FightInstance.StateSnapshot(caster.Id, spell, grade, trigger, states);
        }

        // ═══════════════════════════════════════════════════════════════════════
        //  Who receives what happens in the fight
        // ═══════════════════════════════════════════════════════════════════════
        //
        // The whole engine was written for ONE player and one socket: each method receives the stream
        // of whoever has just sent something and answers him. Against monsters that is right -- the
        // only human in the fight is the one talking --, but in a challenge there are two and
        // everything that happens has to be seen on both screens.
        //
        // These two helpers are the missing piece. They do not convert the whole engine: what uses
        // the stream directly today still reaches only one, and that is said where it matters.

        /// <summary>The sessions of the people who are in this fight and still connected.</summary>
        /// <remarks>
        /// People only: a monster or a summon has no screen. They are looked up by their character id,
        /// which for a player is the same as the fighter's.
        /// </remarks>
        private static List<GameSession> Publico(FightInstance fight)
        {
            var quienes = new List<GameSession>();
            var vistos = new HashSet<long>();

            foreach (var luchador in TodosLosCombatientes(fight))
            {
                if (luchador.IsMonster || luchador.EsInvocado) continue;
                if (fight.Gone.Contains(luchador.Id)) continue;
                if (!vistos.Add(luchador.Id)) continue;

                var sesion = SessionRegistry.FindByCharacter(luchador.Id);
                if (sesion != null) quienes.Add(sesion);
            }

            return quienes;
        }

        // Board loading and challenge validation share the fight turn. A loading participant
        // gets this choice in their board snapshot instead. At start there is no later placement board.
        internal static Task SendChallengeUpdateAsync(FightInstance fight, Game.GameEvent update)
            => ACadaUnoAsync(fight, session => fight.HasPrepared(session.CharacterId) || fight.State == FightState.Ongoing
                ? session.SendAsync(update) : Task.CompletedTask);

        /// <summary>The same event through each fighter/spectator's codec, with the existing failure isolation.</summary>
        private static async Task ATodosAsync(FightInstance fight, Game.GameEvent message)
        {
            await SendToFightAsync(fight, session => session.SendAsync(message));
            if (message is Game.SequenceStartEvent) fight.SequenceOpened();
            else if (message is Game.SequenceEndEvent) fight.SequenceClosed();
            else if (message is Game.FightTurnEvent) fight.SequencesOver();
            // The native party sidebar is a separate model from the combat
            // portraits. Its HP must be updated for every player who belongs
            // to a party, after the combat action (including heals and death)
            // has been announced to fight participants.
            if (message is Game.GameActionFightEvent action)
            {
                long target = action.Payload switch
                {
                    Game.FightActionCaseLifePointsLost lost => lost.Value.TargetId,
                    Game.FightActionCaseLifePointsGain gained => gained.Value.TargetId,
                    Game.FightActionCaseDeath death => death.Value.TargetId,
                    _ => 0
                };
                if (target > 0) await PartyHandler.RefreshMemberLifeAsync(target);
            }
        }

        private static async Task SendToFightAsync(FightInstance fight, Func<GameSession, Task> send)
        {
            await AbrirLoDebidoAsync(fight);
            foreach (var session in Publico(fight).Concat(WatchingNow(fight)))
            {
                try { await send(session); }
                catch (Exception ex) { Program.LogDebug($"[Fight] Could not write to {session.Id}: {ex.Message}"); }
            }
        }

        /// <summary>
        /// A frame for the people of ONE side: whoever is looking from the other side does
        /// not get it. What the Tymadura's visibility switch needs -- see the cast below.
        /// </summary>
        /// <summary>
        /// A mark off the board, told to whoever knows it: a trap nobody of the other side has
        /// seen go off, to its owner's side alone (<see cref="Glifo.SoloParaSuBando"/>).
        /// </summary>
        private static Task MarcaQuitadaAsync(FightInstance fight, Glifo mark)
        {
            if (mark.QuitadaAvisada) return Task.CompletedTask;
            mark.QuitadaAvisada = true;
            var frame = CombatActions.GlyphGone(mark.Dueno, mark.Id);
            return mark.SoloParaSuBando ? ASuBandoAsync(fight, SideThatKnows(fight, mark), frame) : ATodosAsync(fight, frame);
        }

        private static int SideThatKnows(FightInstance fight, Glifo mark)
            => mark.OwnerSide >= 0 ? mark.OwnerSide : fight.EquipoDe(mark.Dueno);

        /// <summary>
        /// Marks off the board in a sequence of <paramref name="quien"/>'s: those everybody knows in
        /// one told to everybody, the traps their owner's foes never saw in one for his side alone.
        /// </summary>
        /// <remarks>
        /// One sequence for them all reached the foes with nothing in it, closed in the name of the
        /// owner who had just fallen, and the client (3.6.10.11) never acknowledged it: no jti, no
        /// jwz, every later turn opened after the 20 s wait. In the quarry of Astrub [8,-19], whose
        /// Gremóguiz (5230) lays the trap 10236, each kill left the player having to restart the game.
        /// </remarks>
        internal static async Task MarksGoneAsync(FightInstance fight, Fighter quien, IReadOnlyCollection<Glifo> marks)
        {
            await DentroDeUnaSecuenciaAsync(fight, quien, async () =>
            {
                foreach (var mark in marks.Where(m => !m.SoloParaSuBando)) await MarcaQuitadaAsync(fight, mark);
            });
            foreach (var hidden in marks.Where(m => m.SoloParaSuBando && !m.QuitadaAvisada)
                                        .GroupBy(m => SideThatKnows(fight, m)).ToList())
            {
                await ASuBandoAsync(fight, hidden.Key, new Game.SequenceStartEvent(Game.SequenceType.Triggered));
                foreach (var mark in hidden) await MarcaQuitadaAsync(fight, mark);
                await ASuBandoAsync(fight, hidden.Key, new Game.SequenceEndEvent(fight.SiguienteAccion(), quien.Id));
            }
        }

        /// <summary>
        /// A cast made unseen that left its caster so -- a push with Miedo, a trap laid -- gives him
        /// away for a moment: his foes see a dark silhouette on the cell he cast from, as in the
        /// game. The cast that hid him gives nothing away: they saw him cast it.
        /// </summary>
        private static async Task GivenAwayAsync(FightInstance fight, Fighter caster, int castFrom, bool unseenBefore)
        {
            if (!unseenBefore || caster == null || !caster.IsAlive || !Managers.MonsterTactics.IsInvisible(caster) || castFrom < 0) return;
            // The silhouette carries its own cell; his body stays off their board.
            caster.LastSeenCell = castFrom;
            await SalvoASuBandoAsync(fight, caster.TeamId, CombatActions.InvisibleDetected(caster.Id, castFrom));
        }

        /// <summary>
        /// The other side shown where a fighter who was unseen stands, as he shows again: his body
        /// put on his cell -- they were never told his steps, and their client held him where he
        /// vanished --, then a silhouette there.
        /// </summary>
        private static async Task ShownWhereHeIsAsync(FightInstance fight, Fighter quien, int celda)
        {
            if (celda != quien.HeldByFoesAt)
                await SalvoASuBandoAsync(fight, quien.TeamId, CombatActions.Teleport(quien.Id, quien.Id, celda));
            quien.LastSeenCell = celda;
            quien.HeldByFoesAt = celda;
            await SalvoASuBandoAsync(fight, quien.TeamId, CombatActions.InvisibleDetected(quien.Id, celda));
        }

        /// <summary>
        /// A cast told to everybody, unless its caster is unseen: then his side is told it as it is
        /// and the rest a silent cast on no cell (<see cref="Network.FightProtocol.UnseenCastAt"/>).
        /// Told the cell, the other side learned where an invisible Sram's trap went.
        /// </summary>
        private static async Task CastToAllAsync(FightInstance fight, Fighter caster, int spell,
                                                 int spellLevel, int arma, bool chained, Game.GameActionFightEvent seen)
        {
            if (caster == null || !Managers.MonsterTactics.IsInvisible(caster))
            {
                await ATodosAsync(fight, seen);
                return;
            }
            await ASuBandoAsync(fight, caster.TeamId, seen);
            await SalvoASuBandoAsync(fight, caster.TeamId, CombatActions.Cast(caster.Id, caster.Id, -1,
                spell, spellLevel, false, weapon: arma, chained: chained, silent: true));
        }

        /// <summary>What one side must not be told the way it is told: to everybody else -- the other side and the spectators.</summary>
        private static async Task SalvoASuBandoAsync(FightInstance fight, int teamId, Game.GameEvent frame)
        {
            await AbrirLoDebidoAsync(fight);
            foreach (var sesion in Publico(fight).Concat(WatchingNow(fight)))
            {
                var suyo = fight.Buscar(sesion.State.CharacterId);
                if (suyo != null && suyo.TeamId == teamId) continue;
                try
                {
                    await sesion.SendAsync(frame);
                }
                catch (Exception ex)
                {
                    Program.LogDebug($"[Fight] Could not write to {sesion.Id}: {ex.Message}");
                }
            }
        }

        private static Task ASuBandoAsync(FightInstance fight, int teamId, Game.GameEvent message)
            => SendToTeamAsync(fight, teamId, session => session.SendAsync(message));

        private static async Task SendToTeamAsync(FightInstance fight, int teamId, Func<GameSession, Task> send)
        {
            // Nobody on that side to hear it: the sequence owed stays owed, or the others would get it empty.
            var suyos = Publico(fight).Where(s => fight.Buscar(s.State.CharacterId)?.TeamId == teamId).ToList();
            if (suyos.Count == 0) return;
            await AbrirLoDebidoAsync(fight);
            foreach (var sesion in suyos)
            {
                try
                {
                    await send(sesion);
                }
                catch (Exception ex)
                {
                    Program.LogDebug($"[Fight] Could not write to {sesion.Id}: {ex.Message}");
                }
            }
        }

        /// <summary>
        /// The sequence owed to the clients, if any, opened now that a frame is about to go out.
        /// Cleared BEFORE it runs: the jto it sends comes back through here.
        /// </summary>
        private static async Task AbrirLoDebidoAsync(FightInstance fight)
        {
            var abrir = fight?.SequenceToOpen;
            if (abrir == null) return;
            fight.SequenceToOpen = null;
            await abrir();
        }

        /// <summary>
        /// A sheet (jxw) to everybody, with the «this one is yours» mark set for each.
        /// </summary>
        /// <remarks>
        /// The jxw carries a field that says whether the fighter it talks about is the one controlled by
        /// whoever receives it, and the client uses it to know which bar to apply the number to. So the
        /// frame is NOT the same for both: one has to be built per person.
        ///
        /// A single one was sent with that mark worked out against the session being served -- that of
        /// whoever had sent the frame that set all this off --, so the other received his own points
        /// marked as somebody else's, or the rival's marked as his. That is where «a Flecha Helada
        /// leaves Dragon-Lord with 2 AP» came from: the points drawn were not the watcher's.
        /// </remarks>
        private static Task FichaATodosAsync(FightInstance fight, long fighterId,
            params (int Characteristic, long Base, long Gear, long Buff)[] cambios)
            => ACadaUnoAsync(fight, sesion =>
            {
                var scrolls = ScrollsOf(fight.Buscar(fighterId));
                var stats = cambios.Select(c => BoardStat(c.Characteristic, c.Base, c.Gear,
                    scrolls?.GetValueOrDefault(c.Characteristic) ?? 0, fighterId != sesion.CharacterId, c.Buff)).ToArray();
                return sesion.SendAsync(new Game.FightRefreshCharacterStatsEvent(fighterId,
                    new(0, Game.FightInvisibilityState.Visible, false, stats)));
            }, watching: true);

        /// <summary>Each his own, built from his own session context.</summary>
        /// <remarks>
        /// It is needed for everything that comes from <see cref="GameState"/> -- the spell bar, the
        /// cooldowns, the characteristics -- because that belongs to the watcher and not to the fight.
        /// Pushing his session is the only way to read it: <c>GameState</c> reads the connection being
        /// served.
        /// </remarks>
        /// <param name="watching">Whether those who only watch the fight get it as well.</param>
        private static async Task ACadaUnoAsync(FightInstance fight, Func<GameSession, Task> loSuyo, bool watching = false)
        {
            await AbrirLoDebidoAsync(fight);
            foreach (var sesion in watching ? Publico(fight).Concat(WatchingNow(fight)) : Publico(fight))
            {
                try
                {
                    using (SessionContext.Push(sesion))
                    {
                        await loSuyo(sesion);
                    }
                }
                catch (Exception ex)
                {
                    Program.LogDebug($"[Fight] {sesion.Id}'s part failed: {ex.Message}");
                }
            }
        }

        /// <summary>
        /// Sends the list of fighters (jzu) again.
        ///
        /// The client keeps there ITS record of who is in the fight, and the turn carousel is indexed
        /// against that list -- the jzc's f7 is the position in it --. The emulator sent it ONCE, in
        /// placement, and never again; that is why a beacon summoned mid-fight did not appear anywhere
        /// even though its summoning packet was right, and a dead fighter never left the carousel.
        ///
        /// The real server sends it again whole after every summoning and every death: measured over
        /// the 37 Cra files, 18 jwe f14=181 plus 46 jwe f14=103 make 64 events, and in all 64 the next
        /// packet is a jzu. No exception.
        /// </summary>
        private static async Task ReenviarLaListaAsync(NetworkStream stream, FightInstance fight)
        {
            await ATodosAsync(fight, FightTimeline(fight));
        }

        /// <summary>
        /// The jzu list IN PLAY ORDER, which is what the carousel is.
        /// </summary>
        /// <remarks>
        /// It went out as blue team then red team, and the turn order is by initiative, so in
        /// a duel where the red player was faster the list said "the Rogue, then the Ocra" while
        /// the first jzc named the Ocra with no f7 -- slot zero. The carousel is indexed against
        /// this list, so it lit the Rogue up while the Ocra was playing.
        ///
        /// Measured in both challenge captures: the jzu of the placement phase already lists the
        /// first player first (290000000003 then 300000000001, and the first jzc is for
        /// 290000000003), and the fight-start jxb keeps the same order.
        /// </remarks>
        private static List<long> CarouselOrder(FightInstance fight)
        {
            var ids = new List<long>();
            foreach (var f in fight.TurnOrder)
            {
                if (EntraEnElCarrusel(f) && !ids.Contains(f.Id)) ids.Add(f.Id);
            }
            // Anybody alive that the turn order has not caught up with yet goes at the end, so
            // that a list is never shorter than the fight.
            foreach (var f in fight.Azul) if (EntraEnElCarrusel(f) && !ids.Contains(f.Id)) ids.Add(f.Id);
            foreach (var f in fight.Rojo) if (EntraEnElCarrusel(f) && !ids.Contains(f.Id)) ids.Add(f.Id);
            return ids;
        }

        /// <summary>
        /// Whether this fighter belongs in the jzu list, which is the carousel.
        ///
        /// A SUMMON THAT NEVER PLAYS IS NOT IN IT. The carousel is indexed against jzu -- the f7
        /// of jzc is a position inside that list -- so listing something that never gets a turn
        /// leaves a portrait in the strip that nothing ever highlights. That is what put a bomb
        /// in the Rogue's carousel.
        ///
        /// Measured over the class captures: 52 summoned templates, 219 summons. Whether a summon
        /// appears in any jzu matches whether it ever receives a jzc, with no counterexample in
        /// either direction -- seven templates are listed without having played, all of them in
        /// fights that ended first, and NOT ONE plays without being listed. The three Rogue bombs
        /// are 66 summons, zero jzu, zero turns; the Ocra's Tactical Beacon 6 and 0; his Survival
        /// Beacon, which does heal itself every turn, 3 and 3.
        /// </summary>
        internal static bool EntraEnElCarrusel(Fighter f) => f.IsAlive && (!f.EsInvocado || f.JuegaTurno);

        /// <summary>Characteristic 26, displayed as summon capacity by the client.</summary>
        private const int CaracteristicaDeInvocaciones = 26;

        /// <summary>Every player can control one summon before equipment and buffs.</summary>
        internal const int BasePlayerSummonLimit = 1;

        /// <summary>
        /// Splits the innate player point from equipment, in the same base/gear columns the rest
        /// of the combat sheet uses.
        /// </summary>
        /// <remarks>
        /// A monster reads ZERO here, and that is worth saying because the obvious reading is that
        /// it takes the value from its template. It does not: <c>Fighter.Otras</c> is written in
        /// exactly one place, <c>RellenarLaFicha</c>, and that runs for the player fighter and
        /// nobody else. So <see cref="SummonLimitFor"/> returns 0 for every monster and every
        /// summon, and the <c>limit &gt; 0</c> guard reads 0 as "no cap" -- which is the behaviour
        /// this server already had and which this change does not alter either way.
        ///
        /// Left as it is on purpose rather than quietly given a number: what a monster's real
        /// summon cap should be is not in any data this repository holds, and inventing one would
        /// change every fight against a summoner.
        /// </remarks>
        internal static (long Base, long Gear) SummonCharacteristicFor(Fighter fighter)
            => fighter.IsMonster
                ? (0, fighter.Otra(CaracteristicaDeInvocaciones))
                : (BasePlayerSummonLimit, fighter.Otra(CaracteristicaDeInvocaciones));

        /// <summary>
        /// Whether one more of this template fits the caster's summon limit: the check the summon
        /// itself goes through, asked beforehand by the tactics.
        /// </summary>
        internal static bool FitsTheSummonLimit(FightInstance fight, Fighter caster, int template, int grade)
        {
            var recipe = Managers.Summons.De(template, grade);
            if (recipe == null) return false;
            int limit = SummonLimitFor(caster, fight.RoundNumber);
            return !(limit > 0 && recipe.SummonCost > 0 && UsedSummonCapacity(fight, caster) + recipe.SummonCost > limit);
        }

        /// <summary>
        /// Returns the simultaneous summon capacity. Player equipment is already stored in
        /// Otras[26] by RellenarLaFicha, so reading equipment contributions again would count it twice.
        /// </summary>
        internal static int SummonLimitFor(Fighter fighter, int round)
        {
            // A monster has none of its own, unless a guide caps it: Master Cuerbok's one crow.
            int innate = fighter.IsMonster ? Managers.MonsterSummonCaps.For(fighter.MonsterId) : BasePlayerSummonLimit;
            int equipmentOrTemplate = fighter.Otra(CaracteristicaDeInvocaciones);
            int buffs = fighter.Buffs.De(CaracteristicaDeInvocaciones, round);
            return Math.Max(0, innate + equipmentOrTemplate + buffs);
        }

        /// <summary>
        /// How much of this fighter's summon capacity is currently taken up.
        ///
        /// It ADDS UP the cost of each living summon instead of counting bodies, because a summon
        /// does not always cost one. The number is <c>MonsterTemplates.summonCost</c> and in
        /// world.db it is 1 for 4,640 templates, <b>0 for 485</b>, 2 for four and 3 for five.
        ///
        /// Counting bodies is what let a Rogue place a single bomb and no more: his three bombs
        /// cost zero each, so all three fit alongside a real summon, and the client says so —
        /// measured over the 22 Rogue captures, 62 bombs summoned and the board holds three at
        /// once in seven of them, never four.
        /// </summary>
        internal static int UsedSummonCapacity(FightInstance fight, Fighter owner)
        {
            int used = 0;
            foreach (var f in TodosLosCombatientes(fight))
            {
                if (f.EsInvocado && f.IsAlive && f.Invocador == owner.Id) used += f.SummonCost;
            }
            return used;
        }

        /// <summary>The bomb templates, as the Rogue's own spells name them.</summary>
        /// <remarks>
        /// Not a list somebody wrote: it is the target mask of every bomb spell in world.db.
        /// Explobomba, Bombas de agua, Sismobomba and Detonador all carry
        /// <c>a,P,F3112,F3113,F3114,F5161</c>, which is the game saying "these four are bombs".
        /// Tymobot (3120) shares their race 220 and is NOT here, and that is the point of taking
        /// the list from the masks rather than from the race: it plays turns like any summon.
        /// </remarks>
        internal static bool EsBomba(int plantilla) => Managers.Bombs.Is(plantilla);

        /// <summary>How many bombs this fighter already has on the board.</summary>
        internal static int ActiveBombCount(FightInstance fight, Fighter owner)
        {
            int bombs = 0;
            foreach (var f in TodosLosCombatientes(fight))
            {
                if (f.EsInvocado && f.IsAlive && f.Invocador == owner.Id &&
                    EsBomba(f.MonsterId)) bombs++;
            }
            return bombs;
        }

        /// <summary>
        /// The Rogue's bombs cap at three on the board at once.
        /// </summary>
        /// <remarks>
        /// MEASURED, not assumed: across the 22 Tymador captures the Rogue summons 62 bombs and
        /// the peak on the board is three, reached in seven separate fights and never exceeded.
        /// The number is not in world.db anywhere -- there is no bomb characteristic and the
        /// spells' MaxStack is zero -- so it lives here with its evidence rather than being
        /// derived from a field that does not exist.
        ///
        /// Since 3.1 the cap only prevents planting, not casting on a target.
        /// </remarks>
        internal const int MaxBombsOnBoard = 3;

        /// <summary>
        /// Pays a cast only after an immediate summon has passed its capacity check. Keeping the
        /// check and the AP mutation in this method makes their ordering structural and testable.
        /// </summary>
        /// <remarks>
        /// THE WHOLE CAST IS REFUSED, not just its summon half, and that is the part to argue with
        /// if this ever looks wrong. Measured in bases/world.db: of the spell levels carrying
        /// effect 181, 1,129 carry nothing else and <b>750 carry it alongside other effects</b> --
        /// among them the Ocra's Baliza Tactica, spell 32467, whose effects are
        /// [181, 6, 1103, 141, 138, 1160]. So at capacity this also refuses those five.
        ///
        /// That matches how the client behaves -- a summon spell greys out when you are at the
        /// cap, which is the whole spell and not part of it -- but no capture in this repository
        /// shows a cast attempted at capacity, so it is an inference and is named as one. What
        /// would settle it: a capture of a player at their summon cap casting a spell that both
        /// summons and does something else.
        /// </remarks>
        internal static async Task<bool> TryPayCastCostAsync(
            FightInstance fight,
            Fighter caster,
            IEnumerable<SpellEffect> effects,
            int cost,
            Func<Game.TextInformationEvent, Task> sendAsync,
            int aimedCell = -1)
        {
            // What this cast is about to put on the board, and what it will cost in capacity.
            // A summon that costs nothing -- every bomb, every beacon -- is not what this check
            // is for and must not be refused by it.
            int incoming = 0;
            bool bombIncoming = false;
            foreach (var effect in effects)
            {
                if (!Managers.EffectEngine.EsInvocacion(effect.EffectId)) continue;
                if (effect.DiceNum <= 0) continue;
                if (!effect.Disparadores().Any(trigger =>
                        string.Equals(trigger, Managers.EffectEngine.AlLanzar,
                                      StringComparison.OrdinalIgnoreCase))) continue;

                // A targeted explosion uses the alternate spell and summons nothing.
                if (Managers.Bombs.OnTarget(effect.DiceNum) != 0 &&
                    Managers.EffectEngine.EnLaCasilla(fight, aimedCell) != null) continue;
                if (EsBomba(effect.DiceNum)) bombIncoming = true;
                var receta = Managers.Summons.De(effect.DiceNum, 1);
                incoming += receta?.SummonCost ?? 1;
            }

            // Reject a fourth placement before paying AP.
            if (bombIncoming && ActiveBombCount(fight, caster) >= MaxBombsOnBoard)
            {
                Program.LogDebug($"[Fight] Fighter {caster.Id} is at {MaxBombsOnBoard} bombs; " +
                                 "the placement is refused before paying.");
                await SendSummonLimitWarningAsync(sendAsync, MaxBombsOnBoard);
                return false;
            }

            if (incoming > 0)
            {
                int limit = SummonLimitFor(caster, fight.RoundNumber);
                int active = UsedSummonCapacity(fight, caster);
                if (limit > 0 && active + incoming > limit)
                {
                    // Without filtering by who it is: this is only reached from CastAsync, which is the
                    // player's cast. The filter is needed in InvocarAsync, which is reached from the
                    // monster's turn.
                    await SendSummonLimitWarningAsync(sendAsync, limit);

                    Program.LogDebug($"[Fight] Fighter {caster.Id} cannot cast a summon: " +
                                     $"{active} active summon(s), capacity {limit}.");
                    return false;
                }
            }

            caster.CurrentAP -= cost;
            return true;
        }

        private static Task SendSummonLimitWarningAsync(Func<Game.TextInformationEvent, Task> sendAsync, int limit)
            => sendAsync(new(Game.TextInformationType.TextInformationError, InfoMessages.SummonLimitReached,
                [limit.ToString(System.Globalization.CultureInfo.InvariantCulture)]));

        /// <summary>The boards already logged as giving a side no cell to stand on, each told once.</summary>
        private static readonly ConcurrentDictionary<long, bool> _boardsWithoutPlacement = new();

        private static void LogBoardWithoutPlacementOnce(long board)
        {
            if (_boardsWithoutPlacement.TryAdd(board, true))
                Console.WriteLine($"[Fight] Board {board} gives a side no walkable placement cell; " +
                                  "its fights are placed on its own walkable cells.");
        }

        /// <summary>
        /// A placement both sides can stand on, when the one drawn leaves a side without a single
        /// walkable cell of the board, or null when it is usable (or the board is not known):
        /// the first walkable cells of the board for the players, the last ones for the monsters,
        /// eight at most each. A board under sixteen fight cells fell to a fixed list made for
        /// other maps, cells that need not exist on it, and nobody could place.
        /// </summary>
        internal static (List<int> Blue, List<int> Red)? UsablePlacement(IReadOnlyList<int> blue, IReadOnlyList<int> red,
                                                                        IReadOnlySet<int>? walkable)
        {
            if (walkable == null || walkable.Count < 2) return null;
            if (blue.Any(walkable.Contains) && red.Any(walkable.Contains)) return null;
            var cells = walkable.Where(MapGeometry.IsValid).OrderBy(c => c).ToList();
            if (cells.Count < 2) return null;
            int each = Math.Min(PlacementLayout.PerTeam, cells.Count / 2);
            return (cells.Take(each).ToList(), cells.Skip(cells.Count - each).ToList());
        }

        /// <summary>
        /// Puts each fighter a quest's fight names a cell for on it (npc_fights «playerCell»,
        /// «allyCells», a monster's «cell»): the cell joins his side's placement, leaves the other
        /// side's, and whoever stood there takes his old cell -- or, from the other side, a free
        /// cell of his own side. A cell the board cannot be stood on is left to the board, said in
        /// the log. A monster the row starts off the board («offBoard») stands on its cell, a cell
        /// of the map the fight's ground does not hold, and takes no placement cell from either
        /// side: Zuhul behind the edge of the terrace.
        /// </summary>
        internal static void PinStartCells(FightInstance fight, Fighter player, IReadOnlyList<Fighter> allies,
                                           IReadOnlyList<Fighter> monsters, Managers.NpcFights.StartCells cells,
                                           IReadOnlySet<int>? walkable)
        {
            void PinOffBoard(Fighter who, int cell)
            {
                if (cell <= 0) return;
                if (!MapGeometry.IsValid(cell) || fight.Todos.Any(o => o != who && o.CellId == cell))
                {
                    Console.WriteLine($"[Fight] Off-board cell {cell} is not on the map or taken in board {fight.ArenaMapId}; " +
                                      $"fighter {who.Id} is placed by the board.");
                    return;
                }
                who.CellId = cell;
                fight.BluePlacementCells.Remove(cell);
                fight.RedPlacementCells.Remove(cell);
            }

            void Pin(Fighter who, int cell)
            {
                if (cell <= 0) return;
                if (!MapGeometry.IsValid(cell) || (walkable is { Count: > 0 } && !walkable.Contains(cell)))
                {
                    Console.WriteLine($"[Fight] Start cell {cell} cannot be stood on in board {fight.ArenaMapId}; " +
                                      $"fighter {who.Id} is placed by the board.");
                    return;
                }
                bool blue = fight.Azul.Contains(who);
                var own = blue ? fight.BluePlacementCells : fight.RedPlacementCells;
                var other = blue ? fight.RedPlacementCells : fight.BluePlacementCells;
                int old = who.CellId;
                var there = fight.Todos.FirstOrDefault(o => o != who && o.CellId == cell);
                if (there != null)
                {
                    bool sameSide = fight.Azul.Contains(there) == blue;
                    var theirs = sameSide ? own : other;
                    there.CellId = sameSide && old > 0
                        ? old
                        : theirs.FirstOrDefault(c => c != cell && !fight.Todos.Any(o => o.CellId == c), old);
                }
                who.CellId = cell;
                other.Remove(cell);
                if (!own.Contains(cell)) own.Add(cell);
            }

            for (int i = 0; i < monsters.Count && i < cells.Monsters.Count; i++)
            {
                if (cells.OffBoard(i)) PinOffBoard(monsters[i], cells.Monsters[i]);
                else Pin(monsters[i], cells.Monsters[i]);
            }
            Pin(player, cells.Player);
            for (int i = 0; i < allies.Count && i < cells.Allies.Count; i++) Pin(allies[i], cells.Allies[i]);
        }

        /// <summary>
        /// Where a monster starts once his side's flagged cells have run out: the nearest cell to
        /// them the fight can step on, nobody stands on, and the other side does not start on.
        /// Some boards flag fewer cells than the room sends monsters (the Ugah temple's fourth
        /// room flags two a side), and every monster past them used to start on the first one.
        /// </summary>
        internal static int CasillaDeColocacionSobrante(FightInstance fight, int desde)
        {
            var vistas = new HashSet<int> { desde };
            var cola = new Queue<int>();
            foreach (int roja in fight.RedPlacementCells) if (vistas.Add(roja)) cola.Enqueue(roja);
            cola.Enqueue(desde);
            while (cola.Count > 0)
            {
                int casilla = cola.Dequeue();
                if (MapGeometry.IsValid(casilla) && !Occupied(fight, casilla)
                    && !fight.BluePlacementCells.Contains(casilla) && PisableEnCombate(fight, casilla))
                    return casilla;
                foreach (int vecina in MapGeometry.GetNeighbors(casilla))
                    if (vistas.Count < 560 && vistas.Add(vecina)) cola.Enqueue(vecina);
            }
            return desde;
        }

        /// <summary>
        /// The cell a summon fits in: the one asked for, or a nearby free cell on the arena's
        /// walkable floor. The 560-cell grid also covers walls and water: Kwakwa's later Bwaks
        /// must not land there when the first one has occupied their initially shared cell.
        /// </summary>
        private static int CasillaLibreCerca(FightInstance fight, int deseada)
        {
            if (MapGeometry.IsValid(deseada) && PisableEnCombate(fight, deseada)
                && !Occupied(fight, deseada)) return deseada;
            foreach (int vecina in MapGeometry.GetNeighbors(deseada))
            {
                if (PisableEnCombate(fight, vecina) && !Occupied(fight, vecina)) return vecina;
            }
            foreach (int vecina in MapGeometry.GetNeighbors(deseada))
            {
                foreach (int lejos in MapGeometry.GetNeighbors(vecina))
                {
                    if (PisableEnCombate(fight, lejos) && !Occupied(fight, lejos)) return lejos;
                }
            }
            return -1;
        }

        /// <summary>
        /// Refreshing the life the player is missing.
        ///
        /// Only to him: the client keeps everybody else's bar by itself, subtracting the hits it sees
        /// go by, and takes its own from the cap plus this characteristic. In the 305 captures there is
        /// not a single send of 97 for a monster or for the rival player.
        ///
        /// It is wrapped in its jto/jwi, like any loose sheet.
        /// </summary>
        /// <summary>
        /// A blow on a treasure's chest, as Managers.TreasureFight judges it: the chest on legs takes
        /// a life from the Treasure; another one throws «environ 500 dégâts neutres» back at whoever
        /// struck and heals the Treasure of one -- the third time, all of his life.
        /// </summary>
        private static readonly Random _treasureDice = new();

        private static async Task TreasureBlowAsync(NetworkStream stream, FightInstance fight, Fighter caster, Fighter chest)
        {
            var treasure = Managers.TreasureFight.TreasureOf(fight, chest);
            if (treasure == null || caster == null || !caster.IsAlive) return;
            switch (Managers.TreasureFight.Judge(fight, caster, chest, _treasureDice))
            {
                case Managers.TreasureFight.Outcome.Right:
                    Program.LogDebug($"[Fight] {caster.Id} finds the chest on legs: the Treasure loses a life.");
                    // Through its invulnerability: it is what keeps every other blow off it, and
                    // its lives go only this way -- stopped by it, no hunt could ever be won.
                    await UnaParteDelGolpeAsync(stream, fight, caster, NeutralDamageEffect, 0, treasure, 1,
                                                throughInvulnerability: true);
                    if (treasure.IsAlive) await TheLegsMoveAsync(stream, fight, treasure);
                    return;
                case Managers.TreasureFight.Outcome.Wrong:
                    Program.LogDebug($"[Fight] {caster.Id} strikes a wrong chest.");
                    await UnaParteDelGolpeAsync(stream, fight, chest, NeutralDamageEffect, 0, caster,
                                                Managers.TreasureFight.WrongBlow);
                    if (treasure.IsAlive && treasure.CurrentHP < treasure.MaxHP)
                    {
                        treasure.CurrentHP++;
                        await ATodosAsync(fight, CombatActions.Heal(chest.Id, 1, treasure.Id));
                        await RefrescarLaVidaAsync(stream, fight, treasure, chest);
                    }
                    return;
                case Managers.TreasureFight.Outcome.Fatal:
                    Program.LogDebug($"[Fight] {caster.Id} strikes a wrong chest for the third time.");
                    await UnaParteDelGolpeAsync(stream, fight, chest, NeutralDamageEffect, 0, caster,
                                                caster.CurrentHP + caster.MaxHP * 10);
                    return;
            }
        }

        /// <summary>
        /// After a right blow, the legs go where Managers.TreasureFight drew them: Acalicanto's look
        /// off the chest that wore it and on the new one, cast by the Treasure as its 21349 does, so
        /// the chest the player sees on legs is the one judged right.
        /// </summary>
        private static async Task TheLegsMoveAsync(NetworkStream stream, FightInstance fight, Fighter treasure)
        {
            long onLegs = Managers.TreasureFight.OnLegs(fight);
            var chests = fight.Bando(treasure.TeamId)
                              .Where(f => f.IsAlive && Managers.TreasureFight.IsChest(f.MonsterId)).ToList();
            var next = chests.FirstOrDefault(c => c.Id == onLegs);
            if (next == null) return;
            foreach (var chest in chests.Where(c => c.Id != next.Id && Managers.TreasureFight.WearsTheLegs(c)))
            {
                await RemoveSpellRowsAsync(fight, chest, Managers.TreasureFight.LegsSpell);
                await AnnounceAppearanceAsync(fight, chest, chest.Buffs.AparienciaEn(fight.RoundNumber));
            }
            if (!Managers.TreasureFight.WearsTheLegs(next))
                await AplicarEfectosAsync(stream, fight, treasure, Managers.TreasureFight.LegsSpell, 1, next,
                                          Managers.EffectEngine.AlLanzar, next.CellId, armar: false, soloAlObjetivo: true);
            Program.LogDebug($"[Fight] The legs go to chest {next.Id}.");
        }

        /// <summary>«Daños Neutral», the effect the treasure's blows are shown as.</summary>
        private const int NeutralDamageEffect = 100;

        private static async Task RefrescarLaVidaAsync(NetworkStream stream, FightInstance fight,
                                                       Fighter quien, Fighter porQuien)
        {
            // Only a player carries the sheet; monsters and summons never get a 97.
            if (quien == null || quien.IsMonster || quien.EsInvocado) return;

            // AFTER EVERY CHANGE OF LIFE, WHOEVER CAUSED IT. This was gated to "only when he did
            // it to himself" for one night, on the strength of the real captures -- sixteen hits
            // and two 97 in a whole challenge -- and the night proved that THIS client does not
            // move its own bar without it: no regeneration, no 97, and a Rogue at 2400 of 2390
            // after 110 of damage, his own tooltip reading 100%. How the real client keeps its
            // own life with two 97 a fight is not measured; what moves this one is. The 24-08
            // note had it right: "sin esto le pegaban toda la pelea y su barra seguia llena".
            //
            // TO HIS OWN CLIENT, whoever is acting. The old guard compared against the character
            // of the CONNECTION being served, so in a duel the one being hit never got his sheet.
            // The measured rule stays: each client receives its own 97 and nobody else's.
            //
            // The parameter is kept for the log and for the day the real rule is understood.
            _ = porQuien;

            // A JondoBot has no client of his own: told to nobody, his bar moved only with the
            // blows and heals each client saw, and drifted from the server by whatever moved his
            // life without one -- erosion, vitality, a shield's share -- hundreds of points in a
            // team fight. His sheet goes to every client: they read any fighter's sheet (the AP
            // and MP ones go to all), and the real server has no JondoBots to measure.
            await ACadaUnoAsync(fight, async sesion =>
            {
                if (sesion.State.CharacterId != quien.Id && !quien.IsBot && sesion.State.SpectatingFightId == 0) return;

                await sesion.SendAsync(new Game.SequenceStartEvent(Game.SequenceType.Triggered));
                // The life he is missing against the maximum he started with (the sheet's 0, see
                // FullSheetOf). Its f8 stays empty: the client takes it off the life itself, not
                // off the top of the bar -- sent the erosion, every bar sat that much under.
                // Against the top his full sheet last gave the clients (its characteristic 0): the
                // client draws the life as that top plus this number, and takes each blow's
                // erosion off its bar's top by itself until the next sheet. Against the fight's
                // starting top, every bar sat what had been eroded under the server's once a sheet
                // had gone out mid-fight (54 under after 54 eroded); against the top of now, over
                // it by whatever was eroded since that sheet. Before any, the starting top.
                await sesion.SendAsync(new Game.FightRefreshCharacterStatsEvent(quien.Id,
                    new(0, Game.FightInvisibilityState.Visible, false,
                        [BoardStat(FightProtocol.TemporaryLifeMalus, LifeToldAgainstTheTop(quien), 0, 0, false)])));
                await sesion.SendAsync(new Game.SequenceEndEvent(fight.SiguienteAccion(), quien.Id));
            }, watching: true);
        }

        /// <summary>
        /// The number of the life sheet (97): his life against the top the client draws -- the
        /// top his full sheet last gave it, moved by every row of vitality on him, which the
        /// client adds to its bar by itself. Told against the bare top, a loss of vitality went
        /// off the bar twice: the astral shadow at 18 of 18 after 22 jumps drew -4.
        /// </summary>
        internal static int LifeToldAgainstTheTop(Fighter quien)
        {
            int vitality = quien.Buffs.Puestos.Where(Fighter.IsVitalityRow).Sum(r => r.Cuanto);
            // Before any full sheet, the top he started with: his maximum of now, which the rows
            // of vitality have moved, back where they found it and with what was eroded.
            int topTold = quien.LifeTopTold >= 0 ? quien.LifeTopTold : quien.MaxHP + quien.VidaErosionada - vitality;
            return quien.CurrentHP - (topTold + vitality);
        }

        /// <summary>Absorbs damage with shield points, reports how much was consumed and refreshes the total.</summary>
        private static async Task<(int Remaining, int ShieldLoss)> AbsorberElGolpeAsync(
            FightInstance fight, Fighter target, int damage, int notTheseShieldPoints = 0)
        {
            int before = target.PuntosDeEscudo;
            int remaining = target.PasarPorElEscudo(damage, notTheseShieldPoints);
            int shieldLoss = before - target.PuntosDeEscudo;
            if (shieldLoss == 0) return (remaining, 0);

            // The damage event carries shieldLoss for the purple floating number. Keep publishing
            // characteristic 96 as well so the fighter sheet has the authoritative remaining total.
            await ATodosAsync(fight, new Game.SequenceStartEvent(Game.SequenceType.Triggered));
            await FichaATodosAsync(fight, target.Id,
                Refresco(target, Managers.EffectEngine.ShieldCharacteristic, fight.RoundNumber));
            await ATodosAsync(fight, new Game.SequenceEndEvent(fight.SiguienteAccion(), target.Id));
            return (remaining, shieldLoss);
        }

        /// <summary>
        /// Whoever is on the aimed cell, on whichever side.
        ///
        /// It used to look only at the OPPOSING side, so aiming at an ally -- or at oneself, which is how
        /// buffs are cast -- returned nobody: the per-target cap did not count and the target block did
        /// not travel. Who the effect reaches is decided afterwards by the spell's own mask, which is
        /// what it is there for.
        /// </summary>
        /// <remarks>
        /// A cell of a big body is that fighter's: the Cólera de la Protectora's «hitbox», «vous
        /// pouvez cibler vos sorts sur n'importe quelle case de la zone et elle prendra les dégâts»
        /// (Dofus pour les noobs). Aimed at one of her eight cells, a spell that wants somebody on
        /// its cell found nobody there and was refused, and nothing counted against her caps.
        /// </remarks>
        internal static Fighter VictimAt(FightInstance fight, Fighter caster, int cell)
        {
            foreach (var uno in TodosLosCombatientes(fight))
            {
                if (uno.CellId == cell && uno.IsAlive && !uno.EstaCargado) return uno;
            }
            foreach (var uno in TodosLosCombatientes(fight))
            {
                if (uno.IsAlive && !uno.EstaCargado && uno.ExtraCells.Count > 0 && uno.ExtraCells.Contains(cell)) return uno;
            }
            return null;
        }

        /// <summary>The moves that travel as a jwe 4: the plain teleport and the symmetric ones.</summary>
        private static bool EsTeletransporte(int efecto)
            => efecto is Jondo.Unity.World.Combat.EffectSupport.Teleport or 1099 or 1100 or 1101 or 1104 or 1105 or 1106
                      or Jondo.Unity.World.Combat.EffectSupport.OutOfPrison or Jondo.Unity.World.Combat.EffectSupport.TeleportFacing;

        /// <summary>
        /// The copies of a fighter go: the switch back to visible and one 1029 per copy, in a
        /// sequence of their own (jto 6 in the capture), and off the board. At his turn start
        /// all of them, when he is hit all of them, when one is hit that one (see
        /// IllusionHitAsync).
        /// </summary>
        private static async Task DesvanecerLasIlusionesAsync(NetworkStream stream, FightInstance fight,
                                                               Fighter dueno)
        {
            if (dueno == null) return;
            if (dueno.Ilusiones.Count == 0)
            {
                // The copies went one by one, but he is still drawn as hidden on his own
                // side: the switch back is owed all the same, or he stays translucent for
                // the rest of the fight.
                if (dueno.HiddenAmongCopies) await VolverAVerseAsync(fight, dueno);
                return;
            }

            await ATodosAsync(fight, new Game.SequenceStartEvent(Game.SequenceType.TurnStart));
            await VolverAVerseAsync(fight, dueno);
            foreach (long id in dueno.Ilusiones.ToList())
            {
                await ATodosAsync(fight, CombatActions.IllusionGone(dueno.Id, id));
                fight.Quitar(fight.Buscar(id));
            }
            dueno.Ilusiones.Clear();
            await ATodosAsync(fight, new Game.SequenceEndEvent(fight.SiguienteAccion(), dueno.Id));
            Program.LogDebug($"[Fight] {dueno.Id}'s illusions vanish.");
        }

        /// <summary>
        /// The switch back to visible, to his own side, the only side that ever saw him
        /// hidden. Idempotent: nothing goes out when he is not hidden.
        /// </summary>
        private static async Task VolverAVerseAsync(FightInstance fight, Fighter dueno)
        {
            if (!dueno.HiddenAmongCopies) return;
            dueno.HiddenAmongCopies = false;
            await ASuBandoAsync(fight, dueno.TeamId, CombatActions.Visibility(dueno.Id, dueno.Id, Game.FightInvisibilityState.Visible));
        }

        /// <summary>
        /// The switch back to visible once the last invisibility row (150) of a fighter is gone:
        /// "jya 275, jwe 150 f34{f1=2 f4=Sram}" at frames 316-317 of "sram-invisibilidad", when
        /// the row ran out. Nothing goes out while another row still hides him.
        /// </summary>
        private static async Task<bool> VisibleOtraVezAsync(FightInstance fight, Fighter author, Fighter quien)
        {
            if (quien == null) return false;
            if (quien.Buffs.Puestos.Any(b => b.EffectId == Jondo.Unity.World.Combat.EffectSupport.Visibility && !b.Pendiente)) return false;
            // Moved unseen since he was last seen: the other side is shown where he really stands
            // before he shows -- they were never told his steps.
            if (quien.CellId != quien.HeldByFoesAt) await ShownWhereHeIsAsync(fight, quien, quien.CellId);
            quien.LastSeenCell = quien.CellId;
            quien.HeldByFoesAt = quien.CellId;
            quien.ToldInvisible = false;
            await ATodosAsync(fight, CombatActions.Visibility((author ?? quien).Id, quien.Id, Game.FightInvisibilityState.Visible));
            return true;
        }

        /// <summary>
        /// Direct damage takes the dealer's invisibility off, at once: "Infligir daños directos
        /// disipará inmediatamente la invisibilidad. Por otra parte, los daños de trampas, veneno y
        /// empuje permiten infligir daños sin perder la invisibilidad" (class sheet 1084674). His
        /// invisibility rows go, everybody is told he shows again, and what waits on it (IOFF:
        /// the Sram's critical bonus) goes off.
        /// </summary>
        private static async Task DisipaLaInvisibilidadAsync(NetworkStream stream, FightInstance fight, Fighter quien)
        {
            foreach (var row in quien.Buffs.Puestos.Where(b => b.EffectId == Jondo.Unity.World.Combat.EffectSupport.Visibility).ToList())
                if (quien.Buffs.QuitarFila(row))
                    await ATodosAsync(fight, new Game.FightEffectRemovedEvent(quien.Id, row.Numero));
            Program.LogDebug($"[Fight] {quien.Id} deals direct damage and shows again.");
            if (await VisibleOtraVezAsync(fight, quien, quien))
                await DispararAsync(stream, fight, quien, Managers.EffectEngine.AlVolverseVisible);
        }

        /// <summary>
        /// A copy takes a hit: it goes, and nothing else happens to it. The class sheet: "al
        /// primer golpe de daño"; a poison or anything that is not damage leaves it be, which
        /// is what <paramref name="fromTurnTrigger"/> tells apart. When it was the last one
        /// the original is shown again: with no copy left there is nobody to hide among.
        /// </summary>
        private static async Task IllusionHitAsync(NetworkStream stream, FightInstance fight, Fighter copia)
        {
            var dueno = fight.Buscar(copia.Invocador);
            await ATodosAsync(fight, CombatActions.IllusionGone(copia.Invocador, copia.Id));
            fight.Quitar(copia);
            dueno?.Ilusiones.Remove(copia.Id);
            Program.LogDebug($"[Fight] Illusion {copia.Id} vanishes on being hit.");

            if (dueno != null && dueno.Ilusiones.Count == 0) await VolverAVerseAsync(fight, dueno);
        }

        /// <summary>
        /// What a spell leaves behind, and telling the client.
        ///
        /// The engine decides what happens by reading the spell's EffectsJson and the effect catalogue;
        /// here it is only sent over the wire: a jxm for each buff, so that it appears on the panel, and
        /// a sheet for each characteristic that changed, so that the number is seen.
        ///
        /// Action and movement points are also touched ON THE SPOT, because a "+1 AP" or a "-2 AP" is
        /// not panel decoration: it changes what you have left to play that turn.
        /// </summary>
        /// <param name="tirada">
        /// The cast's draw of the random rows, the same one the blows were dealt from. Null
        /// for anything that is not a cast with blows of its own.
        /// </param>
        /// <param name="rondaDelEnganche">
        /// For a trigger fired off a hooked spell, the round the hook was put in; negative at
        /// a cast.
        /// </param>
        internal static async Task AplicarEfectosAsync(NetworkStream stream, FightInstance fight,
                                                      Fighter quienLanza, int hechizo, int grado,
                                                      Fighter objetivo, string disparador,
                                                      int celdaApuntada = -1, bool critico = false,
                                                      IReadOnlyList<Managers.SpellEffect> tirada = null,
                                                      int rondaDelEnganche = -1,
                                                      bool armar = true, bool soloAlObjetivo = false,
                                                      bool conducta = false, bool delayHoldsBackOnly = false,
                                                      bool orderedForgelance = false,
                                                      List<Managers.Outcome> preparedEffects = null)
        {
            fight.CastsUnderWay++;
            try
            {
                await AplicarEfectosSinMuertesAsync(stream, fight, quienLanza, hechizo, grado, objetivo, disparador,
                                                    celdaApuntada, critico, tirada, rondaDelEnganche, armar, soloAlObjetivo,
                                                    conducta, delayHoldsBackOnly, orderedForgelance, preparedEffects);
            }
            finally { fight.CastsUnderWay--; }
            // And whoever a row of vitality left with no life -- a dispel, a cut duration, a 406 --
            // falls now, his death's own doings first.
            await PendingDeathsAsync(stream, fight);
            // And whoever the cast took the invisibility from, whichever way -- Pala Fantomática
            // cutting its rounds short sent the 1075 and nothing more --, shows again.
            foreach (var shown in fight.Todos.Where(f => f.ToldInvisible && f.IsAlive && !Managers.MonsterTactics.IsInvisible(f)).ToList())
                await VisibleOtraVezAsync(fight, quienLanza, shown);
            // And who is in whose halo now, once the last of the casts one set off inside another is done.
            await SyncHalosAsync(stream, fight);
        }

        /// <summary>
        /// The ones life that went with no blow took more from than they had
        /// (<see cref="Fighter.PendingDeath"/>) -- a row of vitality going, a sacrifice, life
        /// given away --: what waits on their death goes off with them still standing at one
        /// point, and they fall as a blow's victim does, put down to whoever took that life. A
        /// Yopuka at 100 under Vitalidad's +1,000, struck for 150 and then stripped of it, is
        /// at -50: dead.
        /// </summary>
        internal static async Task PendingDeathsAsync(NetworkStream stream, FightInstance fight)
        {
            foreach (var quien in fight.Todos.Where(f => f.PendingDeath).ToList())
            {
                quien.PendingDeath = false;
                if (!quien.IsAlive) continue;
                var killer = fight.Buscar(quien.PendingDeathBy) ?? quien;
                if (!await AlMorirAsync(stream, fight, quien, killer) || !quien.IsAlive) continue;
                quien.CurrentHP = 0;
                await FallsAsync(stream, fight, killer.Id, quien);
                Program.LogDebug($"[Fight] {quien.Id} runs out of life: what went with no blow took more than he had.");
                await ChallengeWatcher.DiedAsync(fight, quien, false, killer);
                await ChallengeWatcher.AllyDiedAsync(fight, quien, killer);
                await CaenSusInvocadosAsync(stream, fight, quien);
                await ReenviarLaListaAsync(stream, fight);
                await ReconciliarLosMurosAsync(stream, fight);
                await AlMatarAsync(stream, fight, killer, quien);
            }
        }

        private static async Task AplicarEfectosSinMuertesAsync(NetworkStream stream, FightInstance fight,
                                                      Fighter quienLanza, int hechizo, int grado,
                                                      Fighter objetivo, string disparador,
                                                      int celdaApuntada, bool critico,
                                                      IReadOnlyList<Managers.SpellEffect> tirada,
                                                      int rondaDelEnganche,
                                                      bool armar, bool soloAlObjetivo,
                                                      bool conducta, bool delayHoldsBackOnly,
                                                      bool orderedForgelance,
                                                      List<Managers.Outcome> preparedEffects)
        {
            // A weapon's hit has no spell, only the rows it is handed (WeaponSideLinesAsync).
            if (hechizo == 0 && tirada == null) return;

            // The size of every bomb before anything happens, so that a combo granted from
            // inside a spell -- Mosquete, Kabúm, Último Aliento, a Detonador -- redraws the bomb
            // the way the turn-start combo does. The look is the one thing the client does not
            // work out from the 1060 buff on its own.
            var tamanosAntes = new Dictionary<long, int>();
            foreach (var bomba in TodosLosCombatientes(fight))
            {
                if (bomba != null && bomba.IsAlive && EsBomba(bomba.MonsterId))
                    tamanosAntes[bomba.Id] = Managers.Combo.SizeOf(bomba, fight.RoundNumber);
            }

            List<Managers.Outcome> consecuencias;
            try
            {
                fight.HoldChildrenForBirth = true;
                consecuencias = preparedEffects ?? Managers.EffectEngine.Resolver(fight, quienLanza, hechizo, grado,
                                                                 objetivo, disparador, fight.RoundNumber,
                                                                 hondo: 0,
                                                                 celdaApuntada: celdaApuntada,
                                                                 critico: critico,
                                                                 efectosSorteados: tirada,
                                                                 rondaDelEnganche: rondaDelEnganche,
                                                                 armar: armar, soloAlObjetivo: soloAlObjetivo,
                                                                 delayHoldsBackOnly: delayHoldsBackOnly,
                                                                 orderedForgelance: orderedForgelance);
            }
            catch (Exception ex)
            {
                Program.LogDebug($"[Fight] The effects engine choked on spell " +
                                 $"{hechizo}: {ex.Message}");
                Managers.FightInvariants.Choked(fight, hechizo, ex);
                return;
            }
            finally { fight.HoldChildrenForBirth = false; }
            if (consecuencias.Count == 0) return;

            // If the spell has something pending for later -- effects with a trigger that is not
            // "on cast" -- it is left noted on whoever carries it, to be able to fire it when the
            // time comes. It is what the Sentinel needs: its range drops only happen when walking,
            // and without remembering that the spell is still on there is no way.
            // At a cast, the spell and everything it chained; off a trigger, only what it
            // chained -- the fired spell keeps the hook it has. Furor's decay casts 28604 at
            // grade 3, whose own "1160 under TE" is what takes Furor I away a turn later.
            bool alLanzar = string.Equals(disparador, Managers.EffectEngine.AlLanzar, StringComparison.OrdinalIgnoreCase);

            // What a monster's behaviour leaves waiting is its behaviour still, when it comes; and
            // so is what a hook it re-arms every turn leaves (FightInstance.BehaviourWaitsOf).
            bool esperasDeSuConducta = conducta
                                       || (fight.BehaviourWaitsOf != 0 && fight.BehaviourWaitsOf == quienLanza?.Id);
            if (esperasDeSuConducta)
            {
                foreach (var c in consecuencias)
                {
                    if (c.Buff is { Pendiente: true } espera) espera.DeConducta = true;
                    if (!conducta) continue;
                    // A row that reads the blows, left by a spell the behaviour chained, is the
                    // monster's for the whole fight like the behaviour's own (EffectEngine): the
                    // Ush Galesh's 6264 casts 6238, which casts 6239, whose 1061 shares every blow
                    // between the two Ush; kept to the next round, the link broke after round one.
                    if (c.FilaEnganchada && c.Buff is { } fila && c.Efecto is { Duration: 0 } efecto
                        && Managers.EffectEngine.EsFilaQueLeeElGolpe(efecto.EffectId)
                        && !CountsItsRoundsOffATrigger(efecto, !alLanzar))
                        fila.CaducaEnRonda = -1;
                }
            }

            EngancharLoPendiente(consecuencias, hechizo, grado, quienLanza.Id, fight.RoundNumber,
                                 incluirElPropio: alLanzar, critico: critico, conducta: conducta,
                                 throughPortal: fight.CastThroughPortal, offATrigger: !alLanzar,
                                 celda: celdaApuntada,
                                 inItsCastersTurn: fight.CurrentFighter == null
                                                   || ItsCastersTurnHasCome(fight, fight.CurrentFighter, quienLanza.Id),
                                 afterItsCastersTurn: fight.CurrentFighter != null
                                                      && fight.TurnOrder.IndexOf(quienLanza) is int suSitio
                                                      && suSitio >= 0 && suSitio < fight.CurrentTurnIndex,
                                 ofAnAura: fight.CurrentGlyphType == GlifoDeAura && !Managers.PlayerSpells.Contains(hechizo));

            var fichas = new HashSet<(long Quien, int Caracteristica)>();
            var vidasCambiadas = new Dictionary<long, Fighter>();

            // What this cast sets off on the ones it touches -- a state put or taken, a push, a
            // teleport, points lost, a heal -- fired once everything has been told, in order.
            var disparos = new List<(Fighter Quien, string Disparador, Fighter Fuente)>();
            var yaDisparados = new HashSet<(long, string)>();
            // Once per bearer and trigger; per bearer, trigger and source for the ones that count
            // each fighter they touched. A state that comes back after it went (or goes after it
            // came) in the same cast changes again, and its trigger goes off again: the
            // Historiadora's two form picks at her turn start (33645) can draw the same form, and
            // its count (33571, under EON and EOFF) was taken down with nothing to put it back.
            void Disparo(Fighter quienSalta, string queSalta, Fighter fuente, bool unaVezPorFuente = false)
            {
                string clave = unaVezPorFuente && fuente != null ? queSalta + "@" + fuente.Id : queSalta;
                if (quienSalta == null || !yaDisparados.Add((quienSalta.Id, clave))) return;
                disparos.Add((quienSalta, queSalta, fuente));
                if (EstadoContrario(queSalta) is { } contrario) yaDisparados.Remove((quienSalta.Id, contrario));
            }

            // EVERY CHAINED CAST IS ANNOUNCED, once, before the first thing it does: the real
            // server sends a jwe 300 for each spell a 792 or a 1160 sets off -- "20577 by the
            // Tymador, 20497 by the bomb, 20500 by the bomb" at every combo -- and the client
            // draws the combo off that cast, not off the buff. Damage chains announce their own
            // per target (the rebound's animation, below) and are left alone here.
            // Per spell AND grade: Furor's cast announces 28604 twice, grade 1 (level 76314)
            // and then grade 3 (76316), and its decay announces the grade it falls to.
            var conDano = new HashSet<(int, int, long)>();
            foreach (var c in consecuencias)
            {
                if (c.NestedDamage && (c.HechizoOrigen, c.NivelOrigen) != (hechizo, grado))
                    conDano.Add((c.HechizoOrigen, c.NivelOrigen, (c.Caster ?? quienLanza).Id));
            }
            var anunciados = new HashSet<(int, int, long)>();
            var activados = new HashSet<(long, int, int)>();
            // Each rune goes off once per cast, however many of its 2023 rows reach it.
            var runasDisparadas = new HashSet<int>();
            var forgelanceRolls = new Dictionary<Managers.SpellEffect, int>();
            // An explosion rolls once for everybody it catches, and each bomb of a chain rolls its own:
            // 122 and 110 of one bomb (the second a cell further), 116 and 122 of the other two.
            var explosionRolls = new Dictionary<(long Bomb, Managers.SpellEffect Row), int>();
            bool forgelanceEffects = Managers.ForgelanceCombat.IsActor(fight, quienLanza);

            // The Lake Lance (23432) client asset binds THREE visual scripts:
            // 21158, 21066 (water effect 17371), and 21067. The current level's
            // effect rows only announce 21067 and 21158 (3792), leaving its water
            // script entirely absent. Supply only the missing visual action; never
            // invent a damage effect or duplicate it if newer data already sends it.
            if (orderedForgelance && forgelanceEffects && hechizo == 23432
                && disparador == Managers.EffectEngine.AlLanzar && celdaApuntada >= 0
                && consecuencias.Any(c => c.Marcador && c.Efecto?.EffectId == 3792
                    && c.Efecto.Value == 21067)
                && !consecuencias.Any(c => c.Marcador && c.Efecto?.EffectId == 3792
                    && c.Efecto.Value == 21066))
            {
                await ATodosAsync(fight, CombatActions.Script(quienLanza.Id, 3792,
                    grado, celdaApuntada, hechizo, 21066, critico));
            }

            // Whoever this cast has moved, so that his ground is stepped on once they are all
            // in place. Not during the walk: a glyph can move whoever steps on it again,
            // and then the order stops making sense.
            var movidos = new List<Fighter>();

            // Whom this cast threw: the K of whatever goes off on the end of the carry.
            Fighter thrown = null;

            // The creatures this cast has brought out, row by row: a spell that writes the same
            // summon twice over different zones and no draw (Sombra's 4104, a Globilum on X9 and
            // again on X5-10) gives the second as the fallback of the first, not as a second one.
            var nacidos = new List<(int Hechizo, int Grado, int Plantilla, int Forma, int Tamano, int Minimo)>();

            // A newborn's rows that wait for a child held back before them (HijoRetenidoParaElNacido).
            var loQueEspera = new List<(Managers.Outcome Hijo, Fighter Invoca, int Hechizo, int Grado, Fighter Nuevo, int Desde)>();

            Managers.EffectEngine.KillsFromTheCentre(consecuencias);
            bool bothStood = fight.SigueVivo(FightInstance.Azules) && fight.SigueVivo(FightInstance.Rojos);
            foreach (var c in consecuencias)
            {
                if (c.BlockedChallengeMove)
                {
                    await ChallengeWatcher.ForcedMoveAsync(fight, c.Caster ?? quienLanza, c.Sobre, false);
                    continue;
                }

                // A child held back for the creatures summoned before it: cast now they are born.
                if (c.HeldChild)
                {
                    if (c.HeldCaster is { IsAlive: true })
                    {
                        int heldCell = c.HeldAim?.CellId ?? c.HeldCell;
                        await AnunciarElEncadenadoAsync(fight, c.HeldCaster, c.Sobre ?? c.HeldCaster,
                                                        c.HeldSpell, c.HeldGrade, heldCell);
                        await AplicarEfectosAsync(stream, fight, c.HeldCaster, c.HeldSpell, c.HeldGrade,
                                                  c.Sobre, Managers.EffectEngine.AlLanzar, heldCell,
                                                  c.HeldCritical, conducta: conducta);
                    }
                    foreach (var espera in loQueEspera.Where(e => e.Hijo == c).ToList())
                    {
                        loQueEspera.Remove(espera);
                        await AplicarLoDelInvocadoAsync(stream, fight, espera.Invoca, espera.Hechizo, espera.Grado,
                                                        espera.Nuevo, conducta, desdeFila: espera.Desde);
                    }
                    continue;
                }
                // Forgelance rows are prepared before their damage is applied. A preceding
                // lethal hit invalidates later rows on that victim: its client sprite is gone.
                // Remove a prepared buff too; death hooks targeting living fighters still run.
                if (forgelanceEffects && c.Sobre is { IsAlive: false }
                    && !c.ForgelanceCast && c.Revive == 0)
                {
                    if (c.Buff != null) c.Sobre.Buffs.QuitarFila(c.Buff);
                    continue;
                }
                if (c.ForgelanceCast)
                {
                    int cell = c.CeldaDelLanzamiento >= 0 ? c.CeldaDelLanzamiento : c.Sobre?.CellId ?? c.Caster.CellId;
                    await AnnounceForgelanceChildAsync(fight, c.Caster, c.HechizoOrigen, c.NivelOrigen,
                        cell, c.Sobre is { IsAlive: true } ? c.Sobre : null);
                    continue;
                }
                if (!Managers.ForgelanceCombat.IsActor(fight, c.Caster ?? quienLanza)
                    && c.HechizoOrigen != 0 && (c.HechizoOrigen, c.NivelOrigen) != (hechizo, grado))
                {
                    var quienEncadena = c.Caster ?? quienLanza;
                    var clave = (c.HechizoOrigen, c.NivelOrigen, quienEncadena.Id);
                    if (!conDano.Contains(clave) && anunciados.Add(clave))
                    {
                        await AnunciarElEncadenadoAsync(fight, quienEncadena, c.Sobre ?? quienEncadena,
                                                        c.HechizoOrigen, c.NivelOrigen, c.CeldaDelLanzamiento);
                    }
                }

                if (c.EnganchePendiente) continue;

                // A client script failing a challenge (2877): broken if this fight has it fixed,
                // with the kwl and the notice any broken challenge sends; the row itself sends nothing.
                if (c.InvalidatesChallenge != 0)
                {
                    await ChallengeWatcher.FailAsync(fight, c.InvalidatesChallenge,
                        $"spell {c.HechizoOrigen} grade {c.NivelOrigen} of {(c.Caster ?? quienLanza).Id} fails it (2877)");
                    continue;
                }

                if (c.Sobre is { IsAlive: true } && c.Buff is not { Pendiente: true })
                    await ChallengeWatcher.MidSpecialEffectAppliedAsync(fight, c.Sobre, c.HechizoOrigen);

                // One moved off his carrier's shoulders is carried no more: off him first, and moved then.
                if (c.Mueve && c.Sobre is { CarriedBy: not 0 }) await SetDownAsync(stream, fight, c.Sobre);
                if (c.MueveTambien && c.Tambien is { CarriedBy: not 0 }) await SetDownAsync(stream, fight, c.Tambien);

                if (c.CambiaLaRecarga)
                {
                    if (!c.Sobre.IsMonster)
                    {
                        var suya = ClientPlaying(c.Sobre);
                        if (suya != null)
                            await suya.SendAsync(WaitsInThisRound(fight, c.Sobre));
                    }
                    continue;
                }

                if (c.ActivaSuelo != 0)
                {
                    var activador = c.Caster ?? quienLanza;
                    // Once per cast, however many its zone named: Inestabilidad's 1026 is "a,A" on
                    // the whole board, and run for each fighter it set the glyphs off again and again.
                    // The runes are counted one by one below, each where its row reached.
                    if (c.ActivaSuelo != Managers.EffectEngine.ActivaLasRunas
                        && !activados.Add((activador.Id, c.ActivaSuelo, c.Efecto.Value))) continue;
                    // The states he held as the spell reached this row: Runificación puts 296 and
                    // 6971 on him, sets the runes off and takes them away again in its later rows,
                    // which the engine has already resolved. The rune's rows ask for them ("A,*E296,
                    // *E6971"): read without them, no rune ever did anything. Back on him while they
                    // go off, and off again after.
                    var devueltos = new List<(Fighter Who, int State)>();
                    foreach (var (id, estados) in c.EstadosAlActivar ?? new Dictionary<long, HashSet<int>>())
                    {
                        if (fight.Buscar(id) is not { } quienEra) continue;
                        foreach (int estado in estados.Where(e => !quienEra.Buffs.TieneEstado(e)).ToList())
                        {
                            quienEra.Buffs.PonerEstado(estado);
                            devueltos.Add((quienEra, estado));
                        }
                    }
                    try
                    {
                        if (c.ActivaSuelo == Managers.EffectEngine.ActivaLasRunas)
                        {
                            // The runes in its zone (all of them over the whole map), each once: on
                            // whoever stands on it, or, with nobody there, on its own cell -- what it
                            // does over the whole map (Sobrecarga Rúnica's blow on its target, «por
                            // cada runa activada») or round an empty cell (Manifestación's push)
                            // needs nobody on it.
                            var runas = fight.Glifos.Where(g => g.Dueno == activador.Id && g.Tipo == 2022
                                                                && (c.CeldasActivadas == null || g.Casillas.Any(c.CeldasActivadas.Contains)))
                                                    .ToList();
                            foreach (var glifo in runas)
                            {
                                if (!runasDisparadas.Add(glifo.Id)) continue;
                                var encima = TodosLosCombatientes(fight).Where(f => f != null && f.IsAlive && glifo.Cubre(f.CellId)).ToList();
                                if (encima.Count == 0)
                                {
                                    await FireEmptyRuneAsync(stream, fight, glifo, activador);
                                    continue;
                                }
                                foreach (var quien in encima)
                                {
                                    if (!GlyphCatches(fight, glifo, quien, false)) continue;
                                    await FireOneGlyphAsync(stream, fight, glifo, quien, alPisar: false);
                                }
                            }
                            // A monster's rune is spent by setting it off.
                            foreach (var glifo in runas.Where(g => g.Cuando == Jondo.Unity.World.Fights.Disparo.AlActivarse))
                                glifo.Gastado = true;
                            var barridos = fight.BarrerLosGlifos();
                            foreach (var caido in barridos) await MarcaQuitadaAsync(fight, caido);
                            await AurasQueCaenAsync(stream, fight, barridos);
                            continue;
                        }

                        // "Activa las trampas": every trap in its zone, whoever laid it, goes off once
                        // from its centre on whoever stands in it -- the one on its centre first --
                        // and with nobody in it, it is spent for nothing.
                        if (c.ActivaSuelo == Managers.EffectEngine.ActivaLasTrampas)
                        {
                            var trampas = fight.Glifos.Where(g => !g.Gastado && g.Tipo == Managers.EffectEngine.ColocaUnaTrampa
                                                                  && (c.CeldasActivadas == null || g.Casillas.Any(c.CeldasActivadas.Contains)))
                                                      .ToList();
                            foreach (var trampa in trampas)
                            {
                                if (trampa.Gastado) continue;
                                var encima = TodosLosCombatientes(fight)
                                    .Where(f => f != null && f.IsAlive && trampa.Cubre(f.CellId))
                                    .OrderBy(f => f.CellId == trampa.Centro ? 0 : 1).ToList();
                                if (encima.Count == 0) { trampa.Gastado = true; continue; }
                                await FireOneGlyphAsync(stream, fight, trampa, encima[0], alPisar: true);
                                trampa.Gastado = true;
                            }
                            var barridas = fight.BarrerLosGlifos();
                            foreach (var caida in barridas) await MarcaQuitadaAsync(fight, caida);
                            continue;
                        }

                        // "Activa los glifos": the ones the spell in its value laid (any of his with
                        // none), and not an aura, which only goes off as it is laid. Each goes off once,
                        // on its activator standing in it and from its centre -- Inestabilidad's capture,
                        // frame 101: "307 {f1 290, f2 the Xelor, f4 7}", the Xelor alone sent back, with
                        // the enemy on the glyph's very centre left where he was.
                        var suyos = (c.GlifosAlActivar ?? fight.Glifos).Where(g => g.Dueno == activador.Id && g.Tipo != 2022 && g.Tipo != 400
                                                            && g.Cuando != Jondo.Unity.World.Fights.Disparo.AlPonerse
                                                            && (c.Efecto.Value == 0 || g.HechizoQueLoPuso == c.Efecto.Value))
                                                .ToList();
                        foreach (var glifo in suyos)
                        {
                            if (!Managers.PlayerSpells.Contains(glifo.HechizoQueLoPuso))
                            {
                                if (c.CeldasActivadas != null && !glifo.Casillas.Any(c.CeldasActivadas.Contains)) continue;
                                await FireMonsterGlyphWhereItLiesAsync(stream, fight, glifo, activador);
                                continue;
                            }
                            if (!fight.Glifos.Contains(glifo)) continue;
                            // Wherever he stands: Inestabilidad goes off as soon as the Xelor makes or
                            // spends a telefrag, in its glyph or out of it -- its 1026 is on the whole
                            // board -- and takes him alone back a cell. Held to its owner standing in
                            // it, a telefrag made from outside set nothing off.
                            if (!activador.IsAlive) continue;
                            await FireOneGlyphAsync(stream, fight, glifo, activador, alPisar: false,
                                                    celda: glifo.Centro >= 0 ? glifo.Centro : activador.CellId,
                                                    setOffByItsOwner: true);
                        }
                    }
                    finally
                    {
                        foreach (var (who, estado) in devueltos) who.Buffs.QuitarEstado(estado);
                    }
                    continue;
                }

                if (c.Revive > 0)
                {
                    var caidos = TodosLosCaidos(fight, c.Caster ?? quienLanza, c.Efecto);
                    if (caidos.Count > 0)
                    {
                        foreach (var caido in caidos)
                            if (!caido.IsAlive)
                                await ResucitarAsync(stream, fight, c.Caster ?? quienLanza, c.HechizoOrigen, c.NivelOrigen,
                                                     c.Efecto.EffectId, c.Revive, caido.CellId, c.Efecto, conducta, caido);
                        continue;
                    }
                    await ResucitarAsync(stream, fight, c.Caster ?? quienLanza, c.HechizoOrigen, c.NivelOrigen,
                                         c.Efecto.EffectId, c.Revive,
                                         c.CasillaDeLaInvocacion >= 0 ? c.CasillaDeLaInvocacion : celdaApuntada,
                                         c.Efecto, conducta);
                    continue;
                }

                // A glyph, a trap, an aura laid by the spell: shown, with its cells and the colour
                // its row carries. It fired unseen before -- the player died on a glyph he had no
                // way of seeing.
                if (c.Glifo != null)
                {
                    var dueno = c.Caster ?? quienLanza;
                    var glyph = c.Glifo;
                    // «Solo puede haber una runa por casilla. Si se lanzan dos hechizos elementales
                    // diferentes sobre la misma casilla, la primera runa será reemplazada por la
                    // segunda» (the Huppermage's sheet): the runes already on its cell go.
                    if (glyph.Tipo == RunaDelSuelo)
                    {
                        int donde = glyph.Centro >= 0 ? glyph.Centro : glyph.Casillas.FirstOrDefault();
                        foreach (var vieja in fight.Glifos.Where(g => g != glyph && g.Tipo == RunaDelSuelo && g.Cubre(donde)).ToList())
                        {
                            fight.Glifos.Remove(vieja);
                            await ATodosAsync(fight, CombatActions.GlyphGone(vieja.Dueno, vieja.Id));
                            Program.LogDebug($"[Fight] Rune {vieja.Id} on {donde} replaced by rune {glyph.Id}.");
                        }
                    }
                    bool lanceAura = Managers.ForgelanceCombat.IsAura(fight, glyph);
                    bool holmgang = glyph.Tipo == GlifoDeAura && c.HechizoOrigen == Managers.ForgelanceCombat.Holmgang
                        && Managers.ForgelanceCombat.Is(dueno);
                    int apuntada = glyph.Centro >= 0 ? glyph.Centro : glyph.Casillas.FirstOrDefault();
                    // As it is told now, for a client that comes back into the fight (MarksSeenBy).
                    glyph.GradoQueLoPuso = c.NivelOrigen;
                    if (glyph.Tipo == Managers.EffectEngine.ColocaUnaTrampa)
                    {
                        // A trap: its own jwe 400, and only for its owner's side -- «los adversarios
                        // podrán ver… casillas donde se active una trampa», the Sram's sheet says:
                        // before that they do not see it.
                        glyph.SoloParaSuBando = true;
                        glyph.OwnerSide = dueno.TeamId;
                        await ASuBandoAsync(fight, dueno.TeamId, CombatMarks.Trap(glyph, apuntada, c.HechizoOrigen, c.NivelOrigen));
                    }
                    else
                    {
                        await ATodosAsync(fight, lanceAura || holmgang ? CombatMarks.Aura(glyph, c.NivelOrigen)
                            : CombatMarks.Glyph(glyph, apuntada, c.HechizoOrigen, c.NivelOrigen));
                    }
                    Program.LogDebug($"[Fight] Glyph {c.Glifo.Id} of {dueno.Id}: {c.Glifo.Casillas.Count} cell(s) [{string.Join(",", c.Glifo.Casillas)}], " +
                                     $"casts {c.Glifo.Hechizo}, colour {c.Glifo.Color:X6}, drops in round {c.Glifo.CaducaEnRonda}.");
                    if (glyph.Cuando == Jondo.Unity.World.Fights.Disparo.AlPonerse && !holmgang
                        && (!lanceAura || glyph.Grado == 3))
                        await ApplyTheLaidAuraAsync(stream, fight, dueno, glyph);
                    else if (EsAuraDeMonstruo(glyph))
                        await AuraOnThoseAlreadyInItAsync(stream, fight, glyph);
                    continue;
                }

                // A mark that only shows (4040 prison glyph, 4074 preview): drawn, nothing fired.
                if (c.ShownMark != null)
                {
                    var shown = CombatMarks.Shown(c.ShownMark);
                    if (shown != null) await ATodosAsync(fight, shown);
                    // Never drawn, never taken off: no "mark gone" for an id the client never had.
                    else c.ShownMark.QuitadaAvisada = true;
                    Program.LogDebug($"[Fight] Mark {c.ShownMark.Id} ({c.Efecto.EffectId}) of {(c.Caster ?? quienLanza).Id}: " +
                                     $"{c.ShownMark.Casillas.Count} cell(s) [{string.Join(",", c.ShownMark.Casillas)}], value {c.ShownMark.Color}" +
                                     (shown == null ? ", not drawn (this protocol has no kind for it)." : "."));
                    continue;
                }

                // Cells taken off the board or given back (4076/4075): the fight's state is
                // already changed, nothing measured goes out for them.
                if (c.CellsSwitched != null)
                {
                    Program.LogDebug($"[Fight] Effect {c.Efecto.EffectId} of spell {hechizo} by {(c.Caster ?? quienLanza).Id}: " +
                                     $"cells [{string.Join(",", c.CellsSwitched)}]; off the board now [{string.Join(",", fight.DisabledCells)}], " +
                                     $"added to it [{string.Join(",", fight.EnabledCells)}].");
                    continue;
                }

                // A body's cells taken or given back (2191/2193): the fight holds them already
                // (Fighter.ExtraCells); the client is told each one, as the action carries a cell.
                if (c.HitboxCells != null)
                {
                    var owner = c.Caster ?? quienLanza;
                    bool taken = c.Efecto.EffectId == Jondo.Unity.World.Combat.EffectSupport.CreateHitbox;
                    foreach (int bodyCell in c.HitboxCells)
                        await ATodosAsync(fight, taken ? CombatActions.CreateHitbox(owner.Id, bodyCell)
                                                       : CombatActions.RemoveHitbox(owner.Id, bodyCell));
                    Program.LogDebug($"[Fight] Effect {c.Efecto.EffectId} of spell {hechizo}: {owner.Id}'s body " +
                                     $"{(taken ? "takes" : "gives back")} [{string.Join(",", c.HitboxCells)}]; " +
                                     $"it holds [{string.Join(",", owner.ExtraCells)}] besides {owner.CellId}.");
                    continue;
                }

                // The portals (FightPortals.cs): laid, switched off, gone through.
                if (c.PortalAt >= 0)
                {
                    await LayPortalAsync(fight, c.Caster ?? quienLanza, c);
                    continue;
                }
                if (c.PortalsGoneAt != null)
                {
                    await RemovePortalsAsync(fight, c.PortalsGoneAt);
                    continue;
                }
                if (c.PortalsOffAt != null)
                {
                    await SwitchPortalsOffAsync(fight, c.Caster ?? quienLanza, c.PortalsOffAt);
                    continue;
                }
                if (c.Teleportal)
                {
                    if (await CrossPortalAsync(stream, fight, c.Sobre, walkedIn: false)) movidos.Add(c.Sobre);
                    continue;
                }

                // Lazo Espiritual's bond (2184): the bearer walks up to the caster.
                if (c.Follows > 0)
                {
                    await FollowAsync(fight, c.Sobre, c.Caster ?? quienLanza, c.Follows);
                    continue;
                }

                // "Sigue al objetivo" (2187): the caster walks up to the target with his MP.
                if (c.ApproachesTarget)
                {
                    await ApproachAsync(stream, fight, c.Caster ?? quienLanza, c.Sobre);
                    continue;
                }

                if (c.Efecto.Delay <= 0 && (c.PuntosEsquivados > 0 || c.Cuanto < 0))
                {
                    int stat = c.PuntosEsquivados > 0 && c.Caracteristica == 0
                        ? (c.Efecto.EffectId is 1079 or 101 or 84 or 440 ? ActionPointsCharacteristic : MovementPointsCharacteristic)
                        : c.Caracteristica;
                    await ChallengeWatcher.RemovalAsync(fight, c.Caster ?? quienLanza, c.Sobre, stat, c.Cuanto, c.PuntosEsquivados);
                }

                // What the target dodged of a removal goes out first, and a removal dodged
                // whole is nothing more than that.
                if (c.PuntosEsquivados > 0)
                {
                    await ATodosAsync(fight, CombatActions.PointsDodged(quienLanza.Id, c.Caracteristica == ActionPointsCharacteristic || c.Efecto.EffectId is 1079 or 101 or 84 or 440
                                ? ActionPointsCharacteristic : MovementPointsCharacteristic, c.Sobre.Id, c.PuntosEsquivados));
                    Program.LogDebug($"[POINTS] {c.Sobre.Id} dodges {c.PuntosEsquivados} point(s) of effect " +
                                     $"{c.Efecto.EffectId} of spell {hechizo}.");
                    if (c.Buff == null && c.Caracteristica == 0)
                    {
                        // Dodged whole, it was still an attempt, and the attempt is what the items
                        // wait on: Rey Bajo la Montana "cuando el portador realiza o sufre un intento
                        // de retirada de PA o PM", Sabiduria Wabbit, Prueba de la Balanza, Puntualidad
                        // de Henual. Read off the removal only, they missed every blow dodged in full.
                        var intenta = c.Caster ?? quienLanza;
                        if (intenta.TeamId != c.Sobre.TeamId)
                        {
                            bool deAccion = c.Efecto.EffectId is 1079 or 101 or 84 or 440;
                            Disparo(c.Sobre, deAccion ? Managers.EffectEngine.AlPerderPA : Managers.EffectEngine.AlPerderPM, quienLanza);
                            Disparo(intenta, deAccion ? "CAPA" : "CMPA", c.Sobre, unaVezPorFuente: true);
                        }
                        continue;
                    }
                }

                // The 3793 going off now: an action on the target's cell, and nothing kept.
                if (c.Marcador)
                {
                    await ATodosAsync(fight,
                        c.Efecto.EffectId == 3792 && Managers.ForgelanceCombat.IsActor(fight, c.Caster ?? quienLanza)
                            ? CombatActions.Script((c.Caster ?? quienLanza).Id, 3792, c.NivelOrigen,
                                c.CeldaDelLanzamiento >= 0 ? c.CeldaDelLanzamiento : c.Sobre.CellId,
                                c.HechizoOrigen, c.Efecto.Value, c.Critico)
                            : CombatActions.Script(quienLanza.Id, FightProtocol.ScriptMarker, c.NivelOrigen,
                                c.Sobre.CellId, c.HechizoOrigen, c.Efecto.Value, false));
                    continue;
                }

                // 141: it kills, and through the same road as a hit, so that it is announced the same,
                // the summons drop the same and the fight ends the same.
                if (c.Fulmina)
                {
                    if (!c.Sobre.IsAlive) continue;
                    // With a side gone the fight is over, and the same cast takes nobody else.
                    if (bothStood && (!fight.SigueVivo(FightInstance.Azules) || !fight.SigueVivo(FightInstance.Rojos))) continue;

                    Program.LogDebug($"[Fight] {(c.Caster ?? quienLanza).Id} strikes down " +
                                     $"{c.Sobre.Id} with spell {c.HechizoOrigen} " +
                                     $"({c.Sobre.CurrentHP} life).");

                    int dondeEstaba = c.Sobre.CellId;
                    await UnGolpeAsync(stream, fight, c.Caster ?? quienLanza, c.HechizoOrigen,
                                       c.Efecto, 0, c.Sobre, 0, 0, false, 0, fulmina: true);

                    // 405, «kill and replace»: the Reaping brings the creature out ON THE CELL of the one
                    // who has just fallen, not next to the caster. If the dead one has not left his place
                    // free, the summon looks for room like any other.
                    if (c.Invoca != 0)
                    {
                        await InvocarAsync(stream, fight, quienLanza, c.Invoca,
                                           GradoDeLaInvocacion(c, hechizo, grado),
                                           c.EnLaCasillaDelMuerto ? dondeEstaba : celdaApuntada,
                                           c.Efecto.EffectId);
                    }
                    continue;
                }

                // Life that goes without being a hit -- the «-N% HP» -- and life that is transferred.
                // They do not go through the damage engine on purpose: there is no element, nor
                // resistances, nor criticals to apply, and putting them through there would invent
                // all three for them.
                if (c.VidaQueSeVa > 0)
                {
                    // An invulnerable fighter loses none of it either, except to his own spell's cost:
                    // the Verglasseur's Braquage took 75% of an invulnerable fighter's life through
                    // the state, where every blow of the same fight was cancelled. «His own» follows
                    // the chain back to its root: the Pistiloso's Flojerismo hands its victim a
                    // disease the victim «casts» on himself, and through that it took a quarter of an
                    // invulnerable fighter's life twice in one cast.
                    if (c.Sobre != (c.RootCaster ?? c.Caster ?? quienLanza) && SpellStates.IsInvulnerable(c.Sobre))
                    {
                        Program.LogDebug($"[Fight] {c.Sobre.Id} is invulnerable: effect {c.Efecto.EffectId} " +
                                         $"takes none of its {c.VidaQueSeVa} life.");
                        continue;
                    }
                    int leQuedaba = c.Sobre.CurrentHP;
                    // A spell's life cost is not soaked up by the shield it buys: Trance's "-70% PdV"
                    // on the Zobal and its shield on him resolve together, and the shield, already
                    // on him, took the whole cost -- the spell was free.
                    int deEsteHechizo = consecuencias.Where(o => o.Sobre == c.Sobre && o.Escudo > 0 && o.HechizoOrigen == c.HechizoOrigen)
                                                     .Sum(o => o.Escudo);
                    var absorcion = await AbsorberElGolpeAsync(fight, c.Sobre, c.VidaQueSeVa, deEsteHechizo);
                    // Worked out when the spell was resolved, and the life may have gone down since:
                    // Libación's 30% of 1,280 landed on 281, its own 1075 having taken a vitality
                    // bonus away in between. More than he has, and he falls with the cast.
                    int sePierde = absorcion.Remaining;
                    var umbralDelPorcentaje = UmbralQueFrena(fight, c.Sobre, ref sePierde);
                    c.Sobre.LoseLife(sePierde, (c.Caster ?? quienLanza).Id);
                    await CrossTheThresholdAsync(stream, fight, c.Sobre, umbralDelPorcentaje, sePierde);
                    if (c.Sobre.CurrentHP < leQuedaba || c.Sobre.PendingDeath)
                        await ChallengeWatcher.TotemLifeLostAsync(fight, c.Sobre);
                    Program.LogDebug($"[Fight] {c.Sobre.Id} loses {c.VidaQueSeVa} life " +
                                     $"({leQuedaba} -> {c.Sobre.CurrentHP}) to effect " +
                                     $"{c.Efecto.EffectId}.");
                    await RefrescarLaVidaAsync(stream, fight, c.Sobre, quienLanza);
                    // Life gone that was no blow (DV), and life changed (LPU): what the Sacrogito's
                    // Sufrimiento is worked out again on -- his own spells' "-N% PdV".
                    Disparo(c.Sobre, "DV", quienLanza);
                    Disparo(c.Sobre, Managers.EffectEngine.LifePointsChanged, quienLanza);
                    continue;
                }

                // "Duración de los efectos: -N" (1075): the server shortened the rows already, and
                // the client shortens its panel off this frame -- f19 {f1: -N, f2: whose} (every
                // Eniripsa capture). Untold, Regulador's two-round poison lasted one and still
                // read two.
                if (c.RondasAcortadas > 0)
                {
                    await ATodosAsync(fight, CombatActions.EffectsDuration((c.Caster ?? quienLanza).Id, c.Sobre.Id, -c.RondasAcortadas));
                    Program.LogDebug($"[Fight] {c.Sobre.Id}'s buffs lose {c.RondasAcortadas} round(s) " +
                                     $"to spell {c.HechizoOrigen}; {c.EmbrujosCaidos} drop.");
                    // The client drops the rows that fell off this frame by itself; what they gave
                    // goes out again, as for a dispel: the sheet here, the spell modifiers' hnd or
                    // hnk after the cast (BuffsQuitados).
                    foreach (var vuelve in EstadosQueVuelven(c.Sobre, c.BuffsQuitados))
                        Disparo(c.Sobre, vuelve, quienLanza);
                    foreach (var caido in c.BuffsQuitados)
                    {
                        if (caido.Estado != 0 && caido.EffectId == Jondo.Unity.World.Combat.EffectSupport.AddState
                            && !c.Sobre.Buffs.TieneEstado(caido.Estado))
                            Disparo(c.Sobre, Managers.EffectEngine.AlQuitarseElEstado(caido.Estado), quienLanza);
                        if (caido.EffectId == Managers.EffectEngine.ShieldPanelEffect)
                            fichas.Add((c.Sobre.Id, Managers.EffectEngine.ShieldCharacteristic));
                        else if (caido.Caracteristica != 0 && caido.Caracteristica != ActionPointsCharacteristic
                                 && caido.Caracteristica != MovementPointsCharacteristic)
                            fichas.Add((c.Sobre.Id, caido.Caracteristica));
                    }
                    continue;
                }

                if (c.VidaTransferida > 0)
                {
                    var daLaVida = c.Caster ?? quienLanza;
                    daLaVida.LoseLife(c.VidaTransferida, daLaVida.Id);
                    // Given life is healing: an incurable one takes none of it, though the giver
                    // has still given it.
                    if (!Managers.SpellStates.IsIncurable(c.Sobre))
                        c.Sobre.CurrentHP = Math.Min(c.Sobre.MaxHP,
                                                     c.Sobre.CurrentHP + c.VidaTransferida);

                    Program.LogDebug($"[Fight] {daLaVida.Id} passes {c.VidaTransferida} life " +
                                     $"to {c.Sobre.Id}.");

                    await RefrescarLaVidaAsync(stream, fight, daLaVida, quienLanza);
                    await RefrescarLaVidaAsync(stream, fight, c.Sobre, quienLanza);
                    Disparo(daLaVida, "DV", quienLanza);
                    Disparo(daLaVida, Managers.EffectEngine.LifePointsChanged, quienLanza);
                    Disparo(c.Sobre, Managers.EffectEngine.LifePointsChanged, quienLanza);
                    continue;
                }

                if (c.NestedDamage)
                {
                    Fighter animationCaster = c.AnimationCaster ?? c.Caster ?? quienLanza;
                    var animationGrade = LimitesDeGrado(c.HechizoOrigen, c.NivelOrigen);
                    bool forgelance = Managers.ForgelanceCombat.IsActor(fight, c.Caster ?? quienLanza);
                    if (animationGrade.LevelId > 0 && !forgelance)
                    {
                        // To EVERYBODY, not to the socket being served. Both sides have to see the
                        // bounce animation: against monsters it made no difference because there is only
                        // one person watching, but in a challenge or a koliseo the rival did not see
                        // from where to where the arrow jumps.
                        await ATodosAsync(fight, CombatActions.Cast(
                                    animationCaster.Id, c.Sobre.Id, c.Sobre.CellId,
                                    c.HechizoOrigen, animationGrade.LevelId,
                                    c.CriticalDamage));
                        Program.LogDebug($"[Fight] Nested spell {c.HechizoOrigen} animation " +
                                         $"{animationCaster.Id} -> {c.Sobre.Id} on cell " +
                                         $"{c.Sobre.CellId} (level {animationGrade.LevelId}).");
                    }

                    int lifeBefore = c.Sobre.CurrentHP;
                    int damageRoll;
                    if (forgelance)
                    {
                        if (!forgelanceRolls.TryGetValue(c.Efecto, out damageRoll))
                            forgelanceRolls[c.Efecto] = damageRoll = TirarElDado(c.Efecto);
                    }
                    else if (c.NetworkCombo != null)
                    {
                        if (!explosionRolls.TryGetValue((c.Caster.Id, c.Efecto), out damageRoll))
                            explosionRolls[(c.Caster.Id, c.Efecto)] = damageRoll = TirarElDado(c.Efecto);
                    }
                    else damageRoll = TirarElDado(c.Efecto);
                    await UnGolpeAsync(
                        stream, fight, c.Caster ?? quienLanza, c.HechizoOrigen, c.Efecto,
                        c.DamageElement, c.Sobre, damageRoll, c.DamageDistance,
                        c.CriticalDamage, c.DamageSpellBonus,
                        fromTurnTrigger: disparador != Managers.EffectEngine.AlLanzar,
                        turnTrigger: disparador, ignoreReappliedShield: c.IgnoreReappliedShield,
                        networkCombo: c.NetworkCombo);
                    if (c.Sobre.IsAlive && c.Sobre.CurrentHP != lifeBefore)
                        await RefrescarLaVidaAsync(stream, fight, c.Sobre, quienLanza);
                    continue;
                }

                // His vitality moved (V), up (VA) or down (VM): the same items' life read again.
                if ((c.Caracteristica == VitalityCharacteristicId || c.Buff?.Caracteristica == VitalityCharacteristicId)
                    && (c.Buff?.Cuanto ?? c.Cuanto) != 0 && c.Sobre != null)
                {
                    Disparo(c.Sobre, "V", quienLanza);
                    Disparo(c.Sobre, (c.Buff?.Cuanto ?? c.Cuanto) > 0 ? "VA" : "VM", quienLanza);
                    // The client moves the life with the vitality itself; told the life the server
                    // holds, it draws a malus that stopped at one point as one point.
                    if (c.Sobre.IsAlive) await RefrescarLaVidaAsync(stream, fight, c.Sobre, quienLanza);
                }

                if (c.Cuanto < 0 && c.Caracteristica is ActionPointsCharacteristic or MovementPointsCharacteristic or AlcanceCaracteristica)
                    Minawax.Slow(c.Sobre, quienLanza);
                if (c.Caracteristica == ActionPointsCharacteristic || c.Caracteristica == MovementPointsCharacteristic)
                {
                    // The points in his hand change only while he is the one playing: outside
                    // his turn, what he had left when his last turn ended is nobody's business,
                    // and the row itself is what his next turn starts with. No jwe 101/127 for
                    // it: in the 74 removals of the class captures none travels, the sheet and
                    // the row do the telling.
                    //
                    // TRACE to measure point removal: if the number seen on screen does not match
                    // this one, the mismatch is the client's and not ours.
                    bool deAccion = c.Caracteristica == ActionPointsCharacteristic;
                    bool enSuTurno = fight.CurrentFighter == c.Sobre;
                    if (c.Cuanto < 0 && quienLanza.TeamId != c.Sobre.TeamId)
                    {
                        Disparo(c.Sobre, deAccion ? Managers.EffectEngine.AlPerderPA : Managers.EffectEngine.AlPerderPM, quienLanza);
                        // And the one who tried (CAPA / CMPA): when the bearer makes or suffers an
                        // attempt to take AP or MP away (Rey Bajo la Montana's sheet).
                        Disparo(c.Caster ?? quienLanza, deAccion ? "CAPA" : "CMPA", c.Sobre, unaVezPorFuente: true);
                    }
                    // And the one who took them (CAPAS/CMPAS), once for each fighter who lost
                    // some: Zarzas Agresivas gives "1 PM al lanzador por enemigo alcanzado".
                    var quienQuita = c.Caster ?? quienLanza;
                    if (c.Cuanto < 0 && quienQuita != null && quienQuita != c.Sobre)
                        Disparo(quienQuita, deAccion ? Managers.EffectEngine.AlQuitarPA : Managers.EffectEngine.AlQuitarPM,
                                c.Sobre, unaVezPorFuente: true);
                    int antes = deAccion ? c.Sobre.CurrentAP : c.Sobre.CurrentMP;
                    // A row that replaced older ones of its entry (the level's maxStack) gives
                    // only the difference: what they gave goes with them. Pacto Bestial's +2 AP
                    // "se prolonga" with each creature it sacrifices, it does not pile up -- and
                    // the four it ate on being cast took the Osamodas from 7 AP to 15 with one
                    // +2 row on him.
                    int yaDado = c.Relevados?.Where(r => r.Caracteristica == c.Caracteristica && r.Vivo(fight.RoundNumber))
                                             .Sum(r => r.Cuanto) ?? 0;
                    if (enSuTurno)
                    {
                        if (deAccion) c.Sobre.CurrentAP = Math.Max(0, c.Sobre.CurrentAP + c.Cuanto - yaDado);
                        else c.Sobre.CurrentMP = Math.Max(0, c.Sobre.CurrentMP + c.Cuanto - yaDado);
                    }
                    Program.LogDebug($"[POINTS] {(deAccion ? "AP" : "MP")} of {c.Sobre.Id}: {antes} -> " +
                                     $"{(deAccion ? c.Sobre.CurrentAP : c.Sobre.CurrentMP)} ({c.Cuanto:+#;-#;0}) from " +
                                     $"effect {c.Efecto.EffectId} of spell {hechizo}" +
                                     (enSuTurno ? "" : " (outside its turn: it counts for the next one)") +
                                     $"; cap {(deAccion ? c.Sobre.MaxAP : c.Sobre.MaxMP)}, buffs on top: " +
                                     $"{c.Sobre.Buffs.De(c.Caracteristica, fight.RoundNumber)}");

                    // AP given back (120) go out at once: the sheet in its own short sequence,
                    // then "jwe 120 f20{f1=N f2=who}" -- Neutral's frames 8-11, and 116 more.
                    if (c.Efecto.EffectId == Managers.EffectEngine.DevuelvePA && c.Cuanto > 0)
                    {
                        await AnnouncePointsAsync(fight, c.Sobre, ActionPointsCharacteristic, c.Sobre.CurrentAP);
                        await ATodosAsync(fight, CombatActions.Points((c.Caster ?? quienLanza).Id, Managers.EffectEngine.DevuelvePA, c.Sobre.Id, Math.Abs(c.Cuanto)));
                        continue;
                    }

                    fichas.Add((c.Sobre.Id, c.Caracteristica));
                }
                else if (c.Caracteristica != 0)
                {
                    // And ANY OTHER characteristic the buff moved: power, range, damages… Nothing was
                    // touched here, so a "+250 power" was noted in the engine -- and the damage really
                    // went up -- but the client's panel kept showing the old number, and it looked as if
                    // the buff did nothing.
                    fichas.Add((c.Sobre.Id, c.Caracteristica));

                    // Range taken away by somebody else (R): Desprendimiento "ocasiona daños de
                    // tierra si el objetivo sufre una retirada de alcance".
                    if (c.Caracteristica == AlcanceCaracteristica && c.Cuanto < 0 && c.Sobre != quienLanza)
                        Disparo(c.Sobre, Managers.EffectEngine.AlPerderAlcance, quienLanza);
                }

                // The shield's sheet entry, and the caster's turn end when the effect asks for
                // it (Tymadura's 1031), once everything of this cast has gone out.
                if (c.Escudo > 0)
                {
                    fichas.Add((c.Sobre.Id, Managers.EffectEngine.ShieldCharacteristic));
                    var escudos = StatisticsBehind(fight, quienLanza);
                    if (escudos != null) escudos.ShieldsGiven += c.Escudo;
                    // And whoever put it has put a shield (CS), once for the cast.
                    Disparo(c.Caster ?? quienLanza, Managers.EffectEngine.AlPonerEscudo, c.Sobre);
                }
                if (c.AcabaElTurno) fight.EndTurnRequested = true;
                if (c.EndsTheFight && fight.WonByEffect < 0) fight.WonByEffect = c.Efecto.DiceNum;
                if (c.PlaysTwice > 0 && c.Caster != null) fight.PlayTwiceARound(c.Caster.Id, c.PlaysTwice);
                if (c.ScenePhase)
                {
                    // The bosses' phase II: the Reina's Volonté de la Princesse, Pommeau and Lame;
                    // the Princesa's Volonté de la Reine.
                    await Managers.GuildRaidReina.SecondPhaseAsync(stream, fight, quienLanza);
                    await Managers.GuildRaidPrincesa.SecondPhaseAsync(stream, fight, quienLanza);
                    await Managers.GuildRaidWillorque.OnSceneAsync(stream, fight, quienLanza);
                    continue;
                }
                if (c.Choice > 0)
                {
                    // A choice for him to answer: a trial's guardian or hero (FightIncarnation).
                    await ProposeChoiceAsync(fight, c.Sobre, c.Choice);
                    continue;
                }
                if (c.SpellBarChanged)
                {
                    // His bar drawn again, to him.
                    var suyo = c.Sobre;
                    await ACadaUnoAsync(fight, async sesion =>
                    {
                        if (sesion.State.CharacterId == suyo.Id) await RefreshPlayerSpellBarAsync(sesion);
                        // A hero has no client of his own: it is drawn on that of whoever plays him.
                        else if (suyo.IsPlayedAlly && suyo.IsCharacter && suyo.ControlledBy(sesion.State.CharacterId))
                            await sesion.SendAsync(PlayedAllyContext(suyo, sesion.State.CharacterId));
                    });
                    continue;
                }
                if (c.Staging >= 0)
                {
                    // Only a staging the fight's map has, as the raids' stagings read it.
                    if (Managers.GuildRaidStagings.Of(fight.MapId).Any(s => s.Id == c.Staging))
                        await ATodosAsync(fight, CombatActions.TriggerStaging(quienLanza.Id, c.Staging, c.Efecto.DiceSide > 0 ? c.Efecto.DiceSide : 100));
                    continue;
                }

                // A steal hands its points over as a row of its own on the caster (Steals), which
                // the points branch above has already put in his hand.

                // Heals.
                if (c.Cura > 0)
                {
                    await ATodosAsync(fight, CombatActions.Heal(quienLanza.Id, c.Cura, c.Sobre.Id));
                    AnotarLaCura(fight, quienLanza, c.Sobre, c.Cura);
                    Program.LogDebug($"[Fight] {quienLanza.Id} heals {c.Cura} to {c.Sobre.Id}; " +
                                     $"left at {c.Sobre.CurrentHP}/{c.Sobre.MaxHP}.");

                    // Heartless: healing oneself is fine, being healed by somebody else is not.
                    await ChallengeWatcher.HealedAsync(fight, quienLanza, c.Sobre);
                    if (hechizo == 0 && c.Efecto.EffectId == HealingWeaponLine)
                        await ChallengeWatcher.WeaponEffectAsync(fight, quienLanza);
                    Disparo(c.Sobre, Managers.EffectEngine.AlSerCurado, quienLanza);
                    Disparo(quienLanza, Managers.EffectEngine.AlCurar, c.Sobre);

                    // The absolute sheet goes out once, after every consequence.
                    vidasCambiadas[c.Sobre.Id] = c.Sobre;
                    continue;
                }

                // The ones that bring a creature onto the board.
                if (c.Invoca != 0)
                {
                    // Owned by whoever cast the spell that summons -- a sub-cast's own caster -- at
                    // the grade its row names; and what the spell writes for it ("U") done on it.
                    var invoca = c.Caster ?? quienLanza;
                    // A character's summon of one cell aimed at a taken one is not born: an
                    // Eniripsa's ánimo on an ally gives its bonus and no fairy -- «cuando se usan
                    // estos hechizos en espacio vacío, sirven para invocar hadas». It looked for the
                    // nearest free cell and a fairy came out beside every ánimo.
                    int aimedForIt = c.CasillaDeLaInvocacion >= 0 ? c.CasillaDeLaInvocacion : celdaApuntada;
                    if (!invoca.IsMonster && aimedForIt >= 0 && c.Efecto.CeldasFijas.Count == 0
                        && (c.Efecto.Forma == 'P' || c.Efecto.Forma == 'C' && c.Efecto.Tamano == 0)
                        && TodosLosCombatientes(fight).Any(f => f != null && f.IsAlive && !f.Muriendo && f.CellId == aimedForIt))
                    {
                        Program.LogDebug($"[Fight] {invoca.Id} summons {c.Invoca} on cell {aimedForIt}, which is taken: nothing is born.");
                        continue;
                    }
                    if (c.Efecto.EffectId == 181 && nacidos.Any(n => (n.Hechizo, n.Grado, n.Plantilla) == (c.HechizoOrigen, c.NivelOrigen, c.Invoca)
                                                && (n.Forma, n.Tamano, n.Minimo) != (c.Efecto.Forma, c.Efecto.Tamano, c.Efecto.TamanoMinimo)))
                    {
                        Program.LogDebug($"[Fight] {invoca.Id} summons {c.Invoca} again over another zone: the first row's is the one born.");
                        continue;
                    }
                    var nuevo = await InvocarAsync(stream, fight, invoca, c.Invoca,
                                                   GradoDeLaInvocacion(c, hechizo, grado),
                                                   OutsideTheHole(fight, invoca, c.Efecto, aimedForIt),
                                                   c.Efecto.EffectId);
                    if (nuevo != null) nacidos.Add((c.HechizoOrigen, c.NivelOrigen, c.Invoca, c.Efecto.Forma,
                                                    c.Efecto.Tamano, c.Efecto.TamanoMinimo));
                    if (nuevo != null) ChallengeWatcher.PuppetSummoned(fight, nuevo, invoca);
                    // A behaviour's summon gets what it writes for it as that behaviour, for the whole
                    // fight: Hyrkul's starting spell (9104) casts 9105 on his tomb, whose "when hit
                    // in melee, die" waits on "D" with no duration of its own. Cast as a plain spell,
                    // that hook was gone after round one, and the tomb (and his invulnerability) stayed.
                    var (retenido, filaDelRetenido) = nuevo != null ? HijoRetenidoParaElNacido(consecuencias, c) : (null, -1);
                    await AplicarLoDelInvocadoAsync(stream, fight, invoca, c.HechizoOrigen, c.NivelOrigen, nuevo, conducta,
                                                    hastaFila: retenido != null ? filaDelRetenido : int.MaxValue);
                    if (retenido != null)
                        loQueEspera.Add((retenido, invoca, c.HechizoOrigen, c.NivelOrigen, nuevo, filaDelRetenido + 1));
                    if (nuevo != null) await RevisarLosRecuentosAsync(stream, fight);
                    // The summoner has summoned (CI), with the new one as what set it off -- the "u"
                    // of the rows it fires: Pacto Bestial sacrifices "sus invocaciones ... futuras".
                    if (nuevo != null) Disparo(invoca, Managers.EffectEngine.AlInvocar, nuevo);
                    if (nuevo != null) await DominioAlInvocarAsync(stream, fight, invoca, nuevo);
                    continue;
                }

                // A double of the caster (180), already on the board: told, and then what the
                // spell writes for it -- Doble's "1160 12966 on a,U", which gives it its control
                // row, its states and its end two turns later.
                if (c.Doble != null)
                {
                    var invoca = c.Caster ?? quienLanza;
                    await AnunciarElDobleAsync(stream, fight, invoca, c.Doble);
                    await AplicarLoDelInvocadoAsync(stream, fight, invoca, c.HechizoOrigen, c.NivelOrigen, c.Doble, conducta);
                    await RevisarLosRecuentosAsync(stream, fight);
                    Disparo(invoca, Managers.EffectEngine.AlInvocar, c.Doble);
                    continue;
                }

                // Glyphs taken off the board by a 2018: one jwe 310 each, as when they fall.
                if (c.GlifosQuitados != null)
                {
                    foreach (var g in c.GlifosQuitados)
                    {
                        await MarcaQuitadaAsync(fight, g);
                        if (g.Grado == 2 && Managers.ForgelanceCombat.IsAura(fight, g))
                            await SyncLanceProtectionAsync(stream, fight, fight.Buscar(g.Dueno));
                    }
                    await AurasQueCaenAsync(stream, fight, c.GlifosQuitados);
                    Program.LogDebug($"[Fight] {quienLanza.Id} dispels {c.GlifosQuitados.Count} glyph(s) of {c.Sobre.Id}.");
                    continue;
                }

                // The ones that move somebody: where he ended up is announced.
                if (c.Ilusiones != null && quienLanza.IsMonster)
                {
                    // A monster's copies (1024, Bunshin): the same jump and the same jwe 1097
                    // block per copy, to everybody, dressed as the monster -- his identity,
                    // sheet and look -- so that nothing tells the real one apart. No switch to
                    // hidden: no client plays on his side.
                    await ATodosAsync(fight, CombatActions.Teleport(quienLanza.Id, quienLanza.Id, c.CasillaHasta));
                    var appearance = BoardIdentity(quienLanza, false, null);
                    var stats = new Game.FightCharacteristics(0, Game.FightInvisibilityState.Visible, false,
                        FullSheetOf(quienLanza, conTraza: false).Select(r => BoardStat(r.Characteristic, r.Base, r.Gear, 0, true)).ToArray());
                    foreach (var copia in c.Ilusiones)
                        await ATodosAsync(fight, IllusionCopy(fight, quienLanza, c.CasillaDesde, copia, null, appearance, stats));
                    Program.LogDebug($"[Fight] Monster {quienLanza.Id} jumps from {c.CasillaDesde} to " +
                                     $"{c.CasillaHasta} and leaves {c.Ilusiones.Count} illusions.");
                    movidos.Add(quienLanza);
                    continue;
                }

                if (c.Ilusiones != null)
                {
                    // In the capture's order: the switch to hidden, the teleport, one block per
                    // copy. The copy's f7 points at the original on the cell he LEFT.
                    //
                    // THE SWITCH GOES TO HIS OWN SIDE ONLY. The capture is the Tymador's own
                    // client, and there the real server marks the original with visibility
                    // state 1, which the client draws as the translucent one among opaque
                    // copies: that is how he tells himself apart. Sent to everybody, the enemy
                    // got the same hint and the copies were pointless. What the enemy's client
                    // receives is not measured -- there is no capture from the other side --
                    // so it gets nothing, which leaves the original and the copies alike.
                    await ASuBandoAsync(fight, quienLanza.TeamId, CombatActions.Visibility(quienLanza.Id, quienLanza.Id, Game.FightInvisibilityState.Detected));
                    quienLanza.HiddenAmongCopies = true;
                    await ATodosAsync(fight, CombatActions.Teleport(quienLanza.Id, quienLanza.Id, c.CasillaHasta));

                    // Two blocks per copy. His own side gets the captured one -- no identity,
                    // a monster's mould of a sheet -- and the other side gets the copy dressed
                    // as him, or hovering it would show no name where hovering him shows his.
                    var appearance = BoardIdentity(quienLanza, false, null);
                    var scrolls = ScrollsOf(quienLanza);
                    var stats = new Game.FightCharacteristics(0, Game.FightInvisibilityState.Visible, false,
                        FullSheetOf(quienLanza, conTraza: false).Select(r => BoardStat(r.Characteristic, r.Base, r.Gear,
                            scrolls?.GetValueOrDefault(r.Characteristic) ?? 0, false)).ToArray());
                    int elOtroBando = quienLanza.TeamId == FightInstance.Azules ? FightInstance.Rojos : FightInstance.Azules;
                    var alliedStats = new Game.FightCharacteristics(0, Game.FightInvisibilityState.Visible, false,
                        Network.FightProtocol.IllusionSheet(quienLanza.Level).Select(r => BoardStat(r.Characteristic, r.Base, r.Gear, 0, true)).ToArray());
                    var alliedAppearance = (appearance.Look, new Game.FightFighterInformationCaseNone());
                    foreach (var copia in c.Ilusiones)
                    {
                        await ASuBandoAsync(fight, quienLanza.TeamId, IllusionCopy(fight, quienLanza, c.CasillaDesde, copia, null, alliedAppearance, alliedStats));
                        await ASuBandoAsync(fight, elOtroBando, IllusionCopy(fight, quienLanza, c.CasillaDesde, copia, copia.Id, appearance, stats));
                    }
                    Program.LogDebug($"[Fight] {quienLanza.Id} jumps from {c.CasillaDesde} to " +
                                     $"{c.CasillaHasta} and leaves {c.Ilusiones.Count} illusions.");
                    movidos.Add(quienLanza);
                    continue;
                }

                if (c.Carga)
                {
                    await ChallengeWatcher.DisplacedAsync(fight, c.Sobre, c.Caster ?? quienLanza);
                    await ATodosAsync(fight, CombatActions.Carry(quienLanza.Id, c.CasillaDesde, c.Sobre.Id));
                    await CarryRowsAsync(fight, c.CarryRows);
                    Program.LogDebug($"[Fight] {quienLanza.Id} carries {c.Sobre.Id} from cell {c.CasillaDesde}.");
                    // Carrying and being carried are states (3, 8) the engine sets by itself, and
                    // what waits on them goes off as for any state put: the Pandawa's passive gives
                    // him power on EON3, his bamboo or barrel hands him an AP back on EON8 («si el
                    // pandawa porta uno de sus toneles o bambús, recupera inmediatamente 1 PA»).
                    Disparo(quienLanza, Managers.EffectEngine.AlPonerseElEstado(Jondo.Unity.World.Combat.EffectSupport.CarryingState), quienLanza);
                    Disparo(quienLanza, Managers.EffectEngine.AlActivarseElEstado(Jondo.Unity.World.Combat.EffectSupport.CarryingState), quienLanza);
                    Disparo(c.Sobre, Managers.EffectEngine.AlPonerseElEstado(Jondo.Unity.World.Combat.EffectSupport.CarriedState), quienLanza);
                    Disparo(c.Sobre, Managers.EffectEngine.AlActivarseElEstado(Jondo.Unity.World.Combat.EffectSupport.CarriedState), quienLanza);
                    continue;
                }
                if (c.Mueve || c.Lanza)
                {
                    int effect = c.Efecto.EffectId;
                    var displacementSource = c.Caster ?? quienLanza;
                    if (c.Mueve && !c.Lanza)
                    {
                        await ChallengeWatcher.ForcedMoveAsync(fight, displacementSource, c.Sobre, true);
                        if (c.MueveTambien)
                            await ChallengeWatcher.ForcedMoveAsync(fight, displacementSource, c.Tambien, true);
                    }
                    await ChallengeWatcher.DisplacedAsync(fight, c.Sobre, displacementSource,
                        pushed: effect is World.Combat.EffectSupport.Push or World.Combat.EffectSupport.PushWithoutDamage
                            or World.Combat.EffectSupport.PushToTargetCell or 1021,
                        pulled: effect is World.Combat.EffectSupport.Pull or World.Combat.EffectSupport.PullToTargetCell
                            or 1022);
                    if (c.MueveTambien)
                        await ChallengeWatcher.DisplacedAsync(fight, c.Tambien, displacementSource);
                }

                if (c.Lanza)
                {
                    await ATodosAsync(fight, CombatActions.Throw(quienLanza.Id, c.Sobre.Id, c.CasillaHasta));
                    await CarryRowsGoneAsync(fight, c.CarryRows);
                    thrown = c.Sobre;
                    Program.LogDebug($"[Fight] {quienLanza.Id} throws {c.Sobre.Id} to cell {c.CasillaHasta}.");
                    // And the two states go: what waits on their going goes off.
                    Disparo(quienLanza, Managers.EffectEngine.AlQuitarseElEstado(Jondo.Unity.World.Combat.EffectSupport.CarryingState), quienLanza);
                    Disparo(c.Sobre, Managers.EffectEngine.AlQuitarseElEstado(Jondo.Unity.World.Combat.EffectSupport.CarriedState), quienLanza);
                    movidos.Add(c.Sobre);
                    await RefreshPortalsAsync(fight);
                    continue;
                }

                if (c.Mueve && c.MueveTambien && c.Efecto.EffectId == Jondo.Unity.World.Combat.EffectSupport.SwapPositions)
                {
                    ChallengeWatcher.LateSpecialPositionsSwapped(fight, c.Sobre, c.Tambien);
                    // A swap is ONE frame for the two: jwe 8 with the caster's old cell, the
                    // other and his old cell. Measured on Jugarreta and Impostura; two slides
                    // was what we sent.
                    // The one who swaps is the row's caster, who is not always the spell's: Moon's
                    // 28956 has the player end his turn casting a 2017, and the totem it picks
                    // casts the swap back at him. Named by the spell's caster, the frame read
                    // "the player swaps with himself" and the totem stayed where it was on screen.
                    var swapper = c.Tambien ?? quienLanza;
                    await ATodosAsync(fight, CombatActions.Swap(swapper.Id, c.CasillaDesdeDelOtro, c.Sobre.Id, c.CasillaDesde));
                    Program.LogDebug($"[Fight] {swapper.Id} and {c.Sobre.Id} swap " +
                                     $"{c.CasillaDesdeDelOtro} and {c.CasillaDesde}.");
                    movidos.Add(c.Sobre);
                    movidos.Add(c.Tambien);
                    // Moved by a swap (MS), both of them; and the caster moved somebody else (PO).
                    Disparo(c.Sobre, Managers.EffectEngine.AlSerIntercambiado, swapper);
                    Disparo(c.Tambien, Managers.EffectEngine.AlSerIntercambiado, swapper);
                    Disparo(c.Sobre, Managers.EffectEngine.AlSerMovido, swapper);
                    Disparo(swapper, Managers.EffectEngine.AlDesplazarAOtro, c.Sobre);
                    await RefreshPortalsAsync(fight);
                    continue;
                }

                // A teleport onto somebody is a swap on the wire: ONE jwe 8, "f2 {the teleported
                // one's old cell, the other, the other's old cell}" -- Premonición's frame 195,
                // Péndulo's 24, Astrolabio's 21 --, and both were moved by a swap (MS): that is
                // what sets off Premonición's "1160 under MS|TP" on its target, its telefrag.
                if (c.Mueve && EsTeletransporte(c.Efecto.EffectId) && c.Tambien != null)
                {
                    if (c.MueveTambien)
                        ChallengeWatcher.LateSpecialPositionsSwapped(fight, c.Sobre, c.Tambien);
                    await ATodosAsync(fight, CombatActions.Swap(c.Sobre.Id, c.CasillaDesde, c.Tambien.Id, c.CasillaDesdeDelOtro));
                    Program.LogDebug($"[Fight] Spell {hechizo} teleports {c.Sobre.Id} from cell {c.CasillaDesde} " +
                                     $"to {c.CasillaHasta}, onto {c.Tambien.Id}, who goes to {c.CasillaHastaDelOtro}.");
                    movidos.Add(c.Sobre);
                    movidos.Add(c.Tambien);
                    foreach (var movido in new[] { c.Sobre, c.Tambien })
                    {
                        Disparo(movido, Managers.EffectEngine.AlSerTeletransportado, quienLanza);
                        Disparo(movido, Managers.EffectEngine.AlSerIntercambiado, quienLanza);
                        Disparo(movido, Managers.EffectEngine.AlSerMovido, quienLanza);
                    }
                    await RefreshPortalsAsync(fight);
                    continue;
                }

                if (c.Mueve && EsTeletransporte(c.Efecto.EffectId))
                {
                    // A teleport is a jwe 4 with where and who, in the 581 of the captures; a
                    // slide with from and to is what we sent for it. When it is somebody else
                    // who moves -- the bomb Colado mirrors -- the frame goes out in HIS name:
                    // "jwe f3=-17 f14=4 f35{f1=328 f2=-17}", three casts out of three.
                    await ATodosAsync(fight, CombatActions.Teleport(c.Sobre.Id, c.Sobre.Id, c.CasillaHasta));
                    Program.LogDebug($"[Fight] Spell {hechizo} teleports {c.Sobre.Id} " +
                                     $"from cell {c.CasillaDesde} to {c.CasillaHasta}.");
                    movidos.Add(c.Sobre);
                    Disparo(c.Sobre, Managers.EffectEngine.AlSerTeletransportado, quienLanza);
                    Disparo(c.Sobre, Managers.EffectEngine.AlSerMovido, quienLanza);

                    // A portal he has left comes back on: Estela's, frame 15.
                    await RefreshPortalsAsync(fight);
                    continue;
                }

                if (c.Mueve)
                {
                    // On the wire, a displacement ALWAYS travels as 5, whatever moved
                    // it and whichever way it went. It used to pick 6 for a move towards the
                    // caster; measured over the 400 captures, 553 displacements travel as 5 and
                    // not one as 6 -- Imantación's pull and the Tymobot's Aspirador included.
                    int comoViaja = Network.FightProtocol.Alejarse;

                    await ATodosAsync(fight, CombatActions.Displacement(quienLanza.Id, comoViaja, c.Sobre.Id, c.CasillaDesde, c.CasillaHasta));
                    Program.LogDebug($"[Fight] Spell {hechizo} moves {c.Sobre.Id} " +
                                     $"from cell {c.CasillaDesde} to {c.CasillaHasta}.");

                    // WHOEVER IS MOVED STEPS AS WELL. The ground only went off when walking, so
                    // putting somebody into a wall with a push or a pull did nothing to him
                    // -- neither the wall, nor a trap, nor a Feca glyph.
                    movidos.Add(c.Sobre);
                    // A step of the caster's own (1041, 1042) is him walking, not being pushed: the
                    // Wobot's «Weuche» steps 4 cells forward, and its «Louwdeuw» -- "pushed or
                    // swapped: the attacker takes 70 fire", 792 under MS|P -- burnt the Wobot itself.
                    if (c.Efecto.EffectId is not (Jondo.Unity.World.Combat.EffectSupport.StepForward
                                                  or Jondo.Unity.World.Combat.EffectSupport.StepBack))
                        Disparo(c.Sobre, Managers.EffectEngine.AlSerEmpujado, quienLanza);
                    Disparo(c.Sobre, Managers.EffectEngine.AlSerMovido, quienLanza);
                    // Drawn in (MA): Imantación's combo "solo si las bombas son desplazadas" by its
                    // pull. And the caster moved somebody else (PO).
                    // Unless what it sets off on him already went on as the cast was resolved.
                    if (c.Efecto.EffectId is Jondo.Unity.World.Combat.EffectSupport.Pull
                                         or Jondo.Unity.World.Combat.EffectSupport.PullToTargetCell or 1022
                        && !c.DrawnInAnswered)
                        Disparo(c.Sobre, Managers.EffectEngine.AlSerAtraido, quienLanza);
                    if (c.Sobre != quienLanza) Disparo(quienLanza, Managers.EffectEngine.AlDesplazarAOtro, c.Sobre);

                    // And the second, if the effect moved two. It is the swap of positions:
                    // without this announcement the client leaves the caster drawn where he was,
                    // and from then on its board and ours no longer agree on anything.
                    if (c.MueveTambien)
                    {
                        await ATodosAsync(fight, CombatActions.Displacement(quienLanza.Id, comoViaja, c.Tambien.Id, c.CasillaDesdeDelOtro, c.CasillaHastaDelOtro));
                        Program.LogDebug($"[Fight] And moves {c.Tambien.Id} from cell " +
                                         $"{c.CasillaDesdeDelOtro} to {c.CasillaHastaDelOtro}.");
                    }

                    await DanoDeColisionAsync(stream, fight, quienLanza, c);

                    // Moved onto a portal that is on, he goes through it, right behind the move,
                    // and what the push has left goes on from the way out (FightPortals.cs).
                    await ThroughThePortalsAsync(stream, fight, quienLanza, hechizo, c);
                    continue;
                }

                // And the one who has NOT moved a single cell but has crashed all the same. The
                // engine returns a consequence without displacement, and the real server does the
                // same: in that case it does not send the movement message, only the hit's.
                if (c.CollisionDamage > 0)
                {
                    await DanoDeColisionAsync(stream, fight, quienLanza, c);
                    continue;
                }

                if (c.CounterChanged is { } moved)
                {
                    Disparo(c.Sobre, Managers.SpellHalos.CounterTrigger(moved.Counter, moved.Value), quienLanza);
                    // And a counter that went down sets off its "CTD" rows (SpellHalos.CounterWentDown).
                    if (moved.Value < c.CounterBefore)
                        Disparo(c.Sobre, Managers.SpellHalos.CounterWentDown(moved.Counter), quienLanza);
                }

                // A state being removed, or effect 406 ("removes the spell's effects"). This is what
                // brings Rage back down cleanly, and what takes the beast form off at once with
                // Apaisement/Affection.
                bool quitaApariencia = false;
                bool quitaInvisibilidad = false;
                foreach (var vuelve in EstadosQueVuelven(c.Sobre, c.BuffsQuitados))
                    Disparo(c.Sobre, vuelve, quienLanza);
                foreach (var quitado in c.BuffsQuitados)
                {
                    await ATodosAsync(fight, new Game.FightEffectRemovedEvent(c.Sobre.Id, quitado.Numero));
                    if (quitado.EffectId == Jondo.Unity.World.Combat.EffectSupport.Visibility) quitaInvisibilidad = true;
                    // Gone as the 951 took it (Outcome.EstadoPerdido), even if a row of the same
                    // spell has put it back since: the loss goes off, and then the return.
                    if (quitado.Estado != 0 && quitado.EffectId == Jondo.Unity.World.Combat.EffectSupport.AddState
                        && (!c.Sobre.Buffs.TieneEstado(quitado.Estado) || quitado.Estado == c.EstadoPerdido))
                        Disparo(c.Sobre, Managers.EffectEngine.AlQuitarseElEstado(quitado.Estado), quienLanza);
                    if (quitado.Apariencia != 0) quitaApariencia = true;
                    // A shield row taken -- a dispel of the Ecaflip's Castillo de Naipes -- takes
                    // its points with it (Buffs.AlIrse), and the sheet has to say so.
                    if (quitado.EffectId == Managers.EffectEngine.ShieldPanelEffect)
                        fichas.Add((c.Sobre.Id, Managers.EffectEngine.ShieldCharacteristic));
                    if (quitado.Caracteristica != 0 &&
                        quitado.Caracteristica != ActionPointsCharacteristic &&
                        quitado.Caracteristica != MovementPointsCharacteristic)
                    {
                        fichas.Add((c.Sobre.Id, quitado.Caracteristica));
                    }
                }
                if (quitaApariencia)
                {
                    await AnnounceAppearanceAsync(fight, c.Sobre, c.Sobre.Buffs.AparienciaEn(fight.RoundNumber));
                }
                // Invisible no more -- a 202 revealed him, a 406 or a dispel took the row -- and
                // everybody is told so behind the jya, as when the row runs out. The author is
                // the one whose effect did it: an inference, no capture has a reveal.
                if (quitaInvisibilidad && await VisibleOtraVezAsync(fight, quienLanza, c.Sobre))
                    Disparo(c.Sobre, Managers.EffectEngine.AlVolverseVisible, quienLanza);

                // Dispelled (DIS): the Feca's Barricada "aumenta sus PM si es atacado a distancia
                // o desembrujado"; the Aniripsa's Crioterapia goes off "si el objetivo pierde el
                // estado".
                if (c.Efecto.EffectId == Managers.EffectEngine.Desembrujo && c.BuffsQuitados.Count > 0)
                    Disparo(c.Sobre, Managers.EffectEngine.AlSerDesembrujado, quienLanza);

                // A 406 says so after the rows it took: "jwe 406 f33{f2: the spell, f4: on
                // whom}" behind the three jya of Furor's recast in its capture, and behind
                // Tempestad de Potencia's in hers.
                if (c.Efecto.EffectId == Jondo.Unity.World.Combat.EffectSupport.RemoveSpellEffects
                    && c.BuffsQuitados.Count > 0)
                {
                    int hechizoQuitado = c.Efecto.Value != 0 ? c.Efecto.Value : c.Efecto.DiceNum;
                    await ATodosAsync(fight, CombatActions.SpellEffectsRemoved(quienLanza.Id, hechizoQuitado, c.Sobre.Id, shown: (c.Efecto.Flags & Network.FightProtocol.ShownRowFlag) != 0));
                }
                // And a 1406 with the grade it took: "jwe 1406 f33{f2=30842 f3=6 f4=-3}" in Aguja's capture.
                if (c.Efecto.EffectId == Managers.EffectEngine.QuitaUnGradoDeUnHechizo && c.BuffsQuitados.Count > 0)
                {
                    await ATodosAsync(fight, CombatActions.SpellEffectsRemoved(quienLanza.Id, c.Efecto.Value, c.Sobre.Id, grade: c.Efecto.DiceSide != 0 ? c.Efecto.DiceSide : c.Efecto.DiceNum, effect: Managers.EffectEngine.QuitaUnGradoDeUnHechizo));
                }

                // The rows the new one replaced go first, gone and expired: Espada del Juicio
                // cast again is "jya 9, jwe 514 {9}, jxm 13" in its capture, never a jxm that
                // reuses the number.
                foreach (var relevado in c.Relevados)
                {
                    await ATodosAsync(fight, new Game.FightEffectRemovedEvent(c.Sobre.Id, relevado.Numero));
                    await ATodosAsync(fight, new Game.GameActionFightEvent(c.Sobre.Id, FightProtocol.EmbrujoCaido,
                        new Game.FightActionCaseSpellRemove(new(c.Sobre.Id, new Game.FightActionSpellRemoveComplementCaseBuffId(relevado.Numero)))));
                    if (relevado.Caracteristica != 0 &&
                        relevado.Caracteristica != ActionPointsCharacteristic &&
                        relevado.Caracteristica != MovementPointsCharacteristic)
                    {
                        fichas.Add((c.Sobre.Id, relevado.Caracteristica));
                    }
                }

                if (c.Buff == null) continue;

                // Signed by whoever cast the spell the row came out of, at whatever depth: the bomb
                // signs its own combo (20500). The client replaces a row only with one of the same
                // source when it works out a preview, so a combo signed by the Rogue was added to the
                // next step and the detonation promised more than it did.
                long rowSource = (c.Caster ?? quienLanza).Id;

                // A row that waits: one jxm with trigger "Y", the activation round as its
                // expiry and in its f12, hidden from the panel. What it holds goes out when
                // its round comes, from ApplyDuePendingAsync.
                if (c.Buff.Pendiente)
                {
                    c.Buff.Critico = c.Critico;
                    await ATodosAsync(fight, CombatActions.Buff(
                        c.Sobre.Id, rowSource, c.Buff.Numero, c.Efecto.EffectId, c.Efecto.EffectUid, c.Efecto.Value, c.Efecto.DiceNum,
                        c.Efecto.DiceSide, c.HechizoOrigen, Managers.EffectEngine.Esperando, c.Buff.EmpiezaEnRonda, c.Efecto.Dispellable, Network.FightProtocol.HiddenFamily, c.NivelOrigen, critical: c.Critico, activation: c.Buff.EmpiezaEnRonda));
                    Program.LogDebug($"[Fight] Buff {c.Buff.Numero} on {c.Sobre.Id} waiting: effect " +
                                     $"{c.Efecto.EffectId} of spell {c.HechizoOrigen}, fires in round " +
                                     $"{c.Buff.EmpiezaEnRonda}.");
                    continue;
                }

                if (c.SoloParaElPanel)
                {
                    Program.LogDebug($"[Fight] Effect {c.Efecto.EffectId} of spell {hechizo} " +
                                     $"is not known how to apply yet; it goes to the panel as it is " +
                                     $"(value {c.Efecto.Value}, dice {c.Efecto.DiceNum}/{c.Efecto.DiceSide}).");
                }

                // An effect with several triggers is announced once for each, which is what the real
                // server does.
                var (categoria, boost) = DatabaseManager.EffectFamily(c.Efecto.EffectId);
                int familia = Network.FightProtocol.FamiliaDelEmbrujo(c.Efecto.EffectId, categoria, boost);

                // The round IN WHICH IT DROPS, not what it has left: that is how the real server sends it.
                int rondas = c.Buff.CaducaEnRonda;

                // A landed removal is announced as the loss it turned out to be: "-N PA" with
                // the N that landed, the family of that effect, and no dice of its own.
                int efectoAnunciado = c.EfectoEnElCable != 0 ? c.EfectoEnElCable : c.Efecto.EffectId;
                int dadoAnunciado = c.EfectoEnElCable != 0 ? -c.Cuanto
                                  : c.FilaEnganchada && c.Efecto.DiceNum == 0 ? c.Efecto.Value
                                  : c.Efecto.DiceNum;
                int caraAnunciada = c.EfectoEnElCable != 0 ? 0 : c.Efecto.DiceSide;
                if (c.EfectoEnElCable != 0)
                {
                    var (categoriaCable, boostCable) = DatabaseManager.EffectFamily(efectoAnunciado);
                    familia = Network.FightProtocol.FamiliaDelEmbrujo(efectoAnunciado, categoriaCable, boostCable);
                }

                // The critical flag is the ROW's: a row out of a spell's critical list, at
                // whatever depth of the chain. Virtud's critical shield is "1040 dice 1100 f9=1
                // uid 383796", 29723's own critical row; Tumulto's critical cast puts 13154's
                // ordinary "+20", which has no critical list, without the flag.
                c.Buff.Critico = c.Critico;
                if (efectoAnunciado == c.Buff.EffectId)
                    c.Buff.AnnouncedParameters = (dadoAnunciado, caraAnunciada, c.Efecto.Value);
                foreach (var d in c.Efecto.Disparadores())
                {
                    await ATodosAsync(fight, CombatActions.Buff(
                        c.Sobre.Id, rowSource, c.Buff.Numero, efectoAnunciado, c.Efecto.EffectUid, c.Efecto.Value, dadoAnunciado,
                        caraAnunciada, c.HechizoOrigen, d, rondas, c.Efecto.Dispellable, familia, c.NivelOrigen, c.Critico));
                }
                // An invisibility row goes with the switch, to everybody, right behind it: "jxm
                // 150, jwe 150 f34{f1=1 f4=Sram}" at frames 10-11 of "sram-invisibilidad", and a
                // monster going invisible reaches the Osamodas' client, his enemy's, the same way.
                if (c.Efecto.EffectId == Jondo.Unity.World.Combat.EffectSupport.Visibility)
                {
                    c.Sobre.LastSeenCell = c.Sobre.CellId;
                    c.Sobre.HeldByFoesAt = c.Sobre.CellId;
                    c.Sobre.ToldInvisible = true;
                    // A ghost to his own side, nothing at all to the rest: told the ghost too, the
                    // enemy's client drew the invisible Sram walking about.
                    await ASuBandoAsync(fight, c.Sobre.TeamId, CombatActions.Visibility(quienLanza.Id, c.Sobre.Id, Game.FightInvisibilityState.Detected));
                    await SalvoASuBandoAsync(fight, c.Sobre.TeamId, CombatActions.Visibility(quienLanza.Id, c.Sobre.Id, Game.FightInvisibilityState.Invisible));
                }
                if (c.Buff.Estado != 0 && c.Efecto.EffectId == Jondo.Unity.World.Combat.EffectSupport.AddState
                    && !(c.Relevados?.Any(r => r.Estado == c.Buff.Estado) ?? false)
                    && (c.EstadoNuevo
                        || c.Sobre.Buffs.Puestos.Count(b => b.Estado == c.Buff.Estado
                                                          && b.EffectId == Jondo.Unity.World.Combat.EffectSupport.AddState) == 1))
                {
                    Disparo(c.Sobre, Managers.EffectEngine.AlPonerseElEstado(c.Buff.Estado), quienLanza);
                    Disparo(c.Sobre, Managers.EffectEngine.AlActivarseElEstado(c.Buff.Estado), quienLanza);
                    await ChallengeWatcher.MidSpecialStateAddedAsync(fight, c.Sobre, c.Buff.Estado);
                    await ChallengeWatcher.LateSpecialStateAddedAsync(fight, c.Sobre, c.Buff.Estado);
                }

                // A 952 switching off a state that is put takes it away as far as anything waiting
                // on it goes (EOFF), the first such row only; EstadosQueVuelven gives it back.
                if (c.Buff.Estado != 0 && c.Efecto.EffectId == Jondo.Unity.World.Combat.EffectSupport.DisableState
                    && !c.Buff.Pendiente && c.Sobre.Buffs.EstaPuesto(c.Buff.Estado)
                    && c.Sobre.Buffs.Puestos.Count(b => b.Estado == c.Buff.Estado && !b.Pendiente
                                                      && b.EffectId == Jondo.Unity.World.Combat.EffectSupport.DisableState) == 1)
                    Disparo(c.Sobre, Managers.EffectEngine.AlQuitarseElEstado(c.Buff.Estado), quienLanza);

                if (Managers.ForgelanceCombat.Is(c.Sobre)
                    && c.Buff.Estado == Managers.ForgelanceCombat.Disarmed
                    && c.Efecto.EffectId == Jondo.Unity.World.Combat.EffectSupport.AddState)
                    await AnnounceAppearanceAsync(fight, c.Sobre, 0);

                // A jail's marker on a player: into that jail (GuildRaidReina).
                if (c.Buff.Estado != 0 && c.Efecto.EffectId == Jondo.Unity.World.Combat.EffectSupport.AddState)
                    await Managers.GuildRaidReina.OnStateAsync(fight, c.Sobre, c.Buff.Estado);

                if (c.Apariencia != 0)
                {
                    await ChallengeWatcher.AppearanceChangedAsync(fight, c.Sobre, c.HechizoOrigen, c.Apariencia);
                    await AnnounceAppearanceAsync(fight, c.Sobre, c.Apariencia);
                }

                Program.LogDebug($"[Fight] Buff {c.Buff.Numero} on {c.Sobre.Id}: effect " +
                                 $"{c.Efecto.EffectId}" +
                                 (c.Caracteristica != 0 ? $", characteristic {c.Caracteristica} {c.Cuanto:+#;-#;0}" : "") +
                                 (c.Buff.Estado != 0 ? $", state {c.Buff.Estado}" : "") +
                                 (c.Buff.HechizoAfectado != 0
                                     ? $", {c.Buff.Sobre} {c.Buff.Cuanto:+#;-#;0} of spell {c.Buff.HechizoAfectado}"
                                     : "") +
                                 $", until round {c.Buff.CaducaEnRonda}.");
            }

            // And now the ground of whoever ended up on another cell. WHOEVER IS PUSHED STEPS AS
            // WELL: the ground only went off when walking, so putting somebody into a wall with a
            // push or a pull did nothing to him -- neither the wall, nor a trap, nor a Feca glyph.
            foreach (var movido in movidos) CarriedFollows(fight, movido);

            if (movidos.Count > 0)
            {
                await ReconciliarLosMurosAsync(stream, fight);
                foreach (var movido in movidos)
                {
                    if (movido == null || !movido.IsAlive) continue;
                    await DispararLosGlifosAsync(stream, fight, movido, alPisar: true,
                                                 byDisplacement: true);
                }
            }

            foreach (var cambiado in vidasCambiadas.Values)
                if (!forgelanceEffects || cambiado.IsAlive)
                    await RefrescarLaVidaAsync(stream, fight, cambiado, quienLanza);

            foreach (var (quien, caracteristica) in fichas)
            {
                var ficha = fight.Buscar(quien);
                if (ficha == null || (forgelanceEffects && !ficha.IsAlive)) continue;
                var refresco = Refresco(ficha, caracteristica, fight.RoundNumber, fight.CurrentFighter == ficha);

                await ATodosAsync(fight, new Game.SequenceStartEvent(Game.SequenceType.Triggered));
                await FichaATodosAsync(fight, quien, refresco);
                await ATodosAsync(fight, new Game.SequenceEndEvent(fight.SiguienteAccion(), quien));
            }

            if (forgelanceEffects) consecuencias.RemoveAll(c => c.Sobre is { IsAlive: false });
            await AnunciarElAlcanceAsync(stream, fight, consecuencias);

            await RedibujarLasBombasAsync(fight, tamanosAntes);

            foreach (var (quienSalta, queSalta, fuente) in disparos)
            {
                var antes = fight.TriggeringAttacker;
                var carriedBefore = fight.CarriedAtCast;
                fight.TriggeringAttacker = fuente;
                if (thrown != null) fight.CarriedAtCast = (quienLanza.Id, thrown.Id);
                await DispararAsync(stream, fight, quienSalta, queSalta);
                fight.TriggeringAttacker = antes;
                fight.CarriedAtCast = carriedBefore;
            }

            // The hooks this cast laid for itself alone, gone now that what they waited on has
            // gone off: see EffectEngine.CierraUnEngancheDelLanzamiento.
            foreach (var c in consecuencias)
            {
                if (c.Sobre == null || c.EnganchePendiente || c.Efecto == null) continue;
                if (!Managers.EffectEngine.CierraUnEngancheDelLanzamiento(c.HechizoOrigen, c.NivelOrigen, c.Efecto, critico)) continue;
                int cual = c.Efecto.Value != 0 ? c.Efecto.Value : c.Efecto.DiceNum;
                if (c.Sobre.Buffs.Desenganchar(cual) > 0)
                    Program.LogDebug($"[Combat] {c.Sobre.Id} loses the hook of {cual}: the same cast of {c.HechizoOrigen} laid it and takes it off.");
            }

            // A cooldown a cast sets for its own caster stands over what the death it causes writes:
            // taking Crocobur back (10830) leaves its planting (10820) at 1 and kills the sword, whose
            // death (11935) leaves it at 3. «Si l'épée meurt, son intervalle de relance est fixé à 3
            // tours, il est donc fortement conseillé de la récupérer» (Dofus pour les noobs).
            if (consecuencias.Any(c => c.Fulmina))
                foreach (var c in consecuencias)
                {
                    if (!c.CambiaLaRecarga || c.Efecto.EffectId != Managers.EffectEngine.RecargaFijada || c.Efecto.DiceNum <= 0
                        || c.Sobre != (c.Caster ?? quienLanza) || c.Sobre.Recarga.GetValueOrDefault(c.Efecto.DiceNum) == c.Efecto.Value) continue;
                    c.Sobre.Recarga[c.Efecto.DiceNum] = c.Efecto.Value;
                    if (!c.Sobre.IsMonster && ClientPlaying(c.Sobre) is { } suya)
                        await suya.SendAsync(WaitsInThisRound(fight, c.Sobre));
                }
        }

        /// <summary>
        /// The jwe 149 with the new scale for every bomb whose combo size moved during a cast.
        /// Measured in "tymador-explobomba resiliente": one at the tail of every step that
        /// changes the rung. See <see cref="Managers.Combo.SizeOf"/> for the number.
        /// </summary>
        private static async Task RedibujarLasBombasAsync(FightInstance fight, Dictionary<long, int> tamanosAntes)
        {
            foreach (var bomba in TodosLosCombatientes(fight))
            {
                if (bomba == null || !bomba.IsAlive || !EsBomba(bomba.MonsterId)) continue;
                int tamano = Managers.Combo.SizeOf(bomba, fight.RoundNumber);
                if (tamanosAntes.TryGetValue(bomba.Id, out int antes) && antes == tamano) continue;
                if (!tamanosAntes.ContainsKey(bomba.Id) && tamano == Managers.Combo.BaseSize) continue;

                var aspecto = CreatureAppearance(bomba) with { Scales = [tamano] };
                await ATodosAsync(fight, new Game.GameActionFightEvent(bomba.Id, FightProtocol.LookChanged,
                    new Game.FightActionCaseChangeLook(new(bomba.Id, aspecto))));
                Program.LogDebug($"[Combo] Bomb {bomba.Id} grows to {tamano}% " +
                                 $"at level {Managers.Combo.LevelOf(bomba)}.");
            }
        }

        /// <summary>
        /// The range the buffs have changed, spell by spell (hnd and hnk).
        ///
        /// This was ENTIRELY MISSING, and it is the reason giving range did nothing. The jxm we already
        /// sent is byte for byte the real server's -- same f1, f4, f6, f8, f10, f14 -- but that one only
        /// feeds the effects panel: the client showed «Disparos Lejanos: +6 maximum range» and kept
        /// lighting up the same cells.
        ///
        /// The cells are worked out by the client with the hnd, one per spell touched and modifier.
        ///
        /// ONLY THE HND GOES HERE. The first version sent the hnk burst after it, believing it was the
        /// declaration that went with it, and that is why giving range did absolutely nothing: the
        /// modifier was set and in the same burst the client was told to delete it. The hnk is the
        /// WITHDRAWAL, and it goes when the buff expires -- it is in ConfirmAsync's expired loop --.
        ///
        /// Measured with a clock on «ocra-disparos lejanos»: on casting 68 hnd go out and ZERO hnk; on
        /// expiring, 68 hnk and ZERO hnd, and the cycle repeats the same four times. In
        /// «ocra-tiro de repliegue» the 60 hnk appear alone, right in front of the 61 jya, without an
        /// hnd nearby: the hnk lives on its own.
        ///
        /// The TOTAL the spell has now is sent, not what this buff has just added: that way two buffs
        /// on the same spell do not overwrite each other, and removing one leaves the right number.
        /// </summary>
        private static async Task AnunciarElAlcanceAsync(
            NetworkStream stream, FightInstance fight,
            List<Managers.Outcome> consecuencias)
        {
            // Quién y qué hechizo han quedado tocados, and by which modifier. A range row announces
            // both ranges of its spell, as the Disparos Lejanos capture has it: 68 hnd for 34 spells.
            var tocados = new List<(Fighter Quien, int Hechizo, Jondo.Unity.World.Fights.SpellAspect Que)>();
            void Tocado(Fighter quien, int hechizo, Jondo.Unity.World.Fights.SpellAspect que)
            {
                if (tocados.Exists(t => t.Quien.Id == quien.Id && t.Hechizo == hechizo && t.Que == que)) return;
                tocados.Add((quien, hechizo, que));
            }
            foreach (var c in consecuencias)
            {
                var buff = c.Buff;
                if (buff == null || buff.HechizoAfectado == 0 || c.Sobre == null) continue;
                if (Managers.SpellModifiers.OnTheWire(buff.Sobre) == null) continue;
                if (buff.Sobre is Jondo.Unity.World.Fights.SpellAspect.AlcanceMinimo
                                or Jondo.Unity.World.Fights.SpellAspect.AlcanceMaximo)
                {
                    Tocado(c.Sobre, buff.HechizoAfectado, Jondo.Unity.World.Fights.SpellAspect.AlcanceMinimo);
                    Tocado(c.Sobre, buff.HechizoAfectado, Jondo.Unity.World.Fights.SpellAspect.AlcanceMaximo);
                    continue;
                }
                Tocado(c.Sobre, buff.HechizoAfectado, buff.Sobre);
            }

            // And the modifiers a 406, a replacement or a dispel took off in this cast: the new
            // total while other rows still hold, the hnk once none does.
            var quitados = new List<(Fighter Quien, int Hechizo, Jondo.Unity.World.Fights.SpellAspect Que)>();
            foreach (var c in consecuencias)
            {
                if (c.Sobre == null) continue;
                foreach (var ido in c.BuffsQuitados.Concat(c.Relevados ?? Array.Empty<Jondo.Unity.World.Fights.Buff>()))
                {
                    if (ido.HechizoAfectado == 0 || Managers.SpellModifiers.OnTheWire(ido.Sobre) == null) continue;
                    if (tocados.Exists(t => t.Quien.Id == c.Sobre.Id && t.Hechizo == ido.HechizoAfectado && t.Que == ido.Sobre)) continue;
                    if (quitados.Exists(t => t.Quien.Id == c.Sobre.Id && t.Hechizo == ido.HechizoAfectado && t.Que == ido.Sobre)) continue;
                    quitados.Add((c.Sobre, ido.HechizoAfectado, ido.Sobre));
                }
            }
            foreach (var (quien, hechizo, que) in quitados)
            {
                var (modificador, accion) = Managers.SpellModifiers.OnTheWire(que).Value;
                if (Managers.SpellModifiers.Holds(quien, hechizo, que, fight.RoundNumber))
                {
                    await ATodosAsync(fight, CombatActions.Modifier(quien.Id, modificador, hechizo, Managers.SpellModifiers.Total(quien, hechizo, que, fight.RoundNumber), accion));
                }
                else
                {
                    await ATodosAsync(fight, CombatActions.RemoveModifier(quien.Id, modificador, hechizo, accion));
                }
            }

            if (tocados.Count == 0) return;

            // The total each modifier has for its spell now, with its action: the client computes
            // with this, not with the jxm.
            foreach (var (quien, hechizo, que) in tocados)
            {
                var (modificador, accion) = Managers.SpellModifiers.OnTheWire(que).Value;
                long cuanto = Managers.SpellModifiers.Total(quien, hechizo, que, fight.RoundNumber);
                await ATodosAsync(fight, CombatActions.Modifier(quien.Id, modificador, hechizo, cuanto, accion));
            }

            Program.LogDebug($"[RANGE] {tocados.Count} spell modifier(s) announced with hnd.");
        }

        /// <summary>
        /// The passives and the attitudes, cast before the first turn.
        ///
        /// It is what the real server does and the emulator did not: between "ready" and the first turn
        /// it puts ten sequences with sixteen or nineteen casts and between fifty-five and seventy-six
        /// jxm. They are the character's passives -- Negro Ébano, La Sangre de Sacrogrito,
        /// Transposición... -- cast on the fighters. The client reaches turn one with each one's buff
        /// stack already built; here it arrived empty, and the effects panel with it.
        ///
        /// What is cast is the ATTITUDES the items give. There is no need to guess which: each equipped
        /// item's effect 1175 says so. And they fit the capture, because a passive and an attitude are
        /// the same kind of thing: in SpellTemplates, the spells cast by hand carry typeId 9 and none of
        /// these does -- the dofus go with 732 --.
        ///
        /// Each one goes in its own sequence, with the capture's shape: jto, the cast's jwe and whatever
        /// jxm come out, and jwi.
        /// </summary>
        private static async Task CascadaDePasivosAsync(NetworkStream stream, FightInstance fight)
        {
            // Where each one stood when the fight began, for effect 784.
            foreach (var luchador in TodosLosCombatientes(fight))
            {
                if (luchador != null && luchador.CasillaAlEmpezarCombate < 0) luchador.CasillaAlEmpezarCombate = luchador.CellId;
            }

            // Osabana's season on the scene and on everybody, before the monsters' spells read it.
            await LaTemporadaDeOsavoraAsync(stream, fight);

            // And what the scene lays before anybody's spells: Zuhul's count of the reinforcements.
            await TheOpeningSpellsAsync(stream, fight);

            // A quest idol's rules, when one of the characters holds its alteration: the old idols'
            // spells on the monsters and on the characters, cast below with the other attitudes.
            Managers.IdolRules.PutOn(fight, quien => EsDelBandoDeLosMonstruos(fight, quien), Managers.Alterations.Has);

            // Both sides: the red one too, whose monsters bring their behaviour spells and whose
            // player, in a duel, his passives. Only the blue side's ever went off.
            foreach (var quien in fight.Azul.Concat(fight.Rojo).ToList())
            {
                // Over a COPY: see ActitudesAsync.
                foreach (int actitud in quien.Buffs.Actitudes.ToList())
                {
                    int grado = quien.Buffs.GradoDeActitud(actitud);
                    int nivelId = LimitesDeGrado(actitud, grado).LevelId;
                    if (nivelId <= 0) (_, nivelId, _) = Managers.SpellEffects.GradoDe(actitud, quien.Level);

                    await ATodosAsync(fight, new Game.SequenceStartEvent(Game.SequenceType.Spell));

                    await ATodosAsync(fight, CombatActions.Cast(quien.Id, quien.Id, quien.CellId, actitud,
                                                         nivelId, critical: false));

                    if (Network.ControlApi.TestKey.Length > 0
                        && Managers.SpellEffects.De(actitud, grado).Any(e => e.Triggers.Split('|').Contains(Managers.EffectEngine.AlLanzar)))
                        Program.LogDebug($"[Fight] Attitude {actitud} of {quien.Id} answers {Managers.EffectEngine.AlLanzar}.");
                    // A monster's attitude is his for the whole fight, like his behaviour, and so
                    // is what it hooks on others: the Minotot's Audacia (23918) hands each enemy
                    // player a turn-end hook that swaps him with the nearest Tofu, and kept to the
                    // next round it was gone before the Tofus came.
                    await AplicarEfectosAsync(stream, fight, quien, actitud, grado, quien,
                                              Managers.EffectEngine.AlLanzar, quien.CellId, armar: false,
                                              conducta: EsDelBandoDeLosMonstruos(fight, quien));

                    await ATodosAsync(fight, new Game.SequenceEndEvent(fight.SiguienteAccion(), quien.Id));
                }

                if (quien.Buffs.Actitudes.Count > 0)
                {
                    Program.LogDebug($"[Fight] Cascade of {quien.Buffs.Actitudes.Count} " +
                                     $"attitude(s) of {quien.Id} before the first turn.");
                }

                // And a monster's behaviour spell.
                if (quien.Conducta.Spell != 0) await LanzarLaConductaAsync(stream, fight, quien);
            }

            await AdvanceTempleAsync(stream, fight);

            // And an anomaly guardian's spell for the players: Qilby's «[!] Gameplay joueur»,
            // which asks him for a portal on the islet each player starts a turn on (AnomalyPlaces).
            await LoDelGuardianParaLosJugadoresAsync(stream, fight);

            // And what a raid's guardian lays on the board: the Guardián's glyphs.
            await Managers.GuildRaidGuardians.OnFightStartedAsync(stream, fight);

            // And on the Gigalodón's floors, the arena lit as the floor was (GuildRaidLights).
            await LightTheArenaAsync(fight);
        }

        /// <summary>
        /// A Sima arena lit to its floor's band: the staging played in a sequence of its own, as a
        /// spell's effect 2192 would play it. The arena's data draws it dark.
        /// </summary>
        private static async Task LightTheArenaAsync(FightInstance fight)
        {
            string light = Managers.GuildRaidLights.ArenaLight(fight);
            var author = fight.CurrentFighter ?? TodosLosCombatientes(fight).FirstOrDefault(f => f != null);
            if (light == null || author == null) return;
            if (await PlayStagingAsync(fight, author, light))
                Program.LogDebug($"[Raids] Arena {fight.MapId} of fight #{fight.FightId} lit with {light}.");
        }

        /// <summary>
        /// A staging of the fight's map played, by its name, in a sequence of its own (jwe 2192). False
        /// when the map has none so called.
        /// </summary>
        internal static Task<bool> PlayStagingAsync(FightInstance fight, Fighter author, string name)
            => PlayStagingAsync(fight, author, Managers.GuildRaidStagings.IdOf(fight.MapId, name));

        /// <summary>The same by the staging's uniqueId on the fight's map.</summary>
        internal static async Task<bool> PlayStagingAsync(FightInstance fight, Fighter author, int staging)
        {
            if (staging < 0 || author == null || !Managers.GuildRaidStagings.Of(fight.MapId).Any(s => s.Id == staging)) return false;
            await ATodosAsync(fight, new Game.SequenceStartEvent(Game.SequenceType.Triggered));
            await ATodosAsync(fight, CombatActions.TriggerStaging(author.Id, staging));
            await ATodosAsync(fight, new Game.SequenceEndEvent(fight.SiguienteAccion(), author.Id));
            return true;
        }

        /// <summary>
        /// A spell cast at a cell outside anybody's turn, in its own sequence with the attitudes'
        /// shape: jto, the cast's jwe and whatever comes out, and jwi.
        /// </summary>
        internal static async Task CastAtAsync(NetworkStream stream, FightInstance fight, Fighter caster,
                                               int spell, int grade, int cell)
        {
            int levelId = LimitesDeGrado(spell, grade).LevelId;
            if (levelId <= 0) (_, levelId, _) = Managers.SpellEffects.GradoDe(spell, caster.Level);
            var target = TodosLosCombatientes(fight).FirstOrDefault(f => f != null && f.IsAlive && f.CellId == cell);

            await ATodosAsync(fight, new Game.SequenceStartEvent(Game.SequenceType.Spell));
            await CastToAllAsync(fight, caster, spell, levelId, 0, chained: false,
                CombatActions.Cast(caster.Id, target?.Id ?? 0, cell, spell, levelId, false, noTarget: target == null));
            await AplicarEfectosAsync(stream, fight, caster, spell, grade, target, Managers.EffectEngine.AlLanzar,
                                      cell, armar: false);
            await ATodosAsync(fight, new Game.SequenceEndEvent(fight.SiguienteAccion(), caster.Id));
        }

        /// <summary>
        /// The summons of <paramref name="owner"/> that never take a turn answer the turn start
        /// or end of their summoner with their own spell, as what they put already falls at his
        /// turn (<see cref="ItsCastersTurnHasCome"/>). Kelpi (4063, no CanPlay) has Motivación
        /// (6184): a TB row whose child gives its summoner one AP, «Kelpe vous donne 1 PA par
        /// tour» (DPLN, «Une âme en colère»); asked only at its own turn, which never comes, it
        /// never gave it. Only the attitude -- the summon's own spell -- answers: what others
        /// hooked on it (a Tymador's bombs) keeps going as before. A monster's summon holds its
        /// spell as a behaviour instead, its rows armed on it (<see cref="OwnBehaviourHooksAsync"/>).
        /// </summary>
        private static async Task NonPlayingSummonsAnswerAsync(NetworkStream stream, FightInstance fight,
                                                               Fighter owner, string trigger)
        {
            if (owner == null) return;
            var summons = TodosLosCombatientes(fight)
                .Where(f => f != null && f.IsAlive && f.EsInvocado && !f.JuegaTurno && f.Invocador == owner.Id
                            && (f.Buffs.Actitudes.Count > 0 || f.Conducta.Spell != 0))
                .ToList();
            foreach (var summon in summons)
            {
                if (!summon.IsAlive) continue;
                await ActitudesAsync(stream, fight, summon, trigger);
                if (summon.IsAlive && summon.Conducta.Spell != 0)
                    await OwnBehaviourHooksAsync(stream, fight, summon, trigger);
            }
        }

        /// <summary>
        /// A monster's summon that never takes a turn answering its summoner's turn start or end
        /// with the rows of its behaviour spell, armed on it as it came out (LanzarLaConductaAsync):
        /// only that spell's hooks it put on itself, not what others hooked on it. The Zarza
        /// carcelaria (7383, no CanPlay) starts on 28432, «792 under TB: its grade 2», whose 1080
        /// takes 100 MP from the foes in its melee -- «Elles vous retirent 100PM lorsqu'elles
        /// commencent leur tour à votre mêlée» (Dofus pour les noobs, «Les derniers d'entre nous»).
        /// Waiting on a turn of its own that never comes, it never took one.
        /// </summary>
        private static async Task OwnBehaviourHooksAsync(NetworkStream stream, FightInstance fight,
                                                         Fighter summon, string trigger)
        {
            summon.Buffs.BarrerEnganches(fight.RoundNumber);
            var own = summon.Buffs.ActiveSpells
                .Where(e => e.Hechizo == summon.Conducta.Spell && (e.Lanzador == 0 || e.Lanzador == summon.Id)
                            && !summon.Buffs.Actitudes.Contains(e.Hechizo))
                .ToList();
            if (own.Count == 0) return;
            await DentroDeUnaSecuenciaAsync(fight, summon, async () =>
            {
                foreach (var hook in own)
                {
                    if (!summon.IsAlive) break;
                    // Not from what the same hook, still resolving, has set off (see EngancheAsync).
                    var resolvingKey = (hook.Hechizo, trigger, summon.Id);
                    if (fight.HooksResolving.TryGetValue(resolvingKey, out int resolving) && resolving > 0) continue;
                    fight.HooksResolving[resolvingKey] = resolving + 1;
                    try
                    {
                        await FireHookAsync(stream, fight, summon, trigger, hook);
                    }
                    finally
                    {
                        if (--fight.HooksResolving[resolvingKey] <= 0) fight.HooksResolving.Remove(resolvingKey);
                    }
                }
            });
        }

        /// <summary>
        /// The attitudes the items give, fired at their moment.
        ///
        /// Each dofus and each trophy gives a "spell" through its effect 1175, and that spell says when
        /// it does its thing. The Ochre Dofus, for instance, has an effect with the "TB" trigger --
        /// start of turn -- that casts its own grade 3, and that one is what gives the action point if
        /// one has not been hit.
        /// </summary>
        private static async Task ActitudesAsync(NetworkStream stream, FightInstance fight,
                                                 Fighter quien, string disparador)
        {
            if (quien == null) return;

            // Whatever the attitudes announce goes inside ONE sequence of the bearer's, the
            // ordinary action one, opened right before the first frame goes out and closed at
            // the end; nothing is written when nothing comes out of them. The client only
            // applies what arrives inside an open jto, and the real server wraps a turn
            // trigger's casts exactly so: "jto{-12,3} jwe 300 ... jwe 103 ... jwi" at the
            // Tymobot's turn end -- which is where its death went out bare, and stayed on the
            // client's board -- and "jto{-12,3} jwe 300 jxm jwi" at its turn start.
            //
            // The opening is left with the fight (SequenceToOpen) and happens inside the
            // senders, not here: opening as soon as the engine returned SOMETHING sent an
            // empty "jto jwi" when that something had nothing to announce -- the Tymobot's
            // death trigger re-casting the state removal its turn end had already done -- and
            // an empty pair is a thing the real server never sends. Behind one the client
            // stopped acknowledging sequences and the fight stood still with the clock in
            // the negative.
            //
            // Nested: a death inside these attitudes fires the dead one's own, so a sequence
            // may already be owed. The inner opening runs the outer one first, so the frames
            // land in order -- outer jto, inner jto -- and the outer still closes last.
            bool abierta = false;
            var debidaAntes = fight.SequenceToOpen;
            Func<Task> abrir = null;
            abrir = async () =>
            {
                if (abierta) return;
                abierta = true;
                if (debidaAntes != null) await debidaAntes();
                await ATodosAsync(fight, new Game.SequenceStartEvent(Game.SequenceType.Triggered));
            };
            fight.SequenceToOpen = abrir;

            // Over a COPY: an attitude can disarm itself while it resolves -- the Silver Dofus
            // does, through its own 406 -- and removing from the list being walked threw
            // "Collection was modified" straight out of the connection handler, which is
            // what dropped the Ocra client mid-fight the first time the Dofus fired right.
            foreach (int actitud in quien.Buffs.Actitudes.ToList())
            {
                // An attitude's hook is ALWAYS on its grade one, not on the highest one the character
                // has open. The three grades of Amarillo Ocre are of minimum level 1, so asking for the
                // character's grade returned 3 -- the one that gives the action point -- and there is
                // no start-of-turn trigger there, so the attitude did nothing. The inner grades are
                // named by the hook itself. The one exception is an initial spell of the character's
                // own choices, held at his grade of the choice (see Buffs.GradoDeActitud).
                int grado = quien.Buffs.GradoDeActitud(actitud);
                // For the test harness: which attitude answered which trigger, to check an item's.
                if (Network.ControlApi.TestKey.Length > 0
                    && Managers.SpellEffects.De(actitud, grado).Any(e => e.Triggers.Split('|').Contains(disparador)))
                    Program.LogDebug($"[Fight] Attitude {actitud} of {quien.Id} answers {disparador}.");

                // One given during the fight -- a summon's own spell -- holds its delayed rows back
                // from the round it was given in, as a hooked spell does: the fairy's "141 under
                // TE, delay 1" kills her at the end of her SECOND turn. Read as a second wait, it
                // was put off to the next round's first turn and she died before her second one.
                int givenIn = quien.Buffs.RoundAttitudeGiven(actitud);
                // Rows that wait on his enemies' turns are theirs (ActitudesQueLoVigilanAsync).
                if (EsDeTurno(disparador)
                    && Managers.SpellEffects.De(actitud, grado).Any(VigilaElTurnoDeSusEnemigos))
                {
                    var propias = Managers.SpellEffects.De(actitud, grado).Where(row => !VigilaElTurnoDeSusEnemigos(row)).ToList();
                    if (propias.Count > 0)
                        await AplicarEfectosAsync(stream, fight, quien, actitud, grado, quien, disparador, quien.CellId,
                                                  tirada: propias, armar: false,
                                                  rondaDelEnganche: givenIn, delayHoldsBackOnly: givenIn >= 0);
                    continue;
                }
                // What swaps him goes first, and the rest finds him where he went: Nileza's
                // reflection is drawn around the cell she lands on (EffectEngine.SwapsBeforeTheRest).
                var swapsFirst = Managers.EffectEngine.SwapsBeforeTheRest(actitud, grado, disparador);
                if (swapsFirst.Count > 0)
                {
                    await AplicarEfectosAsync(stream, fight, quien, actitud, grado, quien, disparador, quien.CellId,
                                              tirada: swapsFirst, armar: false,
                                              rondaDelEnganche: givenIn, delayHoldsBackOnly: givenIn >= 0);
                    var rest = Managers.SpellEffects.De(actitud, grado).Where(row => !swapsFirst.Contains(row)).ToList();
                    if (quien.IsAlive)
                        await AplicarEfectosAsync(stream, fight, quien, actitud, grado, quien, disparador, quien.CellId,
                                                  tirada: rest, armar: false,
                                                  rondaDelEnganche: givenIn, delayHoldsBackOnly: givenIn >= 0);
                }
                else
                    await AplicarEfectosAsync(stream, fight, quien, actitud, grado, quien, disparador, quien.CellId, armar: false,
                                              rondaDelEnganche: givenIn, delayHoldsBackOnly: givenIn >= 0);

                // And the grades the attitude chains, on their own. It is needed because a chained
                // grade can bring effects with ITS own trigger: Amarillo Ocre's grade 3 is cast at the
                // start of the turn and gives the action point on the spot, but it also carries inside
                // a "remove the state" with an END of turn trigger, and that one has to be fetched
                // when the turn ends.
                //
                // Down the whole chain, not one level: the Burlador de la Muerte's grade 1 casts
                // 11468, whose 1160s cast its grade 2 or 3 by the bearer's life, and it is grade 2
                // that holds "loses 10% of his life at the start of each turn" -- one level down,
                // it never went off. And only the grades he has cast (Buffs.GradosLanzados): a
                // grade never cast, or taken away by a 406 since, has left no hook on him.
                var vistos = new HashSet<(int, int)> { (actitud, grado) };
                var porVer = new Queue<(int Spell, int Grade, int Depth)>();
                void Encadenados(int spell, int grade, int depth)
                {
                    if (depth > 4) return;
                    foreach (var efecto in Managers.SpellEffects.De(spell, grade))
                    {
                        if (!Managers.EffectEngine.CastsASpell(efecto) || efecto.DiceNum <= 0) continue;
                        var hijo = (efecto.DiceNum, efecto.DiceSide > 0 ? efecto.DiceSide : 1);
                        if (vistos.Add(hijo)) porVer.Enqueue((hijo.Item1, hijo.Item2, depth + 1));
                    }
                }
                Encadenados(actitud, grado, 0);
                while (porVer.Count > 0)
                {
                    var (spell, grade, depth) = porVer.Dequeue();
                    Encadenados(spell, grade, depth);
                    if (!quien.Buffs.GradosLanzados.Contains((spell, grade))) continue;
                    // A chained grade can also be armed as a hook. Respect the
                    // same trigger guard here as in EngancheAsync.
                    if (fight.HooksResolving.TryGetValue((spell, disparador, quien.Id), out int depthInHook)
                        && depthInHook > 0) continue;
                    // And one standing as his hook goes off there, right behind the attitudes: here as
                    // well, its rows went off twice. The Pandawa's 12830 chains 32177, whose "792
                    // 32176 under EACT3" put two Vertigos on the ally he lifted: -100% damage for -50%.
                    // Not a grade of an attitude itself, which the hooks leave to this loop.
                    if (!quien.Buffs.Actitudes.Contains(spell)
                        && quien.Buffs.ActiveSpells.Any(e => e.Hechizo == spell && e.Grado == grade
                                                             && (e.Lanzador == 0 || e.Lanzador == quien.Id) && e.Vivo(fight.RoundNumber)
                                                             && (e.Filas == null || FilasArmadas(e, disparador).Count > 0))) continue;
                    await AplicarEfectosAsync(stream, fight, quien, spell, grade,
                                              quien, disparador, quien.CellId, armar: false,
                                              rondaDelEnganche: givenIn, delayHoldsBackOnly: givenIn >= 0);
                }
            }

            if (abierta)
            {
                // Nothing of ours is owed any more; the outer one, if any, opened with us.
                if (fight.SequenceToOpen == abrir) fight.SequenceToOpen = null;
                await ATodosAsync(fight, new Game.SequenceEndEvent(fight.SiguienteAccion(), quien.Id));
            }
            else if (fight.SequenceToOpen == abrir)
            {
                // Nothing came out: the sequence never opened, and whatever was owed before
                // us is owed again.
                fight.SequenceToOpen = debidaAntes;
            }
        }

        /// <summary>How deep triggers may set off triggers before it is a loop in the data.</summary>
        private const int TopeDeDisparosEncadenados = 6;

        /// <summary>
        /// Whether the trigger is a state's being put (EON/EACT) while a 952 holds that state off.
        /// </summary>
        /// <remarks>
        /// A state switched off does not count, so its being put sets off nothing: the Sadida
        /// temple's Horlemar (5965) is put vulnerable (1552) at the start and its glyphs switch that
        /// off at once (15073); the EON1552 queued behind them handed the player the state the
        /// Atrapapesadillas asks for (1527) in the first round. It goes off when the 952 falls
        /// (<see cref="EstadosQueVuelven"/>).
        /// </remarks>
        internal static bool EstadoApagado(Fighter quien, string disparador)
        {
            int estado;
            if (disparador.StartsWith("EON", StringComparison.Ordinal))
            {
                if (!int.TryParse(disparador.Substring(3), out estado)) return false;
            }
            else if (disparador.StartsWith("EACT", StringComparison.Ordinal))
            {
                if (!int.TryParse(disparador.Substring(4), out estado)) return false;
            }
            else return false;
            return estado != 0 && quien.Buffs.Desactivado(estado);
        }

        /// <summary>
        /// The triggers of the states the fallen rows give back: a 952 that held a state off, gone
        /// while the state is still put, lets it count again, as if put now (EON and EACT).
        /// </summary>
        internal static List<string> EstadosQueVuelven(Fighter quien, IEnumerable<Buff> caidos)
        {
            var disparos = new List<string>();
            foreach (int estado in caidos.Where(b => b.Estado != 0 && !b.Pendiente
                                                    && b.EffectId == Jondo.Unity.World.Combat.EffectSupport.DisableState)
                                         .Select(b => b.Estado).Distinct())
            {
                if (!quien.Buffs.TieneEstado(estado)) continue;
                disparos.Add(Managers.EffectEngine.AlPonerseElEstado(estado));
                disparos.Add(Managers.EffectEngine.AlActivarseElEstado(estado));
            }
            return disparos;
        }

        /// <summary>
        /// Fires one trigger on a fighter: what his attitudes and his hooked spells hold for it.
        /// The triggers a trigger sets off go the same way, and past a few levels deep they stop.
        /// </summary>
        /// <summary>
        /// A threshold (2872) that holds the life where it stands: the loss that reaches it goes
        /// no further. Cuts <paramref name="pierde"/> down to it and returns the threshold crossed,
        /// or null. Blows and the «-N% HP» that is no blow both stop there: the yokai of «De la
        /// mano» puts one on himself and then loses all his life, and stays standing.
        /// </summary>
        /// <summary>
        /// Does a threshold crossed go? Only when somebody waits on its crossing: a "TR" and the
        /// spell that put it, in some row of the game. Guerra's Arsenal and Miseria change at theirs
        /// (and those spells take theirs off themselves, 406 or 1406). One nobody waits on is a
        /// floor that lasts: the yokai's 18789, «se laisse un seuil de 1PV (infini)», dies only
        /// when healed up to its maximum (18790, "141 *v100").
        ///
        /// And one somebody waits on lasts as well when no spell of the game takes it off and its
        /// crossing leaves the bearer in a state (950): he is meant to go on standing in it. The
        /// horsemen of the Eliocalypse stay at 10 % «weakened» (21122, 21123: state 2662) until each
        /// is neutralised on his glyph, and only the four neutralised together fall (21126, 141).
        /// </summary>
        private static bool SeVaAlCruzarlo(Jondo.Unity.World.Fights.Buff umbral)
            => AlguienEsperaElUmbral.GetOrAdd(umbral.HechizoOrigen, spell =>
            {
                try
                {
                    string tr = Managers.EffectEngine.AlCruzarElUmbral(spell);
                    using var connection = new Microsoft.Data.Sqlite.SqliteConnection(DatabaseManager.WorldConnectionString);
                    connection.Open();
                    bool waited = false, leavesAState = false, takenOff = false;
                    using (var command = connection.CreateCommand())
                    {
                        command.CommandText = "SELECT EffectsJson FROM SpellLevels WHERE EffectsJson LIKE $p;";
                        command.Parameters.AddWithValue("$p", "%" + tr + "%");
                        using var reader = command.ExecuteReader();
                        while (reader.Read())
                            foreach (var row in Rows(reader.GetString(0)))
                            {
                                if (!row.Triggers.Split('|').Contains(tr)) continue;
                                waited = true;
                                leavesAState |= Managers.SpellEffects.De(row.DiceNum, row.DiceSide).Any(e => e.EffectId == 950);
                            }
                    }
                    if (!waited) return false;
                    if (!leavesAState) return true;
                    using (var command = connection.CreateCommand())
                    {
                        command.CommandText = "SELECT EffectsJson FROM SpellLevels WHERE EffectsJson LIKE $p;";
                        command.Parameters.AddWithValue("$p", "%\"value\":" + spell + ",%");
                        using var reader = command.ExecuteReader();
                        while (!takenOff && reader.Read())
                            takenOff = Rows(reader.GetString(0)).Any(r => r.EffectId is 406 or 1406 && r.Value == spell);
                    }
                    return takenOff;
                }
                catch (Exception ex)
                {
                    Program.LogDebug($"[Fight] Could not look up who waits on threshold {spell}: {ex.Message}");
                    return true;
                }

                static List<(int EffectId, int DiceNum, int DiceSide, int Value, string Triggers)> Rows(string json)
                {
                    using var document = System.Text.Json.JsonDocument.Parse(json);
                    return document.RootElement.EnumerateArray().Select(e => (
                        e.GetProperty("effectId").GetInt32(), e.GetProperty("diceNum").GetInt32(),
                        e.GetProperty("diceSide").GetInt32(), e.GetProperty("value").GetInt32(),
                        e.GetProperty("triggers").GetString() ?? "")).ToList();
                }
            });

        /// <summary>
        /// The threshold just crossed: gone or left as a floor (<see cref="SeVaAlCruzarlo"/>), it sets
        /// off its "TR". A blow that finds the bearer already at a lasting floor crosses nothing.
        /// </summary>
        private static async Task CrossTheThresholdAsync(NetworkStream stream, FightInstance fight, Fighter target,
                                                         Jondo.Unity.World.Fights.Buff umbral, int lifeLost)
        {
            if (umbral == null || !target.IsAlive) return;
            if (KeepsSourceThreshold(fight, target, umbral))
                Program.LogDebug($"[SourceSisters] {target.Id} keeps its threshold {umbral.HechizoOrigen}.");
            else if (SeVaAlCruzarlo(umbral))
            {
                if (!target.Buffs.QuitarFila(umbral)) return;
                await ATodosAsync(fight, new Game.FightEffectRemovedEvent(target.Id, umbral.Numero));
            }
            else if (lifeLost <= 0) return;
            await DispararAsync(stream, fight, target, Managers.EffectEngine.AlCruzarElUmbral(umbral.HechizoOrigen));
        }

        private static readonly ConcurrentDictionary<int, bool> AlguienEsperaElUmbral = new();

        private static Jondo.Unity.World.Fights.Buff UmbralQueFrena(FightInstance fight, Fighter target, ref int pierde)
        {
            if (pierde <= 0) return null;
            foreach (var umbral in target.Buffs.Puestos
                         .Where(b => b.EffectId == Managers.EffectEngine.Umbral && !b.Pendiente && b.Vivo(fight.RoundNumber))
                         .OrderByDescending(b => b.Cuanto).ToList())
            {
                int suelo = Math.Max(1, (int)Math.Ceiling(target.MaxHP * umbral.Cuanto / 100.0));
                // Already at the floor, the threshold still holds it there: the yokai of «De la mano»
                // sits at 1 life of 2700 behind his own, «un seuil de 1PV (infini)», and the blows
                // that found him there went through it and killed him.
                if (target.CurrentHP < suelo || target.CurrentHP - pierde > suelo) continue;
                pierde = target.CurrentHP - suelo;
                Program.LogDebug($"[Fight] {target.Id} stays at its {umbral.Cuanto}% threshold ({suelo} life).");
                return umbral;
            }
            return null;
        }

        private const int SramCriticalBonus = 21979;

        internal static async Task CriticalHitAsync(NetworkStream stream, FightInstance fight, Fighter caster,
                                                    bool sramBonusAtRoll)
        {
            // Damage can reveal a Sram and arm 21979 after this hit has already
            // rolled. Only a later critical can consume that newly gained bonus.
            const string trigger = Managers.EffectEngine.AlGolpeCritico;
            var key = (SramCriticalBonus, trigger, caster.Id);
            bool defer = !sramBonusAtRoll && caster.Buffs.ActiveSpells.Any(h => h.Hechizo == SramCriticalBonus)
                         && fight.HooksResolving.TryAdd(key, 1);
            try { await DispararAsync(stream, fight, caster, trigger); }
            finally { if (defer) fight.HooksResolving.Remove(key); }
        }

        internal static async Task DispararAsync(NetworkStream stream, FightInstance fight,
                                                Fighter quien, string disparador)
        {
            if (quien == null || !quien.IsAlive || string.IsNullOrEmpty(disparador)) return;
            if (EstadoApagado(quien, disparador))
            {
                Program.LogDebug($"[Fight] Trigger {disparador} on {quien.Id} skipped: a 952 holds its state off.");
                return;
            }
            if (fight.TriggerDepth >= TopeDeDisparosEncadenados)
            {
                Program.LogDebug($"[Fight] Trigger {disparador} on {quien.Id} discarded: " +
                                 $"{fight.TriggerDepth} chained triggers.");
                return;
            }
            fight.TriggerDepth++;
            try
            {
                await ActitudesAsync(stream, fight, quien, disparador);
                await EngancheAsync(stream, fight, quien, disparador);
                await ActitudesQueLoVigilanAsync(stream, fight, quien, disparador);
            }
            finally
            {
                fight.TriggerDepth--;
            }
        }

        /// <summary>
        /// A state going on or off someone, answered by ANOTHER fighter's attitude whose row waits
        /// on it and names him: Klim's Bravura (23893) holds "792 on A under EON218", so an enemy
        /// put in Pacifista casts its grade 2 at himself and dies. Only the bearer's own attitudes
        /// were asked, and Klim never takes 218 himself, so nobody ever died of it. The row goes
        /// off on the one who changed state and nobody else, as an armed hook would.
        ///
        /// A turn trigger too, for a row that names only the bearer's enemies (VigilaElTurnoDeSusEnemigos):
        /// Toxoliat's Bravura (23880) holds "793 on A under TB", and the guide has it so: «À chaque
        /// début de tour, les personnages posent un glyphe en zone croix de taille 1 autour d'eux».
        /// Each player lays his glyph at the start of HIS turn, after the glyphs already there have
        /// been checked, and has the turn to walk out of it. Fired on the boss's own turn start, the
        /// glyph went under every player at once and killed each one at his next turn start.
        /// </summary>
        private static async Task ActitudesQueLoVigilanAsync(NetworkStream stream, FightInstance fight,
                                                             Fighter quien, string disparador)
        {
            bool deTurno = EsDeTurno(disparador);
            if (!deTurno
                && !disparador.StartsWith("EON", StringComparison.Ordinal)
                && !disparador.StartsWith("EOFF", StringComparison.Ordinal)
                && disparador != Managers.EffectEngine.AlMorir) return;
            if (deTurno)
            {
                if (!quien.IsAlive) return;
                await DentroDeUnaSecuenciaAsync(fight, quien,
                    () => VigilantesAsync(stream, fight, quien, disparador, soloLosDeTurno: true));
                return;
            }
            await VigilantesAsync(stream, fight, quien, disparador, soloLosDeTurno: false);
        }

        private static bool EsDeTurno(string disparador)
            => string.Equals(disparador, Managers.EffectEngine.AlEmpezarElTurno, StringComparison.OrdinalIgnoreCase)
               || string.Equals(disparador, Managers.EffectEngine.AlAcabarElTurno, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// An attitude row on a turn trigger whose mask holds the bearer's enemies and nothing
        /// else ("A"): a hook on each of them, going off at THEIR turn, not at the bearer's.
        /// </summary>
        internal static bool VigilaElTurnoDeSusEnemigos(Managers.SpellEffect fila)
        {
            if (!fila.Disparadores().Any(EsDeTurno)) return false;
            var lados = (fila.TargetMask ?? "").Split(',').Select(t => t.Trim())
                                               .Where(t => t.Length == 1 && char.IsLetter(t[0])).ToList();
            return lados.Count > 0 && lados.All(t => t == "A");
        }

        private static async Task VigilantesAsync(NetworkStream stream, FightInstance fight,
                                                  Fighter quien, string disparador, bool soloLosDeTurno)
        {
            foreach (var vigia in fight.Azul.Concat(fight.Rojo).ToList())
            {
                if (vigia == quien || !vigia.IsAlive || vigia.Buffs.Actitudes.Count == 0) continue;
                foreach (int actitud in vigia.Buffs.Actitudes.ToList())
                {
                    if (!quien.IsAlive) return;
                    int grado = vigia.Buffs.GradoDeActitud(actitud);
                    var filas = Managers.SpellEffects.De(actitud, grado)
                        .Where(fila => fila.RespondeA(disparador)
                                       && !LaMascaraEsDelLanzador(fila.TargetMask)
                                       && (!soloLosDeTurno || VigilaElTurnoDeSusEnemigos(fila))
                                       && Managers.EffectEngine.CumpleLaMascara(vigia, quien, fila.TargetMask))
                        .ToList();
                    if (filas.Count == 0) continue;
                    Program.LogDebug($"[Fight] Attitude {actitud} of {vigia.Id} answers {disparador} on {quien.Id}.");
                    await AplicarEfectosAsync(stream, fight, vigia, actitud, grado, quien, disparador, quien.CellId,
                                              tirada: filas, armar: false, soloAlObjetivo: true);
                }
            }
        }

        /// <summary>A mask naming the caster alone ("C", "C,F4460"): his own business, not a watch.</summary>
        private static bool LaMascaraEsDelLanzador(string mascara)
        {
            var lados = (mascara ?? "").Split(',').Select(t => t.Trim())
                                       .Where(t => t.Length > 0 && !t.StartsWith("*") && char.IsLetter(t[0])
                                                   && t.Length == 1).ToList();
            return lados.Count == 0 || lados.All(t => t == "C");
        }

        /// <summary>
        /// Whether a blow counts as one for what waits on being hit by an enemy (DBE). One the
        /// resistances swallow whole still does: the Minotauroro starts at 100% in every element,
        /// and his Choque, waiting on that very blow, is what takes 10% off them each time. Only a
        /// blow that was worth something and came to nothing on the way (a shield) is left out.
        /// </summary>
        internal static bool IsABlow(int applied, int computed, bool byAnEnemy)
            => byAnEnemy && (applied > 0 || computed <= 0);

        /// <summary>
        /// The triggers of a blow, on both ends of it. On the one hit: damage at all (D), of the
        /// blow's element (DN DE DF DW DA), from his own side (DBA), in melee (DCAC). On the one
        /// who hit: the damage he dealt, by element (CDN CDE CDF CDW CDA) and in melee (CDM) --
        /// Hell Mina counts her players' blows of each element so. The one at the other end is
        /// the fight's TriggeringAttacker meanwhile, for the "O" of the masks and the source of
        /// a 1018.
        /// </summary>
        private static async Task DispararLosDelGolpeAsync(NetworkStream stream, FightInstance fight,
                                                           Fighter caster, Fighter target, int elemento, bool deCerca,
                                                           int dano = 0, bool deHechizo = false,
                                                           int inicial = -1)
        {
            var antes = fight.TriggeringAttacker;
            if (target.MonsterId == 107) ChallengeWatcher.MinaHit(fight, caster, target, elemento);
            var danoAntes = fight.DanoDelDisparo;
            var inicialAntes = fight.DanoInicialDelDisparo;
            fight.DanoInicialDelDisparo = inicial < 0 ? null : inicial;
            var elementoAntes = fight.ElementoDelDisparo;
            fight.TriggeringAttacker = caster;
            fight.DanoDelDisparo = dano;
            fight.ElementoDelDisparo = elemento;
            // Each row answers the blow once, whichever of its triggers came first (see
            // SpellEffect.AlreadyFiredByTheBlow): one set for the one hit, another for the hitter.
            var yaDisparados = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Managers.SpellEffect.AlreadyFiredByTheBlow.Value = yaDisparados;
            async Task Fire(Fighter on, string trigger)
            {
                await DispararAsync(stream, fight, on, trigger);
                yaDisparados.Add(trigger);
            }
            await Fire(target, Managers.EffectEngine.AlRecibirDano);
            // A spell's blow, not a weapon's (DS): the Xelor's cómplice returns "una parte de los
            // daños de hechizo que sufre" through its 792 under DS, and in its capture it goes
            // off after the Xelor's 13254 lands on it.
            if (deHechizo) await Fire(target, Managers.EffectEngine.AlRecibirDanoDeHechizo);
            // A trap's blow (DT): Toxinas "vuelve a aplicarse mientras ... el objetivo sufra daños de
            // trampas", Concentración de Chakra "roba vida ... si este sufre daños de trampas".
            if (fight.CurrentGlyphType == Managers.EffectEngine.ColocaUnaTrampa)
                await Fire(target, Managers.EffectEngine.AlSufrirDanoDeTrampa);
            // A blow that came through the portals (PDT): Qilby's islet glyphs (32144) go when
            // whoever stands on them is hit from another islet.
            if (fight.ProjectedFrom >= 0)
                await Fire(target, Managers.EffectEngine.AlSufrirDanoPorUnPortal);
            await Fire(target, Managers.EffectEngine.DanoDeElemento(elemento));
            if (caster != target && caster.TeamId == target.TeamId)
                await Fire(target, Managers.EffectEngine.DanoDeAliado);
            if (deCerca) await Fire(target, Managers.EffectEngine.DanoCuerpoACuerpo);
            if (caster.EsInvocado) await Fire(target, Managers.EffectEngine.DanoDeInvocacion);

            if (caster != target && caster.IsAlive)
            {
                fight.TriggeringAttacker = target;
                yaDisparados.Clear();
                await Fire(caster, Managers.EffectEngine.CausaDanoDeElemento(elemento));
                if (deCerca) await Fire(caster, Managers.EffectEngine.CausaDanoDeCerca);
                else await Fire(caster, Managers.EffectEngine.CausaDanoDeLejos);
                // Any blow dealt (CD), a spell's (CDS), next door (CDCAC), to a foe (CDBE) or to
                // an ally (CDBA): Cronoensanamiento's "CDS|CDM", Brutalitis's "CDCAC|CDS".
                if (caster.IsAlive) await Fire(caster, "CD");
                if (deHechizo && caster.IsAlive) await Fire(caster, "CDS");
                if (deCerca && caster.IsAlive) await Fire(caster, "CDCAC");
                if (caster.IsAlive) await Fire(caster, caster.TeamId == target.TeamId ? "CDBA" : "CDBE");
            }
            fight.TriggeringAttacker = antes;
            fight.DanoDelDisparo = danoAntes;
            fight.DanoInicialDelDisparo = inicialAntes;
            fight.ElementoDelDisparo = elementoAntes;
        }

        /// <summary>
        /// A cast's damage, with the usual formula.
        ///
        ///   base × (100 + the element's characteristic + power) / 100
        ///   minus the fixed resistance, times (1 − resistance%)
        ///
        /// The calculation is done by <see cref="Jondo.Unity.World.Fights.DamageCalculator"/>, which was
        /// already written and is Dofus's; here only who gets it is chosen and the result is sent.
        /// </summary>
        /// <param name="tirada">The cast's draw of the random rows; drawn here when null.</param>
        internal static async Task HurtAsync(NetworkStream stream, FightInstance fight,
                                            Fighter caster, int spell, int grade, Fighter target,
                                            int celdaApuntada = -1, bool critico = false,
                                            IReadOnlyList<Managers.SpellEffect> tirada = null,
                                            string disparador = Managers.EffectEngine.AlLanzar,
                                            bool soloAlObjetivo = false, WeaponHit weapon = default)
        {
            // An area spell hits even if there is nobody EXACTLY on the aimed cell, so it is no
            // longer possible to leave here for lack of a direct target.
            if (target == null && celdaApuntada < 0) return;

            // The damage comes from the spell's EFFECTS, not from a flattened summary.
            //
            // It used to ask for a SpellCombatData that kept a single pair of dice, and only looked
            // at effects 96 to 100. That broke three things at once: Flecha Voraz hits with 94 --
            // fire steal -- and did not fit, Ojo de Topo with 91, and Tiro de Repliegue, which has
            // NOT a single damage effect, ended up taking life all the same.
            //
            // Now the engine is asked which blows this spell deals on this target. If it deals
            // none, nobody is touched here.
            // Bare-handed, the hit is the punch's own level (spell 0, 6-7 neutral), the one the
            // client previews: with no weapon to read, the punch dealt nothing.
            var golpes = spell != 0
                ? Managers.EffectEngine.Golpes(fight, caster, spell, grade, target, celdaApuntada, critico, tirada,
                                               disparador, soloAlObjetivo)
                : weapon.Data != null
                    ? GolpeDelArma(fight, caster, target, celdaApuntada, critico, weapon.Data)
                    : Managers.EffectEngine.Golpes(fight, caster, 0, PunchGrade, target, celdaApuntada, critico,
                                                   null, disparador, soloAlObjetivo);
            if (golpes.Count == 0) return;

            // The die is rolled ONCE per effect, not once per target: if a "25 to 30" spell rolls a
            // 26, 26 goes in at the centre of the area and the same 26, reduced by distance, goes
            // in for those around. Rolling per head, two creatures next to the centre would get
            // different numbers and the player would see an area that does not add up.
            var dados = new Dictionary<int, int>();

            // Life reaches the client as an ABSOLUTE sheet. On a spell with several lines, sending
            // one between each damage figure puts the sheet and the animations in a race and can
            // make the bar visibly climb back up. So the life before the action is remembered and
            // a single final sheet goes out once every line has been applied.
            var vidasAntes = new Dictionary<long, (Fighter Fighter, int Vida)>();
            vidasAntes[caster.Id] = (caster, caster.CurrentHP);
            foreach (var (_, _, aQuien, _) in golpes)
            {
                if (!vidasAntes.ContainsKey(aQuien.Id))
                    vidasAntes[aQuien.Id] = (aQuien, aQuien.CurrentHP);
            }

            foreach (var (efecto, elementoDelGolpe, aQuien, lejos) in golpes)
            {
                if (!dados.TryGetValue(efecto.EffectUid, out int sacado))
                {
                    sacado = TirarElDado(efecto);
                    dados[efecto.EffectUid] = sacado;
                }
                await UnGolpeAsync(stream, fight, caster, spell, efecto, elementoDelGolpe, aQuien,
                                   sacado, lejos, critico,
                                   fromTurnTrigger: !string.Equals(disparador, Managers.EffectEngine.AlLanzar,
                                                                   StringComparison.OrdinalIgnoreCase),
                                   turnTrigger: disparador, weaponTemplate: weapon.Template);
            }

            foreach (var estado in vidasAntes.Values)
            {
                if (estado.Fighter.CurrentHP != estado.Vida)
                    await RefrescarLaVidaAsync(stream, fight, estado.Fighter, caster);
            }
        }

        /// <summary>
        /// The base damage coming from the effect's die: from <c>diceNum</c> to <c>diceSide</c>, both
        /// included. If there is no side, it is a fixed number.
        ///
        /// The AVERAGE used to be taken, so a 25 to 30 spell always hit 27 and in the game a hit was
        /// never seen to vary.
        /// </summary>
        private static int TirarElDado(Managers.SpellEffect efecto)
        {
            int minimo = efecto.DiceNum;
            int maximo = Math.Max(efecto.DiceNum, efecto.DiceSide);
            if (maximo <= minimo) return minimo;
            lock (_dado) return _dado.Next(minimo, maximo + 1);
        }

        private static readonly Random _dado = new Random();

        /// <summary>The punch's one grade in SpellLevels (spell 0, level 10461).</summary>
        private const int PunchGrade = 1;

        /// <summary>
        /// What the weapon's hit does besides the damage (SpellCombatData.WeaponSideLines), on
        /// everybody in its type's zone but its wielder, through the effects engine like any
        /// spell's row: the points it takes or steals for the target's turn, its push or pull, its
        /// heal.
        /// </summary>
        internal static async Task WeaponSideLinesAsync(NetworkStream stream, FightInstance fight, Fighter caster,
                                                       Fighter target, int celdaApuntada, bool critico, SpellCombatData arma)
        {
            if (arma.WeaponSideLines.Count == 0) return;
            var zona = Managers.WeaponZones.Of(arma.WeaponType);
            // A critical hit's bonus goes on the heals too, as on the damage.
            int bonus = critico ? arma.CriticalHitBonus : 0;
            int cual = 0;
            var filas = arma.WeaponSideLines.Select(linea => new Managers.SpellEffect
            {
                EffectId = linea.Effect,
                EffectUid = -100 - (++cual),
                DiceNum = linea.Min + (linea.Effect == HealingWeaponLine ? bonus : 0),
                DiceSide = linea.Max + (linea.Effect == HealingWeaponLine ? bonus : 0),
                // Points taken or stolen hold for the target's coming turn, as a spell's do.
                Duration = Managers.EffectEngine.EsRetiradaEsquivable(linea.Effect) ? 1 : 0,
                TargetMask = "g,A",
                Forma = zona.Shape,
                Tamano = zona.Size,
                TamanoMinimo = zona.MinSize,
            }).ToList();
            await AplicarEfectosAsync(stream, fight, caster, 0, 0, target, Managers.EffectEngine.AlLanzar,
                                      celdaApuntada, critico, filas);
        }

        /// <summary>«#1 a #2 de curas de fuego» (108), a healing weapon's line.</summary>
        private const int HealingWeaponLine = 108;

        /// <summary>The equipped weapon's hit, which still comes from the usual summary.</summary>
        /// <remarks>
        /// Every damage line hits each fighter in the weapon's zone except the wielder.
        /// The weapon's critical bonus and the zone's damage falloff apply to each line.
        /// </remarks>
        private static List<(Managers.SpellEffect Efecto, int Elemento, Fighter Sobre, int Lejos)>
            GolpeDelArma(FightInstance fight, Fighter caster, Fighter target, int celdaApuntada, bool critico, SpellCombatData arma)
        {
            var fuera = new List<(Managers.SpellEffect, int, Fighter, int)>();
            if (arma.BaseDamageMin <= 0 && arma.BaseDamageMax <= 0) return fuera;

            int centro = celdaApuntada >= 0 ? celdaApuntada : target?.CellId ?? -1;
            if (centro < 0) return fuera;
            var zona = Managers.WeaponZones.Of(arma.WeaponType);
            var celdas = Jondo.Unity.World.Maps.Zone.Casillas(zona.Shape, zona.Size, caster.CellId, centro, zona.MinSize);
            var alcanzados = new List<Fighter>();
            foreach (int celda in celdas)
            {
                foreach (var quien in TodosLosCombatientes(fight))
                {
                    if (quien != null && quien.IsAlive && quien != caster && quien.CellId == celda
                        && !alcanzados.Contains(quien))
                        alcanzados.Add(quien);
                }
            }
            if (alcanzados.Count == 0) return fuera;

            int bonus = critico ? arma.CriticalHitBonus : 0;

            // Distinct weapon lines can share the same roll range, as on Arc Volkorne.
            // Each line needs its own effect UID so it rolls independently.
            int cual = 0;
            foreach (var linea in arma.WeaponLines)
            {
                var fila = new Managers.SpellEffect
                {
                    EffectId = linea.Effect,
                    EffectUid = -(++cual),
                    Element = linea.Element,
                    DiceNum = linea.Min + bonus,
                    DiceSide = linea.Max + bonus,
                    Forma = zona.Shape,
                    Tamano = zona.Size,
                    TamanoMinimo = zona.MinSize,
                    PasoDeCaida = zona.DecreaseStep,
                    TopeDeCaida = zona.MaxSteps,
                };
                // The best and worst element's lines are asked of the wielder at the hit.
                int elemento = Managers.EffectEngine.ElementOfTheBlow(fila, caster, fight.RoundNumber);
                foreach (var quien in alcanzados)
                {
                    fuera.Add((fila, elemento, quien,
                               Managers.EffectEngine.FalloffCells(fila, caster.CellId, centro, quien.CellId)));
                }
            }

            // And if for whatever reason there are no lines, it hits with what there was: better a
            // hit than none.
            if (fuera.Count == 0 && target != null)
            {
                fuera.Add((new Managers.SpellEffect
                {
                    EffectId = 0,
                    DiceNum = arma.BaseDamageMin,
                    DiceSide = arma.BaseDamageMax,
                }, arma.Element, target, 0));
            }
            return fuera;
        }

        /// <summary>
        /// Whose characteristics a hit scales with: the summoner for a bomb, the caster for
        /// everybody else.
        /// </summary>
        /// <remarks>
        /// Identity stays with the caster -- the bomb is still who is announced as hitting, whose
        /// combo is read, whose spell buffs apply. Only the NUMBERS come from the Rogue: element,
        /// power, flat and critical damage, and the final-damage modifier. That is the standard
        /// rule for bombs and it is what the captures show, see <see cref="UnGolpeAsync"/>.
        /// </remarks>
        private static Fighter StatSourceOf(FightInstance fight, Fighter caster)
        {
            if (caster != null && caster.EsInvocado && EsBomba(caster.MonsterId))
                return fight.Buscar(caster.Invocador) ?? caster;
            return caster;
        }

        internal static async Task UnGolpeAsync(NetworkStream stream, FightInstance fight,
                                               Fighter caster, int spell,
                                               Managers.SpellEffect efecto, int elemento,
                                               Fighter target, int sacadoDelDado, int lejosDelCentro,
                                               bool critical, int? capturedSpellBonus = null,
                                               bool fulmina = false, bool fromTurnTrigger = false,
                                               string turnTrigger = null, bool ignoreReappliedShield = false,
                                               int? networkCombo = null, int weaponTemplate = 0)
        {
            Fighter selectedTarget = target;
            // A copy goes at the first point of damage and takes none; a poison, which arrives
            // on a turn trigger, does not count. And the original's copies all go when HE is
            // hit -- and he takes the damage as anybody.
            if (target.EsIlusion)
            {
                if (!fromTurnTrigger) await IllusionHitAsync(stream, fight, target);
                return;
            }
            if (target.Ilusiones.Count > 0 && !fromTurnTrigger)
            {
                await DesvanecerLasIlusionesAsync(stream, fight, target);
            }

            // «Intercepta los daños» (765): the one who put the row takes the blow in the place of
            // the one hit, once -- an interceptor's own rows do not pass it on. INFERRED, see
            // EffectEngine.InterceptaLosDanos.
            if (!fulmina)
            {
                var intercepta = Interceptor(fight, caster, target, fromTurnTrigger);
                if (intercepta != null)
                {
                    Program.LogDebug($"[Combat] {intercepta.Id} intercepts the blow of {caster.Id} on {target.Id}.");
                    target = intercepta;
                }
            }

            // An ally no blow of its own side hurts: the bodyguard of «La bande des Toxines».
            if (target.ImmuneToAllies && caster != null && caster.Id != target.Id && caster.TeamId == target.TeamId)
            {
                Program.LogDebug($"[Combat] {target.Id} takes nothing from its ally {caster.Id}.");
                return;
            }

            // The catalogue's element and the characteristic for its flat damage.
            var (element, flatElementStat) = elemento switch
            {
                1 => (Jondo.Unity.World.Fights.ElementType.Earth, 88),
                2 => (Jondo.Unity.World.Fights.ElementType.Fire, 89),
                3 => (Jondo.Unity.World.Fights.ElementType.Water, 90),
                4 => (Jondo.Unity.World.Fights.ElementType.Air, 91),
                _ => (Jondo.Unity.World.Fights.ElementType.Neutral, 92),
            };

            // WHOSE NUMBERS THE HIT SCALES WITH. For anybody but a bomb, its own. A bomb has no
            // characteristics of its own -- no intelligence, no power, no flat damage -- so its
            // explosion came out as the bare die: "14 pasa a 45" in the log for an Explobomba at
            // Combo XI, while a wall of the very same dice, cast in the Rogue name, hit for 171.
            //
            // Measured in "tymador-bomba de agua y sismobomba resiliente": an explosion at Combo V
            // hits -1, -2 and -4 for 102, 91 and 91, on the same scale as the walls of that fight
            // (28 to 86). Explosions and walls scale alike, and walls scale with the Rogue.
            var fuente = StatSourceOf(fight, caster);

            // A treasure hunt's Treasure and its chests take nothing from any blow; a blow on the
            // chest on legs takes one of the Treasure's lives, one on another hurts whoever struck
            // (Managers.TreasureFight).
            if (!fulmina && !fromTurnTrigger && Managers.TreasureFight.Guards(target)
                && Managers.TreasureFight.TreasureOf(fight, target) != null)
            {
                await ATodosAsync(fight, CombatActions.Damage(caster.Id, efecto.EffectId, target.Id, 0, elemento));
                await TreasureBlowAsync(stream, fight, caster, target);
                return;
            }

            // INVULNERABLE: a state the client's catalogue flags -- Influencia's 269 is
            // "Invulnerable" and nothing else -- takes the whole blow away, and the blow still
            // goes out: in the Influencia capture the Presión that follows lands as "jwe 97
            // f40{f2: the victim, f4: the element}", no amount, no erosion, and the target
            // keeps every point. Nothing of the blow happens: no erosion, no life steal, no
            // trigger of "when hit".
            int lejos = Jondo.Unity.World.Maps.MapGeometry.Distance(caster.CellId, target.CellId);

            // A Pacifista deals no damage at all: Klim's Carcassetagne leaves the players unable to hurt.
            if (!fulmina && Managers.SpellStates.KeepsFromDealingDamage(caster))
            {
                Program.LogDebug($"[Fight] {caster.Id} cannot deal damage: effect {efecto.EffectId} takes nothing from {target.Id}.");
                return;
            }

            // What came out of the die, rolled once for the whole cast -- turned to its
            // bottom or its top by a 781 on the caster or a 782 on the target, and scaled by the
            // MP he has left for the "% PM restantes" blows (EffectEngine).
            sacadoDelDado = Managers.EffectEngine.ConLosAzares(efecto, caster, target, fight.RoundNumber, sacadoDelDado);
            sacadoDelDado = Managers.EffectEngine.ConLosPMRestantes(efecto, sacadoDelDado, caster, fight.RoundNumber);
            int baseDamage = sacadoDelDado;

            // Except the ones that hit ACCORDING TO how much the target has eroded: there the die
            // is not the damage, it is the PERCENTAGE. Represalias carries effect 1092, "neutral
            // damage: 20% of the target's eroded HP", and against somebody untouched it does
            // nothing; against one who has had 300 of his cap eaten, it does 60.
            // Blows whose number is not the die grown by the caster: a share of a life, a fixed
            // amount, a share of the blow that set them off.
            bool deUnModo = Managers.EffectEngine.ModoDe(efecto.EffectId) != Managers.EffectEngine.ModoDeDano.Normal;
            // The eroded share is one of them too: Represalias' 20% of 300 eroded is 60, not 60
            // grown by the caster -- grown by a boss's 700 agility, Helada Mala's 35% of 980
            // eroded came out at 7,881.
            // Except so much per point spent: Patrurbacion's "10 earth damage per MP used" is a
            // blow of the caster's element like any other and grows with his strength.
            bool porPuntos = Managers.EffectEngine.ModoDe(efecto.EffectId) == Managers.EffectEngine.ModoDeDano.PorPuntos;
            bool deSuVida = (deUnModo && !porPuntos) || Managers.EffectEngine.PegaSegunLoErosionado(efecto.EffectId);
            if (deUnModo)
            {
                // Death hooks run before the killing blow is written to the summon's HP.
                // Its scripted debit reads the life lost at death, including that final blow.
                baseDamage = ignoreReappliedShield && ReferenceEquals(selectedTarget, target)
                    && Managers.EffectEngine.IsSummonDeathDebit(efecto, caster, target)
                    ? (int)((long)caster.MaxHP * sacadoDelDado / 100)
                    : Managers.EffectEngine.BaseDelModo(efecto, sacadoDelDado, caster, target, fight);
                Program.LogDebug($"[Fight] Effect {efecto.EffectId} ({Managers.EffectEngine.ModoDe(efecto.EffectId)}) " +
                                 $"hits {baseDamage} with the dice at {sacadoDelDado}.");
            }

            if (Managers.EffectEngine.PegaSegunLoErosionado(efecto.EffectId))
            {
                // 1092-1096 read the target's eroded life, 1118-1122 the caster's: "PdV erosionados
                // del lanzador", in their own description.
                var deQuien = efecto.EffectId >= 1118 && efecto.EffectId <= 1122 ? caster : target;
                baseDamage = deQuien.VidaErosionada * sacadoDelDado / 100;
                Program.LogDebug($"[Fight] Effect {efecto.EffectId} hits {sacadoDelDado}% of " +
                                 $"the {deQuien.VidaErosionada} eroded of {deQuien.Id}: {baseDamage}.");
            }

            // And whatever has been added to THAT spell by a buff: effect 293, "+#3 basic damage".
            // Flecha Helada puts it on itself, so the second time it is cast it hits harder than
            // the first.
            int deEmbrujo = capturedSpellBonus ?? caster.Buffs.DelHechizo(
                spell, Jondo.Unity.World.Fights.SpellAspect.DanoBase, fight.RoundNumber)
                + caster.AllSpellsModifier(spell, Jondo.Unity.World.Fights.SpellAspect.DanoBase);
            if (deEmbrujo != 0)
            {
                baseDamage += deEmbrujo;
                Program.LogDebug($"[Fight] Spell {spell} carries {deEmbrujo:+#;-#;0} base " +
                                 $"damage from buffs: base {baseDamage}.");
            }

            // The fixed damages go at the END, without multiplying by the characteristic or by
            // power: the general ones of characteristic 16 plus those of the element being hit
            // with (88 to 92), and if the hit is critical, the critical damage (86) as well.
            var yoy = DofousseProgress.Yoy(fight, fuente);
            int flat = ConBonos(fuente, DanoFijoCaracteristica, fuente.FlatDamage, fight.RoundNumber)
                     + (spell == 32385 ? yoy.Traps : 0)
                     + (critical ? ConBonos(fuente, DanoCriticoCaracteristica, fuente.CriticalDamage, fight.RoundNumber) : 0);

            // The area falloff -- the whole hit in the centre, and for each cell of distance the
            // percentage the spell says less -- and what the portals crossed add ("+#3% daños, +#1% de
            // daños por casilla que separe entre 2 portales", PortalNetwork.BonusPercent). The client's
            // preview makes one factor of the two and takes it, rounding down once, of the dice with
            // their characteristics and fixed damages, before anything of the target's: taken apart,
            // the falloff of the bare dice and the portals' at the end, a blow could come out over
            // the most the preview showed.
            bool porHechizo = spell != 0;
            int zonePercent = Managers.EffectEngine.DamagePercentInZone(efecto, lejosDelCentro);
            double reach = Jondo.Unity.World.Fights.DamageCalculator.Reach(zonePercent, fight.PortalBonusPercent);
            if (reach != 1.0)
                Program.LogDebug($"[Fight] {target.Id} is {lejosDelCentro} cell(s) from the centre: {zonePercent}% " +
                                 $"({efecto.PasoDeCaida}% per cell, cap {efecto.TopeDeCaida}), +{fight.PortalBonusPercent}% through portals.");

            // THE COMBO, one factor with the falloff: of the dice with their characteristics and fixed
            // damages, before anything of the target's (hal.bndb, stat 94), and rounded down once with
            // it -- the official blows of 401 and 361 are 34 × 11.8 whole and at 90 %; rounded apart the
            // second would be 360. A bomb set off with others takes the combos of all of them, a wall
            // half of those of the bombs holding it up (Managers.Combo): the wall is cast in the Rogue's
            // name, who carries none. All of it was read off the bomb that hit, or the highest of the
            // wall, and three bombs at XV dealt 2.6 times too little.
            double combo = networkCombo ?? (Managers.BombWalls.WallSpell.Values.Contains(spell)
                ? Managers.Combo.PercentOfWall(TodosLosCombatientes(fight), caster, target.CellId)
                : Managers.Combo.PercentOf(caster));
            if (deSuVida || fulmina) combo = 0;
            if (combo != 0)
            {
                reach *= 1.0 + combo * 0.01;
                Program.LogDebug($"[Combo] The blow of {caster.Id} on {target.Id} with spell {spell} takes +{combo}%.");
            }

            // THE CHARACTERISTICS WITH THEIR FIGHT BONUSES. This was the missing half of Tiros
            // Potentes: its +250 power was stored as a buff and announced to the panel, but the
            // damage formula kept reading the usual number, so the spell did not make hits harder.
            // A characteristic's total is the base, plus scrolls and equipment -- which already
            // came in the Fighter --, plus whatever the spells add while the fight lasts.
            int elementoDelPersonaje = ConBonos(fuente, CaracteristicaDelElemento(element),
                                                fuente.GetStatForElement(element), fight.RoundNumber)
                                       + Managers.EffectEngine.PercentOfOwnPoints(fuente, CaracteristicaDelElemento(element), fight.RoundNumber);
            int potencia = ConBonos(fuente, PotenciaCaracteristica, fuente.Power, fight.RoundNumber);

            // The client's own preview reads the rest of the blow in this order, rounding down at
            // every step (DamageCalculator; ham.bndh and ham.irz in 3.6.10.11): the % bonus of a
            // spell's blow (98) or a weapon's (103) with the characteristics, the weapon damage
            // percent (31), then the target's element reduction (54 to 58) and, on a critical, its
            // critical reduction (87) taken off before its percentage resistance. The reduction
            // was sent in the sheet and never taken off here, so the client's estimate came out
            // lower than the blow.
            int bonusPorCiento = porHechizo
                ? ConBonos(fuente, DanoPorCientoHechizos, fuente.Otra(DanoPorCientoHechizos), fight.RoundNumber)
                : ConBonos(fuente, PotenciaDeArmas, fuente.Otra(PotenciaDeArmas), fight.RoundNumber);
            int armasPorCiento = ConBonos(fuente, DanoPorCientoArmas, fuente.Otra(DanoPorCientoArmas), fight.RoundNumber);
            int reduccionFija = ReduccionFijaDeLaVictima(target, element, fight.RoundNumber)
                                + (critical ? ConBonos(target, ReduccionCritica, target.Otra(ReduccionCritica), fight.RoundNumber) : 0);

            int damage = Jondo.Unity.World.Fights.DamageCalculator.CalculateDamage(
                baseDamage: baseDamage,
                element: element,
                statValue: deSuVida ? 0 : elementoDelPersonaje,
                power: deSuVida ? 0 : potencia,
                flatElementDamage: deSuVida ? 0 : ConBonos(fuente, flatElementStat,
                                                           fuente.GetFlatDamageForElement(element), fight.RoundNumber),
                flatDamage: deSuVida ? 0 : flat,
                targetResPct: ResistenciaDeLaVictima(target, element, fight.RoundNumber),
                targetFlatRes: reduccionFija,
                percentBonus: deSuVida ? 0 : bonusPorCiento,
                weaponDamagePercent: deSuVida ? 0 : armasPorCiento,
                reach: reach);

            // THE MULTIPLIERS, one after the other and each rounded down, in ham.irz's order: the
            // striker's for a spell's or a weapon's blow (123/122), for one at melee or at range
            // (125/120), his final damage (107) and all his damage (150); then the target's taken
            // for a spell's or a weapon's blow (141/142) and at melee or range (124/121). The
            // striker's and the target's percentages were sent and never read here before, so
            // "100 % daños a los hechizos" on a cape changed nothing; then they went in two
            // products rounded to the nearest, where the client floors each one.
            bool atMelee = lejos <= 1;
            var dealt = Managers.DamagePercentages.Dealt(porHechizo, atMelee);
            var taken = Managers.DamagePercentages.Taken(porHechizo, atMelee);
            int Multiplica(int dano, int porciento, string que)
            {
                if (porciento == 100 || dano <= 0) return dano;
                int multiplicado = Math.Max(0, Jondo.Unity.World.Fights.DamageCalculator.TimesPercent(dano, porciento));
                Program.LogDebug($"[Fight] {que} at {porciento}%: {dano} becomes {multiplicado}.");
                return multiplicado;
            }
            if (!fulmina)
            {
                damage = Multiplica(damage, PercentageOf(fuente, dealt.Kind, fight.RoundNumber) + (porHechizo ? yoy.Spells : 0), $"{caster.Id} deals a {(porHechizo ? "spell" : "weapon")} blow");
                damage = Multiplica(damage, PercentageOf(fuente, dealt.Reach, fight.RoundNumber), $"{caster.Id} deals at {(atMelee ? "melee" : "range")}");
            }
            // The bestial form puts +20 on characteristic 107, whose base is 100.
            damage = Multiplica(damage, 100 + fuente.Buffs.De(DanoFinalInfligidoCaracteristica, fight.RoundNumber),
                                $"{caster.Id} hits with final damage");
            // And 150, AllDamageMultiplier in the client's StatId, the striker's on every blow.
            damage = Multiplica(damage, PercentageOf(fuente, Managers.EffectEngine.TodosLosDanos, fight.RoundNumber),
                                $"{caster.Id} deals all damage");
            if (!fulmina)
            {
                damage = Multiplica(damage, PercentageOf(target, taken.Kind, fight.RoundNumber), $"{target.Id} takes a {(porHechizo ? "spell" : "weapon")} blow");
                damage = Multiplica(damage, PercentageOf(target, taken.Reach, fight.RoundNumber), $"{target.Id} takes at {(atMelee ? "melee" : "range")}");
            }

            // What the caster deals, in percent, multiplying everything above: a dream's "%
            // damage". Its guide: every bonus adds up first, and the % of damage multiplies last.
            // The same "#1% de daños" (4041) cast in a fight is a row on characteristic 197
            // (Effects), which nothing else reads: the Carbosaurios' +50 % (32795 grade 6).
            int porcentajeDelGolpe = caster.DamageDealtPercent + caster.Buffs.De(AllDamagePercent, fight.RoundNumber);
            if (porcentajeDelGolpe != 100 && damage > 0)
            {
                int antesDelPorcentaje = damage;
                damage = Math.Max(0, (int)Math.Round(damage * Math.Max(0, porcentajeDelGolpe) / 100.0));
                Program.LogDebug($"[Fight] {caster.Id} deals {porcentajeDelGolpe}% damage: " +
                                 $"{antesDelPorcentaje} becomes {damage}.");
            }

            // THE KINDS OF THIS BLOW, for the rows that name one: "D" any, "DM"/"DCAC" from
            // next door, "DR" from further away, "DTB"/"DTE" a turn's poison.
            bool deCerca = Jondo.Unity.World.Maps.MapGeometry.Distance(caster.CellId, target.CellId) <= 1;
            var clases = new List<string> { "D", deCerca ? Managers.EffectEngine.CuandoMePeganDeCerca
                                                         : Managers.EffectEngine.CuandoMePeganDeLejos };
            if (deCerca) clases.Add("DCAC");
            if (fromTurnTrigger) { clases.Add("DTB"); clases.Add("DTE"); }

            // The MULTIPLIERS of whoever receives it: "damage taken x110%" is effect 1163, the one
            // Represalias sets. They go at the end, on the damage already worked out. Salto's is a
            // row under "D", read by any blow of the round.
            // Rounded down, as the client's preview does it (ham.bndv, then ra.fay).
            int multiplica = target.Buffs.Multiplicador(DanoSufridoPorCiento, fight.RoundNumber, clases);
            if (multiplica != 100)
            {
                int antes = damage;
                damage = Math.Max(0, Jondo.Unity.World.Fights.DamageCalculator.TimesPercent(damage, multiplica));
                Program.LogDebug($"[Fight] {target.Id} takes damage at {multiplica}%: " +
                                 $"{antes} becomes {damage}.");
            }

            // "-N de daños recibidos" (105, 265): a flat cut at the end of the sum, from the
            // rows the target holds for blows of this KIND -- Remisión's on a bomb is ranged
            // blows only. A kill is not a blow.
            if (!fulmina && damage > 0)
            {
                int reduccion = target.Buffs.ReduccionDeDanoRecibido(fight.RoundNumber, clases);
                if (reduccion > 0)
                {
                    int antes = damage;
                    damage = Math.Max(0, damage - reduccion);
                    Program.LogDebug($"[Fight] {target.Id} takes {reduccion} less damage " +
                                     $"({(deCerca ? "close up" : "from afar")}): {antes} is left at {damage}.");
                }
            }

            // INVULNERABLE, now that the blow is worked out (see the state's note above): the
            // damage it would have done is what its "initial damage" triggers read.
            // The authored life debit between a state removal and its reapplication must
            // retain the state at its own row, not the state after the entire nested spell.
            // Never bypass another fighter's immunity, including a redirected blow.
            if (!fulmina && !(ignoreReappliedShield && ReferenceEquals(selectedTarget, target))
                && Managers.SpellStates.ShieldsFromBlow(target, lejos))
            {
                await ChallengeWatcher.CountMaxiluboHitAsync(fight, caster, target);
                await ATodosAsync(fight, CombatActions.Damage(caster.Id, efecto.EffectId, target.Id, 0, elemento));
                Program.LogDebug($"[Fight] {target.Id} is invulnerable: effect {efecto.EffectId} " +
                                 $"of spell {spell} takes nothing from it.");

                // But it is still a blow, and what waits on being hit goes off: Conde Kontatrás
                // is invulnerable for the whole fight, and being HIT is what throws him on an even
                // turn and lifts it -- the guide's "every hit on him". Not the "hit by an enemy"
                // of the attitudes (DBE), which the Influencia capture shows untouched.
                {
                    var antes = fight.TriggeringAttacker;
                    fight.TriggeringAttacker = caster;
                    string alcance = lejos <= 1 ? Managers.EffectEngine.CuandoMePeganDeCerca
                                                : Managers.EffectEngine.CuandoMePeganDeLejos;
                    await DispararAsync(stream, fight, target, alcance);
                    // A spell armed to wait on an enemy's blow does go off, attitudes aside:
                    // Torkelonia's 14078 lets the hitter who carries the glyph's state lift
                    // her invulnerability, and absorbing the blow never fired it.
                    if (caster.TeamId != target.TeamId && target.IsAlive)
                        await EngancheAsync(stream, fight, target, Managers.EffectEngine.CuandoMePegan);
                    fight.TriggeringAttacker = antes;
                }
                // Its triggers go off with nothing taken: a share "of the damage suffered" is a
                // share of nothing. Capitan Meno heals by all a player suffers (6795's 2020), and
                // handed the die's roll here he healed off every blow on a player in state 56.
                // But "% de los daños INICIALES sufridos" (1123-1128) is the blow before the
                // shield: the Krobes' Disyunción (4935) throws twice what an invulnerable Krobe
                // was dealt at the Malamibe, the one way to hurt it.
                await DispararLosDelGolpeAsync(stream, fight, caster, target, elemento, lejos <= 1, 0,
                                               deHechizo: spell != 0, inicial: damage);
                return;
            }

            // «Comparte los daños» (1061): the blow cut in equal shares among the fighters one
            // cast linked, each his own, what does not divide staying on the one hit. INFERRED,
            // see EffectEngine.ComparteLosDanos.
            if (!fulmina && damage > 0)
            {
                var enlazados = Enlazados(fight, target, clases);
                if (enlazados.Count > 0)
                {
                    int parte = damage / (enlazados.Count + 1);
                    Program.LogDebug($"[Combat] {target.Id} shares {damage} with {string.Join(", ", enlazados.Select(e => e.Id))}: {parte} each.");
                    foreach (var otro in enlazados)
                        await UnaParteDelGolpeAsync(stream, fight, caster, efecto.EffectId, elemento, otro, parte);
                    damage -= parte * enlazados.Count;
                }
            }

            // KILL: the catalogue's effect 141, «Mata al objetivo» (kills the target). It is not a
            // very big hit, it is something else, and that is why it goes in HERE and not above:
            // neither the die, nor resistances, nor percentages can leave anybody at exactly zero.
            // The life he has is taken away and it goes on by the same road as any hit -- the
            // announcement, the death, the loot, the end of the fight --, which is the only thing
            // to share.
            if (fulmina) damage = target.CurrentHP;

            // THE SHIELD eats the hit before the life, and does not stop it all: what is left over
            // goes on its way. It goes before the clip to the remaining life, because a hit of two
            // hundred against a shield of one hundred and fifty is fifty of life, not two hundred.
            int escudoPerdido = 0;
            if (!fulmina && target.PuntosDeEscudo > 0)
            {
                int antesDelEscudo = damage;
                var absorcion = await AbsorberElGolpeAsync(fight, target, damage);
                damage = absorcion.Remaining;
                escudoPerdido = absorcion.ShieldLoss;
                Program.LogDebug($"[Fight] {target.Id}'s shield eats " +
                                 $"{antesDelEscudo - damage} of {antesDelEscudo}; " +
                                 $"{target.PuntosDeEscudo} shield left.");
            }

            // What is ANNOUNCED can never go beyond the life he has left. If a piwi with seventy
            // takes two hundred, the hit the player sees is seventy: above that there is no life to
            // take, and the number left over only confuses.
            int aplicado = Math.Min(damage, target.CurrentHP);

            // A threshold (2872) holds the life where it stands: the blow that reaches it goes no
            // further, and the threshold goes -- setting off "TR" and the spell that put it.
            Jondo.Unity.World.Fights.Buff umbralCruzado = !fulmina ? UmbralQueFrena(fight, target, ref aplicado) : null;

            // The blow that finishes him: what fires on his death goes first, with him still
            // standing. If that finished him on its own -- a Polvo bomb blowing itself up --
            // the death has been announced in there and this blow has nothing left to take.
            if (aplicado >= target.CurrentHP && !target.Muriendo)
            {
                // What kind of blow kills him, for his death's own triggers: XD, XDS, XDR...
                fight.GolpeMortal = KindsOfTheBlow(fight, caster, target, elemento, spell != 0, fromTurnTrigger);
                try { if (!await AlMorirAsync(stream, fight, target, caster)) return; }
                finally { fight.GolpeMortal = null; }
                aplicado = Math.Min(damage, target.CurrentHP);
            }

            target.TakeDamage(aplicado);
            AnotarElGolpe(fight, caster, target, aplicado, fromTurnTrigger, spell: spell, weaponTemplate: weaponTemplate);
            if (caster.IncarnatedMonster == 8350 || caster.EsInvocado)
                await DofousseProgress.Hit(fight, caster, target, spell, aplicado);

            // This is where Untouchable breaks -- if the one losing life is an ally -- and Elemental.
            if (spell == 12219 && (aplicado > 0 || escudoPerdido > 0))
                await ChallengeWatcher.JulithChargeAsync(fight, caster, target);
            await ChallengeWatcher.DamagedAsync(fight, target, aplicado, caster, elemento,
                shieldLoss: escudoPerdido);
            if (aplicado > 0 || escudoPerdido > 0)
                await ChallengeWatcher.MidSpecialGuerrilleroDamageAsync(fight, target, caster, spell);
            if ((aplicado > 0 || escudoPerdido > 0) && spell == Network.FightProtocol.HechizoCuerpoACuerpo
                && !fromTurnTrigger && fight.CurrentDamageSource == Jondo.Unity.World.Fights.DamageSource.Direct)
                await ChallengeWatcher.WeaponEffectAsync(fight, caster);

            // And EROSION: besides the life of now, each hit takes a pinch off the cap.
            //
            // How much is given by the receiver's characteristic 75, called "Erosión" in the
            // client's catalogue and travelling in the fight sheet; in the Cra capture it is 10.
            // With a thousand life and a hit of a hundred, the creature is left at 900/990.
            //
            // Erosion works on the CALCULATED damage, not on the clipped one: hitting two hundred
            // on somebody with seventy life erodes by two hundred.
            int porcientoDeErosion = target.Otra(Fighter.CaracteristicaDeErosion)
                                   + target.Buffs.De(Fighter.CaracteristicaDeErosion, fight.RoundNumber);
            int erosionado = target.Erosionar(damage, porcientoDeErosion);
            if (erosionado > 0)
            {
                Program.LogDebug($"[Fight] {target.Id} has {erosionado} of maximum life eroded " +
                                 $"({porcientoDeErosion}% of {damage}); left at " +
                                 $"{target.CurrentHP}/{target.MaxHP}, {target.VidaErosionada} eroded.");
            }

            // He has been hit, and the attitudes look at that: it is half of the Ochre Dofus rule.
            if (IsABlow(aplicado, damage, caster.TeamId != target.TeamId)) target.LeHanPegado = true;

            // f14 is THE EFFECT NUMBER, not an element code: 91 is water steal, 96 water damage, 99
            // fire damage... It was nailed at 91, so every hit was announced as water steal
            // whatever its element.
            //
            // A KILL IS NOT A HIT ON THE WIRE. The 141 takes the life here, but the real server
            // announces nothing for it beyond the death itself: of the 431 deaths in the class
            // and combat captures, not one is preceded by a "jwe 141", and the Tymobot's own
            // turn-end death is "jwe 300 jya jwe 300 jwe 103", no damage frame anywhere.
            if (!fulmina)
            {
                await ATodosAsync(fight, CombatActions.Damage(caster.Id, efecto.EffectId, target.Id, aplicado, elemento, erosionado, escudoPerdido));
            }

            // Dealt by somebody invisible, direct damage shows him: a poison comes on a turn
            // trigger, a trap's or a glyph's blow is the glyph source, and a push's goes elsewhere.
            if (aplicado > 0 && !fromTurnTrigger && fight.CurrentDamageSource != Jondo.Unity.World.Fights.DamageSource.Glyph
                && caster != null && caster.IsAlive && Managers.MonsterTactics.IsInvisible(caster))
                await DisipaLaInvisibilidadAsync(stream, fight, caster);

            // LIFE STEAL. Effects 91 to 95 are not plain damage: they are «water steal», «earth
            // steal», «air steal», «fire steal» and «neutral steal», and 82 is the fixed neutral
            // steal. All six hit like normal damage and ALSO heal the caster for half of what they
            // took.
            //
            // Here they were treated as damage and nothing else, so the Cra hit with Flecha Voraz
            // and did not heal. And it explains the weapon thing too: the character's sword
            // carries «[91, 0, 27, 33]», which is not water damage but water STEAL, and its main
            // hit was left half done.
            //
            // Half, rounding down, and never above the cap: whoever is at full life gains nothing.
            // It heals on what was APPLIED, not on what was calculated: if the target had twenty
            // left and the hit was three hundred, ten are stolen.
            if (aplicado > 0 && Managers.EffectEngine.EsRoboDeVida(efecto.EffectId))
            {
                // An incurable caster steals and gains nothing.
                int curado = Managers.SpellStates.IsIncurable(caster)
                    ? 0
                    : Math.Min(aplicado / 2, Math.Max(0, caster.MaxHP - caster.CurrentHP));
                if (curado > 0)
                {
                    caster.CurrentHP += curado;
                    await ATodosAsync(fight, CombatActions.Heal(caster.Id, curado, caster.Id));
                    AnotarLaCura(fight, caster, caster, curado);
                    Program.LogDebug($"[Fight] Life steal from effect {efecto.EffectId}: " +
                                     $"{caster.Id} heals {curado} of the {aplicado} taken; " +
                                     $"left at {caster.CurrentHP}/{caster.MaxHP}.");
                    await DispararAsync(stream, fight, caster, Managers.EffectEngine.LifePointsChanged);
                }
            }

            // HurtAsync will send the life sheet only once, after all the spell's lines.
            // Here only this individual component is applied and announced.

            // What the blow sets off, with the one who dealt it at hand for the "O" of the
            // masks: when hit by an enemy (DBE), and when hurt from next door (DM) or from
            // further away (DR), by anybody -- Remisión on a bomb throws its own Tymador back
            // when he hits it in melee. Melee is the attacker one cell away, "cuerpo a cuerpo"
            // in the sheets; the rest is ranged. A kill is not a blow.
            //
            // These hooks read the blow too: the Güinórdido's Rotatinvernal (3598, under DR) sends
            // back «100% de ses dégâts à toutes les entités alignées» through a 1123, which takes
            // its number from the fight's blow. Only DispararLosDelGolpeAsync set it, after them,
            // so the hit it returned was always 0.
            var danoDelDisparoAntes = fight.DanoDelDisparo;
            var inicialDelDisparoAntes = fight.DanoInicialDelDisparo;
            var elementoDelDisparoAntes = fight.ElementoDelDisparo;
            var vidaQuitadaAntes = fight.VidaQuitadaPorElDisparo;
            fight.DanoDelDisparo = damage;
            fight.DanoInicialDelDisparo = null;
            fight.VidaQuitadaPorElDisparo = aplicado;
            fight.ElementoDelDisparo = elemento;
            fight.TriggeringAttacker = caster;
            if (target.LeHanPegado)
            {
                await ActitudesAsync(stream, fight, target, Managers.EffectEngine.CuandoMePegan);
                await EngancheAsync(stream, fight, target, Managers.EffectEngine.CuandoMePegan);
            }
            // A blow the resistances swallow whole still lands, as for DBE above: the Giant
            // Kralamoure's Kraken waits on a blow of each element he takes behind his 900%.
            bool golpeTragado = aplicado <= 0 && IsABlow(aplicado, damage, caster.TeamId != target.TeamId);
            if ((aplicado > 0 || golpeTragado) && !fulmina && target.IsAlive)
            {
                string alcance = deCerca
                    ? Managers.EffectEngine.CuandoMePeganDeCerca
                    : Managers.EffectEngine.CuandoMePeganDeLejos;
                await ActitudesAsync(stream, fight, target, alcance);
                await EngancheAsync(stream, fight, target, alcance);
                await DispararLosDelGolpeAsync(stream, fight, caster, target, elemento, deCerca, damage,
                                               deHechizo: spell != 0);
                // A turn's poison (DTB at the start, DTE at the end) and the maximum life the blow
                // eroded (VE): what the items that read their bearer's life again wait on -- the
                // Silver Dofus's and the Burlador de la Muerte's "V|VA|VM|VE|TB|TE|D|H|PD|DTB|DTE|DV".
                if (aplicado > 0 && turnTrigger is Managers.EffectEngine.AlEmpezarElTurno or Managers.EffectEngine.AlAcabarElTurno && target.IsAlive)
                    await DispararAsync(stream, fight, target, "D" + turnTrigger);
                if (erosionado > 0 && target.IsAlive) await DispararAsync(stream, fight, target, "VE");
            }
            // A killing blow is still damage dealt. The fallen one sets nothing off (DispararAsync
            // skips the dead), but the one who dealt it counts it, by element too (CDE CDF CDW CDA):
            // Hell Mina's Rage climbs when a player deals the element she named for the turn, and
            // the last hit on one of her minions is such a blow.
            else if (aplicado > 0 && !fulmina)
                await DispararLosDelGolpeAsync(stream, fight, caster, target, elemento, deCerca, damage,
                                               deHechizo: spell != 0);
            await CrossTheThresholdAsync(stream, fight, target, umbralCruzado, aplicado);
            fight.TriggeringAttacker = null;
            fight.DanoDelDisparo = danoDelDisparoAntes;
            fight.DanoInicialDelDisparo = inicialDelDisparoAntes;
            fight.VidaQuitadaPorElDisparo = vidaQuitadaAntes;
            fight.ElementoDelDisparo = elementoDelDisparoAntes;

            Program.LogDebug($"[Fight] {aplicado} damage to {target.Id} (computed {damage}); " +
                             $"{target.CurrentHP} left.");

            // The death, LAST. And without sending a sheet with life at zero first: the real server
            // does not send it, the client subtracts the life from the hit above, and sending it
            // made the creature fall dead before the animation was seen.
            if (!target.IsAlive)
            {
                // What goes off on his death has already gone off, above, with him standing.
                await FallsAsync(stream, fight, caster.Id, target);
                Program.LogDebug($"[Fight] {target.Id} runs out of life.");

                // Level order, finishing with a weapon and falling next to an obstacle: all three are
                // judged here. The weapon is spell zero, which is how melee travels.
                // A hit of one's own cast, not a glyph's, a trap's nor a poison's, is direct (Clean hands).
                await ChallengeWatcher.DiedAsync(fight, target,
                                                 spell == Network.FightProtocol.HechizoCuerpoACuerpo, caster,
                                                 direct: !fromTurnTrigger && fight.CurrentDamageSource == Jondo.Unity.World.Fights.DamageSource.Direct);
                await ChallengeWatcher.AllyDiedAsync(fight, target, caster);

                // A 141 on its own caster (21990) puts its boosts on the others at the same cast:
                // they are what the death is FOR (Dofus pour les noobs: the sectarian "meurt ...
                // en boostant le Haut-Sectateur"), and they stay because their rows are written
                // to outlive their caster (dispellable 3, Buffs.OutlivesItsCaster).
                await CaenSusInvocadosAsync(stream, fight, target);
                await ReenviarLaListaAsync(stream, fight);

                // And if the one who fell was a bomb, the wall it held up falls with it. Without
                // this the red cells stayed drawn until the next turn, which is what was seen after
                // a Detonador: dead bombs and the wall whole.
                await ReconciliarLosMurosAsync(stream, fight);

                await AlMatarAsync(stream, fight, caster, target);
            }
        }

        /// <summary>
        /// The one whose blow took the last life has killed (K): what waits on him killing goes
        /// off, with the dead one as the one who set it off. And a portal the dead one stood on
        /// comes back on.
        /// </summary>
        private static async Task AlMatarAsync(NetworkStream stream, FightInstance fight, Fighter killer, Fighter dead)
        {
            await RefreshPortalsAsync(fight);
            if (killer == null || !killer.IsAlive || killer == dead) return;
            var antes = fight.TriggeringAttacker;
            fight.TriggeringAttacker = dead;
            await DispararAsync(stream, fight, killer, Managers.EffectEngine.AlMatar);
            // And by whom he killed: K, then H (a character), M (a monster) or I (a summon), then
            // E (a foe) or A (an ally) -- La Sombra de Sram's "KHA|KHE|KMA|KME", Frio de
            // Novimiembro's "KHE|KME": when an enemy fighter is eliminated.
            string side = dead.TeamId != killer.TeamId ? "E" : "A";
            string kind = dead.EsInvocado ? "I" : dead.IsMonster ? "M" : "H";
            if (killer.IsAlive) await DispararAsync(stream, fight, killer, "K" + kind + side);
            if (killer.IsAlive) await DispararAsync(stream, fight, killer, "K" + side);
            fight.TriggeringAttacker = antes;
        }

        /// <summary>
        /// Every kind a blow is of, as the triggers name them: D; DM or DR and DCAC by the
        /// distance; its element (DE, DF, DW, DA, DN); DS a spell's; DT a trap's, DG a glyph's;
        /// DTB and DTE a turn's poison; DBA from his own side, DBE from the other.
        /// </summary>
        private static List<string> KindsOfTheBlow(FightInstance fight, Fighter caster, Fighter target, int elemento, bool deHechizo, bool fromTurnTrigger)
        {
            var clases = ClasesDelGolpe(caster, target, fromTurnTrigger);
            clases.Add(Managers.EffectEngine.DanoDeElemento(elemento));
            if (deHechizo) clases.Add(Managers.EffectEngine.AlRecibirDanoDeHechizo);
            if (fight.CurrentGlyphType == Managers.EffectEngine.ColocaUnaTrampa) clases.Add(Managers.EffectEngine.AlSufrirDanoDeTrampa);
            else if (fight.CurrentGlyphType != 0) clases.Add("DG");
            clases.Add(caster.TeamId == target.TeamId ? Managers.EffectEngine.DanoDeAliado : Managers.EffectEngine.CuandoMePegan);
            return clases.Distinct().ToList();
        }

        /// <summary>The kinds of a blow, as the rows under a damage trigger name them.</summary>
        private static List<string> ClasesDelGolpe(Fighter caster, Fighter target, bool fromTurnTrigger)
        {
            bool deCerca = Jondo.Unity.World.Maps.MapGeometry.Distance(caster.CellId, target.CellId) <= 1;
            var clases = new List<string> { "D", deCerca ? Managers.EffectEngine.CuandoMePeganDeCerca
                                                         : Managers.EffectEngine.CuandoMePeganDeLejos };
            if (deCerca) clases.Add("DCAC");
            if (fromTurnTrigger) { clases.Add("DTB"); clases.Add("DTE"); }
            return clases;
        }

        /// <summary>
        /// Who intercepts a blow on <paramref name="target"/>: the caster of a live 765 row of
        /// his under a kind this blow is of, alive, and not the one hit. Under a class spell's row
        /// not the one hitting either (the Sacrier's Sacrifice); under a monster's, the one who
        /// put it takes his own blows too: Kanniboul village's 212 sneezes 6095 on its foe, who
        /// casts 6169 and so takes every blow dealt to it -- his own melee hits killed it, and he
        /// took nothing.
        /// </summary>
        internal static Fighter Interceptor(FightInstance fight, Fighter caster, Fighter target, bool fromTurnTrigger)
        {
            if (fight == null || caster == null || target == null) return null;
            var clases = ClasesDelGolpe(caster, target, fromTurnTrigger);
            foreach (var row in target.Buffs.LeidasPorElGolpe(Managers.EffectEngine.InterceptaLosDanos, fight.RoundNumber, clases))
            {
                var quien = fight.Buscar(row.Quien);
                if (quien == null || !quien.IsAlive || quien == target) continue;
                if (quien == caster && Managers.PlayerSpells.Contains(row.HechizoOrigen)) continue;
                return quien;
            }
            return null;
        }

        /// <summary>
        /// The fighters a blow on <paramref name="target"/> is shared with: every other living
        /// bearer of a 1061 row laid by the same caster with the same spell as the one of his
        /// that this blow reads.
        /// </summary>
        internal static List<Fighter> Enlazados(FightInstance fight, Fighter target, IReadOnlyCollection<string> clases)
        {
            var fuera = new List<Fighter>();
            if (fight == null || target == null) return fuera;
            foreach (var row in target.Buffs.LeidasPorElGolpe(Managers.EffectEngine.ComparteLosDanos, fight.RoundNumber, clases))
            {
                foreach (var otro in fight.Todos)
                {
                    if (otro == null || otro == target || !otro.IsAlive || fuera.Contains(otro)) continue;
                    if (otro.Buffs.Puestos.Any(b => b.EffectId == Managers.EffectEngine.ComparteLosDanos
                                                    && b.Quien == row.Quien && b.HechizoOrigen == row.HechizoOrigen
                                                    && !b.Pendiente && b.Vivo(fight.RoundNumber)))
                        fuera.Add(otro);
                }
                if (fuera.Count > 0) break;
            }
            return fuera;
        }

        /// <summary>
        /// A share of a blow already worked out, on a fighter it was shared with: his shield, his
        /// life, his erosion, the blow on the wire as the blow it is part of, and his death. It
        /// sets off nothing of its own -- INFERRED, as the whole share is.
        /// </summary>
        private static async Task UnaParteDelGolpeAsync(NetworkStream stream, FightInstance fight, Fighter caster,
                                                        int efecto, int elemento, Fighter quien, int dano,
                                                        bool throughInvulnerability = false)
        {
            if (quien == null || !quien.IsAlive || dano <= 0) return;
            // Still a blow of the caster's: an invulnerable one takes nothing of it, as of the
            // blow itself -- an invulnerable summon took half of a Steamer's spell through a link.
            // Not the treasure's life a right chest takes (TreasureBlowAsync).
            if (!throughInvulnerability
                && Managers.SpellStates.ShieldsFromBlow(quien, Jondo.Unity.World.Maps.MapGeometry.Distance(caster.CellId, quien.CellId)))
            {
                await ATodosAsync(fight, CombatActions.Damage(caster.Id, efecto, quien.Id, 0, elemento));
                Program.LogDebug($"[Fight] {quien.Id} is invulnerable: its share of the blow takes nothing from it.");
                return;
            }
            var absorcion = await AbsorberElGolpeAsync(fight, quien, dano);
            dano = absorcion.Remaining;

            int aplicado = Math.Min(dano, quien.CurrentHP);
            if (aplicado >= quien.CurrentHP && !quien.Muriendo)
            {
                if (!await AlMorirAsync(stream, fight, quien, caster)) return;
                aplicado = Math.Min(dano, quien.CurrentHP);
            }
            quien.TakeDamage(aplicado);
            AnotarElGolpe(fight, caster, quien, aplicado, false);
            int porciento = quien.Otra(Fighter.CaracteristicaDeErosion)
                          + quien.Buffs.De(Fighter.CaracteristicaDeErosion, fight.RoundNumber);
            int erosionado = quien.Erosionar(dano, porciento);
            await ChallengeWatcher.DamagedAsync(fight, quien, aplicado, caster, elemento,
                                                shieldLoss: absorcion.ShieldLoss);
            await ATodosAsync(fight, CombatActions.Damage(caster.Id, efecto, quien.Id, aplicado, elemento, erosionado, absorcion.ShieldLoss));
            await RefrescarLaVidaAsync(stream, fight, quien, caster);
            if (quien.IsAlive) return;

            await FallsAsync(stream, fight, caster.Id, quien);
            await ChallengeWatcher.DiedAsync(fight, quien, false, caster);
            await ChallengeWatcher.AllyDiedAsync(fight, quien, caster);
            await CaenSusInvocadosAsync(stream, fight, quien);
            await ReenviarLaListaAsync(stream, fight);
            await AlMatarAsync(stream, fight, caster, quien);
        }

        /// <summary>
        /// The damage of having crashed when pushed, and what whoever served as the wall takes.
        ///
        /// The engine has already done the calculation -- see EffectEngine's push branch -- and here it
        /// is only charged: clipped by the remaining life, eroded, announced, and whether somebody died
        /// is checked. It is the same door a normal hit goes through, on purpose: killing by collision
        /// has to be announced the same as killing with an arrow.
        ///
        /// BOTH go in the same sequence and in this order -- first the pushed one with the whole hit,
        /// then the wall with half --, which is how the 9 measured pairs come out.
        /// </summary>
        private static async Task DanoDeColisionAsync(NetworkStream stream, FightInstance fight,
                                                      Fighter quienEmpuja, Managers.Outcome c)
        {
            if (c.CollisionDamage <= 0) return;

            // Pushed and stopped where he stood -- a wall or a fighter right behind him -- the crash
            // is a blow from next door; pushed a cell or more and then stopped, it lands away from
            // whoever pushed him: a blow from afar. Bastión's ranged invulnerability spares the
            // second, Barricada's melee one the first.
            bool desdeLejos = c.CasillaDesde >= 0 && c.CasillaHasta >= 0 && c.CasillaDesde != c.CasillaHasta;
            await UnEstampadoAsync(stream, fight, quienEmpuja, c.Sobre, c.CollisionDamage, desdeLejos: desdeLejos,
                                   crashedInto: c.Blocker);

            if (c.Blocker != null && c.CollisionDamageToBlocker > 0)
            {
                await UnEstampadoAsync(stream, fight, quienEmpuja, c.Blocker,
                                       c.CollisionDamageToBlocker, indirecto: true, desdeLejos: desdeLejos);
            }

            // And those lined up behind him, one after the other down the row.
            foreach (var (detras, dano) in c.FurtherBlockers)
            {
                await UnEstampadoAsync(stream, fight, quienEmpuja, detras, dano, indirecto: true,
                                       desdeLejos: desdeLejos);
            }
        }

        /// <summary>A single collision hit, against a single target.</summary>
        /// <param name="crashedInto">For the one pushed: the fighter he crashed into, if it was one.</param>
        internal static async Task UnEstampadoAsync(NetworkStream stream, FightInstance fight,
                                                   Fighter quienEmpuja, Fighter quien, int dano,
                                                   bool indirecto = false, bool desdeLejos = false,
                                                   Fighter crashedInto = null)
        {
            if (quien == null || !quien.IsAlive || dano <= 0) return;

            // The collision is a trigger whatever it costs: PD on the one pushed, and PMD too when he
            // crashed into a fighter; PPD on the one he was pushed into. Klim and Obsidiantre are
            // made vulnerable exactly so -- somebody pushed into them -- while they are invulnerable,
            // so it goes off first: Klim's Galuchat waits on PPD on himself, Obsidiantre's Obligación
            // on PMD on the ones pushed (see EffectEngine.CrashedIntoAFighter).
            {
                var antes = fight.TriggeringAttacker;
                fight.TriggeringAttacker = quienEmpuja;
                if (indirecto)
                {
                    await DispararAsync(stream, fight, quien, Managers.EffectEngine.AlChocarleUnEmpujado);
                }
                else
                {
                    await DispararAsync(stream, fight, quien, Managers.EffectEngine.AlChocarEmpujado);
                    if (crashedInto != null && crashedInto != quien && quien.IsAlive)
                        await DispararAsync(stream, fight, quien, Managers.EffectEngine.CrashedIntoAFighter);
                    // And on the one who pushed him: he dealt push damage (CPD).
                    if (quienEmpuja != null && quienEmpuja != quien && quienEmpuja.IsAlive)
                    {
                        fight.TriggeringAttacker = quien;
                        await DispararAsync(stream, fight, quienEmpuja, Managers.EffectEngine.CausaDanoDeEmpuje);
                    }
                }
                fight.TriggeringAttacker = antes;
                if (!quien.IsAlive) return;
            }

            // And an invulnerable one loses nothing to it, the same as to a spell's blow: from next
            // door when the pushed one never moved, from afar when he travelled before the crash.
            if (Managers.SpellStates.ShieldsFromBlow(quien, desdeLejos ? 2 : 1))
            {
                Program.LogDebug($"[Fight] {quien.Id} is invulnerable: the crash takes nothing from it.");
                return;
            }

            var absorcion = await AbsorberElGolpeAsync(fight, quien, dano);
            dano = absorcion.Remaining;

            // What is announced can never go beyond the life he has left, the same as in a normal
            // hit: above that there is no life to take.
            int aplicado = Math.Min(dano, quien.CurrentHP);
            if (aplicado >= quien.CurrentHP && !quien.Muriendo)
            {
                fight.GolpeMortal = new[] { Managers.EffectEngine.AlChocarEmpujado };
                try { if (!await AlMorirAsync(stream, fight, quien, quienEmpuja)) return; }
                finally { fight.GolpeMortal = null; }
                aplicado = Math.Min(dano, quien.CurrentHP);
            }
            quien.TakeDamage(aplicado);
            AnotarElGolpe(fight, quienEmpuja, quien, aplicado, push: true);

            // Erosion is worked out on the WHOLE damage, not on the clipped one. Measured: in the
            // koliseo there is a hit of 663 announced as 417 -- clipped by the life -- and with
            // erosion at 66, which is a tenth of 663 and not of 417.
            int porciento = quien.Otra(Fighter.CaracteristicaDeErosion) +
                            quien.Buffs.De(Fighter.CaracteristicaDeErosion, fight.RoundNumber);
            int erosionado = quien.Erosionar(dano, porciento);

            await ChallengeWatcher.DamagedAsync(fight, quien, aplicado, quienEmpuja, -1,
                                                shieldLoss: absorcion.ShieldLoss);

            await ATodosAsync(fight, CombatActions.PushDamage(quienEmpuja.Id, quien.Id, aplicado, erosionado, absorcion.ShieldLoss));

            if (aplicado > 0 && quienEmpuja.TeamId != quien.TeamId) quien.LeHanPegado = true;

            await RefrescarLaVidaAsync(stream, fight, quien, quienEmpuja);

            Program.LogDebug($"[Fight] {quien.Id} crashes on being pushed: {aplicado} damage " +
                             $"(computed {dano}, erosion {erosionado}); {quien.CurrentHP} left.");

            if (quien.LeHanPegado)
            {
                await ActitudesAsync(stream, fight, quien, Managers.EffectEngine.CuandoMePegan);
                await EngancheAsync(stream, fight, quien, Managers.EffectEngine.CuandoMePegan);
            }

            if (quien.IsAlive) return;

            // What goes off on his death has already gone off, above, with him standing.
            await FallsAsync(stream, fight, quienEmpuja.Id, quien);
            Program.LogDebug($"[Fight] {quien.Id} runs out of life from the push crash.");

            await ChallengeWatcher.DiedAsync(fight, quien, false, quienEmpuja);
            await ChallengeWatcher.AllyDiedAsync(fight, quien, quienEmpuja);
            await CaenSusInvocadosAsync(stream, fight, quien);
            await ReenviarLaListaAsync(stream, fight);
            await AlMatarAsync(stream, fight, quienEmpuja, quien);
        }

        /// <summary>
        /// Whoever dies loses ALL his summons, on the spot.
        ///
        /// It is not that they stop counting for the end of the fight: they disappear. A beacon does not
        /// outlive its Cra nor gets to play the turn it had pending.
        /// </summary>
        internal static async Task CaenSusInvocadosAsync(NetworkStream stream, FightInstance fight,
                                                        Fighter muerto)
        {
            if (muerto != null && !fight.Muertos.Contains(muerto)) fight.Muertos.Add(muerto);
            // The scene outlives whoever stood for it, and so do the counters it keeps.
            Managers.EffectEngine.PassTheScene(fight, muerto);

            // A monster's doing goes with it: its rows on everybody, the states only they held and
            // the rows it armed. A Pépite's mark on Crunchidor, an Éclat's invulnerability on its
            // escort, a Malamibe's lock on the next one stayed after they died.
            // And a summon's, whoever's it is. A Tymador's bomb puts "+1 AP to Explobomba" on its
            // owner as it comes out (Encendimiento, duration -1), and the real server takes it off
            // when the bomb dies: "explobomba-...-explotandolas", frames 3799-3819, each bomb's
            // death (jwe 103) and then a jya of its row on the Tymador, 15, 18 and 12. Kept, every
            // bomb of the fight went on raising the cost, and by the third turn a second bomb could
            // not be paid for.
            if (muerto != null && (EsDelBandoDeLosMonstruos(fight, muerto) || muerto.EsInvocado))
            {
                // All but what is written to outlive him (dispellable 3 or 4): the Super-güino a
                // dying ally of Morsagüino Real casts on him is his for the rest of the fight.
                // Nor what his death itself put: the zombie's Zombidule gives its +100 «pour 2
                // tours (débuffable et cumulable 3 fois)» as it falls, a dispellable 1 that went
                // the moment it was given.
                int? porSuMuerte = muerto.LastBuffBeforeHisDeath;
                // A dead summon's waiting rows go with it whatever their dispellable says: what
                // it armed never goes off (the Tofu Noroshi's «Chispa», a kill of every enemy
                // around it two turns on, is stopped by putting the fire out first).
                bool armadoPorInvocado = muerto.EsInvocado;
                // A delayed execution written as a 2 goes with its source: Reflets Placides (4521) of
                // the Lévitrof, the counterfeiter (3677) and Muldor (3680), and the Queen of Thieves'
                // Mort en Sursis (4694), «qui vous tuera dans 6 tours ... si vous n'avez pas tué la
                // Reine d'ici là» (Dofus pour les noobs). Other delayed spells keep their existing
                // lifetime; this is not a blanket removal of delayed damage.
                bool ejecucion(Jondo.Unity.World.Fights.Buff fila)
                    => fila.Pendiente && fila.EffectId == Managers.EffectEngine.MataAlObjetivo
                       && fila.Dispellable == Jondo.Unity.World.Fights.Buffs.DispellableByDeath;
                bool aplazaUna = muerto.IsMonster && TodosLosCombatientes(fight).Any(f => f != null && f.Buffs.Puestos.Any(
                    b => b.Quien == muerto.Id && ejecucion(b)));
                bool leSobrevive(Jondo.Unity.World.Fights.Buff fila)
                {
                    if (aplazaUna && ejecucion(fila)) return false;
                    if (porSuMuerte is int antes && fila.Numero > antes) return true;
                    if (fila.Pendiente && !armadoPorInvocado) return true;
                    return !(fila.Pendiente && armadoPorInvocado)
                           && Jondo.Unity.World.Fights.Buffs.OutlivesItsCaster(fila);
                }
                foreach (var otro in TodosLosCombatientes(fight).ToList())
                {
                    if (otro == null || otro == muerto || !otro.IsAlive) continue;
                    var quitados = otro.Buffs.QuitarLoDe(muerto.Id, leSobrevive, waitingToo: armadoPorInvocado || aplazaUna);
                    var refrescos = new List<(int Characteristic, long Base, long Gear, long Buff)>();
                    foreach (var quitado in quitados)
                    {
                        await ATodosAsync(fight, new Game.FightEffectRemovedEvent(otro.Id, quitado.Numero));
                        if (quitado.EffectId == Managers.EffectEngine.ShieldPanelEffect)
                        {
                            refrescos.Add(Refresco(otro, Managers.EffectEngine.ShieldCharacteristic, fight.RoundNumber));
                        }
                        else if (quitado.Caracteristica != 0 &&
                                 quitado.Caracteristica != ActionPointsCharacteristic &&
                                 quitado.Caracteristica != MovementPointsCharacteristic)
                        {
                            refrescos.Add(Refresco(otro, quitado.Caracteristica, fight.RoundNumber));
                        }
                    }

                    // The row's removal is not enough: the client keeps the last sheet it received.
                    // The normal expiry path refreshes every characteristic it gives back; a death
                    // takes the caster's rows off the others through the same Buffs.QuitarLoDe,
                    // so it owes the same sheet refresh.
                    if (refrescos.Count > 0)
                        await FichaATodosAsync(fight, otro.Id, refrescos.Distinct().ToArray());
                    foreach (var estado in quitados.Where(q => q.Estado != 0 && q.EffectId == Jondo.Unity.World.Combat.EffectSupport.AddState)
                                                   .Select(q => q.Estado).Distinct())
                    {
                        if (!otro.Buffs.TieneEstado(estado))
                            await DispararAsync(stream, fight, otro, Managers.EffectEngine.AlQuitarseElEstado(estado));
                    }
                    foreach (var vuelve in EstadosQueVuelven(otro, quitados))
                        await DispararAsync(stream, fight, otro, vuelve);
                }
            }

            // His glyphs and traps go with him, on the spot (a bomb's wall is BombWalls'): the dead
            // Cuereñor's glyphs, left to the next turn start, gave the player who ended his turn on
            // them their protection twice. «Si un des monstres est achevé, les deux glyphes qu'il a
            // posé disparaissent» (Dofus pour les noobs, «Salons privés de Klime»).
            if (muerto != null)
            {
                var suyos = fight.Glifos.Where(g => g.Dueno == muerto.Id && !Managers.BombWalls.IsWall(g)).ToList();
                if (suyos.Count > 0)
                {
                    foreach (var glifo in suyos) fight.Glifos.Remove(glifo);
                    await MarksGoneAsync(fight, muerto, suyos);
                    await AurasQueCaenAsync(stream, fight, suyos);
                    Program.LogDebug($"[Fight] The {suyos.Count} glyph(s) of {muerto.Id} go with him.");
                }
                await PortalsOfTheDeadAsync(fight, muerto);
            }

            if (muerto != null) await DispararLosDeUnaMuerteAsync(stream, fight, muerto);

            if (muerto is { MonsterId: Managers.ForgelanceCombat.Lance, EsInvocado: true }
                && Managers.ForgelanceCombat.Is(fight.Buscar(muerto.Invocador)))
            {
                await RemoveLanceMarksAsync(stream, fight, muerto);
                await SyncForgelanceProximityAsync(stream, fight);
            }

            // The halos he put go out with him, and he is in nobody's.
            await SyncHalosAsync(stream, fight);

            if(fight.Reglas is Managers.IvoryTrial iv && iv.Level>=130 && (muerto.IsMonster || muerto.EsInvocado)
                && !iv.Centres.Contains(muerto.CellId))
            {
                iv.Lost(muerto);
                var cells=Enumerable.Range(0,560).Where(k=>Jondo.Unity.World.Maps.MapGeometry.Distance(k,muerto.CellId)<=2).ToArray();
                var mark=fight.Poner(new Glifo(fight.OpenerId,cells,0,1,Network.FightProtocol.GlyphRed,
                    0,"",Disparo.AlActivarse){Centro=muerto.CellId,Tipo=401});
                await ATodosAsync(fight,CombatMarks.Glyph(mark,muerto.CellId,0,1));
            }
            // The last of the Reina's jail monsters opens her jails.
            await Managers.GuildRaidReina.OnDeathAsync(stream, fight, muerto);
            // Monsters bound to the one that fell take their row (the Sectarians' resistance).
            await Managers.DeathBonds.OnDeathAsync(stream, fight, muerto);

            // Jeanne's wind elemental splits before the dead fighter's summons
            // are removed and before victory is evaluated. Promote each child
            // immediately so it survives its parent's cleanup and counts as an enemy.
            if (Managers.WindElemental.OnDeath(fight, muerto) is { } split)
            {
                for (int i = 0; i < 2; i++)
                {
                    var fragment = await InvocarAsync(stream, fight, muerto,
                        Managers.WindElemental.Monster, split.Grade, muerto.CellId,
                        windFragmentLife: split.Life);
                    if (fragment == null)
                    {
                        Console.WriteLine("[WindElemental] No cell or template for a fragment.");
                        continue;
                    }
                    Managers.WindElemental.Register(fight, fragment, split.Life);
                    await PromoteSummonAsync(stream, fight, fragment);
                    Console.WriteLine($"[WindElemental] {muerto.Id} -> {fragment.Id}, {split.Life} HP.");
                }
            }

            // On the Sacred Isle the two trainers are invulnerable. The native summon spells
            // end the contest when their fish falls; record that result before normal victory checks.
            if (fight.RoleplayMapId == 190055682 && fight.WonByEffect < 0 && muerto is { EsInvocado: true })
            {
                var owner = fight.Buscar(muerto.Invocador);
                if (muerto.MonsterId == 8019 && owner?.MonsterId == 8021)
                    fight.WonByEffect = FightInstance.Azules;
                else if (muerto.MonsterId == 8020 && owner?.IncarnatedMonster == 8022)
                    fight.WonByEffect = FightInstance.Rojos;
            }

            // An ally the players were there to protect has fallen: the fight is lost.
            if (muerto is { IsMonster: true, EsInvocado: false, IsCompanion: false }
                && muerto.TeamId == FightInstance.Azules && fight.WonByEffect < 0
                && (fight.AlliesMustLive || fight.IsProtectedAlly(muerto)))
            {
                fight.WonByEffect = FightInstance.Rojos;
                Program.LogDebug($"[Fight] Fight #{fight.FightId}: ally {muerto.Id} fell, and it had to live; the fight is lost.");
            }

            // The one the whole band follows has fallen: the fight is won, whoever still stands.
            if (fight.WonByEffect < 0 && fight.WinsByTheFallOf(muerto))
            {
                fight.WonByEffect = FightInstance.Azules;
                Program.LogDebug($"[Fight] Fight #{fight.FightId}: {muerto!.Id} fell, and that wins it.");
            }

            if (muerto == null) return;
            if (await SusInvocadosCaenAsync(stream, fight, muerto))
            {
                // And out of the carousel, so that their turn never comes.
                fight.RebuildTurnOrderOnFighterDeath();
            }
        }

        /// <summary>
        /// The summons of one who has died fall with him, and theirs with them: a summon's own
        /// summons too -- the Treant's Zarza, La Superpoderosa's La Falsa --, which stood on with
        /// their owner sacrificed by Don Natural or Altruismo Vegetal, nobody's. Each is told dead
        /// and counted among the dead.
        /// </summary>
        /// <returns>Whether anybody fell.</returns>
        private static async Task<bool> SusInvocadosCaenAsync(NetworkStream stream, FightInstance fight, Fighter muerto)
        {
            // And his companion, which he plays and which goes down with him (FightCompanions.cs).
            bool Suyo(Fighter f) => f.IsAlive && (f.EsInvocado && f.Invocador == muerto.Id
                                                  || f.IsCompanion && f.CompanionOwner == muerto.Id);
            var suyos = new List<Fighter>();
            foreach (var f in fight.Azul) if (Suyo(f)) suyos.Add(f);
            foreach (var f in fight.Rojo) if (Suyo(f)) suyos.Add(f);
            if (suyos.Count == 0) return false;

            foreach (var invocado in suyos)
            {
                invocado.CurrentHP = 0;
                if (!fight.Muertos.Contains(invocado)) fight.Muertos.Add(invocado);
                await FallsAsync(stream, fight, muerto.Id, invocado);
            }

            Program.LogDebug($"[Fight] With {muerto.Id} its {suyos.Count} summon(s) fall: " +
                             $"{string.Join(", ", suyos.ConvertAll(f => f.Id.ToString()))}.");
            // A summon that falls with its owner also loses the rows and marks it put on the
            // living. In Torkelonia's room, the Lunorbe's 14048 grants 1277 to all monsters;
            // dropping its HP alone leaves the survivors invulnerable with no ray to lift it.
            // Use the ordinary death cleanup, including the recursive cleanup of its own summons.
            foreach (var invocado in suyos) await CaenSusInvocadosAsync(stream, fight, invocado);
            return true;
        }

        internal static bool EggHatches(int round) => (round - FirstRound) % 8 == 0;

        internal static bool ArakneFamily(int monster, int grade)
            => monster is >= 4404 and <= 4419 && grade == (monster - 4404) / 4 + 1;

        /// <summary>
        /// A monster's turn: <see cref="Managers.MonsterTactics"/> decides, this sends. While there
        /// is something worth doing it walks where it has to and casts; then it places itself.
        /// </summary>
        private static async Task MonsterTurnAsync(GameSession session, FightInstance fight,
                                                   Fighter monster)
        {
            var stream = session.Stream;
            // The giant spider egg has only a zero-AP summon. Use its own
            // random family draw and death spells (6671–77). It hatches
            // every eight rounds while the previous brood is still alive.
            if (monster.MonsterId == 4402 && !monster.EsInvocado)
            {
                bool brood = fight.Todos.Any(s => s.TeamId == 1 && s.IsAlive && s.MonsterId is >= 4404 and <= 4419);
                if (!brood && fight.Todos.Any(s => s.TeamId == 1 && s.MonsterId is >= 4404 and <= 4419))
                {
                    await SideFallsAsync(stream, fight, players: false);
                    return;
                }
                if (!brood || EggHatches(fight.RoundNumber))
                {
                    var cell = CasillaLibreCerca(fight, monster.CellId);
                    if (cell >= 0) await CastAtAsync(stream, fight, monster, 6671, 1, cell);
                }
                await EndMonsterTurnAsync(session, fight);
                return;
            }

            // A monster a guide keeps still (the small Llamas of 2048, the curse of Crâ of 1793)
            // passes its turn at once: one with no spell of its own to cast would still place itself.
            if (Coffiot.Still(fight, monster) || (!monster.IsBot && Managers.MonsterStillness.Is(monster.MonsterId)))
            {
                await EndMonsterTurnAsync(session, fight);
                return;
            }
            // And one it keeps on its cell plays its turn from there (the wheels of 2050's shell game).
            if (!monster.IsBot && Managers.MonsterStillness.NeverWalks(monster.MonsterId)) monster.CurrentMP = 0;

            var spells = TacticsOf(monster);
            var board = BoardOf(fight);
            if (fight.SurviveUntilRound > 0 && fight.IsProtectedAlly(monster))
            {
                if (monster.MonsterId == 3433)
                    await CastAtAsync(stream, fight, monster, 3675, 1, monster.CellId);
                var escape = Managers.MonsterTactics.Reposition(board, monster, spells, retreat: true);
                if (escape.Count > 1 && !await MonsterWalkAsync(session, fight, monster, escape)) return;
                await EndMonsterTurnAsync(session, fight);
                return;
            }

            // Wukirigi uses Ninja Execution on the defender once the palace samurai have
            // fallen. The spell's own effects bring Wulan in and remove the first-phase buffs.
            if (monster.MonsterId == 6560 && fight.RoleplayMapId == 207624194
                && monster.Buffs.TieneEstado(2161) && !monster.Buffs.TieneEstado(2162)
                && !fight.Enemigos(monster.Id).Any(f => f.IsAlive && f.MonsterId == 6562)
                && fight.Enemigos(monster.Id).FirstOrDefault(f => f.IsAlive && !f.IsMonster && !f.EsInvocado) is { } defender)
            {
                await CastAtAsync(stream, fight, monster, 18679, 1, defender.CellId);
                await EndMonsterTurnAsync(session, fight);
                return;
            }

            // A JondoBot plans its whole turn (MonsterTactics.PlanTurn) and follows the plan, each
            // step checked against the fight as it really stands; a monster takes the best thing at
            // each step, as it always has.
            List<Managers.MonsterTactics.Action>? plan = null;
            int planned = 0;
            // A spell the engine refused this turn (nothing charged, so nothing else would stop the
            // tactics from choosing it again): not tried again until the next turn.
            var refused = new HashSet<int>();
            // And a spell a guide says the monster only gains while an enemy carries a state
            // (MonsterSpellGates): the Waddicts' Twagón, once somebody is in Chocomatose.
            bool Allowed(Managers.MonsterTactics.Spell s) => !refused.Contains(s.Id) && Managers.SpellCriteria.Allows(monster, s.Id, s.Grade)
                                                             && Managers.MonsterSpellGates.Open(fight, monster, s.Id)
                                                             && Managers.MonsterBehaviours.MayCast(monster)
                                                             && SharedCastAvailable36(fight, monster, s.Id, 0);

            for (int step = 0; step < TopeDeLanzamientosPorTurno; step++)
            {
                // Only the spells whose level allows it as he stands now: Kontatrás's Jaquemart
                // asks for Invulnerable (HS=56) and Multicuenta for its absence (HS!56).
                var usable = spells.FindAll(Allowed);
                Managers.MonsterTactics.Action? action;
                if (monster.IsBot)
                {
                    action = plan != null && planned < plan.Count
                        ? Managers.MonsterTactics.Revalidate(board, monster, plan[planned])
                        : null;
                    if (action == null || !Allowed(action.Spell))
                    {
                        plan = Managers.MonsterTactics.PlanTurn(board, monster, spells, Allowed);
                        planned = 0;
                        action = plan.Count > 0 ? plan[0] : null;
                        Program.LogDebug($"[AI] {monster.Id} plans: " +
                                         string.Join(", ", plan.Select(a => $"{a.Spell.Id}@{a.TargetCell}")) + ".");
                    }
                    planned++;
                }
                else action = Managers.MonsterTactics.Next(board, monster, usable, spells.FindAll(s => !refused.Contains(s.Id) && !Allowed(s)));
                if (action == null) break;

                if (action.Path.Count > 1 && !await MonsterWalkAsync(session, fight, monster, new List<int>(action.Path)))
                    return;

                // The plan counted on the tackles of its path, but the walk is what happened: a
                // monster that did not get where it meant to, or that was left without the AP,
                // thinks again from where it stands instead of casting from the wrong cell.
                if (monster.CellId != action.From || monster.CurrentAP < action.Spell.Cost)
                {
                    Program.LogDebug($"[AI] {monster.Id} stopped at {monster.CellId} with {monster.CurrentAP} AP " +
                                     $"instead of casting {action.Spell.Id} from {action.From}; thinking again.");
                    // A JondoBot plans its turn again from where it is: the rest of the plan was
                    // for the cell it did not reach -- a portal walked into takes it elsewhere,
                    // and its next step, taken as it was, skipped the cast that was not made.
                    plan = null;
                    continue;
                }

                Program.LogDebug($"[AI] {monster.Id} casts {action.Spell.Id} at {action.Target.Id} " +
                                 $"(cell {action.TargetCell}) from {monster.CellId}, score {action.Score:0.0}.");
                if (!await WatchedMonsterCastAsync(stream, fight, monster, action.Spell, action.Target, action.TargetCell))
                {
                    Program.LogDebug($"[AI] {monster.Id}'s cast of {action.Spell.Id} was refused; not tried again this turn.");
                    refused.Add(action.Spell.Id);
                    plan = null;
                    continue;
                }
                if (await EffectEndedTheFightAsync(stream, fight)) return;
                // What the cast changed -- a creature summoned, someone pushed or dead -- is on the
                // board the next step is weighed on.
                board = BoardOf(fight);
                // Dead of its own blow, or the blow that emptied a side: the turn ends there, as
                // in the Dopeul's defeat, with no step taken after it.
                if (!monster.IsAlive || !fight.SigueVivo(FightInstance.Azules) || !fight.SigueVivo(FightInstance.Rojos))
                {
                    await EndMonsterTurnAsync(session, fight);
                    return;
                }

                // "Hace pasar de turno" (1031) in its own spell: the turn is over.
                if (fight.EndTurnRequested)
                {
                    fight.EndTurnRequested = false;
                    Program.LogDebug($"[AI] {monster.Id} passes the turn because of its spell {action.Spell.Id}.");
                    await EndMonsterTurnAsync(session, fight);
                    return;
                }
            }

            // A monster with no spell at all that cannot be moved (the large llamas of «En las fauces
            // del dragón», Indesplazable e Invulnerable) has nothing to close in for or keep away
            // from: it stays on its cell, so it never stands on the glyphs the player needs.
            var place = spells.Count == 0 && Managers.EffectEngine.NoSeDejaLlevar(monster)
                ? new List<int> { monster.CellId }
                : Managers.MonsterTactics.Reposition(board, monster, spells);
            if (place.Count > 1 && !await MonsterWalkAsync(session, fight, monster, place)) return;

            await EndMonsterTurnAsync(session, fight);
        }

        /// <summary>The board as the tactics see it: the fight's floor, its line of sight, its fighters.</summary>
        internal static Managers.MonsterTactics.Board BoardOf(FightInstance fight)
        {
            var blockers = MapManager.GetLosBlockers(fight.ArenaMapId);
            var prisons = Managers.FightPrisons.Of(fight);
            return new Managers.MonsterTactics.Board
            {
                // Not across a prison's wall from where the one playing stands (FightPrisons).
                Walkable = cell => PisableEnCombate(fight, cell)
                                   && (prisons.Count == 0 || fight.CurrentFighter is not { } mover
                                       || Managers.FightPrisons.MayWalk(prisons, mover.CellId, cell)),
                Sees = (from, to) => MapGeometry.HasLineOfSight(from, to,
                    cell => (blockers != null && blockers.Contains(cell)) || BlocksSight(fight, cell)),
                Fighters = TodosLosCombatientes(fight).ToList(),
                // The walk's own rule, so that what it plans is what it will pay.
                TackleAt = (mover, cell, ap, mp) => TackleAt(fight, mover, cell, ap, mp).Loss,
                // And the engine's own reading of whom a row reaches, for the class spells.
                Reach = (row, caster, from, aim) => Managers.EffectEngine.ReachOf(fight, caster, row, from, aim),
                // And its summon limit, as it will be checked when the summon comes out.
                CanSummon = (caster, template, grade) => FitsTheSummonLimit(fight, caster, template, grade),
                LastFallen = caster => fight.Muertos.LastOrDefault(m => !m.IsAlive && m.TeamId == caster.TeamId
                                                                         && m.IsMonster && m != caster),
                // An invisible enemy where he was last seen, not where he is.
                Hidden = Managers.MonsterTactics.IsInvisible,
                LastSeen = fighter => fighter.LastSeenCell,
                // The round, which the buffs and the base damage a spell has grown are read by.
                Round = fight.RoundNumber,
                // The telefrags of the spell under way, which the «T» of the masks reads.
                Telefrags = () => fight.Telefrags,
                // And what each fighter casts, for what the bot's summons will do on their turn.
                SpellsOf = TacticsOf,
                // The portals a spell may go through, and the flag a cast through them raises.
                Portals = () => fight.Portales,
                ThroughPortal = on => fight.CastThroughPortal = on,
                // The traps of the side whose turn it is.
                Trapped = cell => OwnTraps(fight).Any(g => g.Cubre(cell)),
                // Any trap at all, as the engine judges a trap laid on a cell (CastAsync, MonsterCastAsync).
                HoldsATrap = TrapCells(fight, null).Contains,
                TrapsOut = () => OwnTraps(fight).Count(),
            };
        }

        /// <summary>The traps laid by the side whose turn it is, not yet sprung.</summary>
        private static IEnumerable<Jondo.Unity.World.Fights.Glifo> OwnTraps(FightInstance fight)
        {
            int side = fight.CurrentFighter?.TeamId ?? -1;
            return fight.Glifos.Where(g => !g.Gastado && g.Tipo == Managers.EffectEngine.ColocaUnaTrampa
                                           && fight.Buscar(g.Dueno)?.TeamId == side);
        }

        /// <summary>
        /// Whether a fighter stands in the way of sight on that cell: anybody alive but the one
        /// whose turn it is, who is planning where it will be and has left where it stood. In the
        /// game a non-invisible fighter blocks sight like a pillar does; without this a JondoBot shot through
        /// a summon or an ally as if the cell were empty.
        /// </summary>
        private static bool BlocksSight(FightInstance fight, int cell)
        {
            long planning = fight.CurrentFighter?.Id ?? 0;
            foreach (var fighter in TodosLosCombatientes(fight))
                if (fighter.IsAlive && fighter.Id != planning && fighter.Occupies(cell)
                    && !Managers.MonsterTactics.IsInvisible(fighter))
                    return true;
            return false;
        }

        /// <summary>
        /// A monster's spells as the tactics weigh them, from the same data the fight casts them
        /// with: the cost, the range and the limits of its grade, the blow and the element of its
        /// damage line, and what its effects do to whom by their target masks.
        /// </summary>
        internal static List<Managers.MonsterTactics.Spell> TacticsOf(Fighter monster)
        {
            // A monster's attacks, or a summon's own spells when it is one.
            var suyos = monster.SpellIds.Count > 0 || monster.HechizosDeInvocado == null
                ? monster.SpellIds.Select(s => (Spell: s, Grade: monster.SpellGrades.TryGetValue(s, out int g) ? g : 1)).ToList()
                : monster.HechizosDeInvocado.Select(h => (h.Spell, h.Grade)).ToList();
            return TacticsFor(monster, suyos);
        }

        /// <summary>
        /// The same for spells given rather than the fighter's own: a character's, whose spells are
        /// his class's at his level and not a list on the fighter (a simulated player's turn).
        /// </summary>
        internal static List<Managers.MonsterTactics.Spell> TacticsFor(Fighter monster, IEnumerable<(int Spell, int Grade)> suyos)
        {
            var spells = new List<Managers.MonsterTactics.Spell>();
            suyos = suyos.ToList();
            bool bitesItsOwn = Managers.OwnSideBiters.Is(suyos);
            foreach (var (spell, grade) in suyos)
            {
                var data = DatabaseManager.GetSpellCombatData(spell, grade);
                if (data == null || data.APCost < 0) continue;
                var limits = LimitesDeGrado(spell, grade);
                var effects = Managers.SpellEffects.De(spell, grade);
                bool shieldRelease = data.APCost > 0
                    && effects.Any(effect => !effect.ForClientOnly && effect.TargetMask == "C"
                        && effect.EffectId == Jondo.Unity.World.Combat.EffectSupport.DisableState && effect.Value == 56)
                    && effects.Any(effect => !effect.ForClientOnly && effect.TargetMask == "C"
                        && effect.EffectId == 111 && effect.DiceNum >= data.APCost);

                var shieldReleaseMark = effects.FirstOrDefault(effect => !effect.ForClientOnly
                    && effect.EffectId == 792 && effect.Triggers == "TE" && effect.DiceNum > 0
                    && NamesEnemiesOnly(effect.TargetMask ?? "")
                    && Managers.SpellEffects.De(effect.DiceNum, Math.Max(1, effect.DiceSide)).Any(child =>
                        !child.ForClientOnly && child.Forma == 'Q' && child.Tamano == 1
                        && child.EffectId == Jondo.Unity.World.Combat.EffectSupport.DisableState && child.Value == 56));

                bool damages = false, hurtsAllies = false, summons = false, mechanics = false, mechanicsOnEnemies = false;
                bool hooks = false, hooksOnEnemies = false, doesSomethingAtOnce = false;
                int zone = 0, removal = 0, buff = 0, escape = 0;
                Managers.SpellEffect? zoneRow = null, healZoneRow = null, removalZoneRow = null;
                bool blowOnTheAim = false;
                Managers.SpellEffect? ringRow = null;
                bool mechanicOnTheAim = false;
                double heal = 0, pickedDamage = 0;
                var masks = new Dictionary<int, string>();
                var mechanicMasks = new List<string>();
                var damageMasks = new List<string>();
                foreach (var effect in Managers.SpellEffects.De(spell, grade))
                {
                    string mask = effect.TargetMask ?? "";
                    masks.TryAdd(effect.EffectId, mask);
                    bool enemies = NamesEnemies(mask), own = HasMask(mask, "a") || HasMask(mask, "g");
                    double average = effect.DiceSide > effect.DiceNum ? (effect.DiceNum + effect.DiceSide) / 2.0 : effect.DiceNum;

                    if (effect.EffectId >= Jondo.Unity.World.Combat.EffectSupport.FirstDamage &&
                        effect.EffectId <= Jondo.Unity.World.Combat.EffectSupport.LastDamage)
                    {
                        if (enemies || (!own && !HasMask(mask, "C"))) { damages = true; if (enemies || !own) damageMasks.Add(mask); }
                        if (own) hurtsAllies = true;
                        if (effect.Forma != 'P' && (zoneRow == null || effect.Tamano > zone)) zoneRow = effect;
                        if (effect.Forma != 'P') zone = Math.Max(zone, effect.Tamano);
                        else blowOnTheAim = true;
                    }
                    else if (BlowsInAPickedElement.Contains(effect.EffectId))
                    {
                        // A blow or a steal whose element is picked at the blow -- the best, the
                        // worst --: a blow all the same. Weighed as nothing, the arponera's Espadon
                        // (2828 only) was a utility spell, cast once a turn on one enemy of three.
                        if (enemies || (!own && !HasMask(mask, "C"))) { damages = true; if (enemies || !own) damageMasks.Add(mask); }
                        if (own) hurtsAllies = true;
                        if (effect.Forma != 'P' && (zoneRow == null || effect.Tamano > zone)) zoneRow = effect;
                        if (effect.Forma != 'P') zone = Math.Max(zone, effect.Tamano);
                        else blowOnTheAim = true;
                        pickedDamage = Math.Max(pickedDamage, average);
                    }
                    else if (effect.EffectId == Jondo.Unity.World.Combat.EffectSupport.FireHeal)
                    {
                        heal = Math.Max(heal, average);
                        if (effect.Forma != 'P' && (healZoneRow == null || effect.Tamano > healZoneRow.Tamano))
                            healZoneRow = effect;
                    }
                    else if (effect.EffectId == Jondo.Unity.World.Combat.EffectSupport.HealPercent)
                    {
                        // A heal of the caster alone ("C") on a spell never cast on him is what the
                        // blow gives back, not what it is aimed for: the black Tofu's Fogosidad
                        // Tofuesca (8710, one cell away) pushes and steals MP and heals the Tofu.
                        // Counted as a heal, it was weighed as aimed at one of its side and was
                        // never cast.
                        if (data.MinRange == 0 || mask.Trim() != "C")
                            heal = Math.Max(heal, monster.MaxHP * average / 100.0);
                    }
                    else if (Managers.EffectEngine.EsInvocacion(effect.EffectId))
                        summons = true;
                    else if (!Managers.EffectEngine.EsMarcadorDeGuion(effect.EffectId)
                             && string.Equals(effect.Triggers ?? "I", Managers.EffectEngine.AlLanzar, StringComparison.OrdinalIgnoreCase))
                    {
                        // Anything else it does when cast: a state, a glyph, a teleport, a sub-cast.
                        mechanics = true;
                        if (enemies) mechanicsOnEnemies = true;
                        if (!effect.ForClientOnly) mechanicMasks.Add(mask);
                        if (enemies && !effect.ForClientOnly)
                        {
                            if (Managers.MonsterTactics.MissesItsCentre(effect)) ringRow ??= effect;
                            else mechanicOnTheAim = true;
                        }
                    }
                    else if (!Managers.EffectEngine.EsMarcadorDeGuion(effect.EffectId) && !effect.ForClientOnly)
                    {
                        hooks = true;
                        if (enemies) hooksOnEnemies = true;
                    }
                    if (string.Equals(effect.Triggers ?? "I", Managers.EffectEngine.AlLanzar, StringComparison.OrdinalIgnoreCase)
                        && !Managers.EffectEngine.EsMarcadorDeGuion(effect.EffectId) && !effect.ForClientOnly)
                        doesSomethingAtOnce = true;
                }

                // A spell that only hooks rows on somebody, to go off later, is a mechanic all the
                // same: the Sramurái's Sentido del Deber (4727) is one row waiting on its caster
                // being hurt (D), to give a movement point to everybody round him. Weighed as
                // nothing, it was never cast.
                if (hooks && !doesSomethingAtOnce)
                {
                    mechanics = true;
                    if (hooksOnEnemies) mechanicsOnEnemies = true;
                }

                foreach (var stat in data.StatEffects)
                {
                    string mask = masks.TryGetValue(stat.EffectId, out var m) ? m : "";
                    bool onEnemies = NamesEnemies(mask);
                    if (stat.Value < 0 && onEnemies &&
                        (stat.Characteristic == ActionPointsCharacteristic || stat.Characteristic == MovementPointsCharacteristic))
                    {
                        removal += -stat.Value;
                        var row = Managers.SpellEffects.De(spell, grade).FirstOrDefault(e => e.EffectId == stat.EffectId && e.Forma != 'P');
                        if (row != null && (removalZoneRow == null || row.Tamano > removalZoneRow.Tamano)) removalZoneRow = row;
                    }
                    else if (stat.Value > 0 && !onEnemies && stat.Characteristic == Jondo.Unity.World.Fights.Tackle.EscapeCharacteristic)
                        escape += stat.Value;
                    else if (stat.Value > 0 && !onEnemies)
                        buff += stat.Value;
                }

                // Whom its heals and boosts may be aimed at, when each lands on the aimed cell alone.
                var supportRows = Managers.SpellEffects.De(spell, grade)
                    .Where(e => e.EffectId is Jondo.Unity.World.Combat.EffectSupport.FireHeal
                                           or Jondo.Unity.World.Combat.EffectSupport.HealPercent
                                || data.StatEffects.Any(s => s.EffectId == e.EffectId && s.Value > 0
                                                             && !HasMask(e.TargetMask ?? "", "A")))
                    .ToList();
                var supportMasks = supportRows.Count > 0 && supportRows.All(e => e.Forma == 'P')
                    ? supportRows.Select(e => e.TargetMask ?? "").Distinct().ToList()
                    : new List<string>();

                // Whom its mechanics are aimed at when they name one of its side by template, each
                // on the aimed cell alone: the age-old minogolem's Sustitución swaps him with the
                // salt, gold or blood one, the one his state names ("a,F3743,*E200").
                var allyRows = Managers.SpellEffects.De(spell, grade)
                    .Where(e => string.Equals(e.Triggers ?? "I", Managers.EffectEngine.AlLanzar, StringComparison.OrdinalIgnoreCase)
                                && !Managers.EffectEngine.EsMarcadorDeGuion(e.EffectId) && !e.ForClientOnly
                                && HasMask(e.TargetMask ?? "", "a") && !HasMask(e.TargetMask ?? "", "A")
                                && (e.TargetMask ?? "").Split(',').Any(t => t.Trim() is { Length: > 1 } p && p[0] == 'F' && char.IsDigit(p[1])))
                    .ToList();
                var utilityAllyMasks = allyRows.Count > 0 && allyRows.All(e => e.Forma == 'P')
                    ? allyRows.Select(e => e.TargetMask ?? "").Distinct().ToList()
                    : new List<string>();

                // Whom its mechanics are aimed at when they are all for its side and can never land
                // on the caster -- «g», one of its side but not himself, or cast from one cell away
                // at least --: one of its side. The Tynrils' Forca (178 and 8 on «g», one to
                // sixty-three cells) swaps one with another; weighed as cast on himself, it never was.
                var utilityOwnSideMasks = utilityAllyMasks.Count == 0 && mechanics && !mechanicsOnEnemies
                                          && mechanicMasks.Count > 0
                                          && mechanicMasks.All(m => (HasMask(m, "a") || HasMask(m, "g")) && !HasMask(m, "A"))
                                          && (data.MinRange > 0
                                              || mechanicMasks.All(m => !Managers.EffectEngine.CumpleLaMascara(monster, monster, m)))
                    ? mechanicMasks.Distinct().ToList()
                    : new List<string>();

                // A blow that spares its own side and sets a state on one of its side it names: the
                // state is the point, the blow comes with it. Ben el Ripata's Hamrack has Timonel
                // (2618) for its one move, aimed at Ben beside it: it takes his invulnerability (952
                // 56) and gives him 276, hurts the enemies round him and kills the Hamrack. Weighed
                // as a blow, it was thrown at a character and the Hamrack died for nothing.
                bool namedAllyStep = damages && !hurtsAllies && utilityAllyMasks.Count > 0
                                     && allyRows.Any(e => e.EffectId is Jondo.Unity.World.Combat.EffectSupport.AddState
                                                                     or Jondo.Unity.World.Combat.EffectSupport.RemoveState
                                                                     or Jondo.Unity.World.Combat.EffectSupport.DisableState);

                spells.Add(new Managers.MonsterTactics.Spell
                {
                    Id = spell,
                    Grade = grade,
                    Strips = StrippingRows(spell, grade),
                    ShieldRelease = shieldRelease,
                    ShieldReleaseMark = shieldReleaseMark,
                    DamageMasks = damageMasks,
                    OwnSideBlow = bitesItsOwn ? Managers.OwnSideBiters.BlowOf(spell, grade) : null,
                    StripsThroughChild = StrippingRowsThroughChild(spell, grade),
                    Cost = data.APCost,
                    MinRange = data.MinRange,
                    MaxRange = data.MaxRange,
                    NeedsLineOfSight = data.NeedsLineOfSight,
                    InLine = data.CastInLine,
                    InDiagonal = (limits.Flags & Managers.SpellLevelFlags.CastInDiagonal) != 0,
                    ProportionalDiagonal = (limits.Flags & Managers.SpellLevelFlags.ProportionalDiagonal) != 0,
                    PerTurn = limits.PorTurno > 0 ? limits.PorTurno : data.MaxCastPerTurn,
                    PerTarget = limits.PorObjetivo > 0 ? limits.PorObjetivo : data.MaxCastPerTarget,
                    // The data's base damage is a 5 to 10 for a spell with no blow in an element of
                    // its own; a blow in a picked element (2822) is read for what its die says. The
                    // adventure Amargura's Destino Macabro (33120, 26 to 40 in his best element)
                    // weighed 7.5.
                    Damage = !damages ? 0
                             : Math.Max(data.BaseDamageMin + data.BaseDamageMax > 0 ? (data.BaseDamageMin + data.BaseDamageMax) / 2.0 : 0,
                                        pickedDamage),
                    Element = (Jondo.Unity.World.Fights.ElementType)Math.Clamp(data.Element, 0, 4),
                    Zone = zone,
                    ZoneRow = zoneRow,
                    BlowOnTheAim = blowOnTheAim,
                    HurtsAllies = hurtsAllies,
                    Heal = heal,
                    HealZoneRow = healZoneRow,
                    Removal = removal,
                    RemovalZoneRow = removalZoneRow,
                    Buff = buff,
                    Escape = escape,
                    SupportMasks = supportMasks,
                    UtilityAllyMasks = utilityAllyMasks,
                    UtilityOwnSideMasks = utilityOwnSideMasks,
                    Summons = summons || Managers.MonsterTactics.Spell.SummonsByRows(Managers.SpellEffects.De(spell, grade), 0),
                    NeedsFreeCell = limits.NeedFreeCell,
                    BlowsUpOnTimer = limits.EsperaInicial > 0
                                     && Managers.SpellEffects.De(spell, grade).Any(e => e.EffectId == Jondo.Unity.World.Combat.EffectSupport.Kill
                                                                                       && (e.TargetMask ?? "").Split(',').Any(m => m.Trim() == "C")),
                    RangeBoostable = (limits.Flags & Managers.SpellLevelFlags.RangeCanBeBoosted) != 0,
                    PlacesTrap = LaysATrap(spell, grade),
                    ThroughPortals = (limits.Flags & Managers.SpellLevelFlags.PortalProjectionForbidden) == 0
                                     && !Managers.SpellEffects.De(spell, grade).Any(e => e.EffectId == Managers.EffectEngine.DesactivaUnPortal),
                    Interval = limits.Intervalo,
                    Utility = !KillsEnemiesOnly(spell, grade)
                              && ((!damages && heal == 0 && removal == 0 && buff == 0 && escape == 0 && !summons && mechanics) || namedAllyStep)
                        ? 25 + monster.Level / 10.0 : 0,
                    NamedAllyStep = namedAllyStep,
                    EatsSummons = EatsSummons(spell, grade),
                    LastAct = data.APCost > monster.MaxAP && KillsItsCaster(spell, grade),
                    UtilityOnEnemies = mechanicsOnEnemies,
                    Marks = (hooks && !doesSomethingAtOnce && hooksOnEnemies
                             && Managers.SpellEffects.De(spell, grade).Any(e => !e.ForClientOnly && Managers.EffectEngine.CastsASpell(e)))
                            || (BlowsThroughItsChild(spell, grade)
                                && RowsAtTheCast(spell, grade).Any(e => Managers.EffectEngine.CastsASpell(e) && e.Delay > 0)),
                    UtilityZoneRow = mechanicOnTheAim ? null : ringRow,
                    UtilityEnemyMasks = EnemyMasksAskingAState(mechanicMasks),
                    // A class spell -- a JondoBot's -- is weighed row by row, as the engine reads it;
                    // and so is a monster's that only hides its own side (HidesItsSideOnly), kills
                    // (KillsEnemiesOnly) or trades places with one of its own (SwapsWithItsSide).
                    Rows = Managers.PlayerSpells.Contains(spell) || HidesItsSideOnly(spell, grade) || KillsEnemiesOnly(spell, grade)
                           || EatsSummons(spell, grade) || EatsItsOwnSummon(spell, grade)
                           || SwapsWithItsSide(spell, grade) || RevivesOrOnlyPulls(spell, grade) || shieldRelease
                           || BlowsThroughItsChild(spell, grade) || HealsWithMoreThanItsHeal(spell, grade)
                           || BlowAndHelpInOneZone(spell, grade)
                           || Managers.SpellEffects.De(spell, grade).Any(effect => !effect.ForClientOnly
                               && (effect.EffectId is Managers.MonsterTactics.KillsAndReplaces
                                                   or Managers.MonsterTactics.KillsAndReplacesBySummon))
                        ? Managers.SpellEffects.De(spell, grade)
                        : Array.Empty<Managers.SpellEffect>(),
                });
            }
            return spells;
        }

        /// <summary>
        /// The rows of a spell that take an invulnerability off the enemies when it is cast (951 or
        /// 952 on a state that shields), for the tactics to aim it at one who holds it.
        /// </summary>
        internal static IReadOnlyList<Managers.SpellEffect> StrippingRows(int spell, int grade)
            => Managers.SpellEffects.De(spell, grade)
                .Where(e => e.EffectId is Jondo.Unity.World.Combat.EffectSupport.RemoveState
                                          or Jondo.Unity.World.Combat.EffectSupport.DisableState
                            && !e.ForClientOnly
                            && string.Equals(e.Triggers ?? "I", Managers.EffectEngine.AlLanzar, StringComparison.OrdinalIgnoreCase)
                            && NamesEnemies(e.TargetMask ?? "")
                            && Managers.SpellStates.Of(e.Value) is { } state
                            && (state.Invulnerable || state.InvulnerableMelee || state.InvulnerableRange))
                .ToList();

        /// <summary>
        /// The stripping rows of the spells a cast throws (792 on cast: the child is the dice's
        /// number, its grade the dice's side), each with the mask the throw asks of its aim.
        /// </summary>
        internal static IReadOnlyList<(string AimMask, Managers.SpellEffect Row)> StrippingRowsThroughChild(int spell, int grade)
            => Managers.SpellEffects.De(spell, grade)
                .Where(e => e.EffectId == Jondo.Unity.World.Combat.EffectSupport.CastSpell
                            && !e.ForClientOnly && e.DiceNum > 0
                            && string.Equals(e.Triggers ?? "I", Managers.EffectEngine.AlLanzar, StringComparison.OrdinalIgnoreCase))
                .SelectMany(e => StrippingRows(e.DiceNum, Math.Max(1, e.DiceSide)).Select(row => (e.TargetMask ?? "", row)))
                .ToList();

        /// <summary>
        /// Whether a spell brings back the last ally to fall (780, 1034), or does nothing but pull
        /// and set states: Al Howin's Plantas Zombis and Rastrimán. Weighed as a whole they were a
        /// bare utility with no aim, and were never cast.
        /// </summary>
        internal static bool RevivesOrOnlyPulls(int spell, int grade)
        {
            var rows = Managers.SpellEffects.De(spell, grade);
            if (rows.Any(r => r.EffectId is 780 or 1034)) return true;
            return rows.Any(r => r.EffectId == Jondo.Unity.World.Combat.EffectSupport.Pull)
                   && rows.All(r => r.EffectId is Jondo.Unity.World.Combat.EffectSupport.Pull or 950 or 951);
        }

        /// <summary>
        /// The blows and steals whose element is picked at the blow: 2822 and 2832, the best and
        /// worst element's damage; 2828 and 2890, their steals. Outside 91-100, where the tactics
        /// looked for a blow.
        /// </summary>
        private static readonly HashSet<int> BlowsInAPickedElement = new() { 2822, 2828, 2832, 2890 };

        /// <summary>
        /// Whether all a spell does is kill the enemies its zone takes: the tormented spirits'
        /// Explosión Espiritual (9136, 141 on «A» round the spirit) of «Examen de paso», «les
        /// esprits OS en mêlée». Weighed as a mechanic it was worth the same with nobody beside
        /// the spirit, and they spent it on the empty cells round them before walking up; row by
        /// row it is worth the lives it takes, so they walk up first. A sub-cast beside the kill
        /// does not change that: the Hungry Sunflower's Atiborramiento (28837) eats the enemy at
        /// his contact and casts its second grade, a shield and MP, on himself. The kill may name
        /// only some of the enemies: Kordis's Carnivora (1961) kills an enemy summon («J») within
        /// six cells and puts him in his glyph phase (64) -- «OS une invocation à 6PO maximum»,
        /// Dofus pour les noobs, quest 603. Read as «A» only, it was weighed as a mechanic worth
        /// nothing, he never cast it, and his white glyph never came.
        /// </summary>
        internal static bool KillsEnemiesOnly(int spell, int grade)
        {
            var working = Managers.SpellEffects.De(spell, grade)
                .Where(e => !Managers.EffectEngine.EsMarcadorDeGuion(e.EffectId) && !e.ForClientOnly)
                .ToList();
            bool Kills(Managers.SpellEffect e) => e.EffectId == Jondo.Unity.World.Combat.EffectSupport.Kill
                                       && (HasMask(e.TargetMask ?? "", "A") && !HasMask(e.TargetMask ?? "", "a")
                                           || NamesEnemiesOnly(e.TargetMask ?? ""))
                                       && string.Equals(e.Triggers ?? "I", Managers.EffectEngine.AlLanzar, StringComparison.OrdinalIgnoreCase);
            // What the caster gives himself beside the kill -- Zampavoro's Zampada (6077) heals him and
            // gives him a movement point -- is the kill's reward and does not make it a mechanic:
            // weighed as one it was worth nothing and was never cast, even beside the enemy.
            bool ForTheCaster(Managers.SpellEffect e) => (e.TargetMask ?? "").Trim() == "C"
                && !(e.EffectId >= Jondo.Unity.World.Combat.EffectSupport.FirstDamage
                     && e.EffectId <= Jondo.Unity.World.Combat.EffectSupport.LastDamage);
            return working.Any(Kills)
                   && working.All(e => Kills(e) || ForTheCaster(e) || Managers.EffectEngine.EsDeLaFamiliaDeSublanzar(e.EffectId));
        }

        /// <summary>
        /// Whether all a spell does is kill a summon of either side («J,j») and reward its caster for
        /// it: the Famished Doll's Quita Hambre (710), an action point a meal. Weighed as that action
        /// point, a boost of hers on a spell cast one cell away at least, it was never cast, and the
        /// doll -- 130 % of every resistance -- never came to the 8 AP she bursts at: «en lui donnant
        /// des invocations à manger» is the way to be rid of her (Dofus pour les noobs, «Repaire de
        /// Skeunk»). INFERRED: she is only offered the enemies' summons, never her own side's.
        /// </summary>
        internal static bool EatsSummons(int spell, int grade)
        {
            var working = Managers.SpellEffects.De(spell, grade)
                .Where(e => !Managers.EffectEngine.EsMarcadorDeGuion(e.EffectId) && !e.ForClientOnly)
                .ToList();
            bool Eats(Managers.SpellEffect e)
            {
                var names = (e.TargetMask ?? "").Split(',').Select(t => t.Trim()).ToList();
                return e.EffectId == Jondo.Unity.World.Combat.EffectSupport.Kill
                       && names.Contains("J") && names.All(t => t is "J" or "j")
                       && string.Equals(e.Triggers ?? "I", Managers.EffectEngine.AlLanzar, StringComparison.OrdinalIgnoreCase);
            }
            return working.Any(Eats) && working.All(e => Eats(e) || (e.TargetMask ?? "").Trim() == "C");
        }

        /// <summary>
        /// Whether all a spell does is kill a creature of its own side that the row names («a,F6378»)
        /// and reward its caster for it: Uwabami's 17207 swallows its bottle for an action point and
        /// 100 % damage. The planner reads its rows, so it is aimed at the bottle and at nothing else.
        /// </summary>
        internal static bool EatsItsOwnSummon(int spell, int grade)
        {
            var working = Managers.SpellEffects.De(spell, grade)
                .Where(e => !Managers.EffectEngine.EsMarcadorDeGuion(e.EffectId) && !e.ForClientOnly)
                .ToList();
            bool Eats(Managers.SpellEffect e)
            {
                var names = (e.TargetMask ?? "").Split(',').Select(t => t.Trim()).ToList();
                return e.EffectId == Jondo.Unity.World.Combat.EffectSupport.Kill && names.Contains("a")
                       && names.Any(t => t.Length > 1 && t[0] == 'F' && int.TryParse(t.Substring(1), out _))
                       && string.Equals(e.Triggers ?? "I", Managers.EffectEngine.AlLanzar, StringComparison.OrdinalIgnoreCase);
            }
            return working.Any(Eats) && working.Any(e => !Eats(e))
                   && working.All(e => Eats(e) || (e.TargetMask ?? "").Trim() == "C");
        }

        /// <summary>Whether a spell kills whoever casts it, as it is cast.</summary>
        internal static bool KillsItsCaster(int spell, int grade)
            => Managers.SpellEffects.De(spell, grade)
                .Any(e => e.EffectId == Jondo.Unity.World.Combat.EffectSupport.Kill && !e.ForClientOnly && (e.TargetMask ?? "").Trim() == "C"
                          && string.Equals(e.Triggers ?? "I", Managers.EffectEngine.AlLanzar, StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// Whether a spell trades the caster's place with one of his own side: the Hungry
        /// Sunflower's Ecodigestion (28834, 1101 on «a»), «il peut se téléporter vers un allié ou
        /// échanger sa place avec lui» (Dofus pour les noobs, expeditions season 2), the way he
        /// reaches the enemy he then eats. The summary weighs it as a mechanic on the caster, the
        /// same aimed at himself as at the ally beside the enemy, and he spent it on himself every
        /// turn; row by row the swap moves him, and what he casts from there is weighed.
        /// </summary>
        /// <summary>
        /// A monster's cast counts against whoever stands on the aimed cell, himself included: the
        /// Jalató's Salivazo (29402, range 0, once per target) is aimed at his own cell, and left
        /// uncounted it went off four times a turn. A player's cast counts the same way (CastAsync).
        /// </summary>
        internal static void CountCastOn(Fighter caster, int spell, Fighter? target)
        {
            if (target == null) return;
            caster.LanzadosPorObjetivo.TryGetValue((spell, target.Id), out int onIt);
            caster.LanzadosPorObjetivo[(spell, target.Id)] = onIt + 1;
        }

        internal static bool SwapsWithItsSide(int spell, int grade)
            => Managers.SpellEffects.De(spell, grade)
                .Any(e => e.EffectId == 1101 && !e.ForClientOnly && NamesItsSideOnly(e.TargetMask ?? "")
                          && string.Equals(e.Triggers ?? "I", Managers.EffectEngine.AlLanzar, StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// Whether all a spell does is make invisible others of its caster's side: the Blop's
        /// Oculta Biblop, its biblops out of sight («Cache Biblop», Dofus pour les noobs). The
        /// summary weighs a spell of pure mechanics on the caster or on the enemy, never on one of
        /// its side, and the Blops never cast it. Weighed by its rows instead, each one it hides
        /// is worth a share of his life (MonsterTactics.ValueOfRows).
        /// </summary>
        internal static bool HidesItsSideOnly(int spell, int grade)
        {
            var working = Managers.SpellEffects.De(spell, grade)
                .Where(e => !Managers.EffectEngine.EsMarcadorDeGuion(e.EffectId) && !e.ForClientOnly)
                .ToList();
            return working.Count > 0
                   && working.All(e => e.EffectId == Jondo.Unity.World.Combat.EffectSupport.Visibility
                                       && NamesItsSideOnly(e.TargetMask ?? ""));
        }

        /// <summary>The rows of a spell the server runs when it is cast.</summary>
        private static List<Managers.SpellEffect> RowsAtTheCast(int spell, int grade)
            => Managers.SpellEffects.De(spell, grade)
                .Where(e => !e.ForClientOnly && !Managers.EffectEngine.EsMarcadorDeGuion(e.EffectId)
                            && string.Equals(e.Triggers ?? "I", Managers.EffectEngine.AlLanzar, StringComparison.OrdinalIgnoreCase))
                .ToList();

        /// <summary>
        /// Whether a spell with no blow of its own hurts the enemies through the spell it casts at
        /// the cell it is aimed at (2794, 2960). The Melancolía de la Vagabunda's Jaula para
        /// Pájaros (33018, and 33716 in the adventure) draws the cage's green circle on the board --
        /// a glyph that goes off for nobody («a,F50000») -- and casts, a turn later and on the same
        /// cell, the blow of 33642 in a circle of four: the guides have the circle hit at her next
        /// turn. The summary saw a spell of pure mechanics with nothing for the enemy and aimed it
        /// at its caster, out of its range of one to sixty-three: in twenty rounds it was never
        /// cast. Weighed by its rows (MonsterTactics.ValueOfRows), the child's blow on whoever its
        /// circle takes in is what it is worth.
        /// </summary>
        internal static bool BlowsThroughItsChild(int spell, int grade)
        {
            var rows = RowsAtTheCast(spell, grade);
            if (rows.Any(e => Managers.MonsterTactics.IsDamage(e.EffectId) && NamesEnemies(e.TargetMask ?? ""))) return false;
            return rows.Any(e => Managers.EffectEngine.CastsAtTheParentCell(e.EffectId) && e.DiceNum > 0 && e.DiceNum != spell
                                 && Managers.SpellEffects.De(e.DiceNum, Math.Max(1, e.DiceSide)).Any(child =>
                                        !child.ForClientOnly && Managers.MonsterTactics.IsDamage(child.EffectId)
                                        && NamesEnemies(child.TargetMask ?? "")));
        }

        /// <summary>
        /// Whether a spell heals with a row the summary reads (108, 1109) and does more for its own
        /// side with rows it cannot read: a shield (1020, 1039), an invisibility (150), a heal in
        /// another element (2998 to 3002). Read as a heal, it was worth the life it gives back to a
        /// wounded one of its side and nothing else. The Amargura de la Psicopompa's monsters carry
        /// a 7 % heal that goes only while the caster is amalgamated (state 7148, «a,*E7148») next
        /// to what the spell is for: the Sepulcráneo's Caparazóseo shields its side (32826), the
        /// Kamaleombra's Kamaluflaje hides it (32931), the boss's Ereshjía heals one of them in his
        /// best element (32950). With nobody wounded the first two were never cast, where the
        /// adventure's twins without the 7 % (33106, 33109) were. Weighed by its rows, each row is
        /// worth what it gives whom it reaches, the caster's own conditions read: the 7 % only
        /// while amalgamated.
        /// </summary>
        internal static bool HealsWithMoreThanItsHeal(int spell, int grade)
        {
            var rows = RowsAtTheCast(spell, grade);
            return rows.Any(e => e.EffectId is Jondo.Unity.World.Combat.EffectSupport.FireHeal
                                             or Jondo.Unity.World.Combat.EffectSupport.HealPercent)
                   && rows.Any(e => (e.EffectId is Managers.EffectEngine.ShieldPerLevel or Managers.EffectEngine.ShieldPerLife
                                                 or Jondo.Unity.World.Combat.EffectSupport.Visibility
                                     || (Managers.EffectEngine.IsFixedHeal(e.EffectId)
                                         && e.EffectId != Jondo.Unity.World.Combat.EffectSupport.FireHeal))
                                    && NamesItsSideOnly(e.TargetMask ?? ""));
        }

        /// <summary>
        /// Whether a blow on the enemies heals or boosts its own side in the same zone. The
        /// Dralamet's Humidificación (33362, and 33772 in the adventure) hurts the enemies of its
        /// cross and heals the monsters in it and gives them power, as the guides have it. The
        /// summary weighs it as its blow alone when it is aimed at an enemy, and as nothing aimed
        /// at one of its side: in the adventure, with the AP for two casts, the bigger blow beside
        /// it went twice and it was never cast. Weighed by its rows, the blow and the help each
        /// count for whom they reach.
        /// </summary>
        internal static bool BlowAndHelpInOneZone(int spell, int grade)
        {
            var rows = RowsAtTheCast(spell, grade).Where(e => e.Forma != 'P').ToList();
            bool blow = rows.Any(e => Managers.MonsterTactics.IsDamage(e.EffectId) && NamesEnemies(e.TargetMask ?? ""));
            bool help = rows.Any(e => NamesItsSideOnly(e.TargetMask ?? "")
                                      && (e.EffectId is Jondo.Unity.World.Combat.EffectSupport.FireHeal
                                                     or Jondo.Unity.World.Combat.EffectSupport.HealPercent
                                          || Managers.EffectEngine.IsFixedHeal(e.EffectId)
                                          || DatabaseManager.EffectMeta(e.EffectId) is { Characteristic: > 0, Sign: > 0 }));
            return blow && help;
        }

        /// <summary>
        /// Whether a mask names somebody of the other side -- an uppercase class, «A», «J», «L» --
        /// and nobody of the caster's, a lowercase one. «c» and «C» are the caster; longer parts
        /// are conditions on whoever the classes name.
        /// </summary>
        private static bool NamesEnemiesOnly(string mask)
        {
            bool enemy = false;
            foreach (var raw in mask.Split(','))
            {
                string part = raw.Trim();
                if (part.Length != 1 || part is "c" or "C") continue;
                if (!char.IsUpper(part[0])) return false;
                enemy = true;
            }
            return enemy;
        }

        /// <summary>
        /// Whether a mask names somebody of the caster's side other than him -- a lowercase class,
        /// «a», «i», «h» -- and nobody of the other side, an uppercase one. «c» and «C» are the
        /// caster; longer parts are conditions on whoever the classes name.
        /// </summary>
        private static bool NamesItsSideOnly(string mask)
        {
            bool own = false;
            foreach (var raw in mask.Split(','))
            {
                string part = raw.Trim().TrimStart('*');
                if (part.Length != 1 || part is "c" or "C") continue;
                if (char.IsUpper(part[0])) return false;
                own = true;
            }
            return own;
        }

        /// <summary>
        /// The masks of a spell's mechanics on enemies («A» or «H»), when each of them asks its
        /// target for a state or its absence («E556», «e556»); none otherwise.
        /// </summary>
        internal static List<string> EnemyMasksAskingAState(IEnumerable<string> mechanicMasks)
        {
            var onEnemies = mechanicMasks.Where(m => HasMask(m, "A") || HasMask(m, "H")).Distinct().ToList();
            bool AsksAState(string mask) => mask.Split(',').Select(p => p.Trim())
                .Any(p => p.Length > 1 && (p[0] == 'E' || p[0] == 'e') && char.IsDigit(p[1]));
            return onEnemies.Count > 0 && onEnemies.All(AsksAState) ? onEnemies : new List<string>();
        }

        /// <summary>
        /// Whether a mask names the other side's fighters: A, or its characters (H, L) or
        /// monsters (M) by kind. The Chienchien's Escaramuza (8521) takes 100 MP from "H,M,D,C":
        /// read for "A" alone it removed nothing, and he never cast it.
        /// </summary>
        private static bool NamesEnemies(string mask)
            => HasMask(mask, "A") || HasMask(mask, "H") || HasMask(mask, "L") || HasMask(mask, "M");

        private static bool HasMask(string mask, string who)
        {
            foreach (var part in mask.Split(','))
                if (part.Trim().TrimStart('*') == who) return true;
            return false;
        }

        /// <summary>
        /// A monster walks a path: the move announced, and what lies on the ground where it ends.
        /// False when the ground killed it or ended the fight -- the turn is over then, and has
        /// been ended or the fight's end is under way.
        /// </summary>
        private static async Task<bool> MonsterWalkAsync(GameSession session, FightInstance fight, Fighter monster,
                                                         List<int> planned)
        {
            // A walk through a portal is two walks, as a player's would be: up to the portal, where
            // the network takes him on, and on from its way out (MonsterTactics.Routes). The next
            // leg only if he came out where the plan said.
            var legs = new List<List<int>> { new List<int> { planned[0] } };
            for (int i = 1; i < planned.Count; i++)
            {
                if (Jondo.Unity.World.Maps.MapGeometry.Distance(planned[i - 1], planned[i]) > 1) legs.Add(new List<int>());
                legs[legs.Count - 1].Add(planned[i]);
            }
            foreach (var leg in legs)
            {
                if (leg[0] != monster.CellId) break;
                if (leg.Count > 1 && !await MonsterWalkLegAsync(session, fight, monster, leg)) return false;
            }
            return true;
        }

        /// <summary>One straight walk of a monster's: the walk itself, then what lies on the ground it crossed.</summary>
        private static async Task<bool> MonsterWalkLegAsync(GameSession session, FightInstance fight, Fighter monster,
                                                            List<int> planned)
        {
            var stream = session.Stream;
            // The same walk as a player's, tackles and all: the real server holds its monsters
            // as it holds people (the collector and the Dopeul are tackled in their captures).
            var walked = await WalkPathAsync(fight, monster, planned, stream: stream);

            // And what reacts to every cell walked, as after a player's walk: a summon's or a
            // monster's own "per MP used" (CMPARR), a JondoBot's Centinela, the gear's Guarda
            // Campestre on anybody whose walk the server makes. Only a player's walk, sent by his
            // client, went through it.
            if (walked.Count > 1 && monster.IsAlive) await StepsWalkedAsync(stream, fight, monster, walked.Count - 1);

            // And whatever was on the ground where it ended up. This was NOT there: the
            // monster changed cell and was announced, and that was the end of it. Neither
            // the bomb walls nor the traps nor the Feca glyphs ever went off on anybody
            // who was not a player.
            // AND IF THE GROUND KILLED IT, THE TURN STILL HAS TO END. These two were
            // bare returns, and a bare return out of a monster turn hangs the fight the
            // same way the one in ConfirmAsync did -- and worse, because when the monster
            // was the LAST one alive nothing got round to checking that the fight was
            // over either. Measured in the log: "-2 pisa el glifo 3 [...] 170 de dano
            // [...] -2 se queda sin vida" at 00:12:30.960, and not one packet after it.
            await WalkThroughTheWallsAsync(stream, fight, monster, walked);
            if (monster.IsAlive) await WalkThroughTheHalosAsync(stream, fight, monster, walked);
            if (!monster.IsAlive)
            {
                await EndMonsterTurnAsync(session, fight);
                return false;
            }

            await ReconciliarLosMurosAsync(stream, fight);
            await DispararLosGlifosAsync(stream, fight, monster, alPisar: true,
                                         skipWalls: true);
            if (await EffectEndedTheFightAsync(stream, fight)) return false;
            if (!monster.IsAlive)
            {
                await EndMonsterTurnAsync(session, fight);
                return false;
            }
            // A trap goes off on its whole area: the last player standing in it ends the fight
            // although the monster that walked in lives.
            if (await CheckFightOverAsync(stream, fight)) return false;
            return true;
        }

        /// <summary>
        /// A monster casts a spell at a cell: the cast announced, its damage and its effects, and
        /// the fight's limits counted -- per turn, per target, and the cooldown, which monsters
        /// never had, so a spell meant for every third turn came out every turn.
        /// </summary>
        /// <summary>
        /// For the test harness alone (ControlApiTest's endturn): told before and after every cast
        /// a monster or a summon makes, with the fight, the caster, the spell, its grade and the
        /// cell, so that a summon's spells are judged as the player's are. Nobody listens on a
        /// server that is not started for the harness. The one after is also handed the lines the
        /// cast wrote (a crash on being pushed, a critical), which its verdicts read.
        /// </summary>
        internal static event Action<FightInstance, Fighter, int, int, int>? CastWatchBefore;
        internal static event Action<FightInstance, Fighter, int, int, int, IReadOnlyList<string>>? CastWatchAfter;

        private static async Task<bool> WatchedMonsterCastAsync(NetworkStream stream, FightInstance fight, Fighter monster,
                                                          Managers.MonsterTactics.Spell chosen, Fighter objetivo, int aim)
        {
            CastWatchBefore?.Invoke(fight, monster, chosen.Id, chosen.Grade, aim);
            var written = new List<string>();
            var collecting = CastWatchAfter != null ? ConsoleLogBuffer.CollectInto(written) : null;
            try { return await MonsterCastAsync(stream, fight, monster, chosen, objetivo, aim); }
            finally
            {
                collecting?.Dispose();
                List<string> lines;
                lock (written) lines = written.ToList();
                CastWatchAfter?.Invoke(fight, monster, chosen.Id, chosen.Grade, aim, lines);
            }
        }

        /// <summary>Whether the cast was made: a refused one charged nothing and must not be tried again this turn.</summary>
        private static bool SharedCastAvailable36(FightInstance fight, Fighter caster, int spell, long target)
            => !Jondo.Unity.Protocol.Game.Wire.GameCodec.JondoVersion.StartsWith("3.6.", StringComparison.Ordinal)
                || Managers.SharedCasts.For(fight, spell)?.Allowed(fight.RoundNumber, caster.TeamId, spell, target) != false;

        internal static bool TrySpendSharedCast36(FightInstance fight, Fighter caster, int spell, long target)
        {
            if (!Jondo.Unity.Protocol.Game.Wire.GameCodec.JondoVersion.StartsWith("3.6.", StringComparison.Ordinal)) return true;
            var ledger = Managers.SharedCasts.For(fight, spell);
            if (ledger == null) return true;
            if (!ledger.Allowed(fight.RoundNumber, caster.TeamId, spell, target)) return false;
            ledger.Record(fight.RoundNumber, caster.TeamId, spell, target);
            return true;
        }

        private static async Task<bool> MonsterCastAsync(NetworkStream stream, FightInstance fight, Fighter monster,
                                                   Managers.MonsterTactics.Spell chosen, Fighter objetivo, int aim)
        {
            int spell = chosen.Id;
            int monsterGrade = chosen.Grade;
            var data = DatabaseManager.GetSpellCombatData(spell, monsterGrade);
            if (data == null) return false;

            // The same «casillas libres» as a player's trap (CastAsync): a JondoBot Sram does not
            // see the other side's traps and may aim at one.
            if (LaysATrap(spell, monsterGrade) && TrapCells(fight, null).Contains(aim))
            {
                Program.LogDebug($"[Fight] {monster.Id}'s spell {spell} lays a trap and cell {aim} already holds one.");
                return false;
            }

            // Not through a prison's wall, as a player's (CastAsync, FightPrisons).
            if (!Managers.FightPrisons.MayCast(fight, spell, monsterGrade, monster.CellId, aim))
            {
                Program.LogDebug($"[Fight] {monster.Id}'s spell {spell}: a prison's wall stands between {monster.CellId} and {aim}.");
                return false;
            }

            // A class spell -- a JondoBot's -- lands on whoever stands on the aimed cell, as a
            // player's does (CastAsync's VictimAt), and on nobody when it is aimed at an empty
            // one: a lance thrown next to the enemy. Handed the caster as its target there, a
            // row falling back on "the target" would have gone to the JondoBot itself.
            // And its critical hit, rolled as a player's is: the spell's own chance, the
            // character's with its buffs, and what modifies the spell. It was never rolled, and a
            // JondoBot with 30 % of critical hits never landed one.
            bool critico = false;

            // Aimed at a portal that is on, a class spell goes through the network as a player's
            // does (CastAsync): it comes out of the way out and lands where the bot's aim leads from
            // there, on whoever stands THERE, grown by the network. Cast here, it fell on the portal.
            var proyeccion = Managers.PlayerSpells.Contains(spell) && chosen.Rows.Count > 0
                ? Projection(fight, monster, aim, Managers.SpellEffects.De(spell, monsterGrade),
                             LimitesDeGrado(spell, monsterGrade).Flags)
                : null;
            if (proyeccion is { } alOtroLado)
            {
                Program.LogDebug($"[Portal] {monster.Id} casts {spell} at the portal on {aim}: through " +
                                 $"{string.Join(", ", alOtroLado.Chain.Select(p => p.Id))}, it lands on {alOtroLado.Cell}.");
                bool seeing = (LimitesDeGrado(spell, monsterGrade).Flags & Managers.SpellLevelFlags.CastTestLos) != 0
                    && !Managers.SpellModifiers.Holds(monster, spell, SpellAspect.LineOfSightOff, fight.RoundNumber);
                if (RefusedBeyondThePortals(fight, alOtroLado.Chain, alOtroLado.Cell, seeing) != null) return false;
                aim = alOtroLado.Cell;
            }

            if (Managers.PlayerSpells.Contains(spell) && chosen.Rows.Count > 0)
            {
                objetivo = VictimAt(fight, monster, aim);
                int probabilidad = LimitesDeGrado(spell, monsterGrade).CriticoPropio
                    + ConBonos(monster, CriticoCaracteristica, monster.CriticalBonus, fight.RoundNumber)
                    + Managers.SpellModifiers.Critical(monster, spell, fight.RoundNumber);
                critico = TirarCritico(probabilidad);
            }

            // Use the actual target after portal projection. Refusals cost no AP and
            // leave the normal AI loop free to choose a different spell.
            if (!TrySpendSharedCast36(fight, monster, spell, objetivo?.Id ?? 0)) return false;
            monster.CurrentAP -= data.APCost;
            if (Managers.MonsterTactics.IsInvisible(monster)) monster.LastSeenCell = monster.CellId;

            // And its identifier, so that its cast also says WHAT is cast.
            int spellLevel = data.SpellLevelId;

            await ATodosAsync(fight, new Game.SequenceStartEvent(Game.SequenceType.Spell));
            await CastToAllAsync(fight, monster, spell, spellLevel, 0, chained: false,
                CombatActions.Cast(monster.Id, objetivo?.Id ?? 0, aim, spell, spellLevel, critico,
                    portals: proyeccion?.Chain.Select(p => p.Id).ToArray()));
            await ATodosAsync(fight, CombatActions.Points(monster.Id, Network.FightProtocol.SpentActionPoints, monster.Id, -data.APCost));

            var tirada = Managers.EffectEngine.EfectosSorteados(spell, monsterGrade, critico);
            int castFrom = monster.CellId;
            bool unseenBefore = Managers.MonsterTactics.IsInvisible(monster);
            if (!Managers.PlayerSpells.Contains(spell))
            {
                // A monster's own spell: its rows in the order they are written.
                await LanzarPorOrdenAsync(stream, fight, monster, spell, monsterGrade, objetivo, aim,
                                          Managers.EffectEngine.AlLanzar, tirada);
            }
            else
            {
                // Through a portal the cast says so to its masks' R and r, and its damage and
                // healing grow with the network it crossed -- as a player's (CastAsync).
                var carriedBefore = fight.CarriedAtCast;
                fight.CarriedAtCast = (monster.Id, monster.Carrying);
                var statesBefore = fight.StatesAtCast;
                fight.StatesAtCast = StatesOfEverybody(fight, monster, spell, monsterGrade, Managers.EffectEngine.AlLanzar);
                if (proyeccion is { } throughThePortals) fight.Project(monster.Id, throughThePortals.Chain, aim);
                else fight.EndProjection();
                try
                {
                    if (Managers.ForgelanceCombat.Is(monster))
                    {
                        await AplicarEfectosAsync(stream, fight, monster, spell, monsterGrade, objetivo,
                            Managers.EffectEngine.AlLanzar, aim, critico, tirada: tirada, orderedForgelance: true);
                    }
                    else
                    {
                        tirada = await BoostsFirstAsync(stream, fight, monster, spell, monsterGrade, objetivo,
                                                        aim, critico, tirada);
                        int blowsAt;
                        (tirada, blowsAt) = await TeleportsFirstAsync(stream, fight, monster, spell, monsterGrade,
                                                                      objetivo, aim, critico, tirada);
                        await HurtAsync(stream, fight, monster, spell, monsterGrade, objetivo,
                                        blowsAt, critico, tirada: tirada);

                        // And its effects, the same as when the player casts. This was missing: the monster's
                        // turn only worked out damage, so the penalties its spells leave -- the range Picoteo
                        // takes, for instance -- were neither applied nor announced, and nothing put by a
                        // creature ever appeared on the player's panel.
                        await AplicarEfectosAsync(stream, fight, monster, spell, monsterGrade, objetivo,
                                                  Managers.EffectEngine.AlLanzar, aim, critico,
                                                  tirada: tirada);
                    }
                }
                finally
                {
                    fight.EndProjection();
                    fight.CarriedAtCast = carriedBefore;
                    fight.StatesAtCast = statesBefore;
                }

                // Cast through a portal (PST): the Selatrop's passive gives its +2% after every one.
                if (proyeccion != null && monster.IsAlive)
                    await DispararAsync(stream, fight, monster, Managers.EffectEngine.AlProyectarPorUnPortal);
            }
            await GivenAwayAsync(fight, monster, castFrom, unseenBefore);

            await ATodosAsync(fight, new Game.SequenceEndEvent(fight.SiguienteAccion(), monster.Id));

            monster.LanzadosEsteTurno.TryGetValue(spell, out int esteTurno);
            monster.LanzadosEsteTurno[spell] = esteTurno + 1;
            CountCastOn(monster, spell, objetivo);
            var limitesDelMonstruo = LimitesDeGrado(spell, monsterGrade);
            int intervalo = limitesDelMonstruo.Intervalo;
            if (intervalo > 0) monster.Recarga[spell] = intervalo;
            ApplyGlobalCooldown(fight, monster, spell, limitesDelMonstruo.GlobalCooldown, intervalo);
            return true;
        }

        /// <summary>
        /// Whether a monster is one of a fight's earlier waves, fallen -- a Fin du rêve's, or one
        /// that came by the clock (<see cref="NextTimedWaveAsync"/>), told to the client the same
        /// way: the end screen leaves it out. The client keeps none of them once the next wave
        /// comes, and every one went on the screen all the same, a «???» at level 0 -- a hundred
        /// and thirty rows after eighteen waves. INFERRED: no capture shows the end of a Fin du rêve.
        /// </summary>
        internal static bool FellInAnEarlierWave(Fighter monster, int lastWave)
            => lastWave > 0 && monster.Wave < lastWave && !monster.IsAlive;

        /// <summary>
        /// The next wave of a Fin du rêve, on the board: each of its monsters built as any fight
        /// builds them, brought to the wave's level, placed on a free defender cell and marked with
        /// the wave's number. Then what the client expects of a wave: the jyb that makes it the
        /// current wave, and the fighters list (jxb) inside a sequence of its own, as at the
        /// fight's start. The client takes the newcomers' sheets without drawing them, and when
        /// that sequence ends draws them one by one, each with the light falling on its cell
        /// (see <see cref="Network.FightProtocol.BuildNewWave"/>).
        /// False when there is no next wave, and the fight is over.
        /// </summary>
        internal static async Task<bool> NextDreamWaveAsync(NetworkStream stream, FightInstance fight)
        {
            var next = DreamHandler.NextWave(fight);
            if (next == null) return false;
            var (members, level, wave) = next.Value;

            var group = MobSpawnManager.ComposeOffMap(members);
            if (group == null || group.Members.Count == 0) return false;

            var dream = DreamHandler.DreamOf(fight);
            int arrivals = await BringWaveAsync(stream, fight, group, wave, turnsBeforeNext: 0, monster =>
            {
                Managers.Dreams.ScaleTo(monster, level);
                Managers.Dreams.AsTrialWants(monster, dream);
            });
            if (arrivals == 0) return false;

            await ATodosAsync(fight, new Game.TextInformationEvent(Game.TextInformationType.TextInformationMessage,
                InfoMessages.FreeText, [CommandTexts.Get("dream.wave", wave, level)]));
            Program.LogDebug($"[Dreams] Wave {wave}: {arrivals} monster(s) at level {level}.");
            return true;
        }

        /// <summary>
        /// The next of a fight's waves that come by the clock (<see cref="FightInstance.TimedWaves"/>),
        /// on the board: when its round has come, or at once when nobody is left in front. Its turns
        /// are counted again from here for the one after it. False when there is none.
        /// </summary>
        internal static async Task<bool> NextTimedWaveAsync(NetworkStream stream, FightInstance fight)
        {
            if (fight.TimedWaves.Count == 0) return false;
            var next = fight.TimedWaves[0];
            fight.TimedWaves.RemoveAt(0);

            var group = MobSpawnManager.ComposeOffMap(next.Monsters);
            // And who comes in with it on the players' side: the Refuerzo steamers of 1943.
            var allies = MobSpawnManager.ComposeMembers(next.Allies);
            if ((group == null || group.Members.Count == 0) && allies.Count == 0) return false;

            int wave = fight.WaveNumber + 1;
            int turnsBeforeNext = fight.TimedWaves.Count > 0 ? fight.TimedWaves[0].Turns : 0;
            int arrivals = await BringWaveAsync(stream, fight, group, wave, turnsBeforeNext, allies: allies, shape: monster =>
            {
                // In adventure mode, at the level the fight's monsters were brought to (AdventureScaling).
                Managers.AdventureScaling.OnArrival(fight, monster);

                // A dimension dungeon's later waves come with a quarter less life.
                if (fight.WaveLifePercent is > 0 and < 100)
                {
                    monster.MaxHP = Math.Max(1, monster.MaxHP * fight.WaveLifePercent / 100);
                    monster.CurrentHP = monster.MaxHP;
                }
            });
            if (arrivals == 0) return false;

            fight.WaveNumber = wave;
            fight.NextWaveRound = fight.RoundNumber + turnsBeforeNext;
            await ChallengeWatcher.WaveArrivedAsync(fight, wave);
            await ShieldArrivalsAsync(fight, wave);
            Program.LogDebug($"[Fight] Wave {wave}: {arrivals} monster(s); {fight.TimedWaves.Count} still to come.");
            return true;
        }

        /// <summary>
        /// A dimension dungeon's fight (<see cref="Managers.DimensionDungeons"/>) gets its later
        /// waves here, when placement is over and the people who fight are known: each as many
        /// monsters as the first -- the room group's first clamp(people, 4, 8), the boss leading --,
        /// drawn from that group, the first of them five turns on. With them, the state every
        /// newcomer comes under and the life it comes with.
        /// </summary>
        /// <remarks>
        /// A dungeon's row may write its own (<see cref="Managers.DimensionDungeons.Row"/>): La
        /// Source's three waves, each of three or four in adventure mode, and the Pozo de las
        /// Sombralmas' boss, kept out of the room's first wave, at the head of its last.
        /// </remarks>
        internal static void PlanDimensionWaves(FightInstance fight)
        {
            if (fight.TimedWaves.Count > 0 || !Managers.DimensionDungeons.FightsInWaves(fight.RoleplayMapId)) return;
            if (!_onTheMap.TryGetValue(fight.FightId, out var where) || where.Group == null) return;
            var dungeon = Managers.DungeonManager.OfRoom(fight.RoleplayMapId);
            if (dungeon == null) return;

            var rules = Managers.DimensionDungeons.Current;
            int fighters = fight.CombatSlotsIn(FightInstance.Azules);
            int follows = Managers.DimensionDungeons.RulesOf(dungeon);
            int size = rules.WaveSizeFor(follows, fighters) ?? MobSpawnManager.MembersFor(where.Group, fighters).Count;
            var once = dungeon.Bosses.Concat(Managers.DimensionDungeons.BesideTheBoss(follows)).ToList();
            var waiting = MobSpawnManager.WaitingFor(where.Group, fighters).Where(m => m.Monster != null)
                                         .Select(m => (m.Monster.Id, m.GradeIndex)).ToList();
            // Drawn at the grade the first wave fights at: La Source's monsters follow the party.
            var waves = Managers.DimensionDungeons.Plan(MobSpawnManager.PartyGraded(where.Group, fighters), once, size,
                                                        fight.FightId, follows, waiting);
            if (waves.Count == 0) return;

            fight.TimedWaves.AddRange(waves);
            fight.NextWaveRound = FirstRound + waves[0].Turns;
            fight.WaveArrivalState = rules.ArrivalState;
            fight.WaveLifePercent = rules.LifePercentFor(follows);
            Program.LogDebug($"[Dungeon] Fight #{fight.FightId} in {dungeon.Name}: {waves.Count} more wave(s) " +
                             $"of {size}, every {waves[0].Turns} turns" +
                             (waiting.Count > 0 ? $", {waiting.Count} boss(es) waiting for wave {rules.BossInWaveFor(follows)}." : "."));
        }

        /// <summary>
        /// A dimension dungeon's first wave on the timeline, with the turns before the second: the
        /// jyb that later makes each wave the current one, here for the monsters the fight started
        /// with (wave 0, as their blocks carry it). The client keeps the wave and the count from it.
        /// </summary>
        private static async Task FirstDimensionWaveAsync(FightInstance fight)
        {
            if (fight.WaveArrivalState == 0 || fight.TimedWaves.Count == 0) return;
            await ATodosAsync(fight, new Game.FightNewWaveEvent(Game.Team.Defender, fight.WaveNumber, fight.TimedWaves[0].Turns));
        }

        /// <summary>
        /// A dimension dungeon's newcomers under the fight's <see cref="FightInstance.WaveArrivalState"/>,
        /// each until its first turn is over (<see cref="ArrivalShieldEndsAsync"/>), the rows told to
        /// the board in a sequence of their own. The row does not run out by the round: the order
        /// is rebuilt when they come, and a newcomer's first turn may fall in the next round.
        /// </summary>
        private static async Task ShieldArrivalsAsync(FightInstance fight, int wave)
        {
            int state = fight.WaveArrivalState;
            if (state == 0) return;
            var arrivals = fight.Rojo.Where(f => f.IsAlive && f.Wave == wave && !f.EsInvocado).ToList();
            if (arrivals.Count == 0) return;

            await InASequenceAsync(fight, arrivals[0].Id, async () =>
            {
                foreach (var who in arrivals)
                {
                    var row = who.Buffs.Poner(new Buff
                    {
                        EffectId = Jondo.Unity.World.Combat.EffectSupport.AddState, Estado = state, Cuanto = state, Quien = who.Id,
                        Disparador = Managers.EffectEngine.AlLanzar, CaducaEnRonda = -1, EmpiezaEnRonda = fight.RoundNumber,
                    }, fight.SiguienteEmbrujo);
                    who.Buffs.PonerEstado(state);
                    fight.ArrivalShields[who.Id] = row.Numero;
                    var (categoria, boost) = DatabaseManager.EffectFamily(row.EffectId);
                    await ATodosAsync(fight, CombatActions.Buff(
                        who.Id, who.Id, row.Numero, row.EffectId, row.EffectUid, state, 0,
                        0, 0, row.Disparador, 1, 0, Network.FightProtocol.FamiliaDelEmbrujo(row.EffectId, categoria, boost), 1, false));
                }
            });
            Program.LogDebug($"[Fight] Wave {wave}: {arrivals.Count} newcomer(s) under state {state} until their first turn ends.");
        }

        /// <summary>
        /// The end of a newcomer's first turn: its arrival state goes (<see cref="ShieldArrivalsAsync"/>),
        /// told to the board as an expired row is, inside a sequence.
        /// </summary>
        internal static async Task ArrivalShieldEndsAsync(FightInstance fight, Fighter ending)
        {
            if (!fight.ArrivalShields.Remove(ending.Id, out int numero)) return;
            var row = ending.Buffs.Puestos.FirstOrDefault(b => b.Numero == numero);
            if (row == null || !ending.Buffs.QuitarFila(row)) return;
            await InASequenceAsync(fight, ending.Id, () => ATodosAsync(fight, new Game.FightEffectRemovedEvent(ending.Id, row.Numero)));
            Program.LogDebug($"[Fight] {ending.Id}'s first turn is over: its arrival state {row.Estado} goes.");
        }

        /// <summary>
        /// Brings a wave onto the board: each of its monsters built as any fight builds them,
        /// shaped by <paramref name="shape"/>, placed on a free defender cell and marked with the
        /// wave's number. Then what the client expects of a wave: the jyb that makes it the current
        /// wave, and the fighters list (jxb) inside a sequence of its own, as at the fight's start.
        /// The client takes the newcomers' sheets without drawing them, and when that sequence ends
        /// draws them one by one, each with the light falling on its cell
        /// (see <see cref="Network.FightProtocol.BuildNewWave"/>). How many came in.
        /// </summary>
        /// <remarks>
        /// <paramref name="allies"/> come in with it on the players' side, on a free attacker cell
        /// or the nearest free one to the first player, and are drawn the same way: the client's
        /// current wave is one for the whole board, and their blocks carry it too.
        /// </remarks>
        private static async Task<int> BringWaveAsync(NetworkStream stream, FightInstance fight,
                                                      MobSpawnManager.MobGroup? group, int wave,
                                                      int turnsBeforeNext, Action<Fighter> shape,
                                                      IReadOnlyList<MobSpawnManager.MobMember>? allies = null)
        {
            var fallen = fight.Rojo.LastOrDefault();
            var arrivals = new List<Fighter>();
            foreach (var member in group?.Members ?? new List<MobSpawnManager.MobMember>())
            {
                int cell = fight.RedPlacementCells.Where(c => !Occupied(fight, c)).DefaultIfEmpty(-1).First();
                if (cell < 0) cell = CasillaLibreCerca(fight, fallen?.CellId ?? fight.RedPlacementCells.FirstOrDefault());
                if (cell < 0) break;

                var monster = BuildMonsterFighter(member, fight.SiguienteIdDeInvocado(), cell);
                shape(monster);
                monster.Wave = wave;
                fight.Join(monster);
                arrivals.Add(monster);
            }
            var leader = fight.Todos.FirstOrDefault(f => f.TeamId == 0 && f.IsAlive && !f.IsMonster)
                ?? fight.Todos.FirstOrDefault(f => f.TeamId == 0);
            foreach (var member in allies ?? Array.Empty<MobSpawnManager.MobMember>())
            {
                int cell = fight.BluePlacementCells.Where(c => !Occupied(fight, c)).DefaultIfEmpty(-1).First();
                if (cell < 0) cell = CasillaLibreCerca(fight, leader?.CellId ?? fight.BluePlacementCells.FirstOrDefault());
                if (cell < 0) break;

                var ally = BuildMonsterFighter(member, fight.SiguienteIdDeInvocado(), cell);
                ally.Wave = wave;
                fight.JoinBeside(ally);
                arrivals.Add(ally);
            }
            if (arrivals.Count == 0) return 0;

            // The wave first: the client compares each newcomer's wave with the current one when
            // the sequence below ends, so it must already hold this one by then.
            await ATodosAsync(fight, new Game.FightNewWaveEvent(TeamIdentity(arrivals[0].TeamId), wave, turnsBeforeNext));

            // The list inside a sequence of its own. Not as summons: the client draws a summon at
            // once, and the wave came on with no arrival. And not bare: behind the closed sequence
            // of the blow that ended the last wave, the client listed the newcomers in the turns
            // and drew none of them.
            long author = fallen?.Id ?? arrivals[0].Id;
            await ATodosAsync(fight, new Game.SequenceStartEvent(Game.SequenceType.Triggered));
            await ATodosAsync(fight, LiveBoard(fight));
            await ATodosAsync(fight, new Game.SequenceEndEvent(fight.SiguienteAccion(), author));

            await ReenviarLaListaAsync(stream, fight);

            // And their behaviour spells, now that the client knows them, as at a fight's start.
            foreach (var arrival in arrivals)
            {
                arrival.CasillaAlEmpezarCombate = arrival.CellId;
                await LanzarLaConductaAsync(stream, fight, arrival);
            }
            return arrivals.Count;
        }

        /// <summary>
        /// The one way out of a monster turn: see whether the fight ended, and if it did not,
        /// hand the turn on. A monster has nobody to press the button for it.
        /// </summary>
        /// <remarks>
        /// Worth a name of its own because it has now been forgotten twice in the same file, and
        /// forgetting it does not throw or log: the fight simply stops, with the clock not
        /// running and no way out but quitting.
        /// </remarks>
        private static async Task EndMonsterTurnAsync(GameSession session, FightInstance fight)
        {
            if (await CheckFightOverAsync(session.Stream, fight)) return;
            await PassTurnAsync(session, fight);
        }

        /// <summary>
        /// The cap on casts in a monster's turn.
        ///
        /// It is not a game rule: it is a safety screw. Since MaxCastPerTurn is respected, a spell with
        /// no limit is cast while there are action points, and although the cost is always greater than
        /// zero -- it is checked before -- it is better that an odd piece of data cannot leave the
        /// server spinning inside a piwi's turn.
        /// </summary>
        private const int TopeDeLanzamientosPorTurno = 20;

        /// <summary>
        /// Whether a cell can be stepped on IN A FIGHT. The arena's list rules, not the walking one: the
        /// outer ring of a fight map is not walkable even if it is outside a fight.
        /// </summary>
        private static bool PisableEnCombate(FightInstance fight, int cell)
        {
            // A cell taken off the board (4076) is no ground until it is given back.
            if (fight.DisabledCells.Contains(cell)) return false;
            var pisables = MapManager.GetFightWalkable(fight);
            if (pisables != null) return pisables.Contains(cell);
            return MapManager.IsCellWalkable(fight.MapId, cell);
        }

        private static bool Occupied(FightInstance fight, int cell)
        {
            foreach (var f in fight.Azul) if (f.IsAlive && f.Occupies(cell)) return true;
            foreach (var f in fight.Rojo) if (f.IsAlive && f.Occupies(cell)) return true;
            return false;
        }

        /// <summary>
        /// The client has acknowledged a sequence (jti). If the fight was waiting for exactly this one,
        /// now the ending can be shown.
        ///
        /// This is what was missing for the last hit to be seen. The fight ended inside the same hit that
        /// finished it, so the kuf and the jyg went out stuck to the spell's and the client showed the
        /// results screen before animating anything: neither the spell, nor the damage, nor the death.
        /// Waiting for the acknowledgement, the client has already swallowed the whole sequence.
        /// </summary>
        private static async Task AcuseAsync(FightInstance fight, int actionId)
        {
            if (fight.FinPendiente == 0 || (actionId != 0 && actionId < fight.FinPendiente)) return;

            fight.FinPendiente = 0;
            await EndFightAsync(fight);
        }

        /// <summary>
        /// Abandonment follows the death handshake measured in the three captures that carry a
        /// kme: «Combate/combate contra poutch nivel 75 sin dialogar con poutch maestro-marcadores
        /// permanentes-punetazo-hechizos sacro-rendirse.pcapng», «Combate/aceptar desafio-combate
        /// completo-abandonar al final.pcapng» and «Combate/entrar a combate-cerrar juego para
        /// emular desconexion-reconectar-aceptar reanudar combate.pcapng». The fighter dies inside
        /// a sequence of kind 5, a jxh follows, and the result screen waits for the acknowledgement
        /// rather than cutting through an unfinished cast.
        /// </summary>
        private static async Task AbandonAsync(GameSession session, FightInstance fight)
        {
#if !JONDO_MODERN_PROTOCOL
            if (OpensSurrender(fight, session.CharacterId) &&
                CurrentSurrender(fight, fight.EquipoDe(session.CharacterId)).SurrenderResponse?.ResponseCase
                    is not Game.SurrenderAvailabilityCaseAvailable) return;
#endif
            // Leaving during the placement is captured now: «meterse en combate de otra persona
            // haciendo click en la espadita y luego abandonar para salirse», frames 50-55.
            if (fight.State == FightState.Placement)
            {
                await LeavePlacementAsync(session, fight);
                return;
            }
            if (fight.State != FightState.Ongoing)
            {
                Program.LogDebug($"[Fight] Ignored kme for fight #{fight.FightId} in state {fight.State}.");
                return;
            }

            // The death goes to everybody in the fight (ATodosAsync), and when his side still stands
            // -- a prism's defender beside it, a party -- the fight goes on without him
            // (GoesOnWithoutHimAsync). Two different lists keep that right: the ROUND is rebuilt by
            // Agrupar, which filters by IsAlive, so whoever abandons never gets the turn again; and
            // the CAROUSEL is drawn by the client with the team list, which keeps its dead, so he
            // stays on screen in grey and the others' slots are not renumbered.
            var stream = session.Stream;
            var quitter = AbandoningFighter(fight, session.CharacterId);
            if (quitter == null)
            {
                Program.LogDebug($"[Fight] Ignored kme because character {session.CharacterId} " +
                                 $"is not an alive fighter in fight #{fight.FightId}.");
                return;
            }

#if !JONDO_MODERN_PROTOCOL
            if (OpensSurrender(fight, quitter.Id) && _failedVotes.ContainsKey((fight.FightId, fight.EquipoDe(quitter.Id))))
            {
                var until = DateTime.UtcNow.AddMinutes(30);
                if (Managers.KoliseoOffers.BannedUntil(quitter.Id) is not { } ban || ban < until)
                    Managers.KoliseoOffers.Ban(quitter.Id, until);
            }
#endif
            // The heroes he plays go with him: left standing they had nobody to play them, and the
            // fight went on without a player who could take their turns.
            var leaving = LeavingWith(fight, quitter);
            if (fight.CurrentFighter is { } playing && leaving.Contains(playing)) PararElReloj(fight);

            // THE AUTHOR OF THE SEQUENCE IS THE FIGHTER WHOSE TURN IT IS, not the one giving up, and
            // the two captures seemed to contradict each other until looking at who dies inside:
            //
            //   poutch level 75  jto 0881f092cbdd08 1005   author = the player, who is the only one
            //                    jwe dies   81f092cbdd08   and is also the one whose turn it is
            //
            //   accept challenge jto 0883a8e3aab808 1005   author = the OTHER player
            //                    jwe dies   81f092cbdd08   but the one who dies is ours
            //
            // So the one giving up is the one in the inner jwe, and the one wrapping is the turn's.
            // With quitter.Id in both, the second capture is contradicted.
            var author = (fight.CurrentFighter ?? quitter).Id;

            await ATodosAsync(fight, new Game.SequenceStartEvent(Game.SequenceType.CharacterDeath));

            foreach (var falls in leaving) falls.CurrentHP = 0;
            foreach (var falls in leaving)
            {
                await FallsAsync(stream, fight, falls.Id, falls);
                await CaenSusInvocadosAsync(stream, fight, falls);
                RecordLifetimeStatistics(fight, falls, Managers.CharacterStatistics.FightOutcome.Abandoned);
            }
            await ReenviarLaListaAsync(stream, fight);

            int closure = fight.SiguienteAccion();
            await ATodosAsync(fight, new Game.SequenceEndEvent(closure, author));

            // And the jxh after it, which the three captures send there and the client answers with
            // jwz. In «aceptar desafio» that jwz is the ONLY acknowledgement that arrives: there is no
            // jti anywhere, so waiting only for the jti would leave the result screen never showing.
            await ATodosAsync(fight, new Game.FightIsTurnReadyEvent());

            Program.LogDebug($"[Fight] Character {quitter.Id} abandoned fight #{fight.FightId}; " +
                             $"waiting for jti action {closure} before the result screen.");
            if (await CheckFightOverAsync(stream, fight, closure, alreadyAsked: true)) return;
            await GoesOnWithoutHimAsync(session, fight, quitter, leaving);
        }

        /// <summary>
        /// A fight that goes on after somebody gave up -- a defender of a prism beside it, a party --:
        /// he gets his defeat on his own and goes back to his map, and the others carry on with him
        /// dead on the board.
        /// </summary>
        /// <remarks>
        /// It waited for an end that was not coming: the side still stood, nothing ended, and he was
        /// left in front of the prism and the enemy until the others finished. If it was his turn,
        /// it is passed from somebody still in the fight: his own session has no fight any more.
        /// </remarks>
        private static async Task GoesOnWithoutHimAsync(GameSession session, FightInstance fight, Fighter quitter,
                                                        List<Fighter> leaving)
        {
            bool hisTurn = fight.CurrentFighter is { } playing && leaving.Contains(playing);
            bool blueWins = quitter.TeamId != FightInstance.Azules;

            foreach (var gone in leaving) fight.Gone.Add(gone.Id);
            await EpicMode.LostAsync(fight, leaving);
            ReleaseControlledParticipants(fight, leaving);
            await TerminarParaUnoAsync(session, fight, gane: false, azulGana: blueWins);
            await BackOnTheMapAsync(session);
            if (FightParticipants.Policy is { } policy) await policy.RestoreFollowerPresenceAsync(session);
            Program.LogDebug($"[Fight] {quitter.Id} left fight #{fight.FightId}, which goes on without him.");

            if (!hisTurn) return;
            var other = Publico(fight).FirstOrDefault();
            if (other == null) return;
            await PassTurnAsync(other, fight);
        }

        /// <summary>
        /// Who leaves when a player gives up: himself, and the characters he plays beside his own
        /// that still stand (heroes). His companion and his summons fall as they do at any death.
        /// </summary>
        internal static List<Fighter> LeavingWith(FightInstance fight, Fighter quitter)
        {
            var leaving = new List<Fighter> { quitter };
            leaving.AddRange(fight.Azul.Concat(fight.Rojo).Where(f =>
                f != quitter && f.IsAlive && f.IsPlayedAlly && f.IsCharacter && f.DrivenBy == quitter.Id));
            return leaving;
        }

        internal static Fighter? AbandoningFighter(FightInstance? fight, long characterId)
        {
            if (fight == null || fight.State != FightState.Ongoing) return null;
            // On both teams: in a challenge the challenged player is on red, and looking for him only
            // on blue his «abandon» found nobody and did nothing.
            var suyo = fight.Buscar(characterId);
            return suyo != null && suyo.IsAlive ? suyo : null;
        }

        /// <summary>
        /// Whether a side has nobody left, and then the end: asked for with a jxh and shown once
        /// the client has played what ended it.
        /// </summary>
        /// <remarks>
        /// Every fight end of the captures closes the same way, the 60-odd won and lost: the last
        /// sequence, a jxh naming whose turn it was, the client's jwz once it has played it all
        /// -- behind the jti of its own sequence when the last blow was its -- and only then the
        /// kuf and the jyg. In the Dopeul's defeat the jwz comes 6.5 s behind the jxh, the time
        /// the monster's blows take to show. The end went out at once when a monster's turn, a
        /// turn's start or end or a trap ended the fight, and the end screen cut the blows
        /// short: a JondoBot's turn that killed was seen as a fight lost out of nowhere.
        /// </remarks>
        /// <param name="esperarAcuse">
        /// The closing action of the client's own sequence that ended it: its jti may end the wait
        /// before the jwz does.
        /// </param>
        /// <param name="alreadyAsked">The caller already sent the turn-ready prompt.</param>
        internal static async Task<bool> CheckFightOverAsync(NetworkStream stream, FightInstance fight,
                                                             int esperarAcuse = 0, bool alreadyAsked = false,
                                                             bool skipWaves = false)
        {
            if (OsatopiaSeason.Enabled && BeginErdnasylEnding(fight))
            {
                await LoseAtOnceAsync(stream, fight);
                return true;
            }
            if (await TryEndSourceSistersAsync(stream, fight))
            {
                // The native ending adds its own sequences after the player's last
                // action. Wait for the full scene, not that earlier action's ack.
                esperarAcuse = 0;
                alreadyAsked = false;
            }
            bool alliesAlive = fight.SigueVivo(FightInstance.Azules);
            if (!skipWaves && alliesAlive && fight.State == Jondo.Unity.World.Fights.FightState.Ongoing)
                await AdvanceTempleAsync(stream, fight);
            // A quest's fight may be won without a kill: the five yokais asleep at once.
            bool enemiesAlive = !Withdrew(fight) && fight.SigueVivo(FightInstance.Rojos)
                                && !fight.EnemiesAllHoldTheWinState()
                                && !fight.MatchingFightersShareAWinState();

            // The Fin du rêve does not end with a wave: the next one comes in.
            if (!skipWaves && alliesAlive && !enemiesAlive && await NextDreamWaveAsync(stream, fight)) return false;
            // Nor a fight whose waves come by the clock: the next one does not wait for its round.
            // Friendly reinforcements alone cannot delay victory over the last enemy.
            if (!skipWaves && alliesAlive && !enemiesAlive && fight.TimedWaves.Any(w => w.Monsters.Count > 0)
                && await NextTimedWaveAsync(stream, fight)) return false;

            if (alliesAlive && enemiesAlive) return false;

            // Nothing on the board to be played yet -- a fight left during its placement -- ends
            // at once.
            var whose = fight.CurrentFighter;
            if (fight.State != Jondo.Unity.World.Fights.FightState.Ongoing || whose == null)
            {
                await EndFightAsync(fight);
                return true;
            }

            if (!alreadyAsked)
                await ATodosAsync(fight, new Game.FightIsTurnReadyEvent());
            fight.FinPendiente = esperarAcuse != 0 ? esperarAcuse : FightInstance.WaitsForTheJwz;
            EndsAnywayAfterAWhile(fight);
            Program.LogDebug($"[Fight] It ended on {whose.Id}'s turn; the ending waits for the client " +
                             (esperarAcuse != 0 ? $"to acknowledge action {esperarAcuse} or answer the jxh."
                                                : "to answer the jxh (jwz)."));
            return true;
        }

        /// <summary>What is sent when the fight really ends.</summary>
        /// <summary>How long a finished fight waits for its clients' answer before it ends all the same.</summary>
        private const int EndingWaitMs = 20_000;

        /// <summary>
        /// A finished fight waits for the client to play out its last blows (jti or jwz), and
        /// anything else the client sends shows it at once. A client that sends nothing more -- one
        /// that froze, or went back to the character screen, which drops the wait -- left the fight
        /// open for good, and its group "already being fought" for everybody else.
        /// </summary>
        private static void EndsAnywayAfterAWhile(FightInstance fight)
        {
            long id = fight.FightId;
            int pending = fight.FinPendiente;
            _ = Task.Run(async () =>
            {
                await Task.Delay(EndingWaitMs);
                if (!_activeFights.TryGetValue(id, out var still) || !ReferenceEquals(still, fight)) return;
                try
                {
                    await InTurnAsync(fight, async () =>
                    {
                        if (FightById(id) != fight || fight.FinPendiente != pending || pending == 0) return;
                        Program.LogDebug($"[Fight] Fight #{id} ended {EndingWaitMs / 1000} s ago and no client " +
                                         "answered; it is shown all the same.");
                        fight.FinPendiente = 0;
                        await EndFightAsync(fight);
                    });
                }
                catch (Exception ex)
                {
                    Program.LogDebug($"[Fight] Ending fight #{id} without its clients choked: {ex.Message}");
                }
            });
        }

        private static async Task EndFightAsync(FightInstance fight)
        {
            if (!fight.TryClaimSettlement()) return;

            // Who wins is a fact of the fight; «I won» depends on which side you were on. Against
            // monsters they are the same and that is why this was written with a single boolean,
            // but in a challenge the loser also has to get his screen and his return to the map:
            // without this he was left standing in the arena forever.
            bool azulGana = fight.SigueVivo(FightInstance.Azules);

            var gente = Publico(fight);
            await EpicMode.FightEndedAsync(fight);
            Managers.GargandiasWeek.Finish(fight, azulGana);
            PlanRewards(fight);
            await SettleSoulCapturesAsync(fight);
            AlignmentWar.Plan(fight, azulGana);
            RecordLadder(fight);
            if ((ServerSettings.Current.EarnKoliseoOrnaments || EarnedWardrobe.Enabled) && fight.Reglas.PagaElKoliseo
                && fight.KoliseoMode >= 0 && fight.KoliseoMode != KoliseoHandler.JondoBotMode)
                await ACadaUnoAsync(fight, player =>
                    player.SendAsync(WardrobeStateService.Live.OwnedFor(player.CharacterId)));
            await SettleControlledLineagesAsync(fight);
            RecordLifetimeStatistics(fight);
            await ACadaUnoAsync(fight, sesion =>
            {
                return TerminarParaUnoAsync(sesion, fight,
                                            fight.HaGanado(sesion.State.CharacterId), azulGana);
            });
            await SpectatorsSeeTheEndAsync(fight, azulGana);
            SettleControlledParticipants(fight);
            ForgetRewards(fight);
            ForgetSurrenderVotes(fight);
            ChallengeWatcher.Forget(fight);

            // And the map: the people drawn again where they came back -- they went off it with
            // a kmu -- the count of fights one less, the group back or its replacement.
            foreach (var sesion in gente) await BackOnTheMapAsync(sesion);
            if (FightParticipants.Policy is { } policy)
                foreach (var sesion in gente) await policy.RestoreFollowerPresenceAsync(sesion);
            await FightOffTheMapAsync(fight);

            await Managers.GuildRaidManager.SanctuaryFightReturnedAsync(fight, azulGana);
            await FightOverForTheWorldAsync(fight, azulGana);
        }

        /// <summary>
        /// What a fight's end decides outside it: a tax collector's or a prism's fight decides
        /// them, and any other fight won on a map with a tax collector gives it something to carry.
        /// </summary>
        internal static async Task FightOverForTheWorldAsync(FightInstance fight, bool attackersWon)
        {
            if (fight.Reglas == FightRules.Agresion)
            {
                await ConquestHandler.AggressionEndedAsync(fight, attackersWon);
                await AlignmentWar.AnnounceAsync(fight, attackersWon);
            }
            var defence = await AllianceFights.CloseAsync(fight);
            // A won fight's tax collectors gather in PlanRewards, before the end screens that list them.
            if (defence == null) return;
            if (defence.Key.FightType == Protocol.Game.SocialFightType.Prism)
                await PrismHandler.FightEndedAsync(fight, attackersWon);
            else
                await TaxCollectorHandler.FightEndedAsync(fight, attackersWon);
        }

        /// <summary>A line of the results list.</summary>
        /// <remarks>
        /// The sheet -- level, experience and loot -- is only filled in for whoever receives the list: it
        /// is his and comes from his <c>GameState</c>. Of the others only who they are and whether they
        /// won is said, which is what the client needs to draw both sides.
        /// </remarks>
        private static Network.FightProtocol.FightResult FinDe(
            Fighter fighter, bool gano, bool esQuienMira, long xpGained,
            Network.FightProtocol.Spoils spoils, bool gane, Reward? suyo = null)
        {
            // A companion by its level alone, in its own case of the row (FightResult.Companion).
            if (fighter.IsCompanion)
                return new Network.FightProtocol.FightResult
                    { Fighter = fighter.Id, Winner = gano, Level = fighter.Level, Companion = true };

            // A monster goes without a sheet: only who it is and whether it won.
            if (fighter.IsMonster)
            {
                return new Network.FightProtocol.FightResult { Fighter = fighter.Id, Winner = gano };
            }

            // A PERSON ALWAYS carries his level, whoever he is. In the real koliseo's jyg all four
            // entries -- the two who win and the two who lose -- carry their experience block with
            // their level inside: 227, 354, 447...
            //
            // Here only the watcher's was filled in, and the client understands that an entry
            // without a level is a monster. Since it had no monster to draw for the rival, on the
            // end-of-fight screen a question mark came out where his portrait should have gone.
            if (!esQuienMira)
            {
                // We do not have the rival's exact experience here -- the database sheet does not keep
                // it -- so the floor of his level goes, which is the only figure that does not lie:
                // the minimum one has to have to be at that level. His bar comes out empty, and that
                // is cosmetic; what was needed was the LEVEL, which is what tells a person from a
                // monster.
                // What he won, though, is known when the fight was shared out: each end screen of the
                // follow capture lists both players' experience, kamas and items.
                int nivel = Math.Max(1, fighter.Level);
                return new Network.FightProtocol.FightResult
                {
                    Fighter = fighter.Id,
                    Winner = gano,
                    Level = nivel,
                    Xp = ExperienceTable.LevelFloor(nivel) + (suyo?.Xp ?? 0),
                    XpGained = suyo?.Xp ?? 0,
                    ExperienceMultiplier = suyo?.ExperienceMultiplier ?? Managers.SecondaryCharacters.MultiplierOf(fighter.Id),
                    Spoils = gano && suyo != null ? SpoilsOf(suyo) : null,
                    Lineage = suyo?.Lineage,
                };
            }

            return new Network.FightProtocol.FightResult
            {
                Fighter = fighter.Id,
                Winner = gano,
                Level = GameState.CharacterLevel,
                Xp = GameState.Experience,
                XpGained = xpGained,
                ExperienceMultiplier = suyo?.ExperienceMultiplier ?? Managers.SecondaryCharacters.MultiplierOf(fighter.Id),
                Spoils = gane ? spoils : null,
            };
        }

        /// <summary>The end of the fight as ONE of the people who were in it lives it.</summary>
        /// <param name="gane">Whether whoever receives this won.</param>
        /// <param name="azulGana">Whether the blue team won, which is what goes in the results list.</param>
        private static async Task TerminarParaUnoAsync(GameSession session, FightInstance fight,
                                                       bool gane, bool azulGana)
        {
            using var context = SessionContext.Push(session);
            var stream = session.Stream;
            bool alliesAlive = gane;

            // What is won. The experience starts from what each monster declares in its sheet
            // (gradeXp), and FightRewards cuts it as the client does for its tooltip: levels, group
            // and wisdom. Kamas and items, whatever each one drops.
            bool won = alliesAlive;

            // The challenges, before everything about the end: the real server sends its kwl a few
            // frames ahead of the jyg, and in a defeat it sends them all one after another right there.
            // What it returns is the bonus of the met ones, added up, as a percentage.
            int extraDeRetos = await ChallengeWatcher.FightEndedAsync(session, fight, won);

            // And the mark an NPC's fight leaves on whoever wins it (npc_fights.json «marks»):
            // the moguis of a heap of filings beaten, the heap lets its handful be taken.
            if (won && fight.WinMarks != 0 && Network.SessionContext.State.ElementsUsed.Add(fight.WinMarks))
            {
                DatabaseManager.RememberElement(GameState.CharacterId, fight.WinMarks);
                await Managers.NightmareInvestigation.AfterMarkAsync(session, fight.WinMarks);
            }
            // Or the one a lost fight leaves («loseMarks»): the hunter gone back to be fetched.
            if (!won && fight.LoseMarks != 0 && Network.SessionContext.State.ElementsUsed.Add(fight.LoseMarks))
                DatabaseManager.RememberElement(GameState.CharacterId, fight.LoseMarks);

            // And the items a win hands each winner (groups.json and npc_fights.json «winItems»): the
            // markers of a per-player respawn, which hide the group from him until they wear off
            // (items/lifetimes.json). One held is enough; a second would only restart nothing.
            if (won)
            {
                foreach (int item in fight.WinItems)
                {
                    // Lagren's nightmares advance the same blade by one circle.
                    // A loss leaves the current blade intact for another attempt.
                    if (item is >= 9221 and <= 9225)
                    {
                        if (session.State.Quests?.ObjectivePending(1222) != true) continue;
                        int previous = item == 9221 ? 10068 : item - 1;
                        if (!await Managers.Equipment.TakeAsync(session, previous, 1)) continue;
                    }
                    if (item > 0 && Managers.Equipment.HowMany(session, item) == 0) await Managers.Equipment.GiveAsync(session, item, 1);
                }
            }

            // And the written fight it chains to (npc_fights.json «then»), ready once he is back on
            // the map if he won; a lost fight ends the chain.
            ScriptedFightHandler.FightEnded(GameState.CharacterId, fight.FightId, won);

            // And what the achievements count, set aside until the character is back on the map.
            AchievementWatcher.FightEnded(fight, won);

            // And the goals of the guild raid he is in, when it was fought on one of its floors.
            await Managers.GuildRaidManager.FightEndedAsync(fight, GameState.CharacterId, won);

            // And the wild rides he caught with his net, in his bag if the fight was won.
            await Managers.RideCapture.FightEndedAsync(session, fight, won);

            // And his guild's weekly missions that asked for what fell.
            await GuildMissionWatcher.FightEndedAsync(session, fight, won);

            // And a divine dimension's fissure beaten: its portal, and the hunt that led to it over.
            await TreasureHuntHandler.FightEndedAsync(stream, fight, won);

            var soulReward = RewardOf(fight, GameState.CharacterId);
            int? capturedSoulStone = soulReward is { SoulCaptureSettled: true }
                ? soulReward.CapturedSoulStone
                : await SoulCaptureHandler.FightEndedAsync(session, fight, won);

            // And a wanted criminal, for whoever is after him.
            await WantedHandler.FightEndedAsync(stream, fight, won);

            // And the alterations a beaten monster leaves: the feathers of Lord Crow's library.
            await Managers.FightWinAlterations.FightEndedAsync(session, fight, won);

            // And this is where it is applied. On the wire it does NOT travel broken down: the
            // percentage only exists inside the placement's ldd, and the final figure arrives with
            // the bonus already added. The 68 jyg of the captures were reviewed and there is no slot
            // where a breakdown fits, so it is the server that has to apply it before sending the number.
            // Without the summons. The sum went over the WHOLE opposing side, and a summon goes into
            // it with its level set: a monster that summons was paying kamas for creatures it made
            // itself during the fight. Experience did not notice because a summon carries no
            // XpReward, but kamas did.
            // In a challenge nothing is won: no experience, no kamas, no items. Without this, the
            // winner collected kamas for the rival's level as if he were a monster.
            var quePagan = fight.Reglas.ReparteBotin
                ? fight.Rojo.Where(m => !m.EsInvocado).ToList()
                : new List<Fighter>();
            // The experience is only ever the planned share: a defeat pays none.
            long xpGained = 0;
            long kamas = won ? ServerSettings.WithBonus(ConElExtra(quePagan.Sum(m => 10L + (m.Level * 5L)), extraDeRetos),
                                                        ServerSettings.Current.KamasBonusPercent) : 0;
            var caidos = new List<PlayerItem>();
            Dictionary<int, int> loot;

            // The stacks he already had, before the loot lands: a drop onto one of them is told to
            // the client as the stack's new total (ivj), not as an item arrived (iua).
            var yaLasTenia = DatabaseManager.LoadInventory(GameState.CharacterId).Select(i => i.Uid).ToHashSet();

            // His share, when the fight was planned for all its winners (FightRewards): the same
            // numbers his partners see in their end screen. Only winners are planned, and the one
            // loser who is: the dreamer who falls at the Fin du rêve after its minimum of waves.
            var suyo = RewardOf(fight, GameState.CharacterId);
            if (suyo != null)
            {
                xpGained = suyo.Xp;
                kamas = suyo.Kamas;
                loot = suyo.Loot;
                EntregarBotin(Managers.GuildRaidManager.ForTheBag(GameState.CharacterId, loot), out caidos, suyo.Perfect);
            }
            else
            {
                loot = won && fight.Reglas != FightRules.GigalodonEscape
                    ? RollFightLoot(fight, ChallengeHandler.BonusFor(session.State, extraDeRetos).Drop, out caidos) : new Dictionary<int, int>();
            }

            // Pay the exact double stake outside challenge and server multipliers.
            kamas += fight.SettleStake(GameState.CharacterId, won);

            // The capture was already given with its own effects; count it without granting it again.
            if (capturedSoulStone is { } soulStone)
                loot[soulStone] = loot.GetValueOrDefault(soulStone) + 1;

            NpcHarvests.FightEnded(session, fight.FightId, won, caidos.Select(item => item.ItemId));

            // And the quests that asked for defeating something: this is where it is known that it
            // really fell, and the client is not trusted on that. After the loot, not before: the
            // client's drop rows of a quest's monster want its objective still to do -- Vantarde's
            // note «Qo>8687&Qo<8688», the reliquaries of 1696 «Qo>10560&Qo<10561» --, and ticked
            // first, the very fight that does it never let them fall.
            await QuestWatcher.FightEndedAsync(session, fight, won);

            // An item a quest asks to obtain on a map closes its objective when it drops there, as
            // a gathered one does: the three P'Koutoulou of «Fhtagn» (1765), 30 % each off the
            // klutist of their own map, tick only the fight that lets one fall.
            // The binding names the roleplay map, not the arena the fight is played on.
            long dropMap = fight.RoleplayMapId != 0 ? fight.RoleplayMapId : session.State.MapId;
            foreach (var (item, count) in loot)
                await Managers.Quests.OnGatheredAsync(session, item, dropMap, count);

            // The koliseo pays ITS OWN, planned with the rest (PlanKoliseo): there are no monsters in
            // front to get experience, kamas or a loot table from, the koliseo pays for winning, and
            // it is kolichas and vitorichas. The loser gets nothing, not even experience -- in the
            // capture's jyg his block goes WITHOUT the won field, not with a zero --.
            if (won && fight.Reglas.PagaElKoliseo && suyo != null)
            {
                Program.LogDebug($"[Koliseo] Victory: {kamas} kamas, " +
                                 $"{suyo.Loot.GetValueOrDefault(Managers.KoliseoRewards.Kolicha)} kolicha(s), " +
                                 $"{suyo.Loot.GetValueOrDefault(Managers.KoliseoRewards.Vitoricha)} vitoricha(s) and " +
                                 $"{xpGained} experience.");
            }

            if (extraDeRetos > 0)
            {
                Program.LogDebug($"[Challenges] Challenge bonus {extraDeRetos}% for {session.State.ChallengeReward}: " +
                                 $"{xpGained} experience and {kamas} kamas.");
            }

            if (xpGained > 0)
            {
                GameState.Experience += xpGained;
                int newLevel = ExperienceTable.LevelForXp(GameState.Experience);
                if (newLevel > GameState.CharacterLevel)
                {
                    // Five characteristic points per level, as in TotalCapitalForLevel, but only up to 200.
                    // From there up the table keeps counting -- 201 is Omega 1, and the capture's 354 is a
                    // 200 with Omega 154 -- and what each Omega gives is not measured, so the level goes up
                    // and nothing is handed out. Rather than make it up, nothing.
                    int upToTwoHundred = Math.Max(0, Math.Min(newLevel, MaxLevelWithPoints)
                                                     - Math.Min(GameState.CharacterLevel, MaxLevelWithPoints));
                    if (upToTwoHundred > 0) GameState.CharacterRemainingPoints += upToTwoHundred * 5;
                    Program.LogDebug($"[Fight] Level up! {GameState.CharacterLevel} -> {newLevel} " +
                                     $"(+{upToTwoHundred * 5} points).");
                    int bonusBefore = Managers.CombatExperience.BonusPercent(session.State);
                    GameState.CharacterLevel = newLevel;

                    // And the window, which is what the player expects to see on levelling up.
                    await session.SendAsync(new Game.CharacterLevelUpEvent(newLevel));
                    await Managers.SecondaryCharacters.LevelChangedAsync(session, bonusBefore);

                    // And what the new level opens, in the book and on the bar.
                    await SpellHandler.SendSpellsAndBarAsync(SessionContext.Current);
                }
            }
            if (kamas > 0)
            {
                GameState.Kamas += kamas;
                Managers.CharacterStatistics.Add(GameState.CharacterId, Managers.CharacterStatistics.FightKamas, kamas);
            }
            if (xpGained > 0 || kamas > 0 || loot.Count > 0) DatabaseManager.SaveCurrentCharacter();
            // And as much for the lineage a Beliade follows: "c'est la lignée active au moment du combat
            // remporté qui obtient de l'expérience" (Dofus pour les noobs).
            var lineage = won ? await LineageHandler.EarnAsync(session, xpGained) : null;

            var spoils = new Network.FightProtocol.Spoils { Kamas = kamas };
            foreach (var kv in loot) spoils.Items.Add((kv.Value, kv.Key));

            // Who won goes in absolute terms -- blue or red -- and not «me or the other»: the list is
            // the same for both clients and each looks for himself inside. It went with «won», which
            // is the watcher's, so in a challenge the loser received the list with the winners
            // swapped around.
            // People and monsters, not summons: the real jyg of the Tymobot fight lists the
            // Rogue and the four monsters, and none of the eight bombs and bots he put out.
            long yo = GameState.CharacterId;
            var results = EndScreenOf(fight, azulGana, yo, xpGained, spoils, gane);
            if (lineage != null && results.Find(r => r.Fighter == yo) is { } mine) mine.Lineage = lineage;

            int duration = (int)Math.Max(0, (DateTime.UtcNow - fight.StartedAt).TotalMilliseconds);
            ActivityJournal.Current.Write("fight.ended", SessionContext.Current.AccountId,
                GameState.CharacterId,
                new
                {
                    fightId = fight.FightId,
                    won,
                    durationMs = duration,
                    xp = xpGained,
                    kamas,
                    itemKinds = loot.Count,
                    itemQuantity = loot.Sum(item => item.Value),
                });

            await GiveMasterWeaponBackAsync(session);
            await session.SendAsync(new Game.CharacterExperienceGainEvent(0));
            await session.SendAsync(new Game.FightEndEvent(null,
                results.Select(FightSettlementMessages.Row).Concat(CollectorRows(fight)).ToArray(), [], duration, 0, null, -1));

            // His own numbers, and nobody else's: "kuf jyg jxo" in every capture.
            await session.SendAsync(FightSettlementMessages.Statistics(yo, TeamIdentity(fight.EquipoDe(yo)),
                fight.StatisticsOf(yo), EnemigosCaidos(fight, yo)));

            // AND NOW THE CLIENT IS TOLD IT HAS THEM.
            //
            // This was entirely missing, and it is the reason the loot was stored fine and seen
            // nowhere: the end-of-fight screen drew it -- the jyg -- but nobody told the client that
            // those items had gone into the inventory, so they did not appear until the next login.
            // With the Jondo Coin it was plain as day: 73 units in the database and none in the bag.
            //
            // The real server sends one iua per item. Measured in the jalató dungeon: four 17-byte
            // iua with f3{f1:63, f5{gid, quantity, uid}}. 63 is the bag.
            //
            // But only for a stack that is new. The client ADDS an iua's quantity to a stack of the
            // same uid it already shows, so an iua carrying the total made the bag grow by its
            // whole size on every fight: six jalamut blood samples in the database showed as nine
            // (1, then +2, then +6), 464 Jondo Coin as 4,241, until the next login read them again.
            // A stack that was already there gets its new total, the ivj, as gathering sends it.
            foreach (var pieza in caidos)
            {
                if (yaLasTenia.Contains(pieza.Uid))
                {
                    await session.SendAsync(new Game.ObjectQuantityEvent(Game.ObjectOrigin.OriginUndefined, new(checked((int)pieza.Uid), pieza.Quantity), []));
                    continue;
                }
                await session.SendAsync(new Game.ObjectAddedEvent(Game.ObjectOrigin.OriginUndefined,
                    InventoryMessages.FromCatalogue.InventoryItem(session.State.EquipmentItems[pieza.Uid])));
            }

            // The alterations and the bonus slots, one fight on: the whole list with the counts
            // brought down (lzp), the slots' items (iuj, or ium when spent), and the lzo with its
            // «Has perdido la alteración» for each spent -- the larva race's order, before the kub.
            await AlterationHandler.AfterFightAsync(SessionContext.Current, gane);

            // Mulic's loan (Brakmar 32) lasts one fight, including a defeat.
            // Only the equipped copy breaks. A spare in the bag must survive.
            if (Managers.Equipment.InSlot(session, 1) is { Template: 2361 } bow &&
                DatabaseManager.DestroyCharacterItem(session.CharacterId, bow.Uid, 1))
            {
                Managers.Equipment.Remove(session, bow.Uid, 1);
                await session.SendAsync(new Game.ObjectDeletedEvent(checked((int)bow.Uid)));
            }

            Program.LogDebug($"[Fight] Share: {xpGained} experience (total {GameState.Experience}, " +
                             $"level {GameState.CharacterLevel}), {kamas} kamas and {loot.Count} kind(s) of item.");

            // What losing costs, against monsters (FightDefeat.cs): the energy, half the life, and
            // the saved Zaap to use if there is no more specific destination. Apply the penalties
            // before the kub, which shows the energy and life.
            // And a win in the same fights keeps the life it ended with (1 for a fallen winner);
            // the fights that cost nothing to lose -- challenge, koliseo, dream -- give it back whole.
            var defeat = !gane && DefeatCostsIn(fight) ? ApplyDefeat(fight.RoleplayMapId) : null;
            if (gane && DefeatCostsIn(fight)) ApplyVictory(fight);
            else if (defeat == null) Managers.RestingLife.Clear(GameState.CharacterId);

            // The character's sheet again, otherwise the client keeps the FIGHT one on returning
            // to the map: it came out with the action points left at the end -- four -- and with
            // the fighter's life.
            //
            // And it goes through opcode kub, which is this version's sheet. It used to be sent
            // through "kri", and that does not exist: zero appearances in the 295 captures of all
            // the folders, against 672 of kub. So the packet went out from here and the client
            // never picked it up, and that is why the previous fix changed nothing.
            await CharacteristicsMessages.Live.SendAsync(SessionContext.Current);

            // "Has perdido 2000 puntos de energía.", right behind that kub in the Pandala and
            // Dopeul defeats. With nothing lost -- the gauge already at its last point -- there is
            // no capture, and nothing is said.
            if (defeat != null && defeat.EnergyLost > 0 && !EpicMode.IsDead(GameState.CharacterId))
            {
                await session.SendAsync(new Game.TextInformationEvent(Game.TextInformationType.TextInformationMessage,
                    InfoMessages.EnergyLost, [defeat.EnergyLost.ToString()]));
            }

            // The group just killed disappears from the map, and another comes out in its place.
            //
            // This was written in SendFightEnd, which nobody calls: its three callers hang from
            // methods that in turn nobody calls. The ending that really runs is this one, and it
            // did not delete the group. In the log it is clear: twelve fights won and ZERO
            // «removed from map» lines, and the same group starting three fights in a row within
            // the same run. So on returning to the map the dead group was still drawn, with its
            // same id, and could be attacked again: infinite experience, kamas and loot from the
            // same group.
            // ONCE per fight, by the first of its people: each of them runs this end in his own
            // context, and with a party on the side every one of them removed the group and put a
            // new one in its place.
            if (won && fight.Reglas.BorraElGrupoAlGanar && SettlesTheGroup(fight))
            {
                long muerto = GameState.CurrentFightMobId != 0
                    ? GameState.CurrentFightMobId
                    : fight.DefenderLeaderId;
                var gateGroup = MobSpawnManager.GetMobGroupById(muerto);
                bool retreating = MobSpawnManager.RemoveDefeatedGroup(fight.RoleplayMapId, muerto,
                    fight.Rojo.Where(m => m.IsMonster && m.BeatenAsGroupMember && !m.IsAlive).Select(m => m.MonsterId));
                bool gateOwnsRespawn = await Managers.VictoryRespawnGates.TryOpenAsync(fight, won, gateGroup);
                Program.LogDebug($"[Fight] Group #{muerto} disappears from map {fight.RoleplayMapId}.");

                // In a dream room it is NOT replaced: the room is cleared and stays cleared, which
                // is what makes advancing mean something. Replacing it would leave the player fighting
                // the same room forever.
                // Nor on a guild raid's floor: inside a raid what is beaten stays beaten (the guides),
                // and the floors stand again only when the next raid starts.
                // Nor on a map a quest asks to clear (the barracks piano of 1912): a group put back
                // at once kept it full forever. It stays empty a while once its last group falls.
                bool toClear = Managers.Quests.Bindings.OnMap(fight.RoleplayMapId).Any(b => b.MapCleared)
                    || Managers.NpcWanderers.ToClear(fight.RoleplayMapId, session.CharacterId);
                if (toClear) MobSpawnManager.LeaveClearedFor(fight.RoleplayMapId, TimeSpan.FromMinutes(10));
                else if (!retreating && !gateOwnsRespawn && !DreamHandler.SalaLimpiada(session.CharacterId, muerto, fight.RoleplayMapId)
                    && !Managers.GuildRaidManager.IsRaidMap(fight.RoleplayMapId))
                {
                    // A dungeon room comes back as itself -- its eight, its boss -- and not as a
                    // random group of the subarea, which could have the boss in it.
                    // And one written by hand comes back as itself (the tutorial's puch).
                    var repuesto = MobSpawnManager.RestoreWritten(fight.RoleplayMapId, muerto)
                        ?? (DungeonManager.IsRoom(fight.RoleplayMapId)
                            ? MobSpawnManager.RecomposeDungeonRoom(fight.RoleplayMapId)
                            : MobSpawnManager.RespawnOneGroup(fight.RoleplayMapId));
                    if (repuesto != null)
                    {
                        Replaced(fight, repuesto);
                        Program.LogDebug($"[Fight] Group #{repuesto.MobId} put back on cell " +
                                         $"{repuesto.CellId} with {repuesto.Members.Count} member(s).");
                    }
                }
            }
            GameState.CurrentFightMobId = 0;

            // And the NPC who only comes out once the monsters of his map are beaten (wanderers.json):
            // everybody who won carries his own mark of it.
            if (won)
                foreach (int mark in Managers.NpcWanderers.Won(fight.RoleplayMapId, session.CharacterId,
                             fight.Rojo.Where(m => m.IsMonster && !m.EsInvocado && !m.IsAlive).Select(m => m.MonsterId)))
                    if (Network.SessionContext.State.ElementsUsed.Add(mark))
                        DatabaseManager.RememberElement(GameState.CharacterId, mark);

            // And back to the map he left from, since the arena one is an instance.
            long back = Network.SessionContext.State.RoleplayMapId != 0
                ? Network.SessionContext.State.RoleplayMapId
                : fight.RoleplayMapId;
            LeaveFight(session);

            long dungeonEntrance = 0;
            if (fight.Reglas.AvanzaDeSala && (won || defeat != null))
                dungeonEntrance = DungeonHandler.RecordFightProgress(session.CharacterId, fight.RoleplayMapId, won);

            // A loser returns to the dungeon entrance or the saved Zaap. LeaveFight has restored
            // the combat's roleplay map, so set the destination here before sending the new map.
            if (defeat != null
                && !Managers.Jail.IsJailed(Network.SessionContext.State.CharacterId)
                && !ConquestHandler.StaysAsTomb(fight, Network.SessionContext.State.CharacterId))
            {
                bool atDungeon = dungeonEntrance != 0 && MapManager.GetMapInfo(dungeonEntrance) != null;
                long destination = atDungeon ? dungeonEntrance : defeat.SavePointMap;
                if (MapManager.GetMapInfo(destination) != null)
                {
                    back = destination;
                    Network.SessionContext.State.MapId = destination;
                    Network.SessionContext.State.CellId = atDungeon
                        ? MapManager.GetNearestWalkableCell(destination, TeleportHandler.MapCentre)
                        : defeat.SavePointCell;
                    DatabaseManager.SaveCurrentCharacter();
                }
            }

            // A defeat the quest scripts: the cell he is thrown into, not his save point.
            if (!alliesAlive && fight.LoseMapId != 0 && MapManager.GetMapInfo(fight.LoseMapId) != null)
            {
                back = fight.LoseMapId;
                Network.SessionContext.State.MapId = fight.LoseMapId;
                Network.SessionContext.State.CellId = MapManager.GetNearestWalkableCell(fight.LoseMapId,
                    fight.LoseCellId != 0 ? fight.LoseCellId : TeleportHandler.MapCentre);
                DatabaseManager.SaveCurrentCharacter();
            }

            // Lost inside the Gigalodón: back to the top of the abyss, without the treasures he
            // carried, rather than to his save point (the guides).
            if (defeat != null)
            {
                long top = await Managers.GuildRaidManager.DefeatedAsync(stream, GameState.CharacterId, fight.RoleplayMapId);
                if (top > 0 && MapManager.GetMapInfo(top) != null)
                {
                    back = top;
                    Network.SessionContext.State.MapId = top;
                    Network.SessionContext.State.CellId = MapManager.GetNearestWalkableCell(top, TeleportHandler.MapCentre);
                    DatabaseManager.SaveCurrentCharacter();
                }
            }

            // An NPC's fight that is won somewhere else: the trap room whose floor gave way. Decided
            // here, before the jru names the map, for the same reason as a dungeon's below.
            if (alliesAlive && fight.WinMapId != 0 && (fight.WinMapId != back || fight.WinCellId > 0) &&
                MapManager.GetMapInfo(fight.WinMapId) != null)
            {
                back = fight.WinMapId;
                Network.SessionContext.State.MapId = fight.WinMapId;
                Network.SessionContext.State.CellId = MapManager.GetNearestWalkableCell(fight.WinMapId,
                    fight.WinCellId != 0 ? fight.WinCellId : TeleportHandler.MapCentre);
                DatabaseManager.SaveCurrentCharacter();
            }

            // And what the quest tells of the end: the sacrifice's own words, or the win's.
            int endMessage = !alliesAlive ? 0 : fight.Sacrificed ? fight.SacrificeMessage : fight.WinMessage;
            if (endMessage != 0)
                await session.SendAsync(InfoMessages.Message(endMessage));
            // The ally who died in his place no longer follows him.
            if (alliesAlive && fight.Sacrificed && fight.SacrificeTakes != 0)
                await Managers.QuestFollowers.TakeAsync(stream, fight.SacrificeTakes, 1);

            // Was the fight inside a dungeon? Winning moves to the next room, its post-boss room,
            // or outside. It is decided HERE and not after this is over, because the jru below
            // already names a map and the client answers that one: a later teleport would be eaten
            // by the kkr that comes back.
            //
            // Both things have to be touched, `back` and the state, because `back` was read before
            // LeaveFight() wiped the roleplay map. Changing only one leaves the client loading a
            // map and the server believing it is on another.
            if (alliesAlive && fight.Reglas.AvanzaDeSala)
            {
                var (enLaMazmorra, casillaDeLlegada) = DungeonHandler.AfterAWinIn(session.CharacterId, back);
                if (enLaMazmorra != 0 && enLaMazmorra != back &&
                    MapManager.GetMapInfo(enLaMazmorra) != null)
                {
                    back = enLaMazmorra;
                    Network.SessionContext.State.MapId = enLaMazmorra;
                    Network.SessionContext.State.CellId =
                        MapManager.GetNearestWalkableCell(enLaMazmorra, casillaDeLlegada);
                    DatabaseManager.SaveCurrentCharacter();
                }
            }

            // A fight in a dream's room decides the dream: won at its end, lost without an arena.
            // Decided here, before the jru below names the map, for the same reason as a dungeon.
            var (fueraDelSueno, casillaFuera, avisoDelSueno, suenoAcabado, resultadoDelSueno) = DreamHandler.AfterTheFight(session, fight, alliesAlive);
            if (fueraDelSueno != 0 && fueraDelSueno != back && MapManager.GetMapInfo(fueraDelSueno) != null)
            {
                back = fueraDelSueno;
                Network.SessionContext.State.MapId = fueraDelSueno;
                Network.SessionContext.State.CellId = casillaFuera > 0
                    ? casillaFuera
                    : MapManager.GetNearestWalkableCell(fueraDelSueno, TeleportHandler.MapCentre);
                DatabaseManager.SaveCurrentCharacter();
            }

            // If this was a dream room, the state has changed -- the room is done and the points
            // went up -- and it has to be said before reloading the map, or the window will keep
            // showing the old ones until the room changes. Only then: any other
            // fight, with a dream left to be continued, put the dream's interface on the world.
            if (Managers.Dreams.IsDreamMap(fight.RoleplayMapId) && !suenoAcabado)
                await DreamHandler.RefrescarEstadoAsync(session);
            if (suenoAcabado)
            {
                await session.SendAsync(new Jondo.Unity.Protocol.Game.InfiniteDreamClearEvent());
                DreamHandler.MarkLeft(session.CharacterId);
            }
            if (avisoDelSueno != null)
                await session.SendAsync(new Game.TextInformationEvent(Game.TextInformationType.TextInformationMessage,
                    InfoMessages.FreeText, [avisoDelSueno]));
            // And the dream's result window, with its code to copy.
            if (resultadoDelSueno != null) await session.SendAsync(resultadoDelSueno);

            await session.SendAsync(new Game.ContextDestroyEvent());
            await session.SendAsync(new Game.ContextCreationEvent(Game.GameContext.RolePlay));

            // Regeneration begins again, right behind the roleplay context: "kml kmp ktz" in all
            // 143 captures of it. The world entry replays the captured one; here it is built.
            await session.SendAsync(new Game.LifePointsRegenBeginEvent(ConnectionProtocol.RegenerationRateNow()));
            Network.SessionContext.State.RegenerationStartedUtc = DateTime.UtcNow;

            await session.SendAsync(new Game.MapCurrentEvent(back));
            await session.SendAsync(ServerTimeMessages.Snapshot());
            await Network.EntryEnvironmentMessages.SendDiscoveredAsync(Network.SessionContext.Current, back);

            Program.LogDebug($"[Fight] Fight #{fight.FightId} is over: " +
                             $"{(alliesAlive ? "victory" : "defeat")}. Back to map {back}.");
        }

        /// <summary>What casting something costs when it is not known: a spell's ordinary cost.</summary>
        private const int DefaultCastCost = 3;

        /// <summary>
        /// The last level that hands out characteristic points. The client's table goes up to 1889,
        /// but from 201 on that is Omega: the capture's 354 is a level 200 with Omega 154.
        /// </summary>
        private const int MaxLevelWithPoints = CharacteristicRules.MaxLevelWithStats;

        /// <summary>What a spell costs and what limits it, all from the same row.</summary>
        public readonly record struct LimitesDelHechizo(
            int Cost, int LevelId, int Grade,
            int PorTurno, int PorObjetivo, int Intervalo, int EsperaInicial,
            int CriticoPropio, int AlcanceMinimo = 0, int AlcanceMaximo = 0,
            bool NeedFreeCell = false, bool NeedTakenCell = false, int Flags = 0,
            int GlobalCooldown = 0);

        /// <summary>
        /// The casting limits, which come from the same SpellLevels columns the cost comes from:
        ///
        ///   MaxCastPerTurn     how many times per turn          MaxCastPerTarget  and per target
        ///   MinCastInterval    rounds until it can be repeated  InitialCooldown   the starting wait
        ///
        /// The GRADE matters and that is why it goes into the key: Paso de Cacería goes from three
        /// rounds of interval at its grade one to two at grades two and three, and with the cache keyed
        /// only by spell the first character to cast set the number for all the others.
        /// </summary>
        private static LimitesDelHechizo LimitesDe(int spellId, int level)
        {
            if (spellId == 0) return new LimitesDelHechizo(DefaultCastCost, 0, 1, 0, 0, 0, 0, 0);

            int nivel = Math.Max(1, level);
            if (_grades.TryGetValue((spellId, nivel), out var conocido)) return conocido;

            var salida = new LimitesDelHechizo(0, 0, 1, 0, 0, 0, 0, 0);
            try
            {
                using var connection = new Microsoft.Data.Sqlite.SqliteConnection(
                    DatabaseManager.WorldConnectionString);
                connection.Open();

                var command = connection.CreateCommand();
                command.CommandText =
                    "SELECT APCost, Id, Grade, MaxCastPerTurn, MaxCastPerTarget, " +
                    "MinCastInterval, InitialCooldown, CriticalHitProbability, " +
                    "MinRange, MaxRange, NeedFreeCell, NeedTakenCell, Flags, GlobalCooldown FROM SpellLevels " +
                    "WHERE SpellId = $id AND MinPlayerLevel <= $lvl ORDER BY Grade DESC LIMIT 1;";
                command.Parameters.AddWithValue("$id", spellId);
                command.Parameters.AddWithValue("$lvl", nivel);

                using var reader = command.ExecuteReader();
                if (reader.Read())
                {
                    salida = new LimitesDelHechizo(
                        (int)reader.GetInt64(0), (int)reader.GetInt64(1), (int)reader.GetInt64(2),
                        reader.IsDBNull(3) ? 0 : (int)reader.GetInt64(3),
                        reader.IsDBNull(4) ? 0 : (int)reader.GetInt64(4),
                        reader.IsDBNull(5) ? 0 : (int)reader.GetInt64(5),
                        reader.IsDBNull(6) ? 0 : (int)reader.GetInt64(6),
                        reader.IsDBNull(7) ? 0 : (int)reader.GetInt64(7),
                        reader.IsDBNull(8) ? 0 : (int)reader.GetInt64(8),
                        reader.IsDBNull(9) ? 0 : (int)reader.GetInt64(9),
                        !reader.IsDBNull(10) && reader.GetInt64(10) != 0,
                        !reader.IsDBNull(11) && reader.GetInt64(11) != 0,
                        reader.IsDBNull(12) ? 0 : (int)reader.GetInt64(12),
                        reader.IsDBNull(13) ? 0 : (int)reader.GetInt64(13));
                }
            }
            catch (Exception ex)
            {
                // There was a silent catch here. The interval columns are not in the emulator's CREATE
                // TABLE, so a regenerated database would lose them and every spell would start costing
                // three action points without anybody noticing.
                Program.LogDebug($"[Fight] Could not read the limits of spell {spellId} " +
                                 $"for level {nivel}: {ex.Message}");
            }

            _grades[(spellId, nivel)] = salida;
            return salida;
        }

        /// <summary>Exact hidden-spell grade used by chained cast animations.</summary>
        internal static LimitesDelHechizo LimitesDeGrado(int spellId, int grade)
        {
            int exactGrade = Math.Max(1, grade);
            var cacheKey = (spellId, -exactGrade);
            if (_grades.TryGetValue(cacheKey, out var known)) return known;

            var result = new LimitesDelHechizo(0, 0, exactGrade, 0, 0, 0, 0, 0);
            try
            {
                using var connection = new Microsoft.Data.Sqlite.SqliteConnection(
                    DatabaseManager.WorldConnectionString);
                connection.Open();

                var command = connection.CreateCommand();
                command.CommandText =
                    "SELECT APCost, Id, Grade, MaxCastPerTurn, MaxCastPerTarget, " +
                    "MinCastInterval, InitialCooldown, CriticalHitProbability, " +
                    "MinRange, MaxRange, NeedFreeCell, NeedTakenCell, Flags, GlobalCooldown FROM SpellLevels " +
                    "WHERE SpellId = $id AND Grade = $grade LIMIT 1;";
                command.Parameters.AddWithValue("$id", spellId);
                command.Parameters.AddWithValue("$grade", exactGrade);

                using var reader = command.ExecuteReader();
                if (reader.Read())
                {
                    result = new LimitesDelHechizo(
                        (int)reader.GetInt64(0), (int)reader.GetInt64(1), (int)reader.GetInt64(2),
                        reader.IsDBNull(3) ? 0 : (int)reader.GetInt64(3),
                        reader.IsDBNull(4) ? 0 : (int)reader.GetInt64(4),
                        reader.IsDBNull(5) ? 0 : (int)reader.GetInt64(5),
                        reader.IsDBNull(6) ? 0 : (int)reader.GetInt64(6),
                        reader.IsDBNull(7) ? 0 : (int)reader.GetInt64(7),
                        reader.IsDBNull(8) ? 0 : (int)reader.GetInt64(8),
                        reader.IsDBNull(9) ? 0 : (int)reader.GetInt64(9),
                        !reader.IsDBNull(10) && reader.GetInt64(10) != 0,
                        !reader.IsDBNull(11) && reader.GetInt64(11) != 0,
                        reader.IsDBNull(12) ? 0 : (int)reader.GetInt64(12),
                        reader.IsDBNull(13) ? 0 : (int)reader.GetInt64(13));
                }
            }
            catch (Exception ex)
            {
                Program.LogDebug($"[Fight] Could not read exact grade {exactGrade} of spell " +
                                 $"{spellId}: {ex.Message}");
            }

            _grades[cacheKey] = result;
            return result;
        }

        /// <summary>
        /// Each spell's limits per grade, already read.
        ///
        /// It was a normal Dictionary, and several sessions write to it at once: two fights casting
        /// different spells at the same instant can catch the dictionary halfway through resizing, and
        /// that does not give an exception -- it gives an infinite loop inside the Dictionary itself, with
        /// the thread eating a whole core forever --. It is the nastiest concurrency failure there is in
        /// .NET because it leaves no trace: no exception, no log, just a server getting worse and worse.
        /// </summary>
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<(int Hechizo, int Nivel), LimitesDelHechizo> _grades
            = new System.Collections.Concurrent.ConcurrentDictionary<(int, int), LimitesDelHechizo>();

        /// <summary>
        /// Whether a fighter keeps what he leaves of his turns: a character does. In the captures
        /// only a character's jyt carries an f1; monsters, summons and a JondoBot play theirs at once.
        /// </summary>
        internal static bool KeepsTurnTime(Fighter fighter)
            => fighter != null && !fighter.IsMonster && !fighter.EsInvocado && !fighter.IsBot;

        /// <summary>The turn the test harness gets: an hour, in tenths.</summary>
        internal const int HarnessTurnDeciseconds = 36000;

        /// <summary>
        /// How long a fighter's turn lasts, in tenths, before what he kept of his last one.
        /// </summary>
        /// <remarks>
        /// The captures of the real game: a summon 150, a monster 290, a character 300 to 430
        /// (40 s here at least, <see cref="Network.FightProtocol.PlayerTurnDeciseconds"/>, or more
        /// by <see cref="NormalPlayerTurnDeciseconds"/>) and 900 in a dream. Explicit fight rules
        /// (a dream's 900, the tutorial's 6000) take precedence over the character's allowance.
        /// The group fought can set the character's (<see cref="FightInstance.PlayerTurn"/>): the
        /// guided tutorial's Puch celestial gives 6000.
        ///
        /// <paramref name="harness"/> is a server started for the test harness (JONDO_TEST_KEY):
        /// a player's turn, and a summon its owner plays, wait an hour there. The harness looks,
        /// thinks and clicks far slower than a person and tries a whole class in one turn
        /// (ControlApiTest.cs): ten minutes ran out on the slower classes, the client put up its
        /// «Inactividad» notice, and a turret's or an Osamodas animal's 15 seconds ran out before
        /// it had cast once with it. A server started any other way never takes this branch.
        /// </remarks>
        internal static int TurnDeciseconds(FightInstance fight, Fighter fighter, bool harness)
        {
            if (fighter.EsInvocado)
                return harness && !fighter.PlaysOnItsOwn && Dueno(fight, fighter) != null
                    ? HarnessTurnDeciseconds
                    : ControlledTurnDeciseconds(fighter) ?? Network.FightProtocol.SummonTurnDeciseconds;
            // A monster a character plays by hand (alliesPlayed fights) waits for its driver like a
            // summon does: it fell to the 29 s of a monster nobody plays, and the harness, which
            // plays far slower than that, saw the turn passed on its own from the second round.
            if (harness && fighter.IsPlayedAlly && fighter.DrivenBy != 0) return HarnessTurnDeciseconds;
            if (fighter.IsMonster) return Network.FightProtocol.MonsterTurnDeciseconds;
            if (harness) return HarnessTurnDeciseconds;
            if (fight.PlayerTurn > 0) return fight.PlayerTurn;
            if (fight.Reglas.PlayerTurn > 0) return fight.Reglas.PlayerTurn;
            return NormalPlayerTurnDeciseconds(fight, fighter);
        }

        /// <summary>
        /// A character's own turn in an ordinary fight, the same for every account role: the
        /// official allowance or this server's 40 seconds, whichever is longer.
        /// </summary>
        /// <remarks>
        /// The official allowance is 15 s plus 1 s per AP and MP at fight entry, plus 1 s per 20
        /// levels (at most 10 s, Dofus 3.1), plus 15 s in PvM (Dofus 3.7). It never goes below
        /// <see cref="Network.FightProtocol.PlayerTurnDeciseconds"/>, the turn this server gave
        /// every character before, and never beyond <see cref="Network.FightProtocol.MaxTurnDeciseconds"/>.
        /// </remarks>
        internal static int NormalPlayerTurnDeciseconds(FightInstance fight, Fighter fighter)
        {
            // Clamped to ordinary equipment caps, so a test outfit cannot stretch the clock.
            int ap = Math.Clamp(fighter.MaxAP, 0, 12);
            int mp = Math.Clamp(fighter.MaxMP, 0, 6);
            int levelBonus = Math.Clamp(fighter.Level, 1, 200) / 20;
            int baseSeconds = 15 + ap + mp + levelBonus;
            if (fight.Reglas.EnfrenteHayMonstruos)
                baseSeconds += 15; // the PvM-only increase of Dofus 3.7
            int allowance = Math.Max(baseSeconds * 10, Network.FightProtocol.PlayerTurnDeciseconds);
            return Math.Min(allowance, Network.FightProtocol.MaxTurnDeciseconds);
        }

        /// <summary>
        /// The turn length a live 2883 row gives a controlled entity (its dice are seconds), in tenths;
        /// null when it carries none. Bethel's freed Dagon plays 30 seconds a turn.
        /// </summary>
        internal static int? ControlledTurnDeciseconds(Fighter fighter)
        {
            var row = fighter?.Buffs.Puestos.FirstOrDefault(b => b.EffectId == Jondo.Unity.World.Combat.EffectSupport.EntityTurnDuration
                                                                 && !b.Pendiente && b.Dado > 0);
            return row == null ? null : row.Dado * 10;
        }

        /// <summary>
        /// The player passes the turn (jxy, empty), or his time runs out.
        ///
        ///   jyt   the turn is over
        ///   jto / jxc / jwi   the closing block
        ///   jxh   and on to the next one
        /// </summary>
        internal static async Task PassTurnAsync(GameSession session, FightInstance fight)
        {
            if (fight.State != FightState.Ongoing || fight.FinPendiente != 0) return;
            using var context = SessionContext.Push(session); // Turn-end effects also run for disconnected players.
            var stream = session.Stream;
            // The voter can abandon while the clock is paused. The next turn must not
            // wait for a callback whose owner has already left the fight.
            if (WithdrawalVotes.TryGetValue(fight, out var vote) && vote.Open) vote.Expire();
            // Stopping THIS fight's clock: if the turn is passed by hand it must not fire afterwards.
            PararElReloj(fight);

            var ending = fight.CurrentFighter;
            if (ending == null) return;

            // The end of the turn belongs to the FIGHT, not to whoever presses it: the four frames
            // that follow talk about the fighter who finishes and both have to see them.
            //
            // FIRST the jyt, THEN what the attitudes do at turn end. It was the other way round,
            // and the Tymobot's own death -- its passive's 141 on the TE trigger -- went out
            // before the turn had ended and outside any sequence, and the client left it standing
            // on the board. Measured: "jyt -12" first, then "jto{-12,3} jwe 300 … jwe 103 … jwi".
            // What he keeps of it for his next turn: half of what is left, in the jyt's f1.
            var announced = fight.LastAnnouncedTurn;
            int saved = KeepsTurnTime(ending) && announced.FighterId == ending.Id && announced.Round == fight.RoundNumber
                ? Network.FightProtocol.SavedAfter(announced.RemainingDeciseconds(DateTime.UtcNow), announced.Deciseconds)
                : 0;
            ending.SavedTurnTime = saved;
            await ATodosAsync(fight, new Game.FightTurnEndEvent(saved, ending.Id));

            // Whatever the attitudes have to do at the end of the turn. This is where Amarillo Ocre
            // takes off the "I have been hit" state, so that the next turn checks it clean again.
            if (ending.IncarnatedMonster == 8350) await DofousseProgress.Turn(fight, ending, false);
            await TurnEndHooksAsync(stream, fight, ending);
            if (fight.Reglas is Managers.IvoryTrial trial && trial.Exposed(fight, ending))
                await DefeatAsync(stream, fight, ending, ending);

            // And the turn-end glyphs under him (402). His turn is over by then: what a glyph makes
            // him cast is put outside it and lives through his next turn.
            fight.CloseTheTurn();
            await TurnEndGlyphsAsync(stream, fight, ending);

            // A dimension dungeon's newcomer was invulnerable until this, its first turn, ended.
            await ArrivalShieldEndsAsync(fight, ending);

            // A turn-end effect can be the one that empties a side -- a poison, a Tymobot that
            // was the last of its team -- and then there is no next turn to hand out.
            if (await CheckFightOverAsync(stream, fight)) return;

            // Cooldowns go down one round WHEN their owner's turn ENDS, and the closing jxc already
            // carries them lowered: measured in the Agudeza Absoluta capture, cast in round 8 with
            // interval 4 -- that turn's jxc says 3, round 9's says 2, round 10's one, round 11's zero
            // and it is cast again in round 12 --. Eight plus four, twelve.
            foreach (var hechizo in new List<int>(ending.Recarga.Keys))
            {
                if (ending.Recarga[hechizo] > 0) ending.Recarga[hechizo]--;
            }
            // The position challenges are judged HERE, with the one finishing still where he finished
            // and his MP not restored. It goes before clearing the turn counters, which Versatile uses.
            if (fight.Reglas.HayRetos) await ChallengeWatcher.TurnEndedAsync(fight, ending);

            ending.LanzadosEsteTurno.Clear();
            ending.LanzadosPorObjetivo.Clear();

            await ATodosAsync(fight, new Game.SequenceStartEvent(Game.SequenceType.TurnEnd));
            await ATodosAsync(fight, SpellCooldowns(ending.Id, ending));
            await ATodosAsync(fight, new Game.SequenceEndEvent(fight.SiguienteAccion(), ending.Id));

            // If this one closes the lap, a new round starts and it has to be said: the jxz is what
            // makes the little number of the carousel go up, and without it it stays stuck at 1 forever.
            // By the round itself: an additional turn (4059) may still come at the end of the order.
            int roundBefore = fight.RoundNumber;
            fight.NextTurn();
            bool wasLast = fight.RoundNumber != roundBefore;

            if (wasLast)
            {
                // The round is raised by fight.NextTurn() on going round the order; here it is only
                // announced. A separate static counter used to be raised as well, and they were two
                // different numbers following each other.
                await ATodosAsync(fight, new Game.FightNewRoundEvent(0, fight.RoundNumber));
                Program.LogDebug($"[Fight] Round {fight.RoundNumber} starts.");

                if (fight.State == FightState.Ended)
                {
                    await EndFightAsync(fight);
                    return;
                }

                if (RoyalTombReleased(fight))
                {
                    await SideFallsAsync(stream, fight, players: false);
                    return;
                }
                if (await Coffiot.ResolveAsync(stream, fight)) return;

                // Unpredictable points out another enemy on every global turn.
                await ChallengeWatcher.RoundStartedAsync(fight);

                // A wave whose round has come: Dark Vlad's chafers, three rounds after the first.
                if (fight.TimedWaves.Count > 0 && fight.RoundNumber >= fight.NextWaveRound)
                    await NextTimedWaveAsync(stream, fight);
            }

            if (fight.ProtectedAllyReachedSurvivalTurn())
            {
                Program.LogDebug($"[Fight] Fight #{fight.FightId}: ally {fight.ProtectedAlly} survived to its turn in round {fight.RoundNumber}.");
                await SideFallsAsync(stream, fight, players: false);
                return;
            }

            await AskToConfirmAsync(session, fight);
        }

        public static async Task RefreshPlayerSpellBarAsync(GameSession session)
        {
            var state = session.State;
            if (!state.IsInFight || !Managers.SpellTable.IsLoaded || FightOf(session.CharacterId) == null)
                return;

            var layout = Managers.FightSpellLayout.ForFight(session);
            await session.SendAsync(SpellBar(state.CharacterId, state.CharacterId,
                layout.Spells, layout.Bar, layout.WithWeapon));
            Program.LogDebug($"[FightHandler] Refreshed the in-fight spell bar with " +
                             $"{layout.Spells.Count} spells at level {state.CharacterLevel}.");
        }

        /// <summary>
        /// Builds the joo (movement broadcast) exactly as the official server emits it:
        ///   joo { f1 = fighterId, f2 = &lt;PACKED path&gt;, f5 = final orientation }
        /// Field 2 is a packed repeated int32: the cell varints are concatenated WITHOUT tags.
        /// Writing them as tagged fields (08 xx 08 xx ...) corrupts the path, because the client
        /// reads the 0x08 as just another cell number.
        /// Verified against the capture: f2 = ac03 ab03 b803 c603 ... for [428,427,440,454,...].
        /// </summary>
        public static byte[] BuildJooMovementPacket(long fighterId, List<int> pathCells, int orientation = 3)
        {
            using var packed = new MemoryStream();
            foreach (var c in pathCells)
            {
                ProtoMessage.WriteVarInt(packed, (ulong)c);
            }

            var jooMsg = new ProtoMessage();
            jooMsg.Fields.Add(new ProtoField { FieldNumber = 1, WireType = 0, VarIntValue = fighterId });
            jooMsg.Fields.Add(new ProtoField { FieldNumber = 2, WireType = 2, BytesValue = packed.ToArray() });
            jooMsg.Fields.Add(new ProtoField { FieldNumber = 5, WireType = 0, VarIntValue = orientation });

            return BuildGameNodePacket("type.ankama.com/joo", jooMsg.ToByteArray());
        }

        /// <summary>
        /// Variation of a combat characteristic (AP = 1, MP = 23, health = 19).
        ///
        /// The three fields of the value block are OPTIONAL, and the client tells "present with a
        /// value of zero" apart from "absent". The official capture makes it plain: during the turn
        /// it sends {f2 = -accumulated loss, f4 = maximum, f8 = loss}, but when the points are
        /// restored it sends ONLY {f4 = maximum}. Writing "f2 = 0" is not the same as leaving it
        /// out: the client reads it as "apply a variation of zero" and leaves the counter where it
        /// was. That is why AP/MP stayed at zero when your turn came round again.
        /// </summary>
        public static byte[] BuildJvmPacket(long fighterId, int statId, int accumulatedDelta, int maxStatValue)
        {
            var f8Sub = new ProtoMessage();
            if (accumulatedDelta != 0)
            {
                f8Sub.Fields.Add(new ProtoField { FieldNumber = 2, WireType = 0, VarIntValue = accumulatedDelta });
            }
            f8Sub.Fields.Add(new ProtoField { FieldNumber = 4, WireType = 0, VarIntValue = maxStatValue });
            if (accumulatedDelta != 0)
            {
                f8Sub.Fields.Add(new ProtoField { FieldNumber = 8, WireType = 0, VarIntValue = Math.Abs(accumulatedDelta) });
            }

            var f4Inner = new ProtoMessage();
            f4Inner.Fields.Add(new ProtoField { FieldNumber = 4, WireType = 2, BytesValue = f8Sub.ToByteArray() });
            f4Inner.Fields.Add(new ProtoField { FieldNumber = 5, WireType = 0, VarIntValue = statId });

            var f3Sub = new ProtoMessage();
            f3Sub.Fields.Add(new ProtoField { FieldNumber = 1, WireType = 0, VarIntValue = 2 });
            f3Sub.Fields.Add(new ProtoField { FieldNumber = 4, WireType = 2, BytesValue = f4Inner.ToByteArray() });

            var jvmMsg = new ProtoMessage();
            jvmMsg.Fields.Add(new ProtoField { FieldNumber = 2, WireType = 0, VarIntValue = fighterId });
            jvmMsg.Fields.Add(new ProtoField { FieldNumber = 3, WireType = 2, BytesValue = f3Sub.ToByteArray() });

            return BuildGameNodePacket("type.ankama.com/jvm", jvmMsg.ToByteArray());
        }

        // There used to be a "life variation" jvm here on characteristic 19. It did nothing: the
        // health bar is moved by the damage jtx itself, and 19 is not health. It is removed rather
        // than leaving a made-up message in circulation.

        // The per-turn cast counters used to be two static dictionaries here, and the doc comment
        // that stood in this spot described them as if they were still fields. They now live on the
        // FightInstance -- keyed by caster as well as spell, and emptied in NextTurn -- because as
        // process-wide state keyed by spell alone, two players in two different fights spent each
        // other's casts, and nothing ever cleared them, so after three casts of a spell (summed
        // over every player and every fight since boot) it was refused for everybody until a
        // restart. See FightInstance.CastsThisTurn and CastCounterIsolationTests.
        //
        // The number matters to the client rather than only to us: it reads it out of the cast
        // packet (f7.f5) and compares it against the spell's limit to grey the icon out.

        // There was a second Random here -- _lootRandom -- with no lock, while the other one (_dado)
        // had one. Random is NOT thread-safe: two fights rolling at once do not get the same
        // number, they leave the internal state a mess and from then on it returns ZEROS forever.
        // With the loot that is a server where nothing drops and nobody understands why. It was
        // removed and now both rolls come from the same place, with its lock.

        /// <summary>Raises a quantity by the percentage the challenges have given.</summary>
        private static long ConElExtra(long cuanto, int extra)
            => extra <= 0 ? cuanto : cuanto + cuanto * extra / 100;

        /// <summary>
        /// Rolls the loot of every defeated monster and puts it into the inventory.
        ///
        /// Each monster has its own table in MonsterTemplates.drops, with one probability per
        /// grade. The red piwi chief, for instance, drops a red piwi feather at 100 %, sesame
        /// seeds at 18 % and a pouch of lemons at 3 %.
        ///
        /// Prospecting multiplies a row's chance as the client's tooltips do, from ×1 to ×2.5
        /// (<see cref="DropMultiplier"/>), but for the rows that say it does not.
        /// </summary>
        private static Dictionary<int, int> RollFightLoot(FightInstance fight, int extra,
                                                          out List<PlayerItem> caidos)
        {
            var perfect = new List<Managers.RandomLoot.Drop>();
            var loot = RollLoot(fight, extra, perfect);
            Managers.GuildRaidManager.ShareFightSalt(fight.FightId, new Dictionary<long, Dictionary<int, int>> { [GameState.CharacterId] = loot },
                PayingMonsters(fight).Select(m => m.MonsterId), TirarPorcentaje);
            EntregarBotin(Managers.GuildRaidManager.ForTheBag(GameState.CharacterId, loot), out caidos, perfect);
            return loot;
        }

        /// <summary>
        /// The roll alone, for the player of this session, delivering nothing: what
        /// <see cref="PlanRewards"/> rolls for each winner before anybody is shown the end.
        /// The random loot's perfect pieces, which are in the loot too, are also listed in
        /// <paramref name="perfect"/>, so the delivery gives them their exo. What fell off a row whose
        /// criterion makes it his alone -- a quest's item (<see cref="CriterionBindsToWinner"/>) -- is
        /// also counted in <paramref name="own"/>: kept by the character who earned it.
        /// </summary>
        private static Dictionary<int, int> RollLoot(FightInstance fight, int extra,
                                                     List<Managers.RandomLoot.Drop> perfect = null,
                                                     Dictionary<int, int> own = null)
        {
            var loot = new Dictionary<int, int>();
            void Own(string criterion, int item)
            {
                if (own == null || !CriterionBindsToWinner(criterion, item)) return;
                own.TryGetValue(item, out int had);
                own[item] = had + 1;
            }
            var session = SessionContext.Current;
            var worn = Managers.Equipment.WornTemplates(session);
            bool inDungeon = DungeonManager.IsRoom(fight.RoleplayMapId);
            bool? rollResources = null;
            bool mercenary = inDungeon && MercenaryRewards.Active(session.CharacterId, fight.RoleplayMapId);
            // An open anomaly's zone: its 120 %, on the rows prospecting raises.
            int zoneBonus = AnomalyHandler.ZoneBonusAt(fight.RoleplayMapId);
            // His prospecting, which the client's tooltip applies to the monster's own table.
            double prospecting = DropMultiplier(ProspectingOf(session));
            // The anomaly fragments: where the fight is and the side's elixir (Managers.AnomalyLoot).
            var (inAnomalyRoom, inAnomalyZone) = Managers.AnomalyLoot.WhereFought(fight.RoleplayMapId);
            int sideElixir = inAnomalyRoom || inAnomalyZone ? Managers.AnomalyLoot.SideElixir(fight, GameState.CharacterId) : 0;

            // Loot and experience must count the same original group after a revival.
            foreach (var monster in PayingMonsters(fight))
            {
                if (OsatopiaSeason.Enabled && OsatopiaSeason.IsWild(monster.MonsterId))
                {
                    int item = OsatopiaSeason.Capture(fight,monster,session.CharacterId);
                    if (item != 0)
                    {
                        loot.TryGetValue(item, out var held);
                        loot[item] = held + 1;
                    }
                }
                // The server's coin. It ALWAYS drops, without rolling the die: it is not an item of
                // the monster's table, it is what the fight pays. The quantity comes from the level, in
                // steps of 25 (see Managers.JondoCoin).
                int monedas = Managers.JondoCoin.RewardFor(monster.Level);
                loot.TryGetValue(Managers.JondoCoin.TemplateId, out int llevadas);
                loot[Managers.JondoCoin.TemplateId] = llevadas + monedas;

                // Today's Almanax raises the chances where its day says so (type 16): this monster,
                // this place, what he wears.
                int almanax = Managers.Almanax.BonusPercent(Managers.Almanax.BonusType.MonsterDrops,
                    Managers.Almanax.ForFight(fight.RoleplayMapId, new[] { monster.MonsterId }, worn, inDungeon));
                // And in a dream, the day that says «en los Sueños» (type 34).
                if (Managers.Dreams.IsDreamMap(fight.RoleplayMapId))
                    almanax += Managers.Almanax.BonusPercent(Managers.Almanax.BonusType.DreamDrops, Managers.Almanax.Where.Anywhere);
                double WithAlmanax(double chance) => almanax > 0 ? Math.Min(100.0, chance * (100.0 + almanax) / 100.0) : chance;

                if (OsatopiaSeason.EggsEnabled)
                {
                    foreach (int wrapper in OsatopiaSeason.Eggs(monster.MonsterId))
                    {
                        double chance = OsatopiaSeason.EggPercent(OsatopiaSeason.DoubleEggs(session.CharacterId));
                        chance = AnomalyHandler.WithZoneBonus(Math.Min(100.0,chance*prospecting),zoneBonus);
                        if (extra>0) chance = Math.Min(100.0,chance*(100.0+extra)/100.0);
                        chance = ServerSettings.ChanceWithBonus(WithAlmanax(chance),ServerSettings.Current.DropBonusPercent);
                        if (TirarPorcentaje()>=chance) continue;
                        loot.TryGetValue(wrapper,out int previous);
                        loot[wrapper]=previous+1;
                    }
                }

                // And in a dungeon, now and then a second roll of its tables: «un 20% de probabilidad
                // de generar un segundo botín con todos los monstruos de las mazmorras» (type 35).
                int passes = 1 + Managers.Almanax.ChancesMet(1, Managers.Almanax.BonusPercent(Managers.Almanax.BonusType.SecondLoot,
                    Managers.Almanax.ForFight(fight.RoleplayMapId, new[] { monster.MonsterId }, worn, inDungeon)), Random.Shared);

                // What he holds counts what this fight has already dropped him: «PO!11683» is one,
                // not one a monster.
                int Held(int item) => Managers.Equipment.HowMany(session, item) + (loot.TryGetValue(item, out int rolled) ? rolled : 0);

                // WantedHandler awards this captive when the quest registers the capture.
                // The client's loot tables also list it and would otherwise replace the occupied follower slot.
                int captive = Managers.WantedPosters.ByMonster(monster.MonsterId)?.Follower ?? 0;
                // Claim once per winner, at the first paying monster. Do not suppress
                // the server's own currency, quest hooks or XP on a repeat visit.
                rollResources ??= !inDungeon || Managers.Expeditions.CanRollResources(
                    session.CharacterId, fight.RoleplayMapId, DateTimeOffset.UtcNow);
                var table = rollResources.Value
                    ? DatabaseManager.GetMonsterDrops(monster.MonsterId, monster.GradeIndex)
                    : new List<MonsterDrop>();
                if (OsatopiaSeason.Enabled && OsatopiaSeason.IsWild(monster.MonsterId))
                    table.Clear(); // The event uses one roll against the revealed species.
                foreach (var drop in Enumerable.Repeat(table, passes).SelectMany(t => t))
                {
                    // A quest's item to whoever is on it.
                    if (drop.ObjectId == captive) continue;
                    if (!SeLoLleva(fight, drop.ReceiverCriterion, Held, monster.MonsterId)) continue;

                    // Prospecting first, as the tooltip: «obtention de base» times its multiplier; and
                    // the zone's bonus, another multiplier, where nothing is to modify it either.
                    double chance = drop.NoProspecting ? drop.PercentDrop
                        : AnomalyHandler.WithZoneBonus(Math.Min(100.0, drop.PercentDrop * prospecting), zoneBonus);

                    if (mercenary && !drop.NoProspecting)
                        chance = ServerSettings.ChanceWithBonus(chance, MercenaryRewards.Bonus);
                    // In the loot the bonus raises the PROBABILITY of a drop, not the quantity: it is
                    // one roll per item and per monster, and what the challenge improves is the luck.
                    double probabilidad = extra > 0
                        ? Math.Min(100.0, chance * (100.0 + extra) / 100.0)
                        : chance;
                    probabilidad = ServerSettings.ChanceWithBonus(WithAlmanax(probabilidad), ServerSettings.Current.DropBonusPercent);
                    if (TirarPorcentaje() >= probabilidad) continue;
                    loot.TryGetValue(drop.ObjectId, out int q);
                    loot[drop.ObjectId] = q + 1;
                    Own(drop.ReceiverCriterion, drop.ObjectId);
                }

                // And the GLOBAL table, which is the other one it has and that was not being read. That
                // is where the raids' loot lives: the nine monsters of the Sima carry not a single row
                // in their own table and carry fifty-five in this one -- the salt of the depths and the
                // seven gems --, so without this a raid is a place where nothing drops.
                foreach (var drop in Enumerable.Repeat(DatabaseManager.GetMonsterGlobalDrops(monster.MonsterId), passes).SelectMany(t => t))
                {
                    // The anomaly fragment's row is the client's display of it: rolled below instead.
                    if (drop.ObjectId == Managers.AnomalyLoot.Fragment || drop.ObjectId == captive) continue;
                    // The shared salt roll happens once after the winners' individual loot.
                    if (drop.ObjectId == Jondo.Unity.World.Content.Luminomachine.SaltItem &&
                        GuildRaidManager.SharedSalt36(session.CharacterId)) continue;
                    if (!SeLoLleva(fight, drop.ReceiverCriterion, Held, monster.MonsterId)) continue;

                    double probabilidad = extra > 0
                        ? Math.Min(100.0, drop.PercentDrop * (100.0 + extra) / 100.0)
                        : drop.PercentDrop;
                    probabilidad = ServerSettings.ChanceWithBonus(WithAlmanax(probabilidad), ServerSettings.Current.DropBonusPercent);
                    if (TirarPorcentaje() >= probabilidad) continue;
                    loot.TryGetValue(drop.ObjectId, out int q);
                    loot[drop.ObjectId] = q + 1;
                    Own(drop.ReceiverCriterion, drop.ObjectId);
                }

                // And an anomaly fragment, at its own rate and nothing else's -- no challenge, no
                // Almanax, no bonus --, three at most per fight (Managers.AnomalyLoot).
                double fragment = Managers.AnomalyLoot.FragmentChance(monster.MonsterId, inAnomalyRoom, inAnomalyZone, sideElixir);
                loot.TryGetValue(Managers.AnomalyLoot.Fragment, out int fragments);
                if (fragment > 0 && fragments < Managers.AnomalyLoot.MostPerFight && TirarPorcentaje() < fragment)
                    loot[Managers.AnomalyLoot.Fragment] = fragments + 1;

                // And what any monster drops while a quest asks for it, which no table of the
                // client's carries (content/quests/fight_drops.json): the Lotapes of «Reír a base
                // de palos», caramel to cola, off every creature while the quest is in hand.
                foreach (var drop in Enumerable.Repeat(Managers.QuestFightDrops.All, passes).SelectMany(t => t))
                {
                    if (!drop.From(monster.MonsterId)) continue;
                    if (!SeLoLleva(fight, drop.Criterion, Held, monster.MonsterId)) continue;

                    double probabilidad = extra > 0
                        ? Math.Min(100.0, drop.Percent * (100.0 + extra) / 100.0)
                        : drop.Percent;
                    probabilidad = ServerSettings.ChanceWithBonus(WithAlmanax(probabilidad), ServerSettings.Current.DropBonusPercent);
                    if (TirarPorcentaje() >= probabilidad) continue;
                    loot.TryGetValue(drop.Item, out int q);
                    loot[drop.Item] = q + 1;
                    Own(drop.Criterion, drop.Item);
                }

                // And what every monster of a level band drops (content/fights/level_drops.json): the
                // soul splinters, which no monster table carries. Prospecting raises them like the
                // monster's own table; the rate is read from the monster's level (Managers.LevelDrops).
                foreach (var drop in Enumerable.Repeat(Managers.LevelDrops.For(monster.Level).ToList(), passes).SelectMany(t => t))
                {
                    double chance = AnomalyHandler.WithZoneBonus(Math.Min(100.0, drop.Percent * prospecting), zoneBonus);
                    double probabilidad = extra > 0
                        ? Math.Min(100.0, chance * (100.0 + extra) / 100.0)
                        : chance;
                    probabilidad = ServerSettings.ChanceWithBonus(WithAlmanax(probabilidad), ServerSettings.Current.DropBonusPercent);
                    if (TirarPorcentaje() >= probabilidad) continue;
                    loot.TryGetValue(drop.Item, out int q);
                    loot[drop.Item] = q + 1;
                }

                // And the server's random loot (its settings), which the challenges and the drop
                // bonus make likelier like any other drop: a handful of items around its level.
                if (ServerSettings.Current.RandomLoot)
                {
                    double chance = ServerSettings.Current.RandomLootChancePercent;
                    if (extra > 0) chance = Math.Min(100.0, chance * (100.0 + extra) / 100.0);
                    chance = ServerSettings.ChanceWithBonus(WithAlmanax(chance), ServerSettings.Current.DropBonusPercent);
                    foreach (var drop in Managers.RandomLoot.Roll(monster.Level, chance, Random.Shared))
                    {
                        loot.TryGetValue(drop.Gid, out int q);
                        loot[drop.Gid] = q + 1;
                        if (drop.Exo != 0) perfect?.Add(drop);
                    }
                }
            }

            // The days that give the hunters more of a meat (type 26): the quantity, not the chance.
            foreach (int item in loot.Keys.ToList())
            {
                int more = Managers.Almanax.BonusPercent(Managers.Almanax.BonusType.HunterMeat, Managers.Almanax.Where.Obtaining(item));
                if (more > 0) loot[item] = Managers.Almanax.Raised(loot[item], more, Random.Shared);
            }

            if (OsatopiaSeason.Enabled && PayingMonsters(fight).Any())
                OsatopiaSeason.RollDaily(session, loot, own, Random.Shared);
            NpcHarvests.RollReward(GameState.CharacterId, fight.FightId, loot, own);
            return loot;
        }

        /// <summary>
        /// Whether this player gets a row of the global table, according to the criterion it carries.
        /// </summary>
        /// <remarks>
        /// What is not known does NOT drop, and that is half of why this works. Nearly every monster of
        /// the game carries the anomaly fragments row with the criterion
        /// <c>(HA=50|HS=3383)&amp;Az=1&amp;Pm!28049666</c>, of which we cannot answer a single letter: it
        /// comes out Unknown, it does not drop, and the whole world stays as it was. The raid ones carry
        /// no criterion at all, so they drop.
        /// </remarks>
        /// <remarks>
        /// The raid's letters first (its variables), then the character's (PlayerCriteria: level,
        /// map, items, quests, alterations...), then what only the fight knows: <c>HS</c>, a state the
        /// winner carries in it -- an uchronic elixir's 3383 to 3385 --, and <c>Az</c>, the fight
        /// standing in an anomaly's zone (Anomalies). The anomaly fragments every monster may drop
        /// are «(HA=50|HS=3383)&amp;Az=1&amp;Pm!28049666»: none fell outside a raid, where every
        /// letter was unknown.
        /// </remarks>
        /// <remarks>
        /// One judge for every table a monster drops from -- its own, the global one and the
        /// quests' -- given what he holds (<paramref name="held"/>, with what this fight has already
        /// dropped him), the monster whose table is being judged (<paramref name="monsterId"/>), and the
        /// fight's source (<see cref="FightInstance.SoulStoneFight"/>, for Ms).
        /// The own table asks the fight's letters too: the Purple Dawn champion's temporal loops
        /// drop on «HA=51|HS=3384|HA=52|HS=3385», an elixir's state, which only the fight knows.
        /// </remarks>
        internal static bool SeLoLleva(FightInstance fight, string criterion, Func<int, int> held = null, int monsterId = 0)
        {
            if (string.IsNullOrWhiteSpace(criterion)) return true;
            var raid = Managers.GuildRaidManager.ResolverFor(GameState.CharacterId);
            long mapId = fight.RoleplayMapId != 0 ? fight.RoleplayMapId : GameState.MapId;
            var me = fight.Buscar(GameState.CharacterId);
            var player = Managers.PlayerCriteria.ResolverFor(mapId, held, monsterId,
                playerAlive: me?.IsAlive, soulStoneFight: fight.SoulStoneFight);
            int? sideElixir = null;
            return Jondo.Unity.World.Content.Criterion.Met(criterion, condition =>
            {
                // An uchronic elixir is the side's, its strongest (Managers.AnomalyLoot): a row
                // naming one is met by whoever is on a side that has it, whoever drank it.
                if (Managers.AnomalyLoot.ElixirNamed(condition.Code, (long)condition.Value) is int named
                    && condition.Operator is '=' or '!')
                {
                    sideElixir ??= Managers.AnomalyLoot.SideElixir(fight, GameState.CharacterId);
                    return (sideElixir == named) == (condition.Operator == '=')
                        ? Jondo.Unity.World.Content.Answer.True : Jondo.Unity.World.Content.Answer.False;
                }
                var answer = raid(condition);
                if (answer != Jondo.Unity.World.Content.Answer.Unknown) return answer;
                answer = player(condition);
                if (answer != Jondo.Unity.World.Content.Answer.Unknown) return answer;
                bool? met = condition.Code switch
                {
                    "HS" when me != null => me.Buffs.TieneEstado((int)condition.Value),
                    "Az" => Managers.Anomalies.TryGet(DatabaseManager.SubAreaOfMap(mapId), out _) == (condition.Value != 0),
                    _ => null,
                };
                if (met == null || condition.Operator is not ('=' or '!')) return Jondo.Unity.World.Content.Answer.Unknown;
                return (met.Value == (condition.Operator == '=')) ? Jondo.Unity.World.Content.Answer.True : Jondo.Unity.World.Content.Answer.False;
            });
        }

        /// <summary>
        /// Puts the loot in the inventory and keeps BOTH views up to date.
        /// </summary>
        /// <remarks>
        /// It was inside <see cref="RollFightLoot"/> and comes out of there because the koliseo pays its
        /// own without going through the monsters' tables and needs exactly this. Having two roads that
        /// hand out items and only one refreshing the views is the known way for the loot to be stored
        /// fine in the database and the player not to see it.
        ///
        /// There are two views of the inventory: <c>GameState</c> is the session state's, and the one
        /// InventoryMessages reads to build the ivx is the session's equipment cache. Refreshing only the first
        /// left the second with the old one until the next login -- 73 Jondo Coin in CharacterItems and
        /// not one on screen.
        ///
        /// All at once and not one by one: each AddItemToInventory loaded the whole inventory to see
        /// whether the item was already there, so five different items were five reads.
        /// </remarks>
        private static void EntregarBotin(Dictionary<int, int> loot, out List<PlayerItem> caidos,
                                          IReadOnlyList<Managers.RandomLoot.Drop> perfect = null)
        {
            // What is worn -- equipment, a dofus, a pet, a cosmetic -- drops as pieces of its own,
            // each with its effects rolled as a crafted one is (Forgemagic.Roll), or at its best with
            // an exo for the random loot's perfect pieces. Stacked with no effects, as it went
            // before, a dropped hat carried no characteristics at all. The rest stacks.
            var stacked = new Dictionary<int, int>();
            var pieces = new List<PlayerItem>();
            var exos = perfect?.ToList() ?? new List<Managers.RandomLoot.Drop>();

            // A mutation, a curse, a blessing...: not the bag but its slot, once the character is
            // back on a map (BonusItemHandler.PlacePendingAsync). Put in the bag, Halouine's Zombie,
            // the Malédiction du Ballotin and the Transformation Bouftou d'Halouine stayed there as
            // items, and none of them did anything.
            var toSlots = loot.Keys.Where(gid => Managers.BonusSlots.IsSlotType(DatabaseManager.GetItemTemplateType(gid))).ToList();
            foreach (int gid in toSlots)
            {
                Network.SessionContext.State.PendingSlotItems.Add(gid);
                Program.LogDebug($"[FightHandler] Loot: item {gid} goes to its slot once back on the map.");
            }
            if (toSlots.Count > 0) loot = loot.Where(kv => !toSlots.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);

            foreach (var kv in loot)
            {
                // The turtle brain in 91 and 411 has a five-minute lifetime. The ordinary
                // stack path discards its native receipt date (805), so even a new drop
                // would be rejected by Sbab. Keep that date through a reconnect.
                if (kv.Key == 2354 && DatabaseManager.TryGetItemTemplateEffects(kv.Key, out var dated))
                {
                    for (int n = 0; n < kv.Value; n++)
                    {
                        var brain = DatabaseManager.AddPieceToInventory(GameState.CharacterId, kv.Key, dated);
                        if (brain != null) pieces.Add(brain);
                    }
                    continue;
                }
                var template = Managers.Forgemagic.TemplateOf(kv.Key);
                if (template == null || template.Lines.Count == 0 || !Managers.RandomLoot.IsWorn(template.Type))
                {
                    stacked[kv.Key] = kv.Value;
                    continue;
                }
                for (int n = 0; n < kv.Value; n++)
                {
                    int at = exos.FindIndex(d => d.Gid == kv.Key);
                    int exo = at >= 0 ? exos[at].Exo : 0;
                    if (at >= 0) exos.RemoveAt(at);
                    var effects = Managers.RandomLoot.EffectsOf(template, exo, Random.Shared);
                    var piece = DatabaseManager.AddPieceToInventory(GameState.CharacterId, kv.Key,
                                                                    Managers.Forgemagic.Serialize(effects));
                    if (piece != null) pieces.Add(piece);
                    if (exo != 0)
                        Program.LogDebug($"[FightHandler] Loot: a perfect item {kv.Key} with an exo {exo}.");
                }
            }
            caidos = DatabaseManager.AddItemsToInventory(GameState.CharacterId, stacked);
            caidos.AddRange(pieces);
            // Only what reached the bag: an item the base refused is not «added», and said so.
            var llegaron = caidos.GroupBy(p => p.ItemId).ToDictionary(g => g.Key, g => g.Count());
            foreach (var kv in loot)
            {
                bool llego = stacked.ContainsKey(kv.Key)
                    ? llegaron.ContainsKey(kv.Key)
                    : llegaron.TryGetValue(kv.Key, out int piezas) && piezas >= kv.Value;
                if (llego)
                    Program.LogDebug($"[FightHandler] Loot: item {kv.Key} x{kv.Value} added to the inventory.");
                else
                    Console.WriteLine($"[FightHandler] Loot: item {kv.Key} x{kv.Value} could NOT be put in the inventory " +
                                      $"of {GameState.CharacterId}.");
            }

            if (loot.Count == 0) return;

            var session = SessionContext.Current;
            session.State.SetInventory(DatabaseManager.LoadInventory(session.CharacterId));

            foreach (var pieza in caidos)
            {
                Managers.Equipment.Remove(session, pieza.Uid, int.MaxValue);
                Managers.Equipment.Add(session, pieza.Uid, pieza.ItemId, pieza.Quantity,
                                       Managers.Equipment.Bag, pieza.RawEffects ?? "[]");
            }
        }

    }
}
