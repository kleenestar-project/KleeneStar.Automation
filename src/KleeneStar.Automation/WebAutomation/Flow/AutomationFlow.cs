using KleeneStar.Core.WebExpression;
using KleeneStar.Core.WebManager;
using KleeneStar.Model.Entities;
using System;
using System.Collections.Generic;
using System.Linq;

namespace KleeneStar.Automation.WebAutomation.Flow
{
    /// <summary>
    /// The flow of a rule: its statements, read from the rule's text.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The text is the stored form. One statement per line; blank lines and lines starting
    /// with <c>#</c> are ignored; indentation is for the reader:
    /// </para>
    /// <code>
    /// if object.Impact = "High" and isEmpty(object.assignee)
    ///   assign service.desk
    ///   comment internal: Escalated, impact {{object.Impact}}.
    /// else if changes.Priority.to = "Low"
    ///   stop skip nothing to do
    /// else
    ///   notify reporter: {{object.key}} is being looked at.
    /// end
    /// for each task in children where Summary ~ "review"
    ///   transition Done
    /// end
    /// let open = size(children(object))
    /// </code>
    /// <para>
    /// Every other line is an action: its key, then its argument, a template whose
    /// <c>{{…}}</c> are computed when the action runs. A script of the first version - one
    /// action per line - is a flow as it stands.
    /// </para>
    /// </remarks>
    public sealed class AutomationFlow
    {
        /// <summary>
        /// How deeply loops may nest.
        /// </summary>
        public const int MaxLoopDepth = 3;

        /// <summary>
        /// The words that open a statement of the flow and cannot be action keys.
        /// </summary>
        public static readonly IReadOnlySet<string> Keywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "if", "else", "elseif", "end", "for", "foreach", "let", "stop"
        };

        /// <summary>
        /// Gets the statements at the top of the flow.
        /// </summary>
        public IReadOnlyList<AutomationStatement> Statements { get; }

        /// <summary>
        /// Gets what keeps the text from being a flow, each naming its line.
        /// </summary>
        public IReadOnlyList<string> Problems { get; }

        /// <summary>
        /// Gets the number of actions and stops in the flow, wherever they stand: what a flow
        /// does, rather than computes.
        /// </summary>
        public int ActionCount => Count(Statements);

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        /// <param name="statements">The statements.</param>
        /// <param name="problems">The problems.</param>
        private AutomationFlow(IReadOnlyList<AutomationStatement> statements, IReadOnlyList<string> problems)
        {
            Statements = statements;
            Problems = problems;
        }

