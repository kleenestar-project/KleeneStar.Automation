using KleeneStar.Core;
using KleeneStar.Core.WebControl;
using KleeneStar.Core.WebManager;
using KleeneStar.Core.WebParameter;
using KleeneStar.Model.Entities;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ObjectEntity = KleeneStar.Model.Entities.Object;

namespace KleeneStar.Automation.WebAutomation.Flow
{
    /// <summary>
    /// What an expression may read, and the budget it may spend reading it.
    /// </summary>
    /// <param name="resolve">Resolves a name to its value: a variable or a root of the flow.</param>
    public sealed class AutomationEvaluation(Func<string, (bool Found, object Value)> resolve)
    {
        /// <summary>
        /// How many nodes one evaluation may visit.
        /// </summary>
        public const int Budget = 10_000;

        private int _spent;

        /// <summary>
        /// Gets the workspace a lookup of the evaluation searches, or empty.
        /// </summary>
        public Guid WorkspaceId { get; init; }

        /// <summary>
        /// Counts a visited node.
        /// </summary>
        /// <exception cref="InvalidOperationException">The budget is spent.</exception>
        internal void Spend()
        {
            if (++_spent > Budget)
            {
                throw new InvalidOperationException($"The expression needs more than {Budget} steps to compute.");
            }
        }

        /// <summary>
        /// Resolves a name.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <param name="value">The value.</param>
        /// <returns><see langword="true"/> when the name is known.</returns>
        public bool TryResolve(string name, out object value)
        {
            var (found, resolved) = resolve?.Invoke(name) ?? (false, null);

            value = resolved;

            return found;
        }
    }

    /// <summary>
    /// A map of named values - the trigger, the changes, an integration's payload - looked up
    /// regardless of case.
    /// </summary>
    public sealed class AutomationMap : Dictionary<string, object>
    {
        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        public AutomationMap()
            : base(StringComparer.OrdinalIgnoreCase)
        {
        }
    }

    /// <summary>
    /// The values of the flow language: what members they have, how they print, compare and
    /// count as true.
    /// </summary>
    /// <remarks>
    /// A value is <see langword="null"/>, a text, a <see cref="decimal"/>, a boolean, a
    /// <see cref="DateTime"/> (UTC), a list, an <see cref="AutomationMap"/>, or an entity - an
    /// object, an account, a workspace, a class. Field values are stored as text; a comparison
    /// reads them as numbers or dates when both sides can be read so, which is what a person
    /// writing <c>object.Estimate &gt; 8</c> means.
    /// </remarks>
    public static class AutomationValues
    {
        /// <summary>
        /// The members every object has besides its fields.
        /// </summary>
        public static readonly IReadOnlySet<string> ObjectMembers = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "id", "key", "summary", "description", "state", "kind", "created", "updated", "workspace", "class",
            "parent", "children", "assignee", "creator", "reporter", "updater", "status", "priority", "fields", "watchers"
        };

        /// <summary>
        /// The longest text a value prints as.
        /// </summary>
        public const int MaxText = 65_536;

        /// <summary>
        /// Determines whether a value has a member of its own (rather than a function of the
        /// same name being meant).
        /// </summary>
        /// <param name="value">The value.</param>
        /// <param name="name">The member.</param>
        /// <returns><see langword="true"/> when it has.</returns>
        public static bool HasMember(object value, string name)
        {
            return value switch
            {
                ObjectEntity @object => ObjectMembers.Contains(name) || FieldOf(@object, name) is not null,
                Identity => name.ToLowerInvariant() is "id" or "name" or "username" or "email",
                Workspace => name.ToLowerInvariant() is "id" or "key" or "name",
                Class => name.ToLowerInvariant() is "id" or "name",
                AutomationMap map => map.ContainsKey(name),
                DateTime => name.ToLowerInvariant() is "year" or "month" or "day" or "hour" or "minute" or "date" or "weekday",
                _ => false
            };
        }

