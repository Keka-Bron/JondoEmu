using System.Collections.Generic;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Xunit;
using Kind = Jondo.Unity.Server.Managers.LinePlaceholders.Kind;

namespace Jondo.Unity.Tests.Content
{
    /// <summary>
    /// An NPC line's «#1», read off its text: the character's name, breed or level, or nothing
    /// this server can tell.
    /// </summary>
    public class LinePlaceholdersTests
    {
        [Theory]
        [InlineData("¡Te doy la bienvenida, #1! A este lugar sagrado...", Kind.Name)]
        [InlineData("Tú eres #1, ¿verdad? Me han hablado", Kind.Name)]
        [InlineData("#1... #1. ¿Por qué me desafías?", Kind.Name)]
        [InlineData("Con la excusa de ser un $breed#1, crees que todo te está permitido", Kind.Breed)]
        [InlineData("Soy de nivel #1.", Kind.Level)]
        [InlineData("no creas que tu nivel #1 me impresiona", Kind.Level)]
        public void What_the_line_says_is_filled(string text, Kind kind)
            => Assert.Equal(kind, LinePlaceholders.KindOf(text));

        /// <summary>
        /// A map: «$map#1», and the Source keepers' «mapa#1» / «map#1», whose Spanish and English
        /// texts lost the «$» the French one has. Never the character's name; the conversation fills it.
        /// </summary>
        [Theory]
        [InlineData("¿Quieres volver a $map#1?")]
        [InlineData("*un lugar aparece en tu mente: mapa#1 *")]
        [InlineData("*a place springs to mind: map#1 *")]
        public void A_map_is_not_the_character(string text)
        {
            Assert.Equal(Kind.Map, LinePlaceholders.KindOf(text));
            Assert.Null(LinePlaceholders.ValueOf(Kind.Map, "Someone", 9, 135));
        }

        [Theory]
        [InlineData("vuelve dentro de #1 hora/s si quieres seguir")]
        [InlineData("Vuelve dentro de #1 h, ya veremos")]
        [InlineData("te costará #1 kamas")]
        [InlineData("Actualmente, el resultado es #1 puntos.")]
        [InlineData("Soy uno de los #5 recaudadores del gremio #1.")]
        [InlineData("Una frase sin nada que rellenar.")]
        [InlineData("")]
        public void What_it_cannot_tell_is_left_alone(string text)
            => Assert.Equal(Kind.None, LinePlaceholders.KindOf(text));

        [Fact]
        public void Each_kind_takes_the_characters_value()
        {
            Assert.Equal("Someone", LinePlaceholders.ValueOf(Kind.Name, "Someone", 9, 135));
            Assert.Equal("9", LinePlaceholders.ValueOf(Kind.Breed, "Someone", 9, 135));
            Assert.Equal("135", LinePlaceholders.ValueOf(Kind.Level, "Someone", 9, 135));
            Assert.Null(LinePlaceholders.ValueOf(Kind.None, "Someone", 9, 135));
        }

        /// <summary>
        /// A line with a name and a reply that starts a quest keeps both sets of parameters.
        /// </summary>
        [Fact]
        public async Task A_named_line_keeps_its_replies_arguments()
        {
            var parameters = new Dictionary<long, IReadOnlyList<long>> { [19328] = new long[] { 34 } };
            var arguments = new Dictionary<long, IReadOnlyList<IReadOnlyList<long>>>
            {
                [19328] = new IReadOnlyList<long>[] { new long[] { 1425 } },
            };
            var capture = new EventCapture();
            await NpcHandler.SendQuestionAsync(capture.Session, 16285, [19328], parameters, arguments, ["Someone"]);
            var question = capture.Single<NpcDialogQuestionEvent>();
            Assert.Equal("Someone", Assert.Single(question.DialogParams));
            var action = Assert.Single(Assert.Single(question.VisibleReplies).Actions);
            Assert.Equal(34, action.Id);
            Assert.Equal(1425, Assert.Single(action.Parameters));
        }
    }
}
