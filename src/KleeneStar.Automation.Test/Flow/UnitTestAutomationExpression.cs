using KleeneStar.Automation.WebAutomation.Flow;

namespace KleeneStar.Automation.Test.Flow
{
    /// <summary>
    /// Tests the expression language of the flows: literals, operators, functions, members of
    /// maps and lists, templates, and the problems found before a flow runs.
    /// </summary>
    public class UnitTestAutomationExpression
    {
        /// <summary>
        /// Evaluates an expression against a few variables.
        /// </summary>
        /// <param name="text">The expression.</param>
        /// <returns>The value.</returns>
        private static object Evaluate(string text)
        {
            var changes = new AutomationMap { ["Priority"] = new AutomationMap { ["from"] = "Low", ["to"] = "High" } };
            var variables = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
            {
                ["changes"] = changes,
                ["names"] = new List<object> { "b", "a", "b" },
                ["estimate"] = "8"
            };

            return AutomationExpression.Parse(text).Evaluate(new AutomationEvaluation(name => variables.TryGetValue(name, out var value) ? (true, value) : (false, null)));
        }

        /// <summary>
        /// Operators keep their precedence; numbers stay numbers, texts join.
        /// </summary>
        /// <param name="text">The expression.</param>
        /// <param name="expected">What it prints as.</param>
        [Theory]
        [InlineData("1 + 2 * 3", "7")]
        [InlineData("(1 + 2) * 3", "9")]
        [InlineData("10 / 4", "2.5")]
        [InlineData("\"KS-\" + 12", "KS-12")]
        [InlineData("-3 + 1", "-2")]
        [InlineData("estimate > 5", "true")]
        [InlineData("estimate * 2", "16")]
        [InlineData("\"High\" = 'high'", "true")]
        [InlineData("not (1 > 2) and true", "true")]
        [InlineData("null ?? 'fallback'", "fallback")]
        [InlineData("'' = null", "true")]
        [InlineData("changes.Priority.to", "High")]
        [InlineData("changes[\"priority\"].from", "Low")]
        [InlineData("changes.Status.to ?? 'none'", "none")]
        [InlineData("names.size", "3")]
        [InlineData("size(distinct(names))", "2")]
        [InlineData("names[0]", "b")]
        [InlineData("names[-1]", "b")]
        [InlineData("join(names, '/')", "b/a/b")]
        [InlineData("upper('mail').length", "4")]
        [InlineData("'Mail server'.upper()", "MAIL SERVER")]
        [InlineData("contains(names, 'A')", "true")]
        [InlineData("iif(estimate >= 8, 'big', 'small')", "big")]
        [InlineData("round(10 / 3, 2)", "3.33")]
        [InlineData("format(addDays(date('2026-12-21'), 3), 'yyyy-MM-dd')", "2026-12-24")]
        [InlineData("format(addWorkdays(date('2026-12-25'), 1), 'yyyy-MM-dd')", "2026-12-28")]
        [InlineData("daysBetween(date('2026-12-01'), date('2026-12-21'))", "20")]
        [InlineData("regex('INC-123', '^inc-[0-9]+$')", "true")]
        [InlineData("split('a, b,,c', ',').size", "3")]
        public void Evaluate_ComputesTheValue(string text, string expected)
        {
            Assert.Equal(expected, AutomationValues.ToText(Evaluate(text)));
        }

        /// <summary>
        /// A text that is no expression is refused with the position of the problem.
        /// </summary>
        /// <param name="text">The text.</param>
        [Theory]
        [InlineData("1 +")]
        [InlineData("'open")]
        [InlineData("(1 + 2")]
        [InlineData("a b")]
        [InlineData("x.")]
        [InlineData("1 # 2")]
        public void Parse_RefusesWhatIsNoExpression(string text)
        {
            Assert.Throws<AutomationSyntaxException>(() => AutomationExpression.Parse(text));
        }

        /// <summary>
        /// A template prints its texts and computes its expressions; a text without braces
        /// stays as written.
        /// </summary>
        [Fact]
        public void Template_ComputesItsValues()
        {
            var template = AutomationTemplate.Parse("Raised from {{changes.Priority.from}} to {{upper(changes.Priority.to)}}.");
            var changes = new AutomationMap { ["Priority"] = new AutomationMap { ["from"] = "Low", ["to"] = "High" } };
            var evaluation = new AutomationEvaluation(name => name == "changes" ? (true, changes) : (false, null));

            Assert.True(template.IsComputed);
            Assert.Equal("Raised from Low to HIGH.", template.Render(evaluation));
            Assert.False(AutomationTemplate.Parse("plain text").IsComputed);
            Assert.Throws<AutomationSyntaxException>(() => AutomationTemplate.Parse("open {{ end"));
        }

        /// <summary>
        /// Checking finds unknown names and functions and functions called with the wrong
        /// number of arguments; declared variables and the roots are known.
        /// </summary>
        [Fact]
        public void Check_FindsUnknownNamesAndFunctions()
        {
            var check = new AutomationCheck();

            check.Declare("count");

            Assert.Empty(AutomationExpression.Parse("object.summary = trigger.key and count > 1 and now > today").Check(check));
            Assert.Contains("unknown name 'nobody'.", AutomationExpression.Parse("nobody = 1").Check(check));
            Assert.Contains("unknown function 'shout'.", AutomationExpression.Parse("shout('x')").Check(check));
            Assert.Single(AutomationExpression.Parse("upper('a', 'b')").Check(check));
        }

        /// <summary>
        /// A computation that visits too many nodes is stopped.
        /// </summary>
        [Fact]
        public void Evaluate_StopsARunawayComputation()
        {
            var huge = Enumerable.Range(0, 20_000).Cast<object>().ToList();
            var evaluation = new AutomationEvaluation(name => name == "huge" ? (true, huge) : (false, null));

            Assert.Throws<InvalidOperationException>(() => AutomationExpression.Parse("huge.key").Evaluate(evaluation));
        }
    }
}
