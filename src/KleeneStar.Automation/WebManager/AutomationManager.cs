using KleeneStar.Automation.WebAutomation;
using KleeneStar.Automation.WebAutomation.Flow;
using KleeneStar.Core;
using KleeneStar.Core.WebManager;
using KleeneStar.Core.WebQuickfilter;
using KleeneStar.Model;
using KleeneStar.Model.Entities;
using ObjectEntity = KleeneStar.Model.Entities.Object;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using WebExpress.WebCore;
using WebExpress.WebCore.WebComponent;
using WebExpress.WebIndex.Queries;
using WebExpress.WebUI.WebControl;

namespace KleeneStar.Automation.WebManager
{
    /// <summary>
    /// The automation platform: captures events, queues a job per matching rule, and runs the
    /// queue.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Capture.</b> The triggers are raised from what the platform already announces - a
    /// commit (<c>object.created</c>, <c>object.updated</c> with the attributes it changed), a
    /// transition, a comment - and by the scheduler (<c>schedule</c>, <c>sla.breached</c>). An
    /// integration raises its own through <see cref="Raise"/>. The condition is evaluated when
    /// the event happens, against the object as the event left it; a rule reacts to what
    /// happened, not to what the object looks like by the time a worker gets to it.
    /// </para>
    /// <para>
    /// <b>Queue.</b> Every match is written as an <see cref="AutomationJob"/> first, keyed by
    /// rule and occurrence, so nothing is lost to a crash and nothing runs twice for a replayed
    /// event. Workers claim jobs under a lease and optimistic concurrency, which makes the queue
    /// safe for several replicas sharing a database.
    /// </para>
    /// <para>
    /// <b>Run.</b> A job runs its rule's flow (<see cref="AutomationFlow"/>) as the system -
    /// unrestricted, the writes attributed to the rule's identity, recorded with the automation
    /// origin - and journals every decision and finished action, so a resumed job replays what
    /// was decided and continues after the last action done. A failure is
    /// retried with a growing delay (30 s, 2 min, 8 min, 32 min); after <see cref="MaxAttempts"/>
    /// the job waits as <see cref="AutomationJobState.Failed"/> with its error until somebody
    /// retries it by hand.
    /// </para>
    /// <para>
    /// <b>Loops.</b> What a rule does raises events of its own, and a rule reacting to them could
    /// run forever. An event raised while a job runs is attributed to it: it does not trigger the
    /// same rule again, and the chain stops after <see cref="MaxDepth"/> links.
    /// </para>
    /// <para>
    /// <b>Inheritance.</b> The rules acting in a workspace are its own and those it inherits from
    /// its bases (<see cref="AutomationInheritance"/>); a job is listed in the workspace it acted
    /// in as well as in its rule's.
    /// </para>
    /// </remarks>
    public sealed class AutomationManager : IAutomationManager
    {
        /// <summary>
        /// How many attempts a job gets before it waits to be run by hand.
        /// </summary>
        public const int MaxAttempts = 5;

        /// <summary>
        /// How many rules may react to each other's consequences in a row.
        /// </summary>
        public const int MaxDepth = 3;

        /// <summary>
        /// How long a worker holds a job it claimed, from the claim or the last renewal.
        /// </summary>
        public static readonly TimeSpan Lease = TimeSpan.FromMinutes(5);

        /// <summary>
        /// How often a running job's lease is renewed: well inside the lease, so a slow action
        /// does not let it run out while the worker is still at it.
        /// </summary>
        public static readonly TimeSpan LeaseRenewal = TimeSpan.FromSeconds(Lease.TotalSeconds / 3);

        /// <summary>
        /// How often a rule on the <c>sla.breached</c> trigger looks at its objects.
        /// </summary>
        public static readonly TimeSpan SlaInterval = TimeSpan.FromMinutes(5);

        /// <summary>
        /// The job running on this call chain, to which the events its actions raise belong.
        /// </summary>
        private static readonly AsyncLocal<AutomationJob> _running = new();

        /// <summary>
        /// The compiled conditions of the rules, by rule, version and text.
        /// </summary>
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<(Guid RuleId, DateTime Updated, string Condition), Func<ObjectEntity, bool>> _conditions = new();

        private readonly IComponentHub _componentHub;
        private readonly IHttpServerContext _httpServerContext;
        private readonly string _worker = $"{Environment.MachineName}:{Environment.ProcessId}:{Guid.NewGuid():N}";
        private readonly object _gate = new();
        private bool _connected;

        /// <summary>
        /// An event that fires when a rule is added.
        /// </summary>
        public event EventHandler<AutomationRule> RuleAdded;

        /// <summary>
        /// An event that fires when a rule is changed.
        /// </summary>
        public event EventHandler<AutomationRule> RuleUpdated;

        /// <summary>
        /// An event that fires when a rule is removed.
        /// </summary>
        public event EventHandler<AutomationRule> RuleRemoved;

        /// <summary>
        /// An event that fires when a rule was started by hand.
        /// </summary>
        public event EventHandler<AutomationRule> RuleStarted;

        /// <summary>
        /// An event that fires when a job used its last attempt and waits to be run by hand.
        /// </summary>
        public event EventHandler<AutomationJob> JobFailed;

        /// <summary>
        /// Initializes a new instance of the manager. Invoked by WebExpress via reflection.
        /// </summary>
        /// <param name="componentHub">The component hub.</param>
        /// <param name="httpServerContext">The HTTP server context.</param>
        [SuppressMessage("CodeQuality", "IDE0051:Remove unused private members", Justification = "Used via reflection.")]
        private AutomationManager(IComponentHub componentHub, IHttpServerContext httpServerContext)
        {
            _componentHub = componentHub;
            _httpServerContext = httpServerContext;
        }

        /// <summary>
        /// Returns the rules of a workspace, or of the installation.
        /// </summary>
        /// <param name="workspaceId">The workspace, or <see langword="null"/> for every rule.</param>
        /// <returns>The rules.</returns>
        public IReadOnlyList<AutomationRule> GetRules(Guid? workspaceId)
        {
            return ModelHub.GetAutomationRules(workspaceId);
        }

        /// <summary>
        /// Returns a rule.
        /// </summary>
        /// <param name="ruleId">The rule.</param>
        /// <returns>The rule, or <see langword="null"/>.</returns>
        public AutomationRule GetRule(Guid ruleId)
        {
            return ModelHub.GetAutomationRule(ruleId);
        }

