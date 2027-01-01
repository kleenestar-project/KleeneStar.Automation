using KleeneStar.Automation.WebAutomation;
using KleeneStar.Automation.WebParameter;
using KleeneStar.Core;
using KleeneStar.Core.WebControl;
using KleeneStar.Core.WebParameter;
using KleeneStar.Core.WebScope;
using KleeneStar.Core.WebUri;
using KleeneStar.Model.Entities;
using System;
using System.Linq;
using WebExpress.WebApp.WebPage;
using WebExpress.WebApp.WebScope;
using WebExpress.WebCore.Internationalization;
using WebExpress.WebCore.WebAttribute;
using WebExpress.WebCore.WebPage;
using WebExpress.WebUI.WebControl;
using WebExpress.WebUI.WebIcon;

namespace KleeneStar.Automation.WWW.Automation._workspacekey_.Rules._ruleid_
{
    /// <summary>
    /// Shows an automation rule the workspace sees: its own or an inherited one.
    /// </summary>
    /// <remarks>
    /// The overview's list view shows the same beside the list (<see cref="Preview"/>). It reads: what triggers the rule, which objects it
    /// covers, its state and inheritance, the account it acts as, its steps and its latest jobs.
    /// The headline starts it; its "…" menu changes, overrides, marks or deletes it, all in a
    /// modal. Workspace administration
    /// (<see cref="AutomationAuthorization"/>, demanded in <c>Process</c>).
    /// </remarks>
    [WebIcon<IconBolt>]
    [Title("kleenestar.automation:automation.rule.title")]
    [SegmentGuid<RuleIdParameter>]
    [Scope<IScopeGeneral>]
    [Scope<IScopeWorkspaceAdministration>]
    public sealed class Index : IPage<VisualTreeWebApp>, IScopeGeneral, IScopeWorkspaceAdministration
    {
        /// <summary>
        /// The most jobs the page lists; the jobs page holds them all.
        /// </summary>
        private const int JobCount = 10;

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        public Index()
        {
        }

        /// <summary>
        /// Processing of the resource.
        /// </summary>
        /// <param name="renderContext">The context for rendering the page.</param>
        /// <param name="visualTree">The visual tree of the web application.</param>
        public void Process(IRenderContext renderContext, VisualTreeWebApp visualTree)
        {
            Show(renderContext, visualTree, false);
        }

