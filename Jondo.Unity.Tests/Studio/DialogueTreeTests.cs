using System.Text;
using System.Text.Json;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Jondo.Unity.Launcher;
using Jondo.Unity.Studio.Data;
using Jondo.Unity.Studio.Pages;
using Jondo.Unity.Studio.Ui;
using Jondo.Unity.World.Client;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Quests;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Studio;

public sealed class DialogueTreeTests
{
    [Theory]
    [InlineData(nameof(DialogueChoice.TeachesEmotes), "[3, 1, 3]", "chatShadowOutline", "emotes")]
    [InlineData(nameof(DialogueChoice.TeachesEmote), "3", "chatShadowOutline", "emotes")]
    [InlineData(nameof(DialogueChoice.HidesNpcs), "[78, 81]", "eyeSlashed", "hidesNpcs")]
    [InlineData(nameof(DialogueChoice.RestoresLife), "true", "tx_health", "restoresLife")]
    [InlineData(nameof(DialogueChoice.TeachesEmotes), "[]", null, null)]
    [InlineData(nameof(DialogueChoice.HidesNpcs), "[]", null, null)]
    [InlineData(nameof(DialogueChoice.RestoresLife), "false", null, null)]
    public void Emotes_hidden_npcs_and_healing_have_badges_only_when_active(
        string fieldName, string value, string? icon, string? label)
    {
        var original = new DialogueChoice();
        var choice = DialogueChoiceParameters.Apply(original, field =>
            field.Name == fieldName ? value : DialogueChoiceParameters.Format(field, original));
        var badges = DialoguePresentation.Badges(new DialogueNode(DialogueNodeKind.Reply, 1, 10,
            new DraftChoice { Source = choice }), new DialogueDraft());
        if (icon == null) Assert.Empty(badges);
        else
        {
            var badge = Assert.Single(badges);
            Assert.Equal(icon, badge.Icon);
            Assert.Equal(Words.T("dlg.badge." + label), badge.Label);
        }
    }

    [AvaloniaFact]
    public void Reply_parameters_edit_emotes_hidden_npcs_and_healing_with_readable_labels()
    {
        var original = new DialogueChoice { Reply = 11, Next = 20, Criterion = "PL>9", Gives = 43 };
        var dialog = new ReplyParametersDialog(original);
        try
        {
            dialog.Show();
            var controls = dialog.GetLogicalDescendants().ToArray();
            foreach (string field in new[]
            {
                nameof(DialogueChoice.TeachesEmotes), nameof(DialogueChoice.HidesNpcs), nameof(DialogueChoice.RestoresLife),
            })
                Assert.Contains(controls.OfType<TextBlock>(), block =>
                    block.Text == $"{Words.T("dlg.field." + field)} ({field})");
            Assert.Contains(controls.OfType<TextBlock>(), block => block.Text == Words.T("dlg.parameter.emotesHelp"));
            Assert.Contains(controls.OfType<TextBlock>(), block => block.Text == Words.T("dlg.parameter.hidesNpcsHelp"));
            Assert.Contains(controls.OfType<TextBlock>(), block => block.Text == Words.T("dlg.parameter.restoresLifeHelp"));
            controls.OfType<TextBox>().Single(box => box.Name == nameof(DialogueChoice.TeachesEmotes)).Text = "[3, 1, 3]";
            controls.OfType<TextBox>().Single(box => box.Name == nameof(DialogueChoice.HidesNpcs)).Text = "[78, 81]";
            controls.OfType<CheckBox>().Single(box => box.Name == nameof(DialogueChoice.RestoresLife)).IsChecked = true;
            controls.OfType<Button>().Single(button => Equals(button.Content, Words.T("common.save")))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var edited = Assert.IsType<DialogueChoice>(dialog.Result);
            Assert.Equal(new[] { 3, 1, 3 }, edited.TeachesEmotes);
            Assert.Equal(new[] { 78, 81 }, edited.HidesNpcs);
            Assert.True(edited.RestoresLife);
            Assert.Equal(original.Reply, edited.Reply);
            Assert.Equal(original.Next, edited.Next);
            Assert.Equal(original.Criterion, edited.Criterion);
            Assert.Equal(original.Gives, edited.Gives);
            Assert.Empty(edited.Parameters);
            Assert.Empty(edited.ParameterArgs);
        }
        finally { dialog.Close(); }
    }

    [AvaloniaFact]
    public void Invalid_hidden_npc_list_keeps_the_reply_editor_open_and_reports_the_field()
    {
        var dialog = new ReplyParametersDialog(new DialogueChoice { Reply = 11 });
        try
        {
            dialog.Show();
            var controls = dialog.GetLogicalDescendants().ToArray();
            controls.OfType<TextBox>().Single(box => box.Name == nameof(DialogueChoice.HidesNpcs)).Text = "[\"invalid\"]";
            controls.OfType<Button>().Single(button => Equals(button.Content, Words.T("common.save")))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Null(dialog.Result);
            Assert.True(dialog.IsVisible);
            string errorPrefix = Words.T("dlg.badParameter", nameof(DialogueChoice.HidesNpcs), "");
            Assert.Contains(controls.OfType<TextBlock>(), block =>
                block.Text?.StartsWith(errorPrefix, StringComparison.Ordinal) == true);
        }
        finally { dialog.Close(); }
    }

