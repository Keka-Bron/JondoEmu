using System.Collections.Generic;
using System.IO;
using System.Linq;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.World.Content;
using Xunit;

namespace Jondo.Unity.Tests.Content
{
    /// <summary>
    /// A reply that opens a dungeon door in its own words: Virgil's «Mostrarle las plumas y usar la
    /// llave» in Lord Crow's library, which the guardians' wording search cannot read.
    /// </summary>
    public class DialogueDoorTests
    {
        private const string Tree = """
            { "dialogues": [
              { "npc": 774, "map": 159121408, "opening": 3166, "lines": [
                { "message": 3166, "choices": [
                  { "reply": 78002, "criterion": "HA=632&HA=633&HA=634", "door": "key" },
                  { "reply": 78005, "criterion": "HA=632&HA=633&HA=634", "door": "keyring" },
                  { "reply": 77995 } ] } ] } ] }
            """;

        private static NpcDialogue Read(string json)
        {
            string path = Path.GetTempFileName();
            try
            {
                File.WriteAllText(path, json);
                return NpcDialogueContent.Load(path).Rows.Single().Value.Value;
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void The_door_is_read_and_written_back()
        {
            var tree = Read(Tree);
            var choices = tree.Lines.Single().Choices;
            Assert.Equal(DialogueChoice.KeyDoor, choices[0].Door);
            Assert.Equal(DialogueChoice.KeyringDoor, choices[1].Door);
            Assert.Equal("", choices[2].Door);
            Assert.True(tree.OpensADoor);
            Assert.Empty(NpcDialogueContent.Complaints(tree));

            string path = Path.GetTempFileName();
            try
            {
                NpcDialogueContent.Save(path, new[] { tree });
                var again = NpcDialogueContent.Load(path).Rows.Single().Value.Value;
                Assert.Equal(new[] { "key", "keyring", "" }, again.Lines.Single().Choices.Select(c => c.Door));
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void A_door_that_is_neither_the_key_nor_the_keyring_is_complained_about()
        {
            var tree = Read(Tree.Replace("\"door\": \"keyring\"", "\"door\": \"gate\""));
            Assert.Contains(NpcDialogueContent.Complaints(tree), complaint => complaint.Contains("«gate»"));
        }

        [Fact]
        public void A_tree_without_a_door_opens_none()
        {
            var tree = Read(Tree.Replace(", \"door\": \"key\"", "").Replace(", \"door\": \"keyring\"", ""));
            Assert.False(tree.OpensADoor);
        }

        /// <summary>
        /// Without key or keyring the door replies go, and the line is left with none: the run is
        /// still resumed there. A line with no door at all is the «come closer» one.
        /// </summary>
        [Fact]
        public void Only_a_line_without_a_door_says_to_come_closer()
        {
            var tree = Read(Tree);
            Assert.False(DungeonHandler.OnlySaysToComeCloser(tree, tree.Lines.Single()));
            var far = Read(Tree.Replace(", \"door\": \"key\"", "").Replace(", \"door\": \"keyring\"", ""));
            Assert.True(DungeonHandler.OnlySaysToComeCloser(tree, far.Lines.Single()));
            Assert.False(DungeonHandler.OnlySaysToComeCloser(far, far.Lines.Single()));
            Assert.False(DungeonHandler.OnlySaysToComeCloser(null, null));
        }

        [Fact]
        public void The_written_door_names_the_way_in()
        {
            Assert.Equal(DungeonHandler.EntryMethod.Key, DungeonHandler.WrittenDoor(DialogueChoice.KeyDoor));
            Assert.Equal(DungeonHandler.EntryMethod.Keyring, DungeonHandler.WrittenDoor(DialogueChoice.KeyringDoor));
            Assert.Null(DungeonHandler.WrittenDoor(""));
            Assert.Null(DungeonHandler.WrittenDoor("gate"));
            // A resume is no way in: it goes back to where the run stopped.
            Assert.Null(DungeonHandler.WrittenDoor(DialogueChoice.ResumeDoor));
        }

        /// <summary>
        /// The Source keepers' replies name the dungeon they open and the resume door: one door, an
        /// adventure-mode dungeon and its normal-mode twin (La Psicopompa's 209 and 210).
        /// </summary>
        private const string Keeper = """
            { "dialogues": [
              { "npc": 8090, "map": 241972244, "opening": 71437, "lines": [
                { "message": 71437, "choices": [
                  { "reply": 94340, "next": 71439, "door": "resume", "dungeon": 209 },
                  { "reply": 94344, "criterion": "OA=9104", "door": "key", "dungeon": 210 },
                  { "reply": 94345 } ] },
                { "message": 71439, "choices": [
                  { "reply": 94339, "door": "resume", "dungeon": 209 } ] } ] } ] }
            """;

        [Fact]
        public void The_dungeon_and_the_resume_door_are_read_and_written_back()
        {
            var tree = Read(Keeper);
            var first = tree.Lines[0].Choices;
            Assert.Equal((DialogueChoice.ResumeDoor, 209), (first[0].Door, first[0].Dungeon));
            Assert.Equal((DialogueChoice.KeyDoor, 210), (first[1].Door, first[1].Dungeon));
            Assert.Equal(("", 0), (first[2].Door, first[2].Dungeon));
            Assert.Empty(NpcDialogueContent.Complaints(tree));

            string path = Path.GetTempFileName();
            try
            {
                NpcDialogueContent.Save(path, new[] { tree });
                string text = File.ReadAllText(path);
                Assert.Contains("\"dungeon\": 209", text);
                var again = NpcDialogueContent.Load(path).Rows.Single().Value.Value;
                Assert.Equal(new[] { 209, 210, 0 }, again.Lines[0].Choices.Select(c => c.Dungeon));
                Assert.Equal(new[] { "resume", "key", "" }, again.Lines[0].Choices.Select(c => c.Door));
                Assert.Equal(209, again.Lines[1].Choices.Single().Dungeon);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void A_dungeon_without_a_door_or_below_one_is_complained_about()
        {
            var bare = Read(Keeper.Replace("\"criterion\": \"OA=9104\", \"door\": \"key\", ", "\"criterion\": \"OA=9104\", "));
            Assert.Contains(NpcDialogueContent.Complaints(bare), complaint => complaint.Contains("no door"));

            var negative = Read(Keeper.Replace("\"dungeon\": 210", "\"dungeon\": -210"));
            Assert.Contains(NpcDialogueContent.Complaints(negative), complaint => complaint.Contains("-210"));
        }
    }
}