        /// <summary>
        /// Reads a member of a value; of a list, the member of each item.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <param name="name">The member.</param>
        /// <param name="evaluation">The evaluation, whose budget the read spends.</param>
        /// <returns>The member's value, or <see langword="null"/>.</returns>
        public static object Member(object value, string name, AutomationEvaluation evaluation)
        {
            switch (value)
            {
                case null:
                    return null;

                case ObjectEntity @object:
                    return ObjectMember(@object, name);

                case Identity identity:
                    return name.ToLowerInvariant() switch
                    {
                        "id" => identity.Id.ToString(),
                        "name" => identity.Name,
                        "username" => identity.UserName,
                        "email" => identity.Email,
                        _ => null
                    };

                case Workspace workspace:
                    return name.ToLowerInvariant() switch
                    {
                        "id" => workspace.Id.ToString(),
                        "key" => workspace.Key,
                        "name" => workspace.Name,
                        _ => null
                    };

                case Class @class:
                    return name.ToLowerInvariant() switch
                    {
                        "id" => @class.Id.ToString(),
                        "name" => @class.Name,
                        _ => null
                    };

                case AutomationMap map:
                    return map.TryGetValue(name, out var entry) ? entry : null;

                case DateTime date:
                    return name.ToLowerInvariant() switch
                    {
                        "year" => (decimal)date.Year,
                        "month" => (decimal)date.Month,
                        "day" => (decimal)date.Day,
                        "hour" => (decimal)date.Hour,
                        "minute" => (decimal)date.Minute,
                        "date" => date.Date,
                        "weekday" => date.DayOfWeek.ToString(),
                        _ => null
                    };

                case IReadOnlyList<object> list:
                    var mapped = new List<object>(list.Count);

                    foreach (var item in list)
                    {
                        evaluation?.Spend();
                        mapped.Add(Member(item, name, evaluation));
                    }

                    return mapped;

                default:
                    return null;
            }
        }

        /// <summary>
        /// Reads a member of an object: one of <see cref="ObjectMembers"/>, else the field of
        /// that name.
        /// </summary>
        /// <param name="object">The object.</param>
        /// <param name="name">The member.</param>
        /// <returns>The value.</returns>
        private static object ObjectMember(ObjectEntity @object, string name)
        {
            switch (name.ToLowerInvariant())
            {
                case "id": return @object.Id.ToString();
                case "key": return @object.Key;
                case "summary": return @object.Summary;
                case "description": return ProseText.ToPlainText(@object.Description);
                case "state": return @object.State.ToString();
                case "kind": return @object.Kind;
                case "created": return @object.Created;
                case "updated": return @object.Updated;
                case "workspace": return CoreHub.WorkspaceManager.GetWorkspace(@object.WorkspaceId);
                case "class": return CoreHub.ClassManager.GetClass(@object.ClassId);
                case "parent": return @object.ParentId is Guid parentId ? CoreHub.ObjectManager.GetObject(parentId) : null;
                case "children": return CoreHub.ObjectManager.GetChildren(@object.Id).Cast<object>().ToList();
                case "assignee": return Account(@object.AssigneeId);
                case "creator":
                case "reporter": return Account(@object.CreatorId);
                case "updater": return Account(@object.UpdaterId);
                case "watchers":
                    return CoreHub.WatcherManager.GetWatchers(@object.Id)
                        .Select(x => (object)CoreHub.IdentityManager.GetIdentity(x.IdentityId))
                        .Where(x => x is not null)
                        .ToList();
                case "status":
                    return FieldOfType(@object, FieldType.Workflow) is { } workflow ? FieldValue(@object, workflow) : null;
                case "priority":
                    return FieldOfType(@object, FieldType.Priority) is { } priority ? FieldValue(@object, priority) : null;
                case "fields":
                    var fields = new AutomationMap();

                    foreach (var field in ClassFields.Active(@object.ClassId))
                    {
                        fields[field.Name] = FieldValue(@object, field);
                    }

                    return fields;
            }

            return FieldOf(@object, name) is { } named ? FieldValue(@object, named) : null;
        }

