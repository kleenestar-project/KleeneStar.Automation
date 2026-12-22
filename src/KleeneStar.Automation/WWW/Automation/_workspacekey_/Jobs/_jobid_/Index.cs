using System.Linq;
using KleeneStar.Core.WebRestApi;
using KleeneStar.Core.WebUri;
using KleeneStar.Core.WebScope;
using KleeneStar.Automation.WebAutomation;
using KleeneStar.Automation.WebParameter;
using KleeneStar.Core;
using KleeneStar.Core.WebParameter;
using KleeneStar.Model;
using KleeneStar.Model.Entities;
using System;
using System.Globalization;
using WebExpress.WebApp.WebPage;
using WebExpress.WebApp.WebScope;
using WebExpress.WebCore.Internationalization;
using WebExpress.WebCore.WebAttribute;
using WebExpress.WebCore.WebPage;
using WebExpress.WebUI.WebControl;
using WebExpress.WebUI.WebIcon;

namespace KleeneStar.Automation.WWW.Automation._workspacekey_.Jobs._jobid_
{
    /// <summary>
    /// Shows the execution log of an automation job : every decision the
    /// flow took, every action it ran, skipped or failed, with the line of the flow and the
    /// object it acted on.
    /// </summary>
    /// <remarks>
    /// The log is what makes a flow traceable: which branch an <c>if</c> took, how many items a
    /// loop found, why an action was skipped. A job of a rule the workspace inherits is shown
    /// here as well, since it acted in this workspace. The jobs page's list view shows the same
    /// beside the list (<see cref="Preview"/>).
    /// </remarks>
    [WebIcon<IconList>]
    [Title("kleenestar.automation:automation.job.log.title")]
    [Scope<IScopeGeneral>]
    [Scope<IScopeWorkspaceAdministration>]
    [SegmentGuid<JobIdParameter>]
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
            Show(renderContext, visualTree, false);
        }

        /// <summary>
        /// Shows the log of the job of the request.
        /// </summary>
        /// <param name="renderContext">The context for rendering the page.</param>
        /// <param name="visualTree">The visual tree of the web application.</param>
        /// <param name="preview">Whether the log is shown beside the list, with a way to its page, or on its page, with a way back to the jobs.</param>
        internal static void Show(IRenderContext renderContext, VisualTreeWebApp visualTree, bool preview)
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

            visualTree.Content.MainPanel.Headline.Title = "kleenestar.automation:automation.job.log.title";

            if (!preview)
            {
                var jobs = CoreHub.GetUri<global::KleeneStar.Automation.WWW.Automation._workspacekey_.Jobs.Index>()?.BindParameters(keyParameter);

                // the way back stands before the title, as on the page of a form or a workflow
                visualTree.Content.MainPanel.Headline.AddPrologue(new ControlButtonLink("automation-job-back")
                {
                    Text = _ => "kleenestar.automation:automation.back",
                    Icon = _ => new IconArrowLeft(),
                    Margin = _ => new PropertySpacingMargin(PropertySpacing.Space.Two),
                    BackgroundColor = _ => new PropertyColorButton(TypeColorButton.Secondary),
                    Outline = _ => true,
                    Uri = _ => jobs
                });
            }

            if (workspace is null || job is null || !global::KleeneStar.Automation.WWW.Api._1_.Automation._workspacekey_.Jobs.Belongs(job, workspace.Id))
            {
                return;
            }

            if (preview)
            {
                var full = global::KleeneStar.Automation.WWW.Api._1_.Automation._workspacekey_.JobTable.UriOf<Index>(job, renderContext.Request);

                visualTree.Content.MainPanel.Headline.AddSecondary(new ControlButtonLink("automation-job-preview-open")
                {
                    Text = _ => "kleenestar.core:object.preview.open.label",
                    Tooltip = _ => "kleenestar.core:object.preview.open.label",
                    Icon = _ => new IconArrowUpRightFromSquare(),
                    Uri = _ => full,
                    Outline = _ => true,
                    Size = _ => TypeSizeButton.Small
                });
            }

            string Translate(string key) => I18N.Translate(renderContext.Request, key);

            var rule = AutomationHub.AutomationManager.GetRule(job.RuleId);
            var target = CoreHub.ObjectManager.GetObject(job.ObjectId);
            var heading = $"{rule?.Name ?? job.RuleId.ToString()} · {target?.Key ?? job.ObjectId.ToString()}";
            var error = job.LastError;

            visualTree.Content.MainPanel.AddPrimary(new ControlText() { Text = _ => heading, Format = _ => TypeFormatText.H5 });
            visualTree.Content.MainPanel.AddPrimary(AutomationRuleSheet.Summary(job, renderContext.Request));

            if (!string.IsNullOrWhiteSpace(error))
            {
                visualTree.Content.MainPanel.AddPrimary(new ControlText() { Text = _ => error, TextColor = _ => new PropertyColorText(TypeColorText.Danger) });
            }

            var steps = AutomationHub.AutomationManager.GetJobSteps(job.Id);

            if (steps.Count == 0)
            {
                visualTree.Content.MainPanel.AddPrimary(new ControlText()
                {
                    Text = _ => "kleenestar.automation:automation.job.log.empty",
                    TextColor = _ => new PropertyColorText(TypeColorText.Secondary)
                });

                return;
            }

            var outcomes = new ControlTableTemplateChip
            {
                Items = _ =>
                [
                    .. Enum.GetValues<AutomationStepOutcome>().Select(x => new ControlTableTemplateChipItem
                    (
                        x.ToString(),
                        $"kleenestar.automation:automation.job.log.outcome.{x.ToString().ToLowerInvariant()}",
                        x switch
                        {
                            AutomationStepOutcome.Done => "success",
                            AutomationStepOutcome.Decided => "info",
                            AutomationStepOutcome.Failed => "danger",
                            _ => "secondary"
                        }
                    ))
                ]
            };
            var table = new ControlTable() { Striped = _ => TypeStripedTable.Row }.AddColumns
            (
                TableTemplates.PageColumn(Translate("kleenestar.automation:automation.job.log.time"), TableTemplates.PageMoments(renderContext.Request, TypeTableDateTime.Time, seconds: true)),
                TableTemplates.PageColumn(Translate("kleenestar.automation:automation.job.log.line")),
                TableTemplates.PageColumn(Translate("kleenestar.automation:automation.job.log.step"), new ControlTableTemplateCode()),
                TableTemplates.PageColumn(Translate("kleenestar.automation:automation.job.object"), new ControlTableTemplateCode()),
                TableTemplates.PageColumn(Translate("kleenestar.automation:automation.job.log.outcome"), outcomes),
                TableTemplates.PageColumn(Translate("kleenestar.automation:automation.job.log.message"))
            );

            foreach (var step in steps)
            {
                var time = TableTemplates.Moment(step.Created);
                var line = step.Line.ToString(CultureInfo.InvariantCulture);
                var kind = step.Kind ?? string.Empty;
                var objectKey = step.ObjectId is Guid objectId
                    ? objectId == job.ObjectId ? target?.Key ?? string.Empty : CoreHub.ObjectManager.GetObject(objectId)?.Key ?? string.Empty
                    : string.Empty;
                var outcome = step.Outcome.ToString();
                var message = step.Message ?? string.Empty;

                table.AddRow
                (
                    new ControlTableCell() { Text = _ => time },
                    new ControlTableCell() { Text = _ => line },
                    new ControlTableCell() { Text = _ => kind },
                    new ControlTableCell() { Text = _ => objectKey },
                    new ControlTableCell() { Text = _ => outcome },
                    new ControlTableCell() { Text = _ => message }
                );
            }

            visualTree.Content.MainPanel.AddPrimary(table);
        }
    }
}
