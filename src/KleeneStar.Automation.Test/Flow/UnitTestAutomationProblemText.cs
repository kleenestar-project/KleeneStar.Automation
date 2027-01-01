using KleeneStar.Automation.WebAutomation;
using KleeneStar.Automation.WebAutomation.Flow;
using System.Reflection;

namespace KleeneStar.Automation.Test.Flow
{
    /// <summary>
    /// Tests that the problems of a rule are told in the reader's language: each known sentence
    /// is written again from the plugin's translations, its values carried over, and what no
    /// pattern knows stays as it is.
    /// </summary>
    public class UnitTestAutomationProblemText
    {
        /// <summary>
        /// The German translations of the plugin, read from its embedded file.
        /// </summary>
        private static readonly Dictionary<string, string> German = Read("de");

        /// <summary>
        /// Translates a key as the framework would for a German reader; an unknown key comes back as itself.
        /// </summary>
        private static string Translate(string key)
        {
            var name = key[(key.IndexOf(':') + 1)..];

            return German.TryGetValue(name, out var text) ? text : key;
        }

        /// <summary>
        /// Tests that sentences of the flow language, of the actions and of the editor are translated with their values.
        /// </summary>
        [Theory]
        [InlineData("The rule needs a name.", "Die Regel braucht einen Namen.")]
        [InlineData("Line 3: unknown action 'teleport'.", "Zeile 3: unbekannte Aktion 'teleport'.")]
        [InlineData("Line 2: unexpected '=' at position 7.", "Zeile 2: unerwartetes '=' an Position 7.")]
        [InlineData("Line 4: ')' expected at position 12, the expression ends.", "Zeile 4: ')' an Position 12 erwartet, der Ausdruck endet.")]
        [InlineData("1 Status ändern: fill in 'Neuer Status'.", "1 Status ändern: 'Neuer Status' ausfüllen.")]
        [InlineData("2.1 Wenn: the decision has no condition.", "2.1 Wenn: die Entscheidung hat keine Bedingung.")]
        [InlineData("The rule 'Escalate' is sealed and cannot be overridden.", "Die Regel 'Escalate' ist versiegelt und kann nicht überschrieben werden.")]
        [InlineData("Line 1: the '{{' at position 5 is not closed with '}}'.", "Zeile 1: das '{{' an Position 5 ist nicht mit '}}' geschlossen.")]
        public void Translates(string problem, string expected)
        {
            Assert.Equal(expected, AutomationProblemText.Translate(problem, Translate));
        }

        /// <summary>
        /// Tests that a sentence no pattern knows, and one whose key is missing, stay English.
        /// </summary>
        [Fact]
        public void KeepsWhatItDoesNotKnow()
        {
            Assert.Equal("Something new went wrong.", AutomationProblemText.Translate("Something new went wrong.", Translate));
            Assert.Equal("Line 2: Something new.", AutomationProblemText.Translate("Line 2: Something new.", x => x.EndsWith(".line") ? "Line {0}: {1}" : x));
            Assert.Equal("The rule needs a name.", AutomationProblemText.Translate("The rule needs a name.", x => x));
        }

        /// <summary>
        /// Tests that the problems a broken flow really reports are all known to the catalog, so
        /// none reaches a German reader in English.
        /// </summary>
        [Theory]
        [InlineData("if\n    comment: x\n")]
        [InlineData("end\n")]
        [InlineData("else\n")]
        [InlineData("let x\n")]
        [InlineData("stop maybe\n")]
        [InlineData("for each\nend\n")]
        [InlineData("if object.status ==\n    comment: x\nend\n")]
        [InlineData("if (1\n    comment: x\nend\n")]
        [InlineData("comment: {{ object.summary\n")]
        public void KnowsTheProblemsOfTheFlow(string text)
        {
            var problems = AutomationFlow.Parse(text).Problems;

            Assert.NotEmpty(problems);

            foreach (var problem in problems)
            {
                Assert.NotEqual(problem, AutomationProblemText.Translate(problem, Translate));
            }
        }

        /// <summary>
        /// Tests that the sentences of another plugin are translated before the automation's own.
        /// </summary>
        [Fact]
        public void TranslatesByAPluginsCatalog()
        {
            var catalog = AutomationProblemText.Catalog(("Unknown integration '(.*)'\\.", "test:integration"));
            var translated = AutomationProblemText.Translate(["Unknown integration 'svn'.", "The rule needs a name."], x => x == "test:integration" ? "Unbekannte Integration '{0}'." : Translate(x), catalog).ToList();

            Assert.Equal(["Unbekannte Integration 'svn'.", "Die Regel braucht einen Namen."], translated);
        }

        /// <summary>
        /// Tests that every problem key has an English and a German text with the same placeholders.
        /// </summary>
        [Fact]
        public void EveryKeyIsTranslated()
        {
            var english = Read("en");
            var keys = english.Keys.Where(x => x.StartsWith("automation.problem.", StringComparison.Ordinal)).ToList();

            Assert.True(keys.Count > 60);

            foreach (var key in keys)
            {
                Assert.True(German.ContainsKey(key), $"German lacks '{key}'.");
                Assert.Equal(Placeholders(english[key]), Placeholders(German[key]));
            }
        }

        /// <summary>
        /// Returns the placeholders of a text, in order.
        /// </summary>
        private static string Placeholders(string text)
        {
            return string.Join(",", System.Text.RegularExpressions.Regex.Matches(text.Replace("{{", "").Replace("}}", ""), @"\{\d+\}").Select(x => x.Value).Order());
        }

        /// <summary>
        /// Reads a translation file of the plugin from its resources.
        /// </summary>
        private static Dictionary<string, string> Read(string language)
        {
            var assembly = typeof(AutomationProblemText).Assembly;
            var name = assembly.GetManifestResourceNames().Single(x => x.EndsWith("Internationalization." + language, StringComparison.Ordinal));
            using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
            var result = new Dictionary<string, string>();

            while (reader.ReadLine() is { } line)
            {
                var equals = line.IndexOf('=');

                if (equals > 0 && !line.TrimStart().StartsWith('#'))
                {
                    result.TryAdd(line[..equals].Trim(), line[(equals + 1)..]);
                }
            }

            return result;
        }
    }
}
