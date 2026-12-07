using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server.Handlers;
using JobExperience = Jondo.Unity.Server.Managers.JobExperience;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class ArtisanDirectoryTests
{
    [Theory]
    [InlineData(0, Gender.Male)]
    [InlineData(1, Gender.Female)]
    public async Task Reader_gets_list_and_live_updates_for_the_selected_job(int sex, Gender gender)
    {
        const int job = 28;
        var codec = new GameCodec();
        var replies = new List<GameEvent>();
        var reader = new GameSession(codec, packet => { replies.Add((GameEvent)codec.Decode(packet).Content); return Task.CompletedTask; });
        var artisan = new GameSession(codec, _ => throw new InvalidOperationException("Unexpected reply to artisan"));
        reader.BindAccount(99_000_210, 1);
        reader.State.CharacterId = reader.AccountId;
        reader.EnterWorld();
        artisan.BindAccount(99_000_211, 1);
        artisan.State.CharacterId = artisan.AccountId;
        artisan.State.CharacterName = "Artisan-01";
        artisan.State.Sex = sex;
        artisan.State.MapId = 212600322;
        artisan.State.Breed = 20;
        artisan.State.CrafterSettings[job] = new(1, true, true);
        artisan.State.Jobs[job] = new JobExperience.Progress { JobId = job, Experience = JobExperience.Floor(20) };
        artisan.EnterWorld();
        try
        {
            Assert.True(SessionRegistry.Register(reader));
            Assert.True(SessionRegistry.Register(artisan));
            Assert.Equal(GameEntryResult.Handled, await GameNodeProxy.DispatchTypedAsync(reader,
                new(new JobCrafterDirectoryListRequest(job), 1), new(reader, new GameEntryBackend())));
            var entries = Assert.IsType<JobCrafterDirectoryListEvent>(Assert.Single(replies)).Entries;
            var entry = Assert.Single(entries, e => e.Player?.PlayerId == artisan.CharacterId);
            Assert.Equal(new JobCrafterDirectoryJob(job, 1, true, 20), entry.Job);
            Assert.Equal("Artisan-01", entry.Player!.PlayerName);
            Assert.Equal(20, entry.Player.BreedId);
            Assert.Equal(artisan.MapId, entry.Player.Coordinates!.MapId);
            Assert.Equal(gender, entry.Player.Gender);
            Assert.False(entry.Player.CanCraftLegendary);

            replies.Clear();
            await ArtisanHandler.AnnounceAsync(artisan, job + 1, listed: true);
            Assert.Empty(replies);
            artisan.State.CrafterSettings[job] = new(10, false, true);
            await ArtisanHandler.AnnounceAsync(artisan, job, listed: true);
            Assert.Equal(entry with { Job = new(job, 10, false, 20) },
                Assert.IsType<JobCrafterDirectoryEntryUpdateEvent>(Assert.Single(replies)).Entry);
            replies.Clear();
            await ArtisanHandler.LeftAsync(artisan);
            Assert.Equal(new JobCrafterDirectoryEntryRemoveEvent(artisan.CharacterId), Assert.Single(replies));
        }
        finally
        {
            SessionRegistry.Unregister(artisan);
            SessionRegistry.Unregister(reader);
        }
    }
}
