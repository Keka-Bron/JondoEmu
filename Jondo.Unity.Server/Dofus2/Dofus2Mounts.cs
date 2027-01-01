using Jondo.Dofus2.Protocol;
using System.Text.RegularExpressions;
using Jondo.Unity.Core;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The mount a character has equipped: riding it, feeding it, its share of the experience, its sheet and what its
/// window does. The stable is Dofus2MountStable; the paddocks' breeding, Dofus2Breeding.
/// </summary>
internal static class Dofus2Mounts
{
    private const string Tag = "mounts";
    /// <summary>Where pets are worn, and what a ridden mount counts as.</summary>
    public const int PetPosition = 8;
    /// <summary>MountFeedRequestMessage.MountLocation: the window's own source plus one (MountFeedRequestAction.create).</summary>
    private const int EquippedPlace = 1, CertificatePlace = 2, ShedPlace = 3, PaddockPlaceId = 4;
    private const int EnergyBoost = 1;
    private const int NameLength = 16;

    private static readonly HashSet<int> FoodTypes = [41, 62, 63, 64];
    private static readonly HashSet<int> Foods = [7903, 7904];

    // ----- riding ---------------------------------------------------------------------------------------------

    public static bool IsRiding(Dofus2Player player) => IsRiding(player.Character.Id);

    private static bool IsRiding(long character) =>
        Dofus2MountStore.RiderOf(character).Riding && Dofus2MountStore.Equipped(character) is not null;

    /// <summary>What a ridden mount adds to the character, as one more item worn.</summary>
    public static IEnumerable<Dofus2Item> Worn(Dofus2Player player)
    {
        if (!Dofus2MountStore.RiderOf(player.Character.Id).Riding || Dofus2MountStore.Equipped(player.Character.Id) is not { } mount) return [];
        return [new Dofus2Item { Position = PetPosition, Quantity = 1, Effects = Dofus2MountViews.EffectsOf(mount.Model, mount.Level) }];
    }

    /// <summary>The character's look, on its mount when it rides.</summary>
    public static EntityLook Riding(long character, EntityLook look) =>
        IsRiding(character) ? Dofus2MountViews.Riding(Dofus2MountStore.Equipped(character)!, look) : look;

    /// <summary>The message (type 1) that says why a mount cannot be ridden, 0 when it can.</summary>
    internal static int Refusal(Dofus2Mount mount, int riderLevel, bool inHouse) =>
        inHouse ? 117 : riderLevel < Dofus2MountRules.RiderLevel ? 227
        : mount.Sheet.Wild || !Dofus2MountRules.IsAdult(mount) ? 176 : mount.Sheet.Energy <= 0 ? 113 : 0;

    internal static async Task ToggleAsync(Dofus2Player player)
    {
        if (IsRiding(player))
        {
            await DismountAsync(player);
            return;
        }
        if (Dofus2MountStore.Equipped(player.Character.Id) is not { } mount)
        {
            await player.Connection.SendAsync(new MountEquipedErrorMessage { ErrorType = 0 });
            return;
        }
        int refusal = Refusal(mount, player.Level, Dofus2EstateData.RoomOn(player.MapId) is not null);
        if (refusal != 0)
        {
            await Dofus2Estates.SayAsync(player, 1, (uint)refusal, refusal == 227 ? [Dofus2MountRules.RiderLevel.ToString()] : []);
            return;
        }
        if (player.Inventory.FirstOrDefault(i => i.Position == PetPosition) is { } pet)
        {
            await Dofus2Inventory.SetPositionAsync(player, pet.Uid, Dofus2Items.Bag, 1);
            await Dofus2Estates.SayAsync(player, 1, 88);
        }
        await RideAsync(player, true);
    }

    public static Task DismountAsync(Dofus2Player player) => IsRiding(player) ? RideAsync(player, false) : Task.CompletedTask;

