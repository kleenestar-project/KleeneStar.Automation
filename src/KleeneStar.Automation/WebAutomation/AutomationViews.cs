using KleeneStar.Core;
using KleeneStar.Core.WebControl;
using KleeneStar.Core.WebParameter;
using KleeneStar.Model.Entities;
using WebExpress.WebApp.WebControl;
using WebExpress.WebApp.WebData;
using WebExpress.WebApp.WebMessageQueue;
using WebExpress.WebCore.Internationalization;
using WebExpress.WebCore.WebEndpoint;
using WebExpress.WebCore.WebPage;
using WebExpress.WebUI.WebControl;
using WebExpress.WebUI.WebIcon;
using WebExpress.WebUI.WebPage;

namespace KleeneStar.Automation.WebAutomation
{
    /// <summary>
    /// The views of the automation pages, laid out as the object pages are: the search above,
    /// a table and a list with a detail beside it to switch between, the
    /// pager below.
    /// </summary>
    /// <remarks>
    /// The filters stand in the sidebar (<see cref="WebFragment.AutomationSidebarFilterFragment"/>).
    /// The parts know nothing of each other: table and list follow the search, the filters
    /// and the pager through their bindings (<see cref="BindSearch"/>, <see cref="BindQuickbar"/>,
    /// <see cref="BindPaging"/>), and every part loads through its own endpoint, bound to the
    /// workspace of the page.
    /// </remarks>
    internal static class AutomationViews
    {
        /// <summary>
        /// Returns the tabs of the automation: the rules and the jobs, the latter saying how many
        /// failed and wait for somebody.
        /// </summary>
        /// <remarks>
        /// Each tab is a page of its own, so it keeps its address and loads only its own view.
        /// </remarks>
        /// <param name="renderContext">The context of the page.</param>
        /// <param name="workspace">The workspace.</param>
        /// <param name="jobs">Whether the page shows the jobs rather than the rules.</param>
        /// <returns>The tabs.</returns>
        public static ControlNavigation Tabs(IRenderContext renderContext, Workspace workspace, bool jobs)
        {
            var keyParameter = renderContext.Request.GetParameter<WorkspaceKeyParameter>();
            var rulesUri = CoreHub.GetUri<global::KleeneStar.Automation.WWW.Automation._workspacekey_.Index>()?.BindParameters(keyParameter);
            var jobsUri = CoreHub.GetUri<global::KleeneStar.Automation.WWW.Automation._workspacekey_.Jobs.Index>()?.BindParameters(keyParameter);
            var failed = AutomationHub.AutomationManager.GetJobs(workspace.Id, AutomationJobState.Failed, 100).Count;
            var jobsLabel = failed == 0
                ? I18N.Translate(renderContext, "kleenestar.automation:automation.job.heading")
                : string.Format(I18N.Translate(renderContext, "kleenestar.automation:automation.job.heading.failed"), failed);

            return new ControlNavigation
            (
                "automation-tabs",
                new ControlNavigationItemLink("automation-tab-rules")
                {
                    Text = _ => "kleenestar.automation:automation.rule.heading",
                    Icon = _ => new IconBolt(),
                    Uri = _ => rulesUri,
                    Active = _ => jobs ? TypeActive.None : TypeActive.Active
                },
                new ControlNavigationItemLink("automation-tab-jobs")
                {
                    Text = _ => jobsLabel,
                    Icon = _ => failed == 0 ? new IconListCheck() : new IconTriangleExclamation(),
                    Uri = _ => jobsUri,
                    Active = _ => jobs ? TypeActive.Active : TypeActive.None
                }
            )
            {
                Layout = _ => TypeLayoutTab.Underline,
                // without a role the page indents the entries as a list in running text
                Role = _ => "list",
                Margin = _ => new PropertySpacingMargin(PropertySpacing.Space.Two, PropertySpacing.Space.None)
            };
        }