        /// <summary>
        /// Returns what keeps a rule from being saved: the trigger, the condition and every line
        /// of the script are checked against the catalogs and the rule's class.
        /// </summary>
        /// <param name="rule">The rule.</param>
        /// <returns>The problems; empty when the rule may be saved.</returns>
        public IReadOnlyList<string> Validate(AutomationRule rule)
        {
            var problems = new List<string>();

            if (rule is null)
            {
                problems.Add("The rule is missing.");
                return problems;
            }

            if (string.IsNullOrWhiteSpace(rule.Name))
            {
                problems.Add("The rule needs a name.");
            }

            var trigger = AutomationHub.AutomationTriggerManager.Get(rule.Trigger);

            if (trigger is null)
            {
                problems.Add($"Unknown trigger '{rule.Trigger}'.");
            }
            else if (string.Equals(trigger.Key, AutomationTriggerManager.Schedule, StringComparison.OrdinalIgnoreCase)
                && (!int.TryParse(rule.TriggerParameter, NumberStyles.Integer, CultureInfo.InvariantCulture, out var minutes) || minutes < 1))
            {
                problems.Add("A schedule needs its interval in minutes.");
            }

            if (!string.IsNullOrWhiteSpace(rule.Condition) && !WqlFilter.TryValidate<ObjectEntity>(rule.Condition, out var error))
            {
                problems.Add($"The condition is not valid WQL: {error}");
            }

            // the steps are checked against each of the rule's classes, or against none for all
            var classes = (rule.ClassIds ?? []).Select(classId => CoreHub.ClassManager.GetClass(classId)).Where(x => x is not null).ToList();

            // the class may be one the workspace inherits, and an override must name a rule the
            // workspace inherits and may replace
            problems.AddRange(AutomationInheritance.Check(rule));
            problems.AddRange(classes.Count == 0
                ? AutomationFlow.Validate(rule.Actions, null, rule.WorkspaceId)
                : classes.SelectMany(@class => AutomationFlow.Validate(rule.Actions, @class, rule.WorkspaceId)).Distinct());

            return problems;
        }

        /// <summary>
        /// Adds a rule.
        /// </summary>
        /// <param name="rule">The rule, valid.</param>
        /// <returns>The manager.</returns>
        public IAutomationManager AddRule(AutomationRule rule)
        {
            Require(rule);

            rule.Id = rule.Id == Guid.Empty ? Guid.NewGuid() : rule.Id;
            rule.Created = rule.Created == default ? DateTime.UtcNow : rule.Created;
            rule.Updated = DateTime.UtcNow;
            rule.NextRun = FirstRun(rule, DateTime.UtcNow);

            ModelHub.AddAutomationRule(rule);
            RuleAdded?.Invoke(this, rule);

            return this;
        }

        /// <summary>
        /// Writes the changes of a rule.
        /// </summary>
        /// <param name="rule">The rule, valid.</param>
        /// <returns>The manager.</returns>
        public IAutomationManager UpdateRule(AutomationRule rule)
        {
            Require(rule);

            rule.Updated = DateTime.UtcNow;
            rule.NextRun = FirstRun(rule, DateTime.UtcNow);

            ModelHub.UpdateAutomationRule(rule);
            RuleUpdated?.Invoke(this, rule);

            return this;
        }

        /// <summary>
        /// Removes a rule and its jobs.
        /// </summary>
        /// <param name="ruleId">The rule.</param>
        /// <returns>The manager.</returns>
        public IAutomationManager RemoveRule(Guid ruleId)
        {
            var rule = ModelHub.GetAutomationRule(ruleId);

            if (rule is null)
            {
                return this;
            }

            ModelHub.RemoveAutomationRule(ruleId);
            RuleRemoved?.Invoke(this, rule);

            return this;
        }

        /// <summary>
        /// Queues a job for every active rule the event satisfies.
        /// </summary>
        /// <param name="event">The event.</param>
        /// <returns>How many jobs were queued; an occurrence delivered before queues none.</returns>
        public int Raise(AutomationEvent @event)
        {
            if (@event is null || string.IsNullOrWhiteSpace(@event.Trigger) || string.IsNullOrWhiteSpace(@event.Occurrence))
            {
                return 0;
            }

            var cause = _running.Value;
            var depth = cause is null ? 0 : cause.Depth + 1;

            // a chain of rules reacting to each other's consequences ends here rather than never
            if (depth > MaxDepth)
            {
                return 0;
            }

            ObjectEntity @object;

            using (CoreHub.SecurityLevelManager?.BeginUnrestricted())
            {
                @object = CoreHub.ObjectManager.GetObject(@event.ObjectId);
            }

            if (@object is null)
            {
                return 0;
            }

            var queued = 0;
            var snapshot = AutomationEventSnapshot.Write(@event);

            // the workspace's own rules and those it inherits, without the ones an override
            // replaces
            foreach (var rule in AutomationInheritance.Effective(CoreHub.WorkspaceManager.GetWorkspace(@object.WorkspaceId)))
            {
                if (!IsActiveFor(rule, @object)
                    || !string.Equals(rule.Trigger, @event.Trigger, StringComparison.OrdinalIgnoreCase)
                    || rule.Id == cause?.RuleId
                    || (!IsInterval(rule) && !AutomationTriggerManager.Matches(rule.TriggerParameter, @event.Subjects))
                    || !Holds(rule, @object))
                {
                    continue;
                }

                queued += Enqueue(rule, @object, @event.Trigger, @event.Occurrence, depth, snapshot);
            }

            return queued;
        }

        /// <summary>
        /// Queues the job of one rule for one object, unless the occurrence was queued before.
        /// </summary>
        /// <param name="rule">The rule.</param>
        /// <param name="object">The object.</param>
        /// <param name="trigger">The trigger.</param>
        /// <param name="occurrence">The occurrence.</param>
        /// <param name="depth">The depth of the chain the job belongs to.</param>
        /// <param name="snapshot">The event as JSON, or <see langword="null"/> for one that carries nothing.</param>
        /// <returns>1 when queued, 0 when it was queued before.</returns>
        private static int Enqueue(AutomationRule rule, ObjectEntity @object, string trigger, string occurrence, int depth, string snapshot)
        {
            return ModelHub.TryEnqueueAutomationJob(CreateJob(rule, @object, trigger, occurrence, depth, snapshot)) ? 1 : 0;
        }