    private static async Task RideAsync(Dofus2Player player, bool riding)
    {
        var rider = Dofus2MountStore.RiderOf(player.Character.Id);
        rider.Riding = riding;
        Dofus2MountStore.Save(player.Character.Id, rider);
        player.FitLife();
        await player.Connection.SendAsync(new MountRidingMessage { IsRiding = riding }, Sheet(player), Dofus2World.WeightOf(player));
        if (player.InWorld) await Dofus2World.ShowLookAsync(player);
    }

    private static CharacterStatsListMessage Sheet(Dofus2Player player) =>
        Dofus2World.StatsOf(player, player.Life, player.ActionPoints, player.MovementPoints);

    /// <summary>A pet goes on: the character gets off its mount first.</summary>
    public static async Task WearPetAsync(Dofus2Player player, ObjectSetPositionMessage set)
    {
        await DismountAsync(player);
        await Dofus2Estates.SayAsync(player, 1, 273);
        await Dofus2Inventory.SetPositionAsync(player, set.ObjectUID, (int)set.Position, (int)set.Quantity);
    }

    /// <summary>Leaving a map costs the ridden mount energy; without any left it goes no further.</summary>
    public static async Task TravelAsync(Dofus2Player player)
    {
        if (!IsRiding(player)) return;
        var mount = Dofus2MountStore.Equipped(player.Character.Id)!;
        mount.Sheet.Energy = Math.Max(0, mount.Sheet.Energy - 1);
        Dofus2MountStore.Save(mount);
        Dofus2Estates.Of(player).MountGrew = true;
        if (mount.Sheet.Energy > 0) return;
        await DismountAsync(player);
        await Dofus2Estates.SayAsync(player, 1, 114);
    }

    // ----- experience -----------------------------------------------------------------------------------------

    /// <summary>
    /// Gives the ridden mount its share of an amount of experience and answers what is left for the character. A
    /// wise mount learns twice as fast.
    /// </summary>
    public static long Share(Dofus2Player player, long amount)
    {
        var state = Dofus2Estates.Of(player);
        state.MountShare = 0;
        int ratio = Dofus2MountStore.RiderOf(player.Character.Id).XpRatio;
        if (amount <= 0 || ratio == 0 || !IsRiding(player)) return amount;
        var mount = Dofus2MountStore.Equipped(player.Character.Id)!;
        long most = Dofus2MountRules.FloorOf(Dofus2MountRules.MaxLevel);
        if (mount.Sheet.Experience >= most) return amount;
        long share = amount * ratio / 100;
        mount.Sheet.Experience = Math.Min(most, mount.Sheet.Experience + share * (mount.Sheet.Behaviours.Contains(Dofus2MountRules.Wise) ? 2 : 1));
        Dofus2MountStore.Save(mount);
        (state.MountShare, state.MountGrew) = (share, true);
        return amount - share;
    }

    // ----- what the client is told ----------------------------------------------------------------------------

    public static async Task EnterAsync(Dofus2Player player)
    {
        var rider = Dofus2MountStore.RiderOf(player.Character.Id);
        if (Dofus2MountStore.Equipped(player.Character.Id) is { } mount)
            await player.Connection.SendAsync(new MountSetMessage { MountData = Dofus2MountViews.Describe(mount) });
        await player.Connection.SendAsync(new MountXpRatioMessage { Ratio = (uint)rider.XpRatio }, new MountRidingMessage { IsRiding = IsRiding(player) });
    }

    /// <summary>What the mount won or spent since the last map.</summary>
    public static async Task MapShownAsync(Dofus2Player player)
    {
        var state = Dofus2Estates.Of(player);
        if (!state.MountGrew) return;
        state.MountGrew = false;
        if (Dofus2MountStore.Equipped(player.Character.Id) is { } mount)
            await player.Connection.SendAsync(new MountSetMessage { MountData = Dofus2MountViews.Describe(mount) }, Sheet(player));
    }

