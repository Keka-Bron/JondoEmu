using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Nations;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>How a nation chooses who governs it.</summary>
public sealed class ElectionTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    private const int Bonta = 31, Enough = 1500;

    /// <summary>A day on which the nations vote.</summary>
    private sealed class Voting : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly CharacterStore _store = new();
    private readonly Voting _clock = new();
    private WakfuServer _server = null!;

    public Task InitializeAsync()
    {
        _server = new WakfuServer(new WakfuSettings { Port = 0 }, new FakeAccounts(), _store.Storage, _ => { }, _clock);
        _server.Start();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        _store.Dispose();
    }

    [Fact]
    public async Task Somebody_stands_is_voted_and_governs()
    {
        long staff = FakeAccounts.Staff.Length;
        long id = _store.Add(new WakfuCharacter(0, staff, "Belnador", 8, [], new Place(527, 8, 53, 0)) { IsNew = false, Nation = Bonta })!.Id;
        _store.Storage.Nations.AddScore(id, Bonta, Enough);
        _store.Storage.Items.Pay(staff, 10_000);
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, FakeAccounts.Staff);
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            await client.WaitForAsync("EnterWorld");

            WireWriter Command(byte kind) => new WireWriter().Byte(kind).Int(Bonta).Long(id);
            await client.SayAsync("NationCommand", WorldChannel, Command(NationCommand.Stand).Text("Peace").Int(0).Float(0).Short(0).ToArray());
            Assert.True((await client.WaitForAsync("CandidateAnswer")).Bool());
            await client.SayAsync("NationCommand", WorldChannel, Command(NationCommand.Vote).Long(id).ToArray());
            await client.SayAsync("NationCommand", WorldChannel, Command(NationCommand.Vote).Long(id).ToArray());       // only once
            await client.SayAsync("CandidateListRequest", WorldChannel, new WireWriter().Int(0).ToArray());
            WireReader list = await client.WaitForAsync("CandidateList");
            Assert.Equal((1, 1, id), (list.Int(), list.Int(), list.Long()));

            // Counted while it is there: it is a first governor, not one that goes on, and has its rights at once.
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");
            _clock.Now = _clock.Now.AddDays(3);
            await _server.Parts.Nations.SettleAsync();
            WireReader ends = await client.WaitForAsync("VoteEnds");
            Assert.True((ends.Long(), ends.Long(), ends.Long(), ends.Bool()).Item4);
            await client.WaitForAsync("GovernmentNow");
            Assert.Equal(id, _store.Storage.Nations.Governor(Bonta)!.CharacterId);
        }

        Standing standing = Assert.Single(_store.Storage.Nations.Candidates(Bonta, new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero)));
        Assert.Equal((id, "Peace", 1), (standing.CharacterId, standing.Slogan, standing.Votes));
    }

    private async Task<(FakeClient Client, long Id)> EnterAsync(string login, string name, int nation)
    {
        long account = login.Length;
        long id = _store.Add(new WakfuCharacter(0, account, name, 8, [], new Place(527, 8, 53, 0)) { IsNew = false, Nation = nation })!.Id;
        _store.Storage.Nations.AddScore(id, nation, Enough);
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, login);
        await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText(name).ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await client.WaitForAsync("ActorSpawnPhase");
        return (client, id);
    }

    [Fact]
    public async Task Whoever_governs_names_ministers_and_makes_allies()
    {
        const int sufokia = 33;
        const long deputy = Minister.Deputy;
        (FakeClient governor, long id) = await EnterAsync("one", "Belnador", Bonta);
        (FakeClient citizen, long other) = await EnterAsync("other", "Selmaris", Bonta);
        (FakeClient neighbour, long third) = await EnterAsync("someone", "Toralin", sufokia);
        using (governor)
        using (citizen)
        using (neighbour)
        {
            IWakfuNations nations = _store.Storage.Nations;
            nations.Stand(Bonta, _clock.Now, id, "Peace");
            nations.Vote(Bonta, _clock.Now, "other".Length, id);
            nations.Govern(Bonta, new InOffice(id, _clock.Now, "", 0));
            _clock.Now = _clock.Now.AddDays(3);
            nations.Govern(sufokia, new InOffice(third, _clock.Now, "", 0));
            byte[] name = "Selmaris"u8.ToArray();
            Task NameAsync() => governor.SayAsync("NameMinisterRequest", WorldChannel, new WireWriter().Long(deputy).Int(name.Length).Raw(name).ToArray());
            WireWriter Command(byte kind, long subject) => new WireWriter().Byte(kind).Int(Bonta).Long(subject);

            await NameAsync();
            Assert.Equal(deputy, (await citizen.WaitForAsync("MinisterAsked")).Long());
            await citizen.SayAsync("NationCommand", WorldChannel, Command(NationCommand.Answer, other).Long(deputy).Byte(2).Int(0).Float(0).ToArray());
            WireReader named = await governor.WaitForAsync("MinisterNamed");
            Assert.Equal((deputy, MinisterNamed.Refuses), (named.Long(), named.Int()));
            await NameAsync();
            await citizen.WaitForAsync("MinisterAsked");
            await citizen.SayAsync("NationCommand", WorldChannel, Command(NationCommand.Answer, other).Long(deputy).Byte(NationCommand.Yes).Int(0).Float(0).ToArray());
            named = await governor.WaitForAsync("MinisterNamed");
            Assert.Equal((deputy, MinisterNamed.None), (named.Long(), named.Int()));
            Assert.Equal(other, nations.Ministers(Bonta)[deputy]);
            await NameAsync();
            named = await governor.WaitForAsync("MinisterNamed");
            Assert.Equal((deputy, MinisterNamed.HasRank), (named.Long(), named.Int()));
            await citizen.WaitForAsync("GovernmentNow");
            await citizen.SayAsync("OpinionRequest", WorldChannel, [1]);
            await citizen.WaitForAsync("GovernmentNow");
            Assert.Equal(new NationSurvey(Bonta, 1, 1, 0), nations.Survey(Bonta));

            // The deputy asks for an alliance, and the other nation agrees; then it breaks it by itself.
            await citizen.SayAsync("DiplomacyChangeRequest", WorldChannel, new WireWriter().Int(sufokia).Byte(1).ToArray());
            await neighbour.WaitForAsync("NationsNow");
            Assert.Equal(1, nations.Links(Bonta, wanted: true)[sufokia]);
            await neighbour.SayAsync("DiplomacyChangeRequest", WorldChannel, new WireWriter().Int(Bonta).Byte(1).ToArray());
            await neighbour.WaitForAsync("NationsNow");
            Assert.Equal((1, 0), (nations.Links(sufokia, wanted: false)[Bonta], nations.Links(Bonta, wanted: true).Count));
            await neighbour.SayAsync("DiplomacyChangeRequest", WorldChannel, new WireWriter().Int(Bonta).Byte(255).ToArray());
            await neighbour.WaitForAsync("NationsNow");
            Assert.Empty(nations.Links(Bonta, wanted: false));

            await governor.SayAsync("NationCommand", WorldChannel, Command(NationCommand.Dismiss, Minister.Governor).Long(deputy).Byte(2).ToArray());
            WireReader gone = await citizen.WaitForAsync("MinisterGone");
            Assert.Equal((other, deputy), (gone.Long(), gone.Long()));
            Assert.Empty(nations.Ministers(Bonta));
        }
    }
}
