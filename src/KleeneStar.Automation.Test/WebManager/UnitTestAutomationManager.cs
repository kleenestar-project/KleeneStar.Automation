using KleeneStar.Automation.WebAutomation;
using KleeneStar.Automation.WebManager;
using KleeneStar.Core.WebManager;
using KleeneStar.Model;
using KleeneStar.Model.Entities;
using ObjectEntity = KleeneStar.Model.Entities.Object;

namespace KleeneStar.Automation.Test.WebManager
{
    /// <summary>
    /// Tests the automation platform: rules queue a job per matching event, exactly once per
    /// occurrence; the queue runs the script, retries a failure with a growing delay and parks
    /// it after the last attempt; a lease that ran out is claimed again; a chain of rules
    /// reacting to each other stops; scheduled rules run once per interval.
    /// </summary>
    [Collection("NonParallelTests")]
    public class UnitTestAutomationManager
    {
        private static readonly Guid WorkspaceId = Guid.Parse("A070A000-0000-4000-8000-000000000001");
        private static readonly Guid ClassId = Guid.Parse("A070A000-0000-4000-8000-000000000002");
        private static readonly Guid OtherClassId = Guid.Parse("A070A000-0000-4000-8000-000000000003");
        private static readonly Guid AgentId = Guid.Parse("A070A000-0000-4000-8000-000000000004");
        private static readonly Guid ImpactFieldId = Guid.Parse("A070A000-0000-4000-8000-000000000005");

        /// <summary>
        /// Seeds a workspace with two classes, a text field and an agent.
        /// </summary>
        /// <param name="database">The per-test in-memory database name.</param>
        private static void Seed(string database)
        {
            AutomationHubFixture.Initialize(database);

            using var db = AutomationHubFixture.CreateDbContext(database);

            if (db.Workspaces.Any(x => x.Id == WorkspaceId))
            {
                return;
            }

            db.Workspaces.Add(new Workspace { Id = WorkspaceId, Key = "OPS", Name = "Operations" });
            db.Classes.Add(new Class { Id = ClassId, Name = "Incident", WorkspaceId = WorkspaceId });
            db.Classes.Add(new Class { Id = OtherClassId, Name = "Change", WorkspaceId = WorkspaceId });
            db.Fields.Add(new Field { Id = ImpactFieldId, Name = "Impact", ClassId = ClassId, FieldType = FieldType.Text, State = FieldState.Active });
            db.Identities.Add(new Identity { Id = AgentId, Name = "Agent", UserName = "agent", Email = "agent@example.com", PasswordHash = "x" });
            db.SaveChanges();
        }

        /// <summary>
        /// Creates an object directly, without raising an event.
        /// </summary>
        /// <param name="database">The database.</param>
        /// <param name="classIds">The class.</param>
        /// <param name="summary">The summary.</param>
        /// <returns>The object id.</returns>
        private static Guid Object(string database, Guid classId, string summary)
        {
            var id = Guid.NewGuid();

            using var db = AutomationHubFixture.CreateDbContext(database);

            db.Objects.Add(new ObjectEntity(id) { Key = "OPS-" + Random.Shared.Next(1000, 9999), Summary = summary, WorkspaceId = WorkspaceId, ClassId = classId });
            db.SaveChanges();

            return id;
        }

        /// <summary>
        /// Adds a rule.
        /// </summary>
        /// <param name="trigger">The trigger.</param>
        /// <param name="actions">The script.</param>
        /// <param name="condition">The WQL condition, or <see langword="null"/>.</param>
        /// <param name="parameter">The trigger parameter, or <see langword="null"/>.</param>
        /// <param name="classIds">The class, or <see langword="null"/>.</param>
        /// <returns>The rule.</returns>
        private static AutomationRule Rule(string trigger, string actions, string condition = null, string parameter = null, Guid? classId = null)
        {
            var rule = new AutomationRule
            {
                Name = "rule " + Guid.NewGuid().ToString("N")[..6],
                WorkspaceId = WorkspaceId,
                ClassIds = classId is Guid narrowed ? [narrowed] : [],
                Trigger = trigger,
                TriggerParameter = parameter,
                Condition = condition,
                Actions = actions,
                RunAsId = AgentId,
                State = AutomationRuleState.Active
            };

            AutomationHub.AutomationManager.AddRule(rule);

            return rule;
        }

        /// <summary>
        /// Returns the jobs of a rule.
        /// </summary>
        /// <param name="rule">The rule.</param>
        /// <returns>The jobs.</returns>
        private static IReadOnlyList<AutomationJob> JobsOf(AutomationRule rule)
        {
            return ModelHub.GetAutomationJobs([rule.Id], null, 100);
        }

