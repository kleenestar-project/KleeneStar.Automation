using KleeneStar.Core.WebExpression;
using System;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace KleeneStar.Automation.WebAutomation.Flow
{
    /// <summary>
    /// The event a job answers, as it is kept with the job: trigger, subjects, occurrence,
    /// actor and the event's data.
    /// </summary>
    public static class AutomationEventSnapshot
    {
        /// <summary>
        /// The largest snapshot kept; the data of a larger event is dropped and the snapshot
        /// says so.
        /// </summary>
        public const int MaxLength = 65_536;

        /// <summary>
        /// Writes the snapshot of an event.
        /// </summary>
        /// <param name="event">The event.</param>
        /// <returns>The JSON.</returns>
        public static string Write(AutomationEvent @event)
        {
            if (@event is null)
            {
                return null;
            }

            var snapshot = new JsonObject
            {
                ["trigger"] = @event.Trigger,
                ["subjects"] = new JsonArray([.. (@event.Subjects ?? []).Select(x => (JsonNode)JsonValue.Create(x))]),
                ["occurrence"] = @event.Occurrence,
                ["actor"] = @event.ActorId == Guid.Empty ? null : @event.ActorId.ToString(),
                ["data"] = @event.Data?.DeepClone()
            };

            var json = snapshot.ToJsonString();

            if (json.Length > MaxLength)
            {
                snapshot["data"] = new JsonObject { ["truncated"] = true };
                json = snapshot.ToJsonString();
            }

            return json;
        }

        /// <summary>
        /// Reads a snapshot into the flow's values.
        /// </summary>
        /// <param name="json">The JSON, or <see langword="null"/> for a job queued without one.</param>
        /// <returns>The snapshot as a map; empty when there is none.</returns>
        public static FlowMap Read(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return [];
            }

            try
            {
                return AutomationJournal.FromNode(JsonNode.Parse(json)) as FlowMap ?? [];
            }
            catch (JsonException)
            {
                return [];
            }
        }
    }
}
