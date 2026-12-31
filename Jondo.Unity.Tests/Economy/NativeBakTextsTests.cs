using System.IO;
using System.Runtime.CompilerServices;
using System.Linq;
using System.Text.RegularExpressions;
using JondoFix;
using Xunit;

namespace Jondo.Unity.Tests.Economy
{
    /// <summary>The kama exchange's own panels in JondoFix speak the client's language, not French in all of them.</summary>
    public sealed class NativeBakTextsTests
    {
        private static string Here([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;

        [Fact]
        public void Every_text_of_the_panels_is_asked_for_in_the_clients_language()
        {
            string source = File.ReadAllText(Path.Combine(Here(), "..", "..", "JondoFix", "NativeBakPortal.cs"));
            Assert.DoesNotMatch(new Regex("(Label|Button|Card|Metric|Notice|ShowMessage|AskConfirmation)\\(\"[^\"]*[A-Za-z]{3}"), source);
            var asked = Regex.Matches(source, "[(?:] ?\"((?:[^\"\\\\]|\\\\.)*[a-zà-ÿA-ZÀ-Ý]{3}(?:[^\"\\\\]|\\\\.)*)\"").Select(m => m.Groups[1].Value)
                .Where(NativeBakTexts.Rows.ContainsKey).Distinct().ToArray();
            Assert.Equal(NativeBakTexts.Rows.Keys.OrderBy(x => x), asked.OrderBy(x => x));   // none written and never asked for
        }

        [Fact]
        public void Each_row_has_the_five_other_languages_with_the_same_values_in_it()
        {
            static string[] Values(string text) => Regex.Matches(text, "\\{[0-9]\\}").Select(m => m.Value).Distinct().OrderBy(x => x).ToArray();
            Assert.All(NativeBakTexts.Rows, row =>
            {
                Assert.Equal(5, row.Value.Length);
                Assert.All(row.Value, text => { Assert.False(string.IsNullOrWhiteSpace(text)); Assert.Equal(Values(row.Key), Values(text)); });
            });
        }

        [Theory]
        [InlineData("fr", "Transférer 12 kamas de la réserve dans votre banque ?")]
        [InlineData("en", "Transfer 12 kamas from the reserve to your bank?")]
        [InlineData("es", "¿Transferir 12 kamas de la reserva a tu banco?")]
        [InlineData("ru", "Перевести камы из резерва в ваш банк: 12?")]
        [InlineData("it", "Transfer 12 kamas from the reserve to your bank?")]
        public void A_language_without_texts_reads_the_english_ones(string language, string text)
            => Assert.Equal(text, NativeBakTexts.For(language, "Transférer {0} kamas de la réserve dans votre banque ?", 12));
    }
}
