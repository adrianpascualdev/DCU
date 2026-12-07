using G1.Identity.Mock;
using G1.Identity.Mock.Models;
using G1.Identity.Mock.Services;
using Microsoft.Extensions.Options;
using SessionSettings = G1.Identity.Mock.Settings.SessionOptions;

namespace G1.Identity.ContractTests
{
    /// <summary>
    /// Verifica el ciclo de vida, la propiedad y la revocación de sesiones.
    /// </summary>
    public sealed class SessionTests
    {
        [Fact]
        public void RevokingOwnSessionAlsoRevokesItsRefreshTokensAndIsIdempotent()
        {
            var fixture = CreateFixture();
            fixture.Service.Create(@"ses_1", @"usr_1", @"cli_1", new[] { @"mock_persona" }, @"Navegador");
            Assert.True(fixture.Service.LinkRefreshToken(@"ses_1", @"rft_1"));

            Assert.Equal(
                SessionMutationResult.Revoked,
                fixture.Service.Revoke(@"usr_1", @"ses_1", Constants.Sessions.UserRevokedReason));
            Assert.False(fixture.Service.IsRefreshTokenActive(@"ses_1", @"rft_1"));
            Assert.Equal(
                SessionMutationResult.Unchanged,
                fixture.Service.Revoke(@"usr_1", @"ses_1", Constants.Sessions.UserRevokedReason));
        }

        [Fact]
        public void RefreshRotationInvalidatesPreviousTokenAndRejectsReplay()
        {
            var fixture = CreateFixture();
            fixture.Service.Create(@"ses_1", @"usr_1", @"cli_1", new[] { @"mock_persona" }, @"Navegador");
            Assert.True(fixture.Service.LinkRefreshToken(@"ses_1", @"rft_1"));

            Assert.True(fixture.Service.RotateRefreshToken(@"ses_1", @"rft_1", @"rft_2"));
            Assert.False(fixture.Service.IsRefreshTokenActive(@"ses_1", @"rft_1"));
            Assert.True(fixture.Service.IsRefreshTokenActive(@"ses_1", @"rft_2"));
            Assert.False(fixture.Service.RotateRefreshToken(@"ses_1", @"rft_1", @"rft_3"));
            Assert.False(fixture.Service.LinkRefreshToken(@"ses_1", @"rft_1"));
            Assert.False(fixture.Service.RotateRefreshToken(@"ses_1", @"rft_2", @"rft_1"));
            Assert.True(fixture.Service.IsRefreshTokenActive(@"ses_1", @"rft_2"));
        }

        [Fact]
        public void RefreshTokenIdentifierCannotMoveBetweenSessionsEvenAfterRotationOrRevocation()
        {
            var fixture = CreateFixture();
            fixture.Service.Create(@"ses_1", @"usr_1", @"cli_1", [@"mock_persona"], @"Uno");
            fixture.Service.Create(@"ses_2", @"usr_2", @"cli_1", [@"mock_persona"], @"Dos");

            Assert.True(fixture.Service.LinkRefreshToken(@"ses_1", @"rft_1"));
            Assert.False(fixture.Service.LinkRefreshToken(@"ses_2", @"rft_1"));
            Assert.True(fixture.Service.LinkRefreshToken(@"ses_2", @"rft_other"));
            Assert.False(fixture.Service.RotateRefreshToken(@"ses_2", @"rft_other", @"rft_1"));
            Assert.True(fixture.Service.RotateRefreshToken(@"ses_1", @"rft_1", @"rft_2"));
            Assert.False(fixture.Service.LinkRefreshToken(@"ses_2", @"rft_1"));
            Assert.False(fixture.Service.LinkRefreshToken(@"ses_2", @"rft_2"));

            fixture.Service.Revoke(@"usr_1", @"ses_1", Constants.Sessions.UserRevokedReason);
            Assert.False(fixture.Service.LinkRefreshToken(@"ses_2", @"rft_2"));
            Assert.True(fixture.Service.IsRefreshTokenActive(@"ses_2", @"rft_other"));
        }

        [Fact]
        public void ForeignSessionIsReportedAsNotFound()
        {
            var fixture = CreateFixture();
            fixture.Service.Create(@"ses_1", @"usr_owner", @"cli_1", new[] { @"mock_persona" }, @"Navegador");

            var result = fixture.Service.Revoke(
                @"usr_other",
                @"ses_1",
                Constants.Sessions.UserRevokedReason);

            Assert.Equal(SessionMutationResult.NotFound, result);
        }

