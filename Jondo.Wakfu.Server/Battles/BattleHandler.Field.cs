using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Crafts;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Battles;

/// <summary>What is done in a field: flowers and pots, supplies and chiefs of the militia, and fights between the sides.</summary>
public sealed partial class BattleHandler
{
    /// <summary>What the client calls the things of the fields, by its tables of resources, monsters and marks.</summary>
    private const int Supply = 694, Flower = 696, Ripe = 3, Empty = 1;
    private static readonly int[] Pots = [697, 698];
    private const int Wodent = 4672, MamaWodent = 4673, DarthWodent = 4674;
    private const string AttackersWodent = "1323", DefendersWodent = "1348", MamaPost = "1324", WandChest = "1325", PointDepot = "1464";
    private const int DepotAction = 1802;
    private static readonly (int Level, int Soldier, int Chief)[] Militias =
        [(80, 4652, 4681), (110, 4653, 4682), (140, 4654, 4683), (170, 4655, 4684), (200, 4656, 4685), (230, 5202, 5203), (245, 5726, 5725)];

    /// <summary>The client says these: how often a flower comes again, how long the depot of points rests, and the supplies each chief takes.</summary>
    private static readonly TimeSpan Blossom = TimeSpan.FromMinutes(4), DepotRests = TimeSpan.FromMinutes(2);
    private static readonly int[] ChiefAt = [10, 30, 60, 100];

    /// <summary>Ours: how long the beaten stay in their camp, and how the militia and Darth Wodent come back.</summary>
    private static readonly TimeSpan BeatenFor = TimeSpan.FromSeconds(60), DarkRests = TimeSpan.FromMinutes(8), ChiefStays = TimeSpan.FromMinutes(1);
    private const int Patrols = 6, Marks = 4, March = 4, MarchEach = 3, EachSupply = 5, Lead = 500;

    /// <summary>Ours: where the flowers, the pots and Darth Wodent are. The client's own maps say nothing of them.</summary>
    private static readonly (int X, int Y)[] FlowerCells = [(13, -10), (12, -3), (-30, 21), (-45, 45), (-51, 30)], PotCells = [(4, -14), (-50, 42)];
    private static readonly (int X, int Y) DarkCell = (-48, -12);

    /// <summary>The marks of the mountain, in the order one has to step on them, and the chest each of them opens.</summary>
    private static readonly (int X, int Y)[] MarkCells = [(-30, -9), (-43, 7)];

    /// <summary>Ours: what each thing is worth, for the side and for who does it.</summary>
    private static readonly (int Side, int Own) Kills = (100, 100), CarrierFalls = (50, 50), Supplies = (50, 60), Soldiers = (15, 20), ChiefFalls = (250, 150),
        Wodents = (15, 20), DarkFalls = (200, 150), Depot = (40, 40), Placed = (30, 80), Stolen = (0, 50);
    private const int Fights = 20, EachFlower = 10, Waypoint = 75;

    private readonly ConcurrentDictionary<long, DateTimeOffset> _beaten = new();
    private readonly ConditionalWeakTable<MonsterGroup, object> _counted = [];

    private bool IsEscort(Battle battle) => battle.Field.Kind is BattleKind.Escort or BattleKind.HeroicEscort;

    private bool IsFlowers(Battle battle) => battle.Field.Kind is BattleKind.Flowers or BattleKind.HeroicFlowers;

    private static (int Level, int Soldier, int Chief) MilitiaOf(Battle battle) => Militias.LastOrDefault(each => each.Level <= battle.Level, Militias[0]);

    private Place? CellOf(Battle battle, (int X, int Y) cell) => _maps!.Nearest(battle.Field.World, cell.X, cell.Y, 4) is { } place ? place with { Copy = battle.Copy } : null;

    private async Task PrepareAsync(Battle battle)
    {
        if (!IsFlowers(battle))
            return;
        for (int side = 0; side < 2; side++)
            if (CellOf(battle, PotCells[side]) is { } cell && await _fields!.PutAsync(Pots[side], cell, Empty) is { } pot)
                battle.Things.Add(pot);
        foreach (var spot in FlowerCells)
            if (CellOf(battle, spot) is { } cell && await _fields!.PutAsync(Flower, cell, Ripe) is { } flower)
                battle.Things.Add(flower);
    }

