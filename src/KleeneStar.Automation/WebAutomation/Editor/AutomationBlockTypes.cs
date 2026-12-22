using KleeneStar.Core.WebManager;
using KleeneStar.Model.Entities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using WebExpress.WebUI.WebControl;
using WebExpress.WebUI.WebIcon;

namespace KleeneStar.Automation.WebAutomation.Editor
{
    /// <summary>
    /// Builds what the graphical rule editor offers from the catalogs: a block type per action
    /// (from its <see cref="AutomationActionForm"/>, or one field for its argument), the blocks
    /// of the flow language, the values a condition can compare and the values a text can
    /// insert.
    /// </summary>
    /// <remarks>
    /// The block types are the vocabulary of <see cref="AutomationBlocks"/>: a type key here is
    /// the type a block of the tree names.
    /// </remarks>
    public static class AutomationBlockTypes
    {
        private const string Prefix = "kleenestar.automation:automation.editor";

        private static readonly Regex Identifier = new("^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.CultureInvariant);

        /// <summary>
        /// The values of the object and of the event a condition can compare, by group.
        /// </summary>
        private static readonly (string Group, string Path)[] Operands =
        [
            ("object", "object.summary"),
            ("object", "object.key"),
            ("object", "object.status"),
            ("object", "object.priority"),
            ("object", "object.assignee.username"),
            ("object", "object.reporter.username"),
            ("object", "object.description"),
            ("object", "object.class.name"),
            ("object", "object.created"),
            ("object", "object.updated"),
            ("event", "transition.from"),
            ("event", "transition.to"),
            ("event", "comment.text"),
            ("event", "comment.internal"),
            ("event", "approval.policy"),
            ("event", "approval.state"),
            ("event", "approval.step"),
            ("event", "trigger.parameter"),
            ("event", "actor.username")
        ];

        /// <summary>
        /// The values a text offers to insert.
        /// </summary>
        private static readonly string[] Insertions =
        [
            "object.key",
            "object.summary",
            "object.status",
            "object.priority",
            "object.assignee.name",
            "object.reporter.name",
            "actor.name",
            "transition.to",
            "comment.text",
            "workspace.name"
        ];

        /// <summary>
        /// Fills an editor with the types, operands, operators and insertions of a workspace.
        /// </summary>
        /// <param name="input">The editor.</param>
        /// <param name="context">The workspace and the classes a rule can act on.</param>
        /// <returns>The editor.</returns>
        public static ControlFormItemInputBlocks Configure(ControlFormItemInputBlocks input, AutomationFormContext context)
        {
            input.Add(Types(context));

            foreach (var (group, path) in Operands)
            {
                input.Operands.Add(new ControlFormItemInputBlockOption(path, $"{Prefix}.operand.{path}", $"{Prefix}.group.{group}"));
            }

            // the fields of the classes, as the object's members
            foreach (var name in context.Classes
                .SelectMany(x => ClassFields.Active(x.Id))
                .Where(x => x.FieldType != FieldType.Workflow)
                .Select(x => x.Name)
                .Where(x => !string.IsNullOrWhiteSpace(x) && Identifier.IsMatch(x))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Order(StringComparer.CurrentCultureIgnoreCase))
            {
                input.Operands.Add(new ControlFormItemInputBlockOption($"object.{name}", name, $"{Prefix}.group.fields"));
            }

            foreach (var (key, label, unary) in AutomationBlocks.Operators)
            {
                input.Operators.Add(new ControlFormItemInputBlockOption(key, label) { Unary = unary });
            }

            foreach (var path in Insertions)
            {
                input.Insertions.Add(new ControlFormItemInputBlockOption($"{{{{{path}}}}}", $"{Prefix}.insert.{path}"));
            }

            return input;
        }

        /// <summary>
        /// Returns the block types of a workspace: the actions first, then the flow.
        /// </summary>
        /// <param name="context">The workspace and the classes a rule can act on.</param>
        /// <returns>The types.</returns>
        public static IEnumerable<ControlFormItemInputBlockType> Types(AutomationFormContext context)
        {
            foreach (var action in AutomationHub.AutomationActionManager.All.OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                yield return ActionType(action, context);
            }

            var @if = new ControlFormItemInputBlockType(AutomationBlocks.If, $"{Prefix}.if.label")
            {
                Description = $"{Prefix}.if.description",
                Category = AutomationActionCategories.Flow,
                Icon = new IconCodeBranch(),
                Summary = $"{Prefix}.if.summary"
            };
            var then = new ControlFormItemInputBlockBranch("if", $"{Prefix}.if.branch");
            var otherwise = new ControlFormItemInputBlockBranch("elseif", $"{Prefix}.elseif.branch") { Repeatable = true, Optional = true };

            then.Fields.Add(new ControlFormItemInputBlockField("condition", $"{Prefix}.condition", TypeBlockField.Condition));
            otherwise.Fields.Add(new ControlFormItemInputBlockField("condition", $"{Prefix}.condition", TypeBlockField.Condition));
            @if.Branches.Add(then);
            @if.Branches.Add(otherwise);
            @if.Branches.Add(new ControlFormItemInputBlockBranch("else", $"{Prefix}.else.branch") { Optional = true });

            yield return @if;

            var loop = new ControlFormItemInputBlockType(AutomationBlocks.ForEach, $"{Prefix}.foreach.label")
            {
                Description = $"{Prefix}.foreach.description",
                Category = AutomationActionCategories.Flow,
                Icon = new IconRepeat(),
                Summary = $"{Prefix}.foreach.summary"
            };
            var collection = new ControlFormItemInputBlockField("collection", $"{Prefix}.foreach.collection", TypeBlockField.Select) { Required = true };

            foreach (var item in AutomationHub.AutomationCollectionManager.All)
            {
                collection.Options.Add(new ControlFormItemInputBlockOption(item.Key, item.Syntax));
            }

            loop.Fields.Add(collection);
            loop.Fields.Add(new ControlFormItemInputBlockField("argument", $"{Prefix}.foreach.argument") { Help = $"{Prefix}.foreach.argument.help" });
            loop.Fields.Add(new ControlFormItemInputBlockField("filter", $"{Prefix}.foreach.filter") { Help = $"{Prefix}.foreach.filter.help", Placeholder = $"{Prefix}.foreach.filter.placeholder" });
            loop.Fields.Add(new ControlFormItemInputBlockField("variable", $"{Prefix}.foreach.variable") { Default = "item", Help = $"{Prefix}.foreach.variable.help" });
            loop.Branches.Add(new ControlFormItemInputBlockBranch("do", $"{Prefix}.foreach.branch"));

            yield return loop;

            var let = new ControlFormItemInputBlockType(AutomationBlocks.Let, $"{Prefix}.let.label")
            {
                Description = $"{Prefix}.let.description",
                Category = AutomationActionCategories.Flow,
                Icon = new IconTag(),
                Summary = $"{Prefix}.let.summary"
            };

            let.Fields.Add(new ControlFormItemInputBlockField("variable", $"{Prefix}.let.variable") { Required = true });
            let.Fields.Add(new ControlFormItemInputBlockField("expression", $"{Prefix}.let.expression") { Required = true, Help = $"{Prefix}.let.expression.help" });

            yield return let;

            var stop = new ControlFormItemInputBlockType(AutomationBlocks.Stop, $"{Prefix}.stop.label")
            {
                Description = $"{Prefix}.stop.description",
                Category = AutomationActionCategories.Flow,
                Icon = new IconCircleStop(),
                Summary = $"{Prefix}.stop.summary"
            };
            var kind = new ControlFormItemInputBlockField("kind", $"{Prefix}.stop.kind", TypeBlockField.Select) { Default = "done" };

            kind.Options.Add(new ControlFormItemInputBlockOption("done", $"{Prefix}.stop.kind.done"));
            kind.Options.Add(new ControlFormItemInputBlockOption("skip", $"{Prefix}.stop.kind.skip"));
            kind.Options.Add(new ControlFormItemInputBlockOption("fail", $"{Prefix}.stop.kind.fail"));
            stop.Fields.Add(kind);
            stop.Fields.Add(new ControlFormItemInputBlockField("message", $"{Prefix}.stop.message") { Insertions = true });

            yield return stop;

            // what the editor could not read keeps its text, editable but not offered anew
            var text = new ControlFormItemInputBlockType(AutomationBlocks.Text, $"{Prefix}.text.label")
            {
                Description = $"{Prefix}.text.description",
                Category = AutomationActionCategories.Flow,
                Icon = new IconCode(),
                Summary = "{lines}",
                Hidden = true
            };

            text.Fields.Add(new ControlFormItemInputBlockField("lines", $"{Prefix}.text.lines", TypeBlockField.Multiline) { Help = $"{Prefix}.text.lines.help" });

            yield return text;
        }

        /// <summary>
        /// Returns the label a user knows a block type or a parameter by, for the problems of a
        /// tree the editor sent.
        /// </summary>
        /// <param name="key">The block type, or the internationalization key of a parameter.</param>
        /// <param name="translate">Translates for the reader.</param>
        /// <returns>The label.</returns>
        public static string Label(string key, Func<string, string> translate)
        {
            if (key?.StartsWith(AutomationBlocks.ActionPrefix, StringComparison.Ordinal) == true)
            {
                var action = AutomationHub.AutomationActionManager.Get(key[AutomationBlocks.ActionPrefix.Length..]);

                return action?.Form?.Label is { } label ? translate(label) : action?.Key ?? key;
            }

            return key switch
            {
                AutomationBlocks.If or AutomationBlocks.ForEach or AutomationBlocks.Let or AutomationBlocks.Stop or AutomationBlocks.Text => translate($"{Prefix}.{key}.label"),
                _ => translate(key ?? string.Empty)
            };
        }

        /// <summary>
        /// Returns the block type of an action.
        /// </summary>
        /// <param name="action">The action.</param>
        /// <param name="context">The workspace and the classes a rule can act on.</param>
        /// <returns>The type.</returns>
        private static ControlFormItemInputBlockType ActionType(IAutomationAction action, AutomationFormContext context)
        {
            var form = action.Form;

            if (form is null)
            {
                var plain = new ControlFormItemInputBlockType(AutomationBlocks.ActionPrefix + action.Key, action.Key)
                {
                    Description = action.Syntax,
                    Category = AutomationActionCategories.Object,
                    Icon = new IconBolt(),
                    Summary = "{argument}"
                };

                plain.Fields.Add(new ControlFormItemInputBlockField(AutomationBlocks.ArgumentField, $"{Prefix}.argument") { Help = action.Syntax, Insertions = true });

                return plain;
            }

            var type = new ControlFormItemInputBlockType(AutomationBlocks.ActionPrefix + action.Key, form.Label)
            {
                Description = form.Description,
                Category = form.Category ?? AutomationActionCategories.Object,
                Icon = form.Icon ?? new IconBolt(),
                Summary = form.Summary
            };

            foreach (var parameter in form.Parameters)
            {
                var field = new ControlFormItemInputBlockField(parameter.Name, parameter.Label, parameter.Kind switch
                {
                    AutomationParameterKind.Multiline => TypeBlockField.Multiline,
                    AutomationParameterKind.Select => TypeBlockField.Select,
                    AutomationParameterKind.Number => TypeBlockField.Number,
                    AutomationParameterKind.Switch => TypeBlockField.Switch,
                    _ => TypeBlockField.Text
                })
                {
                    Help = parameter.Help,
                    // an optional choice offers the empty one under this text
                    Placeholder = parameter.Placeholder ?? (parameter.Kind == AutomationParameterKind.Select && !parameter.Required ? $"{Prefix}.none" : null),
                    Required = parameter.Required,
                    Insertions = parameter.Computed
                };

                foreach (var (value, text) in parameter.Options?.Invoke(context) ?? [])
                {
                    field.Options.Add(new ControlFormItemInputBlockOption(value, text));
                }

                type.Fields.Add(field);
            }

            return type;
        }
    }
}
