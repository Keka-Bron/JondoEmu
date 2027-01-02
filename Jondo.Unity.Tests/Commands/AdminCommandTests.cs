using System;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Quests;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Commands
{
    /// <summary>
    /// The staff's commands (CommandHandler.Admin.cs): who a command is for, how its arguments are
    /// read, and which role each asks for. What they do to a session needs a connected client and
    /// is tried in the game; what is decided before that is here.
    /// </summary>
    public class AdminCommandTests
    {
        private static bool Online(string name)
            => name.Equals("Cible-Un", StringComparison.OrdinalIgnoreCase) || name.Equals("Max", StringComparison.OrdinalIgnoreCase);

        // ─── Who the command is for ─────────────────────────────────────────────

        [Theory]
        [InlineData("1000000 Cible-Un", "1000000", "Cible-Un")]
        [InlineData("-1000000 cible-un", "-1000000", "cible-un")]
        [InlineData("start 619 Cible-Un", "start 619", "Cible-Un")]
        [InlineData("39 5 @Cible-Un", "39 5", "Cible-Un")]
        [InlineData("Cible-Un", "", "Cible-Un")]
        public void The_last_word_is_the_target_when_it_is_a_connected_player(string typed, string rest, string target)
        {
            var (arguments, name) = CommandHandler.SplitTarget(typed, Online);
            Assert.Equal(rest, arguments);
            Assert.Equal(target, name);
        }

        [Theory]
        [InlineData("1000000")]
        [InlineData("39 5 max")]
        [InlineData("39 5 random")]
        [InlineData("[4,-19]")]
        [InlineData("start 619")]
        [InlineData("1000000 Nobody")]
        [InlineData("")]
        public void Anything_else_is_the_commands_own_and_stays_whole(string typed)
        {
            var (arguments, name) = CommandHandler.SplitTarget(typed, Online);
            Assert.Null(name);
            Assert.Equal(typed.Trim(), arguments);
        }

        /// <summary>A player called Max must not turn ".item 39 5 max" into an item for him.</summary>
        [Fact]
        public void An_option_word_is_never_a_player_unless_it_is_written_with_an_at_sign()
        {
            Assert.Null(CommandHandler.SplitTarget("39 5 max", Online).Target);
            Assert.Equal("Max", CommandHandler.SplitTarget("39 5 @Max", Online).Target);
        }

        [Fact]
        public void The_first_word_and_what_follows()
        {
            Assert.Equal("Cible-Un", CommandHandler.FirstWord("Cible-Un 30m  trop de bruit", out string after));
            Assert.Equal("30m  trop de bruit", after);
            Assert.Equal("", CommandHandler.FirstWord("  ", out after));
            Assert.Equal("", after);
        }

        // ─── Which role ─────────────────────────────────────────────────────────

        [Theory]
        [InlineData(".who")]
        [InlineData(".whoami")]
        [InlineData(".whois")]
        [InlineData(".where")]
        [InlineData(".mapinfo")]
        [InlineData(".dialdebug")]
        [InlineData(".version")]
        [InlineData(".goto")]
        [InlineData(".summon")]
        [InlineData(".jail")]
        [InlineData(".unjail")]
        [InlineData(".jailed")]
        [InlineData(".kick")]
        [InlineData(".mute")]
        [InlineData(".unmute")]
        [InlineData(".warn")]
        [InlineData(".teleport")]
        public void A_moderator_moves_and_sanctions(string command)
            => Assert.Equal(Roles.Moderador, CommandHandler.RequiredRole(command));

        [Theory]
        [InlineData(".quest")]
        [InlineData(".quests")]
        [InlineData(".questinfo")]
        [InlineData(".paddockstats")]
        [InlineData(".energy")]
        [InlineData(".heal")]
        [InlineData(".stats")]
        [InlineData(".spawn")]
        [InlineData(".remove")]
        [InlineData(".gate")]
        [InlineData(".kamas")]
        [InlineData(".level")]
        public void A_game_master_touches_the_character_and_the_map(string command)
            => Assert.Equal(Roles.GameMaster, CommandHandler.RequiredRole(command));

        [Theory]
        [InlineData(".ban")]
        [InlineData(".unban")]
        [InlineData(".bans")]
        [InlineData(".gift")]
        [InlineData(".announce")]
        [InlineData(".save")]
        [InlineData(".reload")]
        [InlineData(".shutdown")]
        [InlineData(".win")]
        [InlineData(".questitems")]
        [InlineData(".nexthint")]
        public void An_administrator_rules_the_server(string command)
            => Assert.Equal(Roles.Administrador, CommandHandler.RequiredRole(command));

        [Fact]
        public void Forced_win_is_a_registered_administrator_command()
        {
            Assert.Contains(".win", CommandHandler.UsageKeys.Keys);
            Assert.False(Roles.AlMenos(Roles.GameMaster, CommandHandler.RequiredRole(".win")));
            Assert.True(Roles.AlMenos(Roles.Administrador, CommandHandler.RequiredRole(".win")));
        }

        [Theory]
        [InlineData(Roles.Moderador, Roles.Jugador, true)]
        [InlineData(Roles.GameMaster, Roles.Moderador, true)]
        [InlineData(Roles.Administrador, Roles.GameMaster, true)]
        [InlineData(Roles.Moderador, Roles.Moderador, false)]
        [InlineData(Roles.Moderador, Roles.Administrador, false)]
        [InlineData(Roles.GameMaster, Roles.Administrador, false)]
        [InlineData(Roles.Administrador, Roles.Administrador, false)]
        public void Staff_act_only_on_lower_roles(int staff, int target, bool allowed)
            => Assert.Equal(allowed, CommandHandler.MayActOn(staff, 1, target, 2));

        [Fact]
        public void Staff_always_act_on_their_own_account()
            => Assert.True(CommandHandler.MayActOn(Roles.Moderador, 7, Roles.Moderador, 7));

        [Fact]
        public void The_last_word_is_read_for_a_forced_name()
        {
            Assert.Equal("@Cible", CommandHandler.LastWordOf("100000 @Cible"));
            Assert.Equal("", CommandHandler.LastWordOf("   "));
        }

        /// <summary>A command nobody gave a role to is the administrator's: the safe side to be wrong on.</summary>
        [Fact]
        public void A_command_without_a_role_is_an_administrators()
            => Assert.Equal(Roles.Administrador, CommandHandler.RequiredRole(".nobody-wrote-this"));

        [Fact]
        public void Every_command_the_menu_can_run_has_a_usage_text_in_the_three_languages()
        {
            foreach (var (command, key) in CommandHandler.UsageKeys)
            {
                foreach (string language in new[] { "es", "en", "fr" })
                    Assert.False(string.IsNullOrWhiteSpace(CommandTexts.Get(language, key)), $"{command} in {language}");
            }

        }

        [Fact]
        public void Every_builtin_command_has_exactly_one_category()
        {
            var categorized = CommandHandler.CategorizedUsageKeys.ToArray();
            Assert.Equal(categorized.Length, categorized.Distinct().Count());
            Assert.Equal(CommandHandler.UsageKeys.Values.Distinct().OrderBy(x => x),
                         categorized.OrderBy(x => x));
        }

        [Theory]
        [InlineData("fr", ".reve", ".forgedieu", "Combat et rêves")]
        [InlineData("en", ".dream", ".forgegod", "Combat and dreams")]
        [InlineData("es", ".sueno", ".forjadios", "Combate y sueños")]
        [InlineData("other", ".sueno", ".forjadios", "Combate y sueños")]
        public void Command_list_uses_one_accepted_spelling_per_language(string language, string dream, string forge, string combat)
        {
            var groups = CommandHandler.CommandGroups(language);
            // Other tests put a mod's commands in and take them out meanwhile.
            var names = groups.Where(group => group.Category != "Mods").SelectMany(group => group.Commands).ToArray();
            Assert.Contains(dream, names);
            Assert.Contains(forge, names);
            Assert.Single(names.Where(n => new[] { ".sueno", ".sueño", ".dream", ".reve" }.Contains(n)));
            Assert.Single(names.Where(n => new[] { ".forjadios", ".forgegod", ".forgedieu" }.Contains(n)));
            Assert.Contains(groups, group => group.Category == combat && group.Commands.Contains(dream));
            Assert.All(names, name => Assert.Contains(name, CommandHandler.Names));
            Assert.All(groups, group => Assert.Equal(group.Commands.OrderBy(x => x, StringComparer.OrdinalIgnoreCase), group.Commands));
            string console = CommandHandler.FormatCommandGroup(groups.First(), withDots: false);
            Assert.DoesNotContain(".kamas", console);
            Assert.Contains("kamas", console);
            string help = StaffConsoleHandler.HelpText(language);
            Assert.Contains(combat + " : ", help);
            Assert.Contains(dream.TrimStart('.'), help);
            Assert.DoesNotContain(dream, help);
        }

        [Fact]
        public void Mod_commands_are_listed_without_duplicating_builtin_aliases()
        {
            var removeAlias = CommandHandler.RegisterAlias(".testlocalizedalias", ".allycontrol");
            var removeCommand = CommandHandler.RegisterModCommand(".testlocalizedmod", Roles.Jugador, _ => null);
            try
            {
                var groups = CommandHandler.CommandGroups("fr");
                Assert.Contains(".testlocalizedalias", CommandHandler.Names);
                Assert.DoesNotContain(groups.SelectMany(g => g.Commands), n => n == ".testlocalizedalias");
                Assert.Contains(groups, g => g.Category == "Mods" && g.Commands.Contains(".testlocalizedmod"));
            }
            finally
            {
                removeAlias();
                removeCommand();
            }
            Assert.DoesNotContain(CommandHandler.CommandGroups("fr").SelectMany(g => g.Commands), n => n == ".testlocalizedmod");
        }

        [Fact]
        public async Task Unknown_chat_command_sends_localized_categorized_list()
        {
            await using var pipe = await ClientPipe.OpenAsync(890614661, 890614661, 1, "CommandList");
            pipe.Session.State.Language = "fr";
            Assert.False(await CommandHandler.TryHandleAsync(pipe.Session, ".unknowncommand"));
            string message = Assert.Single((await pipe.NextEvent<TextInformationEvent>()).Parameters);
            Assert.Equal(CommandHandler.FormatUnknownCommandHelp("fr", ".unknowncommand"), message);
            Assert.Contains("\n\nPersonnage\n  ", message);
            Assert.Contains("\n\nÉlevage\n  ", message);
        }

        [Fact]
        public async Task Dialogue_debug_includes_a_hidden_npc_and_reports_its_reply_conditions()
        {
            const long map = 199232770;
            Npcs.Initialize();
            var book = new QuestCatalogue();
            var quest = book.Of(1466);
            Assert.NotNull(quest);
            var log = new QuestLog(book, () => 200, () => map);
            log.Restore(1466, quest!.Steps[0].Id, "", false);

            await using var pipe = await ClientPipe.OpenAsync(890614660, 890614660, map, "DialogueDebug");
            pipe.Session.State.Language = "fr";
            pipe.Session.State.Quests = log;
            using var context = SessionContext.Push(pipe.Session);

            await CommandHandler.DialogueDebugAsync(pipe.Session, "2253 16818");
            async Task<string> Next() => Assert.Single((await pipe.NextEvent<TextInformationEvent>()).Parameters);
            Assert.Contains("16818", await Next());
            Assert.Contains("Qa=1466", await Next());
            Assert.Contains("20030", await Next());
            // Straight to the plunderers' leader, or after Nabur has sent one to him.
            Assert.Contains("8141,8142", await Next());
            Assert.Contains("8141,8142", await Next());
            Assert.Contains("20031", await Next());
        }

        [Fact]
        public async Task Quest_info_reports_the_current_step_and_objective_states_without_changing_them()
        {
            QuestEngine.Load();
            var book = Assert.IsType<QuestCatalogue>(QuestEngine.Book);
            var quest = Assert.IsType<Quest>(book.Of(1466));
            var log = new QuestLog(book, () => 200, () => 199232770);
            var step = quest.Steps.First(s => s.Objectives.Count(o => QuestEngine.AppliesTo(log, o.Id)) >= 2);
            var run = log.Restore(quest.Id, step.Id, "", false);
            int done = step.Objectives.First(o => QuestEngine.AppliesTo(log, o.Id)).Id;
            run.Done.Add(done);

            await using var pipe = await ClientPipe.OpenAsync(890614662, 890614662, 199232770, "QuestInfo");
            pipe.Session.State.Language = "fr";
            pipe.Session.State.Quests = log;
            using var context = SessionContext.Push(pipe.Session);
            async Task<string> Next() => Assert.Single((await pipe.NextEvent<TextInformationEvent>()).Parameters);

            await CommandHandler.QuestInfoAsync(pipe.Session, quest.Id.ToString());
            Assert.Contains($"étape actuelle {step.Id}", await Next());
            var lines = new System.Collections.Generic.List<string>();
            foreach (var objective in step.Objectives) lines.Add(await Next());
            Assert.Contains(lines, line => line.Contains($"Objectif {done} ") && line.Contains("terminé"));
            Assert.Contains(lines, line => line.Contains("en cours") || line.Contains("en attente"));
            Assert.Equal(new[] { done }, run.Done);
            Assert.Equal(step.Id, run.StepId);

            await CommandHandler.QuestInfoAsync(pipe.Session, "0");
            Assert.Contains(".questinfo", await Next());
            await CommandHandler.QuestInfoAsync(pipe.Session, "2147483647");
            Assert.Contains("2147483647", await Next());

            pipe.Session.State.Quests = new QuestLog(book, () => 200, () => 199232770);
            await CommandHandler.QuestInfoAsync(pipe.Session, "1466");
            Assert.Contains("n'est pas commencée", await Next());
            pipe.Session.State.Quests.Restore(quest.Id, 0, "", true);
            await CommandHandler.QuestInfoAsync(pipe.Session, "1466");
            Assert.Contains("terminée", await Next());
            pipe.Session.State.Quests.Restore(quest.Id, int.MaxValue, "", false);
            await CommandHandler.QuestInfoAsync(pipe.Session, "1466");
            Assert.Contains("étape inconnue", await Next());
        }

        // ─── The arguments ──────────────────────────────────────────────────────

        [Theory]
        [InlineData("start 619", "start", 619, false)]
        [InlineData("FINISH 12", "finish", 12, false)]
        [InlineData("forget 1", "forget", 1, false)]
        [InlineData("start 1463 --force", "start", 1463, true)]
        [InlineData("finish 1462 --FORCE", "finish", 1462, true)]
        public void A_quest_op_and_its_id(string typed, string op, int quest, bool force)
        {
            Assert.True(CommandHandler.TryParseQuest(typed, out string gotOp, out int gotQuest, out bool gotForce, out int objective));
            Assert.Equal(op, gotOp);
            Assert.Equal(quest, gotQuest);
            Assert.Equal(force, gotForce);
            Assert.Equal(0, objective);
        }

        [Fact]
        public void A_quest_can_be_positioned_at_an_objective_with_an_optional_target()
        {
            var (arguments, target) = CommandHandler.SplitTarget("objective 1471 8200 Cible-Un", Online);
            Assert.Equal("Cible-Un", target);
            Assert.True(CommandHandler.TryParseQuest(arguments, out string op, out int quest, out bool force, out int objective));
            Assert.Equal(("objective", 1471, false, 8200), (op, quest, force, objective));
        }

        [Theory]
        [InlineData("")]
        [InlineData("start")]
        [InlineData("start 0")]
        [InlineData("start -3")]
        [InlineData("tick 12")]
        [InlineData("start 12 13")]
        [InlineData("forget 12 --force")]
        [InlineData("start 12 --force --force")]
        [InlineData("start --force 12")]
        [InlineData("objective 1471")]
        [InlineData("objective 1471 0")]
        [InlineData("objective 1471 -1")]
        [InlineData("objective 0 8200")]
        [InlineData("objective 1471 --force")]
        [InlineData("objective 1471 8200 --force")]
        public void A_quest_op_wrongly_written_is_refused(string typed)
            => Assert.False(CommandHandler.TryParseQuest(typed, out _, out _, out _, out _));

        [Theory]
        [InlineData("vit", "vitality")]
        [InlineData("SAG", "wisdom")]
        [InlineData("force", "strength")]
        [InlineData("int", "intelligence")]
        [InlineData("cha", "chance")]
        [InlineData("agilidad", "agility")]
        [InlineData("retpa", "apreduction")]
        [InlineData("RPM", "mpreduction")]
        public void A_characteristic_by_the_names_staff_type(string typed, string stat)
        {
            Assert.True(CommandHandler.TryParseStat(typed, out string got));
            Assert.Equal(stat, got);
        }

        [Fact]
        public void An_unknown_characteristic_is_refused() => Assert.False(CommandHandler.TryParseStat("luck", out _));

        [Fact]
        public void Monsters_with_and_without_a_grade()
        {
            Assert.True(CommandHandler.TryParseMonsters("31 31:2 62:6", out var members));
            Assert.Equal(new[] { (31, 1), (31, 2), (62, 6) }, members.ToArray());
        }

        [Theory]
        [InlineData("")]
        [InlineData("0")]
        [InlineData("abc")]
        [InlineData("31:0")]
        [InlineData("31:7")]
        [InlineData("31:2:3")]
        [InlineData("1 2 3 4 5 6 7 8 9")]
        public void Monsters_wrongly_written_are_refused(string typed)
            => Assert.False(CommandHandler.TryParseMonsters(typed, out _));

        [Theory]
        [InlineData("30", 30)]
        [InlineData("30m", 30)]
        [InlineData("12h", 720)]
        [InlineData("7d", 10080)]
        [InlineData("0", 0)]
        public void A_duration_in_minutes_hours_or_days(string typed, int minutes)
        {
            Assert.True(Sanctions.TryParseDuration(typed, out var time));
            Assert.Equal(TimeSpan.FromMinutes(minutes), time);
        }

        [Theory]
        [InlineData("")]
        [InlineData("-5")]
        [InlineData("5x")]
        [InlineData("h")]
        [InlineData("1.5h")]
        [InlineData("99999999d")]
        public void A_duration_wrongly_written_is_refused(string typed)
            => Assert.False(Sanctions.TryParseDuration(typed, out _));

        // ─── Mutes (in memory: no database) ─────────────────────────────────────

        [Fact]
        public void A_mute_holds_until_it_is_lifted()
        {
            const long character = 987_654_321_001;
            Assert.False(Sanctions.IsMuted(character));
            Sanctions.Mute(character, TimeSpan.FromMinutes(5));
            Assert.True(Sanctions.IsMuted(character));
            Assert.InRange(Sanctions.MinutesLeft(character), 1, 5);
            Assert.True(Sanctions.Unmute(character));
            Assert.False(Sanctions.IsMuted(character));
            Assert.False(Sanctions.Unmute(character));
        }

        [Fact]
        public void A_mute_that_has_run_out_no_longer_holds()
        {
            const long character = 987_654_321_002;
            Sanctions.Mute(character, TimeSpan.FromMilliseconds(-1));
            Assert.False(Sanctions.IsMuted(character));
            Assert.Equal(0, Sanctions.MinutesLeft(character));
            Sanctions.Unmute(character);
        }

        [Fact]
        public void A_ban_that_ends_holds_only_until_then()
        {
            var forever = new Sanctions.Ban(1, "A", null, 9);
            var ended = new Sanctions.Ban(2, "B", DateTime.UtcNow.AddMinutes(-1), 9);
            var running = new Sanctions.Ban(3, "C", DateTime.UtcNow.AddMinutes(1), 9);
            Assert.True(forever.Holds(DateTime.UtcNow));
            Assert.False(ended.Holds(DateTime.UtcNow));
            Assert.True(running.Holds(DateTime.UtcNow));
        }
    }
}
