using KleeneStar.Core;
using KleeneStar.Core.WebControl;
using KleeneStar.Core.WebParameter;
using KleeneStar.Core.WebRestApi;
using KleeneStar.Model.Entities;
using System;
using System.Collections.Generic;
using System.Linq;
using WebExpress.WebApp.WebControl;
using WebExpress.WebApp.WebData;
using WebExpress.WebCore.Internationalization;
using WebExpress.WebCore.WebMessage;
using WebExpress.WebCore.WebPage;
using WebExpress.WebCore.WebUri;
using WebExpress.WebIndex.Queries;
using WebExpress.WebUI.WebControl;
using WebExpress.WebUI.WebIcon;

namespace KleeneStar.Automation.WebAutomation.Editor
{
    /// <summary>
    /// The wizard a rule is created, changed and overridden in, step by step as a work structure
    /// is: what the rule is called, when it runs, what it looks at, what it does and how far it
    /// reaches.
    /// </summary>
    /// <remarks>
    /// The steps of the flow are edited in the graphical block editor
    /// (<see cref="AutomationBlockTypes"/>); the wizard loads and saves through the rule endpoint,
    /// which answers the flow as a tree as well as its text and writes a tree it receives back as
    /// text (<see cref="AutomationBlocks"/>). The wizard renders on its page and in a modal
    /// alike, so everything it says sits inside its steps.
    /// </remarks>
    public static class AutomationRuleWizard
    {
        private const string Prefix = "kleenestar.automation:automation.wizard";

        /// <summary>
        /// Builds the wizard.
        /// </summary>
        /// <param name="renderContext">The context of the page.</param>
        /// <param name="workspace">The workspace the rule belongs to.</param>
        /// <param name="rule">The rule to change, or <see langword="null"/> for a new one.</param>
        /// <param name="overridden">The rule of a base the rule overrides, or <see langword="null"/>.</param>
        /// <returns>The wizard.</returns>
        public static ControlDataWizard Build(IRenderContext renderContext, Workspace workspace, AutomationRule rule, AutomationRule overridden)
        {
            string Translate(string key) => I18N.Translate(renderContext, key);

            var keyParameter = new WorkspaceKeyParameter(workspace.Key);
            var api = CoreHub.GetUri<global::KleeneStar.Automation.WWW.Api._1_.Automation._workspacekey_.Index>()?.BindParameters(keyParameter)?.ToString();
            var service = rule is null && overridden is not null ? $"{api}?inherit={overridden.Id}" : api;
            var chain = AutomationInheritance.Chain(workspace).Select(x => x.Item1).ToList();
            var classes = chain
                .SelectMany(link => CoreHub.ClassManager
                    .GetClasses(new Query<Class>().WhereEquals(x => x.WorkspaceId, link.Id))
                    .Where(x => x.State == ClassState.Active)
                    .OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase)
                    .Select(x => (Class: x, Link: link)))
                .ToList();
            var context = new AutomationFormContext
            {
                Workspace = workspace,
                Classes = [.. classes.Select(x => x.Class)],
                Translate = Translate
            };

            var wizard = new ControlDataWizard("automation-rule-wizard")
            {
                ServiceFactory = _ => DataServiceDescriptor.FormData(service),
                ItemId = _ => rule?.Id.ToString(),
                Mode = _ => rule is null ? TypeRestFormMode.Add : TypeRestFormMode.Edit,
                Method = _ => RequestMethod.POST,
                FinishLabel = _ => rule is null ? $"{Prefix}.finish.add" : $"{Prefix}.finish.edit",
                FinishIcon = _ => rule is null ? new IconPlus() : new IconSave(),
                SuccessAction = _ => TypeRestFormSuccess.FollowUri
            };

            wizard.Add(RulePage(rule, overridden, Translate), TriggerPage(rule ?? overridden, Translate), ScopePage(classes, workspace, Translate), FlowPage(context), SettingsPage((rule ?? overridden)?.RunAsId, Translate));

            return wizard;
        }

