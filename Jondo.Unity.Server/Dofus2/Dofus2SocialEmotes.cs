using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>The emotes a character has and holds, the life it gets back meanwhile, and the way it faces.</summary>
internal sealed partial class Dofus2Social
{
    /// <summary>Sitting and lying down: the emotes life comes back faster with.</summary>
    private static readonly HashSet<int> Restful = [1, 19];

    /// <summary>The aura of power, which the client's options say comes at level 100.</summary>
    private const int PowerAura = 22, PowerAuraLevel = 100;

    /// <summary>The level the aura of power grows at, and the hook of the look the client keeps an aura on (its HOOK_POINT_CATEGORY_BASE_FOREGROUND).</summary>
    private const int GreatAuraLevel = 200, InFront = 6, FacingDown = 2;

    /// <summary>What each aura is drawn with: the client's sprites. Its emote has no animation of its own, the look brings it.</summary>
    private static uint AuraBones(Dofus2Player player, int aura) => aura switch
    {
        PowerAura => player.Level >= GreatAuraLevel ? 170u : 169u,
        23 => 171,
        40 => 1465,
        55 => 1501,
        _ => 0,
    };

    /// <summary>A character's look with the aura it shows. Nothing of it goes into a fight.</summary>
    internal static EntityLook WithAura(Dofus2Player player, EntityLook look)
    {
        if (player.Fight is null && AuraBones(player, Of(player).Aura) is > 0 and var bones)
            look.Subentities.Add(new SubEntity { BindingPointCategory = InFront, SubEntityLook = new EntityLook { BonesId = bones, Scales = [100] } });
        return look;
    }

    /// <summary>The aura goes out with a step, another emote or a turn: the client only shows its own facing the screen.</summary>
    private static async Task EndAuraAsync(Dofus2Player player)
    {
        if (Of(player).Aura == 0) return;
        Of(player).Aura = 0;
        await Dofus2World.ShowLookAsync(player);
    }

    /// <summary>
    /// The emotes of a character that this client knows: those everybody starts with, the learned ones, the aura of
    /// its level, and all of them for the staff's accounts that have everything.
    /// </summary>
    internal static List<int> EmotesOf(Dofus2Player player)
    {
        var owned = EmoteOwnershipService.Owned(DatabaseManager.LoadEmotes(player.Character.Id),
            AdminSpells.Para(player.Connection.AccountId) ? _emoticons.Values.Where(e => e.Drawn).Select(e => e.Id) : []);
        if (player.Level >= PowerAuraLevel) owned.Add(PowerAura);
        return owned.Where(_emoticons.ContainsKey).Order().ToList();
    }

    /// <summary>A scroll, a quest or a level teaches an emote; false when it is known already or does not exist.</summary>
    internal static async Task<bool> LearnEmoteAsync(Dofus2Player player, int emote)
    {
        if (!_emoticons.ContainsKey(emote) || EmotesOf(player).Contains(emote)) return false;
        DatabaseManager.SaveEmote(player.Character.Id, emote);
        await player.Connection.SendAsync(new EmoteAddMessage { EmoteId = (uint)emote });
        return true;
    }

    /// <summary>Reaching the level of the aura shows it in the emote list at once.</summary>
    private static async Task TeachAuraAsync(Dofus2Player player)
    {
        if (player.Level >= PowerAuraLevel && !DatabaseManager.LoadEmotes(player.Character.Id).Contains(PowerAura) && _emoticons.ContainsKey(PowerAura))
        {
            DatabaseManager.SaveEmote(player.Character.Id, PowerAura);
            await player.Connection.SendAsync(new EmoteAddMessage { EmoteId = PowerAura });
        }
    }

