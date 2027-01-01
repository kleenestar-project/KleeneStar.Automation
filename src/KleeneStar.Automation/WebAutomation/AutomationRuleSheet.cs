using KleeneStar.Core.WebExpression;
using KleeneStar.Automation.WebAutomation.Editor;
using KleeneStar.Core;
using KleeneStar.Core.WebControl;
using KleeneStar.Core.WebParameter;
using KleeneStar.Core.WebRestApi;
using KleeneStar.Model.Entities;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using WebExpress.WebCore.Internationalization;
using WebExpress.WebCore.WebHtml;
using WebExpress.WebCore.WebIcon;
using WebExpress.WebCore.WebMessage;
using WebExpress.WebUI.WebControl;
using WebExpress.WebUI.WebIcon;
using WebExpress.WebUI.WebPage;

namespace KleeneStar.Automation.WebAutomation
{
    /// <summary>
    /// The read-only display of a rule, each field by its type: the trigger with its icon, the
    /// classes with their pictures, states as coloured chips, an account with its avatar, a
    /// condition as code and the flow as the steps the rule editor shows.
    /// </summary>
    /// <remarks>
    /// The chips and person rows are the core's, as on the detail page of an object. The steps
    /// come from the tree the editor works on (<see cref="AutomationBlocks"/>) and the texts of
    /// its block types (<see cref="AutomationBlockTypes"/>), so both name a step alike; what the
    /// editor keeps as text is text here as well.
    /// </remarks>
    internal static class AutomationRuleSheet
    {
        /// <summary>
        /// Returns the trigger: its icon and name, and what it is narrowed to.
        /// </summary>
        /// <param name="rule">The rule.</param>
        /// <param name="request">The request, for the reader's language.</param>
        /// <returns>The control.</returns>
        public static IControl Trigger(AutomationRule rule, IRequest request)
        {
            var label = I18N.Translate(request, AutomationHub.AutomationTriggerManager.Get(rule.Trigger)?.Label ?? rule.Trigger);
            var line = Line(Icon(AutomationRuleView.IconOf(rule)), new HtmlElementTextSemanticsSpan(new HtmlText(label)));

            if (!string.IsNullOrWhiteSpace(rule.TriggerParameter))
            {
                line.Add(Chip(rule.TriggerParameter, "tag"));
            }

            return new ControlNode(line);
        }

        /// <summary>
        /// Returns the classes the rule covers, each a link with the picture of the class.
        /// </summary>
        /// <param name="rule">The rule.</param>
        /// <param name="request">The request, for the reader's language.</param>
        /// <returns>The control.</returns>
        public static IControl Classes(AutomationRule rule, IRequest request)
        {
            if (rule.ClassIds is not { Count: > 0 } classIds)
            {
                return new ControlNode(Line(Icon(new IconClass()), Muted(I18N.Translate(request, "kleenestar.automation:automation.rule.class.all"))));
            }

            var line = Line();

            foreach (var classId in classIds)
            {
                var @class = CoreHub.ClassManager.GetClass(classId);

                if (@class is null)
                {
                    line.Add(Chip(classId.ToString(), "tag"));
                    continue;
                }

                var chip = Chip(@class.Name, "tag", Picture(@class.Icon) ?? Icon(new IconClass()));
                var uri = CoreHub.GetUri<global::KleeneStar.Core.WWW.Class._classid_.Index>()?.BindParameters(new ClassIdParameter(@class.Id))?.ToString();

                line.Add(uri is null ? chip : new HtmlElementTextSemanticsA(chip) { Href = uri, Class = "wx-link" });
            }

            return new ControlNode(line);
        }

        /// <summary>
        /// Returns a condition as code.
        /// </summary>
        /// <param name="condition">The WQL condition.</param>
        /// <returns>The control.</returns>
        public static IControl Condition(string condition)
        {
            return new ControlNode(Code(condition));
        }

