using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Jondo.Unity.Studio.Ui;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Quests;

namespace Jondo.Unity.Studio.Pages
{
    internal sealed record DialogueBadge(string Icon, string Label);

    internal static class DialoguePresentation
    {
        private static readonly DialogueChoice DefaultChoice = new();
        private static readonly DialogueOpening DefaultOpening = new();
        private static readonly string[] CriterionIcons = { "tx_crit" };
        private static readonly PropertyInfo[] ChoiceFields = DialogueChoiceParameters.Fields();
        private static readonly HashSet<string> Conditions = new(StringComparer.Ordinal)
        {
            "Quest", "Step", "AfterQuest", "AfterObjective", "AfterObjectives", "BeforeObjective",
            "BeforeQuest", "Waited", "StillWaiting", "Criterion", "MinLevel", "BelowLevel",
            "Holds", "HoldsCount", "Cells", "AfterElement", "BeforeElement", "MarksBelow", "MarksReached",
            "RandomGroup",
        };
        private static readonly HashSet<string> QuestFields = new(StringComparer.Ordinal)
            { "Quest", "StartsQuest", "StartsQuestOneOf", "AlsoStartsQuests", "BeforeQuest", "Forfeits", "Before", "After", "CanStart" };
        private static readonly HashSet<string> ObjectiveFields = new(StringComparer.Ordinal)
            { "Completes", "CompletesAll", "Rearms", "AfterObjective", "AfterObjectives", "BeforeObjective", "Objective", "Pending" };
        private static readonly Dictionary<string, string> Counts = new(StringComparer.Ordinal)
        {
            ["BuysCount"] = "BuysItem", ["TradeCount"] = "Trades", ["GivesCount"] = "Gives",
            ["TakesCount"] = "Takes", ["HoldsCount"] = "Holds",
        };