        /// <summary>
        /// Returns the pending job of one rule for one object.
        /// </summary>
        /// <param name="rule">The rule.</param>
        /// <param name="object">The object.</param>
        /// <param name="trigger">The trigger.</param>
        /// <param name="occurrence">The occurrence.</param>
        /// <param name="depth">The depth of the chain the job belongs to.</param>
        /// <param name="snapshot">The event as JSON, or <see langword="null"/> for one that carries nothing.</param>
        /// <returns>The job, not stored yet.</returns>
        private static AutomationJob CreateJob(AutomationRule rule, ObjectEntity @object, string trigger, string occurrence, int depth, string snapshot)
        {
            return new AutomationJob
            {
                Id = Guid.NewGuid(),
                RuleId = rule.Id,
                ObjectId = @object.Id,
                WorkspaceId = @object.WorkspaceId,
                Event = snapshot ?? AutomationEventSnapshot.Write(new AutomationEvent { Trigger = trigger, ObjectId = @object.Id, Occurrence = occurrence }),
                Trigger = trigger,
                Deduplication = Truncate($"{rule.Id:N}:{occurrence}", 256),
                Depth = depth,
                // the job runs the script as it was when the event happened; CompletedActions
                // counts its lines, so an edit of the rule cannot shift them under a retry
                Actions = rule.Actions,
                State = AutomationJobState.Pending,
                NextAttempt = DateTime.UtcNow,
                Version = Guid.NewGuid(),
                Created = DateTime.UtcNow,
                Updated = DateTime.UtcNow
            };
        }

        /// <summary>
        /// Runs the jobs that are due.
        /// </summary>
        /// <param name="limit">How many jobs to run at most.</param>
        /// <returns>How many jobs were run.</returns>
        public int ProcessDue(int limit = 20)
        {
            var run = 0;

            // each job is claimed right before it runs, so its lease starts with its work:
            // claimed as a batch, the leases of the last jobs of a slow batch ran out before
            // they started, and a second worker took them over while this one still meant to
            foreach (var id in ModelHub.GetDueAutomationJobIds(DateTime.UtcNow, limit))
            {
                var job = ModelHub.ClaimAutomationJob(id, _worker, DateTime.UtcNow, Lease);

                if (job is null)
                {
                    continue;
                }

                Run(job);
                run++;
            }

            return run;
        }

        /// <summary>
        /// Evaluates the scheduled rules whose time has come.
        /// </summary>
        /// <param name="now">The current time.</param>
        /// <returns>How many jobs were queued.</returns>
        public int RunSchedules(DateTime now)
        {
            var queued = 0;

            foreach (var rule in ModelHub.GetAutomationRules())
            {
                var trigger = AutomationHub.AutomationTriggerManager.Get(rule.Trigger);

                if (rule.State != AutomationRuleState.Active || trigger?.Scheduled != true || rule.NextRun > now)
                {
                    continue;
                }

                try
                {
                    queued += IsSla(rule)
                        ? ScheduleSla(rule, now)
                        : ScheduleInterval(rule, now);
                }
                catch (Exception ex)
                {
                    _httpServerContext?.Log?.Exception(ex);
                }

                rule.NextRun = now + Interval(rule);
                ModelHub.UpdateAutomationRule(rule);
            }

            return queued;
        }

        /// <summary>
        /// Returns how many objects a start by hand would run a rule for.
        /// </summary>
        /// <param name="ruleId">The rule.</param>
        /// <param name="workspaceId">The workspace it is started from.</param>
        /// <returns>The number of objects; 0 for a rule that does not act in the workspace.</returns>
        public int CountStart(Guid ruleId, Guid workspaceId)
        {
            return Startable(ModelHub.GetAutomationRule(ruleId), workspaceId, DateTime.UtcNow).Select(x => x.Object.Id).Distinct().Count();
        }

        /// <summary>
        /// Starts a rule by hand, whatever its trigger: queues a job for every object it covers
        /// and its condition holds for.
        /// </summary>
        /// <param name="ruleId">The rule.</param>
        /// <param name="workspaceId">The workspace it is started from; an inherited rule runs for its objects only.</param>
        /// <param name="runId">The run, so that a start delivered twice queues nothing the second time.</param>
        /// <param name="actorId">The account that starts it.</param>
        /// <returns>How many jobs were queued.</returns>
        public int Start(Guid ruleId, Guid workspaceId, Guid runId, Guid actorId)
        {
            var rule = ModelHub.GetAutomationRule(ruleId);
            var jobs = new List<AutomationJob>();

            foreach (var (@object, subjects, key, data) in Startable(rule, workspaceId, DateTime.UtcNow))
            {
                var occurrence = $"manual:{runId:N}:{@object.Id:N}{key}";
                var snapshot = AutomationEventSnapshot.Write(new AutomationEvent
                {
                    Trigger = rule.Trigger,
                    ObjectId = @object.Id,
                    Subjects = subjects,
                    Occurrence = occurrence,
                    ActorId = actorId,
                    Data = data
                });

                jobs.Add(CreateJob(rule, @object, rule.Trigger, occurrence, 0, snapshot));
            }

            if (!ModelHub.TryEnqueueAutomationJobs(jobs))
            {
                return 0;
            }

            RuleStarted?.Invoke(this, rule);

            return jobs.Count;
        }

        /// <summary>
        /// Returns what a start by hand runs a rule for: the objects of its scope its condition
        /// holds for, and for a rule on a service level those whose target is in the state the
        /// rule waits for. The workspace's own rule runs wherever it acts, an inherited one in
        /// the workspace alone - its administrator does not administer the base.
        /// </summary>
        /// <param name="rule">The rule, or <see langword="null"/>.</param>
        /// <param name="workspaceId">The workspace it is started from.</param>
        /// <param name="now">The current time.</param>
        /// <returns>The objects with what the event is about, the rest of its key and its data.</returns>
        private static IEnumerable<(ObjectEntity Object, IReadOnlyCollection<string> Subjects, string Key, JsonObject Data)> Startable(AutomationRule rule, Guid workspaceId, DateTime now)
        {
            if (rule?.State != AutomationRuleState.Active)
            {
                return [];
            }

            var objects = Matching(rule, rule.WorkspaceId == workspaceId ? null : workspaceId);

            return IsSla(rule)
                ? Missed(rule, objects, now).Select(x => (x.Object, x.Subjects, $":{x.Key}", x.Data))
                : objects.Select(x => (x, (IReadOnlyCollection<string>)[], string.Empty, (JsonObject)null));
        }

