using System;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// An overloaded character cannot run: his client is told by his restrictions, the kur
    /// { f1: character, f2: restrictions } its played-character state handles, with «CannotRun».
    /// </summary>
    /// <remarks>
    /// The local client chooses whether to walk or run from the click, before the movement reply.
    /// The CannotRun restriction makes it walk while overloaded and run again once below capacity.
    /// Sent when the weight crosses the capacity, either way: after every pods refresh (iun) and
    /// every move, only when it changed.
    /// </remarks>
    public static class OverloadRestriction
    {
        /// <summary>
        /// A player's restrictions: every player's, and CannotRun on top when overloaded. The
        /// whole list each time -- the kur that left only the 11 out, to let him run again, changed
        /// nothing, and the actor block's own list, sent on every map, put him back to running.
        /// </summary>
        private static Restriction[] RestrictionsOf(bool overloaded)
            => overloaded ? [Restriction.CannotRun, Restriction.CannotAttackAsMutant] : [Restriction.CannotAttackAsMutant];

        /// <summary>
        /// The same list for the actor block: by his session's weight, the plain list without
        /// one. The block tells him too -- it goes to his own map --, so what it said is what he knows:
        /// left as it was, a map's block let him run again and the next step told him once more, the
        /// actor block with it, mid-walk.
        /// </summary>
        internal static Restriction[] ForActor(long characterId)
        {
            var session = SessionRegistry.FindByCharacter(characterId);
            bool overloaded = session?.State != null && IsOverloaded(session.State);
            if (session?.State != null) session.State.ToldOverloaded = overloaded;
            return RestrictionsOf(overloaded);
        }

        /// <summary>
        /// Tells the client he can or cannot run, when that changed since he was last told. With his
        /// actor block too, unless he is walking: the block carries his cell, and sent mid-walk with
        /// the walk's end in it, his client cancelled the walk and put him back.
        /// </summary>
        public static async Task SyncAsync(GameSession session, bool walking = false)
        {
            if (session?.State == null || !session.HasCharacter) return;
            bool overloaded = IsOverloaded(session.State);
            // In words too, once: the client only paints the bag's bar. Changing a pet that gives strength for a mount is
            // enough to carry too much, and it looked as if mounts could not run.
            if (overloaded && !session.State.KnowsWhyHeWalks)
                await session.SendAsync(Managers.InfoMessages.Notice(CommandTexts.Get(session.State.Language, "pods.tooheavy",
                    ConnectionProtocol.Carried(session.State), ConnectionProtocol.Capacity(session.State))));
            session.State.KnowsWhyHeWalks = overloaded;
            if (overloaded == session.State.ToldOverloaded) return;
            session.State.ToldOverloaded = overloaded;
            await session.SendAsync(new CharacterRestrictionsEvent(session.CharacterId, RestrictionsOf(overloaded)));

            // And his actor block, with the same list: the kur alone set CannotRun but never took it
            // away, and he walked once lighter until the next map's block said otherwise.
            if (!walking && !session.State.IsInFight && DatabaseManager.GetCharacterById(session.CharacterId) is { } character)
                await MapPresenceService.Live.RefreshAsync(session, character, includeMap: false);
            Console.WriteLine($"[Pods] {session.CharacterId} {(overloaded ? "carries too much: cannot run" : "can run again")}.");
        }

        /// <summary>Whether he carries more than he can.</summary>
        public static bool IsOverloaded(SessionState state)
            => ConnectionProtocol.Carried(state) > ConnectionProtocol.Capacity(state);
    }
}
