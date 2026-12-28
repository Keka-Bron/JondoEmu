using Jondo.Unity.ServerMods;
using System;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Mods;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Fights;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// The hero mode: the account's other characters connected beside the one in the world, each
    /// in a session of his own with no socket, and into his master's fights as his to play.
    /// </summary>
    /// <remarks>
    /// With the item and equipment tests: connecting a hero loads his bag and what he wears
    /// (Equipment), which they read too.
    /// </remarks>
    [Collection("Heroes gameplay")]
    public sealed class HeroesTests : IDisposable
    {
        private readonly HeroesTestPackage _package = new();

        public void Dispose() => _package.Dispose();

        // Test sessions must never share their persistent account slots, including across test processes.
        // The shop restores the production character-slot cap; using the
        // same historical account for every xUnit instance previously
        // exhausted its slots across independent Heroes tests, causing
        // EnterWorld() to fail with CharacterId == 0. Unique fixture
        // account IDs preserve the real cap without weakening game rules.
        private static long _nextFixtureAccount = 8_960_000_000_000L + Random.Shared.NextInt64(1_000_000_000L) * 64;
        private readonly long Account = System.Threading.Interlocked.Add(
            ref _nextFixtureAccount, 64);
        /// <summary>
        /// A map of these tests' own, no other test's connection on it: a hero connecting is drawn
        /// for everybody on his map (CompanionPresence), and on a map the others share, their pipes read
        /// a jsn they never asked for.
        /// </summary>
        private const long Map = 990_311_001;

        /// <summary>A real map whose walkable cells the walking test lends to <see cref="Map"/>.</summary>
        private const long RealMap = 191105026;

        private static long Character(long account, string name, int breed) => DatabaseManager.CreateCharacter(account, 1, name, breed, 0, 1,
            new long[] { -1, -1, -1, -1, -1 }, Map, 50, 0, 0, Array.Empty<(int, int)>());

        [Fact]
        public async Task A_character_of_the_account_is_connected_as_a_hero_and_let_go()
        {
            string tag = Guid.NewGuid().ToString("N")[..6];
            long master = Character(Account, "Maestro-" + tag, 8);
            long hero = Character(Account, "Heroe-" + tag, 1);
            long stranger = Character(Account + 1, "Ajeno-" + tag, 9);
            await using var pipe = await ClientPipe.OpenAsync(Account, master, Map, "Maestro-" + tag);
            try
            {
                Assert.Equal("self", _package.Groups.Connect(pipe.Session, master));
                Assert.Equal("account", _package.Groups.Connect(pipe.Session, stranger));

                Assert.Equal("ok", _package.Groups.Connect(pipe.Session, hero));
                Assert.Equal("already", _package.Groups.Connect(pipe.Session, hero));
                var connected = Assert.Single(_package.Groups.Of(master));
                Assert.Equal(hero, connected.CharacterId);
                var session = Assert.IsType<GameSession>(connected.Session);
                // His own sheet, in a session nobody sends to and no map draws.
                Assert.Equal("Heroe-" + tag, session.State.CharacterName);
                Assert.Equal(1, session.State.Breed);
                Assert.Null(SessionRegistry.FindByCharacter(hero));

                Assert.False(_package.Groups.Disconnect(master + 1, hero));
                Assert.True(_package.Groups.Disconnect(master, hero));
                Assert.Empty(_package.Groups.Of(master));
                Assert.Null(_package.Groups.Find(hero));
            }
            finally
            {
                _package.Groups.DisconnectAll(master);
                SessionRegistry.Unregister(pipe.Session);
            }
        }

        [Fact]
        public async Task Mort_au_rat_native_clicks_release_the_barrel_and_share_two_master_lemonades()
        {
            const int quest = 1633, inspect = 9895, lure = 9769, barrel = 489505, lemonade = 8543;
            const long cellar = 153358340;
            QuestEngine.Load();
            QuestEngine.ReloadContent();
            MapManager.Initialize();
            Interactives.Initialize();
            TeleportManager.Initialize();
            Resources.Initialize();
            Npcs.Initialize();
            InteractiveMessages.Forget();
            InteractiveRegistry.Initialize();
            string tag = Guid.NewGuid().ToString("N")[..6];
            long account = Account + 31;
            long master = Character(account, "Cave-" + tag, 8);
            long hero = Character(account, "Rat-" + tag, 9);
            int step = QuestEngine.Book!.Objective(inspect)!.StepId;
            foreach (long id in new[] { master, hero })
                DatabaseManager.SaveQuestProgress(id, new DatabaseManager.QuestRow(quest, step, "", false));
            var codec = new Recording();
            await using var pipe = await ClientPipe.OpenAsync(account, master, cellar, "Cave-" + tag, codec);
            using var reading = new System.Threading.CancellationTokenSource();
            var drain = Task.Run(async () =>
            {
                var buffer = new byte[65536];
                try { while (await pipe.FromServer.ReadAsync(buffer, reading.Token) > 0) { } }
                catch (OperationCanceledException) { }
            });
            try
            {
                using var context = SessionContext.Push(pipe.Session);
                DatabaseManager.LoadCharacter(master);
                QuestEngine.LoadFrom(master);
                pipe.Session.State.MapId = cellar;
                Assert.Equal("ok", _package.Groups.Connect(pipe.Session, hero));
                var companion = CompanionSessions.SessionOf(hero)!;
                companion.State.MapId = cellar;
                Assert.True(_package.Groups.SharesQuests(hero));
                Assert.True(await Equipment.GiveAsync(pipe.Session, lemonade, 2));
                var rat = Assert.Single(Npcs.Of(cellar), n => n.NpcId == 2912);
                Assert.False(Npcs.VisibleNow(rat));
                var request = new InteractiveUseRequest(Interactives.SkillInstanceOf(barrel), barrel, null);
                for (int click = 1; click <= 2; click++)
                {
                    int before = codec.Frames.Count;
                    await InteractiveActionHandler.UseAsync(pipe.Session, request);
                    var events = codec.Frames.Skip(before).Select(frame => frame.Content).ToList();
                    // A snapshot alone leaves the native client waiting: it cannot send click two.
                    int started = events.FindIndex(e => Equals(e, InteractiveUseMessages.Started(pipe.Session, barrel,
                        Jondo.Unity.World.Quests.QuestBinding.DefaultSkill)));
                    int ended = events.FindIndex(e => Equals(e, InteractiveUseMessages.Ended(barrel)));
                    Assert.True(started >= 0 && ended > started, "Each native barrel use must start and end in order.");
                    Assert.Single(events.Where(e => Equals(e, InteractiveUseMessages.Ended(barrel))));
                    var declaration = Assert.Single(events.OfType<InteractiveElementUpdatedEvent>(),
                        e => e.InteractiveElement?.ElementId == barrel).InteractiveElement!;
                    Assert.Equal(click == 1, declaration.EnabledSkills.Any());
                    Assert.True(pipe.Session.State.Quests!.ObjectiveDone(inspect));
                    Assert.True(companion.State.Quests!.ObjectiveDone(inspect));
                    Assert.Equal(click == 2, pipe.Session.State.Quests.ObjectiveDone(lure));
                    Assert.Equal(click == 2, companion.State.Quests.ObjectiveDone(lure));
                    Assert.Equal(click == 1 ? 2 : 0, Equipment.HowMany(pipe.Session, lemonade));
                    Assert.Equal(0, Equipment.HowMany(companion, lemonade));
                    Assert.Equal(click == 2, Npcs.VisibleNow(rat));
                    Assert.Equal(cellar, pipe.Session.MapId);
                    Assert.Equal(cellar, companion.MapId);
                    Assert.False(pipe.Session.State.Quests.ObjectiveDone(9770));
                    Assert.False(companion.State.Quests.ObjectiveDone(9770));
                }
                int after = codec.Frames.Count;
                await InteractiveActionHandler.UseAsync(pipe.Session, request);
                Assert.Equal(0, Equipment.HowMany(pipe.Session, lemonade));
                Assert.DoesNotContain(codec.Frames.Skip(after), f => f.Content is QuestObjectiveValidatedEvent);
                Assert.DoesNotContain(codec.Frames.Skip(after), f => f.Content is GameRolePlayShowActorsEvent);
            }
            finally
            {
                reading.Cancel();
                await drain;
                _package.Groups.DisconnectAll(master);
                SessionRegistry.Unregister(pipe.Session);
                DatabaseManager.DeleteCharacter(hero, account);
                DatabaseManager.DeleteCharacter(master, account);
            }
        }

        [Fact]
        public async Task Quest_sharing_is_on_by_default_respects_opting_out_and_each_heros_quest_requirements()
        {
            const int posterQuest = 1565;
            const int cellarQuest = 1633, inspectCellar = 9895, lureRat = 9769;
            const long cellar = 153358340;
            const int tap = 489505, lemonade = 8543;
            QuestEngine.Load();

            string tag = Guid.NewGuid().ToString("N")[..6];
            long master = Character(Account, "Maestro-" + tag, 8);
            long optedIn = Character(Account, "Sigue-" + tag, 1);
            long lowLevel = Character(Account, "Nivel-" + tag, 1);
            long optedOut = Character(Account, "Solo-" + tag, 1);
            await using var pipe = await ClientPipe.OpenAsync(Account, master, Map, "Maestro-" + tag);
            try
            {
                Assert.Equal("ok", _package.Groups.Connect(pipe.Session, optedIn));
                Assert.Equal("ok", _package.Groups.Connect(pipe.Session, lowLevel));
                Assert.Equal("ok", _package.Groups.Connect(pipe.Session, optedOut));
                // On by default (Keka-Bron/JondoEmu#206): forgetting to turn it on left heroes behind.
                Assert.True(_package.Groups.SharesQuests(optedIn) && _package.Groups.SharesQuests(lowLevel) && _package.Groups.SharesQuests(optedOut));
                Assert.True(_package.Groups.SetQuestSync(master, optedOut, false));
                Assert.False(_package.Groups.SharesQuests(optedOut));
                Assert.False(_package.Groups.SetQuestSync(master + 1, optedIn, true));
                Assert.True(_package.Groups.SetQuestSync(master, optedIn, true));
                Assert.True(_package.Groups.SetQuestSync(master, lowLevel, true));

                var eligible = CompanionSessions.SessionOf(optedIn)!.State;
                var ineligible = CompanionSessions.SessionOf(lowLevel)!.State;
                var disabled = CompanionSessions.SessionOf(optedOut)!.State;
                eligible.CharacterLevel = disabled.CharacterLevel = pipe.Session.State.CharacterLevel = 150;

                using (SessionContext.Push(pipe.Session))
                {
                    QuestEngine.LoadFrom(master);
                    pipe.Session.State.DocumentOpen = true;
                    await QuestHandler.StartFromDocumentAsync(pipe.Session,
                        new Jondo.Unity.Protocol.Game.QuestStartRequest(posterQuest));

                    Assert.True(QuestEngine.Log!.Active(posterQuest));
                    Assert.True(eligible.Quests!.Active(posterQuest));
                    Assert.False(ineligible.Quests!.Active(posterQuest));
                    Assert.False(disabled.Quests!.Active(posterQuest));
                    // The one who could not follow is kept, with why; the one turned off on purpose is not.
                    var tooLow = Assert.Single(_package.Groups.LagsOf(pipe.Session, lowLevel));
                    Assert.Equal((posterQuest, QuestLagReason.Requirements), (tooLow.QuestId, tooLow.Reason));
                    Assert.Empty(_package.Groups.LagsOf(pipe.Session, optedIn));
                    Assert.Empty(_package.Groups.LagsOf(pipe.Session, optedOut));

                    Assert.True(await QuestEngine.StartSharedAsync(pipe.Session, cellarQuest));
                    Assert.True(eligible.Quests.Active(cellarQuest));
                    Assert.True(ineligible.Quests.Active(cellarQuest));
                    Assert.True(_package.Groups.SetQuestSync(master, lowLevel, false));
                    // Turned off: what he had not followed is no longer news.
                    Assert.Empty(_package.Groups.LagsOf(pipe.Session, lowLevel));
                    eligible.MapId = ineligible.MapId = pipe.Session.State.MapId = cellar;

                    Assert.True(await QuestEngine.OnInteractiveUsedAsync(pipe.Session, cellar, tap));
                    Assert.True(QuestEngine.Log.ObjectiveDone(inspectCellar));
                    Assert.True(eligible.Quests.ObjectiveDone(inspectCellar));
                    Assert.False(ineligible.Quests.ObjectiveDone(inspectCellar));

                    // One lemonade for the master and his hero: all or nobody, so nobody pours it, nothing
                    // is moved, and the master is told (Keka-Bron/JondoEmu#206).
                    Assert.True(await Equipment.GiveAsync(pipe.Session, lemonade, 1));
                    await QuestEngine.OnInteractiveUsedAsync(pipe.Session, cellar, tap);
                    Assert.False(QuestEngine.Log.ObjectiveDone(lureRat));
                    Assert.False(eligible.Quests.ObjectiveDone(lureRat));
                    Assert.Equal(1, Equipment.HowMany(pipe.Session, lemonade));
                    Assert.Empty(_package.Groups.LagsOf(pipe.Session, optedIn));
                    Assert.Contains(await WarningsAsync(pipe), text => text.Contains("Nadie avanza") && text.Contains(" 1 "));

                    // Two, both in the master's bag: the hero's is handed to him, and each pours his own.
                    Assert.True(await Equipment.GiveAsync(pipe.Session, lemonade, 1));
                    Assert.True(await QuestEngine.OnInteractiveUsedAsync(pipe.Session, cellar, tap));
                    Assert.True(QuestEngine.Log.ObjectiveDone(lureRat));
                    Assert.True(eligible.Quests.ObjectiveDone(lureRat));
                    Assert.Equal(0, Equipment.HowMany(pipe.Session, lemonade));
                    Assert.Equal(0, Equipment.HowMany(CompanionSessions.SessionOf(optedIn)!, lemonade));
                    Assert.Empty(_package.Groups.LagsOf(pipe.Session, optedIn));
                }

                Assert.True(_package.Groups.Disconnect(master, optedIn));
                Assert.Equal("ok", _package.Groups.Connect(pipe.Session, optedIn));
                Assert.True(_package.Groups.SharesQuests(optedIn));
                Assert.True(CompanionSessions.SessionOf(optedIn)!.State.Quests!.ObjectiveDone(inspectCellar));
            }
            finally
            {
                _package.Groups.SetQuestSync(master, optedIn, false);
                _package.Groups.SetQuestSync(master, lowLevel, false);
                _package.Groups.DisconnectAll(master);
                SessionRegistry.Unregister(pipe.Session);
                foreach (long character in new[] { master, optedIn, lowLevel, optedOut })
                    DatabaseManager.DeleteCharacter(character, Account);
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task A_solo_quest_fight_counts_only_for_eligible_idle_heroes(bool sync)
        {
            if (!sync) _package.Configure(new { SyncMissedFightQuests = false });
            const int quest = 1642, step = 2262, talk = 9828, beat = 9829, foe = 4098;
            const long arena = 153356292;
            QuestEngine.Load();
            string tag = Guid.NewGuid().ToString("N")[..6];
            long master = Character(Account, "Maestro-" + tag, 8);
            long idle = Character(Account, "Cerca-" + tag, 1);
            long away = Character(Account, "Lejos-" + tag, 1);
            long busy = Character(Account, "Lucha-" + tag, 1);
            foreach (long id in new[] { master, idle, away, busy })
                DatabaseManager.SaveQuestProgress(id, new DatabaseManager.QuestRow(quest, step, talk + "||1", false));
            await using var pipe = await ClientPipe.OpenAsync(Account, master, Map, "Maestro-" + tag);
            try
            {
                foreach (long id in new[] { idle, away, busy }) Assert.Equal("ok", _package.Groups.Connect(pipe.Session, id));
                using var context = SessionContext.Push(pipe.Session);
                QuestEngine.LoadFrom(master);
                pipe.Session.State.MapId = arena;
                CompanionSessions.SessionOf(idle)!.State.MapId = arena;
                CompanionSessions.SessionOf(busy)!.State.IsInFight = true;

                var fight = new FightInstance(8_960_200_001, arena) { RoleplayMapId = arena };
                fight.AddPlayer(new Fighter { Id = master, Breed = 8, TeamId = 0, MaxHP = 500, CurrentHP = 500 });
                fight.AddMonster(new Fighter { Id = -1, TeamId = 1, IsMonster = true, MonsterId = foe, MaxHP = 100 });
                await QuestWatcher.FightEndedAsync(pipe.Session, fight, true);

                Assert.True(QuestEngine.Log!.ObjectiveDone(beat));
                Assert.Equal(sync, CompanionSessions.SessionOf(idle)!.State.Quests!.ObjectiveDone(beat));
                Assert.Equal(sync, CompanionSessions.SessionOf(away)!.State.Quests!.ObjectiveDone(beat));
                Assert.False(CompanionSessions.SessionOf(busy)!.State.Quests!.ObjectiveDone(beat));
                Assert.Equal(sync, !_package.Groups.LagsOf(pipe.Session, idle).Any());
                Assert.Equal(QuestLagReason.NotInTheFight, Assert.Single(_package.Groups.LagsOf(pipe.Session, busy)).Reason);

                // Without quests named (a dungeon's keyed followers), who takes part is still the host's word.
                int applied = 0;
                await _package.Groups.ShareQuestActionAsync(pipe.Session, _ => { applied++; return Task.CompletedTask; },
                    participates: _ => false);
                Assert.Equal(0, applied);
            }
            finally
            {
                if (CompanionSessions.SessionOf(busy) is { } fighting) fighting.State.IsInFight = false;
                _package.Groups.DisconnectAll(master);
                SessionRegistry.Unregister(pipe.Session);
                foreach (long character in new[] { master, idle, away, busy })
                    DatabaseManager.DeleteCharacter(character, Account);
            }
        }

        [Theory]
        [InlineData(true, true)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(false, false)]
        public async Task A_solo_win_shares_only_the_selected_rewards_once(bool xp, bool kamas)
        {
            if (!xp || !kamas) _package.Configure(new { SyncMissedFightXp = xp, SyncMissedFightKamas = kamas });
            const long arena = 153356292;
            string tag = Guid.NewGuid().ToString("N")[..6];
            long master = Character(Account, "Maestro-" + tag, 8);
            long plain = Character(Account, "Cerca-" + tag, 1);
            long paid = Character(Account, "Pagado-" + tag, 1);
            long off = Character(Account, "Solo-" + tag, 1);
            await using var pipe = await ClientPipe.OpenAsync(Account, master, Map, "Maestro-" + tag);

            try
            {
                foreach (long id in new[] { plain, paid, off }) Assert.Equal("ok", _package.Groups.Connect(pipe.Session, id));
                Assert.True(_package.Groups.SetQuestSync(master, off, false));
                SessionState Of(long id) => CompanionSessions.SessionOf(id)!.State;
                var state = pipe.Session.State;
                var before = new[] { plain, paid, off }.ToDictionary(id => id, id => (Of(id).Experience, Of(id).Kamas));

                var fight = new FightInstance(8_960_300_000 + Random.Shared.Next(100_000), arena) { RoleplayMapId = arena };
                fight.AddPlayer(new Fighter { Id = master, Breed = 8, Level = 1, TeamId = 0, MaxHP = 500, CurrentHP = 500 });
                fight.AddMonster(new Fighter { Id = -1, TeamId = 1, IsMonster = true, MonsterId = 4098, Level = 5, XpReward = 5000, MaxHP = 100 });
                fight.StartFight();
                FightHandler.PlanRewards(fight);
                var reward = FightHandler.RewardOf(fight, master);
                Assert.True(reward is { Xp: > 0, Kamas: > 0 });

                // Paid: the master his fight and a quest's 100 and 10; one hero had that quest reward too.
                state.Experience += reward!.Xp + 100;
                state.Kamas += reward.Kamas + 10;
                Of(paid).Experience += 100;
                Of(paid).Kamas += 10;
                await _package.Groups.RestoreFollowerPresenceAsync(pipe.Session);
                foreach (long id in new[] { plain, paid })
                {
                    long expectedXp = xp ? reward.Xp + 100 : id == paid ? 100 : 0;
                    long expectedKamas = kamas ? reward.Kamas + 10 : id == paid ? 10 : 0;
                    Assert.Equal((before[id].Experience + expectedXp, before[id].Kamas + expectedKamas), (Of(id).Experience, Of(id).Kamas));
                    Assert.Equal(ExperienceTable.LevelForXp(Of(id).Experience), Of(id).CharacterLevel);
                }
                Assert.Equal(before[off], (Of(off).Experience, Of(off).Kamas));

                // Back on the map with no fight behind: nothing more is paid.
                state.Kamas += 500;
                await _package.Groups.RestoreFollowerPresenceAsync(pipe.Session);
                Assert.Equal(before[plain].Kamas + (kamas ? reward.Kamas + 10 : 0), Of(plain).Kamas);

                // And it is kept: let go and connected again, he still has it.
                Assert.True(_package.Groups.Disconnect(master, plain));
                Assert.Equal("ok", _package.Groups.Connect(pipe.Session, plain));
                Assert.Equal(before[plain].Experience + (xp ? reward.Xp + 100 : 0), Of(plain).Experience);
            }
            finally
            {
                _package.Groups.DisconnectAll(master);
                SessionRegistry.Unregister(pipe.Session);
                foreach (long character in new[] { master, plain, paid, off })
                    DatabaseManager.DeleteCharacter(character, Account);
            }
        }

        [Fact]
        public async Task Changing_sync_settings_keeps_connected_heroes_and_participant_credit()
        {
            string tag = Guid.NewGuid().ToString("N")[..6];
            long master = Character(Account, "Main-" + tag, 8);
            long hero = Character(Account, "Hero-" + tag, 1);
            await using var pipe = await ClientPipe.OpenAsync(Account, master, Map, "Main-" + tag);
            var groups = _package.Groups;
            try
            {
                Assert.Equal("ok", groups.Connect(pipe.Session, hero));
                int applied = 0;
                Task Apply(ICharacterSession session) { applied++; return Task.CompletedTask; }
                Task<bool> Pool() => groups.PoolQuestItemsAsync(pipe.Session, [(1, 1)], _ => true);

                _package.Configure(new { SyncQuestActions = false });
                Assert.True(await Pool());
                await groups.ShareQuestActionAsync(pipe.Session, Apply);
                Assert.Equal(0, applied);
                await groups.ShareQuestActionAsync(pipe.Session, Apply, _ => false, [1642]);
                Assert.Equal(1, applied);

                _package.Configure(new { PoolQuestItems = false, SyncMissedFightQuests = false });
                Assert.True(await Pool());
                await groups.ShareQuestActionAsync(pipe.Session, Apply);
                await groups.ShareQuestActionAsync(pipe.Session, Apply, _ => true, [1642]);
                Assert.Equal(3, applied);
                Assert.Same(groups, _package.Groups);
            }
            finally
            {
                groups.DisconnectAll(master);
                SessionRegistry.Unregister(pipe.Session);
                DatabaseManager.DeleteCharacter(hero, Account);
                DatabaseManager.DeleteCharacter(master, Account);
            }
        }

        [Fact]
        public async Task A_party_invitation_to_a_hero_goes_to_whoever_plays_him()
        {
            string tag = Guid.NewGuid().ToString("N")[..6];
            long other = Account + 1;
            long master = Character(Account, "Joue-" + tag, 8);
            long hero = Character(Account, "Suit-" + tag, 1);
            long inviter = Character(other, "Invite-" + tag, 2);
            var recording = new Recording();
            await using var played = await ClientPipe.OpenAsync(Account, master, Map, "Joue-" + tag, recording);
            await using var asking = await ClientPipe.OpenAsync(other, inviter, Map, "Invite-" + tag);
            try
            {
                Assert.Equal("ok", _package.Groups.Connect(played.Session, hero));

                // The hero, among the others standing there: his master is the one asked (#217).
                var invite = new PartyInvitationRequest(new(new PlayerSearchCaseSearchByCharacterName(new("Suit-" + tag))), PartyType.Classical);
                await asking.DispatchAsync(invite, new(asking.Session, new GameEntryBackend()));
                var party = Parties.Of(inviter);
                Assert.NotNull(party);
                Assert.True(party!.Pending.ContainsKey(master));
                Assert.False(party.Pending.ContainsKey(hero));
                // The invitation's popup, on the master's client, after his hero's drawing on the map.
                var popup = Assert.Single(recording.Frames.Select(f => f.Content).OfType<PartyInvitationEvent>());
                Assert.Equal((party.Id, inviter), (popup.PartyId, popup.FromPlayerId));
                Parties.Dissolve(party);

                // One's own hero: whoever plays him is oneself, nobody is asked.
                await played.DispatchAsync(invite, new(played.Session, new GameEntryBackend()));
                Assert.False(Parties.Of(master)?.Pending.Any() == true);
            }
            finally
            {
                if (Parties.Of(inviter) is { } left) Parties.Dissolve(left);
                if (Parties.Of(master) is { } own) Parties.Dissolve(own);
                _package.Groups.DisconnectAll(master);
                SessionRegistry.Unregister(played.Session);
                SessionRegistry.Unregister(asking.Session);
                foreach (long character in new[] { master, hero })
                    DatabaseManager.DeleteCharacter(character, Account);
                DatabaseManager.DeleteCharacter(inviter, other);
            }
        }

        [Fact]
        public async Task A_hero_chosen_from_a_client_of_his_own_is_nobodys_hero_any_more()
        {
            string tag = Guid.NewGuid().ToString("N")[..6];
            long master = Character(Account, "Amo-" + tag, 8);
            long hero = Character(Account, "Libre-" + tag, 7);
            await using var pipe = await ClientPipe.OpenAsync(Account, master, Map, "Amo-" + tag);
            try
            {
                Assert.Equal("ok", _package.Groups.Connect(pipe.Session, hero));
                await using var selected = await ClientPipe.OpenAsync(Account, 0, Map, enterWorld: false);
                using (SessionContext.Push(selected.Session))
                    Assert.True(CharacterSelectionHandler.SelectCharacterOnServer(hero, selected.Session));
                Assert.Equal(hero, selected.Session.CharacterId);
                Assert.Empty(_package.Groups.Of(master));
            }
            finally
            {
                _package.Groups.DisconnectAll(master);
                SessionRegistry.Unregister(pipe.Session);
            }
        }

        [Fact]
        public async Task The_group_panels_switches_pass_a_heros_turns_and_send_the_items_to_one()
        {
            string tag = Guid.NewGuid().ToString("N")[..6];
            long master = Character(Account, "Guia-" + tag, 8);
            long hero = Character(Account, "Paje-" + tag, 9);
            await using var pipe = await ClientPipe.OpenAsync(Account, master, Map, "Guia-" + tag);
            try
            {
                Assert.Equal("ok", _package.Groups.Connect(pipe.Session, hero));

                Assert.False(_package.Groups.SetAutoPass(master + 1, hero, true));
                Assert.True(_package.Groups.SetAutoPass(master, hero, true));
                Assert.True(_package.Groups.ShouldPassTurn(hero));
                Assert.False(_package.Groups.ShouldPassTurn(master));

                Assert.False(_package.Groups.SetLootTo(master, master + 999));
                Assert.True(_package.Groups.SetLootTo(master, hero));
                var plan = new System.Collections.Generic.Dictionary<long, FightHandler.Reward>
                {
                    [master] = new() { Xp = 100, Kamas = 10, Loot = new() { [287] = 2, [6903] = 1 } },
                    [hero] = new() { Xp = 50, Kamas = 5, Loot = new() { [287] = 1 } },
                    [777] = new() { Xp = 1, Kamas = 1, Loot = new() { [287] = 4 } },   // somebody else's
                };
                FightHandler.RouteSharedLoot(plan);
                Assert.Empty(plan[master].Loot);
                Assert.Equal(3, plan[hero].Loot[287]);
                Assert.Equal(1, plan[hero].Loot[6903]);
                Assert.Equal(100, plan[master].Xp);   // each keeps his experience and kamas
                Assert.Equal(10, plan[master].Kamas);
                Assert.Equal(4, plan[777].Loot[287]);

                // A quest's item dropped for one alone stays his: the bag of jewels of 1648, which
                // all went to the recipient and left the others' quests stuck.
                plan = new System.Collections.Generic.Dictionary<long, FightHandler.Reward>
                {
                    [master] = new() { Loot = new() { [16540] = 1, [287] = 2 }, Own = new() { [16540] = 1 } },
                    [hero] = new() { Loot = new() { [16540] = 1 }, Own = new() { [16540] = 1 } },
                };
                FightHandler.RouteSharedLoot(plan);
                Assert.Equal(1, plan[master].Loot[16540]);
                Assert.False(plan[master].Loot.ContainsKey(287));
                Assert.Equal(1, plan[hero].Loot[16540]);
                Assert.Equal(2, plan[hero].Loot[287]);

                // The same one again: back to each his own.
                Assert.True(_package.Groups.SetLootTo(master, hero));
                Assert.Equal(0, _package.Groups.LootTo(master));
            }
            finally
            {
                _package.Groups.DisconnectAll(master);
                SessionRegistry.Unregister(pipe.Session);
            }
        }

        /// <summary>
        /// With a recipient set, what the heroes win goes to him: the Piwi set's pieces too, whose
        /// drop rows carry a level band («(SC!5|ST!5)&amp;PL&gt;0&amp;PL&lt;60») and were taken for a
        /// quest's item and kept by the hero. Only what is bound to its winner stays.
        /// </summary>
        [Fact]
        public async Task A_recipient_takes_the_heroes_set_items_and_resources_and_a_quest_item_stays()
        {
            const int piwiAmulet = 8213, piwiBoots = 8225, seed = 287, blueFeather = 6900, pinkFeather = 6903;
            const int incarnamQuestItem = 16540, astrubQuestItem = 19649, curse = 9577;
            string tag = Guid.NewGuid().ToString("N")[..6];
            long master = Character(Account, "Botin-" + tag, 8);
            long first = Character(Account, "Primero-" + tag, 9);
            long second = Character(Account, "Segundo-" + tag, 1);
            await using var pipe = await ClientPipe.OpenAsync(Account, master, Map, "Botin-" + tag);
            try
            {
                Assert.Equal("ok", _package.Groups.Connect(pipe.Session, first));
                Assert.Equal("ok", _package.Groups.Connect(pipe.Session, second));

                // The rows' criteria as the client's tables have them for the Piwis.
                Assert.False(FightHandler.CriterionBindsToWinner("(SC!5|ST!5)&PL>0&PL<60", piwiAmulet));
                Assert.False(FightHandler.CriterionBindsToWinner("Pj>41,9&CU>0", 17123));
                Assert.False(FightHandler.CriterionBindsToWinner("PL<21&DD<30,21172&Sc=944", 21171));
                Assert.True(FightHandler.CriterionBindsToWinner("Qo=13820&PO!19649&PB=95&Pj>41,0&CU>0", astrubQuestItem));
                Assert.True(FightHandler.CriterionBindsToWinner("Qa=1198", 1));
                Assert.True(FightHandler.CriterionBindsToWinner("PO!9577", curse));
                Assert.False(FightHandler.CriterionBindsToWinner("PO!95770", curse));
                Assert.True(FightHandler.StaysWithWinner(incarnamQuestItem));
                Assert.True(FightHandler.StaysWithWinner(astrubQuestItem));
                Assert.False(FightHandler.StaysWithWinner(piwiAmulet));
                Assert.False(FightHandler.StaysWithWinner(seed));
                Assert.False(FightHandler.StaysWithWinner(blueFeather));
                Assert.False(FightHandler.StaysWithWinner(JondoCoin.TemplateId));   // an event's item, but the server's pay

                Assert.True(_package.Groups.SetLootTo(master, master));
                var plan = new System.Collections.Generic.Dictionary<long, FightHandler.Reward>
                {
                    [master] = new() { Xp = 100, Kamas = 10, Loot = new() { [seed] = 1 } },
                    [first] = new() { Xp = 90, Kamas = 9, Loot = new() { [piwiAmulet] = 1, [seed] = 2, [blueFeather] = 1, [incarnamQuestItem] = 1 } },
                    [second] = new()
                    {
                        Xp = 80, Kamas = 8,
                        Loot = new() { [piwiBoots] = 1, [pinkFeather] = 3, [astrubQuestItem] = 1, [curse] = 1 },
                        Own = new() { [curse] = 1 },
                    },
                };
                FightHandler.RouteSharedLoot(plan);

                Assert.Equal(new System.Collections.Generic.Dictionary<int, int>
                {
                    [seed] = 3, [piwiAmulet] = 1, [blueFeather] = 1, [piwiBoots] = 1, [pinkFeather] = 3,
                }, plan[master].Loot);
                Assert.Equal(new System.Collections.Generic.Dictionary<int, int> { [incarnamQuestItem] = 1 }, plan[first].Loot);
                Assert.Equal(new System.Collections.Generic.Dictionary<int, int> { [astrubQuestItem] = 1, [curse] = 1 }, plan[second].Loot);
                // Each keeps his experience and kamas.
                Assert.Equal((100L, 10L), (plan[master].Xp, plan[master].Kamas));
                Assert.Equal((90L, 9L), (plan[first].Xp, plan[first].Kamas));
                Assert.Equal((80L, 8L), (plan[second].Xp, plan[second].Kamas));

                // Without a recipient nothing moves.
                Assert.True(_package.Groups.SetLootTo(master, master));
                Assert.Equal(0, _package.Groups.LootTo(master));
                plan = new System.Collections.Generic.Dictionary<long, FightHandler.Reward>
                {
                    [master] = new() { Loot = new() { [seed] = 1 } },
                    [first] = new() { Loot = new() { [piwiAmulet] = 1, [seed] = 2 } },
                    [second] = new() { Loot = new() { [pinkFeather] = 3, [astrubQuestItem] = 1 } },
                };
                FightHandler.RouteSharedLoot(plan);
                Assert.Equal(new System.Collections.Generic.Dictionary<int, int> { [seed] = 1 }, plan[master].Loot);
                Assert.Equal(new System.Collections.Generic.Dictionary<int, int> { [piwiAmulet] = 1, [seed] = 2 }, plan[first].Loot);
                Assert.Equal(new System.Collections.Generic.Dictionary<int, int> { [pinkFeather] = 3, [astrubQuestItem] = 1 }, plan[second].Loot);
            }
            finally
            {
                _package.Groups.DisconnectAll(master);
                SessionRegistry.Unregister(pipe.Session);
                foreach (long id in new[] { second, first, master }) DatabaseManager.DeleteCharacter(id, Account);
            }
        }

        /// <summary>
        /// A whole fight of a three-character group: with a recipient, every item the heroes won is
        /// drawn on his line of the end screen and lands in his bag, their lines left with nothing
        /// of it; without one, each is shown and given his own. The Jondo coin, which every monster
        /// pays every winner without a roll, is what each of them wins.
        /// </summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task The_end_screen_shows_the_groups_loot_on_the_line_of_who_receives_it(bool withRecipient)
        {
            string tag = Guid.NewGuid().ToString("N")[..6];
            long master = Character(Account, "Cofre-" + tag, 8);
            long first = Character(Account, "Alforja-" + tag, 9);
            long second = Character(Account, "Morral-" + tag, 1);
            await using var pipe = await ClientPipe.OpenAsync(Account, master, Map, "Cofre-" + tag);
            var ends = new System.Collections.Concurrent.ConcurrentQueue<FightEndEvent>();
            using var stop = new System.Threading.CancellationTokenSource();
            var reader = Task.Run(async () =>
            {
                var codec = new Jondo.Unity.Protocol.Game.Wire.GameCodec();
                while (!stop.IsCancellationRequested)
                {
                    byte[] frame;
                    try { frame = await Jondo.Protocol.NetworkMessage.ReadFrameAsync(pipe.FromServer).WaitAsync(stop.Token); }
                    catch { return; }
                    if (frame == null) return;
                    try { if (codec.Decode(frame).Content is FightEndEvent end) ends.Enqueue(end); }
                    catch { /* a frame this codec does not read is no end screen */ }
                }
            });
            try
            {
                Assert.Equal("ok", _package.Groups.Connect(pipe.Session, first));
                Assert.Equal("ok", _package.Groups.Connect(pipe.Session, second));
                if (withRecipient) Assert.True(_package.Groups.SetLootTo(master, master));
                var sessions = new System.Collections.Generic.Dictionary<long, GameSession>
                {
                    [master] = pipe.Session,
                    [first] = CompanionSessions.SessionOf(first)!,
                    [second] = CompanionSessions.SessionOf(second)!,
                };
                int Coins(long id) => Equipment.HowMany(sessions[id], JondoCoin.TemplateId);
                var before = sessions.Keys.ToDictionary(id => id, Coins);

                var fight = await OpenFightAsync(pipe);
                Assert.Equal(3, fight.PeopleIn(FightInstance.Azules));
                fight.CancelPlacementTimer();
                fight.StartFight();
                var monster = Assert.Single(fight.Rojo);
                monster.CurrentHP = 0;
                int each = JondoCoin.RewardFor(monster.Level);

                using (SessionContext.Push(pipe.Session))
                {
                    Assert.True(await FightHandler.CheckFightOverAsync(pipe.ToClient, fight));
                    await FightHandler.HandleCombatConfirmationAsync(pipe.Session, new FightTurnReadyRequest(false));
                }
                Assert.Null(FightHandler.FightById(fight.FightId));
                for (int n = 0; n < 100 && ends.IsEmpty; n++) await Task.Delay(50);
                Assert.True(ends.TryDequeue(out var screen));

                System.Collections.Generic.IEnumerable<FightLootObject> Shown(long id)
                    => Assert.Single(screen!.Results, r => r.Fighter.FighterId == id).Rewards.LootGroups.SelectMany(g => g.Objects);
                int ShownCoins(long id) => Shown(id).Where(o => o.Id == JondoCoin.TemplateId).Sum(o => o.Quantity);

                if (withRecipient)
                {
                    Assert.Equal(3 * each, ShownCoins(master));
                    Assert.Equal(before[master] + 3 * each, Coins(master));
                    foreach (long hero in new[] { first, second })
                    {
                        // Nothing on a hero's line but what is bound to him, and nothing more in his bag.
                        Assert.All(Shown(hero), o => Assert.True(FightHandler.StaysWithWinner(o.Id), $"{o.Id} on hero {hero}'s line"));
                        Assert.Equal(before[hero], Coins(hero));
                    }
                }
                else
                {
                    foreach (long id in sessions.Keys)
                    {
                        Assert.Equal(each, ShownCoins(id));
                        Assert.Equal(before[id] + each, Coins(id));
                    }
                }
            }
            finally
            {
                stop.Cancel();
                await RemoveFightAsync(pipe);
                _package.Groups.DisconnectAll(master);
                await reader;
                foreach (long id in new[] { second, first, master }) DatabaseManager.DeleteCharacter(id, Account);
            }
        }

        /// <summary>
        /// Taking a hero in hand is changing character: the client leaves and comes back with him,
        /// and the group is his then, the one who led it a hero of his, the switches kept.
        /// </summary>
        [Fact]
        public async Task Coming_back_as_one_of_the_group_takes_the_group_in_hand()
        {
            string tag = Guid.NewGuid().ToString("N")[..6];
            long first = Character(Account + 7, "Primero-" + tag, 8);
            long second = Character(Account + 7, "Segundo-" + tag, 1);
            long third = Character(Account + 7, "Tercero-" + tag, 9);
            var pipe = await ClientPipe.OpenAsync(Account + 7, first, Map, "Primero-" + tag);
            try
            {
                Assert.Equal("ok", _package.Groups.Connect(pipe.Session, second));
                Assert.Equal("ok", _package.Groups.Connect(pipe.Session, third));
                Assert.True(_package.Groups.SetAutoPass(first, third, true));
                Assert.True(_package.Groups.SetLootTo(first, third));
                _package.Groups.MasterLeft(pipe.Session);
                SessionRegistry.Unregister(pipe.Session);
            }
            finally
            {
                await pipe.DisposeAsync();
            }

            await using var back = await ClientPipe.OpenAsync(Account + 7, second, Map, "Segundo-" + tag);
            try
            {
                _package.Groups.Regroup(back.Session);
                var group = _package.Groups.Of(second).Select(h => h.CharacterId).ToList();
                Assert.Equal(new[] { first, third }, group);
                Assert.True(_package.Groups.ShouldPassTurn(third));
                Assert.False(_package.Groups.ShouldPassTurn(first));
                Assert.Equal(third, _package.Groups.LootTo(second));
            }
            finally
            {
                _package.Groups.DisconnectAll(second);
                SessionRegistry.Unregister(back.Session);
            }
        }

        /// <summary>Taking a hero in hand is asked of the server, which hands him to the next way in, once.</summary>
        [Fact]
        public async Task A_hero_asked_for_is_the_one_the_next_way_in_picks()
        {
            string tag = Guid.NewGuid().ToString("N")[..6];
            long master = Character(Account + 9, "Rey-" + tag, 8);
            long hero = Character(Account + 9, "Valido-" + tag, 1);
            await using var pipe = await ClientPipe.OpenAsync(Account + 9, master, Map, "Rey-" + tag);
            try
            {
                Assert.False(_package.Groups.AskSwitch(pipe.Session, hero));   // not a hero of his yet
                Assert.Equal("ok", _package.Groups.Connect(pipe.Session, hero));
                Assert.True(_package.Groups.AskSwitch(pipe.Session, hero));
                Assert.True(_package.Groups.SwitchPending(Account + 9));
                Assert.Equal(hero, _package.Groups.TakeSwitch(Account + 9));
                Assert.False(_package.Groups.SwitchPending(Account + 9));
                Assert.Equal(0, _package.Groups.TakeSwitch(Account + 9));
            }
            finally
            {
                _package.Groups.DisconnectAll(master);
                SessionRegistry.Unregister(pipe.Session);
            }
        }

        /// <summary>
        /// Taking a hero in hand at once: the same connection is the hero's from then on, where
        /// the master stood, and the master is one of his heroes with the group's switches.
        /// </summary>
        [Fact]
        public async Task A_hero_is_taken_in_hand_in_the_same_connection()
        {
            string tag = Guid.NewGuid().ToString("N")[..6];
            long master = Character(Account + 11, "Mano-" + tag, 8);
            long hero = Character(Account + 11, "Brazo-" + tag, 9);
            long other = Character(Account + 11, "Pie-" + tag, 1);
            await using var pipe = await ClientPipe.OpenAsync(Account + 11, master, Map, "Mano-" + tag);
            // Whatever the server sends goes read, as a client reads it.
            using var reading = new System.Threading.CancellationTokenSource();
            var drain = Task.Run(async () =>
            {
                var buffer = new byte[65536];
                try { while (!reading.IsCancellationRequested && await pipe.FromServer.ReadAsync(buffer, reading.Token) > 0) { } }
                catch { }
            });
            try
            {
                // With the maps loaded, a map not among them is left for a real one on selection:
                // these tests' own map is lent a real one's. Loaded here, as a full run has them.
                if (!MapManager.Maps.ContainsKey(RealMap)) MapManager.Initialize();
                if (MapManager.Maps.TryGetValue(RealMap, out var real)) MapManager.Maps[Map] = real;
                if (MapManager.WalkableCells.TryGetValue(RealMap, out var cells)) MapManager.WalkableCells[Map] = cells;
                using (SessionContext.Push(pipe.Session)) DatabaseManager.LoadCharacter(master);
                pipe.Session.State.CellId = 300;
                Assert.Equal("ok", _package.Groups.Connect(pipe.Session, hero));
                Assert.Equal("ok", _package.Groups.Connect(pipe.Session, other));
                Assert.True(_package.Groups.SetAutoPass(master, other, true));

                var party = Parties.Of(master);
                Assert.NotNull(party);

                Assert.Equal("hero", await _package.Groups.SwitchAsync(pipe.Session, master + 999));
                Assert.Equal("ok", await _package.Groups.SwitchAsync(pipe.Session, hero));

                // The same party: nobody out of it, the one played now leading it.
                Assert.Same(party, Parties.Of(hero));
                Assert.Equal(hero, party!.LeaderId);
                Assert.Equal(new[] { master, hero, other }.OrderBy(i => i), Parties.MembersOf(party).OrderBy(i => i));

                Assert.Equal(hero, pipe.Session.State.CharacterId);
                Assert.Equal(9, pipe.Session.State.Breed);
                Assert.Equal(Map, pipe.Session.State.MapId);
                Assert.Equal(300, pipe.Session.State.CellId);
                Assert.Same(pipe.Session, SessionRegistry.FindByCharacter(hero));
                Assert.Null(SessionRegistry.FindByCharacter(master));
                // The group in its round from the one after him: master, hero, other -- so other first.
                Assert.Equal(new[] { other, master }, _package.Groups.Of(hero).Select(h => h.CharacterId));
                Assert.True(_package.Groups.ShouldPassTurn(other));
                Assert.Null(_package.Groups.Find(hero));

                // The first hero taken in hand each time, as Tab does, goes round them all.
                Assert.Equal("ok", await _package.Groups.SwitchAsync(pipe.Session, other));
                Assert.Equal(new[] { master, hero }, _package.Groups.Of(other).Select(h => h.CharacterId));
                Assert.False(_package.Groups.ShouldPassTurn(other));
                Assert.Equal("ok", await _package.Groups.SwitchAsync(pipe.Session, master));
                Assert.Equal(new[] { hero, other }, _package.Groups.Of(master).Select(h => h.CharacterId));
                Assert.True(_package.Groups.ShouldPassTurn(other));
                Assert.True(_package.Groups.SetAutoPass(master, other, false));
                Assert.Equal("ok", await _package.Groups.SwitchAsync(pipe.Session, other));
                Assert.Equal("ok", await _package.Groups.SwitchAsync(pipe.Session, master));
                Assert.False(_package.Groups.ShouldPassTurn(other));
                Assert.Same(party, Parties.Of(master));
                Assert.Equal(master, party.LeaderId);
            }
            finally
            {
                reading.Cancel();
                _package.Groups.DisconnectAll(other);
                _package.Groups.DisconnectAll(hero);
                _package.Groups.DisconnectAll(master);
                SessionRegistry.Unregister(pipe.Session);
            }
        }

        /// <summary>
        /// Taking a hero in hand sends his own quest journal and achievements: with no map loaded
        /// again, the client kept showing those of the one played before until the next login (#198).
        /// </summary>
        [Fact]
        public async Task A_hero_taken_in_hand_is_shown_his_own_quest_journal_quest_actors_and_achievements()
        {
            const long astrubMarket = 191104004;
            const int quest = 1975, meetCamille = 13959, defeatRascals = 13960;
            QuestEngine.Load();
            Npcs.Initialize();
            int step = QuestEngine.Book!.Objective(defeatRascals)!.StepId;
            long[] rascals = Npcs.Of(astrubMarket).Where(npc => npc.NpcId is 4408 or 4409)
                .Select(npc => npc.ContextualId).ToArray();
            Assert.Equal(2, rascals.Length);
            Achievements.Load();
            string tag = Guid.NewGuid().ToString("N")[..6];
            long master = Character(Account + 12, "Diario-" + tag, 8);
            long hero = Character(Account + 12, "Pagina-" + tag, 9);
            // The same quest, done by the master and still under way for the hero.
            DatabaseManager.SaveQuestProgress(master, new DatabaseManager.QuestRow(quest, step, $"{meetCamille},{defeatRascals}", false));
            DatabaseManager.SaveQuestProgress(hero, new DatabaseManager.QuestRow(quest, step, meetCamille.ToString(), false));
            var codec = new Recording();
            await using var pipe = await ClientPipe.OpenAsync(Account + 12, master, astrubMarket, "Diario-" + tag, codec);
            using var reading = new System.Threading.CancellationTokenSource();
            var drain = Task.Run(async () =>
            {
                var buffer = new byte[65536];
                try { while (!reading.IsCancellationRequested && await pipe.FromServer.ReadAsync(buffer, reading.Token) > 0) { } }
                catch { }
            });
            try
            {
                if (!MapManager.Maps.ContainsKey(astrubMarket)) MapManager.Initialize();
                using (SessionContext.Push(pipe.Session)) DatabaseManager.LoadCharacter(master);
                pipe.Session.State.MapId = astrubMarket;
                Assert.Equal("ok", _package.Groups.Connect(pipe.Session, hero));

                int before = codec.Frames.Count;
                Assert.Equal("ok", await _package.Groups.SwitchAsync(pipe.Session, hero));

                var journal = Assert.Single(codec.Frames.Skip(before).Select(f => f.Content).OfType<Jondo.Unity.Protocol.Game.QuestsEvent>());
                Assert.Contains(journal.ActiveQuests, entry => entry.QuestId == quest);
                Assert.DoesNotContain(journal.FinishedQuests, entry => entry.QuestId == quest);
                // And his achievements: the window kept the one played before's as well.
                Assert.Single(codec.Frames.Skip(before).Select(f => f.Content).OfType<Jondo.Unity.Protocol.Game.AchievementsEvent>());

                var actors = Assert.Single(codec.Frames.Skip(before).Select(f => f.Content).OfType<MapComplementaryInformationEvent>());
                Assert.Equal(astrubMarket, actors.MapId);
                Assert.All(rascals, id => Assert.Contains(actors.Actors, actor => actor.ActorId == id));

                before = codec.Frames.Count;
                Assert.Equal("ok", await _package.Groups.SwitchAsync(pipe.Session, master));
                actors = Assert.Single(codec.Frames.Skip(before).Select(f => f.Content).OfType<MapComplementaryInformationEvent>());
                Assert.All(rascals, id => Assert.DoesNotContain(actors.Actors, actor => actor.ActorId == id));
            }
            finally
            {
                reading.Cancel();
                _package.Groups.DisconnectAll(hero);
                _package.Groups.DisconnectAll(master);
                SessionRegistry.Unregister(pipe.Session);
            }
        }

        [Theory]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        [InlineData(false, false)]
        public async Task Switching_in_Milimilous_crypt_removes_the_form_visible_only_to_the_previous_character(
            bool masterWon, bool heroWon)
        {
            const long crypt = 152836096;
            const int quest = 1635, beat = 9785;
            QuestEngine.Load();
            Npcs.Initialize();
            MapManager.Initialize();
            int step = QuestEngine.Book!.Objective(beat)!.StepId;
            var wolf = Assert.Single(Npcs.Of(crypt), n => n.NpcId == 2911);
            var human = Assert.Single(Npcs.Of(crypt), n => n.NpcId == 2898);
            string tag = Guid.NewGuid().ToString("N")[..6];
            long master = Character(Account + 30, "Crypte-" + tag, 8);
            long hero = Character(Account + 30, "Loup-" + tag, 9);
            DatabaseManager.SaveQuestProgress(master, new DatabaseManager.QuestRow(quest, step, masterWon ? beat.ToString() : "", false));
            DatabaseManager.SaveQuestProgress(hero, new DatabaseManager.QuestRow(quest, step, heroWon ? beat.ToString() : "", false));
            var codec = new Recording();
            await using var pipe = await ClientPipe.OpenAsync(Account + 30, master, crypt, "Crypte-" + tag, codec);
            using var reading = new System.Threading.CancellationTokenSource();
            var drain = Task.Run(async () =>
            {
                var buffer = new byte[65536];
                try { while (await pipe.FromServer.ReadAsync(buffer, reading.Token) > 0) { } }
                catch (OperationCanceledException) { }
            });
            try
            {
                using (SessionContext.Push(pipe.Session))
                {
                    DatabaseManager.LoadCharacter(master);
                    QuestEngine.LoadFrom(master);
                    Assert.Equal(masterWon, QuestEngine.Log!.ObjectiveDone(beat));
                }
                pipe.Session.State.MapId = crypt;
                Assert.Equal("ok", _package.Groups.Connect(pipe.Session, hero));
                // The client keeps actors omitted from a same-map complementary snapshot.
                // Replay explicit removals and additions, including several round trips.
                var visible = new System.Collections.Generic.HashSet<long>
                    { masterWon ? human.ContextualId : wolf.ContextualId };
                foreach (var (target, won) in new[] { (hero, heroWon), (master, masterWon), (hero, heroWon), (master, masterWon) })
                {
                    int before = codec.Frames.Count;
                    Assert.Equal("ok", await _package.Groups.SwitchAsync(pipe.Session, target));
                    foreach (var frame in codec.Frames.Skip(before))
                    {
                        if (frame.Content is ContextRemoveElementEvent removed) visible.Remove(removed.ElementId);
                        if (frame.Content is MapComplementaryInformationEvent snapshot)
                            foreach (var actor in snapshot.Actors)
                                if (actor.ActorId == wolf.ContextualId || actor.ActorId == human.ContextualId)
                                    visible.Add(actor.ActorId);
                    }
                    Assert.Equal(won ? human.ContextualId : wolf.ContextualId, Assert.Single(visible));
                    Assert.Equal(won, pipe.Session.State.Quests!.ObjectiveDone(beat));
                    Assert.False(pipe.Session.State.Quests.Run(quest)!.Finished);
                }
            }
            finally
            {
                reading.Cancel();
                await drain;
                _package.Groups.DisconnectAll(hero);
                _package.Groups.DisconnectAll(master);
                SessionRegistry.Unregister(pipe.Session);
                DatabaseManager.DeleteCharacter(hero, Account + 30);
                DatabaseManager.DeleteCharacter(master, Account + 30);
            }
        }

        /// <summary>
        /// The followed box across a switch: the client keeps it and adds an iel's quests to it, so
        /// a quest both follow is not sent again -- with quests shared, each Tab showed them once
        /// more (dagostin, 2026-11-21) --; it is told as the new one's step, and followed by him.
        /// </summary>
        [Fact]
        public async Task A_switch_does_not_add_the_quests_both_follow_to_the_box_again()
        {
            const int quest = 1648, step = 2268, other = 1565;
            QuestEngine.Load();
            Achievements.Load();
            string tag = Guid.NewGuid().ToString("N")[..6];
            long master = Character(Account + 13, "Caja-" + tag, 8);
            long hero = Character(Account + 13, "Tapa-" + tag, 9);
            DatabaseManager.SaveQuestProgress(master, new DatabaseManager.QuestRow(quest, step, "", false));
            DatabaseManager.SaveQuestProgress(hero, new DatabaseManager.QuestRow(quest, step, "", false));
            FollowedQuests.Follow(master, quest);
            FollowedQuests.Follow(master, other);
            var codec = new Recording();
            await using var pipe = await ClientPipe.OpenAsync(Account + 13, master, Map, "Caja-" + tag, codec);
            using var reading = new System.Threading.CancellationTokenSource();
            var drain = Task.Run(async () =>
            {
                var buffer = new byte[65536];
                try { while (!reading.IsCancellationRequested && await pipe.FromServer.ReadAsync(buffer, reading.Token) > 0) { } }
                catch { }
            });
            try
            {
                if (!MapManager.Maps.ContainsKey(RealMap)) MapManager.Initialize();
                if (MapManager.Maps.TryGetValue(RealMap, out var real)) MapManager.Maps[Map] = real;
                if (MapManager.WalkableCells.TryGetValue(RealMap, out var cells)) MapManager.WalkableCells[Map] = cells;
                using (SessionContext.Push(pipe.Session)) DatabaseManager.LoadCharacter(master);
                Assert.Equal("ok", _package.Groups.Connect(pipe.Session, hero));

                int before = codec.Frames.Count;
                Assert.Equal("ok", await _package.Groups.SwitchAsync(pipe.Session, hero));

                var sent = codec.Frames.Skip(before).Select(f => f.Content).ToList();
                var box = Assert.Single(sent.OfType<Jondo.Unity.Protocol.Game.QuestsFollowedEvent>());
                Assert.DoesNotContain(box.Quests, q => q.QuestId == quest);
                Assert.Contains(sent.OfType<Jondo.Unity.Protocol.Game.QuestStepInformationEvent>(), e => e.Information.QuestId == quest);
                // The master's other quest, which the hero does not have, out of the box.
                Assert.Contains(sent.OfType<Jondo.Unity.Protocol.Game.QuestValidatedEvent>(), e => e.QuestId == other);
                Assert.DoesNotContain(sent.OfType<Jondo.Unity.Protocol.Game.QuestValidatedEvent>(), e => e.QuestId == quest);
                Assert.Contains(quest, FollowedQuests.Of(hero));
            }
            finally
            {
                reading.Cancel();
                _package.Groups.DisconnectAll(hero);
                _package.Groups.DisconnectAll(master);
                SessionRegistry.Unregister(pipe.Session);
                foreach (long character in new[] { master, hero })
                {
                    foreach (int followed in FollowedQuests.Of(character).ToList()) FollowedQuests.Unfollow(character, followed);
                    DatabaseManager.DeleteCharacter(character, Account + 13);
                }
            }
        }

        /// <summary>
        /// The recipe of Incarnam's cake read by the master is read by the hero beside him who carries
        /// his own: the cake asks for it to be crafted (Qa=1637&amp;Qo&gt;9805), and the hero was told
        /// nothing came out of the ingredients (dagostin, 2026-11-21).
        /// </summary>
        [Fact]
        public async Task A_quest_book_read_by_the_master_is_read_by_the_heroes_who_carry_it()
        {
            const int quest = 1637, readIt = 9805, recipe = 16517;
            QuestEngine.Load();
            string tag = Guid.NewGuid().ToString("N")[..6];
            long master = Character(Account + 14, "Receta-" + tag, 8);
            long carries = Character(Account + 14, "Lleva-" + tag, 1);
            long without = Character(Account + 14, "Sin-" + tag, 1);
            await using var pipe = await ClientPipe.OpenAsync(Account + 14, master, Map, "Receta-" + tag);
            try
            {
                Assert.Equal("ok", _package.Groups.Connect(pipe.Session, carries));
                Assert.Equal("ok", _package.Groups.Connect(pipe.Session, without));
                var withIt = CompanionSessions.SessionOf(carries)!;
                var withoutIt = CompanionSessions.SessionOf(without)!;
                using (SessionContext.Push(pipe.Session))
                {
                    QuestEngine.LoadFrom(master);
                    foreach (var session in new[] { pipe.Session, withIt, withoutIt })
                        using (SessionContext.Push(session)) Assert.NotNull(session.State.Quests!.Start(quest));
                    Assert.True(await Equipment.GiveAsync(pipe.Session, recipe, 1));
                    Assert.True(await Equipment.GiveAsync(withIt, recipe, 1));

                    var book = Equipment.All(pipe.Session).First(i => i.Template == recipe);
                    Assert.True(await ReadingItemHandler.TryReadAsync(pipe.Session, book));

                    Assert.True(QuestEngine.Log!.ObjectiveDone(readIt));
                    Assert.True(withIt.State.Quests!.ObjectiveDone(readIt));
                    Assert.False(withoutIt.State.Quests!.ObjectiveDone(readIt));
                    using (SessionContext.Push(withIt)) Assert.True(ItemCriteria.Holds("Qa=1637&Qo>9805&PO!16520"));
                    var lag = Assert.Single(_package.Groups.LagsOf(pipe.Session, without));
                    Assert.Equal((QuestLagReason.MissingItems, recipe), (lag.Reason, lag.ItemId));
                }
            }
            finally
            {
                _package.Groups.DisconnectAll(master);
                SessionRegistry.Unregister(pipe.Session);
                foreach (long character in new[] { master, carries, without })
                    DatabaseManager.DeleteCharacter(character, Account + 14);
            }
        }

        /// <summary>
        /// The other readings: a book of the bag bound to its objective (the legend of Stiff Yob,
        /// 5511) goes to the heroes who carry it too, and the elements of the map read by the master
        /// (Ternette's notice, 9772) to the heroes beside him.
        /// </summary>
        [Fact]
        public async Task A_book_or_a_notice_read_by_the_master_is_read_by_his_heroes()
        {
            const int legendQuest = 894, legendStep = 1510, metYob = 5510, readLegend = 5511, legend = 13176;
            const int noticeQuest = 1634, noticeStep = 2254, readNotice = 9772, notice = 489508;
            QuestEngine.Load();
            string tag = Guid.NewGuid().ToString("N")[..6];
            long master = Character(Account + 17, "Lector-" + tag, 8);
            long carries = Character(Account + 17, "Libro-" + tag, 1);
            long without = Character(Account + 17, "Nada-" + tag, 1);
            foreach (long character in new[] { master, carries, without })
            {
                DatabaseManager.SaveQuestProgress(character, new DatabaseManager.QuestRow(legendQuest, legendStep, metYob.ToString(), false));
                DatabaseManager.SaveQuestProgress(character, new DatabaseManager.QuestRow(noticeQuest, noticeStep, "", false));
            }
            await using var pipe = await ClientPipe.OpenAsync(Account + 17, master, Map, "Lector-" + tag);
            try
            {
                Assert.Equal("ok", _package.Groups.Connect(pipe.Session, carries));
                Assert.Equal("ok", _package.Groups.Connect(pipe.Session, without));
                var withIt = CompanionSessions.SessionOf(carries)!;
                var withoutIt = CompanionSessions.SessionOf(without)!;
                using (SessionContext.Push(pipe.Session))
                {
                    QuestEngine.LoadFrom(master);
                    Assert.True(await Equipment.GiveAsync(pipe.Session, legend, 1));
                    Assert.True(await Equipment.GiveAsync(withIt, legend, 1));

                    await QuestEngine.OnItemReadAsync(pipe.Session, legend);
                    Assert.True(QuestEngine.Log!.ObjectiveDone(readLegend));
                    Assert.True(withIt.State.Quests!.ObjectiveDone(readLegend));
                    Assert.False(withoutIt.State.Quests!.ObjectiveDone(readLegend));
                    var lag = Assert.Single(_package.Groups.LagsOf(pipe.Session, without), l => l.QuestId == legendQuest);
                    Assert.Equal((QuestLagReason.MissingItems, legend), (lag.Reason, lag.ItemId));

                    pipe.Session.State.ElementsUsed.Add(notice);
                    await QuestEngine.OnReadAsync(pipe.Session, Map);
                    Assert.True(QuestEngine.Log.ObjectiveDone(readNotice));
                    Assert.True(withIt.State.Quests.ObjectiveDone(readNotice));
                    Assert.True(withoutIt.State.Quests!.ObjectiveDone(readNotice));
                }
            }
            finally
            {
                _package.Groups.DisconnectAll(master);
                SessionRegistry.Unregister(pipe.Session);
                foreach (long character in new[] { master, carries, without })
                    DatabaseManager.DeleteCharacter(character, Account + 17);
            }
        }

        /// <summary>
        /// Incarnam's portal: the reply that crosses it does «Utiliza el portal para ir a Astrub»
        /// (13931) for the heroes too, who go through with their master -- they were taken to Astrub
        /// with nothing ticked, each to be brought back to cross it alone (dagostin, 2026-11-21).
        /// </summary>
        [Fact]
        public async Task A_reply_that_only_moves_the_master_moves_his_heroes_quests_too()
        {
            const long incarnam = 153880835, astrub = 192416776;
            const int quest = 2004, sawAnemo = 13767, crossed = 13931, portal = 4398;
            if (MapManager.GetMapInfo(incarnam) == null) MapManager.Initialize();
            Interactives.Initialize();
            TeleportManager.Initialize();
            Npcs.Initialize();
            QuestEngine.Load();
            string tag = Guid.NewGuid().ToString("N")[..6];
            long master = Character(Account + 15, "Portal-" + tag, 8);
            long hero = Character(Account + 15, "Cruza-" + tag, 1);
            // «Destino Astrub» asks for the quest before it (Qf=1635).
            foreach (long character in new[] { master, hero })
                DatabaseManager.SaveQuestProgress(character, new DatabaseManager.QuestRow(1635, 0, "", true));
            await using var pipe = await ClientPipe.OpenAsync(Account + 15, master, incarnam, "Portal-" + tag);
            using var reading = new System.Threading.CancellationTokenSource();
            var drain = Task.Run(async () =>
            {
                var buffer = new byte[65536];
                try { while (!reading.IsCancellationRequested && await pipe.FromServer.ReadAsync(buffer, reading.Token) > 0) { } }
                catch { }
            });
            try
            {
                Assert.Equal("ok", _package.Groups.Connect(pipe.Session, hero));
                var follower = CompanionSessions.SessionOf(hero)!;
                pipe.Session.State.CharacterLevel = follower.State.CharacterLevel = 20;
                using (SessionContext.Push(pipe.Session))
                {
                    QuestEngine.LoadFrom(master);
                    foreach (var session in new[] { pipe.Session, follower })
                        using (SessionContext.Push(session)) session.State.Quests!.Start(quest)!.Done.Add(sawAnemo);
                    Assert.Equal(incarnam, follower.State.MapId);

                    var actor = Assert.Single(Npcs.OnMap(incarnam), n => n.NpcId == portal);
                    await NpcHandler.InteractAsync(pipe.Session, new(Npcs.Talk, incarnam, checked((int)actor.ContextualId)));
                    await NpcHandler.ReplyAsync(pipe.Session, new(36980));

                    Assert.Equal(astrub, pipe.Session.State.MapId);
                    Assert.Equal(astrub, follower.State.MapId);
                    Assert.True(QuestEngine.Log!.ObjectiveDone(crossed));
                    Assert.True(follower.State.Quests!.ObjectiveDone(crossed));
                    Assert.Empty(_package.Groups.LagsOf(pipe.Session, hero));
                }
            }
            finally
            {
                reading.Cancel();
                _package.Groups.DisconnectAll(master);
                SessionRegistry.Unregister(pipe.Session);
                foreach (long character in new[] { master, hero })
                    DatabaseManager.DeleteCharacter(character, Account + 15);
            }
        }

        /// <summary>
        /// Kardorim's crypt: the guardian hands «Criptología» over as the master goes in, and the
        /// heroes who go in with him get it too -- they reached Kardorim without it, and the boss's
        /// objective could not move for them (dagostin, 2026-11-21).
        /// </summary>
        [Fact]
        public async Task A_quest_handed_over_at_a_dungeons_door_goes_to_the_heroes_who_go_in()
        {
            const long outside = 153881600;
            const int quest = 1638, guardianId = 2907, byKey = 24970, key = 8545;
            if (MapManager.GetMapInfo(outside) == null) MapManager.Initialize();
            DungeonManager.Initialize();
            Npcs.Initialize();
            DungeonDoor.Initialize();
            QuestEngine.Load();
            string tag = Guid.NewGuid().ToString("N")[..6];
            long master = Character(Account + 16, "Cripta-" + tag, 8);
            long hero = Character(Account + 16, "Baja-" + tag, 1);
            await using var pipe = await ClientPipe.OpenAsync(Account + 16, master, outside, "Cripta-" + tag);
            using var reading = new System.Threading.CancellationTokenSource();
            var drain = Task.Run(async () =>
            {
                var buffer = new byte[65536];
                try { while (!reading.IsCancellationRequested && await pipe.FromServer.ReadAsync(buffer, reading.Token) > 0) { } }
                catch { }
            });
            try
            {
                Assert.Equal("ok", _package.Groups.Connect(pipe.Session, hero));
                var follower = CompanionSessions.SessionOf(hero)!;
                pipe.Session.State.CharacterLevel = follower.State.CharacterLevel = 20;
                using (SessionContext.Push(pipe.Session))
                {
                    QuestEngine.LoadFrom(master);
                    Assert.True(await Equipment.GiveAsync(pipe.Session, key, 1));
                    Assert.True(await Equipment.GiveAsync(follower, key, 1));

                    var guardian = Assert.Single(Npcs.OnMap(outside), n => n.NpcId == guardianId);
                    await NpcHandler.InteractAsync(pipe.Session, new(Npcs.Talk, outside, checked((int)guardian.ContextualId)));
                    await NpcHandler.ReplyAsync(pipe.Session, new(byKey));

                    Assert.NotEqual(outside, pipe.Session.State.MapId);
                    Assert.Equal(pipe.Session.State.MapId, follower.State.MapId);
                    Assert.True(QuestEngine.Log!.Active(quest));
                    Assert.True(follower.State.Quests!.Active(quest));
                }
            }
            finally
            {
                reading.Cancel();
                _package.Groups.DisconnectAll(master);
                SessionRegistry.Unregister(pipe.Session);
                foreach (long character in new[] { master, hero })
                    DatabaseManager.DeleteCharacter(character, Account + 16);
            }
        }

        /// <summary>
        /// A master trades with a hero of his: the window opens at once, the hero takes what is
        /// laid down as soon as his master is ready. Asking another player's hero asks the character
        /// that player plays (#199).
        /// </summary>
        [Fact]
        public async Task A_master_trades_with_his_own_hero_and_anothers_goes_to_his_master()
        {
            string tag = Guid.NewGuid().ToString("N")[..6];
            long master = Character(Account + 13, "Dador-" + tag, 8);
            long hero = Character(Account + 13, "Tomador-" + tag, 9);
            long stranger = Character(Account + 14, "Vecino-" + tag, 1);
            long strangersHero = Character(Account + 14, "Escudero-" + tag, 2);
            await using var pipe = await ClientPipe.OpenAsync(Account + 13, master, Map, "Dador-" + tag);
            await using var other = await ClientPipe.OpenAsync(Account + 14, stranger, Map, "Vecino-" + tag);
            using var reading = new System.Threading.CancellationTokenSource();
            foreach (var p in new[] { pipe, other })
                _ = Task.Run(async () =>
                {
                    var buffer = new byte[65536];
                    try { while (!reading.IsCancellationRequested && await p.FromServer.ReadAsync(buffer, reading.Token) > 0) { } }
                    catch { }
                });
            long uid = DatabaseManager.NextItemUid();
            try
            {
                Assert.Equal("ok", _package.Groups.Connect(pipe.Session, hero));
                Assert.Equal("ok", _package.Groups.Connect(other.Session, strangersHero));
                var heroSession = CompanionSessions.SessionOf(hero)!;
                pipe.Session.State.Kamas = 5_000;
                long heroKamas = heroSession.State.Kamas;
                using (SessionContext.Push(pipe.Session))
                {
                    Assert.True(DatabaseManager.InsertCharacterItem(uid, master, 6902, 3, Equipment.Bag, null));
                    Equipment.Add(pipe.Session, uid, 6902, 3, Equipment.Bag, null);
                }

                // Another player's hero: asked of the character that player plays, who can accept.
                await TradeHandler.RequestAsync(pipe.Session, strangersHero);
                var asked = pipe.Session.State.Trade;
                Assert.NotNull(asked);
                Assert.Equal(stranger, asked!.TargetId);
                Assert.False(asked.Accepted);
                Assert.Same(asked, other.Session.State.Trade);
                Assert.Null(CompanionSessions.SessionOf(strangersHero)!.State.Trade);
                using (SessionContext.Push(other.Session)) Assert.True(await TradeHandler.CloseAsync());
                Assert.Null(pipe.Session.State.Trade);

                // His own: open at once, nobody to accept.
                await TradeHandler.RequestAsync(pipe.Session, hero);
                var trade = pipe.Session.State.Trade;
                Assert.NotNull(trade);
                Assert.True(trade!.Accepted);
                Assert.Same(trade, heroSession.State.Trade);

                using (SessionContext.Push(pipe.Session))
                {
                    await TradeHandler.MoveAsync(pipe.Session, 2, uid);
                    await TradeHandler.KamasAsync(pipe.Session, 3_000);
                    // His "ready" is enough: the hero always is.
                    await TradeHandler.ReadyAsync(pipe.Session, true);
                }

                Assert.True(trade.Ended);
                Assert.Null(pipe.Session.State.Trade);
                Assert.Null(heroSession.State.Trade);
                Assert.Equal(2_000, pipe.Session.State.Kamas);
                Assert.Equal(heroKamas + 3_000, heroSession.State.Kamas);
                Assert.Equal(1, Equipment.ByUid(pipe.Session, uid)!.Quantity);
                Assert.Contains(Equipment.All(heroSession), i => i.Template == 6902 && i.Quantity == 2 && i.Uid != uid);
            }
            finally
            {
                reading.Cancel();
                foreach (long id in new[] { master, hero })
                    foreach (var row in DatabaseManager.LoadInventory(id))
                        DatabaseManager.DestroyCharacterItem(id, row.Uid, 0);
                _package.Groups.DisconnectAll(master);
                _package.Groups.DisconnectAll(stranger);
                SessionRegistry.Unregister(pipe.Session);
                SessionRegistry.Unregister(other.Session);
            }
        }

        /// <summary>The real codec, keeping what it encodes.</summary>
        private sealed class Recording : Jondo.Unity.Protocol.Game.IGameCodec
        {
            private readonly Jondo.Unity.Protocol.Game.Wire.GameCodec _real = new();
            public readonly System.Collections.Concurrent.ConcurrentQueue<Jondo.Unity.Protocol.Game.GameFrame> Queue = new();
            public System.Collections.Generic.List<Jondo.Unity.Protocol.Game.GameFrame> Frames => Queue.ToList();
            public Jondo.Unity.Protocol.Game.GameFrame Decode(ReadOnlySpan<byte> payload) => _real.Decode(payload);
            public byte[] Encode(Jondo.Unity.Protocol.Game.GameFrame message)
            {
                Queue.Enqueue(message);
                return _real.Encode(message);
            }
        }

        /// <summary>A connected hero stands on his master's map beside him, and is in the world for his guild.</summary>
        [Fact]
        public async Task A_hero_stands_beside_his_master_and_is_online()
        {
            string tag = Guid.NewGuid().ToString("N")[..6];
            long master = Character(Account + 13, "Sol-" + tag, 8);
            long hero = Character(Account + 13, "Sombra-" + tag, 9);
            await using var pipe = await ClientPipe.OpenAsync(Account + 13, master, Map, "Sol-" + tag);
            try
            {
                pipe.Session.State.CellId = 300;
                Assert.False(SessionRegistry.IsOnline(hero));
                Assert.Equal("ok", _package.Groups.Connect(pipe.Session, hero));

                Assert.True(SessionRegistry.IsOnline(hero));
                var shown = Assert.Single(CompanionPresence.On(Map), h => h.Character.Id == hero);
                Assert.NotEqual(-1, shown.Cell);
                Assert.Equal(Map, CompanionSessions.SessionOf(hero)!.State.MapId);

                Assert.True(_package.Groups.Disconnect(master, hero));
                Assert.False(SessionRegistry.IsOnline(hero));
                Assert.DoesNotContain(CompanionPresence.On(Map), h => h.Character.Id == hero);
            }
            finally
            {
                _package.Groups.DisconnectAll(master);
                SessionRegistry.Unregister(pipe.Session);
            }
        }

        /// <summary>
        /// The master walks: each hero walks to a cell of his own beside where the master stops --
        /// not onto him, not onto another hero, not back to where the master set off.
        /// </summary>
        [Fact]
        public async Task Heroes_follow_to_cells_of_their_own_beside_where_their_master_stops()
        {
            if (!MapManager.WalkableCells.ContainsKey(RealMap)) MapManager.Initialize();
            Assert.True(MapManager.WalkableCells.TryGetValue(RealMap, out var cells) && cells.Count >= 20);
            MapManager.WalkableCells[Map] = cells;
            string tag = Guid.NewGuid().ToString("N")[..6];
            long master = Character(Account + 15, "Guia2-" + tag, 8);
            long first = Character(Account + 15, "Uno-" + tag, 9);
            long second = Character(Account + 15, "Dos-" + tag, 1);
            await using var pipe = await ClientPipe.OpenAsync(Account + 15, master, Map, "Guia2-" + tag);
            using var reading = new System.Threading.CancellationTokenSource();
            var drain = Task.Run(async () =>
            {
                var buffer = new byte[65536];
                try { while (!reading.IsCancellationRequested && await pipe.FromServer.ReadAsync(buffer, reading.Token) > 0) { } }
                catch { }
            });
            try
            {
                int start = cells.First(), end = cells.ElementAt(cells.Count / 2);
                pipe.Session.State.CellId = start;
                Assert.Equal("ok", _package.Groups.Connect(pipe.Session, first));
                Assert.Equal("ok", _package.Groups.Connect(pipe.Session, second));

                pipe.Session.State.CellId = end;
                await CompanionPresence.MasterWalkedAsync(pipe.Session, new List<int> { start, end });

                int a = CompanionSessions.SessionOf(first)!.State.CellId, b = CompanionSessions.SessionOf(second)!.State.CellId;
                Assert.NotEqual(end, a);
                Assert.NotEqual(end, b);
                Assert.NotEqual(a, b);
                Assert.True(Jondo.Unity.World.Maps.MapGeometry.Distance(end, a) <= 3);
                Assert.True(Jondo.Unity.World.Maps.MapGeometry.Distance(end, b) <= 3);
            }
            finally
            {
                reading.Cancel();
                _package.Groups.DisconnectAll(master);
                SessionRegistry.Unregister(pipe.Session);
            }
        }

        /// <summary>
        /// Heroes are in their master's party, the game's own window: he leads it, a hero never
        /// does, and it breaks up when the last of them is let go.
        /// </summary>
        [Fact]
        public async Task Heroes_are_in_their_masters_party_and_he_leads_it()
        {
            string tag = Guid.NewGuid().ToString("N")[..6];
            long master = Character(Account + 17, "Jefe-" + tag, 8);
            long first = Character(Account + 17, "Paje-" + tag, 9);
            long second = Character(Account + 17, "Escudero-" + tag, 1);
            await using var pipe = await ClientPipe.OpenAsync(Account + 17, master, Map, "Jefe-" + tag);
            using var reading = new System.Threading.CancellationTokenSource();
            var drain = Task.Run(async () =>
            {
                var buffer = new byte[65536];
                try { while (!reading.IsCancellationRequested && await pipe.FromServer.ReadAsync(buffer, reading.Token) > 0) { } }
                catch { }
            });
            try
            {
                Assert.Equal("ok", _package.Groups.Connect(pipe.Session, first));
                Assert.Equal("ok", _package.Groups.Connect(pipe.Session, second));

                var party = Parties.Of(master);
                Assert.NotNull(party);
                Assert.Equal(master, party!.LeaderId);
                Assert.Equal(new[] { master, first, second }, Parties.MembersOf(party));

                Assert.True(_package.Groups.Disconnect(master, first));
                Assert.Equal(new[] { master, second }, Parties.MembersOf(party));
                Assert.True(_package.Groups.Disconnect(master, second));
                Assert.Null(Parties.Of(master));
                Assert.Null(Parties.Of(second));
            }
            finally
            {
                reading.Cancel();
                _package.Groups.DisconnectAll(master);
                SessionRegistry.Unregister(pipe.Session);
            }
        }

        /// <summary>
        /// A hero made from the window: by the creation screen's rules
        /// -- a name that follows them, one nobody has, a slot left on the account --, with his
        /// class's colours, and connected beside his master at once.
        /// </summary>
        [Fact]
        public async Task A_hero_is_made_by_the_creation_rules_and_connected_at_once()
        {
            // An account of its own each run: the slots are counted on it.
            long account = Account + 100_000 + Random.Shared.Next(1_000_000);
            string letters = new string(Enumerable.Range(0, 7).Select(_ => (char)('a' + Random.Shared.Next(26))).ToArray());
            long master = Character(account, "Padre-" + letters, 8);
            await using var pipe = await ClientPipe.OpenAsync(account, master, Map, "Padre-" + letters);
            using var reading = new System.Threading.CancellationTokenSource();
            var drain = Task.Run(async () =>
            {
                var buffer = new byte[65536];
                try { while (!reading.IsCancellationRequested && await pipe.FromServer.ReadAsync(buffer, reading.Token) > 0) { } }
                catch { }
            });
            var colors = Enumerable.Repeat(-1L, 6).ToList();
            try
            {
                Assert.Equal("name", CharacterCreationHandler.Make(account, 1, "no-capital" + letters, 5, 0, 0, colors).Why);
                Assert.Equal("taken", CharacterCreationHandler.Make(account, 1, "Padre-" + letters, 5, 0, 0, colors).Why);
                Assert.Equal("breed", CharacterCreationHandler.Make(account, 1, "Hijo-" + letters, 0, 0, 0, colors).Why);

                var (id, why) = CharacterCreationHandler.Make(account, 1, "Hijo-" + letters, 5, 1, 0, colors);
                Assert.Equal("", why);
                var made = DatabaseManager.GetCharacterById(id);
                Assert.NotNull(made);
                Assert.Equal(5, made!.Breed);
                Assert.Equal(1, made.Sex);
                Assert.Equal(1, made.Level);

                Assert.Equal("ok", _package.Groups.Connect(pipe.Session, id));
                Assert.Equal(new[] { id }, _package.Groups.Of(master).Select(h => h.CharacterId));

                // The slots run out: ServerSettings.CharacterSlots, two made already.
                for (int i = 0; i < Jondo.Unity.Server.Network.Connection.ConnectionService.MaxCharactersPerServer - 2; i++)
                    Assert.Equal("", CharacterCreationHandler.Make(account, 1, $"Otro-{letters}-{(char)('a' + i)}", 1, 0, 0, colors).Why);
                Assert.Equal("full", CharacterCreationHandler.Make(account, 1, "Ultimo-" + letters, 1, 0, 0, colors).Why);
            }
            finally
            {
                reading.Cancel();
                _package.Groups.DisconnectAll(master);
                SessionRegistry.Unregister(pipe.Session);
            }
        }

        [Fact]
        public async Task A_hero_comes_into_his_masters_fight_as_his_to_play()
        {
            string tag = Guid.NewGuid().ToString("N")[..6];
            long master = Character(Account, "Jefe-" + tag, 8);
            long hero = Character(Account, "Escudero-" + tag, 1);
            long busy = Character(Account, "Ocupado-" + tag, 9);
            await using var pipe = await ClientPipe.OpenAsync(Account, master, Map, "Jefe-" + tag);
            try
            {
                Assert.Equal("ok", _package.Groups.Connect(pipe.Session, hero));
                Assert.Equal("ok", _package.Groups.Connect(pipe.Session, busy));
                var busySession = CompanionSessions.SessionOf(busy)!;
                busySession.State.IsInFight = true;
                busySession.State.FightId = 990_311;

                var fight = await OpenFightAsync(pipe);

                var fighter = Assert.Single(fight.Azul, f => f.Id == hero);
                Assert.Null(fight.Buscar(busy));
                Assert.Equal(990_311, busySession.State.FightId);
                Assert.Equal(0, fighter.TeamId);
                Assert.True(fighter.IsPlayedAlly);
                Assert.True(fighter.ControlledBy(master));
                Assert.False(fighter.ControlledBy(busy));
                Assert.True(fighter.IsReady);
                Assert.True(fighter.IsCharacter);
                Assert.Equal(1, fighter.Breed);
                // His class's spells, his own, to cast from his master's client.
                Assert.NotEmpty(fighter.HechizosDeInvocado);
                var jyy = ProtoMessage.Parse(FightHandler.PlayedAllyBar(fighter, master)).Fields;
                Assert.Equal(hero, jyy.Single(f => f.FieldNumber == 3).VarIntValue);
                Assert.Equal(master, jyy.Single(f => f.FieldNumber == 4).VarIntValue);
                Assert.Equal(fighter.HechizosDeInvocado.Count + 1, jyy.Count(f => f.FieldNumber == 6));
                Assert.True(jyy.Count(f => f.FieldNumber == 7) > 1);
                Assert.NotEqual(fight.Azul.Single(f => f.Id == master).CellId, fighter.CellId);
                Assert.True(CompanionSessions.SessionOf(hero)!.State.IsInFight);

                // In a fight, he stays connected until it is over.
                Assert.False(_package.Groups.Disconnect(master, hero));
            }
            finally
            {
                await RemoveFightAsync(pipe);
                _package.Groups.DisconnectAll(master);
                SessionRegistry.Unregister(pipe.Session);
            }
        }

        [Fact]
        public async Task A_player_who_joins_an_open_fight_brings_his_own_heroes_within_the_places_left()
        {
            string tag = Guid.NewGuid().ToString("N")[..6];
            long joinerAccount = Account + 1;
            long leader = Character(Account, "Guia-" + tag, 8);
            long joiner = Character(joinerAccount, "Socio-" + tag, 9);
            long squire = Character(joinerAccount, "Paje-" + tag, 1);
            long spare = Character(joinerAccount, "Reserva-" + tag, 2);
            await using var leaderPipe = await ClientPipe.OpenAsync(Account, leader, Map, "Guia-" + tag);
            await using var joinerPipe = await ClientPipe.OpenAsync(joinerAccount, joiner, Map, "Socio-" + tag);
            try
            {
                Assert.Equal("ok", _package.Groups.Connect(joinerPipe.Session, squire));
                Assert.Equal("ok", _package.Groups.Connect(joinerPipe.Session, spare));

                var fight = await OpenFightAsync(leaderPipe);
                Assert.Equal(1, fight.PeopleIn(FightInstance.Azules));
                // Three places: the leader, the one who joins and one of his heroes.
                fight.PeopleCap = 3;

                Assert.True(await FightHandler.JoinFightAsync(joinerPipe.Session, fight, FightInstance.Azules, autoJoining: true));

                Assert.Equal(3, fight.PeopleIn(FightInstance.Azules));
                var hero = Assert.Single(fight.Azul, f => f.Id == squire);
                Assert.Null(fight.Buscar(spare));
                Assert.False(CompanionSessions.SessionOf(spare)!.State.IsInFight);

                // His, not the leader's: played from his client, his bar sent there.
                Assert.True(hero.IsPlayedAlly);
                Assert.True(hero.ControlledBy(joiner));
                Assert.False(hero.ControlledBy(leader));
                Assert.True(hero.IsReady);
                Assert.Equal(FightInstance.Azules, hero.TeamId);
                Assert.NotEmpty(hero.HechizosDeInvocado);
                var jyy = ProtoMessage.Parse(FightHandler.PlayedAllyBar(hero, joiner)).Fields;
                Assert.Equal(squire, jyy.Single(f => f.FieldNumber == 3).VarIntValue);
                Assert.Equal(joiner, jyy.Single(f => f.FieldNumber == 4).VarIntValue);

                // Placed as the one who joins is: a placement cell of his side nobody else holds,
                // and in the turn order.
                Assert.Contains(hero.CellId, fight.BluePlacementCells);
                Assert.Equal(fight.Azul.Count, fight.Azul.Select(f => f.CellId).Distinct().Count());
                Assert.Contains(fight.TurnOrder, f => f.Id == squire);

                var squireSession = CompanionSessions.SessionOf(squire)!;
                Assert.True(squireSession.State.IsInFight);
                Assert.Equal(fight.FightId, squireSession.State.FightId);
                Assert.False(_package.Groups.Disconnect(joiner, squire));
            }
            finally
            {
                await RemoveFightAsync(joinerPipe);
                await RemoveFightAsync(leaderPipe);
                _package.Groups.DisconnectAll(joiner);
                SessionRegistry.Unregister(joinerPipe.Session);
                SessionRegistry.Unregister(leaderPipe.Session);
            }
        }

        /// <summary>Teleportation, the Xelor's spell born with a round of cooldown (InitialCooldown 1).</summary>
        private const int Teleportation = 13249;

        /// <summary>
        /// A hero is born waiting for his spells as a player is: a Xelor brought in at the opening
        /// cannot teleport in round one. His session is no registered one, so the player's own
        /// burst, which sets the initial cooldowns, never ran for him.
        /// </summary>
        [Fact]
        public async Task A_hero_brought_in_at_the_opening_starts_with_his_initial_cooldowns()
        {
            string tag = Guid.NewGuid().ToString("N")[..6];
            long master = Character(Account, "Jefe-" + tag, 8);
            long hero = Character(Account, "Cronos-" + tag, 5);
            await using var pipe = await ClientPipe.OpenAsync(Account, master, Map, "Jefe-" + tag);
            try
            {
                Assert.Equal("ok", _package.Groups.Connect(pipe.Session, hero));
                var fight = await OpenFightAsync(pipe);
                var xelor = Assert.Single(fight.Azul, f => f.Id == hero);
                Assert.Contains(xelor.HechizosDeInvocado, s => s.Spell == Teleportation);
                Assert.Equal(1, FightHandler.LimitesDelQueLanza(xelor, Teleportation).EsperaInicial);

                await StartFightAsync(pipe, fight);

                Assert.Equal(1, fight.RoundNumber);
                Assert.Equal(1, xelor.Recarga.GetValueOrDefault(Teleportation));
            }
            finally
            {
                await RemoveFightAsync(pipe);
                _package.Groups.DisconnectAll(master);
                SessionRegistry.Unregister(pipe.Session);
            }
        }

        /// <summary>
        /// And a hero who comes in behind a player joining an open fight: born waiting the same.
        /// </summary>
        [Fact]
        public async Task A_hero_brought_in_by_a_player_who_joins_starts_with_his_initial_cooldowns()
        {
            string tag = Guid.NewGuid().ToString("N")[..6];
            long joinerAccount = Account + 3;
            long leader = Character(Account, "Guia-" + tag, 8);
            long joiner = Character(joinerAccount, "Socio-" + tag, 9);
            long hero = Character(joinerAccount, "Cronos-" + tag, 5);
            await using var leaderPipe = await ClientPipe.OpenAsync(Account, leader, Map, "Guia-" + tag);
            await using var joinerPipe = await ClientPipe.OpenAsync(joinerAccount, joiner, Map, "Socio-" + tag);
            try
            {
                Assert.Equal("ok", _package.Groups.Connect(joinerPipe.Session, hero));
                var fight = await OpenFightAsync(leaderPipe);
                fight.PeopleCap = 3;
                Assert.True(await FightHandler.JoinFightAsync(joinerPipe.Session, fight, FightInstance.Azules, autoJoining: true));
                var xelor = Assert.Single(fight.Azul, f => f.Id == hero);
                Assert.True(xelor.ControlledBy(joiner));
                Assert.Contains(xelor.HechizosDeInvocado, s => s.Spell == Teleportation);

                await StartFightAsync(leaderPipe, fight);

                Assert.Equal(1, fight.RoundNumber);
                Assert.Equal(1, xelor.Recarga.GetValueOrDefault(Teleportation));
            }
            finally
            {
                await RemoveFightAsync(joinerPipe);
                await RemoveFightAsync(leaderPipe);
                _package.Groups.DisconnectAll(joiner);
                SessionRegistry.Unregister(joinerPipe.Session);
                SessionRegistry.Unregister(leaderPipe.Session);
            }
        }

        private static async Task StartFightAsync(ClientPipe pipe, FightInstance fight)
        {
            using var context = SessionContext.Push(pipe.Session);
            await FightHandler.InTurnAsync(fight, () => FightHandler.StartFightAsync(fight));
        }

        [Fact]
        public async Task A_player_who_joins_a_full_side_brings_no_hero()
        {
            string tag = Guid.NewGuid().ToString("N")[..6];
            long joinerAccount = Account + 2;
            long leader = Character(Account, "Guia-" + tag, 8);
            long joiner = Character(joinerAccount, "Socio-" + tag, 9);
            long squire = Character(joinerAccount, "Paje-" + tag, 1);
            await using var leaderPipe = await ClientPipe.OpenAsync(Account, leader, Map, "Guia-" + tag);
            await using var joinerPipe = await ClientPipe.OpenAsync(joinerAccount, joiner, Map, "Socio-" + tag);
            try
            {
                Assert.Equal("ok", _package.Groups.Connect(joinerPipe.Session, squire));
                var fight = await OpenFightAsync(leaderPipe);
                fight.PeopleCap = 2;

                Assert.True(await FightHandler.JoinFightAsync(joinerPipe.Session, fight, FightInstance.Azules, autoJoining: true));

                Assert.Equal(2, fight.PeopleIn(FightInstance.Azules));
                Assert.Null(fight.Buscar(squire));
                Assert.False(CompanionSessions.SessionOf(squire)!.State.IsInFight);
            }
            finally
            {
                await RemoveFightAsync(joinerPipe);
                await RemoveFightAsync(leaderPipe);
                _package.Groups.DisconnectAll(joiner);
                SessionRegistry.Unregister(joinerPipe.Session);
                SessionRegistry.Unregister(leaderPipe.Session);
            }
        }

        [Fact]
        public async Task A_heros_fight_bar_keeps_the_slots_he_saved()
        {
            string tag = Guid.NewGuid().ToString("N")[..6];
            long master = Character(Account, "Jefe-" + tag, 8);
            long hero = Character(Account, "Escudero-" + tag, 1);
            await using var pipe = await ClientPipe.OpenAsync(Account, master, Map, "Jefe-" + tag);
            try
            {
                Assert.Equal("ok", _package.Groups.Connect(pipe.Session, hero));
                var heroSession = CompanionSessions.SessionOf(hero)!;

                // Every spell he knows, in the reverse order, with gaps, and the weapon on slot 5,
                // as he would leave them playing him out of a fight.
                var saved = new System.Collections.Generic.List<(int Slot, int Spell)>();
                using (SessionContext.Push(heroSession))
                {
                    var state = heroSession.State;
                    var known = FightSpellLayout.Current(state.Breed, state.CharacterLevel, heroSession.AccountId)
                        .Spells.Select(spell => spell.Spell).ToList();
                    Assert.True(known.Count >= 2);
                    foreach (int slot in SpellChoices.Bar.Keys.ToList()) SpellChoices.RemoveFromBar(slot);
                    saved.Add((5, FightProtocol.HechizoCuerpoACuerpo));
                    int next = 2;
                    foreach (int spell in Enumerable.Reverse(known))
                    {
                        if (next == 5) next++;
                        saved.Add((next, spell));
                        next += 2;
                    }
                    foreach (var (slot, spell) in saved) SpellChoices.PutInBar(slot, spell);
                }

                var fight = await OpenFightAsync(pipe);
                var fighter = Assert.Single(fight.Azul, f => f.Id == hero);
                var jyy = ProtoMessage.Parse(FightHandler.PlayedAllyBar(fighter, master)).Fields;
                var sent = jyy.Where(f => f.FieldNumber == 7).Select(f =>
                {
                    var entry = ProtoMessage.Parse(f.BytesValue).Fields;
                    int slot = (int)(entry.Find(e => e.FieldNumber == 2)?.VarIntValue ?? 0);
                    var inner = entry.Find(e => e.FieldNumber == 6);
                    int spell = inner == null ? -1
                        : (int)(ProtoMessage.Parse(inner.BytesValue).Fields.Find(e => e.FieldNumber == 2)?.VarIntValue ?? 0);
                    return (Slot: slot, Spell: spell);
                }).ToList();

                Assert.Equal(saved.OrderBy(entry => entry.Slot).ToList(), sent);
            }
            finally
            {
                await RemoveFightAsync(pipe);
                _package.Groups.DisconnectAll(master);
                SessionRegistry.Unregister(pipe.Session);
            }
        }

        [Fact]
        public void A_heros_bar_adds_what_he_has_on_no_slot_after_his_last_shortcut()
        {
            const int weapon = 0;
            var saved = new (int Slot, int Spell)[] { (13, 300), (2, 100), (5, 200), (7, 999) };
            var spells = new (int Spell, int Grade)[] { (100, 1), (200, 1), (300, 1), (400, 2) };

            var arranged = Heroes.Server.HeroGroups.KeepSavedSlots(weapon, withWeapon: true, saved, spells);

            // 999 is a spell he no longer has; the weapon and 400 were on no slot.
            Assert.Equal(new (int, int)[] { (2, 100), (5, 200), (13, 300), (14, weapon), (15, 400) }, arranged);
            Assert.Equal(new (int, int)[] { (2, 100), (4, weapon), (5, 200) },
                Heroes.Server.HeroGroups.KeepSavedSlots(weapon, true, [(5, 200), (4, weapon), (2, 100)], [(100, 1), (200, 1)]));
            // A character fighting as a monster carries no weapon.
            Assert.Equal(new (int, int)[] { (1, 200), (2, 100) },
                Heroes.Server.HeroGroups.KeepSavedSlots(weapon, false, [(0, weapon), (1, 200)], [(100, 1), (200, 1)]));
        }

        [Theory]
        [InlineData(true, false, false)]
        [InlineData(true, true, false)]
        [InlineData(false, false, false)]
        [InlineData(true, false, true)]
        public async Task A_normal_fight_completion_pays_each_participant_once(bool withHeroes, bool disconnect, bool collect)
        {
            if (collect) _package.Configure(new { LeaderKamas = true });
            string tag = Guid.NewGuid().ToString("N")[..6];
            long master = Character(Account, "Jefe-" + tag, 8);
            long hero = Character(Account, "Escudero-" + tag, 1);
            await using var pipe = await ClientPipe.OpenAsync(Account, master, Map, "Jefe-" + tag);
            try
            {
                if (withHeroes)
                    Assert.Equal("ok", _package.Groups.Connect(pipe.Session, hero));
                else
                {
                    Dispose();
                    Assert.Null(FightParticipants.Policy);
                }
                var participant = withHeroes ? CompanionSessions.SessionOf(hero)! : pipe.Session;
                long xp = participant.State.Experience;
                long kamas = participant.State.Kamas;
                long masterKamas = pipe.Session.State.Kamas;
                var fight = await OpenFightAsync(pipe);
                Assert.Equal(withHeroes ? 2 : 1, fight.PeopleIn(FightInstance.Azules));
                if (disconnect)
                {
                    _package.Groups.MasterLeft(pipe.Session);
                    Assert.Null(CompanionSessions.SessionOf(hero));
                    Assert.Same(fight, FightHandler.FightToRejoin(master));
                    Assert.Null(FightHandler.FightToRejoin(hero));
                    _package.Groups.Regroup(pipe.Session);
                }
                fight.CancelPlacementTimer();
                fight.StartFight();
                var monster = Assert.Single(fight.Rojo);
                monster.XpReward = 1000;
                monster.CurrentHP = 0;

                using var context = SessionContext.Push(pipe.Session);
                Assert.True(await FightHandler.CheckFightOverAsync(pipe.ToClient, fight));
                Assert.Equal(FightInstance.WaitsForTheJwz, fight.FinPendiente);
                Assert.Equal(kamas, participant.State.Kamas);

                await FightHandler.HandleCombatConfirmationAsync(pipe.Session, new FightTurnReadyRequest(false));
                Assert.Null(FightHandler.FightById(fight.FightId));
                Assert.False(participant.State.IsInFight);
                Assert.Equal(0, participant.State.FightId);
                long paidXp = participant.State.Experience;
                long paidKamas = participant.State.Kamas;
                long paidMasterKamas = pipe.Session.State.Kamas;
                Assert.True(paidXp > xp);
                long pool = ServerSettings.WithBonus(10L + monster.Level * 5L, ServerSettings.Current.KamasBonusPercent);
                long share = withHeroes ? pool / 2 : pool;
                Assert.Equal(collect ? 0 : share, paidKamas - kamas);
                Assert.Equal(collect ? 2 * share : share, paidMasterKamas - masterKamas);
                if (disconnect)
                    Assert.Equal(paidKamas, CompanionSessions.SessionOf(hero)!.State.Kamas);

                await FightHandler.HandleCombatConfirmationAsync(pipe.Session, new FightTurnReadyRequest(false));
                fight.CheckFightEnd();
                Assert.True(await FightHandler.CheckFightOverAsync(pipe.ToClient, fight));
                Assert.Equal(paidXp, participant.State.Experience);
                Assert.Equal(paidKamas, participant.State.Kamas);
                Assert.Equal(paidMasterKamas, pipe.Session.State.Kamas);
            }
            finally
            {
                await RemoveFightAsync(pipe);
                _package.Groups.DisconnectAll(master);
            }
        }

#if JONDO_PROTOCOL_DECEMBER
        // Bellaphone and CharacterLineagesEvent belong to 3.8, not the stable 3.6 codec.
        [Theory]
        [InlineData(21, true, false, 1000)]
        [InlineData(8, true, false, 1000)]
        [InlineData(21, true, true, 1000)]
        [InlineData(21, false, false, 1000)]
        [InlineData(21, true, false, 0)]
        public async Task A_Bellaphone_hero_earns_his_own_lineage_once_and_persists_it(
            int mastersBreed, bool victory, bool disconnect, int monsterExperience)
        {
            string tag = Guid.NewGuid().ToString("N")[..6];
            long master = Character(Account, "Lignee-M" + tag, mastersBreed);
            long hero = Character(Account, "Lignee-H" + tag, 21);
            const int mastersLineage = 5, herosLineage = 6;
            Assert.NotEmpty(Lineages.OfBreed(21));
            Assert.True(Lineages.Follow(hero, 21, mastersLineage));
            Lineages.Earn(hero, 21, 123);
            Assert.True(Lineages.Follow(hero, 21, herosLineage));
            long before = Lineages.Of(herosLineage).Experience[1] - 1;
            Lineages.Earn(hero, 21, before);
            if (mastersBreed == 21) Assert.True(Lineages.Follow(master, 21, mastersLineage));

            var codec = new Recording();
            await using var pipe = await ClientPipe.OpenAsync(Account, master, Map, "Lignee-M" + tag, codec);
            using (SessionContext.Push(pipe.Session)) DatabaseManager.LoadCharacter(master);
            using var reading = new System.Threading.CancellationTokenSource();
            var drain = Task.Run(async () =>
            {
                var buffer = new byte[65536];
                try { while (await pipe.FromServer.ReadAsync(buffer, reading.Token) > 0) { } }
                catch (OperationCanceledException) { }
            });
            try
            {
                Assert.Equal("ok", _package.Groups.Connect(pipe.Session, hero));
                var participant = CompanionSessions.SessionOf(hero)!;
                long characterXp = participant.State.Experience;
                long mastersCharacterXp = pipe.Session.State.Experience;
                var fight = await OpenFightAsync(pipe);
                Assert.Equal(2, fight.PeopleIn(FightInstance.Azules));
                if (disconnect)
                {
                    _package.Groups.MasterLeft(pipe.Session);
                    _package.Groups.Regroup(pipe.Session);
                }
                fight.CancelPlacementTimer();
                fight.StartFight();
                var monster = Assert.Single(fight.Rojo);
                monster.XpReward = monsterExperience;
                if (victory) monster.CurrentHP = 0;
                else foreach (var fighter in fight.Azul) fighter.CurrentHP = 0;

                using var context = SessionContext.Push(pipe.Session);
                Assert.True(await FightHandler.CheckFightOverAsync(pipe.ToClient, fight));
                await FightHandler.HandleCombatConfirmationAsync(pipe.Session, new FightTurnReadyRequest(false));
                Assert.Null(FightHandler.FightById(fight.FightId));
                long paid = participant.State.Experience - characterXp;
                if (victory && monsterExperience > 0) Assert.True(paid > 0);
                else Assert.Equal(0, paid);

                long expected = before + paid;
                Assert.Equal(expected, Lineages.For(hero, 21).ExperienceOf(herosLineage));
                Assert.Equal(123, Lineages.For(hero, 21).ExperienceOf(mastersLineage));
                Assert.Equal(herosLineage, Lineages.FollowedBy(hero, 21));
                if (paid > 0) Assert.Equal(2, Lineages.For(hero, 21).Level);

                var end = Assert.Single(codec.Frames.Select(f => f.Content).OfType<FightEndEvent>());
                var row = Assert.Single(end.Results, r => r.Fighter.FighterId == hero);
                var sheet = Assert.IsType<FighterListEntryCaseCharacter>(row.Fighter.FighterCase).Value;
                var experience = Assert.Single(sheet.Additional.Select(a => a.AdditionalData)
                    .OfType<FightResultAdditionalDataCaseExperienceData>()).Value;
                Assert.Equal(paid, experience.ExperienceFightDelta);
                if (paid > 0)
                {
                    Assert.NotNull(experience.Lineage);
                    Assert.Equal(herosLineage, experience.Lineage.LineageId);
                    Assert.Equal(before, experience.Lineage.PreviousExperience);
                    Assert.Equal(expected, experience.Lineage.Experience);
                }
                else Assert.Null(experience.Lineage);

                // Reload from SQLite, not just the lineage cache, then repeat settlement requests.
                Lineages.Forget(hero);
                Assert.Equal(expected, Lineages.For(hero, 21).ExperienceOf(herosLineage));
                long masterPaid = pipe.Session.State.Experience;
                await FightHandler.HandleCombatConfirmationAsync(pipe.Session, new FightTurnReadyRequest(false));
                Assert.True(await FightHandler.CheckFightOverAsync(pipe.ToClient, fight));
                Assert.Equal(expected, Lineages.For(hero, 21).ExperienceOf(herosLineage));
                Assert.Equal(characterXp + paid, participant.State.Experience);
                Assert.Equal(masterPaid, pipe.Session.State.Experience);
                if (mastersBreed == 21)
                    Assert.Equal(masterPaid - mastersCharacterXp, Lineages.For(master, 21).ExperienceOf(mastersLineage));
            }
            finally
            {
                await RemoveFightAsync(pipe);
                _package.Groups.DisconnectAll(master);
                reading.Cancel();
                await drain;
            }
        }

#endif

        private static async Task<FightInstance> OpenFightAsync(ClientPipe pipe, bool solo = false)
        {
            using var context = SessionContext.Push(pipe.Session);
            var group = new MobSpawnManager.MobGroup
            {
                MobId = -pipe.Session.CharacterId,
                Members = [new() { Monster = new() { Id = 0, Look = "{1}" }, Level = 10 }],
            };
            await FightHandler.InitiateFightFromMobCollision(pipe.ToClient, group, Map, arenaMapId: RealMap, solo: solo);
            return Assert.IsType<FightInstance>(FightHandler.FightById(pipe.Session.State.FightId));
        }

        private static async Task RemoveFightAsync(ClientPipe pipe)
        {
            using var context = SessionContext.Push(pipe.Session);
            if (FightHandler.FightById(pipe.Session.State.FightId) is { } fight)
                await FightHandler.AbandonFromOutsideAsync(fight, pipe.Session.CharacterId);
        }

        /// <summary>
        /// The free texts the master's client has been sent so far and will write: an lqn of type 0
        /// and id 0 (FreeText). Of type 1 the client takes id 0 for an error number and writes
        /// «L'erreur n°0 est survenue.» instead -- those are left out.
        /// </summary>
        private static async Task<System.Collections.Generic.List<string>> WarningsAsync(ClientPipe pipe)
        {
            var texts = new System.Collections.Generic.List<string>();
            while (true)
            {
                var read = Jondo.Protocol.NetworkMessage.ReadFrameAsync(pipe.FromServer);
                if (await Task.WhenAny(read, Task.Delay(TimeSpan.FromMilliseconds(500))) != read) return texts;
                byte[] frame = await read;
                var decoded = new Jondo.Unity.Protocol.Game.Wire.GameCodec().Decode(frame);
                if (decoded.Content is TextInformationEvent { MessageId: 0 } message && (int)message.MessageType == 0)
                    texts.AddRange(message.Parameters);
            }
        }

        [Fact]
        public void A_quest_fight_is_played_alone_when_it_says_so_or_its_board_places_one_player()
        {
            // Caporale Mynerve's tower top flags one cell for the players: «Le combat se lance et
            // s'effectue seul» (Dofus pour les noobs, «Mise à l'épreuve»), Keka-Bron/JondoEmu#209.
            const long mynervesTower = 153356292, ratsCellar = 153486338;
            Assert.True(FightHandler.PlayedAlone(null, mynervesTower));
            // Not the arena the server picks for her fight (153885696, seen in the client), which flags
            // no placement at all: the board is the tower she is talked to on.
            Assert.False(FightHandler.PlayedAlone(null, 153885696));
            // A board of eight is no word either way: a group's unless the fight says otherwise.
            Assert.False(FightHandler.PlayedAlone(null, ratsCellar));
            Assert.True(FightHandler.PlayedAlone(true, ratsCellar));
            // The fight's own word over the board's.
            Assert.False(FightHandler.PlayedAlone(false, mynervesTower));
            Assert.False(FightHandler.PlayedAlone(null, Map));

            // And the guides' word, fight by fight (npc_fights.json «solo»).
            NpcFights.Forget();
            Assert.True(NpcFights.For(2894, mynervesTower, 25088)?.Solo);
            // «Quedarte y luchar contra el fuego maléfico»: alone, «il s'effectue seul», on a board of ten.
            Assert.True(NpcFights.For(2904, 153879809, 25146)?.Solo);
            // The Rat Soiffé of «Mort au rat !»: «faisable à plusieurs».
            Assert.False(NpcFights.For(2912, 153358340, 25037)?.Solo);
        }

        [Theory]
        [InlineData(true, "Custom", 100, 100, false)]
        [InlineData(true, "Original", 0, 0, false)]
        [InlineData(true, "Balanced", 0, 0, true)]
        [InlineData(true, "Full", 100, 100, true)]
        [InlineData(true, "Partial", 50, 25, true)]
        [InlineData(false, "Partial", 0, 0, false)]
        public async Task A_solo_fight_keeps_heroes_out_but_shares_the_win_after_confirmation(
            bool solo, string preset, int xpShare, int kamaShare, bool credit)
        {
            if (preset == "Partial")
                _package.Configure(new { SyncOtherFights = false, XpPercent = 50, KamasPercent = 25,
                    SyncFightAchievements = true, AutoJoinFights = false, RequireSameMap = true });
            else _package.Configure(new { Preset = preset });
            Achievements.Load();
            string tag = Guid.NewGuid().ToString("N")[..6];
            long master = Character(Account, "Recluta-" + tag, 8);
            long hero = Character(Account, "Fuera-" + tag, 1);
            await using var pipe = await ClientPipe.OpenAsync(Account, master, Map, "Recluta-" + tag);
            try
            {
                Assert.Equal("ok", _package.Groups.Connect(pipe.Session, hero));
                var fight = await OpenFightAsync(pipe, solo: solo);

                Assert.Single(fight.Azul);
                Assert.False(CompanionSessions.SessionOf(hero)!.State.IsInFight);
                // Nor anybody from the map: the side is full at one.
                if (solo) Assert.Equal(FightInstance.JoinRefusal.TeamFull, fight.CanJoin(FightInstance.Azules, FightHandler.CapOf(fight)));

                var follower = CompanionSessions.SessionOf(hero)!.State;
                long xp = follower.Experience, kamas = follower.Kamas;
                long masterXp = pipe.Session.State.Experience, masterKamas = pipe.Session.State.Kamas;
                var heroSession = CompanionSessions.SessionOf(hero)!;
                int coins = Equipment.HowMany(heroSession, JondoCoin.TemplateId);
                fight.CancelPlacementTimer();
                fight.StartFight();
                var monster = Assert.Single(fight.Rojo);
                monster.MonsterId = 4098;
                fight.ChallengesFixed.Add((987651, 1));
                fight.ChallengesMet.Add(987651);
                monster.XpReward = 1000;
                monster.CurrentHP = 0;
                using var context = SessionContext.Push(pipe.Session);
                Assert.True(await FightHandler.CheckFightOverAsync(pipe.ToClient, fight));
                Assert.Equal((xp, kamas), (follower.Experience, follower.Kamas));
                await FightHandler.HandleCombatConfirmationAsync(pipe.Session, new FightTurnReadyRequest(false));
                Assert.True(pipe.Session.State.Experience > masterXp && pipe.Session.State.Kamas > masterKamas);
                Assert.Equal((pipe.Session.State.Experience - masterXp) * xpShare / 100, follower.Experience - xp);
                Assert.Equal((pipe.Session.State.Kamas - masterKamas) * kamaShare / 100, follower.Kamas - kamas);
                Assert.Equal(credit ? 1L : 0L, follower.AchievementTallies.GetValueOrDefault(("EM", 4098)));
                Assert.Equal(preset == "Full", follower.ChallengesDone.Contains(987651));
                Assert.Equal(preset == "Full", Equipment.HowMany(heroSession, JondoCoin.TemplateId) > coins);
            }
            finally
            {
                await RemoveFightAsync(pipe);
                _package.Groups.DisconnectAll(master);
                SessionRegistry.Unregister(pipe.Session);
                DatabaseManager.DeleteCharacter(hero, Account);
                DatabaseManager.DeleteCharacter(master, Account);
            }
        }
    }
}
