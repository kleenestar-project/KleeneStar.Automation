using KleeneStar.Automation.WebAutomation;
using KleeneStar.Automation.WebParameter;
using KleeneStar.Core;
using KleeneStar.Core.WebParameter;
using KleeneStar.Core.WebRestApi;
using System.Linq;
using WebExpress.WebCore.WebAttribute;
using WebExpress.WebCore.WebMessage;
using WebExpress.WebCore.WebRestApi;
using WebExpress.WebCore.WebUri;

namespace KleeneStar.Automation.WWW.Api._1_.Automation._workspacekey_
{
    /// <summary>
    /// Marks a rule the workspace sees as a favorite of the caller, or takes the mark away:
    /// <c>POST {id, favorite}</c>. The favorites are listed in the sidebar of the automation pages.
    /// </summary>
    /// <remarks>
    /// The mark is personal; it changes nothing of the rule. Workspace administration, as every
    /// page of the automation; a caller without an account marks nothing.
    /// </remarks>
    [Title("kleenestar.automation:automation.rule.favorite.title")]
    [Cache]
    public sealed class Favorite : IRestApi
    {
        /// <summary>
        /// The form of the favorite dialog: its id and the new state of the mark.
        /// </summary>
        public sealed class Payload
        {
            /// <summary>
            /// Gets or sets the id of the rule.
            /// </summary>
            public string Id { get; set; }

            /// <summary>
            /// Gets or sets the new state of the mark, as the form posts it.
            /// </summary>
            public string Favorite { get; set; }
        }

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        public Favorite()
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
        /// Handles <c>POST</c>: stores the mark and answers the rule's page for the form to follow.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <returns>The mark and the page, or the refusal.</returns>
        [Method(RequestMethod.POST)]
        public IResponse Update(IRequest request)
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

            var favorite = AutomationApi.IsTrue(payload.Favorite);

            if (!AutomationHub.AutomationManager.SetFavorite(identityId, rule.Id, favorite))
            {
                return new ResponseNotFound();
            }

            var uri = CoreHub.GetUri<global::KleeneStar.Automation.WWW.Automation._workspacekey_.Rules._ruleid_.Index>()?
                .BindParameters(request.GetParameter<WorkspaceKeyParameter>())?
                .BindParameters(new RuleIdParameter(rule.Id));

            return JsonApi.Json(new { id = rule.Id, favorite, uri = uri?.ToString() });
        }
    }
}
