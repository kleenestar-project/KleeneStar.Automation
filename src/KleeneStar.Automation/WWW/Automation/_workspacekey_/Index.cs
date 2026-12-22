using KleeneStar.Core.WebUri;
using KleeneStar.Core.WebScope;
using KleeneStar.Automation.WebAutomation;
using KleeneStar.Automation.WebManager;
using KleeneStar.Automation.WebParameter;
using KleeneStar.Core.WebAttribute;
using KleeneStar.Core.WebParameter;
using KleeneStar.Core;
using KleeneStar.Model.Entities;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System;
using WebExpress.WebApp.WebPage;
using WebExpress.WebApp.WebScope;
using WebExpress.WebCore.Internationalization;
using WebExpress.WebCore.WebAttribute;
using WebExpress.WebCore.WebPage;
using WebExpress.WebCore.WebUri;
using WebExpress.WebUI.WebControl;
using WebExpress.WebUI.WebIcon;

namespace KleeneStar.Automation.WWW.Automation._workspacekey_
{
    /// <summary>
    /// The automation of a workspace: the rules it sees, its own and the inherited ones, laid out
    /// as the object pages are (search, filters, table or list with the rule beside it,
    /// pager; <see cref="AutomationViews"/>). The jobs are the tab beside them (<see cref="Jobs.Index"/>).
    /// </summary>
    /// <remarks>
    /// The page is workspace administration (<see cref="AutomationAuthorization"/>, demanded in <c>Process</c>):
    /// rules act on every object of the workspace on its administrators' authority.
    /// </remarks>
    [WebIcon<IconBolt>]
    [Title("kleenestar.automation:automation.manage.title")]
    [Description("kleenestar.automation:automation.manage.description")]
    [WorkspaceKeySegment]
    [Scope<IScopeGeneral>]
    [Scope<IScopeWorkspaceAdministration>]
    public sealed class Index : IPage<VisualTreeWebApp>, IScopeGeneral, IScopeWorkspaceAdministration
    {
        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        public Index()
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

            // the trail of the workspace's administration: application, workspace, this page
            visualTree.BreadcrumbUri = WorkspaceBreadcrumb.For(renderContext, workspace, CoreHub.GetUri<Index>()?.BindParameters(keyParameter));

            visualTree.Content.MainPanel.Headline.Title = "kleenestar.automation:automation.manage.title";

            if (workspace is null)
            {
                return;
            }

            var newUri = CoreHub.GetUri<Add>()?.BindParameters(keyParameter);

            // the way to add sits in the headline, as on the core's administration pages, and
            // opens the rule wizard in a modal, as the work structures' does
            visualTree.Content.MainPanel.Headline.AddPrimary(new ControlButtonLink()
            {
                Text = _ => "kleenestar.automation:automation.rule.add",
                Icon = _ => new IconPlus(),
                PrimaryAction = _ => new ActionModal("modal-form", newUri, TypeModalSize.ExtraLarge),
                BackgroundColor = _ => new PropertyColorButton(TypeColorButton.Primary)
            });

            visualTree.Content.MainPanel.AddPreferences(AutomationViews.Tabs(renderContext, workspace, false));

            // the rules as the object pages show objects: search and filters, table or
            // list with the rule beside it, pager
            visualTree.Content.MainPanel.AddPrimary(AutomationViews.Rules());
        }
    }
}
