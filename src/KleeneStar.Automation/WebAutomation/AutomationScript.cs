using KleeneStar.Automation.WebAutomation.Flow;
using KleeneStar.Model.Entities;
using System;
using System.Collections.Generic;

namespace KleeneStar.Automation.WebAutomation
{
    /// <summary>
    /// The action script of a rule - since the flow language its flow (<see cref="AutomationFlow"/>):
    /// one statement per line, actions among <c>if</c>, <c>for each</c>, <c>let</c> and <c>stop</c>.
    /// </summary>
    /// <remarks>
    /// A script rather than a form per action: a rule reads top to bottom like what it does
    /// (<c>assign service.desk</c>, <c>transition In Progress</c>, <c>comment Taken over.</c>),
    /// it is written and reviewed as text, and an action a plugin registers is usable at once
    /// without a form of its own. A script of the first version is a flow as it stands.
    /// </remarks>
    public static class AutomationScript
    {
        /// <summary>
        /// Validates a script against the catalogs and the class a rule is narrowed to.
        /// </summary>
        /// <param name="script">The script.</param>
        /// <param name="class">The class, or <see langword="null"/>.</param>
        /// <param name="workspaceId">The rule's workspace, or empty when unknown.</param>
        /// <returns>The problems found, each naming its line; empty for a valid script.</returns>
        public static IReadOnlyList<string> Validate(string script, Class @class, Guid workspaceId = default)
        {
            return AutomationFlow.Validate(script, @class, workspaceId);
        }
    }
}