        /// <summary>
        /// Puts a failed job back into the queue, with its attempts reset.
        /// </summary>
        /// <param name="jobId">The job.</param>
        /// <returns>The job, or <see langword="null"/> when it is unknown or not failed.</returns>
        public AutomationJob Retry(Guid jobId)
        {
            var job = ModelHub.GetAutomationJob(jobId);

            if (job is null || job.State != AutomationJobState.Failed)
            {
                return null;
            }

            // the actions already done stay done; the job continues after the last one, in the
            // script it was queued with - not in the rule's current text, which may have changed
            job.State = AutomationJobState.Pending;
            job.Attempts = 0;
            job.NextAttempt = DateTime.UtcNow;
            job.LockedBy = null;
            job.LockedUntil = null;
            ModelHub.UpdateAutomationJob(job);

            return job;
        }

        /// <summary>
        /// Returns the jobs of the rules of a workspace and the jobs inherited rules ran in it,
        /// newest first.
        /// </summary>
        /// <param name="workspaceId">The workspace, or <see langword="null"/> for all.</param>
        /// <param name="state">The state, or <see langword="null"/> for any.</param>
        /// <param name="limit">How many jobs to return at most.</param>
        /// <returns>The jobs.</returns>
        public IReadOnlyList<AutomationJob> GetJobs(Guid? workspaceId, AutomationJobState? state, int limit)
        {
            var rules = workspaceId is null
                ? null
                : ModelHub.GetAutomationRules(workspaceId).Select(x => x.Id).ToList();

            // the jobs of the workspace's own rules wherever they acted, and the jobs inherited
            // rules ran in the workspace
            return ModelHub.GetAutomationJobs(rules, workspaceId, state, limit);
        }

        /// <summary>
        /// Returns the rules acting in a workspace: its own and those it inherits from its
        /// bases, without the ones an override replaces; disabled rules included.
        /// </summary>
        /// <param name="workspaceId">The workspace.</param>
        /// <returns>The rules, the workspace's own first.</returns>
        public IReadOnlyList<AutomationRule> GetEffectiveRules(Guid workspaceId)
        {
            return AutomationInheritance.Effective(CoreHub.WorkspaceManager.GetWorkspace(workspaceId));
        }

        /// <summary>
        /// Returns the rules a workspace inherits from its bases, whether they act there or an
        /// override of the workspace replaces them.
        /// </summary>
        /// <param name="workspaceId">The workspace.</param>
        /// <returns>The inherited rules, the closest base's first.</returns>
        public IReadOnlyList<AutomationRule> GetInheritedRules(Guid workspaceId)
        {
            return [.. AutomationInheritance.Reaching(CoreHub.WorkspaceManager.GetWorkspace(workspaceId)).Where(x => x.WorkspaceId != workspaceId)];
        }

        /// <summary>
        /// Returns the ids of the rules an identity marked as favorites.
        /// </summary>
        /// <param name="identityId">The identity; <see cref="Guid.Empty"/> has none.</param>
        /// <returns>The ids, possibly none.</returns>
        public IReadOnlySet<Guid> GetFavoriteRuleIds(Guid identityId)
        {
            return identityId == Guid.Empty ? new HashSet<Guid>() : ModelHub.GetFavoriteAutomationRuleIds(identityId);
        }

        /// <summary>
        /// Marks a rule as a favorite of an identity, or takes the mark away. The mark is
        /// personal and no change of the rule: it is neither audited nor journaled.
        /// </summary>
        /// <param name="identityId">The identity; <see cref="Guid.Empty"/> marks nothing.</param>
        /// <param name="ruleId">The rule.</param>
        /// <param name="favorite">Whether the rule is a favorite.</param>
        /// <returns><see langword="true"/> when the mark was stored; <see langword="false"/> when the identity or the rule does not exist.</returns>
        public bool SetFavorite(Guid identityId, Guid ruleId, bool favorite)
        {
            return identityId != Guid.Empty && ModelHub.UpsertAutomationRuleBookmark(identityId, ruleId, favorite) is not null;
        }

        /// <summary>
        /// Returns the execution log of a job.
        /// </summary>
        /// <param name="jobId">The job.</param>
        /// <returns>The entries in the order the statements ran.</returns>
        public IReadOnlyList<AutomationJobStep> GetJobSteps(Guid jobId)
        {
            return ModelHub.GetAutomationJobSteps(jobId);
        }

        /// <summary>
        /// Subscribes to the events the triggers are raised from and records the rules' changes
        /// and the failed jobs in the audit log. Called once at start-up; calling it again does
        /// nothing.
        /// </summary>
        public void Connect()
        {
            lock (_gate)
            {
                if (_connected)
                {
                    return;
                }

                _connected = true;
            }

            CoreHub.CommitManager.CommitAdded += (_, commit) => Capture(() => OnCommit(commit));
            CoreHub.WorkflowManager.TransitionExecuted += (_, result) => Capture(() => OnTransition(result));
            CoreHub.CommentManager.CommentAdded += (_, comment) => Capture(() => OnComment(comment));
            CoreHub.ApprovalManager.ApprovalOccurred += (_, occurrence) => Capture(() => OnApproval(occurrence));

            ConnectAudit();
        }

