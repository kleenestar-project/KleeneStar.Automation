using KleeneStar.Model.Entities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using WebExpress.WebCore.WebIcon;

namespace KleeneStar.Automation.WebAutomation
{
    /// <summary>
    /// How an action presents itself in the graphical rule editor: its label, icon and category in
    /// the palette, the parameters a user fills in instead of writing the argument, and the way
    /// from those parameters to the argument and back.
    /// </summary>
    /// <remarks>
    /// The text of a flow stays canonical (<see cref="Flow.AutomationFlow"/>): the editor writes an
    /// action line from the parameters (<see cref="Compose"/>) and opens an existing line by
    /// reading them back (<see cref="Decompose"/>). A line that does not read back - an argument
    /// written by hand in a way the form cannot hold - is shown as a step of text, so opening a
    /// rule in the editor never changes what it does. An action without a form is offered with a
    /// single field for its argument.
    /// </remarks>
    public sealed class AutomationActionForm
    {
        /// <summary>
        /// Gets or sets the label of the action, an internationalization key.
        /// </summary>
        public string Label { get; init; }

        /// <summary>
        /// Gets or sets a sentence telling a user what the action does, an internationalization key.
        /// </summary>
        public string Description { get; init; }

        /// <summary>
        /// Gets or sets the category the palette lists the action under, an internationalization key
        /// (<see cref="AutomationActionCategories"/>).
        /// </summary>
        public string Category { get; init; }

        /// <summary>
        /// Gets or sets the icon of the action.
        /// </summary>
        public IIcon Icon { get; init; }

        /// <summary>
        /// Gets or sets the sentence a collapsed step reads as, with parameter names in braces, an
        /// internationalization key.
        /// </summary>
        public string Summary { get; init; }

        /// <summary>
        /// Gets the parameters of the action.
        /// </summary>
        public IReadOnlyList<AutomationActionParameter> Parameters { get; init; } = [];

        /// <summary>
        /// Gets or sets how the argument is written from the parameters.
        /// </summary>
        public Func<IReadOnlyDictionary<string, string>, string> Compose { get; init; }

        /// <summary>
        /// Gets or sets how the parameters are read from an argument; <see langword="null"/> for an
        /// argument the form cannot hold.
        /// </summary>
        public Func<string, IReadOnlyDictionary<string, string>> Decompose { get; init; }

        /// <summary>
        /// Creates the way to and from an argument that follows a pattern of parameter names in
        /// braces and fixed separators, such as <c>{recipients}: {subject} | {text}</c>. The last
        /// parameter takes the rest of the line; a parameter may be left empty where its
        /// separator still follows.
        /// </summary>
        /// <param name="pattern">The pattern.</param>
        /// <returns>The compose and decompose functions.</returns>
        public static (Func<IReadOnlyDictionary<string, string>, string> Compose, Func<string, IReadOnlyDictionary<string, string>> Decompose) Pattern(string pattern)
        {
            var parts = Regex.Split(pattern, @"(\{[a-zA-Z0-9_]+\})").Where(x => x.Length > 0).ToList();
            var names = parts.Where(x => x.StartsWith('{')).Select(x => x[1..^1]).ToList();
            var regex = new StringBuilder("^");

            for (var i = 0; i < parts.Count; i++)
            {
                var part = parts[i];

                if (part.StartsWith('{'))
                {
                    var last = names.IndexOf(part[1..^1]) == names.Count - 1;

                    regex.Append($"(?<{part[1..^1]}>{(last ? ".*" : ".*?")})");
                }
                else
                {
                    // a separator matches with or without the blanks around it
                    regex.Append(@"\s*").Append(Regex.Escape(part.Trim())).Append(@"\s*");
                }
            }

            regex.Append('$');

            var compiled = new Regex(regex.ToString(), RegexOptions.Singleline);

            string Compose(IReadOnlyDictionary<string, string> values)
            {
                var text = new StringBuilder();

                foreach (var part in parts)
                {
                    text.Append(part.StartsWith('{') ? OneLine(values.GetValueOrDefault(part[1..^1])) : part);
                }

                return text.ToString().Trim();
            }

            IReadOnlyDictionary<string, string> Decompose(string argument)
            {
                var match = compiled.Match((argument ?? string.Empty).Trim());

                return match.Success
                    ? names.ToDictionary(x => x, x => match.Groups[x].Value.Trim())
                    : null;
            }

            return (Compose, Decompose);
        }

