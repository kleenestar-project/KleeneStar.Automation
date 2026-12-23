using KleeneStar.Core;
using KleeneStar.Model.Entities;
using System;
using System.Collections.Generic;
using System.Linq;
using WebExpress.WebUI.WebIcon;

namespace KleeneStar.Automation.WebAutomation.Actions
{
    /// <summary>
    /// <c>approval &lt;policy&gt;</c> - requests an approval of the object under a policy of the
    /// rule's workspace.
    /// </summary>
    /// <remarks>
    /// An approval already pending under the policy counts as done, which also makes a resumed
    /// job request nothing twice.
    /// </remarks>
    public sealed class ApprovalAction : IAutomationAction
    {
        /// <summary>
        /// Gets the key a script line starts with.
        /// </summary>
        public string Key => "approval";

        /// <summary>
        /// Gets the i18n key of the line's syntax, shown as help beside the script.
        /// </summary>
        public string Syntax => "kleenestar.automation:automation.action.approval";

        /// <summary>
        /// Gets how the action presents itself in the graphical rule editor.
        /// </summary>
        public AutomationActionForm Form => _form.Value;

        /// <summary>
        /// The form, built once: it holds no state of a request.
        /// </summary>
        private static readonly Lazy<AutomationActionForm> _form = new(() =>
        {
            var (compose, decompose) = AutomationActionForm.Pattern("{policy}");
            return new AutomationActionForm
            {
                Label = "kleenestar.automation:automation.action.approval.label",
                Description = "kleenestar.automation:automation.action.approval.description",
                Summary = "kleenestar.automation:automation.action.approval.summary",
                Category = AutomationActionCategories.Workflow,
                Icon = new IconStamp(),
                Parameters =
                [
                    new AutomationActionParameter { Name = "policy", Label = "kleenestar.automation:automation.action.approval.policy", Kind = AutomationParameterKind.Select, Required = true, Options = AutomationFormOptions.Policies }
                ],
                Compose = compose,
                Decompose = decompose
            };
        });

        /// <summary>
        /// Validates an argument against the class the rule is narrowed to.
        /// </summary>
        /// <param name="argument">The argument.</param>
        /// <param name="class">The class, or <see langword="null"/> when the rule applies to every
        /// class of its workspace.</param>
        /// <returns><see langword="null"/> when the argument is valid, else what is wrong with it.</returns>
        public string Validate(string argument, Class @class)
        {
            return string.IsNullOrWhiteSpace(argument) ? "name the approval policy." : null;
        }

        /// <summary>
        /// Validates an argument against the workspace and the class of the rule - for an action
        /// whose argument names something a workspace owns, such as a webhook.
        /// </summary>
        /// <param name="argument">The argument.</param>
        /// <param name="class">The class, or <see langword="null"/>.</param>
        /// <param name="workspaceId">The rule's workspace.</param>
        /// <returns><see langword="null"/> when the argument is valid, else what is wrong with it.</returns>
        public string Validate(string argument, Class @class, Guid workspaceId)
        {
            if (Validate(argument, @class) is { } problem || workspaceId == Guid.Empty)
            {
                return Validate(argument, @class);
            }

            // an object of the class stands for those the rule will run on
            var target = @class is null ? null : new Model.Entities.Object { WorkspaceId = @class.WorkspaceId, ClassId = @class.Id };
            var policy = Resolve(target, workspaceId, argument, out var applies);

            if (policy is null)
            {
                return $"the workspace has no approval policy '{argument.Trim()}'.";
            }

            return target is null || applies ? null : "the policy approves objects of another class.";
        }

        /// <summary>
        /// Performs the action.
        /// </summary>
        /// <param name="context">What the action works on.</param>
        /// <param name="argument">The argument.</param>
        public void Execute(AutomationActionContext context, string argument)
        {
            // a policy that does not apply is refused by the request, which says why
            var policy = Resolve(context.Object, context.Rule.WorkspaceId, argument, out _)
                ?? throw new InvalidOperationException($"The workspace has no approval policy '{argument?.Trim()}'.");

            if (CoreHub.ApprovalManager.GetApprovals(context.Object.Id).Any(x => x.PolicyId == policy.Id && x.State == ApprovalState.Pending))
            {
                return;
            }

            CoreHub.ApprovalManager.Request(context.Object.Id, policy.Id, context.ActorId, null);
        }

        /// <summary>
        /// Finds the policy a rule names, the same way when the rule is checked and when it runs.
        /// The policy that applies to the object goes first, also an inherited one: a policy of the
        /// same name nearby may approve another class. Without one, the policy that reaches the
        /// rule's workspace is returned.
        /// </summary>
        /// <param name="object">The object, or <see langword="null"/> when none is known.</param>
        /// <param name="workspaceId">The rule's workspace.</param>
        /// <param name="name">The name.</param>
        /// <param name="applies">Whether the policy applies to the object.</param>
        /// <returns>The policy, or <see langword="null"/>.</returns>
        private static ApprovalPolicy Resolve(Model.Entities.Object @object, Guid workspaceId, string name, out bool applies)
        {
            var policy = Named(CoreHub.ApprovalManager.GetPoliciesFor(@object), name);

            applies = policy is not null;

            return policy ?? Named(CoreHub.ApprovalManager.GetReachingPolicies(workspaceId), name);
        }

        /// <summary>
        /// Finds a policy by name.
        /// </summary>
        /// <param name="policies">The policies, the closest first.</param>
        /// <param name="name">The name.</param>
        /// <returns>The policy, or <see langword="null"/>.</returns>
        private static ApprovalPolicy Named(IEnumerable<ApprovalPolicy> policies, string name)
        {
            return policies.FirstOrDefault(x => string.Equals(x.Name, name?.Trim(), StringComparison.OrdinalIgnoreCase));
        }
    }
}
