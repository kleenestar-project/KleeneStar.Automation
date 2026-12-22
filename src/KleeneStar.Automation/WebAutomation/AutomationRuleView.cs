using KleeneStar.Core.WebRestApi;
using KleeneStar.Automation.WebParameter;
using KleeneStar.Core;
using KleeneStar.Core.WebParameter;
using KleeneStar.Model;
using KleeneStar.Model.Entities;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using WebExpress.WebApp.WebRestApi;
using WebExpress.WebCore.Internationalization;
using WebExpress.WebCore.WebMessage;
using WebExpress.WebCore.WebUri;
using WebExpress.WebUI.WebControl;
using WebExpress.WebUI.WebIcon;

namespace KleeneStar.Automation.WebAutomation
{
    /// <summary>
    /// What the overview, the list and the detail page of the automation show of a rule: the
    /// rules a workspace sees (its own and the inherited ones), their texts and their addresses.
    /// </summary>
    /// <remarks>
    /// The table and the list read the rules through the database, so that search, sort and paging
    /// run in the query; this class names which rows they may read and how one is described, so
    /// both say the same about a rule.
    /// </remarks>
    internal static class AutomationRuleView
    {
        /// <summary>
        /// The id of the overview's search, which table and list bind to.
        /// </summary>
        public const string SearchId = "automation-rule-search";

        /// <summary>
        /// The id of the overview's pager, which table and list bind to.
        /// </summary>
        public const string PagingId = "automation-rule-paging";

        /// <summary>
        /// The id of the jobs page's search.
        /// </summary>
        public const string JobSearchId = "automation-job-search";

        /// <summary>
        /// The id of the jobs page's pager.
        /// </summary>
        public const string JobPagingId = "automation-job-paging";

        /// <summary>
        /// Returns the workspace a request names, when the caller may administer it.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <returns>The workspace, or <see langword="null"/> when it is unknown or not the caller's to administer.</returns>
        public static Workspace Workspace(IRequest request)
        {
            var workspace = CoreHub.WorkspaceManager.GetWorkspaceByKey(request?.GetParameter<WorkspaceKeyParameter>()?.Value);

            return AutomationAuthorization.MayAdminister(workspace, request) ? workspace : null;
        }

        /// <summary>
        /// Returns the rules a workspace sees: its own and those it inherits.
        /// </summary>
        /// <param name="context">The database context.</param>
        /// <param name="workspace">The workspace, or <see langword="null"/> for none.</param>
        /// <returns>The rules, not materialized.</returns>
        public static IQueryable<AutomationRule> Rules(KleeneStarDbContext context, Workspace workspace)
        {
            if (context is null || workspace is null)
            {
                return Enumerable.Empty<AutomationRule>().AsQueryable();
            }

            var id = workspace.Id;
            var inherited = AutomationHub.AutomationManager.GetInheritedRules(id).Select(x => x.Id).ToList();

            return context.AutomationRules.AsNoTracking().Where(x => x.WorkspaceId == id || inherited.Contains(x.Id));
        }

        /// <summary>
        /// Returns the jobs a workspace sees: those raised in it and those of its own rules.
        /// </summary>
        /// <param name="context">The database context.</param>
        /// <param name="workspace">The workspace, or <see langword="null"/> for none.</param>
        /// <returns>The jobs, not materialized.</returns>
        public static IQueryable<AutomationJob> Jobs(KleeneStarDbContext context, Workspace workspace)
        {
            if (context is null || workspace is null)
            {
                return Enumerable.Empty<AutomationJob>().AsQueryable();
            }

            var id = workspace.Id;
            var rules = AutomationHub.AutomationManager.GetRules(id).Select(x => x.Id).ToList();

            return context.AutomationJobs.AsNoTracking().Where(x => x.WorkspaceId == id || rules.Contains(x.RuleId));
        }

        /// <summary>
        /// Returns the label of a rule's trigger with its parameter.
        /// </summary>
        /// <param name="rule">The rule.</param>
        /// <param name="request">The request, for the reader's language.</param>
        /// <returns>The label.</returns>
        public static string Trigger(AutomationRule rule, IRequest request)
        {
            var label = I18N.Translate(request, AutomationHub.AutomationTriggerManager.Get(rule.Trigger)?.Label ?? rule.Trigger);

            return string.IsNullOrWhiteSpace(rule.TriggerParameter) ? label : $"{label} · {rule.TriggerParameter}";
        }

        /// <summary>
        /// Returns the icon of a rule: the one of its trigger, a bolt without one.
        /// </summary>
        /// <param name="rule">The rule.</param>
        /// <returns>The icon.</returns>
        public static Icon IconOf(AutomationRule rule)
        {
            return AutomationHub.AutomationTriggerManager.Get(rule.Trigger)?.Icon as Icon ?? new IconBolt();
        }

