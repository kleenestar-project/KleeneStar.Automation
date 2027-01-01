using KleeneStar.Automation.WebManager;
using KleeneStar.Automation.WebAutomation;
using KleeneStar.Core;
using KleeneStar.Model;
using KleeneStar.Model.Entities;
using ObjectEntity = KleeneStar.Model.Entities.Object;

namespace KleeneStar.Automation.Test.WebManager
{
    /// <summary>
    /// Tests the inheritance of rules along the workspace chain: a base workspace's rule acts
    /// in the derived workspaces its modifier reaches and on the classes derived from its
    /// class; an override replaces it or switches it off; a sealed rule cannot be overridden.
    /// </summary>
    [Collection("NonParallelTests")]
    public class UnitTestAutomationInheritance
    {
        private static readonly Guid BaseId = Guid.Parse("1A4E0000-0000-4000-8000-000000000001");
        private static readonly Guid DerivedId = Guid.Parse("1A4E0000-0000-4000-8000-000000000002");
        private static readonly Guid OtherId = Guid.Parse("1A4E0000-0000-4000-8000-000000000003");
        private static readonly Guid BaseClassId = Guid.Parse("1A4E0000-0000-4000-8000-000000000011");
        private static readonly Guid DerivedClassId = Guid.Parse("1A4E0000-0000-4000-8000-000000000012");
        private static readonly Guid UnrelatedClassId = Guid.Parse("1A4E0000-0000-4000-8000-000000000013");
        private static readonly Guid OtherClassId = Guid.Parse("1A4E0000-0000-4000-8000-000000000014");
        private static readonly Guid AgentId = Guid.Parse("1A4E0000-0000-4000-8000-000000000021");

        /// <summary>
        /// Seeds an abstract base workspace with an <c>Incident</c>, a workspace derived from it
        /// whose <c>Incident</c> inherits the base's, and an unrelated workspace.
        /// </summary>
        /// <param name="database">The per-test in-memory database name.</param>
        private static void Seed(string database)
        {
            AutomationHubFixture.Initialize(database);

            using var db = AutomationHubFixture.CreateDbContext(database);

            db.Workspaces.Add(new Workspace { Id = BaseId, Key = "BASE", Name = "Service base", Abstract = true, AccessModifier = WorkspaceAccessModifier.Protected });
            db.Workspaces.Add(new Workspace { Id = DerivedId, Key = "DESK", Name = "Service desk", InheritedId = BaseId, AccessModifier = WorkspaceAccessModifier.Protected });
            db.Workspaces.Add(new Workspace { Id = OtherId, Key = "OTHER", Name = "Other", AccessModifier = WorkspaceAccessModifier.Protected });
            db.Classes.Add(new Class { Id = BaseClassId, Name = "Incident", WorkspaceId = BaseId });
            db.Classes.Add(new Class { Id = DerivedClassId, Name = "Incident", WorkspaceId = DerivedId, InheritedId = BaseClassId });
            db.Classes.Add(new Class { Id = UnrelatedClassId, Name = "Change", WorkspaceId = DerivedId });
            db.Classes.Add(new Class { Id = OtherClassId, Name = "Incident", WorkspaceId = OtherId });
            db.Identities.Add(new Identity { Id = AgentId, Name = "Agent", UserName = "agent", Email = "agent@example.com", PasswordHash = "x" });
            db.SaveChanges();
        }

        /// <summary>
        /// Creates an object directly, without raising an event.
        /// </summary>
        private static Guid Object(string database, Guid workspaceId, Guid classId)
        {
            var id = Guid.NewGuid();

            using var db = AutomationHubFixture.CreateDbContext(database);

            db.Objects.Add(new ObjectEntity(id) { Key = "X-" + Random.Shared.Next(1000, 9999), Summary = "Outage", WorkspaceId = workspaceId, ClassId = classId });
            db.SaveChanges();

            return id;
        }

