using System.Globalization;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Quests;

/// <summary>The things of the world one looks into, opens or sets going: what they give and the goals of quests they are for.</summary>
public sealed class DeviceHandler(QuestHandler quests, ItemHandler items, Travels travels, WorldEntry worlds, Action<string> log)
{
    private IReadOnlyDictionary<int, Activable> _activables = new Dictionary<int, Activable>();
    private IReadOnlyDictionary<int, LootList> _loot = new Dictionary<int, LootList>();

    /// <summary>What is looked into with a window of its own: who is told that a player opens it, or closes it.</summary>
    public Dictionary<ElementKind, Func<WakfuConnection, bool, Task>> Browsed { get; } = [];

    /// <summary>What builds a bridge of a ranch.</summary>
    public Func<WakfuConnection, int, Task> BridgeAsync { get; set; } = (_, _) => Task.CompletedTask;

    /// <summary>Null outside a rift. Collect the entry fee only once the fight can start.</summary>
    public Func<WakfuConnection, Func<Task<bool>>, Task<bool?>> RiftBegins { get; set; } = (_, _) => Task.FromResult<bool?>(null);

    /// <summary>What its owner does with the furniture it has put; false for all the others.</summary>
    public Func<WakfuConnection, long, int, Task<bool>> Furniture { get; set; } = (_, _, _) => Task.FromResult(false);

    /// <summary>Those that work by themselves; false for all the others.</summary>
    public Func<WakfuConnection, WorldElement, int, Task<bool>> Machines { get; set; } = (_, _, _) => Task.FromResult(false);

    /// <summary>Begins a fight against those that keep something, and tells whether it was won.</summary>
    internal Func<WakfuConnection, IReadOnlyList<int>, Fights.Ordeal, Func<WakfuConnection, bool, Task>, Task> MeetAsync { get; set; }
        = (_, _, _, _) => Task.CompletedTask;

