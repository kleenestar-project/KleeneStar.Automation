using KleeneStar.Automation.WebAutomation;
using KleeneStar.Core;
using KleeneStar.Model.Entities;
using System;
using System.Collections.Generic;
using WebExpress.WebCore.WebComponent;

namespace KleeneStar.Automation.WebManager
{
    /// <summary>
    /// The automation platform: rules that react to events, conditions and points in time, and
    /// the persistent queue that executes them.
    /// </summary>
    /// <remarks>
    /// The plugins that extend the platform use it directly through <see cref="AutomationHub"/>:
    /// <c>KleeneStar.Integration</c> raises <c>integration.received</c>, <c>KleeneStar.Templates</c>
    /// adds the rules of its workspace templates.
    /// </remarks>
    public interface IAutomationManager : IComponentManager
    {
        /// <summary>
        /// An event that fires when a rule is added.
        /// </summary>
        event EventHandler<AutomationRule> RuleAdded;

        /// <summary>
        /// An event that fires when a rule is changed.
        /// </summary>
        event EventHandler<AutomationRule> RuleUpdated;

        /// <summary>
        /// An event that fires when a rule is removed.
        /// </summary>
        event EventHandler<AutomationRule> RuleRemoved;

        /// <summary>
        /// An event that fires when a rule was started by hand.
        /// </summary>
        event EventHandler<AutomationRule> RuleStarted;

        /// <summary>
        /// An event that fires when a job used its last attempt and waits to be run by hand.
        /// </summary>
        event EventHandler<AutomationJob> JobFailed;

        /// <summary>
        /// Returns a rule.
        /// </summary>
        /// <param name="ruleId">The rule.</param>
        /// <returns>The rule, or <see langword="null"/>.</returns>
        AutomationRule GetRule(Guid ruleId);

        /// <summary>
        /// Queues a job for every active rule the event satisfies.
        /// </summary>
        /// <param name="event">The event.</param>
        /// <returns>How many jobs were queued; an occurrence delivered before queues none.</returns>
        int Raise(AutomationEvent @event);

        /// <summary>
        /// Returns the rules of a workspace, or of the installation.
        /// </summary>
        /// <param name="workspaceId">The workspace, or <see langword="null"/> for every rule.</param>
        /// <returns>The rules.</returns>
        IReadOnlyList<AutomationRule> GetRules(Guid? workspaceId);

        /// <summary>
        /// Returns the rules acting in a workspace: its own and those it inherits from its
        /// bases as far as their access modifiers reach, without the ones an override replaces;
        /// disabled rules included.
        /// </summary>
        /// <param name="workspaceId">The workspace.</param>
        /// <returns>The rules, the workspace's own first.</returns>
        IReadOnlyList<AutomationRule> GetEffectiveRules(Guid workspaceId);

        /// <summary>
        /// Returns the rules a workspace inherits from its bases, whether they act there or an
        /// override of the workspace replaces them.
        /// </summary>
        /// <param name="workspaceId">The workspace.</param>
        /// <returns>The inherited rules, the closest base's first.</returns>
        IReadOnlyList<AutomationRule> GetInheritedRules(Guid workspaceId);

        /// <summary>
        /// Returns the ids of the rules an identity marked as favorites.
        /// </summary>
        /// <param name="identityId">The identity; <see cref="Guid.Empty"/> has none.</param>
        /// <returns>The ids, possibly none.</returns>
        IReadOnlySet<Guid> GetFavoriteRuleIds(Guid identityId);

        /// <summary>
        /// Marks a rule as a favorite of an identity, or takes the mark away.
        /// </summary>
        /// <param name="identityId">The identity; <see cref="Guid.Empty"/> marks nothing.</param>
        /// <param name="ruleId">The rule.</param>
        /// <param name="favorite">Whether the rule is a favorite.</param>
        /// <returns><see langword="true"/> when the mark was stored; <see langword="false"/> when the identity or the rule does not exist.</returns>
        bool SetFavorite(Guid identityId, Guid ruleId, bool favorite);

