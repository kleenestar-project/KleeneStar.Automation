using KleeneStar.Core.WebExpression;
using KleeneStar.Automation.WebAutomation.Flow;
using KleeneStar.Core;
using KleeneStar.Model.Entities;
using System;
using System.Collections.Generic;
using System.Linq;
using WebExpress.WebIndex.Queries;
using ObjectEntity = KleeneStar.Model.Entities.Object;

namespace KleeneStar.Automation.WebAutomation.Collections
{
    /// <summary>
    /// <c>children</c> - the objects directly beneath the object.
    /// </summary>
    public sealed class ChildrenCollection : IAutomationCollection
    {
        /// <summary>
        /// Gets the key.
        /// </summary>
        public string Key => "children";

        /// <summary>
        /// Gets the i18n key of the syntax.
        /// </summary>
        public string Syntax => "kleenestar.automation:automation.collection.children";

        /// <summary>
        /// Takes no argument.
        /// </summary>
        /// <param name="argument">The argument.</param>
        /// <param name="class">The class.</param>
        /// <returns>The problem, or <see langword="null"/>.</returns>
        public string Validate(string argument, Class @class) => string.IsNullOrWhiteSpace(argument) ? null : "'children' takes no argument.";

        /// <summary>
        /// Returns the children.
        /// </summary>
        /// <param name="context">The context.</param>
        /// <param name="argument">The argument.</param>
        /// <returns>The children.</returns>
        public IEnumerable<object> Items(AutomationCollectionContext context, object argument)
        {
            return CoreHub.ObjectManager.GetChildren(context.Target.Id);
        }
    }

    /// <summary>
    /// <c>descendants</c> - every object beneath the object, at any depth.
    /// </summary>
    public sealed class DescendantsCollection : IAutomationCollection
    {
        /// <summary>
        /// Gets the key.
        /// </summary>
        public string Key => "descendants";

        /// <summary>
        /// Gets the i18n key of the syntax.
        /// </summary>
        public string Syntax => "kleenestar.automation:automation.collection.descendants";

        /// <summary>
        /// Takes no argument.
        /// </summary>
        /// <param name="argument">The argument.</param>
        /// <param name="class">The class.</param>
        /// <returns>The problem, or <see langword="null"/>.</returns>
        public string Validate(string argument, Class @class) => string.IsNullOrWhiteSpace(argument) ? null : "'descendants' takes no argument.";

        /// <summary>
        /// Returns the descendants.
        /// </summary>
        /// <param name="context">The context.</param>
        /// <param name="argument">The argument.</param>
        /// <returns>The descendants.</returns>
        public IEnumerable<object> Items(AutomationCollectionContext context, object argument)
        {
            return CoreHub.ObjectManager.GetDescendants(context.Target.Id);
        }
    }

    /// <summary>
    /// <c>parent</c> - the object above, if there is one.
    /// </summary>
    public sealed class ParentCollection : IAutomationCollection
    {
        /// <summary>
        /// Gets the key.
        /// </summary>
        public string Key => "parent";

        /// <summary>
        /// Gets the i18n key of the syntax.
        /// </summary>
        public string Syntax => "kleenestar.automation:automation.collection.parent";

        /// <summary>
        /// Takes no argument.
        /// </summary>
        /// <param name="argument">The argument.</param>
        /// <param name="class">The class.</param>
        /// <returns>The problem, or <see langword="null"/>.</returns>
        public string Validate(string argument, Class @class) => string.IsNullOrWhiteSpace(argument) ? null : "'parent' takes no argument.";

        /// <summary>
        /// Returns the parent, or nothing.
        /// </summary>
        /// <param name="context">The context.</param>
        /// <param name="argument">The argument.</param>
        /// <returns>The parent.</returns>
        public IEnumerable<object> Items(AutomationCollectionContext context, object argument)
        {
            return CoreHub.ObjectManager.GetParent(context.Target.Id) is { } parent ? [parent] : [];
        }
    }

    /// <summary>
    /// <c>ancestors</c> - the objects above, from the parent up to the root.
    /// </summary>
    public sealed class AncestorsCollection : IAutomationCollection
    {
        /// <summary>
        /// Gets the key.
        /// </summary>
        public string Key => "ancestors";

