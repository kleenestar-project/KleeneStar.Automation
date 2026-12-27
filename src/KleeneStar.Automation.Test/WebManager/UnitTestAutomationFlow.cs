using KleeneStar.Automation.WebAutomation;
using KleeneStar.Automation.WebAutomation.Flow;
using KleeneStar.Automation.WebManager;
using KleeneStar.Core;
using KleeneStar.Model;
using KleeneStar.Model.Entities;
using System.Text.Json.Nodes;
using ObjectEntity = KleeneStar.Model.Entities.Object;

namespace KleeneStar.Automation.Test.WebManager
{
    /// <summary>
    /// Tests the flows of the rules: branches on the event and the object, loops over related
    /// objects and values, variables, stops, the execution log, the journal a retry replays,
    /// and the problems refused when a rule is saved.
    /// </summary>
    [Collection("NonParallelTests")]
    public class UnitTestAutomationFlow
    {
        private static readonly Guid WorkspaceId = Guid.Parse("F10A0000-0000-4000-8000-000000000001");
        private static readonly Guid ClassId = Guid.Parse("F10A0000-0000-4000-8000-000000000002");
        private static readonly Guid AgentId = Guid.Parse("F10A0000-0000-4000-8000-000000000003");
        private static readonly Guid ImpactFieldId = Guid.Parse("F10A0000-0000-4000-8000-000000000004");

        /// <summary>
        /// Seeds a workspace with a class, a text field and an agent.
        /// </summary>
        /// <param name="database">The per-test in-memory database name.</param>
        private static void Seed(string database)
        {
            AutomationHubFixture.Initialize(database);

            using var db = AutomationHubFixture.CreateDbContext(database);

            db.Workspaces.Add(new Workspace { Id = WorkspaceId, Key = "FLW", Name = "Flows" });
            db.Classes.Add(new Class { Id = ClassId, Name = "Incident", WorkspaceId = WorkspaceId });
            db.Fields.Add(new Field { Id = ImpactFieldId, Name = "Impact", ClassId = ClassId, FieldType = FieldType.Text, State = FieldState.Active });
            db.Identities.Add(new Identity { Id = AgentId, Name = "Agent", UserName = "agent", Email = "agent@example.com", PasswordHash = "x" });
            db.SaveChanges();
        }

        /// <summary>
        /// Creates an object directly, without raising an event.
        /// </summary>
        private static Guid Object(string database, string summary, Guid? parentId = null, string impact = null)
        {
            var id = Guid.NewGuid();

            using var db = AutomationHubFixture.CreateDbContext(database);

            db.Objects.Add(new ObjectEntity(id) { Key = "FLW-" + Random.Shared.Next(1000, 9999), Summary = summary, WorkspaceId = WorkspaceId, ClassId = ClassId, ParentId = parentId });

            if (impact is not null)
            {
                db.Values.Add(new Value { Id = Guid.NewGuid(), ObjectId = id, FieldId = ImpactFieldId, Data = impact, Created = DateTime.UtcNow, Updated = DateTime.UtcNow });
            }

            db.SaveChanges();

            return id;
        }

        /// <summary>
        /// Adds a rule on object creation with a flow.
        /// </summary>
        private static AutomationRule Rule(string flow, Guid? classId = null)
        {
            var rule = new AutomationRule
            {
                Name = "flow " + Guid.NewGuid().ToString("N")[..6],
                WorkspaceId = WorkspaceId,
                ClassIds = classId is Guid narrowed ? [narrowed] : [],
                Trigger = AutomationTriggerManager.ObjectCreated,
                Actions = flow,
                RunAsId = AgentId,
                State = AutomationRuleState.Active
            };

            AutomationHub.AutomationManager.AddRule(rule);

            return rule;
        }

