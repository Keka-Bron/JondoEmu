using System;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Emotes;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// Emotes and smileys: what a character can play, playing it for the whole map, and learning
    /// new ones.
    /// </summary>
    /// <remarks>
    /// Measured on the four captures of the <c>Emotes</c> folder. The client asks with <c>khl</c>
    /// and the server answers the whole map with <c>khh</c> — or does not answer at all: every
    /// refusal in the captures is silence, whether the player is on a mount (208, "Reunificación
    /// de los seis dofus", allowOnMount 0) or asks again too soon after the last one.
    ///
    /// Sitting is emote 1 and goes the same way, "AnimEmoteSit". The captures send nothing else
    /// for it — no regeneration message follows it — so nothing else is sent here.
    /// </remarks>
    public static class Emotes
    {
        private static volatile EmoteCatalogue? _book;
        private static readonly object _loadLock = new object();
        private static readonly EmoteOwnershipService Ownership = new(new OwnershipBackend());

        /// <summary>Reads the emote table. Once, at startup.</summary>
        public static void Load()
        {
            if (_book != null) return;
            lock (_loadLock)
            {
                if (_book != null) return;
                var book = new EmoteCatalogue(Console.WriteLine);
                _book = book;
                if (book.Ready) Console.WriteLine($"[Attitudes] {book.Count} attitudes in the catalogue.");
            }
        }

        /// <summary>
        /// Puts this character's emotes on: the starting four and whatever was learned -- and, for a
        /// character of an administrator's account, every attitude of the game, by the server owner's
        /// rule. The role is read from the database, as for the administration spells
        /// (<see cref="AdminSpells"/>), never from anything the client sends.
        /// </summary>
        public static void LoadFrom(long characterId)
        {
            var owned = EmoteOwnershipService.Owned(DatabaseManager.LoadEmotes(characterId),
                _book != null && AdminSpells.Para(SessionContext.Current.AccountId) ? _book.Ids : Array.Empty<int>());

            var state = SessionContext.State;
            state.Emotes = owned;
            state.LastEmoteUtc = DateTime.MinValue;
            state.LastSmileyUtc = DateTime.MinValue;
            state.MoodSmileyId = 0;
        }

        /// <summary>
        /// The character's emotes (khn), in place of the list the replayed block used to carry —
        /// the recorded account's 47.
        /// </summary>
        public static Task SendListAsync(GameSession session) => EmoteOwnershipService.SendSnapshotAsync(session);

        /// <summary>Whether that emote is an aura, worn rather than played.</summary>
        public static bool IsAura(int emoteId) => _book?.Of(emoteId)?.Aura == true;

        /// <summary>
        /// The player asks to play an emote (khl). Played for everybody on the map, or refused in
        /// silence, as the real server does.
        /// </summary>
        public static async Task PlayAsync(GameSession owner, EmotePlayRequest request)
        {
            var (emoteId, automatic) = request;
            var state = owner.State;
            if (state.IsInFight) return;

            var emote = _book?.Of(emoteId);

            // An aura is not played but shown: «Activar mi aura». Clicked in the attitudes, the real
            // server redraws the character with it -- jsn with the aura's option f5 { f1 { f1 aura } }
            // and its subentity, «utilizar aura de septango-luego cancelarla caminando un paso» --
            // and takes it off with the next step. The client's own khl, f2 set, is the main aura
            // (the one lym told it) asked for when the character faces the screen, «Activer
            // automatiquement mon aura de face»: seen in game, it shows only once the character is
            // redrawn with it, as a clicked one. Any other aura it names is not shown.
            if (emote?.Aura == true)
            {
                if (!state.Emotes.Contains(emoteId)) return;
                if (automatic && emoteId != Wardrobe.AuraOf(state.CharacterId)) return;
                Wardrobe.Show(state.CharacterId, emoteId);
                await Handlers.SlotLookHandler.RedrawAsync(owner);
                Program.LogDebug($"[Attitudes] {state.CharacterName} shows aura {emoteId}.");
                return;
            }
            bool mounted = Mounts.Ridden(owner) != null;
            var now = DateTime.UtcNow;

            var refusal = EmoteRules.Check(emote, state.Emotes.Contains(emoteId), mounted, now, state.LastEmoteUtc);
            if (refusal != EmoteRefusal.None)
            {
                Program.LogDebug($"[Attitudes] {state.CharacterName} cannot do {emoteId}: {refusal}.");
                return;
            }

            state.LastEmoteUtc = now;
            state.LastCacaoEmote = state.MapId == FleasterCacao.MarmotMap
                ? (emoteId, state.CellId, state.Orientation) : null;
            var played = new EmotePlayEvent(state.CharacterId, emoteId, checked((int)owner.AccountId), emote!.Anim);

            // To the whole map, the player included: the captures send the khh back to whoever
            // asked, and that is what makes their own character move.
            await SessionRegistry.SendToAsync(owner.Map.Recipients(fightId: 0), played);
            await Quests.OnEmoteAsync(owner, state.MapId, emoteId);
        }

        /// <summary>
        /// A smiley over the head (hov), for everybody on the map. The same silence as the emotes
        /// when asked again too soon: the capture answers one hov in two when they come in pairs.
        /// </summary>
        public static async Task SmileyAsync(GameSession owner, SmileyRequest request)
        {
            var state = owner.State;
            int smileyId = request.SmileyId;
            if (smileyId <= 0) return;

            var now = DateTime.UtcNow;
            if (state.LastSmileyUtc != DateTime.MinValue
                && (now - state.LastSmileyUtc).TotalMilliseconds < EmoteRules.MinimumGapMs)
            {
                return;
            }

            state.LastSmileyUtc = now;
            await SessionRegistry.SendToAsync(owner.Map.Recipients(fightId: state.IsInFight ? state.FightId : 0),
                new SmileyEvent(null, state.CharacterId, owner.AccountId, smileyId));
        }

        /// <summary>The mood smiley (hor), set or cleared, confirmed with hns as the capture does.</summary>
        public static async Task MoodAsync(GameSession owner, SetMoodRequest request)
        {
            int smileyId = Math.Max(0, request.SmileyId);
            bool changed = owner.State.MoodSmileyId != smileyId;
            owner.State.MoodSmileyId = smileyId;
            await owner.SendAsync(new SetMoodEvent(SetMoodResult.Ok, smileyId));
            if (!changed || !Jondo.Unity.Protocol.Game.Wire.GameCodec.JondoVersion.StartsWith("3.6.", StringComparison.Ordinal)) return;

            // The same mood appears in the list of mutual friends, even without a guild.
            await FriendListService.Live.AnnouncePresenceAsync(owner.AccountId);

            // Changing mood updates the roster, without sending a connection notification.
            var guild = GuildStore.GuildOf(owner.CharacterId);
            if (guild == null) return;
            var member = GuildStore.Members(guild.Id).Find(m => m.CharacterId == owner.CharacterId);
            if (member == null) return;
            var character = DatabaseManager.GetCharacterById(owner.CharacterId);
            if (character != null)
                await Handlers.GuildHandler.TellEveryoneAsync(guild, GuildRosterMessages.Live.Update(member, character));
        }

        /// <summary>
        /// A new emote for this character: kept, and announced with khi. Returns false when it was
        /// already known or does not exist.
        /// </summary>
        public static Task<bool> LearnAsync(GameSession session, int emoteId) => Ownership.LearnAsync(session, emoteId);

        private sealed class OwnershipBackend : IEmoteOwnershipBackend
        {
            public bool Exists(int emoteId) => _book?.Of(emoteId) != null;
            public void Save(long characterId, int emoteId) => DatabaseManager.SaveEmote(characterId, emoteId);
        }
    }
}
