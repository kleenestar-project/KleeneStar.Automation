using WebExpress.WebUI.WebIcon;
using KleeneStar.Automation.WebAutomation;
using KleeneStar.Core.WebRestApi;
using KleeneStar.Model;
using KleeneStar.Model.Entities;
using System.Collections.Generic;
using System.Linq;
using WebExpress.WebApp.WebRestApi;
using WebExpress.WebCore.Internationalization;
using WebExpress.WebCore.WebAttribute;
using WebExpress.WebCore.WebMessage;
using WebExpress.WebIndex.Queries;
using WebExpress.WebUI.WebControl;

namespace KleeneStar.Automation.WWW.Api._1_.Automation._workspacekey_
{
    /// <summary>
    /// The table of the rules a workspace sees, its own and the inherited ones, on the
    /// automation overview (<c>/automation/{workspacekey}</c>).
    /// </summary>
    /// <remarks>
    /// Columns: name, trigger, class, state, inheritance and the last change. The search matches
    /// the name, WQL the rule's fields; sort and paging run in the query. A click on an own rule
    /// opens the rule wizard, on an inherited one its page; the menu opens, changes, overrides
    /// and deletes. A caller who may not administer the workspace gets no rows.
    /// </remarks>
    [Title("kleenestar.automation:automation.manage.title")]
    [Cache]
    public sealed class Table : KleeneStarRestApiTable<AutomationRule>
    {
        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        public Table()
        {
        }

        /// <summary>
        /// Creates the query context.
        /// </summary>
        /// <returns>The database context.</returns>
        protected override IQueryContext CreateContext()
        {
            return ModelHub.CreateDbContext();
        }

        /// <summary>
        /// Returns the columns of the table; the name of a column is the property it sorts by.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <returns>The columns.</returns>
        protected override IEnumerable<RestApiTableColumn> RetrieveDefaultColumns(IRequest request)
        {
            yield return new RestApiTableColumn { Id = "name", Name = nameof(AutomationRule.Name), Label = I18N.Translate(request, "kleenestar.automation:automation.rule.name"), Visible = true };
            yield return new RestApiTableColumn { Id = "trigger", Name = nameof(AutomationRule.Trigger), Label = I18N.Translate(request, "kleenestar.automation:automation.rule.trigger"), Visible = true };
            yield return new RestApiTableColumn { Id = "class", Label = I18N.Translate(request, "kleenestar.automation:automation.rule.class"), Visible = true, Template = TableTemplates.Names() };
            yield return new RestApiTableColumn { Id = "state", Name = nameof(AutomationRule.State), Label = I18N.Translate(request, "kleenestar.automation:automation.rule.state"), Visible = true, Template = AutomationRuleFilter.StateTemplate(request) };
            yield return new RestApiTableColumn { Id = "inheritance", Label = I18N.Translate(request, "kleenestar.automation:automation.rule.inheritance"), Visible = true };
            yield return new RestApiTableColumn { Id = "updated", Name = nameof(AutomationRule.Updated), Label = I18N.Translate(request, "kleenestar.automation:automation.rule.updated"), Visible = false, Template = TableTemplates.Moments(request) };
        }

        /// <summary>
        /// Returns the rules the workspace of the request sees.
        /// </summary>
        /// <param name="context">The database context.</param>
        /// <param name="request">The request naming the workspace.</param>
        /// <returns>The rules, not materialized.</returns>
        protected override IQueryable<AutomationRule> RetrieveSource(IQueryContext context, IRequest request)
        {
            return AutomationRuleView.Rules(context as KleeneStarDbContext, AutomationRuleView.Workspace(request));
        }

        /// <summary>
        /// Counts the matching rules before the page is cut.
        /// </summary>
        /// <param name="query">The filtered query.</param>
        /// <param name="context">The database context.</param>
        /// <param name="request">The request.</param>
        /// <returns>The total.</returns>
        protected override int RetrieveTotal(IQuery<AutomationRule> query, IQueryContext context, IRequest request)
        {
            return query.Apply(RetrieveSource(context, request)).Count();
        }