        internal static IReadOnlyList<DialogueBadge> Badges(DialogueNode node, DialogueDraft draft)
        {
            var badges = new List<DialogueBadge>();
            void Add(bool active, string icon, string key)
            {
                if (!active) return;
                string label = Words.T("dlg.badge." + key);
                int existing = badges.FindIndex(badge => badge.Icon == icon);
                if (existing < 0) badges.Add(new DialogueBadge(icon, label));
                else badges[existing] = badges[existing] with { Label = badges[existing].Label + "\n" + label };
            }
            if (node.Kind == DialogueNodeKind.Reply && node.Choice != null)
            {
                var choice = node.Choice.Freeze();
                Add(choice.StartsQuest != 0 || choice.StartsQuestOneOf.Count > 0, "exclamationMark", "startsQuest");
                Add(choice.Completes != 0 || choice.CompletesAll.Count > 0 || choice.Rearms != 0, "questionMark", "objectives");
                Add(choice.Quest != 0 || choice.BeforeQuest != 0 || choice.AfterObjective != 0
                    || choice.AfterObjectives.Count > 0 || choice.BeforeObjective != 0 || choice.Forfeits != 0,
                    "quests", "quests");
                Add(choice.Door.Length > 0, "lock", "door");
                Add(choice.Criterion.Length > 0 || choice.MinLevel != 0 || choice.BelowLevel != 0 || choice.Holds != 0
                    || choice.Cells.Count > 0 || choice.AfterElement != 0 || choice.BeforeElement != 0
                    || choice.MarksBelow.Count > 0 || choice.MarksReached.Count > 0, "tx_crit", "conditions");
                Add(choice.OpensShop || choice.BuysItem != 0 || choice.Trades != 0, "shop", "shop");
                Add(choice.Gives != 0 || choice.AlsoGives.Count > 0 || choice.GivesOneOf.Count > 0
                    || choice.Takes != 0 || choice.TakesAll.Count > 0
                    || choice.BuysItem != 0 || choice.Trades != 0 || choice.GivesMutation != 0,
                    "resources", "resources");
                Add(choice.GivesKamas != 0 || choice.BuysPrice != 0 || choice.DreamFavor
                    || choice.DreamPointsPercent != 0, "kamasShadowOutline", "currency");
                Add(choice.TeleportsTo != 0 || choice.TeleportPassage != 0 || choice.ReturnsHome
                    || choice.Compass.Count > 0, "teleport", "travel");
                Add(choice.TeachesSpell != 0, "spell", "learning");
                Add(choice.TeachesEmote != 0 || choice.TeachesEmotes.Count > 0, "chatShadowOutline", "emotes");
                Add(choice.HidesNpcs.Count > 0, "eyeSlashed", "hidesNpcs");
                Add(choice.RestoresLife, "tx_health", "restoresLife");
                Add(choice.GivesMutation != 0 || choice.EndsMutation || choice.GivesAlteration != 0
                    || choice.TakesAlterations.Count > 0 || choice.Swears != 0 || choice.KothRole != 0,
                    "character", "character");
                Add(choice.Dies || choice.PhantomPhoenix != 0, "skull", "danger");
                Add(choice.Chance != 0 || choice.RandomGroup != 0 || choice.StartsQuestOneOf.Count > 0
                    || choice.GivesOneOf.Count > 0 || choice.Hand.Count > 0 || choice.Duel || choice.Verdict,
                    "diceShadowOutline", "random");
                Add(choice.Waited.Count > 0 || choice.StillWaiting.Count > 0 || choice.Sulks != 0, "pinClock", "time");
                Add(choice.Leaves || choice.AlsoLeaves.Count > 0 || choice.ShowsNpc != 0 || choice.AlsoShows.Count > 0
                    || choice.ThenNpc != 0 || choice.ThenLine != 0 || choice.Says != 0 || choice.Stagings.Count > 0,
                    "chatShadowOutline", "scene");
                Add(choice.Parameters.Count > 0 || choice.ParameterArgs.Count > 0, "parameters", "parameters");
                Add(choice.ExtensionFields.Count > 0 || choice.Marks != 0
                    || choice.Partial || choice.OpaqueAfterQuest != null, "info", "other");
            }
            else
            {
                var line = draft.SourceLine(node.Message);
                Add(line?.NamesTheCharacter == true, "character", "namesCharacter");
                Add(line?.HoursToDailyReset == true, "pinClock", "dailyReset");
                Add(line?.ExtensionFields.Count > 0, "info", "other");
                if (Opening(node, draft) is { } opening)
                {
                    Add(opening.Quest != 0 || opening.Before != 0 || opening.After != 0 || opening.CanStart != 0
                        || opening.Objective != 0 || opening.Pending != 0, "quests", "quests");
                    Add(OpeningParameters.Fields.Any(field => Active(field, opening, DefaultOpening)
                            && field.Name is not ("Message" or "ByBreed")) || opening.Criterion.Length > 0
                        || node.Kind == DialogueNodeKind.Breed, "tx_crit", "conditions");
                    Add(opening.ExtensionFields.Count > 0 && line?.ExtensionFields.Count is not > 0, "info", "other");
                }
            }
            return badges;
        }

        internal static Control Tooltip(DialogueNode node, DialogueDraft draft, string text,
            Func<QuestCatalogue> quests, Func<long, string> mapLabel, Func<int, string>? npcName = null,
            Func<string, IImage?>? picture = null, Func<long, string>? effectName = null)
        {
            var tip = new StackPanel { Spacing = 8, MaxWidth = 600 };
            void Section(string key, IEnumerable<string> lines, string? icon = null)
                => DetailedSection(key, lines.Select(line => (line, icon == null ? null : new[] { icon })));
            void DetailedSection(string key, IEnumerable<(string Text, string[]? Icons)> lines)
            {
                var values = lines.ToArray();
                if (values.Length == 0) return;
                var section = new StackPanel { Spacing = 3 };
                section.Children.Add(new TextBlock { Text = Words.T(key) + " :", FontWeight = FontWeight.Bold });
                foreach (var value in values)
                {
                    var block = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = 600 };
                    var inlines = new InlineCollection();
                    if (value.Icons != null)
                        foreach (string name in value.Icons)
                        {
                            var image = picture?.Invoke(name);
                            if (image == null) continue;
                            var icon = new Image
                            {
                                Name = "DialogueDetailIcon", Source = image, Width = 18, Height = 18,
                                Margin = new Thickness(0, 0, 4, 0),
                            };
                            AutomationProperties.SetName(icon, value.Text);
                            inlines.Add(new InlineUIContainer(icon) { BaselineAlignment = BaselineAlignment.Center });
                        }
                    if (inlines.Count == 0) block.Text = value.Text;
                    else
                    {
                        AutomationProperties.SetName(block, value.Text);
                        inlines.Add(new Run(value.Text));
                        block.Inlines = inlines;
                    }
                    section.Children.Add(block);
                }
                tip.Children.Add(section);
            }
            DetailedSection("dlg.infoDialogues", new[]
            {
                (text, (string[]?)null),
                ($"{Words.T("dlg.infoNpc")} : {draft.NpcId}  {npcName?.Invoke(draft.NpcId) ?? ""}".TrimEnd(), new[] { "character" }),
                ($"{Words.T("dlg.infoMap")} : {mapLabel(draft.MapId)}", new[] { "teleport" }),
            });
            if (node.Recursive) Section("dlg.structure", new[] { Words.T("dlg.recursive") });
            else if (node.Repeated) Section("dlg.structure", new[] { Words.T("dlg.repeated") });

