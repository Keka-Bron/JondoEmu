using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Mods;
using Jondo.Unity.Server.Network;
using Jondo.Unity.ServerMods;
using Jondo.Unity.Tests.Economy;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Social;

[Collection("live character registry")]
public sealed class SocialDispatchTests
{
    private const long Map = 990_102_302, A = 981_021_101, B = 981_021_102;

    [Fact]
    public async Task Before_world_entry_social_actions_are_claimed_without_effects()
    {
        await using var a = await ClientPipe.OpenAsync(A, 0, Map, enterWorld: false);
        await a.DispatchAsync(new BlockListRequest());
        await a.DispatchAsync(new ConsoleCommand("help"));
        await a.DispatchAsync(new SetMoodRequest(14));
        await a.DispatchAsync(new EntityPingRequest(2, 1));
        await a.Quiet();
    }

    [Fact]
    public async Task Smileys_are_throttled_and_fight_scoped_while_mood_is_private()
    {
        await using var a = await ClientPipe.OpenAsync(A, A, Map);
        await using var b = await ClientPipe.OpenAsync(B, B, Map);
        await using var c = await ClientPipe.OpenAsync(B + 1, B + 1, Map);
        c.Session.State.IsInFight = true;
        c.Session.State.FightId = 78;
        using var ambient = SessionContext.Push(b.Session);
        await a.DispatchAsync(new SmileyRequest(1));
        var first = new SmileyEvent(null, A, A, 1);
        Assert.Equal(first, await a.NextEvent<SmileyEvent>());
        Assert.Equal(first, await b.NextEvent<SmileyEvent>());
        a.Session.State.LastSmileyUtc = DateTime.UtcNow;
        await a.DispatchAsync(new SmileyRequest(2));
        a.Session.State.LastSmileyUtc = DateTime.MinValue;
        a.Session.State.IsInFight = true;
        a.Session.State.FightId = 78;
        await a.DispatchAsync(new SmileyRequest(99));
        Assert.Equal(first with { SmileyId = 99 }, await a.NextEvent<SmileyEvent>());
        Assert.Equal(first with { SmileyId = 99 }, await c.NextEvent<SmileyEvent>());
        foreach (int id in new[] { 40, 0 })
        {
            await a.DispatchAsync(new SetMoodRequest(id));
            Assert.Equal(new SetMoodEvent(SetMoodResult.Ok, id), await a.NextEvent<SetMoodEvent>());
        }
        Assert.Same(b.Session, SessionContext.Actual);
        await Task.WhenAll(a.Quiet(), b.Quiet(), c.Quiet());
    }

    [Fact]
    public async Task Whisper_checks_the_tag_before_delivery_and_rejects_self_offline_and_muted_senders()
    {
        await using var a = await ClientPipe.OpenAsync(A, A, Map, "Sender-Tag");
        await using var b = await ClientPipe.OpenAsync(B, B, Map + 1, "Recipient-Tag");
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        AccountPublicIdentity.EnsureSchema(db);
        using var identity = db.CreateCommand();
        identity.CommandText = "INSERT INTO AccountPublicIdentities VALUES($id,'ReaderTag','READERTAG','0157',0)";
        identity.Parameters.AddWithValue("$id", B);
        identity.ExecuteNonQuery();
        try
        {
            var item = new ObjectItem(123, [], 1, 567, []);
            var target = new AccountTag("ReaderTag", "0157");
            var request = new ChatPrivateMessageRequest("{item,123}", new([item], [new(1, -3, 0, 1, null, 0, "forged")]),
                new ChatPrivateMessageRequestCaseTag(target));
            await a.DispatchAsync(request with { TargetCase = new ChatPrivateMessageRequestCaseTag(target with { Tag = "0158" }) });
            Assert.Equal(ChatErrorReason.ReceiverNotFound, (await a.NextEvent<ChatErrorEvent>()).Error);
            await a.DispatchAsync(request);
            var received = await b.NextEvent<ChatChannelMessageEvent>();
            var sent = await a.NextEvent<ChatPrivateCopyMessageEvent>();
            // The channel the 3.8.2.5 client writes as «(Private) from»: its number, not its name, is what it reads.
            Assert.Equal((A, B, 10), (received.SenderCharacterId, sent.TargetCharacterId, (int)received.Channel));
            foreach (var copy in new[] { (sent.Content, sent.Links), (received.Content, received.Links) })
            {
                Assert.Equal(request.Content, copy.Content);
                Assert.Equal(567, Assert.Single(copy.Links!.Object).Uid);
                Assert.Empty(copy.Links.MonsterGroups);
            }
            await a.DispatchAsync(new IgnoreRequest(new(new PlayerSearchCaseSearchByAccount(new(target.Nickname, target.Tag)))));
            var ignored = Assert.IsType<IgnoreEventCaseSuccess>((await a.NextEvent<IgnoreEvent>()).ResultCase).Value.Ignored!;
            Assert.Equal(B, ignored.AccountId);
            await a.DispatchAsync(request with { TargetCase = new ChatPrivateMessageRequestCaseName("sender-tag") });
            Assert.Equal(ChatErrorReason.InteriorMonologue, (await a.NextEvent<ChatErrorEvent>()).Error);
            await a.DispatchAsync(request with { TargetCase = new ChatPrivateMessageRequestCaseName("Nobody-Here") });
            Assert.Equal(ChatErrorReason.ReceiverNotFound, (await a.NextEvent<ChatErrorEvent>()).Error);
            Sanctions.Mute(A, TimeSpan.FromMinutes(2));
            await a.DispatchAsync(request);
            await a.NextEvent<TextInformationEvent>();
            await a.NextEvent<ChatErrorEvent>();
            await b.Quiet();
        }
        finally
        {
            Contacts.ForgetSession(A);
            Sanctions.Unmute(A);
            identity.CommandText = "DELETE FROM AccountPublicIdentities WHERE AccountId=$id";
            identity.ExecuteNonQuery();
        }
    }