        /// <summary>
        /// Reads a switch parameter.
        /// </summary>
        /// <param name="values">The parameters.</param>
        /// <param name="name">The switch.</param>
        /// <returns>Whether the switch is on.</returns>
        public static bool IsOn(IReadOnlyDictionary<string, string> values, string name)
        {
            return values.GetValueOrDefault(name)?.Trim().ToLowerInvariant() is "true" or "on" or "1" or "yes";
        }

        /// <summary>
        /// Writes a value on one line: an action is one line of the flow.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <returns>The value without line breaks.</returns>
        public static string OneLine(string value)
        {
            return Regex.Replace(value ?? string.Empty, @"\s*\r?\n\s*", " ").Trim();
        }
    }

    /// <summary>
    /// The kinds of input a parameter of an action offers in the graphical editor.
    /// </summary>
    public enum AutomationParameterKind
    {
        /// <summary>A line of text.</summary>
        Text,

        /// <summary>A longer text; it is still written on one line of the flow.</summary>
        Multiline,

        /// <summary>One of the options.</summary>
        Select,

        /// <summary>A number.</summary>
        Number,

        /// <summary>A switch, read as <c>true</c> or <c>false</c>.</summary>
        Switch
    }

    /// <summary>
    /// A parameter of an action in the graphical editor.
    /// </summary>
    public sealed class AutomationActionParameter
    {
        /// <summary>
        /// Gets or sets the name the parameter is composed and decomposed by.
        /// </summary>
        public string Name { get; init; }

        /// <summary>
        /// Gets or sets the label, an internationalization key.
        /// </summary>
        public string Label { get; init; }

        /// <summary>
        /// Gets or sets the kind of input.
        /// </summary>
        public AutomationParameterKind Kind { get; init; } = AutomationParameterKind.Text;

        /// <summary>
        /// Gets or sets the help, an internationalization key.
        /// </summary>
        public string Help { get; init; }

        /// <summary>
        /// Gets or sets the placeholder, an internationalization key.
        /// </summary>
        public string Placeholder { get; init; }

        /// <summary>
        /// Gets or sets whether the parameter must be filled.
        /// </summary>
        public bool Required { get; init; }

        /// <summary>
        /// Gets or sets whether the text may hold computed values (<c>{{…}}</c>), which the editor
        /// then offers to insert.
        /// </summary>
        public bool Computed { get; init; }

        /// <summary>
        /// Gets or sets the options of a select, computed for the workspace the rule belongs to.
        /// </summary>
        public Func<AutomationFormContext, IEnumerable<(string Value, string Text)>> Options { get; init; }
    }

    /// <summary>
    /// What the options of a parameter are computed from: the workspace a rule is edited in and
    /// the classes it can act on, its own and those it inherits.
    /// </summary>
    public sealed class AutomationFormContext
    {
        /// <summary>
        /// Gets or sets the workspace.
        /// </summary>
        public Workspace Workspace { get; init; }

        /// <summary>
        /// Gets or sets the active classes of the workspace and its bases.
        /// </summary>
        public IReadOnlyList<Class> Classes { get; init; } = [];

        /// <summary>
        /// Gets or sets how a text is translated for the reader.
        /// </summary>
        public Func<string, string> Translate { get; init; } = x => x;
    }

    /// <summary>
    /// The categories of the palette, so that the actions of several plugins meet under the same
    /// headings.
    /// </summary>
    public static class AutomationActionCategories
    {
        /// <summary>Changing the object itself.</summary>
        public const string Object = "kleenestar.automation:automation.category.object";

        /// <summary>Telling people.</summary>
        public const string Notify = "kleenestar.automation:automation.category.notify";

        /// <summary>The workflow and approvals.</summary>
        public const string Workflow = "kleenestar.automation:automation.category.workflow";

        /// <summary>Creating further objects.</summary>
        public const string Create = "kleenestar.automation:automation.category.create";

        /// <summary>Other systems.</summary>
        public const string Integration = "kleenestar.automation:automation.category.integration";

        /// <summary>Decisions, loops and values of the flow.</summary>
        public const string Flow = "kleenestar.automation:automation.category.flow";
    }
}