        /// <summary>
        /// Gets the i18n key of the syntax.
        /// </summary>
        public string Syntax => "kleenestar.automation:automation.collection.ancestors";

        /// <summary>
        /// Takes no argument.
        /// </summary>
        /// <param name="argument">The argument.</param>
        /// <param name="class">The class.</param>
        /// <returns>The problem, or <see langword="null"/>.</returns>
        public string Validate(string argument, Class @class) => string.IsNullOrWhiteSpace(argument) ? null : "'ancestors' takes no argument.";

        /// <summary>
        /// Returns the ancestors.
        /// </summary>
        /// <param name="context">The context.</param>
        /// <param name="argument">The argument.</param>
        /// <returns>The ancestors.</returns>
        public IEnumerable<object> Items(AutomationCollectionContext context, object argument)
        {
            return CoreHub.ObjectManager.GetAncestors(context.Target.Id);
        }
    }

    /// <summary>
    /// <c>siblings</c> - the other objects beneath the same parent.
    /// </summary>
    public sealed class SiblingsCollection : IAutomationCollection
    {
        /// <summary>
        /// Gets the key.
        /// </summary>
        public string Key => "siblings";

        /// <summary>
        /// Gets the i18n key of the syntax.
        /// </summary>
        public string Syntax => "kleenestar.automation:automation.collection.siblings";

        /// <summary>
        /// Takes no argument.
        /// </summary>
        /// <param name="argument">The argument.</param>
        /// <param name="class">The class.</param>
        /// <returns>The problem, or <see langword="null"/>.</returns>
        public string Validate(string argument, Class @class) => string.IsNullOrWhiteSpace(argument) ? null : "'siblings' takes no argument.";

        /// <summary>
        /// Returns the siblings.
        /// </summary>
        /// <param name="context">The context.</param>
        /// <param name="argument">The argument.</param>
        /// <returns>The siblings.</returns>
        public IEnumerable<object> Items(AutomationCollectionContext context, object argument)
        {
            return CoreHub.ObjectManager.GetSiblings(context.Target.Id).Where(x => x.Id != context.Target.Id);
        }
    }

    /// <summary>
    /// <c>linked [relation type]</c> - the objects at the other end of the object's
    /// relations that are not obsolete, of every type or of the named one (key or name).
    /// </summary>
    public sealed class LinkedCollection : IAutomationCollection
    {
        /// <summary>
        /// Gets the key.
        /// </summary>
        public string Key => "linked";

        /// <summary>
        /// Gets the i18n key of the syntax.
        /// </summary>
        public string Syntax => "kleenestar.automation:automation.collection.linked";

        /// <summary>
        /// Checks that a named relation type exists.
        /// </summary>
        /// <param name="argument">The argument.</param>
        /// <param name="class">The class.</param>
        /// <returns>The problem, or <see langword="null"/>.</returns>
        public string Validate(string argument, Class @class)
        {
            return string.IsNullOrWhiteSpace(argument) || Type(argument) is not null ? null : $"unknown relation type '{argument}'.";
        }