    private async Task ClearAsync(Battle battle)
    {
        await population.Monsters!.SendAwayAsync([.. battle.Militia, .. battle.Chiefs.Select(chief => chief.Group), .. battle.Dark is { } dark ? [dark] : Array.Empty<MonsterGroup>()]);
        await _fields!.ClearAsync(_fields.In(new Place(battle.Field.World, 0, 0, 0) { Copy = battle.Copy }));
    }

    private async Task PlayAsync(Battle battle, DateTimeOffset now)
    {
        if (now >= battle.NextMinute)
        {
            battle.NextMinute = now + TimeSpan.FromMinutes(1);
            if (IsFlowers(battle))
                for (int side = 0; side < 2; side++)
                    Score(battle, side, battle.Gathered[side] * EachFlower);
            if (Math.Abs(battle.Scores[0] - battle.Scores[1]) >= Lead && ((int)(now - battle.Starts).TotalMinutes % 5) == 0)
                await ToThoseInAsync(battle, new SceneMoment(battle.Field.Scene, BattleScenes.Leads(battle.Field.Kind), battle.Scores[0], battle.Scores[1]));
            if (!battle.Inside.IsEmpty)
                await FillAsync(battle, now);
        }

        await LetInAsync(battle);
        foreach (GrowingResource flower in battle.Blossoms.Where(each => each.Value <= now).Select(each => each.Key).ToList())
        {
            battle.Blossoms.Remove(flower);
            await _fields!.StepAsync(flower, Ripe);
        }

        if (now.ToUnixTimeSeconds() % MarchEach == 0)
            foreach (Chief chief in battle.Chiefs.ToList())
                await LeadAsync(battle, chief, now);
    }

    /// <summary>Brings the monsters that a field has while there is somebody in it.</summary>
    private async Task FillAsync(Battle battle, DateTimeOffset now)
    {
        MonsterGroups monsters = population.Monsters!;
        BattleRoads roads = RoadsOf(battle.Field);
        bool wodents = IsFlowers(battle);
        if (!wodents && !IsEscort(battle))
            return;
        battle.Militia.RemoveAll(group => !monsters.IsAbout(group));
        for (int left = Patrols - battle.Militia.Count; left > 0; left--)
        {
            Place at = roads.Field[Random.Shared.Next(roads.Field.Count)];
            int[] kinds = wodents ? Random.Shared.Next(4) == 0 ? [MamaWodent, Wodent, Wodent] : [Wodent, Wodent, Wodent] : [.. Enumerable.Repeat(MilitiaOf(battle).Soldier, Random.Shared.Next(2, 4))];
            battle.Militia.AddRange(await monsters.BringAsync(new MonsterArea(at.World, at.X, at.Y, 2, 1, kinds) { Passing = true, Together = true, Level = battle.Level }, battle.Copy));
        }

        if (wodents && battle.Dark is null && now >= battle.DarkAgain && CellOf(battle, DarkCell) is { } dark)
        {
            battle.Dark = (await monsters.BringAsync(new MonsterArea(dark.World, dark.X, dark.Y, 1, 1, [DarthWodent]) { Passing = true, Together = true, Level = battle.Level }, battle.Copy)).FirstOrDefault();
            if (battle.DarkAgain != default)
                await ToThoseInAsync(battle, new SceneMoment(battle.Field.Scene, BattleScenes.DarkBack));
        }
    }

