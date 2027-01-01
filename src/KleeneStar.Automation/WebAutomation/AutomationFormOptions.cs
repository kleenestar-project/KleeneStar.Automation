using KleeneStar.Core;
using KleeneStar.Core.WebManager;
using KleeneStar.Core.WebParameter;
using KleeneStar.Model.Entities;
using System;
using System.Collections.Generic;
using System.Linq;

namespace KleeneStar.Automation.WebAutomation
{
    /// <summary>
    /// The choices the rule editor offers for the parameters of the shipped actions, read from
    /// the classes a rule can act on: a user picks a state, a field or a priority instead of
    /// spelling its name.
    /// </summary>
    /// <remarks>
    /// A rule names these by name, not by id (the flow text stays readable and survives a copy
    /// of the workspace), so the same name of several classes is one choice.
    /// </remarks>
    public static class AutomationFormOptions
    {
        /// <summary>
        /// Returns the workflow states of the classes.
        /// </summary>
        /// <param name="context">The classes the rule can act on.</param>
        /// <returns>The states, as value and text.</returns>
        public static IEnumerable<(string Value, string Text)> States(AutomationFormContext context)
        {
            return Names(context.Classes.SelectMany(x => CoreHub.StatusManager.GetStatuses(new ClassIdParameter(x.Id)).Select(s => s.Name)));
        }

        /// <summary>
        /// Returns the active fields of the classes.
        /// </summary>
        /// <param name="context">The classes the rule can act on.</param>
        /// <returns>The fields, as value and text.</returns>
        public static IEnumerable<(string Value, string Text)> Fields(AutomationFormContext context)
        {
            return Names(context.Classes.SelectMany(x => ClassFields.Active(x.Id)).Where(x => x.FieldType != FieldType.Workflow).Select(x => x.Name));
        }

        /// <summary>
        /// Returns the active priorities of the classes.
        /// </summary>
        /// <param name="context">The classes the rule can act on.</param>
        /// <returns>The priorities, as value and text.</returns>
        public static IEnumerable<(string Value, string Text)> Priorities(AutomationFormContext context)
        {
            return Names(context.Classes
                .SelectMany(x => CoreHub.PriorityManager.GetPriorities(new ClassIdParameter(x.Id)))
                .Where(x => x.State == PriorityState.Active)
                .OrderBy(x => x.Order)
                .Select(x => x.Name), sort: false);
        }

        /// <summary>
        /// Returns the approval policies of the workspace.
        /// </summary>
        /// <param name="context">The workspace.</param>
        /// <returns>The policies, as value and text.</returns>
        public static IEnumerable<(string Value, string Text)> Policies(AutomationFormContext context)
        {
            return context.Workspace is null
                ? []
                : Names(CoreHub.ApprovalManager.GetReachingPolicies(context.Workspace.Id).Select(x => x.Name).Distinct(StringComparer.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Returns the post functions of the workflows.
        /// </summary>
        /// <param name="context">The context, which translates the labels.</param>
        /// <returns>The post functions, as key and label.</returns>
        public static IEnumerable<(string Value, string Text)> PostFunctions(AutomationFormContext context)
        {
            return (CoreHub.WorkflowPostFunctionManager?.Rules ?? [])
                .Select(x => (x.Key, context.Translate(x.Label ?? x.Key)))
                .OrderBy(x => x.Item2, StringComparer.CurrentCultureIgnoreCase);
        }

        /// <summary>
        /// Returns the classes a sub-object can be created in, written as the action names them:
        /// <c>WORKSPACE/Class</c>.
        /// </summary>
        /// <param name="context">The classes the rule can act on.</param>
        /// <returns>The classes, as value and text.</returns>
        public static IEnumerable<(string Value, string Text)> Classes(AutomationFormContext context)
        {
            return context.Classes
                .Select(x => CoreHub.WorkspaceManager.GetWorkspace(x.WorkspaceId) is { } workspace ? $"{workspace.Key}/{x.Name}" : null)
                .Where(x => x is not null)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Order(StringComparer.CurrentCultureIgnoreCase)
                .Select(x => (x, x));
        }

        /// <summary>
        /// Returns the names once each, as value and text.
        /// </summary>
        /// <param name="names">The names.</param>
        /// <param name="sort">Whether to order them alphabetically rather than as given.</param>
        /// <returns>The choices.</returns>
        private static IEnumerable<(string Value, string Text)> Names(IEnumerable<string> names, bool sort = true)
        {
            var distinct = names
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase);

            return (sort ? distinct.Order(StringComparer.CurrentCultureIgnoreCase) : distinct).Select(x => (x, x));
        }
    }
}