        /// <summary>
        /// The first step: the name and whether the rule acts.
        /// </summary>
        private static ControlDataWizardPage RulePage(AutomationRule rule, AutomationRule overridden, Func<string, string> translate)
        {
            var page = new ControlDataWizardPage("rule")
            {
                Title = _ => $"{Prefix}.rule.title",
                Subtitle = _ => $"{Prefix}.rule.subtitle",
                SummarySource = _ => "name"
            };

            page.Add(new PresetHiddenInput("automation-rule-id") { Name = _ => "id", Value = _ => rule?.Id.ToString() ?? string.Empty });
            page.Add(new PresetHiddenInput("automation-rule-inherited") { Name = _ => "inheritedId", Value = _ => overridden?.Id.ToString() ?? string.Empty });

            // an override starts as a copy of the rule it replaces, and says so
            if (overridden is not null)
            {
                var from = CoreHub.WorkspaceManager.GetWorkspace(overridden.WorkspaceId)?.Name ?? string.Empty;
                var notice = string.Format(translate("kleenestar.automation:automation.rule.override.notice"), overridden.Name, from);

                page.Add(new ControlFormItemStaticText() { Label = _ => $"{Prefix}.rule.override", Text = _ => notice });
            }

            // the state is chosen as a class's is: a coloured chip, one of two
            var state = new ControlFormItemInputSelection("automation-rule-state")
            {
                Name = _ => "state",
                Label = _ => "kleenestar.automation:automation.rule.state",
                Help = _ => $"{Prefix}.rule.state.help",
                Required = _ => true,
                StickySelection = _ => true
            };

            state.Add
            (
                new ControlFormItemInputSelectionItem("active") { Text = _ => translate("kleenestar.automation:automation.rule.state.active"), Icon = _ => ChoiceIcon.State("active"), Color = _ => TypeColorSelection.Success },
                new ControlFormItemInputSelectionItem("disabled") { Text = _ => translate("kleenestar.automation:automation.rule.state.disabled"), Icon = _ => ChoiceIcon.State("disabled"), Color = _ => TypeColorSelection.Danger }
            );

            page.Add
            (
                new ControlFormItemInputText("automation-rule-name")
                {
                    Name = _ => "name",
                    Label = _ => "kleenestar.automation:automation.rule.name",
                    Placeholder = _ => $"{Prefix}.rule.name.placeholder",
                    Required = _ => true
                },
                state
            );

            return page;
        }

        /// <summary>
        /// The second step: the event the rule runs on, as tiles, and what narrows it.
        /// </summary>
        private static ControlDataWizardPage TriggerPage(AutomationRule rule, Func<string, string> translate)
        {
            var page = new ControlDataWizardPage("trigger")
            {
                Title = _ => $"{Prefix}.trigger.title",
                Subtitle = _ => $"{Prefix}.trigger.subtitle"
            };
            var tiles = new PresetInputTile(rule?.Trigger)
            {
                Name = _ => "trigger",
                Help = _ => $"{Prefix}.trigger.help",
                Searchable = _ => true,
                SearchPlaceholder = _ => $"{Prefix}.trigger.search",
                Columns = _ => 3,
                Required = _ => true
            };

            foreach (var trigger in AutomationHub.AutomationTriggerManager.Triggers)
            {
                var label = translate(trigger.Label);
                var card = new ControlTileCard(trigger.Key)
                {
                    Header = _ => label,
                    Icon = _ => trigger.Icon ?? new IconBolt(),
                    Badge = _ => trigger.Scheduled ? translate($"{Prefix}.trigger.scheduled") : null
                };

                if (trigger.Parameter is not null)
                {
                    var parameter = string.Format(translate($"{Prefix}.trigger.parameter"), translate(trigger.Parameter));

                    card.Add(new ControlText { Text = _ => parameter });
                }

                tiles.Add(card);
            }

            page.Add
            (
                tiles,
                new ControlFormItemInputText("automation-rule-parameter")
                {
                    Name = _ => "triggerParameter",
                    Label = _ => "kleenestar.automation:automation.rule.parameter",
                    Help = _ => $"{Prefix}.trigger.parameter.help"
                }
            );

            return page;
        }

        /// <summary>
        /// The third step: the objects the rule looks at.
        /// </summary>
        private static ControlDataWizardPage ScopePage(List<(Class Class, Workspace Link)> classes, Workspace workspace, Func<string, string> translate)
        {
            var page = new ControlDataWizardPage("scope")
            {
                Title = _ => $"{Prefix}.scope.title",
                Subtitle = _ => $"{Prefix}.scope.subtitle"
            };
            // the classes are chosen with their icons, as a class is everywhere else; several may
            // be chosen, and left empty the rule covers every class
            var scope = new ControlFormItemInputSelection("automation-rule-class")
            {
                Name = _ => "classIds",
                MultiSelect = _ => true,
                Label = _ => "kleenestar.automation:automation.rule.class",
                Placeholder = _ => "kleenestar.automation:automation.rule.class.all",
                Help = _ => $"{Prefix}.scope.class.help"
            };

            // the classes of the workspace and of the bases it inherits from: a rule of a base's
            // class covers the classes derived from it
            foreach (var (@class, link) in classes)
            {
                var label = link.Id == workspace.Id ? @class.Name : $"{@class.Name} ({link.Name})";
                var image = @class.Icon?.Uri;

                scope.Add(new ControlFormItemInputSelectionItem(@class.Id.ToString())
                {
                    Text = _ => label,
                    Image = _ => image,
                    Icon = _ => image is null ? new IconClass() : null
                });
            }

            page.Add
            (
                scope,
                new ControlFormItemInputText("automation-rule-condition")
                {
                    Name = _ => "condition",
                    Label = _ => $"{Prefix}.scope.condition",
                    Placeholder = _ => $"{Prefix}.scope.condition.placeholder",
                    Help = _ => "kleenestar.automation:automation.rule.condition.help"
                }
            );

            return page;
        }