        /// <summary>
        /// The collection of the linked objects counts active and confirmed relations, as every
        /// other reader of the relations does, and leaves obsolete ones out.
        /// </summary>
        /// <param name="status">The status of the relation.</param>
        /// <param name="expected">The number of linked objects.</param>
        [Theory]
        [InlineData(WebExpress.WebApp.WebRelation.RelationStatus.Active, 1)]
        [InlineData(WebExpress.WebApp.WebRelation.RelationStatus.Confirmed, 1)]
        [InlineData(WebExpress.WebApp.WebRelation.RelationStatus.Obsolete, 0)]
        public void Linked_LeavesOutObsoleteRelations(WebExpress.WebApp.WebRelation.RelationStatus status, int expected)
        {
            // arrange
            var database = nameof(Linked_LeavesOutObsoleteRelations) + status;
            Seed(database);

            var objectId = Object(database, ClassId, "Mail server down");
            var causeId = Object(database, OtherClassId, "The cause");
            CoreHub.ObjectRelationManager.Add(new ObjectRelation(Guid.NewGuid()) { SourceObjectId = causeId, TargetObjectId = objectId, TypeKey = "blocks", Status = status });

            var context = new KleeneStar.Automation.WebAutomation.AutomationCollectionContext { Target = CoreHub.ObjectManager.GetObject(objectId), WorkspaceId = WorkspaceId, Limit = 10 };

            // act
            var linked = new KleeneStar.Automation.WebAutomation.Collections.LinkedCollection().Items(context, "");

            // validation
            Assert.Equal(expected, linked.Count());
        }

        /// <summary>
        /// A condition that asks for ids - the relations of an object, a field - is answered anew
        /// for every event, not with what held when the rule was first tested.
        /// </summary>
        /// <param name="condition">The condition, false until the object is linked and its field written.</param>
        [Theory]
        [InlineData("hasLink()")]
        [InlineData("Summary ~ \"mail\" and hasLink()")]
        [InlineData("linkedWith(Summary ~ \"cause\")")]
        public void Raise_AsksRelationsAnew(string condition)
        {
            // arrange
            var database = nameof(Raise_AsksRelationsAnew) + condition;
            Seed(database);

            var objectId = Object(database, ClassId, "Mail server down");
            var causeId = Object(database, OtherClassId, "The cause");
            var rule = Rule(AutomationTriggerManager.ObjectCreated, "assign agent", condition: condition);
            AutomationEvent happened(int occurrence) => new() { Trigger = AutomationTriggerManager.ObjectCreated, ObjectId = objectId, Occurrence = $"commit:{occurrence}" };
            var relation = new ObjectRelation(Guid.NewGuid()) { SourceObjectId = causeId, TargetObjectId = objectId, TypeKey = "blocks" };

            // act
            var unlinked = AutomationHub.AutomationManager.Raise(happened(1));
            CoreHub.ObjectRelationManager.Add(relation);
            var linked = AutomationHub.AutomationManager.Raise(happened(2));
            CoreHub.ObjectRelationManager.Remove(relation);
            var unlinkedAgain = AutomationHub.AutomationManager.Raise(happened(3));

            // validation
            Assert.Equal(0, unlinked);
            Assert.Equal(1, linked);
            Assert.Equal(0, unlinkedAgain);
            Assert.Single(JobsOf(rule));
        }

        /// <summary>
        /// A condition that was valid when the rule was saved and no longer compiles, because the
        /// relation type it names was removed, matches nothing rather than everything.
        /// </summary>
        /// <param name="condition">The condition, naming the type that is removed.</param>
        /// <param name="before">The jobs queued while the type exists.</param>
        [Theory]
        [InlineData("hasLink(\"temporal\")", 0)]
        [InlineData("not hasLink(\"temporal\")", 1)]
        [InlineData("Summary ~ \"printer\" and hasLink(\"temporal\")", 0)]
        public void Raise_BrokenConditionMatchesNothing(string condition, int before)
        {
            // arrange
            var database = nameof(Raise_BrokenConditionMatchesNothing) + condition;
            Seed(database);

            ModelHub.Store(new ObjectRelationType { Id = Guid.NewGuid(), Key = "temporal", Label = "temporal", InverseLabel = "temporal" });

            var objectId = Object(database, ClassId, "Mail server down");
            Rule(AutomationTriggerManager.ObjectCreated, "assign agent", condition: condition);
            AutomationEvent happened(int occurrence) => new() { Trigger = AutomationTriggerManager.ObjectCreated, ObjectId = objectId, Occurrence = $"commit:{occurrence}" };

            // act
            var valid = AutomationHub.AutomationManager.Raise(happened(1));
            ModelHub.RemoveObjectRelationType("temporal");
            var broken = AutomationHub.AutomationManager.Raise(happened(2));

            // validation
            Assert.Equal(before, valid);
            Assert.Equal(0, broken);
        }