        /// <summary>
        /// Returns the rows of a page, by name unless the reader chose another order.
        /// </summary>
        /// <param name="query">The query.</param>
        /// <param name="context">The database context.</param>
        /// <param name="columns">The columns.</param>
        /// <param name="request">The request.</param>
        /// <returns>The rows.</returns>
        protected override IEnumerable<RestApiTableRow> RetrieveRows(IQuery<AutomationRule> query, IQueryContext context, IEnumerable<RestApiTableColumn> columns, IRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.GetParameter("o")?.Value))
            {
                query = query.OrderByAsc(x => x.Name);
            }

            return base.RetrieveRows(query, context, columns, request);
        }

        /// <summary>
        /// Creates the row of a rule, its cells in the order of the columns.
        /// </summary>
        /// <param name="item">The rule.</param>
        /// <param name="columns">The columns.</param>
        /// <param name="context">The database context.</param>
        /// <param name="request">The request.</param>
        /// <returns>The row.</returns>
        protected override RestApiTableRow CreateRow(AutomationRule item, IEnumerable<RestApiTableColumn> columns, IQueryContext context, IRequest request)
        {
            var workspace = AutomationRuleView.Workspace(request);

            if (workspace is null)
            {
                return null;
            }

            var own = item.WorkspaceId == workspace.Id;
            var page = AutomationRuleView.UriOf<global::KleeneStar.Automation.WWW.Automation._workspacekey_.Rules._ruleid_.Index>(item, request);
            var edit = AutomationRuleView.UriOf<global::KleeneStar.Automation.WWW.Automation._workspacekey_.Rules._ruleid_.Edit>(item, request);
            var cells = new Dictionary<string, RestApiTableCell>
            {
                ["name"] = new() { Content = item.Name },
                ["trigger"] = new() { Content = AutomationRuleView.Trigger(item, request), Icon = AutomationRuleView.IconOf(item).Class },
                ["class"] = new() { Content = AutomationRuleView.Scopes(item, request) },
                ["state"] = new() { Content = item.State.ToString().ToLowerInvariant() },
                ["inheritance"] = new() { Content = AutomationRuleView.Inheritance(item, workspace, request), Icon = KleeneStar.Core.WebControl.ChoiceIcon.ClassOf(KleeneStar.Core.WebControl.ChoiceIcon.Modifier()) },
                ["updated"] = new() { Content = TableTemplates.Moment(item.Updated), Icon = new IconClock().Class }
            };

            return new RestApiTableRow
            {
                Id = item.Id.ToString(),
                Cells = [.. columns.Select(x => cells.GetValueOrDefault(x.Id) ?? new RestApiTableCell())],
                Options = AutomationRuleView.Options(item, workspace, request).Select(x => x.ToJson()),
                Icon = AutomationRuleView.IconOf(item).Class,
                // an own rule opens in the wizard, an inherited one on its page
                PrimaryAction = own ? new ActionModal("modal-form", edit, TypeModalSize.ExtraLarge).ToJson() : null,
                Uri = own ? null : page?.ToString()
            };
        }

        /// <summary>
        /// Narrows the rules by name.
        /// </summary>
        /// <param name="search">The search text.</param>
        /// <param name="query">The query.</param>
        /// <param name="request">The request.</param>
        /// <returns>The narrowed query.</returns>
        protected override IQuery<AutomationRule> Filter(string search, IQuery<AutomationRule> query, IRequest request)
        {
            return string.IsNullOrWhiteSpace(search) || search == "null"
                ? query
                : query.WhereContainsIgnoreCase(x => x.Name, search);
        }

        /// <summary>
        /// Narrows the rules by the filters: active or disabled, own or inherited.
        /// </summary>
        /// <param name="filters">The ids of the filters.</param>
        /// <param name="query">The query.</param>
        /// <param name="request">The request naming the workspace.</param>
        /// <returns>The narrowed query.</returns>
        protected override IQuery<AutomationRule> Filter(IEnumerable<string> filters, IQuery<AutomationRule> query, IRequest request)
        {
            return AutomationRuleFilter.Apply(filters, query, AutomationRuleView.Workspace(request));
        }
    }
}