        /// <summary>
        /// The fourth step: what the rule does, as blocks.
        /// </summary>
        private static ControlDataWizardPage FlowPage(AutomationFormContext context)
        {
            // no summary source: the steps travel as JSON, which the step indicator would print
            var page = new ControlDataWizardPage("flow")
            {
                Title = _ => $"{Prefix}.flow.title",
                Subtitle = _ => $"{Prefix}.flow.subtitle"
            };
            var blocks = AutomationBlockTypes.Configure(new ControlFormItemInputBlocks("automation-rule-flow")
            {
                Name = _ => "flow",
                Label = _ => $"{Prefix}.flow.label",
                Help = _ => $"{Prefix}.flow.help",
                Placeholder = _ => $"{Prefix}.flow.empty",
                Required = _ => true
            }, context);

            page.Add(blocks);

            return page;
        }

        /// <summary>
        /// The last step: whom the rule acts as and how far it reaches into derived workspaces.
        /// </summary>
        private static ControlDataWizardPage SettingsPage(Guid? runAsId, Func<string, string> translate)
        {
            var page = new ControlDataWizardPage("settings")
            {
                Title = _ => $"{Prefix}.settings.title",
                Subtitle = _ => $"{Prefix}.settings.subtitle"
            };
            // how far the rule reaches, chosen as a class's access modifier is
            var modifier = new ControlFormItemInputSelection("automation-rule-modifier")
            {
                Name = _ => "accessModifier",
                Label = _ => "kleenestar.automation:automation.rule.modifier",
                Help = _ => "kleenestar.automation:automation.rule.modifier.help",
                Required = _ => true,
                StickySelection = _ => true
            };

            foreach (var item in new[] { "private", "protected", "internal", "public" })
            {
                modifier.Add(new ControlFormItemInputSelectionItem(item) { Text = _ => translate($"kleenestar.automation:automation.rule.modifier.{item}"), Icon = _ => ChoiceIcon.Modifier(), Color = _ => TypeColorSelection.Primary });
            }

            page.Add
            (
                RunAsSelection(runAsId),
                modifier,
                new ControlFormItemInputCheck("automation-rule-sealed")
                {
                    Name = _ => "sealed",
                    Label = _ => "kleenestar.automation:automation.rule.sealed",
                    Help = _ => "kleenestar.automation:automation.rule.sealed.help",
                    Layout = _ => TypeLayoutCheck.Switch
                }
            );

            return page;
        }

        /// <summary>
        /// Returns the selection of the account a rule acts as: the people a user field of an
        /// object offers, each with portrait or initials. The value is the account name, which
        /// the rule endpoint resolves; an account no longer active stays offered while the rule
        /// acts as it, so opening and saving the rule does not drop it.
        /// </summary>
        /// <param name="runAsId">The account the rule acts as, or <see langword="null"/>.</param>
        /// <returns>The selection.</returns>
        private static ControlFormItemInputSelection RunAsSelection(Guid? runAsId)
        {
            var selection = new ControlFormItemInputSelection("automation-rule-runas")
            {
                Name = _ => "runAs",
                // the framework's selection of people draws every portrait round
                Classes = ["wx-avatar-selection"],
                Label = _ => "kleenestar.automation:automation.rule.runas",
                Placeholder = _ => $"{Prefix}.settings.runas.placeholder",
                Help = _ => "kleenestar.automation:automation.rule.runas.help"
            };

            foreach (var identity in CoreHub.IdentityManager
                .GetIdentities(new Query<Identity>())
                .Where(x => (x.State == IdentityState.Active || x.Id == runAsId) && !string.IsNullOrWhiteSpace(x.UserName))
                .OrderBy(x => x.Name ?? x.UserName, StringComparer.CurrentCultureIgnoreCase))
            {
                var text = string.IsNullOrWhiteSpace(identity.Name) ? identity.UserName : $"{identity.Name} ({identity.UserName})";
                var image = ObjectBoardProjection.AvatarImage(identity);

                selection.Add(new ControlFormItemInputSelectionItem(identity.UserName)
                {
                    Text = _ => text,
                    Image = _ => image is null ? null : new UriEndpoint(image),
                    Icon = _ => image is null ? new IconUser() : null
                });
            }

            return selection;
        }
    }
}