        /// <summary>
        /// An event queues one job per matching rule, and a second delivery of the same occurrence
        /// queues none; a rule of another trigger, another class, a failing condition or a
        /// disabled rule queues nothing.
        /// </summary>
        [Fact]
        public void Raise_QueuesOncePerOccurrence()
        {
            var database = nameof(Raise_QueuesOncePerOccurrence);
            Seed(database);

            var objectId = Object(database, ClassId, "Mail server down");
            var matching = Rule(AutomationTriggerManager.ObjectCreated, "assign agent", condition: "Summary ~ \"mail\"");
            var otherTrigger = Rule(AutomationTriggerManager.CommentAdded, "assign agent");
            var otherClass = Rule(AutomationTriggerManager.ObjectCreated, "assign agent", classId: OtherClassId);
            var failingCondition = Rule(AutomationTriggerManager.ObjectCreated, "assign agent", condition: "Summary ~ \"printer\"");

            var @event = new AutomationEvent { Trigger = AutomationTriggerManager.ObjectCreated, ObjectId = objectId, Occurrence = "commit:1" };

            Assert.Equal(1, AutomationHub.AutomationManager.Raise(@event));
            Assert.Equal(0, AutomationHub.AutomationManager.Raise(@event));

            Assert.Single(JobsOf(matching));
            Assert.Empty(JobsOf(otherTrigger));
            Assert.Empty(JobsOf(otherClass));
            Assert.Empty(JobsOf(failingCondition));
        }

        /// <summary>
        /// Checks the current scope before a queued job writes to an object that changed class.
        /// </summary>
        /// <param name="moveWorkspace">Whether the object also moved to a different workspace.</param>
        /// <param name="limitClass">Whether the rule applies only to the original class.</param>
        /// <param name="expected">The expected final state of the job.</param>
        [Theory]
        [InlineData(true, false, AutomationJobState.Skipped)]
        [InlineData(false, true, AutomationJobState.Skipped)]
        [InlineData(false, false, AutomationJobState.Succeeded)]
        public void ProcessDue_ChecksCurrentScope(bool moveWorkspace, bool limitClass, AutomationJobState expected)
        {
            // arrange
            var database = nameof(ProcessDue_ChecksCurrentScope) + moveWorkspace + limitClass;
            Seed(database);
            var objectId = Object(database, ClassId, "Outage");
            var rule = Rule(AutomationTriggerManager.ObjectCreated, "assign agent", classId: limitClass ? ClassId : null);
            var manager = AutomationHub.AutomationManager;
            manager.Raise(new AutomationEvent { Trigger = rule.Trigger, ObjectId = objectId, Occurrence = "commit:scope" });

            using (var db = AutomationHubFixture.CreateDbContext(database))
            {
                var entity = db.Objects.Single(x => x.Id == objectId);
                entity.ClassId = OtherClassId;
                if (moveWorkspace)
                {
                    var workspace = new Workspace { Id = Guid.NewGuid(), Key = "TEAM", Name = "Team" };
                    db.Workspaces.Add(workspace);
                    var target = new Class { Id = Guid.NewGuid(), Name = "Task", WorkspaceId = workspace.Id };
                    db.Classes.Add(target);
                    entity.WorkspaceId = workspace.Id;
                    entity.ClassId = target.Id;
                    entity.Key = "TEAM-1";
                }

                db.SaveChanges();
            }

            // act
            manager.ProcessDue();

            // validation
            var job = Assert.Single(JobsOf(rule));
            Assert.Equal(expected, job.State);
            Assert.Equal(expected == AutomationJobState.Succeeded ? 1 : 0, job.CompletedActions);
            Assert.Equal(expected == AutomationJobState.Succeeded ? AgentId : (Guid?)null, CoreHub.ObjectManager.GetObject(objectId).AssigneeId);
        }

        /// <summary>
        /// Checks that a job queued before the workspace was archived changes nothing any more.
        /// </summary>
        [Fact]
        public void ProcessDue_InAnArchivedWorkspace_ChangesNothing()
        {
            // arrange
            var database = nameof(ProcessDue_InAnArchivedWorkspace_ChangesNothing);
            Seed(database);
            var objectId = Object(database, ClassId, "Outage");
            var rule = Rule(AutomationTriggerManager.ObjectCreated, "assign agent");
            var manager = AutomationHub.AutomationManager;
            manager.Raise(new AutomationEvent { Trigger = rule.Trigger, ObjectId = objectId, Occurrence = "commit:archive" });

            using (var db = AutomationHubFixture.CreateDbContext(database))
            {
                db.Workspaces.Single(x => x.Id == WorkspaceId).State = WorkspaceState.Archived;
                db.SaveChanges();
            }

            // act
            manager.ProcessDue();

            // validation
            Assert.Equal(AutomationJobState.Skipped, Assert.Single(JobsOf(rule)).State);
            Assert.Null(CoreHub.ObjectManager.GetObject(objectId).AssigneeId);
        }