    /// <summary>A mount again, wherever its owner sees it, after it changed.</summary>
    public static async Task ShowAgainAsync(Dofus2Player player, Dofus2Mount mount)
    {
        var data = Dofus2MountViews.Describe(mount);
        bool stable = Dofus2Estates.Of(player).Window == EstateWindow.Stable;
        switch (mount.Place)
        {
            case MountPlace.Equipped:
                await player.Connection.SendAsync(new MountSetMessage { MountData = data });
                break;
            case MountPlace.Shed when stable:
                await player.Connection.SendAsync(new ExchangeMountStableRemoveMessage { MountId = mount.Id }, new ExchangeMountStableAddMessage { MountDescription = data });
                break;
            case MountPlace.Paddock:
                if (stable)
                    await player.Connection.SendAsync(new ExchangeMountPaddockRemoveMessage { MountId = mount.Id }, new ExchangeMountPaddockAddMessage { MountDescription = data });
                await Dofus2World.BroadcastAsync(mount.Map, new GameRolePlayShowActorMessage { Informations = Dofus2MountViews.ActorOf(mount) });
                break;
        }
    }

    // ----- the mount's window ---------------------------------------------------------------------------------

    public static Task HandleAsync(Dofus2Player player, NetworkMessage message) => message switch
    {
        MountToggleRidingRequestMessage => ToggleAsync(player),
        MountFeedRequestMessage feed => FeedAsync(player, (long)feed.MountUid, feed.MountLocation, feed.MountFoodUid, (int)feed.Quantity),
        MountInformationRequestMessage ask => ShowSheetAsync(player, Dofus2MountStore.Get((long)ask.Id)),
        MountInformationInPaddockRequestMessage ask => ShowSheetAsync(player,
            Dofus2MountViews.OfActor(ask.MapRideId) is { Place: MountPlace.Paddock } mount && mount.Map == player.MapId ? mount : null),
        MountReleaseRequestMessage => ReleaseAsync(player),
        MountRenameRequestMessage rename => RenameAsync(player, (long)rename.MountId, rename.Name),
        MountSetXpRatioRequestMessage set => SetRatioAsync(player, set.XpRatio),
        MountSterilizeRequestMessage => Dofus2MountStore.Equipped(player.Character.Id) is { } mount ? SterilizeAsync(player, mount) : Task.CompletedTask,
        _ => Task.CompletedTask,
    };

    private static Task ShowSheetAsync(Dofus2Player player, Dofus2Mount? mount) => mount is null
        ? Dofus2Estates.SayAsync(player, 1, 104)
        : player.Connection.SendAsync(new MountDataMessage { MountData = Dofus2MountViews.Describe(mount) });

    private static Task SetRatioAsync(Dofus2Player player, uint ratio)
    {
        var rider = Dofus2MountStore.RiderOf(player.Character.Id);
        rider.XpRatio = (int)Math.Min(ratio, Dofus2MountRules.MaxXpRatio);
        Dofus2MountStore.Save(player.Character.Id, rider);
        return player.Connection.SendAsync(new MountXpRatioMessage { Ratio = (uint)rider.XpRatio });
    }

    private static readonly Regex Named = new("^" + NameLetters.InEither("[A-Za-z-]+") + @"\z", RegexOptions.CultureInvariant);

    /// <summary>The client's own rule: letters and hyphens, 16 at most. All of them of one alphabet.</summary>
    internal static bool IsName(string name) => name.Length <= NameLength && Named.IsMatch(name);

    private static async Task RenameAsync(Dofus2Player player, long id, string name)
    {
        if (Dofus2MountStore.Get(id) is not { } mount || mount.OwnerId != player.Character.Id || !IsName(name.Trim())) return;
        mount.Sheet.Name = name.Trim();
        Dofus2MountStore.Save(mount);
        await player.Connection.SendAsync(new MountRenamedMessage { MountId = mount.Id, Name = mount.Sheet.Name });
        if (mount.Place != MountPlace.Equipped) await ShowAgainAsync(player, mount);
    }

    public static async Task SterilizeAsync(Dofus2Player player, Dofus2Mount mount)
    {
        if (mount.Sheet.Sterile) return;
        mount.Sheet.Sterile = true;
        Dofus2MountStore.Save(mount);
        await player.Connection.SendAsync(new MountSterilizedMessage { MountId = mount.Id });
        await ShowAgainAsync(player, mount);
    }