        /// <summary>
        /// Returns the state of the rule as a coloured chip.
        /// </summary>
        /// <param name="rule">The rule.</param>
        /// <param name="request">The request, for the reader's language.</param>
        /// <returns>The control.</returns>
        public static IControl State(AutomationRule rule, IRequest request)
        {
            return new ControlNode(Chip(AutomationRuleView.State(rule, request), rule.State == AutomationRuleState.Active ? "success" : "danger", Icon(ChoiceIcon.Of(rule.State))));
        }

        /// <summary>
        /// Returns the state of a job as a chip in the colour the jobs page gives it.
        /// </summary>
        /// <param name="job">The job.</param>
        /// <param name="request">The request, for the reader's language.</param>
        /// <returns>The control.</returns>
        public static IControl State(AutomationJob job, IRequest request)
        {
            var text = I18N.Translate(request, $"kleenestar.automation:automation.job.state.{job.State.ToString().ToLowerInvariant()}");

            return new ControlNode(Chip(text, AutomationJobFilter.ColorOf(job.State).ToString().ToLowerInvariant(), Icon(AutomationJobFilter.IconOf(job.State))));
        }

        /// <summary>
        /// Returns how the rule is inherited, a chip per statement: how far it reaches or where it
        /// comes from, whether it acts here, is sealed and what it overrides.
        /// </summary>
        /// <param name="rule">The rule.</param>
        /// <param name="workspace">The workspace the rule is seen from.</param>
        /// <param name="request">The request, for the reader's language.</param>
        /// <returns>The control.</returns>
        public static IControl Inheritance(AutomationRule rule, Workspace workspace, IRequest request)
        {
            string Translate(string key) => I18N.Translate(request, $"kleenestar.automation:automation.rule.{key}");

            var line = Line();

            if (rule.WorkspaceId != workspace.Id)
            {
                var from = CoreHub.WorkspaceManager.GetWorkspace(rule.WorkspaceId);
                var acts = AutomationInheritance.ActsIn(rule, workspace);
                var active = rule.State == AutomationRuleState.Active;

                line.Add(Chip(string.Format(Translate("inherited.by"), from?.Name ?? string.Empty), "tag", Picture(from?.Icon) ?? Icon(new IconInheritance())));
                line.Add(Chip(Translate(!acts ? "inherited.replaced" : active ? "inherited.acts" : "state.disabled"), acts && active ? "success" : "secondary", Icon(ChoiceIcon.State(acts && active ? "active" : "disabled"))));
            }
            else
            {
                line.Add(Chip(Translate($"modifier.{rule.AccessModifier.ToString().ToLowerInvariant()}"), "tag", Icon(ChoiceIcon.Modifier())));
            }

            if (rule.Sealed)
            {
                line.Add(Chip(Translate("sealed"), "tag", Icon(new IconLock())));
            }

            if (rule.WorkspaceId == workspace.Id && rule.InheritedId is Guid baseId)
            {
                var replaced = AutomationHub.AutomationManager.GetRule(baseId);
                var chip = Chip(string.Format(Translate("overrides"), replaced?.Name ?? baseId.ToString()), "tag", Icon(new IconCodeBranch()));
                var uri = replaced is null ? null : AutomationRuleView.UriOf<global::KleeneStar.Automation.WWW.Automation._workspacekey_.Rules._ruleid_.Index>(replaced, request)?.ToString();

                line.Add(uri is null ? chip : new HtmlElementTextSemanticsA(chip) { Href = uri, Class = "wx-link" });
            }

            return new ControlNode(line);
        }

        /// <summary>
        /// Returns the account the rule acts as, with its avatar.
        /// </summary>
        /// <param name="rule">The rule.</param>
        /// <param name="request">The request, for the reader's language.</param>
        /// <returns>The control.</returns>
        public static IControl RunAs(AutomationRule rule, IRequest request)
        {
            var identity = rule.RunAsId is Guid runAsId ? CoreHub.IdentityManager.GetIdentity(runAsId) : null;

            return identity is null
                ? new ControlNode(Line(Icon(new IconUser()), Muted(I18N.Translate(request, "kleenestar.automation:automation.wizard.settings.runas.placeholder"))))
                : new ObjectPersonRow("automation-rule-runas")
                {
                    Name = string.IsNullOrWhiteSpace(identity.Name) ? identity.UserName : identity.Name,
                    Image = ObjectBoardProjection.AvatarImage(identity)
                };
        }