        /// <summary>
        /// Checks that a class change during an action stops the remaining actions of a scoped rule.
        /// </summary>
        [Fact]
        public void ProcessDue_RechecksScopeBetweenActions()
        {
            // arrange
            var database = nameof(ProcessDue_RechecksScopeBetweenActions);
            Seed(database);
            AutomationHub.AutomationActionManager.Register(new ProbeAction());
            var objectId = Object(database, ClassId, "Outage");
            var rule = Rule(AutomationTriggerManager.ObjectCreated, "test.probe\nassign agent", classId: ClassId);
            var manager = AutomationHub.AutomationManager;
            manager.Raise(new AutomationEvent { Trigger = rule.Trigger, ObjectId = objectId, Occurrence = "commit:reclassify" });
            ProbeAction.OnExecute = context =>
            {
                using var db = AutomationHubFixture.CreateDbContext(database);
                db.Objects.Single(x => x.Id == context.Object.Id).ClassId = OtherClassId;
                db.SaveChanges();
            };

            // act
            try
            {
                manager.ProcessDue();
            }
            finally
            {
                ProbeAction.OnExecute = null;
            }

            // validation
            var job = Assert.Single(JobsOf(rule));
            Assert.Equal(AutomationJobState.Skipped, job.State);
            Assert.Equal(1, job.CompletedActions);
            Assert.Null(job.LockedBy);
            Assert.Null(CoreHub.ObjectManager.GetObject(objectId).AssigneeId);
        }

        /// <summary>
        /// The queue runs a job's script line by line and records the progress.
        /// </summary>
        [Fact]
        public void ProcessDue_RunsTheScript()
        {
            var database = nameof(ProcessDue_RunsTheScript);
            Seed(database);

            var objectId = Object(database, ClassId, "Outage");
            var rule = Rule(AutomationTriggerManager.ObjectCreated, "assign agent\n# set the impact\nset Impact=High\ncomment internal: Taken over by the rule.");

            AutomationHub.AutomationManager.Raise(new AutomationEvent { Trigger = AutomationTriggerManager.ObjectCreated, ObjectId = objectId, Occurrence = "commit:2" });

            Assert.True(AutomationHub.AutomationManager.ProcessDue() >= 1);

            var job = Assert.Single(JobsOf(rule));
            Assert.Equal(AutomationJobState.Succeeded, job.State);
            Assert.Equal(3, job.CompletedActions);

            Assert.Equal(AgentId, CoreHub.ObjectManager.GetObject(objectId).AssigneeId);
            Assert.Equal("High", CoreHub.ValueManager.GetValue(objectId, ImpactFieldId)?.Data);

            var comment = Assert.Single(CoreHub.CommentManager.GetComments(objectId));
            Assert.Equal(CommentVisibility.InternalTeam, comment.Visibility);
            Assert.Equal(AgentId, comment.AuthorId);
        }

        /// <summary>
        /// The action <c>set</c> does not write a value another object has in a unique field; the
        /// job says which field it was, and the object keeps its own.
        /// </summary>
        [Fact]
        public void Set_RefusesATakenUniqueValue()
        {
            const string database = nameof(Set_RefusesATakenUniqueValue);
            Seed(database);

            using (var db = AutomationHubFixture.CreateDbContext(database))
            {
                db.Fields.Single(x => x.Id == ImpactFieldId).Unique = true;
                db.SaveChanges();
            }

            var first = Object(database, ClassId, "First");
            var second = Object(database, ClassId, "Second");
            var rule = Rule(AutomationTriggerManager.ObjectCreated, "set Impact=High");

            AutomationHub.AutomationManager.Raise(new AutomationEvent { Trigger = AutomationTriggerManager.ObjectCreated, ObjectId = first, Occurrence = "commit:1" });
            AutomationHub.AutomationManager.ProcessDue();
            AutomationHub.AutomationManager.Raise(new AutomationEvent { Trigger = AutomationTriggerManager.ObjectCreated, ObjectId = second, Occurrence = "commit:2" });
            AutomationHub.AutomationManager.ProcessDue();

            Assert.Equal(AutomationJobState.Succeeded, Assert.Single(JobsOf(rule), x => x.ObjectId == first).State);

            var refused = Assert.Single(JobsOf(rule), x => x.ObjectId == second);

            Assert.NotEqual(AutomationJobState.Succeeded, refused.State);
            Assert.Contains("'Impact' is already used", refused.LastError);
            Assert.Equal("High", CoreHub.ValueManager.GetValue(first, ImpactFieldId)?.Data);
            Assert.Null(CoreHub.ValueManager.GetValue(second, ImpactFieldId));
        }

