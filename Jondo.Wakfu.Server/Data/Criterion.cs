using System.Globalization;
using System.Text.RegularExpressions;

namespace Jondo.Wakfu.Server.Data;

/// <summary>What is given to a function of a condition: a number, or a text such as "caster", in small letters.</summary>
public readonly record struct CriterionValue(double Number, string? Text);

/// <summary>The conditions of the client's tables. Whatever the server does not know counts as zero, which is also false.</summary>
public static partial class Criterion
{
    /// <summary>Answered for somebody at rest: in no state, with nothing special in the deck and nothing around.</summary>
    public static bool Holds(string criterion, int level) => Holds(criterion, (name, _) => name == "getlevel" ? level : 0);

    /// <summary>False as well for what cannot be read: better a missing effect than one that should not be there.</summary>
    /// <param name="answer">The value of a function, by its name in small letters and what it is given.</param>
    public static bool Holds(string criterion, Func<string, IReadOnlyList<CriterionValue>, double> answer) =>
        Holds(criterion, answer, inspectAll: false);

    /// <summary>The quest test solver can collect questions from every branch before trying alternatives.</summary>
    internal static bool Holds(string criterion, Func<string, IReadOnlyList<CriterionValue>, double> answer, bool inspectAll)
    {
        if (string.IsNullOrWhiteSpace(criterion))
            return true;
        var words = new Words([.. Word().Matches(criterion).Select(match => match.Value)], answer, inspectAll);
        try
        {
            return words.All() != 0;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    [GeneratedRegex("""\d+(?:\.\d+)?|"[^"]*"|\w+|==|!=|<>|<=|>=|&&|\|\||\S""")]
    private static partial Regex Word();

    private sealed class Words(string[] words, Func<string, IReadOnlyList<CriterionValue>, double> answer, bool inspectAll)
    {
        private int _at;
        private bool _skipping;

        /// <summary>What was worked out on the way and given a name.</summary>
        private readonly Dictionary<string, double> _named = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Some give names to what they need later, one after another; the last one is the condition.</summary>
        public double All()
        {
            while (_at + 1 < words.Length && char.IsLetter(words[_at][0]) && words[_at + 1] == "=")
            {
                string name = words[_at];
                _at += 2;
                _named[name] = Chosen();
                Need(";");
            }

            double value = Chosen();
            Take(";");
            return _at == words.Length ? value : throw new FormatException(words[_at]);
        }

        /// <summary>One thing if something holds, and another if not.</summary>
        private double Chosen()
        {
            if (!Take("if"))
                return Joined();
            double holds = One();
            Need("then");
            double yes = Read(holds != 0, Chosen);
            double no = Take("else") ? Read(holds == 0, Chosen) : 0;
            return holds != 0 ? yes : no;
        }

        // Consume and validate both paths. Only the selected path may query the game or draw lots.
        private double Read(bool needed, Func<double> branch)
        {
            bool outer = _skipping;
            _skipping |= !needed && !inspectAll;
            double result = branch();
            _skipping = outer;
            return result;
        }

        private bool Take(params ReadOnlySpan<string> any)
        {
            if (_at >= words.Length)
                return false;
            foreach (string word in any)
                if (string.Equals(words[_at], word, StringComparison.OrdinalIgnoreCase))
                {
                    _at++;
                    return true;
                }

            return false;
        }

        private void Need(string word)
        {
            if (!Take(word))
                throw new FormatException(word);
        }

        private static double Truth(bool holds) => holds ? 1 : 0;

        /// <summary>
        /// The client's grammar (eUo) has two steps and no more, and both go from right to left: what joins, all of it alike, and
        /// what compares or multiplies. So "a and b or c" is "a and (b or c)", and "a - b + c" is "a - (b + c)".
        /// </summary>
        private double Joined()
        {
            double value = Compared();
            if (Take("and", "&&")) return Truth(Read(value != 0, Joined) != 0 && value != 0);
            if (Take("or", "||")) return Truth(Read(value == 0, Joined) != 0 || value != 0);
            if (Take("xor")) return Truth(Joined() != 0 != (value != 0));
            if (Take("+")) return value + Joined();
            return Take("-") ? value - Joined() : value;
        }

        private double Compared()
        {
            double value = One();
            if (Take("==", "=")) return Truth(value == Compared());
            if (Take("!=", "<>")) return Truth(value != Compared());
            if (Take("<=")) return Truth(value <= Compared());
            if (Take(">=")) return Truth(value >= Compared());
            if (Take("<")) return Truth(value < Compared());
            if (Take(">")) return Truth(value > Compared());
            if (Take("*")) return value * Compared();
            if (Take("/")) return Compared() is var by and not 0 ? value / by : 0;
            return Take("%") ? Compared() is var rest and not 0 ? value % rest : 0 : value;
        }

        private CriterionValue Given()
        {
            if (_at < words.Length && words[_at][0] == '"')
                return new CriterionValue(0, words[_at++].Trim('"').ToLowerInvariant());
            return new CriterionValue(Chosen(), null);
        }

        private double One()
        {
            if (Take("-"))
                return -One();
            if (Take("not", "!"))
                return Truth(One() == 0);
            if (Take("("))
            {
                double inside = Chosen();
                Need(")");
                return inside;
            }

            if (Take("#"))                               // the client writes what is between them on its own line
            {
                double inside = Chosen();
                Take("#");
                return inside;
            }

            if (Take("@"))                               // and says this text in place of what goes after it
            {
                Need("(");
                _at++;
                Need(")");
                double told = Chosen();
                Need("@");
                return told;
            }

            if (_at >= words.Length)
                throw new FormatException("the end");
            string word = words[_at++];
            if (word[0] == '"')
                return 0;
            if (double.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out double number))
                return number;
            if (!char.IsLetter(word[0]))
                throw new FormatException(word);
            List<CriterionValue> given = [];
            if (Take("(") && !Take(")"))
            {
                do given.Add(Given());
                while (Take(","));
                Need(")");
            }

            string name = word.ToLowerInvariant();
            if (_skipping || name == "false")
                return 0;
            return name == "true" ? 1 : _named.TryGetValue(name, out double known) ? known : answer(name, given);
        }
    }
}