        /// <summary>
        /// Reads a flow. A text with problems still yields the statements that could be read;
        /// a flow with problems is never run.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <returns>The flow.</returns>
        public static AutomationFlow Parse(string text)
        {
            var problems = new List<string>();
            var root = new List<AutomationStatement>();
            var blocks = new Stack<Block>();
            var number = 0;

            List<AutomationStatement> Current() => blocks.Count == 0 ? root : blocks.Peek().Body;

            foreach (var raw in (text ?? string.Empty).Replace("\r\n", "\n").Split('\n'))
            {
                number++;

                var line = raw.Trim();

                if (line.Length == 0 || line.StartsWith('#'))
                {
                    continue;
                }

                var (word, rest) = SplitWord(line);
                var keyword = word.ToLowerInvariant();

                try
                {
                    switch (keyword)
                    {
                        case "if":
                            var @if = new AutomationIfStatement(number);

                            // a condition that cannot be read still opens its block, so its
                            // 'end' is not reported as well
                            @if.Branches.Add(new AutomationBranch(number, Guarded(() => Expression(rest, "if"), number, problems)));
                            Current().Add(@if);
                            blocks.Push(new Block(@if, @if.Branches[0].Body));
                            break;

                        case "elseif":
                        case "else":
                            var isElseIf = keyword == "elseif" || SplitWord(rest).Word.Equals("if", StringComparison.OrdinalIgnoreCase);

                            if (blocks.Count == 0 || blocks.Peek().Statement is not AutomationIfStatement open || open.Else is not null)
                            {
                                throw new FlowSyntaxException($"'{word}' without an open 'if'.");
                            }

                            blocks.Pop();

                            if (isElseIf)
                            {
                                var condition = keyword == "elseif" ? rest : SplitWord(rest).Remainder;
                                var branch = new AutomationBranch(number, Guarded(() => Expression(condition, "else if"), number, problems));

                                open.Branches.Add(branch);
                                blocks.Push(new Block(open, branch.Body));
                            }
                            else
                            {
                                if (rest.Length > 0)
                                {
                                    throw new FlowSyntaxException("'else' takes nothing after it; write 'else if' for a condition.");
                                }

                                open.Else = [];
                                open.ElseLine = number;
                                blocks.Push(new Block(open, open.Else));
                            }

                            break;

                        case "end":
                            if (blocks.Count == 0)
                            {
                                throw new FlowSyntaxException("'end' without an open 'if' or 'for each'.");
                            }

                            blocks.Pop().Statement.EndLine = number;
                            break;

                        case "for":
                        case "foreach":
                            var loop = Guarded(() => ParseLoop(number, keyword == "for" ? rest : "each " + rest), number, problems)
                                ?? new AutomationForEachStatement(number, "item", string.Empty, string.Empty, null);

                            Current().Add(loop);
                            blocks.Push(new Block(loop, loop.Body));

                            if (blocks.Count(x => x.Statement is AutomationForEachStatement) > MaxLoopDepth)
                            {
                                throw new FlowSyntaxException($"loops nest at most {MaxLoopDepth} deep.");
                            }

                            break;

                        case "let":
                            var equals = rest.IndexOf('=');
                            var name = equals < 0 ? string.Empty : rest[..equals].Trim();

                            if (!IsName(name))
                            {
                                throw new FlowSyntaxException("write 'let name = expression'.");
                            }

                            Current().Add(new AutomationLetStatement(number, name, Expression(rest[(equals + 1)..], "let")));
                            break;

                        case "stop":
                            var (outcome, message) = SplitWord(rest);
                            var kind = outcome.ToLowerInvariant() switch
                            {
                                "" or "done" => AutomationStopKind.Done,
                                "skip" or "skipped" => AutomationStopKind.Skip,
                                "fail" or "failed" => AutomationStopKind.Fail,
                                _ => throw new FlowSyntaxException("write 'stop', 'stop skip <reason>' or 'stop fail <reason>'.")
                            };

                            Current().Add(new AutomationStopStatement(number, kind, FlowTemplate.Parse(message)));
                            break;

                        default:
                            Current().Add(new AutomationActionStatement(number, word, rest, FlowTemplate.Parse(rest)));
                            break;
                    }
                }
                catch (FlowSyntaxException ex)
                {
                    problems.Add($"Line {number}: {ex.Message}");
                }
            }

            foreach (var open in blocks)
            {
                problems.Add($"Line {open.Statement.Line}: the '{(open.Statement is AutomationIfStatement ? "if" : "for each")}' is not closed with 'end'.");
            }

            return new AutomationFlow(root, problems);
        }

