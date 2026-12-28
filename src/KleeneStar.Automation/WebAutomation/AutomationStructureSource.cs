using KleeneStar.Core;
using KleeneStar.Core.WebStructure;
using KleeneStar.Model.Entities;
using System;
using System.Collections.Generic;
using System.Linq;
using WebExpress.WebCore.WebMessage;

namespace KleeneStar.Automation.WebAutomation
{
    /// <summary>
    /// Lets the automation rules of a workspace be read, for a plugin that shows the
    /// configuration to other systems. Reading only: rules are written in their wizard.
    /// </summary>
    public sealed class AutomationStructureSource : IStructureSource
    {
        /// <summary>
        /// Gets the key.
        /// </summary>
        public string Key => "automations";

        /// <summary>
        /// Gets what is read, in English.
        /// </summary>
        public string Description => "The automation rules in effect in the workspace, inherited ones included: trigger, condition and actions.";

        /// <summary>
        /// Reads the rules reaching a workspace.
        /// </summary>
        /// <param name="workspace">The workspace.</param>
        /// <param name="request">The request.</param>
        /// <returns>The rules, or <see langword="null"/> for a caller who may not administer them.</returns>
        public IReadOnlyList<object> Read(Workspace workspace, IRequest request)
        {
            if (workspace is null || !AutomationAuthorization.MayAdminister(workspace, request))
            {
                return null;
            }

            return [.. AutomationInheritance.Reaching(workspace).OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).Select(x => new
            {
                name = x.Name,
                description = x.Description,
                state = x.State.ToString().ToLowerInvariant(),
                inheritedFrom = x.WorkspaceId == workspace.Id ? null : CoreHub.WorkspaceManager.GetWorkspace(x.WorkspaceId)?.Key,
                classes = (x.ClassIds ?? []).Select(c => CoreHub.ClassManager.GetClass(c)?.Name).Where(c => c is not null).ToList(),
                trigger = x.Trigger,
                triggerParameter = x.TriggerParameter,
                condition = x.Condition,
                actions = x.Actions,
                runAs = x.RunAsId is { } id ? CoreHub.IdentityManager.GetIdentity(id)?.Name : null
            })];
        }
    }
}
