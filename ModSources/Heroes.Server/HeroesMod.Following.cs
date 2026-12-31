using Jondo.Unity.Launcher;
using Jondo.Unity.ServerMods;

namespace Heroes.Server;

public sealed partial class HeroesMod
{
    /// <summary>Whether the heroes follow: the window's switch, and the chat's <c>.hfollow [on|off]</c> without the client mod.</summary>
    private static void RegisterFollowSwitch(IServerModHost host, ICharacterWorld world, HeroGroups groups)
    {
        host.RegisterAuthenticatedControlRoute(Path("follow"), request =>
        {
            var master = world.FindSelectedSession(request.AccountId);
            if (master == null) return Error("world");
            using var turn = master.EnterTurnAsync().GetAwaiter().GetResult();
            string result = groups.SetFollowAsync(master, Number(request.Body, "on") != 0).GetAwaiter().GetResult();
            return result == "ok" ? Reply(200, new { followsMaster = groups.Follows(master.AccountId) })
                : result == "storage" ? Reply(500, new { error = result }) : Error(result);
        });

        host.RegisterCommand(".hfollow", Roles.Jugador, request =>
        {
            // The packet that carries the command holds the turn already.
            var master = world.FindSelectedSession(request.AccountId);
            if (master == null) return null;
            string asked = request.Arguments.Trim().ToLowerInvariant();
            if (asked is not ("on" or "off"))
                return HeroQuestTexts.Get(request.Language, groups.Follows(request.AccountId) ? "hero.follow.ison" : "hero.follow.isoff");
            return groups.SetFollowAsync(master, asked == "on").GetAwaiter().GetResult() switch
            {
                "ok" => HeroQuestTexts.Get(request.Language, "hero.follow." + asked),
                "storage" => HeroQuestTexts.Get(request.Language, "hero.follow.storage"),
                _ => null,
            };
        });
    }
}
