using KleeneStar.Core.WebControl;
using KleeneStar.Core.WebManager;
using KleeneStar.Core.WebParameter;
using KleeneStar.Core.WebWorkflow;
using KleeneStar.Core;
using KleeneStar.Model.Entities;
using System.Collections.Generic;
using System.Linq;
using System;
using WebExpress.WebIndex.Queries;
using WebExpress.WebUI.WebIcon;
using ObjectEntity = KleeneStar.Model.Entities.Object;

namespace KleeneStar.Automation.WebAutomation.Actions
{
    /// <summary>
    /// The helpers of the actions the platform ships (assigning, moving, setting, commenting,
    /// notifying, decomposing, escalating an object, running a workflow post function). The
    /// actions themselves are <c>public sealed</c> classes the action manager finds.
    /// </summary>
    internal static class StandardActions
    {
        /// <summary>
        /// Writes the value of a field inside a commit attributed to the rule.
        /// </summary>
        /// <param name="context">The action context.</param>
        /// <param name="field">The field.</param>
        /// <param name="data">The value in its storage form.</param>
        /// <exception cref="UniqueValueException">The field is unique and another object has the value.</exception>
        internal static void WriteValue(AutomationActionContext context, Field field, string data)
        {
            var existing = CoreHub.ValueManager.GetValue(context.Object.Id, field.Id);

            // setting what is already there is no change, and no commit nobody can read anything
            // into
            if (existing is not null && string.Equals(existing.Data, data, StringComparison.Ordinal))
            {
                return;
            }

            using var held = ObjectWriteRules.HoldUnique([field]);

            ObjectWriteRules.DemandFree(field, data, context.Object.Id);

            using var commit = CoreHub.CommitManager.BeginCommit(context.Object.Id, CommitType.Updated, context.ActorId);

            if (existing is null)
            {
                CoreHub.ValueManager.Add(new Value
                {
                    ObjectId = context.Object.Id,
                    FieldId = field.Id,
                    Data = data,
                    Created = DateTime.UtcNow,
                    Updated = DateTime.UtcNow
                });

                return;
            }

            existing.Data = data;
            existing.Updated = DateTime.UtcNow;
            CoreHub.ValueManager.Update(existing);
        }

        /// <summary>
        /// Resolves the recipients a script names: <c>assignee</c>, <c>reporter</c>, <c>watchers</c>
        /// or accounts, comma-separated.
        /// </summary>
        /// <param name="object">The object the notification is about.</param>
        /// <param name="recipients">The recipients as written.</param>
        /// <returns>The accounts addressed.</returns>
        internal static IReadOnlyCollection<Guid> ResolveRecipients(ObjectEntity @object, string recipients)
        {
            return AutomationRecipients.Resolve(@object, recipients);
        }

        /// <summary>
        /// Validates a recipient list.
        /// </summary>
        /// <param name="recipients">The recipients as written.</param>
        /// <returns><see langword="null"/> when every recipient resolves, else the problem.</returns>
        internal static string ValidateRecipients(string recipients)
        {
            return AutomationRecipients.Validate(recipients);
        }

        /// <summary>
        /// Splits <c>head: text</c> at its first colon.
        /// </summary>
        /// <param name="argument">The argument.</param>
        /// <returns>The part before the colon and the text after it.</returns>
        internal static (string Head, string Text) SplitAtColon(string argument)
        {
            var colon = (argument ?? string.Empty).IndexOf(':');

            return colon < 0
                ? (argument?.Trim() ?? string.Empty, string.Empty)
                : (argument[..colon].Trim(), argument[(colon + 1)..].Trim());
        }
    }

    /// <summary>
    /// <c>assign &lt;account | reporter | unassigned&gt;</c> - hands the object to somebody.
    /// </summary>
    public sealed class AssignAction : IAutomationAction
    {
        /// <summary>
        /// Gets the key a script line starts with.
        /// </summary>
        public string Key => "assign";

        /// <summary>
        /// Gets the i18n key of the line's syntax, shown as help beside the script.
        /// </summary>
        public string Syntax => "kleenestar.automation:automation.action.assign";

        /// <summary>
        /// Gets how the action presents itself in the graphical rule editor.
        /// </summary>
        public AutomationActionForm Form => _form.Value;

