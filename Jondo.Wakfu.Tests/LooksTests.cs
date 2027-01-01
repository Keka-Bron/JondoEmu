using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Builds;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Looks;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>What the accounts learn for good, how they put looks together, and what the items do when used.</summary>
public sealed class LooksTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    private const int FarmergencyScroll = 20691, ApitizingPotion = 19023, RecallPotion = 14306, GuardCostume = 9727, SweetTalker = 7749, SweetTalkerTitle = 68, Laughing = 8201, SomeKamas = 8050, JusticeSet = 12903, RoastRecipe = 19458, Roast = 3646;

    private readonly CharacterStore _store = new();
    private WakfuServer _server = null!;

    public Task InitializeAsync()
    {
        _server = new WakfuServer(new WakfuSettings { Port = 0 }, new FakeAccounts(), _store.Storage, _ => { });
        if (MapTests.Client is { } client)
            _server.UseClient(client);
        _server.Start();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        _store.Dispose();
    }

    [Fact]
    public void A_preset_is_read_as_it_was_written()
    {
        var preset = new CosmeticPreset(3, -1, "Sunday")
        {
            Changed = 1_790_000_000_000, HidesHat = true,
            Worn = new Dictionary<CosmeticKind, IReadOnlyList<CosmeticPiece>>
            {
                [CosmeticKind.Costume] = [new(GuardCostume)], [CosmeticKind.Accessory] = [new(5, 2), new(6, null, 1)],
            },
        };
        CosmeticPreset again = CosmeticPreset.Read(ClientTime.Kept(preset.Pack));
        Assert.Equal((3, -1, "Sunday", preset.Changed, true), (again.Id, again.Icon, again.Name, again.Changed, again.HidesHat));
        Assert.Equal(preset.Worn[CosmeticKind.Accessory], again.Worn[CosmeticKind.Accessory]);
        Assert.Equal(GuardCostume, again.First(CosmeticKind.Costume)!.Id);
    }

    [Fact]
    public void An_account_learns_each_thing_once_and_keeps_its_presets()
    {
        IWakfuLooks looks = _store.Storage.Looks;
        Assert.True(looks.Learn(1, Lesson.Emote, 7));
        Assert.False(looks.Learn(1, Lesson.Emote, 7));
        Assert.Empty(looks.Learnt(2, Lesson.Emote));
        looks.Save(1, new CosmeticPreset(1, 0, "One"));
        looks.Save(1, new CosmeticPreset(2, 0, "Two"));
        looks.Use(1, 50, 2);
        Assert.Equal(2, looks.InUse(1)[50]);
        looks.Drop(1, 2);
        Assert.Equal("One", Assert.Single(looks.Presets(1)).Name);
        Assert.Empty(looks.InUse(1));
    }

    [Fact]
    public async Task Items_teach_and_give_and_a_look_is_worn()
    {
        if (MapTests.Client is not { } folder)
            return;
        var book = new ItemBook(folder);
        long staff = FakeAccounts.Staff.Length;
        long id = _store.Add(new WakfuCharacter(0, staff, "Belnador", 8, [1, 2], new Place(527, 8, 53, 0)) { IsNew = false })!.Id;
        var pockets = new Belongings(id, _store.Storage.Items, book);
        foreach (int kind in new[] { GuardCostume, SweetTalker, Laughing, RoastRecipe, SomeKamas, JusticeSet, ApitizingPotion, RecallPotion, FarmergencyScroll })
            pockets.Add(kind, 1, out _);
        _store.Storage.Builds.Save(id, new Build(0, "Belnador") { Points = new Dictionary<int, int> { [1] = 1 } });
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, FakeAccounts.Staff);
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");

            async Task<WireReader> UseAsync(int kind, string news)
            {
                OwnedItem item = _store.Storage.Items.Of(id).Single(each => each.Kind == kind);
                await client.SayAsync("ItemUseRequest", WorldChannel, new WireWriter().Int(book.Items[kind].Actions[0].Id).Long(item.Uid).ToArray());
                return await client.WaitForAsync(news);
            }

            WireReader costume = await UseAsync(GuardCostume, "CosmeticsLearnt");
            Assert.Equal(((int)CosmeticKind.Costume, 1, GuardCostume), (costume.Int(), costume.Int(), costume.Int()));
            WireReader title = await UseAsync(SweetTalker, "CosmeticsLearnt");
            Assert.Equal(((int)CosmeticKind.Title, 1, SweetTalkerTitle), (title.Int(), title.Int(), title.Int()));
            WireReader moved = await UseAsync(ApitizingPotion, "Emotes");       // it does it without knowing it
            moved.Raw(11);
            Assert.Equal(20146, new WireReader(moved.Raw(moved.Int())).Int());
            await UseAsync(FarmergencyScroll, "BuildNow");
            Assert.Empty(_store.Storage.Builds.Of(id).Builds.Single().Points);
            await UseAsync(RecallPotion, "ActorTeleport");
            Assert.DoesNotContain(_store.Storage.Items.Of(id), each => each.Kind is ApitizingPotion or RecallPotion or FarmergencyScroll);
            WireReader emote = await UseAsync(Laughing, "EmoteLearnt");
            Assert.Equal((20011, true), (emote.Int(), emote.Bool()));
            await client.SayAsync("EmoteRequest", WorldChannel, new WireWriter().Int(20011).Long(id).ToArray());
            WireReader claps = await client.WaitForAsync("Emotes");
            Assert.Equal((Occupation.Begins, Occupation.Emoting, id), (claps.Byte(), claps.Short(), claps.Long()));
            Assert.Equal(Occupation.Cancelled, (await client.WaitForAsync("Emotes")).Byte());
            await client.SayAsync("SitRequest", WorldChannel, []);
            WireReader sits = await client.WaitForAsync("Rests");
            Assert.Equal((Occupation.Begins, Occupation.Resting, id), (sits.Byte(), sits.Short(), sits.Long()));
            await client.SayAsync("SitRequest", WorldChannel, []);
            Assert.Equal(Occupation.Cancelled, (await client.WaitForAsync("Emotes")).Byte());
            WireReader recipe = await UseAsync(RoastRecipe, "RecipeLearnt");
            Assert.Equal((76, Roast), (recipe.Int(), recipe.Int()));
            await UseAsync(SomeKamas, "PurseChanged");
            Assert.Equal(150, _store.Storage.Items.Kamas(staff));
            await UseAsync(JusticeSet, "InventoryChanges");
            await client.SayAsync("PresetMakeRequest", WorldChannel, new WireWriter().ShortText("Mine").ToArray());
            WireReader made = await client.WaitForAsync("PresetMade");
            Assert.Equal((0, 1, "Mine"), (made.Int(), made.Int(), made.ShortText()));
            Assert.All(book.Sets[261].Items, piece => Assert.Contains(_store.Storage.Items.Of(id), each => each.Kind == piece));
            Assert.DoesNotContain(_store.Storage.Items.Of(id), each => each.Kind is GuardCostume or SweetTalker or Laughing or RoastRecipe or SomeKamas or JusticeSet);

            await client.SayAsync("PresetUseRequest", WorldChannel, new WireWriter().Int(1).Long(id).Bool(true).ToArray());
            WireReader used = await client.WaitForAsync("PresetInUse");
            Assert.Equal((0, 1, id), (used.Int(), used.Int(), used.Long()));

            async Task<WireReader> FillAsync(CosmeticKind kind, int cosmetic, string news)
            {
                byte[] filled = new CosmeticPreset(1, -1, "Mine") { Worn = new Dictionary<CosmeticKind, IReadOnlyList<CosmeticPiece>> { [kind] = [new(cosmetic)] } }.Pack();
                await client.SayAsync("PresetFillRequest", WorldChannel, new WireWriter().Int(1).Short(filled.Length).Raw(filled).ToArray());
                return await client.WaitForAsync(news);
            }

            Assert.Equal((int)PresetResult.UnknownCosmetic, (await FillAsync(CosmeticKind.Costume, GuardCostume + 1, "PresetFilled")).Int());
            WireReader seen = await FillAsync(CosmeticKind.Costume, GuardCostume, "OutfitSeen");
            Assert.Equal(id, seen.Long());
            seen.Short();
            Assert.Equal(((byte)CharacterForm.Outfit, id, true, GuardCostume), (seen.Byte(), seen.Long(), seen.Bool(), seen.Int()));
            Assert.Equal(GuardCostume, _store.Storage.Looks.Presets(staff).Single().First(CosmeticKind.Costume)!.Id);

            byte[] piece = new ProtoWriter().Number(1, SweetTalkerTitle).ToArray();
            await client.SayAsync("PresetPieceRequest", WorldChannel, new WireWriter().Int(1).Int((int)CosmeticKind.Title).Bool(true).Bool(true).Raw(piece).ToArray());
            seen = await client.WaitForAsync("OutfitSeen");
            seen.Raw(8 + 2 + 1 + 8 + 1 + 4 + 1 + 4 + 4);
            Assert.Equal(SweetTalkerTitle, seen.Short());
            await client.SayAsync("PresetPieceRequest", WorldChannel, new WireWriter().Int(1).Int((int)CosmeticKind.Costume).Bool(false).Bool(false).ToArray());
            await client.WaitForAsync("OutfitSeen");
            Assert.Equal([CosmeticKind.Title], _store.Storage.Looks.Presets(staff).Single().Worn.Keys);

            await client.SayAsync("PresetDropRequest", WorldChannel, new WireWriter().Int(1).ToArray());
            Assert.Equal((int)PresetResult.NeedsOne, (await client.WaitForAsync("PresetDropped")).Int());
        }
    }
}