    [AvaloniaFact]
    public void Advanced_reply_details_include_emotes_hidden_npc_names_and_healing()
    {
        var draft = new DialogueDraft { NpcId = 7 };
        var reply = new DraftChoice
        {
            Source = new DialogueChoice
            {
                TeachesEmotes = new[] { 3, 1, 3 }, HidesNpcs = new[] { 78, 81, 78 }, RestoresLife = true,
            },
        };
        var node = new DialogueNode(DialogueNodeKind.Reply, 1, 10, reply);
        Control Tip() => DialoguePresentation.Tooltip(node, draft, "Reply text",
            () => throw new InvalidOperationException("These effects must not load the quest catalogue."),
            _ => Words.T("dlg.anyMap"), id => id == 78 ? "Hidden NPC" : "");
        string text = TooltipText(Tip());
        Assert.Contains($"{Words.T("dlg.field.TeachesEmotes")} : [3,1,3]", text);
        Assert.Contains($"{Words.T("dlg.field.HidesNpcs")} : 78  Hidden NPC; 81; 78  Hidden NPC", text);
        Assert.Contains($"{Words.T("dlg.field.RestoresLife")} : true", text);
        reply.Source = new DialogueChoice();
        text = TooltipText(Tip());
        Assert.DoesNotContain(Words.T("dlg.field.TeachesEmotes"), text);
        Assert.DoesNotContain(Words.T("dlg.field.HidesNpcs"), text);
        Assert.DoesNotContain(Words.T("dlg.field.RestoresLife"), text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Parameter_badges_use_a_gear_without_hiding_unrelated_information(bool extraFields)
    {
        var choice = new DraftChoice
        {
            Source = new DialogueChoice
            {
                Parameters = new long[] { 34 },
                ExtensionFields = extraFields
                    ? new Dictionary<string, JsonElement> { ["custom"] = JsonSerializer.SerializeToElement(1) }
                    : new Dictionary<string, JsonElement>(),
            },
        };
        var badges = DialoguePresentation.Badges(
            new DialogueNode(DialogueNodeKind.Reply, 1, 10, choice), new DialogueDraft());
        Assert.Equal(Words.T("dlg.badge.parameters"), Assert.Single(badges, badge => badge.Icon == "parameters").Label);
        Assert.Equal(extraFields, badges.Any(badge => badge.Icon == "info"));
    }

    [Fact]
    public void Client_parameters_keep_order_repetitions_arguments_and_unknown_effects()
    {
        var choice = new DialogueChoice
        {
            Parameters = new long[] { 30, 34, 193, 34, long.MaxValue },
            ParameterArgs = new IReadOnlyList<long>[]
            {
                new long[] { 9416 }, new long[] { 1608 }, new long[] { 0, 2, 8307 },
                Array.Empty<long>(), new long[] { 71, 72, long.MaxValue },
            },
        };
        var details = DialoguePresentation.ParameterDetails(choice,
            id => id == 193 ? "Gagne x#2 #3" : "", id => $"{id} Quest name",
            id => $"{id} Objective name").ToArray();

        Assert.Equal(5, details.Length);
        Assert.Contains("9416 Objective name", details[0].Text);
        Assert.Equal("questionMark", Assert.Single(details[0].Icons!));
        Assert.Contains("1608 Quest name", details[1].Text);
        Assert.Equal("exclamationMark", Assert.Single(details[1].Icons!));
        Assert.Contains("Gagne x2 8307", details[2].Text);
        Assert.Contains($"{Words.T("dlg.parameter.argument", 3)} : 8307", details[2].Text);
        Assert.Equal("resources", Assert.Single(details[2].Icons!));
        Assert.StartsWith("4. 34 · ", details[3].Text);
        Assert.Contains(Words.T("dlg.parameter.noArguments"), details[3].Text);
        Assert.StartsWith($"5. {long.MaxValue} · ", details[4].Text);
        Assert.Contains(Words.T("dlg.parameter.unknown"), details[4].Text);
        Assert.Equal("parameters", Assert.Single(details[4].Icons!));
        Assert.Contains($"{Words.T("dlg.parameter.argument", 3)} : {long.MaxValue}", details[4].Text);
    }

    [Fact]
    public void Client_parameter_templates_replace_whole_repeated_slots_without_inventing_missing_values()
    {
        var choice = new DialogueChoice
        {
            Parameters = new long[] { 999999 },
            ParameterArgs = new[] { new long[] { 7 } },
        };
        var detail = Assert.Single(DialoguePresentation.ParameterDetails(choice,
            _ => "#1 / #10 / #1", _ => throw new InvalidOperationException(),
            _ => throw new InvalidOperationException()));
        Assert.Contains($"7 / [{Words.T("dlg.parameter.argument", "10")}] / 7", detail.Text);
        Assert.Equal("parameters", Assert.Single(detail.Icons!));
    }

    [Fact]
    public void Client_parameter_arguments_without_an_effect_are_shown_explicitly()
    {
        var choice = new DialogueChoice
        {
            Parameters = new long[] { 34 },
            ParameterArgs = new IReadOnlyList<long>[] { Array.Empty<long>(), new long[] { 123, 456 } },
        };
        var details = DialoguePresentation.ParameterDetails(choice, null,
            id => id.ToString(), id => id.ToString()).ToArray();
        Assert.Equal(2, details.Length);
        Assert.Equal($"{Words.T("dlg.parameter.unpaired", 2)} : [123,456]", details[1].Text);
        Assert.Equal("parameters", Assert.Single(details[1].Icons!));
    }

    [Fact]
    public void Shared_client_effect_catalogue_preserves_missing_descriptions_and_spell_metadata()
    {
        using var world = new SqliteConnection("Data Source=:memory:");
        world.Open();
        using var command = world.CreateCommand();
        command.CommandText = """
            CREATE TABLE Effects (Id INTEGER, DescriptionId INTEGER, Description TEXT, Characteristic INTEGER, Category INTEGER);
            INSERT INTO Effects VALUES (34, 123, 'Starts a quest', 7, 8), (30, 0, NULL, NULL, NULL);
            """;
        command.ExecuteNonQuery();
        var effects = ClientEffectCatalogue.Read(world, null).ToArray();
        Assert.Contains(effects, effect => effect.Id == 34 && effect.Description == "Starts a quest"
            && effect.Characteristic == 7 && effect.Category == 8);
        Assert.Contains(effects, effect => effect.Id == 30 && effect.Description == ""
            && effect.Characteristic == 0 && effect.Category == 0);
    }

    [Theory]
    [InlineData("PO=8305&PO=8306")]
    [InlineData("(PO=8305|POE8306)&PL>9")]
    [InlineData("OA=8305")]
    [InlineData("Po=8305")]
    [InlineData("PO=")]
    [InlineData("")]
    public void Item_requirements_show_only_tx_crit_without_resources_or_a_door_key(string criterion)
    {
        var draft = new DialogueDraft();
        draft.AddOpening(new DialogueOpening { Message = 10, Criterion = criterion, HoldsItem = 42 });
        var choice = new DraftChoice
        {
            Reply = 2837, Next = 3209, Source = new DialogueChoice { Criterion = criterion, Holds = 42 },
        };
        foreach (var node in new[]
        {
            new DialogueNode(DialogueNodeKind.Reply, 1, 10, choice),
            new DialogueNode(DialogueNodeKind.Opening, 0, 10, null, OpeningIndex: 0),
        })
        {
            var badges = DialoguePresentation.Badges(node, draft);
            Assert.Single(badges, badge => badge.Icon == "tx_crit");
            Assert.DoesNotContain(badges, badge => badge.Icon == "resources");
            Assert.DoesNotContain(badges, badge => badge.Icon == "lock");
        }
    }

    [Fact]
    public void Resource_badges_cover_item_gains_and_losses_and_do_not_duplicate_for_multiple_effects()
    {
        foreach (var source in new[]
        {
            new DialogueChoice { Gives = 42 },
            new DialogueChoice { AlsoGives = new[] { 42 } },
            new DialogueChoice { GivesOneOf = new[] { 42 } },
            new DialogueChoice { Takes = 42 },
            new DialogueChoice { TakesAll = new[] { 42 } },
            new DialogueChoice { BuysItem = 42 },
            new DialogueChoice { Trades = 42 },
            new DialogueChoice { GivesMutation = 42 },
            new DialogueChoice { Gives = 42, Takes = 43, Holds = 44, Criterion = "PO=44" },
        })
        {
            var choice = new DraftChoice { Source = source };
            var badges = DialoguePresentation.Badges(
                new DialogueNode(DialogueNodeKind.Reply, 1, 10, choice), new DialogueDraft());
            Assert.Single(badges, badge => badge.Icon == "resources");
        }
    }

    [Theory]
    [InlineData("key", "PO=8307", false)]
    [InlineData("keyring", "", false)]
    [InlineData("key", "PO=8307", true)]
    public void Doors_show_one_key_and_only_real_travel_effects_show_a_compass(string door, string criterion, bool travels)
    {
        var choice = new DraftChoice
        {
            Reply = 2841,
            Source = new DialogueChoice { Door = door, Criterion = criterion, TeleportsTo = travels ? 123 : 0 },
        };
        var badges = DialoguePresentation.Badges(new DialogueNode(DialogueNodeKind.Reply, 1, 10, choice), new DialogueDraft());
        var key = Assert.Single(badges, badge => badge.Icon == "lock");
        Assert.Contains(Words.T("dlg.badge.door"), key.Label);
        Assert.DoesNotContain(Words.T("dlg.badge.conditions"), key.Label);
        Assert.Equal(criterion.Length > 0, badges.Any(badge => badge.Icon == "tx_crit"));
        Assert.DoesNotContain(badges, badge => badge.Icon == "resources");
        Assert.Equal(travels, badges.Any(badge => badge.Icon == "teleport"));
    }

    [AvaloniaFact]
    public void Detail_images_precede_their_reply_message_and_opening_properties()
    {
        if (!File.Exists(Paths.ClientUiIconsBundle)) return;
        var source = new DialogueChoice
        {
            Reply = 2841, Door = "key", Criterion = "PO=8307", StartsQuest = int.MaxValue,
            Completes = int.MaxValue - 1, Gives = 5, Holds = 6, BuysItem = 7, Trades = 8, TeleportsTo = 123,
            Parameters = new long[] { 999999 },
            TeachesEmotes = new[] { 3, 1 }, HidesNpcs = new[] { 78, 81 }, RestoresLife = true,
        };
        var draft = DialogueDraft.From(new NpcDialogue
        {
            NpcId = 7, Opening = 10,
            Lines = new[]
            {
                new DialogueLine
                {
                    Message = 10, NamesTheCharacter = true, HoursToDailyReset = true,
                    Choices = new[] { source },
                },
            },
            Openings = new[] { new DialogueOpening { Message = 10, Pending = int.MaxValue - 1, HoldsItem = 6, Criterion = "PO=8307" } },
        });
        var errors = new List<string>();
        using var icons = new ClientUiIcons(errors.Add);
        QuestCatalogue? catalogue = null;
        Control Tip(DialogueNode node) => DialoguePresentation.Tooltip(node, draft, "Dialogue text",
            () => catalogue ??= new QuestCatalogue(), id => "Map " + id, picture: icons.Of);
        void AssertProperty(Control tip, string label, string icon)
        {
            var block = tip.GetLogicalDescendants().OfType<TextBlock>()
                .Single(block => PlainText(block).StartsWith(label, StringComparison.Ordinal));
            var inlines = block.Inlines!.ToArray();
            var image = Assert.IsType<Image>(Assert.IsType<InlineUIContainer>(inlines[0]).Child);
            Assert.Same(icons.Of(icon), image.Source);
            AssertColored(Assert.IsAssignableFrom<Bitmap>(image.Source), icon);
            Assert.StartsWith(label, Assert.IsType<Run>(inlines[^1]).Text);
            Assert.Single(inlines.OfType<InlineUIContainer>());
        }
        var reply = Tip(new DialogueNode(DialogueNodeKind.Reply, 1, 10, draft.Under(10)[0]));
        AssertProperty(reply, Words.T("dlg.parameter.displayOnly"), "parameters");
        AssertProperty(reply, "1. 999999 · ", "parameters");
        foreach (var (field, icon) in new[]
        {
            ("Door", "lock"), ("Criterion", "tx_crit"), ("StartsQuest", "exclamationMark"),
            ("Completes", "questionMark"), ("Gives", "resources"), ("GivesCount", "resources"),
            ("Holds", "tx_crit"), ("HoldsCount", "tx_crit"), ("BuysItem", "resources"),
            ("Trades", "resources"), ("TeleportsTo", "teleport"),
            ("TeachesEmotes", "chatShadowOutline"), ("HidesNpcs", "eyeSlashed"), ("RestoresLife", "tx_health"),
        })
            AssertProperty(reply, Words.T("dlg.field." + field) + " :", icon);
        var opening = Tip(new DialogueNode(DialogueNodeKind.Opening, 0, 10, null, OpeningIndex: 0));
        AssertProperty(opening, Words.T("dlg.badge.namesCharacter"), "character");
        AssertProperty(opening, Words.T("dlg.badge.dailyReset"), "pinClock");
        AssertProperty(opening, Words.T("dlg.opening.Pending") + " :", "questionMark");
        AssertProperty(opening, Words.T("dlg.field.Criterion") + " :", "tx_crit");
        AssertProperty(opening, Words.T("dlg.opening.HoldsItem") + " :", "tx_crit");
        Assert.Empty(errors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Quest_start_icons_cover_single_and_random_quest_starts(bool random)
    {
        var choice = new DraftChoice
        {
            Reply = 11,
            Source = new DialogueChoice
            {
                StartsQuest = random ? 0 : 7,
                StartsQuestOneOf = random ? new[] { 7, 8 } : Array.Empty<int>(),
                Completes = 22, CompletesAll = new[] { 23 }, Criterion = "PL>9", OpensShop = true,
            },
        };
        var badges = DialoguePresentation.Badges(
            new DialogueNode(DialogueNodeKind.Reply, 1, 10, choice), new DialogueDraft());

        Assert.Single(badges, badge => badge.Icon == "exclamationMark");
        Assert.Single(badges, badge => badge.Icon == "questionMark");
        Assert.Contains(badges, badge => badge.Icon == "tx_crit");
        Assert.Contains(badges, badge => badge.Icon == "shop");
        Assert.Equal(random, badges.Any(badge => badge.Icon == "diceShadowOutline"));
    }

    [Fact]
    public void Messages_show_their_own_flags_and_do_not_inherit_incoming_reply_effects()
    {
        var draft = DialogueDraft.From(new NpcDialogue
        {
            NpcId = 7, Opening = 10,
            Lines = new[]
            {
                new DialogueLine
                {
                    Message = 10, NamesTheCharacter = true, HoursToDailyReset = true,
                    Choices = new[] { new DialogueChoice { Reply = 11, Next = 20, StartsQuest = 7 } },
                },
                new DialogueLine { Message = 20 },
            },
        });
        var rows = DialogueTree.Build(draft);
        var first = DialoguePresentation.Badges(rows.First(node => node.Kind == DialogueNodeKind.DefaultOpening), draft);
        Assert.Contains(first, badge => badge.Icon == "character");
        Assert.Contains(first, badge => badge.Icon == "pinClock");
        var following = rows.Single(node => node.Kind == DialogueNodeKind.Message && node.Message == 20);
        Assert.NotNull(following.Choice);
        Assert.Empty(DialoguePresentation.Badges(following, draft));
    }

    [AvaloniaFact]
    public void Reply_hover_includes_conditions_objectives_routing_unknown_fields_and_unsaved_edits()
    {
        var choice = new DialogueChoice
        {
            Reply = 11, StartsQuestOneOf = new[] { int.MaxValue, int.MaxValue - 1 },
            Quest = int.MaxValue, Completes = int.MaxValue - 2, CompletesAll = new[] { int.MaxValue - 3 },
            Waited = new[] { int.MaxValue - 2, 3 }, Criterion = "PL>9&Qa=7", MinLevel = 10,
            Gives = 43, Holds = 44, RefusedNext = 99, Chance = 40, OtherwiseNext = 98,
            Parameters = new long[] { 34 }, ParameterArgs = new[] { new long[] { 1, 2 } },
            ExtensionFields = new Dictionary<string, JsonElement>
            {
                ["customEffect"] = JsonSerializer.SerializeToElement(new { amount = 5, target = "npc" }),
            },
        };
        var reply = new DraftChoice { Reply = 11, Source = choice };
        var node = new DialogueNode(DialogueNodeKind.Reply, 1, 10, reply);
        var draft = new DialogueDraft { NpcId = 7, MapId = 123 };
        QuestCatalogue? catalogue = null;
        string Text() => TooltipText(DialoguePresentation.Tooltip(node, draft, "Reply text",
            () => catalogue ??= new QuestCatalogue(), id => "Map " + id));

        string text = Text();
        Assert.Contains(Words.T("dlg.appearance"), text);
        Assert.Contains("PL>9&Qa=7", text);
        Assert.Contains(Words.T("criterion.code.PL"), text);
        Assert.Contains($"{Words.T("dlg.field.Completes")} : {int.MaxValue - 2}", text);
        Assert.Contains($"{Words.T("dlg.field.CompletesAll")} : {int.MaxValue - 3}", text);
        Assert.Contains(Words.T("dlg.minutes", 3), text);
        Assert.Contains($"{Words.T("dlg.field.HoldsCount")} : 1", text);
        Assert.Contains($"{Words.T("dlg.field.GivesCount")} : 1", text);
        Assert.Contains(Words.T("dlg.endsConversation"), text);
        Assert.Contains($"{Words.T("dlg.field.RefusedNext")} : 99", text);
        Assert.Contains(Words.T("dlg.clientParameters"), text);
        Assert.Contains("1. 34 · ", text);
        Assert.Contains($"{Words.T("dlg.parameter.argument", 1)} : 1", text);
        Assert.Contains($"{Words.T("dlg.parameter.argument", 2)} : 2", text);
        Assert.DoesNotContain($"{Words.T("dlg.field.ParameterArgs")} :", text);
        Assert.Contains("customEffect : {\"amount\":5,\"target\":\"npc\"}", text);
        reply.Next = 20;
        reply.Source = DialogueChoiceParameters.Apply(choice, field =>
            field.Name switch
            {
                nameof(DialogueChoice.Criterion) => "PL>19",
                nameof(DialogueChoice.Parameters) => "[30]",
                nameof(DialogueChoice.ParameterArgs) => "[[9416]]",
                _ => DialogueChoiceParameters.Format(field, choice),
            });
        text = Text();
        Assert.Contains($"{Words.T("dlg.nextMessage")} : 20", text);
        Assert.Contains("PL>19", text);
        Assert.DoesNotContain("PL>9&Qa=7", text);
        Assert.DoesNotContain(Words.T("dlg.endsConversation"), text);
        Assert.Contains("1. 30 · ", text);
        Assert.Contains($"{Words.T("dlg.parameter.argument", 1)} : 9416", text);
        Assert.DoesNotContain("1. 34 · ", text);
    }

    [AvaloniaFact]
    public void Opening_hover_shows_breed_conditions_and_message_metadata_without_reply_effects()
    {
        var draft = DialogueDraft.From(new NpcDialogue
        {
            NpcId = 7,
            Lines = new[]
            {
                new DialogueLine
                {
                    Message = 20, NamesTheCharacter = true, HoursToDailyReset = true,
                    ExtensionFields = new Dictionary<string, JsonElement> { ["voice"] = JsonSerializer.SerializeToElement("hello") },
                },
            },
            Openings = new[]
            {
                new DialogueOpening
                {
                    Message = 10, ByBreed = new Dictionary<int, long> { [4] = 20 }, Pending = int.MaxValue,
                    Cells = new[] { 5 }, Criterion = "PL>9", CanStart = int.MaxValue - 1,
                    ExtensionFields = new Dictionary<string, JsonElement> { ["openingExtra"] = JsonSerializer.SerializeToElement(5) },
                },
            },
        });
        var node = new DialogueNode(DialogueNodeKind.Breed, 0, 20, null, OpeningIndex: 0, Breed: 4);
        QuestCatalogue? catalogue = null;
        string text = TooltipText(DialoguePresentation.Tooltip(node, draft, "Message text",
            () => catalogue ??= new QuestCatalogue(), _ => Words.T("dlg.anyMap")));
        Assert.Contains(Words.T("dlg.badge.namesCharacter"), text);
        Assert.Contains(Words.T("dlg.badge.dailyReset"), text);
        Assert.Contains($"{Words.T("dlg.opening.Pending")} : {int.MaxValue}", text);
        Assert.Contains("PL>9", text);
        Assert.Contains(Words.T("dlg.breed", 4), text);
        Assert.Contains("voice : \"hello\"", text);
        Assert.Contains("openingExtra : 5", text);
        var badges = DialoguePresentation.Badges(node, draft);
        Assert.DoesNotContain(badges, badge => badge.Icon == "exclamationMark");
        Assert.Contains(badges, badge => badge.Icon == "tx_crit");
        Assert.Single(badges, badge => badge.Icon == "info");
    }

    [AvaloniaFact]
    public void Numeric_legacy_conditions_are_shown_without_boolean_reinterpretation()
    {
        const string json = """
        {"dialogues":[{"npc":7,"opening":10,"lines":[
          {"message":10,"choices":[{"reply":11,"afterQuest":525,"criterion":"PL>"}]}]}]}
        """;
        var source = NpcDialogueContent.LoadStrict(Encoding.UTF8.GetBytes(json), "hover.json").Rows.Single().Value.Value;
        var draft = DialogueDraft.From(source);
        var node = DialogueTree.Build(draft).Single(node => node.Kind == DialogueNodeKind.Reply);
        string text = TooltipText(DialoguePresentation.Tooltip(node, draft, "Reply text",
            () => throw new InvalidOperationException("No quest lookup is needed."), _ => Words.T("dlg.anyMap")));
        Assert.Contains("afterQuest : " + Words.T("dlg.opaqueAfterQuest", "525"), text);
        Assert.Contains(Words.T("dlg.invalidCriterion"), text);
        Assert.Contains("PL>", text);
        Assert.DoesNotContain($"{Words.T("dlg.field.AfterQuest")} : true", text);
    }

    [AvaloniaFact]
    public void Quest_and_objective_hover_resolves_names_descriptions_and_quest_start_criteria()
    {
        if (!File.Exists(Paths.QuestsJson) || !File.Exists(Paths.ClientTextFile("es"))) return;
        var world = new WorldData();
        world.UseLanguage(GameLanguage.Spanish);
        var catalogue = new QuestCatalogue(world.Text);
        var quest = catalogue.All().First(quest => quest.Criterion.Length > 0
            && quest.Name.Length > 0 && quest.Steps.Any(step => step.Objectives.Count > 0));
        var objective = quest.Steps.SelectMany(step => step.Objectives).First();
        var choice = new DraftChoice
        {
            Reply = 11, Source = new DialogueChoice
            {
                StartsQuest = quest.Id, Completes = objective.Id,
                Parameters = new long[] { 30, 34 },
                ParameterArgs = new[] { new long[] { objective.Id }, new long[] { quest.Id } },
            },
        };
        var node = new DialogueNode(DialogueNodeKind.Reply, 1, 10, choice);
        string text = TooltipText(DialoguePresentation.Tooltip(node, new DialogueDraft(), "Reply text",
            () => catalogue, _ => Words.T("dlg.anyMap")));
        Assert.Contains($"{quest.Id}  {quest.Name}", text);
        Assert.Contains($"{objective.Id}  {catalogue.Describe(objective)}", text);
        Assert.Contains(Words.T("dlg.questStartCriteria"), text);
        Assert.Contains(quest.Criterion, text);
        Assert.Contains($"{Words.T("dlg.parameter.argument", 1)} : {objective.Id}  {catalogue.Describe(objective)}", text);
        Assert.Contains($"{Words.T("dlg.parameter.argument", 1)} : {quest.Id}  {quest.Name}", text);
    }

    [AvaloniaFact]
    public void Native_colored_artwork_decodes_for_every_supported_reply_icon_and_is_cached()
    {
        if (!File.Exists(Paths.ClientUiIconsBundle)) return;
        var choice = new DraftChoice
        {
            Source = new DialogueChoice
            {
                StartsQuest = 7, Completes = 22, Quest = 7, Criterion = "PL>9", OpensShop = true,
                Gives = 4, GivesKamas = 4, TeleportsTo = 123, TeachesSpell = 5, GivesMutation = 6,
                Dies = true, Chance = 40, Waited = new[] { 3, 5 }, Leaves = true, Parameters = new long[] { 34 },
                TeachesEmotes = new[] { 3, 1 }, HidesNpcs = new[] { 78, 81 }, RestoresLife = true,
            },
        };
        var badges = DialoguePresentation.Badges(new DialogueNode(DialogueNodeKind.Reply, 1, 10, choice), new DialogueDraft());
        var errors = new List<string>();
        using var icons = new ClientUiIcons(errors.Add);
        foreach (var badge in badges)
        {
            var image = icons.Of(badge.Icon);
            Assert.NotNull(image);
            Assert.True(image.PixelSize.Width > 0 && image.PixelSize.Height > 0);
            AssertColored(image, badge.Icon);
            Assert.Same(image, icons.Of(badge.Icon));
        }
        Assert.Empty(errors);
    }

    [Fact]
    public void Missing_client_artwork_is_reported_once_instead_of_retried_for_every_row()
    {
        var errors = new List<string>();
        string path = Path.Combine(Path.GetTempPath(), $"missing-icons-{Guid.NewGuid():N}.bundle");
        using var icons = new ClientUiIcons(errors.Add, path);
        Assert.Null(icons.Of("exclamationMark"));
        Assert.Null(icons.Of("exclamationMark"));
        Assert.Null(icons.Of("lock"));
        Assert.Contains(path, Assert.Single(errors));
    }

    private static string TooltipText(Control tooltip)
        => string.Join("\n", tooltip.GetLogicalDescendants().OfType<TextBlock>().Select(PlainText));

    private static string PlainText(TextBlock block)
        => block.Inlines is { Count: > 0 } inlines
            ? string.Concat(inlines.OfType<Run>().Select(run => run.Text)) : block.Text ?? "";

    private static void AssertColored(Bitmap image, string icon)
    {
        int width = image.PixelSize.Width, height = image.PixelSize.Height;
        var pixels = ReadPixels(image, new PixelRect(0, 0, width, height));
        int visible = 0, colored = 0, green = 0;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            if (pixels[i + 3] < 128) continue;
            visible++;
            int b = pixels[i], g = pixels[i + 1], r = pixels[i + 2];
            if (Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b)) > 30) colored++;
            if (g > r + 30 && g > b + 30) green++;
        }
        Assert.True(visible > 0 && colored >= visible * 0.2, $"{icon} must contain colored artwork, not a monochrome mask.");
        if (icon is "exclamationMark" or "questionMark")
            Assert.True(green >= visible * 0.2, $"{icon} must use the client's green NPC quest marker.");
    }

    private static byte[] ReadPixels(Bitmap image, PixelRect rect)
    {
        var pixels = new byte[rect.Width * rect.Height * 4];
        var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            image.CopyPixels(rect, handle.AddrOfPinnedObject(), pixels.Length, rect.Width * 4);
        }
        finally { handle.Free(); }
        return pixels;
    }

