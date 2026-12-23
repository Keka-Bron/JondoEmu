using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.World.Quests;

namespace Jondo.Unity.Server.Managers;

/// <summary>Repeatable, character-specific quest gathering at NPC sites.</summary>
public static class NpcHarvests
{
    public const string AuthoredFile = "quests/npc_harvests.json";
    public sealed record Site(long Map, int Npc, long Reply, int Item, int Monster,
        string Criterion, int Alteration = 0, int CooldownMinutes = 20, int FightPercent = 50, int Grade = 0,
        int MemorialTimer = 0, int Guardians = 1);

    /// <summary>An NPC that tells where one of the resources is ready: the five pacts of Pandala and the
    /// road of the dead of «Cultures et turpitudes». Its reply points the compass at the first site
    /// the character can gather, or prints the info message <paramref name="Empty"/> when none is.</summary>
    public sealed record Pact(long Map, int Npc, long Reply, int Item, int Empty, int Alteration = 0);
    private sealed record Catalog(Site[] Sites, Pact[]? Pacts, Site[]? Memorials);
    private static Lazy<Dictionary<(long, int), Site>> _sites = new(ReadSites);
    private static Lazy<Dictionary<(long, int), Pact>> _pacts = new(ReadPacts);
    private static readonly HarvestState State = new(() => DateTime.UtcNow);
    private static Catalog? ReadCatalog()
    {
        string path = Paths.ContentFile(AuthoredFile);
        return File.Exists(path) ? JsonSerializer.Deserialize<Catalog>(File.ReadAllText(path),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) : null;
    }
    private static Dictionary<(long,int), Pact> ReadPacts()
        => (ReadCatalog()?.Pacts ?? []).Where(p => p.Map > 0 && p.Npc > 0 && p.Reply > 0 && p.Item > 0 && p.Empty > 0)
            .ToDictionary(p => (p.Map,p.Npc));
    private static Dictionary<(long,int), Site> ReadSites()
    {
        var catalog = ReadCatalog();
        var rows = (catalog?.Sites ?? []).Concat(catalog?.Memorials ?? []);
        return rows.Where(s => s.Map > 0 && s.Npc > 0 && s.Reply > 0 && s.Item > 0 &&
            s.Monster > 0 && !string.IsNullOrWhiteSpace(s.Criterion) && s.CooldownMinutes > 0 &&
            s.FightPercent is >= 0 and <= 100 && s.Grade is >= 0 and <= 5).ToDictionary(s => (s.Map,s.Npc));
    }
    public static void ForgetContent()
    {
        _sites = new(ReadSites);
        _pacts = new(ReadPacts);
    }
    public static Site? At(long map, int npc) => _sites.Value.GetValueOrDefault((map,npc));
    public static Pact? PactAt(long map, int npc) => _pacts.Value.GetValueOrDefault((map,npc));
    private static bool Sees(long character, int alteration)
        => character > 0 && (alteration == 0 || Alterations.Of(character).Any(a => a.Id == alteration));
    public static bool Visible(long map, int npc, long character)
        => At(map,npc) is { } site ? Sees(character,site.Alteration) && State.Available(character,site)
            : PactAt(map,npc) is not { } pact || Sees(character,pact.Alteration);

    /// <summary>The first site of a resource the character can gather now, or null. The order is the file's.</summary>
    internal static Site? Ready(HarvestState state, IEnumerable<Site> sites, long who, int item)
        => sites.FirstOrDefault(s => s.Item == item && state.Available(who,s));

    /// <summary>The reply of a pact: the compass on the next resource of its region, or the line that
    /// says there is none to gather. Nothing for a reply that is not a pact's.</summary>
    public static async Task PointAsync(GameSession session, long map, int npc, long reply)
    {
        if (PactAt(map,npc) is not { } pact || pact.Reply != reply) return;
        if (Ready(State,_sites.Value.Values,session.CharacterId,pact.Item) is { } site
            && MapManager.GetMapInfo(site.Map) is { } there)
            await session.SendAsync(CompassItemHandler.PointAt(there.PosX, there.PosY));
        else
            await session.SendAsync(new TextInformationEvent(TextInformationType.TextInformationMessage, pact.Empty, []));
    }
    // A memorial gives one memory directly, or two per ghost in a solo fight.
    // The pair of Bontarian ghosts uses the smaller second grade (4100 HP).
    internal static Site DrawGuardians(Site site, int draw)
        => site.MemorialTimer == 0 || draw == 0 ? site
            : site with { Guardians = 2, Grade = site.Monster == 6778 ? 1 : site.Grade };

    internal static int Quantity(Site site, bool fought, int ordinary)
        => site.MemorialTimer == 0 ? ordinary : fought ? 2 * site.Guardians : 1;

    private static async Task StampAsync(GameSession session, Site site)
    {
        if (site.MemorialTimer == 0) return;
        int previous = Equipment.HowMany(session, site.MemorialTimer);
        if (previous > 0) await Equipment.TakeAsync(session, site.MemorialTimer, previous);
        await Equipment.GiveAsync(session, site.MemorialTimer, 1);
    }