        /// <summary>
        /// Returns a moment in the reader's format.
        /// </summary>
        /// <param name="moment">The moment, in UTC.</param>
        /// <param name="request">The request, for the reader's culture.</param>
        /// <returns>The control.</returns>
        public static IControl Moment(DateTime moment, IRequest request)
        {
            var time = new HtmlElementTextSemanticsTime(new HtmlText(moment.ToLocalTime().ToString("g", request.Culture)));

            time.AddUserAttribute("datetime", DateTime.SpecifyKind(moment, DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));

            return new ControlNode(Line(Icon(new IconClock()), time));
        }

        /// <summary>
        /// Returns what became of a job: its state, how often it was tried and when it changed.
        /// </summary>
        /// <param name="job">The job.</param>
        /// <param name="request">The request, for the reader's language and culture.</param>
        /// <returns>The control.</returns>
        public static IControl Summary(AutomationJob job, IRequest request)
        {
            var attempts = $"{I18N.Translate(request, "kleenestar.automation:automation.job.attempts")}: {job.Attempts.ToString(CultureInfo.InvariantCulture)}";
            var line = Line(State(job, request).Render(null, null), Muted(attempts), Moment(job.Updated, request).Render(null, null));

            // the line stands above the table of the steps
            line.Class = Css.Concatenate(line.Class, "mb-3");

            return new ControlNode(line, "automation-job-summary");
        }

        /// <summary>
        /// Returns the steps of the rule in the order they run, the steps of a decision or a loop
        /// indented beneath it.
        /// </summary>
        /// <param name="rule">The rule.</param>
        /// <param name="workspace">The workspace the rule is seen from.</param>
        /// <param name="request">The request, for the reader's language.</param>
        /// <returns>The control.</returns>
        public static IControl Steps(AutomationRule rule, Workspace workspace, IRequest request)
        {
            string Translate(string key) => string.IsNullOrEmpty(key) ? string.Empty : I18N.Translate(request, key);

            var types = AutomationBlockTypes.Types(new AutomationFormContext
            {
                Workspace = workspace,
                Classes = [.. (rule.ClassIds ?? []).Select(x => CoreHub.ClassManager.GetClass(x)).Where(x => x is not null)],
                Translate = Translate
            }).ToDictionary(x => x.Key, StringComparer.OrdinalIgnoreCase);
            var tree = JsonNode.Parse(AutomationBlocks.ToTree(rule.Actions, AutomationHub.AutomationActionManager.Get)) as JsonArray;

            return new ControlNode(Steps(tree, types, Translate), "automation-rule-steps");
        }

        /// <summary>
        /// Returns a list of steps.
        /// </summary>
        private static HtmlElementTextContentOl Steps(JsonArray blocks, IReadOnlyDictionary<string, ControlFormItemInputBlockType> types, Func<string, string> translate)
        {
            var list = new HtmlElementTextContentOl() { Class = "list-unstyled mb-0" };

            foreach (var block in (blocks ?? []).OfType<JsonObject>())
            {
                var type = types.GetValueOrDefault(block["type"]?.ToString() ?? string.Empty);
                var item = new HtmlElementTextContentLi() { Class = "border rounded p-2 mb-2" };
                var label = new HtmlElementTextSemanticsSpan(new HtmlText(type is null ? block["type"]?.ToString() : translate(type.Label))) { Class = "fw-semibold" };

                item.Add(Line(Icon(type?.Icon ?? new IconBolt()), label));
                Fields(item, type?.Fields, block["fields"] as JsonObject, translate);

                foreach (var branch in (block["branches"] as JsonArray ?? []).OfType<JsonObject>())
                {
                    var branchType = type?.Branches.FirstOrDefault(x => x.Key == branch["key"]?.ToString());
                    var body = new HtmlElementTextContentDiv() { Class = "border-start ps-3 ms-2 mt-2" };

                    body.Add(new HtmlElementTextContentDiv(new HtmlText(translate(branchType?.Label))) { Class = "text-muted small" });
                    Fields(body, branchType?.Fields, branch["fields"] as JsonObject, translate);
                    body.Add(Steps(branch["blocks"] as JsonArray, types, translate));
                    item.Add(body);
                }

                list.Add(item);
            }

            return list;
        }