    [Fact]
    public void Duplication_destinations_show_ID_name_and_coordinates_without_inventing_missing_details()
    {
        var place = new MapPlace { MapId = 123, Area = "Library", X = 4, Y = -6 };
        Assert.Equal("123  Library  [4, -6]", new NpcDialoguesPage.MapOption(123, place).ToString());
        Assert.Equal(Words.T("dlg.anyMap"), new NpcDialoguesPage.MapOption(0, null).ToString());
        Assert.Equal($"999  {Words.T("dlg.unknownMap")}", new NpcDialoguesPage.MapOption(999, null).ToString());
        Assert.Equal("123  [4, -6]", new NpcDialoguesPage.MapOption(123,
            new MapPlace { MapId = 123, X = 4, Y = -6 }).ToString());
    }

    [AvaloniaFact]
    public void Hover_information_has_three_sections_and_reflects_current_dialogue_edits()
    {
        var target = new NpcDialoguesPage.DialogueTarget(
            new NpcSummary { Id = 7, Name = "Lorkos", Messages = 20, Replies = 30 }, new NpcDialogueKey(7, 123));
        var draft = new DialogueDraft { NpcId = 7, MapId = 123, Opening = 10 };
        draft.Lines[10] = new List<DraftChoice> { new() { Reply = 11 } };
        draft.AddOpening(new DialogueOpening { Message = 10, Quest = 5 });
        var place = new MapPlace { MapId = 123, Area = "Library", X = 4, Y = -6 };

        string[] Texts() => NpcDialoguesPage.DialogueTooltip(target, place, draft)
            .GetLogicalDescendants().OfType<TextBlock>().Select(text => text.Text!).ToArray();
        var text = Texts();
        Assert.Contains(Words.T("dlg.infoNpc") + " :", text);
        Assert.Contains(Words.T("dlg.infoMap") + " :", text);
        Assert.Contains(Words.T("dlg.infoDialogues") + " :", text);
        Assert.Contains("7  Lorkos", text);
        Assert.Contains("123  Library  [4, -6]", text);
        Assert.Contains(Words.T("npc.linesReplies", 20, 30), text);
        Assert.Contains(Words.T("npc.linesReplies", 1, 1), text);
        Assert.Contains(Words.T("dlg.defaultOpening") + " : 10", text);
        Assert.Contains(Words.T("dlg.openingCount", 1), text);
        draft.Lines[10].Add(new DraftChoice { Reply = 12 });
        Assert.Contains(Words.T("npc.linesReplies", 1, 2), Texts());
    }