    public static bool Eligible(GameSession session, Site site)
    {
        var log = Quests.Log;
        return session.CharacterId > 0 && session.MapId == site.Map && !session.State.IsInFight &&
            log != null && QuestCriterion.Judge(site.Criterion, log) is { Broke: false, Met: true } &&
            (site.MemorialTimer == 0 || Equipment.HowMany(session, site.MemorialTimer) == 0 ||
             Equipment.MinutesSinceReceived(session, site.MemorialTimer, Jondo.Unity.World.Quests.QuestCriterion.Now) >= site.CooldownMinutes) &&
            Visible(site.Map,site.Npc,session.CharacterId);
    }
    /// <summary>Call only after verifying the actual offered reply and closing its dialogue.</summary>
    public static async Task CollectAsync(GameSession session, Site site)
    {
        long who = session.CharacterId;
        if (!Eligible(session,site) || !State.TryReserve(who,site)) return;
        bool inFight = false, consumed = false;
        try
        {
            if (Random.Shared.Next(100) < site.FightPercent)
            {
                site = DrawGuardians(site,Random.Shared.Next(2));
                var encounter = new NpcFights.Fight { NpcId = site.Npc, MapId = site.Map,
                    Reply = site.Reply, Solo = true, Monsters = Enumerable.Repeat((site.Monster, site.Grade),site.Guardians).ToArray() };
                if (await ScriptedFightHandler.StartAsync(session,encounter,site.Map))
                {
                    State.BindFight(who,session.State.FightId,site);
                    inFight = true;
                    await StampAsync(session,site);
                }
            }
            else
            {
                consumed = await Equipment.GiveAsync(session,site.Item,Quantity(site,false,Random.Shared.Next(1,3)));
                if (consumed) await StampAsync(session,site);
                if (consumed) State.Complete(who,site);
                if (consumed && DatabaseManager.GetCharacterById(who) is { } character)
                    await MapInformationService.Live.RefreshActorsAsync(session,character);
            }
        }
        finally
        {
            if (!consumed && !inFight) State.Release(who,site);
        }
    }
    // The protector already has a criterion-bearing 100% native drop for each region.
    // Replace its one-item roll, rather than adding a second independent reward.
    // This puts the harvest on the actual fight result and in its normal inventory delivery.
    internal static void RollReward(long character,long fightId,Dictionary<int,int> loot,
        Dictionary<int,int>? own)
    {
        if (State.ForFight(character,fightId) is { } site)
            ApplyReward(site,loot,own,Quantity(site,true,Random.Shared.Next(2,5)));
    }

    internal static void ApplyReward(Site site,Dictionary<int,int> loot,
        Dictionary<int,int>? own,int quantity)
    {
        if (quantity is < 2 or > 4) throw new ArgumentOutOfRangeException(nameof(quantity));
        loot[site.Item] = quantity;
        if (own != null) own[site.Item] = quantity;
    }

    public static void FightEnded(GameSession session,long fightId,bool won,IEnumerable<int> delivered)
    {
        long who = session.CharacterId;
        var site = State.TakeFight(who,fightId);
        if (site == null) return;
        if (site.MemorialTimer != 0 || won && delivered.Contains(site.Item)) State.Complete(who,site);
        else State.Release(who,site);
    }

    /// <summary>Independent cooldowns per character, map and NPC. Reservations prevent double replies.
    /// Like NpcSulks, cooldowns are in memory and survive relog, not server restarts.</summary>
    internal sealed class HarvestState(Func<DateTime> clock)
    {
        private readonly object _gate = new();
        private readonly Dictionary<(long, long, int), DateTime> _ready = new();
        private readonly HashSet<(long, long, int)> _reserved = new();
        private readonly Dictionary<(long, long), Site> _fights = new();
        private static (long,long,int) Key(long who,Site s) => (who,s.Map,s.Npc);
        private bool AvailableLocked((long,long,int) key)
        {
            if (_reserved.Contains(key)) return false;
            if (!_ready.TryGetValue(key,out var ready)) return true;
            if (clock() < ready) return false;
            _ready.Remove(key);
            return true;
        }
        internal bool Available(long who,Site site)
        {
            lock (_gate) return AvailableLocked(Key(who,site));
        }
        internal bool TryReserve(long who,Site site)
        {
            lock (_gate)
            {
                var key = Key(who,site);
                return AvailableLocked(key) && _reserved.Add(key);
            }
        }
        internal void Complete(long who,Site site,TimeSpan? delay = null)
        {
            lock (_gate)
            {
                var key = Key(who,site);
                _reserved.Remove(key);
                _ready[key] = clock().Add(delay ?? TimeSpan.FromMinutes(site.CooldownMinutes));
            }
        }
        internal void Release(long who,Site site)
        {
            lock (_gate) _reserved.Remove(Key(who,site));
        }
        internal void BindFight(long who,long fightId,Site site)
        {
            lock (_gate) _fights[(who,fightId)] = site;
        }
        internal Site? ForFight(long who,long fightId)
        {
            lock (_gate) return _fights.GetValueOrDefault((who,fightId));
        }
        internal Site? TakeFight(long who,long fightId)
        {
            lock (_gate) return _fights.Remove((who,fightId),out var site) ? site : null;
        }
    }
}