        /// <summary>
        /// Turns an occurrence of an approval into the <c>approval.*</c> trigger it stands for.
        /// </summary>
        /// <param name="occurrence">The occurrence.</param>
        private void OnApproval(KleeneStar.Core.WebApproval.ApprovalOccurrence occurrence)
        {
            var approval = occurrence?.Approval;

            if (approval is null)
            {
                return;
            }

            JsonObject Data() => new()
            {
                ["approval"] = new JsonObject
                {
                    ["policy"] = approval.PolicyName,
                    ["state"] = approval.State.ToString().ToLowerInvariant(),
                    ["step"] = occurrence.StepName
                }
            };

            var @event = occurrence.Kind switch
            {
                KleeneStar.Core.WebApproval.ApprovalOccurrenceKind.Requested => new AutomationEvent { Trigger = AutomationTriggerManager.ApprovalRequested, ObjectId = approval.ObjectId, Subjects = [approval.PolicyName], Occurrence = $"approval:{approval.Id:N}:requested", ActorId = occurrence.ActorId, Data = Data() },
                KleeneStar.Core.WebApproval.ApprovalOccurrenceKind.Completed => new AutomationEvent { Trigger = AutomationTriggerManager.ApprovalCompleted, ObjectId = approval.ObjectId, Subjects = [approval.State.ToString().ToLowerInvariant(), approval.PolicyName], Occurrence = $"approval:{approval.Id:N}:completed", ActorId = occurrence.ActorId, Data = Data() },
                // once per step: the occurrence names the step, so the next check queues nothing
                _ => new AutomationEvent { Trigger = AutomationTriggerManager.ApprovalOverdue, ObjectId = approval.ObjectId, Subjects = [occurrence.StepName, approval.PolicyName], Occurrence = $"approval:{approval.Id:N}:overdue:{approval.CurrentStep}", Data = Data() }
            };

            Raise(@event);
        }

        /// <summary>
        /// Records the rules' lifecycle and the jobs that used their last attempt in the audit
        /// log - what the core's <c>AuditManager.Connect</c> does for its own managers, here
        /// because the core cannot name this one.
        /// </summary>
        private void ConnectAudit()
        {
            void Record(AuditCategory category, AuditAction action, object entity, AuditSeverity severity)
            {
                Capture(() => CoreHub.AuditManager?.RecordChange(category, action, entity, severity));
            }

            RuleAdded += (_, x) => Record(AuditCategory.Configuration, AuditAction.Created, x, AuditSeverity.Notice);
            RuleUpdated += (_, x) => Record(AuditCategory.Configuration, AuditAction.Updated, x, AuditSeverity.Notice);
            RuleRemoved += (_, x) => Record(AuditCategory.Configuration, AuditAction.Deleted, x, AuditSeverity.Critical);
            RuleStarted += (_, x) => Record(AuditCategory.Configuration, AuditAction.Invoked, x, AuditSeverity.Notice);

            // a job that used its last attempt is something an operator has to look at
            JobFailed += (_, x) => Record(AuditCategory.Configuration, AuditAction.Updated, x, AuditSeverity.Warning);
        }

        /// <summary>
        /// Runs a capture without letting a failure reach the write that raised the event: the
        /// write was legitimate, and a rule not being told is the smaller fault.
        /// </summary>
        /// <param name="capture">The capture.</param>
        private void Capture(Action capture)
        {
            try
            {
                capture();
            }
            catch (Exception ex)
            {
                _httpServerContext?.Log?.Exception(ex);
            }
        }

        /// <summary>
        /// Raises <c>object.created</c> or <c>object.updated</c> from a commit.
        /// </summary>
        /// <param name="commit">The commit.</param>
        private void OnCommit(Commit commit)
        {
            if (commit is null)
            {
                return;
            }

            var trigger = commit.Type == CommitType.Created ? AutomationTriggerManager.ObjectCreated : AutomationTriggerManager.ObjectUpdated;
            var changes = new JsonObject();
            var subjects = new List<string>();

            // what changed, from what to what: the flow reads it as changes.<field>.from / .to
            foreach (var change in commit.Changes ?? [])
            {
                var name = change.Field?.Name ?? (change.FieldId is Guid fieldId ? CoreHub.FieldManager.GetField(fieldId)?.Name : null) ?? change.Name;

                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                if (!subjects.Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    subjects.Add(name);
                }

                var from = changes[name]?["from"]?.GetValue<string>() ?? change.OldValue;

                changes[name] = new JsonObject { ["field"] = name, ["from"] = from, ["to"] = change.NewValue };
            }

            Raise(new AutomationEvent
            {
                Trigger = trigger,
                ObjectId = commit.ObjectId,
                Subjects = subjects,
                Occurrence = $"commit:{commit.Id:N}",
                ActorId = commit.CreatedById ?? Guid.Empty,
                Data = new JsonObject { ["changes"] = changes }
            });
        }

        /// <summary>
        /// Raises <c>transition.executed</c> from a completed move.
        /// </summary>
        /// <param name="result">The move.</param>
        private void OnTransition(WorkflowTransitionResult result)
        {
            if (result?.Outcome != WorkflowTransitionOutcome.Executed || result.Target is null)
            {
                return;
            }

            Raise(new AutomationEvent
            {
                Trigger = AutomationTriggerManager.TransitionExecuted,
                ObjectId = result.ObjectId,
                Subjects = [result.Target.Name],
                Occurrence = $"transition:{result.ObjectId:N}:{result.Target.Id:N}:{DateTime.UtcNow.Ticks}",
                Data = new JsonObject
                {
                    ["transition"] = new JsonObject { ["from"] = result.Source?.Name, ["to"] = result.Target.Name }
                }
            });
        }

        /// <summary>
        /// Raises <c>comment.added</c> from a new comment.
        /// </summary>
        /// <param name="comment">The comment.</param>
        private void OnComment(Comment comment)
        {
            if (comment is null)
            {
                return;
            }

            Raise(new AutomationEvent
            {
                Trigger = AutomationTriggerManager.CommentAdded,
                ObjectId = comment.ObjectId,
                Subjects = [comment.Visibility == CommentVisibility.InternalTeam ? "internal" : "public"],
                Occurrence = $"comment:{comment.Id:N}",
                ActorId = comment.AuthorId,
                Data = new JsonObject
                {
                    ["comment"] = new JsonObject
                    {
                        ["text"] = KleeneStar.Core.WebControl.ProseText.ToPlainText(comment.Content),
                        ["internal"] = comment.Visibility == CommentVisibility.InternalTeam,
                        ["author"] = comment.AuthorId == Guid.Empty ? null : comment.AuthorId.ToString()
                    }
                }
            });
        }