            string QuestName(int id)
            {
                var quest = quests().Of(id);
                return quest == null || quest.Name.Length == 0 ? id.ToString() : $"{id}  {quest.Name}";
            }
            string ObjectiveName(int id)
            {
                var catalogue = quests();
                var objective = catalogue.Objective(id);
                if (objective == null) return id.ToString();
                string description = catalogue.Describe(objective, (slot, value) =>
                    slot == 1 && objective.NpcId != 0 ? npcName?.Invoke(value) ?? "" : "");
                string value = $"{id}  {description}";
                var step = catalogue.Step(objective.StepId);
                if (step != null) value += $" ({Words.T("dlg.field.Quest")} : {QuestName(step.QuestId)})";
                return value;
            }
            string CriterionText(string criterion)
                => criterion + "\n" + (CriterionSyntax.TryParse(criterion, out var parsed)
                    ? CriterionCatalog.DescribeGroup(parsed) : Words.T("dlg.invalidCriterion"));
            IEnumerable<(string Text, string[]? Icons)> StartCriteria(IEnumerable<int> ids)
            {
                foreach (int id in ids.Distinct())
                    if (quests().Of(id) is { Criterion.Length: > 0 } quest)
                        yield return (QuestName(id) + " : " + CriterionText(quest.Criterion), CriterionIcons);
            }
            (string Text, string[]? Icons) Describe(PropertyInfo field, object owner, bool opening = false)
            {
                object? value = field.GetValue(owner);
                string label = Words.T((opening ? "dlg.opening." : "dlg.field.") + field.Name);
                if (label == (opening ? "dlg.opening." : "dlg.field.") + field.Name) label = field.Name;
                string shown = value is string plain ? plain : JsonSerializer.Serialize(value, field.PropertyType);
                if (QuestFields.Contains(field.Name))
                    shown = value is int id ? QuestName(id)
                        : value is IReadOnlyList<int> ids ? string.Join("; ", ids.Select(QuestName)) : shown;
                else if (ObjectiveFields.Contains(field.Name))
                    shown = value is int id ? ObjectiveName(id)
                        : value is IReadOnlyList<int> ids ? string.Join("; ", ids.Select(ObjectiveName)) : shown;
                else if (field.Name is "Waited" or "StillWaiting" && value is IReadOnlyList<int> wait && wait.Count == 2)
                    shown = ObjectiveName(wait[0]) + "; " + Words.T("dlg.minutes", wait[1]);
                else if (field.Name is "TeleportsTo" or "PhantomPhoenix" && value is long mapId)
                    shown = mapLabel(mapId);
                else if (field.Name == nameof(DialogueChoice.HidesNpcs) && value is IReadOnlyList<int> hiddenNpcs)
                    shown = string.Join("; ", hiddenNpcs.Select(id => $"{id}  {npcName?.Invoke(id)}".TrimEnd()));
                if (field.Name == "Criterion" && value is string criterion && criterion.Length > 0)
                    shown = CriterionText(criterion);
                return ($"{label} : {shown}", field.Name == "Criterion"
                    ? CriterionIcons : new[] { IconForField(field.Name) });
            }
            IEnumerable<string> Extensions(IReadOnlyDictionary<string, JsonElement> fields)
                => fields.Select(field => $"{field.Key} : {field.Value.GetRawText()}");

