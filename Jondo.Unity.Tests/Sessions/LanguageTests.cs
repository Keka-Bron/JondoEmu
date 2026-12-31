using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Tests.Sessions
{
    /// <summary>
    /// The language a client was launched with follows it to the session, and every command has
    /// something to say in all three.
    /// </summary>
    /// <remarks>
    /// These two arrived as startup guards in PR #15. They are pure code checks — no data file
    /// decides whether a catalogue has the same keys in three languages — so they live here, where
    /// they run in a second under `dotnet test`, and not on every single boot. Same rule that took
    /// the collision formula and the fight sheet out of the startup guard.
    /// </remarks>
    public class LanguageTests
    {
        [Fact]
        public void The_second_socket_keeps_the_language_the_first_one_chose()
        {
            // A session is bound over two sockets: one issues the ticket, another redeems it. The
            // language is chosen on the first and has to survive to the second, or every reply the
            // player gets comes back in the wrong language.
            SessionRegistry.AssertLanguageFollowsTicket();
        }

        [Theory]
        [InlineData("es", "es")]
        [InlineData("en", "en")]
        [InlineData("FR", "fr")]
        [InlineData("de", "en")]
        [InlineData("pt", "pt")]
        [InlineData("PT", "pt")]
        [InlineData("0", "es")]
        [InlineData("", "es")]
        public void A_game_language_the_server_has_no_texts_for_is_answered_in_English(string launched, string answered)
        {
            // The launcher can start the game in any pack the client brings; the server's own
            // texts are in four. A German player gets English, not Spanish.
            Assert.Equal(answered, SessionRegistry.NormalizeLanguage(launched));
        }

        [Fact]
        public void Every_command_text_exists_in_all_four_languages()
        {
            // A missing key does not throw when it is looked up: it falls back, and the player gets
            // one line in Spanish in the middle of a French conversation. Nobody reports that.
            CommandTexts.AssertCatalogs();
        }

        [Theory]
        [InlineData("es", "Apariencia de prueba retirada.", "Ejecutado: .skin (ver el chat)", "sabiduría")]
        [InlineData("en", "Trial skin removed.", "Done: .skin (see the chat)", "wisdom")]
        [InlineData("fr", "Apparence d'essai retirée.", "Exécuté : .skin (voir le chat)", "sagesse")]
        [InlineData("pt", "Aparência de teste removida.", "Executado: .skin (veja o chat)", "sabedoria")]
        public void Skin_console_and_stat_replies_use_the_requested_language(string language, string skin, string console, string stat)
        {
            Assert.Equal(skin, CommandTexts.Get(language, "skin.removed"));
            Assert.Equal(console, CommandTexts.Get(language, "console.done", "skin"));
            Assert.Equal(stat, CommandTexts.Get(language, "stat.wisdom"));
        }
    }
}
