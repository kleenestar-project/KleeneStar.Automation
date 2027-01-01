using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace KleeneStar.Automation.WebAutomation
{
    /// <summary>
    /// Tells the problems of a rule in the reader's language.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The flow language, the actions, the collections and the manager check a rule in English:
    /// their wording is canonical, as the text of a flow is, and the tests and the logs read it.
    /// What a user is shown when a save is refused passes through here on its way out: each known
    /// sentence is matched by its pattern and written again from an internationalization key, its
    /// values (names, positions) carried over. A sentence no pattern knows stays as it is, so a
    /// new message is never lost, only untranslated until it is added here.
    /// </para>
    /// <para>
    /// A problem of a line (<c>Line 3: …</c>) keeps its place in front; the rule editor replaces
    /// it by the step the line came from before the rest is translated.
    /// </para>
    /// </remarks>
    public static class AutomationProblemText
    {
        private const string Prefix = "kleenestar.automation:automation.problem.";

        private static readonly Regex Line = new(@"^Line (\d+):\s*(.*)$", RegexOptions.CultureInvariant | RegexOptions.Singleline);

        /// <summary>
        /// The sentences, by pattern and key; the groups of a pattern are the arguments of its key.
        /// </summary>
        private static readonly (Regex Pattern, string Key)[] Sentences = new (string Pattern, string Key)[]
        {
            // the flow language
            (@"the expression is empty\.", "expression.empty"),
            (@"the text starting at position (\d+) is not closed\.", "expression.text"),
            (@"unexpected '(.*)' at position (\d+)\.", "expression.unexpected"),
            (@"'(.*)' expected at position (\d+), the expression ends\.", "expression.expected.end"),
            (@"'(.*)' expected at position (\d+), found '(.*)'\.", "expression.expected"),
            (@"a name expected after '\.' at position (\d+), the expression ends\.", "expression.member.end"),
            (@"a name expected after '\.' at position (\d+), found '(.*)'\.", "expression.member"),
            (@"a value expected at position (\d+), the expression ends\.", "expression.value.end"),
            (@"a value expected at position (\d+), found '(.*)'\.", "expression.value"),
            (@"unknown name '(.*)'\.", "name.unknown"),
            (@"the class has no field '(.*)'\.", "field.unknown"),
            (@"unknown function '(.*)'\.", "function.unknown"),
            (@"the function '(.*)' does not take (\d+) arguments after its value\.", "function.method"),
            (@"the function '(.*)' does not take (\d+) arguments\.", "function.arguments"),
            (@"'(.*)' without an open 'if'\.", "flow.else"),
            (@"'else' takes nothing after it; write 'else if' for a condition\.", "flow.elsecondition"),
            (@"'end' without an open 'if' or 'for each'\.", "flow.end"),
            (@"loops nest at most (\d+) deep\.", "flow.depth"),
            (@"write 'let name = expression'\.", "flow.let"),
            (@"write 'stop', 'stop skip <reason>' or 'stop fail <reason>'\.", "flow.stop"),
            (@"write 'for each name in collection'\.", "flow.foreach"),
            (@"the 'if' is not closed with 'end'\.", "flow.if.open"),
            (@"the 'for each' is not closed with 'end'\.", "flow.foreach.open"),
            (@"'(.*)' needs an expression\.", "flow.expression"),
            (@"the '\{\{' at position (\d+) is not closed with '\}\}'\.", "flow.template"),
            (@"The rule performs no action\.", "flow.noaction"),
            (@"unknown action '(.*)'\.", "action.unknown"),
            (@"unknown collection '(.*)'\.", "collection.unknown"),
            (@"'(.*)' takes no 'where'\.", "collection.where"),
            (@"'(.*)' takes no argument\.", "collection.argument"),
            (@"the filter is not valid WQL: (.*)", "collection.filter"),
            (@"'(.*)' is a name of the flow; choose another\.", "flow.reserved"),

            // the collections
            (@"unknown relation type '(.*)'\.", "collection.relation"),
            (@"write the WQL expression to look up\.", "collection.lookup"),
            (@"not valid WQL: (.*)", "collection.wql"),
            (@"write the expression whose values to run over\.", "collection.values"),

            // the actions
            (@"name the recipients: assignee, reporter, watchers or accounts\.", "action.recipients"),
            (@"unknown recipient '(.*)'\.", "action.recipient"),
            (@"unknown account '(.*)'\.", "action.account"),
            (@"name the state to move to\.", "action.state"),
            (@"the class has no state '(.*)'\.", "action.state.unknown"),
            (@"write the field and the value as Field=Value\.", "action.set"),
            (@"write the text of the comment\.", "action.comment"),
            (@"write the recipients and the text as recipients: text\.", "action.notify"),
            (@"write the class and the summary as WORKSPACE/Class: summary\.", "action.subtask"),
            (@"unknown class '(.*)'\.", "action.class"),
            (@"the class has no priority '(.*)'\.", "action.priority"),
            (@"unknown post function '(.*)'\.", "action.postfunction"),
            (@"name the approval policy\.", "action.policy"),
            (@"the workspace has no approval policy '(.*)'\.", "action.policy.unknown"),
            (@"the policy approves objects of another class\.", "action.policy.class"),
            (@"give the days as a whole number, or nothing to archive at once\.", "action.archive"),
            (@"write the recipients and the subject as recipients: subject \| text\.", "action.email"),
            (@"name the webhook to call\.", "action.webhook"),
            (@"the workspace has no outgoing webhook '(.*)'\.", "action.webhook.unknown"),

            // the rule
            (@"The rule is missing\.", "rule.missing"),
            (@"The rule needs a name\.", "rule.name"),
            (@"Unknown trigger '(.*)'\.", "rule.trigger"),
            (@"A schedule needs its interval in minutes\.", "rule.schedule"),
            (@"The condition is not valid WQL: (.*)", "rule.condition"),
            (@"The rule's workspace does not exist\.", "rule.workspace"),
            (@"The class does not belong to the rule's workspace or to a workspace it inherits from\.", "rule.class"),
            (@"The rule overridden is not inherited by this workspace\.", "rule.override.foreign"),
            (@"The rule '(.*)' is sealed and cannot be overridden\.", "rule.override.sealed"),
            (@"The rule '(.*)' is overridden in this workspace already\.", "rule.override.twice"),
            (@"The request body must describe a rule\.", "rule.body"),
            (@"Unknown account '(.*)' to act as\.", "rule.runas"),
            (@"Unknown access modifier '(.*)'\.", "rule.modifier"),

            // the rule editor
            (@"The steps of the rule cannot be read\.", "editor.unreadable"),
            (@"the decision has no condition\.", "editor.condition"),
            (@"choose what to go through\.", "editor.collection"),
            (@"the action '(.*)' is not available\.", "editor.action"),
            (@"fill in '(.*)'\.", "editor.fill")
        }
        .Select(x => (Compile(x.Pattern), Prefix + x.Key))
        .ToArray();

        /// <summary>
        /// Compiles the sentences of another plugin (its webhooks, its mails) for
        /// <see cref="Translate(IEnumerable{string}, Func{string, string}, IReadOnlyList{ValueTuple{Regex, string}})"/>.
        /// </summary>
        /// <param name="sentences">The sentences: a pattern whose groups are the arguments, and the full internationalization key of its text.</param>
        /// <returns>The compiled sentences.</returns>
        public static IReadOnlyList<(Regex Pattern, string Key)> Catalog(params (string Pattern, string Key)[] sentences)
        {
            return [.. sentences.Select(x => (Compile(x.Pattern), x.Key))];
        }

        /// <summary>
        /// Translates problems by the sentences of another plugin, then by the automation's own.
        /// </summary>
        /// <param name="problems">The problems, in English.</param>
        /// <param name="translate">Translates an internationalization key for the reader.</param>
        /// <param name="sentences">The plugin's sentences, from <see cref="Catalog"/>.</param>
        /// <returns>The problems in the reader's language.</returns>
        public static IEnumerable<string> Translate(IEnumerable<string> problems, Func<string, string> translate, IReadOnlyList<(Regex Pattern, string Key)> sentences)
        {
            return problems.Select(x => Sentence(x, translate, sentences) is { } own && own != x ? own : Translate(x, translate));
        }

        /// <summary>
        /// Translates problems.
        /// </summary>
        /// <param name="problems">The problems, in English.</param>
        /// <param name="translate">Translates an internationalization key for the reader.</param>
        /// <returns>The problems in the reader's language.</returns>
        public static IEnumerable<string> Translate(IEnumerable<string> problems, Func<string, string> translate)
        {
            return problems.Select(x => Translate(x, translate));
        }

        /// <summary>
        /// Translates a problem: a problem of a line keeps the line, a problem of a step (as the
        /// rule editor names it, <c>1.2 Comment: …</c>) keeps the step.
        /// </summary>
        /// <param name="problem">The problem, in English.</param>
        /// <param name="translate">Translates an internationalization key for the reader.</param>
        /// <returns>The problem in the reader's language.</returns>
        public static string Translate(string problem, Func<string, string> translate)
        {
            if (string.IsNullOrWhiteSpace(problem))
            {
                return problem;
            }

            var line = Line.Match(problem);

            if (line.Success)
            {
                return Format(translate(Prefix + "line"), line.Groups[1].Value, Sentence(line.Groups[2].Value, translate, Sentences));
            }

            // a step of the editor: its number and label, then the sentence
            var colon = problem.IndexOf(": ", StringComparison.Ordinal);

            if (colon > 0 && char.IsDigit(problem[0]))
            {
                return problem[..(colon + 2)] + Sentence(problem[(colon + 2)..], translate, Sentences);
            }

            return Sentence(problem, translate, Sentences);
        }

        /// <summary>
        /// Translates one sentence, or returns it unchanged when no pattern knows it.
        /// </summary>
        private static string Sentence(string sentence, Func<string, string> translate, IReadOnlyList<(Regex Pattern, string Key)> sentences)
        {
            foreach (var (pattern, key) in sentences)
            {
                var match = pattern.Match(sentence);

                if (!match.Success)
                {
                    continue;
                }

                var text = translate(key);

                // a key the reader's language lacks comes back as itself; the English stays then
                return string.IsNullOrEmpty(text) || text == key || text.EndsWith(key[(key.IndexOf(':') + 1)..], StringComparison.Ordinal)
                    ? sentence
                    : Format(text, [.. match.Groups.Cast<Group>().Skip(1).Select(x => x.Value)]);
            }

            return sentence;
        }

        /// <summary>
        /// Compiles a pattern to match a whole sentence.
        /// </summary>
        private static Regex Compile(string pattern)
        {
            return new Regex("^" + pattern + "$", RegexOptions.CultureInvariant | RegexOptions.Singleline);
        }

        /// <summary>
        /// Fills the placeholders of a text, leaving a text with broken placeholders as it is.
        /// </summary>
        private static string Format(string text, params string[] values)
        {
            try
            {
                return string.Format(System.Globalization.CultureInfo.InvariantCulture, text, values);
            }
            catch (FormatException)
            {
                return text;
            }
        }
    }
}
