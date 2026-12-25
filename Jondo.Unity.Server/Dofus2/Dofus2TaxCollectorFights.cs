using System.Collections.Concurrent;
using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// Attacking a guild's collector and defending it: the alert to the guild, the places its members take in the social
/// window (GuildFight*), and what becomes of the collector. The fight itself is a guarded one (Dofus2FightGuarded.cs).
/// </summary>
internal sealed partial class Dofus2Guilds
{
    /// <summary>The members that can defend; the client counts the collector itself as the eighth.</summary>
    private const int DefenceSlots = 7;

    /// <summary>How long a collector that survived is left alone.</summary>
    private static readonly TimeSpan Truce = TimeSpan.FromMinutes(5);

    private const int CollectorFight = 5, CollectorPoints = 6, CollectorSteps = 5;

    private sealed class Defence(Dofus2Collector collector, Dofus2Player attacker)
    {
        public Dofus2Collector Collector { get; } = collector;
        public Dofus2Player Attacker { get; } = attacker;
        public List<Dofus2Player> Allies { get; } = [];
        public DateTime Started { get; } = DateTime.UtcNow;
        public volatile bool Fighting;

        public ProtectedEntityWaitingForHelpInfo Waiting(int slots) => WaitingSince(Started, slots);

        public TaxCollectorFightersInformation Fighters()
        {
            lock (Allies)
                return new TaxCollectorFightersInformation
                {
                    CollectorId = (int)Collector.Id, AllyCharactersInformations = [.. Allies.Select(PlusLook)],
                    EnemyCharactersInformations = [PlusLook(Attacker)],
                };
        }
    }

    private static readonly ConcurrentDictionary<long, Defence> Defences = new();

    private static Defence? DefenceOf(Dofus2Collector collector) => Defences.GetValueOrDefault(collector.Id);
    private static bool InFight(Dofus2Collector collector) => Defences.ContainsKey(collector.Id);

    /// <summary>The client's clock of an attack: the time left and the whole of it, in tenths of a second.</summary>
    private static ProtectedEntityWaitingForHelpInfo WaitingSince(DateTime started, int slots) => new()
    {
        TimeLeftBeforeFight = (int)Math.Max(0, (started + Dofus2Fight.HelpTime - DateTime.UtcNow).TotalMilliseconds / 100),
        WaitTimeForPlacement = (int)(Dofus2Fight.HelpTime.TotalMilliseconds / 100), NbPositionForDefensors = (uint)slots,
    };

    private static CharacterMinimalPlusLookInformations PlusLook(Dofus2Player player) => new()
    {
        Id = (uint)player.ActorId, Level = (uint)player.Level, Name = player.Character.Name, EntityLook = Dofus2World.LookOf(player),
    };

    // ----- attacking ------------------------------------------------------------------------------------------

    private static async Task AttackCollectorAsync(Dofus2Player player, int actorId)
    {
        if (CollectorAt(player, actorId) is not { } collector || InFight(collector) || IsBusy(player)
            || Dofus2GuildStore.Guild(collector.GuildId) is not { } guild
            || Dofus2GuildStore.Member(player.Character.Id)?.GuildId == guild.Id) return;
        if (IsCollected(collector)) { await SayAsync(player, 1, 180); return; }
        if (AttackDelay(collector) is > 0 and var minutes) { await SayAsync(player, 1, 290, $"{minutes}"); return; }
        var defence = new Defence(collector, player);
        lock (Collections) if (IsCollected(collector) || !Defences.TryAdd(collector.Id, defence)) return;

        await HideCollectorAsync(collector);
        if (!await StartAsync(player, new CollectorGuardian(defence, guild), async () =>
            {
                Defences.TryRemove(collector.Id, out _);
                await ShowCollectorAsync(collector);
            })) return;
        var place = BasicOf(collector);
        await ToGuildAsync(guild.Id,
            new TaxCollectorAttackedMessage
            {
                FirstNameId = place.FirstNameId, LastNameId = place.LastNameId, WorldX = place.WorldX, WorldY = place.WorldY,
                MapId = place.MapId, SubAreaId = place.SubAreaId,
            },
            // The client puts the fighters into the collector it knows as waiting for help: its state goes first.
            new TaxCollectorMovementAddMessage { Informations = InformationsOf(collector) },
            new GuildFightPlayersEnemiesListMessage { FightId = collector.Id, PlayerInfo = [PlusLook(player)] });
    }

