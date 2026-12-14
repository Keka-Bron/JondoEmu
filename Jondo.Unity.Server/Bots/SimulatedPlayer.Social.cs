using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Bots;

internal sealed partial class SimulatedPlayer
{
    private DateTime _nextSocialAt;
    private DateTime _nextChatAt;
    private DateTime _nextFriendAt;
    private DateTime _nextKeyShoppingAt;
    private int _guildAnswerPending;
    private int _chatAnswerPending;
    private static readonly ConcurrentDictionary<long, DateTime> MapGreetings = new();
    private static readonly object GreetingGate = new();
    private static readonly string[] GuildFamilies =
    {
        "Veilleurs d'Amakna", "Compagnons du Zaap", "Artisans du Monde", "Gardiens du Wakfu",
        "Voyageurs d'Astrub", "Eclats de Bonta", "Marcheurs de Cania", "Amis du Krosmoz"
    };

    private int GuildCohort => (_number - 1) / 32;
    private string CohortGuildName => GuildFamilies[GuildCohort % GuildFamilies.Length] + " " + (GuildCohort + 1);

    private async Task<bool> TrySocialAsync(GameSession session, CancellationToken stop)
    {
        if (!IsPlayerbotManaged || session.State.IsInFight || DateTime.UtcNow < _nextSocialAt) return false;
        int minutes = Math.Max(1, PlayerbotOptions?.SocialCooldownMinutes ?? 15);
        _nextSocialAt = DateTime.UtcNow.AddMinutes(minutes * (0.8 + _dice.NextDouble() * 0.4));
        if (PlayerbotOptions?.EnableGuilds != true) return false;
        ThrowIfAutonomousPartyPriority();
        var guild = GuildStore.GuildOf(_characterId);
        if (guild == null)
        {
            var home = GuildStore.ByName(CohortGuildName);
            if (home != null)
            {
                var leader = GuildStore.LeaderOf(home.Id);
                var owner = leader == null ? null : DatabaseManager.GetCharacterById(leader.CharacterId);
                if (owner == null || !IsEconomicActor(owner.AccountId)) return false;
                var profile = GuildStore.ProfileOf(home.Id);
                if (GuildStore.Members(home.Id).Count >= 32 || profile?.F5 != GuildHandler.AutomaticRecruitment)
                    return false;
                ThrowIfAutonomousPartyPriority();
                await SendAsync(Op.Jhn, Pb.New().Var(4, home.Id).Build());
                await Task.Delay(600, stop);
                return GuildStore.GuildOf(_characterId)?.Id == home.Id;
            }
            if ((_number - 1) % 32 != 0) return false;
            if (HowMany(session, GuildHandler.GuildalogemTemplate) == 0)
            {
                if (PlayerbotOptions?.EnableEconomy != true) return false;
                BeginMarketVisit(session);
                int house = HouseFor(GuildHandler.GuildalogemTemplate);
                if (house == 0) return false;
                await AtCounterAsync(session, house,
                    async () => { await BuyLotsAsync(session, house, GuildHandler.GuildalogemTemplate, 1, stop); }, stop);
                if (HowMany(session, GuildHandler.GuildalogemTemplate) == 0) return false;
            }
            long origin = session.State.MapId;
            if (!await GoToAsync(session, GuildHandler.FoundingMap, stop)) return false;
            var altar = InteractiveRegistry.OnMap(session.State.MapId)
                .FirstOrDefault(i => i.Element.Id == GuildHandler.FoundingAltar);
            var action = altar?.Actions.FirstOrDefault(a => a.SkillId == GuildHandler.FoundingSkill);
            if (altar == null || action == null) return false;
            await WalkNextToAsync(session, altar.Element.Cell, stop);
            ThrowIfAutonomousPartyPriority();
            await UseInteractiveAsync(action.SkillInstanceId, altar.Element.Id);
            await Task.Delay(400, stop);
            var emblem = Pb.New().Var(1, 165).Var(2, 8).Var(3, 16744448)
                .Var(5, 0x304060 + GuildCohort * 7919 % 0xA0A0A0);
            ThrowIfAutonomousPartyPriority();
            await SendAsync(Op.Jjg, Pb.New().Msg(1, emblem).Str(2, CohortGuildName).Build());
            for (int wait = 0; wait < 15 && GuildStore.GuildOf(_characterId) == null; wait++)
                await Task.Delay(200, stop);
            guild = GuildStore.GuildOf(_characterId);
            if (guild == null) return false;
            if (session.State.MapId != origin) await GoToAsync(session, origin, stop);
        }
        if (GuildStore.RankOf(_characterId) == GuildStore.RankLeader)
        {
            var profile = GuildStore.ProfileOf(guild.Id);
            if (profile == null || profile.WhenMs == 0)
            {
                ThrowIfAutonomousPartyPriority();
                await SendAsync(Op.Jcc, Pb.New().Msg(2, Pb.New()
                    .Str(2, "Compagnons autonomes : exploration, artisanat et entraide en donjon.")
                    .Var(3, 1).Var(5, GuildHandler.AutomaticRecruitment).Var(9, 200)
                    .Str(13, "Explorer le Monde des Douze ensemble")).Build());
            }
            if (!GuildActivity.Of(guild.Id, DateTimeOffset.UtcNow).HasActivity)
            {
                var tier = GuildActivity.Tiers.Where(t => t.Level <= guild.Level)
                    .OrderBy(t => t.RecommendedPlayers).FirstOrDefault();
                ThrowIfAutonomousPartyPriority();
                if (tier != null) await SendAsync(Op.Jet, Pb.New().Var(1, tier.Id).Msg(4, Pb.New()).Build());
            }
        }
        if (session.State.Kamas >= GuildStore.ContributionKamas * 20L
            && GuildStore.ContributionsLeft(_characterId) > 0
            && GuildActivity.Of(guild.Id, DateTimeOffset.UtcNow).HasActivity && _number % 4 == 0)
        {
            ThrowIfAutonomousPartyPriority();
            await SendAsync(Op.Jlb);
            return true;
        }
        return false;
    }