        /// <summary>
        /// Returns the active field of an object's class with a name.
        /// </summary>
        /// <param name="object">The object.</param>
        /// <param name="name">The name.</param>
        /// <returns>The field, or <see langword="null"/>.</returns>
        private static Field FieldOf(ObjectEntity @object, string name)
        {
            return ClassFields.Active(@object.ClassId).FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Returns the first active field of a type.
        /// </summary>
        /// <param name="object">The object.</param>
        /// <param name="type">The type.</param>
        /// <returns>The field, or <see langword="null"/>.</returns>
        private static Field FieldOfType(ObjectEntity @object, FieldType type)
        {
            return ClassFields.Active(@object.ClassId).FirstOrDefault(x => x.FieldType == type);
        }

        /// <summary>
        /// Reads a field's value: the state's name for a workflow field, the account for a user
        /// field, the stored text otherwise.
        /// </summary>
        /// <param name="object">The object.</param>
        /// <param name="field">The field.</param>
        /// <returns>The value.</returns>
        private static object FieldValue(ObjectEntity @object, Field field)
        {
            var data = CoreHub.ValueManager.GetValue(@object.Id, field.Id)?.Data;

            if (string.IsNullOrEmpty(data))
            {
                return null;
            }

            if (field.FieldType == FieldType.Workflow && Guid.TryParse(data, out var statusId))
            {
                return CoreHub.StatusManager.GetStatuses(new ClassIdParameter(@object.ClassId)).FirstOrDefault(x => x.Id == statusId)?.Name ?? data;
            }

            if (field.FieldType == FieldType.User && Guid.TryParse(data, out var identityId))
            {
                return CoreHub.IdentityManager.GetIdentity(identityId) ?? (object)data;
            }

            return data;
        }

        /// <summary>
        /// Reads an account.
        /// </summary>
        /// <param name="identityId">The account, or <see langword="null"/>.</param>
        /// <returns>The account, or <see langword="null"/>.</returns>
        private static Identity Account(Guid? identityId)
        {
            return identityId is Guid id && id != Guid.Empty ? CoreHub.IdentityManager.GetIdentity(id) : null;
        }

        /// <summary>
        /// Prints a value: an object as its key, an account as its name, a list joined by commas.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <returns>The text, never <see langword="null"/>.</returns>
        public static string ToText(object value)
        {
            var text = value switch
            {
                null => string.Empty,
                string s => s,
                bool b => b ? "true" : "false",
                decimal d => d.ToString("0.############", CultureInfo.InvariantCulture),
                int or long or double or float => Convert.ToDecimal(value, CultureInfo.InvariantCulture).ToString("0.############", CultureInfo.InvariantCulture),
                DateTime date => date.TimeOfDay == TimeSpan.Zero ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : date.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                ObjectEntity @object => @object.Key,
                Identity identity => identity.Name ?? identity.UserName,
                Workspace workspace => workspace.Key,
                Class @class => @class.Name,
                AutomationMap map => string.Join(", ", map.Keys),
                IReadOnlyList<object> list => string.Join(", ", list.Select(ToText).Where(x => x.Length > 0)),
                _ => value.ToString()
            };

            return text.Length <= MaxText ? text : text[..MaxText];
        }

        /// <summary>
        /// Reads a value as a number.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <returns>The number, or <see langword="null"/>.</returns>
        public static decimal? ToNumber(object value)
        {
            return value switch
            {
                decimal d => d,
                int or long or double or float => Convert.ToDecimal(value, CultureInfo.InvariantCulture),
                bool b => b ? 1 : 0,
                string s when decimal.TryParse(s.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) => parsed,
                _ => null
            };
        }

        /// <summary>
        /// Reads a value as a point in time.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <returns>The time in UTC, or <see langword="null"/>.</returns>
        public static DateTime? ToDate(object value)
        {
            return value switch
            {
                DateTime date => date,
                string s when s.Length >= 8 && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsed) => parsed,
                _ => null
            };
        }

