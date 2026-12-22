using KleeneStar.Automation.WebAutomation;
using KleeneStar.Core;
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
    /// The list of the jobs of a workspace, the master of the jobs page's list view: a click
    /// shows the job's log beside the list (<see cref="ListDetailControl"/>).
    /// </summary>
    /// <remarks>
    /// The rows are those of the table (<see cref="JobTable"/>), searched, filtered, sorted and
    /// paged the same way; a caller who may not administer the workspace gets none.
    /// </remarks>
    [Title("kleenestar.automation:automation.job.heading")]
    [Cache]
    public sealed class JobList : RestApiList<AutomationJob>
    {
        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        public JobList()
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
        /// Returns the jobs of the workspace of the request.
        /// </summary>
        /// <param name="context">The database context.</param>
        /// <param name="request">The request naming the workspace.</param>
        /// <returns>The jobs, not materialized.</returns>
        protected override IQueryable<AutomationJob> RetrieveSource(IQueryContext context, IRequest request)
        {
            return AutomationRuleView.Jobs(context as KleeneStarDbContext, AutomationRuleView.Workspace(request));
        }

        /// <summary>
        /// Counts the matching jobs before the page is cut.
        /// </summary>
        /// <param name="query">The filtered query.</param>
        /// <param name="context">The database context.</param>
        /// <param name="request">The request.</param>
        /// <returns>The total.</returns>
        protected override int RetrieveTotal(IQuery<AutomationJob> query, IQueryContext context, IRequest request)
        {
            return query.Apply(RetrieveSource(context, request)).Count();
        }

        /// <summary>
        /// Returns the items of a page, the newest change first unless the reader chose another order.
        /// </summary>
        /// <param name="query">The query.</param>
        /// <param name="context">The database context.</param>
        /// <param name="request">The request.</param>
        /// <returns>The items.</returns>
        protected override IEnumerable<RestApiListItem> RetrieveItems(IQuery<AutomationJob> query, IQueryContext context, IRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.GetParameter("o")?.Value))
            {
                query = query.OrderByDesc(x => x.Updated);
            }

            return base.RetrieveItems(query, context, request);
        }

        /// <summary>
        /// Creates the item of a job: its rule, object and state, showing its log beside the list.
        /// </summary>
        /// <param name="item">The job.</param>
        /// <param name="context">The database context.</param>
        /// <param name="request">The request.</param>
        /// <returns>The item.</returns>
        protected override RestApiListItem CreateListItem(AutomationJob item, IQueryContext context, IRequest request)
        {
            var rule = AutomationHub.AutomationManager.GetRule(item.RuleId)?.Name ?? item.RuleId.ToString();
            var key = CoreHub.ObjectManager.GetObject(item.ObjectId)?.Key ?? "-";

            return new RestApiListItem
            {
                Id = item.Id.ToString(),
                Text = $"{rule} · {key} · {JobTable.StateOf(item, request)}",
                Options = JobTable.Options(item, request).Select(x => x.ToJson()),
                PrimaryAction = new ActionMasterDetail(ListDetailControl.ControlId)
                {
                    Uri = JobTable.UriOf<global::KleeneStar.Automation.WWW.Automation._workspacekey_.Jobs._jobid_.Preview>(item, request),
                    Item = item.Id.ToString()
                }.ToJson()
            };
        }

        /// <summary>
        /// Narrows the jobs by the state the filters name.
        /// </summary>
        /// <param name="filters">The ids of the filters.</param>
        /// <param name="query">The query.</param>
        /// <param name="request">The request.</param>
        /// <returns>The narrowed query.</returns>
        protected override IQuery<AutomationJob> Filter(IEnumerable<string> filters, IQuery<AutomationJob> query, IRequest request)
        {
            return AutomationJobFilter.Apply(filters, query);
        }

        /// <summary>
        /// Narrows the jobs by the text of their error.
        /// </summary>
        /// <param name="search">The search text.</param>
        /// <param name="query">The query.</param>
        /// <param name="request">The request.</param>
        /// <returns>The narrowed query.</returns>
        protected override IQuery<AutomationJob> Filter(string search, IQuery<AutomationJob> query, IRequest request)
        {
            return string.IsNullOrWhiteSpace(search) || search == "null"
                ? query
                : query.WhereContainsIgnoreCase(x => x.LastError, search);
        }
    }
}
