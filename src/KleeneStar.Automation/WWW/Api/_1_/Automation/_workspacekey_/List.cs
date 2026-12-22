using KleeneStar.Automation.WebAutomation;
using KleeneStar.Core.WebControl;
using KleeneStar.Model;
using KleeneStar.Model.Entities;
using System.Collections.Generic;
using System.Linq;
using WebExpress.WebApp.WebRestApi;
using WebExpress.WebCore.WebAttribute;
using WebExpress.WebCore.WebMessage;
using WebExpress.WebIndex.Queries;
using WebExpress.WebIndex.Wql;
using WebExpress.WebUI.WebControl;

namespace KleeneStar.Automation.WWW.Api._1_.Automation._workspacekey_
{
    /// <summary>
    /// The list of the rules a workspace sees, the master of the overview's list view: a click
    /// shows the rule's preview beside the list (<see cref="ListDetailControl"/>).
    /// </summary>
    /// <remarks>
    /// The rows are those of the table (<see cref="Table"/>), searched, sorted and paged the
    /// same way; a caller who may not administer the workspace gets none.
    /// </remarks>
    [Title("kleenestar.automation:automation.manage.title")]
    [Cache]
    public sealed class List : RestApiList<AutomationRule>
    {
        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        public List()
        {
        }

        /// <summary>
        /// Gets the query mode: the query runs in the database.
        /// </summary>
        protected override WqlQueryMode QueryMode => WqlQueryMode.Translatable;

        /// <summary>
        /// Creates the query context.
        /// </summary>
        /// <returns>The database context.</returns>
        protected override IQueryContext CreateContext()
        {
            return ModelHub.CreateDbContext();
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
        /// Returns the items of a page, by name unless the reader chose another order.
        /// </summary>
        /// <param name="query">The query.</param>
        /// <param name="context">The database context.</param>
        /// <param name="request">The request.</param>
        /// <returns>The items.</returns>
        protected override IEnumerable<RestApiListItem> RetrieveItems(IQuery<AutomationRule> query, IQueryContext context, IRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.GetParameter("o")?.Value))
            {
                query = query.OrderByAsc(x => x.Name);
            }

            return base.RetrieveItems(query, context, request);
        }

        /// <summary>
        /// Creates the item of a rule: its name with the icon of its trigger, showing the rule's
        /// page beside the list.
        /// </summary>
        /// <param name="item">The rule.</param>
        /// <param name="context">The database context.</param>
        /// <param name="request">The request.</param>
        /// <returns>The item.</returns>
        protected override RestApiListItem CreateListItem(AutomationRule item, IQueryContext context, IRequest request)
        {
            var workspace = AutomationRuleView.Workspace(request);

            if (workspace is null)
            {
                return null;
            }

            return new RestApiListItem
            {
                Id = item.Id.ToString(),
                Text = item.Name,
                Icon = AutomationRuleView.IconOf(item).Class,
                Options = AutomationRuleView.Options(item, workspace, request).Select(x => x.ToJson()),
                PrimaryAction = new ActionMasterDetail(ListDetailControl.ControlId)
                {
                    Uri = AutomationRuleView.UriOf<global::KleeneStar.Automation.WWW.Automation._workspacekey_.Rules._ruleid_.Preview>(item, request),
                    Item = item.Id.ToString()
                }.ToJson()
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