        /// <summary>
        /// Raises the creation of an object and works off the queue.
        /// </summary>
        private static AutomationJob Run(AutomationRule rule, Guid objectId, JsonObject data = null)
        {
            AutomationHub.AutomationManager.Raise(new AutomationEvent
            {
                Trigger = AutomationTriggerManager.ObjectCreated,
                ObjectId = objectId,
                Occurrence = "commit:" + Guid.NewGuid().ToString("N"),
                ActorId = AgentId,
                Data = data
            });
            AutomationHub.AutomationManager.ProcessDue();

            return ModelHub.GetAutomationJobs([rule.Id], null, 10).Single(x => x.ObjectId == objectId);
        }

        /// <summary>
        /// Returns the texts of an object's comments.
        /// </summary>
        private static List<string> Comments(Guid objectId)
        {
            return [.. CoreHub.CommentManager.GetComments(objectId).OrderBy(x => x.Created).Select(x => x.Content)];
        }

        /// <summary>
        /// An <c>if</c> takes the first branch whose condition holds, an <c>else</c> otherwise;
        /// the comment prints computed values.
        /// </summary>
        [Fact]
        public void If_TakesTheBranchThatHolds()
        {
            var database = nameof(If_TakesTheBranchThatHolds);
            Seed(database);

            var rule = Rule("""
                if object.Impact = "High"
                  comment internal: urgent {{object.key}}
                else if object.Impact = "Low"
                  comment internal: low, raised by {{actor.name}}
                else
                  comment internal: unknown
                end
                """);

            var low = Object(database, "Printer", impact: "low");
            var none = Object(database, "Coffee");

            Assert.Equal(AutomationJobState.Succeeded, Run(rule, low).State);
            Assert.Equal(AutomationJobState.Succeeded, Run(rule, none).State);

            Assert.Equal(["low, raised by Agent"], Comments(low));
            Assert.Equal(["unknown"], Comments(none));
        }

        /// <summary>
        /// The flow reads the event as it happened: the values a change came from and went to.
        /// </summary>
        [Fact]
        public void Flow_ReadsTheEvent()
        {
            var database = nameof(Flow_ReadsTheEvent);
            Seed(database);

            var rule = Rule("""
                if changes.Impact.to = "High" and changes.Impact.from != "High"
                  comment internal: raised from {{changes.Impact.from}} to {{changes.Impact.to}} by {{trigger.actor.username}}
                end
                """);
            var objectId = Object(database, "Network");
            var data = new JsonObject { ["changes"] = new JsonObject { ["Impact"] = new JsonObject { ["field"] = "Impact", ["from"] = "Low", ["to"] = "High" } } };

            Assert.Equal(AutomationJobState.Succeeded, Run(rule, objectId, data).State);
            Assert.Equal(["raised from Low to High by agent"], Comments(objectId));
        }

        /// <summary>
        /// A loop over the children acts on each child its filter admits, and the log records
        /// the decision and every action.
        /// </summary>
        [Fact]
        public void ForEach_ActsOnEachChild()
        {
            var database = nameof(ForEach_ActsOnEachChild);
            Seed(database);

            var parent = Object(database, "Release 1.0");
            var review = Object(database, "Code review", parent);
            var build = Object(database, "Build", parent);
            var rule = Rule("""
                for each task in children where Summary ~ "review"
                  assign agent
                  comment internal: {{task.summary}} belongs to {{object.summary}}
                end
                """);

            var job = Run(rule, parent);

            Assert.Equal(AutomationJobState.Succeeded, job.State);
            Assert.Equal(2, job.CompletedActions);
            Assert.Equal(AgentId, CoreHub.ObjectManager.GetObject(review).AssigneeId);
            Assert.Null(CoreHub.ObjectManager.GetObject(build).AssigneeId);
            Assert.Equal(["Code review belongs to Release 1.0"], Comments(review));

            var steps = AutomationHub.AutomationManager.GetJobSteps(job.Id);

            Assert.Equal(AutomationStepOutcome.Decided, steps[0].Outcome);
            Assert.Contains("1 item", steps[0].Message);
            Assert.All(steps.Skip(1), x => Assert.Equal(review, x.ObjectId));
            Assert.Equal(["assign", "comment"], steps.Skip(1).Select(x => x.Kind));
        }