        /// <summary>
        /// Returns the label of a rule's state.
        /// </summary>
        /// <param name="rule">The rule.</param>
        /// <param name="request">The request, for the reader's language.</param>
        /// <returns>The label.</returns>
        public static string State(AutomationRule rule, IRequest request)
        {
            return I18N.Translate(request, rule.State == AutomationRuleState.Active
                ? "kleenestar.automation:automation.rule.state.active"
                : "kleenestar.automation:automation.rule.state.disabled");
        }

        /// <summary>
        /// Returns the classes a rule covers: its class, or all of them.
        /// </summary>
        /// <param name="rule">The rule.</param>
        /// <param name="request">The request, for the reader's language.</param>
        /// <returns>The label.</returns>
        public static string Scope(AutomationRule rule, IRequest request)
        {
            return string.Join(", ", Scopes(rule, request).Select(x => x.Text));
        }

        /// <summary>
        /// Returns the classes a rule is narrowed to with their icons, or the one entry that says it
        /// applies to all.
        /// </summary>
        /// <param name="rule">The rule.</param>
        /// <param name="request">The request, for the reader's language.</param>
        /// <returns>The chips.</returns>
        public static IReadOnlyList<RestApiTableCellChip> Scopes(AutomationRule rule, IRequest request)
        {
            return rule.ClassIds is { Count: > 0 } classIds
                ? [.. classIds.Select(classId => CoreHub.ClassManager.GetClass(classId) is { } @class
                    ? TableTemplates.Class(@class)
                    : new RestApiTableCellChip { Text = classId.ToString() })]
                : [new RestApiTableCellChip { Text = I18N.Translate(request, "kleenestar.automation:automation.rule.class.all") }];
        }

        /// <summary>
        /// Returns how a rule is inherited: for an own rule how far it reaches, whether it is
        /// sealed and what it overrides; for an inherited one where it comes from and whether it
        /// acts here.
        /// </summary>
        /// <param name="rule">The rule.</param>
        /// <param name="workspace">The workspace the rule is seen from.</param>
        /// <param name="request">The request, for the reader's language.</param>
        /// <returns>The label.</returns>
        public static string Inheritance(AutomationRule rule, Workspace workspace, IRequest request)
        {
            string Translate(string key) => I18N.Translate(request, key);

            if (rule.WorkspaceId != workspace.Id)
            {
                var from = CoreHub.WorkspaceManager.GetWorkspace(rule.WorkspaceId)?.Name ?? string.Empty;
                var acts = AutomationHub.AutomationManager.GetEffectiveRules(workspace.Id).Any(x => x.Id == rule.Id);
                var here = Translate(acts
                    ? rule.State == AutomationRuleState.Active ? "kleenestar.automation:automation.rule.inherited.acts" : "kleenestar.automation:automation.rule.state.disabled"
                    : "kleenestar.automation:automation.rule.inherited.replaced");

                return string.Format(Translate("kleenestar.automation:automation.rule.inherited.by"), from)
                    + " · " + here
                    + (rule.Sealed ? " · " + Translate("kleenestar.automation:automation.rule.sealed") : string.Empty);
            }

            var text = Translate($"kleenestar.automation:automation.rule.modifier.{rule.AccessModifier.ToString().ToLowerInvariant()}");

            if (rule.Sealed)
            {
                text += " · " + Translate("kleenestar.automation:automation.rule.sealed");
            }

            if (rule.InheritedId is Guid baseId)
            {
                text += " · " + string.Format(Translate("kleenestar.automation:automation.rule.overrides"), AutomationHub.AutomationManager.GetRule(baseId)?.Name ?? baseId.ToString());
            }

            return text;
        }

        /// <summary>
        /// Returns whether a workspace may override an inherited rule: it is not sealed and no
        /// rule of the workspace overrides it yet.
        /// </summary>
        /// <param name="rule">The inherited rule.</param>
        /// <param name="workspace">The workspace.</param>
        /// <returns><see langword="true"/> when an override may be made.</returns>
        public static bool MayOverride(AutomationRule rule, Workspace workspace)
        {
            return rule.WorkspaceId != workspace.Id
                && !rule.Sealed
                && !AutomationHub.AutomationManager.GetRules(workspace.Id).Any(x => x.InheritedId == rule.Id);
        }

        /// <summary>
        /// Returns whether the reader marked a rule as a favorite.
        /// </summary>
        /// <param name="rule">The rule.</param>
        /// <param name="request">The request naming the reader.</param>
        /// <returns><see langword="true"/> when it is a favorite.</returns>
        public static bool IsFavorite(AutomationRule rule, IRequest request)
        {
            return AutomationHub.AutomationManager.GetFavoriteRuleIds(CoreHub.SessionManager.GetCurrentIdentityId(request)).Contains(rule.Id);
        }

