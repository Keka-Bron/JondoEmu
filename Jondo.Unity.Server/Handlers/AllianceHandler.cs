using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Jondo.Unity.Core;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using static Jondo.Unity.Protocol.Game.SocialGroupOperationResult;
using static Jondo.Unity.Protocol.Game.SocialGroupInvitationState;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// The alliance: founding it in the Temple of Alliances, finding one in the directory, joining
    /// it, leaving it, expelling, and the window's sheet.
    /// </summary>
    /// <remarks>
    /// What is measured comes from the two captures of Alianzas/: the temple's door refusing a
    /// character without the alliance gem, and a character joining «E X A M P L E» from the
    /// directory and leaving it. What no capture shows -- founding, expelling someone else -- is
    /// built from the client's own frames and texts: the editor it opens (mcw), the request it sends
    /// (mdk) and the results its editor knows how to say (mch).
    /// </remarks>
    public static class AllianceHandler
    {
        /// <summary>The alliance gem, «Alianzalogema», the stone founding spends.</summary>
        public const int AllianceGemTemplate = 14290;

        /// <summary>The Temple of Alliances, at [13,35].</summary>
        public const long TempleMap = 115083777;

        /// <summary>
        /// The temple's blue door, the one the capture presses without a gem: iwo {18601, 481519} →
        /// iwn with skill 184, then lqn {1, 393}, «Solo los personajes de nivel 50 o más que posean
        /// una alianzalogema están autorizados a entrar». With the gem it lets him in.
        /// </summary>
        public const int TempleDoor = 481519;
        public const int TempleDoorSkill = 184;

        /// <summary>
        /// The room the door lets into, 115081731 at [13,34]: a lectern with an open book in the
        /// middle (element 530184, cell 355) and two exits back to the temple at its foot (504482
        /// and 504483, cells 500 and 514). One comes in in front of the exits.
        /// </summary>
        public const long InnerRoom = 115081731;
        public const int InnerRoomArrival = 486;

        /// <summary>
        /// The room's book, which opens the founding editor: the alliance's altar, as the guild has
        /// its own. No capture presses it; its skill is the guild altar's, «Utilizar».
        /// </summary>
        public const int FoundingBook = 530184;
        public const int FoundingBookSkill = 184;

        /// <summary>«Solo los personajes de nivel 50 o más que posean una alianzalogema están autorizados a entrar.»</summary>
        public const int DoorRefused = 393;

        /// <summary>«Ya no formas parte de la alianza &lt;b&gt;{0}&lt;/b&gt;.» What the capture says on leaving.</summary>
        public const int NoLongerMember = 410;

        /// <summary>«Has expulsado a &lt;b&gt;{0}&lt;/b&gt; de tu alianza.»</summary>
        public const int YouExpelled = 1506;

        /// <summary>«&lt;b&gt;{0}&lt;/b&gt; ya no forma parte de la alianza.» The others, about an expelled member.</summary>
        public const int WasExpelled = 1530;

        /// <summary>«{0} ha abandonado la alianza.» The others, about one who left.</summary>
        public const int HasLeft = 1531;

        /// <summary>«Solo los personajes de nivel 50 o superior podrán unirse a una alianza.»</summary>
        public const int JoinTooLow = 698;

        /// <summary>«Tu alianza ya ha alcanzado el número máximo de miembros y no permite nuevas incorporaciones.»</summary>
        public const int AllianceFull = 670;

        /// <summary>«No dispones de los derechos de alianza requeridos.»</summary>
        public const int MissingRight = 383;

        /// <summary>The directory's page when the request names none, the capture's.</summary>
        private const int DefaultPageSize = 40;

        // ─── Founding ───────────────────────────────────────────────────────────

        /// <summary>
        /// The temple's door or the room's book: the element is in use, and then the door says who
        /// may enter -- as it did in the capture to a character with no gem -- or lets him into the
        /// room, and the book opens the editor (mcw).
        /// </summary>
        public static async Task UseTempleAsync(GameSession session, int elementId, int skillId)
        {
            await session.SendAsync(InteractiveUseMessages.Started(session, elementId, skillId));

            if (!MayFound(session))
            {
                await session.SendAsync(new Jondo.Unity.Protocol.Game.TextInformationEvent(Jondo.Unity.Protocol.Game.TextInformationType.TextInformationError, DoorRefused, []));
                return;
            }

            if (elementId == TempleDoor)
            {
                var door = Interactives.ElementsOf(TempleMap).FirstOrDefault(e => e.Id == TempleDoor);
                await InteractiveUseMessages.ReleaseAsync(session, elementId, skillId, door.Cell, Interactives.TypeOfGfx(door.Gfx));
                await TeleportHandler.ToMapAsync(session, InnerRoom, InnerRoomArrival);
                Console.WriteLine($"[Alliance] {session.State.CharacterName} enters the Temple of Alliances' room.");
                return;
            }

            await session.SendAsync(new Jondo.Unity.Protocol.Game.AllianceCreationStartedEvent());
            Console.WriteLine($"[Alliance] {session.State.CharacterName} opens the founding editor.");
        }

        /// <summary>What the door asks: level 50 and an alliance gem in the bag.</summary>
        private static bool MayFound(GameSession session)
            => session.State.CharacterLevel >= AllianceStore.MinimumLevel &&
               Equipment.HowMany(session, AllianceGemTemplate) > 0;

        public static async Task CreateAsync(GameSession owner, Game.AllianceCreationValidRequest request)
        {
            var result = await FoundAsync(owner, request);
            if (result != SocialGroupOperationOk) await owner.SendAsync(new Game.AllianceCreationResultEvent(result));
        }

        /// <summary>
        /// The founding: everything is checked, the gem is spent, the alliance is stored and the
        /// founder is sent his part. Returns the creation result (lbv), 0 when it was founded.
        /// </summary>
        /// <remarks>
        /// The gem goes LAST, once nothing can fail: a name already taken must not cost the stone.
        /// What follows success is what joining sends in the capture -- the ranks, the alliance,
        /// the sheet, the banner emote and the redrawn character --, behind the empty mch the
        /// editor waits for to say «enhorabuena».
        /// </remarks>
        internal static async Task<Game.SocialGroupOperationResult> FoundAsync(GameSession session, Game.AllianceCreationValidRequest request)
        {
            long founder = session.CharacterId;
            if (founder == 0) return SocialGroupErrorRequirementUnmet;
            if (AllianceStore.AllianceOf(founder) != null) return SocialGroupErrorAlreadyInGroup;
            string name = request.AllianceName.Trim(), tag = request.AllianceTag.Trim();
            if (!IsValidName(name)) return SocialGroupErrorNameInvalid;
            if (!IsValidTag(tag)) return SocialGroupErrorTagInvalid;
            if (AllianceStore.ByName(name) != null) return SocialGroupErrorNameAlreadyExists;
            if (AllianceStore.ByTag(tag) != null) return SocialGroupErrorTagAlreadyExists;
            if (request.AllianceEmblem is not { } emblem) return SocialGroupErrorEmblemInvalid;
            if (!MayFound(session) || !await Equipment.TakeAsync(session, AllianceGemTemplate, 1)) return SocialGroupErrorRequirementUnmet;

            // Inverse of MapActorMessages.Alliance: the historical SymbolColor column holds the background shape.
            var alliance = AllianceStore.Create(founder, name, tag, emblem.SymbolShapeId, emblem.BackgroundShapeId,
                emblem.BackgroundColor, 0, emblem.SymbolColor);
            await session.SendAsync(new Game.AllianceCreationResultEvent(SocialGroupOperationOk));
            await SendJoinedAsync(session, alliance);

            Console.WriteLine($"[Alliance] {session.State.CharacterName} founds «{name}» [{tag}] " +
                              "and spends their alliance gem.");
            return SocialGroupOperationOk;
        }

        /// <summary>
        /// An alliance name: 3 to 30 letters of one alphabet, spaces, dashes or apostrophes (the client's naming
        /// rule 2), and what the editor itself refuses -- a dash first or last, two dashes together,
        /// the same character three times running.
        /// </summary>
        internal static bool IsValidName(string name)
        {
            if (name.Length < 3 || name.Length > 30) return false;
            if (!Regex.IsMatch(name, "^" + NameLetters.InEither("[a-zA-Z' -]+") + @"\z")) return false;
            if (name.StartsWith('-') || name.EndsWith('-') || name.Contains("--")) return false;
            return !Regex.IsMatch(name, @"(.)\1\1");
        }

        /// <summary>An alliance tag: 3 to 5 letters, the client's naming rule 8.</summary>
        internal static bool IsValidTag(string tag)
            => tag.Length >= 3 && tag.Length <= 5 && Regex.IsMatch(tag, "^" + NameLetters.InEither("[a-zA-Z]+") + @"\z");

        // ─── Name and emblem, with a potion ─────────────────────────────────────

        /// <summary>«Pócima de cambio de nombre de alianza» and «…de emblema de alianza», sold by Gremia.</summary>
        public const int RenamePotionTemplate = 14291;
        public const int ReEmblemPotionTemplate = 14292;

        /// <summary>The potions' effects: «Cambiar el nombre de la alianza» (and its moderation twin), «Cambiar el emblema».</summary>
        public const int RenameEffect = 1146;
        public const int RenameByModerationEffect = 2993;
        public const int ReEmblemEffect = 1145;

        /// <summary>«Para hacer está acción, debes pertenecer a una alianza.»</summary>
        public const int NeedsAlliance = 405;

        /// <summary>«Se ha cambiado el nombre de la alianza.» / «Se ha cambiado el emblema de la alianza.»</summary>
        public const int NameChanged = 408;
        public const int EmblemChanged = 409;

        /// <summary>The potion the leader is changing his alliance with, until the editor answers.</summary>
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<long, (long Uid, bool Name, bool Emblem)> _potions = new();

        /// <summary>
        /// Using a potion of the alliance's (14291 «Pócima de cambio de nombre de alianza», 14292 «…de
        /// emblema», 28330 the moderation's): the leader gets the editor in its mode (mce). The potion
        /// goes only once the change is made. False if the item is not one of them.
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
            if (AllianceStore.AllianceOf(who) == null)
            {
                await owner.SendAsync(InfoMessages.Error(NeedsAlliance));
                return true;
            }
            if (AllianceStore.RankOf(who) != AllianceStore.RankLeader)
            {
                await owner.SendAsync(InfoMessages.Error(MissingRight));
                return true;
            }

            _potions[who] = (item.Uid, name, emblem);
            await owner.SendAsync(new Game.AllianceModificationStartedEvent(emblem, name));
            return true;
        }

        /// <summary>
        /// The modification, checked as founding is and against the potion in use: a name or tag
        /// needs the name potion, an emblem the emblem one. Done, the potion goes, the editor hears
        /// success (mcn), and every member connected gets the alliance anew -- belonging, his
        /// character redrawn -- with «Se ha cambiado el nombre / el emblema de la alianza».
        /// </summary>
        internal static async Task ModifyAsync(GameSession owner, string name, string tag, Game.SocialEmblem emblem, bool changeEmblem)
        {
            long who = owner.CharacterId;
            var alliance = AllianceStore.AllianceOf(who);
            if (alliance == null || !_potions.TryGetValue(who, out var potion)) return;

            var result = SocialGroupOperationOk;
            if (AllianceStore.RankOf(who) != AllianceStore.RankLeader || (name != null && !potion.Name) || (changeEmblem && !potion.Emblem))
                result = SocialGroupErrorRequirementUnmet;
            else if (changeEmblem && emblem == null)
                result = SocialGroupErrorEmblemInvalid;
            else if (name != null)
            {
                name = name.Trim();
                tag = (tag ?? "").Trim();
                var byName = AllianceStore.ByName(name);
                var byTag = AllianceStore.ByTag(tag);
                if (!IsValidName(name)) result = SocialGroupErrorNameInvalid;
                else if (!IsValidTag(tag)) result = SocialGroupErrorTagInvalid;
                else if (byName != null && byName.Id != alliance.Id) result = SocialGroupErrorNameAlreadyExists;
                else if (byTag != null && byTag.Id != alliance.Id) result = SocialGroupErrorTagAlreadyExists;
            }
            if (result == SocialGroupOperationOk && !await ItemUseHandler.SpendOneAsync(owner, potion.Uid))
                result = SocialGroupErrorRequirementUnmet;

            await owner.SendAsync(new Game.AllianceModificationResultEvent(result));
            if (result != SocialGroupOperationOk) return;

            _potions.TryRemove(who, out _);
            if (name != null) alliance = AllianceStore.Rename(alliance.Id, name, tag);
            if (changeEmblem)
                alliance = AllianceStore.SetEmblem(alliance.Id, emblem.SymbolShapeId, emblem.BackgroundShapeId,
                    emblem.BackgroundColor, alliance.EmblemBackgroundShape, emblem.SymbolColor);

            var said = InfoMessages.Message(name != null ? NameChanged : EmblemChanged);
            foreach (var member in AllianceStore.Members(alliance.Id))
            {
                var session = SessionRegistry.FindByCharacter(member.CharacterId);
                if (session == null) continue;
                await session.SendAsync(new Game.AllianceMembershipEvent(member.Rank, MapActorMessages.Alliance(alliance)));
                await session.SendAsync(said);
                await RedrawAsync(member.CharacterId);
            }
            Console.WriteLine($"[Alliance] «{alliance.Name}» [{alliance.Tag}] changed by {owner.State.CharacterName}.");
        }

        // ─── Joining ────────────────────────────────────────────────────────────

        /// <summary>
        /// What whoever joins an alliance receives, in the capture's order: the ranks, belonging,
        /// the sheet, joining (with its chat line), the banner emote, the redrawn character, and the
        /// message and the bulletin.
        /// </summary>
        public static async Task SendJoinedAsync(GameSession session, AllianceStore.Alliance alliance)
        {
            using var context = SessionContext.Push(session);
            long characterId = session.CharacterId;
            int rank = AllianceStore.RankOf(characterId);
            await AllianceRankService.Live.SendAsync(session, alliance.Id);
            var identity = MapActorMessages.Alliance(alliance);
            await session.SendAsync(new Game.AllianceMembershipEvent(rank, identity));
            await session.SendAsync(Information(alliance));
            await session.SendAsync(new Game.AllianceJoinedEvent(rank, identity));
            await session.SendAsync(new Game.EmoteAddedEvent(AllianceProtocol.BannerEmote));
            await RedrawAsync(characterId);
            await SendNoticesAsync(session, alliance);
        }

        /// <summary>The alliance message and the bulletin, as they stand.</summary>
        private static Task SendNoticesAsync(GameSession session, AllianceStore.Alliance alliance)
            => AllianceNoticeService.Live.SendAsync(session, alliance);

        /// <summary>
        /// Somebody has joined: he gets his part, whoever was there his line (mbv), and a pending
        /// application of his is done with.
        /// </summary>
        private static async Task WelcomeAsync(GameSession session, AllianceStore.Alliance alliance)
        {
            using var context = SessionContext.Push(session);
            long characterId = session.CharacterId;
            AllianceStore.DropApplication(characterId);
            await SendJoinedAsync(session, alliance);
            var row = RowOf(AllianceStore.MemberOf(characterId));
            if (row != null)
                await SendMemberUpdateAsync(alliance, row.Value, characterId);
        }

        /// <summary>
        /// Joining from the directory (mac): f1 the alliance's uuid. «E X A M P L E» took the
        /// character at once, as an alliance with an open recruitment does.
        /// </summary>
        internal static async Task JoinAsync(GameSession owner, Game.AllianceRecruitmentAutomaticJoinRequest request)
        {
            long who = owner.CharacterId;
            var alliance = AllianceStore.ByUuid(request.AllianceUid);
            if (who == 0 || alliance == null || AllianceStore.AllianceOf(who) != null) return;

            var profile = AllianceStore.ProfileOf(alliance.Id);
            if (owner.State.CharacterLevel < Math.Max(AllianceStore.MinimumLevel, profile.MinLevel))
            {
                await owner.SendAsync(InfoMessages.Error(JoinTooLow));
                return;
            }
            if (profile.Recruitment != AllianceStore.RecruitmentOpen) return;
            if (AllianceStore.IsFull(alliance.Id))
            {
                await owner.SendAsync(InfoMessages.Error(AllianceFull));
                return;
            }

            AllianceStore.Join(who, alliance.Id);
            await WelcomeAsync(owner, alliance);
            Console.WriteLine($"[Alliance] {owner.State.CharacterName} joins «{alliance.Name}».");
        }

        // ─── Leaving and expelling ──────────────────────────────────────────────

        /// <summary>
        /// Expelling (mcc): f1 the member. With one's own id it is leaving, which is how the capture
        /// leaves «E X A M P L E». Anybody else takes the right to expel.
        /// </summary>
        internal static async Task ExpelAsync(GameSession owner, Game.AllianceKickRequest request)
        {
            long target = request.KickedId, who = owner.CharacterId;
            if (who == 0 || target == 0) return;
            if (target == who)
            {
                await LeaveAsync(owner);
                return;
            }

            var alliance = AllianceStore.AllianceOf(who);
            var victim = AllianceStore.MemberOf(target);
            if (alliance == null || victim == null || victim.AllianceId != alliance.Id) return;
            if (!AllianceStore.HasRight(who, AllianceData.Expel) || victim.Rank == AllianceStore.RankLeader)
            {
                await owner.SendAsync(InfoMessages.Error(MissingRight));
                return;
            }

            string name = DatabaseManager.GetCharacterById(target)?.Name ?? "";
            AllianceStore.Leave(target);

            var expelled = SessionRegistry.FindByCharacter(target);
            if (expelled != null)
            {
                using (SessionContext.Push(expelled))
                {
                    await GoneAsync(expelled, alliance);
                }
            }

            await owner.SendAsync(InfoMessages.Message(YouExpelled, name));
            await TellMembersAsync(alliance, new Game.AllianceMemberLeavingEvent(target));
            await TellMembersAsync(alliance, InfoMessages.Message(WasExpelled, name), who);
            Console.WriteLine($"[Alliance] {name} expelled from «{alliance.Name}».");
        }

        /// <summary>
        /// Leaving one's alliance. A leader hands it on -- the new leader learns his rank, and the
        /// others his line --; the last one out takes it with him.
        /// </summary>
        private static async Task LeaveAsync(GameSession owner)
        {
            long who = owner.CharacterId;
            var departure = AllianceStore.Leave(who);
            if (departure == null) return;

            await GoneAsync(owner, departure.Alliance);
            await DepartedAsync(departure, who, owner.State.CharacterName ?? "");
        }

        /// <summary>
        /// What follows somebody's going, for the others: the alliance's tax collectors and prisms
        /// when it is dissolved; else his line gone, «{0} ha abandonado la alianza», and a new
        /// leader's rank.
        /// </summary>
        private static async Task DepartedAsync(AllianceStore.Departure departure, long who, string name)
        {
            var alliance = departure.Alliance;
            if (departure.Dissolved)
            {
                await TaxCollectorHandler.AllianceDissolvedAsync(alliance.Id);
                await PrismHandler.AllianceDissolvedAsync(alliance.Id);
            }
            else
            {
                await TellMembersAsync(alliance, new Game.AllianceMemberLeavingEvent(who));
                if (name.Length > 0)
                    await TellMembersAsync(alliance, InfoMessages.Message(HasLeft, name));
                if (departure.NewLeader != 0) await RankChangedAsync(alliance, departure.NewLeader);
            }
            Console.WriteLine($"[Alliance] {(name.Length > 0 ? name : who.ToString())} leaves «{alliance.Name}»" +
                              (departure.Dissolved ? ", which is dissolved." : departure.NewLeader != 0 ? $"; {departure.NewLeader} leads it now." : "."));
        }

        /// <summary>
        /// A character deleted, out of his alliance as if he had left it: the leader's rank to the
        /// next in line, the alliance gone with its last member. The deletion keeps the alliances'
        /// rows (DatabaseManager.DeleteCharacter), so he stayed a member nobody could see -- counted
        /// in the directory, and an alliance whose leader he was had none any more.
        /// </summary>
        public static async Task CharacterGoneAsync(long characterId, string name)
        {
            var departure = AllianceStore.Leave(characterId);
            if (departure != null) await DepartedAsync(departure, characterId, name ?? "");
        }

        /// <summary>
        /// At startup, the members whose character is gone -- deleted before a deletion took them
        /// out --, out as <see cref="CharacterGoneAsync"/> takes them. Returns how many.
        /// </summary>
        public static int SweepGoneMembers()
        {
            var gone = DatabaseManager.GoneCharactersIn("AllianceMembers");
            foreach (long characterId in gone)
                CharacterGoneAsync(characterId, "").GetAwaiter().GetResult();
            if (gone.Count > 0) Console.WriteLine($"[Alliance] {gone.Count} member(s) without a character taken out of their alliance.");
            return gone.Count;
        }

        /// <summary>
        /// What whoever is left without an alliance receives, in the capture's order: the banner
        /// emote taken (khj 98), «Ya no formas parte de la alianza» with its name, the empty mbt that
        /// empties the window, and the character redrawn without the tag.
        /// </summary>
        private static async Task GoneAsync(GameSession owner, AllianceStore.Alliance alliance)
        {
            await owner.SendAsync(new Game.EmoteRemovedEvent(AllianceProtocol.BannerEmote));
            await owner.SendAsync(InfoMessages.Message(NoLongerMember, alliance.Name));
            await owner.SendAsync(new Game.AllianceLeftEvent());
            await RedrawAsync(owner.CharacterId);
        }

        // ─── The window and the directory ───────────────────────────────────────

        /// <summary>The alliance window's sheet is asked for (mcf): the mcx with the card and the members.</summary>
        internal static async Task SheetAsync(GameSession owner)
        {
            var alliance = AllianceStore.AllianceOf(owner.CharacterId);
            if (alliance == null) return;
            await owner.SendAsync(Information(alliance));
        }

        // ─── Ranks and rights ───────────────────────────────────────────────────

        /// <summary>The ranks are asked for (mbg), when the rights window loads: the mbm.</summary>
        internal static async Task RanksAsync(GameSession owner)
        {
            var alliance = AllianceStore.AllianceOf(owner.CharacterId);
            if (alliance == null) return;
            await AllianceRankService.Live.SendAsync(owner, alliance.Id);
        }

        /// <summary>
        /// Whether a member may touch a rank: the leader any, whoever holds «Gestionar los rangos y
        /// derechos inferiores al mío» those below his own.
        /// </summary>
        internal static bool MayManageRank(long who, AllianceStore.Rank rank)
        {
            var member = AllianceStore.MemberOf(who);
            if (member == null || rank == null || rank.AllianceId != member.AllianceId) return false;
            if (member.Rank == AllianceStore.RankLeader) return true;
            if (!AllianceStore.HasRight(who, AllianceData.ManageRanks)) return false;
            var own = AllianceStore.Ranks(member.AllianceId).FirstOrDefault(r => r.Id == member.Rank);
            return own != null && rank.Order > own.Order;
        }

        /// <summary>
        /// Creating a rank (mbj): f1 its icon, f3 its name, f4 the rank it is created after -- the
        /// window's m_currentRankIconId, name and m_parentRank, read in Ghidra.
        /// </summary>
        internal static async Task CreateRankAsync(GameSession owner, Game.AllianceRankCreationRequest request)
        {
            long who = owner.CharacterId;
            var alliance = AllianceStore.AllianceOf(who);
            if (alliance == null) return;
            int after = request.ParentRankId;
            string name = request.Name.Trim();
            var ranks = AllianceStore.Ranks(alliance.Id);
            var parent = ranks.FirstOrDefault(r => r.Id == after);
            var own = ranks.FirstOrDefault(r => r.Id == AllianceStore.RankOf(who));
            bool may = own != null && (own.Id == AllianceStore.RankLeader ||
                                       (AllianceStore.HasRight(who, AllianceData.ManageRanks) &&
                                        parent != null && parent.Order >= own.Order));
            if (!IsValidRankName(name) || parent == null || parent.Id == AllianceStore.RankNewcomer || !may)
            {
                await owner.SendAsync(InfoMessages.Error(MissingRight));
                return;
            }

            var created = AllianceStore.CreateRank(alliance.Id, name, request.GfxId, after);
            await RanksChangedAsync(alliance);
            Console.WriteLine($"[Alliance] Rank {created.Id} «{created.Name}» created in «{alliance.Name}».");
        }

        /// <summary>A rank name: what the editor lets through, not empty and not too long.</summary>
        internal static bool IsValidRankName(string name)
            => name.Length > 0 && name.Length <= AllianceStore.MaxRankNameLength &&
               !name.Contains(AllianceStore.RankKeyPrefix, StringComparison.OrdinalIgnoreCase);

        /// <summary>A rank renamed or given another icon (mbd): f1 the rank as the editor leaves it.</summary>
        internal static async Task EditRankAsync(GameSession owner, Game.AllianceRankUpdateRequest request)
        {
            var alliance = AllianceStore.AllianceOf(owner.CharacterId);
            if (alliance == null || request.Rank is not { } sent) return;
            var rank = AllianceStore.Ranks(alliance.Id).FirstOrDefault(r => r.Id == sent.Id);
            string name = (sent.Name ?? "").Trim();
            if (rank == null || !rank.Flag || !IsValidRankName(name) ||
                !MayManageRank(owner.CharacterId, rank))
            {
                await owner.SendAsync(InfoMessages.Error(MissingRight));
                return;
            }

            rank.Name = name;
            rank.Icon = sent.OrderAndGfx?.GfxId ?? rank.Icon;
            AllianceStore.SaveRank(rank);
            await RanksChangedAsync(alliance);
            Console.WriteLine($"[Alliance] Rank {rank.Id} of «{alliance.Name}» is now «{rank.Name}».");
        }

        /// <summary>
        /// Removing a rank (mbk): f1 the rank its members go to, f2 the rank removed. Neither the
        /// leader's nor the newcomers' can go.
        /// </summary>
        internal static async Task RemoveRankAsync(GameSession owner, Game.AllianceRankDeletionRequest request)
        {
            long who = owner.CharacterId;
            var alliance = AllianceStore.AllianceOf(who);
            if (alliance == null) return;
            var (removed, replacement) = request;
            var ranks = AllianceStore.Ranks(alliance.Id);
            var gone = ranks.FirstOrDefault(r => r.Id == removed);
            var into = ranks.FirstOrDefault(r => r.Id == replacement);
            if (gone == null || into == null || !MayManageRank(who, gone) ||
                (into.Id != AllianceStore.RankNewcomer && !MayManageRank(who, into)) ||
                !AllianceStore.RemoveRank(alliance.Id, removed, replacement))
            {
                await owner.SendAsync(InfoMessages.Error(MissingRight));
                return;
            }

            await RanksChangedAsync(alliance);
            foreach (var member in AllianceStore.Members(alliance.Id).Where(m => m.Rank == replacement))
                await RankChangedAsync(alliance, member.CharacterId);
            Console.WriteLine($"[Alliance] Rank {removed} of «{alliance.Name}» removed; its members are now {replacement}.");
        }

        /// <summary>
        /// Every rank as the window orders them (mbn): a rank dragged into another place. The order
        /// is taken for the ranks the member may manage, and the names and icons of the modifiable
        /// ones; the leader's stays first and the newcomers' last.
        /// </summary>
        internal static async Task ReorderRanksAsync(GameSession owner, Game.AllianceRankUpdateAllRequest request)
        {
            long who = owner.CharacterId;
            var alliance = AllianceStore.AllianceOf(who);
            if (alliance == null || request.Ranks.Count == 0) return;
            var ranks = AllianceStore.Ranks(alliance.Id);
            int ownRankId = AllianceStore.RankOf(who);
            var own = ranks.FirstOrDefault(r => r.Id == ownRankId);
            if (own == null || (own.Id != AllianceStore.RankLeader && !AllianceStore.HasRight(who, AllianceData.ManageRanks)))
            {
                await owner.SendAsync(InfoMessages.Error(MissingRight));
                return;
            }
            var sentOrder = new Dictionary<int, int>();
            foreach (var sent in request.Ranks)
            {
                var rank = ranks.FirstOrDefault(r => r.Id == sent.Id);
                if (rank == null || rank.Order <= own.Order || sent.OrderAndGfx is not { } display) continue;
                sentOrder[rank.Id] = Math.Max(own.Order + 1, display.Order);
                if (rank.Flag && IsValidRankName((sent.Name ?? "").Trim()))
                {
                    rank.Name = sent.Name.Trim();
                    rank.Icon = display.GfxId;
                }
            }

            if (sentOrder.Count == 0) return;
            // The new order, as a ranking: what was sent for the ranks it may move, what they had
            // for the others; the leader first and the newcomers last whatever came.
            int position = 0;
            foreach (var rank in ranks
                         .OrderBy(r => r.Id == AllianceStore.RankLeader ? int.MinValue
                                     : r.Id == AllianceStore.RankNewcomer ? int.MaxValue
                                     : sentOrder.TryGetValue(r.Id, out int o) ? o : r.Order)
                         .ThenBy(r => r.Order))
            {
                rank.Order = position++;
                AllianceStore.SaveRank(rank);
            }

            await RanksChangedAsync(alliance);
        }

        /// <summary>A rank's rights (mbl): f2 the rights, f3 the rank. The leader's keep every one.</summary>
        internal static async Task SetRightsAsync(GameSession owner, Game.AllianceRightsUpdateRequest request)
        {
            var alliance = AllianceStore.AllianceOf(owner.CharacterId);
            if (alliance == null) return;
            var rank = AllianceStore.Ranks(alliance.Id).FirstOrDefault(r => r.Id == request.RankId);
            if (rank == null || rank.Id == AllianceStore.RankLeader ||
                !MayManageRank(owner.CharacterId, rank))
            {
                await owner.SendAsync(InfoMessages.Error(MissingRight));
                return;
            }

            var known = AllianceData.Rights.Select(r => r.Id).ToHashSet();
            rank.Rights = request.Rights.Distinct().Where(r => known.Count == 0 || known.Contains(r)).ToList();
            AllianceStore.SaveRank(rank);
            await RanksChangedAsync(alliance);
            Console.WriteLine($"[Alliance] Rank {rank.Id} of «{alliance.Name}»: rights {string.Join(",", rank.Rights)}.");
        }

        /// <summary>
        /// Giving a member a rank (mbo): f1 the rank, f2 the member. It takes «Atribuir rangos
        /// inferiores al mío», and both the member's rank and the new one below one's own. The
        /// leader giving his own rank hands the alliance over, and takes the rank under it.
        /// </summary>
        internal static async Task SetMemberRankAsync(GameSession owner, Game.AllianceRankChangeRequest request)
        {
            long who = owner.CharacterId;
            var alliance = AllianceStore.AllianceOf(who);
            if (alliance == null) return;
            var (target, rankId) = request;
            var member = AllianceStore.MemberOf(target);
            var ranks = AllianceStore.Ranks(alliance.Id);
            var newRank = ranks.FirstOrDefault(r => r.Id == rankId);
            var oldRank = member == null ? null : ranks.FirstOrDefault(r => r.Id == member.Rank);
            if (member == null || member.AllianceId != alliance.Id || newRank == null || target == who) return;

            bool leader = AllianceStore.RankOf(who) == AllianceStore.RankLeader;
            if (newRank.Id == AllianceStore.RankLeader)
            {
                if (!leader) { await owner.SendAsync(InfoMessages.Error(MissingRight)); return; }
                var second = ranks.Where(r => r.Id != AllianceStore.RankLeader).OrderBy(r => r.Order).First();
                AllianceStore.SetRank(target, AllianceStore.RankLeader);
                AllianceStore.SetRank(who, second.Id);
                await RankChangedAsync(alliance, target);
                await RankChangedAsync(alliance, who);
                Console.WriteLine($"[Alliance] «{alliance.Name}» handed over to {target}.");
                return;
            }

            if (!leader && (!AllianceStore.HasRight(who, AllianceData.AssignRanks) ||
                            !MayManageRankOrder(who, newRank) || !MayManageRankOrder(who, oldRank)))
            {
                await owner.SendAsync(InfoMessages.Error(MissingRight));
                return;
            }

            AllianceStore.SetRank(target, newRank.Id);
            await RankChangedAsync(alliance, target);
        }

        /// <summary>Whether a rank is below the member's own (giving ranks needs no rank right of its own).</summary>
        private static bool MayManageRankOrder(long who, AllianceStore.Rank rank)
        {
            var member = AllianceStore.MemberOf(who);
            if (member == null || rank == null) return false;
            var own = AllianceStore.Ranks(member.AllianceId).FirstOrDefault(r => r.Id == member.Rank);
            return own != null && rank.Order > own.Order;
        }

        /// <summary>The ranks have changed: the mbm, to everybody connected.</summary>
        private static Task RanksChangedAsync(AllianceStore.Alliance alliance)
            => AllianceRankService.Live.BroadcastAsync(alliance.Id);

        /// <summary>
        /// A member's rank has changed: his line to everybody (mbv), and to him his belonging again
        /// (mbz), which is where the client reads his own rank and its rights.
        /// </summary>
        private static async Task RankChangedAsync(AllianceStore.Alliance alliance, long characterId)
        {
            var row = RowOf(AllianceStore.MemberOf(characterId));
            if (row != null)
                await SendMemberUpdateAsync(alliance, row.Value);
            var session = SessionRegistry.FindByCharacter(characterId);
            if (session != null)
                await session.SendAsync(new Game.AllianceMembershipEvent(AllianceStore.RankOf(characterId), MapActorMessages.Alliance(alliance)));
        }

        // ─── The alliance message and the bulletin ──────────────────────────────

        /// <summary>
        /// A notice written: it takes «Modificar el mensaje de alianza», and without it the window is
        /// told why (mdf / mco, «no rights»).
        /// </summary>
        internal static async Task SetNoticeAsync(GameSession owner, int kind, string text)
        {
            long who = owner.CharacterId;
            var alliance = AllianceStore.AllianceOf(who);
            if (alliance == null) return;
            if (!AllianceStore.HasRight(who, AllianceData.EditMessage))
            {
                const Game.SocialNoticeError reason = Game.SocialNoticeError.SocialNoticeInvalidRights;
                Game.GameEvent refusal = kind == AllianceStore.NoticeMessage
                    ? new Game.AllianceMotdSetErrorEvent(reason) : new Game.AllianceBulletinSetErrorEvent(reason);
                await owner.SendAsync(refusal);
                return;
            }

            var notice = new AllianceStore.Notice(text, DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                                                  owner.State.CharacterName ?? "", who);
            AllianceStore.SetNotice(alliance.Id, kind, notice);
            await AllianceNoticeService.Live.BroadcastAsync(alliance.Id, kind, notice);
        }

        // ─── Applications ───────────────────────────────────────────────────────

        /// <summary>«Tu candidatura ha sido enviada correctamente.»</summary>
        public const int ApplicationSent = 1572;

        /// <summary>«Has cancelado el envío de tu candidatura.»</summary>
        public const int ApplicationCancelled = 1573;

        /// <summary>The page of applications the window asks for when it does not say.</summary>
        private const int ApplicationsPage = 8;

        /// <summary>
        /// Applying to an alliance from its card (mai): f1 its uuid, f2 the message. The applicant
        /// gets his application back (lzx) and the line; whoever manages applications, the
        /// notification (mad) and the new line of the list (mbb).
        /// </summary>
        internal static async Task ApplyAsync(GameSession owner, Game.AllianceApplicationSubmitRequest request)
        {
            long who = owner.CharacterId;
            var alliance = AllianceStore.ByUuid(request.AllianceUid);
            if (who == 0 || alliance == null || AllianceStore.AllianceOf(who) != null) return;
            var profile = AllianceStore.ProfileOf(alliance.Id);
            if (owner.State.CharacterLevel < Math.Max(AllianceStore.MinimumLevel, profile.MinLevel))
            {
                await owner.SendAsync(InfoMessages.Error(JoinTooLow));
                return;
            }

            var previous = AllianceStore.ApplicationOf(who);
            var application = AllianceStore.Apply(who, alliance.Id, request.Text);
            if (previous != null && previous.AllianceId != alliance.Id)
                await ApplicationGoneAsync(previous, who);

            var row = RowOf(application);
            if (row == null) return;
            var applied = OwnApplication(row.Value, alliance);
            await owner.SendAsync(applied);
            await owner.SendAsync(InfoMessages.Message(ApplicationSent));
            await TellManagersAsync(alliance, new Game.AllianceApplicationReceivedEvent(who, row.Value.Name));
            await TellManagersAsync(alliance, new Game.AllianceApplicationModifiedEvent(
                Game.SocialApplicationState.ApplicationAdded, applied.ApplicationInformation, 0));
            Console.WriteLine($"[Alliance] {row.Value.Name} applies to «{alliance.Name}».");
        }

        /// <summary>Rewriting one's application (mae): f1 the message, f2 the alliance's uuid.</summary>
        internal static async Task RewriteApplicationAsync(GameSession owner, Game.AllianceApplicationUpdateRequest request)
        {
            long who = owner.CharacterId;
            var alliance = AllianceStore.ByUuid(request.AllianceUid);
            var previous = AllianceStore.ApplicationOf(who);
            if (alliance == null || previous == null || previous.AllianceId != alliance.Id) return;

            var row = RowOf(AllianceStore.Apply(who, alliance.Id, request.Text));
            if (row == null) return;
            var applied = OwnApplication(row.Value, alliance);
            await owner.SendAsync(applied);
            await TellManagersAsync(alliance, new Game.AllianceApplicationModifiedEvent(
                Game.SocialApplicationState.ApplicationUpdated, applied.ApplicationInformation, 0));
        }

        /// <summary>Deleting one's application (mau): mav says it went, and the list loses it.</summary>
        internal static async Task DeleteApplicationAsync(GameSession owner)
        {
            long who = owner.CharacterId;
            var application = AllianceStore.ApplicationOf(who);
            if (application == null)
            {
                await owner.SendAsync(new Game.AllianceApplicationDeletedEvent(false));
                return;
            }

            AllianceStore.DropApplication(who);
            await owner.SendAsync(new Game.AllianceApplicationDeletedEvent(true));
            await owner.SendAsync(InfoMessages.Message(ApplicationCancelled));
            await ApplicationGoneAsync(application, who);
        }

        /// <summary>An application no longer pending, for whoever manages its alliance's.</summary>
        private static async Task ApplicationGoneAsync(AllianceStore.Application application, long handledBy)
        {
            var alliance = AllianceStore.ById(application.AllianceId);
            var row = RowOf(application);
            if (alliance == null || row == null) return;
            await TellManagersAsync(alliance, new Game.AllianceApplicationModifiedEvent(
                Game.SocialApplicationState.ApplicationDeleted, ApplicationOf(row.Value), handledBy));
        }

        /// <summary>
        /// A page of the applications (mah): f2 after which one, f3 how many -- the window asks for
        /// 8 from the start, then 8 after the last it shows. Answered with the maz.
        /// </summary>
        internal static async Task ApplicationsAsync(GameSession owner, Game.AllianceApplicationListRequest request)
        {
            var alliance = AllianceStore.AllianceOf(owner.CharacterId);
            if (alliance == null) return;
            if (!AllianceStore.HasRight(owner.CharacterId, AllianceData.ManageApplications))
            {
                await owner.SendAsync(new Game.AllianceApplicationListEvent([], 0, 0, 0));
                return;
            }

            long asked = request.Count <= 0 ? ApplicationsPage : request.Count;
            var all = AllianceStore.Applications(alliance.Id);
            var page = all.Where(a => a.WhenMs > request.Offset).Take((int)Math.Min(int.MaxValue, asked)).Select(RowOf)
                          .Where(r => r.HasValue).Select(r => ApplicationOf(r.Value)).ToArray();
            await owner.SendAsync(new Game.AllianceApplicationListEvent(page, all.Count, request.Offset, asked));
        }

        /// <summary>
        /// Answering an application (maf): f1 accepted, f2 the applicant. It takes «Gestionar las
        /// candidaturas e invitaciones». Accepted, the applicant joins as a newcomer; either way he
        /// is told (maq) if he is connected, and the list loses the application.
        /// </summary>
        internal static async Task AnswerApplicationAsync(GameSession owner, Game.AllianceApplicationAnswerRequest request)
        {
            long who = owner.CharacterId;
            var alliance = AllianceStore.AllianceOf(who);
            if (alliance == null) return;
            var (accepted, applicant) = request;
            var application = AllianceStore.ApplicationOf(applicant);
            if (application == null || application.AllianceId != alliance.Id) return;
            if (!AllianceStore.HasRight(who, AllianceData.ManageApplications))
            {
                await owner.SendAsync(InfoMessages.Error(MissingRight));
                return;
            }
            // Full, an application is not accepted: it waits for a place.
            if (accepted && AllianceStore.IsFull(alliance.Id))
            {
                await owner.SendAsync(InfoMessages.Error(AllianceFull));
                return;
            }

            AllianceStore.DropApplication(applicant);
            await ApplicationGoneAsync(application, who);

            bool joins = accepted && AllianceStore.AllianceOf(applicant) == null;
            if (joins) AllianceStore.Join(applicant, alliance.Id);

            var session = SessionRegistry.FindByCharacter(applicant);
            if (session != null)
            {
                await session.SendAsync(new Game.AllianceApplicationResponseEvent(MapActorMessages.Alliance(alliance), accepted));
                if (joins) await WelcomeAsync(session, alliance);
            }
            else if (joins)
            {
                var row = RowOf(AllianceStore.MemberOf(applicant));
                if (row != null)
                    await SendMemberUpdateAsync(alliance, row.Value);
            }
            Console.WriteLine($"[Alliance] Application of {applicant} to «{alliance.Name}» " +
                              (accepted ? "accepted." : "refused."));
        }

        /// <summary>An alliance's card from the directory (mck): f1 its uuid; the mcl with its members.</summary>
        internal static async Task CardAsync(GameSession owner, Game.AllianceFactsRequest request)
        {
            var alliance = AllianceStore.ByUuid(request.AllianceUuid);
            if (alliance == null) return;
            var shown = CardMembers(alliance.Id);
            long leaderId = shown.Where(s => s.Row.Member.Rank == AllianceStore.RankLeader)
                                 .Select(s => s.Row.Member.CharacterId).FirstOrDefault();
            var prisms = PrismStore.OfAlliance(alliance.Id).Select(p => p.SubAreaId).ToList();
            var members = shown.Select(s => AllianceProtocol.CardMember(s.Row, s.Rank)).ToArray();
            await owner.SendAsync(new Game.AllianceFactsEvent(CardOf(alliance), leaderId, members, prisms));
        }

        /// <summary>
        /// The members an alliance's card shows in its «Miembros» tab, each with his rank: all of
        /// them, by their rank's order and then by who joined first. It showed the leader alone,
        /// and nobody at all when the leader's character was gone. A member whose character is
        /// gone is left out.
        /// </summary>
        internal static List<(AllianceProtocol.MemberRow Row, AllianceStore.Rank Rank)> CardMembers(
            long allianceId, Func<AllianceStore.Member, AllianceProtocol.MemberRow?> rowOf = null)
        {
            rowOf ??= m => RowOf(m);
            var ranks = AllianceStore.Ranks(allianceId);
            var shown = new List<(AllianceProtocol.MemberRow Row, AllianceStore.Rank Rank)>();
            foreach (var member in AllianceStore.Members(allianceId))
            {
                if (rowOf(member) is not { } row) continue;
                shown.Add((row, ranks.FirstOrDefault(r => r.Id == member.Rank)));
            }
            return shown.OrderBy(s => s.Rank?.Order ?? int.MaxValue)
                        .ThenBy(s => s.Row.Member.JoinedUtcMs)
                        .ToList();
        }

        // ─── Invitations ────────────────────────────────────────────────────────

        /// <summary>«No tienes los derechos necesarios para invitar a otros jugadores a que se unan a tu alianza.»</summary>
        public const int InviteNoRights = 389;

        /// <summary>«Acción imposible: este jugador no cumple las condiciones para poder invitarle a formar parte de una alianza.»</summary>
        public const int InviteNotEligible = 390;

        /// <summary>The invitations waiting for an answer: the invited, and who invites into which alliance.</summary>
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<long, (long Inviter, long AllianceId)> _invitations = new();

        /// <summary>
        /// Inviting a player from his menu (mbr): f1 the player. It takes «Gestionar las candidaturas e
        /// invitaciones»; the player must be connected, of level 50 and without an alliance. He gets
        /// the popup (mbs) and whoever invites waits for him (mbq 1).
        /// </summary>
        internal static async Task InviteAsync(GameSession owner, Game.AllianceInvitationRequest request)
        {
            long who = owner.CharacterId, target = request.CharacterId;
            var alliance = AllianceStore.AllianceOf(who);
            if (alliance == null) return;
            if (!AllianceStore.HasRight(who, AllianceData.ManageApplications))
            {
                await owner.SendAsync(InfoMessages.Error(InviteNoRights));
                return;
            }

            if (AllianceStore.IsFull(alliance.Id))
            {
                await owner.SendAsync(InfoMessages.Error(AllianceFull));
                return;
            }

            var invited = SessionRegistry.FindByCharacter(target);
            var character = DatabaseManager.GetCharacterById(target);
            if (invited == null || character == null || target == who ||
                AllianceStore.AllianceOf(target) != null || character.Level < AllianceStore.MinimumLevel ||
                !_invitations.TryAdd(target, (who, alliance.Id)))
            {
                await owner.SendAsync(InfoMessages.Error(InviteNotEligible));
                return;
            }

            string inviterName = owner.State.CharacterName ?? "";
            await invited.SendAsync(new Game.AllianceInvitedEvent(inviterName, MapActorMessages.Alliance(alliance)));
            await owner.SendAsync(new Game.AllianceInvitationStateRecruiterEvent(character.Name, SocialGroupInvitationSent));
            Console.WriteLine($"[Alliance] {inviterName} invites {character.Name} into «{alliance.Name}».");
        }

        /// <summary>
        /// The answer to an invitation (mbu): f1 accepted. From the invited it accepts or refuses;
        /// from whoever invited, it is his «cancel». Both popups close (mbq / mcb 2 or 3).
        /// </summary>
        internal static async Task AnswerInvitationAsync(GameSession owner, Game.AllianceInvitationAnswerRequest request)
        {
            bool accepted = request.Accepted;
            long who = owner.CharacterId;
            long invitedId = who;
            if (!_invitations.ContainsKey(who))
            {
                // Whoever invited, cancelling.
                invitedId = _invitations.FirstOrDefault(i => i.Value.Inviter == who).Key;
                accepted = false;
            }
            if (invitedId == 0 || !_invitations.TryRemove(invitedId, out var invitation)) return;

            var alliance = AllianceStore.ById(invitation.AllianceId);
            var invitedSession = SessionRegistry.FindByCharacter(invitedId);
            var inviterSession = SessionRegistry.FindByCharacter(invitation.Inviter);
            string invitedName = DatabaseManager.GetCharacterById(invitedId)?.Name ?? "";
            // Filled up since the invitation: refused, and the invited told why.
            bool full = accepted && alliance != null && AllianceStore.IsFull(alliance.Id);
            bool joins = accepted && alliance != null && AllianceStore.AllianceOf(invitedId) == null && !full;
            var state = joins ? SocialGroupInvitationOk : SocialGroupInvitationCanceled;
            if (full && invitedSession != null)
                await invitedSession.SendAsync(InfoMessages.Error(AllianceFull));

            if (inviterSession != null)
                await inviterSession.SendAsync(new Game.AllianceInvitationStateRecruiterEvent(invitedName, state));
            if (invitedSession != null)
            {
                await invitedSession.SendAsync(new Game.AllianceInvitationStateRecruitedEvent(state));
                if (joins)
                {
                    AllianceStore.Join(invitedId, alliance.Id);
                    await WelcomeAsync(invitedSession, alliance);
                }
            }
            Console.WriteLine($"[Alliance] Invitation of {invitedName} into «{alliance?.Name}»: " +
                              (joins ? "accepted." : "refused."));
        }

        /// <summary>Whoever disconnects with an invitation pending leaves it unanswered: it goes.</summary>
        private static async Task ForgetInvitationsAsync(long characterId)
        {
            foreach (var pending in _invitations.Where(i => i.Key == characterId || i.Value.Inviter == characterId).ToList())
            {
                if (!_invitations.TryRemove(pending.Key, out var invitation)) continue;
                var other = SessionRegistry.FindByCharacter(pending.Key == characterId ? invitation.Inviter : pending.Key);
                if (other == null) continue;
                await other.SendAsync(pending.Key == characterId
                    ? new Game.AllianceInvitationStateRecruiterEvent(
                          DatabaseManager.GetCharacterById(characterId)?.Name ?? "", SocialGroupInvitationCanceled)
                    : new Game.AllianceInvitationStateRecruitedEvent(SocialGroupInvitationCanceled));
            }
        }

        // ─── The recruitment card ───────────────────────────────────────────────

        /// <summary>The recruitment card is asked for (mas): the mar.</summary>
        internal static async Task RecruitmentCardAsync(GameSession owner)
        {
            var alliance = AllianceStore.AllianceOf(owner.CharacterId);
            if (alliance == null) return;
            await owner.SendAsync(RecruitmentCardOf(alliance));
        }

        /// <summary>
        /// The recruitment card as the window leaves it (lzy): f1 the lmn. It takes «Gestionar el
        /// reclutamiento»; the card goes back (mar) as it is now, and to the directory.
        /// </summary>
        internal static async Task SetRecruitmentAsync(GameSession owner, Game.AllianceRecruitmentUpdateRequest request)
        {
            var alliance = AllianceStore.AllianceOf(owner.CharacterId);
            if (alliance == null || request.Recruitment is not { } settings) return;

            if (!AllianceStore.HasRight(owner.CharacterId, AllianceData.ManageRecruitment))
            {
                await owner.SendAsync(InfoMessages.Error(MissingRight));
                return;
            }

            var profile = AllianceStore.ProfileOf(alliance.Id);
            profile.Recruitment = (int)settings.RecruitmentType;
            profile.MinLevel = Math.Max(AllianceStore.MinimumLevel, settings.MinLevel);
            profile.Description = settings.Text;
            profile.Title = settings.Title;
            profile.Tags = settings.SelectedCriterion.ToList();
            profile.Languages = settings.SelectedLanguages.ToList();
            profile.WhenMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            AllianceStore.SaveProfile(profile);
            await TellMembersAsync(alliance, RecruitmentCardOf(alliance));
            Console.WriteLine($"[Alliance] Recruitment of «{alliance.Name}»: {profile.Recruitment}, level {profile.MinLevel}.");
        }

        private static Game.AllianceRecruitmentInformationEvent RecruitmentCardOf(AllianceStore.Alliance alliance)
        {
            var leader = AllianceStore.LeaderOf(alliance.Id);
            string leaderName = leader == null ? "" : DatabaseManager.GetCharacterById(leader.CharacterId)?.Name ?? "";
            return new(AllianceProtocol.RecruitmentInformation(alliance, AllianceStore.ProfileOf(alliance.Id), leaderName));
        }

        /// <summary>«Un miembro de tu alianza, {{player,{0},{1}}}, está en línea.»</summary>
        public const int MemberOnline = 1580;

        /// <summary>
        /// The alliance window's «Alliance fight» switch (mes { f1 on }): taking part in AvA, kept
        /// per character. The switch only moves with the answer, the hon (eht.gmh raises the event
        /// AllianceUI.OnPvpAvaStateChange listens to); unanswered, it stayed off however often it
        /// was clicked. From then on the map's actor carries the status too.
        /// </summary>
        internal static async Task AvaSwitchAsync(GameSession owner, bool on)
        {
            long who = owner.CharacterId;
            if (who == 0 || AllianceStore.AllianceOf(who) == null) return;

            // Not in the middle of a conquest (info 1/399): the switch goes back where it was.
            if (ConquestHandler.InWarZone(who))
                await owner.SendAsync(InfoMessages.Error(ConquestHandler.NoSwitchInAWar));
            else
                AllianceStore.SetTakesPartInAva(who, on);
            await owner.SendAsync(KothProtocol.SelfStatus(AllianceProtocol.AggressableStatus(who)));
        }

        internal static async Task OwnApplicationAsync(GameSession owner, bool onEntry = false)
        {
            var application = AllianceStore.ApplicationOf(owner.CharacterId);
            if (application != null && AllianceStore.ById(application.AllianceId) is { } applied && RowOf(application) is { } row)
                await owner.SendAsync(OwnApplication(row, applied));
            else if (!onEntry)
                await owner.SendAsync(new Game.AllianceApplicationNoInformationEvent());
        }

        /// <summary>
        /// A page of the directory (mde): f5 where it starts, f7 a name to look for, f10 how many.
        /// The capture asks {f4 2, f8 200, f9 50, f10 40} and gets 40 alliances of 1,999.
        /// </summary>
        internal static async Task DirectoryAsync(GameSession owner, Game.AllianceSummaryRequest request)
        {
            long offset = Math.Max(0, request.Offset), size = request.Count <= 0 ? DefaultPageSize : request.Count;
            string search = request.TextFilter.Trim();

            var found = AllianceStore.All()
                .Where(a => search.Length == 0 ||
                            a.Name.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                            a.Tag.Contains(search, StringComparison.OrdinalIgnoreCase))
                .ToList();
            var page = found.Skip((int)Math.Min(found.Count, offset)).Take((int)Math.Min(found.Count, size))
                .Select(CardOf).ToArray();
            await owner.SendAsync(new Game.AllianceSummaryEvent(page, found.Count, offset, size));
        }

        // ─── World entry ────────────────────────────────────────────────────────

        /// <summary>
        /// A member entering the world: the ranks and belonging (mbz), silently -- the mca is
        /// joining, and would print "you have joined" at every login --, the sheet (mcx), the
        /// message and the bulletin. The others see him connected (mbv), and whoever asked to be warned is. One
        /// without an alliance but with an application gets it back, for the directory.
        /// </summary>
        public static async Task OnWorldEntryAsync(GameSession session)
        {
            using var context = SessionContext.Push(session);
            long characterId = session.CharacterId;
            var alliance = AllianceStore.AllianceOf(characterId);
            if (alliance == null)
            {
                await OwnApplicationAsync(session, onEntry: true);
                return;
            }

            await AllianceRankService.Live.SendAsync(session, alliance.Id);
            await session.SendAsync(new Game.AllianceMembershipEvent(AllianceStore.RankOf(characterId), MapActorMessages.Alliance(alliance)));
            // The sheet, as joining sends it after the mbz: its f1 is the alliance's tax collectors,
            // which the minimap draws. Without it they were drawn only once the alliance window
            // had asked for it (mcf). INFERRED: no capture enters the world in an alliance.
            await session.SendAsync(Information(alliance));
            await SendNoticesAsync(session, alliance);
            await ConnectionChangedAsync(alliance, characterId, online: true);
        }

        /// <summary>
        /// A companion connected or let go: the others see his line as he stands,
        /// in the world or not, and on connecting whoever asked to be warned is.
        /// </summary>
        public static async Task NotifyCharacterConnectionAsync(long characterId)
        {
            var alliance = AllianceStore.AllianceOf(characterId);
            if (alliance != null) await ConnectionChangedAsync(alliance, characterId, SessionRegistry.IsOnline(characterId));
        }

        /// <summary>A member who disconnects: the others see him so; his invitations go.</summary>
        public static async Task DisconnectedAsync(long characterId)
        {
            await ForgetInvitationsAsync(characterId);
            var alliance = AllianceStore.AllianceOf(characterId);
            if (alliance != null) await ConnectionChangedAsync(alliance, characterId, online: false);
        }

        /// <summary>
        /// A member who took a role at Hal Ylanza: his line again (mbv) to every member, himself
        /// included, so «Rôle AvA» shows it without the window being opened anew.
        /// </summary>
        public static async Task RoleChangedAsync(long characterId)
        {
            var alliance = AllianceStore.AllianceOf(characterId);
            var row = alliance == null ? null : RowOf(AllianceStore.MemberOf(characterId));
            if (row == null) return;
            await SendMemberUpdateAsync(alliance, row.Value);
        }

        /// <summary>
        /// A member's connection seen by the others: his line with his state (mbv), and on
        /// connecting, «Un miembro de tu alianza, X, está en línea» to whoever wants it.
        /// </summary>
        private static async Task ConnectionChangedAsync(AllianceStore.Alliance alliance, long characterId, bool online)
        {
            var row = RowOf(AllianceStore.MemberOf(characterId), online);
            if (row == null) return;
            await SendMemberUpdateAsync(alliance, row.Value, characterId);
            if (!online) return;

            var warning = new Game.TextInformationEvent(Game.TextInformationType.TextInformationMessage, MemberOnline,
                [row.Value.Name, characterId.ToString()]);
            foreach (var member in AllianceStore.Members(alliance.Id))
            {
                if (member.CharacterId == characterId || !AllianceStore.WarnsOnConnection(member.CharacterId)) continue;
                var session = SessionRegistry.FindByCharacter(member.CharacterId);
                if (session != null) await session.SendAsync(warning);
            }
        }

        // ─── Shared pieces ──────────────────────────────────────────────────────

        /// <summary>A member's line, with his sheet; online as the registry says unless told.</summary>
        internal static AllianceProtocol.MemberRow? RowOf(AllianceStore.Member member, bool? online = null)
        {
            if (member == null) return null;
            var character = DatabaseManager.GetCharacterById(member.CharacterId);
            if (character == null) return null;
            return new AllianceProtocol.MemberRow(member, character.Name, character.Level, character.AccountId,
                                                  character.Breed, character.Sex,
                                                  online ?? SessionRegistry.IsOnline(member.CharacterId),
                                                  KothRoles.HeldRoleOf(member.CharacterId));
        }

        /// <summary>An application with the applicant's sheet.</summary>
        internal static AllianceProtocol.ApplicationRow? RowOf(AllianceStore.Application application)
        {
            if (application == null) return null;
            var character = DatabaseManager.GetCharacterById(application.CharacterId);
            if (character == null) return null;
            return new AllianceProtocol.ApplicationRow(application, character.Name, character.Level, character.AccountId,
                                                       character.Breed, character.Sex,
                                                       SessionRegistry.IsOnline(application.CharacterId));
        }

        private static Task SendMemberUpdateAsync(AllianceStore.Alliance alliance, AllianceProtocol.MemberRow row, long except = 0)
            => TellMembersAsync(alliance, AllianceProtocol.MemberUpdate(row), except);

        internal static async Task TellMembersAsync(AllianceStore.Alliance alliance, Game.GameEvent message, long except = 0)
        {
            foreach (var member in AllianceStore.Members(alliance.Id))
                if (member.CharacterId != except && SessionRegistry.FindByCharacter(member.CharacterId) is { } recipient)
                    await recipient.SendAsync(message);
        }

        /// <summary>A frame for every member connected but one. Returns how many got it.</summary>
        internal static async Task<int> TellMembersAsync(AllianceStore.Alliance alliance, byte[] frame, long except = 0)
        {
            int told = 0;
            foreach (var member in AllianceStore.Members(alliance.Id))
            {
                if (member.CharacterId == except) continue;
                var session = SessionRegistry.FindByCharacter(member.CharacterId);
                if (session == null) continue;
                await session.SendAsync(frame);
                told++;
            }
            return told;
        }

        /// <summary>A frame for every member connected who manages applications.</summary>
        private static async Task TellManagersAsync(AllianceStore.Alliance alliance, Game.GameEvent message)
        {
            foreach (var member in AllianceStore.Members(alliance.Id))
            {
                if (!AllianceStore.HasRight(member.CharacterId, AllianceData.ManageApplications)) continue;
                var session = SessionRegistry.FindByCharacter(member.CharacterId);
                if (session != null) await session.SendAsync(message);
            }
        }

        /// <summary>
        /// The alliance's card: its recruitment, its founding, how many it is, the territories its
        /// prisms hold and its tax collectors.
        /// </summary>
        private static Game.AllianceInformation CardOf(AllianceStore.Alliance alliance)
        {
            var leader = AllianceStore.LeaderOf(alliance.Id);
            string leaderName = leader == null ? "" : DatabaseManager.GetCharacterById(leader.CharacterId)?.Name ?? "";
            int territories = PrismStore.OfAlliance(alliance.Id).Select(p => p.SubAreaId).Distinct().Count();
            return AllianceProtocol.CardInformation(alliance, AllianceStore.ProfileOf(alliance.Id), leaderName,
                                         AllianceStore.Members(alliance.Id).Count, territories,
                                         TaxCollectorStore.OfAlliance(alliance.Id).Count);
        }

        private static Game.AllianceApplicationInformationEvent OwnApplication(AllianceProtocol.ApplicationRow row, AllianceStore.Alliance alliance)
            => new(ApplicationOf(row), MapActorMessages.Alliance(alliance));

        private static Game.SocialApplicationInformation ApplicationOf(AllianceProtocol.ApplicationRow row)
        {
            var account = DatabaseManager.GetAccountById(row.AccountId);
            return AllianceProtocol.ApplicationInformation(row, account?.Nickname ?? "",
                row.AccountId > 0 ? GameServerProxy.BuildAccountTag(row.AccountId) : "");
        }

        /// <summary>The sheet (mcx): collectors, own-view prisms, the card and the visible member rows.</summary>
        private static Game.AllianceInsiderInformationEvent Information(AllianceStore.Alliance alliance)
        {
            var members = AllianceStore.Members(alliance.Id);
            var leader = AllianceStore.LeaderOf(alliance.Id);
            string leaderName = leader == null ? "" : DatabaseManager.GetCharacterById(leader.CharacterId)?.Name ?? "";
            var prisms = PrismStore.OfAlliance(alliance.Id);
            var collectors = TaxCollectorStore.OfAlliance(alliance.Id);
            var card = AllianceProtocol.CardInformation(alliance, AllianceStore.ProfileOf(alliance.Id), leaderName,
                members.Count, prisms.Select(p => p.SubAreaId).Distinct().Count(), collectors.Count);
            return new(collectors.Select(tc => TaxCollectorHandler.AllianceSheetCollector(tc, alliance)).ToArray(),
                prisms.Select(prism => PrismMessages.Live.Localized(prism, alliance, own: true)).ToArray(), card,
                members.Select(m => RowOf(m)).Where(row => row.HasValue)
                    .Select(row => AllianceProtocol.MemberInformation(row.Value)).ToArray());
        }

        /// <summary>
        /// The character drawn again (jsn) -- for him and for whoever shares his map --, so the
        /// alliance's tag appears or goes under his name.
        /// </summary>
        private static async Task RedrawAsync(long characterId)
        {
            var session = SessionRegistry.FindByCharacter(characterId);
            var character = DatabaseManager.GetCharacterById(characterId);
            if (session == null || character == null) return;

            await MapPresenceService.Live.RefreshAsync(session, character);
        }
    }
}