    /// <summary>A chief of the militia goes on towards the middle, unless somebody is fighting it.</summary>
    private async Task LeadAsync(Battle battle, Chief chief, DateTimeOffset now)
    {
        if (chief.Leaves is { } leaves)
        {
            if (now >= leaves && !chief.Group.Fighting)
            {
                battle.Chiefs.Remove(chief);
                await population.Monsters!.SendAwayAsync([chief.Group]);
            }

            return;
        }

        int to = Math.Min(chief.Road.Count - 1, chief.At + March);
        if (chief.Group.Fighting || !await population.Monsters!.MarchAsync(chief.Group, [.. chief.Road.Skip(chief.At).Take(to - chief.At + 1).Select(cell => cell with { Copy = battle.Copy })]))
            return;
        chief.At = to;
        int reached = to * Marks / Math.Max(1, chief.Road.Count - 1);
        if (reached > chief.Reached)
            Score(battle, chief.Side, (reached - chief.Reached) * Waypoint);
        chief.Reached = reached;
        if (to == chief.Road.Count - 1)
            chief.Leaves = now + ChiefStays;
    }

    /// <summary>
    /// A fight against some monsters begins: when they are a chief of the militia, everybody in the battle hears of it, with a needle towards it. By its words
    /// the scene is told the side of those who attack, the other way round from the rest (2311.lua, battleground.01.general.attacked).
    /// </summary>
    public Task BegunAsync(MonsterGroup group)
    {
        foreach (Battle battle in _battles.Values.Where(each => each.Stage == BattleStage.Going))
            if (battle.Chiefs.ToArray().FirstOrDefault(each => each.Group == group) is { } chief)
                return ToThoseInAsync(battle, new SceneMoment(battle.Field.Scene, BattleScenes.ChiefAttacked, 1 - chief.Side, ChallengeHandler.AsLong(group.Monsters[0].Place)));
        return Task.CompletedTask;
    }

    private async Task GatherAsync(Battle battle, int side)
    {
        battle.Gathered[side] += EachSupply;
        int next = battle.Came[side];
        if (battle.Gathered[side] < (next < ChiefAt.Length ? ChiefAt[next] : ChiefAt[^1] + (next - ChiefAt.Length + 1) * 50))
            return;
        battle.Came[side]++;
        IReadOnlyList<Place> road = RoadsOf(battle.Field).Roads[side];
        MonsterGroup? group = (await population.Monsters!.BringAsync(
            new MonsterArea(road[0].World, road[0].X, road[0].Y, 0, 1, [MilitiaOf(battle).Chief]) { Passing = true, Together = true, Level = battle.Level }, battle.Copy)).FirstOrDefault();
        if (group is null)
            return;
        int at = road.Index().MinBy(cell => Math.Abs(cell.Item.X - group.Middle.X) + Math.Abs(cell.Item.Y - group.Middle.Y)).Index;
        battle.Chiefs.Add(new Chief(group, side, road) { At = at });
        await ToThoseInAsync(battle, new SceneMoment(battle.Field.Scene, BattleScenes.ChiefComes, group.Id, side, group.Monsters[0].Id));
    }

    /// <summary>Whether something that the client's maps hide is there for somebody: the chests of the mountain, once it has found their marks.</summary>
    public bool Reveals(WakfuConnection client, long element) =>
        client.Character is { } character && _worlds.Contains(character.Place.World) && Of(client) is { } battle && battle.Inside.GetValueOrDefault(client)?.Marks == MarkCells.Length
        && scenery.Elements!.Of(character.Place.World).GetValueOrDefault(element)?.Parameter == WandChest;

    /// <summary>Somebody has walked in a field: the marks of the mountain have to be stepped on in their order.</summary>
    public async Task SteppedAsync(WakfuConnection client)
    {
        if (client.Character is not { } character || !_worlds.Contains(character.Place.World) || Of(client) is not { } battle || !IsFlowers(battle) || battle.Inside.GetValueOrDefault(client) is not { } player
            || player.Marks == MarkCells.Length || Array.FindIndex(MarkCells, mark => Math.Abs(mark.X - character.Place.X) <= 1 && Math.Abs(mark.Y - character.Place.Y) <= 1) is not (>= 0 and var on))
            return;
        int first = battle.Id % MarkCells.Length, wanted = (first + player.Marks) % MarkCells.Length;
        if (on == wanted)
            player.Marks++;
        if (player.Marks == MarkCells.Length)
            await client.SendAsync(new ElementsAppear([.. scenery.Elements!.Of(character.Place.World).Values.Where(element => element.Parameter == WandChest)
                .Select(element => Scenery.AsMade(element) with { Visible = true, Usable = true })]));
    }