        /// <summary>
        /// The names every flow knows.
        /// </summary>
        public static readonly IReadOnlySet<string> Roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "object", "target", "trigger", "changes", "transition", "comment", "approval", "data", "actor", "rule", "workspace"
        };

        /// <summary>
        /// Validates a flow against the catalogs and the class a rule is narrowed to.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="class">The class, or <see langword="null"/> for a rule over every class.</param>
        /// <param name="workspaceId">The rule's workspace, or empty.</param>
        /// <returns>The problems, each naming its line; empty for a valid flow.</returns>
        public static IReadOnlyList<string> Validate(string text, Class @class, Guid workspaceId = default)
        {
            var flow = Parse(text);
            var problems = new List<string>(flow.Problems);

            if (flow.ActionCount == 0 && problems.Count == 0)
            {
                problems.Add("The rule performs no action.");
            }

            var check = new FlowCheck
            {
                Roots = Roots,
                FieldNames = @class is null
                    ? null
                    : new HashSet<string>(ClassFields.Active(@class.Id).Select(x => x.Name), StringComparer.OrdinalIgnoreCase)
            };

            ValidateBlock(flow.Statements, check, @class, workspaceId, problems);

            return problems;
        }

        /// <summary>
        /// Validates the statements of a block.
        /// </summary>
        private static void ValidateBlock(IEnumerable<AutomationStatement> statements, FlowCheck check, Class @class, Guid workspaceId, List<string> problems)
        {
            void Add(int line, IEnumerable<string> found)
            {
                problems.AddRange(found.Select(x => $"Line {line}: {x}"));
            }

            foreach (var statement in statements)
            {
                switch (statement)
                {
                    case AutomationActionStatement action:
                        var item = AutomationHub.AutomationActionManager.Get(action.Key);

                        if (item is null)
                        {
                            problems.Add($"Line {action.Line}: unknown action '{action.Key}'.");
                            break;
                        }

                        foreach (var expression in action.Template.Expressions)
                        {
                            Add(action.Line, expression.Check(check));
                        }

                        // a computed argument is known only when the action runs; the action
                        // judges it then
                        if (!action.Template.IsComputed && item.Validate(action.Argument, @class, workspaceId) is { } problem)
                        {
                            problems.Add($"Line {action.Line}: {problem}");
                        }

                        break;

                    case AutomationIfStatement @if:
                        var before = check.Variables;
                        HashSet<string> after = null;

                        // each branch starts with what was bound before the decision, not with
                        // what its siblings bind
                        void Way(IReadOnlyList<AutomationStatement> body)
                        {
                            ValidateBlock(body, check, @class, workspaceId, problems);

                            // a way that stops never reaches the statements after the decision
                            if (!body.Any(x => x is AutomationStopStatement))
                            {
                                if (after is null)
                                {
                                    after = new HashSet<string>(check.Variables, StringComparer.OrdinalIgnoreCase);
                                }
                                else
                                {
                                    after.IntersectWith(check.Variables);
                                }
                            }

                            check.Restore(before);
                        }

                        foreach (var branch in @if.Branches)
                        {
                            Add(branch.Line, branch.Condition?.Check(check) ?? []);
                            Way(branch.Body);
                        }

                        if (@if.Else is not null)
                        {
                            Way(@if.Else);

                            // only what every way binds is known afterwards; without 'else' the
                            // flow may take none of them
                            check.Restore(after ?? (IEnumerable<string>)before);
                        }

                        break;

                    case AutomationForEachStatement loop:
                        var collection = AutomationHub.AutomationCollectionManager?.Get(loop.Collection);

                        if (loop.Collection.Length == 0)
                        {
                            // reported when the line was read
                        }
                        else if (collection is null)
                        {
                            problems.Add($"Line {loop.Line}: unknown collection '{loop.Collection}'.");
                        }
                        else
                        {
                            if (loop.Filter is not null && !collection.Filterable)
                            {
                                problems.Add($"Line {loop.Line}: '{loop.Collection}' takes no 'where'.");
                            }

                            if (collection.ExpressionArgument)
                            {
                                try
                                {
                                    Add(loop.Line, FlowExpression.Parse(loop.Argument).Check(check));
                                }
                                catch (FlowSyntaxException ex)
                                {
                                    problems.Add($"Line {loop.Line}: {ex.Message}");
                                }
                            }
                            else
                            {
                                var template = SafeTemplate(loop.Argument, loop.Line, problems);

                                foreach (var expression in template?.Expressions ?? [])
                                {
                                    Add(loop.Line, expression.Check(check));
                                }

                                if (template is { IsComputed: false } && collection.Validate(loop.Argument, @class) is { } invalidArgument)
                                {
                                    problems.Add($"Line {loop.Line}: {invalidArgument}");
                                }
                            }

                            if (loop.Filter is not null)
                            {
                                var filter = SafeTemplate(loop.Filter, loop.Line, problems);

                                if (filter is { IsComputed: false } && FlowWql.Validate(loop.Filter) is { } invalid)
                                {
                                    problems.Add($"Line {loop.Line}: the filter is {invalid}");
                                }
                            }
                        }

                        if (check.Knows(loop.Variable) && Roots.Contains(loop.Variable))
                        {
                            problems.Add($"Line {loop.Line}: '{loop.Variable}' is a name of the flow; choose another.");
                        }

                        var outside = check.Variables;

                        check.Declare(loop.Variable);

                        // over objects the actions act on the item, whose class is known only when
                        // the loop runs: they are checked as those of a rule over every class
                        ValidateBlock(loop.Body, check, collection?.YieldsObjects == true ? null : @class, workspaceId, problems);

                        // a loop may run over nothing: what it binds is not known after it
                        check.Restore(outside);
                        break;

                    case AutomationLetStatement let:
                        Add(let.Line, let.Expression.Check(check));

                        if (Roots.Contains(let.Variable))
                        {
                            problems.Add($"Line {let.Line}: '{let.Variable}' is a name of the flow; choose another.");
                        }

                        check.Declare(let.Variable);
                        break;

                    case AutomationStopStatement stop:
                        foreach (var expression in stop.Message.Expressions)
                        {
                            Add(stop.Line, expression.Check(check));
                        }

                        break;
                }
            }
        }

        /// <summary>
        /// Reads a part of a statement, recording a syntax problem instead of throwing.
        /// </summary>
        private static T Guarded<T>(Func<T> read, int line, List<string> problems)
            where T : class
        {
            try
            {
                return read();
            }
            catch (FlowSyntaxException ex)
            {
                problems.Add($"Line {line}: {ex.Message}");

                return null;
            }
        }

        /// <summary>
        /// Reads a template, recording a syntax problem instead of throwing.
        /// </summary>
        private static FlowTemplate SafeTemplate(string text, int line, List<string> problems)
        {
            try
            {
                return FlowTemplate.Parse(text);
            }
            catch (FlowSyntaxException ex)
            {
                problems.Add($"Line {line}: {ex.Message}");

                return null;
            }
        }

        /// <summary>
        /// Reads <c>each &lt;name&gt; in &lt;collection&gt; [argument] [where &lt;WQL&gt;]</c>.
        /// </summary>
        private static AutomationForEachStatement ParseLoop(int line, string text)
        {
            var (each, afterEach) = SplitWord(text);
            var (name, afterName) = SplitWord(afterEach);
            var (@in, afterIn) = SplitWord(afterName);
            var (collection, argument) = SplitWord(afterIn);

            if (!each.Equals("each", StringComparison.OrdinalIgnoreCase) || !IsName(name) || !@in.Equals("in", StringComparison.OrdinalIgnoreCase) || collection.Length == 0)
            {
                throw new FlowSyntaxException("write 'for each name in collection'.");
            }

            string filter = null;
            var where = argument.LastIndexOf(" where ", StringComparison.OrdinalIgnoreCase);

            if (argument.StartsWith("where ", StringComparison.OrdinalIgnoreCase))
            {
                filter = argument[6..].Trim();
                argument = string.Empty;
            }
            else if (where >= 0)
            {
                filter = argument[(where + 7)..].Trim();
                argument = argument[..where].Trim();
            }

            return new AutomationForEachStatement(line, name, collection, argument, string.IsNullOrWhiteSpace(filter) ? null : filter);
        }

        /// <summary>
        /// Reads the expression of a statement.
        /// </summary>
        private static FlowExpression Expression(string text, string statement)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                throw new FlowSyntaxException($"'{statement}' needs an expression.");
            }

            return FlowExpression.Parse(text);
        }

        /// <summary>
        /// Splits the first word off a text.
        /// </summary>
        private static (string Word, string Remainder) SplitWord(string text)
        {
            var value = text?.Trim() ?? string.Empty;
            var separator = value.IndexOfAny([' ', '\t']);

            return separator < 0 ? (value, string.Empty) : (value[..separator], value[(separator + 1)..].Trim());
        }

        /// <summary>
        /// Determines whether a text is a name.
        /// </summary>
        private static bool IsName(string text)
        {
            return !string.IsNullOrEmpty(text)
                && (char.IsLetter(text[0]) || text[0] == '_')
                && text.All(x => char.IsLetterOrDigit(x) || x == '_')
                && !Keywords.Contains(text);
        }

        /// <summary>
        /// Counts the actions of statements and their blocks.
        /// </summary>
        private static int Count(IEnumerable<AutomationStatement> statements)
        {
            return statements.Sum(x => x switch
            {
                AutomationActionStatement or AutomationStopStatement => 1,
                AutomationIfStatement @if => @if.Branches.Sum(b => Count(b.Body)) + Count(@if.Else ?? []),
                AutomationForEachStatement loop => Count(loop.Body),
                _ => 0
            });
        }

        /// <summary>
        /// A block being read: the statement that opened it and the list its statements go to.
        /// </summary>
        private sealed record Block(AutomationStatement Statement, List<AutomationStatement> Body);
    }

    /// <summary>
    /// A statement of a flow.
    /// </summary>
    /// <param name="line">The line it stands on, which also identifies it within the flow.</param>
    public abstract class AutomationStatement(int line)
    {
        /// <summary>
        /// Gets the line the statement stands on.
        /// </summary>
        public int Line => line;

        /// <summary>
        /// Gets or sets the line of the <c>end</c> that closes the statement's body, or 0 for a
        /// statement without one. The rule editor places the comments at the end of a body by it.
        /// </summary>
        public int EndLine { get; set; }
    }

    /// <summary>
    /// An action: its key and its argument.
    /// </summary>
    /// <param name="line">The line.</param>
    /// <param name="key">The action key.</param>
    /// <param name="argument">The argument as written.</param>
    /// <param name="template">The argument as a template.</param>
    public sealed class AutomationActionStatement(int line, string key, string argument, FlowTemplate template) : AutomationStatement(line)
    {
        /// <summary>
        /// Gets the action key.
        /// </summary>
        public string Key => key;

        /// <summary>
        /// Gets the argument as written.
        /// </summary>
        public string Argument => argument;

        /// <summary>
        /// Gets the argument as a template.
        /// </summary>
        public FlowTemplate Template => template;
    }

    /// <summary>
    /// A branch of an <c>if</c>: its condition and its statements.
    /// </summary>
    /// <param name="line">The line of the <c>if</c> or <c>else if</c>.</param>
    /// <param name="condition">The condition.</param>
    public sealed class AutomationBranch(int line, FlowExpression condition)
    {
        /// <summary>
        /// Gets the line.
        /// </summary>
        public int Line => line;

        /// <summary>
        /// Gets the condition.
        /// </summary>
        public FlowExpression Condition => condition;

        /// <summary>
        /// Gets the statements of the branch.
        /// </summary>
        public List<AutomationStatement> Body { get; } = [];
    }

    /// <summary>
    /// <c>if … else if … else … end</c>: the first branch whose condition holds runs, else the
    /// <c>else</c>.
    /// </summary>
    /// <param name="line">The line.</param>
    public sealed class AutomationIfStatement(int line) : AutomationStatement(line)
    {
        /// <summary>
        /// Gets the branches with a condition, in order.
        /// </summary>
        public List<AutomationBranch> Branches { get; } = [];

        /// <summary>
        /// Gets or sets the statements of the <c>else</c>, or <see langword="null"/>.
        /// </summary>
        public List<AutomationStatement> Else { get; set; }

        /// <summary>
        /// Gets or sets the line of the <c>else</c>.
        /// </summary>
        public int ElseLine { get; set; }
    }

    /// <summary>
    /// <c>for each &lt;name&gt; in &lt;collection&gt; … end</c>: the statements run once per
    /// item, the item bound to the name; over objects, the actions act on the item.
    /// </summary>
    /// <param name="line">The line.</param>
    /// <param name="variable">The name the item is bound to.</param>
    /// <param name="collection">The collection key.</param>
    /// <param name="argument">The collection's argument as written.</param>
    /// <param name="filter">The WQL filter after <c>where</c>, or <see langword="null"/>.</param>
    public sealed class AutomationForEachStatement(int line, string variable, string collection, string argument, string filter) : AutomationStatement(line)
    {
        /// <summary>
        /// Gets the name the item is bound to.
        /// </summary>
        public string Variable => variable;

        /// <summary>
        /// Gets the collection key.
        /// </summary>
        public string Collection => collection;

        /// <summary>
        /// Gets the collection's argument as written.
        /// </summary>
        public string Argument => argument;

        /// <summary>
        /// Gets the WQL filter, or <see langword="null"/>.
        /// </summary>
        public string Filter => filter;

        /// <summary>
        /// Gets the statements run per item.
        /// </summary>
        public List<AutomationStatement> Body { get; } = [];
    }

    /// <summary>
    /// <c>let &lt;name&gt; = &lt;expression&gt;</c>: binds a value for the statements after it.
    /// </summary>
    /// <param name="line">The line.</param>
    /// <param name="variable">The name.</param>
    /// <param name="expression">The expression.</param>
    public sealed class AutomationLetStatement(int line, string variable, FlowExpression expression) : AutomationStatement(line)
    {
        /// <summary>
        /// Gets the name.
        /// </summary>
        public string Variable => variable;

        /// <summary>
        /// Gets the expression.
        /// </summary>
        public FlowExpression Expression => expression;
    }

    /// <summary>
    /// How a <c>stop</c> ends a job.
    /// </summary>
    public enum AutomationStopKind
    {
        /// <summary>The job succeeded.</summary>
        Done,

        /// <summary>The job was skipped: there was nothing to do.</summary>
        Skip,

        /// <summary>The job failed and waits for somebody, without being retried.</summary>
        Fail
    }

    /// <summary>
    /// <c>stop [skip | fail] [message]</c>: ends the flow.
    /// </summary>
    /// <param name="line">The line.</param>
    /// <param name="kind">How the job ends.</param>
    /// <param name="message">The message.</param>
    public sealed class AutomationStopStatement(int line, AutomationStopKind kind, FlowTemplate message) : AutomationStatement(line)
    {
        /// <summary>
        /// Gets how the job ends.
        /// </summary>
        public AutomationStopKind Kind => kind;

        /// <summary>
        /// Gets the message.
        /// </summary>
        public FlowTemplate Message => message;
    }
}