        /// <summary>
        /// The limit of a loop counts what its filter admits: a match far behind the limit is
        /// found, and only more matches than the limit fail the job.
        /// </summary>
        [Fact]
        public void ForEach_AppliesTheLimitAfterTheFilter()
        {
            var database = nameof(ForEach_AppliesTheLimitAfterTheFilter);
            Seed(database);

            var parent = Object(database, "Release 2.0");
            var sibling = Object(database, "Sibling", parent);

            for (var i = 0; i < 260; i++)
            {
                Object(database, $"Step {i}", parent);
            }

            // the last one of each collection, wherever its order puts it
            void Finds(string collection, Guid start, IEnumerable<ObjectEntity> items)
            {
                var last = items.Last();
                var job = Run(Rule($"for each c in {collection} where Summary = \"{last.Summary}\"\nassign agent\nend"), start);

                Assert.Equal(AutomationJobState.Succeeded, job.State);
                Assert.Equal(AgentId, CoreHub.ObjectManager.GetObject(last.Id).AssigneeId);

                using var db = AutomationHubFixture.CreateDbContext(database);

                db.Objects.Single(x => x.Id == last.Id).AssigneeId = null;
                db.SaveChanges();
            }

            Finds("children", parent, CoreHub.ObjectManager.GetChildren(parent));
            Finds("descendants", parent, CoreHub.ObjectManager.GetDescendants(parent));
            Finds("siblings", sibling, CoreHub.ObjectManager.GetSiblings(sibling).Where(x => x.Id != sibling));

            var tooMany = Run(Rule("for each c in children where Summary ~ \"Step\"\nassign agent\nend"), parent);

            Assert.NotEqual(AutomationJobState.Succeeded, tooMany.State);
            Assert.Contains("more than 200 items", tooMany.LastError);
        }

        /// <summary>
        /// A job of the first version, which counted its finished actions and kept no journal,
        /// does not repeat them - neither when it is resumed nor on the retries after that.
        /// </summary>
        [Fact]
        public void Resume_OfACountedJobNeverRepeatsItsActions()
        {
            var database = nameof(Resume_OfACountedJobNeverRepeatsItsActions);
            Seed(database);

            var objectId = Object(database, "Counted");
            var rule = Rule("set Impact=Low\ncomment internal: second\ntransition Done");

            AutomationHub.AutomationManager.Raise(new AutomationEvent { Trigger = AutomationTriggerManager.ObjectCreated, ObjectId = objectId, Occurrence = "commit:counted", ActorId = AgentId });

            AutomationJob Job() => Assert.Single(ModelHub.GetAutomationJobs([rule.Id], null, 10));

            var job = Job();

            job.CompletedActions = 1;
            ModelHub.UpdateAutomationJob(job);

            for (var attempt = 0; attempt < 3; attempt++)
            {
                AutomationHub.AutomationManager.ProcessDue();
                job = Job();

                // the third action fails each time; the first was done before and stays untouched
                Assert.NotEqual(AutomationJobState.Succeeded, job.State);
                Assert.Equal(attempt + 1, job.Attempts);
                Assert.Equal(2, job.CompletedActions);
                Assert.Null(CoreHub.ValueManager.GetValue(objectId, ImpactFieldId)?.Data);
                Assert.Single(Comments(objectId));

                job.NextAttempt = DateTime.UtcNow.AddSeconds(-1);
                ModelHub.UpdateAutomationJob(job);
            }
        }

