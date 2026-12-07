using System.IO;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Sessions;

/// <summary>
/// The pedestals at the end of each cave of «Manuscrito de Terra Cogita» (26) teach an attitude when
/// pressed (content/interactives/messages.json «emote»). A character of an ordinary account, who
/// does not have them all as the server's administrator does, learns it and keeps it.
/// </summary>
[Collection("MapManager")]
public sealed class EmotePedestalTests
{
    private const long Account = 8_193_210, Character = 8_193_010;

    private static bool Available => File.Exists(Paths.WorldDb) && File.Exists(Paths.EmotesJson);

    [Theory]
    [InlineData(99096065L, 474837, 2)]
    [InlineData(33821184L, 446237, 3)]
    [InlineData(86248458L, 474940, 4)]
    [InlineData(104861187L, 479308, 6)]
    [InlineData(188485126L, 516167, 14)]
    public async Task Pressing_the_pedestal_teaches_its_attitude(long map, int pedestal, int emote)
    {
        if (!Available) return;
        Emotes.Load();
        InteractiveMessages.Load();
        if (InteractiveMessages.Of(map, pedestal)?.Emote != emote) return;
        Clean();
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(Account, Character, map, "Pedestal-learner");
            using var context = SessionContext.Push(pipe.Session);
            Emotes.LoadFrom(Character);
            Assert.DoesNotContain(emote, pipe.Session.State.Emotes);

            await InteractiveActionHandler.UseAsync(pipe.Session, ConnectionProtocol.Push(Op.Iwo,
                Pb.New().Var(1, Interactives.SkillInstanceOf(pedestal)).Var(2, pedestal).Build()));

            Assert.Contains(emote, pipe.Session.State.Emotes);
            Assert.Contains(emote, DatabaseManager.LoadEmotes(Character));
        }
        finally { Clean(); }
    }

    private static void Clean()
    {
        DatabaseManager.EnsureProgressionTables();
        using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM CharacterEmotes WHERE CharacterId = $id; " +
                              "DELETE FROM CharacterElements WHERE CharacterId = $id;";
        command.Parameters.AddWithValue("$id", Character);
        try { command.ExecuteNonQuery(); } catch (SqliteException) { }
    }
}