        /// <summary>
        /// Returns the execution log of a job: the statements it ran and what came of each.
        /// </summary>
        /// <param name="jobId">The job.</param>
        /// <returns>The entries in the order the statements ran.</returns>
        IReadOnlyList<AutomationJobStep> GetJobSteps(Guid jobId);

        /// <summary>
        /// Returns what keeps a rule from being saved: the trigger, the condition and every line
        /// of the script are checked against the catalogs and the rule's class.
        /// </summary>
        /// <param name="rule">The rule.</param>
        /// <returns>The problems; empty when the rule may be saved.</returns>
        IReadOnlyList<string> Validate(AutomationRule rule);

        /// <summary>
        /// Adds a rule.
        /// </summary>
        /// <param name="rule">The rule, valid.</param>
        /// <returns>The manager.</returns>
        IAutomationManager AddRule(AutomationRule rule);

        /// <summary>
        /// Writes the changes of a rule.
        /// </summary>
        /// <param name="rule">The rule, valid.</param>
        /// <returns>The manager.</returns>
        IAutomationManager UpdateRule(AutomationRule rule);

        /// <summary>
        /// Removes a rule and its jobs.
        /// </summary>
        /// <param name="ruleId">The rule.</param>
        /// <returns>The manager.</returns>
        IAutomationManager RemoveRule(Guid ruleId);

        /// <summary>
        /// Runs the jobs that are due.
        /// </summary>
        /// <param name="limit">How many jobs to run at most.</param>
        /// <returns>How many jobs were run.</returns>
        int ProcessDue(int limit = 20);

        /// <summary>
        /// Evaluates the scheduled rules whose time has come.
        /// </summary>
        /// <param name="now">The current time.</param>
        /// <returns>How many jobs were queued.</returns>
        int RunSchedules(DateTime now);

        /// <summary>
        /// Returns how many objects a start by hand would run a rule for.
        /// </summary>
        /// <param name="ruleId">The rule.</param>
        /// <param name="workspaceId">The workspace it is started from.</param>
        /// <returns>The number of objects; 0 for a rule that does not act in the workspace.</returns>
        int CountStart(Guid ruleId, Guid workspaceId);

        /// <summary>
        /// Starts a rule by hand, whatever its trigger: queues a job for every object it covers
        /// and its condition holds for.
        /// </summary>
        /// <param name="ruleId">The rule.</param>
        /// <param name="workspaceId">The workspace it is started from; an inherited rule runs for its objects only.</param>
        /// <param name="runId">The run, so that a start delivered twice queues nothing the second time.</param>
        /// <param name="actorId">The account that starts it.</param>
        /// <returns>How many jobs were queued.</returns>
        int Start(Guid ruleId, Guid workspaceId, Guid runId, Guid actorId);

        /// <summary>
        /// Puts a failed job back into the queue, with its attempts reset.
        /// </summary>
        /// <param name="jobId">The job.</param>
        /// <returns>The job, or <see langword="null"/> when it is unknown or not failed.</returns>
        AutomationJob Retry(Guid jobId);

        /// <summary>
        /// Returns the jobs of the rules of a workspace and the jobs inherited rules ran in it,
        /// newest first.
        /// </summary>
        /// <param name="workspaceId">The workspace, or <see langword="null"/> for all.</param>
        /// <param name="state">The state, or <see langword="null"/> for any.</param>
        /// <param name="limit">How many jobs to return at most.</param>
        /// <returns>The jobs.</returns>
        IReadOnlyList<AutomationJob> GetJobs(Guid? workspaceId, AutomationJobState? state, int limit);

        /// <summary>
        /// Subscribes to the events the triggers are raised from and records the rules' changes
        /// and the failed jobs in the audit log. Called once at start-up; calling it again does
        /// nothing.
        /// </summary>
        void Connect();
    }
}