        /// <summary>
        /// Returns the linked objects.
        /// </summary>
        /// <param name="context">The context.</param>
        /// <param name="argument">The relation type, or empty.</param>
        /// <returns>The objects.</returns>
        public IEnumerable<object> Items(AutomationCollectionContext context, object argument)
        {
            var name = FlowValues.ToText(argument).Trim();
            var type = name.Length == 0 ? null : Type(name) ?? throw new InvalidOperationException($"Unknown relation type '{name}'.");
            var seen = new HashSet<Guid>();

            foreach (var relation in CoreHub.ObjectRelationManager.GetRelations(context.Target.Id))
            {
                if (relation.Status == WebExpress.WebApp.WebRelation.RelationStatus.Obsolete
                    || (type is not null && !string.Equals(relation.TypeKey, type.Key, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                var other = relation.SourceObjectId == context.Target.Id ? relation.TargetObjectId : relation.SourceObjectId;

                if (other is Guid id && id != context.Target.Id && seen.Add(id) && CoreHub.ObjectManager.GetObject(id) is { } linked)
                {
                    yield return linked;
                }
            }
        }

        /// <summary>
        /// Finds a relation type by key or name.
        /// </summary>
        private static ObjectRelationType Type(string name)
        {
            return CoreHub.ObjectRelationTypeManager.GetRelationTypes()
                .FirstOrDefault(x => string.Equals(x.Key, name.Trim(), StringComparison.OrdinalIgnoreCase)
                    || string.Equals(x.Label, name.Trim(), StringComparison.OrdinalIgnoreCase)
                    || string.Equals(x.InverseLabel, name.Trim(), StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>
    /// <c>lookup &lt;WQL&gt;</c> - the objects of the workspace the WQL expression matches; the
    /// expression may compute values (<c>lookup Summary ~ "{{object.key}}"</c>).
    /// </summary>
    public sealed class LookupCollection : IAutomationCollection
    {
        /// <summary>
        /// Gets the key.
        /// </summary>
        public string Key => "lookup";

        /// <summary>
        /// Gets the i18n key of the syntax.
        /// </summary>
        public string Syntax => "kleenestar.automation:automation.collection.lookup";

        /// <summary>
        /// The expression is the filter; a <c>where</c> would say it twice.
        /// </summary>
        public bool Filterable => false;

        /// <summary>
        /// Checks the WQL expression.
        /// </summary>
        /// <param name="argument">The argument.</param>
        /// <param name="class">The class.</param>
        /// <returns>The problem, or <see langword="null"/>.</returns>
        public string Validate(string argument, Class @class)
        {
            return string.IsNullOrWhiteSpace(argument) ? "write the WQL expression to look up." : FlowWql.Validate(argument);
        }

        /// <summary>
        /// Returns the matching objects of the workspace.
        /// </summary>
        /// <param name="context">The context.</param>
        /// <param name="argument">The rendered WQL expression.</param>
        /// <returns>The objects.</returns>
        public IEnumerable<object> Items(AutomationCollectionContext context, object argument)
        {
            var wql = FlowValues.ToText(argument);

            if (FlowWql.Validate(wql) is { } problem)
            {
                throw new InvalidOperationException($"The lookup is {problem}");
            }

            var filter = Core.WebQuickfilter.WqlFilter.Compile<ObjectEntity>(wql);
            var query = new Query<ObjectEntity>()
                .WhereEquals(x => x.WorkspaceId, context.WorkspaceId)
                .Where(x => x.State == WorkspaceState.Active);

            if (filter is not null)
            {
                query = query.Where(filter);
            }

            // nothing narrows the result after this, so the database may stop at the limit
            return CoreHub.ObjectManager.GetObjects(query.WithPaging(0, context.Limit + 1));
        }
    }

    /// <summary>
    /// <c>values &lt;expression&gt;</c> - the items of a list the expression computes; a text is
    /// split at its commas.
    /// </summary>
    public sealed class ValuesCollection : IAutomationCollection
    {
        /// <summary>
        /// Gets the key.
        /// </summary>
        public string Key => "values";

        /// <summary>
        /// Gets the i18n key of the syntax.
        /// </summary>
        public string Syntax => "kleenestar.automation:automation.collection.values";

        /// <summary>
        /// The values need not be objects.
        /// </summary>
        public bool Filterable => false;

        /// <summary>
        /// The values are mostly texts and numbers, over which the actions act on the object the
        /// loop stands on.
        /// </summary>
        public bool YieldsObjects => false;

        /// <summary>
        /// The argument is an expression.
        /// </summary>
        public bool ExpressionArgument => true;

        /// <summary>
        /// The expression is checked by the flow.
        /// </summary>
        /// <param name="argument">The argument.</param>
        /// <param name="class">The class.</param>
        /// <returns>The problem, or <see langword="null"/>.</returns>
        public string Validate(string argument, Class @class) => string.IsNullOrWhiteSpace(argument) ? "write the expression whose values to run over." : null;

        /// <summary>
        /// Returns the values.
        /// </summary>
        /// <param name="context">The context.</param>
        /// <param name="argument">The expression's value.</param>
        /// <returns>The values.</returns>
        public IEnumerable<object> Items(AutomationCollectionContext context, object argument)
        {
            return argument is string text
                ? text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                : FlowValues.ToList(argument).Where(x => x is not null);
        }
    }
}
