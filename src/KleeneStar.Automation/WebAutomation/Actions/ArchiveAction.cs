using KleeneStar.Core.WebManager;
using KleeneStar.Core;
using KleeneStar.Model.Entities;
using System.Globalization;
using System;
using WebExpress.WebUI.WebIcon;

namespace KleeneStar.Automation.WebAutomation.Actions
{
    /// <summary>
    /// <c>archive [days]</c> - archives the object when it is done and has not changed for at
    /// least that many days; without days, archives it now.
    /// </summary>
    /// <remarks>
    /// The retention rule of a service desk is a scheduled rule with this one line
    /// (<c>archive 90</c>): it runs over every object of its scope and archives what has been
    /// closed long enough, and leaves everything else alone. An archived object leaves the
    /// working lists and stays readable, searchable and restorable; nothing is deleted.
    /// </remarks>
    public sealed class ArchiveAction : IAutomationAction
    {
        /// <summary>
        /// Gets the key a script line starts with.
        /// </summary>
        public string Key => "archive";

        /// <summary>
        /// Gets the i18n key of the line's syntax, shown as help beside the script.
        /// </summary>
        public string Syntax => "kleenestar.automation:automation.action.archive";

        /// <summary>
        /// Gets how the action presents itself in the graphical rule editor.
        /// </summary>
        public AutomationActionForm Form => _form.Value;

        /// <summary>
        /// The form, built once: it holds no state of a request.
        /// </summary>
        private static readonly Lazy<AutomationActionForm> _form = new(() =>
        {
            var (compose, decompose) = AutomationActionForm.Pattern("{days}");
            return new AutomationActionForm
            {
                Label = "kleenestar.automation:automation.action.archive.label",
                Description = "kleenestar.automation:automation.action.archive.description",
                Summary = "kleenestar.automation:automation.action.archive.summary",
                Category = AutomationActionCategories.Object,
                Icon = new IconBoxArchive(),
                Parameters =
                [
                    new AutomationActionParameter { Name = "days", Label = "kleenestar.automation:automation.action.archive.days", Kind = AutomationParameterKind.Number, Help = "kleenestar.automation:automation.action.archive.days.help" }
                ],
                Compose = compose,
                Decompose = decompose
            };
        });

        /// <summary>
        /// Validates an argument against the class the rule is narrowed to.
        /// </summary>
        /// <param name="argument">The argument.</param>
        /// <param name="class">The class, or <see langword="null"/> when the rule applies to every
        /// class of its workspace.</param>
        /// <returns><see langword="null"/> when the argument is valid, else what is wrong with it.</returns>
        public string Validate(string argument, Class @class)
        {
            return string.IsNullOrWhiteSpace(argument) || (int.TryParse(argument.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var days) && days >= 0)
                ? null
                : "give the days as a whole number, or nothing to archive at once.";
        }

        /// <summary>
        /// Performs the action.
        /// </summary>
        /// <param name="context">What the action works on.</param>
        /// <param name="argument">The argument.</param>
        public void Execute(AutomationActionContext context, string argument)
        {
            var @object = context.Object;
            var days = string.IsNullOrWhiteSpace(argument) ? 0 : int.Parse(argument.Trim(), CultureInfo.InvariantCulture);

            // already archived - by an earlier attempt, or by hand - is the outcome the rule wants
            if (@object.State == WorkspaceState.Archived)
            {
                return;
            }

            if (days > 0 && (ObjectProgressManager.OwnProgress(@object) < 100 || @object.Updated > DateTime.UtcNow.AddDays(-days)))
            {
                return;
            }

            @object.State = WorkspaceState.Archived;
            CoreHub.ObjectManager.Update(@object);
        }
    }
}
