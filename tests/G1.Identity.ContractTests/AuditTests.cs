using System.Text.Json;

using G1.Identity.Mock;
using G1.Identity.Mock.Services;

namespace G1.Identity.ContractTests
{
    /// <summary>
    /// Verifica que la auditoría de seguridad sea completa y minimizada.
    /// </summary>
    public sealed class AuditTests
    {
        [Fact]
        public void SecurityEventsContainTraceabilityWithoutTokensOrPersonalData()
        {
            var service = new AuditService(TimeProvider.System);
            service.Record(Constants.AuditEvents.Logout, @"usr_1", @"ses_1", @"success", @"corr_1");
            service.Record(Constants.AuditEvents.SessionRevoked, @"usr_1", @"ses_2", @"success", @"corr_2");
            service.Record(Constants.AuditEvents.TokenRevoked, @"usr_1", @"ses_2", @"success", @"corr_2");

            var events = service.List();

            Assert.Equal(3, events.Count);
            Assert.All(events, auditEvent => Assert.False(string.IsNullOrWhiteSpace(auditEvent.CorrelationId)));
            Assert.All(events, auditEvent => Assert.False(string.IsNullOrWhiteSpace(auditEvent.ActorUserId)));
            Assert.All(events, auditEvent => Assert.False(string.IsNullOrWhiteSpace(auditEvent.TargetId)));
            Assert.All(events, auditEvent => Assert.False(string.IsNullOrWhiteSpace(auditEvent.Result)));
            Assert.All(events, auditEvent => Assert.NotEqual(default, auditEvent.OccurredAt));

            var serialized = JsonSerializer.Serialize(events);
            Assert.DoesNotContain(@"access_token", serialized, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(@"refresh_token", serialized, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(@"email", serialized, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(@"phone", serialized, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void IntegrationAuditKeepsOpaqueTargetsAndNeverRecordsContactAddresses()
        {
            var service = new AuditService(TimeProvider.System);
            service.RecordVerification("g3-service", "usr_1", "active", "corr_1");
            service.RecordDelegation("usr_guardian", "usr_minor", "not_found", "corr_2");
            service.RecordContactsLookup("g4-service", 2, "success", "corr_3");

            var events = service.List();
            Assert.Equal(3, events.Count);
            Assert.Collection(events,
                entry =>
                {
                    Assert.Equal(Constants.AuditEvents.IdentityVerification, entry.EventType);
                    Assert.Equal("g3-service", entry.ActorUserId);
                    Assert.Equal("usr_1", entry.TargetId);
                },
                entry =>
                {
                    Assert.Equal(Constants.AuditEvents.GuardianDelegation, entry.EventType);
                    Assert.Equal("usr_guardian", entry.ActorUserId);
                    Assert.Equal("usr_minor", entry.TargetId);
                },
                entry =>
                {
                    Assert.Equal(Constants.AuditEvents.ContactsLookup, entry.EventType);
                    Assert.Equal("g4-service", entry.ActorUserId);
                    Assert.Equal("batch:2", entry.TargetId);
                });
            Assert.All(events, entry => Assert.NotEqual(default, entry.OccurredAt));

            service.RecordVerification("secret@example.org", "secret@example.org", "token-value", "corr_4");
            var invalid = service.List()[3];
            Assert.Equal("unknown", invalid.ActorUserId);
            Assert.Equal("invalid", invalid.TargetId);
            Assert.Equal("error", invalid.Result);
        }
    }
}
