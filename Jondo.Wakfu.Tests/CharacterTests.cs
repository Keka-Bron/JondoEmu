using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;

namespace Jondo.Wakfu.Tests;

public sealed class CharacterTests : IAsyncLifetime
{
    private const byte Channel = 2;
    private const byte WorldChannel = 6;
    private static readonly byte[] Look = [8, 1, 16, 2];

    private readonly CharacterStore _characters = new();
    private WakfuServer _server = null!;
    private WakfuRules _rules = new() { CharactersPerAccount = 2 };

    public Task InitializeAsync()
    {
        _server = new WakfuServer(
            new WakfuSettings { Port = 0, Rules = () => _rules }, new FakeAccounts(), _characters.Storage, _ => { });
        _server.Start();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        _characters.Dispose();
    }

    [Fact]
    public async Task A_name_in_Cyrillic_is_made_kept_and_found_in_any_case()
    {
        using (FakeClient maker = await ArriveAsync("one", 0))
            Assert.Equal(0, await CreateAsync(maker, "Сосорех"));
        WakfuCharacter made = _characters.Of(3).Single();
        Assert.Equal("Сосорех", made.Name);
        Assert.Equal(made.Id, _characters.Called("СОСОРЕХ")?.Id);
        Assert.Equal(made.Id, _characters.Called("сосорех")?.Id);
        Assert.Null(_characters.Called("Cocopex"));

        Assert.True(_characters.IsTaken("сОСОРЕХ"));
        Assert.True(_characters.IsTaken("Cocopex"));        // the same to the eye, in Latin letters
        Assert.False(_characters.IsTaken("Cocopex", made.Id));
        Assert.Null(_characters.Add(made with { Name = "Cocopex" }));
        Assert.Null(_characters.Add(made with { Name = "СОСОРЕХ" }));
        Assert.NotNull(_characters.Add(made with { Name = "Богданка" }));
    }

    [Theory]
    [InlineData("Ярополк", true)]
    [InlineData("Анна Мария", true)]
    [InlineData("Belnador", true)]
    [InlineData("Аdministra", false)]
    [InlineData("Ярополk", false)]
    [InlineData("Ярик", false)]
    public void A_name_is_of_one_alphabet(string name, bool good) => Assert.Equal(good, CharacterNames.IsValid(name));

    [Fact]
    public void Names_are_made_up_in_the_letters_of_the_client()
    {
        for (int each = 0; each < 100; each++)
        {
            string name = CharacterNames.MakeUp(Random.Shared, "ru");
            Assert.Matches("^[А-Я][а-я]+$", name);
            Assert.True(CharacterNames.IsValid(name));
            Assert.Matches("^[A-Z][a-z]+$", CharacterNames.MakeUp(Random.Shared, "es"));
        }
    }

    [Fact]
    public async Task A_character_is_made_listed_and_taken_into_the_world()
    {
        using (FakeClient maker = await ArriveAsync("one", 0))
        {
            Assert.Equal(0, await CreateAsync(maker, "Belnador"));
            Assert.Equal(0, (await maker.HearAsync("CharacterSelectionResult"))!.Byte());
            await maker.WaitForAsync("CharacterInformation");
            await maker.WaitForAsync("EnterWorld");
        }

        long id = _characters.Of(3).Single().Id;
        using FakeClient client = await ArriveAsync("one", 1);
        await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
        Assert.Equal(0, (await client.HearAsync("CharacterSelectionResult"))!.Byte());

        WireReader information = await client.WaitForAsync("CharacterInformation");
        int numbers = information.Short();
        Assert.Equal(numbers, Enumerable.Range(0, numbers).Select(_ => information.Long()).Distinct().Count());
        var local = new WireReader(information.Block());
        Assert.Equal((int)CharacterForm.Local, local.Byte());
        Assert.Equal(id, local.Long());
        Assert.Equal(new BuildSheets(0, [new BuildSheet(0, "Belnador")]).Pack(), information.Block());
        Assert.Equal(AptitudeSheet.PackAll([new AptitudeSheet(0, BuildSheet.OwnLevel)]), information.Block());
        Assert.Equal(0, information.Left);

        WireReader entered = await client.WaitForAsync("EnterWorld");
        var position = new WireReader(entered.Raw(entered.Short()));
        Assert.Equal((int)CharacterForm.Position, position.Byte());
        Assert.Equal(id, position.Long());
        position.Raw(9);
        Assert.Equal((27, 1), (position.Int(), position.Int()));

        await client.SayAsync("PlayerLanguage", WorldChannel, "es"u8.ToArray());
        Assert.True((await client.WaitForAsync("ActorSpawnPhase")).Bool());
        Assert.False((await client.WaitForAsync("ActorSpawnPhase")).Bool());
        Assert.False(_characters.Of(3).Single().IsNew);
    }

