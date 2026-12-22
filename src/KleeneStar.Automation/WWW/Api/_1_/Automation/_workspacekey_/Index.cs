using KleeneStar.Automation.WebAutomation;
using KleeneStar.Automation.WebAutomation.Actions;
using KleeneStar.Automation.WebAutomation.Editor;
using KleeneStar.Core.WebAttribute;
using KleeneStar.Core.WebManager;
using KleeneStar.Core.WebParameter;
using KleeneStar.Core.WebRestApi;
using KleeneStar.Core;
using KleeneStar.Model.Entities;
using System.Linq;
using System;
using System.Text.Json;
using WebExpress.WebCore.Internationalization;
using WebExpress.WebCore.WebAttribute;
using WebExpress.WebCore.WebMessage;
using WebExpress.WebCore.WebRestApi;
using WebExpress.WebCore.WebUri;

namespace KleeneStar.Automation.WWW.Api._1_.Automation._workspacekey_
{
    /// <summary>
    /// REST endpoint over the automation rules of a workspace: <c>GET</c> lists them,
    /// <c>POST</c> adds a rule or - with an <c>id</c> - changes one. The URL is
    /// <c>/api/1/automation/{workspacekey}</c>; it binds the segment for its siblings.
    /// </summary>
    /// <remarks>
    /// A rule is validated in full before it is stored - trigger, condition and every line of
    /// its script - and refused with the problems as a readable message, so a rule that could
    /// not run is never saved.
    /// </remarks>
    [Title("kleenestar.automation:automation.api.title")]
    [WorkspaceKeySegment]
    [Cache]
    public sealed class Index : IRestApi
    {
        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        public Index()
        {
        }

        /// <summary>
        /// Handles <c>GET</c>: the rules of the workspace.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <returns>The rules as JSON.</returns>
        [Method(RequestMethod.GET)]
        public IResponse Retrieve(IRequest request)
        {
            var refusal = JsonApi.Authorize(request, out var workspace);

            if (refusal is not null)
            {
                return refusal;
            }

            // the rule form loads its record with ?mode: the rule it edits (?id), the content of the
            // rule an override replaces (?inherit), or the defaults of a new one
            if (JsonApi.IsFormLoad(request))
            {
                if (JsonApi.ParseId(request.GetParameter("id")?.Value) is Guid ruleId)
                {
                    var own = AutomationHub.AutomationManager.GetRule(ruleId);

                    return own is null || own.WorkspaceId != workspace.Id
                        ? new ResponseNotFound()
                        : JsonApi.Json(AutomationApi.ToForm(own, true, own.InheritedId));
                }

                var inherited = JsonApi.ParseId(request.GetParameter("inherit")?.Value) is Guid inheritId
                    ? AutomationHub.AutomationManager.GetInheritedRules(workspace.Id).FirstOrDefault(x => x.Id == inheritId && !x.Sealed)
                    : null;

                return JsonApi.Json(AutomationApi.ToForm(inherited, false, inherited?.Id));
            }

            // ?inherited lists the rules the workspace inherits from its bases instead of its own
            var rules = request.GetParameter("inherited") is not null
                ? AutomationHub.AutomationManager.GetInheritedRules(workspace.Id)
                : AutomationHub.AutomationManager.GetRules(workspace.Id);

            return JsonApi.Json(rules.Select(AutomationApi.ToDto));
        }

