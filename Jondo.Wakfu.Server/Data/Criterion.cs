using System.Globalization;
using System.Text.RegularExpressions;

namespace Jondo.Wakfu.Server.Data;

/// <summary>
/// The conditions of the client's tables, answered for somebody at rest: in no state, with nothing special in the deck
/// and nothing around. Whatever the server does not know counts as zero, which is also false.
/// </summary>
public static partial class Criterion
{
    /// <summary>False as well for what cannot be read: better a missing effect than one that should not be there.</summary>
    public static bool Holds(string criterion, int level)
    {
        if (string.IsNullOrWhiteSpace(criterion))
            return true;
        var words = new Words([.. Word().Matches(criterion).Select(match => match.Value)], level);
        try
        {
            double value = words.Either();
            return words.Finished && value != 0;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    [GeneratedRegex("""\d+(?:\.\d+)?|"[^"]*"|\w+|==|!=|<>|<=|>=|&&|\|\||[^\s#]""")]
    private static partial Regex Word();

    private sealed class Words(string[] words, int level)
    {
        private int _at;

        public bool Finished => _at == words.Length;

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

        public double Either()
        {
            double value = Both();
            while (Take("or", "||"))
                value = Truth((Both() != 0) | (value != 0));
            return value;
        }

        private double Both()
        {
            double value = Not();
            while (Take("and", "&&"))
                value = Truth((Not() != 0) & (value != 0));
            return value;
        }

        private double Not() => Take("not", "!") ? Truth(Not() == 0) : Compared();

        private double Compared()
        {
            double value = Sum();
            while (true)
            {
                if (Take("==", "=")) value = Truth(value == Sum());
                else if (Take("!=", "<>")) value = Truth(value != Sum());
                else if (Take("<=")) value = Truth(value <= Sum());
                else if (Take(">=")) value = Truth(value >= Sum());
                else if (Take("<")) value = Truth(value < Sum());
                else if (Take(">")) value = Truth(value > Sum());
                else return value;
            }
        }

        private double Sum()
        {
            double value = Product();
            while (true)
            {
                if (Take("+")) value += Product();
                else if (Take("-")) value -= Product();
                else return value;
            }
        }

        private double Product()
        {
            double value = One();
            while (true)
            {
                if (Take("*")) value *= One();
                else if (Take("/")) value = One() is var by and not 0 ? value / by : 0;
                else if (Take("%")) value = One() is var rest and not 0 ? value % rest : 0;
                else return value;
            }
        }

        private double One()
        {
            if (Take("-"))
                return -One();
            if (Take("not", "!"))
                return Truth(One() == 0);
            if (Take("("))
            {
                double inside = Either();
                Need(")");
                return inside;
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
            if (Take("(") && !Take(")"))
            {
                do Either();
                while (Take(","));
                Need(")");
            }

            return word.ToLowerInvariant() switch { "true" => 1, "getlevel" => level, _ => 0 };
        }
    }
}
