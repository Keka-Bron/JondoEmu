using System.Collections.Concurrent;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>Starts the fights players ask for, hands each one what its players do, and settles it when it ends.</summary>
public sealed class FightHandler(
    IWakfuCharacters characters, ItemHandler items, QuestHandler quests, Population population, WalkHandler walks, TimeProvider clock, Action<string> log)
{
    /// <summary>How far away somebody can be attacked from: the client asks for no farther than this.</summary>
    private const int Reach = 25;

    /// <summary>With less ground than this nobody could move, let alone take place.</summary>
    private const int LeastGround = 12;

    private readonly ConcurrentDictionary<WakfuConnection, Fight> _fights = new();
    private readonly ConcurrentDictionary<WakfuConnection, ExperienceGain> _gains = new();
    private int _lastId;

    /// <summary>Who fights and with what; without a client's folder there are no fights.</summary>
    public Challengers? Challengers { get; set; }

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["FightAttackRequest"] = (client, body) => AttackAsync(client, FightAttackRequest.Read(body).TargetId);
        handlers["FightWithActorRequest"] = (client, body) => AttackAsync(client, body.Long());
        handlers["FightPlacementRequest"] = (client, body) =>
            In(client, fight => fight.PlaceAsync(client, FightPlacementRequest.Read(body).Cell));
        handlers["FightReadyRequest"] = (client, body) =>
            In(client, fight => fight.ReadyAsync(client, FightReadyRequest.Read(body).Ready));
        handlers["FighterPathRequest"] = (client, body) =>
            In(client, fight => fight.WalkAsync(client, FighterPathRequest.Read(body).Path));
        handlers["FightSpellCastRequest"] = (client, body) =>
        {
            FightSpellCastRequest cast = FightSpellCastRequest.Read(body);
            return In(client, fight => fight.CastAsync(client, cast.SpellUid, cast.Target));
        };
        foreach (var (name, skilled) in new[] { ("FightItemUseRequest", false), ("FightSkilledItemUseRequest", true) })
            handlers[name] = (client, body) =>
            {
                FightItemUseRequest use = FightItemUseRequest.Read(body, skilled);
                return In(client, fight => fight.UseItemAsync(client, use.ItemUid, use.Target));
            };
        handlers["FighterTurnEndRequest"] = (client, _) => In(client, fight => fight.PassAsync(client));
        handlers["FightRecoveryRequest"] = (client, _) => In(client, fight => fight.RecoverAsync(client));
        handlers["LeaveFightRequest"] = (client, _) => LeaveAsync(client);
        handlers["FightLeft"] = (client, _) => LeftAsync(client);
        handlers["FightActionGroupEnd"] = (_, _) => Task.CompletedTask;
        handlers["FightDirectionRequest"] = (_, _) => Task.CompletedTask;
    }

    public int HealthOf(WakfuConnection client) => client.Character is not { } character ? 0
        : Challengers?.HealthOf(character, client.Builds) ?? CharacterSheet.HealthAt(Experience.LevelAt(character.Experience));

    public bool IsFighting(WakfuConnection client) => _fights.ContainsKey(client);

    /// <summary>Gives up, or is no longer connected.</summary>
    public async Task LeaveAsync(WakfuConnection client)
    {
        await In(client, fight => fight.LeaveAsync(client));
        _gains.TryRemove(client, out _);
    }

    /// <summary>The client has closed the fight and is in the world again, where everybody is whole.</summary>
    private async Task LeftAsync(WakfuConnection client)
    {
        if (client.Character is not { } character)
            return;
        if (_gains.TryRemove(client, out ExperienceGain? gain))
            await client.SendAsync(gain);
        await HealAsync(client);
    }

    /// <summary>Gives somebody out of a fight all the health it can have.</summary>
    public async Task HealAsync(WakfuConnection client)
    {
        if (client.Character is not { } character || IsFighting(client))
            return;
        int health = HealthOf(client);
        await client.SendAsync(new HealthNow(character.Id, health, health));
    }

    private Task In(WakfuConnection client, Func<Fight, Task> what) =>
        _fights.TryGetValue(client, out Fight? fight) ? what(fight) : Task.CompletedTask;

    private async Task AttackAsync(WakfuConnection client, long target)
    {
        if (client.Character is not { } character || IsFighting(client)
            || Challengers is not { } challengers || population.Monsters is not { } monsters
            || monsters.OfActor(target) is not { } group)
            return;
        WorldMonster attacked = group.Monsters.First(monster => monster.Id == target);
        if (character.Place.World != attacked.Place.World
            || Math.Max(Math.Abs(character.Place.X - attacked.Place.X), Math.Abs(character.Place.Y - attacked.Place.Y)) > Reach)
        {
            log($"character {character.Id} is too far to attack {target}");
            return;
        }

        // Whoever stands on a ledge has no ground around: then it is fought where the other one is.
        Arena arena = new Arena[] { new(character.Place, walks.Maps), new(attacked.Place, walks.Maps) }.MaxBy(each => each.Count)!;
        if (arena.Count < LeastGround + group.Monsters.Count)
        {
            log($"character {character.Id} attacks {target} where there is no ground to fight on");
            return;
        }

        if (!await monsters.TakeAsync(group, client))
            return;
        var fight = new Fight(
            Interlocked.Increment(ref _lastId), arena, [challengers.Of(character, client, client.Builds)],
            [.. challengers.Of(group, client.Run).OrderByDescending(monster => monster.Id == target)], clock,
            result => EndAsync(result, group)) { Log = log };
        _fights[client] = fight;
        client.Walk = [];
        log($"fight {fight.Id}: character {character.Id} against {string.Join(", ", group.Monsters.Select(monster => $"{monster.Kind.Id} level {monster.Level}"))}");
        await fight.StartAsync();
    }

    /// <summary>Gives one of the winners its share of what the monsters leave.</summary>
    /// <returns>What it has had room for.</returns>
    private async Task<IReadOnlyList<(int Item, int Quantity)>> LootAsync(WakfuConnection client, Fighter winner, MonsterGroup group)
    {
        List<(int Item, int Quantity)> loot = [];
        foreach (var (item, quantity) in Loot.Of(group.Monsters.Select(monster => monster.Kind), winner.Stat(FighterStat.Prospecting), Random.Shared,
                     client.Run is { } run ? Stasis.Gain(run.Level, run.Competitive) : 100))
        {
            if (client.Run is { Level: < Stasis.Normal } && items.Book?.Items.GetValueOrDefault(item)?.Rarity >= Item.Legendary)
                continue;
            if (await items.GiveAsync(client, item, quantity, announced: false) is > 0 and var got)
                loot.Add((item, got));
        }

        return loot;
    }

    private async Task EndAsync(FightResult result, MonsterGroup group)
    {
        bool won = result.Winners.Any(fighter => fighter.Who.Client is not null);
        log($"fight {result.Fight.Id} ends after {result.Rounds} rounds, {(won ? "won" : "lost")}");
        List<Fighter> players = [.. result.Fight.Fighters.Where(fighter => fighter.Who.Client is not null)];
        long share = won ? group.Experience / players.Count : 0;
        List<FightShare> shares = [];
        foreach (Fighter fighter in result.Fight.Fighters.Where(each => each.Summoner is null))
        {
            if (fighter.Who.Client is not { Character: { } character } client)
            {
                shares.Add(new FightShare(fighter.Id, fighter.Team, fighter.Who.Breed) { IsPlayer = false });
                continue;
            }

            int gain = client.Run is { } run ? Stasis.Gain(run.Level, run.Competitive) : 100;
            long earned = fighter.Alive ? share * gain / 100 : 0, before = character.Experience;
            character = character with
            {
                Experience = before + earned,
                Place = new Place(character.Place.World, fighter.Cell.X, fighter.Cell.Y, fighter.Cell.Altitude),
                Direction = fighter.Direction,
            };
            client.Character = character;
            characters.Save(character);
            if (earned > 0)
                _gains[client] = new ExperienceGain(
                    character.Id, earned, Experience.LevelAt(character.Experience) - Experience.LevelAt(before));
            IReadOnlyList<(int Item, int Quantity)> loot = won ? await LootAsync(client, fighter, group) : [];
            shares.Add(new FightShare(fighter.Id, fighter.Team, fighter.Who.Breed)
            {
                IsPlayer = true, Loot = loot, OwnerId = character.AccountId, Name = character.Name, Dead = !fighter.Alive,
                Experience = earned, TotalExperience = character.Experience,
                LevelBefore = Experience.LevelAt(before), LevelAfter = Experience.LevelAt(character.Experience),
            });
        }

        var report = new FightReport(result.Fight.Id, result.Fight.NextNumber(), won ? 0 : 1, result.Fight.Fighters[0].Id, shares)
        {
            Lasted = result.Lasted, Rounds = result.Rounds,
        };
        foreach (WakfuConnection client in players.Select(fighter => fighter.Who.Client!))
        {
            _fights.TryRemove(client, out _);
            await Population.TellAsync([(client, report), (client, new FightActionsEnd(result.Fight.Id))]);
            await MonsterGroups.ForgetAsync(group, client);
            await population.MoveAsync(client, null);
            if (won)
            {
                await quests.BeatenAsync(client, [.. group.Monsters.Select(monster => monster.Kind.Id)]);
                if (client.Run is { } run)
                    client.Run = run with { Begun = true };
                if (group.Area.Boss != 0)
                {
                    List<Fighter> fallen = [.. result.Fallen.Where(each => each.Who.Client is null && each.Summoner is null)];
                    await quests.ClearedAsync(client, group.Area.Dungeon,
                        fallen.FirstOrDefault()?.Who.Breed == group.Area.Boss, fallen.LastOrDefault()?.Who.Breed == group.Area.Boss);
                }
            }
        }

        await (won ? population.Monsters!.BeatenAsync(group) : population.Monsters!.FreeAsync(group));
    }
}