    [Fact]
    public async Task Console_prints_privately_then_completes_denial_help_unknown_and_handled_commands()
    {
        await using var a = await ClientPipe.OpenAsync(A, A, Map, "Console-Reader");
        await using var b = await ClientPipe.OpenAsync(B, B, Map, "Bystander");
        using var ambient = SessionContext.Push(b.Session);
        await a.DispatchAsync(new ConsoleCommand("help"), uid: -13);
        Assert.Equal(CommandTexts.Get(a.Session.State.Language, "console.denied"), (await a.NextEvent<ConsoleMessage>()).Content);
        Assert.False((await a.NextResponse<ConsoleEnd>(-13)).Success);

        // Simulate console access without creating a privileged account. The command
        // handler must still enforce the real account's individual permissions.
        var console = new StaffConsoleHandler(id => id == A ? Roles.Moderador : Roles.Jugador);
        await console.HandleAsync(a.Session, new(" help "), 0);
        Assert.Equal(StaffConsoleHandler.HelpText(a.Session.State.Language), (await a.NextEvent<ConsoleMessage>()).Content);
        Assert.True((await a.NextResponse<ConsoleEnd>(0)).Success);
        await console.HandleAsync(a.Session, new("notacommand"), 7);
        await a.NextEvent<TextInformationEvent>();
        await a.NextEvent<ConsoleMessage>();
        Assert.False((await a.NextResponse<ConsoleEnd>(7)).Success);
        await console.HandleAsync(a.Session, new("version"), -1);
        await a.NextEvent<TextInformationEvent>();
        await a.NextEvent<ConsoleMessage>();
        Assert.False((await a.NextResponse<ConsoleEnd>(-1)).Success);

        int calls = 0;
        var unregister = CommandHandler.RegisterModCommand(".typedcheck", Roles.Jugador, _ => { calls++; return null; });
        try
        {
            await console.HandleAsync(a.Session, new("typedcheck"), 19);
            Assert.Equal(1, calls);
            await a.NextEvent<ConsoleMessage>();
            Assert.True((await a.NextResponse<ConsoleEnd>(19)).Success);
            await Task.WhenAll(a.Quiet(), b.Quiet());
        }
        finally { unregister(); }
    }

    [Fact]
    public async Task The_pvp_switch_resends_the_current_sheet_when_disabling_is_blocked()
    {
        await using var a = await ClientPipe.OpenAsync(A, A, Map, "Guarded");
        Alignments.Set(A, Alignments.Bonta, 0);
        Alignments.SetPvp(A, true);
        var unregister = ServerModHooks.Register<IPlayerActivityPolicy>(new KeepWings());
        try
        {
            await a.DispatchAsync(new PvpEnableSetRequest(false));
            Assert.Equal(317, (await a.NextEvent<TextInformationEvent>()).MessageId);
            var alignment = (await a.NextEvent<CharacterCharacteristicsEvent>()).Stats.AlignmentInformation;
            Assert.Equal(AttackableStatus.PvpEnabledAttackable, alignment.ExtendedInformation!.Attackable);
            Assert.True(Alignments.Of(A).PvpOn);
        }
        finally { unregister(); Alignments.Set(A, Alignments.Neutral, 0); }
    }

    private sealed class KeepWings : IPlayerActivityPolicy
    {
        public bool BlocksAutomaticEncounter(long id, AutomaticEncounter action) => id == A && action == AutomaticEncounter.TurnOffPvp;
        public Task<bool> BlocksActivityAsync(long id, PlayerActivity activity, string language, Func<string, Task>? notify) => Task.FromResult(false);
        public Task<bool> BlocksDuelAsync(long id, long other, string language, Func<string, Task> notify) => Task.FromResult(false);
    }
}