    /// <summary>Somebody has used something of a field, and the client's own conditions for it hold.</summary>
    public async Task DidAsync(WakfuConnection client, WorldElement element, int action)
    {
        if (client.Character is not { } character || !_worlds.Contains(character.Place.World) || Of(client) is not { } battle || battle.Inside.GetValueOrDefault(client) is not { } player)
            return;
        if (BattleStates.Bonuses.TryGetValue(action, out int bonus))
        {
            await states.TakeAsync(client, [.. BattleStates.Bonuses.Values.Distinct()]);
            await states.PutAsync(client, bonus, AnyPutBy);
            return;
        }

        switch (element.Parameter)
        {
            case AttackersDoor when player.Side == Battle.Attackers:
            case DefendersDoor when player.Side == Battle.Defenders:
                await PassAsync(client, battle, player);
                break;
            case PointDepot when battle.Rests.GetValueOrDefault(element.Id) <= clock.GetUtcNow():
                battle.Rests[element.Id] = clock.GetUtcNow() + DepotRests;
                Score(battle, player.Side, Depot.Side, player, Depot.Own);
                break;
            case AttackersWodent or DefendersWodent when battle.Stage == BattleStage.Going:
                await MeetAsync(client, [Wodent, Wodent], default, (winner, won) => won ? states.PutAsync(winner, BattleStates.GapJacks, 248354) : Task.CompletedTask);
                break;
            case MamaPost when battle.Stage == BattleStage.Going:
                await MeetAsync(client, [MamaWodent, Wodent], default, (winner, won) => won ? states.PutAsync(winner, BattleStates.Paws, 248355) : Task.CompletedTask);
                break;
            case WandChest when player.Marks == MarkCells.Length:
                player.Marks = 0;
                await states.PutAsync(client, BattleStates.Wand, 254848);
                break;
        }
    }

    /// <summary>The client takes which state it is from what it is told, whatever puts it.</summary>
    private const int AnyPutBy = 245037;

    /// <summary>Whether two players are of different sides of a battle, out of their camps.</summary>
    public bool MayAttack(WakfuConnection one, WakfuConnection other) =>
        IsIn(one) && Of(one) is { Stage: BattleStage.Going } battle && battle.Inside.GetValueOrDefault(one) is { } attacker && battle.Inside.GetValueOrDefault(other) is { } target
        && attacker.Side != target.Side && RoadsOf(battle.Field) is var roads && roads.CampOf(one.Character!.Place) is null && roads.CampOf(other.Character!.Place) is null;

    /// <summary>Whether somebody may fight some monsters: nobody fights the chief of its own militia.</summary>
    public bool MayHunt(WakfuConnection client, MonsterGroup group) =>
        !IsIn(client) || Of(client) is not { } battle || battle.Chiefs.FirstOrDefault(chief => chief.Group == group) is not { } chief || chief.Side != battle.Inside.GetValueOrDefault(client)?.Side;

    /// <summary>Two sides have fought; false when it was in no battle.</summary>
    public async Task<bool> FoughtAsync(IReadOnlyList<WakfuConnection> winners, IReadOnlyList<WakfuConnection> losers)
    {
        if (winners.Concat(losers).Select(Of).FirstOrDefault(each => each is not null) is not { } battle)
            return false;
        foreach (WakfuConnection client in winners.Concat(losers))
            if (battle.Inside.GetValueOrDefault(client) is { } player)
                Score(battle, player.Side, 0, player, Fights);
        int carriers = losers.Count(client => client.States.ContainsKey(BattleStates.Flower));
        if (winners.Select(client => battle.Inside.GetValueOrDefault(client)).OfType<BattlePlayer>().ToList() is { Count: > 0 } who)
        {
            Score(battle, who[0].Side, losers.Count * Kills.Side + carriers * CarrierFalls.Side);
            foreach (BattlePlayer player in who)
                Score(battle, player.Side, 0, player, losers.Count * Kills.Own + carriers * CarrierFalls.Own);
        }

        foreach (WakfuConnection client in losers)
            await FallAsync(client);
        return true;
    }