    /// <summary>A guardian that knows whether its fight took it in.</summary>
    internal abstract class Watched : Dofus2FightGuardian
    {
        public bool Placed { get; private set; }

        protected abstract Dofus2Fighter Stand(int cell);

        public override Dofus2Fighter Fighter(int cell)
        {
            var fighter = Stand(cell);
            Placed = true;
            return fighter;
        }
    }

    /// <summary>
    /// Starts the fight over a collector or a prism. When it does not begin, because the attacker was taken into
    /// another meanwhile or something failed, what was made ready for it is undone: left as attacked, nobody could
    /// ever attack it, use it or see it again.
    /// </summary>
    internal static async Task<bool> StartAsync(Dofus2Player player, Watched guardian, Func<Task> undo)
    {
        try
        {
            await Dofus2Fight.StartGuardedAsync(player, guardian);
            if (guardian.Placed) return true;
            Dofus2Log.Warn(Tag, "an attack did not begin: the attacker was already in a fight");
        }
        catch (Exception e)
        {
            Dofus2Log.Warn(Tag, $"an attack could not begin: {e}");
            // Nobody will call its defenders in, and it cannot begin without that: the attacker is let out of it.
            if (guardian.Placed && player.Fight is { } broken)
                try { await broken.HandleAsync(player, new GameContextQuitMessage()); }
                catch (Exception again) { Dofus2Log.Warn(Tag, $"nor be left: {again.Message}"); }
        }
        await undo();
        return false;
    }

    // ----- defending ------------------------------------------------------------------------------------------

    private static async Task JoinDefenceAsync(Dofus2Player player, int uid, long replacedId)
    {
        if (!Defences.TryGetValue(uid, out var defence) || defence.Fighting
            || Dofus2GuildStore.Member(player.Character.Id) is not { } member || member.GuildId != defence.Collector.GuildId) return;
        if (IsBusy(player)) { await SayAsync(player, 1, 217); return; }
        Dofus2Player? out_ = null;
        lock (defence.Allies)
        {
            if (defence.Allies.Contains(player)) return;
            if (defence.Allies.Count >= DefenceSlots)
            {
                out_ = defence.Allies.FirstOrDefault(p => p.Character.Id == replacedId);
                if (out_ is null || !member.May(Dofus2GuildRules.PrioritizeDefence)) return;
                defence.Allies.Remove(out_);
            }
            defence.Allies.Add(player);
        }
        foreach (var other in Defences.Values.Where(d => d != defence)) await LeaveAsync(other, player);
        if (out_ is not null) await SayLeftAsync(defence, out_);
        await ToGuildAsync(defence.Collector.GuildId, new GuildFightPlayersHelpersJoinMessage { FightId = uid, PlayerInfo = PlusLook(player) });
    }

    private static async Task LeaveDefenceAsync(Dofus2Player player, int uid, long characterId)
    {
        if (!Defences.TryGetValue(uid, out var defence) || defence.Fighting
            || Dofus2GuildStore.Member(player.Character.Id) is not { } member || member.GuildId != defence.Collector.GuildId) return;
        // The window asks it of whoever's place was clicked: sending another away is for those who order the defence.
        if (characterId != player.Character.Id && !member.May(Dofus2GuildRules.PrioritizeDefence)) return;
        Dofus2Player? leaver;
        lock (defence.Allies) leaver = defence.Allies.FirstOrDefault(p => p.Character.Id == characterId);
        if (leaver is not null) await LeaveAsync(defence, leaver);
    }

    private static async Task LeaveAsync(Defence defence, Dofus2Player player)
    {
        bool left;
        lock (defence.Allies) left = !defence.Fighting && defence.Allies.Remove(player);
        if (left) await SayLeftAsync(defence, player);
    }

    private static Task SayLeftAsync(Defence defence, Dofus2Player player) => ToGuildAsync(defence.Collector.GuildId,
        new GuildFightPlayersHelpersLeaveMessage { FightId = defence.Collector.Id, PlayerId = (uint)player.ActorId });

    /// <summary>A character that goes (from the game, or from its guild) gives up its places.</summary>
    private static async Task ForgetDefencesAsync(Dofus2Player player)
    {
        foreach (var defence in Defences.Values) await LeaveAsync(defence, player);
        await ForgetSiegesAsync(player);
    }

    // ----- the fight ------------------------------------------------------------------------------------------

