using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>What a player wears may change until the fight starts: its fighter takes the new sheet and look.</summary>
internal sealed partial class Dofus2Fight
{
    public bool InPlacement => _phase == Phase.Placement;

    public async Task RedressAsync(Dofus2Player player)
    {
        await _lock.WaitAsync();
        try
        {
            int at = _fighters.FindIndex(f => f.Player == player);
            if (_phase != Phase.Placement || at < 0) return;
            var old = _fighters[at];
            int life = player.MaxLife;
            _fighters[at] = new Dofus2Fighter
            {
                Id = old.Id, Team = old.Team, Player = player, Level = old.Level, Look = Dofus2World.LookOf(player),
                Cell = old.Cell, Direction = old.Direction, Gone = old.Gone,
                Life = Arena ? life : Math.Clamp(life - (old.MaxLife - old.Life), 1, life), MaxLife = life,
                Ap = player.ActionPoints, MaxAp = player.ActionPoints, Mp = player.MovementPoints, MaxMp = player.MovementPoints,
                Initiative = Dofus2World.InitiativeOf(player),
            };
            _lifeBefore[old.Id] = player.Life;
            await SendAsync(new GameFightRefreshFighterMessage { Informations = _fighters[at].Informations() });
        }
        finally { _lock.Release(); }
    }
}