        /// <summary>
        /// Actions in a loop over objects act on items of any class, so a field of the children's
        /// class is no problem; outside the loop and in a loop over values the rule's class counts.
        /// </summary>
        [Fact]
        public void Validate_ChecksLoopActionsNotAgainstTheRulesClass()
        {
            Seed(nameof(Validate_ChecksLoopActionsNotAgainstTheRulesClass));

            var @class = CoreHub.ClassManager.GetClass(ClassId);

            IReadOnlyList<string> Problems(string flow) => AutomationFlow.Validate(flow, @class, WorkspaceId);

            Assert.Empty(Problems("for each c in children\nset Effort=5\nend"));
            Assert.Empty(Problems("for each c in lookup Summary ~ \"x\"\nif true\nset Effort=5\nend\nend"));
            Assert.Contains("Line 4: the class has no field 'Effort'.", Problems("for each c in children\nset Effort=5\nend\nset Effort=5"));
            Assert.Contains("Line 2: the class has no field 'Effort'.", Problems("for each v in values \"a,b\"\nset Effort=5\nend"));

            // the rule's object keeps its class inside the loop too
            Assert.Contains("Line 2: the class has no field 'Effort'.", Problems("for each c in children\ncomment {{object.Effort}}\nend"));
        }

        /// <summary>
        /// A variable keeps a computed value; a loop runs over the values of a list.
        /// </summary>
        [Fact]
        public void Let_AndValues_RunOverAList()
        {
            var database = nameof(Let_AndValues_RunOverAList);
            Seed(database);

            var objectId = Object(database, "Onboarding");
            var rule = Rule("""
                let steps = split("account, laptop, badge", ",")
                for each step in values steps
                  comment internal: {{step}} ({{steps.size}} steps)
                end
                """);

            Assert.Equal(AutomationJobState.Succeeded, Run(rule, objectId).State);
            Assert.Equal(["account (3 steps)", "laptop (3 steps)", "badge (3 steps)"], Comments(objectId));
        }

        /// <summary>
        /// <c>stop skip</c> ends a job as skipped, <c>stop fail</c> parks it as failed with its
        /// message and without retries; what follows a stop does not run.
        /// </summary>
        [Fact]
        public void Stop_EndsTheJob()
        {
            var database = nameof(Stop_EndsTheJob);
            Seed(database);

            var skip = Rule("stop skip nothing to do\nassign agent");
            var fail = Rule("stop fail {{object.summary}} needs a human");
            var objectId = Object(database, "Outage");
            var other = Object(database, "Outage");

            var skipped = Run(skip, objectId);
            var failed = Run(fail, other);

            Assert.Equal(AutomationJobState.Skipped, skipped.State);
            Assert.Equal("nothing to do", skipped.LastError);
            Assert.Null(CoreHub.ObjectManager.GetObject(objectId).AssigneeId);
            Assert.Equal(AutomationJobState.Failed, failed.State);
            Assert.Equal("Outage needs a human", failed.LastError);
            Assert.Equal(1, failed.Attempts);
        }