    /// <summary>Somebody beaten goes back to its camp without what it carried, and stays there for a while.</summary>
    public async Task FallAsync(WakfuConnection client)
    {
        if (!IsIn(client) || Of(client) is not { } battle || battle.Inside.GetValueOrDefault(client) is not { } player)
            return;
        player.Marks = 0;
        await states.TakeAsync(client, BattleStates.Lost);
        _beaten[player.Id] = clock.GetUtcNow() + BeatenFor;
        await states.PutAsync(client, BattleStates.Beaten, BattleStates.BeatenPutBy);
        await worlds.TravelAsync(client, ComeOf(battle, player.Side));
        battle.Stale = true;
    }

    /// <summary>Somebody has beaten some monsters.</summary>
    public async Task WonAsync(WakfuConnection client, IReadOnlyList<int> beaten, MonsterGroup? group)
    {
        if (group is null || !IsIn(client) || Of(client) is not { } battle || battle.Inside.GetValueOrDefault(client) is not { } player)
            return;
        bool first = _counted.TryAdd(group, group);
        if (battle.Chiefs.FirstOrDefault(chief => chief.Group == group) is { } fallen)
        {
            battle.Chiefs.Remove(fallen);
            Score(battle, player.Side, ChiefFalls.Side, player, ChiefFalls.Own);
            await ToThoseInAsync(battle, new SceneMoment(battle.Field.Scene, BattleScenes.ChiefBeaten, fallen.Side));
        }
        else if (Militias.Any(each => beaten.Contains(each.Chief)))
            Score(battle, player.Side, 0, player, ChiefFalls.Own);
        else if (beaten.Contains(DarthWodent))
        {
            Score(battle, player.Side, first ? DarkFalls.Side : 0, player, DarkFalls.Own);
            if (first)
            {
                (battle.Dark, battle.DarkAgain) = (null, clock.GetUtcNow() + DarkRests);
                await ToThoseInAsync(battle, new SceneMoment(battle.Field.Scene, BattleScenes.DarkBeaten, player.Side));
            }
        }
        else
        {
            var each = IsFlowers(battle) ? Wodents : Soldiers;
            Score(battle, player.Side, first ? beaten.Count * each.Side : 0, player, beaten.Count * each.Own);
        }
    }

    /// <summary>Somebody has taken a flower, has been at a pot or has opened a supply.</summary>
    public async Task CollectedAsync(WakfuConnection client, GrowingResource resource)
    {
        if (!IsIn(client) || Of(client) is not { } battle || battle.Inside.GetValueOrDefault(client) is not { } player)
            return;
        if (resource.Kind.Id == Flower)
        {
            battle.Blossoms[resource] = clock.GetUtcNow() + Blossom;
            await states.PutAsync(client, BattleStates.Flower, BattleStates.FlowerPutBy);
            await ToThoseInAsync(battle, new SceneMoment(battle.Field.Scene, BattleScenes.FlowerTaken, player.Side));
        }
        else if (Array.IndexOf(Pots, resource.Kind.Id) is >= 0 and var side)
        {
            int now = resource.Step - Empty;
            bool placed = now > battle.Gathered[side];
            battle.Gathered[side] = now;
            var points = placed ? Placed : Stolen;
            Score(battle, player.Side, points.Side, player, points.Own);
            await (placed ? states.TakeAsync(client, BattleStates.Flower) : states.PutAsync(client, BattleStates.Flower, BattleStates.FlowerPutBy));
            await ToThoseInAsync(battle, new SceneMoment(battle.Field.Scene, BattleScenes.Pot[side], player.Side, now));
        }
        else if (resource.Kind.Id == Supply && resource.Step == Resource.Taken)
        {
            Score(battle, player.Side, Supplies.Side, player, Supplies.Own);
            await ToThoseInAsync(battle, new SceneMoment(battle.Field.Scene, BattleScenes.Supply, player.Side));
            await GatherAsync(battle, player.Side);
        }
    }
}