        /// <summary>
        /// Returns the view of the rules a workspace sees.
        /// </summary>
        /// <returns>The view.</returns>
        public static ControlView Rules()
        {
            return Build<
                global::KleeneStar.Automation.WWW.Api._1_.Automation._workspacekey_.Wql,
                global::KleeneStar.Automation.WWW.Api._1_.Automation._workspacekey_.Table,
                global::KleeneStar.Automation.WWW.Api._1_.Automation._workspacekey_.List>
            (
                "automation-rules",
                AutomationRuleView.SearchId,
                AutomationRuleView.PagingId,
                DataChangedNotifier.DomainName(typeof(AutomationRule))
            );
        }

        /// <summary>
        /// Returns the view of the jobs of a workspace.
        /// </summary>
        /// <returns>The view.</returns>
        public static ControlView Jobs()
        {
            return Build<
                global::KleeneStar.Automation.WWW.Api._1_.Automation._workspacekey_.JobWql,
                global::KleeneStar.Automation.WWW.Api._1_.Automation._workspacekey_.JobTable,
                global::KleeneStar.Automation.WWW.Api._1_.Automation._workspacekey_.JobList>
            (
                "automation-jobs",
                AutomationRuleView.JobSearchId,
                AutomationRuleView.JobPagingId,
                DataChangedNotifier.DomainName(typeof(AutomationJob))
            );
        }

        /// <summary>
        /// Builds a view of search, table, list and pager.
        /// </summary>
        /// <typeparam name="TWql">The endpoint of the search's prompt.</typeparam>
        /// <typeparam name="TTable">The endpoint of the table.</typeparam>
        /// <typeparam name="TList">The endpoint of the list.</typeparam>
        /// <param name="id">The id of the view.</param>
        /// <param name="searchId">The id of the search.</param>
        /// <param name="pagingId">The id of the pager.</param>
        /// <param name="domain">The domain whose changes refresh the table.</param>
        /// <returns>The view.</returns>
        private static ControlView Build<TWql, TTable, TList>(string id, string searchId, string pagingId, string domain)
            where TWql : IEndpoint
            where TTable : IEndpoint
            where TList : IEndpoint
        {
            // the data islands fill the placeholders of the route from the page; a control
            // that writes its address as it is gets the workspace bound here
            var search = new ControlAdvancedSearch(searchId)
            {
                ServiceFactory = renderContext => DataServiceDescriptor.QueryData(CoreHub.GetUri<TWql>()?.BindParameters(renderContext.Request)?.ToString())
            };
            var pagination = new ControlPagination(pagingId);

            IBinding Bind(IRenderControlContext _) => new Binding()
                .Add(new BindSearch() { Source = searchId })
                .Add(new BindQuickbar())
                .Add(new BindPaging() { Source = pagingId });

            // the table is the view rather than a block among others: it takes the height it is
            // handed, so its rows scroll under a header that stays and the pager stays in reach
            var table = new ControlDataTable($"{id}-table")
            {
                Fill = _ => true,
                Bind = Bind
            };

            table.DataService<TTable>(descriptor => descriptor.WithDomain(domain));

            var list = new ListDetailControl()
            {
                ServiceFactory = renderContext => DataServiceDescriptor.QueryData(CoreHub.GetUri<TList>()?.BindParameters(renderContext.Request)?.ToString()),
                Bind = Bind
            };

            var view = new ControlView(id)
            {
                Layout = _ => TypeLayoutView.ToggleGroup
            };

            view.Add(new ControlViewHeader($"{id}-search").Add(search));
            view.Add
            (
                new ControlViewItem($"{id}-view-table")
                {
                    Icon = _ => new IconTable(),
                    Title = _ => "kleenestar.core:view.table.title"
                }.Add(table),
                new ControlViewItem($"{id}-view-list")
                {
                    Icon = _ => new IconList(),
                    Title = _ => "kleenestar.core:view.list.title"
                }.Add(list)
            );
            view.Add(new ControlViewFooter($"{id}-paging").Add(pagination));

            return view;
        }
    }
}