        /// <summary>
        /// Handles <c>POST</c>: adds a rule, or changes the one the body names.
        /// </summary>
        /// <param name="request">The request carrying the rule.</param>
        /// <returns>The stored rule, or the problems that kept it from being stored.</returns>
        [Method(RequestMethod.POST)]
        public IResponse Save(IRequest request)
        {
            var refusal = JsonApi.Authorize(request, out var workspace);

            if (refusal is not null)
            {
                return refusal;
            }

            // the problems are checked in English and told in the reader's language
            IResponse Refuse(params string[] problems) => JsonApi.Refuse(string.Join(" ", AutomationProblemText.Translate(problems, x => I18N.Translate(request, x))));

            var payload = JsonApi.Read<AutomationApi.RulePayload>(request);

            if (payload is null)
            {
                return Refuse("The request body must describe a rule.");
            }

            var existing = JsonApi.ParseId(payload.Id) is Guid id ? AutomationHub.AutomationManager.GetRule(id) : null;

            if (JsonApi.ParseId(payload.Id) is not null && (existing is null || existing.WorkspaceId != workspace.Id))
            {
                return new ResponseNotFound();
            }

            if (AutomationApi.ReadRunAs(payload, existing?.RunAsId, out var runAs) is { } unknown)
            {
                return Refuse($"Unknown account '{unknown}' to act as.");
            }

            var callerId = CoreHub.SessionManager.GetCurrentIdentityId(request);
            var rule = existing ?? new AutomationRule
            {
                Id = Guid.NewGuid(),
                WorkspaceId = workspace.Id,
                CreatedById = callerId == Guid.Empty ? null : callerId,
                Created = DateTime.UtcNow
            };

            rule.Name = payload.Name?.Trim();
            rule.Description = payload.Description;
            rule.State = string.Equals(payload.State, "disabled", StringComparison.OrdinalIgnoreCase)
                ? AutomationRuleState.Disabled
                : AutomationRuleState.Active;
            rule.ClassIds = AutomationApi.ReadClassIds(payload);
            rule.Trigger = payload.Trigger?.Trim();
            rule.TriggerParameter = string.IsNullOrWhiteSpace(payload.TriggerParameter) ? null : payload.TriggerParameter.Trim();
            rule.Condition = string.IsNullOrWhiteSpace(payload.Condition) ? null : payload.Condition.Trim();
            rule.Actions = payload.Actions?.Replace("\r\n", "\n");

            // the graphical editor sends its tree of steps, which is written as the flow's text;
            // the problems of the text then name the step they are about, not a line nobody saw
            AutomationBlockFlow written = null;

            if (payload.Flow is not null)
            {
                written = AutomationBlocks.ToFlow(payload.Flow, AutomationHub.AutomationActionManager.Get, key => AutomationBlockTypes.Label(key, x => I18N.Translate(request, x)));

                if (written.Problems.Count > 0)
                {
                    return Refuse([.. written.Problems]);
                }

                rule.Actions = written.Text;
            }
            rule.RunAsId = runAs;

            // how far the rule reaches into derived workspaces, and whether they may override it
            if (!string.IsNullOrWhiteSpace(payload.AccessModifier))
            {
                if (!AutomationApi.TryParseModifier(payload.AccessModifier, out var modifier))
                {
                    return Refuse($"Unknown access modifier '{payload.AccessModifier}'.");
                }

                rule.AccessModifier = modifier;
            }
            else if (existing is null)
            {
                rule.AccessModifier = WorkspaceAccessModifier.Protected;
            }

            if (payload.Sealed is JsonElement flag)
            {
                rule.Sealed = AutomationApi.IsTrue(flag);
            }

            // the rule an override replaces is fixed when the override is made
            if (existing is null)
            {
                rule.InheritedId = JsonApi.ParseId(payload.InheritedId);
            }

            var problems = AutomationHub.AutomationManager.Validate(rule);

            if (problems.Count > 0)
            {
                return Refuse([.. written?.Explain(problems) ?? problems]);
            }

            if (existing is null)
            {
                AutomationHub.AutomationManager.AddRule(rule);
            }
            else
            {
                AutomationHub.AutomationManager.UpdateRule(rule);
            }

            // the rule form follows the answer back to the overview of the workspace's rules
            return JsonApi.Json(AutomationApi.ToDto(rule, CoreHub.GetUri<global::KleeneStar.Automation.WWW.Automation._workspacekey_.Index>()?.BindParameters(request.GetParameter<WorkspaceKeyParameter>())?.ToString()));
        }
    }
}
