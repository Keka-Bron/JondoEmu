using System;
using System.Collections.Generic;
using System.Text;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Protocol;
using Jondo.Unity.Protocol.Game.Wire;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Network
{
    /// <summary>
    /// Game-session welcome and character selection, shared gameplay calculations,
    /// and legacy envelopes and payloads for handlers still using the 3.6.10.10 wire format.
    /// </summary>
    public static class ConnectionProtocol
    {
        public const string UriPrefix = "type.ankama.com/";

        // ─── Envelope ───────────────────────────────────────────────────────────

        /// <summary>
        /// Wraps a message pushed by the server: f1 { f1 { f1: type_url, f2: payload } }.
        /// </summary>
        public static byte[] Push(string opcode, byte[]? payload = null)
        {
            if (RawMessages.Available) return RawMessages.Event(opcode, payload) ?? [];
            var any = Pb.New().Str(1, UriPrefix + opcode);
            if (payload != null && payload.Length > 0) any.Bytes(2, payload);

            return Pb.New()
                .Msg(1, Pb.New().Bytes(1, any.Build()))
                .Build();
        }

        // ─── Game server: welcome burst ─────────────────────────────────────────

        /// <summary>
        /// Sends welcome messages through the owning session. Ordinary login includes
        /// the character-list refresh; a resumable fight waits for the list request.
        /// </summary>
        internal static async System.Threading.Tasks.Task SendWelcomeAsync(GameSession session,
            IReadOnlyList<DbCharacter> characters, bool withList)
        {
            await session.SendAsync(new Game.AuthenticationTicketAcceptedEvent());
            await session.SendAsync(ServerTimeMessages.Snapshot());
            // Community is not a subscription marker. The unnamed settings extra is
            // omitted by policy; see docs/populated-unmapped-fields.md#welcome-settings-omission-policy.
            await session.SendAsync(new Game.ServerSettingsEvent(
                ArenaLeaveBanTime: 30, GameType: Game.ServerType.Classical,
                HasFreeAutopilot: true, IsMonoAccount: false, Community: 0,
                Language: session.State.Language));
            await session.SendAsync(new Game.OptionalFeaturesEvent(ActiveFeatures.Select(x => (int)x).ToArray()));
            // The account's own rank: the client keeps its console and admin menu for the staff's.
            // Roles 1 to 5 are the protocol's ranks in the same order (RolePlayer .. RoleAdmin).
            int role = Jondo.Unity.Server.DatabaseManager.GetAccountRole(session.AccountId);
            var rank = role is >= (int)Game.Hierarchy.RolePlayer and <= (int)Game.Hierarchy.RoleAdmin
                ? (Game.Hierarchy)role
                : Game.Hierarchy.RolePlayer;
            await session.SendAsync(new Game.AccountCapabilitiesEvent(Game.CharacterCreationRights.Allowed,
                true, rank));
            // ShowConsole: the client's own staff console, for a moderator and above.
            await session.SendAsync(new Game.AccountRightsEvent(new Game.AccountRights(
                ShowConsole: rank >= Game.Hierarchy.RoleModerator, false, false, false)));
            await session.SendAsync(new Game.TrustStatusEvent(Certified: true));
            await session.SendAsync(new Game.ServerSessionReadyEvent());
            await session.SendAsync(new Game.AccountSubscriptionElapsedDurationUpdateEvent(SubscriptionElapsedSeconds));
            if (withList) await SendCharacterListAsync(session, characters);
        }

        /// <summary>
        /// Queue updates, the semantic list, then current gifts. Sending only the list
        /// after creation once left the client selecting its previously cached character.
        /// </summary>
        internal static System.Threading.Tasks.Task SendCharacterListAsync(GameSession session,
            IReadOnlyList<DbCharacter> characters)
            => CharacterListService.Live.SendAsync(session, characters);

        /// <summary>
        /// Elapsed subscribed seconds are not stored by the account backend.
        /// Zero is the explicit default, not a calculation from subscription expiry.
        /// </summary>
        private const long SubscriptionElapsedSeconds = 0;

        /// <summary>
        /// List of features enabled on the server. Copied verbatim from the capture, with no
        /// interpretation: they are opaque identifiers.
        /// </summary>
        private static readonly long[] ActiveFeatures =
            { 3, 7, 13, 20, 23, 105, 124, 125, 126, 136, 143, 145, 150 };

        /// <summary>The language the client is launched with.</summary>
        public const string ClientLanguage = "es";

        // ─── Character list (kvi) ───────────────────────────────────────────────

        /// <summary>
        /// The order the real server sends the list in, which the client shows as it comes.
        /// </summary>
        /// <remarks>
        /// Measured in «desde eleccion servidor a eleccion personaje»: the four characters of a
        /// server come out by their last connection, newest first, while the server-selection reply
        /// carries the same four in another order. In «crear personaje - borrar personaje» the one
        /// just created, already dated, heads the list. A character with no date goes last; equal
        /// dates keep the order they came in.
        /// </remarks>
        internal static List<DbCharacter> MostRecentFirst(IEnumerable<DbCharacter> characters)
            => characters.OrderByDescending(c => System.DateTimeOffset.TryParse(c.LastConnection,
                       System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None,
                       out var at) ? at : System.DateTimeOffset.MinValue)
                   .ToList();

        // ─── World: life regeneration ────────────────────────────────────────

        /// <summary>
        /// The regeneration rate the real server hands out on every return to roleplay, in
        /// tenths of a second per life point: 135 of the 143 ktz in the captures carry it.
        /// </summary>
        /// <remarks>
        /// The other eight carry 1 -- the Trool fair and one world entry with a guild raid -- and
        /// what makes a rate fast is not measured, so nothing here decides it.
        /// </remarks>
        public const int RegenerationRate = 5;

        /// <summary>One regeneration tick, in milliseconds: the rate is in tenths of a second.</summary>
        public const int RegenerationTickMs = RegenerationRate * 100;

        /// <summary>
        /// The rate handed out now: <see cref="RegenerationRate"/>, faster on a day the Almanax says
        /// «La regeneración de puntos de vida aumenta un 300%» -- 5 tenths become 1, the rate eight of
        /// the captures' ktz carry.
        /// </summary>
        public static int RegenerationRateNow()
        {
            int bonus = Managers.Almanax.BonusPercent(Managers.Almanax.BonusType.LifeRegeneration, Managers.Almanax.Where.Anywhere);
            return bonus <= 0 ? RegenerationRate : Math.Max(1, (int)Math.Round(RegenerationRate * 100.0 / (100 + bonus)));
        }

        /// <summary>
        /// Life regeneration begins (ktz): f1 the rate. Right behind every "kml kmp" back to
        /// roleplay -- the world entry replays the captured one, and the fight end builds this.
        /// </summary>
        public static byte[] BuildRegenerationStarted(int rate)
            => Push(Op.Ktz, Pb.New().Var(1, rate).Build());

        /// <summary>
        /// How many ticks a counter started at <paramref name="startedUtc"/> has run by
        /// <paramref name="nowUtc"/>. Zero when it was never started.
        /// </summary>
        public static int RegenerationTicksSince(DateTime startedUtc, DateTime nowUtc)
        {
            if (startedUtc == default || nowUtc <= startedUtc) return 0;
            return (int)Math.Min(int.MaxValue, (long)(nowUtc - startedUtc).TotalMilliseconds / (RegenerationRateNow() * 100));
        }

        // ─── World: actors on the map ───────────────────────────────────────────

        /// <summary>
        /// A monster's look as a group carries it: its colours, bones, scale and skins, the same
        /// block an NPC's look is (<see cref="MapActorMessages.NpcLook"/>).
        /// </summary>
        /// <remarks>
        /// It used to be the bones alone, read off a belief that the captures sent nothing else.
        /// They do: of the 2,372 monster groups in the 756 captures' jss, 1,799 carry their scale
        /// (f5) and 113 their colours (f1) -- "{706|...|115}" goes out with f5 = 115. Without it the
        /// client draws every monster at 100: the Conde Kontatrás, "{2069|||150}", came out a third
        /// smaller than a person, and 2,478 other monsters with a scale of their own were drawn off
        /// it too.
        /// </remarks>
        internal static Pb MonsterLook(string look, bool hardcore)
            => CharacterLookBuilder.WriteLook(MonsterMessages.Look(look, hardcore));

        // ─── World: weight carried ──────────────────────────────────────────────

        /// <summary>
        /// Pods (iun): f1 what the character is carrying, f3 what it can carry.
        ///
        /// Identified by arithmetic rather than by name: distributing five points of strength
        /// moved f3 by exactly 25, and characteristic 40 by the same 25. Five pods a point of
        /// strength is the game's own rule, and f3 is a thousand above characteristic 40, which
        /// is the base every character has.
        /// </summary>
        public static byte[] BuildPods(long carried, long capacity)
            => Pb.New().VarIfNotZero(1, carried).VarIfNotZero(3, capacity).Build();

        /// <summary>Pods a level brings: the character's, Omega ones too, and each job's.</summary>
        public const int PodsPerLevel = 5;

        /// <summary>Carrying capacity from levels, jobs, strength, equipment and alterations.</summary>
        public static long Capacity(SessionState state)
        {
            if (state == null) return CharacteristicRules.BasePods;
            var gear = Managers.Equipment.BonusesOf(state.EquipmentItems.Values.ToArray().Select(item => (item.Position, item)));
            var temporary = Managers.Alterations.Bonuses(state.CharacterId);
            // Widened before the sum: points and scrolls near int.MaxValue add up past it.
            long strength = (long)state.StatStrength + state.ScrolledStrength
                + gear.GetValueOrDefault(Stat.Strength) + temporary.GetValueOrDefault(Stat.Strength);
            return PodsBeforeStrength(state) + PodsPerLevel * strength
                + gear.GetValueOrDefault(Stat.Pods) + temporary.GetValueOrDefault(Stat.Pods);
        }

        /// <summary>The sheet's pods base, before its derived strength contribution.</summary>
        public static long PodsBeforeStrength(SessionState state)
        {
            if (state == null) return CharacteristicRules.BasePods;
            long jobs = 0;
            foreach (var job in state.Jobs.Values.ToArray()) jobs = checked(jobs + Math.Max(0, job.Level - 1));
            return checked(CharacteristicRules.BasePods + PodsPerLevel * (Math.Max(1L, state.CharacterLevel) - 1) + PodsPerLevel * jobs);
        }

        /// <summary>The real weight of visible inventory items, including worn items, by quantity.</summary>
        public static long Carried(SessionState state)
        {
            if (state == null) return 0;
            long carried = 0;
            foreach (var item in state.EquipmentItems.Values.ToArray())
                // Not the invisible items (type 203): the client cannot see them, so their pod would
                // be a weight with nothing to show for it.
                if (!Managers.Equipment.IsInvisible(item.Template))
                    carried = checked(carried + (long)DatabaseManager.GetItemRealWeight(item.Template) * Math.Max(1, item.Quantity));
            return carried;
        }

        /// <summary>Changes the quantity of an item that was already in the bag (ivj).</summary>
        public static byte[] BuildItemQuantity(long uid, int total)
            => Pb.New().Msg(3, Pb.New().Var(2, uid).Var(3, total)).Build();

        /// <summary>The kamas the character has left (ivf).</summary>
        public static byte[] BuildKamas(long kamas) => Pb.New().Var(1, kamas).Build();

        /// <summary>
        /// The server opens the dialogue window (ioc). It only returns who is being spoken to
        /// and where; it carries neither f1 nor f2 nor f3.
        ///
        ///   f4: map      f5: the NPC's contextual id
        /// </summary>
        public static byte[] BuildNpcDialog(long mapId, long contextualId)
            => Pb.New().Var(4, mapId).Var(5, contextualId).Build();

        /// <summary>
        /// An information message (lqn), which is HOW THE PLAYER IS SPOKEN TO.
        ///
        ///   f1: the type          f2: which message     f4 (repeated): its parameters
        ///
        /// The server does not send text: it sends two numbers and the client supplies the sentence, already translated,
        /// taking it from InfoMessagesDataRoot. The type decides how it draws it —0 information, 1 warning—
        /// and proto3 swallows the zero, which is why in the captures some lqn carry f1 and others
        /// do not. See <see cref="Managers.InfoMessages"/>.
        ///
        /// This and not a chat line: the chat goes out through the general channel and everybody reads it.
        /// </summary>
        public static byte[] BuildSystemMessage(int messageId, params string[] parameters)
            => BuildInfoMessage(Managers.InfoMessages.Info, messageId, parameters);

        /// <summary>
        /// A line of free text as an information message (lqn), only to the one it is for: the
        /// answer of a command, or what a window we have no measured frame for would have said.
        /// Before this those went as a chat line in the player's own name, on the channel they
        /// wrote in -- the general one, most of the time -- so it read as them talking.
        /// </summary>
        public static byte[] BuildNotice(string text)
            => BuildInfoMessage(Managers.InfoMessages.Info, Managers.InfoMessages.FreeText, text ?? "");

        /// <summary>The same, saying what type it is.</summary>
        public static byte[] BuildInfoMessage(int type, int messageId, params string[] parameters)
        {
            var lqn = Pb.New().VarIfNotZero(1, type).VarIfNotZero(2, messageId);
            foreach (string parameter in parameters) lqn.Str(4, parameter);
            return lqn.Build();
        }

        /// <summary>The "you have received kamas" message, with the figure as a parameter.</summary>
        public const int KamasReceivedMessage = 45;

        /// <summary>The "bought" one: item, uid, quantity and price.</summary>
        public const int PurchaseMessage = 252;

        /// <summary>
        /// The same notice but when it was paid in tokens. Measured in the Travellers' Tower
        /// shop: six parameters, «798, 1055401001, 1, 20, 13052, 0», which are the item
        /// bought and its uid, the quantity, the price, and the currency's id and uid.
        /// </summary>
        public const int TokenPurchaseMessage = 364;

        // ─── World: changing map ────────────────────────────────────────────────

        /// <summary>
        /// Removes an actor from the map (jsd): who is leaving and WHICH WAY.
        ///
        /// The which way was missing, and it is what left the character standing on the edge on the
        /// others' screens instead of disappearing. The notice reached them —it is measured in the
        /// server log— and the client did nothing with it.
        ///
        /// The capture of a party following the leader through nearby maps shows it clearly, with
        /// twenty-five of these: field 3 is only 2, 4 or 6, which are Dofus's cardinal
        /// directions (0 right, 2 down, 4 left, 6 up). The client takes the
        /// figure out walking towards that side and then deletes it.
        ///
        ///   10 83a8e3aab808 18 06     who, and he left through the top
        ///   10 83a8e3aab808           who, and he left to the east (0, off the wire)
        /// </summary>
        /// <remarks>
        /// The one without f3 is direction 0, east, which proto3 leaves off the wire; it is not an
        /// exit with no direction. Frame 5 of that capture is the leader walking from [1,-32] to
        /// [2,-32], and the member's own jsd of frame 19 is the same walk. So a 0 is written the
        /// same way here, and a jump -- which has no way out at all -- sends no jsd: see
        /// <see cref="MapPresenceService"/>.
        /// </remarks>
        public static byte[] BuildActorLeft(long contextualId, int? porDonde = null)
        {
            var pb = Pb.New().Var(2, contextualId);
            if (porDonde.HasValue) pb.VarIfNotZero(3, porDonde.Value);
            return Push(Op.Jsd, pb.Build());
        }

        /// <summary>
        /// Takes an actor off the map in the client of someone watching (kmu): only who.
        /// </summary>
        /// <remarks>
        /// This, and not the jsd, is what makes a character who left disappear from the others'
        /// screens. In "Movimiento/captura otro personaje saliendo del mapa" two characters walk
        /// off the observer's map, and each time the server sends their jsj to the edge and then
        /// kmu { f2: their id } -- no jsd at all. The jsd goes to the one leaving, before his jru,
        /// and to his party: in "Grupos/con grupo seguir desplazamiento del lider..." the member
        /// watching gets the leader's jsd and, right behind it, the same kmu. With the jsd alone
        /// the character walked to the edge on the others' screens and stayed there.
        /// </remarks>
        public static byte[] BuildActorRemoved(long contextualId)
            => Push(Op.Kmu, Pb.New().Var(2, contextualId).Build());

        /// <summary>"Load this map" (jru).</summary>
        public static byte[] BuildLoadMap(long mapId)
            => Push(Op.Jru, Pb.New().Var(2, mapId).Build());

        /// <summary>
        /// The two that travel with jru on every map change of the capture: lqu, which carries a
        /// 120 and the server clock in milliseconds, and hjk, which carries the map id in a packed
        /// list. lqn goes out between them in the capture and does not go out here: its one field
        /// is a number we have not been able to explain (197 on entering the world, 24 on changing
        /// map, 470 after a characteristics reset), and inventing it is worse than leaving it out.
        /// </summary>
        public static byte[] BuildMapClock()
            => Push(Op.Lqu, Pb.New()
                .Var(1, 120)
                .Var(2, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
                .Build());

        // ─── World: inventory ───────────────────────────────────────────────────

        /// <summary>An item going into a place (itd for the chest, iua for the bag).</summary>
        public static byte[] BuildItemArrived(int field, Managers.HavenBagStore.StoredItem item)
        {
            var body = AddEffects(Pb.New().Var(1, item.Gid), 2, Managers.Equipment.ParseEffects(item.Effects), item.Gid)
                .Var(3, Math.Max(1, item.Quantity)).Var(4, item.Uid);

            return Pb.New()
                .Msg(field, Pb.New().Var(1, Managers.Equipment.Bag).Msg(5, body))
                .Build();
        }

        /// <summary>
        /// An item the way every item message carries it: { f1: template, f2: effects, f3: how
        /// many, f4: uid }. The uid is left out when it is zero, as the kdr of a craft of several
        /// does.
        /// </summary>
        internal static Pb ItemBody(int gid, IEnumerable<Managers.Equipment.ItemEffect> effects, int quantity, long uid)
            => AddEffects(Pb.New().Var(1, gid), 2, effects, gid).Var(3, Math.Max(1, quantity)).VarIfNotZero(4, uid);

        /// <summary>
        /// An item's effects, one entry each under the field given, the way <see cref="ItemBody"/>
        /// writes them under f2. The marketplace's offers carry them under f4 (kbt, kgp) and f1
        /// (kfi), with nothing else of the item around them.
        /// </summary>
        internal static Pb AddEffects(Pb target, int field, IEnumerable<Managers.Equipment.ItemEffect> effects, int itemId)
        {
            foreach (var effect in ItemEffectMessages.FromCatalogue.Effects(effects, itemId: itemId))
                target.Msg(field, ItemEffectMessages.Write(effect));
            return target;
        }

        /// <summary>An item that leaves (itc from the chest, ium from the bag): only its identifier.</summary>
        public static byte[] BuildItemGone(long uid) => Pb.New().Var(1, uid).Build();

        /// <summary>
        /// The lottery machine says no (jbs): the reason in f3 and no prize. The capture of a refused
        /// draw, for having already used it that day, carries f3: 1.
        /// </summary>
        public static byte[] BuildLotteryRefused(int reason = LotteryAlreadyUsed)
            => Pb.New().Var(3, reason).Build();

        /// <summary>The one refusal reason captured: the machine was already used that day.</summary>
        public const int LotteryAlreadyUsed = 1;

        // ─── Groups ─────────────────────────────────────────────────────────────

        /// <summary>
        /// You have been invited to a party (ijz): it brings up the little window.
        ///
        ///   f1: who is invited    f2: who invites   f3: places
        ///   f5: the party         f6: ?             f7: the inviter's name
        ///
        /// Measured: 0881f092cbdd08 1083a8e3aab808 1808 28e8ac04 3001 3a064c6561646572, that is
        /// invitee 300000000001, host 290000000003, eight places, party 71272, and «Leader».
        /// f6 is 1 in one capture and 2 in another and what distinguishes them has not been worked out; 1 is sent,
        /// which is that of the invitation that gets accepted.
        /// </summary>
        public static byte[] BuildPartyInvitation(long guestId, long hostId, string hostName,
                                                  int partyId, int seats)
            => Pb.New()
                .Var(1, guestId)
                .Var(2, hostId)
                .Var(3, seats)
                .Var(5, partyId)
                .Var(6, 1)
                .Str(7, hostName ?? "")
                .Build();

        /// <summary>The invitation is over, for whoever declines it (ilo): { f1: party, f2: who was inviting }.</summary>
        public static byte[] BuildInvitationClosed(int partyId, long hostId)
            => Pb.New().Var(1, partyId).Var(2, hostId).Build();

        /// <summary>Removes the invitee from the list, for whoever invited (iko): { f1: invitee, f2: party }.</summary>
        public static byte[] BuildInvitationWithdrawn(long guestId, int partyId)
            => Pb.New().Var(1, guestId).Var(2, partyId).Build();

        /// <summary>The party has broken up (imy): { f1: party }.</summary>
        public static byte[] BuildPartyDissolved(int partyId) => Pb.New().Var(1, partyId).Build();

        /// <summary>You have left (ils): { f1: party }.</summary>
        public static byte[] BuildPartyLeft(int partyId) => Pb.New().Var(1, partyId).Build();

        /// <summary>
        /// There is a new leader (ilx): { f1: the new leader, f2: the party }.
        ///
        /// Eleven bytes, and the whole party is NOT resent: it was checked by comparing the sheet of the same
        /// party before and after the change, and the only thing that changes is its field 4.
        /// </summary>
        public static byte[] BuildPartyLeader(long leaderId, int partyId)
            => Pb.New().Var(1, leaderId).Var(2, partyId).Build();

        /// <summary>
        /// A private message (kth): { f1: date, f4: empty, f5: the other's id, f6: his name,
        /// f7: the text }.
        ///
        /// Measured from the guild capture, where the whisper to «Player-Alpha» DID arrive:
        ///
        ///   0a19 «2026-08-12T22:54:29+02:00»  2200  28 8590d8c69e05
        ///   320c «Player-Alpha»  3a04 «hola»
        ///
        /// Mind two things. It carries no CHANNEL: the client knows it is private by the message
        /// itself, and that is why sending it as a kti through channel 9 draws nothing. And what it carries is
        /// not who speaks but THE OTHER —in your copy, whom you are saying it to—, so the same
        /// message serves both sides by changing whose identity is put in.
        /// </summary>
        public static byte[] BuildPrivateMessage(string when, long otherId, string otherName,
                                                 string text)
            => Pb.New()
                .Str(1, when)
                .EmptyMsg(4)
                .Var(5, otherId)
                .Str(6, otherName ?? "")
                .Str(7, text ?? "")
                .Build();

        /// <summary>
        /// The chat could not manage something (ktl), with the reason in its only field. Measured: 0802 is
        /// what the real server answers on whispering to oneself.
        /// </summary>
        public static byte[] BuildChatError(int reason) => Pb.New().Var(1, reason).Build();

        // ─── Envelope for answers ───────────────────────────────────────────────

        /// <summary>
        /// Wraps an answer to something the client asked for: f3 { f1 { f1: type_url, f2: payload },
        /// f2: the id the request came with }.
        ///
        /// Three different root fields are in use and they are not interchangeable. Field 1 is a
        /// message the server pushes on its own; field 2 is what the client sends; field 3 is an
        /// answer, and it repeats the request's id so the client can pair them. jsq, the go-ahead
        /// for a map change, is the one that made this necessary.
        /// </summary>
        public static byte[] Answer(string opcode, byte[]? payload, long requestId)
        {
            if (RawMessages.Available) return RawMessages.Answer(opcode, payload, requestId) ?? [];
            var any = Pb.New().Str(1, UriPrefix + opcode);
            if (payload != null && payload.Length > 0) any.Bytes(2, payload);

            return Pb.New()
                .Msg(3, Pb.New().Bytes(1, any.Build()).Var(2, requestId))
                .Build();
        }

        /// <summary>
        /// The id a client request carries, in field 2 of the root. It is -1 for everything seen
        /// so far, and it is read rather than assumed because the answer has to echo it.
        /// </summary>
        public static long RequestId(byte[] frame)
        {
            try
            {
                foreach (var f in ProtoMessage.Parse(frame).Fields)
                {
                    if (f.FieldNumber != 2 || f.WireType != 2) continue;
                    foreach (var g in ProtoMessage.Parse(f.BytesValue).Fields)
                    {
                        if (g.FieldNumber == 2 && g.WireType == 0) return g.VarIntValue;
                    }
                }
            }
            catch { }
            return -1;
        }

        // ─── Helpers ────────────────────────────────────────────────────────────

        /// <summary>
        /// Pulls the payload out of a wrapped message by looking for its type_url in the frame.
        ///
        /// Scanning for the raw marker is deliberate: that way it does not matter which root
        /// field the message is wrapped in, which differs between client and server messages.
        /// Returns an empty array when the message is there but carries no payload.
        /// </summary>
        public static byte[]? ReadPayload(byte[] frame, string opcode)
        {
            if (frame == null) return null;
            byte[] marker = Encoding.ASCII.GetBytes(UriPrefix + opcode);

            for (int i = 0; i + marker.Length <= frame.Length; i++)
            {
                bool matches = true;
                for (int j = 0; j < marker.Length; j++)
                {
                    if (frame[i + j] != marker[j]) { matches = false; break; }
                }
                if (!matches) continue;

                // Right behind the type_url comes field 2 of the Any, holding the payload.
                int p = i + marker.Length;
                if (p >= frame.Length || frame[p] != 0x12) return Array.Empty<byte>();

                p++;
                int length = 0, shift = 0;
                while (p < frame.Length)
                {
                    byte b = frame[p++];
                    length |= (b & 0x7F) << shift;
                    if ((b & 0x80) == 0) break;
                    shift += 7;
                }

                if (length < 0 || p + length > frame.Length) return Array.Empty<byte>();
                byte[] payload = new byte[length];
                Array.Copy(frame, p, payload, 0, length);
                return payload;
            }
            return null;
        }

        /// <summary>
        /// Pulls the three-letter opcode out of a wrapped frame, or null if it has no envelope.
        /// </summary>
        public static string? ReadOpcode(byte[] frame)
        {
            if (frame == null || frame.Length == 0) return null;
            byte[] marker = Encoding.ASCII.GetBytes(UriPrefix);
            for (int i = 0; i + marker.Length + 3 <= frame.Length; i++)
            {
                bool matches = true;
                for (int j = 0; j < marker.Length; j++)
                {
                    if (frame[i + j] != marker[j]) { matches = false; break; }
                }
                if (matches)
                {
                    return Encoding.ASCII.GetString(frame, i + marker.Length, 3);
                }
            }
            return null;
        }
    }
}