    /// <summary>
    /// Plays an emote for everybody on the map. One that holds stays until the character walks, plays another or asks
    /// for the same again, which is how one gets up; the auras, which the client asks for by itself, only start anew.
    /// </summary>
    private static async Task PlayEmoteAsync(Dofus2Player player, int id)
    {
        var presence = Of(player);
        var now = DateTime.UtcNow;
        var emote = _emoticons.GetValueOrDefault(id);
        bool standsUp = emote is { Aura: false, Holds: true } && presence.Emote == id;
        // The client asks for its aura by itself when a walk ends, also the one that ran into a fight: no error line for that.
        if (emote is { Aura: true } && player.Fight is not null) return;
        if (emote is null || player.Fight is not null || !player.InWorld || !EmotesOf(player).Contains(id)
            || (!emote.Aura && !standsUp && (now - presence.LastEmote).TotalMilliseconds < Unity.World.Emotes.EmoteRules.MinimumGapMs))
        {
            await player.Connection.SendAsync(new EmotePlayErrorMessage { EmoteId = id });
            return;
        }
        if (!emote.Aura) presence.LastEmote = now;
        presence.Emote = emote.Holds && !standsUp ? id : 0;
        presence.EmoteSince = new DateTimeOffset(now).ToUnixTimeMilliseconds();
        // One aura straight over another left the client's character frozen halfway in the gesture: the old one goes first.
        if (emote.Aura && presence.Aura != id) await EndAuraAsync(player);
        await Dofus2World.BroadcastAsync(player.MapId, new EmotePlayMessage
        {
            EmoteId = standsUp ? 0 : (uint)id, EmoteStartTime = presence.EmoteSince, ActorId = player.ActorId, AccountId = (int)player.Connection.AccountId,
        });
        await RestAsync(player);
        if (emote.Aura)
        {
            presence.Aura = id;
            await Dofus2World.ShowLookAsync(player);
        }
        else await EndAuraAsync(player);
        if (!standsUp) await Dofus2MountCalls.PlayedAsync(player, id, Random.Shared);
    }

    /// <summary>A step ends the emote held.</summary>
    internal static async Task WalkedAsync(Dofus2Player player)
    {
        await EndAuraAsync(player);
        if (Of(player).Emote == 0) return;
        Of(player).Emote = 0;
        await RestAsync(player);
    }

    public void Dress(Dofus2Player player, GameRolePlayCharacterInformations actor)
    {
        if (Of(player) is not { Emote: > 0 } presence) return;
        actor.HumanoidInfo.EmoteId = presence.Emote;
        actor.HumanoidInfo.EmoteStartTime = presence.EmoteSince;
    }

    private static async Task TurnAsync(Dofus2Player player, int direction)
    {
        if (player.Fight is not null || !player.InWorld || direction is < 0 or > 7) return;
        player.Direction = direction;
        await Dofus2World.BroadcastAsync(player.MapId, new GameMapChangeOrientationMessage
        {
            Orientation = new ActorOrientation { Id = player.ActorId, Direction = (uint)direction },
        });
        if (direction != FacingDown) await EndAuraAsync(player);
    }

    /// <summary>
    /// Brings the life that comes back in line with what the character is doing. The client counts by itself between
    /// the two messages, and never drops a count begun before: each one is ended before the next.
    /// </summary>
    internal static async Task RestAsync(Dofus2Player player)
    {
        int ceiling = player.MaxLife;
        int rate = player.Fight is not null || !player.InWorld || player.Life >= ceiling ? 0
            : Restful.Contains(Of(player).Emote) ? Dofus2Rest.Sitting : Dofus2Rest.Standing;
        if (rate == player.Rest.Rate && (rate == 0 ? !player.Rest.Told : player.Rest.Ceiling == ceiling)) return;
        await EndRestAsync(player);
        if (rate > 0)
        {
            player.Rest.Begin(rate, ceiling);
            await player.Connection.SendAsync(new LifePointsRegenBeginMessage { RegenRate = (uint)rate });
        }
        await Dofus2Parties.ShowLifeAsync(player);
    }

    private static async Task EndRestAsync(Dofus2Player player)
    {
        if (!player.Rest.Told) return;
        int gained = player.Rest.End();
        await player.Connection.SendAsync(new LifePointsRegenEndMessage
        {
            LifePoints = (uint)Math.Max(0, player.Life), MaxLifePoints = (uint)player.MaxLife, LifePointsGained = (uint)gained,
        });
    }
}
