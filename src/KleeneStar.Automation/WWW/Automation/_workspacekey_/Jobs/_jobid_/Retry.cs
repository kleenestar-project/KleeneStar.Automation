using KleeneStar.Core.WebUri;
using KleeneStar.Core.WebScope;
using KleeneStar.Core.WebControl;
using KleeneStar.Core.WebParameter;
using KleeneStar.Automation.WebAutomation;
using KleeneStar.Automation.WebParameter;
using KleeneStar.Core;
using KleeneStar.Model.Entities;
using KleeneStar.Model;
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

namespace KleeneStar.Automation.WWW.Automation._workspacekey_.Jobs._jobid_
{
    /// <summary>
    /// Confirms running a failed automation job again.
    /// </summary>
    /// <remarks>
    /// The page shows the error the job failed with, because whoever runs it again should know
    /// what made it fail - and whether that has been dealt with.
    /// </remarks>
    [WebIcon<IconRotate>]
    [Title("kleenestar.automation:automation.job.retry.title")]
    [Scope<IScopeGeneral>]
    [Scope<IScopeWorkspaceAdministration>]
    public sealed class Retry : IPage<VisualTreeWebApp>, IScopeGeneral, IScopeWorkspaceAdministration
    {
        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        public Retry()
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

            var job = Guid.TryParse(renderContext.Request.GetParameter<JobIdParameter>()?.Value, out var jobId)
                ? ModelHub.GetAutomationJob(jobId)
                : null;
            var rule = job is null ? null : AutomationHub.AutomationManager.GetRule(job.RuleId);

            visualTree.Content.MainPanel.Headline.Title = "kleenestar.automation:automation.job.retry.title";

            if (workspace is null || rule is null || !global::KleeneStar.Automation.WWW.Api._1_.Automation._workspacekey_.Jobs.Belongs(job, workspace.Id) || job.State != AutomationJobState.Failed)
            {
                return;
            }

            var error = job.LastError ?? string.Empty;
            var name = rule.Name;

            // the confirmation sits on the page and opens in a dialog as well, which takes over the
            // form alone: what the reader is told belongs into it; once the job is queued again it follows the answer back to the overview
            var form = new ControlDataForm("automation-job-retry-form")
            {
                ServiceFactory = _ => DataServiceDescriptor.FormData(CoreHub.GetUri<global::KleeneStar.Automation.WWW.Api._1_.Automation._workspacekey_.Jobs>()?.BindParameters(keyParameter)?.ToString()),
                Method = _ => RequestMethod.POST,
                SuccessAction = _ => TypeRestFormSuccess.FollowUri
            };

            form.Add(new ControlFormItemStaticText() { Text = _ => name, Classes = ["fw-bold"] });
            form.Add(new ControlFormItemStaticText() { Text = _ => "kleenestar.automation:automation.job.retry.description" });
            form.Add(new ControlFormItemStaticText() { Text = _ => error, TextColor = _ => new PropertyColorText(TypeColorText.Danger) });
            form.Add(new PresetHiddenInput("automation-job-retry-id") { Name = _ => "id", Value = _ => job.Id.ToString() });
            form.AddPrimaryButton(new ControlFormItemButtonSubmit()
            {
                Text = _ => "kleenestar.automation:automation.job.retry",
                Icon = _ => new IconRotate(),
                Color = _ => new PropertyColorButton(TypeColorButton.Primary)
            });
            visualTree.Content.MainPanel.AddPrimary(form);
        }
    }
}
