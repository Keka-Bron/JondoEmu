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

    internal Func<WakfuConnection, IReadOnlyList<int>, Fights.Ordeal, Func<WakfuConnection, bool, Task>, Task> MeetAsync { get; set; }
        = (_, _, _, _) => Task.CompletedTask;

    public void UseClient(string folder) => (_activables, _loot) = (Activable.All(folder), LootList.All(folder));

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["QuestTakeRequest"] = (client, body) =>
        {
            QuestTakeRequest asked = QuestTakeRequest.Read(body);
            return quests.IsShared(client, asked) ? quests.AnswerAsync(client, asked) : asked.Takes ? quests.WithHeroesAsync(client, member => TakeAsync(member, asked.Quest)) : Task.CompletedTask;
        };
        handlers["ElementActionRequest"] = (client, body) => ActAsync(client, ElementActionRequest.Read(body));
    }

    /// <summary>A soul is linked to a phoenix.</summary>
    public Func<WakfuConnection, WorldElement, Task> LinkAsync { get; set; } = (_, _) => Task.CompletedTask;

    /// <summary>Told of what somebody has done with something, by the number of the action.</summary>
    public Func<WakfuConnection, WorldElement, int, Task> Did { get; set; } = (_, _, _) => Task.CompletedTask;

    /// <summary>Does what a quest has for something of the world; false when none has anything.</summary>
    public Func<WakfuConnection, long, Task<bool>> Story { get; set; } = (_, _) => Task.FromResult(false);

    private async Task ActAsync(WakfuConnection client, ElementActionRequest asked)
    {
        const int uses = 0, opens = 12, closes = 13, reads = 28;
        if (await Furniture(client, asked.ElementId, asked.Action) || travels.AtHand(client, asked.ElementId) is not null && await Story(client, asked.ElementId))
            return;
        if (asked.Action == uses && travels.AtHand(client, asked.ElementId) is { Kind: ElementKind.Phoenix } phoenix)
            await LinkAsync(client, phoenix);
        else if (asked.Action is uses or opens or closes or reads && travels.AtHand(client, asked.ElementId) is { } looked && Browsed.TryGetValue(looked.Kind, out var browsed))
            await browsed(client, asked.Action != closes);
        else if (asked.Action == reads && travels.AtHand(client, asked.ElementId) is { Kind: ElementKind.PictureBoard } board)
            await quests.UsedAsync(client, board.Id);    // its client shows what is on it by itself
        else if (travels.AtHand(client, asked.ElementId) is { } machine && await Machines(client, machine, asked.Action))
            await quests.UsedAsync(client, machine.Id);
        else if (travels.AtHand(client, asked.ElementId) is { Kind: ElementKind.Activable } element && ActionsOf(element) is { } actions)
        {
            if (await UseAsync(client, element.Id, actions.FirstOrDefault(action => action.Id == asked.Action) ?? actions.FirstOrDefault(action => GroupsFor(client, action).Any())) is { } done)
                await Did(client, element, done.Id);
            await quests.WithHeroesAsync(client, member => quests.UsedAsync(member, element.Id));
        }
    }

    /// <summary>Takes one of the contracts of a board that is at hand.</summary>
    private async Task TakeAsync(WakfuConnection client, int quest)
    {
        if (quests.Book?.Quests.GetValueOrDefault(quest) is not { } wanted || client.Character is not { } character || quests.QuestionsOf(client) is not { } questions)
            return;
        bool offered = travels.Near(client).Where(element => element.Kind == ElementKind.Activable).SelectMany(element => ActionsOf(element) ?? []).SelectMany(action => action.Groups)
            .Where(group => questions.Holds(group.When)).SelectMany(group => group.Steps).Any(step => step is { Effect: ActivableEffect.Contracts, Parameters: [var category, ..] }
                && int.TryParse(category, out int number) && number == wanted.Category && questions.Holds(step.When));
        if (!offered || wanted.Level > Experience.LevelAt(character.Experience))
            log($"character {character.Id} asks for quest {quest}, which no board at hand has for it");
        else
            await quests.StartAsync(client, quest);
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
        // A shared action has one visual effect and one price. Evaluate the quest
        // conditions separately, including the case where the leader inspected it earlier.
        var steps = chosen.Steps.Where(step => questions.Holds(step.When)).ToList();
        // Picking up the guarded shipments and searching the cult's caches both
        // play an animation before starting combat. Do not treat it as success.
        if (steps.FirstOrDefault(step => step.Effect == ActivableEffect.Scenario) is { } ambush
            && Guards(ambush) is { Count: > 0 } opponents)
        {
            foreach (var animation in steps.Where(step => step.Effect == ActivableEffect.Script))
                await client.SendAsync(new ElementScript(elementId, animation.Id, character.Id));
            // The nest and the rat cache name the quest but omit its objective.
            int[] goals = ambush.Id switch { 1458 => [4682], 1569 => [4235], _ => [.. ambush.Goals] };
            await MeetAsync(client, opponents, default, (fighter, won) =>
                won ? quests.WithHeroesAsync(fighter, member => quests.DoneAsync(member, goals)) : Task.CompletedTask);
            return action;
        }
        var followers = !action.TakesItem && action.Kamas == 0 && action.Item == 0
            ? quests.Followers(client).ToList() : [];
        foreach (ActivableStep step in steps)
            await StepAsync(client, elementId, step);
        foreach (var member in followers)
            if (quests.QuestionsOf(member) is { } own && own.Holds(chosen.When))
                foreach (var step in chosen.Steps.Where(s => own.Holds(s.When)).ToList())
                {
                    if (step.Effect == ActivableEffect.Quest)
                        await StepAsync(member, elementId, step);
                    else if (step.Effect == ActivableEffect.Script && !IsInspectionFallback(step.Id))
                        await quests.DoneAsync(member, step.Goals);
                }
        return action;
    }

    // The scenario identifies the fight. Compositions are based on the
    // corresponding Astrub overworld and sewer contract families.
    private static IReadOnlyList<int> Guards(ActivableStep step) => step.Parameters switch
    {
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

    private async Task StepAsync(WakfuConnection client, long elementId, ActivableStep step)
    {
        int Number(int at) => at < step.Parameters.Count && double.TryParse(step.Parameters[at], CultureInfo.InvariantCulture, out double number) ? (int)number : 0;
        switch (step.Effect)
        {
            case ActivableEffect.Script:
                if (step.Id is 1535 or 1539 or 1540 or 1541 or 1547 or 1549 or 1550 or 1553 or 1554 or 1555 or 1557 or 1558 or 1559 or 1561 or 1562 or 1565 or 1566 or 1567 or 1570 or 1571 or 1572 or 1576 or 1580)
                    await client.SendAsync(new ElementScript(elementId, step.Id, client.Character!.Id));
                // The sanctuary frescos and Astrub guard post bubbles use no server parameters.
                if (step.Id is 467 or 470 or 471 or 1460 or 1461 or 1506 or 1509 or 1512 or 1515 || IsInspectionFallback(step.Id))
                    await client.SendAsync(new ElementScript(elementId, step.Id));
                if (!IsInspectionFallback(step.Id))
                    await quests.DoneAsync(client, step.Goals);
                break;
            case ActivableEffect.Teleport when Place.Read(step.Parameters) is { } place:
                await worlds.TravelAsync(client, place);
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
            case ActivableEffect.Contracts:
                break;
            case ActivableEffect.Quest:
                await quests.StartAsync(client, Number(0));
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