            if (node.Kind == DialogueNodeKind.Reply && node.Choice != null)
            {
                var choice = node.Choice.Freeze();
                Section("dlg.routing", new[]
                {
                    $"{Words.T("dlg.parentMessage")} : {node.Message}",
                    $"{Words.T("dlg.nextMessage")} : {(choice.Next == 0 ? Words.T("dlg.endsConversation") : choice.Next.ToString())}",
                });
                var fields = ChoiceFields.Where(field => Active(field, choice, DefaultChoice)
                    || Counts.TryGetValue(field.Name, out string? subject)
                        && ((int)typeof(DialogueChoice).GetProperty(subject)!.GetValue(choice)! != 0
                            || field.Name == "TakesCount" && choice.TakesAll.Count > 0)).ToArray();
                var conditions = fields.Where(field => Conditions.Contains(field.Name)).Select(field => Describe(field, choice)).ToList();
                if (choice.OpaqueAfterQuest != null)
                    conditions.Add(("afterQuest : " + Words.T("dlg.opaqueAfterQuest", choice.OpaqueAfterQuest), new[] { "info" }));
                DetailedSection("dlg.appearance", conditions);
                DetailedSection("dlg.effects", fields.Where(field => !Conditions.Contains(field.Name)
                    && field.Name is not ("Parameters" or "ParameterArgs")).Select(field => Describe(field, choice)));
                if (choice.Parameters.Count > 0 || choice.ParameterArgs.Count > 0)
                    DetailedSection("dlg.clientParameters",
                        new[] { (Words.T("dlg.parameter.displayOnly"), (string[]?)new[] { "parameters" }) }
                            .Concat(ParameterDetails(choice, effectName, QuestName, ObjectiveName)));
                DetailedSection("dlg.questStartCriteria", StartCriteria(choice.QuestsItStarts()));
                Section("dlg.extraFields", Extensions(choice.ExtensionFields), "info");
            }
            else
            {
                var line = draft.SourceLine(node.Message);
                var properties = new List<(string Text, string[]? Icons)>();
                if (line?.NamesTheCharacter == true) properties.Add((Words.T("dlg.badge.namesCharacter"), new[] { "character" }));
                if (line?.HoursToDailyReset == true) properties.Add((Words.T("dlg.badge.dailyReset"), new[] { "pinClock" }));
                properties.Add((Words.T("dlg.replyCount", draft.Under(node.Message).Count), null));
                DetailedSection("dlg.messageProperties", properties);
                if (line != null) Section("dlg.extraFields", Extensions(line.ExtensionFields), "info");
                if (Opening(node, draft) is { } opening)
                {
                    var fields = OpeningParameters.Fields.Where(field => Active(field, opening, DefaultOpening))
                        .Select(field => Describe(field, opening, opening: true)).ToList();
                    if (opening.Criterion.Length > 0)
                        fields.Add(Describe(typeof(DialogueOpening).GetProperty(nameof(DialogueOpening.Criterion))!, opening));
                    if (node.Kind == DialogueNodeKind.Breed) fields.Add((Words.T("dlg.breed", node.Breed), new[] { "character" }));
                    DetailedSection("dlg.openingParameters", fields);
                    if (opening.CanStart != 0)
                        DetailedSection("dlg.questStartCriteria", StartCriteria(new[] { opening.CanStart }));
                    Section("dlg.extraFields", Extensions(opening.ExtensionFields), "info");
                }
                if (node.Choice != null)
                    Section("dlg.routing", new[] { $"{Words.T("dlg.incomingReply")} : {node.Choice.Reply}" });
            }
            return new ScrollViewer { Content = tip, MaxHeight = 600, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        }

