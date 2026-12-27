using KleeneStar.Core.WebExpression;
using KleeneStar.Core;
using KleeneStar.Model.Entities;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using ObjectEntity = KleeneStar.Model.Entities.Object;

namespace KleeneStar.Automation.WebAutomation.Flow
{
    /// <summary>
    /// The journal of a job's flow: per statement path, what was decided or done.
    /// </summary>
    /// <remarks>
    /// A statement is identified by its path - its line, preceded by the loops around it and
    /// their iteration (<c>4#2/7</c>: line 7 in the third round of the loop on line 4). An
    /// <c>if</c> records the branch it took, a loop its items, a <c>let</c> its value, an action
    /// that it is done. Values are kept as JSON; an entity as a reference that is read again
    /// when the job resumes.
    /// </remarks>
    public sealed class AutomationJournal
    {
        private readonly JsonObject _entries;

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        /// <param name="json">The stored journal, or <see langword="null"/> for a job that has not run yet.</param>
        public AutomationJournal(string json)
        {
            IsNew = string.IsNullOrWhiteSpace(json);

            try
            {
                _entries = IsNew ? [] : JsonNode.Parse(json) as JsonObject ?? [];
            }
            catch (JsonException)
            {
                _entries = [];
            }
        }

        /// <summary>
        /// Gets whether the job had no journal when it started: queued by the first version or
        /// not run yet.
        /// </summary>
        public bool IsNew { get; }

        /// <summary>
        /// Determines whether an action is done.
        /// </summary>
        /// <param name="path">The action's path.</param>
        /// <returns><see langword="true"/> when it is.</returns>
        public bool IsDone(string path)
        {
            return _entries.ContainsKey(path);
        }

        /// <summary>
        /// Records an action as done.
        /// </summary>
        /// <param name="path">The action's path.</param>
        public void Done(string path)
        {
            _entries[path] = true;
        }

        /// <summary>
        /// Returns what was recorded for a statement.
        /// </summary>
        /// <param name="path">The statement's path.</param>
        /// <param name="value">The recorded value, entities read again.</param>
        /// <returns><see langword="true"/> when something was recorded.</returns>
        public bool TryGet(string path, out object value)
        {
            if (_entries.TryGetPropertyValue(path, out var node))
            {
                value = FromNode(node);
                return true;
            }

            value = null;
            return false;
        }

        /// <summary>
        /// Returns the items a loop recorded, each with the object it names - also an object
        /// that is gone since, whose value is then <see langword="null"/>.
        /// </summary>
        /// <param name="path">The loop's path.</param>
        /// <param name="items">The items.</param>
        /// <returns><see langword="true"/> when the loop recorded its items.</returns>
        public bool TryGetItems(string path, out List<(object Value, Guid? ObjectId)> items)
        {
            items = null;

            if (!_entries.TryGetPropertyValue(path, out var node) || node is not JsonArray array)
            {
                return false;
            }

            items = [.. array.Select(x => (FromNode(x), Reference(x, "$object")))];

            return true;
        }

        /// <summary>
        /// Returns the id a reference names.
        /// </summary>
        /// <param name="node">The node.</param>
        /// <param name="marker">The kind of reference, such as <c>$object</c>.</param>
        /// <returns>The id, or <see langword="null"/> for a node that is no such reference.</returns>
        private static Guid? Reference(JsonNode node, string marker)
        {
            return node is JsonObject { Count: 1 } reference
                && reference.TryGetPropertyValue(marker, out var inner)
                && Guid.TryParse(inner?.GetValue<string>(), out var id)
                ? id
                : null;
        }

        /// <summary>
        /// Records a value for a statement.
        /// </summary>
        /// <param name="path">The statement's path.</param>
        /// <param name="value">The value.</param>
        public void Set(string path, object value)
        {
            _entries[path] = ToNode(value);
        }

        /// <summary>
        /// Writes the journal.
        /// </summary>
        /// <returns>The JSON.</returns>
        public string Serialize()
        {
            return _entries.ToJsonString();
        }

        /// <summary>
        /// Turns a value into JSON; an entity becomes a reference.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <returns>The node.</returns>
        public static JsonNode ToNode(object value)
        {
            return value switch
            {
                null => null,
                string s => JsonValue.Create(s),
                bool b => JsonValue.Create(b),
                decimal d => JsonValue.Create(d),
                int or long or double or float => JsonValue.Create(Convert.ToDecimal(value, CultureInfo.InvariantCulture)),
                DateTime date => new JsonObject { ["$date"] = date.ToString("O", CultureInfo.InvariantCulture) },
                Guid id => JsonValue.Create(id.ToString()),
                ObjectEntity @object => new JsonObject { ["$object"] = @object.Id.ToString() },
                Identity identity => new JsonObject { ["$identity"] = identity.Id.ToString() },
                Workspace workspace => new JsonObject { ["$workspace"] = workspace.Id.ToString() },
                Class @class => new JsonObject { ["$class"] = @class.Id.ToString() },
                FlowMap map => new JsonObject(map.Select(x => new KeyValuePair<string, JsonNode>(x.Key, ToNode(x.Value)))),
                IEnumerable<object> list => new JsonArray([.. list.Select(ToNode)]),
                _ => JsonValue.Create(value.ToString())
            };
        }

        /// <summary>
        /// Turns JSON into a value: an object into a map, an array into a list, a reference
        /// into the entity as it is now (or nothing when it is gone).
        /// </summary>
        /// <param name="node">The node.</param>
        /// <returns>The value.</returns>
        public static object FromNode(JsonNode node)
        {
            switch (node)
            {
                case null:
                    return null;

                case JsonArray array:
                    return array.Select(FromNode).ToList();

                case JsonObject @object when @object.Count == 1 && @object.First().Key.StartsWith('$'):
                    var (marker, inner) = @object.First();
                    var text = inner?.GetValue<string>();

                    if (marker == "$date")
                    {
                        return DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var date) ? date : null;
                    }

                    if (!Guid.TryParse(text, out var id))
                    {
                        return null;
                    }

                    return marker switch
                    {
                        "$object" => CoreHub.ObjectManager.GetObject(id),
                        "$identity" => CoreHub.IdentityManager.GetIdentity(id),
                        "$workspace" => CoreHub.WorkspaceManager.GetWorkspace(id),
                        "$class" => CoreHub.ClassManager.GetClass(id),
                        _ => null
                    };

                case JsonObject @object:
                    var map = new FlowMap();

                    foreach (var (key, value) in @object)
                    {
                        map[key] = FromNode(value);
                    }

                    return map;

                case JsonValue value:
                    if (value.TryGetValue<bool>(out var b))
                    {
                        return b;
                    }

                    if (value.TryGetValue<decimal>(out var d))
                    {
                        return d;
                    }

                    if (value.GetValueKind() == JsonValueKind.Number && decimal.TryParse(value.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
                    {
                        return parsed;
                    }

                    return value.TryGetValue<string>(out var s) ? s : value.ToJsonString();
            }

            return null;
        }
    }
}
