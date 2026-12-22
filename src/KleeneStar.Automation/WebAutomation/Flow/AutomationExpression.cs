using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace KleeneStar.Automation.WebAutomation.Flow
{
    /// <summary>
    /// An expression of the flow language: what an <c>if</c> asks, what a <c>let</c> binds, what
    /// a <c>{{…}}</c> of an action's argument prints.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The language is small, typed by use and free of side effects: literals (<c>12</c>,
    /// <c>"text"</c>, <c>'text'</c>, <c>true</c>, <c>false</c>, <c>null</c>), names
    /// (<c>object</c>, <c>changes</c>, a variable), members (<c>object.assignee.email</c>,
    /// <c>object.Impact</c>), indexes (<c>changes["Priority"]</c>, <c>list[0]</c>), calls
    /// (<c>upper(object.summary)</c>, written as well as <c>object.summary.upper()</c> or
    /// <c>object.summary.upper</c>), arithmetic (<c>+ - * / %</c>), comparisons
    /// (<c>= == != &lt;&gt; &lt; &lt;= &gt; &gt;=</c>), <c>and</c>, <c>or</c>, <c>not</c> and the
    /// fallback <c>??</c>.
    /// </para>
    /// <para>
    /// It has no loops, no assignment and no access to anything but the values the flow hands
    /// it: a rule runs unattended under another identity, and what it can compute has to be
    /// explainable and checkable when it is saved. An evaluation that visits too many nodes is
    /// stopped (<see cref="AutomationEvaluation.Budget"/>).
    /// </para>
    /// </remarks>
    public sealed class AutomationExpression
    {
        /// <summary>
        /// Gets the text the expression was read from.
        /// </summary>
        public string Text { get; }

        /// <summary>
        /// Gets the root of the syntax tree.
        /// </summary>
        internal AutomationNode Root { get; }

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="root">The syntax tree.</param>
        private AutomationExpression(string text, AutomationNode root)
        {
            Text = text;
            Root = root;
        }

        /// <summary>
        /// Reads an expression.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <returns>The expression.</returns>
        /// <exception cref="AutomationSyntaxException">The text is no expression.</exception>
        public static AutomationExpression Parse(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                throw new AutomationSyntaxException("the expression is empty.");
            }

            var parser = new Parser(Tokenize(text));
            var root = parser.ParseExpression();

            parser.ExpectEnd();

            return new AutomationExpression(text, root);
        }

        /// <summary>
        /// Evaluates the expression.
        /// </summary>
        /// <param name="evaluation">The values the expression may read.</param>
        /// <returns>The value.</returns>
        public object Evaluate(AutomationEvaluation evaluation)
        {
            return Root.Evaluate(evaluation);
        }

        /// <summary>
        /// Lists the problems the expression has before it runs: unknown names, unknown
        /// functions, a wrong number of arguments, fields the class does not have.
        /// </summary>
        /// <param name="check">What is known when the rule is saved.</param>
        /// <returns>The problems; empty when none is found.</returns>
        public IReadOnlyList<string> Check(AutomationCheck check)
        {
            var problems = new List<string>();

            Root.Check(check, problems);

            return problems;
        }

        /// <summary>
        /// Returns the expression's text.
        /// </summary>
        /// <returns>The text.</returns>
        public override string ToString()
        {
            return Text;
        }

        /// <summary>
        /// Splits a text into tokens.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <returns>The tokens, ended by an end token.</returns>
        private static List<Token> Tokenize(string text)
        {
            var tokens = new List<Token>();
            var i = 0;

            while (i < text.Length)
            {
                var c = text[i];

                if (char.IsWhiteSpace(c))
                {
                    i++;
                    continue;
                }

                if (char.IsDigit(c))
                {
                    var start = i;

                    while (i < text.Length && (char.IsDigit(text[i]) || (text[i] == '.' && i + 1 < text.Length && char.IsDigit(text[i + 1]))))
                    {
                        i++;
                    }

                    tokens.Add(new Token(TokenKind.Number, text[start..i], start));
                    continue;
                }

                if (char.IsLetter(c) || c == '_')
                {
                    var start = i;

                    while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '_'))
                    {
                        i++;
                    }

                    tokens.Add(new Token(TokenKind.Name, text[start..i], start));
                    continue;
                }

                if (c is '"' or '\'')
                {
                    var start = i;
                    var builder = new StringBuilder();

                    i++;

                    while (i < text.Length && text[i] != c)
                    {
                        if (text[i] == '\\' && i + 1 < text.Length)
                        {
                            i++;
                            builder.Append(text[i] switch { 'n' => '\n', 't' => '\t', _ => text[i] });
                        }
                        else
                        {
                            builder.Append(text[i]);
                        }

                        i++;
                    }

                    if (i >= text.Length)
                    {
                        throw new AutomationSyntaxException($"the text starting at position {start + 1} is not closed.");
                    }

                    i++;
                    tokens.Add(new Token(TokenKind.String, builder.ToString(), start));
                    continue;
                }

                var two = i + 1 < text.Length ? text.Substring(i, 2) : null;

                if (two is "==" or "!=" or "<>" or "<=" or ">=" or "??" or "&&" or "||")
                {
                    tokens.Add(new Token(TokenKind.Symbol, two switch { "&&" => "and", "||" => "or", _ => two }, i));
                    i += 2;
                    continue;
                }

                if ("+-*/%()[].,=<>!".Contains(c))
                {
                    tokens.Add(new Token(TokenKind.Symbol, c.ToString(), i));
                    i++;
                    continue;
                }

                throw new AutomationSyntaxException($"unexpected '{c}' at position {i + 1}.");
            }

            tokens.Add(new Token(TokenKind.End, string.Empty, text.Length));

            return tokens;
        }

        /// <summary>
        /// The kind of a token.
        /// </summary>
        private enum TokenKind
        {
            Number,
            String,
            Name,
            Symbol,
            End
        }

        /// <summary>
        /// A token.
        /// </summary>
        /// <param name="Kind">The kind.</param>
        /// <param name="Text">The text, unquoted for a string.</param>
        /// <param name="Position">The position in the expression.</param>
        private sealed record Token(TokenKind Kind, string Text, int Position)
        {
            /// <summary>
            /// Determines whether the token is a symbol or a keyword.
            /// </summary>
            /// <param name="text">The symbol or keyword.</param>
            /// <returns><see langword="true"/> when it is.</returns>
            public bool Is(string text)
            {
                return (Kind == TokenKind.Symbol && Text == text)
                    || (Kind == TokenKind.Name && string.Equals(Text, text, StringComparison.OrdinalIgnoreCase) && Keywords.Contains(text));
            }
        }

        /// <summary>
        /// The words that are not names.
        /// </summary>
        private static readonly HashSet<string> Keywords = new(StringComparer.OrdinalIgnoreCase) { "and", "or", "not", "true", "false", "null" };

        /// <summary>
        /// A recursive descent parser over the tokens.
        /// </summary>
        /// <param name="tokens">The tokens.</param>
        private sealed class Parser(List<Token> tokens)
        {
            private int _position;

            private Token Current => tokens[_position];

            private Token Next()
            {
                return tokens[_position++];
            }

            private bool Accept(string symbol)
            {
                if (Current.Is(symbol))
                {
                    _position++;
                    return true;
                }

                return false;
            }

            private void Expect(string symbol)
            {
                if (!Accept(symbol))
                {
                    throw new AutomationSyntaxException($"'{symbol}' expected at position {Current.Position + 1}{Found()}.");
                }
            }

            private string Found()
            {
                return Current.Kind == TokenKind.End ? ", the expression ends" : $", found '{Current.Text}'";
            }

            public void ExpectEnd()
            {
                if (Current.Kind != TokenKind.End)
                {
                    throw new AutomationSyntaxException($"unexpected '{Current.Text}' at position {Current.Position + 1}.");
                }
            }

            public AutomationNode ParseExpression()
            {
                var left = ParseOr();

                while (Accept("??"))
                {
                    left = new BinaryNode("??", left, ParseOr());
                }

                return left;
            }

            private AutomationNode ParseOr()
            {
                var left = ParseAnd();

                while (Accept("or"))
                {
                    left = new BinaryNode("or", left, ParseAnd());
                }

                return left;
            }

            private AutomationNode ParseAnd()
            {
                var left = ParseNot();

                while (Accept("and"))
                {
                    left = new BinaryNode("and", left, ParseNot());
                }

                return left;
            }

            private AutomationNode ParseNot()
            {
                if (Accept("not") || Accept("!"))
                {
                    return new UnaryNode("not", ParseNot());
                }

                return ParseComparison();
            }

            private AutomationNode ParseComparison()
            {
                var left = ParseAdditive();

                foreach (var op in new[] { "==", "!=", "<>", "<=", ">=", "=", "<", ">" })
                {
                    if (Accept(op))
                    {
                        var normalized = op switch { "==" => "=", "<>" => "!=", _ => op };

                        return new BinaryNode(normalized, left, ParseAdditive());
                    }
                }

                return left;
            }

            private AutomationNode ParseAdditive()
            {
                var left = ParseMultiplicative();

                while (true)
                {
                    if (Accept("+"))
                    {
                        left = new BinaryNode("+", left, ParseMultiplicative());
                    }
                    else if (Accept("-"))
                    {
                        left = new BinaryNode("-", left, ParseMultiplicative());
                    }
                    else
                    {
                        return left;
                    }
                }
            }

            private AutomationNode ParseMultiplicative()
            {
                var left = ParseUnary();

                while (true)
                {
                    if (Accept("*"))
                    {
                        left = new BinaryNode("*", left, ParseUnary());
                    }
                    else if (Accept("/"))
                    {
                        left = new BinaryNode("/", left, ParseUnary());
                    }
                    else if (Accept("%"))
                    {
                        left = new BinaryNode("%", left, ParseUnary());
                    }
                    else
                    {
                        return left;
                    }
                }
            }

            private AutomationNode ParseUnary()
            {
                if (Accept("-"))
                {
                    return new UnaryNode("-", ParseUnary());
                }

                return ParsePostfix(ParsePrimary());
            }

            private AutomationNode ParsePostfix(AutomationNode node)
            {
                while (true)
                {
                    if (Accept("."))
                    {
                        if (Current.Kind != TokenKind.Name)
                        {
                            throw new AutomationSyntaxException($"a name expected after '.' at position {Current.Position + 1}{Found()}.");
                        }

                        var name = Next().Text;

                        node = Accept("(")
                            ? new CallNode(name, [node, .. ParseArguments()], method: true)
                            : new MemberNode(node, name);
                    }
                    else if (Accept("["))
                    {
                        var index = ParseExpression();

                        Expect("]");
                        node = new IndexNode(node, index);
                    }
                    else
                    {
                        return node;
                    }
                }
            }

            private List<AutomationNode> ParseArguments()
            {
                var arguments = new List<AutomationNode>();

                if (Accept(")"))
                {
                    return arguments;
                }

                do
                {
                    arguments.Add(ParseExpression());
                }
                while (Accept(","));

                Expect(")");

                return arguments;
            }

            private AutomationNode ParsePrimary()
            {
                var token = Current;

                switch (token.Kind)
                {
                    case TokenKind.Number:
                        Next();
                        return new LiteralNode(decimal.Parse(token.Text, NumberStyles.Number, CultureInfo.InvariantCulture));

                    case TokenKind.String:
                        Next();
                        return new LiteralNode(token.Text);

                    case TokenKind.Name when token.Is("true"):
                        Next();
                        return new LiteralNode(true);

                    case TokenKind.Name when token.Is("false"):
                        Next();
                        return new LiteralNode(false);

                    case TokenKind.Name when token.Is("null"):
                        Next();
                        return new LiteralNode(null);

                    case TokenKind.Name when !Keywords.Contains(token.Text):
                        Next();
                        return Accept("(")
                            ? new CallNode(token.Text, ParseArguments(), method: false)
                            : new NameNode(token.Text);
                }

                if (Accept("("))
                {
                    var inner = ParseExpression();

                    Expect(")");

                    return inner;
                }

                throw new AutomationSyntaxException($"a value expected at position {token.Position + 1}{Found()}.");
            }
        }
    }

    /// <summary>
    /// The text of an expression is no expression.
    /// </summary>
    /// <param name="message">What is wrong.</param>
    public sealed class AutomationSyntaxException(string message) : Exception(message)
    {
    }

    /// <summary>
    /// A node of an expression's syntax tree.
    /// </summary>
    internal abstract class AutomationNode
    {
        /// <summary>
        /// Evaluates the node.
        /// </summary>
        /// <param name="evaluation">The values the node may read.</param>
        /// <returns>The value.</returns>
        public object Evaluate(AutomationEvaluation evaluation)
        {
            evaluation.Spend();

            return Compute(evaluation);
        }

        /// <summary>
        /// Computes the node's value.
        /// </summary>
        /// <param name="evaluation">The values the node may read.</param>
        /// <returns>The value.</returns>
        protected abstract object Compute(AutomationEvaluation evaluation);

        /// <summary>
        /// Adds the problems of the node and its children.
        /// </summary>
        /// <param name="check">What is known when the rule is saved.</param>
        /// <param name="problems">The problems found so far.</param>
        public abstract void Check(AutomationCheck check, List<string> problems);
    }

    /// <summary>
    /// A literal value.
    /// </summary>
    /// <param name="value">The value.</param>
    internal sealed class LiteralNode(object value) : AutomationNode
    {
        /// <summary>
        /// Gets the value; the rule editor reads a condition as rules through it.
        /// </summary>
        public object Value => value;

        /// <summary>
        /// Computes the node's value.
        /// </summary>
        /// <param name="evaluation">The values the node may read.</param>
        /// <returns>The literal.</returns>
        protected override object Compute(AutomationEvaluation evaluation) => value;

        /// <summary>
        /// A literal has no problems.
        /// </summary>
        /// <param name="check">What is known when the rule is saved.</param>
        /// <param name="problems">The problems found so far.</param>
        public override void Check(AutomationCheck check, List<string> problems)
        {
        }
    }

    /// <summary>
    /// A name: a variable, a root of the flow (<c>object</c>, <c>trigger</c>, …) or a function
    /// without arguments (<c>now</c>).
    /// </summary>
    /// <param name="name">The name.</param>
    internal sealed class NameNode(string name) : AutomationNode
    {
        /// <summary>
        /// Gets the name.
        /// </summary>
        public string Name => name;

        /// <summary>
        /// Computes the node's value.
        /// </summary>
        /// <param name="evaluation">The values the node may read.</param>
        /// <returns>The value bound to the name.</returns>
        protected override object Compute(AutomationEvaluation evaluation)
        {
            if (evaluation.TryResolve(name, out var value))
            {
                return value;
            }

            if (AutomationFunctions.Find(name, 0) is { } function)
            {
                return function.Invoke([], evaluation);
            }

            throw new InvalidOperationException($"Unknown name '{name}'.");
        }

        /// <summary>
        /// Reports a name that is neither a root, a variable nor a function.
        /// </summary>
        /// <param name="check">What is known when the rule is saved.</param>
        /// <param name="problems">The problems found so far.</param>
        public override void Check(AutomationCheck check, List<string> problems)
        {
            if (!check.Knows(name) && AutomationFunctions.Find(name, 0) is null)
            {
                problems.Add($"unknown name '{name}'.");
            }
        }
    }

    /// <summary>
    /// A member of a value: <c>object.summary</c>, <c>object.Impact</c>, <c>list.size</c>.
    /// </summary>
    /// <param name="target">The value whose member is read.</param>
    /// <param name="name">The member.</param>
    internal sealed class MemberNode(AutomationNode target, string name) : AutomationNode
    {
        /// <summary>
        /// Gets what the member is read from; the rule editor reads a condition as rules through it.
        /// </summary>
        public AutomationNode Target => target;

        /// <summary>
        /// Gets the name of the member; the rule editor reads a condition as rules through it.
        /// </summary>
        public string Member => name;

        /// <summary>
        /// Computes the node's value.
        /// </summary>
        /// <param name="evaluation">The values the node may read.</param>
        /// <returns>The member's value.</returns>
        protected override object Compute(AutomationEvaluation evaluation)
        {
            var value = target.Evaluate(evaluation);

            // a member that is no property of the value but a function of one argument is that
            // function: object.summary.upper, siblings.size
            if (!AutomationValues.HasMember(value, name) && AutomationFunctions.Find(name, 1) is { } function)
            {
                return function.Invoke([value], evaluation);
            }

            return AutomationValues.Member(value, name, evaluation);
        }

        /// <summary>
        /// Checks the target and, for a member of the rule's object, that the class has it.
        /// </summary>
        /// <param name="check">What is known when the rule is saved.</param>
        /// <param name="problems">The problems found so far.</param>
        public override void Check(AutomationCheck check, List<string> problems)
        {
            target.Check(check, problems);

            if (target is NameNode root
                && string.Equals(root.Name, "object", StringComparison.OrdinalIgnoreCase)
                && !check.IsVariable(root.Name)
                && !AutomationValues.ObjectMembers.Contains(name)
                && AutomationFunctions.Find(name, 1) is null
                && check.FieldNames is { } fields
                && !fields.Contains(name))
            {
                problems.Add($"the class has no field '{name}'.");
            }
        }
    }

    /// <summary>
    /// An index into a value: <c>changes["Priority"]</c>, <c>list[0]</c>.
    /// </summary>
    /// <param name="target">The value indexed.</param>
    /// <param name="index">The index.</param>
    internal sealed class IndexNode(AutomationNode target, AutomationNode index) : AutomationNode
    {
        /// <summary>
        /// Computes the node's value.
        /// </summary>
        /// <param name="evaluation">The values the node may read.</param>
        /// <returns>The value at the index.</returns>
        protected override object Compute(AutomationEvaluation evaluation)
        {
            var value = target.Evaluate(evaluation);
            var key = index.Evaluate(evaluation);

            if (value is IReadOnlyList<object> list && AutomationValues.ToNumber(key) is decimal number)
            {
                var position = (int)number;

                if (position < 0)
                {
                    position += list.Count;
                }

                return position >= 0 && position < list.Count ? list[position] : null;
            }

            return AutomationValues.Member(value, AutomationValues.ToText(key), evaluation);
        }

        /// <summary>
        /// Checks the target and the index.
        /// </summary>
        /// <param name="check">What is known when the rule is saved.</param>
        /// <param name="problems">The problems found so far.</param>
        public override void Check(AutomationCheck check, List<string> problems)
        {
            target.Check(check, problems);
            index.Check(check, problems);
        }
    }

    /// <summary>
    /// A call of a function: <c>upper(x)</c>, or as a method <c>x.upper()</c>.
    /// </summary>
    /// <param name="name">The function.</param>
    /// <param name="arguments">The arguments, the target of a method first.</param>
    /// <param name="method">Whether the call was written as a method.</param>
    internal sealed class CallNode(string name, List<AutomationNode> arguments, bool method) : AutomationNode
    {
        /// <summary>
        /// Gets the name of the function; the rule editor reads a condition as rules through it.
        /// </summary>
        public string Function => name;

        /// <summary>
        /// Gets the arguments, the receiver of a method call first; the rule editor reads a condition as rules through it.
        /// </summary>
        public IReadOnlyList<AutomationNode> Arguments => arguments;

        /// <summary>
        /// Computes the node's value.
        /// </summary>
        /// <param name="evaluation">The values the node may read.</param>
        /// <returns>The function's result.</returns>
        protected override object Compute(AutomationEvaluation evaluation)
        {
            var function = AutomationFunctions.Find(name, arguments.Count)
                ?? throw new InvalidOperationException($"Unknown function '{name}' with {arguments.Count} arguments.");

            return function.Invoke([.. arguments.Select(x => x.Evaluate(evaluation))], evaluation);
        }

        /// <summary>
        /// Checks that the function exists for the number of arguments, and the arguments.
        /// </summary>
        /// <param name="check">What is known when the rule is saved.</param>
        /// <param name="problems">The problems found so far.</param>
        public override void Check(AutomationCheck check, List<string> problems)
        {
            if (AutomationFunctions.Find(name, arguments.Count) is null)
            {
                problems.Add(AutomationFunctions.Exists(name)
                    ? $"the function '{name}' does not take {(method ? arguments.Count - 1 : arguments.Count)} arguments{(method ? " after its value" : string.Empty)}."
                    : $"unknown function '{name}'.");
            }

            foreach (var argument in arguments)
            {
                argument.Check(check, problems);
            }
        }
    }

    /// <summary>
    /// An operator with one operand.
    /// </summary>
    /// <param name="op">The operator: <c>not</c> or <c>-</c>.</param>
    /// <param name="operand">The operand.</param>
    internal sealed class UnaryNode(string op, AutomationNode operand) : AutomationNode
    {
        /// <summary>
        /// Gets the operator; the rule editor reads a condition as rules through it.
        /// </summary>
        public string Operator => op;

        /// <summary>
        /// Gets the operand; the rule editor reads a condition as rules through it.
        /// </summary>
        public AutomationNode Operand => operand;

        /// <summary>
        /// Computes the node's value.
        /// </summary>
        /// <param name="evaluation">The values the node may read.</param>
        /// <returns>The value.</returns>
        protected override object Compute(AutomationEvaluation evaluation)
        {
            var value = operand.Evaluate(evaluation);

            return op == "not"
                ? !AutomationValues.IsTrue(value)
                : -(AutomationValues.ToNumber(value) ?? throw new InvalidOperationException($"'{AutomationValues.ToText(value)}' is no number."));
        }

        /// <summary>
        /// Checks the operand.
        /// </summary>
        /// <param name="check">What is known when the rule is saved.</param>
        /// <param name="problems">The problems found so far.</param>
        public override void Check(AutomationCheck check, List<string> problems)
        {
            operand.Check(check, problems);
        }
    }

    /// <summary>
    /// An operator with two operands.
    /// </summary>
    /// <param name="op">The operator.</param>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    internal sealed class BinaryNode(string op, AutomationNode left, AutomationNode right) : AutomationNode
    {
        /// <summary>
        /// Gets the operator, normalized (<c>=</c>, <c>!=</c>); the rule editor reads a condition as rules through it.
        /// </summary>
        public string Operator => op;

        /// <summary>
        /// Gets the left operand; the rule editor reads a condition as rules through it.
        /// </summary>
        public AutomationNode Left => left;

        /// <summary>
        /// Gets the right operand; the rule editor reads a condition as rules through it.
        /// </summary>
        public AutomationNode Right => right;

        /// <summary>
        /// Computes the node's value; <c>and</c>, <c>or</c> and <c>??</c> evaluate their right
        /// operand only when it decides.
        /// </summary>
        /// <param name="evaluation">The values the node may read.</param>
        /// <returns>The value.</returns>
        protected override object Compute(AutomationEvaluation evaluation)
        {
            switch (op)
            {
                case "and":
                    return AutomationValues.IsTrue(left.Evaluate(evaluation)) && AutomationValues.IsTrue(right.Evaluate(evaluation));

                case "or":
                    return AutomationValues.IsTrue(left.Evaluate(evaluation)) || AutomationValues.IsTrue(right.Evaluate(evaluation));

                case "??":
                    var first = left.Evaluate(evaluation);

                    return AutomationValues.IsEmpty(first) ? right.Evaluate(evaluation) : first;
            }

            var a = left.Evaluate(evaluation);
            var b = right.Evaluate(evaluation);

            return op switch
            {
                "=" => AutomationValues.AreEqual(a, b),
                "!=" => !AutomationValues.AreEqual(a, b),
                "<" => AutomationValues.Compare(a, b) < 0,
                "<=" => AutomationValues.Compare(a, b) <= 0,
                ">" => AutomationValues.Compare(a, b) > 0,
                ">=" => AutomationValues.Compare(a, b) >= 0,
                "+" => Add(a, b),
                _ => Arithmetic(a, b)
            };
        }

        /// <summary>
        /// Adds two numbers, or joins two texts when either is none.
        /// </summary>
        /// <param name="a">The left value.</param>
        /// <param name="b">The right value.</param>
        /// <returns>The sum or the joined text.</returns>
        private static object Add(object a, object b)
        {
            if (a is decimal or int or long or double && AutomationValues.ToNumber(b) is decimal y && AutomationValues.ToNumber(a) is decimal x)
            {
                return x + y;
            }

            return AutomationValues.ToText(a) + AutomationValues.ToText(b);
        }

        /// <summary>
        /// Computes <c>- * / %</c>.
        /// </summary>
        /// <param name="a">The left value.</param>
        /// <param name="b">The right value.</param>
        /// <returns>The result.</returns>
        private object Arithmetic(object a, object b)
        {
            var x = AutomationValues.ToNumber(a) ?? throw new InvalidOperationException($"'{AutomationValues.ToText(a)}' is no number.");
            var y = AutomationValues.ToNumber(b) ?? throw new InvalidOperationException($"'{AutomationValues.ToText(b)}' is no number.");

            if (op is "/" or "%" && y == 0)
            {
                throw new InvalidOperationException("Division by zero.");
            }

            return op switch
            {
                "-" => x - y,
                "*" => x * y,
                "/" => x / y,
                _ => x % y
            };
        }

        /// <summary>
        /// Checks both operands.
        /// </summary>
        /// <param name="check">What is known when the rule is saved.</param>
        /// <param name="problems">The problems found so far.</param>
        public override void Check(AutomationCheck check, List<string> problems)
        {
            left.Check(check, problems);
            right.Check(check, problems);
        }
    }

    /// <summary>
    /// What is known about a flow when it is saved: the names it may use and the fields of the
    /// rule's class.
    /// </summary>
    public sealed class AutomationCheck
    {
        private readonly HashSet<string> _variables = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// The names every flow knows.
        /// </summary>
        public static readonly IReadOnlySet<string> Roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "object", "target", "trigger", "changes", "transition", "comment", "approval", "data", "actor", "rule", "workspace"
        };

        /// <summary>
        /// Gets the names of the fields of the rule's class, or <see langword="null"/> when the rule
        /// covers every class and an <c>object.X</c> cannot be checked.
        /// </summary>
        public IReadOnlySet<string> FieldNames { get; init; }

        /// <summary>
        /// Declares a variable, from its statement on.
        /// </summary>
        /// <param name="name">The name.</param>
        public void Declare(string name)
        {
            _variables.Add(name);
        }

        /// <summary>
        /// Removes a loop's variable after the loop.
        /// </summary>
        /// <param name="name">The name.</param>
        public void Forget(string name)
        {
            _variables.Remove(name);
        }

        /// <summary>
        /// Determines whether a name is a variable of the flow.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <returns><see langword="true"/> when it is.</returns>
        public bool IsVariable(string name)
        {
            return _variables.Contains(name);
        }

        /// <summary>
        /// Determines whether a name is known: a root or a variable.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <returns><see langword="true"/> when it is.</returns>
        public bool Knows(string name)
        {
            return Roots.Contains(name) || _variables.Contains(name);
        }
    }
}