        /// <summary>
        /// Builds a rule assigning the agent on creation.
        /// </summary>
        private static AutomationRule Rule(Guid workspaceId, WorkspaceAccessModifier modifier, Guid? classId = null, bool @sealed = false, Guid? inheritedId = null, AutomationRuleState state = AutomationRuleState.Active)
        {
            return new AutomationRule
            {
                Name = "rule " + Guid.NewGuid().ToString("N")[..6],
                WorkspaceId = workspaceId,
                ClassIds = classId is Guid narrowed ? [narrowed] : [],
                Trigger = AutomationTriggerManager.ObjectCreated,
                Actions = "assign agent",
                RunAsId = AgentId,
                AccessModifier = modifier,
                Sealed = @sealed,
                InheritedId = inheritedId,
                State = state
            };
        }

        /// <summary>
        /// Raises the creation of an object.
        /// </summary>
        private static int Raise(Guid objectId)
        {
            return AutomationHub.AutomationManager.Raise(new AutomationEvent
            {
                Trigger = AutomationTriggerManager.ObjectCreated,
                ObjectId = objectId,
                Occurrence = "commit:" + Guid.NewGuid().ToString("N")
            });
        }

        /// <summary>
        /// A protected rule of the base acts in the derived workspace, on the class derived
        /// from its class and on no other; the job is listed in the derived workspace and runs.
        /// </summary>
        [Fact]
        public void ProtectedRule_ActsInTheDerivedWorkspace()
        {
            var database = nameof(ProtectedRule_ActsInTheDerivedWorkspace);
            Seed(database);

            var rule = Rule(BaseId, WorkspaceAccessModifier.Protected, BaseClassId);
            AutomationHub.AutomationManager.AddRule(rule);

            var incident = Object(database, DerivedId, DerivedClassId);
            var change = Object(database, DerivedId, UnrelatedClassId);
            var elsewhere = Object(database, OtherId, OtherClassId);

            Assert.Equal(1, Raise(incident));
            Assert.Equal(0, Raise(change));
            Assert.Equal(0, Raise(elsewhere));

            var job = Assert.Single(AutomationHub.AutomationManager.GetJobs(DerivedId, null, 10));
            Assert.Equal(rule.Id, job.RuleId);
            Assert.Equal(DerivedId, job.WorkspaceId);

            AutomationHub.AutomationManager.ProcessDue();

            Assert.Equal(AutomationJobState.Succeeded, ModelHub.GetAutomationJob(job.Id).State);
            Assert.Equal(AgentId, CoreHub.ObjectManager.GetObject(incident).AssigneeId);
            Assert.Contains(AutomationHub.AutomationManager.GetEffectiveRules(DerivedId), x => x.Id == rule.Id);
        }

        /// <summary>
        /// A private rule stays in its workspace.
        /// </summary>
        [Fact]
        public void PrivateRule_IsNotInherited()
        {
            var database = nameof(PrivateRule_IsNotInherited);
            Seed(database);

            AutomationHub.AutomationManager.AddRule(Rule(BaseId, WorkspaceAccessModifier.Private, BaseClassId));

            Assert.Equal(0, Raise(Object(database, DerivedId, DerivedClassId)));
            Assert.Empty(AutomationHub.AutomationManager.GetEffectiveRules(DerivedId));
        }

