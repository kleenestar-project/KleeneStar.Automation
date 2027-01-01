using KleeneStar.Automation.WebAutomation;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using WebExpress.WebCore;
using WebExpress.WebCore.WebComponent;
using WebExpress.WebCore.WebPlugin;

namespace KleeneStar.Automation.WebManager
{
    /// <summary>
    /// The open catalog of the collections a <c>for each</c> runs over: every <c>public sealed</c>
    /// <see cref="IAutomationCollection"/> of a plugin with a public parameterless constructor.
    /// </summary>
    public sealed class AutomationCollectionManager : IAutomationCollectionManager
    {
        private readonly PluginTypeCatalog<IAutomationCollection> _catalog = new(x => x.Key);

        /// <summary>
        /// Initializes a new instance of the manager. Invoked by WebExpress via reflection.
        /// </summary>
        /// <param name="componentHub">The component hub.</param>
        /// <param name="httpServerContext">The HTTP server context.</param>
        [SuppressMessage("CodeQuality", "IDE0051:Remove unused private members", Justification = "Used via reflection.")]
        private AutomationCollectionManager(IComponentHub componentHub, IHttpServerContext httpServerContext)
        {
            if (componentHub?.PluginManager is not null)
            {
                _catalog.Attach(componentHub, httpServerContext);
            }
            else
            {
                // without a plugin manager (a test fixture) the manager knows its own assembly's items
                _catalog.Collect(typeof(AutomationCollectionManager).Assembly);
            }
        }

        /// <summary>
        /// Gets the registered collections, ordered by key.
        /// </summary>
        public IReadOnlyList<IAutomationCollection> All => [.. _catalog.Items.OrderBy(x => x.Key, StringComparer.Ordinal)];

        /// <summary>
        /// Returns a collection.
        /// </summary>
        /// <param name="key">The key.</param>
        /// <returns>The collection, or <see langword="null"/> for an unknown key.</returns>
        public IAutomationCollection Get(string key)
        {
            return _catalog.Find(key);
        }

        /// <summary>
        /// Registers a collection that is no type of a plugin.
        /// </summary>
        /// <param name="item">The collection.</param>
        public void Register(IAutomationCollection item)
        {
            _catalog.Register(item);
        }

        /// <summary>
        /// Releases the catalog.
        /// </summary>
        public void Dispose()
        {
            _catalog.Dispose();
        }
    }
}