        /// <summary>
        /// Shows the rule of the request.
        /// </summary>
        /// <param name="renderContext">The context for rendering the page.</param>
        /// <param name="visualTree">The visual tree of the web application.</param>
        /// <param name="preview">Whether the rule is shown beside the list, with a way to its page.</param>
        internal static void Show(IRenderContext renderContext, VisualTreeWebApp visualTree, bool preview)
        {
            var request = renderContext.Request;
            var keyParameter = request.GetParameter<WorkspaceKeyParameter>();
            var workspace = CoreHub.WorkspaceManager.GetWorkspaceByKey(keyParameter?.Value);

            // the page is workspace administration; a refusal is answered by WebExpress in place
            AutomationAuthorization.Demand(workspace, request);

            visualTree.BreadcrumbUri = WorkspaceBreadcrumb.For(renderContext, workspace, CoreHub.GetUri<global::KleeneStar.Automation.WWW.Automation._workspacekey_.Index>()?.BindParameters(keyParameter), request.Uri);
            visualTree.Content.MainPanel.Headline.Title = "kleenestar.automation:automation.rule.title";

            if (!preview)
            {
                var rules = CoreHub.GetUri<global::KleeneStar.Automation.WWW.Automation._workspacekey_.Index>()?.BindParameters(keyParameter);

                // the way back stands before the title, as on the page of a job, a form or a workflow
                visualTree.Content.MainPanel.Headline.AddPrologue(new ControlButtonLink("automation-rule-back")
                {
                    Text = _ => "kleenestar.automation:automation.back",
                    Icon = _ => new IconArrowLeft(),
                    Margin = _ => new PropertySpacingMargin(PropertySpacing.Space.Two),
                    BackgroundColor = _ => new PropertyColorButton(TypeColorButton.Secondary),
                    Outline = _ => true,
                    Uri = _ => rules
                });
            }

            if (workspace is null)
            {
                return;
            }

            var rule = Guid.TryParse(request.GetParameter<RuleIdParameter>()?.Value, out var ruleId)
                ? AutomationHub.AutomationManager.GetRule(ruleId)
                : null;

            // the page shows what the workspace sees: its own rules and the inherited ones
            if (rule is null
                || (rule.WorkspaceId != workspace.Id && !AutomationHub.AutomationManager.GetInheritedRules(workspace.Id).Any(x => x.Id == rule.Id)))
            {
                return;
            }

            string Translate(string key) => I18N.Translate(renderContext, key);

            var name = rule.Name;

            visualTree.Content.MainPanel.Headline.Title = name;

            if (preview)
            {
                var full = AutomationRuleView.UriOf<Index>(rule, request);

                visualTree.Content.MainPanel.Headline.AddSecondary(new ControlButtonLink("automation-rule-preview-open")
                {
                    Text = _ => "kleenestar.core:object.preview.open.label",
                    Tooltip = _ => "kleenestar.core:object.preview.open.label",
                    Icon = _ => new IconArrowUpRightFromSquare(),
                    Uri = _ => full,
                    Outline = _ => true,
                    Size = _ => TypeSizeButton.Small,
                    Margin = _ => new PropertySpacingMargin(PropertySpacing.Space.Two, PropertySpacing.Space.None, PropertySpacing.Space.None, PropertySpacing.Space.None)
                });
            }

            Actions(visualTree, rule, workspace, request);

            if (!ProseText.IsEmpty(rule.Description))
            {
                var description = ProseText.ToPlainText(rule.Description);

                visualTree.Content.MainPanel.AddPrimary(new ControlText()
                {
                    Text = _ => description,
                    TextColor = _ => new PropertyColorText(TypeColorText.Secondary),
                    Margin = _ => new PropertySpacingMargin(PropertySpacing.Space.None, PropertySpacing.Space.None, PropertySpacing.Space.Three, PropertySpacing.Space.None)
                });
            }

            var properties = new ControlDescriptionList("automation-rule-properties") { Horizontal = _ => true };

            // each value by its type: icon, picture, coloured chip, avatar, code
            void Property(string term, IControl value)
            {
                properties.Add(new ControlDescriptionListItem(null, value) { Term = _ => term });
            }

            Property(Translate("kleenestar.automation:automation.rule.trigger"), AutomationRuleSheet.Trigger(rule, request));
            Property(Translate("kleenestar.automation:automation.rule.class"), AutomationRuleSheet.Classes(rule, request));

            if (!string.IsNullOrWhiteSpace(rule.Condition))
            {
                Property(Translate("kleenestar.automation:automation.rule.condition"), AutomationRuleSheet.Condition(rule.Condition));
            }

            Property(Translate("kleenestar.automation:automation.rule.state"), AutomationRuleSheet.State(rule, request));
            Property(Translate("kleenestar.automation:automation.rule.inheritance"), AutomationRuleSheet.Inheritance(rule, workspace, request));
            Property(Translate("kleenestar.automation:automation.rule.runas"), AutomationRuleSheet.RunAs(rule, request));
            Property(Translate("kleenestar.automation:automation.rule.updated"), AutomationRuleSheet.Moment(rule.Updated, request));

            visualTree.Content.MainPanel.AddPrimary(properties);

            // the steps as the rule editor shows them
            visualTree.Content.MainPanel.AddPrimary(Heading("kleenestar.automation:automation.rule.actions"));
            visualTree.Content.MainPanel.AddPrimary(AutomationRuleSheet.Steps(rule, workspace, request));

            Jobs(visualTree, rule, request);
        }

