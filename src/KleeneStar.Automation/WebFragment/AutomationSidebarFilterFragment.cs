using KleeneStar.Automation.WebAutomation;
using WebExpress.WebApp.WebSection;
using WebExpress.WebCore.WebAttribute;
using WebExpress.WebCore.WebFragment;
using WebExpress.WebCore.WebHtml;
using WebExpress.WebUI.WebControl;
using WebExpress.WebUI.WebFragment;
using WebExpress.WebUI.WebPage;

namespace KleeneStar.Automation.WebFragment
{
    /// <summary>
    /// The filters of the automation in the sidebar: all, own, inherited, active and disabled
    /// rules on the overview, all jobs and one entry per state on the jobs page.
    /// </summary>
    /// <remarks>
    /// Modelled on the category filter of the workspace overview: the entries are filter actions
    /// of one exclusive group, which table and list receive through their filter binding. A state has the colour it
    /// has in the table.
    /// </remarks>
    [Section<SectionSidebarPreferences>]
    [Scope<global::KleeneStar.Automation.WWW.Automation._workspacekey_.Index>]
    [Scope<global::KleeneStar.Automation.WWW.Automation._workspacekey_.Jobs.Index>]
    [Order(100)]
    [Cache]
    public sealed class AutomationSidebarFilterFragment : FragmentControlSidebarItemLink
    {
        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        /// <param name="fragmentContext">The context of the fragment.</param>
        public AutomationSidebarFilterFragment(IFragmentContext fragmentContext)
            : base(fragmentContext)
        {
        }

        /// <summary>
        /// Renders the entry that lifts the filter and one per filter of the page.
        /// </summary>
        /// <param name="renderContext">The context for rendering the control.</param>
        /// <param name="visualTree">The visual tree of the page.</param>
        /// <returns>The nodes, or <see langword="null"/> when there is nothing to show.</returns>
        public override IHtmlNode Render(IRenderControlContext renderContext, IVisualTreeControl visualTree)
        {
            var request = renderContext?.Request;

            if (AutomationRuleView.Workspace(request) is null || !FragmentContext.Check(request))
            {
                return null;
            }

            var jobs = request.Uri?.ToString()?.Split('?')[0].TrimEnd('/').EndsWith("/jobs", System.StringComparison.OrdinalIgnoreCase) == true;
            var group = jobs ? "automation-jobs" : "automation-rules";
            var nodes = new HtmlList();

            nodes.Add(new ControlSidebarItemLink($"{group}-all")
            {
                Text = _ => jobs ? "kleenestar.automation:automation.job.filter.all" : "kleenestar.automation:automation.rule.filter.all",
                PrimaryAction = _ => new ActionFilterReset() { Exclusive = true, Group = group }
            }.Render(renderContext, visualTree));

            foreach (var (id, label, icon, color) in jobs ? AutomationJobFilter.Items : AutomationRuleFilter.Items)
            {
                nodes.Add(new ControlSidebarItemLink(id)
                {
                    Text = _ => label,
                    Tooltip = _ => label,
                    Icon = _ => icon,
                    Color = _ => new PropertyColorText(color),
                    PrimaryAction = _ => new ActionFilter() { Exclusive = true, Group = group }
                }.Render(renderContext, visualTree));
            }

            return nodes;
        }
    }
}