        /// <summary>
        /// A disabled override switches the inherited rule off in its workspace; an active one
        /// takes its place and runs instead.
        /// </summary>
        [Fact]
        public void Override_ReplacesTheInheritedRule()
        {
            var database = nameof(Override_ReplacesTheInheritedRule);
            Seed(database);

            var inherited = Rule(BaseId, WorkspaceAccessModifier.Protected, BaseClassId);
            AutomationHub.AutomationManager.AddRule(inherited);

            var off = Rule(DerivedId, WorkspaceAccessModifier.Private, BaseClassId, inheritedId: inherited.Id, state: AutomationRuleState.Disabled);
            AutomationHub.AutomationManager.AddRule(off);

            Assert.Equal(0, Raise(Object(database, DerivedId, DerivedClassId)));
            Assert.DoesNotContain(AutomationHub.AutomationManager.GetEffectiveRules(DerivedId), x => x.Id == inherited.Id);
            Assert.Contains(AutomationHub.AutomationManager.GetInheritedRules(DerivedId), x => x.Id == inherited.Id);

            off.State = AutomationRuleState.Active;
            off.Actions = "comment internal: overridden";
            AutomationHub.AutomationManager.UpdateRule(off);

            var objectId = Object(database, DerivedId, DerivedClassId);

            Assert.Equal(1, Raise(objectId));
            Assert.Equal(off.Id, Assert.Single(ModelHub.GetAutomationJobs(null, DerivedId, null, 10), x => x.ObjectId == objectId).RuleId);

            // a second override of the same rule in the same workspace is refused
            Assert.Contains(AutomationHub.AutomationManager.Validate(Rule(DerivedId, WorkspaceAccessModifier.Private, inheritedId: inherited.Id)), x => x.Contains("overridden in this workspace"));
        }

        /// <summary>
        /// A sealed rule cannot be overridden, and an override made before it was sealed acts
        /// nowhere.
        /// </summary>
        [Fact]
        public void SealedRule_CannotBeOverridden()
        {
            var database = nameof(SealedRule_CannotBeOverridden);
            Seed(database);

            var inherited = Rule(BaseId, WorkspaceAccessModifier.Protected, BaseClassId);
            AutomationHub.AutomationManager.AddRule(inherited);

            var off = Rule(DerivedId, WorkspaceAccessModifier.Private, BaseClassId, inheritedId: inherited.Id, state: AutomationRuleState.Disabled);
            AutomationHub.AutomationManager.AddRule(off);

            inherited.Sealed = true;
            AutomationHub.AutomationManager.UpdateRule(inherited);

            Assert.Contains(AutomationHub.AutomationManager.Validate(off), x => x.Contains("sealed"));
            Assert.Equal(1, Raise(Object(database, DerivedId, DerivedClassId)));
            Assert.DoesNotContain(AutomationHub.AutomationManager.GetEffectiveRules(DerivedId), x => x.Id == off.Id);
        }

        /// <summary>
        /// A rule's class must be one its workspace knows - its own or an inherited one - and
        /// an override must name a rule the workspace inherits.
        /// </summary>
        [Fact]
        public void Validate_ChecksClassAndOverride()
        {
            var database = nameof(Validate_ChecksClassAndOverride);
            Seed(database);

            var foreign = Rule(OtherId, WorkspaceAccessModifier.Protected, OtherClassId);
            AutomationHub.AutomationManager.AddRule(foreign);

            Assert.Empty(AutomationHub.AutomationManager.Validate(Rule(DerivedId, WorkspaceAccessModifier.Private, BaseClassId)));
            Assert.Contains(AutomationHub.AutomationManager.Validate(Rule(DerivedId, WorkspaceAccessModifier.Private, OtherClassId)), x => x.Contains("class"));
            Assert.Contains(AutomationHub.AutomationManager.Validate(Rule(DerivedId, WorkspaceAccessModifier.Private, inheritedId: foreign.Id)), x => x.Contains("not inherited"));
        }