    private Task<bool> OnSocialFrameAsync(string op, byte[] payload)
    {
        if (!IsPlayerbotManaged) return Task.FromResult(false);
        if (op == Op.Jiq)
        {
            if (Interlocked.CompareExchange(ref _guildAnswerPending, 1, 0) == 0)
                _ = AnswerGuildInvitationAsync();
            return Task.FromResult(true);
        }
        if (op != Op.Kqp || PlayerbotOptions?.EnableChat != true || DateTime.UtcNow < _nextChatAt)
            return Task.FromResult(false);
        long who = Var(payload, 7);
        if (who == 0 || who == _characterId || Var(payload, 8) != 0) return Task.FromResult(false);
        var sender = SessionRegistry.FindByCharacter(who);
        var me = Session;
        if (sender == null || me == null || sender.State.MapId != me.State.MapId
            || IsEconomicActor(sender.AccountId) || me.State.IsInFight
            || Contacts.Shuts(sender.AccountId, _accountId) || Contacts.Shuts(_accountId, sender.AccountId))
            return Task.FromResult(false);
        string text = StringField(payload, 9);
        if (!text.Contains(_name, StringComparison.OrdinalIgnoreCase)
            || !(text.Contains("salut", StringComparison.OrdinalIgnoreCase)
                 || text.Contains("bonjour", StringComparison.OrdinalIgnoreCase)
                 || text.Contains("hello", StringComparison.OrdinalIgnoreCase)
                 || text.Contains("hola", StringComparison.OrdinalIgnoreCase)))
            return Task.FromResult(false);
        var now = DateTime.UtcNow;
        lock (GreetingGate)
        {
            if (MapGreetings.TryGetValue(me.State.MapId, out var until) && until > now) return Task.FromResult(false);
            if (Interlocked.CompareExchange(ref _chatAnswerPending, 1, 0) != 0) return Task.FromResult(false);
            _nextChatAt = now.AddMinutes(Math.Max(5, PlayerbotOptions?.SocialCooldownMinutes ?? 15));
            if (MapGreetings.Count >= 2048) MapGreetings.Clear();
            MapGreetings[me.State.MapId] = now.AddMinutes(1);
        }
        _ = GreetAsync(sender.CharacterId, me.State.MapId);
        return Task.FromResult(true);
    }

