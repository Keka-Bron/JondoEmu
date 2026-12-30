using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Microsoft.Data.Sqlite;
using Xunit;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Tests.Quests;

/// <summary>
/// Ganymede by the gobballs' pen: «You can spend more time fighting gobballs if you like, or you can move on».
/// Both replies carry the client's «starts quest 1629», and its own graph opens the next room with Qa=1629:
/// whoever stayed to train had to talk again and choose the other one.
/// </summary>
[Collection("MapManager")]
public sealed class TutorialPathChoiceTests
{
    private const long Pen = 241439745;

    [Theory]
    [InlineData(83103)]   // stay and train
    [InlineData(83104)]   // join the master
    public async Task Either_path_opens_the_way_to_the_professions_hall(int reply)
    {
        DatabaseManager.EnsureProgressionTables();
        MapManager.Initialize();
        Npcs.Initialize();
        Server.Managers.Quests.Load();
        long me = 8_965_740_000 + reply;
        await using var pipe = await ClientPipe.OpenAsync(me, me, Pen, "Path-Choice");
        using var scope = SessionContext.Push(pipe.Session);
        Forget(me);   // what an earlier run left behind
        Server.Managers.Quests.LoadFrom(me);
        var log = Server.Managers.Quests.Log!;
        Assert.NotNull(log.Start(2502));
        while (log.Run(2502)!.StepId != 3185) log.FinishStep(2502);

        var spawn = Assert.Single(Npcs.OnMap(Pen), n => n.NpcId == 7581);
        await NpcHandler.InteractAsync(pipe.Session, new Game.NpcGenericActionRequest(Npcs.Talk, Pen, (int)spawn.ContextualId));
        Assert.Contains((long)reply, pipe.Session.State.LastNpcReplies);
        await NpcHandler.ReplyAsync(pipe.Session, new(reply));

        Assert.NotNull(log.Run(1629));
        Assert.Contains(106, MapStagings.OnArrival(Pen));   // the path to the next island stands
        Forget(me);
    }

    private static void Forget(long character)
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId=$c;";
        cmd.Parameters.AddWithValue("$c", character);
        cmd.ExecuteNonQuery();
    }
}
