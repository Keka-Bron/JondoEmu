using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// Fight engine rules checked against the server's source code.
    /// </summary>
    /// <remarks>
    /// It is ugly and it does not matter: of the four things done to separate PvM from PvP, this is the
    /// only one still working six months from now. The other three fix what there is; this one
    /// keeps it from coming back.
    ///
    /// The two rules come from the two kinds of bug that gave fourteen errors in two afternoons of
    /// challenges, and both are invisible in review: the code compiles, the usual tests
    /// pass, and the bug is only seen from the OTHER player's screen.
    ///
    /// If one of the two fires and you are sure your case is good, add it to its list of
    /// exceptions WITH the reason written. That it costs a comment is part of the point.
    /// </remarks>
    public class FightArchitectureTests
    {
        private static string SolutionRoot()
        {
            var carpeta = new DirectoryInfo(Jondo.Unity.Launcher.Paths.Root);
            while (carpeta != null && !File.Exists(Path.Combine(carpeta.FullName, "Jondo.Unity.sln")))
            {
                carpeta = carpeta.Parent;
            }

            Assert.True(carpeta != null, "The solution root cannot be found from " + AppContext.BaseDirectory);
            return carpeta!.FullName;
        }

        private static string Fuente(string ruta)
        {
            string fichero = Path.Combine(SolutionRoot(), ruta);
            Assert.True(File.Exists(fichero), "Not there: " + fichero);
            return File.ReadAllText(fichero);
        }

        private const string ElMotor = "Jondo.Unity.Server/Handlers/FightHandler.cs";

        /// <summary>
        /// Files covered by the side-lookup and direct socket checks.
        /// </summary>
        private static readonly string[] ElMotorEntero =
        {
            ElMotor,
            "Jondo.Unity.Server/Handlers/FightJoin.cs",
            // Walking and its tackles, and what a defeat costs: partials of the same class.
            "Jondo.Unity.Server/Handlers/FightTackle.cs",
            "Jondo.Unity.Server/Handlers/FightDefeat.cs",
        };

        private static string Motor() => string.Join("\n", ElMotorEntero.Select(Fuente));

        // ═══════════════════════════════════════════════════════════════════
        //  Rule 1: nobody looks somebody up on a single side
        // ═══════════════════════════════════════════════════════════════════

        [Fact]
        public void Nadie_busca_combatientes_en_un_solo_bando()
        {
            // «fight.Azul.Find(f => f.Id == quien)» is the shape of this bug. Against monsters
            // it always hits because the only human is on blue; in a challenge it leaves the challenged
            // unable to reposition, without his initial waits and unable to abandon.
            //
            // To look someone up there is fight.Buscar(id); to know which side he is on, EquipoDe(id);
            // for his own and the others, Aliados(id) and Enemigos(id).
            var prohibido = new Regex(@"\.(Azul|Rojo)\.(Find|Exists|FirstOrDefault|Any|All)\b");

            var culpables = Culpables(Motor(), linea => prohibido.IsMatch(linea));

            Assert.True(culpables.Count == 0,
                "Lookups on a single side:" + Environment.NewLine + string.Join(Environment.NewLine, culpables));
        }

        // ═══════════════════════════════════════════════════════════════════
        //  Rule 2: what is broadcast cannot depend on who is looking
        // ═══════════════════════════════════════════════════════════════════

        [Fact]
        public void Lo_que_se_difunde_no_se_construye_desde_una_sesion()
        {
            // This is the one that found the jxw bug: a frame that carries inside «this
            // fighter is you», broadcast ONCE with that mark computed against whichever session
            // happened to be running. The other received his own points marked as someone else's.
            //
            // If the content changes depending on who receives it, it is not a broadcast: it is one frame per
            // person, and that is what ACadaUnoAsync is for -- or a helper like FichaATodosAsync.
            var malas = new List<string>();

            // FightHandler is partial. Include new files even when their names don't start with Fight.
            var handlers = Path.Combine(SolutionRoot(), "Jondo.Unity.Server", "Handlers");
            foreach (var path in Directory.EnumerateFiles(handlers, "*.cs", SearchOption.AllDirectories))
            {
                var source = File.ReadAllText(path);
                if (!source.Contains("ATodosAsync")) continue;
                foreach (var (line, call) in Difusiones(source))
                    if (UsesRecipient(call)) malas.Add($"{Path.GetFileName(path)}:{line}: {call}");
            }

            Assert.True(malas.Count == 0,
                "Broadcasts whose content depends on who is looking:" + Environment.NewLine
                + string.Join(Environment.NewLine, malas));
        }

        // Check the shared message, not the surrounding method: an actor's fighter id is
        // public, but reading the receiving session to decide whose stats these are isn't.
        private static bool UsesRecipient(string call) => Regex.IsMatch(call,
            @"\b(SessionContext|SessionRegistry|session|sesion|\w+Session|viewer|recipient|controller)\b" +
            @"|\.\s*(CharacterId|AccountId|CharacterLevel|EquipmentItems)\b|\b(state|State)\s*\.");

        [Theory]
        [InlineData("SessionContext.Current.CharacterId")]
        [InlineData("Network.SessionContext.State.CharacterLevel")]
        [InlineData("SessionContext.Actual?.CharacterId")]
        [InlineData("viewer.State.Experience")]
        [InlineData("state.CharacterLevel")]
        [InlineData("SheetFromState(session)")]
        public void Shared_messages_reject_personal_data_but_per_recipient_messages_can_use_it(string personal)
        {
            var source = $"""
                await ATodosAsync(fight, Public(fighter.Id, Jondo.Unity.World.Combat.EffectSupport.AddState));
                await ACadaUnoAsync(fight, viewer => viewer.SendAsync(Private({personal})));
                await ATodosAsync(otherFight,
                    Build(fighter.Id, Nested({personal})));
                """;
            Assert.Collection(Difusiones(source),
                first => Assert.False(UsesRecipient(first.Llamada)),
                second => Assert.True(UsesRecipient(second.Llamada)));
        }

        // ═══════════════════════════════════════════════════════════════════
        //  Rule 3: writing to a loose socket is the exception, not the shortcut
        // ═══════════════════════════════════════════════════════════════════

        /// <summary>
        /// The methods that DO build a single person's view, and that is why they write to his
        /// socket. Any other doing so is skipping the recipient rule.
        /// </summary>
        /// <remarks>
        /// The spell bar belongs to its recipient.
        /// </remarks>
        private static readonly string[] VistaDeUnaPersona =
        {
            "SendFightEntryAsync", "TerminarParaUnoAsync",
            "RefreshPlayerSpellBarAsync",
            // FightJoin.cs: the jqz behind the jss of the one loading a map, the answer to the
            // party window's switch of the one who clicked it, and the way back of the one who
            // leaves the placement -- all three are one person's own view.
            "SendFightCountAsync",
            // The test harness's fresh turn: the caster's own cooldowns, to his own client.
            "FreshTurnStepsAsync",
        };

        [Fact]
        public void Solo_escriben_a_un_socket_los_que_pintan_la_vista_de_uno()
        {
            // The recipient rule: what happens on the board goes to everyone, and a person's view
            // goes to each one from his own context. As long as writing to the loose socket is at
            // hand inside the engine, the next new method skips it without meaning to -- which is
            // exactly what happened with the «ready», with the start and with the end of the fight.
            var metodo = new Regex(@"^\s*(?:private|public|internal).*\sTask[<\w>]*\s+(\w+)\s*\(");
            var lineas = Motor().Split('\n');

            string actual = "";
            var malos = new List<string>();

            for (int i = 0; i < lineas.Length; i++)
            {
                var m = metodo.Match(lineas[i]);
                if (m.Success) actual = m.Groups[1].Value;

                if (!lineas[i].Contains("await WriteFrameAsync(stream,")) continue;
                if (VistaDeUnaPersona.Contains(actual)) continue;

                malos.Add($"  line {i + 1}, in {actual}: {lineas[i].Trim()}");
            }

            Assert.True(malos.Count == 0,
                "They write to a loose socket without being somebody's view:" + Environment.NewLine
                + string.Join(Environment.NewLine, malos));
        }

        [Fact]
        public void La_guardia_esta_mirando_de_verdad()
        {
            // That the two above do not pass for not having found the file, or for having
            // renamed the helper and being left with nothing to check.
            string motor = Fuente(ElMotor);

            Assert.Contains("ATodosAsync", motor);
            Assert.True(Difusiones(motor).Count >= 50,
                "Dozens of broadcasts were expected and the ones seen are " + Difusiones(motor).Count);
        }

        // ─── the two tools ──────────────────────────────────────────────────

        /// <summary>The lines that match the filter, with their number and not counting the commented ones.</summary>
        private static List<string> Culpables(string fuente, Func<string, bool> filtro)
        {
            var salida = new List<string>();
            var lineas = fuente.Split('\n');

            for (int i = 0; i < lineas.Length; i++)
            {
                string limpia = lineas[i].TrimStart();
                if (limpia.StartsWith("//") || limpia.StartsWith("///")) continue;
                if (filtro(lineas[i])) salida.Add($"  line {i + 1}: {limpia.TrimEnd()}");
            }
            return salida;
        }

        /// <summary>Each whole call to ATodosAsync, with its line number.</summary>
        /// <remarks>
        /// The parentheses are counted to take the complete call: the interesting content is almost
        /// always in the lines below, not in the first.
        /// </remarks>
        private static List<(int Numero, string Llamada)> Difusiones(string fuente)
        {
            var salida = new List<(int, string)>();
            // Start at the helper's own opening parenthesis, even in a lambda or condition.
            // Stop at its matching ')' so the next statement cannot taint a one-line call.
            var code = Regex.Replace(fuente, @"//[^\n]*", "");
            int line = 1, previous = 0;
            foreach (Match start in Regex.Matches(code, @"\bATodosAsync\s*\((?!\s*FightInstance\b)"))
            {
                line += code.AsSpan(previous, start.Index - previous).Count('\n');
                previous = start.Index;
                int depth = 1, end = start.Index + start.Length;
                while (depth > 0 && end < code.Length)
                {
                    char c = code[end++];
                    if (c == '(') depth++;
                    if (c == ')') depth--;
                }
                Assert.True(depth == 0, $"Incomplete broadcast on line {line}");
                salida.Add((line, code[start.Index..end]));
            }
            return salida;
        }
    }
}