    [AvaloniaFact]
    public void Hover_information_distinguishes_default_dialogues_from_missing_or_specific_dialogues()
    {
        var target = new NpcDialoguesPage.DialogueTarget(new NpcSummary { Id = 7 }, new NpcDialogueKey(7, 999));
        var empty = new DialogueDraft { NpcId = 7, MapId = 999 };
        var fallback = new DialogueDraft { NpcId = 7, Opening = 10 };
        fallback.Lines[10] = new List<DraftChoice>();
        string[] Texts(DialogueDraft? defaults) => NpcDialoguesPage.DialogueTooltip(target, null, empty, defaults)
            .GetLogicalDescendants().OfType<TextBlock>().Select(text => text.Text!).ToArray();
        Assert.Contains(Words.T("dlg.noDialogue"), Texts(null));
        Assert.Contains(Words.T("dlg.usingDefault"), Texts(fallback));
        Assert.Contains($"999  {Words.T("dlg.unknownMap")}", Texts(fallback));
        empty.Lines[20] = new List<DraftChoice>();
        Assert.DoesNotContain(Words.T("dlg.usingDefault"), Texts(fallback));
        Assert.Contains(Words.T("dlg.noDefaultMessage"), Texts(fallback));
    }

    [Fact]
    public void Tree_marks_cycles_and_shared_messages_without_expanding_them_twice()
    {
        var draft = new DialogueDraft { NpcId = 1, Opening = 1 };
        draft.Lines[1] = new List<DraftChoice> { new() { Reply = 11, Next = 2 }, new() { Reply = 12, Next = 2 } };
        draft.Lines[2] = new List<DraftChoice> { new() { Reply = 13, Next = 1 } };
        draft.Lines[3] = new List<DraftChoice>();
        draft.AddOpening(new DialogueOpening { Message = 2, ByBreed = new Dictionary<int, long> { [4] = 4 } });

        var rows = DialogueTree.Build(draft);

        Assert.Contains(rows, row => row.Message == 1 && row.Recursive);
        Assert.Contains(rows, row => row.Message == 2 && row.Repeated);
        Assert.Contains(rows, row => row.Kind == DialogueNodeKind.Opening && row.Repeated);
        Assert.Contains(rows, row => row.Kind == DialogueNodeKind.Breed && row.Breed == 4 && row.Message == 4);
        Assert.Contains(rows, row => row.Kind == DialogueNodeKind.Orphan && row.Message == 3);
        Assert.Single(rows, row => row.Kind == DialogueNodeKind.Reply && row.Choice!.Reply == 13);
    }

