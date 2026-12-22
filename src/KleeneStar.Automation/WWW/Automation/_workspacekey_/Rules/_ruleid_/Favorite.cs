using KleeneStar.Core.WebUri;
using KleeneStar.Core.WebScope;
using KleeneStar.Core.WebControl;
using KleeneStar.Core.WebParameter;
using KleeneStar.Automation.WebAutomation;
using KleeneStar.Automation.WebParameter;
using KleeneStar.Core;
using System;
using System.Linq;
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
    /// Marks a rule the workspace sees as a favorite of the reader, or takes the mark away; the
    /// favorites are listed in the sidebar of the automation pages.
    /// </summary>
    [WebIcon<IconStar>]
    [Title("kleenestar.automation:automation.rule.favorite.title")]
    [Scope<IScopeGeneral>]
    [Scope<IScopeWorkspaceAdministration>]
    public sealed class Favorite : IPage<VisualTreeWebApp>, IScopeGeneral, IScopeWorkspaceAdministration
    {
        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        public Favorite()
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

            visualTree.Content.MainPanel.Headline.Title = "kleenestar.automation:automation.rule.favorite.title";

            if (workspace is null || rule is null
                || (rule.WorkspaceId != workspace.Id && !AutomationHub.AutomationManager.GetInheritedRules(workspace.Id).Any(x => x.Id == rule.Id)))
            {
                return;
            }

            var name = rule.Name;
            var identityId = CoreHub.SessionManager.GetCurrentIdentityId(renderContext.Request);
            var favorite = AutomationHub.AutomationManager.GetFavoriteRuleIds(identityId).Contains(rule.Id);

            // the confirmation sits on the page and opens in a dialog as well, which takes over the
            // form alone: what the reader is told belongs into it; once the mark is stored it follows the answer to the rule's page
            var form = new ControlDataForm("automation-rule-favorite-form")
            {
                ServiceFactory = _ => DataServiceDescriptor.FormData(CoreHub.GetUri<global::KleeneStar.Automation.WWW.Api._1_.Automation._workspacekey_.Favorite>()?.BindParameters(keyParameter)?.ToString()),
                Method = _ => RequestMethod.POST,
                SuccessAction = _ => TypeRestFormSuccess.FollowUri
            };

            form.Add(new ControlFormItemStaticText() { Text = _ => name, Classes = ["fw-bold"] });
            form.Add(new ControlFormItemStaticText() { Text = _ => favorite ? "kleenestar.automation:automation.rule.favorite.remove.description" : "kleenestar.automation:automation.rule.favorite.add.description" });
            form.Add(new PresetHiddenInput("automation-rule-favorite-id") { Name = _ => "id", Value = _ => rule.Id.ToString() });
            form.Add(new PresetHiddenInput("automation-rule-favorite-value") { Name = _ => "favorite", Value = _ => favorite ? "false" : "true" });
            form.AddPrimaryButton(new ControlFormItemButtonSubmit()
            {
                Text = _ => favorite ? "kleenestar.automation:automation.rule.favorite.remove" : "kleenestar.automation:automation.rule.favorite.add",
                Icon = _ => new IconStar(),
                Color = _ => new PropertyColorButton(TypeColorButton.Primary)
            });
            visualTree.Content.MainPanel.AddPrimary(form);
        }
    }
}
