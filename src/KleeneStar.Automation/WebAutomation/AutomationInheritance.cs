using KleeneStar.Core;
using KleeneStar.Core.WebManager;
using KleeneStar.Model;
using KleeneStar.Model.Entities;
using System;
using System.Collections.Generic;
using System.Linq;

namespace KleeneStar.Automation.WebAutomation
{
    /// <summary>
    /// Which rules act in a workspace: its own, and those of the workspaces it inherits from as
    /// far as their access modifiers reach - the rules of a workspace are inherited like its
    /// classes.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Chain.</b> A workspace inherits from its base, the base from its own, and so on. The
    /// walk follows the core's rules (<see cref="WorkspaceInheritance"/>): it stops at a base the
    /// workspace before it may not inherit from - sealed, or not reaching it - or that is less
    /// visible than it; a base that does not reach the workspace asking is passed over.
    /// </para>
    /// <para>
    /// <b>Reach of a rule.</b> A rule acts in its own workspace always; in a derived one as its
    /// <see cref="AutomationRule.AccessModifier"/> says: <c>Private</c> not at all,
    /// <c>Protected</c> and <c>Internal</c> where the two workspaces share a tenant,
    /// <c>Public</c> everywhere down the chain.
    /// </para>
    /// <para>
    /// <b>Overrides.</b> A rule naming an inherited rule (<see cref="AutomationRule.InheritedId"/>)
    /// takes its place wherever the override reaches; a disabled override switches the inherited
    /// rule off there. A <see cref="AutomationRule.Sealed"/> rule cannot be overridden: it acts
    /// as written, and an override of it - made before it was sealed - acts nowhere.
    /// </para>
    /// <para>
    /// <b>Classes.</b> A rule narrowed to a class covers that class and every class derived from
    /// it, so the rule of a base workspace's <c>Incident</c> acts on the incidents of the
    /// workspaces whose <c>Incident</c> inherits from it.
    /// </para>
    /// </remarks>
    public static class AutomationInheritance
    {
        /// <summary>
        /// How long a class chain may be.
        /// </summary>
        private const int MaxClassDepth = 32;

        /// <summary>
        /// Lists a workspace and the bases it inherits from, closest first, each with whether it
        /// shares a tenant with the workspace.
        /// </summary>
        /// <param name="workspace">The workspace.</param>
        /// <returns>The chain, the workspace itself first; empty for no workspace.</returns>
        public static IReadOnlyList<(Workspace Workspace, bool SharesTenant)> Chain(Workspace workspace)
        {
            if (workspace is null)
            {
                return [];
            }

            var chain = new List<(Workspace, bool)> { (workspace, true) };
            var tenants = workspace.TenantIds;
            var visited = new HashSet<Guid> { workspace.Id };
            var current = workspace;

            while (current.InheritedId is Guid id && id != Guid.Empty && visited.Add(id))
            {
                var ancestor = CoreHub.WorkspaceManager.GetWorkspace(id);

                if (!WorkspaceInheritance.MayInherit(ancestor, current.TenantIds)
                    || WorkspaceInheritance.Breadth(current.AccessModifier) > WorkspaceInheritance.Breadth(ancestor.AccessModifier))
                {
                    break;
                }

                if (WorkspaceInheritance.Reaches(ancestor, tenants))
                {
                    chain.Add((ancestor, WorkspaceInheritance.SharesTenant(ancestor.TenantIds, tenants)));
                }

                current = ancestor;
            }

            return chain;
        }

        /// <summary>
        /// Returns every rule that reaches a workspace, before overrides are applied: its own
        /// and the inherited ones their modifiers let through.
        /// </summary>
        /// <param name="workspace">The workspace.</param>
        /// <param name="rulesOf">Reads the rules of a workspace; null reads the stored ones.</param>
        /// <returns>The rules, the workspace's own first, then by distance.</returns>
        public static IReadOnlyList<AutomationRule> Reaching(Workspace workspace, Func<Guid, IReadOnlyList<AutomationRule>> rulesOf = null)
        {
            rulesOf ??= id => ModelHub.GetAutomationRules(id);

            var reaching = new List<AutomationRule>();

            foreach (var (link, sharesTenant) in Chain(workspace))
            {
                var own = link.Id == workspace.Id;

                reaching.AddRange(rulesOf(link.Id).Where(rule => own || rule.AccessModifier switch
                {
                    WorkspaceAccessModifier.Public => true,
                    WorkspaceAccessModifier.Protected or WorkspaceAccessModifier.Internal => sharesTenant,
                    _ => false
                }));
            }

            return reaching;
        }

        /// <summary>
        /// Returns the rules that act in a workspace: the reaching ones without those an
        /// override replaces. Disabled rules are part of the answer; whether a rule reacts is
        /// its state's business.
        /// </summary>
        /// <param name="workspace">The workspace.</param>
        /// <param name="rulesOf">Reads the rules of a workspace; null reads the stored ones.</param>
        /// <returns>The rules, the workspace's own first.</returns>
        public static IReadOnlyList<AutomationRule> Effective(Workspace workspace, Func<Guid, IReadOnlyList<AutomationRule>> rulesOf = null)
        {
            var reaching = Reaching(workspace, rulesOf);
            var sealedIds = reaching.Where(x => x.Sealed).Select(x => x.Id).ToHashSet();

            // an override of a sealed rule acts nowhere, and replaces nothing
            var overrides = reaching.Where(x => x.InheritedId is Guid id && sealedIds.Contains(id)).Select(x => x.Id).ToHashSet();
            var replaced = reaching
                .Where(x => !overrides.Contains(x.Id) && x.InheritedId is Guid)
                .Select(x => x.InheritedId.Value)
                .ToHashSet();

            return [.. reaching.Where(x => !overrides.Contains(x.Id) && !replaced.Contains(x.Id))];
        }

