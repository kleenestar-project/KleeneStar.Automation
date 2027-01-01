using KleeneStar.Automation.WebAutomation;
using KleeneStar.Core;
using KleeneStar.Core.WebParameter;
using KleeneStar.Core.WebRestApi;
using System.Linq;
using WebExpress.WebCore.Internationalization;
using WebExpress.WebCore.WebAttribute;
using WebExpress.WebCore.WebMessage;
using WebExpress.WebCore.WebRestApi;
using WebExpress.WebCore.WebUri;

namespace KleeneStar.Automation.WWW.Api._1_.Automation._workspacekey_
{
    /// <summary>
    /// Starts a rule the workspace sees by hand: <c>POST {id, run}</c> queues a job for every
    /// object the rule covers and its condition holds for.
    /// </summary>
    /// <remarks>
    /// Workspace administration, as every page of the automation. <c>run</c> names the run: the
    /// same one posted twice queues nothing the second time; without it every call is a run.
    /// </remarks>
    [Title("kleenestar.automation:automation.rule.start")]
    [Cache]
    public sealed class Start : IRestApi
    {
        /// <summary>
        /// The form of the start dialog: the rule and the run.
        /// </summary>
        public sealed class Payload
        {
            /// <summary>
            /// Gets or sets the id of the rule.
            /// </summary>
            public string Id { get; set; }

            /// <summary>
            /// Gets or sets the id of the run.
            /// </summary>
            public string Run { get; set; }
        }

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        public Start()
        {
        }

        /// <summary>
        /// Handles <c>GET</c>: the dialog's form loads before it is used and opens on no record.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <returns>An empty form, or the refusal.</returns>
        [Method(RequestMethod.GET)]
        public IResponse Retrieve(IRequest request)
        {
            return JsonApi.Authorize(request, out _) ?? JsonApi.EmptyForm();
        }

        /// <summary>
        /// Handles <c>POST</c>: starts the rule and answers the jobs page for the form to follow.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <returns>The number of jobs and the page, or the refusal.</returns>
        [Method(RequestMethod.POST)]
        public IResponse Run(IRequest request)
        {
            var refusal = JsonApi.Authorize(request, out var workspace);

            if (refusal is not null)
            {
                return refusal;
            }

            var identityId = CoreHub.SessionManager.GetCurrentIdentityId(request);

            if (identityId == System.Guid.Empty)
            {
                return new ResponseForbidden();
            }

            var payload = JsonApi.Read<Payload>(request);
            var rule = JsonApi.ParseId(payload?.Id) is { } id ? AutomationHub.AutomationManager.GetRule(id) : null;

            // a rule the workspace sees: its own or an inherited one
            if (rule is null
                || (rule.WorkspaceId != workspace.Id && !AutomationHub.AutomationManager.GetInheritedRules(workspace.Id).Any(x => x.Id == rule.Id)))
            {
                return new ResponseNotFound();
            }

            var queued = AutomationRuleView.MayStart(rule, workspace)
                ? AutomationHub.AutomationManager.Start(rule.Id, workspace.Id, JsonApi.ParseId(payload.Run) ?? System.Guid.NewGuid(), identityId)
                : 0;

            if (queued == 0)
            {
                return JsonApi.Refuse(I18N.Translate(request, "kleenestar.automation:automation.problem.rule.start"));
            }

            var uri = CoreHub.GetUri<global::KleeneStar.Automation.WWW.Automation._workspacekey_.Jobs.Index>()?
                .BindParameters(request.GetParameter<WorkspaceKeyParameter>());

            return JsonApi.Json(new { id = rule.Id, queued, uri = uri?.ToString() });
        }
    }
}
