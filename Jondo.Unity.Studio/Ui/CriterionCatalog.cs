using System;
using System.Collections.Generic;
using System.Linq;

namespace Jondo.Unity.Studio.Ui
{
    internal static class CriterionCatalog
    {
        internal static readonly string[] Codes =
        {
            "Qa", "Qf", "Qc", "QF", "Qs", "Qo", "QQ", "PL", "PG", "PS", "PK", "Pw",
            "Pm", "PB", "Po", "PZ", "PX", "PN", "Ps", "Pa", "Pr", "PO", "Pn", "PE", "PT",
            "PJ", "Pj", "CU", "HA", "OA", "Oa", "OO", "Ot", "Ue", "Sc", "SH", "Sh",
            "Sd", "SG", "SD", "SC", "ST", "BT", "OV", "WE", "DD", "DH", "DM", "KL",
            "CA", "CC", "CI", "CS", "CV", "CW", "ca", "cc", "ci", "cs", "cv", "cw",
            "EM", "Ef", "EH", "EC", "ES", "EA", "Ea", "NT", "EB", "HD", "NC",
            "EI", "Eu", "EJ", "ET", "EY", "EW", "EZ", "Et", "Ez", "Xs", "Xj", "Xc",
            "Ad", "HP", "lB", "BI", "Ss", "Mt", "Ms", "Ga", "RV", "Sv",
        };

        private static readonly HashSet<string> Known = new(Codes, StringComparer.Ordinal);
        private static readonly HashSet<string> Contextual = new(StringComparer.Ordinal)
            { "PN", "RV", "Sv", "Sc", "Mt", "Ms", "Ga", "Ss" };
        private static readonly HashSet<string> BooleanCodes = new(StringComparer.Ordinal)
            { "Qa", "Qf", "Qc", "Qs", "HA", "OA", "OO", "Ot", "PE", "PT", "PX" };

        internal static string Label(string code)
        {
            if (!Known.Contains(code)) return Words.T("criterion.unknownCode", code);
            string key = "criterion.code." + code;
            string label = Words.T(key);
            return label == key ? Words.T("criterion.specialCode", code) : label;
        }

        internal static string Describe(CriterionCondition condition, Func<string, string, string>? describeValue = null)
        {
            string code = condition.Code.Trim();
            string raw = condition.Value.Trim();
            if (code.Length == 0 || raw.Length == 0) return Words.T("criterion.incomplete");
            string value = describeValue?.Invoke(code, raw) ?? raw;
            string op = Words.T("criterion.op." + condition.Operator);
            string detail = Words.T("criterion.description", Label(code), op, value);
            if (BooleanCodes.Contains(code) && condition.Operator is '=' or '!')
                detail = Words.T(condition.Operator == '=' ? "criterion.hasFact" : "criterion.lacksFact", Label(code), value);
            if (code == "Qo" && condition.Operator is '=' or '!' or '>' or '<')
                detail = Words.T(condition.Operator switch
                {
                    '=' => "criterion.objectivePending",
                    '!' => "criterion.objectiveNotPending",
                    '>' => "criterion.objectiveDone",
                    _ => "criterion.objectiveNotDone",
                }, value);
            if (code is "PO" or "PJ" or "Pj" && condition.Operator is '=' or '!' && !raw.Contains(','))
                detail = Words.T(condition.Operator == '=' ? "criterion.hasFact" : "criterion.lacksFact", Label(code), value);
            var args = raw.Split(',');
            if (args.Length == 2 && code is "PO" or "PJ" or "Pj" or "QF")
                detail = Words.T(code switch
                {
                    "PO" => "criterion.itemQuantity",
                    "QF" => "criterion.questCompletions",
                    _ => "criterion.professionLevel",
                }, describeValue?.Invoke(code, args[0].Trim()) ?? args[0].Trim(), op, args[1].Trim());
            if (code == "PO" && condition.Operator is 'E' or 'X')
                detail = Words.T(condition.Operator == 'E' ? "criterion.worn" : "criterion.notWorn", value);
            bool unsupported = condition.Operator == '~' || condition.Operator is 'E' or 'X' && code != "PO"
                || BooleanCodes.Contains(code) && condition.Operator is not ('=' or '!')
                || code is "PO" or "PJ" or "Pj" && condition.Operator is '<' or '>' && !raw.Contains(',')
                || code == "PX" && raw != "A";
            if (!Known.Contains(code) || Contextual.Contains(code) || unsupported)
                detail += " " + Words.T("criterion.contextWarning");
            return detail;
        }

        internal static string DescribeGroup(CriterionGroup group, Func<string, string, string>? describeValue = null)
        {
            if (group.Children.Count == 0) return Words.T("criterion.emptyGroup");
            string join = " " + Words.T(group.Join == '&' ? "criterion.joinAnd" : "criterion.joinOr") + " ";
            return string.Join(join, group.Children.Select(child => child switch
            {
                CriterionCondition condition => Describe(condition, describeValue).TrimEnd('.'),
                CriterionGroup nested => "(" + DescribeGroup(nested, describeValue) + ")",
                _ => throw new InvalidOperationException("Unknown criterion node."),
            }));
        }

        internal static string[] Choices()
            => Codes.Select(code => $"{code}  ·  {Label(code)}").ToArray();
    }
}
