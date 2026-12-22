using KleeneStar.Automation.WebAutomation.Editor;
using KleeneStar.Core;
using KleeneStar.Core.WebManager;
using KleeneStar.Core.WebRestApi;
using KleeneStar.Model.Entities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace KleeneStar.Automation.WWW.Api._1_.Automation
{
    /// <summary>
    /// The wire shapes of the automation endpoints. The plumbing they share with the other
    /// process endpoints of a workspace - the gate, the JSON answer, the body - is the core's
    /// <see cref="KleeneStar.Core.WebRestApi.JsonApi"/>.
    /// </summary>
    /// <remarks>
    /// Rules act on every object of a workspace on its administrators' authority, so reading and
    /// writing them - and running a failed job again - is workspace administration
    /// (<see cref="KleeneStar.Core.WebRestApi.JsonApi.Authorize"/>), the same demand the
    /// automation page makes.
    /// </remarks>
    internal static class AutomationApi
    {
        /// <summary>
        /// Projects a rule onto its wire shape.
        /// </summary>
        /// <param name="rule">The rule.</param>
        /// <returns>The DTO.</returns>
        internal static object ToDto(AutomationRule rule)
        {
            return ToDto(rule, null);
        }

        /// <summary>
        /// Projects a stored rule onto its wire shape, with the page a form follows after saving it.
        /// </summary>
        /// <param name="rule">The rule.</param>
        /// <param name="uri">The address of the page to show next, or <see langword="null"/>.</param>
        /// <returns>The DTO.</returns>
        internal static object ToDto(AutomationRule rule, string uri)
        {
            return new
            {
                uri,
                id = rule.Id,
                name = rule.Name,
                description = rule.Description,
                state = rule.State.ToString().ToLowerInvariant(),
                classIds = rule.ClassIds ?? [],
                trigger = rule.Trigger,
                triggerParameter = rule.TriggerParameter,
                condition = rule.Condition,
                actions = rule.Actions,
                runAsId = rule.RunAsId,
                workspaceId = rule.WorkspaceId,
                accessModifier = rule.AccessModifier.ToString().ToLowerInvariant(),
                @sealed = rule.Sealed,
                inheritedId = rule.InheritedId,
                nextRun = rule.NextRun,
                updated = rule.Updated
            };
        }

        /// <summary>
        /// Projects jobs onto their wire shape.
        /// </summary>
        /// <param name="jobs">The jobs.</param>
        /// <returns>The DTOs.</returns>
        internal static IEnumerable<object> ToDto(IEnumerable<AutomationJob> jobs)
        {
            return ToJobDto(jobs);
        }

        /// <summary>
        /// Projects the execution log of a job onto its wire shape.
        /// </summary>
        /// <param name="steps">The entries.</param>
        /// <returns>The DTOs.</returns>
        internal static IEnumerable<object> ToDto(IEnumerable<AutomationJobStep> steps)
        {
            return steps.Select(step => new
            {
                path = step.Path,
                line = step.Line,
                kind = step.Kind,
                objectId = step.ObjectId,
                outcome = step.Outcome.ToString().ToLowerInvariant(),
                message = step.Message,
                created = step.Created
            });
        }

        /// <summary>
        /// Reads an access modifier as the API writes it.
        /// </summary>
        /// <param name="text">The text, or empty.</param>
        /// <param name="modifier">The modifier.</param>
        /// <returns><see langword="true"/> when the text names one.</returns>
        internal static bool TryParseModifier(string text, out WorkspaceAccessModifier modifier)
        {
            return Enum.TryParse(text?.Trim(), true, out modifier) && Enum.IsDefined(modifier);
        }

        /// <summary>
        /// Reads a flag as JSON and form data write it: <c>true</c>, <c>on</c>, <c>1</c>.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <returns>The flag.</returns>
        internal static bool IsTrue(string text)
        {
            return text?.Trim().ToLowerInvariant() is "true" or "on" or "1" or "yes";
        }

        /// <summary>
        /// Reads a flag as it arrives in a JSON body: a boolean (the rule form sends a switch as
        /// one), a number or one of the texts <see cref="IsTrue(string)"/> accepts.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <returns>The flag.</returns>
        internal static bool IsTrue(JsonElement value)
        {
            return value.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.String => IsTrue(value.GetString()),
                JsonValueKind.Number => value.TryGetInt32(out var number) && number != 0,
                _ => false
            };
        }

        /// <summary>
        /// Returns the classes a payload narrows the rule to.
        /// </summary>
        /// <param name="payload">The payload.</param>
        /// <returns>The ids, each once; empty for every class.</returns>
        internal static List<Guid> ReadClassIds(RulePayload payload)
        {
            return [.. $"{payload.ClassIds};{payload.ClassId}"
                .Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(JsonApi.ParseId)
                .OfType<Guid>()
                .Distinct()];
        }

        /// <summary>
        /// Reads the account a payload lets the rule act as: the one <c>runAs</c> names, else the
        /// one of <c>runAsId</c>, as the rule is read.
        /// </summary>
        /// <param name="payload">The payload.</param>
        /// <param name="current">The account the stored rule acts as; it stays valid when it was
        /// deactivated since.</param>
        /// <param name="runAsId">The account, or <see langword="null"/> to act as the creator.</param>
        /// <returns>What names no active account, or <see langword="null"/> when all is well.</returns>
        internal static string ReadRunAs(RulePayload payload, Guid? current, out Guid? runAsId)
        {
            runAsId = null;

            if (!string.IsNullOrWhiteSpace(payload.RunAs))
            {
                runAsId = IdentityResolver.Resolve(payload.RunAs)?.Id;

                return runAsId is null ? payload.RunAs : null;
            }

            if (string.IsNullOrWhiteSpace(payload.RunAsId))
            {
                return null;
            }

            var id = JsonApi.ParseId(payload.RunAsId);

            if (id is null || (id != current && CoreHub.IdentityManager.GetIdentity(id.Value)?.State != IdentityState.Active))
            {
                return payload.RunAsId;
            }

            runAsId = id;

            return null;
        }

        /// <summary>
        /// Projects a rule onto the fields of the rule form, by the names of its inputs.
        /// </summary>
        /// <param name="rule">The rule the form opens on; <see langword="null"/> for a new one.</param>
        /// <param name="ownId">Whether the form edits this rule itself; an override opens on the
        /// content of the rule it replaces, without its id.</param>
        /// <param name="inheritedId">The rule the form overrides, or <see langword="null"/>.</param>
        /// <returns>The form record.</returns>
        internal static object ToForm(AutomationRule rule, bool ownId, Guid? inheritedId)
        {
            var runAs = rule?.RunAsId is Guid runAsId ? CoreHub.IdentityManager.GetIdentity(runAsId)?.UserName : null;

            return new
            {
                data = new Dictionary<string, object>
                {
                    ["id"] = ownId ? rule?.Id.ToString() ?? string.Empty : string.Empty,
                    ["inheritedId"] = inheritedId?.ToString() ?? string.Empty,
                    ["name"] = rule?.Name ?? string.Empty,
                    ["trigger"] = rule?.Trigger ?? string.Empty,
                    ["triggerParameter"] = rule?.TriggerParameter ?? string.Empty,
                    ["classIds"] = string.Join(";", rule?.ClassIds ?? []),
                    ["condition"] = rule?.Condition ?? string.Empty,
                    ["actions"] = rule?.Actions ?? string.Empty,
                    // the same steps as the tree of the graphical editor
                    ["flow"] = AutomationBlocks.ToTree(rule?.Actions, AutomationHub.AutomationActionManager.Get),
                    ["runAs"] = runAs ?? string.Empty,
                    ["state"] = rule is null || rule.State == AutomationRuleState.Active ? "active" : "disabled",
                    // a new rule is inherited by the workspaces derived from this one, as a class is
                    ["accessModifier"] = (rule?.AccessModifier ?? WorkspaceAccessModifier.Protected).ToString().ToLowerInvariant(),
                    // an override is no base of its own until it says so
                    ["sealed"] = ownId && (rule?.Sealed ?? false)
                }
            };
        }

        /// <summary>
        /// Projects jobs onto their wire shape.
        /// </summary>
        /// <param name="jobs">The jobs.</param>
        /// <returns>The DTOs.</returns>
        private static IEnumerable<object> ToJobDto(IEnumerable<AutomationJob> jobs)
        {
            return jobs.Select(job => new
            {
                id = job.Id,
                ruleId = job.RuleId,
                objectId = job.ObjectId,
                workspaceId = job.WorkspaceId,
                trigger = job.Trigger,
                state = job.State.ToString().ToLowerInvariant(),
                attempts = job.Attempts,
                completedActions = job.CompletedActions,
                nextAttempt = job.NextAttempt,
                lastError = job.LastError,
                created = job.Created,
                updated = job.Updated
            });
        }

        /// <summary>
        /// Reads a list of ids written as a JSON array or as one separated text.
        /// </summary>
        internal sealed class IdListConverter : JsonConverter<string>
        {
            /// <summary>
            /// Reads the ids.
            /// </summary>
            /// <param name="reader">The reader.</param>
            /// <param name="typeToConvert">The type.</param>
            /// <param name="options">The options.</param>
            /// <returns>The ids, separated by <c>;</c>.</returns>
            public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            {
                return reader.TokenType switch
                {
                    JsonTokenType.String => reader.GetString(),
                    JsonTokenType.StartArray => string.Join(';', JsonSerializer.Deserialize<string[]>(ref reader, options)),
                    _ => throw new JsonException("The ids must be a list or a text.")
                };
            }

            /// <summary>
            /// Writes the ids as text.
            /// </summary>
            /// <param name="writer">The writer.</param>
            /// <param name="value">The ids.</param>
            /// <param name="options">The options.</param>
            public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options)
            {
                writer.WriteStringValue(value);
            }
        }

        /// <summary>
        /// The JSON body of a rule written through the automation page or a client.
        /// </summary>
        internal sealed class RulePayload
        {
            /// <summary>Gets or sets the id of the rule to change, or empty for a new one.</summary>
            public string Id { get; set; }

            /// <summary>Gets or sets the name.</summary>
            public string Name { get; set; }

            /// <summary>Gets or sets the description.</summary>
            public string Description { get; set; }

            /// <summary>Gets or sets the state, <c>active</c> or <c>disabled</c>.</summary>
            public string State { get; set; }

            /// <summary>Gets or sets the classes the rule is narrowed to: a list of ids, as the
            /// rule is read, or a text separated by <c>;</c> or <c>,</c>, as the form sends it;
            /// empty for all.</summary>
            [JsonConverter(typeof(IdListConverter))]
            public string ClassIds { get; set; }

            /// <summary>Gets or sets a single class the rule is narrowed to, as earlier clients send it; joins <see cref="ClassIds"/>.</summary>
            public string ClassId { get; set; }

            /// <summary>Gets or sets the trigger key.</summary>
            public string Trigger { get; set; }

            /// <summary>Gets or sets the trigger parameter.</summary>
            public string TriggerParameter { get; set; }

            /// <summary>Gets or sets the WQL condition.</summary>
            public string Condition { get; set; }

            /// <summary>Gets or sets the action script.</summary>
            public string Actions { get; set; }
            public string Flow { get; set; }

            /// <summary>Gets or sets the account the rule acts as: a user name, an e-mail address, or empty.</summary>
            public string RunAs { get; set; }

            /// <summary>Gets or sets the id of the account the rule acts as, as the rule is read;
            /// <see cref="RunAs"/> wins when it names one.</summary>
            public string RunAsId { get; set; }

            /// <summary>Gets or sets how far the rule reaches into derived workspaces:
            /// <c>private</c>, <c>protected</c>, <c>internal</c> or <c>public</c>; empty keeps
            /// the stored one, or makes a new rule protected.</summary>
            public string AccessModifier { get; set; }

            /// <summary>Gets or sets whether derived workspaces may not override the rule:
            /// <c>true</c> or <c>false</c>, as a JSON boolean or text, or as form data.</summary>
            public JsonElement? Sealed { get; set; }

            /// <summary>Gets or sets the inherited rule the rule overrides, or empty.</summary>
            public string InheritedId { get; set; }
        }
    }
}
