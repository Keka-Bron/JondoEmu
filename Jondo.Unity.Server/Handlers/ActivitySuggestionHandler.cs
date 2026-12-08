using System;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// The guidebook's «Sugerencias» tab (<see cref="ActivitySuggestions"/>): hmo asks for cards,
    /// hmn answers them, hmp locks or frees one.
    /// </summary>
    public static class ActivitySuggestionHandler
    {
        public static async Task SuggestAsync(GameSession session, ActivitySuggestionsRequest request)
        {
            var locked = ActivitySuggestions.LockedBy(session.CharacterId);
            var drawn = ActivitySuggestions.Draw(request.MinLevel, request.MaxLevel, request.ActivityCategoryId,
                                                 request.AreaId, request.CardsNumber > 0 ? request.CardsNumber : 50, locked,
                                                 map => Interactives.AreaOfSubArea(DatabaseManager.SubAreaOfMap(map)),
                                                 DateTimeOffset.UtcNow, Random.Shared);
            await session.SendAsync(new ActivitySuggestionsEvent(locked.ToArray(), drawn.ToArray()));
        }

        public static void Toggle(GameSession session, int activity)
        {
            if (activity != 0) ActivitySuggestions.SetLocked(session.CharacterId, activity,
                !ActivitySuggestions.LockedBy(session.CharacterId).Contains(activity));
        }
    }
}
