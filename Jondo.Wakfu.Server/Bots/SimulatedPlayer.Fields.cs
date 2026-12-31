using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.Crafts;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Bots;

internal sealed partial class SimulatedPlayer
{
    private long _fieldAt;
    private const int Restock = 4;

    // A worker can take a risk on what grows wild, which may not come back, never on a player's
    // planting or the last few specimens. A ranger doesn't break a law to do so.
    internal static bool MayCut(HarvestConditions local, bool poacher, int points, int roll)
    {
        if (local.Wish is not { } target || local.Count <= Math.Max(3, target.Fewest / 2)) return false;
        if (local.Count > target.Most) return true;
        return poacher && points > -60 && local.Count <= target.Fewest && roll < 12;
    }

    private async Task<TimeSpan> WorkAsync(string request, WireWriter body, short occupation, int milliseconds)
    {
        await SayAsync(request, body);
        await Task.Delay(Math.Max(500, milliseconds) + 250, _going.Token);
        if (!all.Fights.IsFighting(_me) && !_me.Changes)
            await SayAsync("OccupationEndRequest", new WireWriter().Byte(OccupationEndRequest.Done).Short(occupation));
        return TimeSpan.FromSeconds(_dice.Next(2, 6));
    }

    private async Task<TimeSpan?> TendAsync(BotGround ground, Place here)
    {
        if (!IsTime(_fieldAt) || here.Copy != 0 || all.Crafts is not { Fields: { } fields } crafts ||
            _me.Character is not { } self || _me.Belongings is not { } bag || all.Council is not { } council) return null;
        _fieldAt = In(TimeSpan.FromSeconds(_dice.Next(45, 101)));
        var profile = CitizenProfile.For(account);
        if (all.Prisons?.NationAt(here) != profile.Nation || Prison.IsOne(here.World)) return null;
        bool poacher = profile.Job == Vocation.Poacher;
        // Don't compete with anyone already gathering, or plant on somebody's feet.
        var neighbours = all.Population.Around(_me).Where(p => p != _me && p.Character is not null).ToArray();
        bool Busy(Place place) => neighbours.Any(p => p.Character is { } actor &&
            BotGround.Far(place, actor.Place) <= (p.IsSimulated ? 0 : 3));

        foreach (var stack in bag.Bags.SelectMany(b => bag.In(b.Uid)).ToArray())
        {
            if (bag.KindOf(stack)?.Actions.FirstOrDefault(a => a.Kind == ItemUses.Use.Seed) is not { } action ||
                ItemUses.NumbersOf(action).ToArray() is not [_, var craft, var required, var kind] ||
                craft is not (64 or 71 or 72) || crafts.LevelOf(_me, craft) < required) continue;
            for (int attempt = 0; attempt < 12; attempt++)
            {
                var place = here with { X = here.X + _dice.Next(-4, 5), Y = here.Y + _dice.Next(-4, 5) };
                if (place == here || Busy(place) || fields.FloorAt(place) is not { } at ||
                    !fields.WouldGrow(kind, at) || fields.ChanceAt(kind, at) <= 0) continue;
                var local = crafts.Conditions(at, fields.KindOf(kind));
                if (local.Nation != self.Nation || local.Effect(true) != LawKind.Devotion) continue;
                return await WorkAsync("ItemUseRequest", new WireWriter().Int(action.Id).Long(stack.Uid).Int(at.X).Int(at.Y),
                    Occupation.Planting, CraftHandler.SeedTime(crafts.LevelOf(_me, craft), required));
            }
        }

        if (bag.FreePlaces < 1) return null;
        int points = council.ScoreOf(self);
        var sites = fields.In(here).Where(r => !r.Planted && r.Always == 0 && r.Taker is null &&
                r.Step != Resource.Taken && r.Kind.Kind is ResourceKind.Tree or ResourceKind.Crop or ResourceKind.Plant &&
                BotGround.Far(here, r.Place) <= 12 && BotGround.Far(_home, r.Place) <= 11 && !Busy(r.Place))
            .OrderBy(r => BotGround.Far(here, r.Place)).Take(10);
        foreach (var site in sites)
        {
            if (!site.Kind.Steps.TryGetValue(site.Step, out var actions)) continue;
            var local = crafts.Conditions(site.Place, site.Kind.Kind);
            if (local.Nation != self.Nation || local.Wish is null) continue;
            bool cut = MayCut(local, poacher, points, _dice.Next(100));
            if (!cut && bag.Bags.SelectMany(b => bag.In(b.Uid)).Where(i => bag.KindOf(i)?.Actions.Any(a =>
                    a.Kind == ItemUses.Use.Seed && ItemUses.NumbersOf(a).LastOrDefault() == site.Kind.Id) == true)
                .Sum(i => i.Quantity) >= Restock) continue;
            var take = actions.FirstOrDefault(a => a.Craft is 64 or 71 or 72 && a.LootList > 0 &&
                (a.Next == 0 || a.Next == Resource.Taken || !site.Kind.Steps.ContainsKey(a.Next)) == cut &&
                crafts.LevelOf(_me, a.Craft) >= a.Level);
            if (take is null) continue;
            if (BotGround.Far(here, site.Place) > 2)
            {
                if (ground.Towards(here, site.Place, 2) is not { } way) continue;
                var wait = await WalkAsync(way) + TimeSpan.FromSeconds(1);
                _fieldAt = In(wait);
                return wait;
            }
            var body = new ProtoWriter().Number(1, take.Id).Number(2, site.Place.X).Number(3, site.Place.Y);
            return await WorkAsync("CollectRequest", new WireWriter().Raw(body.ToArray()), Occupation.Collecting,
                cut ? take.Milliseconds : CraftHandler.SeedTime(crafts.LevelOf(_me, take.Craft), take.Level));
        }
        return null;
    }
}