    [Fact]
    public void Opening_edits_and_removal_preserve_other_metadata_when_saved()
    {
        const string json = """
        {"dialogues":[{"npc":7,"opening":10,"openings":[
          {"message":10,"quest":4,"criterion":"Qa=4","extra":"first"},
          {"message":11,"quest":6,"byBreed":{"2":12},"extra":"keep"}],
          "lines":[{"message":10,"choices":[]},{"message":11,"choices":[]}]}]}
        """;
        string path = Path.Combine(Environment.CurrentDirectory, $"dialogue-tree-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, json);
            var original = NpcDialogueContent.LoadStrict(Encoding.UTF8.GetBytes(json), path).Rows.Single().Value.Value;
            var draft = DialogueDraft.From(original);
            draft.RemoveOpening(0);
            var opening = draft.Openings[0];
            draft.SetOpening(0, OpeningParameters.Apply(opening, field =>
                field.Name == nameof(DialogueOpening.Quest) ? "9" : OpeningParameters.Format(field, opening)));
            draft.AddOpening(new DialogueOpening { Message = 10, Cells = new[] { 5 } });
            NpcDialogueContent.Save(path, new[] { draft.Freeze() });

            var reloaded = NpcDialogueContent.LoadStrict(File.ReadAllBytes(path), path).Rows.Single().Value.Value;
            Assert.Equal(2, reloaded.Openings.Count);
            Assert.Equal(9, reloaded.Openings[0].Quest);
            Assert.Equal(12, reloaded.Openings[0].ByBreed[2]);
            Assert.Equal("keep", reloaded.Openings[0].ExtensionFields["extra"].GetString());
            Assert.Equal(new[] { 5 }, reloaded.Openings[1].Cells);
        }
        finally { File.Delete(path); }
    }

