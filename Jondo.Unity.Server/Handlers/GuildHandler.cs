using System.Collections.Generic;
using System.Threading.Tasks;
using Jondo.Unity.Core;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Result = Jondo.Unity.Protocol.Game.SocialGroupOperationResult;
using Invitation = Jondo.Unity.Protocol.Game.SocialGroupInvitationState;
using ApplicationState = Jondo.Unity.Protocol.Game.SocialApplicationState;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// Guild membership, administration, directory, activity and shop operations.
    /// The packet names in the capture notes refer to the 3.6.10.10 profile.
    /// </summary>
    public static class GuildHandler
    {
        /// <summary>The guildalogem, the item spent on founding. «Gremialogema» in the client's catalogue.</summary>
        public const int GuildalogemTemplate = 1575;

        /// <summary>
        /// The Guild Temple and its altar, where founding starts.
        /// </summary>
        /// <remarks>
        /// Measured in the capture of founding «Jondo»: the player presses element 480310 of map
        /// 106169344 -- «The Guild Temple», north of the Amakna village, cell 326 in the map's data --,
        /// the server answers iwn with skill 184 and an empty jjc, and the client opens its name and
        /// emblem editor. Without that jjc the editor never opens, which is what led to writing the
        /// command.
        /// </remarks>
        public const long FoundingMap = 106169344;
        public const int FoundingAltar = 480310;
        public const int FoundingSkill = 184;
        public const int FoundingType = -1;

        // The emblem the COMMAND founds with, since it has no editor: the one of the «Jondo» capture.
        // Through the altar the player chooses the emblem and this is not used.
        private const int DefaultEmblemSymbol = 165;
        private const int DefaultEmblemSymbolColor = 8;
        private const int DefaultEmblemBackground = 16744448;
        private const int DefaultEmblemSymbolRgb = 9476018;

        /// <summary>
        /// A refusal in the chat, red and bold, as the dungeon's are: the client has no information
        /// message for a full guild, only its window's own line (Translations 1095155).
        /// </summary>
        private static Task NoticeAsync(GameSession recipient, string key)
        {
            string text = CommandTexts.Get(recipient.State.Language, key);
            return recipient.SendAsync(InfoMessages.Notice($"<color=#FF0000><b>{text}</b></color>"));
        }

        /// <summary>
        /// The temple's altar: it has been pressed, and the founding editor is opened for the player.
        /// </summary>
        /// <remarks>
        /// It opens even if he carries no guildalogem or cannot found: the capture does not show what the
        /// real server does in that case, and what it does show is that the guildalogem is spent in the
        /// jjg, not here. Whoever does not have it will find out on signing, which is where it is checked.
        /// </remarks>
        public static async Task OpenFoundingAsync(GameSession session, int elementId, int skillId)
        {
            await session.SendAsync(InteractiveUseMessages.Started(session, elementId, skillId));
            await session.SendAsync(new Jondo.Unity.Protocol.Game.GuildCreationStartedEvent());
            Console.WriteLine($"[Guild] {session.State.CharacterName} opens the founding editor.");
        }

        /// <summary>
        /// Creating a guild (jjg): f1 the emblem {symbol, symbol colour, background, background colour},
        /// f2 the name, as the editor leaves them. It goes through <see cref="FoundAsync"/>.
        /// </summary>
        public static async Task CreateAsync(GameSession session, Game.GuildCreationValidRequest request)
        {
            string name = request.Name;
            var emblem = request.Emblem ?? new Game.SocialEmblem(0, 0, 0, 0);

            // The editor's «both» mode of a potion sends the founding's own jjg (fgc builds it for
            // dml as for dln): with a potion in use it is the guild's new name and emblem.
            if (_potions.ContainsKey(session.CharacterId))
            {
                await ModifyAsync(session, name, emblem);
                return;
            }

            string fallo = await FoundAsync(session, name, emblem.SymbolShapeId, emblem.BackgroundShapeId,
                emblem.BackgroundColor, emblem.SymbolColor);
            if (fallo != null)
            {
                // The editor is told no in the capture's own jhq, its f1 the reason: the client's
                // guild frame (fft) words each with its own text and leaves the editor open.
                Console.WriteLine($"[Guild] Founding of «{name}» rejected: {fallo}.");
                await session.SendAsync(new Game.GuildCreationResultEvent(fallo switch
                {
                    "guild.create.invalidname" => Result.SocialGroupErrorNameInvalid,
                    "guild.create.hasguild" => Result.SocialGroupErrorAlreadyInGroup,
                    "guild.create.exists" => Result.SocialGroupErrorNameAlreadyExists,
                    "guild.create.nogem" => Result.SocialGroupErrorRequirementUnmet,
                    _ => Result.SocialGroupErrorUnknown,
                }));
            }
        }

        // ─── Name and emblem, with a potion ─────────────────────────────────────

        /// <summary>«Pócima de cambio de nombre de gremio» and «…de emblema de gremio», sold by Gremia.</summary>
        public const int RenamePotionTemplate = 13273;
        public const int ReEmblemPotionTemplate = 13270;

        /// <summary>
        /// The potions' effects: «Cambiar el nombre del gremio» (and 725, its moderation twin on
        /// 9903), «Cambiar el emblema del gremio».
        /// </summary>
        public const int RenameEffect = 1107;
        public const int RenameByModerationEffect = 725;
        public const int ReEmblemEffect = 1108;

        /// <summary>«Tienes que pertenecer a un gremio para aprovechar esta posibilidad.» / «No dispones de los derechos de gremio requeridos.»</summary>
        public const int NeedsGuild = 135;
        public const int NoGuildRights = 352;

        /// <summary>«El emblema de tu gremio ha sido modificado.» / «El nombre de tu gremio ha sido modificado.»</summary>
        public const int EmblemChanged = 382;
        public const int NameChanged = 383;

        private const int GuildEmote = 97;

        /// <summary>The potion the leader is changing his guild with, until the editor answers.</summary>
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<long, (long Uid, bool Name, bool Emblem)> _potions = new();

        /// <summary>
        /// Using a potion of the guild's (13273, 13270, 9903 the moderation's): the leader -- its
        /// «GM=1» -- gets the founding editor in its mode, jje { 1 the emblem, 3 the name }, read
        /// off the client's guild frame: fft hands f3 and f1 to SocialGroupCreatorUi as its
        /// OpenSocialGroupCreator(modifyName, modifyEmblem). The potion goes only once the change
        /// is made. False if the item is not one of them.
        /// </summary>
        public static async Task<bool> TryUsePotionAsync(GameSession owner, Equipment.Item item)
        {
            bool name = false, emblem = false;
            foreach (var effect in DatabaseManager.GetItemEffectsData(DatabaseManager.GetItemTemplatePossibleEffects(item.Template)))
            {
                if (effect.EffectId is RenameEffect or RenameByModerationEffect) name = true;
                else if (effect.EffectId == ReEmblemEffect) emblem = true;
            }
            if (!name && !emblem) return false;

            long who = owner.CharacterId;
            if (GuildStore.GuildOf(who) == null)
            {
                await owner.SendAsync(InfoMessages.Error(NeedsGuild));
                return true;
            }
            if (GuildStore.RankOf(who) != GuildStore.RankLeader)
            {
                await owner.SendAsync(InfoMessages.Error(NoGuildRights));
                return true;
            }

            _potions[who] = (item.Uid, name, emblem);
            await owner.SendAsync(new Game.GuildModificationStartedEvent(emblem, name));
            return true;
        }

        /// <summary>The new name (jhv): f1 the name.</summary>
        public static Task RenameAsync(GameSession owner, Game.GuildModificationNameValidRequest request)
            => ModifyAsync(owner, request.Name, null);

        /// <summary>The new emblem (jhz): f1 the lld, as the founding's jjg carries it.</summary>
        public static Task ReEmblemAsync(GameSession owner, Game.GuildModificationEmblemValidRequest request)
            => request.Emblem == null ? Task.CompletedTask : ModifyAsync(owner, null, request.Emblem);

        /// <summary>
        /// The modification, checked as founding is and against the potion in use: a name needs the
        /// name potion, an emblem the emblem one. Done, the potion goes, the editor hears success
        /// (jhq, which closes it), and every member connected gets the guild anew -- belonging, the
        /// header, his character redrawn -- with «El nombre / El emblema de tu gremio ha sido modificado».
        /// </summary>
        private static async Task ModifyAsync(GameSession owner, string? name, Game.SocialEmblem? emblem)
        {
            long who = owner.CharacterId;
            var guild = GuildStore.GuildOf(who);
            if (guild == null || !_potions.TryGetValue(who, out var potion)) return;

            var result = Result.SocialGroupOperationOk;
            if (name != null)
            {
                name = name.Trim();
                var byName = GuildStore.ByName(name);
                if (!potion.Name || GuildStore.RankOf(who) != GuildStore.RankLeader) result = Result.SocialGroupErrorRequirementUnmet;
                else if (!IsValidGuildName(name)) result = Result.SocialGroupErrorNameInvalid;
                else if (byName != null && byName.Id != guild.Id) result = Result.SocialGroupErrorNameAlreadyExists;
            }
            if (result == Result.SocialGroupOperationOk && emblem != null
                && (!potion.Emblem || GuildStore.RankOf(who) != GuildStore.RankLeader))
                result = Result.SocialGroupErrorRequirementUnmet;
            if (result == Result.SocialGroupOperationOk && !await ItemUseHandler.SpendOneAsync(owner, potion.Uid))
                result = Result.SocialGroupErrorRequirementUnmet;

            await owner.SendAsync(new Game.GuildCreationResultEvent(result));
            if (result != Result.SocialGroupOperationOk) return;

            _potions.TryRemove(who, out _);
            if (name != null) guild = GuildStore.Rename(guild.Id, name);
            if (emblem != null) guild = GuildStore.SetEmblem(guild.Id, emblem.SymbolShapeId, emblem.BackgroundShapeId,
                emblem.BackgroundColor, emblem.SymbolColor);

            var members = GuildStore.Members(guild.Id);
            var header = GuildStateService.Live.Header(guild, members.Count);
            var said = InfoMessages.Message(name != null ? NameChanged : EmblemChanged);
            foreach (var member in members)
            {
                var session = SessionRegistry.FindByCharacter(member.CharacterId);
                if (session == null) continue;
                await session.SendAsync(GuildStateService.Live.Membership(guild, member.Rank, member.CharacterId));
                await session.SendAsync(header);
                await session.SendAsync(said);
                await RedrawAsync(member.CharacterId);
            }
            Console.WriteLine($"[Guild] «{guild.Name}» changed by {owner.State.CharacterName}.");
        }

        /// <summary>
        /// Founds through the command, without an editor: the same road with the capture's emblem.
        /// Returns the error message's key, or null if it was created.
        /// </summary>
        public static Task<string> CreateFromCommandAsync(GameSession session, string name)
            => FoundAsync(session, name, DefaultEmblemSymbol, DefaultEmblemSymbolColor,
                          DefaultEmblemBackground, DefaultEmblemSymbolRgb);

        /// <summary>
        /// The founding, a single one for the editor and for the command: everything is checked, the
        /// guildalogem is spent, the guild is stored and the founder is sent his part.
        /// </summary>
        /// <remarks>
        /// What goes out after the jjg, in the capture's order: ium (the guildalogem leaving), jjs, jhq,
        /// jco, jgw, khi, jgu, jhh and a jsn that redraws the founder with the guild's name under his.
        /// After the name checks, Equipment.TakeAsync sends the deletion and the weight update.
        /// The guild emote (97) follows the join event.
        /// </remarks>
        private static async Task<string> FoundAsync(GameSession session, string name,
                                                      int symbol, int symbolColor, int background, int symbolRgb)
        {
            long founderCharacterId = session.CharacterId;
            if (founderCharacterId == 0) return "guild.create.nocharacter";
            if (GuildStore.GuildOf(founderCharacterId) != null) return "guild.create.hasguild";

            name = (name ?? "").Trim();
            if (!IsValidGuildName(name)) return "guild.create.invalidname";
            if (GuildStore.ByName(name) != null) return "guild.create.exists";
            if (Equipment.HowMany(session, GuildalogemTemplate) < 1) return "guild.create.nogem";
            if (!await Equipment.TakeAsync(session, GuildalogemTemplate, 1)) return "guild.create.nogem";

            var guild = GuildStore.Create(founderCharacterId, name, symbol, symbolColor, background, symbolRgb);

            // jjs, jhq, jco, jgw, khi, jgu, jhh: the capture's order.
            await session.SendAsync(new Jondo.Unity.Protocol.Game.GuildHousesEvent([]));
            await session.SendAsync(new Game.GuildCreationResultEvent(Result.SocialGroupOperationOk));
            await GuildRankService.Live.SendAsync(session, guild.Id);
            await session.SendAsync(new Game.GuildJoinedEvent(GuildStore.RankOf(founderCharacterId), GuildStateMessages.Information(guild)));
            await session.SendAsync(new Game.EmoteAddedEvent(GuildEmote));
            var members = GuildStore.Members(guild.Id);
            await session.SendAsync(GuildRosterMessages.Live.Snapshot(members));
            await session.SendAsync(GuildStateService.Live.Header(guild, members.Count));
            await RedrawAsync(founderCharacterId);

            Console.WriteLine($"[Guild] {session.State.CharacterName} founds «{name}» " +
                              "and spends their guildalogem.");
            return null;
        }

        /// <summary>
        /// What is accepted as a guild name.
        /// </summary>
        /// <remarks>
        /// It is NOT measured: the capture only founds «Jondo». Through the altar the name is filtered by
        /// the client's own editor before sending it; this is what is asked of a name typed by hand
        /// through the command, and it is the rule PR #43 brought.
        /// </remarks>
        internal static bool IsValidGuildName(string name)
        {
            if (name.Length < 3 || name.Length > 30 || !NameLetters.IsOneAlphabet(name)) return false;
            foreach (char character in name)
            {
                if (!char.IsLetterOrDigit(character) && character != ' ' &&
                    character != '-' && character != '\'')
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Sends whoever has just joined a guild everything of his: ranks, membership, the member list
        /// and the header.
        /// </summary>
        /// <remarks>
        /// Only on joining: the jgw is "you have just joined", with its chat line and its popup.
        /// It went out too on opening the window and on every tab of it (jml, jii), and that was
        /// the "acabas de unirte al gremio" at every click. The ranks go first, as in the capture
        /// ("jco jgw"): the client's jgw handler looks the rank up among them and does not ask
        /// whether it is there.
        /// </remarks>
        public static async Task SendGuildToOwnerAsync(GameSession session, GuildStore.Guild guild)
        {
            int rank = GuildStore.RankOf(session.CharacterId);
            var members = GuildStore.Members(guild.Id);

            // The guild's own ranks: a member of a rank of its own is looked up among them.
            await GuildRankService.Live.SendAsync(session, guild.Id);
            await session.SendAsync(new Game.GuildJoinedEvent(rank, GuildStateMessages.Information(guild)));
            await session.SendAsync(GuildRosterMessages.Live.Snapshot(members));
            await session.SendAsync(GuildStateService.Live.Header(guild, members.Count));

            // And its notices, written or not written.
            if (GuildStore.NoticeOf(guild.Id, GuildStore.NoticeKind.MessageOfTheDay) is { } motd)
                await session.SendAsync(new Game.GuildMotdEvent(Notice(motd)));
            if (GuildStore.NoticeOf(guild.Id, GuildStore.NoticeKind.Bulletin) is { } bulletin)
                await session.SendAsync(BulletinMessage(bulletin));
        }

        /// <summary>
        /// Entry's silent membership, never the joined popup. The ranks are not repeated: the
        /// initial state already carried them (jco after the artisan settings), and every
        /// captured entry sends that list once, before the membership (jhe).
        /// </summary>
        internal static async Task SendMembershipAtEntryAsync(GameSession session)
        {
            long characterId = session.CharacterId;
            var guild = GuildStore.GuildOf(characterId);
            if (guild == null) return;
            int rank = GuildStore.RankOf(characterId);
            var members = GuildStore.Members(guild.Id);
            await session.SendAsync(GuildStateService.Live.Membership(guild, rank, characterId));
            await session.SendAsync(GuildStateService.Live.Header(guild, members.Count));
            await session.SendAsync(GuildRosterMessages.Live.Snapshot(members));
            if (GuildStore.NoticeOf(guild.Id, GuildStore.NoticeKind.Bulletin) is { } bulletin)
                await session.SendAsync(BulletinMessage(bulletin));
            Console.WriteLine($"[World] Guild sent for {session.State.CharacterName}: {guild.Name} ({members.Count} members).");
        }

        /// <summary>The right to write the message of the day: the guild window binds its edit to right 7 (GuildUI.InitUiBindings). Inferred.</summary>
        public const int MessageOfTheDayRight = 7;

        /// <summary>The right to write the logbook's bulletin: GuildLogBook.EnableEditIfHasRight asks for right 15.</summary>
        public const int BulletinRight = 15;

        /// <summary>
        /// The message of the day written (jjd: f1 the text, GuildUI.RequestSetMessageOfTheDay):
        /// kept, and every member on line told (jhk).
        /// </summary>
        public static Task SetMessageOfTheDayAsync(GameSession owner, Game.GuildMotdSetRequest request)
            => SetNoticeAsync(owner, request.Content, GuildStore.NoticeKind.MessageOfTheDay, MessageOfTheDayRight);

        /// <summary>The logbook's bulletin written (jik: f1 the text, GuildLogBook.OnValidBulletin): kept, and told (jjf).</summary>
        public static Task SetBulletinAsync(GameSession owner, Game.GuildBulletinSetRequest request)
            => SetNoticeAsync(owner, request.Content, GuildStore.NoticeKind.Bulletin, BulletinRight);

        internal static Game.GuildBulletinEvent BulletinMessage(GuildStore.Notice notice)
            => new(Notice(notice));

        internal static Game.SocialNoticeInformation Notice(GuildStore.Notice notice)
            => new(notice.Text, notice.WhenMs / 1000, notice.AuthorName, notice.AuthorId);

        private static async Task SetNoticeAsync(GameSession owner, string written, GuildStore.NoticeKind kind, int right)
        {
            long who = owner.CharacterId;
            var guild = who == 0 ? null : GuildStore.GuildOf(who);
            if (guild == null) return;
            if (GuildStore.RankOf(who) != GuildStore.RankLeader && !GuildStore.HasRight(who, right)) return;
            var notice = GuildStore.SetNotice(guild.Id, kind, written, who, owner.State.CharacterName);
            await TellEveryoneAsync(guild, kind == GuildStore.NoticeKind.Bulletin
                ? BulletinMessage(notice) : new Game.GuildMotdEvent(Notice(notice)));
            Console.WriteLine($"[Guild] «{guild.Name}»'s {(kind == GuildStore.NoticeKind.Bulletin ? "bulletin" : "message of the day")} written by {notice.AuthorName}.");
        }

        /// <summary>
        /// A guild's card (jhp: f1 the guild), asked from a chat link or the friends list: its
        /// members, its founding and the guild as the directory lists it (jie), which opens it.
        /// </summary>
        public static async Task ShowGuildAsync(GameSession owner, Game.GuildCardRequest request)
        {
            int id = request.GuildId;
            var guild = id == 0 ? null : GuildStore.ById(id);
            if (guild == null) return;

            var members = GuildStore.Members(guild.Id);
            long founded = DateTimeOffset.TryParse(guild.FoundedUtc, System.Globalization.CultureInfo.InvariantCulture,
                                                   System.Globalization.DateTimeStyles.AssumeUniversal, out var when)
                ? when.ToUnixTimeSeconds() : 0;
            var ranks = GuildStore.Ranks(guild.Id);
            var shown = new List<Game.Character>();
            foreach (var member in members)
            {
                var character = DatabaseManager.GetCharacterById(member.CharacterId);
                if (character != null) shown.Add(GuildDirectoryMessages.CardMember(member.CharacterId, character.Name,
                    character.Level, ranks.FirstOrDefault(r => r.Id == member.Rank)));
            }
            await owner.SendAsync(new Game.GuildCardEvent(shown, checked((int)founded), DirectoryEntryOf(guild, members.Count)));
        }

        /// <summary>A guild as the directory lists it: its sheet, its leader and how many they are.</summary>
        private static Game.GuildInformation DirectoryEntryOf(GuildStore.Guild guild, int members)
        {
            var leader = GuildStore.LeaderOf(guild.Id);
            var leaderCharacter = leader == null ? null : DatabaseManager.GetCharacterById(leader.CharacterId);
            var profile = GuildDirectoryMessages.Profile(guild, GuildStore.ProfileOf(guild.Id), leaderCharacter?.Name ?? "");
            return GuildDirectoryMessages.Entry(guild, leader?.CharacterId ?? 0, profile, members);
        }

        /// <summary>The guild window opening (jlk): the chest's tabs (ivl).</summary>
        /// <remarks>
        /// The window opens with a burst -- jlk, jiy{4}, jii{1}, jfp, jiy, then jiy{1}, jml{1},
        /// jlx{8} -- and the real server answers ivl, jci, jff, jhh, jla, jgu, jmf, in all six
        /// captures of it: ivl the jlk, jci the jiy{4}, jff the jfp, jhh and jla the bare jiy, jgu
        /// the jml and jmf the jlx; the jii is never answered anywhere (26 of 28). The header went
        /// out with the jlk, ahead of the window that shows it, and its experience bar read 0 / 0.
        /// </remarks>
        public static async Task OpenWindowAsync(GameSession owner)
        {
            long who = owner.CharacterId;
            var guild = who == 0 ? null : GuildStore.GuildOf(who);
            if (guild == null) return;
            await owner.SendAsync(GuildChestHandler.Tabs(guild.Id));
        }

        /// <summary>
        /// The members (jml {f1: true}): one full-list replacement. The jml of the perks tab and of
        /// closing the window come empty, and the capture answers them nothing.
        /// </summary>
        public static async Task MembersAsync(GameSession session, Game.GuildApplicationListenRequest request)
        {
            if (!request.Listen) return;

            long who = session.CharacterId;
            var guild = who == 0 ? null : GuildStore.GuildOf(who);
            if (guild == null) return;
            await session.SendAsync(GuildRosterMessages.Live.Snapshot(GuildStore.Members(guild.Id)));
        }

        /// <summary>
        /// The missions' ranks and categories (jgr → jgq): the preferences the tier's choice carried
        /// (jet f4), the waiting ones when a change waits for next week -- what the client's
        /// GuildMissionRanksAndCategoriesOption shows. Outside a guild, the empty answer.
        /// </summary>
        public static async Task MissionPreferencesAsync(GameSession owner, int uid)
        {
            long who = owner.CharacterId;
            var guild = who == 0 ? null : GuildStore.GuildOf(who);
            Game.GuildMissionPreferencesResponseCase answer = new Game.GuildMissionPreferencesResponseCaseError(new());
            if (guild != null)
            {
                var week = GuildActivity.Of(guild.Id, DateTimeOffset.UtcNow);
                answer = new Game.GuildMissionPreferencesResponseCaseSuccess(new(
                    GuildMissionMessages.Preferences(week.NextPreferences ?? week.Preferences)));
            }
            await owner.SendAsync(new Game.GuildMissionPreferencesResponse(answer), uid);
        }

        /// <summary>
        /// A member's weekly rewards (jga → jfz): his guild acknowledgments waiting, which the
        /// client's GuildWeeklyActivityRewardsUi draws as its first tile and warns about at 100. The
        /// capture asked it with tokens just earned and got "0a00": the tokens go to the bag at once.
        /// </summary>
        public static async Task WeeklyRewardsAsync(GameSession owner, int uid)
        {
            long who = owner.CharacterId;
            int waiting = who == 0 ? 0 : GuildActivity.AcknowledgmentsOf(who);
            await owner.SendAsync(new Game.GuildWeeklyRewardsResponse(new(waiting)), uid);
        }

        /// <summary>
        /// «Recuperar» in the weekly rewards window (jfy): the acknowledgments waiting go to the bag
        /// as their item, with the «Has conseguido» line, and the window is told it is empty (jfz).
        /// </summary>
        public static async Task CollectWeeklyRewardsAsync(GameSession owner, int uid)
        {
            long who = owner.CharacterId;
            int waiting = who == 0 ? 0 : GuildActivity.AcknowledgmentsOf(who);
            if (waiting > 0 && await WorkshopHandler.GiveAsync(owner, GuildActivity.AcknowledgmentItem, waiting))
            {
                GuildActivity.TakeAcknowledgments(who, waiting);
                await owner.SendAsync(InfoMessages.ItemChange(InfoMessages.ItemGained, waiting, GuildActivity.AcknowledgmentItem));
                await InventoryMessages.WeighAsync(owner);
                Console.WriteLine($"[Guild] {owner.State.CharacterName} collects {waiting} guild acknowledgments.");
            }
            await WeeklyRewardsAsync(owner, uid);
        }

        /// <summary>When the week starts again (jew → jez), on root 3 with the request's id.</summary>
        public static Task WeeklyResetAsync(GameSession session, int uid)
            => session.SendAsync(GuildProtocol.BuildWeeklyReset(DateTime.UtcNow), uid);

        /// <summary>
        /// A tab of the window (jiy). With f2 = 4 the directory sheet (jci) is answered, which is the
        /// only pair of the opening measured on its own -- twice in the capture of founding «Jondo» --;
        /// without f2, the header (jhh) and the remaining contributions (jla), the two the opening
        /// burst's captures have between the jfp's jff and the jml's jgu.
        /// </summary>
        public static async Task TabAsync(GameSession session, Game.GuildInformationRequest request)
        {
            long who = session.CharacterId;
            var guild = who == 0 ? null : GuildStore.GuildOf(who);
            if (guild == null) return;

            switch (request.InformationType)
            {
                // The 3.6 opening capture asks for the profile using the value labelled InfoHouses.
                case Game.GuildInformationType.InfoHouses when GameNodeProxy.UsesLegacyRouting:
                case Game.GuildInformationType.InfoRecruitment:
                    await session.SendAsync(ProfileOf(guild));
                    break;
                case Game.GuildInformationType.InfoGeneral:
                    await GuildStateService.Live.SendHeaderAsync(session, guild);
                    await session.SendAsync(new Game.GuildContributionLeftEvent(GuildStore.ContributionsLeft(who)));
                    if (GuildStore.NoticeOf(guild.Id, GuildStore.NoticeKind.Bulletin) is { } bulletin)
                        await session.SendAsync(BulletinMessage(bulletin));
                    break;
                case Game.GuildInformationType.InfoMembers when !GameNodeProxy.UsesLegacyRouting:
                    await session.SendAsync(GuildRosterMessages.Live.Snapshot(GuildStore.Members(guild.Id)));
                    break;
                case Game.GuildInformationType.InfoHouses:
                    await HouseHandler.SendGuildHousesAsync(session);
                    break;
            }
        }

        /// <summary>A guild's directory sheet, with its leader's name in it.</summary>
        private static Game.GuildRecruitmentEvent ProfileOf(GuildStore.Guild guild)
        {
            var leader = GuildStore.LeaderOf(guild.Id);
            string leaderName = leader == null ? "" : DatabaseManager.GetCharacterById(leader.CharacterId)?.Name ?? "";
            return new(GuildDirectoryMessages.Profile(guild, GuildStore.ProfileOf(guild.Id), leaderName));
        }

        /// <summary>The opening's jfp: the guild's week (jff), its tier or none.</summary>
        /// <remarks>
        /// As an answer, root 3 with the request's id, as in all eight captured: it went out as a
        /// push, and the window waits for its answer before asking for the members.
        /// </remarks>
        public static async Task WeekAsync(GameSession owner, int uid)
        {
            long who = owner.CharacterId;
            var guild = who == 0 ? null : GuildStore.GuildOf(who);
            if (guild == null) return;
            var now = DateTimeOffset.UtcNow;
            await owner.SendAsync(GuildMissionMessages.Week(GuildActivity.Of(guild.Id, now),
                GuildActivity.TokenCapOf(guild), GuildActivity.TokensOf(who, now)), uid);
        }

        /// <summary>
        /// Choosing the guild's tier (jet {f1 the tier, f4 the mission preferences}), answered with
        /// the week as it is left (jdb). Only the leader and the ranks with the right "Gestionar la
        /// franja de actividad"; to anybody else the week goes back unchanged.
        /// </summary>
        /// <remarks>
        /// The client builds the jet in one place (ffr, four identical copies): f1 the tier it was
        /// given, f4 the preferences' two lists. The capture of choosing tier 1: "jet {f1 1, f4 {}}"
        /// and back "jdb {f2 {f1 {}, f2 {f1 1, f3 250}, f3 {the missions}}}".
        /// </remarks>
        public static async Task ChooseTierAsync(GameSession session, Game.GuildActivityTierSelectRequest request, int uid)
        {
            long who = session.CharacterId;
            var guild = who == 0 ? null : GuildStore.GuildOf(who);
            if (guild == null) return;

            int tier = request.TierId;
            byte[] preferences = GuildProtocol.StoredPreferences(request.Preferences);

            var now = DateTimeOffset.UtcNow;
            var was = GuildActivity.Of(guild.Id, now);
            var week = GuildStore.HasRight(who, GuildActivity.ManageActivityRight)
                ? GuildActivity.Choose(guild.Id, tier, preferences, now)
                : null;
            if (week != null)
            {
                Console.WriteLine($"[Guild] «{guild.Name}» chooses activity tier {tier}" +
                                  (week.PendingActivityId != 0 ? " for next week." : "."));
                LogWeekChoice(session, guild, was, week, preferences);
            }
            week ??= GuildActivity.Of(guild.Id, now);
            if (!week.HasActivity) return;

            await session.SendAsync(GuildMissionMessages.Tier(week, GuildActivity.TokenCapOf(guild),
                GuildActivity.TokensOf(who, now), Pool(guild.Id, who, now)), uid);
        }

        /// <summary>
        /// A week's choice in the journal: next week's tier when it changed, the missions'
        /// configuration when it did (a guild's first choice is neither).
        /// </summary>
        private static void LogWeekChoice(GameSession actor, GuildStore.Guild guild, GuildActivity.Week was,
                                          GuildActivity.Week week, byte[] preferences)
        {
            long who = actor.CharacterId;
            string name = actor.State.CharacterName;
            if (week.PendingActivityId != 0 && week.PendingActivityId != was.PendingActivityId)
                GuildStore.Log(guild.Id, GuildLogProtocol.NextWeekly,
                    GuildLogProtocol.NextWeeklyLine(who, name, week.PendingActivityId), who, name);
            byte[] before = was.NextPreferences ?? was.Preferences ?? Array.Empty<byte>();
            if (was.HasActivity && !before.AsSpan().SequenceEqual(preferences ?? Array.Empty<byte>()))
                GuildStore.Log(guild.Id, GuildLogProtocol.MissionConfiguration,
                    GuildLogProtocol.MissionConfigurationLine(who, name), who, name);
        }

        /// <summary>
        /// Next week's tier saved (jey: f1 the tier). GuildMissionTierOption.OnSaveTier sends it only
        /// once the guild has a tier, its save button asking for right 40; before that the tier goes
        /// in a jet with the preferences. Kept with the preferences as they stand and answered with
        /// the week (jex), whose f5 the window shows as next week's tier; the other members on line
        /// are told the week too.
        /// </summary>
        public static async Task SaveTierAsync(GameSession owner, Game.GuildNextWeeklyActivityRequest request)
        {
            long who = owner.CharacterId;
            var guild = who == 0 ? null : GuildStore.GuildOf(who);
            if (guild == null) return;
            int tier = request.ActivityId;

            var now = DateTimeOffset.UtcNow;
            var was = GuildActivity.Of(guild.Id, now);
            if (!was.HasActivity) return;
            byte[] preferences = was.NextPreferences ?? was.Preferences;
            var week = GuildStore.HasRight(who, GuildActivity.ManageActivityRight)
                ? GuildActivity.Choose(guild.Id, tier, preferences, now)
                : null;
            if (week != null)
            {
                Console.WriteLine($"[Guild] «{guild.Name}» saves activity tier {tier} for next week.");
                LogWeekChoice(owner, guild, was, week, preferences);
            }

            await owner.SendAsync(new Game.GuildWeeklyActivityUpdatedEvent(GuildMissionMessages.Activity(
                week ?? was, GuildActivity.TokenCapOf(guild), GuildActivity.TokensOf(who, now))));
            if (week != null && week.PendingActivityId != was.PendingActivityId)
                await GuildMissionWatcher.TellTheWeekAsync(guild, now, except: who);
        }

        /// <summary>
        /// The missions' ranks and categories saved (jgg: f1 jgs). GuildMissionRanksAndCategoriesOption.OnSave
        /// sends it only once the guild has a tier, its save button asking for right 39; they apply
        /// from next week, as the tier does, the tier left as it stands. Answered with jgl: f2 { the
        /// preferences as saved }, or f1 {} when they were not.
        /// </summary>
        public static async Task SaveMissionPreferencesAsync(GameSession owner, Game.GuildMissionPreferencesUpdateRequest request, int uid)
        {
            long who = owner.CharacterId;
            var guild = who == 0 ? null : GuildStore.GuildOf(who);
            if (guild == null) return;
            byte[] preferences = GuildProtocol.StoredPreferences(request.Preferences);

            var now = DateTimeOffset.UtcNow;
            var was = GuildActivity.Of(guild.Id, now);
            var week = was.HasActivity && GuildStore.HasRight(who, GuildMissions.ManageMissionsRight)
                ? GuildActivity.Choose(guild.Id, was.PendingActivityId != 0 ? was.PendingActivityId : was.ActivityId, preferences, now)
                : null;
            if (week != null)
            {
                Console.WriteLine($"[Guild] «{guild.Name}» saves its missions' ranks and categories for next week.");
                LogWeekChoice(owner, guild, was, week, preferences);
            }

            await owner.SendAsync(new Game.GuildMissionPreferencesUpdateResponse(week == null
                ? new Game.GuildMissionPreferencesUpdateResponseCaseError(new())
                : new Game.GuildMissionPreferencesUpdateResponseCaseSuccess(new(
                    GuildMissionMessages.Preferences(week.NextPreferences ?? week.Preferences)))), uid);
        }

        /// <summary>
        /// The missions tab (jeu → jei): the week's twelve, drawn the first time they are asked
        /// while the guild has a tier (GuildMissions), each as the member stands on it
        /// (GuildMissionWatcher); the empty tab without one.
        /// </summary>
        public static async Task MissionsAsync(GameSession owner, int uid)
        {
            long who = owner.CharacterId;
            var guild = who == 0 ? null : GuildStore.GuildOf(who);
            var pool = guild == null ? new Game.GuildMissionPool([], []) : Pool(guild.Id, who, DateTimeOffset.UtcNow);
            await owner.SendAsync(GuildMissionMessages.List(pool), uid);
        }

        private static Game.GuildMissionPool Pool(long guildId, long who, DateTimeOffset now)
            => GuildMissionMessages.Pool(GuildMissions.ForPanel(guildId, now), GuildMissions.StandingsOf(guildId, who, now),
                GuildMissionWatcher.SubscribersOf(guildId, now));

        /// <summary>
        /// Marking a mission as interesting, or not (jej: f1 on, f2 its uuid): the guide's
        /// favourites, whose count shows on each card. Answered with the card as it now stands
        /// (jdk), and the card to every other member connected.
        /// </summary>
        public static async Task InterestAsync(GameSession owner, Game.GuildMissionSubscribeRequest request, int uid)
        {
            long who = owner.CharacterId;
            var guild = who == 0 ? null : GuildStore.GuildOf(who);
            if (guild == null) return;
            var now = DateTimeOffset.UtcNow;
            var mission = GuildMissions.ForPanel(guild.Id, now).FirstOrDefault(m => m.Uuid == request.MissionUuid);
            if (mission == null) return;

            GuildMissions.SetInterest(guild.Id, mission.Slot, who, request.Subscribe, now);
            var standing = GuildMissions.StandingsOf(guild.Id, who, now).GetValueOrDefault(mission.Slot, GuildMissions.Standing.None);
            var card = GuildMissionMessages.Mission(mission, standing, GuildMissionWatcher.SubscribersOf(guild.Id, now).GetValueOrDefault(mission.Slot));
            await owner.SendAsync(new Game.GuildMissionSubscribeResponse(new Game.GuildMissionSubscribeResponseCaseSuccess(new(card))), uid);
            await GuildMissionWatcher.TellMissionAsync(guild, mission, now, except: who);
        }

        /// <summary>
        /// Rerolling a mission (jeq: f2 its uuid, f1 an enum the card leaves at 0): with the right «Gestionar los encargos» and the
        /// tier's price in guild kamas (50 to 750), the card's mission is swapped for another of its
        /// rank and category not seen this week (GuildMissions.Reroll). Only the requester gets the
        /// answer (jed); the others get a mission update and the guild's kamas go to
        /// everybody. With none left, the jed that makes the client say so.
        /// </summary>
        public static async Task RerollMissionAsync(GameSession owner, Game.GuildMissionRerollRequest request, int uid)
        {
            long who = owner.CharacterId;
            var guild = who == 0 ? null : GuildStore.GuildOf(who);
            if (guild == null || !GuildStore.HasRight(who, GuildMissions.ManageMissionsRight)) return;
            string uuid = request.MissionUuid;
            if (string.IsNullOrEmpty(uuid)) return;

            var now = DateTimeOffset.UtcNow;
            var tier = GuildActivity.TierOf(GuildActivity.Of(guild.Id, now).ActivityId);
            if (tier == null) return;

            var (outcome, old, fresh) = GuildMissions.Reroll(guild.Id, uuid, now, Random.Shared,
                () => GuildStore.SpendGuildKamas(guild.Id, tier.RerollCost));
            if (outcome == GuildMissions.RerollOutcome.NoneLeft)
                await owner.SendAsync(new Game.GuildMissionRerollResponse(new Game.GuildMissionRerollResponseCaseError(new())), uid);
            if (outcome != GuildMissions.RerollOutcome.Done) return;

            Console.WriteLine($"[Guild] «{guild.Name}» rerolls mission {old.MissionId} into {fresh.MissionId} " +
                              $"for {tier.RerollCost} guild kamas.");
            string rerolledBy = owner.State.CharacterName;
            GuildStore.Log(guild.Id, GuildLogProtocol.MissionReroll,
                GuildLogProtocol.MissionRerollLine(who, rerolledBy, old.MissionId, fresh.MissionId), who, rerolledBy);
            await owner.SendAsync(new Game.GuildMissionRerollResponse(new Game.GuildMissionRerollResponseCaseSuccess(
                new(old.Uuid, GuildMissionMessages.Mission(fresh)))), uid);
            await GuildMissionWatcher.TellMissionAsync(guild, fresh, now, except: who);
            var paid = GuildStore.ById(guild.Id) ?? guild;
            await TellEveryoneAsync(paid, new Game.GuildKamasUpdatedEvent(paid.GuildKamas));
        }

        // ─── Ranks ─────────────────────────────────────────────────────────────

        /// <summary>Opening rank management (jcs): the jco with the guild's ranks.</summary>
        public static async Task RanksAsync(GameSession owner)
        {
            long who = owner.CharacterId;
            var guild = who == 0 ? null : GuildStore.GuildOf(who);
            if (guild == null) return;
            await GuildRankService.Live.SendAsync(owner, guild.Id);
        }

        /// <summary>Only the leader touches the ranks. Returns his guild, or null if he may not.</summary>
        private static GuildStore.Guild GuildIfLeader(long who)
        {
            if (who == 0 || GuildStore.RankOf(who) != GuildStore.RankLeader) return null;
            return GuildStore.GuildOf(who);
        }

        /// <summary>
        /// Editing a rank (jct): the whole rank as the editor leaves it, and the jco back.
        /// </summary>
        /// <remarks>
        /// Measured twice in «muchas acciones»: renaming rank 1 to «Tesorero» with its f4 empty -- and the
        /// server keeps the icon 116 it had -- and renaming rank 2 to «Test rango».
        /// </remarks>
        public static async Task EditRankAsync(GameSession owner, Game.GuildRankUpdateRequest request)
        {
            var guild = GuildIfLeader(owner.CharacterId);
            if (guild == null || request.Rank is not { } inner) return;
            var rank = GuildStore.Ranks(guild.Id).Find(r => r.Id == inner.Id);
            if (rank == null) return;
            ApplyRank(rank, inner);
            GuildStore.SaveRank(rank);
            LogRank(owner, guild, rank, GuildLogProtocol.RankAction.Updated);

            await GuildRankService.Live.SendAsync(owner, guild.Id);
            Console.WriteLine($"[Guild] Rank {rank.Id} of «{guild.Name}» edited: «{rank.Name}».");
        }

        /// <summary>
        /// Every rank at once (jcu: f1 each rank, as the jco carries them), the ranks window's
        /// UpdateAllRankRequestAction after dragging them into another order: each saved, the jco back.
        /// </summary>
        public static async Task UpdateRanksAsync(GameSession owner, Game.GuildRankUpdateAllRequest request)
        {
            var guild = GuildIfLeader(owner.CharacterId);
            if (guild == null) return;

            var ranks = GuildStore.Ranks(guild.Id);
            foreach (var update in request.Ranks)
            {
                var rank = ranks.Find(r => r.Id == update.Id);
                if (rank == null) continue;
                if (ApplyRank(rank, update)) LogRank(owner, guild, rank, GuildLogProtocol.RankAction.Updated);
                GuildStore.SaveRank(rank);
            }
            await GuildRankService.Live.SendAsync(owner, guild.Id);
            Console.WriteLine($"[Guild] The ranks of «{guild.Name}» are saved in a new order.");
        }

        /// <summary>
        /// A rank as the client sends it (ldt: f2 name, f3 { f1 flag, f3 rights }, f4 { f2 icon,
        /// f3 order }, f5 id) over the stored one: what it leaves out stays. True when its name or
        /// rights changed.
        /// </summary>
        private static bool ApplyRank(GuildStore.Rank rank, Game.RankInformation update)
        {
            bool changed = update.Name.Length > 0 && update.Name != rank.Name;
            if (changed) rank.Name = update.Name;
            if (update.PrivateInformation is { } info)
            {
                var rights = GuildProtocol.StoredIds(info.Rights);
                changed |= !rights.AsSpan().SequenceEqual(rank.Rights);
                rank.Rights = rights;
                rank.Flag = info.Modifiable;
            }
            if (update.OrderAndGfx is { } look)
            {
                if (look.GfxId != 0) rank.Icon = look.GfxId;
                // A present but empty look accompanies name-only edits. Reorders can select position zero.
                if (look.Order >= 0 && (look.Order != 0 || look.GfxId != 0)) rank.Order = look.Order;
            }
            return changed;
        }

        /// <summary>A rank's permissions (jck): f1 the list as it is, f2 the rank. The mark stays.</summary>
        public static async Task SetRightsAsync(GameSession owner, Game.GuildRightsUpdateRequest request)
        {
            var guild = GuildIfLeader(owner.CharacterId);
            if (guild == null) return;
            var rank = GuildStore.Ranks(guild.Id).Find(r => r.Id == request.RankId);
            if (rank == null) return;
            rank.Rights = GuildProtocol.StoredIds(request.Rights);
            GuildStore.SaveRank(rank);
            LogRank(owner, guild, rank, GuildLogProtocol.RankAction.Updated);

            await GuildRankService.Live.SendAsync(owner, guild.Id);
        }

        /// <summary>
        /// Deleting a rank (jcn): f1 the rank, f2 the one its members go to -- the client's
        /// RemoveRankUi (ffr.beeb). The jco back, each member moved told to everybody (jgz).
        /// </summary>
        public static async Task DeleteRankAsync(GameSession owner, Game.GuildRankRemoveRequest request)
        {
            var guild = GuildIfLeader(owner.CharacterId);
            if (guild == null) return;
            int rankId = request.RankId;
            int replacement = request.NewRankId;
            var rank = GuildStore.Ranks(guild.Id).Find(r => r.Id == rankId);
            var moved = rank == null ? null : GuildStore.DeleteRank(guild.Id, rankId, replacement);
            if (moved == null)
            {
                await GuildRankService.Live.SendAsync(owner, guild.Id);
                return;
            }

            LogRank(owner, guild, rank!, GuildLogProtocol.RankAction.Deleted);
            await GuildRankService.Live.SendAsync(owner, guild.Id);
            foreach (long member in moved)
            {
                var character = DatabaseManager.GetCharacterById(member);
                var updated = GuildStore.MemberOf(member);
                if (character != null && updated != null)
                    await TellEveryoneAsync(guild, GuildRosterMessages.Live.Update(updated, character));
            }
            Console.WriteLine($"[Guild] Rank {rankId} «{rank!.Name}» of «{guild.Name}» deleted; {moved.Count} member(s) to rank {replacement}.");
        }

        /// <summary>A rank created, changed or deleted, in the journal.</summary>
        private static void LogRank(GameSession actor, GuildStore.Guild guild, GuildStore.Rank rank, GuildLogProtocol.RankAction action)
            => GuildStore.Log(guild.Id, GuildLogProtocol.RankChange, GuildLogProtocol.RankLine(rank.Id, rank.Name, action),
                              actor.CharacterId, actor.State.CharacterName);

        /// <summary>Creating a rank (jcv): f1 the order, f4 the name, f5 the icon.</summary>
        public static async Task CreateRankAsync(GameSession owner, Game.GuildRankCreateRequest request)
        {
            var guild = GuildIfLeader(owner.CharacterId);
            if (guild == null) return;
            var created = GuildStore.CreateRank(guild.Id, request.Name, request.GfxId, request.ParentRankId);
            LogRank(owner, guild, created, GuildLogProtocol.RankAction.Created);
            await GuildRankService.Live.SendAsync(owner, guild.Id);
            Console.WriteLine($"[Guild] Rank {created.Id} «{created.Name}» created in «{guild.Name}».");
        }

        /// <summary>
        /// A member's rank from the members window (jgv): f2 the member, f4 the rank. Read off the client
        /// (GuildMemberRightsUI.OnModifyRank, ffr.beet), which never fills the f3. Measured in
        /// «...-intentar asignar rango a otro»: "108590d8c69e052001", rank 1 to a member who had just
        /// joined, refused with the lqn 740 and its "24" -- a member has to have been in the guild a day.
        /// </summary>
        public static async Task AssignRankAsync(GameSession owner, Game.GuildMemberParametersChangeRequest request)
        {
            string error = await SetMemberRankAsync(owner.CharacterId, request.MemberId, request.RankId);
            if (error == "guild.rank.toosoon")
            {
                await owner.SendAsync(InfoMessages.Error(InfoMessages.RankChangeTooSoon,
                    GuildStore.RankChangeMinimumHours.ToString()));
            }
        }

        /// <summary>A member's rank by his name, from the command. Returns the error's key, or null.</summary>
        public static async Task<string> SetMemberRankAsync(long assignerCharacterId, string targetName, int rankId)
        {
            var guild = GuildStore.GuildOf(assignerCharacterId);
            if (guild == null) return "guild.noguild";
            foreach (var member in GuildStore.Members(guild.Id))
            {
                var character = DatabaseManager.GetCharacterById(member.CharacterId);
                if (character != null && string.Equals(character.Name, targetName, System.StringComparison.OrdinalIgnoreCase))
                    return await SetMemberRankAsync(assignerCharacterId, member.CharacterId, rankId);
            }
            return "guild.kick.notmember";
        }

        /// <summary>
        /// A member's rank, from the window or from the command. Returns the error's key, or null if it
        /// was changed and everybody has the entry brought up to date (jgz).
        /// </summary>
        /// <remarks>
        /// The leader gives any rank; anybody else needs right 26 of the client's data, "Atribuir
        /// rangos inferiores al mío", and only gives ranks below his own to members below him. And a
        /// member who joined less than a day ago keeps his rank, as the real server answered.
        ///
        /// Giving the leader's rank hands the guild over: the guild has one leader, so the one who
        /// was takes the rank the other one had. That swap is NOT measured -- the capture's attempt
        /// was refused before it -- and is the choice that loses nobody's rank.
        /// </remarks>
        public static async Task<string> SetMemberRankAsync(long assignerCharacterId, long targetCharacterId, int rankId)
        {
            var guild = GuildStore.GuildOf(assignerCharacterId);
            if (guild == null) return "guild.noguild";
            var ranks = GuildStore.Ranks(guild.Id);
            var rank = ranks.Find(r => r.Id == rankId);
            if (rank == null) return "guild.rank.norank";

            var members = GuildStore.Members(guild.Id);
            var assigner = members.Find(m => m.CharacterId == assignerCharacterId);
            var target = members.Find(m => m.CharacterId == targetCharacterId);
            if (assigner == null || target == null) return "guild.kick.notmember";
            if (target.CharacterId == assigner.CharacterId) return "guild.rank.self";

            if (assigner.Rank != GuildStore.RankLeader)
            {
                int own = ranks.Find(r => r.Id == assigner.Rank)?.Order ?? int.MaxValue;
                int theirs = ranks.Find(r => r.Id == target.Rank)?.Order ?? int.MaxValue;
                if (!GuildStore.HasRight(assignerCharacterId, GuildStore.AssignRanksRight)
                    || rank.Order <= own || theirs <= own)
                    return "guild.rank.noright";
            }

            long since = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - target.JoinedUtcMs;
            if (since < GuildStore.RankChangeMinimumHours * 3_600_000L) return "guild.rank.toosoon";

            var changed = new List<GuildStore.Member> { GuildStore.SetRank(target.CharacterId, rankId) };
            if (rankId == GuildStore.RankLeader && assigner.Rank == GuildStore.RankLeader)
                changed.Add(GuildStore.SetRank(assigner.CharacterId, target.Rank));

            // The journal: «{0} ha sido nombrado {1} por {2}», for each one whose rank changed.
            string assignerName = DatabaseManager.GetCharacterById(assignerCharacterId)?.Name ?? "";
            foreach (var member in changed)
            {
                var given = ranks.Find(r => r.Id == member.Rank);
                string name = DatabaseManager.GetCharacterById(member.CharacterId)?.Name ?? "";
                if (given != null)
                    GuildStore.Log(guild.Id, GuildLogProtocol.PlayerRank,
                        GuildLogProtocol.PlayerRankLine(given.Id, given.Name, member.CharacterId, name, assignerCharacterId, assignerName),
                        assignerCharacterId, assignerName);
            }

            foreach (var member in changed)
            {
                var character = DatabaseManager.GetCharacterById(member.CharacterId);
                if (character != null)
                    await TellEveryoneAsync(guild, GuildRosterMessages.Live.Update(member, character));
            }
            return null;
        }

        // ─── The note, the log and the directory ────────────────────────────────

        /// <summary>
        /// A member came into the world or left it: the others' member lists see it (jgz), and on
        /// coming in those who asked to be warned are (jhd).
        /// </summary>
        public static async Task TellConnectionAsync(long characterId, bool online)
        {
            var guild = GuildStore.GuildOf(characterId);
            var member = guild == null ? null : GuildStore.Members(guild.Id).Find(m => m.CharacterId == characterId);
            var character = member == null ? null : DatabaseManager.GetCharacterById(characterId);
            if (character == null) return;

            var updated = GuildRosterMessages.Live.Update(member, character, online);
            await GuildPresenceService.Live.BroadcastAsync(guild.Id, characterId, online, updated);
        }

        internal static async Task TellEveryoneAsync(GuildStore.Guild guild, Game.GameEvent message)
        {
            foreach (var member in GuildStore.Members(guild.Id))
            {
                var session = SessionRegistry.FindByCharacter(member.CharacterId);
                if (session != null) await session.SendAsync(message);
            }
        }

        /// <summary>
        /// A member's note (jjj): f1 the text, f3 the character. Measured in «muchas acciones»: «hola»
        /// on the leader himself, and back his whole entry with the note and the time in f7.f8.
        /// </summary>
        public static async Task NoteAsync(GameSession owner, Game.GuildNoteUpdateRequest request)
        {
            var guild = GuildIfLeader(owner.CharacterId);
            if (guild == null) return;
            long target = request.PlayerId;

            var member = GuildStore.MemberOf(target);
            if (member == null || member.GuildId != guild.Id) return;
            var character = DatabaseManager.GetCharacterById(target);
            if (character == null) return;

            var updated = GuildStore.SetNote(target, request.Note, System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            await TellEveryoneAsync(guild, GuildRosterMessages.Live.Update(updated, character));
        }

        /// <summary>The log (jim → jil).</summary>
        public static async Task LogAsync(GameSession owner)
        {
            long who = owner.CharacterId;
            var guild = who == 0 ? null : GuildStore.GuildOf(who);
            if (guild == null) return;
            await owner.SendAsync(GuildLogbookMessages.Snapshot(GuildStore.LogOf(guild.Id)));
        }

        /// <summary>
        /// Writing the directory sheet (jcc): it is stored as it arrives and the jci is returned with the
        /// time and the leader filled in. Measured in the capture of founding «Jondo» and again in the
        /// contributing one, with the same sheet.
        /// </summary>
        public static async Task SetProfileAsync(GameSession session, Game.GuildRecruitmentUpdateRequest request)
        {
            if (request.Recruitment is not { } recruitment) return;
            var guild = GuildIfLeader(session.CharacterId);
            if (guild == null) return;

            var profile = new GuildStore.Profile
            {
                GuildId = guild.Id, WhenMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                Description = recruitment.Text, Title = recruitment.Title, MinLevel = recruitment.MinLevel,
                MaxLevel = recruitment.MinSuccess, // Historical column name for the achievement threshold.
                Tags = GuildProtocol.StoredIds(recruitment.SelectedCriterion),
                F6 = GuildProtocol.StoredIds(recruitment.SelectedLanguages),
                F5 = recruitment.RecruitmentType switch
                {
                    Game.SocialRecruitmentType.Automatic => AutomaticRecruitment,
                    Game.SocialRecruitmentType.Manual => 2,
                    _ => 0,
                },
            };

            GuildStore.SaveProfile(profile);
            await session.SendAsync(ProfileOf(guild));
            Console.WriteLine($"[Guild] Profile of «{guild.Name}» written: «{profile.Title}».");
        }

        /// <summary>
        /// Searching the directory (jjm): the list of guilds (jiv). The jme that comes before it in the
        /// captures answers the jlu the client sends together with the jjm: see OwnApplicationAsync.
        /// </summary>
        /// <remarks>
        /// The jjm's filters -- levels, activities -- are not applied: with the guilds there are on a
        /// server of this size, the whole list is the useful answer. All those with a written sheet go,
        /// and also those without one, with the empty one.
        /// </remarks>
        public static async Task SearchAsync(GameSession owner)
        {
            var entries = new List<Game.GuildInformation>();
            foreach (var guild in GuildStore.AllGuilds())
                entries.Add(DirectoryEntryOf(guild, GuildStore.Members(guild.Id).Count));

            await owner.SendAsync(GuildDirectoryMessages.Summary(entries));
        }

        /// <summary>
        /// Leaving the guild or expelling from it (jho): f1 the character. One's own id leaves: he is
        /// taken out and it is confirmed with khj, which is how the client empties the window,
        /// measured in «salir de mi gremio». Somebody else's expels him: the members window's kick
        /// popup (GuildMembersUI.OpenKickMemberPopup) sends this same message with the member's id,
        /// and taking every jho for leaving made whoever expelled leave the guild instead.
        /// </summary>
        public static async Task LeaveAsync(GameSession owner, Game.GuildKickRequest request)
        {
            long who = owner.CharacterId;
            long target = request.KickedId;
            if (target != 0 && target != who)
            {
                await KickAsync(who, target);
                return;
            }
            if (who == 0) return;
            var departure = GuildStore.Leave(who);
            if (departure == null) return;

            await GoneAsync(owner);
            await DepartedAsync(departure, who);
            Console.WriteLine($"[Guild] {owner.State.CharacterName} leaves «{departure.Guild.Name}».");
        }

        /// <summary>
        /// What follows somebody's going, for the others: when the guild is dissolved, its
        /// applicants told as refused; else the list for everybody, and a new leader's entry.
        /// </summary>
        private static async Task DepartedAsync(GuildStore.Departure departure, long who)
        {
            var guild = departure.Guild;
            if (departure.Dissolved)
            {
                foreach (long applicant in departure.Applicants)
                {
                    var session = SessionRegistry.FindByCharacter(applicant);
                    if (session != null)
                        await session.SendAsync(new Game.GuildApplicationAnswerEvent(GuildStateMessages.Information(guild), false));
                }
                return;
            }

            await RefreshEveryoneAsync(guild, who);
            if (departure.NewLeader == 0) return;
            var leader = GuildStore.MemberOf(departure.NewLeader);
            var character = DatabaseManager.GetCharacterById(departure.NewLeader);
            if (leader != null && character != null)
                await TellEveryoneAsync(guild, GuildRosterMessages.Live.Update(leader, character));
            Console.WriteLine($"[Guild] «{guild.Name}»: {departure.NewLeader} leads it now.");
        }

        /// <summary>
        /// What whoever is left without a guild receives, whether he leaves or is thrown out: the capture
        /// «salir de mi gremio» after the jho is khj {f1: 97}, an empty jhc and a jsn that redraws him
        /// without the guild's name under his. It is sent through the session passed, which may not be
        /// the one that spoke: the expelled player is told from the session of whoever expels him.
        /// </summary>
        private static async Task GoneAsync(GameSession session)
        {
            await session.SendAsync(new Game.EmoteRemovedEvent(GuildEmote));
            await session.SendAsync(new Game.GuildLeftEvent());
            await RedrawAsync(session.CharacterId);
        }

        /// <summary>
        /// The character drawn again (jsn), through his own stream and for whoever shares his map,
        /// so the guild's name and emblem appear or go under his name.
        /// </summary>
        /// <remarks>
        /// Founding, joining and leaving all end with it in the captures. Joining did not send it,
        /// so whoever accepted an invitation kept being drawn without the guild until the map was
        /// loaded again; and it went to him alone, so the rest of the map never saw the change.
        /// </remarks>
        private static async Task RedrawAsync(long characterId)
        {
            var session = SessionRegistry.FindByCharacter(characterId);
            var character = DatabaseManager.GetCharacterById(characterId);
            if (session == null || character == null) return;

            await MapPresenceService.Live.RefreshAsync(session, character);
        }

        /// <summary>
        /// Expelling a member. Returns the error message's key, or null if he is out.
        /// </summary>
        /// <remarks>
        /// What is measured is how each one ends up: the expelled player receives the same as
        /// whoever leaves of his own accord -- khj, jhc and his jsn without a guild --, and the others
        /// get the list and the header brought up to date.
        ///
        /// It takes right 13 of the client's data, "Excluir a un miembro" (the leader has them all),
        /// and nobody expels the leader nor himself: the jho with one's own id is for leaving.
        /// </remarks>
        public static async Task<string> KickAsync(long kickerCharacterId, string targetName)
        {
            var guild = GuildStore.GuildOf(kickerCharacterId);
            if (guild == null) return "guild.noguild";

            foreach (var member in GuildStore.Members(guild.Id))
            {
                var character = DatabaseManager.GetCharacterById(member.CharacterId);
                if (character != null && string.Equals(character.Name, targetName, System.StringComparison.OrdinalIgnoreCase))
                    return await KickAsync(kickerCharacterId, member.CharacterId);
            }
            return "guild.kick.notmember";
        }

        /// <summary>Expelling a member by his character, from the jho or from the command.</summary>
        public static async Task<string> KickAsync(long kickerCharacterId, long targetCharacterId)
        {
            var guild = GuildStore.GuildOf(kickerCharacterId);
            if (guild == null) return "guild.noguild";
            if (!GuildStore.HasRight(kickerCharacterId, GuildStore.ExpelRight)) return "guild.kick.noright";

            var target = GuildStore.Members(guild.Id).Find(m => m.CharacterId == targetCharacterId);
            if (target == null) return "guild.kick.notmember";
            if (target.CharacterId == kickerCharacterId) return "guild.kick.self";
            if (target.Rank == GuildStore.RankLeader) return "guild.kick.noright";
            string targetName = DatabaseManager.GetCharacterById(target.CharacterId)?.Name ?? target.CharacterId.ToString();

            // Never the leader nor the last one (the kicker is still in): no succession, no dissolution.
            GuildStore.Leave(target.CharacterId);

            var kicked = SessionRegistry.FindByCharacter(target.CharacterId);
            if (kicked != null) await GoneAsync(kicked);

            await RefreshEveryoneAsync(guild);
            Console.WriteLine($"[Guild] {targetName} expelled from «{guild.Name}».");
            return null;
        }

        /// <summary>
        /// A character deleted, out of his guild as if he had left it. The deletion keeps the
        /// guilds' rows (DatabaseManager.DeleteCharacter), so he stayed a member in its list.
        /// </summary>
        public static Task CharacterGoneAsync(long characterId) => CharacterGoneAsync(characterId, null, 0);

        internal static async Task CharacterGoneAsync(long characterId, string? previousName, long previousAccountId)
        {
            var departure = GuildStore.Leave(characterId, previousName, previousAccountId);
            if (departure == null) return;
            await DepartedAsync(departure, characterId);
            Console.WriteLine($"[Guild] {characterId} leaves «{departure.Guild.Name}»: the character is deleted.");
        }

        /// <summary>
        /// At startup, the members whose character is gone, out of their guild as <see cref="CharacterGoneAsync"/>
        /// takes them, and the guilds already left with nobody dissolved. Returns how many members.
        /// </summary>
        public static int SweepGoneMembers()
        {
            var gone = DatabaseManager.GoneCharactersIn("GuildMembers");
            foreach (long characterId in gone) CharacterGoneAsync(characterId).GetAwaiter().GetResult();
            if (gone.Count > 0) Console.WriteLine($"[Guild] {gone.Count} member(s) without a character taken out of their guild.");
            int empty = GuildStore.DissolveEmpty();
            if (empty > 0) Console.WriteLine($"[Guild] {empty} guild(s) with nobody in them dissolved.");
            return gone.Count;
        }

        /// <summary>
        /// Brings the window up to date for everybody in the guild who is connected: the member list and
        /// the header with how many they are. It is what is needed when somebody joins or leaves.
        /// </summary>
        private static async Task RefreshEveryoneAsync(GuildStore.Guild guild, long exceptCharacter = 0)
        {
            var members = GuildStore.Members(guild.Id);
            var list = GuildRosterMessages.Live.Snapshot(members);
            var header = GuildStateService.Live.Header(guild, members.Count);

            foreach (var member in members)
            {
                if (member.CharacterId == exceptCharacter) continue;
                var session = SessionRegistry.FindByCharacter(member.CharacterId);
                if (session == null) continue;
                await session.SendAsync(list);
                await session.SendAsync(header);
            }
        }

        // ─── The guild shop ─────────────────────────────────────────────────────

        /// <summary>
        /// Opening the shop (jki) and answering with its five oracles (jkh), with the price already
        /// multiplied by the guild's accounts.
        /// </summary>
        public static async Task OpenShopAsync(GameSession owner)
        {
            long who = owner.CharacterId;
            var guild = who == 0 ? null : GuildStore.GuildOf(who);
            if (guild == null) return;
            await owner.SendAsync(GuildShopMessages.List(AccountsIn(guild)));
        }

        /// <summary>
        /// The guild's distinct accounts, which is what the price is multiplied by: four accounts,
        /// prices times four. Two characters of the same account count once.
        /// </summary>
        private static int AccountsIn(GuildStore.Guild guild)
        {
            var cuentas = new HashSet<long>();
            foreach (var member in GuildStore.Members(guild.Id))
            {
                var character = DatabaseManager.GetCharacterById(member.CharacterId);
                if (character != null) cuentas.Add(character.AccountId);
            }
            return cuentas.Count < 1 ? 1 : cuentas.Count;
        }

        /// <summary>
        /// Buying an oracle (jkw): if the guild kamas are enough it is noted and answered with the
        /// acknowledgement, the kamas left and what remains to be activated. The purchase result
        /// is an event on the original profile and a correlated response on modern profiles.
        /// </summary>
        public static async Task BuyOracleAsync(GameSession owner, Game.GuildShopBuyBoostRequest request, int uid)
        {
            int oracle = request.BoostId;
            long who = owner.CharacterId;
            var guild = who == 0 ? null : GuildStore.GuildOf(who);
            if (guild == null || GuildOracles.Of(oracle) == null ||
                !GuildStore.SpendGuildKamas(guild.Id, GuildOracles.PriceFor(oracle, AccountsIn(guild))))
            {
                await GuildShopMessages.PurchaseAsync(owner, oracle, false, uid);
                return;
            }

            var deadline = DateTimeOffset.UtcNow.AddHours(GuildOracles.HoursToActivate);
            GuildStore.BuyOracle(guild.Id, oracle, deadline);
            long left = GuildStore.GuildOf(who).GuildKamas;

            await GuildShopMessages.PurchaseAsync(owner, oracle, true, uid);
            await owner.SendAsync(new Game.GuildKamasUpdatedEvent(left));
            await owner.SendAsync(GuildShopMessages.Pending(oracle, GuildStore.OracleDeadline(guild.Id, oracle)));
        }

        /// <summary>
        /// Activating a bought oracle (jky): the acknowledgement and the alteration, which lasts two
        /// hours. Only if the guild has it bought and the deadline has not passed.
        /// </summary>
        public static async Task ActivateOracleAsync(GameSession owner, Game.GuildShopClaimBoostRequest request)
        {
            int oracle = request.BoostId;
            long who = owner.CharacterId;
            var guild = who == 0 ? null : GuildStore.GuildOf(who);
            var catalogue = GuildOracles.Of(oracle);
            if (guild == null || catalogue == null) return;

            string deadline = GuildStore.OracleDeadline(guild.Id, oracle);
            if (deadline == null) return;
            if (DateTimeOffset.TryParse(deadline, null, System.Globalization.DateTimeStyles.AdjustToUniversal,
                                        out var cuando) && cuando < DateTimeOffset.UtcNow)
            {
                return;   // the one-day deadline passed
            }

            // The alteration lasts what its own data says -- 2833, 120 minutes, ending on the minute --
            // and is kept with the character's, so it is still listed after a relog or a fight.
            await owner.SendAsync(new Game.GuildShopClaimBoostEvent(true));
            await AlterationHandler.GainAsync(owner, catalogue.Alteration);
        }

        // ─── Contributing ───────────────────────────────────────────────────────

        /// <summary>
        /// Contributing (jlb): ten thousand kamas of the character for ten of the guild, five times a
        /// week at most, and with them ten tokens for him and a hundred activity points for the guild
        /// (<see cref="GuildActivity"/>). It is answered with the contribution made, the guild's
        /// kamas and the character's. The tokens are items in his bag (32441), told as the capture
        /// «contribuir» tells them: ivj, lqn 21, then the week (jex). The window asks for several at once (MIN,
        /// less, more, MAX), up to those left this week: all of them are made, or none.
        /// </summary>
        /// <remarks>
        /// Only with a tier chosen, as the client has it: without one its button says to choose a
        /// tier in the missions tab first.
        /// </remarks>
        public static async Task ContributeAsync(GameSession session, Game.GuildContributionRequest request)
        {
            // An empty request is for one. Never partially charge a batch.
            int count = request.ContributionCount == 0 ? 1 : request.ContributionCount;
            if (count is < 1 or > GuildStore.ContributionsPerWeek) return;
            long kamas = count * (long)GuildStore.ContributionKamas;
            long who = session.CharacterId;
            var guild = who == 0 ? null : GuildStore.GuildOf(who);
            if (guild == null) return;
            if (session.State.Kamas < kamas) return;
            var now = DateTimeOffset.UtcNow;
            if (!GuildActivity.Of(guild.Id, now).HasActivity) return;

            int left = GuildStore.Contribute(who, guild.Id, count);
            if (left < 0) return;   // he had not so many left this week

            session.State.Kamas -= kamas;
            DatabaseManager.SaveCharacter(session.State);
            var credited = GuildActivity.Credit(guild, who, count * GuildActivity.ContributionTokens,
                                                count * GuildActivity.ContributionActivityPoints, now);

            // The capture's order: ivf, jgz, ivj, lqn, jex, jia, iun, (khd), jle.
            await session.SendAsync(new Game.KamasUpdateEvent(session.State.Kamas));
            var me = GuildStore.MemberOf(who);
            var myself = DatabaseManager.GetCharacterById(who);
            if (me != null && myself != null)
            {
                await TellEveryoneAsync(guild, GuildRosterMessages.Live.Update(me, myself));
            }
            await GuildMissionWatcher.GiveTokensAsync(session, credited.Tokens, weigh: false);
            await GuildMissionWatcher.TellTheWeekAsync(guild, now);
            await session.SendAsync(new Game.GuildKamasUpdatedEvent(GuildStore.GuildOf(who).GuildKamas));
            if (credited.Tokens > 0) await InventoryMessages.WeighAsync(session);
            await session.SendAsync(new Game.GuildContributionResultEvent(kamas, left));
            await session.SendAsync(new Jondo.Unity.Protocol.Game.GuildContributionLeftEvent(left));

            // A milestone reached moves the guild's experience, and maybe its level: everybody's header.
            if (credited.Experience > 0) await GuildStateService.Live.TellHeaderAsync(GuildStore.GuildOf(who));
        }

        // ─── Applications ───────────────────────────────────────────────────────

        /// <summary>The applications tab (jlx/jml → jmf).</summary>
        public static async Task ApplicationsAsync(GameSession owner, Game.GuildApplicationsRequest request)
        {
            long who = owner.CharacterId;
            var guild = who == 0 ? null : GuildStore.GuildOf(who);
            if (guild == null || request.Count < 0 || request.Offset < 0) return;
            var applications = GuildStore.Applications(guild.Id);
            var page = applications.Skip((int)Math.Min(request.Offset, applications.Count));
            if (request.Count > 0) page = page.Take(request.Count);
            await owner.SendAsync(new Game.GuildApplicationsEvent(page.Select(GuildDirectoryMessages.Application)
                .OfType<Game.SocialApplicationInformation>().ToArray(), applications.Count));
        }

        /// <summary>
        /// Answering an application (jlt): f1 whether it is accepted -- absent when it is refused --,
        /// f2 the applicant. Read off the client: GuildApplicationsUI.ReplyToApplication(applicant,
        /// accept) sends it. Measured on refusing one, "108590d8c69e05", the applicant alone,
        /// answered at once with the jly that takes it off the list. An accepted applicant joins at
        /// rank 4 and is sent his whole guild.
        /// </summary>
        public static async Task AnswerApplicationAsync(GameSession owner, Game.GuildApplicationAnswerRequest request)
        {
            bool accepted = request.Accepted;
            long applicant = request.PlayerId;
            long who = owner.CharacterId;
            var guild = who == 0 ? null : GuildStore.GuildOf(who);
            if (guild == null || !GuildStore.HasRight(who, GuildStore.ManageApplicationsRight)) return;

            var application = GuildStore.ApplicationOf(guild.Id, applicant);
            if (application == null) return;
            // Full, an application is not accepted: it waits for a place.
            if (accepted && GuildStore.IsFull(guild.Id))
            {
                await NoticeAsync(owner, "guild.full");
                return;
            }
            GuildStore.DropApplication(guild.Id, applicant);
            await ApplicationMovedAsync(guild, application, ApplicationState.ApplicationDeleted, who);
            if (!accepted)
            {
                string refused = DatabaseManager.GetCharacterById(applicant)?.Name ?? "";
                GuildStore.Log(guild.Id, GuildLogProtocol.PlayerFlow,
                    GuildLogProtocol.PlayerFlowLine(applicant, refused, GuildLogProtocol.Flow.ApplicationRefused), applicant, refused);
            }

            bool joins = accepted && GuildStore.GuildOf(applicant) == null;   // not if he is already in another
            var applicantSession = SessionRegistry.FindByCharacter(applicant);
            if (applicantSession != null)
                await applicantSession.SendAsync(new Game.GuildApplicationAnswerEvent(GuildStateMessages.Information(guild), joins));

            if (!joins) return;
            GuildStore.Join(applicant, guild.Id);
            await SendGuildToNewMemberAsync(applicant, guild);
            await RefreshEveryoneAsync(guild, applicant);
        }

        /// <summary>
        /// Withdrawing one's own application (jlv, empty): GuildDirectory.DeleteApplication sends it,
        /// and the client waits for the jmi that says whether it went.
        /// </summary>
        public static async Task WithdrawApplicationAsync(GameSession owner)
        {
            long who = owner.CharacterId;
            var applications = who == 0 ? new List<GuildStore.Application>() : GuildStore.ApplicationsBy(who);
            await owner.SendAsync(new Game.GuildApplicationDeletedEvent(applications.Count > 0));

            foreach (var application in applications)
            {
                GuildStore.DropApplication(application.GuildId, who);
                var guild = GuildStore.ById(application.GuildId);
                if (guild != null) await ApplicationMovedAsync(guild, application, ApplicationState.ApplicationDeleted, who);
            }
        }

        /// <summary>
        /// Applying from the guild directory (jlw): f11 the text, f13 the guild. Read off the client
        /// (GuildApplyUi.SendSubmitApplicationMessage, ffr.beej); no capture has one. The other text
        /// fields are the directory's filters written out, and are not needed. One application at a
        /// time: a pending one to another guild is taken back first.
        /// </summary>
        public static async Task ApplyFromClientAsync(GameSession owner, Game.GuildApplicationSubmitRequest request)
        {
            var guild = GuildStore.ById(request.GuildId);
            long who = owner.CharacterId;
            if (guild == null || who == 0) return;
            await ApplyAsync(who, guild, request.ApplyText);
        }

        /// <summary>
        /// Rewriting one's own application (jmo): f2 the guild, f3 the text. The client asks for its
        /// application (jlu) right behind it, and that is what shows the new text.
        /// </summary>
        public static async Task RewriteApplicationAsync(GameSession owner, Game.GuildApplicationUpdateRequest request)
        {
            long who = owner.CharacterId;
            var guild = GuildStore.ById(request.GuildId);
            if (guild == null || who == 0 || GuildStore.ApplicationOf(guild.Id, who) == null) return;

            var application = GuildStore.Apply(who, guild.Id, Trimmed(request.ApplyText));
            await ApplicationMovedAsync(guild, application, ApplicationState.ApplicationUpdated, who);
        }

        /// <summary>One's own pending application (jlu → jme), or an empty jme when there is none.</summary>
        public static Task OwnApplicationAsync(GameSession owner) => owner.SendAsync(OwnApplicationOf(owner.CharacterId));

        private static Game.GuildApplicationPlayerEvent OwnApplicationOf(long characterId)
        {
            var application = characterId == 0 ? null : GuildStore.ApplicationsBy(characterId).LastOrDefault();
            var guild = application == null ? null : GuildStore.ById(application.GuildId);
            if (guild == null || GuildDirectoryMessages.Application(application!) is not { } details) return new(null);
            return new(new(GuildStateMessages.Information(guild), details));
        }

        /// <summary>The longest text the client lets an application have.</summary>
        private const int ApplicationTextMax = 200;

        private static string Trimmed(string text)
            => (text ?? "").Length > ApplicationTextMax ? text.Substring(0, ApplicationTextMax) : text ?? "";

        /// <summary>The jly that moves an application on the list of whoever manages them.</summary>
        private static async Task ApplicationMovedAsync(GuildStore.Guild guild, GuildStore.Application application,
                                                        ApplicationState move, long by)
        {
            if (GuildDirectoryMessages.Application(application) is not { } details) return;
            var frame = new Game.GuildApplicationModifiedEvent(move, details, by);
            foreach (var member in GuildStore.Members(guild.Id))
            {
                if (!GuildStore.HasRight(member.CharacterId, GuildStore.ManageApplicationsRight)) continue;
                var session = SessionRegistry.FindByCharacter(member.CharacterId);
                if (session != null) await session.SendAsync(frame);
            }
        }

        // ─── Invitations ────────────────────────────────────────────────────────

        /// <summary>
        /// Inviting somebody from the client (jjn): f2 the character. A player's menu sends it
        /// (PlayerMenuMaker.OnGuildInvite), and it was taken for accepting an application, which is
        /// the jlt. Measured in «...-rechazarla-invitar a gremio»: the jjn "108590d8c69e05" and a jin
        /// at 1 back at once.
        /// </summary>
        public static async Task InviteFromClientAsync(GameSession owner, Game.GuildInvitationRequest request)
        {
            long target = request.TargetId;
            long who = owner.CharacterId;
            if (who == 0 || target == 0 || target == who) return;

            var session = SessionRegistry.FindByCharacter(target);
            if (session == null) return;
            string refused = await InviteAsync(who, session);
            if (refused == "guild.full")
            {
                await NoticeAsync(owner, refused);
                return;
            }
            if (refused != null) return;

            var invited = DatabaseManager.GetCharacterById(target);
            await owner.SendAsync(new Game.GuildInvitationStateRecruiterEvent(invited?.Name ?? "",
                RecruitId(target), Invitation.SocialGroupInvitationSent));
        }

        // The recruiter status has only an int32 slot, while the actual invitation uses int64.
        private static int RecruitId(long id) => id is > 0 and <= int.MaxValue ? (int)id : 0;

        /// <summary>Inviting somebody by name, from the chat command.</summary>
        public static async Task<string> InviteAsync(long inviterCharacterId, string targetName)
        {
            var session = SessionRegistry.FindByName(targetName);
            if (session == null) return "guild.invite.notfound";
            return await InviteAsync(inviterCharacterId, session);
        }

        /// <summary>
        /// The invitation itself: the invited player gets the jiq with the guild and the inviter's
        /// name, and he answers with the jiz.
        /// </summary>
        private static async Task<string> InviteAsync(long inviterCharacterId, GameSession session)
        {
            var guild = GuildStore.GuildOf(inviterCharacterId);
            if (guild == null) return "guild.invite.noguild";
            if (!GuildStore.HasRight(inviterCharacterId, GuildStore.ManageApplicationsRight)) return "guild.invite.noright";
            if (GuildStore.GuildOf(session.CharacterId) != null) return "guild.invite.hasguild";
            if (GuildStore.IsFull(guild.Id)) return "guild.full";

            var inviter = DatabaseManager.GetCharacterById(inviterCharacterId);
            await session.SendAsync(new Jondo.Unity.Protocol.Game.GuildInvitedEvent(
                GuildStateMessages.Information(guild), inviter?.Name ?? ""));
            lock (_invitations) _invitations[session.CharacterId] = (guild.Id, inviterCharacterId);
            return null;
        }

        /// <summary>Which guild each character has been invited to, and by whom, while he does not answer.</summary>
        private static readonly Dictionary<long, (long Guild, long Inviter)> _invitations = new();

        /// <summary>
        /// The answer to the invitation (jiz): empty refuses it, f1 = 1 accepts it. Measured in the
        /// capture of receiving it, where on accepting the whole guild and the jij arrive; and in the
        /// inviter's, the lqn 1423 and the jin at 3.
        /// </summary>
        public static async Task AnswerInvitationAsync(GameSession session, Game.GuildInvitationAnswerRequest request)
        {
            long who = session.CharacterId;
            (long Guild, long Inviter) invitation;
            lock (_invitations)
            {
                if (who == 0 || !_invitations.Remove(who, out invitation)) return;
            }

            if (!request.Accepted) return;
            if (GuildStore.GuildOf(who) != null) return;
            // Filled up since the invitation.
            if (GuildStore.IsFull(invitation.Guild))
            {
                await NoticeAsync(session, "guild.full.join");
                return;
            }

            GuildStore.Join(who, invitation.Guild);
            var guild = GuildStore.GuildOf(who);
            if (guild == null) return;

            // The capture's order: the guild, the jsn that draws him with it, then the jij.
            await SendGuildToOwnerAsync(session, guild);
            await RedrawAsync(who);
            await session.SendAsync(new Game.GuildInvitationStateRecruitedEvent(Invitation.SocialGroupInvitationOk));
            await RefreshEveryoneAsync(guild, who);

            var inviter = SessionRegistry.FindByCharacter(invitation.Inviter);
            if (inviter != null)
            {
                string name = session.State.CharacterName;
                await inviter.SendAsync(InfoMessages.Message(InfoMessages.GuildMemberJoined, name));
                await inviter.SendAsync(new Game.GuildInvitationStateRecruiterEvent(name, RecruitId(who), Invitation.SocialGroupInvitationOk));
            }
        }

        /// <summary>The sheet's recruitment that lets anybody join at once (<see cref="GuildStore.Profile.F5"/>).</summary>
        public const int AutomaticRecruitment = 1;

        /// <summary>
        /// «Unirse al gremio» (jhn: f4 the guild), offered by a guild whose sheet recruits
        /// automatically: in at once, if he has no guild and reaches the sheet's minimum level --
        /// the two things the client's card checks (GuildCardUI.CanJoinGuild). His applications
        /// elsewhere go; the guild arrives as on accepting an invitation.
        /// </summary>
        public static async Task JoinDirectlyAsync(GameSession session, Game.GuildJoinAutomaticallyRequest request)
        {
            long who = session.CharacterId;
            if (request.GuildId <= 0 || who == 0 || GuildStore.GuildOf(who) != null) return;
            var guild = GuildStore.ById(request.GuildId);
            var profile = guild == null ? null : GuildStore.ProfileOf(guild.Id);
            if (guild == null || profile == null || profile.WhenMs == 0 || profile.F5 != AutomaticRecruitment)
            {
                Console.WriteLine($"[Guild] {session.State.CharacterName} may not join guild {request.GuildId} directly.");
                return;
            }
            if (session.State.CharacterLevel < profile.MinLevel) return;
            if (GuildStore.IsFull(guild.Id))
            {
                await NoticeAsync(session, "guild.full.join");
                return;
            }

            foreach (var application in GuildStore.ApplicationsBy(who))
            {
                GuildStore.DropApplication(application.GuildId, who);
                var other = GuildStore.ById(application.GuildId);
                if (other != null) await ApplicationMovedAsync(other, application, ApplicationState.ApplicationDeleted, who);
            }

            GuildStore.Join(who, guild.Id);
            await SendGuildToOwnerAsync(session, guild);
            await RedrawAsync(who);
            await session.SendAsync(new Game.GuildInvitationStateRecruitedEvent(Invitation.SocialGroupInvitationOk));
            await RefreshEveryoneAsync(guild, who);
            Console.WriteLine($"[Guild] {session.State.CharacterName} joins «{guild.Name}» directly.");
        }

        /// <summary>Sends the whole guild to whoever has just joined, if he is connected.</summary>
        private static async Task SendGuildToNewMemberAsync(long characterId, GuildStore.Guild guild)
        {
            var session = SessionRegistry.FindByCharacter(characterId);
            if (session == null) return;
            int rank = GuildStore.RankOf(characterId);
            var members = GuildStore.Members(guild.Id);

            await GuildRankService.Live.SendAsync(session, guild.Id);
            await session.SendAsync(new Game.GuildJoinedEvent(rank, GuildStateMessages.Information(guild)));
            await session.SendAsync(GuildRosterMessages.Live.Snapshot(members));
            await session.SendAsync(GuildStateService.Live.Header(guild, members.Count));
            await RedrawAsync(characterId);
            await session.SendAsync(new Game.GuildInvitationStateRecruitedEvent(Invitation.SocialGroupInvitationOk));
        }

        /// <summary>Sending an application to a guild by its name, from the chat command.</summary>
        public static async Task<string> ApplyAsync(long characterId, string guildName, string message)
        {
            var guild = GuildStore.ByName(guildName);
            if (guild == null) return "guild.apply.notfound";
            return await ApplyAsync(characterId, guild, message);
        }

        /// <summary>
        /// Sending an application, from the client's directory or from the command: the guild's
        /// members get the notice (jma, measured), whoever manages the applications sees it come
        /// into the list (jly), and the applicant his pending application (jme).
        /// </summary>
        private static async Task<string> ApplyAsync(long characterId, GuildStore.Guild guild, string message)
        {
            if (GuildStore.GuildOf(characterId) != null) return "guild.apply.hasguild";

            foreach (var earlier in GuildStore.ApplicationsBy(characterId))
            {
                if (earlier.GuildId == guild.Id) continue;
                GuildStore.DropApplication(earlier.GuildId, characterId);
                var other = GuildStore.ById(earlier.GuildId);
                if (other != null) await ApplicationMovedAsync(other, earlier, ApplicationState.ApplicationDeleted, characterId);
            }

            var character = DatabaseManager.GetCharacterById(characterId);
            var application = GuildStore.Apply(characterId, guild.Id, Trimmed(message));

            await TellEveryoneAsync(guild, new Game.GuildApplicationReceivedEvent(characterId, character?.Name ?? ""));
            await ApplicationMovedAsync(guild, application, ApplicationState.ApplicationAdded, characterId);

            var applicant = SessionRegistry.FindByCharacter(characterId);
            if (applicant != null) await OwnApplicationAsync(applicant);
            return null;
        }

    }
}