    public void UseClient(string folder) => (_activables, _loot) = (Activable.All(folder), LootList.All(folder));

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["QuestTakeRequest"] = (client, body) =>
        {
            QuestTakeRequest asked = QuestTakeRequest.Read(body);
            return quests.IsShared(client, asked) ? quests.AnswerAsync(client, asked) : asked.Takes ? TakeAsync(client, asked.Quest) : Task.CompletedTask;
        };
        handlers["ElementActionRequest"] = (client, body) => ActAsync(client, ElementActionRequest.Read(body));
    }

    /// <summary>A soul is linked to a phoenix.</summary>
    public Func<WakfuConnection, WorldElement, Task> LinkAsync { get; set; } = (_, _) => Task.CompletedTask;

    /// <summary>Told of what somebody has done with something, by the number of the action.</summary>
    public Func<WakfuConnection, WorldElement, int, Task> Did { get; set; } = (_, _, _) => Task.CompletedTask;

    /// <summary>Whether something is there to be used by now.</summary>
    public Func<WakfuConnection, WorldElement, bool> Works { get; set; } = (_, _) => true;

    /// <summary>Does what a quest has for something of the world; false when none has anything.</summary>
    public Func<WakfuConnection, long, int, Task<bool>> Story { get; set; } = (_, _, _) => Task.FromResult(false);

    private async Task ActAsync(WakfuConnection client, ElementActionRequest asked)
    {
        const int uses = 0, opens = 12, closes = 13, reads = 28;
        if (await Furniture(client, asked.ElementId, asked.Action) || travels.AtHand(client, asked.ElementId) is not null && await Story(client, asked.ElementId, asked.Action))
            return;
        if (asked.Action == uses && travels.AtHand(client, asked.ElementId) is { Kind: ElementKind.Phoenix } phoenix)
            await LinkAsync(client, phoenix);
        else if (asked.Action is uses or opens or closes or reads && travels.AtHand(client, asked.ElementId) is { } looked && Browsed.TryGetValue(looked.Kind, out var browsed))
            await browsed(client, asked.Action != closes);
        else if (asked.Action == reads && travels.AtHand(client, asked.ElementId) is { Kind: ElementKind.PictureBoard } board)
            await quests.UsedAsync(client, board.Id);    // its client shows what is on it by itself
        else if (travels.AtHand(client, asked.ElementId) is { } machine && await Machines(client, machine, asked.Action))
            await quests.UsedAsync(client, machine.Id);
        else if (travels.AtHand(client, asked.ElementId) is { Kind: ElementKind.Activable } element && ActionsOf(element) is { } actions && Works(client, element))
        {
            if (await UseAsync(client, element.Id, actions.FirstOrDefault(action => action.Id == ActionOf(element, asked.Action) && GroupsFor(client, action).Any()) ?? actions.FirstOrDefault(action => GroupsFor(client, action).Any())) is { } done)
                await Did(client, element, done.Id);
            await quests.UsedAsync(client, element.Id);
        }
    }

    /// <summary>Takes one of the contracts of a board that is at hand.</summary>
    private async Task TakeAsync(WakfuConnection client, int quest)
    {
        if (quests.Book?.Quests.GetValueOrDefault(quest) is not { } wanted || client.Character is not { } character)
            return;
        ActivableGroup[] near = [.. travels.Near(client).Where(element => element.Kind == ElementKind.Activable).SelectMany(element => ActionsOf(element) ?? []).SelectMany(action => action.Groups)];
        bool IsOffered(PlayerQuestions questions) => near
            .Where(group => questions.Holds(group.When)).SelectMany(group => group.Steps).Any(step => step is { Effect: ActivableEffect.Contracts, Parameters: [var category, ..] }
                && int.TryParse(category, out int number) && number == wanted.Category && questions.Holds(step.When));
        if (!await quests.TakeAsync(client, wanted, IsOffered))
            log($"character {character.Id} asks for quest {quest}, which no board at hand has for it");
    }

    /// <summary>
    /// Which action of something is asked for, by its number in the table. The client says the number of the group it has drawn of it, counting
    /// those of all the actions one after another (bDL.dUl, bcM.a and cXu.eYe of the client): "Consult", the second thing to do with the altar of a
    /// rift, is 1. Its words for "activate" (QY.bkr), 31 and on for the second action and the rest, are taken too.
    /// </summary>
    internal int ActionOf(WorldElement element, int asked)
    {
        const int second = 31;
        if (element.Kind != ElementKind.Activable || ActionsOf(element) is not { } actions || asked < 0)
            return asked;
        if (asked >= second)
            return asked - second + 1 < actions.Count ? actions[asked - second + 1].Id : asked;
        int group = asked;
        foreach (ActivableAction action in actions)
        {
            if (group < action.Groups.Count)
                return action.Id;
            group -= action.Groups.Count;
        }

        return asked;
    }

    private IReadOnlyList<ActivableAction>? ActionsOf(WorldElement element) =>
        int.TryParse(element.Parameter, out int id) ? _activables.GetValueOrDefault(id)?.Actions : null;

    private IEnumerable<ActivableGroup> GroupsFor(WakfuConnection client, ActivableAction action) =>
        quests.QuestionsOf(client) is { } questions ? action.Groups.Where(group => questions.Holds(group.When) && (group.Steps.Count == 0 || group.Steps.Any(step => questions.Holds(step.When)))) : [];

    /// <returns>What has been done; null when it could not be.</returns>
    private async Task<ActivableAction?> UseAsync(WakfuConnection client, long elementId, ActivableAction? action)
    {
        if (action is null || client is not { Character: { } character, Belongings: { } belongings, Account: { } account } || quests.QuestionsOf(client) is not { } questions
            || GroupsFor(client, action).ToList() is not { Count: > 0 } groups)
            return null;
        int quantity = Math.Max(1, action.Quantity);
        if ((action.Item != 0 && belongings.Count(action.Item) < quantity) || items.Kamas(account.Id) < action.Kamas)
        {
            log($"character {character.Id} lacks what action {action.Id} asks for");
            return null;
        }

        async Task<bool> Pay()
        {
            if (action is { Item: not 0, TakesItem: true } && !await items.TakeAsync(client, action.Item, quantity))
                return false;
            if (action.Kamas > 0)
                await items.PayAsync(client, -action.Kamas);
            return true;
        }

        if (groups is [{ Steps: [{ Effect: ActivableEffect.Script, Parameters.Count: 0 }] }]
            && await RiftBegins(client, Pay) is bool started)
            return started ? action : null;
        if (!await Pay())
            return null;

        double drawn = Random.Shared.NextDouble() * groups.Sum(group => group.Weight);
        ActivableGroup chosen = groups.FirstOrDefault(group => (drawn -= group.Weight) <= 0) ?? groups[^1];
        log($"character {character.Id} does action {action.Id}");
        // A shared action has one visual effect and one price. The conditions of its quests are looked at
        // for each character apart: the leader may have done before what a hero has still to do.
        var steps = chosen.Steps.Where(step => questions.Holds(step.When)).ToList();
        var ofHeroes = quests.AskHeroes(client, own => own.Holds(chosen.When) ? chosen.Steps.Where(step => own.Holds(step.When)).ToList() : []);
        // Picking up the guarded shipments and searching the cult's caches both
        // play an animation before starting combat. Do not treat it as success.
        if (ofHeroes.Values.Prepend(steps).FirstOrDefault(own => own.Any(IsGuarded)) is { } keen)
        {
            ActivableStep ambush = keen.First(IsGuarded);
            if (ambush.Id == 1459 && !questions.Holds("IsAchievementObjectiveComplete(4274)")
                && !quests.AskHeroes(client, own => own.Holds("IsAchievementObjectiveComplete(4274)")).Values.Any(ready => ready))
                return null;
            foreach (var animation in keen.Where(step => step.Effect == ActivableEffect.Script))
                await client.SendAsync(new ElementScript(elementId, animation.Id, character.Id));
            await MeetAsync(client, Guards(ambush), default, (fighter, won) => won ? quests.DoneAsync(fighter, GuardedGoals(ambush)) : Task.CompletedTask);
            return action;
        }

        // The treasures of the world: to open one is to find it, and that is its achievement.
        if (quests.Book?.Quests.GetValueOrDefault(chosen.Treasure) is { Goals: [var found] })
        {
            foreach (ActivableStep step in steps)
                await client.SendAsync(new ElementScript(elementId, step.Id));
            await quests.DoneAsync(client, [found.Id], who => (who == character.Id ? steps : ofHeroes.GetValueOrDefault(who))?.Any(step => step.Asks is { Achievement: > 0, Done: false }) == true);
            return action;
        }

        foreach (ActivableStep step in chosen.Steps)
        {
            bool Counts(long who) => (who == character.Id ? steps : ofHeroes.GetValueOrDefault(who))?.Contains(step) == true;
            if (character.Place.World == 1001 && step.Id is >= 2416 and <= 2425)
            {
                if (!steps.Contains(step))
                    continue;
                DigSite site = client.DigSite ??= new();
                if (step.Id == 2416)
                {
                    if (site.Identify(elementId))
                        await quests.DoneAsync(client, [5331], Counts);
                }
                else if (step.Id == 2417 && elementId == 25491)
                {
                    site.PickUp(ofHeroes.Keys.Where(Counts).Append(character.Id));
                    await StaffCommands.SayAsync(client, Texts.CarryRelic(client.Language));
                }
                else if (DigSite.Chapter(elementId) is > 0 and var chapter && (step.Id >= 2422 || site.Read(chapter)))
                {
                    await client.SendAsync(new ElementScript(elementId, 2421 + chapter));
                    if (chapter == 4 && step.Id < 2422)
                        await quests.DoneAsync(client, [5330], Counts);
                }
                continue;
            }
            // The three Dathura flowers give personal quest items. Apply the same eligibility
            // to both the tear and its objective, even if the leader picked this flower before.
            if (step is { Effect: ActivableEffect.Item, Id: >= 2820 and <= 2822 } && Number(step, 0) == 21602)
            {
                foreach (long hero in ofHeroes.Keys.Where(Counts))
                    await items.GiveToAsync(client, hero, 21602, 1);
                if (Counts(character.Id))
                    await items.GiveAsync(client, 21602, 1);
                await quests.DoneAsync(client, step.Goals, Counts);
                continue;
            }
            if (steps.Contains(step))
                await StepAsync(client, elementId, step);
            if (step.Effect == ActivableEffect.Quest)
                await quests.StartAsync(client, Number(step, 0), Counts);
            // Waiting at the campfire starts an ambush. Only a victory can complete the watch.
            else if (step.Effect == ActivableEffect.Script && step.Id != 2411 && !IsInspectionFallback(step.Id))
                await quests.DoneAsync(client, step.Id == 474 && elementId == 20428 ? [3107] : step.Goals, Counts);
        }

        return action;
    }

    /// <summary>The goals that are done by winning the fight of a step. The nest and the rat cache name the quest but omit its objective.</summary>
    internal static IEnumerable<int> GuardedGoals(ActivableStep step) => !IsGuarded(step) ? [] : step.Id switch { 1458 => [4682], 1459 => [4275], 1569 => [4235], _ => step.Goals };

    private static bool IsGuarded(ActivableStep step) => step is { Effect: ActivableEffect.Script, Id: 1459 or 2793 }
        || step.Effect == ActivableEffect.Scenario && Guards(step).Count > 0;

    // The scenario identifies the fight. Compositions are based on the
    // corresponding Astrub overworld and sewer contract families.
    private static IReadOnlyList<int> Guards(ActivableStep step) => step.Parameters switch
    {
        // Wild Beach cave, abandoned shell. The client script names the goal but not the three guards.
        [] when step.Id == 2793 => [4237, 4238, 4239],
        // The equipment crate in the Mercenaries' Reserve runs a script instead of a scenario.
        [] when step.Id == 1459 => [2601, 2601],
        // The southern Kelba shipment is guarded by immature Raskaws.
        ["1968"] when step.Id == 2235 => [3599, 3600, 3601],
        ["1737"] => [3262, 3265],
        ["1738"] => [3261, 3264],
        ["1739"] => [3263, 3266],
        ["1743"] when step.Id == 1569 => [3277, 3278, 3278],
        ["1749"] => [3285],
        ["1751"] => [3286],
        ["1753"] => [3287],
        ["1764"] => [3289],
        ["1766"] => [3290],
        ["1768"] => [3291],
        ["1726"] when step.Id == 1458 => [3253, 3254, 3255],
        _ => []
    };

    // These scripts show the negative response, whose inverted criterion also
    // mentions the objective. It must never count as a successful inspection.
    private static bool IsInspectionFallback(int id) => id is >= 2638 and <= 2641;

    /// <summary>The script that opens the window of the orchestrion of the haven bags.</summary>
    private const int Orchestrion = 3241;

    /// <summary>
    /// What only opens a page to read, by a script of the client that waits for the server to ask for it (genericIEActions, UI.displayBackground):
    /// the rules of each rift, which "Consult" shows on its altar, and the boards and books of the world.
    /// </summary>
    internal static bool IsPage(int step) => step is 3294 or 3302 or 3303 or 3304 or 3314 or 3315 or 3347 or 3297 or 3300 or 3346
        or 105 or 267 or 287 or 288 or 297 or (>= 321 and <= 324) or 394 or 401 or 410 or 411
        or 3307 or 3334 or 3336 or 3337 or 3338 or 3340 or 3343 or 3379 or 3405 or 3411 or 3440 or 3515 or 3660;

    /// <summary>The bubble of who has no key for one of the hard rifts.</summary>
    internal static bool IsLackOfKey(int step) => step is 3295 or 3298 or 3344;

    private static int Number(ActivableStep step, int at) =>
        at < step.Parameters.Count && double.TryParse(step.Parameters[at], CultureInfo.InvariantCulture, out double number) ? (int)number : 0;

    /// <summary>What a step does to the player. The goals of a script, and the quests that are given, are each character's own matter.</summary>
    private async Task StepAsync(WakfuConnection client, long elementId, ActivableStep step)
    {
        int Number(int at) => DeviceHandler.Number(step, at);
        switch (step.Effect)
        {
            case ActivableEffect.Script:
                if (step.Id is 342 or 1535 or 1539 or 1540 or 1541 or 1547 or 1549 or 1550 or 1553 or 1554 or 1555 or 1557 or 1558 or 1559 or 1561 or 1562 or 1565 or 1566 or 1567 or 1570 or 1571 or 1572 or 1576 or 1580)
                    await client.SendAsync(new ElementScript(elementId, step.Id, client.Character!.Id));
                if (IsPage(step.Id) || IsLackOfKey(step.Id))
                    await client.SendAsync(new ElementScript(elementId, step.Id, client.Character!.Id));
                if (step.Id == Orchestrion)
                    await client.SendAsync(new ElementScript(elementId, step.Id));
                // The sanctuary frescos and Astrub guard post bubbles use no server parameters.
                if (step.Id is 442 or 445 or (>= 450 and <= 463) or 467 or 470 or 471 or 479 or 480 or 482 or 483 or 1460 or 1461 or 1506 or 1509 or 1512 or 1515 or 2428 or 2429 or 2430 || IsInspectionFallback(step.Id))
                    await client.SendAsync(new ElementScript(elementId, step.Id));
                break;
            case ActivableEffect.Teleport when Place.Read(step.Parameters) is { } place:
                await worlds.TravelAsync(client, place);
                // Only the inward crossing of the Wild Camp barrier uses this step.
                if (elementId == 27540 && step.Id == 2787 && client.Character?.Place is { World: 1118, X: 1, Y: -99 })
                    await quests.DoneAsync(client, [6741]);
                break;
            case ActivableEffect.LootList when _loot.GetValueOrDefault(Number(0)) is { } list:
                foreach (var (item, quantity) in list.Draw(Random.Shared))
                    await items.GiveAsync(client, item, quantity);
                await quests.DoneAsync(client, step.Goals);
                break;
            case ActivableEffect.Kamas:
                await items.PayAsync(client, Number(0));
                break;
            case ActivableEffect.Emote:
                await quests.LearnEmoteAsync(client, Number(0));
                break;
            case ActivableEffect.Contracts or ActivableEffect.Quest:
                break;
            case ActivableEffect.Bridge:
                await BridgeAsync(client, Number(0));
                break;
            case ActivableEffect.Item:
                await items.GiveAsync(client, Number(0), Math.Max(1, Number(1)));
                await quests.DoneAsync(client, step.Goals);
                break;
            default:
                log($"what does {step.Effect} is not done yet");
                break;
        }
    }
}