    [AvaloniaFact]
    public void Removing_a_message_link_keeps_other_links_and_the_message_definition()
    {
        if (!File.Exists(Paths.WorldDb)) return;
        const string json = """
        {"dialogues":[{"npc":1088,"opening":18562,"lines":[
          {"message":18562,"names":true,"choices":[{"reply":11,"next":2,"startsQuest":7,"criterion":"PL>9"},{"reply":12,"next":2}]},
          {"message":2,"choices":[{"reply":13}]},{"message":6169,"choices":[]}]},
          {"npc":1088,"map":999,"opening":5,"lines":[{"message":5,"choices":[]}]}]}
        """;
        string path = Path.Combine(Environment.CurrentDirectory, $"dialogue-link-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, json);
            var page = new NpcDialoguesPage(new WorldData(), path);
            page.OpenAt(1088, 0);
            var view = page.Build();
            var window = new Window { Width = 1400, Height = 900, Content = view };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var npcList = view.GetLogicalDescendants().OfType<ListBox>()
                .Single(box => box.ItemsSource is IEnumerable<NpcDialoguesPage.DialogueTarget>);
            var tree = view.GetLogicalDescendants().OfType<ListBox>().Single(box => box.Name == "DialogueTree");
            var actions = view.GetLogicalDescendants().OfType<Button>()
                .Single(button => Equals(button.Content, Words.T("dlg.manageOpenings")));
            var npcPosition = npcList.TranslatePoint(new Point(), view)!.Value;
            var treePosition = tree.TranslatePoint(new Point(), view)!.Value;
            var actionsPosition = actions.TranslatePoint(new Point(), view)!.Value;
            Assert.True(npcList.Bounds.Width > 0 && npcList.Bounds.Height > 0);
            Assert.True(tree.Bounds.Width > 0 && tree.Bounds.Height > 0);
            Assert.True(npcPosition.X + npcList.Bounds.Width <= treePosition.X);
            Assert.True(treePosition.Y + tree.Bounds.Height <= actionsPosition.Y);

            var search = view.GetLogicalDescendants().OfType<TextBox>()
                .Single(box => box.Watermark == Words.T("common.search"));
            search.Text = "1088";
            var targets = (IEnumerable<NpcDialoguesPage.DialogueTarget>)npcList.ItemsSource!;
            var perMap = targets.Single(target => target.Key.MapId == 999);
            var anyMap = targets.Single(target => target.Key.MapId == 0 && target.Npc.Id == 1088);
            npcList.SelectedItem = perMap;
            Assert.Contains((IEnumerable<DialogueNode>)tree.ItemsSource!, node => node.Message == 5);
            npcList.SelectedItem = anyMap;
            Dispatcher.UIThread.RunJobs();
            var hoveredRow = npcList.GetVisualDescendants().OfType<Grid>()
                .Single(row => row.DataContext is NpcDialoguesPage.DialogueTarget target &&
                    target.Key.Equals(anyMap.Key) && ToolTip.GetTip(row) != null);
            window.MouseMove(hoveredRow.TranslatePoint(new Point(5, 5), window)!.Value);
            Dispatcher.UIThread.RunJobs();
            var tooltip = Assert.IsAssignableFrom<Control>(ToolTip.GetTip(hoveredRow));
            Assert.Contains(tooltip.GetLogicalDescendants().OfType<TextBlock>(),
                block => block.Text == Words.T("dlg.infoDialogues") + " :");
            using var catalogue = new NpcCatalogue();
            string messageText = catalogue.LineText(18562);
            Assert.NotEmpty(messageText);
            Assert.Contains(view.GetVisualDescendants().OfType<TextBlock>(),
                text => PlainText(text).Contains(messageText, StringComparison.Ordinal));
            Assert.Contains(tree.GetVisualDescendants().OfType<TextBlock>(),
                text => PlainText(text).Contains($"18562  ·  {Words.T("dlg.messageType")}  ·", StringComparison.Ordinal));
            Assert.Contains(tree.GetVisualDescendants().OfType<TextBlock>(),
                text => PlainText(text).Contains($"11  ·  {Words.T("dlg.replyType")}  ·", StringComparison.Ordinal));
            var decorated = tree.GetVisualDescendants().OfType<Border>()
                .Single(row => row.Name == "DialogueOccurrence" && row.DataContext is DialogueNode node
                    && node.Kind == DialogueNodeKind.Reply && node.Choice!.Reply == 11);
            var replyText = decorated.GetVisualDescendants().OfType<TextBlock>()
                .Single(block => PlainText(block).Contains($"11  ·  {Words.T("dlg.replyType")}  ·", StringComparison.Ordinal));
            if (File.Exists(Paths.ClientUiIconsBundle))
            {
                var icon = decorated.GetVisualDescendants().OfType<Image>()
                    .Single(image => Equals(ToolTip.GetTip(image), Words.T("dlg.badge.startsQuest")));
                Assert.NotNull(icon.Source);
                AssertColored(Assert.IsAssignableFrom<Bitmap>(icon.Source), "exclamationMark");
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                using var frame = window.CaptureRenderedFrame();
                Assert.NotNull(frame);
                var position = icon.TranslatePoint(new Point(), window)!.Value;
                double scale = window.RenderScaling;
                var rect = new PixelRect((int)(position.X * scale), (int)(position.Y * scale),
                    (int)(icon.Bounds.Width * scale), (int)(icon.Bounds.Height * scale));
                var rendered = ReadPixels(frame, rect);
                int green = 0;
                for (int i = 0; i < rendered.Length; i += 4)
                    if (rendered[i + 1] > rendered[i + 2] + 30 && rendered[i + 1] > rendered[i] + 30) green++;
                Assert.True(green > 10, "The inline quest image must actually render green, independently of the text color.");
                var inlines = replyText.Inlines!.ToArray();
                Assert.EndsWith($"{Words.T("dlg.replyType")}  ·  ", Assert.IsType<Run>(inlines[0]).Text);
                Assert.Same(icon, Assert.IsType<InlineUIContainer>(inlines[1]).Child);
                Assert.IsType<Run>(inlines[^1]);
                Assert.True(icon.Bounds.Width > 0 && icon.Bounds.Height > 0);
                var message = tree.GetVisualDescendants().OfType<TextBlock>()
                    .Single(block => PlainText(block).Contains($"18562  ·  {Words.T("dlg.messageType")}  ·", StringComparison.Ordinal));
                var messageInlines = message.Inlines!.ToArray();
                Assert.EndsWith($"{Words.T("dlg.messageType")}  ·  ", Assert.IsType<Run>(messageInlines[0]).Text);
                Assert.NotNull(Assert.IsType<Image>(Assert.IsType<InlineUIContainer>(messageInlines[1]).Child).Source);
                Assert.Equal(messageText, Assert.IsType<Run>(messageInlines[^1]).Text);
            }
            window.MouseMove(replyText.TranslatePoint(new Point(5, 5), window)!.Value);
            Dispatcher.UIThread.RunJobs();
            var replyTooltip = Assert.IsAssignableFrom<Control>(ToolTip.GetTip(decorated));
            Assert.Contains("PL>9", TooltipText(replyTooltip));
            Assert.Contains(Words.T("dlg.field.StartsQuest"), TooltipText(replyTooltip));
            if (File.Exists(Paths.ClientUiIconsBundle))
            {
                var detail = replyTooltip.GetLogicalDescendants().OfType<TextBlock>()
                    .Single(block => PlainText(block).StartsWith(Words.T("dlg.field.StartsQuest") + " :", StringComparison.Ordinal));
                var image = Assert.IsType<Image>(Assert.IsType<InlineUIContainer>(detail.Inlines![0]).Child);
                AssertColored(Assert.IsAssignableFrom<Bitmap>(image.Source), "exclamationMark");
            }
            var rows = (IEnumerable<DialogueNode>)tree.ItemsSource!;
            var suggestions = view.GetLogicalDescendants().OfType<ListBox>().Single(box => box.Name == "DialogueSuggestions");
            var source = catalogue.Source(1088)!;
            Assert.Equal(source.Replies.Select(reply => reply.Id),
                ((IEnumerable<NpcDialoguesPage.DialogueSuggestion>)suggestions.ItemsSource!).Select(reply => reply.Entry.Id));
            suggestions.SelectedIndex = 0;
            long replyId = source.Replies[0].Id;
            Assert.False(((IEnumerable<NpcDialoguesPage.DialogueSuggestion>)suggestions.ItemsSource!)
                .First(item => item.Entry.Id == replyId).InTree);
            var replyPicker = view.GetLogicalDescendants().OfType<AutoCompleteBox>()
                .Single(box => box.Watermark == Words.T("dlg.everyReply"));
            Assert.Equal(replyId.ToString(), replyPicker.Text);
            var add = view.GetLogicalDescendants().OfType<Button>()
                .Single(button => Equals(button.Content, Words.T("dlg.addLine")));
            Assert.True(add.IsEnabled);
            replyPicker.Text = "999999";
            Dispatcher.UIThread.RunJobs();
            Assert.Null(suggestions.SelectedItem);
            suggestions.SelectedIndex = 0;
            add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(((IEnumerable<NpcDialoguesPage.DialogueSuggestion>)suggestions.ItemsSource!)
                .First(item => item.Entry.Id == replyId).InTree);
            Dispatcher.UIThread.RunJobs();
            Assert.Contains(suggestions.GetVisualDescendants().OfType<TextBlock>(),
                text => text.DataContext is NpcDialoguesPage.DialogueSuggestion item && item.Entry.Id == replyId
                    && Equals(text.Foreground, Skin.DoneBrush));
            rows = (IEnumerable<DialogueNode>)tree.ItemsSource!;
            tree.SelectedItem = rows.Single(row => row.Kind == DialogueNodeKind.Reply && row.Choice!.Reply == replyId);
            view.GetLogicalDescendants().OfType<Button>().Single(button => Equals(button.Content, Words.T("dlg.dropLine")))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            rows = (IEnumerable<DialogueNode>)tree.ItemsSource!;
            tree.SelectedItem = rows.Single(row => row.Kind == DialogueNodeKind.DefaultOpening);
            Assert.False(((IEnumerable<NpcDialoguesPage.DialogueSuggestion>)suggestions.ItemsSource!)
                .First(item => item.Entry.Id == replyId).InTree);

            var replyNode = rows.First(row => row.Kind == DialogueNodeKind.Reply);
            tree.SelectedItem = replyNode;
            Assert.Equal(source.Messages.Select(message => message.Id),
                ((IEnumerable<NpcDialoguesPage.DialogueSuggestion>)suggestions.ItemsSource!).Select(message => message.Entry.Id));
            Assert.True(((IEnumerable<NpcDialoguesPage.DialogueSuggestion>)suggestions.ItemsSource!)
                .Single(item => item.Entry.Id == 6169).InTree);
            suggestions.SelectedIndex = 0;
            var messagePicker = view.GetLogicalDescendants().OfType<AutoCompleteBox>()
                .Single(box => box.Watermark == Words.T("dlg.everyLine"));
            Assert.Equal(source.Messages[0].Id.ToString(), messagePicker.Text);

            var occurrences = rows.Where(row => row.Kind == DialogueNodeKind.Message && row.Message == 2).ToArray();
            Assert.Equal(2, occurrences.Length);
            foreach (var occurrence in occurrences)
            {
                tree.SelectedItem = occurrence;
                Dispatcher.UIThread.RunJobs();
                var markers = tree.GetVisualDescendants().OfType<Border>()
                    .Where(border => border.Name == "DialogueOccurrence"
                        && border.DataContext is DialogueNode node && node.Kind == DialogueNodeKind.Message && node.Message == 2)
                    .ToArray();
                Assert.Equal(2, markers.Length);
                Assert.All(markers, marker => Assert.Equal(Color.Parse("#664A326D"),
                    Assert.IsAssignableFrom<ISolidColorBrush>(marker.Background).Color));
            }
            tree.SelectedItem = replyNode;
            Dispatcher.UIThread.RunJobs();
            Assert.DoesNotContain(tree.GetVisualDescendants().OfType<Border>(),
                marker => marker.Name == "DialogueOccurrence" && marker.Background is ISolidColorBrush brush
                    && brush.Color == Color.Parse("#664A326D"));

            tree.SelectedItem = occurrences.Single(row => row.Repeated);
            view.GetLogicalDescendants().OfType<Button>().Single(button => Equals(button.Content, Words.T("dlg.dropLine")))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            view.GetLogicalDescendants().OfType<AutoCompleteBox>()
                .Single(box => box.Watermark == Words.T("dlg.everyLine")).Text = "3";
            view.GetLogicalDescendants().OfType<Button>().Single(button => Equals(button.Content, Words.T("dlg.addOpening")))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            view.GetLogicalDescendants().OfType<Button>().Single(button => Equals(button.Content, Words.T("dlg.save")))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var saved = NpcDialogueContent.LoadStrict(File.ReadAllBytes(path), path).Rows
                .Single(row => row.Key.MapId == 0).Value.Value;
            Assert.Equal(2, saved.Lines.Single(line => line.Message == 18562).Choices[0].Next);
            Assert.Equal(0, saved.Lines.Single(line => line.Message == 18562).Choices[1].Next);
            Assert.Equal(13, saved.Lines.Single(line => line.Message == 2).Choices[0].Reply);
            Assert.Equal(3, Assert.Single(saved.Openings).Message);
            window.Close();
        }
        finally { File.Delete(path); }
    }
}