        /// <summary>
        /// Adds the actions of the headline: start an active rule, change and delete an own rule, override an inherited one.
        /// </summary>
        private static void Actions(VisualTreeWebApp visualTree, AutomationRule rule, Workspace workspace, WebExpress.WebCore.WebMessage.IRequest request)
        {
            var headline = visualTree.Content.MainPanel.Headline;
            var favorite = AutomationRuleView.UriOf<Favorite>(rule, request);
            var isFavorite = AutomationRuleView.IsFavorite(rule, request);

            if (AutomationRuleView.MayStart(rule, workspace))
            {
                var start = AutomationRuleView.UriOf<Start>(rule, request);

                headline.AddPrimary(new ControlButtonLink("automation-rule-start")
                {
                    Text = _ => "kleenestar.automation:automation.rule.start",
                    Icon = _ => new IconPlay(),
                    PrimaryAction = _ => new ActionModal("modal-form", start, TypeModalSize.Default),
                    BackgroundColor = _ => new PropertyColorButton(TypeColorButton.Success),
                    Margin = _ => new PropertySpacingMargin(PropertySpacing.Space.None, PropertySpacing.Space.Two, PropertySpacing.Space.None, PropertySpacing.Space.None)
                });
            }

            if (rule.WorkspaceId == workspace.Id)
            {
                var edit = AutomationRuleView.UriOf<Edit>(rule, request);
                var delete = AutomationRuleView.UriOf<Delete>(rule, request);

                headline.More.AddPrimary(new ControlDropdownItemLink("automation-rule-edit")
                {
                    Text = _ => "webexpress.webapp:edit.label",
                    Icon = _ => new IconPen(),
                    PrimaryAction = _ => new ActionModal("modal-form", edit, TypeModalSize.ExtraLarge)
                });
                headline.More.AddSecondary(new ControlDropdownItemLink("automation-rule-delete")
                {
                    Text = _ => "webexpress.webapp:delete.label",
                    Icon = _ => new IconTrash(),
                    Color = _ => TypeColorText.Danger,
                    PrimaryAction = _ => new ActionModal("modal-form", delete, TypeModalSize.Small)
                });
            }
            else if (AutomationRuleView.MayOverride(rule, workspace))
            {
                var overrideUri = AutomationRuleView.UriOf<Override>(rule, request);

                headline.More.AddPrimary(new ControlDropdownItemLink("automation-rule-override")
                {
                    Text = _ => "kleenestar.automation:automation.rule.override",
                    Icon = _ => new IconCodeBranch(),
                    PrimaryAction = _ => new ActionModal("modal-form", overrideUri, TypeModalSize.ExtraLarge)
                });
            }

            // the reader's own mark: the favorites are listed in the sidebar
            headline.More.AddPrimary(new ControlDropdownItemLink("automation-rule-favorite")
            {
                Text = _ => isFavorite ? "kleenestar.automation:automation.rule.favorite.remove" : "kleenestar.automation:automation.rule.favorite.add",
                Icon = _ => new IconStar(),
                PrimaryAction = _ => new ActionModal("modal-form", favorite, TypeModalSize.Small)
            });
        }

        /// <summary>
        /// Adds the latest jobs of the rule, each linking to its log.
        /// </summary>
        private static void Jobs(VisualTreeWebApp visualTree, AutomationRule rule, WebExpress.WebCore.WebMessage.IRequest request)
        {
            string Translate(string key) => I18N.Translate(request, key);

            var jobs = AutomationHub.AutomationManager.GetJobs(rule.WorkspaceId, null, 200)
                .Where(x => x.RuleId == rule.Id)
                .OrderByDescending(x => x.Updated)
                .Take(JobCount)
                .ToList();

            visualTree.Content.MainPanel.AddPrimary(Heading("kleenestar.automation:automation.job.heading"));

            if (jobs.Count == 0)
            {
                visualTree.Content.MainPanel.AddPrimary(new ControlText()
                {
                    Text = _ => "kleenestar.automation:automation.job.empty",
                    TextColor = _ => new PropertyColorText(TypeColorText.Secondary)
                });

                return;
            }

            var table = new ControlTable() { Striped = _ => TypeStripedTable.Row }
                .AddColumn(Translate("kleenestar.automation:automation.job.object"))
                .AddColumn(Translate("kleenestar.automation:automation.job.state.label"))
                .AddColumn(Translate("kleenestar.automation:automation.job.updated"))
                .AddColumn(Translate("kleenestar.automation:automation.job.error"));

            foreach (var job in jobs)
            {
                var key = CoreHub.ObjectManager.GetObject(job.ObjectId)?.Key ?? "-";
                var error = job.LastError ?? string.Empty;
                var log = global::KleeneStar.Automation.WWW.Api._1_.Automation._workspacekey_.JobTable.UriOf<global::KleeneStar.Automation.WWW.Automation._workspacekey_.Jobs._jobid_.Index>(job, request);

                table.AddRow
                (
                    new ControlTableCellPanel().Add(new ControlLink() { Text = _ => key, Uri = _ => log }),
                    new ControlTableCellPanel().Add(AutomationRuleSheet.State(job, request)),
                    new ControlTableCellPanel().Add(AutomationRuleSheet.Moment(job.Updated, request)),
                    new ControlTableCell() { Text = _ => error }
                );
            }

            visualTree.Content.MainPanel.AddPrimary(table);
        }

        /// <summary>
        /// Returns the heading of a section of the page.
        /// </summary>
        private static ControlText Heading(string key)
        {
            return new ControlText()
            {
                Text = _ => key,
                Format = _ => TypeFormatText.H5,
                Margin = _ => new PropertySpacingMargin(PropertySpacing.Space.None, PropertySpacing.Space.None, PropertySpacing.Space.Four, PropertySpacing.Space.Two)
            };
        }
    }
}
