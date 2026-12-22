using KleeneStar.Core;
using KleeneStar.Core.WebManager;
using System;
using System.Collections.Generic;
using System.Linq;
using ObjectEntity = KleeneStar.Model.Entities.Object;

namespace KleeneStar.Automation.WebAutomation
{
    /// <summary>
    /// The recipients a rule's action names - <c>assignee</c>, <c>reporter</c>, <c>watchers</c>
    /// or accounts, separated by commas - resolved to accounts. Shared by the actions of the
    /// platform (<c>notify</c>) and of the plugins (the mail plugin's <c>email</c>).
    /// </summary>
    public static class AutomationRecipients
    {
        /// <summary>
        /// The words naming people by their role on the object.
        /// </summary>
        public static IReadOnlyList<string> Roles { get; } = ["assignee", "reporter", "watchers"];

        /// <summary>
        /// Splits a recipient list into its items.
        /// </summary>
        /// <param name="recipients">The recipients as written.</param>
        /// <returns>The items, trimmed.</returns>
        public static IReadOnlyList<string> Split(string recipients)
        {
            return (recipients ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        }

        /// <summary>
        /// Determines whether an item names a role rather than an account.
        /// </summary>
        /// <param name="item">The item.</param>
        /// <returns><see langword="true"/> for <c>assignee</c>, <c>reporter</c> or <c>watchers</c>.</returns>
        public static bool IsRole(string item)
        {
            return Roles.Contains(item?.Trim().ToLowerInvariant());
        }

        /// <summary>
        /// Resolves one item to the accounts it names.
        /// </summary>
        /// <param name="object">The object the action is about.</param>
        /// <param name="item">The item: a role or an account.</param>
        /// <returns>The accounts; empty when the item names nobody.</returns>
        public static IReadOnlyCollection<Guid> ResolveItem(ObjectEntity @object, string item)
        {
            var addressed = new HashSet<Guid>();

            switch (item?.Trim().ToLowerInvariant())
            {
                case "assignee":
                    if (@object?.AssigneeId is Guid assignee) { addressed.Add(assignee); }
                    break;

                case "reporter":
                    if (@object?.CreatorId is Guid creator) { addressed.Add(creator); }
                    break;

                case "watchers":
                    if (@object is not null)
                    {
                        foreach (var watcher in CoreHub.WatcherManager.GetWatchers(@object.Id)) { addressed.Add(watcher.IdentityId); }
                    }

                    break;

                default:
                    if (IdentityResolver.Resolve(item) is { } identity) { addressed.Add(identity.Id); }
                    break;
            }

            addressed.Remove(Guid.Empty);

            return addressed;
        }

        /// <summary>
        /// Resolves a recipient list to the accounts it names, each once.
        /// </summary>
        /// <param name="object">The object the action is about.</param>
        /// <param name="recipients">The recipients as written.</param>
        /// <returns>The accounts addressed.</returns>
        public static IReadOnlyCollection<Guid> Resolve(ObjectEntity @object, string recipients)
        {
            return [.. Split(recipients).SelectMany(x => ResolveItem(@object, x)).Distinct()];
        }

        /// <summary>
        /// Validates a recipient list.
        /// </summary>
        /// <param name="recipients">The recipients as written.</param>
        /// <param name="accepts">What else an item may be, beyond a role or an account - for
        /// example an e-mail address - or <c>null</c>.</param>
        /// <returns><see langword="null"/> when every recipient resolves, else the problem.</returns>
        public static string Validate(string recipients, Func<string, bool> accepts = null)
        {
            var items = Split(recipients);

            if (items.Count == 0)
            {
                return "name the recipients: assignee, reporter, watchers or accounts.";
            }

            var unknown = items
                .Where(x => !IsRole(x) && !(accepts?.Invoke(x) ?? false) && IdentityResolver.Resolve(x) is null)
                .ToList();

            return unknown.Count == 0 ? null : $"unknown recipient '{unknown[0]}'.";
        }
    }
}
