using KleeneStar.Automation.WebAutomation;
using KleeneStar.Automation.WebAutomation.Editor;
using KleeneStar.Automation.WebParameter;
using KleeneStar.Core;
using KleeneStar.Core.WebParameter;
using KleeneStar.Core.WebScope;
using KleeneStar.Core.WebUri;
using System;
using WebExpress.WebApp.WebPage;
using WebExpress.WebApp.WebScope;
using WebExpress.WebCore.WebAttribute;
using WebExpress.WebCore.WebPage;
using WebExpress.WebUI.WebIcon;

namespace KleeneStar.Automation.WWW.Automation._workspacekey_.Rules._ruleid_
{
    /// <summary>
    /// Changes an automation rule of the workspace, step by step.
    /// </summary>
    /// <remarks>
    /// The page is workspace administration (<see cref="AutomationAuthorization"/>, demanded in
    /// <c>Process</c>). It carries only the rule wizard (<see cref="AutomationRuleWizard"/>), so the
    /// overview and the rule's page (<see cref="Index"/>) open it in a modal as well as a page of
    /// its own.
    /// </remarks>
    [WebIcon<IconPen>]
    [Title("kleenestar.automation:automation.rule.title")]
    [Scope<IScopeGeneral>]
    [Scope<IScopeWorkspaceAdministration>]
    public sealed class Edit : IPage<VisualTreeWebApp>, IScopeGeneral, IScopeWorkspaceAdministration
    {
        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        public Edit()
        {
        }

        /// <summary>
        /// Processing of the resource.
        /// </summary>
        /// <param name="renderContext">The context for rendering the page.</param>
        /// <param name="visualTree">The visual tree of the web application.</param>
        public void Process(IRenderContext renderContext, VisualTreeWebApp visualTree)
        {
            var keyParameter = renderContext.Request.GetParameter<WorkspaceKeyParameter>();
            var workspace = CoreHub.WorkspaceManager.GetWorkspaceByKey(keyParameter?.Value);

            // the page is workspace administration; a refusal is answered by WebExpress in place
            AutomationAuthorization.Demand(workspace, renderContext.Request);

            // the trail of the workspace's administration: application, workspace, overview, this page
            visualTree.BreadcrumbUri = WorkspaceBreadcrumb.For(renderContext, workspace, CoreHub.GetUri<global::KleeneStar.Automation.WWW.Automation._workspacekey_.Index>()?.BindParameters(keyParameter), renderContext.Request.Uri);
            visualTree.Content.MainPanel.Headline.Title = "kleenestar.automation:automation.rule.title";

            if (workspace is null)
            {
                return;
            }

            var rule = Guid.TryParse(renderContext.Request.GetParameter<RuleIdParameter>()?.Value, out var ruleId)
                ? AutomationHub.AutomationManager.GetRule(ruleId)
                : null;

            // a rule of another workspace is not changed here, whatever its address says
            if (rule is null || rule.WorkspaceId != workspace.Id)
            {
                return;
            }

            var overridden = rule.InheritedId is Guid baseId ? AutomationHub.AutomationManager.GetRule(baseId) : null;

            visualTree.Content.MainPanel.AddPrimary(AutomationRuleWizard.Build(renderContext, workspace, rule, overridden));
        }
    }
}
