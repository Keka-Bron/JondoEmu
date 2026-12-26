using Jondo.Wakfu.Protocol.Messages;

namespace Jondo.Wakfu.Server.Data;

/// <summary>One of the ways a territory is fought for: its world, the scene the client plays there and where each side comes in.</summary>
public sealed record BattleField(BattleKind Kind, int Scene, long World, int AttackersCome, int DefendersCome);

/// <summary>A territory that the nations fight for.</summary>
/// <param name="Place">Its name, among the client's texts.</param>
/// <param name="Levels">Those it may be fought at, each the highest of its bracket.</param>
public sealed record BattleTerritory(int Id, int Place, IReadOnlyList<BattleField> Fields, IReadOnlyList<int> Levels)
{
    public static IReadOnlyList<BattleTerritory> All(string clientFolder) =>
        [.. GameTable.Open(clientFolder, TableId.Battleground).Rows(row => new BattleTerritory(row.Int(), row.Int(),
            row.Many(() =>
            {
                row.Int();
                var kind = (BattleKind)row.Int();
                int scene = row.Int(), world = row.Int(), attackers = row.Int(), defenders = row.Int();
                row.Int();                               // the name of the field
                return new BattleField(kind, scene, world, attackers, defenders);
            }),
            row.Many(() =>
            {
                row.Int();
                return row.Int();
            })), whole: true)];
}