        /// <summary>
        /// A failing job is retried with a growing delay, parked after the last attempt, and
        /// runs again once somebody retries it - after the actions it had already done.
        /// </summary>
        [Fact]
        public void FailingJob_IsRetriedThenParked()
        {
            var database = nameof(FailingJob_IsRetriedThenParked);
            Seed(database);

            var objectId = Object(database, ClassId, "Broken");
            var rule = Rule(AutomationTriggerManager.ObjectCreated, "set Impact=Low\ntransition Done");

            AutomationHub.AutomationManager.Raise(new AutomationEvent { Trigger = AutomationTriggerManager.ObjectCreated, ObjectId = objectId, Occurrence = "commit:3" });

            // the class has no workflow, so the second line fails every time
            for (var attempt = 1; attempt <= AutomationManager.MaxAttempts; attempt++)
            {
                var job = Assert.Single(JobsOf(rule));

                // pull the next attempt forward instead of waiting for the delay
                job.NextAttempt = DateTime.UtcNow.AddSeconds(-1);
                ModelHub.UpdateAutomationJob(job);

                AutomationHub.AutomationManager.ProcessDue();
            }

            var parked = Assert.Single(JobsOf(rule));
            Assert.Equal(AutomationJobState.Failed, parked.State);
            Assert.Equal(1, parked.CompletedActions);
            Assert.Contains("workflow", parked.LastError, StringComparison.OrdinalIgnoreCase);

            var retried = AutomationHub.AutomationManager.Retry(parked.Id);
            Assert.Equal(AutomationJobState.Pending, retried.State);
            Assert.Equal(0, retried.Attempts);
            Assert.Equal(1, retried.CompletedActions);
        }

        /// <summary>
        /// The delay before a retry grows with every attempt.
        /// </summary>
        [Fact]
        public void Backoff_Grows()
        {
            Assert.Equal(TimeSpan.FromSeconds(30), AutomationManager.Backoff(1));
            Assert.Equal(TimeSpan.FromMinutes(2), AutomationManager.Backoff(2));
            Assert.True(AutomationManager.Backoff(4) > AutomationManager.Backoff(3));
        }

        /// <summary>
        /// A job held by a worker that died is claimed again once its lease ran out, and not
        /// before.
        /// </summary>
        [Fact]
        public void ExpiredLease_IsClaimedAgain()
        {
            var database = nameof(ExpiredLease_IsClaimedAgain);
            Seed(database);

            var objectId = Object(database, ClassId, "Lease");
            var rule = Rule(AutomationTriggerManager.ObjectCreated, "set Impact=Medium");

            AutomationHub.AutomationManager.Raise(new AutomationEvent { Trigger = AutomationTriggerManager.ObjectCreated, ObjectId = objectId, Occurrence = "commit:4" });

            var claimed = Assert.Single(ModelHub.ClaimAutomationJobs("dead-worker", DateTime.UtcNow, TimeSpan.FromMinutes(5), 10));
            Assert.Empty(ModelHub.ClaimAutomationJobs("other-worker", DateTime.UtcNow, TimeSpan.FromMinutes(5), 10));

            var later = DateTime.UtcNow.AddMinutes(10);
            var reclaimed = Assert.Single(ModelHub.ClaimAutomationJobs("other-worker", later, TimeSpan.FromMinutes(5), 10));

            Assert.Equal(claimed.Id, reclaimed.Id);
            Assert.Equal("other-worker", reclaimed.LockedBy);
            Assert.Equal(2, reclaimed.Attempts);
        }

        /// <summary>
        /// What a rule does does not trigger the same rule again: a rule reacting to every change
        /// by changing the object runs once, not forever.
        /// </summary>
        [Fact]
        public void Rule_DoesNotTriggerItself()
        {
            var database = nameof(Rule_DoesNotTriggerItself);
            Seed(database);
            AutomationHub.AutomationManager.Connect();

            var objectId = Object(database, ClassId, "Loop");
            var rule = Rule(AutomationTriggerManager.ObjectUpdated, "set Impact=Critical");

            AutomationHub.AutomationManager.Raise(new AutomationEvent { Trigger = AutomationTriggerManager.ObjectUpdated, ObjectId = objectId, Occurrence = "commit:5" });

            AutomationHub.AutomationManager.ProcessDue();
            AutomationHub.AutomationManager.ProcessDue();

            Assert.Single(JobsOf(rule));
            Assert.Equal("Critical", CoreHub.ValueManager.GetValue(objectId, ImpactFieldId)?.Data);
        }

        /// <summary>
        /// A scheduled rule queues one job per object of its scope per interval, however often
        /// the scheduler looks.
        /// </summary>
        [Fact]
        public void Schedule_QueuesOncePerInterval()
        {
            var database = nameof(Schedule_QueuesOncePerInterval);
            Seed(database);

            Object(database, ClassId, "Stale one");
            Object(database, ClassId, "Stale two");

            var rule = Rule(AutomationTriggerManager.Schedule, "escalate", parameter: "60", classId: ClassId);
            var now = DateTime.UtcNow;

            Assert.Equal(2, AutomationHub.AutomationManager.RunSchedules(now));

            // the rule's next run lies an interval ahead
            Assert.Equal(0, AutomationHub.AutomationManager.RunSchedules(now.AddMinutes(1)));
            Assert.Equal(2, JobsOf(rule).Count);
        }

