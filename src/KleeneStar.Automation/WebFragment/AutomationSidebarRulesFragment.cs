using KleeneStar.Automation.WebAutomation;
using KleeneStar.Automation.WebParameter;
using KleeneStar.Core;
using KleeneStar.Core.WebParameter;
using KleeneStar.Model.Entities;
using System;
using System.Collections.Generic;
using System.Linq;
using WebExpress.WebApp.WebSection;
using WebExpress.WebCore.WebAttribute;
using WebExpress.WebCore.WebFragment;
using WebExpress.WebCore.WebHtml;
using WebExpress.WebUI.WebControl;
using WebExpress.WebUI.WebFragment;
using WebExpress.WebUI.WebIcon;
using WebExpress.WebUI.WebPage;

namespace KleeneStar.Automation.WebFragment
{
    /// <summary>
    /// The rules of the automation pages' sidebar, as the insights list theirs: the reader's own
    /// rules (those they created) and their favorites, each a link to the rule's page, and on
    /// a rule's page the way to the jobs, which the overview offers as a tab.
    /// </summary>
    /// <remarks>
    /// Only the rules the workspace sees are listed, its own and the inherited ones; a rule
    /// that is both the reader's and a favorite is listed once, under the reader's. The pages it is shown on
    /// demand workspace administration themselves, and the fragment asks again.
    /// </remarks>
    [Section<SectionSidebarPrimary>]
    [Scope<global::KleeneStar.Automation.WWW.Automation._workspacekey_.Index>]
    [Scope<global::KleeneStar.Automation.WWW.Automation._workspacekey_.Jobs.Index>]
    [Scope<global::KleeneStar.Automation.WWW.Automation._workspacekey_.Rules._ruleid_.Index>]
    [Cache]
    public sealed class AutomationSidebarRulesFragment : FragmentControlSidebarItemLink
    {
        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        /// <param name="fragmentContext">The context of the fragment.</param>
        public AutomationSidebarRulesFragment(IFragmentContext fragmentContext)
            : base(fragmentContext)
        {
        }

        /// <summary>
        /// Renders the sections of the sidebar.
        /// </summary>
        /// <param name="renderContext">The context for rendering the control.</param>
        /// <param name="visualTree">The visual tree of the page.</param>
        /// <returns>The nodes, or <see langword="null"/> when there is nothing to show.</returns>
        public override IHtmlNode Render(IRenderControlContext renderContext, IVisualTreeControl visualTree)
        {
            var request = renderContext?.Request;
            var workspace = AutomationRuleView.Workspace(request);

            if (workspace is null || !FragmentContext.Check(request))
            {
                return null;
            }

            var currentId = Guid.TryParse(request.GetParameter<RuleIdParameter>()?.Value, out var id) ? id : Guid.Empty;
            var identityId = CoreHub.SessionManager.GetCurrentIdentityId(request);
            var (mine, favorites) = Groups(workspace, identityId);
            var keyParameter = request.GetParameter<WorkspaceKeyParameter>();
            var nodes = new HtmlList();

            // a rule's page has no tabs, so the way to the jobs stands here
            if (currentId != Guid.Empty)
            {
                var jobsUri = CoreHub.GetUri<global::KleeneStar.Automation.WWW.Automation._workspacekey_.Jobs.Index>()?.BindParameters(keyParameter);

                nodes.Add(new ControlSidebarItemLink("automation-sidebar-jobs")
                {
                    Text = _ => "kleenestar.automation:automation.sidebar.jobs",
                    Tooltip = _ => "kleenestar.automation:automation.sidebar.jobs",
                    Icon = _ => new IconListCheck(),
                    Mode = _ => TypeSidebarMode.Icon,
                    Uri = _ => jobsUri
                }.Render(renderContext, visualTree));
            }

            AddGroup(nodes, "automation-sidebar-mine", "kleenestar.automation:automation.sidebar.mine", mine, currentId, renderContext, visualTree);
            AddGroup(nodes, "automation-sidebar-favorites", "kleenestar.automation:automation.sidebar.favorites", favorites, currentId, renderContext, visualTree);

            return nodes;
        }

        /// <summary>
        /// Returns the reader's rules and favorites among those the workspace sees, by name.
        /// </summary>
        /// <param name="workspace">The workspace.</param>
        /// <param name="identityId">The reader; <see cref="Guid.Empty"/> has neither.</param>
        /// <returns>The reader's own rules and the other favorites.</returns>
        public static (IReadOnlyList<AutomationRule> Mine, IReadOnlyList<AutomationRule> Favorites) Groups(Workspace workspace, Guid identityId)
        {
            if (identityId == Guid.Empty)
            {
                return ([], []);
            }

            var rules = AutomationHub.AutomationManager.GetRules(workspace.Id)
                .Concat(AutomationHub.AutomationManager.GetInheritedRules(workspace.Id))
                .GroupBy(x => x.Id)
                .Select(x => x.First())
                .OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            var favoriteIds = AutomationHub.AutomationManager.GetFavoriteRuleIds(identityId);
            var mine = rules.Where(x => x.CreatedById == identityId).ToList();
            var favorites = rules.Where(x => x.CreatedById != identityId && favoriteIds.Contains(x.Id)).ToList();

            return (mine, favorites);
        }

        /// <summary>
        /// Adds a section of rules under its heading; an empty section is left out.
        /// </summary>
        private static void AddGroup(HtmlList nodes, string id, string heading, IReadOnlyList<AutomationRule> rules, Guid currentId, IRenderControlContext renderContext, IVisualTreeControl visualTree)
        {
            if (rules.Count == 0)
            {
                return;
            }

            nodes.Add(new ControlSidebarItemHeader($"{id}-header")
            {
                Text = _ => heading
            }.Render(renderContext, visualTree));

            foreach (var rule in rules)
            {
                var uri = AutomationRuleView.UriOf<global::KleeneStar.Automation.WWW.Automation._workspacekey_.Rules._ruleid_.Index>(rule, renderContext.Request);
                var name = rule.Name;
                var icon = AutomationRuleView.IconOf(rule);

                nodes.Add(new ControlSidebarItemLink($"{id}-{rule.Id}")
                {
                    Text = _ => name,
                    Tooltip = _ => name,
                    Icon = _ => icon,
                    Mode = _ => TypeSidebarMode.Icon,
                    Uri = _ => uri,
                    Active = _ => rule.Id == currentId ? TypeActive.Active : TypeActive.None
                }.Render(renderContext, visualTree));
            }
        }
    }
}
