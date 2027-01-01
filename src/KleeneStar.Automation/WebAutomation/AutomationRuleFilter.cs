using WebExpress.WebCore.WebMessage;
using WebExpress.WebCore.Internationalization;
using WebExpress.WebApp.WebRestApi;
using KleeneStar.Model.Entities;
using System;
using System.Collections.Generic;
using System.Linq;
using WebExpress.WebCore.WebIcon;
using WebExpress.WebIndex.Queries;
using WebExpress.WebUI.WebControl;
using KleeneStar.Core.WebControl;
using KleeneStar.Core.WebRestApi;
using WebExpress.WebUI.WebIcon;

namespace KleeneStar.Automation.WebAutomation
{
    /// <summary>
    /// The filters the sidebar of the automation overview offers for the rules: own, inherited,
    /// active and disabled. The table and the list narrow by them (<see cref="Apply"/>).
    /// </summary>
    internal static class AutomationRuleFilter
    {
        /// <summary>
        /// The filter keeping the active rules.
        /// </summary>
        public const string Active = "qf_active";

        /// <summary>
        /// The filter keeping the disabled rules.
        /// </summary>
        public const string Disabled = "qf_disabled";

        /// <summary>
        /// The filter keeping the rules of the workspace itself.
        /// </summary>
        public const string Own = "qf_own";

        /// <summary>
        /// The filter keeping the rules the workspace inherits.
        /// </summary>
        public const string Inherited = "qf_inherited";

        /// <summary>
        /// Gets the filters in the order they are offered: the id, the i18n key, the icon and
        /// the colour, which is the one the state has in the table.
        /// </summary>
        public static IReadOnlyList<(string Id, string Label, IIcon Icon, TypeColorText Color)> Items { get; } =
        [
            (Own, "kleenestar.automation:automation.rule.own", new IconUser(), TypeColorText.Default),
            (Inherited, "kleenestar.automation:automation.rule.inherited.heading", new IconInheritance(), TypeColorText.Default),
            (Active, "kleenestar.automation:automation.rule.state.active", new IconCircleCheck(), TypeColorText.Success),
            (Disabled, "kleenestar.automation:automation.rule.state.disabled", new IconCirclePause(), TypeColorText.Danger)
        ];

        /// <summary>
        /// Narrows rules by the filters a request names.
        /// </summary>
        /// <param name="filters">The ids of the filters.</param>
        /// <param name="query">The query.</param>
        /// <param name="workspace">The workspace the rules are seen from, or <see langword="null"/>.</param>
        /// <returns>The narrowed query.</returns>
        public static IQuery<AutomationRule> Apply(IEnumerable<string> filters, IQuery<AutomationRule> query, Workspace workspace)
        {
            var set = new HashSet<string>(filters ?? [], StringComparer.OrdinalIgnoreCase);
            var id = workspace?.Id ?? Guid.Empty;

            if (set.Contains(Active))
            {
                query = query.Where(x => x.State == AutomationRuleState.Active);
            }

            if (set.Contains(Disabled))
            {
                query = query.Where(x => x.State == AutomationRuleState.Disabled);
            }

            if (set.Contains(Own))
            {
                query = query.Where(x => x.WorkspaceId == id);
            }

            if (set.Contains(Inherited))
            {
                query = query.Where(x => x.WorkspaceId != id);
            }

            return query;
        }

        /// <summary>
        /// Returns the template that shows the state of a rule as a chip.
        /// </summary>
        /// <param name="request">The request, for the reader's language.</param>
        /// <returns>The template of the column; its cells carry the state in lower case.</returns>
        public static IRestApiTableColumnTemplate StateTemplate(IRequest request)
        {
            return new ValueChipTemplate
            (
                [
                    new() { Id = "active", Text = I18N.Translate(request, "kleenestar.automation:automation.rule.state.active"), Color = "success", Symbol = ChoiceIcon.ClassOf(ChoiceIcon.State("active")) },
                    new() { Id = "disabled", Text = I18N.Translate(request, "kleenestar.automation:automation.rule.state.disabled"), Color = "danger", Symbol = ChoiceIcon.ClassOf(ChoiceIcon.State("disabled")) }
                ]
            );
        }
    }
}