    [Fact]
    public async Task A_player_goes_back_to_its_list_puts_it_in_order_and_plays_another()
    {
        Keep("Belnador");
        Keep("Selmaris");
        using FakeClient client = await ArriveAsync("one", 2);
        long[] own = [.. _characters.Of(3).Select(character => character.Id)];
        await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(own[0]).LongText("Belnador").ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "es"u8.ToArray());
        await client.WaitForAsync("ActorSpawnPhase");

        await client.SayAsync("LeaveWorldRequest", WorldChannel, [0]);
        await client.WaitForAsync("CharacterList");
        await client.SayAsync("CharacterSwapRequest", Channel, new WireWriter().Long(own[0]).Long(own[1]).ToArray());
        Assert.True((await client.WaitForAsync("CharactersSwapped")).Bool());
        Assert.Equal(own.Reverse(), _characters.Of(3).Select(character => character.Id));

        await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(own[1]).LongText("Selmaris").ToArray());
        await client.WaitForAsync("EnterWorld");
    }

    [Fact]
    public async Task A_taken_or_a_bad_name_and_one_too_many_are_refused_with_the_clients_own_codes()
    {
        Keep("Belnador");
        using FakeClient first = await ArriveAsync("one", 1);
        Assert.Equal(103, await CreateAsync(first, "x"));
        Keep("Toralin");
        Assert.Equal(104, await CreateAsync(first, "Selmaris"));

        using FakeClient other = await ArriveAsync("other", 0);
        Assert.Equal(102, await CreateAsync(other, "BELNADOR"));
        Assert.Empty(_characters.Of(5));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Whoever_wants_no_tutorial_begins_in_Astrub(bool tutorial)
    {
        using FakeClient client = await ArriveAsync("one", 0);
        Assert.Equal(0, await CreateAsync(client, "Belnador", tutorial));
        WakfuSettings settings = new();
        var created = Assert.Single(_characters.Of(3));
        Assert.Equal(tutorial ? settings.Start : new Server.World.Place(895, 0, 0, 0), created.Place);
        Assert.Equal(Jondo.Wakfu.Server.Data.Experience.Of(tutorial ? 1 : 6), created.Experience);
    }

    [Fact]
    public async Task A_new_character_begins_with_what_the_operator_says()
    {
        _rules = new WakfuRules { StartingLevel = 50, StartingKamas = 1234, WelcomeMessage = "Welcome to the server", CharactersPerAccount = 1 };
        using (FakeClient client = await ArriveAsync("one", 0))
        {
            Assert.Equal(0, await CreateAsync(client, "Belnador"));
            Assert.Equal(1234, (await client.WaitForAsync("AccountKamas")).Long());
            await client.WaitForAsync("EnterWorld");
            Assert.Equal(Jondo.Wakfu.Server.Data.Experience.Of(50), Assert.Single(_characters.Of(3)).Experience);
            await client.SayAsync("PlayerLanguage", Channel, new WireWriter().ShortText("en").ToArray());
            byte[] said = (await client.WaitForAsync("VicinityChat")).Rest();
            Assert.Contains("Welcome to the server", System.Text.Encoding.UTF8.GetString(said));
        }

        // It is given once, and there is no room for another.
        using FakeClient again = await ArriveAsync("one", 1);
        Assert.Equal(104, await CreateAsync(again, "Toralin"));
        await again.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(_characters.Of(3).Single().Id).LongText("Belnador").ToArray());
        Assert.Equal(1234, (await again.WaitForAsync("AccountKamas")).Long());
    }

    [Fact]
    public async Task The_client_hears_of_the_options_of_the_server_before_its_characters()
    {
        using FakeClient client = await FakeClient.EnterAsync(_server.Port, "one");
        var options = new WireReader((await client.WaitForAsync("SystemConfiguration")).Block());
        Dictionary<int, string> told = Enumerable.Range(0, options.Int()).ToDictionary(_ => (int)options.Short(), _ => options.LongText());
        Assert.Equal(("false", "true", "2"), (told[15], told[2901], told[16]));
        Assert.Equal("25000000", told[613]);
        await client.WaitForAsync("CharacterList");
        Assert.True(_server.IsHere(3));
        Assert.False(_server.IsHere(5));
    }

    [Fact]
    public async Task Nobody_deletes_or_plays_the_character_of_another()
    {
        WakfuCharacter owned = Keep("Belnador");
        using FakeClient thief = await ArriveAsync("other", 0);
        await thief.SayAsync("CharacterDeletionRequest", Channel, new WireWriter().Long(owned.Id).ToArray());
        WireReader answer = (await thief.HearAsync("CharacterDeletionResult"))!;
        Assert.Equal((owned.Id, (byte)1), (answer.Long(), answer.Byte()));
        await thief.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(owned.Id).LongText("Belnador").ToArray());
        Assert.Equal(1, (await thief.HearAsync("CharacterSelectionResult"))!.Byte());

        using FakeClient owner = await ArriveAsync("one", 1);
        await owner.SayAsync("CharacterDeletionRequest", Channel, new WireWriter().Long(owned.Id).ToArray());
        answer = (await owner.HearAsync("CharacterDeletionResult"))!;
        Assert.Equal((owned.Id, (byte)0), (answer.Long(), answer.Byte()));
        Assert.Empty(_characters.Of(3));
    }

    [Fact]
    public void The_order_the_player_leaves_is_kept()
    {
        long[] ids = [Keep("Belnador").Id, Keep("Toralin").Id, Keep("Selmaris").Id];
        _characters.Sort(3, [ids[2], ids[0], ids[1]]);
        Assert.Equal([ids[2], ids[0], ids[1]], _characters.Of(3).Select(character => character.Id));
    }

    [Theory]
    [InlineData("Belnador", true)]
    [InlineData("Bel-Nador d'Or", true)]
    [InlineData("Belnador-", false)]
    [InlineData("Bel--nador", false)]
    [InlineData("Bel1ador", false)]
    [InlineData("Bela", false)]
    public void Names_follow_the_rules_of_the_creation_screen(string name, bool valid) =>
        Assert.Equal(valid, CharacterNames.IsValid(name));

    [Fact]
    public void Every_name_made_up_is_a_valid_one()
    {
        var random = new Random(1);
        Assert.All(Enumerable.Range(0, 500), _ => Assert.True(CharacterNames.IsValid(CharacterNames.MakeUp(random))));
    }

    /// <summary>A character of the account that signs in as "one".</summary>
    private WakfuCharacter Keep(string name) =>
        _characters.Add(new WakfuCharacter(0, 3, name, 1, Look, new WakfuSettings().Start))!;

    private static async Task<int> CreateAsync(FakeClient client, string name, bool tutorial = true)
    {
        await client.SayAsync("CharacterCreationRequest", Channel,
            new WireWriter().Long(-1).Short(8).ShortText(name).Bool(tutorial).Short(Look.Length).Raw(Look).ToArray());
        return (await client.HearAsync("CharacterCreationResult"))!.Byte();
    }

    private async Task<FakeClient> ArriveAsync(string login, int characters)
    {
        (FakeClient client, WireReader list) = await FakeClient.ArriveAsync(_server.Port, login);
        Assert.Equal(characters, list.Byte());
        return client;
    }
}
