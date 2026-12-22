using System.Collections.Generic;
using System.Text;

namespace KleeneStar.Automation.WebAutomation.Flow
{
    /// <summary>
    /// A text with values computed into it: <c>Taken over by {{actor.name}}.</c>
    /// </summary>
    /// <remarks>
    /// The argument of every action is a template, so any action - also one a plugin
    /// registers - takes computed values without knowing about them. A text without <c>{{</c>
    /// is printed as it is.
    /// </remarks>
    public sealed class AutomationTemplate
    {
        /// <summary>
        /// The parts: a text, or an expression to print.
        /// </summary>
        private readonly List<(string Text, AutomationExpression Expression)> _parts;

        /// <summary>
        /// Gets the text the template was read from.
        /// </summary>
        public string Text { get; }

        /// <summary>
        /// Gets whether the template computes anything.
        /// </summary>
        public bool IsComputed => _parts.Exists(x => x.Expression is not null);

        /// <summary>
        /// Gets the expressions of the template.
        /// </summary>
        public IEnumerable<AutomationExpression> Expressions
        {
            get
            {
                foreach (var part in _parts)
                {
                    if (part.Expression is not null)
                    {
                        yield return part.Expression;
                    }
                }
            }
        }

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="parts">The parts.</param>
        private AutomationTemplate(string text, List<(string, AutomationExpression)> parts)
        {
            Text = text;
            _parts = parts;
        }

        /// <summary>
        /// Reads a template.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <returns>The template.</returns>
        /// <exception cref="AutomationSyntaxException">A <c>{{</c> is not closed or holds no expression.</exception>
        public static AutomationTemplate Parse(string text)
        {
            var parts = new List<(string, AutomationExpression)>();
            var value = text ?? string.Empty;
            var position = 0;

            while (position < value.Length)
            {
                var open = value.IndexOf("{{", position, System.StringComparison.Ordinal);

                if (open < 0)
                {
                    parts.Add((value[position..], null));
                    break;
                }

                if (open > position)
                {
                    parts.Add((value[position..open], null));
                }

                var close = value.IndexOf("}}", open + 2, System.StringComparison.Ordinal);

                if (close < 0)
                {
                    throw new AutomationSyntaxException($"the '{{{{' at position {open + 1} is not closed with '}}}}'.");
                }

                parts.Add((null, AutomationExpression.Parse(value[(open + 2)..close])));
                position = close + 2;
            }

            return new AutomationTemplate(value, parts);
        }

        /// <summary>
        /// Prints the template.
        /// </summary>
        /// <param name="evaluation">The values the expressions may read.</param>
        /// <returns>The text.</returns>
        public string Render(AutomationEvaluation evaluation)
        {
            if (!IsComputed)
            {
                return Text;
            }

            var builder = new StringBuilder();

            foreach (var (text, expression) in _parts)
            {
                builder.Append(expression is null ? text : AutomationValues.ToText(expression.Evaluate(evaluation)));

                if (builder.Length > AutomationValues.MaxText)
                {
                    return builder.ToString(0, AutomationValues.MaxText);
                }
            }

            return builder.ToString();
        }
    }
}
