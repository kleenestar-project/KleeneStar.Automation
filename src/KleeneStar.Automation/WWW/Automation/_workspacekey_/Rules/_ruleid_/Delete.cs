using KleeneStar.Core.WebUri;
using KleeneStar.Core.WebScope;
using KleeneStar.Core.WebControl;
using KleeneStar.Core.WebParameter;
using KleeneStar.Automation.WebAutomation;
using KleeneStar.Automation.WebParameter;
using KleeneStar.Core;
using System;
using WebExpress.WebApp.WebPage;
using WebExpress.WebApp.WebScope;
using WebExpress.WebCore.WebAttribute;
using WebExpress.WebCore.WebPage;
using WebExpress.WebUI.WebControl;
using WebExpress.WebUI.WebIcon;
using WebExpress.WebApp.WebControl;
using WebExpress.WebApp.WebData;
using WebExpress.WebCore.WebMessage;

namespace KleeneStar.Automation.WWW.Automation._workspacekey_.Rules._ruleid_
{
    /// <summary>
    /// Confirms the removal of an automation rule and its jobs.
    /// </summary>
    [WebIcon<IconTrash>]
    [Title("kleenestar.automation:automation.rule.delete.title")]
    [Scope<IScopeGeneral>]
    [Scope<IScopeWorkspaceAdministration>]
    public sealed class Delete : IPage<VisualTreeWebApp>, IScopeGeneral, IScopeWorkspaceAdministration
    {
        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        public Delete()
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
            visualTree.BreadcrumbUri = WorkspaceBreadcrumb.For(renderContext, workspace, CoreHub.GetUri<global::KleeneStar.Automation.WWW.Automation._workspacekey_.Index>()?.BindParameters(keyParameter), renderContext.Request.Uri);

            var rule = Guid.TryParse(renderContext.Request.GetParameter<RuleIdParameter>()?.Value, out var ruleId)
                ? AutomationHub.AutomationManager.GetRule(ruleId)
                : null;

            visualTree.Content.MainPanel.Headline.Title = "kleenestar.automation:automation.rule.delete.title";

            if (workspace is null || rule is null || rule.WorkspaceId != workspace.Id)
            {
                return;
            }

            var name = rule.Name;

            // the confirmation sits on the page and opens in a dialog as well, which takes over the
            // form alone: what the reader is told belongs into it; once the rule is gone it follows the answer back to the overview
            var form = new ControlDataForm("automation-rule-delete-form")
            {
                ServiceFactory = _ => DataServiceDescriptor.FormData(CoreHub.GetUri<global::KleeneStar.Automation.WWW.Api._1_.Automation._workspacekey_.Delete>()?.BindParameters(keyParameter)?.ToString()),
                Method = _ => RequestMethod.POST,
                SuccessAction = _ => TypeRestFormSuccess.FollowUri
            };

            form.Add(new ControlFormItemStaticText() { Text = _ => name, Classes = ["fw-bold"] });
            form.Add(new ControlFormItemStaticText() { Text = _ => "kleenestar.automation:automation.rule.delete.description" });
            form.Add(new PresetHiddenInput("automation-rule-delete-id") { Name = _ => "id", Value = _ => rule.Id.ToString() });
            form.AddPrimaryButton(new ControlFormItemButtonSubmit()
            {
                Text = _ => "webexpress.webapp:delete.label",
                Icon = _ => new IconTrash(),
                Color = _ => new PropertyColorButton(TypeColorButton.Danger)
            });
            visualTree.Content.MainPanel.AddPrimary(form);
        }
    }
}
