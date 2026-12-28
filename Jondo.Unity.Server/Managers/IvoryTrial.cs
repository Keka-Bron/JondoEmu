using Jondo.Unity.World.Fights;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Maps;

namespace Jondo.Unity.Server.Managers;

// Optional 3.6 adaptation. The client predates Gobdakal and the dedicated arenas.
internal sealed class IvoryTrial(int region, int level) : FightRules
{
    private static readonly long[] Arenas = [87296515, 157552640, 116392450, 5242886];
    private static readonly int[][] Groups =
    [
        [252,118,119,119,163,166], [2960,4151,213,214],
        [180,99,99,97], [1027,1065,1067,1022]
    ];

    internal static int RegionAt(long map) => Array.FindIndex(IvoryColumns.Places, p => p.Map == map);
    internal static bool Offered(long map, int tier, bool plan, bool enabled)
        => enabled && plan && RegionAt(map) >= 0 && tier is 75 or 130 or 200;

    internal static async Task<bool> Start(GameSession session, string text)
    {
        if (!text.TrimStart().StartsWith(".eveil ", StringComparison.OrdinalIgnoreCase)) return false;
        using var context = SessionContext.Push(session);
        var state = session.State;
        if (!int.TryParse(text.Trim().Substring(7), out int tier)
            || !Offered(state.MapId, tier, state.ElementsUsed.Contains(IvoryColumns.Plan),
                EventSettings.Current.IvoryTrials && IvoryColumns.Active(DateTimeOffset.UtcNow))
            || state.IsInFight || state.OpenDialogueNpcId > 0 || !session.IsInWorld)
        {
            await session.SendAsync(InfoMessages.Notice("Expédition indisponible. Après le plan de Joris, choisis .eveil 75, 130 ou 200 devant une colonne active."));
            return true;
        }
        if (await Jail.KeepsInAsync(session)) return true;
        int i = RegionAt(state.MapId);
        if (i < 0) return true;
        var group = MobSpawnManager.ComposeOffMap(Groups[i].Select(x => (x, x is 163 or 166 ? Math.Min(tier,160)/20-1 : 4)));
        if (group == null || group.Members.Count != Groups[i].Length || MapManager.GetMapInfo(Arenas[i]) == null)
        {
            await session.SendAsync(InfoMessages.Notice("Carte ou groupe de l’Éveil indisponible."));
            return true;
        }
        await Handlers.FightHandler.InitiateFightFromMobCollision(session.Stream, group, state.MapId,
            arenaMapId: Arenas[i], rules: new IvoryTrial(i,tier), defeatFree: true, questFight: true, solo: true);
        return true;
    }

    internal int PoisonUntil;
    internal Buff? Penalty;
    internal int Region => region;
    internal int Level => level;
    internal int Lights => level switch { 75 => 40, 130 => 60, 200 => 120, _ => 0 };
    public override bool HayRetos => false;
    public override int RelojDeColocacion => 450;
    public override int TipoDelKam => 4;
    public override bool EnfrenteHayMonstruos => true;
    public override bool ReparteBotin => false;
    public override bool PagaElKoliseo => false;
    public override bool BorraElGrupoAlGanar => false;
    public override bool AvanzaDeSala => false;
    public override bool DefeatCosts => false;
    public override string Nombre => "Expédition de l’Éveil";
    internal readonly HashSet<int> Centres = [];
    internal readonly HashSet<long> Marked = [];
    internal readonly HashSet<long> Shields = [];
    private readonly HashSet<long> credited = [];
    internal void Credit(long character)
    {
        if(character<=0 || !IvoryColumns.Active(DateTimeOffset.UtcNow)
            || !SessionContext.State.ElementsUsed.Contains(IvoryColumns.Plan)) return;
        lock(credited)
        {
            if(!credited.Add(character))return;
            int k=Region+1;
            Achievements.SetTally("Iv",k,Achievements.Tally("Iv",k)+Lights);
        }
    }
    internal bool InCircle(int cell) => Centres.Any(origin=>MapGeometry.Distance(origin,cell)<=2);
    internal void Lost(Fighter victim)
    {
        if(level>=130 && (victim.IsMonster || victim.EsInvocado)) Centres.Add(victim.CellId);
    }
    internal void Refresh(FightInstance fight, int state)
    {
        // Proximity is configurable because the original range is undocumented.
        var live=fight.Rojo.Where(x=>x.IsAlive && Marked.Contains(x.Id)).ToList();
        foreach(var x in live)
        {
            bool near=live.Any(y=>x!=y && MapGeometry.Distance(x.CellId,y.CellId)<=Math.Clamp(EventSettings.Current.IvoryNearCells,1,6));
            if(near && !x.Buffs.TieneEstado(state))
            {
                x.Buffs.PonerEstado(state);
                Shields.Add(x.Id);
            }
            if(!near && Shields.Remove(x.Id))x.Buffs.QuitarEstado(state);
        }
    }
    internal bool Exposed(FightInstance fight, Fighter who)
    {
        if(level!=200 || !who.IsAlive || who.Id!=fight.OpenerId) return false;
        var (x,y)=MapGeometry.CellToPoint(who.CellId);
        return fight.Todos.Any(t=>{
            var (tx,ty)=MapGeometry.CellToPoint(t.CellId);
            return t.Id!=who.Id && t.IsAlive && (tx==x || ty==y);
        });
    }
}
