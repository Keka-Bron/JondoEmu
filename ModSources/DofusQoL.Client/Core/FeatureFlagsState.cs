using System;
using System.Text.Json;

namespace DofusQoL.Client.Core
{
    internal sealed class FeatureFlagsState
    {
        public long ConfigVersion { get; private set; }
        public bool HasServerSnapshot { get; private set; }
        public bool Enabled { get; private set; } = true;
        public bool MultiHeroInventory { get; private set; } = true;
        public bool ItemLock { get; private set; } = true;
        public bool GatherItems { get; private set; } = true;
        public bool SendToHero { get; private set; } = true;
        public bool UnifiedMarket { get; private set; } = true;
        public bool TeamLootBatchSell { get; private set; } = true;
        public bool ItemCrusher { get; private set; } = true;
        public bool RuneVault { get; private set; } = true;
        public bool RemoteBank { get; private set; } = true;
        public bool QuickTravel { get; private set; } = true;
        public bool TeamUtilities { get; private set; } = true;
        public bool DungeonSkip { get; private set; } = true;
        public bool FreeDungeonEntry { get; private set; } = true;
        public bool UniversalWorkbench { get; private set; } = true;
        public bool AccountWideJobs { get; private set; } = true;

        public bool HasAnyVisibleModule => Enabled && (MultiHeroInventory || UnifiedMarket || ItemCrusher || RuneVault || RemoteBank || QuickTravel || TeamUtilities || DungeonSkip || FreeDungeonEntry || UniversalWorkbench || AccountWideJobs);

        public event Action Changed;

        public bool UpdateFromJson(JsonElement flagsEl)
        {
            if (flagsEl.ValueKind != JsonValueKind.Object) return false;

            long version = flagsEl.TryGetProperty("version", out var vEl) && vEl.TryGetInt64(out long v) ? v : ConfigVersion;
            bool enabled = ReadBool(flagsEl, "enabled", Enabled);
            bool multiHero = ReadBool(flagsEl, "multiHeroInventory", MultiHeroInventory);
            bool itemLock = ReadBool(flagsEl, "itemLock", ItemLock);
            bool gather = ReadBool(flagsEl, "gatherItems", GatherItems);
            bool sendTo = ReadBool(flagsEl, "sendToHero", SendToHero);
            bool unifiedMarket = ReadBool(flagsEl, "unifiedMarket", UnifiedMarket);
            bool teamLootBatch = ReadBool(flagsEl, "teamLootBatchSell", TeamLootBatchSell);
            bool itemCrusher = ReadBool(flagsEl, "itemCrusher", ItemCrusher);
            bool runeVault = ReadBool(flagsEl, "runeVault", RuneVault);
            bool remoteBank = ReadBool(flagsEl, "remoteBank", RemoteBank);
            bool quickTravel = ReadBool(flagsEl, "quickTravel", QuickTravel);
            bool teamUtilities = ReadBool(flagsEl, "teamUtilities", TeamUtilities);
            bool dungeonSkip = ReadBool(flagsEl, "dungeonSkip", DungeonSkip);
            bool freeDungeonEntry = ReadBool(flagsEl, "freeDungeonEntry", FreeDungeonEntry);
            bool universalWorkbench = ReadBool(flagsEl, "universalWorkbench", UniversalWorkbench);
            bool accountWideJobs = ReadBool(flagsEl, "accountWideJobs", AccountWideJobs);

            bool changed = !HasServerSnapshot
                           || version != ConfigVersion
                           || enabled != Enabled
                           || multiHero != MultiHeroInventory
                           || itemLock != ItemLock
                           || gather != GatherItems
                           || sendTo != SendToHero
                           || unifiedMarket != UnifiedMarket
                           || teamLootBatch != TeamLootBatchSell
                           || itemCrusher != ItemCrusher
                           || runeVault != RuneVault
                           || remoteBank != RemoteBank
                           || quickTravel != QuickTravel
                           || teamUtilities != TeamUtilities
                           || dungeonSkip != DungeonSkip
                           || freeDungeonEntry != FreeDungeonEntry
                           || universalWorkbench != UniversalWorkbench
                           || accountWideJobs != AccountWideJobs;

            HasServerSnapshot = true;
            ConfigVersion = version;
            Enabled = enabled;
            MultiHeroInventory = enabled && multiHero;
            ItemLock = MultiHeroInventory && itemLock;
            GatherItems = MultiHeroInventory && gather;
            SendToHero = MultiHeroInventory && sendTo;
            UnifiedMarket = enabled && unifiedMarket;
            TeamLootBatchSell = UnifiedMarket && teamLootBatch;
            ItemCrusher = enabled && itemCrusher;
            RuneVault = enabled && runeVault;
            RemoteBank = enabled && remoteBank;
            QuickTravel = enabled && quickTravel;
            TeamUtilities = enabled && teamUtilities;
            DungeonSkip = enabled && dungeonSkip;
            FreeDungeonEntry = enabled && freeDungeonEntry;
            UniversalWorkbench = enabled && universalWorkbench;
            AccountWideJobs = enabled && accountWideJobs;

            if (changed)
                Changed?.Invoke();

            return changed;
        }

        public void ResetToUnavailable()
        {
            if (!HasServerSnapshot && !Enabled) return;
            HasServerSnapshot = false;
            Enabled = false;
            MultiHeroInventory = false;
            ItemLock = false;
            GatherItems = false;
            SendToHero = false;
            UnifiedMarket = false;
            TeamLootBatchSell = false;
            ItemCrusher = false;
            RuneVault = false;
            RemoteBank = false;
            QuickTravel = false;
            TeamUtilities = false;
            DungeonSkip = false;
            FreeDungeonEntry = false;
            UniversalWorkbench = false;
            AccountWideJobs = false;
            Changed?.Invoke();
        }

        private static bool ReadBool(JsonElement obj, string key, bool fallback)
        {
            if (!obj.TryGetProperty(key, out var el)) return fallback;
            return el.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => fallback
            };
        }
    }
}