        /// <summary>
        /// The form, built once: it holds no state of a request.
        /// </summary>
        private static readonly Lazy<AutomationActionForm> _form = new(() =>
        {
            var (compose, decompose) = AutomationActionForm.Pattern("{who}");
            return new AutomationActionForm
            {
                Label = "kleenestar.automation:automation.action.assign.label",
                Description = "kleenestar.automation:automation.action.assign.description",
                Summary = "kleenestar.automation:automation.action.assign.summary",
                Category = AutomationActionCategories.Object,
                Icon = new IconUserCheck(),
                Parameters =
                [
                    new AutomationActionParameter { Name = "who", Label = "kleenestar.automation:automation.action.assign.who", Required = true, Help = "kleenestar.automation:automation.action.assign.who.help", Placeholder = "kleenestar.automation:automation.action.assign.who.placeholder" }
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
            return argument?.Trim().ToLowerInvariant() is "reporter" or "unassigned" || IdentityResolver.Resolve(argument) is not null
                ? null
                : $"unknown account '{argument}'.";
        }

        /// <summary>
        /// Performs the action.
        /// </summary>
        /// <param name="context">What the action works on.</param>
        /// <param name="argument">The argument.</param>
        public void Execute(AutomationActionContext context, string argument)
        {
            Guid? assignee = argument.Trim().ToLowerInvariant() switch
            {
                "unassigned" => null,
                "reporter" => context.Object.CreatorId,
                _ => IdentityResolver.Resolve(argument)?.Id
                    ?? throw new InvalidOperationException($"The account '{argument}' is unknown or locked.")
            };

            if (context.Object.AssigneeId == assignee)
            {
                return;
            }

            context.Object.AssigneeId = assignee;
            context.Object.Updated = DateTime.UtcNow;

            if (context.ActorId != Guid.Empty)
            {
                context.Object.UpdaterId = context.ActorId;
            }

            using var commit = CoreHub.CommitManager.BeginCommit(context.Object.Id, CommitType.Updated, context.ActorId);

            CoreHub.ObjectManager.Update(context.Object);
        }
    }

    /// <summary>
    /// <c>transition &lt;state&gt;</c> - moves the object along its workflow, through the same
    /// guards, validators and post functions a person's move goes through.
    /// </summary>
    public sealed class TransitionAction : IAutomationAction
    {
        /// <summary>
        /// Gets the key a script line starts with.
        /// </summary>
        public string Key => "transition";

        /// <summary>
        /// Gets the i18n key of the line's syntax, shown as help beside the script.
        /// </summary>
        public string Syntax => "kleenestar.automation:automation.action.transition";

        /// <summary>
        /// Gets how the action presents itself in the graphical rule editor.
        /// </summary>
        public AutomationActionForm Form => _form.Value;

        /// <summary>
        /// The form, built once: it holds no state of a request.
        /// </summary>
        private static readonly Lazy<AutomationActionForm> _form = new(() =>
        {
            var (compose, decompose) = AutomationActionForm.Pattern("{state}");
            return new AutomationActionForm
            {
                Label = "kleenestar.automation:automation.action.transition.label",
                Description = "kleenestar.automation:automation.action.transition.description",
                Summary = "kleenestar.automation:automation.action.transition.summary",
                Category = AutomationActionCategories.Workflow,
                Icon = new IconRightLeft(),
                Parameters =
                [
                    new AutomationActionParameter { Name = "state", Label = "kleenestar.automation:automation.action.transition.state", Kind = AutomationParameterKind.Select, Required = true, Options = AutomationFormOptions.States }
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
            if (string.IsNullOrWhiteSpace(argument))
            {
                return "name the state to move to.";
            }

            if (@class is null)
            {
                return null;
            }

            return CoreHub.StatusManager.GetStatuses(new ClassIdParameter(@class.Id)).Any(x => string.Equals(x.Name, argument.Trim(), StringComparison.OrdinalIgnoreCase))
                ? null
                : $"the class has no state '{argument}'.";
        }

        /// <summary>
        /// Performs the action.
        /// </summary>
        /// <param name="context">What the action works on.</param>
        /// <param name="argument">The argument.</param>
        public void Execute(AutomationActionContext context, string argument)
        {
            var field = ClassFields.Active(context.Object.ClassId).FirstOrDefault(x => x.FieldType == FieldType.Workflow)
                ?? throw new InvalidOperationException("The class has no workflow field.");
            var target = CoreHub.StatusManager
                .GetStatuses(new ClassIdParameter(context.Object.ClassId))
                .FirstOrDefault(x => string.Equals(x.Name, argument.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException($"The class has no state '{argument}'.");

            var current = CoreHub.ValueManager.GetValue(context.Object.Id, field.Id)?.Data;

            // already there - by an earlier attempt of this job, or because the object got there
            // on its own - is the outcome the rule wants
            if (string.Equals(current, target.Name, StringComparison.OrdinalIgnoreCase)
                || string.Equals(current, target.Id.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var result = CoreHub.WorkflowManager.ExecuteTransition(context.Object.Id, field.Id, target.Id, context.ActorId);

            if (result?.Outcome != WorkflowTransitionOutcome.Executed)
            {
                throw new InvalidOperationException($"The move to '{target.Name}' was refused: {result?.Outcome} {result?.Message}".Trim());
            }
        }
    }

    /// <summary>
    /// <c>set &lt;field&gt;=&lt;value&gt;</c> - writes the value of a field.
    /// </summary>
    public sealed class SetAction : IAutomationAction
    {
        /// <summary>
        /// Gets the key a script line starts with.
        /// </summary>
        public string Key => "set";

        /// <summary>
        /// Gets the i18n key of the line's syntax, shown as help beside the script.
        /// </summary>
        public string Syntax => "kleenestar.automation:automation.action.set";

        /// <summary>
        /// Gets how the action presents itself in the graphical rule editor.
        /// </summary>
        public AutomationActionForm Form => _form.Value;

        /// <summary>
        /// The form, built once: it holds no state of a request.
        /// </summary>
        private static readonly Lazy<AutomationActionForm> _form = new(() =>
        {
            var (compose, decompose) = AutomationActionForm.Pattern("{field}={value}");
            return new AutomationActionForm
            {
                Label = "kleenestar.automation:automation.action.set.label",
                Description = "kleenestar.automation:automation.action.set.description",
                Summary = "kleenestar.automation:automation.action.set.summary",
                Category = AutomationActionCategories.Object,
                Icon = new IconPen(),
                Parameters =
                [
                    new AutomationActionParameter { Name = "field", Label = "kleenestar.automation:automation.action.set.field", Kind = AutomationParameterKind.Select, Required = true, Options = AutomationFormOptions.Fields },
                    new AutomationActionParameter { Name = "value", Label = "kleenestar.automation:automation.action.set.value", Computed = true, Help = "kleenestar.automation:automation.action.set.value.help" }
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
            var separator = (argument ?? string.Empty).IndexOf('=');

            if (separator <= 0)
            {
                return "write the field and the value as Field=Value.";
            }

            var name = argument[..separator].Trim();

            return @class is null || ClassFields.Active(@class.Id).Any(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase))
                ? null
                : $"the class has no field '{name}'.";
        }

        /// <summary>
        /// Performs the action.
        /// </summary>
        /// <param name="context">What the action works on.</param>
        /// <param name="argument">The argument.</param>
        public void Execute(AutomationActionContext context, string argument)
        {
            var separator = argument.IndexOf('=');
            var name = argument[..separator].Trim();
            var value = argument[(separator + 1)..].Trim();
            var field = ClassFields.Active(context.Object.ClassId).FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException($"The class has no field '{name}'.");

            StandardActions.WriteValue(context, field, value);
        }
    }

    /// <summary>
    /// <c>comment [internal:] &lt;text&gt;</c> - writes a comment in the rule's name; an internal
    /// one reaches the service team only.
    /// </summary>
    public sealed class CommentAction : IAutomationAction
    {
        /// <summary>
        /// Gets the key a script line starts with.
        /// </summary>
        public string Key => "comment";

        /// <summary>
        /// Gets the i18n key of the line's syntax, shown as help beside the script.
        /// </summary>
        public string Syntax => "kleenestar.automation:automation.action.comment";

        /// <summary>
        /// Gets how the action presents itself in the graphical rule editor.
        /// </summary>
        public AutomationActionForm Form => _form.Value;

        /// <summary>
        /// The form, built once: it holds no state of a request.
        /// </summary>
        private static readonly Lazy<AutomationActionForm> _form = new(() =>
        {
            return new AutomationActionForm
            {
                Label = "kleenestar.automation:automation.action.comment.label",
                Description = "kleenestar.automation:automation.action.comment.description",
                Summary = "kleenestar.automation:automation.action.comment.summary",
                Category = AutomationActionCategories.Notify,
                Icon = new IconComment(),
                Parameters =
                [
                    new AutomationActionParameter { Name = "internal", Label = "kleenestar.automation:automation.action.comment.internal", Kind = AutomationParameterKind.Switch, Help = "kleenestar.automation:automation.action.comment.internal.help" },
                    new AutomationActionParameter { Name = "text", Label = "kleenestar.automation:automation.action.comment.text", Kind = AutomationParameterKind.Multiline, Required = true, Computed = true }
                ],
                Compose = values => (AutomationActionForm.IsOn(values, "internal") ? "internal: " : string.Empty) + AutomationActionForm.OneLine(values.GetValueOrDefault("text")),
                Decompose = argument =>
                {
                    var value = argument?.Trim() ?? string.Empty;
                    var @internal = value.StartsWith("internal:", StringComparison.OrdinalIgnoreCase);

                    return new Dictionary<string, string>
                    {
                        ["internal"] = @internal ? "true" : "false",
                        ["text"] = @internal ? value["internal:".Length..].Trim() : value
                    };
                }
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
            return string.IsNullOrWhiteSpace(Parse(argument).Text) ? "write the text of the comment." : null;
        }

        /// <summary>
        /// Performs the action.
        /// </summary>
        /// <param name="context">What the action works on.</param>
        /// <param name="argument">The argument.</param>
        public void Execute(AutomationActionContext context, string argument)
        {
            if (context.ActorId == Guid.Empty)
            {
                throw new InvalidOperationException("A comment needs an author: give the rule an identity to act as.");
            }

            var (visibility, text) = Parse(argument);

            // a resumed job does not write the same comment twice
            if (CoreHub.CommentManager.GetComments(context.Object.Id).Any(x => x.AuthorId == context.ActorId
                && x.Created >= context.Job.Created
                && string.Equals(x.Content, ProseText.ForStorage(text), StringComparison.Ordinal)))
            {
                return;
            }

            CoreHub.CommentManager.Add(new Comment
            {
                ObjectId = context.Object.Id,
                AuthorId = context.ActorId,
                Content = text,
                State = CommentState.Active,
                Visibility = visibility,
                Created = DateTime.UtcNow,
                Updated = DateTime.UtcNow
            });
        }

        /// <summary>
        /// Reads the audience prefix.
        /// </summary>
        /// <param name="argument">The argument.</param>
        /// <returns>The audience and the text.</returns>
        private static (CommentVisibility Visibility, string Text) Parse(string argument)
        {
            var value = argument?.Trim() ?? string.Empty;

            return value.StartsWith("internal:", StringComparison.OrdinalIgnoreCase)
                ? (CommentVisibility.InternalTeam, value["internal:".Length..].Trim())
                : (CommentVisibility.Public, value);
        }
    }

    /// <summary>
    /// <c>notify &lt;recipients&gt;: &lt;text&gt;</c> - puts a notification into the notification
    /// center of each recipient, linking the object.
    /// </summary>
    public sealed class NotifyAction : IAutomationAction
    {
        /// <summary>
        /// Gets the key a script line starts with.
        /// </summary>
        public string Key => "notify";

        /// <summary>
        /// Gets the i18n key of the line's syntax, shown as help beside the script.
        /// </summary>
        public string Syntax => "kleenestar.automation:automation.action.notify";

        /// <summary>
        /// Gets how the action presents itself in the graphical rule editor.
        /// </summary>
        public AutomationActionForm Form => _form.Value;

        /// <summary>
        /// The form, built once: it holds no state of a request.
        /// </summary>
        private static readonly Lazy<AutomationActionForm> _form = new(() =>
        {
            var (compose, decompose) = AutomationActionForm.Pattern("{recipients}: {text}");
            return new AutomationActionForm
            {
                Label = "kleenestar.automation:automation.action.notify.label",
                Description = "kleenestar.automation:automation.action.notify.description",
                Summary = "kleenestar.automation:automation.action.notify.summary",
                Category = AutomationActionCategories.Notify,
                Icon = new IconBell(),
                Parameters =
                [
                    new AutomationActionParameter { Name = "recipients", Label = "kleenestar.automation:automation.action.notify.recipients", Required = true, Help = "kleenestar.automation:automation.action.notify.recipients.help", Placeholder = "kleenestar.automation:automation.action.notify.recipients.placeholder" },
                    new AutomationActionParameter { Name = "text", Label = "kleenestar.automation:automation.action.notify.text", Kind = AutomationParameterKind.Multiline, Required = true, Computed = true }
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
            var (recipients, text) = StandardActions.SplitAtColon(argument);

            return string.IsNullOrWhiteSpace(text)
                ? "write the recipients and the text as recipients: text."
                : StandardActions.ValidateRecipients(recipients);
        }

        /// <summary>
        /// Performs the action.
        /// </summary>
        /// <param name="context">What the action works on.</param>
        /// <param name="argument">The argument.</param>
        public void Execute(AutomationActionContext context, string argument)
        {
            var (recipients, text) = StandardActions.SplitAtColon(argument);
            var subject = NotificationSubject.Describe(context.Object);

            foreach (var recipient in StandardActions.ResolveRecipients(context.Object, recipients))
            {
                // the notification center addresses the identity acting on the call chain
                using var addressed = CoreHub.SessionManager.BeginIdentity(recipient);

                CoreHub.NotificationCenterManager?.Record("kleenestar.automation:automation.notification.title", text, subject?.Label, subject?.TargetUri, subject?.IconUri);
            }
        }
    }

    /// <summary>
    /// <c>subtask &lt;workspace key&gt;/&lt;class&gt;: &lt;summary&gt;</c> - files a sub-task in the
    /// named class, in any workspace, joined to the object by the aggregating relation.
    /// </summary>
    public sealed class SubtaskAction : IAutomationAction
    {
        /// <summary>
        /// Gets the key a script line starts with.
        /// </summary>
        public string Key => "subtask";

        /// <summary>
        /// Gets the i18n key of the line's syntax, shown as help beside the script.
        /// </summary>
        public string Syntax => "kleenestar.automation:automation.action.subtask";

        /// <summary>
        /// Gets how the action presents itself in the graphical rule editor.
        /// </summary>
        public AutomationActionForm Form => _form.Value;

        /// <summary>
        /// The form, built once: it holds no state of a request.
        /// </summary>
        private static readonly Lazy<AutomationActionForm> _form = new(() =>
        {
            var (compose, decompose) = AutomationActionForm.Pattern("{target}: {summary}");
            return new AutomationActionForm
            {
                Label = "kleenestar.automation:automation.action.subtask.label",
                Description = "kleenestar.automation:automation.action.subtask.description",
                Summary = "kleenestar.automation:automation.action.subtask.summary",
                Category = AutomationActionCategories.Create,
                Icon = new IconSitemap(),
                Parameters =
                [
                    new AutomationActionParameter { Name = "target", Label = "kleenestar.automation:automation.action.subtask.target", Kind = AutomationParameterKind.Select, Required = true, Options = AutomationFormOptions.Classes },
                    new AutomationActionParameter { Name = "summary", Label = "kleenestar.automation:automation.action.subtask.text", Required = true, Computed = true }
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
            var (target, summary) = StandardActions.SplitAtColon(argument);

            if (string.IsNullOrWhiteSpace(summary))
            {
                return "write the class and the summary as WORKSPACE/Class: summary.";
            }

            return ResolveClass(target) is null ? $"unknown class '{target}'." : null;
        }

        /// <summary>
        /// Performs the action.
        /// </summary>
        /// <param name="context">What the action works on.</param>
        /// <param name="argument">The argument.</param>
        public void Execute(AutomationActionContext context, string argument)
        {
            var (target, summary) = StandardActions.SplitAtColon(argument);
            var @class = ResolveClass(target) ?? throw new InvalidOperationException($"Unknown class '{target}'.");

            // the creation key of this action of this job: a resumed job finds the sub-task it
            // created before instead of creating a second one
            var run = ObjectCreationRun.Claim(context.IdempotencyKey, null, context.ActorId, out _);

            if (run is null)
            {
                return;
            }

            try
            {
                var id = Guid.NewGuid();
                var child = new ObjectEntity(id)
                {
                    Key = CoreHub.ObjectManager.NextObjectKey(@class.WorkspaceId),
                    Summary = summary,
                    Icon = @class.Icon,
                    State = WorkspaceState.Active,
                    WorkspaceId = @class.WorkspaceId,
                    ClassId = @class.Id,
                    SecurityLevelId = CoreHub.SecurityLevelManager?.GetDefaultSecurityLevel(@class.Id)?.Id,
                    CreatorId = context.ActorId == Guid.Empty ? null : context.ActorId,
                    UpdaterId = context.ActorId == Guid.Empty ? null : context.ActorId,
                    Created = DateTime.UtcNow,
                    Updated = DateTime.UtcNow
                };

                using (CoreHub.CommitManager.BeginCommit(child.Id, CommitType.Created, context.ActorId))
                {
                    CoreHub.ObjectManager.Add(child);
                    run.TrackObject(child.Id);
                }

                var type = CoreHub.ObjectRelationTypeManager
                    .GetRelationTypes()
                    .Where(x => x.Active && x.Effect == WebExpress.WebApp.WebRelation.RelationEffect.AggregatesProgress)
                    .OrderBy(x => x.Order)
                    .FirstOrDefault();

                if (type is not null)
                {
                    var relation = new ObjectRelation
                    {
                        Id = Guid.NewGuid(),
                        System = WebExpress.WebApp.WebRelation.RelationSystem.Object,
                        TypeKey = type.Key,
                        Direction = WebExpress.WebApp.WebRelation.RelationDirection.Bidirectional,
                        Status = WebExpress.WebApp.WebRelation.RelationStatus.Active,
                        SourceObjectId = context.Object.Id,
                        TargetObjectId = child.Id,
                        CreatedById = context.ActorId == Guid.Empty ? null : context.ActorId,
                        Created = DateTime.UtcNow,
                        Updated = DateTime.UtcNow
                    };

                    CoreHub.ObjectRelationManager.Add(relation);
                    run.TrackRelation(relation.Id);
                }

                run.Complete(child.Id);
            }
            catch (Exception ex)
            {
                run.RollBack(ex);

                throw;
            }
        }

        /// <summary>
        /// Resolves <c>WORKSPACE/Class</c>.
        /// </summary>
        /// <param name="target">The class as written.</param>
        /// <returns>The class, or <see langword="null"/>.</returns>
        private static Class ResolveClass(string target)
        {
            var slash = (target ?? string.Empty).IndexOf('/');

            if (slash <= 0)
            {
                return null;
            }

            var workspace = CoreHub.WorkspaceManager.GetWorkspaceByKey(target[..slash].Trim());
            var name = target[(slash + 1)..].Trim();

            return workspace is null
                ? null
                : CoreHub.ClassManager
                    .GetClasses(new Query<Class>().WhereEquals(x => x.WorkspaceId, workspace.Id))
                    .FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>
    /// <c>escalate [priority]</c> - raises the priority one step, or to the named priority.
    /// </summary>
    public sealed class EscalateAction : IAutomationAction
    {
        /// <summary>
        /// Gets the key a script line starts with.
        /// </summary>
        public string Key => "escalate";

        /// <summary>
        /// Gets the i18n key of the line's syntax, shown as help beside the script.
        /// </summary>
        public string Syntax => "kleenestar.automation:automation.action.escalate";

        /// <summary>
        /// Gets how the action presents itself in the graphical rule editor.
        /// </summary>
        public AutomationActionForm Form => _form.Value;

        /// <summary>
        /// The form, built once: it holds no state of a request.
        /// </summary>
        private static readonly Lazy<AutomationActionForm> _form = new(() =>
        {
            var (compose, decompose) = AutomationActionForm.Pattern("{priority}");
            return new AutomationActionForm
            {
                Label = "kleenestar.automation:automation.action.escalate.label",
                Description = "kleenestar.automation:automation.action.escalate.description",
                Summary = "kleenestar.automation:automation.action.escalate.summary",
                Category = AutomationActionCategories.Object,
                Icon = new IconArrowTrendUp(),
                Parameters =
                [
                    new AutomationActionParameter { Name = "priority", Label = "kleenestar.automation:automation.action.escalate.priority", Kind = AutomationParameterKind.Select, Help = "kleenestar.automation:automation.action.escalate.priority.help", Options = AutomationFormOptions.Priorities }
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
            if (string.IsNullOrWhiteSpace(argument) || @class is null)
            {
                return null;
            }

            return Priorities(@class.Id).Any(x => string.Equals(x.Name, argument.Trim(), StringComparison.OrdinalIgnoreCase))
                ? null
                : $"the class has no priority '{argument}'.";
        }

        /// <summary>
        /// Performs the action.
        /// </summary>
        /// <param name="context">What the action works on.</param>
        /// <param name="argument">The argument.</param>
        public void Execute(AutomationActionContext context, string argument)
        {
            var field = ClassFields.Active(context.Object.ClassId).FirstOrDefault(x => x.FieldType == FieldType.Priority)
                ?? throw new InvalidOperationException("The class has no priority field.");
            var priorities = Priorities(context.Object.ClassId);

            if (priorities.Count == 0)
            {
                return;
            }

            Priority target;

            if (!string.IsNullOrWhiteSpace(argument))
            {
                target = priorities.FirstOrDefault(x => string.Equals(x.Name, argument.Trim(), StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidOperationException($"The class has no priority '{argument}'.");
            }
            else
            {
                // the order runs from the most urgent down; one step up is the one before the
                // current, and the most urgent stays where it is
                var current = CoreHub.ValueManager.GetValue(context.Object.Id, field.Id)?.Data;
                var index = priorities.FindIndex(x => string.Equals(x.Name, current, StringComparison.OrdinalIgnoreCase));

                target = index < 0 ? priorities[^1] : priorities[Math.Max(0, index - 1)];
            }

            StandardActions.WriteValue(context, field, target.Name);
        }

        /// <summary>
        /// Returns the active priorities of a class, the most urgent first.
        /// </summary>
        /// <param name="classId">The class.</param>
        /// <returns>The priorities.</returns>
        private static List<Priority> Priorities(Guid classId)
        {
            return [.. CoreHub.PriorityManager
                .GetPriorities(new ClassIdParameter(classId))
                .Where(x => x.State == PriorityState.Active)
                .OrderBy(x => x.Order)];
        }
    }

    /// <summary>
    /// <c>postfunction &lt;key&gt;</c> - runs a workflow post function, so what a transition can
    /// do a rule can do as well.
    /// </summary>
    public sealed class PostFunctionAction : IAutomationAction
    {
        /// <summary>
        /// Gets the key a script line starts with.
        /// </summary>
        public string Key => "postfunction";

        /// <summary>
        /// Gets the i18n key of the line's syntax, shown as help beside the script.
        /// </summary>
        public string Syntax => "kleenestar.automation:automation.action.postfunction";

        /// <summary>
        /// Gets how the action presents itself in the graphical rule editor.
        /// </summary>
        public AutomationActionForm Form => _form.Value;

        /// <summary>
        /// The form, built once: it holds no state of a request.
        /// </summary>
        private static readonly Lazy<AutomationActionForm> _form = new(() =>
        {
            var (compose, decompose) = AutomationActionForm.Pattern("{function}");
            return new AutomationActionForm
            {
                Label = "kleenestar.automation:automation.action.postfunction.label",
                Description = "kleenestar.automation:automation.action.postfunction.description",
                Summary = "kleenestar.automation:automation.action.postfunction.summary",
                Category = AutomationActionCategories.Workflow,
                Icon = new IconCode(),
                Parameters =
                [
                    new AutomationActionParameter { Name = "function", Label = "kleenestar.automation:automation.action.postfunction.function", Kind = AutomationParameterKind.Select, Required = true, Options = AutomationFormOptions.PostFunctions }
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
            return CoreHub.WorkflowPostFunctionManager?.Get(argument?.Trim()) is null
                ? $"unknown post function '{argument}'."
                : null;
        }

        /// <summary>
        /// Performs the action.
        /// </summary>
        /// <param name="context">What the action works on.</param>
        /// <param name="argument">The argument.</param>
        public void Execute(AutomationActionContext context, string argument)
        {
            var function = CoreHub.WorkflowPostFunctionManager?.Get(argument.Trim())
                ?? throw new InvalidOperationException($"Unknown post function '{argument}'.");

            function.Execute(new WorkflowRuleContext
            {
                Object = context.Object,
                IdentityId = context.ActorId
            });
        }
    }
}
