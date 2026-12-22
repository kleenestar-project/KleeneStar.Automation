using KleeneStar.Automation.WebAutomation;
using KleeneStar.Automation.WebParameter;
using KleeneStar.Core;
using KleeneStar.Core.WebParameter;
using KleeneStar.Core.WebRestApi;
using KleeneStar.Model;
using KleeneStar.Model.Entities;
using System.Collections.Generic;
using System.Linq;
using WebExpress.WebApp.WebRestApi;
using WebExpress.WebCore.Internationalization;
using WebExpress.WebCore.WebAttribute;
using WebExpress.WebCore.WebMessage;
using WebExpress.WebCore.WebUri;
using WebExpress.WebIndex.Queries;
using WebExpress.WebUI.WebControl;
using WebExpress.WebUI.WebIcon;

namespace KleeneStar.Automation.WWW.Api._1_.Automation._workspacekey_
{
    /// <summary>
    /// The table of the jobs of a workspace on the jobs page (<c>/automation/{workspacekey}/jobs</c>).
    /// </summary>
    /// <remarks>
    /// Columns: rule, object, state, attempts, last change and error. The newest change comes
    /// first unless the reader sorts otherwise; the filters narrow by state
    /// (<see cref="AutomationJobFilter"/>). A click opens the job's log; the menu runs a failed job
    /// again. A job names its object only where the caller may read it. A caller who may not
    /// administer the workspace gets no rows.
    /// </remarks>
    [Title("kleenestar.automation:automation.job.heading")]
    [Cache]
    public sealed class JobTable : KleeneStarRestApiTable<AutomationJob>
    {
        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        public JobTable()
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
            yield return new RestApiTableColumn { Id = "rule", Label = I18N.Translate(request, "kleenestar.automation:automation.job.rule"), Visible = true };
            yield return new RestApiTableColumn { Id = "object", Label = I18N.Translate(request, "kleenestar.automation:automation.job.object"), Visible = true, Template = new RestApiTableColumnTemplateCode() };
            yield return new RestApiTableColumn { Id = "state", Name = nameof(AutomationJob.State), Label = I18N.Translate(request, "kleenestar.automation:automation.job.state.label"), Visible = true, Template = AutomationJobFilter.Template(request) };
            yield return new RestApiTableColumn { Id = "attempts", Name = nameof(AutomationJob.Attempts), Label = I18N.Translate(request, "kleenestar.automation:automation.job.attempts"), Visible = true, Template = new RestApiTableColumnTemplateNumeric() };
            yield return new RestApiTableColumn { Id = "updated", Name = nameof(AutomationJob.Updated), Label = I18N.Translate(request, "kleenestar.automation:automation.job.updated"), Visible = true, Template = TableTemplates.Moments(request) };
            yield return new RestApiTableColumn { Id = "error", Label = I18N.Translate(request, "kleenestar.automation:automation.job.error"), Visible = true };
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
        /// Returns the rows of a page, the newest change first unless the reader chose another order.
        /// </summary>
        /// <param name="query">The query.</param>
        /// <param name="context">The database context.</param>
        /// <param name="columns">The columns.</param>
        /// <param name="request">The request.</param>
        /// <returns>The rows.</returns>
        protected override IEnumerable<RestApiTableRow> RetrieveRows(IQuery<AutomationJob> query, IQueryContext context, IEnumerable<RestApiTableColumn> columns, IRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.GetParameter("o")?.Value))
            {
                query = query.OrderByDesc(x => x.Updated);
            }

            return base.RetrieveRows(query, context, columns, request);
        }

        /// <summary>
        /// Creates the row of a job, its cells in the order of the columns.
        /// </summary>
        /// <param name="item">The job.</param>
        /// <param name="columns">The columns.</param>
        /// <param name="context">The database context.</param>
        /// <param name="request">The request.</param>
        /// <returns>The row.</returns>
        protected override RestApiTableRow CreateRow(AutomationJob item, IEnumerable<RestApiTableColumn> columns, IQueryContext context, IRequest request)
        {
            var cells = new Dictionary<string, RestApiTableCell>
            {
                ["rule"] = new() { Content = AutomationHub.AutomationManager.GetRule(item.RuleId)?.Name ?? item.RuleId.ToString() },
                ["object"] = new() { Content = CoreHub.ObjectManager.GetObject(item.ObjectId)?.Key ?? "-" },
                ["state"] = new() { Content = item.State.ToString().ToLowerInvariant() },
                ["attempts"] = new() { Content = item.Attempts },
                ["updated"] = new() { Content = TableTemplates.Moment(item.Updated), Icon = new IconClock().Class },
                ["error"] = new() { Content = item.LastError ?? string.Empty }
            };

            return new RestApiTableRow
            {
                Id = item.Id.ToString(),
                Cells = [.. columns.Select(x => cells.GetValueOrDefault(x.Id) ?? new RestApiTableCell())],
                Options = Options(item, request).Select(x => x.ToJson()),
                Uri = UriOf<global::KleeneStar.Automation.WWW.Automation._workspacekey_.Jobs._jobid_.Index>(item, request)?.ToString()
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

        /// <summary>
        /// Returns the label of a job's state.
        /// </summary>
        /// <param name="job">The job.</param>
        /// <param name="request">The request, for the reader's language.</param>
        /// <returns>The label.</returns>
        internal static string StateOf(AutomationJob job, IRequest request)
        {
            return I18N.Translate(request, $"kleenestar.automation:automation.job.state.{job.State.ToString().ToLowerInvariant()}");
        }

        /// <summary>
        /// Returns the address of a page of a job, bound to the workspace of the request.
        /// </summary>
        /// <typeparam name="TPage">The page.</typeparam>
        /// <param name="job">The job.</param>
        /// <param name="request">The request naming the workspace.</param>
        /// <returns>The address.</returns>
        internal static IUri UriOf<TPage>(AutomationJob job, IRequest request)
            where TPage : WebExpress.WebCore.WebEndpoint.IEndpoint
        {
            return CoreHub.GetUri<TPage>()?
                .BindParameters(request.GetParameter<WorkspaceKeyParameter>())?
                .BindParameters(new JobIdParameter(job.Id));
        }

        /// <summary>
        /// Returns the menu of a job: its log, and for a failed one the way to run it again.
        /// </summary>
        /// <param name="job">The job.</param>
        /// <param name="request">The request.</param>
        /// <returns>The entries.</returns>
        internal static IEnumerable<RestApiOption> Options(AutomationJob job, IRequest request)
        {
            yield return new RestApiOptionHeader(request)
            {
                Text = "webexpress.webapp:header.setting.label"
            };

            yield return new RestApiOptionCustom(request)
            {
                Text = I18N.Translate(request, "kleenestar.automation:automation.job.log"),
                Icon = new IconListCheck(),
                Uri = UriOf<global::KleeneStar.Automation.WWW.Automation._workspacekey_.Jobs._jobid_.Index>(job, request)
            };

            if (job.State == AutomationJobState.Failed)
            {
                yield return new RestApiOptionCustom(request)
                {
                    Text = I18N.Translate(request, "kleenestar.automation:automation.job.retry"),
                    Icon = new IconClockRotateLeft(),
                    PrimaryAction = new ActionModal("modal-form", UriOf<global::KleeneStar.Automation.WWW.Automation._workspacekey_.Jobs._jobid_.Retry>(job, request), TypeModalSize.Small)
                };
            }
        }
    }
}