    private async Task AnswerGuildInvitationAsync()
    {
        try
        {
            await Task.Delay(Random.Shared.Next(1000, 3001));
            if (_closed) return;
            bool accept = PlayerbotOptions?.EnableGuilds == true && GuildStore.GuildOf(_characterId) == null;
            await SendAsync(Op.Jiz, accept ? Pb.New().Var(1, 1).Build() : Array.Empty<byte>());
        }
        catch (Exception ex) { SimulatedPlayers.Journal($"{_name}'s guild invitation: {ex.Message}"); }
        finally { Interlocked.Exchange(ref _guildAnswerPending, 0); }
    }

    private async Task GreetAsync(long character, long map)
    {
        try
        {
            await Task.Delay(Random.Shared.Next(1200, 3501));
            var me = Session;
            var other = SessionRegistry.FindByCharacter(character);
            if (_closed || me == null || other == null || me.State.IsInFight
                || me.State.MapId != map || other.State.MapId != map || PlayerbotOptions?.EnableChat != true
                || Contacts.Shuts(other.AccountId, _accountId) || Contacts.Shuts(_accountId, other.AccountId))
                return;
            string greeting = other.State.Language switch
            {
                "en" => $"Hello {other.State.CharacterName}!",
                "es" => $"¡Hola {other.State.CharacterName}!",
                _ => $"Salut {other.State.CharacterName} !"
            };
            await SendAsync("kqn", Pb.New().Str(3, greeting).Build());
        }
        catch (Exception ex) { SimulatedPlayers.Journal($"{_name}'s greeting: {ex.Message}"); }
        finally { Interlocked.Exchange(ref _chatAnswerPending, 0); }
    }

    private static string StringField(byte[] payload, int number)
        => ProtoMessage.Parse(payload).Fields.FirstOrDefault(f => f.FieldNumber == number && f.WireType == 2) is { } field
            ? Encoding.UTF8.GetString(field.BytesValue) : "";

    private async Task RememberCompanionAsync(GameSession other)
    {
        if (!IsPlayerbotManaged || other.AccountId == _accountId || DateTime.UtcNow < _nextFriendAt) return;
        _nextFriendAt = DateTime.UtcNow.AddMinutes(5);
        if (Contacts.Shuts(_accountId, other.AccountId) || Contacts.Shuts(other.AccountId, _accountId)
            || Contacts.IsContact(_accountId, other.AccountId) || Contacts.ContactsOf(_accountId).Count >= 32)
            return;
        await SendAsync("koq", Pb.New().Msg(2, Pb.New().Msg(4, Pb.New().Str(1, other.State.CharacterName))).Build());
    }

    private async Task<bool> TryAcquireDungeonKeyAsync(GameSession session, int templateId, int count, CancellationToken stop)
    {
        // A reserved party needs this purchase; it must not preempt itself as an idle errand.
        using var activity = BeginPlayerbotActivity(autonomous: false);
        if (templateId <= 0 || count <= 0 || count > 10) return false;
        if (HowMany(session, templateId) >= count) return true;
        if (!IsPlayerbotManaged || PlayerbotOptions?.EnableEconomy != true || session.State.IsInFight
            || DateTime.UtcNow < _nextKeyShoppingAt) return false;
        _nextKeyShoppingAt = DateTime.UtcNow.AddMinutes(2);
        BeginMarketVisit(session);
        int house = HouseFor(templateId);
        if (house != 0)
            await AtCounterAsync(session, house,
                async () => { await BuyLotsAsync(session, house, templateId, count - HowMany(session, templateId), stop); }, stop);
        if (HowMany(session, templateId) >= count) return true;
        if (RecipeManager.TryGetByResult(templateId, out var recipe)
            && session.State.JobLevel(recipe.JobId) >= recipe.ResultLevel)
        {
            int missing = Math.Min(3, count - HowMany(session, templateId));
            await CraftEachAsync(session, Enumerable.Repeat(templateId, missing).ToList(), stop);
        }
        return HowMany(session, templateId) >= count;
    }
}