        /// <summary>
        /// A rule on any trigger is started by hand for the objects of its class its condition
        /// holds for; the same run queues nothing twice, another run does.
        /// </summary>
        [Fact]
        public void Start_QueuesTheMatchingObjectsOncePerRun()
        {
            var database = nameof(Start_QueuesTheMatchingObjectsOncePerRun);
            Seed(database);

            var match = Object(database, ClassId, "Start me");
            var rule = Rule(AutomationTriggerManager.ObjectCreated, "archive", condition: "Summary ~ \"Start\"");
            var run = Guid.NewGuid();
            var started = 0;

            AutomationHub.AutomationManager.RuleStarted += (_, _) => started++;

            Assert.Equal(1, AutomationHub.AutomationManager.CountStart(rule.Id, WorkspaceId));
            Assert.Equal(1, AutomationHub.AutomationManager.Start(rule.Id, WorkspaceId, run, Guid.NewGuid()));
            Assert.Equal(0, AutomationHub.AutomationManager.Start(rule.Id, WorkspaceId, run, Guid.NewGuid()));
            Assert.Equal(1, AutomationHub.AutomationManager.Start(rule.Id, WorkspaceId, Guid.NewGuid(), Guid.NewGuid()));

            Assert.Equal(2, started);
            Assert.All(JobsOf(rule), x => Assert.Equal(match, x.ObjectId));
            Assert.Equal(2, JobsOf(rule).Count);
        }

        /// <summary>
        /// A disabled rule is not started, nor is a rule from a workspace it does not act in.
        /// </summary>
        [Fact]
        public void Start_RefusesADisabledRuleAndAForeignWorkspace()
        {
            var database = nameof(Start_RefusesADisabledRuleAndAForeignWorkspace);
            Seed(database);
            Object(database, ClassId, "Any");

            var rule = Rule(AutomationTriggerManager.ObjectCreated, "archive");

            Assert.Equal(0, AutomationHub.AutomationManager.CountStart(rule.Id, Guid.NewGuid()));
            Assert.Equal(0, AutomationHub.AutomationManager.Start(rule.Id, Guid.NewGuid(), Guid.NewGuid(), Guid.Empty));

            rule.State = AutomationRuleState.Disabled;
            AutomationHub.AutomationManager.UpdateRule(rule);

            Assert.Equal(0, AutomationHub.AutomationManager.Start(rule.Id, WorkspaceId, Guid.NewGuid(), Guid.Empty));
            Assert.Empty(JobsOf(rule));
        }

