using KleeneStar.Automation.WebAutomation;
using System.Collections.Generic;
using WebExpress.WebCore.WebComponent;

namespace KleeneStar.Automation.WebManager
{
    /// <summary>
    /// The collections a <c>for each</c> of a rule's flow can run over; see
    /// <see cref="AutomationCollectionManager"/>.
    /// </summary>
    public interface IAutomationCollectionManager : IComponentManager
    {
        /// <summary>
        /// Gets the registered collections, ordered by key.
        /// </summary>
        IReadOnlyList<IAutomationCollection> All { get; }

        /// <summary>
        /// Registers a collection that is no type of a plugin; one registered under an existing
        /// key replaces it.
        /// </summary>
        /// <param name="collection">The collection.</param>
        void Register(IAutomationCollection collection);

        /// <summary>
        /// Returns a collection.
        /// </summary>
        /// <param name="key">The key.</param>
        /// <returns>The collection, or <see langword="null"/> for an unknown key.</returns>
        IAutomationCollection Get(string key);
    }
}