    /// <summary>The collector as a fighter: the guild's level in life and damage, the spells the guild taught it.</summary>
    internal static Dofus2Fighter CollectorFighter(Dofus2Collector collector, Dofus2Guild guild, int cell)
    {
        int level = guild.Level, life = Dofus2GuildRules.CollectorLife(level);
        var look = Dofus2Looks.Parse(CollectorLook);
        var kind = new Dofus2MonsterKind(0, look, [new Dofus2MonsterGrade(1, level, life, CollectorPoints, CollectorSteps, 0, 0, 0, 0, 0, 0)], CanTackle: true)
        {
            Spells = [.. guild.Spells.Where(s => s.Value > 0).Select(s => (s.Key, (IReadOnlyList<int>)[s.Value]))],
        };
        var fighter = new Dofus2Fighter
        {
            Id = -1, Team = 1, Kind = kind, Grade = 1, Level = level, Look = look, Cell = cell, Direction = 5,
            Life = life, MaxLife = life, Ap = CollectorPoints, MaxAp = CollectorPoints, Mp = CollectorSteps, MaxMp = CollectorSteps,
            Initiative = level, CollectorNames = ((uint)collector.FirstName, (uint)collector.LastName),
        };
        fighter.Buffs.Add(new Dofus2Buff
        {
            Uid = 0, EffectId = 112, SpellId = 0, Source = fighter, AliveSource = fighter.Id, Turns = -1, Stat = "damage", Delta = level,
            Row = new Dofus2EffectRow(112, level, 0, 0, -1, 0, 'P', 0, 0, 0),
        });
        return fighter;
    }

    private sealed class CollectorGuardian(Defence defence, Dofus2Guild guild) : Watched
    {
        private readonly Dofus2Collector _collector = defence.Collector;

        public override int FightType => CollectorFight;

        protected override Dofus2Fighter Stand(int cell) => CollectorFighter(_collector, guild, cell);

        public override async Task<IReadOnlyList<Dofus2Player>> CloseListAsync()
        {
            List<Dofus2Player> allies;
            lock (defence.Allies)
            {
                defence.Fighting = true;
                allies = [.. defence.Allies];
            }
            await ToGuildAsync(guild.Id, new TaxCollectorMovementAddMessage { Informations = InformationsOf(_collector) });
            return allies;
        }

        public override FightResultFighterListEntry Line(Dofus2Fighter fighter) =>
            new FightResultTaxCollectorListEntry { Id = fighter.Id, Level = (uint)guild.Level, GuildInfo = guild.Basic };

        public override IReadOnlyDictionary<long, (Dictionary<int, int> Loot, long Kamas)> Spoils(IReadOnlyList<Dofus2Player> attackers)
        {
            var spoils = attackers.ToDictionary(a => a.Character.Id, _ => (Loot: new Dictionary<int, int>(), Kamas: 0L));
            List<(int Gid, int Quantity)> held;
            lock (Dofus2Ledger.Gate) held = [.. _collector.Items.Select(i => (i.Gid, i.Quantity))];
            if (!Dofus2GuildStore.Remove(_collector) || attackers.Count == 0) return spoils;
            int next = 0;
            foreach (var (gid, quantity) in held)
            {
                var loot = spoils[attackers[next++ % attackers.Count].Character.Id].Loot;
                loot[gid] = loot.GetValueOrDefault(gid) + quantity;
            }
            foreach (var id in spoils.Keys.ToList()) spoils[id] = (spoils[id].Loot, _collector.Kamas / attackers.Count);
            return spoils;
        }

        public override async Task OverAsync(bool defended)
        {
            Defences.TryRemove(_collector.Id, out _);
            var place = BasicOf(_collector);
            if (!defended)
            {
                Dofus2Log.Info(Tag, $"collector {_collector.Id} of guild {guild.Id} is lost");
                await ToGuildAsync(guild.Id, new TaxCollectorAttackedResultMessage { DeadOrAlive = true, BasicInfos = place },
                    new TaxCollectorMovementRemoveMessage { CollectorId = (int)_collector.Id });
                return;
            }
            _collector.SafeUntil = DateTime.UtcNow + Truce;
            Dofus2GuildStore.Save(_collector);
            await ShowCollectorAsync(_collector);
            await ToGuildAsync(guild.Id, new TaxCollectorAttackedResultMessage { DeadOrAlive = false, BasicInfos = place },
                new TaxCollectorMovementAddMessage { Informations = InformationsOf(_collector) });
        }
    }
}
