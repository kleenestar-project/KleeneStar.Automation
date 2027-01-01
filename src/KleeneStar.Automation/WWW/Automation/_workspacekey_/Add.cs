using KleeneStar.Automation.WebAutomation;
using KleeneStar.Automation.WebAutomation.Editor;
using KleeneStar.Core;
using KleeneStar.Core.WebParameter;
using KleeneStar.Core.WebScope;
using KleeneStar.Core.WebUri;
using WebExpress.WebApp.WebPage;
using WebExpress.WebApp.WebScope;
using WebExpress.WebCore.WebAttribute;
using WebExpress.WebCore.WebPage;
using WebExpress.WebUI.WebIcon;

namespace KleeneStar.Automation.WWW.Automation._workspacekey_
{
    /// <summary>
    /// Creates an automation rule of the workspace, step by step.
    /// </summary>
    /// <remarks>
    /// The page is workspace administration (<see cref="AutomationAuthorization"/>, demanded in
    /// <c>Process</c>). It carries only the rule wizard (<see cref="AutomationRuleWizard"/>), so the
    /// overview opens it in a modal as well as a page of its own.
    /// </remarks>
    [WebIcon<IconPlus>]
    [Title("kleenestar.automation:automation.rule.add")]
    [Scope<IScopeGeneral>]
    [Scope<IScopeWorkspaceAdministration>]
    public sealed class Add : IPage<VisualTreeWebApp>, IScopeGeneral, IScopeWorkspaceAdministration
    {
        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        public Add()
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
            visualTree.Content.MainPanel.Headline.Title = "kleenestar.automation:automation.rule.add";

            if (workspace is null)
            {
                return;
            }

            visualTree.Content.MainPanel.AddPrimary(AutomationRuleWizard.Build(renderContext, workspace, null, null));
        }
    }
}
