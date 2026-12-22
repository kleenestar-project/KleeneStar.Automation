using KleeneStar.Automation.WWW.Api._1_.Automation;
using KleeneStar.Core.WebRestApi;
using KleeneStar.Model.Entities;
using System.Text.Json;

namespace KleeneStar.Automation.Test.WWW
{
    /// <summary>
    /// Tests the wire shapes of the rules: what a client reads it can write back unchanged, and
    /// the text the rule form sends is still understood.
    /// </summary>
    [Collection("NonParallelTests")]
    public class UnitTestAutomationApi
    {
        private static readonly Guid AgentId = Guid.Parse("F0F0F000-0000-4000-8000-0000000000A1");
        private static readonly Guid FormerId = Guid.Parse("F0F0F000-0000-4000-8000-0000000000A2");

        /// <summary>
        /// Seeds an active account and a deactivated one.
        /// </summary>
        /// <param name="database">The per-test in-memory database name.</param>
        private static void Seed(string database)
        {
            AutomationHubFixture.Initialize(database);

            using var db = AutomationHubFixture.CreateDbContext(database);

            db.Identities.Add(new Identity { Id = AgentId, Name = "Agent", UserName = "agent", Email = "agent@example.com", PasswordHash = "x" });
            db.Identities.Add(new Identity { Id = FormerId, Name = "Former", UserName = "former", Email = "former@example.com", PasswordHash = "x", State = Enum.GetValues<IdentityState>().First(x => x != IdentityState.Active) });
            db.SaveChanges();
        }

        /// <summary>
        /// Reads a payload as the endpoint does.
        /// </summary>
        private static AutomationApi.RulePayload Payload(string json)
        {
            return JsonSerializer.Deserialize<AutomationApi.RulePayload>(json, JsonApi.JsonOptions);
        }

        /// <summary>
        /// A rule read from the endpoint and sent back keeps its classes and its account.
        /// </summary>
        [Fact]
        public void Rule_CanBeWrittenBackAsRead()
        {
            Seed(nameof(Rule_CanBeWrittenBackAsRead));

            var rule = new AutomationRule { Id = Guid.NewGuid(), Name = "Rule", ClassIds = [Guid.NewGuid(), Guid.NewGuid()], RunAsId = AgentId, Sealed = true };
            var payload = Payload(JsonSerializer.Serialize(AutomationApi.ToDto(rule), JsonApi.JsonOptions));

            Assert.Equal(rule.ClassIds, AutomationApi.ReadClassIds(payload));
            Assert.Null(AutomationApi.ReadRunAs(payload, null, out var runAsId));
            Assert.Equal(AgentId, runAsId);
        }

        /// <summary>
        /// The classes are read from a list, a separated text and the single id of earlier clients.
        /// </summary>
        [Fact]
        public void ClassIds_AreReadFromEveryForm()
        {
            var a = Guid.NewGuid();
            var b = Guid.NewGuid();

            Assert.Equal([a, b], AutomationApi.ReadClassIds(Payload($$"""{"classIds":["{{a}}","{{b}}"]}""")));
            Assert.Equal([a, b], AutomationApi.ReadClassIds(Payload($$"""{"classIds":"{{a}};{{b}}"}""")));
            Assert.Equal([a], AutomationApi.ReadClassIds(Payload($$"""{"classId":"{{a}}"}""")));
            Assert.Empty(AutomationApi.ReadClassIds(Payload("""{"classIds":[]}""")));
            Assert.Empty(AutomationApi.ReadClassIds(Payload("""{"classIds":null}""")));
            Assert.Throws<JsonException>(() => Payload("""{"classIds":5}"""));
        }

        /// <summary>
        /// A name wins over the id; an unknown or deactivated account is refused, unless the rule
        /// already acts as it; without either the rule acts as its creator.
        /// </summary>
        [Fact]
        public void RunAs_IsReadByNameThenById()
        {
            Seed(nameof(RunAs_IsReadByNameThenById));

            Assert.Null(AutomationApi.ReadRunAs(Payload($$"""{"runAs":"agent","runAsId":"{{FormerId}}"}"""), null, out var runAsId));
            Assert.Equal(AgentId, runAsId);

            Assert.Equal("nobody", AutomationApi.ReadRunAs(Payload("""{"runAs":"nobody"}"""), null, out _));
            Assert.Equal("nonsense", AutomationApi.ReadRunAs(Payload("""{"runAsId":"nonsense"}"""), null, out _));
            Assert.NotNull(AutomationApi.ReadRunAs(Payload($$"""{"runAsId":"{{FormerId}}"}"""), null, out _));

            Assert.Null(AutomationApi.ReadRunAs(Payload($$"""{"runAsId":"{{FormerId}}"}"""), FormerId, out runAsId));
            Assert.Equal(FormerId, runAsId);

            Assert.Null(AutomationApi.ReadRunAs(Payload("""{"runAs":"","runAsId":null}"""), AgentId, out runAsId));
            Assert.Null(runAsId);
        }
    }
}
