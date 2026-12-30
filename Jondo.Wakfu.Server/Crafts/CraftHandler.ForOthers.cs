using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Homes;

namespace Jondo.Wakfu.Server.Crafts;

/// <summary>
/// The tables of a haven bag that is of somebody else. It is its owner who makes things there, so it has to be in: with its level and the
/// recipes it knows, with what the visitor brings, and for what it asks. The visitor has what comes out, and the owner what is learnt with it.
/// </summary>
public sealed partial class CraftHandler
{
    private void AddForOthers(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["CraftFeesRequest"] = (client, body) => AskAsync(client, CraftFeesRequest.Read(body).Fees);
        handlers["PaidMakeRequest"] = (client, body) =>
        {
            PaidMakeRequest asked = PaidMakeRequest.Read(body);
            return MakeAsync(client, new MakeRequest(asked.TableId, asked.Recipe, asked.Times), asked.Fee);
        };
    }

    /// <summary>Whether somebody is in the bag of another, and that one when it is in it too.</summary>
    private (bool IsVisitor, WakfuConnection? Craftsman) HostOf(WakfuConnection client) =>
        client.Character is not { Place: { World: HavenBag.World, Copy: < 0 } place } character || character.Id == -place.Copy ? default
            : (true, population.Everybody().FirstOrDefault(each => each.Character is { } owner && owner.Id == -place.Copy && owner.Place.IsWith(place)));

    /// <summary>What one of a recipe costs somebody at the table of another.</summary>
    private int FeeOf(WakfuConnection craftsman, WakfuConnection client, Recipe recipe) =>
        store.FeesOf(craftsman.Account!.Id).For(recipe.Id, recipe.Level, IsEquipment(recipe), client.Guild.Id != 0 && client.Guild.Id == craftsman.Guild.Id);

    private bool IsEquipment(Recipe recipe) => recipe.Products.Count > 0 && items.Book is { } book
        && book.Items.GetValueOrDefault(recipe.Products[0].Item) is { } made && book.Types.GetValueOrDefault(made.Type)?.IsEquipment == true;

    /// <summary>Somebody says what it asks for its work, and those who are in its bag hear of it.</summary>
    private async Task AskAsync(WakfuConnection client, CraftFees fees)
    {
        if (client is not { Account: { } account, Character: { } character })
            return;
        store.SetFees(account.Id, fees with { Recipes = fees.Recipes.Where(each => _recipes.ContainsKey(each.Key)).ToDictionary() });
        foreach (WakfuConnection guest in population.Everybody().Where(each => HostOf(each).Craftsman == client))
        {
            await LeaveAsync(guest);                     // it had agreed to another price
            await guest.SendAsync(new CraftFeesNow(character.Id, store.FeesOf(account.Id)));
        }

        log($"character {character.Id} asks for {fees.Brackets.Count} brackets and {fees.Recipes.Count} recipes");
    }

    private Dictionary<int, long> ExperienceOf(long account) => new(store.Of(account));

    private ILookup<int, int> LearntBy(long account) => looks.RecipesOf(account).Where(_recipes.ContainsKey).ToLookup(id => _recipes[id].Craft);

    /// <summary>Whoever comes into the bag of another is told what that one can make, and so is whoever was in it when its owner comes.</summary>
    private async Task MeetCraftsmanAsync(WakfuConnection client)
    {
        IEnumerable<WakfuConnection> guests = HostOf(client).IsVisitor ? [client] : population.Everybody().Where(each => HostOf(each).Craftsman == client);
        foreach (WakfuConnection guest in guests)
            if (HostOf(guest).Craftsman is { Account.Id: var account })
                await guest.SendAsync(new CraftsmanHere(account, ExperienceOf(account).ToDictionary(each => each.Key, each => CraftExperience.LevelAt(each.Value)), LearntBy(account), store.FeesOf(account)));
    }

    /// <summary>Why somebody cannot have this made for that price where it is; null when it can. Nobody makes anything for free at the table of another by asking as at its own.</summary>
    private byte? Refusal(WakfuConnection client, Recipe recipe, long? fee, int times, out WakfuConnection? craftsman)
    {
        (bool visits, craftsman) = HostOf(client);
        if (!visits)
            return fee is null ? null : MakingAnswer.NotInABag;
        if (craftsman is null)
            return MakingAnswer.CraftsmanAbsent;
        int now = FeeOf(craftsman, client, recipe);
        if (fee != now)
            return MakingAnswer.Unknown;
        long all = (long)now * times;
        return all > items.Kamas(client.Account!.Id) ? MakingAnswer.NotEnoughKamas : null;
    }

    /// <summary>What the one who has made it for another gets: what is learnt, the word that it is done, and its fee, which the other has paid already.</summary>
    private async Task ServedAsync(WakfuConnection craftsman, WakfuConnection client, Recipe recipe, int times, int good, long paid)
    {
        if (paid > 0)
            await items.PayAsync(craftsman, paid);
        await craftsman.SendAsync(new MadeForAnother(recipe.Craft, recipe.Id, good > 0, (short)(good > 0 ? good : times), client.Character!.Name));
        log($"character {craftsman.Character?.Id} makes {good} of recipe {recipe.Id} for character {client.Character.Id}, for {paid} kamas");
    }
}