    private static async Task ReleaseAsync(Dofus2Player player)
    {
        if (Dofus2MountStore.Equipped(player.Character.Id) is not { } mount || !await LetGoAsync(player, mount)) return;
        Dofus2MountStore.Move(mount, MountPlace.Gone);
        await player.Connection.SendAsync(new MountReleasedMessage { MountId = mount.Id });
        Dofus2Log.Info(Tag, $"mount {mount.Id} set free");
    }

    /// <summary>The equipped mount leaves its owner, who gets off; not with things on its back. Answers whether it does.</summary>
    public static async Task<bool> LetGoAsync(Dofus2Player player, Dofus2Mount mount)
    {
        // Its bags are closed first: what was put in them with the mount gone would be lost.
        var bags = Dofus2EstateStorage.Of(mount);
        await bags.CloseAsync();
        if (bags.Items.Count > 0)
        {
            await Dofus2Estates.SayAsync(player, 1, 106);
            return false;
        }
        await DismountAsync(player);
        await player.Connection.SendAsync(new MountUnSetMessage());
        return true;
    }

    // ----- feeding --------------------------------------------------------------------------------------------

    internal static bool IsFood(int gid) => Foods.Contains(gid) || Dofus2Items.Template(gid) is { } template && FoodTypes.Contains(template.TypeId);

    /// <summary>The energy one unit of food gives.</summary>
    internal static int EnergyOf(int foodLevel) => Math.Max(10, 10 * foodLevel);

    /// <summary>How many units a mount eats of what it is offered: no more than fill it.</summary>
    internal static int Eats(int missing, int each, int offered) => missing <= 0 ? 0 : Math.Min(offered, (missing + each - 1) / each);

    private static async Task FeedAsync(Dofus2Player player, long id, int place, uint uid, int quantity)
    {
        var expected = place switch
        {
            EquippedPlace => MountPlace.Equipped, CertificatePlace => MountPlace.Certificate, ShedPlace => MountPlace.Shed,
            PaddockPlaceId => MountPlace.Paddock, _ => MountPlace.Gone,
        };
        var mount = Dofus2MountStore.Get(id);
        var food = player.Inventory.FirstOrDefault(i => i.Uid == uid && i.Position == Dofus2Items.Bag);
        if (mount is null || mount.Place != expected || food is null || quantity <= 0
            || (expected == MountPlace.Certificate ? player.Inventory.All(i => Dofus2MountItems.MountIdOf(i) != id) : mount.OwnerId != player.Character.Id))
        {
            await Dofus2Estates.SayAsync(player, 1, 104);
            return;
        }
        if (!IsFood(food.Gid))
        {
            await Dofus2Estates.SayAsync(player, 1, 90);
            return;
        }
        int max = Dofus2MountRules.EnergyMax(mount.Level), each = EnergyOf(Dofus2Items.Template(food.Gid)?.Level ?? 1);
        int eaten = Eats(max - mount.Sheet.Energy, each, Math.Min(quantity, food.Quantity));
        if (eaten == 0) return;
        var fed = Dofus2Ledger.Together(() =>
        {
            int energy = mount.Sheet.Energy;
            Dofus2Ledger.Undo(() => mount.Sheet.Energy = energy);
            mount.Sheet.Energy = Math.Min(max, energy + eaten * each);
            Dofus2MountStore.Save(mount);
            return Dofus2Estates.Lose(player, food, eaten);
        }, player);
        await player.Connection.SendAsync(fed, Dofus2World.WeightOf(player));
        await Dofus2Estates.SayAsync(player, 0, 105);
        if (mount.Place == MountPlace.Paddock)
            await player.Connection.SendAsync(new UpdateMountBoostMessage
            {
                RideId = mount.Id, BoostToUpdateList = [new UpdateMountIntBoost { Type = EnergyBoost, Value = mount.Sheet.Energy }],
            });
        else await ShowAgainAsync(player, mount);
    }
}
