using System.Collections.Generic;
using System.Linq;

namespace Jondo.Unity.Studio.Pages
{
    internal enum DialogueNodeKind { DefaultOpening, Opening, Breed, Orphan, Message, Reply }

    internal sealed record DialogueNode(
        DialogueNodeKind Kind, int Depth, long Message, DraftChoice? Choice = null,
        int OpeningIndex = -1, int Breed = 0, bool Recursive = false, bool Repeated = false);

    internal static class DialogueTree
    {
        public static List<DialogueNode> Build(DialogueDraft draft)
        {
            var rows = new List<DialogueNode>();
            var seen = new HashSet<long>();

            void Message(long id, int depth, DialogueNodeKind kind, DraftChoice? incoming,
                         int opening, int breed, HashSet<long> ancestors)
            {
                bool recursive = id != 0 && ancestors.Contains(id);
                bool repeated = id != 0 && !recursive && seen.Contains(id);
                rows.Add(new DialogueNode(kind, depth, id, incoming, opening, breed, recursive, repeated));
                if (id == 0 || recursive || repeated) return;
                seen.Add(id);
                ancestors.Add(id);
                foreach (var choice in draft.Under(id))
                {
                    rows.Add(new DialogueNode(DialogueNodeKind.Reply, depth + 1, id, choice));
                    if (choice.Next != 0)
                        Message(choice.Next, depth + 2, DialogueNodeKind.Message, choice, -1, 0, ancestors);
                }
                ancestors.Remove(id);
            }

            long fallback = draft.Opening != 0 ? draft.Opening : draft.Lines.Keys.FirstOrDefault();
            if (fallback != 0)
                Message(fallback, 0, DialogueNodeKind.DefaultOpening, null, -1, 0, new HashSet<long>());

            for (int i = 0; i < draft.Openings.Count; i++)
            {
                var opening = draft.Openings[i];
                foreach (long line in opening.OneOf.Count > 0 ? opening.OneOf : new[] { opening.Message })
                    Message(line, 0, DialogueNodeKind.Opening, null, i, 0, new HashSet<long>());
                foreach (var breed in opening.ByBreed.OrderBy(pair => pair.Key))
                    Message(breed.Value, 1, DialogueNodeKind.Breed, null, i, breed.Key, new HashSet<long>());
            }

            foreach (long id in draft.Lines.Keys)
                if (!seen.Contains(id))
                    Message(id, 0, DialogueNodeKind.Orphan, null, -1, 0, new HashSet<long>());
            return rows;
        }
    }
}