        /// <summary>
        /// A rule of several classes covers each of them and the classes derived from them, and
        /// every one of them must be a class its workspace knows.
        /// </summary>
        [Fact]
        public void SeveralClasses_CoverEachAndAreChecked()
        {
            var database = nameof(SeveralClasses_CoverEachAndAreChecked);
            Seed(database);

            var rule = Rule(DerivedId, WorkspaceAccessModifier.Private);
            rule.ClassIds = [BaseClassId, UnrelatedClassId];

            Assert.True(AutomationInheritance.Covers(rule, BaseClassId));
            Assert.True(AutomationInheritance.Covers(rule, DerivedClassId));
            Assert.True(AutomationInheritance.Covers(rule, UnrelatedClassId));
            Assert.False(AutomationInheritance.Covers(rule, OtherClassId));
            Assert.True(AutomationInheritance.Covers(Rule(DerivedId, WorkspaceAccessModifier.Private), OtherClassId));
            Assert.Empty(AutomationHub.AutomationManager.Validate(rule));

            rule.ClassIds = [BaseClassId, OtherClassId];

            Assert.Contains(AutomationHub.AutomationManager.Validate(rule), x => x.Contains("class"));
        }

        /// <summary>
        /// A favorite is the reader's own mark, kept per identity and taken away again; nobody
        /// marks nothing. The sidebar lists the reader's own rules apart from the other favorites.
        /// </summary>
        [Fact]
        public void Favorites_ArePersonalAndGroupedInTheSidebar()
        {
            var database = nameof(Favorites_ArePersonalAndGroupedInTheSidebar);
            Seed(database);

            var inherited = Rule(BaseId, WorkspaceAccessModifier.Protected);
            var own = Rule(DerivedId, WorkspaceAccessModifier.Private);
            own.CreatedById = AgentId;
            AutomationHub.AutomationManager.AddRule(inherited);
            AutomationHub.AutomationManager.AddRule(own);

            Assert.False(AutomationHub.AutomationManager.SetFavorite(Guid.Empty, inherited.Id, true));
            Assert.False(AutomationHub.AutomationManager.SetFavorite(AgentId, Guid.NewGuid(), true));
            Assert.True(AutomationHub.AutomationManager.SetFavorite(AgentId, inherited.Id, true));
            Assert.True(AutomationHub.AutomationManager.SetFavorite(AgentId, own.Id, true));
            Assert.Equal(2, AutomationHub.AutomationManager.GetFavoriteRuleIds(AgentId).Count);
            Assert.Empty(AutomationHub.AutomationManager.GetFavoriteRuleIds(Guid.Empty));

            var workspace = CoreHub.WorkspaceManager.GetWorkspace(DerivedId);
            var (mine, favorites) = global::KleeneStar.Automation.WebFragment.AutomationSidebarRulesFragment.Groups(workspace, AgentId);

            Assert.Equal([own.Id], mine.Select(x => x.Id));
            Assert.Equal([inherited.Id], favorites.Select(x => x.Id));

            Assert.True(AutomationHub.AutomationManager.SetFavorite(AgentId, inherited.Id, false));
            Assert.Empty(global::KleeneStar.Automation.WebFragment.AutomationSidebarRulesFragment.Groups(workspace, AgentId).Favorites);
            Assert.Empty(global::KleeneStar.Automation.WebFragment.AutomationSidebarRulesFragment.Groups(workspace, Guid.Empty).Mine);
        }

        /// <summary>
        /// Removing an inherited rule leaves its overrides as rules of their own.
        /// </summary>
        [Fact]
        public void RemovingTheInheritedRule_KeepsTheOverride()
        {
            var database = nameof(RemovingTheInheritedRule_KeepsTheOverride);
            Seed(database);

            var inherited = Rule(BaseId, WorkspaceAccessModifier.Protected, BaseClassId);
            AutomationHub.AutomationManager.AddRule(inherited);

            var replacement = Rule(DerivedId, WorkspaceAccessModifier.Private, BaseClassId, inheritedId: inherited.Id);
            AutomationHub.AutomationManager.AddRule(replacement);
            AutomationHub.AutomationManager.RemoveRule(inherited.Id);

            var kept = AutomationHub.AutomationManager.GetRule(replacement.Id);

            Assert.NotNull(kept);
            Assert.Null(kept.InheritedId);
            Assert.Equal(1, Raise(Object(database, DerivedId, DerivedClassId)));
        }
    }
}