        [Fact]
        public void RevokeAllCanKeepCurrentSessionActive()
        {
            var fixture = CreateFixture();
            fixture.Service.Create(@"ses_current", @"usr_1", @"cli_1", new[] { @"mock_persona" }, @"Actual");
            fixture.Service.Create(@"ses_other", @"usr_1", @"cli_1", new[] { @"mock_persona" }, @"Otro");

            var changed = fixture.Service.RevokeAll(
                @"usr_1",
                @"ses_current",
                keepCurrentSession: true,
                Constants.Sessions.UserRevokedReason);

            Assert.Equal(1, changed);
            Assert.True(fixture.Service.Touch(@"ses_current"));
            Assert.False(fixture.Service.Touch(@"ses_other"));
        }

        [Fact]
        public void SessionExpiresAfterIdleTimeoutAndCannotBeTouched()
        {
            var fixture = CreateFixture();
            fixture.Service.Create(@"ses_1", @"usr_1", @"cli_1", new[] { @"mock_persona" }, @"Navegador");

            fixture.Time.Advance(TimeSpan.FromMinutes(31));

            Assert.False(fixture.Service.Touch(@"ses_1"));
            Assert.Empty(fixture.Service.ListActive(@"usr_1"));
        }

        [Fact]
        public void ActivityCannotExtendSessionPastAbsoluteTimeout()
        {
            var fixture = CreateFixture();
            fixture.Service.Create(@"ses_1", @"usr_1", @"cli_1", [@"mock_persona"], @"Navegador");
            Assert.True(fixture.Service.LinkRefreshToken(@"ses_1", @"rft_1"));

            for (var interval = 0; interval < 35; interval++)
            {
                fixture.Time.Advance(TimeSpan.FromMinutes(20));
                Assert.True(fixture.Service.Touch(@"ses_1"));
            }

            fixture.Time.Advance(TimeSpan.FromMinutes(20));
            Assert.False(fixture.Service.Touch(@"ses_1"));
            Assert.False(fixture.Service.IsRefreshTokenActive(@"ses_1", @"rft_1"));
            Assert.Empty(fixture.Service.ListActive(@"usr_1"));
        }

        [Fact]
        public void RevokedSessionIdentifierCannotBeReused()
        {
            var fixture = CreateFixture();
            fixture.Service.Create(@"ses_1", @"usr_1", @"cli_1", new[] { @"mock_persona" }, @"Navegador");
            fixture.Service.Revoke(@"usr_1", @"ses_1", Constants.Sessions.UserRevokedReason);

            Assert.Throws<InvalidOperationException>(
                () => fixture.Service.Create(
                    @"ses_1",
                    @"usr_1",
                    @"cli_1",
                    new[] { @"mock_persona" },
                    @"Navegador"));
        }

        [Fact]
        public void BrowserSessionsAreFilteredByUserAndBrowserEvenWithMultipleClients()
        {
            var fixture = CreateFixture();
            fixture.Service.Create(@"ses_1", @"usr_1", @"cli_1", [@"mock_persona"], @"Uno", @"browser_a");
            fixture.Service.Create(@"ses_2", @"usr_1", @"cli_2", [@"mock_persona"], @"Dos", @"browser_a");
            fixture.Service.Create(@"ses_3", @"usr_1", @"cli_1", [@"mock_persona"], @"Otro", @"browser_b");
            fixture.Service.Create(@"ses_4", @"usr_2", @"cli_1", [@"mock_persona"], @"Ajeno", @"browser_a");
            fixture.Service.Create(@"ses_5", @"usr_1", @"cli_1", [@"mock_persona"], @"Sin vínculo");

            var sessions = fixture.Service.ListActiveForBrowser(@"usr_1", @"browser_a");
            Assert.Equal(2, sessions.Count);
            Assert.Contains(sessions, session => session.SessionId == @"ses_1" && session.BrowserId == @"browser_a");
            Assert.Contains(sessions, session => session.SessionId == @"ses_2" && session.ClientId == @"cli_2");
            Assert.False(fixture.Service.IsSessionOwnedByBrowser(@"usr_1", @"browser_a", @"ses_3"));
            Assert.False(fixture.Service.IsSessionOwnedByBrowser(@"usr_1", @"browser_a", @"ses_4"));
            Assert.False(fixture.Service.IsSessionOwnedByBrowser(@"usr_1", @"browser_a", @"ses_5"));
        }