        /// <summary>
        /// Checks whether an active rule covers the object's current workspace and class.
        /// </summary>
        /// <param name="rule">The rule selected for the event or job.</param>
        /// <param name="object">The current object, or <see langword="null"/> if it was removed.</param>
        /// <returns>True when the rule can act on the object.</returns>
        private static bool AppliesTo(AutomationRule rule, ObjectEntity @object)
        {
            return IsActiveFor(rule, @object)
                && MayActIn(rule, @object.WorkspaceId);
        }

        /// <summary>
        /// Determines whether a rule acts in a workspace right now. The content of an archived one
        /// is read-only, for a job that was queued before as well.
        /// </summary>
        /// <param name="rule">The rule.</param>
        /// <param name="workspaceId">The workspace.</param>
        /// <returns><see langword="true"/> when it may change the workspace's objects.</returns>
        private static bool MayActIn(AutomationRule rule, Guid workspaceId)
        {
            return !WorkspaceArchive.IsArchived(workspaceId)
                && AutomationInheritance.ActsIn(rule, CoreHub.WorkspaceManager.GetWorkspace(workspaceId));
        }

        /// <summary>
        /// Checks whether a rule is active and covers the object's class - its own class or one
        /// derived from it - leaving aside in which workspace it acts.
        /// </summary>
        /// <param name="rule">The rule.</param>
        /// <param name="object">The object, or <see langword="null"/>.</param>
        /// <returns>True when the rule reacts to the object's class.</returns>
        private static bool IsActiveFor(AutomationRule rule, ObjectEntity @object)
        {
            return rule?.State == AutomationRuleState.Active
                && @object is not null
                && AutomationInheritance.Covers(rule, @object.ClassId);
        }

        /// <summary>
        /// Runs one claimed job.
        /// </summary>
        /// <param name="job">The job.</param>
        private void Run(AutomationJob job)
        {
            var rule = ModelHub.GetAutomationRule(job.RuleId);
            ObjectEntity @object;

            using (CoreHub.SecurityLevelManager?.BeginUnrestricted())
            {
                @object = CoreHub.ObjectManager.GetObject(job.ObjectId);
            }

            if (!AppliesTo(rule, @object))
            {
                Finish(job, AutomationJobState.Skipped, null, _worker);
                return;
            }

            if (job.Actions is null)
            {
                // a job queued before the scripts were frozen: safe to freeze now while nothing
                // has run; once actions are done, the rule's current text may no longer be the
                // script they were counted against, and continuing could skip a failed action
                if (job.CompletedActions > 0)
                {
                    Finish(job, AutomationJobState.Failed, $"The job was queued before its script was recorded and {job.CompletedActions} of its actions are done; the rule may have changed since, so it is not continued.", _worker);
                    return;
                }

                job.Actions = rule.Actions ?? string.Empty;
            }

            var flow = AutomationFlow.Parse(job.Actions);

            // the rule was valid when it was saved; a flow that no longer reads - an action of a
            // plugin that is gone - waits for somebody instead of failing five times
            if (flow.Problems.Count > 0)
            {
                Finish(job, AutomationJobState.Failed, $"The flow cannot be read: {string.Join(" ", flow.Problems)}", _worker);
                JobFailed?.Invoke(this, job);
                return;
            }

            var actor = rule.RunAsId ?? rule.CreatedById ?? Guid.Empty;
            var previous = _running.Value;
            var lost = 0;

            _running.Value = job;

            // the lease is renewed while the job runs, however long an action takes; a renewal
            // that finds the job held by another worker marks it lost, and the job stops before
            // its next action and writes nothing more
            using var heartbeat = new Timer(_ =>
            {
                try
                {
                    if (ModelHub.RenewAutomationJob(job.Id, _worker, DateTime.UtcNow, Lease) is null)
                    {
                        Interlocked.Exchange(ref lost, 1);
                    }
                }
                catch (Exception ex)
                {
                    // a failed renewal is retried by the next tick; the lease still has time
                    _componentHub?.LogManager?.DefaultLog?.Warning($"The lease of automation job {job.Id} could not be renewed: {ex.Message}");
                }
            }, null, LeaseRenewal, LeaseRenewal);

            bool Holds()
            {
                if (Volatile.Read(ref lost) == 1 || ModelHub.RenewAutomationJob(job.Id, _worker, DateTime.UtcNow, Lease) is null)
                {
                    Interlocked.Exchange(ref lost, 1);
                    _componentHub?.LogManager?.DefaultLog?.Warning($"Automation job {job.Id} was taken over by another worker; this worker stops it.");

                    return false;
                }

                return true;
            }

            // whether the rule acts in a workspace, asked once per workspace of the run: the
            // objects of a loop are mostly in one
            var reach = new Dictionary<Guid, bool>();

            bool InReach(ObjectEntity target)
            {
                if (!reach.TryGetValue(target.WorkspaceId, out var acts))
                {
                    reach[target.WorkspaceId] = acts = MayActIn(rule, target.WorkspaceId);
                }

                return acts;
            }

            var interpreter = new AutomationInterpreter(new AutomationRunContext
            {
                Job = job,
                Rule = rule,
                ActorId = actor,
                Holds = Holds,
                InScope = x => AppliesTo(rule, x),
                InReach = InReach,
                Save = steps =>
                {
                    if (ModelHub.UpdateAutomationJob(job, _worker, steps))
                    {
                        return true;
                    }

                    Interlocked.Exchange(ref lost, 1);

                    return false;
                }
            });

            try
            {
                using var identity = actor == Guid.Empty ? null : CoreHub.SessionManager.BeginIdentity(actor);
                using var unrestricted = CoreHub.SecurityLevelManager?.BeginUnrestricted();
                using var silent = CoreHub.BeginSilentNotifications();
                using var activity = CoreHub.AuditManager?.BeginActivity(AuditOrigin.Automation, actor, $"automation:{rule.Id:N}");

                interpreter.Run(flow);

                heartbeat.Change(Timeout.Infinite, Timeout.Infinite);
                interpreter.Record();
                Finish(job, AutomationJobState.Succeeded, null, _worker, interpreter.TakePending());
            }
            catch (AutomationStopException stop)
            {
                // a 'stop' of the flow, or the object left the rule's scope
                heartbeat.Change(Timeout.Infinite, Timeout.Infinite);
                interpreter.Record();
                Finish(job, stop.State, stop.Reason, _worker, interpreter.TakePending());

                if (stop.State == AutomationJobState.Failed)
                {
                    JobFailed?.Invoke(this, job);
                }
            }
            catch (AutomationLostException)
            {
                heartbeat.Change(Timeout.Infinite, Timeout.Infinite);
                Interlocked.Exchange(ref lost, 1);
            }
            catch (Exception ex)
            {
                heartbeat.Change(Timeout.Infinite, Timeout.Infinite);

                if (Volatile.Read(ref lost) == 0)
                {
                    interpreter.LogFailure(ex);
                    interpreter.Record();
                    Fail(job, ex, interpreter.TakePending());
                }
            }
            finally
            {
                _running.Value = previous;
            }
        }