        /// <summary>
        /// Determines whether a value counts as empty: nothing, a blank text, an empty list.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <returns><see langword="true"/> when it is empty.</returns>
        public static bool IsEmpty(object value)
        {
            return value switch
            {
                null => true,
                string s => string.IsNullOrWhiteSpace(s),
                IReadOnlyList<object> list => list.Count == 0,
                AutomationMap map => map.Count == 0,
                _ => false
            };
        }

        /// <summary>
        /// Determines whether a value counts as true: not empty, not false, not zero, not the
        /// text <c>false</c>.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <returns><see langword="true"/> when it does.</returns>
        public static bool IsTrue(object value)
        {
            return value switch
            {
                bool b => b,
                decimal d => d != 0,
                string s => !string.IsNullOrWhiteSpace(s) && !string.Equals(s.Trim(), "false", StringComparison.OrdinalIgnoreCase) && s.Trim() != "0",
                _ => !IsEmpty(value)
            };
        }

        /// <summary>
        /// Compares two values for equality: numbers as numbers, dates as dates, entities by
        /// identity or by what they print as, texts ignoring case; empty equals empty.
        /// </summary>
        /// <param name="a">The left value.</param>
        /// <param name="b">The right value.</param>
        /// <returns><see langword="true"/> when they are equal.</returns>
        public static bool AreEqual(object a, object b)
        {
            if (IsEmpty(a) || IsEmpty(b))
            {
                return IsEmpty(a) && IsEmpty(b);
            }

            if (a is bool || b is bool)
            {
                return IsTrue(a) == IsTrue(b);
            }

            if (Identify(a) is Guid x && Identify(b) is Guid y)
            {
                return x == y;
            }

            if (a is Identity || b is Identity)
            {
                var identity = (a as Identity) ?? (Identity)b;
                var other = ToText(a is Identity ? b : a);

                return new[] { identity.Name, identity.UserName, identity.Email, identity.Id.ToString() }
                    .Any(x => string.Equals(x, other, StringComparison.OrdinalIgnoreCase));
            }

            if (ToNumber(a) is decimal m && ToNumber(b) is decimal n)
            {
                return m == n;
            }

            if ((a is DateTime || b is DateTime) && ToDate(a) is DateTime d && ToDate(b) is DateTime e)
            {
                return d == e;
            }

            if (a is IReadOnlyList<object> left && b is IReadOnlyList<object> right)
            {
                return left.Count == right.Count && left.Zip(right).All(pair => AreEqual(pair.First, pair.Second));
            }

            return string.Equals(ToText(a).Trim(), ToText(b).Trim(), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Orders two values: numbers as numbers, dates as dates, texts ignoring case; an empty
        /// value comes first.
        /// </summary>
        /// <param name="a">The left value.</param>
        /// <param name="b">The right value.</param>
        /// <returns>Less than zero, zero or more than zero.</returns>
        public static int Compare(object a, object b)
        {
            if (IsEmpty(a) || IsEmpty(b))
            {
                return (IsEmpty(a) ? 0 : 1) - (IsEmpty(b) ? 0 : 1);
            }

            if (ToNumber(a) is decimal m && ToNumber(b) is decimal n)
            {
                return m.CompareTo(n);
            }

            if (ToDate(a) is DateTime d && ToDate(b) is DateTime e)
            {
                return d.CompareTo(e);
            }

            return string.Compare(ToText(a), ToText(b), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Returns the id of an entity.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <returns>The id, or <see langword="null"/> for a value that is no entity.</returns>
        internal static Guid? Identify(object value)
        {
            return value switch
            {
                ObjectEntity @object => @object.Id,
                Identity identity => identity.Id,
                Workspace workspace => workspace.Id,
                Class @class => @class.Id,
                _ => null
            };
        }

        /// <summary>
        /// Reads a value as a list: a list as it is, nothing as an empty list, anything else as
        /// a list of itself.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <returns>The list.</returns>
        public static IReadOnlyList<object> ToList(object value)
        {
            return value switch
            {
                null => [],
                IReadOnlyList<object> list => list,
                _ => [value]
            };
        }
    }
}