        [Fact]
        public void BrowserRevocationCannotAffectAnotherBrowserOrUserAndInvalidatesOnlyItsRefreshToken()
        {
            var fixture = CreateFixture();
            fixture.Service.Create(@"ses_1", @"usr_1", @"cli_1", [@"mock_persona"], @"Uno", @"browser_a");
            fixture.Service.Create(@"ses_2", @"usr_1", @"cli_1", [@"mock_persona"], @"Dos", @"browser_b");
            fixture.Service.Create(@"ses_3", @"usr_1", @"cli_1", [@"mock_persona"], @"Tres", @"browser_a");
            Assert.True(fixture.Service.LinkRefreshToken(@"ses_1", @"rft_1"));
            Assert.True(fixture.Service.LinkRefreshToken(@"ses_2", @"rft_2"));
            Assert.True(fixture.Service.LinkRefreshToken(@"ses_3", @"rft_3"));

            Assert.Equal(SessionMutationResult.NotFound,
                fixture.Service.RevokeForBrowser(@"usr_1", @"browser_a", @"ses_2", @"logout"));
            Assert.Equal(SessionMutationResult.NotFound,
                fixture.Service.RevokeForBrowser(@"usr_2", @"browser_a", @"ses_1", @"logout"));
            Assert.True(fixture.Service.IsRefreshTokenActive(@"ses_1", @"rft_1"));
            Assert.True(fixture.Service.IsRefreshTokenActive(@"ses_2", @"rft_2"));

            Assert.Equal(SessionMutationResult.Revoked,
                fixture.Service.RevokeForBrowser(@"usr_1", @"browser_a", @"ses_1", @"logout"));
            Assert.Equal(SessionMutationResult.Unchanged,
                fixture.Service.RevokeForBrowser(@"usr_1", @"browser_a", @"ses_1", @"logout"));
            Assert.False(fixture.Service.IsRefreshTokenActive(@"ses_1", @"rft_1"));
            Assert.True(fixture.Service.IsRefreshTokenActive(@"ses_2", @"rft_2"));
            Assert.True(fixture.Service.IsRefreshTokenActive(@"ses_3", @"rft_3"));
            Assert.Equal(@"ses_3", Assert.Single(fixture.Service.ListActiveForBrowser(@"usr_1", @"browser_a")).SessionId);
        }

        [Fact]
        public void ExpiredBrowserSessionCannotBeSelectedOrRevokedAgain()
        {
            var fixture = CreateFixture();
            fixture.Service.Create(@"ses_1", @"usr_1", @"cli_1", [@"mock_persona"], @"Uno", @"browser_a");
            fixture.Time.Advance(TimeSpan.FromMinutes(31));

            Assert.Empty(fixture.Service.ListActiveForBrowser(@"usr_1", @"browser_a"));
            Assert.False(fixture.Service.IsSessionOwnedByBrowser(@"usr_1", @"browser_a", @"ses_1"));
            Assert.Equal(SessionMutationResult.Unchanged,
                fixture.Service.RevokeForBrowser(@"usr_1", @"browser_a", @"ses_1", @"logout"));
        }

        private static SessionFixture CreateFixture()
        {
            var time = new TestTimeProvider(new DateTimeOffset(2026, 11, 26, 10, 0, 0, TimeSpan.Zero));
            var options = Options.Create(new SessionSettings
            {
                IdleTimeout = TimeSpan.FromMinutes(30),
                AbsoluteTimeout = TimeSpan.FromHours(12),
            });
            return new SessionFixture(new SessionService(options, time), time);
        }

        private sealed record SessionFixture(SessionService Service, TestTimeProvider Time);

        private sealed class TestTimeProvider : TimeProvider
        {
            private DateTimeOffset _utcNow;

            internal TestTimeProvider(DateTimeOffset utcNow)
            {
                _utcNow = utcNow;
            }

            public override DateTimeOffset GetUtcNow()
            {
                return _utcNow;
            }

            internal void Advance(TimeSpan duration)
            {
                _utcNow = _utcNow.Add(duration);
            }
        }
    }
}