        /// <summary>
        /// A retry replays the journal: the branch taken stays taken although the job's own
        /// action made its condition false, and the actions done are not repeated.
        /// </summary>
        [Fact]
        public void Retry_ReplaysTheBranchItTook()
        {
            var database = nameof(Retry_ReplaysTheBranchItTook);
            Seed(database);

            var objectId = Object(database, "Disk full", impact: "Low");
            var rule = Rule("""
                if object.Impact = "Low"
                  set Impact=High
                  transition Done
                end
                """);

            var first = Run(rule, objectId);

            Assert.Equal(AutomationJobState.Pending, first.State);
            Assert.Equal(1, first.CompletedActions);
            Assert.Equal("High", CoreHub.ValueManager.GetValue(objectId, ImpactFieldId)?.Data);

            // the condition is false now; deciding again would skip the failed move
            first.NextAttempt = DateTime.UtcNow.AddSeconds(-1);
            ModelHub.UpdateAutomationJob(first);
            AutomationHub.AutomationManager.ProcessDue();

            var job = ModelHub.GetAutomationJob(first.Id);

            Assert.NotEqual(AutomationJobState.Succeeded, job.State);
            Assert.Equal(1, job.CompletedActions);
            Assert.Contains("workflow", job.LastError, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(AutomationHub.AutomationManager.GetJobSteps(job.Id), x => x.Outcome == AutomationStepOutcome.Failed && x.Line == 3);
        }

        /// <summary>
        /// A flow is refused when it is saved with each problem and its line: an unclosed
        /// block, an unknown action, name, field, function or collection, a computed value that
        /// does not parse.
        /// </summary>
        [Fact]
        public void Validate_ReportsTheProblemsOfAFlow()
        {
            var database = nameof(Validate_ReportsTheProblemsOfAFlow);
            Seed(database);

            var @class = CoreHub.ClassManager.GetClass(ClassId);

            IReadOnlyList<string> Problems(string flow) => AutomationFlow.Validate(flow, @class, WorkspaceId);

            Assert.Empty(Problems("""
                let n = size(children(object))
                if object.Impact = "High" and n > 0
                  for each c in children where Summary ~ "x"
                    comment {{c.key}} {{n}}
                  end
                else
                  assign agent
                end
                """.Replace("children(object)", "object.children")));

            Assert.Contains(Problems("if true\nassign agent"), x => x.StartsWith("Line 1:") && x.Contains("not closed"));
            Assert.Contains(Problems("end"), x => x.StartsWith("Line 1:"));
            Assert.Contains(Problems("frobnicate now"), x => x == "Line 1: unknown action 'frobnicate'.");
            Assert.Contains(Problems("if nobody = 1\nassign agent\nend"), x => x == "Line 1: unknown name 'nobody'.");
            Assert.Contains(Problems("comment {{object.Severity}}"), x => x == "Line 1: the class has no field 'Severity'.");
            Assert.Contains(Problems("comment {{shout(object.key)}}"), x => x == "Line 1: unknown function 'shout'.");
            Assert.Contains(Problems("for each x in neighbours\nassign agent\nend"), x => x == "Line 1: unknown collection 'neighbours'.");
            Assert.Contains(Problems("comment {{object.key"), x => x.StartsWith("Line 1:"));
            Assert.Contains(Problems("assign {{object.key}}\nlet object = 1"), x => x.StartsWith("Line 2:"));
            Assert.Contains(Problems("for each a in children\nfor each b in children\nfor each c in children\nfor each d in children\nassign agent\nend\nend\nend\nend"), x => x.Contains("nest"));

            // a computed argument is the action's business when it runs, not when it is saved
            Assert.Empty(Problems("assign {{object.reporter.username}}"));
        }
        /// <summary>
        /// Tests that a name is known after a decision only when every way that goes on binds
        /// it, and never after a loop that bound it.
        /// </summary>
        [Fact]
        public void Validate_KeepsAVariableToItsBranch()
        {
            var database = nameof(Validate_KeepsAVariableToItsBranch);
            Seed(database);

            var @class = CoreHub.ClassManager.GetClass(ClassId);

            IReadOnlyList<string> Problems(string flow) => AutomationFlow.Validate(flow, @class, WorkspaceId);

            Assert.Contains("Line 4: unknown name 'x'.", Problems("if true\nlet x = 1\nend\ncomment {{x}}"));
            Assert.Contains("Line 4: unknown name 'x'.", Problems("if true\nlet x = 1\nelse\ncomment {{x}}\nend"));
            Assert.Contains("Line 6: unknown name 'x'.", Problems("if true\nlet x = 1\nelse\ncomment no\nend\ncomment {{x}}"));
            Assert.Contains("Line 4: unknown name 'x'.", Problems("for each c in children\nlet x = 1\nend\ncomment {{x}}"));
            Assert.Empty(Problems("if true\nlet x = 1\nelse\nlet x = 2\nend\ncomment {{x}}"));
            Assert.Empty(Problems("if true\nstop\nelse\nlet x = 2\nend\ncomment {{x}}"));
            Assert.Empty(Problems("let x = 1\nfor each c in children\ncomment {{x}}\nend\ncomment {{x}}"));
        }

    }
}