        /// <summary>
        /// Returns the address of a page of a rule, bound to the workspace of the request.
        /// </summary>
        /// <typeparam name="TPage">The page.</typeparam>
        /// <param name="rule">The rule.</param>
        /// <param name="request">The request naming the workspace.</param>
        /// <returns>The address.</returns>
        public static IUri UriOf<TPage>(AutomationRule rule, IRequest request)
            where TPage : WebExpress.WebCore.WebEndpoint.IEndpoint
        {
            return CoreHub.GetUri<TPage>()?
                .BindParameters(request.GetParameter<WorkspaceKeyParameter>())?
                .BindParameters(new RuleIdParameter(rule.Id));
        }

        /// <summary>
        /// Determines whether a rule may be started by hand from a workspace: it is active and
        /// acts there, so no override of the workspace replaces it.
        /// </summary>
        /// <param name="rule">The rule.</param>
        /// <param name="workspace">The workspace the rule is seen from.</param>
        /// <returns><see langword="true"/> when it may.</returns>
        public static bool MayStart(AutomationRule rule, Workspace workspace)
        {
            return rule?.State == AutomationRuleState.Active
                && workspace is not null
                && (rule.WorkspaceId == workspace.Id || AutomationInheritance.ActsIn(rule, workspace));
        }

        /// <summary>
        /// Returns the menu of a rule: start, change, override or delete it, or open its page.
        /// </summary>
        /// <param name="rule">The rule.</param>
        /// <param name="workspace">The workspace the rule is seen from.</param>
        /// <param name="request">The request.</param>
        /// <returns>The entries of the menu.</returns>
        public static IEnumerable<RestApiOption> Options(AutomationRule rule, Workspace workspace, IRequest request)
        {
            yield return new RestApiOptionHeader(request)
            {
                Text = "webexpress.webapp:header.setting.label"
            };

            yield return new RestApiOptionCustom(request)
            {
                Text = I18N.Translate(request, "kleenestar.automation:automation.rule.open"),
                Icon = new IconArrowUpRightFromSquare(),
                Uri = UriOf<global::KleeneStar.Automation.WWW.Automation._workspacekey_.Rules._ruleid_.Index>(rule, request)
            };

            if (MayStart(rule, workspace))
            {
                yield return new RestApiOptionCustom(request)
                {
                    Text = I18N.Translate(request, "kleenestar.automation:automation.rule.start"),
                    Icon = new IconPlay(),
                    PrimaryAction = new ActionModal("modal-form", UriOf<global::KleeneStar.Automation.WWW.Automation._workspacekey_.Rules._ruleid_.Start>(rule, request), TypeModalSize.Default)
                };
            }

            yield return new RestApiOptionCustom(request)
            {
                Text = I18N.Translate(request, IsFavorite(rule, request) ? "kleenestar.automation:automation.rule.favorite.remove" : "kleenestar.automation:automation.rule.favorite.add"),
                Icon = new IconStar(),
                PrimaryAction = new ActionModal("modal-form", UriOf<global::KleeneStar.Automation.WWW.Automation._workspacekey_.Rules._ruleid_.Favorite>(rule, request), TypeModalSize.Small)
            };

            if (rule.WorkspaceId == workspace.Id)
            {
                yield return new RestApiOptionEdit(request)
                {
                    Icon = new IconPen(),
                    PrimaryAction = new ActionModal("modal-form", UriOf<global::KleeneStar.Automation.WWW.Automation._workspacekey_.Rules._ruleid_.Edit>(rule, request), TypeModalSize.ExtraLarge)
                };

                yield return new RestApiOptionSeparator(request);
                yield return new RestApiOptionDelete(request)
                {
                    Icon = new IconTrash(),
                    PrimaryAction = new ActionModal("modal-form", UriOf<global::KleeneStar.Automation.WWW.Automation._workspacekey_.Rules._ruleid_.Delete>(rule, request), TypeModalSize.Small)
                };
            }
            else if (MayOverride(rule, workspace))
            {
                yield return new RestApiOptionCustom(request)
                {
                    Text = I18N.Translate(request, "kleenestar.automation:automation.rule.override"),
                    Icon = new IconCodeBranch(),
                    PrimaryAction = new ActionModal("modal-form", UriOf<global::KleeneStar.Automation.WWW.Automation._workspacekey_.Rules._ruleid_.Override>(rule, request), TypeModalSize.ExtraLarge)
                };
            }
        }
    }
}
