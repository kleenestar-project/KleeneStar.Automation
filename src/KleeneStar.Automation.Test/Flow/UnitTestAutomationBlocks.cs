using KleeneStar.Core.WebExpression;
using KleeneStar.Automation.WebAutomation;
using KleeneStar.Automation.WebAutomation.Actions;
using KleeneStar.Automation.WebAutomation.Editor;
using KleeneStar.Automation.WebAutomation.Flow;
using System.Text.Json.Nodes;

namespace KleeneStar.Automation.Test.Flow
{
    /// <summary>
    /// Tests the translation between the text of a flow and the tree of the graphical rule
    /// editor: a rule opened in the editor and saved again does what it did before, and what the
    /// editor cannot hold structurally survives as text.
    /// </summary>
    public class UnitTestAutomationBlocks
    {
        /// <summary>
        /// The actions of the tests, without a host.
        /// </summary>
        private static readonly Dictionary<string, IAutomationAction> Actions = new IAutomationAction[]
        {
            new CommentAction(), new SetAction(), new TransitionAction(), new NotifyAction(), new AssignAction()
        }.ToDictionary(x => x.Key, StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Returns the action of a key.
        /// </summary>
        /// <param name="key">The key.</param>
        /// <returns>The action, or null.</returns>
        private static IAutomationAction Action(string key)
        {
            return Actions.GetValueOrDefault(key ?? string.Empty);
        }

        /// <summary>
        /// Opens a flow in the editor and writes it back.
        /// </summary>
        /// <param name="flow">The flow.</param>
        /// <returns>The flow written back.</returns>
        private static AutomationBlockFlow RoundTrip(string flow)
        {
            return AutomationBlocks.ToFlow(AutomationBlocks.ToTree(flow, Action), Action, x => x);
        }

        /// <summary>
        /// Tests that every statement of the language comes back, in canonical spelling.
        /// </summary>
        [Fact]
        public void EveryStatementSurvivesTheEditor()
        {
            var flow = string.Join("\n",
                "if object.status == \"Done\" and isEmpty(object.assignee.username)",
                "    comment internal: Closed without assignee",
                "else if object.priority = \"High\"",
                "    notify assignee, watchers: {{object.key}} is urgent",
                "else",
                "    transition In Progress",
                "end",
                "for each child in children where status = \"Open\"",
                "    set Priority = {{object.priority}}",
                "end",
                "let due = addDays(now(), 3)",
                "stop skip nothing left");

            var written = RoundTrip(flow);

            Assert.Empty(written.Problems);
            Assert.Equal(string.Join("\n",
                "if object.status = \"Done\" and isEmpty(object.assignee.username)",
                "    comment internal: Closed without assignee",
                "else if object.priority = \"High\"",
                "    notify assignee, watchers: {{object.key}} is urgent",
                "else",
                "    transition In Progress",
                "end",
                "for each child in children where status = \"Open\"",
                "    set Priority={{object.priority}}",
                "end",
                "let due = addDays(now(), 3)",
                "stop skip nothing left"), written.Text);
            Assert.Empty(AutomationFlow.Parse(written.Text).Problems);
        }

        /// <summary>
        /// Tests that the parameters of an action reach the tree, a switch as a truth value.
        /// </summary>
        [Fact]
        public void ParametersOfAnActionAreFields()
        {
            var tree = JsonNode.Parse(AutomationBlocks.ToTree("comment internal: hello", Action)).AsArray();
            var fields = tree[0]["fields"];

            Assert.Equal("action:comment", tree[0]["type"].GetValue<string>());
            Assert.True(fields["internal"].GetValue<bool>());
            Assert.Equal("hello", fields["text"].GetValue<string>());
        }

        /// <summary>
        /// Tests that comments, which the parser drops, come back as blocks of text where they
        /// stood, while the statements around them stay blocks.
        /// </summary>
        [Fact]
        public void CommentsStayWhereTheyStood()
        {
            var flow = string.Join("\n",
                "# tell the team",
                "# twice",
                "if object.priority = \"High\"",
                "    # urgent ones only",
                "    comment urgent",
                "end",
                "# the end");
            var tree = JsonNode.Parse(AutomationBlocks.ToTree(flow, Action)).AsArray();

            Assert.Equal([AutomationBlocks.Text, AutomationBlocks.If, AutomationBlocks.Text], tree.Select(x => x["type"].GetValue<string>()));
            Assert.Equal("# tell the team\n# twice", tree[0]["fields"]["lines"].GetValue<string>());
            Assert.Equal([AutomationBlocks.Text, "action:comment"], tree[1]["branches"][0]["blocks"].AsArray().Select(x => x["type"].GetValue<string>()));
            Assert.Equal(flow, RoundTrip(flow).Text);
        }

        /// <summary>
        /// Tests that a comment at the end of a branch or a loop stays inside it, before the line
        /// that closes it, instead of moving after the block.
        /// </summary>
        [Fact]
        public void CommentsAtTheEndOfABranchStayInside()
        {
            var flow = string.Join("\n",
                "if object.priority = \"High\"",
                "    comment urgent",
                "    # more to come",
                "else if object.priority = \"Low\"",
                "    comment calm",
                "    # low ones",
                "else",
                "    for each child in children",
                "        comment child",
                "        # each child",
                "    end",
                "    # the others",
                "end",
                "# the end");
            var tree = JsonNode.Parse(AutomationBlocks.ToTree(flow, Action)).AsArray();
            var branches = tree[0]["branches"].AsArray();

            Assert.Equal([AutomationBlocks.If, AutomationBlocks.Text], tree.Select(x => x["type"].GetValue<string>()));
            Assert.Equal("# more to come", branches[0]["blocks"][1]["fields"]["lines"].GetValue<string>());
            Assert.Equal("# low ones", branches[1]["blocks"][1]["fields"]["lines"].GetValue<string>());
            Assert.Equal("# each child", branches[2]["blocks"][0]["branches"][0]["blocks"][1]["fields"]["lines"].GetValue<string>());
            Assert.Equal("# the others", branches[2]["blocks"][1]["fields"]["lines"].GetValue<string>());
            Assert.Equal(flow, RoundTrip(flow).Text);
        }

        /// <summary>
        /// Tests that a flow that does not parse is not changed by being opened.
        /// </summary>
        [Fact]
        public void BrokenFlowStaysAsWritten()
        {
            var flow = "if object.status = \"Done\"\ncomment done";

            Assert.Equal(flow, RoundTrip(flow).Text);
        }

        /// <summary>
        /// Tests that the line of an unknown action is kept as text.
        /// </summary>
        [Fact]
        public void UnknownActionIsKeptAsText()
        {
            var tree = JsonNode.Parse(AutomationBlocks.ToTree("launch rockets now", Action)).AsArray();

            Assert.Equal(AutomationBlocks.Text, tree[0]["type"].GetValue<string>());
            Assert.Equal("launch rockets now", RoundTrip("launch rockets now").Text);
        }

        /// <summary>
        /// Tests which conditions read as rules and which stay expressions.
        /// </summary>
        /// <param name="expression">The condition.</param>
        /// <param name="mode">How the editor shows it.</param>
        /// <param name="match">How its rules join, for rules.</param>
        /// <param name="count">The number of rules.</param>
        [Theory]
        [InlineData("object.status = \"Done\"", "rules", "all", 1)]
        [InlineData("object.status = \"Done\" or object.status = \"Closed\"", "rules", "any", 2)]
        [InlineData("contains(object.summary, \"VIP\") and not contains(object.summary, \"test\")", "rules", "all", 2)]
        [InlineData("isNotEmpty(object.assignee.username)", "rules", "all", 1)]
        [InlineData("true", "rules", "all", 0)]
        [InlineData("a = 1 or b = 2 and c = 3", "expression", "all", 0)]
        [InlineData("object.estimate > 2 * 3", "expression", "all", 0)]
        [InlineData("object.code = \"12\"", "expression", "all", 0)]
        public void ConditionsReadAsRulesWhereTheyCan(string expression, string mode, string match, int count)
        {
            var condition = ConditionExpression.ToCondition(FlowExpression.Parse(expression));

            Assert.Equal(mode, condition["mode"].GetValue<string>());
            Assert.Equal(match, condition["match"].GetValue<string>());
            Assert.Equal(count, condition["rules"].AsArray().Count);

            if (mode == "expression")
            {
                Assert.Equal(expression, condition["expression"].GetValue<string>());
            }
        }

        /// <summary>
        /// Tests that rules are written as an expression with numbers, truth values and quoted
        /// texts, and that a condition without rules always holds.
        /// </summary>
        [Fact]
        public void RulesAreWrittenAsAnExpression()
        {
            var condition = JsonNode.Parse("""
                { "mode": "rules", "match": "any", "rules": [
                    { "left": "object.estimate", "op": "ge", "right": "5" },
                    { "left": "comment.internal", "op": "eq", "right": "true" },
                    { "left": "object.summary", "op": "notcontains", "right": "say \"hi\"" },
                    { "left": "object.priority", "op": "empty" },
                    { "left": "", "op": "eq", "right": "ignored" } ] }
                """);

            Assert.Equal("object.estimate >= 5 or comment.internal = true or not contains(object.summary, \"say \\\"hi\\\"\") or isEmpty(object.priority)", ConditionExpression.ToExpression(condition));
            Assert.Equal("true", ConditionExpression.ToExpression(JsonNode.Parse("""{ "mode": "rules", "rules": [] }""")));
            Assert.Equal("x > 1", ConditionExpression.ToExpression(JsonNode.Parse("""{ "mode": "expression", "expression": " x > 1 " }""")));
        }

        /// <summary>
        /// Tests that a required parameter left empty is a problem naming the step.
        /// </summary>
        [Fact]
        public void MissingParameterNamesTheStep()
        {
            var written = AutomationBlocks.ToFlow("""[{ "type": "action:transition", "fields": { "state": "" } }]""", Action, x => x == "action:transition" ? "Change the state" : x);

            Assert.Contains(written.Problems, x => x.StartsWith("1 Change the state:", StringComparison.Ordinal));
        }

        /// <summary>
        /// Tests that a problem of a line is told as a problem of the step the line came from.
        /// </summary>
        [Fact]
        public void ProblemsOfLinesNameTheirStep()
        {
            var written = AutomationBlocks.ToFlow("""
                [{ "type": "if", "branches": [ { "key": "if", "fields": { "condition": { "mode": "rules", "rules": [] } },
                   "blocks": [ { "type": "action:comment", "fields": { "text": "hi" } } ] } ] }]
                """, Action, x => x);

            Assert.Equal(["1.1 action:comment: unknown thing."], written.Explain(["Line 2: unknown thing."]).ToList());
            Assert.Equal(["unrelated"], written.Explain(["unrelated"]).ToList());
        }

        /// <summary>
        /// Tests that a tree which is no JSON is refused rather than saved as no steps.
        /// </summary>
        [Fact]
        public void UnreadableTreeIsAProblem()
        {
            Assert.NotEmpty(AutomationBlocks.ToFlow("{ not json", Action, x => x).Problems);
        }

        /// <summary>
        /// Tests the way to and from an argument along a pattern.
        /// </summary>
        [Fact]
        public void PatternComposesAndDecomposes()
        {
            var (compose, decompose) = AutomationActionForm.Pattern("{recipients}: {subject} | {text}");
            var values = decompose("assignee : Ticket {{object.key}} | it is: done");

            Assert.Equal("assignee", values["recipients"]);
            Assert.Equal("Ticket {{object.key}}", values["subject"]);
            Assert.Equal("it is: done", values["text"]);
            Assert.Equal("a: b | line one line two", compose(new Dictionary<string, string> { ["recipients"] = "a", ["subject"] = "b", ["text"] = "line one\nline two" }));
            Assert.Null(decompose("no separator here"));
        }
    }
}
