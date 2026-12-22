using KleeneStar.Core.WebRestApi;
using KleeneStar.Model.Entities;
using KleeneStar.Model;
using System;
using WebExpress.WebCore.Internationalization;
using WebExpress.WebCore.WebAttribute;
using WebExpress.WebCore.WebMessage;
using WebExpress.WebCore.WebRestApi;
using KleeneStar.Core;
using KleeneStar.Core.WebParameter;
using WebExpress.WebCore.WebUri;

namespace KleeneStar.Automation.WWW.Api._1_.Automation._workspacekey_
{
    /// <summary>
    /// REST endpoint over the automation jobs of a workspace: <c>GET</c> lists the newest
    /// (<c>?state=failed</c> narrows), <c>POST</c> with <c>{ "id" }</c> runs a failed job again.
    /// The URL is <c>/api/1/automation/{workspacekey}/jobs</c>.
    /// </summary>
    /// <remarks>
    /// Running a job again continues after its last finished action: what it already did is
    /// not repeated.
    /// </remarks>
    [Title("kleenestar.automation:automation.api.jobs.title")]
    [Cache]
    public sealed class Jobs : IRestApi
    {
        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        public Jobs()
        {
        }

        /// <summary>
        /// Handles <c>GET</c>: the newest jobs of the workspace's rules.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <returns>The jobs as JSON.</returns>
        [Method(RequestMethod.GET)]
        public IResponse Retrieve(IRequest request)
        {
            var refusal = JsonApi.Authorize(request, out var workspace);

            if (refusal is not null)
            {
                return refusal;
            }

            // ?job=<id> answers the execution log of one job of the workspace
            // the retry page's form loads before it is used; it opens on no record
            if (JsonApi.IsFormLoad(request))
            {
                return JsonApi.EmptyForm();
            }

            if (JsonApi.ParseId(request.GetParameter("job")?.Value) is Guid logId)
            {
                var logged = Model.ModelHub.GetAutomationJob(logId);

                return logged is null || !Belongs(logged, workspace.Id)
                    ? new ResponseNotFound()
                    : JsonApi.Json(AutomationApi.ToDto(AutomationHub.AutomationManager.GetJobSteps(logged.Id)));
            }

            AutomationJobState? state = Enum.TryParse<AutomationJobState>(request.GetParameter("state")?.Value, true, out var parsed) ? parsed : null;

            return JsonApi.Json(AutomationApi.ToDto(AutomationHub.AutomationManager.GetJobs(workspace.Id, state, 200)));
        }

        /// <summary>
        /// Handles <c>POST</c>: runs the failed job the body names again.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <returns>The job's id and the overview the retry page follows, <c>404</c> for an unknown job, or a refusal for one that has not failed.</returns>
        [Method(RequestMethod.POST)]
        public IResponse Retry(IRequest request)
        {
            var refusal = JsonApi.Authorize(request, out var workspace);

            if (refusal is not null)
            {
                return refusal;
            }

            var id = JsonApi.ParseId(JsonApi.Read<JsonApi.IdPayload>(request)?.Id);
            var job = id is { } jobId ? Model.ModelHub.GetAutomationJob(jobId) : null;
            if (job is null || !Belongs(job, workspace.Id))
            {
                return new ResponseNotFound();
            }

            return AutomationHub.AutomationManager.Retry(job.Id) is null
                ? JsonApi.Refuse(I18N.Translate(request, "kleenestar.automation:automation.problem.job.retry"))
                : JsonApi.Json(new { id = job.Id, uri = CoreHub.GetUri<global::KleeneStar.Automation.WWW.Automation._workspacekey_.Jobs.Index>()?.BindParameters(request.GetParameter<WorkspaceKeyParameter>())?.ToString() });
        }

        /// <summary>
        /// Determines whether a job belongs to a workspace's page: its rule is the workspace's,
        /// or it acted in the workspace (a rule the workspace inherits).
        /// </summary>
        /// <param name="job">The job.</param>
        /// <param name="workspaceId">The workspace.</param>
        /// <returns><see langword="true"/> when it does.</returns>
        internal static bool Belongs(AutomationJob job, Guid workspaceId)
        {
            return job.WorkspaceId == workspaceId || AutomationHub.AutomationManager.GetRule(job.RuleId)?.WorkspaceId == workspaceId;
        }
    }
}
