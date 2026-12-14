using System;
using System.Collections.Generic;
using System.Linq;

namespace Jondo.Unity.Studio.Ui
{
    internal abstract class CriterionNode
    {
        internal abstract string Write();
    }

    internal sealed class CriterionGroup : CriterionNode
    {
        internal char Join = '&';
        internal List<CriterionNode> Children { get; } = new();
        internal override string Write() => "(" + string.Join(Join, Children.Select(child => child.Write())) + ")";
    }

    internal sealed class CriterionCondition : CriterionNode
    {
        internal string Code = "";
        internal char Operator = '=';
        internal string Value = "";
        internal override string Write() => Code + Operator + Value;
    }

    /// <summary>Reads the expression grammar used by the runtime criterion parser.</summary>
    public static class CriterionSyntax
    {
        public static bool IsValid(string? text) => TryParse(text, out _);

        internal static bool TryParse(string? text, out CriterionGroup root)
        {
            root = new CriterionGroup();
            if (string.IsNullOrWhiteSpace(text)) return true;
            int at = 0;
            var parsed = Or(text, ref at);
            if (parsed == null || at != text.Length) return false;
            if (parsed is CriterionGroup group) root = group;
            else root.Children.Add(parsed);
            return true;
        }

        internal static string Write(CriterionGroup root)
            => root.Children.Count == 0 ? "" : string.Join(root.Join, root.Children.Select(child => child.Write()));

        private static CriterionNode? Or(string text, ref int at) => Joined(text, ref at, '|', And);
        private static CriterionNode? And(string text, ref int at) => Joined(text, ref at, '&', Term);

        private delegate CriterionNode? Reader(string text, ref int at);

        private static CriterionNode? Joined(string text, ref int at, char join, Reader read)
        {
            var first = read(text, ref at);
            if (first == null) return null;
            if (at >= text.Length || text[at] != join) return first;
            var group = new CriterionGroup { Join = join };
            group.Children.Add(first);
            while (at < text.Length && text[at] == join)
            {
                at++;
                var next = read(text, ref at);
                if (next == null) return null;
                group.Children.Add(next);
            }
            return group;
        }

        private static CriterionNode? Term(string text, ref int at)
        {
            if (at < text.Length && text[at] == '(')
            {
                at++;
                var inside = Or(text, ref at);
                if (inside == null || at >= text.Length || text[at] != ')') return null;
                at++;
                if (inside is CriterionGroup group) return group;
                var wrapper = new CriterionGroup();
                wrapper.Children.Add(inside);
                return wrapper;
            }

            int start = at;
            while (at < text.Length && text[at] != '&' && text[at] != '|' && text[at] != ')') at++;
            string term = text.Substring(start, at - start).Trim();
            if (term.IndexOf('(') >= 0) return null;
            int op = term.IndexOfAny(new[] { '=', '!', '<', '>', '~' });
            if (op < 0 && term.Length > 3 && (term[2] == 'E' || term[2] == 'X') &&
                term.Substring(3).All(c => char.IsDigit(c) || c == ','))
                op = 2;
            return op <= 0 || op == term.Length - 1 ? null : new CriterionCondition
            {
                Code = term.Substring(0, op),
                Operator = term[op],
                Value = term.Substring(op + 1),
            };
        }
    }
}
