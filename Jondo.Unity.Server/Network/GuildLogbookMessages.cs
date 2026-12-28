using System.Text;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using static Jondo.Unity.Server.Network.GuildLogProtocol;

namespace Jondo.Unity.Server.Network;

/// <summary>Read the historical GuildLog.Field/Details storage format independently of the session codec.</summary>
internal static class GuildLogbookMessages
{
    internal static GuildLogbookEvent Snapshot(IEnumerable<GuildStore.LogEntry> entries)
    {
        var tabs = entries.ToLookup(e => e.Tab);
        GuildLogbookEntry[] Tab(GuildStore.LogTab tab) => tabs[tab].OrderBy(e => e.WhenMs).TakeLast(LinesPerTab)
            .Select(e => new GuildLogbookEntry(checked((int)e.GuildId), e.WhenMs, Activity(e))).ToArray();
        return new(Tab(GuildStore.LogTab.General), Tab(GuildStore.LogTab.Missions),
            Tab(GuildStore.LogTab.Raids), Tab(GuildStore.LogTab.Chest));
    }

    private static GuildLogbookEntryCase Activity(GuildStore.LogEntry entry)
    {
        var d = new Details(entry.Details);
        return entry.Field switch
        {
            ChestTabUnlocked => new GuildLogbookEntryCaseUnlockNewTabActivity(new()),
            LevelUp => new GuildLogbookEntryCaseLevelUpActivity(new(d.Int(2))),
            PlayerFlow => new GuildLogbookEntryCasePlayerFlowActivity(new(d.Id(2), d.Text(3), (Flow)d.Int(4) switch
            {
                Flow.Joined => GuildPlayerFlowEventType.Join, Flow.Left => GuildPlayerFlowEventType.Leave,
                Flow.ApplicationRefused => GuildPlayerFlowEventType.ApplyRefused,
                _ => throw new InvalidDataException("Invalid guild member activity"),
            })),
            RankChange => new GuildLogbookEntryCaseRankActivity(new(d.Rank(), (RankAction)d.Int(2) switch
            {
                RankAction.Created => GuildRankActivityType.Creation, RankAction.Updated => GuildRankActivityType.Update,
                RankAction.Deleted => GuildRankActivityType.Delete,
                _ => throw new InvalidDataException("Invalid guild rank activity"),
            })),
            PlayerRank => new GuildLogbookEntryCasePlayerRankUpdateActivity(new(d.Rank(), d.Id(2), d.Id(3), d.Text(4), d.Text(5))),
            WeeklyStep => new GuildLogbookEntryCaseWeeklyStepActivity(new(d.Int(1), d.Int(2))),
            NextWeekly => new GuildLogbookEntryCaseUpdateNextWeeklyActivity(new(d.Id(2), d.Int(3), d.Text(5))),
            MissionConfiguration => new GuildLogbookEntryCaseMissionConfigurationActivity(new(d.Id(1), d.Text(2))),
            MissionComplete => new GuildLogbookEntryCaseMissionCompleteActivity(new(d.Id(1), d.Text(2), d.Int(3))),
            MissionReroll => new GuildLogbookEntryCaseMissionRerollActivity(new(d.Int(1), d.Id(2), d.Text(3), d.Int(4))),
            RaidPurchase => new GuildLogbookEntryCaseRaidPurchaseActivity(new(d.Int(1), d.Text(3), d.Text(4), d.Id(5))),
            GuildLogProtocol.RaidFinished => new GuildLogbookEntryCaseRaidFinishedActivity(new(d.Int(1), d.Text(4))),
            RaidDescription => new GuildLogbookEntryCaseRaidUpdateDescriptionActivity(new(d.Id(1), d.Int(2), d.Text(3), d.Text(4), d.Text(5))),
            RaidCaptain => new GuildLogbookEntryCaseRaidUpdateCaptainActivity(new(d.Id(1), d.Text(2), d.Int(3), d.Text(4), d.Text(5), d.Id(6))),
            RaidKicked => new GuildLogbookEntryCaseRaidKickedActivity(new(d.Id(2), d.Text(3), d.Id(4), d.Text(5), d.Int(6), d.Text(7))),
            Chest => new GuildLogbookEntryCaseChestActivity(new(d.Int(2), d.Item(), d.Int(4), d.Int(5), d.Text(7), d.Id(8),
                (ChestMove)d.Int(9) switch
                {
                    ChestMove.Deposit => GuildChestEventType.Deposit, ChestMove.Withdraw => GuildChestEventType.Withdraw,
                    ChestMove.Transfer => GuildChestEventType.Transfer,
                    _ => throw new InvalidDataException("Invalid guild chest activity"),
                })),
            _ => throw new InvalidDataException($"Unknown guild log activity {entry.Field}"),
        };
    }

    private sealed class Details(byte[] bytes)
    {
        private readonly List<ProtoField> fields = ProtoMessage.Parse(bytes).Fields;
        internal long Id(int n) => fields.LastOrDefault(f => f.FieldNumber == n && f.WireType == 0)?.VarIntValue ?? 0;
        internal int Int(int n) => unchecked((int)Id(n));
        private byte[]? Bytes(int n) => fields.LastOrDefault(f => f.FieldNumber == n && f.WireType == 2)?.BytesValue;
        internal string Text(int n) => Encoding.UTF8.GetString(Bytes(n) ?? []);
        internal RankInformation? Rank() => Bytes(1) is { } data ? new Details(data).RankValue() : null;
        private RankInformation RankValue() => new(Text(2), null, null, Int(5));

        internal ObjectItem? Item()
        {
            if (Bytes(3) is not { } data) return null;
            var item = new Details(data);
            var effects = item.fields.Where(f => f.FieldNumber == 2 && f.WireType == 2)
                .Select(f => new Details(f.BytesValue).Effect()).ToArray();
            return new(item.Int(1), effects, item.Int(3), item.Int(4), []);
        }

        // Inverse of ItemEffectMessages.Write for saved chest moves, including selected zero.
        private ObjectEffect Effect()
        {
            var field = fields.LastOrDefault(f => f.FieldNumber is >= 1 and <= 6);
            var v = new Details(field?.BytesValue ?? []);
            return new(Int(11), field?.FieldNumber switch
            {
                1 => new ObjectEffectCaseValueString(Text(1)),
                2 => new ObjectEffectCaseValueDate(new(v.Int(1), v.Int(2), v.Int(3), v.Int(4), v.Int(5))),
                3 => new ObjectEffectCaseValueDurationMinutes(Id(3)),
                4 => new ObjectEffectCaseValueInt(Int(4)),
                5 => new ObjectEffectCaseValueMinMax(new(v.Int(1), v.Int(2))),
                6 => new ObjectEffectCaseValueDice(new(v.Int(1), v.Id(2), v.Int(3))),
                _ => new ObjectEffectCaseNone(),
            });
        }
    }
}
