using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Jondo.Unity.Studio.Ui;
using Xunit;

namespace Jondo.Unity.Tests.Studio;

public sealed class CriterionEditorTests
{
    [AvaloniaFact]
    public void Groups_can_be_nested_joined_and_edited_without_losing_other_conditions()
    {
        var editor = new CriterionEditor("Qa=1");
        Click(Groups(editor).First(), "CriterionAddGroup");
        Assert.False(Find<Button>(editor, "CriterionAccept").IsEnabled);
        var nested = Groups(editor).Last();
        Find<ComboBox>(nested, "CriterionGroupJoin").SelectedIndex = 1;
        Click(nested, "CriterionAddCondition");
        var values = editor.GetLogicalDescendants().OfType<TextBox>().Where(box => box.Name == "CriterionValue").ToArray();
        values.Last().Text = "2";
        var codes = editor.GetLogicalDescendants().OfType<TextBox>().Where(box => box.Name == "CriterionCode").ToArray();
        codes.Last().Text = "Qf";
        nested = Groups(editor).Last();
        Click(nested, "CriterionAddCondition");
        editor.GetLogicalDescendants().OfType<TextBox>().Where(box => box.Name == "CriterionCode").Last().Text = "PL";
        editor.GetLogicalDescendants().OfType<ComboBox>().Where(box => box.Name == "CriterionOperator").Last().SelectedItem = ">";
        editor.GetLogicalDescendants().OfType<TextBox>().Where(box => box.Name == "CriterionValue").Last().Text = "10";

        Assert.Equal("Qa=1&(Qf=2|PL>10)", Find<TextBox>(editor, "CriterionRaw").Text);
        Assert.True(Find<Button>(editor, "CriterionAccept").IsEnabled);
        Assert.Contains(Groups(editor).Last().GetLogicalDescendants().OfType<TextBlock>(),
            text => text.Name == "CriterionGroupDescription" && text.Text!.Contains(Words.T("criterion.anyDescription"))
                && text.Text.Contains("10") && text.Text.Contains("2"));
        Assert.Contains(editor.GetLogicalDescendants().OfType<TextBlock>(),
            text => text.Name == "CriterionConditionDescription" && text.Text!.Contains("10"));

        nested = Groups(editor).Last();
        nested.GetLogicalDescendants().OfType<Button>().Where(button => button.Name == "CriterionRemoveCondition").Last()
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("Qa=1&(Qf=2)", Find<TextBox>(editor, "CriterionRaw").Text);
        Click(Groups(editor).Last(), "CriterionRemoveGroup");
        Assert.Equal("Qa=1", Find<TextBox>(editor, "CriterionRaw").Text);
    }

    [AvaloniaFact]
    public void Unknown_and_invalid_original_criteria_are_not_discarded()
    {
        var unknown = new CriterionEditor("UnknownCode~value");
        Assert.Equal("UnknownCode~value", Find<TextBox>(unknown, "CriterionRaw").Text);
        Assert.Contains(unknown.GetLogicalDescendants().OfType<TextBlock>(),
            text => text.Name == "CriterionConditionDescription" && text.Text!.Contains(Words.T("criterion.contextWarning")));
        var invalid = new CriterionEditor("(Qa=1");
        Assert.True(Find<Button>(invalid, "CriterionAccept").IsEnabled);
        Assert.Equal("(Qa=1", Find<TextBox>(invalid, "CriterionRaw").Text);
        Find<TextBox>(invalid, "CriterionRaw").Text = "(Qa=2";
        Assert.False(Find<Button>(invalid, "CriterionAccept").IsEnabled);
        Find<TextBox>(invalid, "CriterionRaw").Text = "Qa=2";
        Assert.True(Find<Button>(invalid, "CriterionAccept").IsEnabled);
        Assert.Single(Groups(invalid));
    }

    private static Border[] Groups(Control root)
        => root.GetLogicalDescendants().OfType<Border>().Where(border => border.Name == "CriterionGroup").ToArray();

    private static T Find<T>(Control root, string name) where T : Control
        => root.GetLogicalDescendants().OfType<T>().Single(control => control.Name == name);

    private static void Click(Control root, string name)
        => Find<Button>(root, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
}
