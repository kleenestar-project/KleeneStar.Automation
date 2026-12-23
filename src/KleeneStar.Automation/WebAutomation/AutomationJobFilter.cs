using WebExpress.WebCore.WebMessage;
using WebExpress.WebCore.Internationalization;
using WebExpress.WebApp.WebRestApi;
using KleeneStar.Core.WebControl;
using KleeneStar.Core.WebRestApi;
using KleeneStar.Model.Entities;
using System;
using System.Collections.Generic;
using System.Linq;
using WebExpress.WebCore.WebIcon;
using WebExpress.WebIndex.Queries;
using WebExpress.WebUI.WebControl;
using WebExpress.WebUI.WebIcon;

namespace KleeneStar.Automation.WebAutomation
{
    /// <summary>
    /// The filters the sidebar of the jobs page offers, one per state of a job. The table and the
    /// list narrow by them (<see cref="Apply"/>).
    /// </summary>
    internal static class AutomationJobFilter
    {
        /// <summary>
        /// The prefix of the filter ids; the state follows in lower case.
        /// </summary>
        public const string Prefix = "qf_";

        /// <summary>
        /// Gets the filters, the failed jobs first, as they wait for somebody: the id, the i18n
        /// key, the icon and the colour of the state.
        /// </summary>
        public static IReadOnlyList<(string Id, string Label, IIcon Icon, TypeColorText Color)> Items { get; } =
        [
            Item(AutomationJobState.Failed, new IconTriangleExclamation()),
            Item(AutomationJobState.Pending, new IconHourglassHalf()),
            Item(AutomationJobState.Running, new IconPlay()),
            Item(AutomationJobState.Succeeded, new IconCircleCheck()),
            Item(AutomationJobState.Skipped, new IconForward())
        ];

        /// <summary>
        /// Narrows jobs by the filters a request names.
        /// </summary>
        /// <param name="filters">The ids of the filters.</param>
        /// <param name="query">The query.</param>
        /// <returns>The narrowed query.</returns>
        public static IQuery<AutomationJob> Apply(IEnumerable<string> filters, IQuery<AutomationJob> query)
        {
            var states = (filters ?? [])
                .Where(x => x.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
                .Select(x => Enum.TryParse<AutomationJobState>(x[Prefix.Length..], true, out var state) ? state : (AutomationJobState?)null)
                .Where(x => x is not null)
                .Select(x => x.Value)
                .Distinct()
                .ToList();

            return states.Count == 0 ? query : query.Where(x => states.Contains(x.State));
        }

        /// <summary>
        /// Returns the colour of a state, the same in the sidebar, the table and the list.
        /// </summary>
        /// <param name="state">The state.</param>
        /// <returns>The colour.</returns>
        public static TypeColorText ColorOf(AutomationJobState state)
        {
            return state switch
            {
                AutomationJobState.Failed => TypeColorText.Danger,
                AutomationJobState.Pending => TypeColorText.Warning,
                AutomationJobState.Succeeded => TypeColorText.Success,
                AutomationJobState.Skipped => TypeColorText.Secondary,
                _ => TypeColorText.Primary
            };
        }

        /// <summary>
        /// Returns the icon of a state, the same in the sidebar, the table and the list.
        /// </summary>
        /// <param name="state">The state.</param>
        /// <returns>The icon, or null for an unknown state.</returns>
        public static IIcon IconOf(AutomationJobState state)
        {
            return Items.FirstOrDefault(x => string.Equals(x.Id, Prefix + state, StringComparison.OrdinalIgnoreCase)).Icon;
        }

        /// <summary>
        /// Returns the filter of one state.
        /// </summary>
        private static (string Id, string Label, IIcon Icon, TypeColorText Color) Item(AutomationJobState state, IIcon icon)
        {
            var name = state.ToString().ToLowerInvariant();

            return (Prefix + name, $"kleenestar.automation:automation.job.state.{name}", icon, ColorOf(state));
        }

        /// <summary>
        /// Returns the template that shows the state of a job as a chip in the colour of its filter.
        /// </summary>
        /// <param name="request">The request, for the reader's language.</param>
        /// <returns>The template of the column; its cells carry the state in lower case.</returns>
        public static IRestApiTableColumnTemplate Template(IRequest request)
        {
            return new ValueChipTemplate(Items.Select(x => new ValueChipTemplate.Item
            {
                Id = x.Id[Prefix.Length..],
                Text = I18N.Translate(request, x.Label),
                Color = x.Color.ToString().ToLowerInvariant(),
                Symbol = ChoiceIcon.ClassOf(x.Icon)
            }));
        }
    }
}