        /// <summary>
        /// Ends a job.
        /// </summary>
        /// <param name="job">The job.</param>
        /// <param name="state">Its final state.</param>
        /// <param name="error">The error to keep, or <see langword="null"/>.</param>
        /// <param name="worker">The worker that must still hold the job, or <see langword="null"/> for no check.</param>
        /// <param name="steps">The log entries written with the outcome, or <see langword="null"/>.</param>
        private static void Finish(AutomationJob job, AutomationJobState state, string error, string worker, IReadOnlyCollection<AutomationJobStep> steps = null)
        {
            job.State = state;
            job.LastError = error;
            job.LockedBy = null;
            job.LockedUntil = null;
            ModelHub.UpdateAutomationJob(job, worker, steps);
        }

        /// <summary>
        /// Records a failed attempt: retried later with a growing delay, or parked after the last.
        /// </summary>
        /// <param name="job">The job.</param>
        /// <param name="error">The failure.</param>
        /// <param name="steps">The log entries written with the failure, or <see langword="null"/>.</param>
        private void Fail(AutomationJob job, Exception error, IReadOnlyCollection<AutomationJobStep> steps = null)
        {
            var message = (error is System.Reflection.TargetInvocationException { InnerException: { } inner } ? inner : error)?.Message;

            if (job.Attempts >= MaxAttempts)
            {
                Finish(job, AutomationJobState.Failed, message, _worker, steps);
                JobFailed?.Invoke(this, job);

                return;
            }

            job.State = AutomationJobState.Pending;
            job.LastError = message;
            job.LockedBy = null;
            job.LockedUntil = null;
            job.NextAttempt = DateTime.UtcNow + Backoff(job.Attempts);
            ModelHub.UpdateAutomationJob(job, _worker, steps);
        }

        /// <summary>
        /// Returns the delay before the next attempt: 30 seconds, quadrupled per attempt.
        /// </summary>
        /// <param name="attempts">The attempts made.</param>
        /// <returns>The delay.</returns>
        public static TimeSpan Backoff(int attempts)
        {
            return TimeSpan.FromSeconds(30 * Math.Pow(4, Math.Max(0, attempts - 1)));
        }

        /// <summary>
        /// Queues a job for every object of a scheduled rule's scope its condition holds for,
        /// once per interval.
        /// </summary>
        /// <param name="rule">The rule.</param>
        /// <param name="now">The current time.</param>
        /// <returns>How many jobs were queued.</returns>
        private int ScheduleInterval(AutomationRule rule, DateTime now)
        {
            var interval = Interval(rule);
            var bucket = now.Ticks / interval.Ticks;
            var queued = 0;

            // the rule's own jobs, not an event every rule of the workspace hears: another
            // scheduled rule runs on its own interval
            foreach (var @object in Matching(rule))
            {
                queued += Enqueue(rule, @object, rule.Trigger, $"schedule:{@object.Id:N}:{bucket}", 0, null);
            }

            return queued;
        }

        /// <summary>
        /// Queues a job for every object of the rule's scope with a missed service level target -
        /// once per target and cycle, however long it stays missed.
        /// </summary>
        /// <param name="rule">The rule.</param>
        /// <param name="now">The current time.</param>
        /// <returns>How many jobs were queued.</returns>
        private int ScheduleSla(AutomationRule rule, DateTime now)
        {
            // a breach is announced once per target and cycle, and so is the warning before it
            var prefix = string.Equals(rule.Trigger, AutomationTriggerManager.SlaAtRisk, StringComparison.OrdinalIgnoreCase) ? "slarisk" : "sla";
            var queued = 0;

            foreach (var (@object, subjects, key, data) in Missed(rule, Matching(rule), now))
            {
                var occurrence = $"{prefix}:{@object.Id:N}:{key}";
                var snapshot = AutomationEventSnapshot.Write(new AutomationEvent
                {
                    Trigger = rule.Trigger,
                    ObjectId = @object.Id,
                    Subjects = subjects,
                    Occurrence = occurrence,
                    Data = data
                });

                queued += Enqueue(rule, @object, rule.Trigger, occurrence, 0, snapshot);
            }

            return queued;
        }

