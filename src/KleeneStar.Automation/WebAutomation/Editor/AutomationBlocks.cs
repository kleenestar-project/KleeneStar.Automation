using KleeneStar.Automation.WebAutomation.Flow;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace KleeneStar.Automation.WebAutomation.Editor
{
    /// <summary>
    /// Translates between the text of a flow and the tree of blocks the graphical rule editor
    /// (WebExpress's <c>ControlFormItemInputBlocks</c>) edits.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The text stays what a rule stores and runs (<see cref="AutomationFlow"/>); the tree is a
    /// view of it. Opening a rule must never change what it does, so whatever the editor cannot
    /// hold structurally is kept as a block of text: a line of an unknown action, an argument the
    /// action's form does not read back (<see cref="AutomationActionForm.Decompose"/>), comments
    /// (which the parser drops) where they stood, and the whole flow when it does not parse. A condition becomes rules where it is a plain chain of
    /// comparisons joined by one of <c>and</c> or <c>or</c>, and stays an expression otherwise.
    /// </para>
    /// <para>
    /// Writing the tree back produces canonical text (indented by four, <c>=</c> for equality),
    /// which may differ from what was typed in its spelling but not in its meaning.
    /// </para>
    /// </remarks>
    public static class AutomationBlocks
    {
        /// <summary>The prefix of the block type of an action, followed by its key.</summary>
        public const string ActionPrefix = "action:";

        /// <summary>The block type of a decision.</summary>
        public const string If = "if";

        /// <summary>The block type of a loop.</summary>
        public const string ForEach = "foreach";

        /// <summary>The block type of a variable.</summary>
        public const string Let = "let";

        /// <summary>The block type of an early end.</summary>
        public const string Stop = "stop";

        /// <summary>The block type of lines kept as text.</summary>
        public const string Text = "text";

        /// <summary>The field of an action without a form: its whole argument.</summary>
        public const string ArgumentField = "argument";

        /// <summary>
        /// The operators of a rule, by the key the editor stores: how each is written as an
        /// expression and whether it takes a value.
        /// </summary>
        public static readonly IReadOnlyList<(string Key, string Label, bool Unary)> Operators =
        [
            ("eq", "kleenestar.automation:automation.editor.op.eq", false),
            ("ne", "kleenestar.automation:automation.editor.op.ne", false),
            ("contains", "kleenestar.automation:automation.editor.op.contains", false),
            ("notcontains", "kleenestar.automation:automation.editor.op.notcontains", false),
            ("startswith", "kleenestar.automation:automation.editor.op.startswith", false),
            ("endswith", "kleenestar.automation:automation.editor.op.endswith", false),
            ("lt", "kleenestar.automation:automation.editor.op.lt", false),
            ("le", "kleenestar.automation:automation.editor.op.le", false),
            ("gt", "kleenestar.automation:automation.editor.op.gt", false),
            ("ge", "kleenestar.automation:automation.editor.op.ge", false),
            ("empty", "kleenestar.automation:automation.editor.op.empty", true),
            ("notempty", "kleenestar.automation:automation.editor.op.notempty", true)
        ];

        private static readonly Dictionary<string, string> Comparisons = new(StringComparer.Ordinal)
        {
            ["="] = "eq",
            ["!="] = "ne",
            ["<"] = "lt",
            ["<="] = "le",
            [">"] = "gt",
            [">="] = "ge"
        };

        private static readonly Dictionary<string, string> Functions = new(StringComparer.OrdinalIgnoreCase)
        {
            ["contains"] = "contains",
            ["startsWith"] = "startswith",
            ["endsWith"] = "endswith"
        };

        private static readonly Regex Number = new(@"^-?\d+(\.\d+)?$", RegexOptions.CultureInvariant);

        /// <summary>
        /// Reads the text of a flow as a tree of blocks.
        /// </summary>
        /// <param name="flow">The text.</param>
        /// <param name="actions">The actions by key.</param>
        /// <returns>The tree, as JSON.</returns>
        public static string ToTree(string flow, Func<string, IAutomationAction> actions)
        {
            var tree = new JsonArray();

            if (string.IsNullOrWhiteSpace(flow))
            {
                return tree.ToJsonString();
            }

            var parsed = AutomationFlow.Parse(flow);

            // a flow that does not parse stays one piece of text, unchanged
            if (parsed.Problems.Count > 0)
            {
                tree.Add(TextBlock(flow.Replace("\r\n", "\n").Trim('\n')));

                return tree.ToJsonString();
            }

            // the parser drops comments; they come back as blocks of text where they stood,
            // numbered as the parser numbers lines
            var comments = flow.Replace("\r\n", "\n").Split('\n')
                .Select((line, index) => (Line: index + 1, Text: line.Trim()))
                .Where(x => x.Text.StartsWith('#'))
                .ToList();
            var reader = new Reader(actions, new Queue<(int Line, string Text)>(comments));

            foreach (var block in Blocks(parsed.Statements, reader))
            {
                tree.Add(block);
            }

            if (reader.Before(int.MaxValue) is { } trailing)
            {
                tree.Add(trailing);
            }

            return tree.ToJsonString();
        }

        /// <summary>
        /// Writes a tree of blocks as the text of a flow.
        /// </summary>
        /// <param name="tree">The tree, as JSON.</param>
        /// <param name="actions">The actions by key.</param>
        /// <param name="label">Gives the label a user knows a block type by, for the problems.</param>
        /// <returns>The text, the block each line came from and what is missing in the tree.</returns>
        public static AutomationBlockFlow ToFlow(string tree, Func<string, IAutomationAction> actions, Func<string, string> label)
        {
            var writer = new Writer(actions, label ?? (x => x));
            JsonArray blocks;

            try
            {
                blocks = JsonNode.Parse(string.IsNullOrWhiteSpace(tree) ? "[]" : tree) as JsonArray;
            }
            catch (JsonException)
            {
                blocks = null;
            }

            if (blocks is null)
            {
                return new AutomationBlockFlow(string.Empty, new Dictionary<int, string>(), ["The steps of the rule cannot be read."]);
            }

            writer.Write(blocks, 0, string.Empty);

            return new AutomationBlockFlow(writer.Text, writer.Lines, writer.Problems);
        }

        /// <summary>
        /// Writes a condition of the editor as an expression.
        /// </summary>
        /// <param name="condition">The condition: rules or an expression.</param>
        /// <returns>The expression; <c>true</c> for a condition without rules.</returns>
        public static string ToExpression(JsonNode condition)
        {
            if (condition is not JsonObject value)
            {
                return condition is JsonValue text && text.TryGetValue<string>(out var raw) && !string.IsNullOrWhiteSpace(raw) ? raw.Trim() : "true";
            }

            if (string.Equals(Str(value["mode"]), "expression", StringComparison.OrdinalIgnoreCase))
            {
                var expression = Str(value["expression"]).Trim();

                return expression.Length == 0 ? "true" : expression;
            }

            var any = string.Equals(Str(value["match"]), "any", StringComparison.OrdinalIgnoreCase);
            var terms = (value["rules"] as JsonArray ?? [])
                .OfType<JsonObject>()
                .Select(Term)
                .Where(x => x is not null)
                .ToList();

            return terms.Count == 0 ? "true" : string.Join(any ? " or " : " and ", terms);
        }

        /// <summary>
        /// Reads an expression as a condition of the editor: rules where it is a chain of
        /// comparisons, the expression itself otherwise.
        /// </summary>
        /// <param name="expression">The expression.</param>
        /// <returns>The condition.</returns>
        public static JsonObject ToCondition(AutomationExpression expression)
        {
            var root = expression?.Root;
            var any = root is BinaryNode { Operator: "or" };
            var terms = new List<AutomationNode>();

            if (root is not null)
            {
                Flatten(root, any ? "or" : "and", terms);
            }

            var rules = new JsonArray();

            foreach (var term in terms)
            {
                var rule = Rule(term);

                if (rule is null)
                {
                    rules = null;
                    break;
                }

                rules.Add(rule);
            }

            // a literal true is the condition without rules the editor writes
            if (root is LiteralNode { Value: true })
            {
                rules = [];
            }

            return rules is null
                ? new JsonObject { ["mode"] = "expression", ["match"] = "all", ["rules"] = new JsonArray(), ["expression"] = expression?.Text ?? string.Empty }
                : new JsonObject { ["mode"] = "rules", ["match"] = any ? "any" : "all", ["rules"] = rules, ["expression"] = string.Empty };
        }

        /// <summary>
        /// Returns the blocks of statements.
        /// </summary>
        private static IEnumerable<JsonObject> Blocks(IEnumerable<AutomationStatement> statements, Reader reader)
        {
            foreach (var statement in statements)
            {
                if (reader.Before(statement.Line) is { } note)
                {
                    yield return note;
                }

                yield return statement switch
                {
                    AutomationActionStatement action => ActionBlock(action, reader.Actions(action.Key)),
                    AutomationIfStatement @if => IfBlock(@if, reader),
                    AutomationForEachStatement loop => Block(ForEach, new JsonObject
                    {
                        ["variable"] = loop.Variable,
                        ["collection"] = loop.Collection,
                        ["argument"] = loop.Argument ?? string.Empty,
                        ["filter"] = loop.Filter ?? string.Empty
                    }, Branch("do", new JsonObject(), loop.Body, reader, loop.EndLine)),
                    AutomationLetStatement let => Block(Let, new JsonObject
                    {
                        ["variable"] = let.Variable,
                        ["expression"] = let.Expression.Text
                    }),
                    AutomationStopStatement stop => Block(Stop, new JsonObject
                    {
                        ["kind"] = stop.Kind.ToString().ToLowerInvariant(),
                        ["message"] = stop.Message?.Text ?? string.Empty
                    }),
                    _ => TextBlock(string.Empty)
                };
            }
        }

        /// <summary>
        /// Returns the block of an action: its parameters where its form reads them back, its
        /// argument where it has no form, its line as text where neither holds it.
        /// </summary>
        private static JsonObject ActionBlock(AutomationActionStatement statement, IAutomationAction action)
        {
            var line = string.IsNullOrWhiteSpace(statement.Argument) ? statement.Key : $"{statement.Key} {statement.Argument}";

            if (action is null)
            {
                return TextBlock(line);
            }

            var form = action.Form;

            if (form?.Decompose is null)
            {
                return Block(ActionPrefix + action.Key, new JsonObject { [ArgumentField] = statement.Argument ?? string.Empty });
            }

            var values = form.Decompose(statement.Argument ?? string.Empty);

            if (values is null)
            {
                return TextBlock(line);
            }

            var fields = new JsonObject();

            foreach (var parameter in form.Parameters)
            {
                var value = values.GetValueOrDefault(parameter.Name) ?? string.Empty;

                fields[parameter.Name] = parameter.Kind == AutomationParameterKind.Switch
                    ? JsonValue.Create(AutomationActionForm.IsOn(values, parameter.Name))
                    : JsonValue.Create(value);
            }

            return Block(ActionPrefix + action.Key, fields);
        }

        /// <summary>
        /// Returns the block of a decision with a branch per condition and the else.
        /// </summary>
        private static JsonObject IfBlock(AutomationIfStatement statement, Reader reader)
        {
            // a branch ends where the next begins, the last at the 'end'; the comments up to
            // there stay inside it
            var ends = statement.Branches.Skip(1).Select(x => x.Line)
                .Append(statement.Else is not null ? statement.ElseLine : statement.EndLine)
                .ToList();
            var branches = statement.Branches
                .Select((branch, index) => Branch(index == 0 ? "if" : "elseif", new JsonObject { ["condition"] = ToCondition(branch.Condition) }, branch.Body, reader, ends[index]))
                .ToList();

            if (statement.Else is not null)
            {
                branches.Add(Branch("else", new JsonObject(), statement.Else, reader, statement.EndLine));
            }

            return Block(If, new JsonObject(), [.. branches]);
        }

        /// <summary>
        /// Returns a branch of a block, with the comments that stand at its end before the line
        /// that closes it.
        /// </summary>
        /// <param name="key">The key of the branch.</param>
        /// <param name="fields">The fields of the branch.</param>
        /// <param name="body">The statements of the branch.</param>
        /// <param name="reader">The reading, with the comments not yet placed.</param>
        /// <param name="until">The line that closes the branch, or 0 when it is unknown.</param>
        /// <returns>The branch.</returns>
        private static JsonObject Branch(string key, JsonObject fields, IEnumerable<AutomationStatement> body, Reader reader, int until)
        {
            var blocks = new JsonArray([.. Blocks(body, reader)]);

            if (until > 0 && reader.Before(until) is { } trailing)
            {
                blocks.Add(trailing);
            }

            return new JsonObject
            {
                ["key"] = key,
                ["fields"] = fields,
                ["blocks"] = blocks
            };
        }

        /// <summary>
        /// Returns a block.
        /// </summary>
        private static JsonObject Block(string type, JsonObject fields, params JsonObject[] branches)
        {
            return new JsonObject
            {
                ["type"] = type,
                ["fields"] = fields,
                ["branches"] = new JsonArray(branches)
            };
        }

        /// <summary>
        /// Returns a block of lines kept as text.
        /// </summary>
        private static JsonObject TextBlock(string lines)
        {
            return Block(Text, new JsonObject { ["lines"] = lines });
        }

        /// <summary>
        /// Collects the terms of a chain of one operator.
        /// </summary>
        private static void Flatten(AutomationNode node, string op, List<AutomationNode> terms)
        {
            if (node is BinaryNode binary && binary.Operator == op)
            {
                Flatten(binary.Left, op, terms);
                Flatten(binary.Right, op, terms);

                return;
            }

            terms.Add(node);
        }

        /// <summary>
        /// Reads a term as a rule, or returns <see langword="null"/> for a term no rule can say.
        /// </summary>
        private static JsonObject Rule(AutomationNode term)
        {
            switch (term)
            {
                case BinaryNode binary when Comparisons.TryGetValue(binary.Operator, out var op)
                    && Path(binary.Left) is { } left && Literal(binary.Right) is { } right:
                    return NewRule(left, op, right);

                case CallNode call when call.Arguments.Count == 1 && Path(call.Arguments[0]) is { } operand
                    && (call.Function.Equals("isEmpty", StringComparison.OrdinalIgnoreCase) || call.Function.Equals("isNotEmpty", StringComparison.OrdinalIgnoreCase)):
                    return NewRule(operand, call.Function.Equals("isEmpty", StringComparison.OrdinalIgnoreCase) ? "empty" : "notempty", string.Empty);

                case CallNode call when call.Arguments.Count == 2 && Functions.TryGetValue(call.Function, out var function)
                    && Path(call.Arguments[0]) is { } subject && Literal(call.Arguments[1]) is { } value:
                    return NewRule(subject, function, value);

                case UnaryNode { Operator: "not", Operand: CallNode call } when call.Arguments.Count == 2
                    && call.Function.Equals("contains", StringComparison.OrdinalIgnoreCase)
                    && Path(call.Arguments[0]) is { } subject && Literal(call.Arguments[1]) is { } value:
                    return NewRule(subject, "notcontains", value);

                default:
                    return null;
            }
        }

        /// <summary>
        /// Returns a rule.
        /// </summary>
        private static JsonObject NewRule(string left, string op, string right)
        {
            return new JsonObject { ["left"] = left, ["op"] = op, ["right"] = right };
        }

        /// <summary>
        /// Writes a rule as a term, or returns <see langword="null"/> for a rule without operand.
        /// </summary>
        private static string Term(JsonObject rule)
        {
            var left = Str(rule["left"]).Trim();
            var op = Str(rule["op"]).Trim().ToLowerInvariant();
            var right = Quote(Str(rule["right"]));

            if (left.Length == 0)
            {
                return null;
            }

            return op switch
            {
                "ne" => $"{left} != {right}",
                "lt" => $"{left} < {right}",
                "le" => $"{left} <= {right}",
                "gt" => $"{left} > {right}",
                "ge" => $"{left} >= {right}",
                "contains" => $"contains({left}, {right})",
                "notcontains" => $"not contains({left}, {right})",
                "startswith" => $"startsWith({left}, {right})",
                "endswith" => $"endsWith({left}, {right})",
                "empty" => $"isEmpty({left})",
                "notempty" => $"isNotEmpty({left})",
                _ => $"{left} = {right}"
            };
        }

        /// <summary>
        /// Reads a path of names and members, such as <c>object.assignee.username</c>.
        /// </summary>
        private static string Path(AutomationNode node)
        {
            return node switch
            {
                NameNode name => name.Name,
                MemberNode member when Path(member.Target) is { } target => $"{target}.{member.Member}",
                _ => null
            };
        }

        /// <summary>
        /// Reads a literal as the text a rule shows; a text that would be written back as
        /// another type (a number in quotes) is no rule's value.
        /// </summary>
        private static string Literal(AutomationNode node)
        {
            return node switch
            {
                LiteralNode { Value: string text } when !Number.IsMatch(text) && text is not ("true" or "false") => text,
                LiteralNode { Value: decimal number } => number.ToString(CultureInfo.InvariantCulture),
                LiteralNode { Value: bool flag } => flag ? "true" : "false",
                _ => null
            };
        }

        /// <summary>
        /// Writes the value of a rule as a literal: a number or a truth value as itself, any
        /// other text in quotes.
        /// </summary>
        private static string Quote(string value)
        {
            var text = value.Trim();

            if (Number.IsMatch(text) || text is "true" or "false")
            {
                return text;
            }

            return "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n") + "\"";
        }

        /// <summary>
        /// Reads a node as text.
        /// </summary>
        private static string Str(JsonNode node)
        {
            return node is JsonValue value
                ? value.TryGetValue<string>(out var text) ? text : value.ToJsonString()
                : string.Empty;
        }

        /// <summary>
        /// What a reading of a flow carries along: the actions, and the comments not yet placed.
        /// </summary>
        /// <param name="actions">The actions by key.</param>
        /// <param name="comments">The comments, in the order of their lines.</param>
        private sealed class Reader(Func<string, IAutomationAction> actions, Queue<(int Line, string Text)> comments)
        {
            /// <summary>
            /// Returns the action of a key.
            /// </summary>
            public IAutomationAction Actions(string key) => actions(key);

            /// <summary>
            /// Takes the comments above a line, as one block of text.
            /// </summary>
            /// <param name="line">The line of the statement that follows them.</param>
            /// <returns>The block, or <see langword="null"/> where no comment precedes the line.</returns>
            public JsonObject Before(int line)
            {
                var lines = new List<string>();

                while (comments.Count > 0 && comments.Peek().Line < line)
                {
                    lines.Add(comments.Dequeue().Text);
                }

                return lines.Count == 0 ? null : TextBlock(string.Join("\n", lines));
            }
        }

        /// <summary>
        /// Writes blocks as lines, remembering which block each line belongs to.
        /// </summary>
        private sealed class Writer(Func<string, IAutomationAction> actions, Func<string, string> label)
        {
            private readonly StringBuilder _text = new();
            private int _line;

            public Dictionary<int, string> Lines { get; } = [];

            public List<string> Problems { get; } = [];

            public string Text => _text.ToString().TrimEnd('\n');

            /// <summary>
            /// Writes blocks at a depth.
            /// </summary>
            public void Write(JsonArray blocks, int depth, string path)
            {
                var index = 0;

                foreach (var block in blocks.OfType<JsonObject>())
                {
                    index++;

                    var number = path.Length == 0 ? index.ToString(CultureInfo.InvariantCulture) : $"{path}.{index}";
                    var type = Str(block["type"]);
                    var fields = block["fields"] as JsonObject ?? [];
                    var branches = (block["branches"] as JsonArray ?? []).OfType<JsonObject>().ToList();
                    var name = $"{number} {label(type)}";

                    switch (type)
                    {
                        case If:
                            var first = true;

                            foreach (var branch in branches)
                            {
                                var key = Str(branch["key"]);
                                var condition = ToExpression((branch["fields"] as JsonObject)?["condition"]);

                                if (key == "else")
                                {
                                    Line(depth, "else", name);
                                }
                                else
                                {
                                    Line(depth, first ? $"if {condition}" : $"else if {condition}", name);
                                    first = false;
                                }

                                Write(branch["blocks"] as JsonArray ?? [], depth + 1, number);
                            }

                            if (first)
                            {
                                Problems.Add($"{name}: the decision has no condition.");
                                Line(depth, "if true", name);
                            }

                            Line(depth, "end", name);
                            break;

                        case ForEach:
                            var variable = Field(fields, "variable", "item");
                            var collection = Field(fields, "collection", string.Empty);
                            var argument = Field(fields, "argument", string.Empty);
                            var filter = Field(fields, "filter", string.Empty);

                            if (collection.Length == 0)
                            {
                                Problems.Add($"{name}: choose what to go through.");
                            }

                            Line(depth, $"for each {variable} in {collection}{(argument.Length > 0 ? " " + argument : string.Empty)}{(filter.Length > 0 ? " where " + filter : string.Empty)}", name);

                            foreach (var branch in branches)
                            {
                                Write(branch["blocks"] as JsonArray ?? [], depth + 1, number);
                            }

                            Line(depth, "end", name);
                            break;

                        case Let:
                            Line(depth, $"let {Field(fields, "variable", string.Empty)} = {Field(fields, "expression", string.Empty)}", name);
                            break;

                        case Stop:
                            var kind = Field(fields, "kind", "done").ToLowerInvariant();
                            var message = AutomationActionForm.OneLine(Field(fields, "message", string.Empty));

                            Line(depth, kind == "done" ? (message.Length > 0 ? $"stop done {message}" : "stop") : $"stop {kind} {message}".TrimEnd(), name);
                            break;

                        case AutomationBlocks.Text:
                            foreach (var text in Field(fields, "lines", string.Empty).Replace("\r\n", "\n").Split('\n'))
                            {
                                if (text.Trim().Length > 0)
                                {
                                    Line(depth, text.Trim(), name);
                                }
                            }

                            break;

                        default:
                            WriteAction(type, fields, depth, name);
                            break;
                    }
                }
            }

            /// <summary>
            /// Writes the line of an action from its parameters.
            /// </summary>
            private void WriteAction(string type, JsonObject fields, int depth, string name)
            {
                var key = type.StartsWith(ActionPrefix, StringComparison.Ordinal) ? type[ActionPrefix.Length..] : type;
                var action = actions(key);

                if (action is null)
                {
                    Problems.Add($"{name}: the action '{key}' is not available.");
                    return;
                }

                var form = action.Form;
                string argument;

                if (form?.Compose is null)
                {
                    argument = AutomationActionForm.OneLine(Field(fields, ArgumentField, string.Empty));
                }
                else
                {
                    var values = form.Parameters.ToDictionary(x => x.Name, x => Field(fields, x.Name, string.Empty));

                    foreach (var parameter in form.Parameters.Where(x => x.Required && string.IsNullOrWhiteSpace(values[x.Name])))
                    {
                        Problems.Add($"{name}: fill in '{label(parameter.Label)}'.");
                    }

                    argument = form.Compose(values);
                }

                Line(depth, argument.Length > 0 ? $"{action.Key} {argument}" : action.Key, name);
            }

            /// <summary>
            /// Writes a line.
            /// </summary>
            private void Line(int depth, string text, string block)
            {
                _line++;
                Lines[_line] = block;
                _text.Append(' ', depth * 4).Append(text).Append('\n');
            }

            /// <summary>
            /// Reads a field as text: a switch as <c>true</c> or <c>false</c>.
            /// </summary>
            private static string Field(JsonObject fields, string name, string fallback)
            {
                var node = fields[name];

                if (node is JsonValue value)
                {
                    if (value.TryGetValue<bool>(out var flag))
                    {
                        return flag ? "true" : "false";
                    }

                    var text = Str(value).Trim();

                    return text.Length == 0 ? fallback : text;
                }

                return fallback;
            }
        }
    }

    /// <summary>
    /// The text the editor's tree is written as.
    /// </summary>
    /// <param name="Text">The text of the flow.</param>
    /// <param name="Lines">The block each line came from, numbered and labelled as the editor shows it.</param>
    /// <param name="Problems">What the tree lacks before the text can be checked.</param>
    public sealed record AutomationBlockFlow(string Text, IReadOnlyDictionary<int, string> Lines, IReadOnlyList<string> Problems)
    {
        private static readonly Regex LinePrefix = new(@"^Line (\d+):\s*", RegexOptions.CultureInvariant);

        /// <summary>
        /// Names the block instead of the line in the problems of the text, so a user of the
        /// editor, who never sees the lines, finds the step a problem is about.
        /// </summary>
        /// <param name="problems">The problems of the text.</param>
        /// <returns>The problems, by step.</returns>
        public IEnumerable<string> Explain(IEnumerable<string> problems)
        {
            foreach (var problem in problems)
            {
                var match = LinePrefix.Match(problem);

                yield return match.Success && int.TryParse(match.Groups[1].Value, CultureInfo.InvariantCulture, out var line) && Lines.TryGetValue(line, out var block)
                    ? $"{block}: {problem[match.Length..]}"
                    : problem;
            }
        }
    }
}