        /// <summary>
        /// Adds the filled fields of a step, each by its kind.
        /// </summary>
        private static void Fields(HtmlElement parent, IEnumerable<ControlFormItemInputBlockField> fields, JsonObject values, Func<string, string> translate)
        {
            foreach (var field in fields ?? [])
            {
                var value = values?[field.Name];
                var text = field.Kind == TypeBlockField.Condition ? ConditionExpression.ToExpression(value) : value?.ToString();

                if (string.IsNullOrWhiteSpace(text))
                {
                    continue;
                }

                IHtmlNode content = field.Kind switch
                {
                    TypeBlockField.Condition => Code(text),
                    TypeBlockField.Multiline => new HtmlElementTextContentDiv(new HtmlText(text)) { Class = "ks-field-multiline" },
                    TypeBlockField.Select => Chip(field.Options.FirstOrDefault(x => string.Equals(x.Value, text, StringComparison.OrdinalIgnoreCase))?.Text is { Length: > 0 } option ? translate(option) : text, "tag"),
                    TypeBlockField.Switch => Chip(translate(bool.TryParse(text, out var on) && on ? "kleenestar.automation:automation.rule.yes" : "kleenestar.automation:automation.rule.no"), on ? "success" : "secondary"),
                    _ => new HtmlElementTextSemanticsSpan(new HtmlText(text))
                };

                parent.Add(Line(new HtmlElementTextSemanticsSpan(new HtmlText(translate(field.Label))) { Class = "text-muted small" }, content));
            }
        }

        /// <summary>
        /// Returns a row of nodes that wraps.
        /// </summary>
        private static HtmlElementTextContentDiv Line(params IHtmlNode[] nodes)
        {
            return new HtmlElementTextContentDiv(nodes) { Class = "d-flex flex-wrap align-items-center gap-2" };
        }

        /// <summary>
        /// Returns a chip of the core's object sheet, a picture or an icon before its text.
        /// </summary>
        private static HtmlElementTextSemanticsSpan Chip(string text, string tone, IHtmlNode symbol = null)
        {
            var chip = new HtmlElementTextSemanticsSpan() { Class = $"ks-field-chip ks-field-chip-{tone}" };

            // the core's sheet names no tone for these two
            if (tone is "danger" or "warning")
            {
                chip.AddUserAttribute("style", tone == "danger" ? "--ks-chip-color:var(--wx-danger)" : "--ks-chip-color:var(--wx-warning-text-emphasis)");
            }

            if (symbol is not null)
            {
                chip.Add(symbol);
            }

            chip.Add(new HtmlText(text));

            return chip;
        }

        /// <summary>
        /// Returns a text as code.
        /// </summary>
        private static HtmlElementTextSemanticsCode Code(string text)
        {
            return new HtmlElementTextSemanticsCode(new HtmlText(text));
        }

        /// <summary>
        /// Returns a text that says a value is absent.
        /// </summary>
        private static HtmlElementTextSemanticsSpan Muted(string text)
        {
            return new HtmlElementTextSemanticsSpan(new HtmlText(text)) { Class = "text-muted" };
        }

        /// <summary>
        /// Returns an icon that decorates the text beside it.
        /// </summary>
        private static IHtmlNode Icon(IIcon icon)
        {
            var node = new HtmlElementTextSemanticsI() { Class = (icon as Icon)?.Class };

            node.AddUserAttribute("aria-hidden", "true");

            return node;
        }

        /// <summary>
        /// Returns the picture of a class or workspace, or <see langword="null"/> without one.
        /// </summary>
        private static IHtmlNode Picture(ImageIcon picture)
        {
            var uri = picture?.Uri?.ToString();

            return string.IsNullOrWhiteSpace(uri) ? null : new HtmlElementMultimediaImg() { Src = uri, Alt = string.Empty, Width = 16, Height = 16 };
        }
    }
}
