using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Homes;
using Jondo.Wakfu.Server.Ladders;
using Jondo.Wakfu.Server.Pets;

namespace Jondo.Wakfu.Server;

/// <summary>A player plays one of its heroes from now on, and the one it was playing goes along as a hero.</summary>
public sealed partial class WakfuServer
{
    private void AddHeroes(IWakfuCharacters characters, PetHandler pets, LadderHandler ladders)
    {
        _handlers["HeroLeadRequest"] = async (client, body) =>
        {
            long id = body.Long();
            if (client.Changes)
                client.AsksAgain = true;
            else if (client.Character is { } last)
            {
                WakfuCharacter? hero = _heroes.With(client).FirstOrDefault(each => each.Id == id);
                int error = hero is null ? HeroLeadAnswer.AlreadyLeads : ErrorOf(client, last);     // what the client says too of one that is not with it
                if (error == HeroLeadAnswer.Ok)
                    await LeadAsync(client, hero!, characters, pets);
                await client.SendAsync(new HeroLeadAnswer(error, id));
            }
        };

        // The client asks for it as soon as it has the new one on screen, and never else.
        WakfuHandler challenge = _handlers["ChallengeRequest"];
        _handlers["ChallengeRequest"] = async (client, body) =>
        {
            await challenge(client, body);
            if (client.Changes)
                await LedAsync(client, pets, ladders);
        };
    }

    /// <summary>Why a player cannot change now of character, by the numbers of <see cref="HeroLeadAnswer"/>.</summary>
    private int ErrorOf(WakfuConnection client, WakfuCharacter last) =>
        _fights.IsFighting(client) || _fights.IsWatching(client) ? HeroLeadAnswer.InFight
        : _deaths.IsDead(client) ? HeroLeadAnswer.Dead
        : last.Place.World == HavenBag.World ? HeroLeadAnswer.InHavenBag
        : client.Run is not null || last.Place.Copy != 0 || HavenWorld.GuildOf(last.Place.World) is not null ? HeroLeadAnswer.WrongPlace : HeroLeadAnswer.Ok;

    /// <summary>Ends whatever the last one was doing, and puts the hero in its place.</summary>
    private async Task LeadAsync(WakfuConnection client, WakfuCharacter hero, IWakfuCharacters characters, PetHandler pets)
    {
        await _looks.StopEmoteAsync(client);
        await _crafts.LeaveAsync(client);
        await _machines.StandAsync(client);
        await _exchanges.LeaveAsync(client);
        await pets.GetOffAsync(client);
        await _states.TakeAsync(client, [.. client.States.Keys]);
        await _guilds.LeaveAsync(client);
        await _friends.LeaveAsync(client);
        _guildChests.Close(client);
        _fights.ForgetQuestions(client);
        _quests.Forget(client);
        _residents.Forget(client);
        IReadOnlyList<WorldElement> secrets = _scenery.SecretsOf(client);
        if (secrets.Count > 0)
            await client.SendAsync(new ElementsGone([.. secrets.Select(each => each.Id)]));

        WakfuCharacter last = client.Character!;
        characters.Save(last);
        hero = hero with { Place = last.Place, Direction = last.Direction, IsNew = false };
        characters.Save(hero);
        client.Changes = true;
        await _population.ChangeAsync(client, _world.Becoming(client, hero, _guilds.Of(hero.Id)?.Mark ?? GuildMark.None));
        await _manners.ArriveAsync(client);
        await _guilds.GiveAsync(client);                 // the screen of its client stays dark until it hears of it
        await _parties.ChangeAsync(client, hero.Id, last.Id, _heroes.SheetOf(last));
        _log($"character {hero.Id} leads instead of {last.Id}");
    }

    /// <summary>The client of a player has the new one on screen: whatever is told of the one on screen is told now.</summary>
    private async Task LedAsync(WakfuConnection client, PetHandler pets, LadderHandler ladders)
    {
        client.Changes = false;
        if (client.AsksAgain)
        {
            client.AsksAgain = false;                    // it has noted the other one as its leader: this puts it right
            await client.SendAsync(new HeroLeadAnswer(HeroLeadAnswer.AlreadyLeads, client.Character!.Id));
            await _guilds.GiveAsync(client);
        }

        await _companions.ArriveAsync(client);
        await ladders.ArriveAsync(client);
        await _scenery.RevealAsync(client, _scenery.SecretsOf(client));
        await _scenery.RefreshAsync(client);
        await _guilds.ShowMemberAsync(client);
        await _friends.ShowAsync(client);
        await _residents.WelcomeAsync(client);
        await _quests.ArrivedAsync(client);
        await _ecosystems.LookAsync(client);
        await pets.ArriveAsync(client);
        await pets.RideAgainAsync(client);
    }
}
