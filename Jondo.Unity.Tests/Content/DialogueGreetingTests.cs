using System.IO;
using System.Linq;
using Jondo.Unity.World.Content;
using Xunit;

namespace Jondo.Unity.Tests.Content;

/// <summary>Openings that draw one of several lines («oneOf»): the horned god's adepts of quest 1789.</summary>
public sealed class DialogueGreetingTests
{
    const string Tree = """
        { "dialogues": [
          { "npc": 3491, "map": 0, "opening": 26047,
            "openings": [ { "oneOf": [26047, 26048, 26049] } ],
            "lines": [
              { "message": 26047, "choices": [ { "reply": 31232 } ] },
              { "message": 26048, "choices": [ { "reply": 31233 } ] },
              { "message": 26049, "choices": [ { "reply": 31234 } ] } ] } ] }
        """;

    static NpcDialogue Read(string json)
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, json);
            return NpcDialogueContent.Load(path).Rows.Single().Value.Value;
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Every_greeting_comes_up_sooner_or_later_and_no_other()
    {
        var opening = Read(Tree).Openings.Single();
        var heard = Enumerable.Range(0, 400).Select(_ => opening.MessageFor(8)).ToHashSet();
        Assert.Equal(new[] { 26047L, 26048, 26049 }, heard.Order());
    }

    [Fact]
    public void The_greetings_are_written_back()
    {
        var tree = Read(Tree);
        Assert.Empty(NpcDialogueContent.Complaints(tree));
        string path = Path.GetTempFileName();
        try
        {
            NpcDialogueContent.Save(path, new[] { tree });
            Assert.Equal(new[] { 26047L, 26048, 26049 }, NpcDialogueContent.Load(path).Rows.Single().Value.Value.Openings.Single().OneOf);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void A_greeting_that_is_not_one_of_its_lines_is_complained_about() =>
        Assert.Contains(NpcDialogueContent.Complaints(Read(Tree.Replace("26048, 26049]", "26048, 99999]"))), c => c.Contains("99999"));
}