        /// <summary>
        /// A rule is validated in full before it is stored: an unknown action, a wrong argument,
        /// a broken condition and a schedule without interval are refused with their lines.
        /// </summary>
        [Fact]
        public void Validate_ReportsEveryProblem()
        {
            Seed(nameof(Validate_ReportsEveryProblem));

            var problems = AutomationHub.AutomationManager.Validate(new AutomationRule
            {
                Name = "broken",
                WorkspaceId = WorkspaceId,
                ClassIds = [ClassId],
                Trigger = AutomationTriggerManager.Schedule,
                Condition = "Summary ~~ ",
                Actions = "teleport now\nset Missing=1\nassign nobody-known"
            });

            Assert.Contains(problems, x => x.Contains("interval", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(problems, x => x.Contains("WQL", StringComparison.Ordinal));
            Assert.Contains(problems, x => x.StartsWith("Line 1:", StringComparison.Ordinal));
            Assert.Contains(problems, x => x.StartsWith("Line 2:", StringComparison.Ordinal));
            Assert.Contains(problems, x => x.StartsWith("Line 3:", StringComparison.Ordinal));

            Assert.Throws<ArgumentException>(() => AutomationHub.AutomationManager.AddRule(new AutomationRule { Name = "x", WorkspaceId = WorkspaceId, Trigger = "nothing", Actions = "assign agent" }));
        }

        /// <summary>
        /// `archive` archives at once; `archive 90` leaves an object that is not done alone,
        /// and a number that is no number is refused when the rule is saved.
        /// </summary>
        [Fact]
        public void Archive_KeepsWhatIsNotDueYet()
        {
            var database = nameof(Archive_KeepsWhatIsNotDueYet);
            Seed(database);

            var now = Object(database, ClassId, "Archive now");
            var later = Object(database, ClassId, "Not done yet");
            var direct = Rule(AutomationTriggerManager.ObjectCreated, "archive", condition: "Summary ~ \"now\"");
            var retention = Rule(AutomationTriggerManager.ObjectCreated, "archive 90", condition: "Summary ~ \"yet\"");

            AutomationHub.AutomationManager.Raise(new AutomationEvent { Trigger = AutomationTriggerManager.ObjectCreated, ObjectId = now, Occurrence = "commit:archive-1" });
            AutomationHub.AutomationManager.Raise(new AutomationEvent { Trigger = AutomationTriggerManager.ObjectCreated, ObjectId = later, Occurrence = "commit:archive-2" });
            AutomationHub.AutomationManager.ProcessDue();

            Assert.Equal(AutomationJobState.Succeeded, Assert.Single(JobsOf(direct)).State);
            Assert.Equal(AutomationJobState.Succeeded, Assert.Single(JobsOf(retention)).State);

            using (CoreHub.SecurityLevelManager?.BeginUnrestricted())
            {
                Assert.Equal(WorkspaceState.Archived, CoreHub.ObjectManager.GetObject(now).State);
                Assert.Equal(WorkspaceState.Active, CoreHub.ObjectManager.GetObject(later).State);
            }

            Assert.Contains(AutomationHub.AutomationManager.Validate(new AutomationRule { Name = "x", WorkspaceId = WorkspaceId, Trigger = AutomationTriggerManager.ObjectCreated, Actions = "archive soon" }), x => x.StartsWith("Line 1:", StringComparison.Ordinal));
        }

        /// <summary>
        /// A test action that runs a callback, so a test can look at the queue - or interfere
        /// with it - while a job is in the middle of its script.
        /// </summary>
        private sealed class ProbeAction : IAutomationAction
        {
            public static Action<AutomationActionContext> OnExecute { get; set; }

            public string Key => "test.probe";

            public string Syntax => "test.probe";

            public string Validate(string argument, Class @class) => null;

            public void Execute(AutomationActionContext context, string argument) => OnExecute?.Invoke(context);
        }

        /// <summary>
        /// The worker claims a job right before it runs it: while the first job of a batch
        /// runs, the next one is still pending and carries no lease that could run out before
        /// its turn.
        /// </summary>
        [Fact]
        public void ProcessDue_ClaimsEachJobRightBeforeItRuns()
        {
            var database = nameof(ProcessDue_ClaimsEachJobRightBeforeItRuns);
            Seed(database);
            AutomationHub.AutomationActionManager.Register(new ProbeAction());

            var first = Object(database, ClassId, "First");
            var second = Object(database, ClassId, "Second");
            var rule = Rule(AutomationTriggerManager.ObjectCreated, "test.probe");
            var seen = new List<(Guid Job, AutomationJobState Other)>();

            ProbeAction.OnExecute = context =>
            {
                var other = JobsOf(rule).Single(x => x.Id != context.Job.Id);
                seen.Add((context.Job.Id, other.State));
            };

            try
            {
                AutomationHub.AutomationManager.Raise(new AutomationEvent { Trigger = AutomationTriggerManager.ObjectCreated, ObjectId = first, Occurrence = "commit:lease-1" });
                AutomationHub.AutomationManager.Raise(new AutomationEvent { Trigger = AutomationTriggerManager.ObjectCreated, ObjectId = second, Occurrence = "commit:lease-2" });

                Assert.Equal(2, AutomationHub.AutomationManager.ProcessDue());
            }
            finally
            {
                ProbeAction.OnExecute = null;
            }

            Assert.Equal(2, seen.Count);
            Assert.Equal(AutomationJobState.Pending, seen[0].Other);
            Assert.Equal(AutomationJobState.Succeeded, seen[1].Other);
            Assert.All(JobsOf(rule), x => Assert.Equal(AutomationJobState.Succeeded, x.State));
        }

        /// <summary>
        /// A worker whose job was taken over after its lease ran out stops before its next
        /// action and writes nothing over the new holder's state.
        /// </summary>
        [Fact]
        public void TakenOverJob_StopsAndWritesNothing()
        {
            var database = nameof(TakenOverJob_StopsAndWritesNothing);
            Seed(database);
            AutomationHub.AutomationActionManager.Register(new ProbeAction());

            var objectId = Object(database, ClassId, "Taken over");
            var rule = Rule(AutomationTriggerManager.ObjectCreated, "test.probe\nset Impact=High");

            // while the first action runs, the lease runs out and another worker claims the job
            ProbeAction.OnExecute = context =>
            {
                Assert.NotNull(ModelHub.ClaimAutomationJob(context.Job.Id, "intruder", DateTime.UtcNow + AutomationManager.Lease + TimeSpan.FromMinutes(1), AutomationManager.Lease));
            };

            try
            {
                AutomationHub.AutomationManager.Raise(new AutomationEvent { Trigger = AutomationTriggerManager.ObjectCreated, ObjectId = objectId, Occurrence = "commit:takeover" });
                AutomationHub.AutomationManager.ProcessDue();
            }
            finally
            {
                ProbeAction.OnExecute = null;
            }

            var job = Assert.Single(JobsOf(rule));

            Assert.Equal(AutomationJobState.Running, job.State);
            Assert.Equal("intruder", job.LockedBy);
            Assert.Equal(0, job.CompletedActions);
            Assert.Null(CoreHub.ValueManager.GetValue(objectId, ImpactFieldId)?.Data);
        }

        /// <summary>
        /// The holder of a job may renew and write it; once another worker took it over, the
        /// former holder can do neither.
        /// </summary>
        [Fact]
        public void Lease_BelongsToItsHolder()
        {
            var database = nameof(Lease_BelongsToItsHolder);
            Seed(database);

            var objectId = Object(database, ClassId, "Holder");
            Rule(AutomationTriggerManager.ObjectCreated, "set Impact=Medium");
            AutomationHub.AutomationManager.Raise(new AutomationEvent { Trigger = AutomationTriggerManager.ObjectCreated, ObjectId = objectId, Occurrence = "commit:holder" });

            var now = DateTime.UtcNow;
            var job = Assert.Single(ModelHub.ClaimAutomationJobs("worker-a", now, TimeSpan.FromMinutes(5), 10));

            Assert.NotNull(ModelHub.RenewAutomationJob(job.Id, "worker-a", now.AddMinutes(4), TimeSpan.FromMinutes(5)));
            Assert.Null(ModelHub.ClaimAutomationJob(job.Id, "worker-b", now.AddMinutes(6), TimeSpan.FromMinutes(5)));

            // the renewal held: only after it ran out can another worker take the job
            Assert.NotNull(ModelHub.ClaimAutomationJob(job.Id, "worker-b", now.AddMinutes(10), TimeSpan.FromMinutes(5)));

            job.CompletedActions = 1;
            Assert.False(ModelHub.UpdateAutomationJob(job, "worker-a"));
            Assert.Null(ModelHub.RenewAutomationJob(job.Id, "worker-a", now.AddMinutes(10), TimeSpan.FromMinutes(5)));
            Assert.True(ModelHub.UpdateAutomationJob(job, "worker-b"));
        }

        /// <summary>
        /// A retry continues the script the job was queued with: removing the first line of the
        /// rule after the second one failed must not let the retry skip the failed action.
        /// </summary>
        [Fact]
        public void Retry_RunsTheScriptTheJobWasQueuedWith()
        {
            var database = nameof(Retry_RunsTheScriptTheJobWasQueuedWith);
            Seed(database);

            var objectId = Object(database, ClassId, "Frozen");
            var rule = Rule(AutomationTriggerManager.ObjectCreated, "set Impact=Low\ntransition Done");

            AutomationHub.AutomationManager.Raise(new AutomationEvent { Trigger = AutomationTriggerManager.ObjectCreated, ObjectId = objectId, Occurrence = "commit:frozen" });
            AutomationHub.AutomationManager.ProcessDue();

            var failed = Assert.Single(JobsOf(rule));
            Assert.Equal(1, failed.CompletedActions);
            Assert.Equal("set Impact=Low\ntransition Done", failed.Actions);

            // the rule loses its first line; the job keeps its own script
            rule.Actions = "transition Done";
            AutomationHub.AutomationManager.UpdateRule(rule);

            failed.NextAttempt = DateTime.UtcNow.AddSeconds(-1);
            ModelHub.UpdateAutomationJob(failed);
            AutomationHub.AutomationManager.ProcessDue();

            var job = Assert.Single(JobsOf(rule));
            Assert.NotEqual(AutomationJobState.Succeeded, job.State);
            Assert.Equal(1, job.CompletedActions);
            Assert.Contains("workflow", job.LastError, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// A job queued before scripts were recorded is not continued after some of its actions
        /// ran - the rule may have changed - but one that has not started freezes the rule's text.
        /// </summary>
        [Fact]
        public void JobWithoutScript_ContinuesOnlyFromTheStart()
        {
            var database = nameof(JobWithoutScript_ContinuesOnlyFromTheStart);
            Seed(database);

            var started = Object(database, ClassId, "Legacy started");
            var fresh = Object(database, ClassId, "Legacy fresh");
            var rule = Rule(AutomationTriggerManager.ObjectCreated, "set Impact=Low");

            AutomationHub.AutomationManager.Raise(new AutomationEvent { Trigger = AutomationTriggerManager.ObjectCreated, ObjectId = started, Occurrence = "commit:legacy-1" });
            AutomationHub.AutomationManager.Raise(new AutomationEvent { Trigger = AutomationTriggerManager.ObjectCreated, ObjectId = fresh, Occurrence = "commit:legacy-2" });

            // turn both into jobs of the time before the column: no script, one of them half done
            using (var db = AutomationHubFixture.CreateDbContext(database))
            {
                foreach (var stored in db.AutomationJobs.Where(x => x.RuleId == rule.Id))
                {
                    stored.Actions = null;
                    stored.CompletedActions = stored.ObjectId == started ? 1 : 0;
                }

                db.SaveChanges();
            }

            AutomationHub.AutomationManager.ProcessDue();

            var jobs = JobsOf(rule);
            var halfDone = jobs.Single(x => x.ObjectId == started);
            var notStarted = jobs.Single(x => x.ObjectId == fresh);

            Assert.Equal(AutomationJobState.Failed, halfDone.State);
            Assert.Contains("script", halfDone.LastError, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(AutomationJobState.Succeeded, notStarted.State);
            Assert.Equal("set Impact=Low", notStarted.Actions);
        }
    }
}
