using KleeneStar.Model.Entities;
using System;
using System.Collections.Generic;
using ObjectEntity = KleeneStar.Model.Entities.Object;

namespace KleeneStar.Automation.WebAutomation
{
    /// <summary>
    /// A collection a <c>for each</c> of a rule's flow runs over: the children of an object, the
    /// objects linked to it, the result of a WQL lookup, the values of a list.
    /// </summary>
    /// <remarks>
    /// A collection is found like a trigger or an action: every <c>public sealed</c> class of a
    /// plugin implementing the contract, with a public parameterless constructor. It only
    /// reads; what a loop does to its items is the business of the actions inside it. The items
    /// are taken once, when the loop starts, and recorded in the job's journal, so a resumed job
    /// runs over the same items.
    /// </remarks>
    public interface IAutomationCollection
    {
        /// <summary>
        /// Gets the key written after <c>in</c>: <c>for each task in children</c>.
        /// </summary>
        string Key { get; }

        /// <summary>
        /// Gets the i18n key of the collection's syntax, shown as help beside the flow.
        /// </summary>
        string Syntax { get; }

        /// <summary>
        /// Gets whether the collection yields objects that a <c>where &lt;WQL&gt;</c> can narrow.
        /// </summary>
        bool Filterable => true;

        /// <summary>
        /// Gets whether the items are objects, on which the actions inside the loop then act.
        /// Their class is not known when a rule is saved, so those actions are not checked
        /// against the rule's class.
        /// </summary>
        bool YieldsObjects => true;

        /// <summary>
        /// Gets whether the argument is an expression whose value the collection receives,
        /// rather than a template it receives as text.
        /// </summary>
        bool ExpressionArgument => false;

        /// <summary>
        /// Validates an argument that computes nothing against the class a rule is narrowed to.
        /// </summary>
        /// <param name="argument">The argument as written.</param>
        /// <param name="class">The class, or <see langword="null"/>.</param>
        /// <returns><see langword="null"/> when the argument is valid, else what is wrong with it.</returns>
        string Validate(string argument, Class @class);

        /// <summary>
        /// Returns the items.
        /// </summary>
        /// <param name="context">What the loop runs on.</param>
        /// <param name="argument">The argument: the rendered text, or the expression's value for
        /// a collection with <see cref="ExpressionArgument"/>.</param>
        /// <returns>All items, read lazily where that saves work. A <see cref="Filterable"/>
        /// collection must not cut them at <see cref="AutomationCollectionContext.Limit"/>: the
        /// loop applies its <c>where</c> first and the limit to what remains.</returns>
        IEnumerable<object> Items(AutomationCollectionContext context, object argument);
    }

    /// <summary>
    /// What a collection is taken from.
    /// </summary>
    public sealed class AutomationCollectionContext
    {
        /// <summary>
        /// Gets the object the loop stands on: the rule's object, or the item of a loop around it.
        /// </summary>
        public ObjectEntity Target { get; init; }

        /// <summary>
        /// Gets the rule.
        /// </summary>
        public AutomationRule Rule { get; init; }

        /// <summary>
        /// Gets the workspace a lookup searches: the one the rule's object is in.
        /// </summary>
        public Guid WorkspaceId { get; init; }

        /// <summary>
        /// Gets how many items a loop runs over at most. A collection without a <c>where</c>
        /// need not read more than one beyond it.
        /// </summary>
        public int Limit { get; init; }
    }
}
