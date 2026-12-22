using KleeneStar.Core.WebScope;
using WebExpress.WebApp.WebPage;
using WebExpress.WebApp.WebScope;
using WebExpress.WebCore.WebAttribute;
using WebExpress.WebCore.WebPage;
using WebExpress.WebUI.WebIcon;

namespace KleeneStar.Automation.WWW.Automation._workspacekey_.Rules._ruleid_
{
    /// <summary>
    /// Shows an automation rule beside the list of the overview, as the preview of an object does:
    /// the content of the rule's page (<see cref="Index"/>) and a button opening that page.
    /// </summary>
    /// <remarks>
    /// Workspace administration (<see cref="WebAutomation.AutomationAuthorization"/>, demanded in
    /// <c>Process</c> through <see cref="Index.Show"/>).
    /// </remarks>
    [WebIcon<IconBolt>]
    [Title("kleenestar.automation:automation.rule.title")]
    [Scope<IScopeGeneral>]
    [Scope<IScopeWorkspaceAdministration>]
    public sealed class Preview : IPage<VisualTreeWebApp>, IScopeGeneral, IScopeWorkspaceAdministration
    {
        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        public Preview()
        {
        }

        /// <summary>
        /// Processing of the resource.
        /// </summary>
        /// <param name="renderContext">The context for rendering the page.</param>
        /// <param name="visualTree">The visual tree of the web application.</param>
        public void Process(IRenderContext renderContext, VisualTreeWebApp visualTree)
        {
            Index.Show(renderContext, visualTree, true);
        }
    }
}