        /// <summary>
        /// Determines whether a rule runs on a service level: one missed or one at risk.
        /// </summary>
        /// <param name="rule">The rule.</param>
        /// <returns><see langword="true"/> for a rule on an <c>sla.*</c> trigger.</returns>
        private static bool IsSla(AutomationRule rule)
        {
            return string.Equals(rule.Trigger, AutomationTriggerManager.SlaBreached, StringComparison.OrdinalIgnoreCase)
                || string.Equals(rule.Trigger, AutomationTriggerManager.SlaAtRisk, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Returns the service level targets of objects that are in the state a rule waits for:
        /// missed, or at risk.
        /// </summary>
        /// <param name="rule">The rule, on an <c>sla.*</c> trigger.</param>
        /// <param name="objects">The objects.</param>
        /// <param name="now">The current time.</param>
        /// <returns>The objects with the names of target and agreement, the target and cycle as a key, and the data of the event.</returns>
        private static IEnumerable<(ObjectEntity Object, IReadOnlyCollection<string> Subjects, string Key, JsonObject Data)> Missed(AutomationRule rule, IEnumerable<ObjectEntity> objects, DateTime now)
        {
            var wanted = string.Equals(rule.Trigger, AutomationTriggerManager.SlaAtRisk, StringComparison.OrdinalIgnoreCase) ? TypeStatusSla.AtRisk : TypeStatusSla.Violated;

            foreach (var @object in objects)
            {
                foreach (var (policy, target, evaluation) in SlaEvaluations.For(@object, now))
                {
                    if (evaluation.Status != wanted || !AutomationTriggerManager.Matches(rule.TriggerParameter, [target.Name, policy.Name]))
                    {
                        continue;
                    }

                    yield return (@object, [target.Name, policy.Name], $"{target.Id:N}:{evaluation.Cycle}", new JsonObject { ["sla"] = new JsonObject { ["agreement"] = policy.Name, ["target"] = target.Name } });
                }
            }
        }

        /// <summary>
        /// Returns the active objects a rule applies to.
        /// </summary>
        /// <param name="rule">The rule.</param>
        /// <param name="workspaceId">The only workspace to look at, or <see langword="null"/> for every one the rule acts in.</param>
        /// <returns>The objects.</returns>
        private static List<ObjectEntity> Scope(AutomationRule rule, Guid? workspaceId = null)
        {
            using var unrestricted = CoreHub.SecurityLevelManager?.BeginUnrestricted();

            var objects = new List<ObjectEntity>();
            var covered = new Dictionary<Guid, bool>();

            // the rule's workspace and every derived one it acts in; an archived one is read-only
            foreach (var workspace in AutomationInheritance.Workspaces(rule).Where(x => x.State == WorkspaceState.Active && (workspaceId is null || x.Id == workspaceId)))
            {
                var query = new Query<ObjectEntity>().WhereEquals(x => x.WorkspaceId, workspace.Id);

                foreach (var @object in CoreHub.ObjectManager.GetObjects(query))
                {
                    if (@object.State != WorkspaceState.Active)
                    {
                        continue;
                    }

                    if (!covered.TryGetValue(@object.ClassId, out var covers))
                    {
                        covered[@object.ClassId] = covers = AutomationInheritance.Covers(rule, @object.ClassId);
                    }

                    if (covers)
                    {
                        objects.Add(@object);
                    }
                }
            }

            return objects;
        }

        /// <summary>
        /// Determines whether a rule's condition holds for an object.
        /// </summary>
        /// <param name="rule">The rule.</param>
        /// <param name="object">The object.</param>
        /// <returns><see langword="true"/> when the rule has no condition or it holds.</returns>
        private static bool Holds(AutomationRule rule, ObjectEntity @object)
        {
            return Condition(rule)(@object);
        }

        /// <summary>
        /// Returns the objects of a rule's scope its condition holds for.
        /// </summary>
        /// <param name="rule">The rule.</param>
        /// <param name="workspaceId">The only workspace to look at, or <see langword="null"/> for every one the rule acts in.</param>
        /// <returns>The objects.</returns>
        private static IEnumerable<ObjectEntity> Matching(AutomationRule rule, Guid? workspaceId = null)
        {
            var condition = Condition(rule);

            return Scope(rule, workspaceId).Where(condition);
        }

        /// <summary>
        /// Returns a rule's condition as a compiled predicate. It is compiled once per version of
        /// the rule, unless it holds ids read from the database; a caller testing many objects
        /// asks for it once.
        /// </summary>
        /// <param name="rule">The rule.</param>
        /// <returns>The predicate.</returns>
        private static Func<ObjectEntity, bool> Condition(AutomationRule rule)
        {
            if (string.IsNullOrWhiteSpace(rule.Condition))
            {
                return _ => true;
            }

            var key = (rule.Id, rule.Updated, rule.Condition);

            if (_conditions.TryGetValue(key, out var known))
            {
                return known;
            }

            try
            {
                // a condition that stopped compiling - a relation type removed under it - matches
                // nothing rather than everything
                var compiled = WqlFilter.Compile<ObjectEntity>(rule.Condition, out var bound)?.Compile() ?? (_ => false);

                // linkedTo(...), within(...) and a condition on a field hold the ids read just
                // now, which the next event may find changed
                return bound ? compiled : _conditions.GetOrAdd(key, compiled);
            }
            catch (Exception)
            {
                return _ => false;
            }
        }

        /// <summary>
        /// Determines whether a rule runs on an interval, whose parameter is its period in
        /// minutes rather than a filter on what an event is about.
        /// </summary>
        /// <param name="rule">The rule.</param>
        /// <returns><see langword="true"/> for a rule on the schedule trigger.</returns>
        private static bool IsInterval(AutomationRule rule)
        {
            return string.Equals(rule.Trigger, AutomationTriggerManager.Schedule, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Returns how often a scheduled rule is evaluated.
        /// </summary>
        /// <param name="rule">The rule.</param>
        /// <returns>The interval.</returns>
        private static TimeSpan Interval(AutomationRule rule)
        {
            return string.Equals(rule.Trigger, AutomationTriggerManager.Schedule, StringComparison.OrdinalIgnoreCase)
                && int.TryParse(rule.TriggerParameter, NumberStyles.Integer, CultureInfo.InvariantCulture, out var minutes) && minutes > 0
                ? TimeSpan.FromMinutes(minutes)
                : SlaInterval;
        }

        /// <summary>
        /// Returns when a scheduled rule is first evaluated: right away. A rule on an event has
        /// no schedule.
        /// </summary>
        /// <param name="rule">The rule.</param>
        /// <param name="now">The current time.</param>
        /// <returns>The time, or <see langword="null"/>.</returns>
        private static DateTime? FirstRun(AutomationRule rule, DateTime now)
        {
            return AutomationHub.AutomationTriggerManager.Get(rule.Trigger)?.Scheduled == true ? now : null;
        }

        /// <summary>
        /// Refuses an invalid rule.
        /// </summary>
        /// <param name="rule">The rule.</param>
        /// <exception cref="ArgumentException">The rule is invalid; the message lists the problems.</exception>
        private void Require(AutomationRule rule)
        {
            var problems = Validate(rule);

            if (problems.Count > 0)
            {
                throw new ArgumentException(string.Join(" ", problems), nameof(rule));
            }
        }

        /// <summary>
        /// Shortens a key to a column's length.
        /// </summary>
        /// <param name="value">The key.</param>
        /// <param name="length">The length.</param>
        /// <returns>The key.</returns>
        private static string Truncate(string value, int length)
        {
            return value.Length <= length ? value : value[..length];
        }

        /// <summary>
        /// Releases resources held by this manager.
        /// </summary>
        public void Dispose()
        {
            GC.SuppressFinalize(this);
        }
    }
}
