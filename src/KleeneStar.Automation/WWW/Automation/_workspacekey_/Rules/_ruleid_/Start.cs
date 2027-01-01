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
using WebExpress.WebCore.Internationalization;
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
    /// Starts a rule by hand after telling for how many objects it will run.
    /// </summary>
    [WebIcon<IconPlay>]
    [Title("kleenestar.automation:automation.rule.start")]
    [Scope<IScopeGeneral>]
    [Scope<IScopeWorkspaceAdministration>]
    public sealed class Start : IPage<VisualTreeWebApp>, IScopeGeneral, IScopeWorkspaceAdministration
    {
        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        public Start()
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

            visualTree.Content.MainPanel.Headline.Title = "kleenestar.automation:automation.rule.start";

            if (workspace is null || rule is null
                || (rule.WorkspaceId != workspace.Id && !AutomationHub.AutomationManager.GetInheritedRules(workspace.Id).Any(x => x.Id == rule.Id)))
            {
                return;
            }

            var name = rule.Name;
            var count = AutomationRuleView.MayStart(rule, workspace) ? AutomationHub.AutomationManager.CountStart(rule.Id, workspace.Id) : 0;
            var description = count > 0
                ? string.Format(I18N.Translate(renderContext, "kleenestar.automation:automation.rule.start.description"), count)
                : I18N.Translate(renderContext, "kleenestar.automation:automation.rule.start.none");

            // a form posted twice is the same run and queues nothing the second time
            var runId = Guid.NewGuid();

            // the confirmation sits on the page and opens in a dialog as well, which takes over the
            // form alone: what the reader is told belongs into it; once the jobs are queued it follows the answer to the jobs
            var form = new ControlDataForm("automation-rule-start-form")
            {
                ServiceFactory = _ => DataServiceDescriptor.FormData(CoreHub.GetUri<global::KleeneStar.Automation.WWW.Api._1_.Automation._workspacekey_.Start>()?.BindParameters(keyParameter)?.ToString()),
                Method = _ => RequestMethod.POST,
                SuccessAction = _ => TypeRestFormSuccess.FollowUri
            };

            form.Add(new ControlFormItemStaticText() { Text = _ => name, Classes = ["fw-bold"] });
            form.Add(new ControlFormItemStaticText() { Text = _ => description });
            form.Add(new PresetHiddenInput("automation-rule-start-id") { Name = _ => "id", Value = _ => rule.Id.ToString() });
            form.Add(new PresetHiddenInput("automation-rule-start-run") { Name = _ => "run", Value = _ => runId.ToString() });

            if (count > 0)
            {
                form.AddPrimaryButton(new ControlFormItemButtonSubmit()
                {
                    Text = _ => "kleenestar.automation:automation.rule.start",
                    Icon = _ => new IconPlay(),
                    Color = _ => new PropertyColorButton(TypeColorButton.Success)
                });
            }

            visualTree.Content.MainPanel.AddPrimary(form);
        }
    }
}