        /// <summary>
        /// Determines whether a rule acts in a workspace.
        /// </summary>
        /// <param name="rule">The rule.</param>
        /// <param name="workspace">The workspace.</param>
        /// <returns><see langword="true"/> when it does.</returns>
        public static bool ActsIn(AutomationRule rule, Workspace workspace)
        {
            if (rule is null || workspace is null)
            {
                return false;
            }

            // a rule of its own in its own workspace is the common case and needs no walk
            if (rule.WorkspaceId == workspace.Id && rule.InheritedId is null)
            {
                return true;
            }

            return Effective(workspace).Any(x => x.Id == rule.Id);
        }

        /// <summary>
        /// Determines whether a rule covers a class: it covers every class, or the class is one
        /// of its classes or derives from one.
        /// </summary>
        /// <param name="rule">The rule.</param>
        /// <param name="classId">The class.</param>
        /// <returns><see langword="true"/> when it does.</returns>
        public static bool Covers(AutomationRule rule, Guid classId)
        {
            if (rule is null)
            {
                return false;
            }

            if (rule.ClassIds is not { Count: > 0 } wanted)
            {
                return true;
            }

            var current = (Guid?)classId;
            var visited = new HashSet<Guid>();

            for (var depth = 0; depth < MaxClassDepth && current is Guid id && id != Guid.Empty && visited.Add(id); depth++)
            {
                if (wanted.Contains(id))
                {
                    return true;
                }

                current = CoreHub.ClassManager.GetClass(id)?.InheritedId;
            }

            return false;
        }

        /// <summary>
        /// Returns the workspaces a rule acts in: its own and the derived ones it reaches and
        /// no override replaces it in.
        /// </summary>
        /// <param name="rule">The rule.</param>
        /// <returns>The workspaces.</returns>
        public static IReadOnlyList<Workspace> Workspaces(AutomationRule rule)
        {
            if (rule is null)
            {
                return [];
            }

            var own = CoreHub.WorkspaceManager.GetWorkspace(rule.WorkspaceId);

            // a private rule never leaves its workspace
            if (rule.AccessModifier == WorkspaceAccessModifier.Private)
            {
                return own is null ? [] : [own];
            }

            var rules = ModelHub.GetAutomationRules(null).GroupBy(x => x.WorkspaceId).ToDictionary(x => x.Key, x => (IReadOnlyList<AutomationRule>)[.. x]);
            IReadOnlyList<AutomationRule> RulesOf(Guid id) => rules.GetValueOrDefault(id) ?? [];

            return [.. CoreHub.WorkspaceManager
                .GetWorkspaces(new WebExpress.WebIndex.Queries.Query<Workspace>())
                .Where(workspace => workspace.Id == rule.WorkspaceId || Effective(workspace, RulesOf).Any(x => x.Id == rule.Id))];
        }

        /// <summary>
        /// Checks the inheritance of a rule about to be stored: its class must be one its
        /// workspace knows, and an override must name a rule that reaches the workspace, is not
        /// sealed and is not overridden there already.
        /// </summary>
        /// <param name="rule">The rule.</param>
        /// <returns>The problems; empty when there are none.</returns>
        public static IReadOnlyList<string> Check(AutomationRule rule)
        {
            var problems = new List<string>();
            var workspace = CoreHub.WorkspaceManager.GetWorkspace(rule.WorkspaceId);

            if (workspace is null)
            {
                problems.Add("The rule's workspace does not exist.");
                return problems;
            }

            var chain = Chain(workspace).Select(x => x.Workspace.Id).ToHashSet();

            if ((rule.ClassIds ?? []).Any(classId => CoreHub.ClassManager.GetClass(classId) is not { } @class || !chain.Contains(@class.WorkspaceId)))
            {
                problems.Add("The class does not belong to the rule's workspace or to a workspace it inherits from.");
            }

            if (rule.InheritedId is Guid inheritedId)
            {
                var inherited = ModelHub.GetAutomationRule(inheritedId);

                if (inherited is null || inherited.WorkspaceId == rule.WorkspaceId
                    || !Reaching(workspace).Any(x => x.Id == inheritedId))
                {
                    problems.Add("The rule overridden is not inherited by this workspace.");
                }
                else if (inherited.Sealed)
                {
                    problems.Add($"The rule '{inherited.Name}' is sealed and cannot be overridden.");
                }
                else if (ModelHub.GetAutomationRules(rule.WorkspaceId).Any(x => x.Id != rule.Id && x.InheritedId == inheritedId))
                {
                    problems.Add($"The rule '{inherited.Name}' is overridden in this workspace already.");
                }
            }

            return problems;
        }
    }
}