        internal static IEnumerable<(string Text, string[]? Icons)> ParameterDetails(DialogueChoice choice,
            Func<long, string>? effectName, Func<int, string> questName, Func<int, string> objectiveName)
        {
            for (int index = 0; index < choice.Parameters.Count; index++)
            {
                long effect = choice.Parameters[index];
                var args = index < choice.ParameterArgs.Count ? choice.ParameterArgs[index] : Array.Empty<long>();
                string Argument(int slot)
                {
                    long value = args[slot - 1];
                    if (slot == 1 && value is > 0 and <= int.MaxValue)
                    {
                        if (effect == 30) return objectiveName((int)value);
                        if (effect == 34) return questName((int)value);
                    }
                    return value.ToString();
                }
                string description = effectName?.Invoke(effect) ?? "";
                string icon = "parameters";
                switch (effect)
                {
                    case 30:
                        description = Words.T("dlg.field.Completes");
                        icon = "questionMark";
                        break;
                    case 34:
                        if (description.Length == 0) description = Words.T("dlg.field.StartsQuest");
                        icon = "exclamationMark";
                        break;
                    case 193:
                        if (description.Length == 0) description = Words.T("dlg.parameter.gainItems");
                        icon = "resources";
                        break;
                    case 195:
                        description = Words.T("dlg.parameter.takesKamas");
                        icon = "kamasShadowOutline";
                        break;
                    case 2:
                        icon = "teleport";
                        break;
                    case 905:
                        icon = "skull";
                        break;
                }
                if (description.Length == 0) description = Words.T("dlg.parameter.unknown");
                description = Regex.Replace(description, @"#([1-9][0-9]*)", match =>
                    int.TryParse(match.Groups[1].Value, out int slot) && slot <= args.Count
                        ? Argument(slot) : $"[{Words.T("dlg.parameter.argument", match.Groups[1].Value)}]");
                string arguments = args.Count == 0 ? Words.T("dlg.parameter.noArguments")
                    : string.Join("\n", Enumerable.Range(1, args.Count)
                        .Select(slot => $"{Words.T("dlg.parameter.argument", slot)} : {Argument(slot)}"));
                yield return ($"{index + 1}. {effect} · {description}\n{arguments}", new[] { icon });
            }
            for (int index = choice.Parameters.Count; index < choice.ParameterArgs.Count; index++)
                yield return ($"{Words.T("dlg.parameter.unpaired", index + 1)} : "
                    + JsonSerializer.Serialize(choice.ParameterArgs[index]), new[] { "parameters" });
        }

        private static string IconForField(string field)
        {
            if (field is "StartsQuest" or "StartsQuestOneOf" or "AlsoStartsQuests") return "exclamationMark";
            if (ObjectiveFields.Contains(field)) return "questionMark";
            if (QuestFields.Contains(field) || field is "Step" or "AfterQuest") return "quests";
            return field switch
            {
                "Door" => "lock",
                "OpensShop" => "shop",
                "BuysItem" or "BuysCount" or "Trades" or "TradeCount" or "GivesMutation"
                    or "Gives" or "GivesCount" or "AlsoGives" or "GivesOneOf" or "Takes" or "TakesCount" or "TakesAll" => "resources",
                "Holds" or "HoldsCount" or "HoldsItem" => "tx_crit",
                "GivesKamas" or "BuysPrice" or "DreamPointsPercent" or "DreamFavor" => "kamasShadowOutline",
                "TeleportsTo" or "TeleportPassage" or "ReturnsHome" or "Compass" => "teleport",
                "TeachesSpell" => "spell",
                "TeachesEmote" or "TeachesEmotes" => "chatShadowOutline",
                "HidesNpcs" => "eyeSlashed",
                "RestoresLife" => "tx_health",
                "EndsMutation" or "GivesAlteration" or "TakesAlterations" or "Swears" or "KothRole"
                    or "ByBreed" or "NamesTheCharacter" => "character",
                "Dies" or "PhantomPhoenix" => "skull",
                "Chance" or "OtherwiseNext" or "RandomGroup" or "Hand" or "Duel" or "Verdict" => "diceShadowOutline",
                "Waited" or "StillWaiting" or "Sulks" or "HoursToDailyReset" => "pinClock",
                "Leaves" or "AlsoLeaves" or "ShowsNpc" or "AlsoShows" or "ThenNpc" or "ThenLine" or "Says"
                    or "Stagings" or "Message" or "RefusedNext" => "chatShadowOutline",
                _ when Conditions.Contains(field) => "tx_crit",
                _ => "info",
            };
        }

        private static DialogueOpening? Opening(DialogueNode node, DialogueDraft draft)
            => node.Kind is DialogueNodeKind.Opening or DialogueNodeKind.Breed
                && node.OpeningIndex >= 0 && node.OpeningIndex < draft.Openings.Count
                    ? draft.Openings[node.OpeningIndex] : null;

        private static bool Active(PropertyInfo field, object owner, object defaults)
            => JsonSerializer.Serialize(field.GetValue(owner), field.PropertyType)
                != JsonSerializer.Serialize(field.GetValue(defaults), field.PropertyType);
    }
}
