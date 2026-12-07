using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Xunit;

namespace G1.Identity.ContractTests
{
    /// <summary>
    /// Mide GET /me sobre un host local con autenticación real (T061).
    /// </summary>
    public sealed class PerformanceTests(ITestOutputHelper output)
    {
        private const string MePath = "/api/v1/identity/me";
        private const int WarmupCount = 5;
        private const int SampleCount = 100;
        private const double MaximumP95Milliseconds = 200;

        /// <summary>
        /// Verifica SC-007 con respuestas completas después del calentamiento.
        /// </summary>
        [Fact]
        public async Task CurrentIdentityP95IsBelow200MillisecondsAfterWarmup()
        {
            var originValue = Environment.GetEnvironmentVariable("G1_ME_ORIGIN");
            if (string.IsNullOrWhiteSpace(originValue))
            {
                Assert.Skip("T061 requiere G1_ME_ORIGIN, un host local con /me y un Bearer real.");
            }

            Assert.True(Uri.TryCreate(originValue, UriKind.Absolute, out var origin)
                && origin.IsLoopback && origin.Scheme == Uri.UriSchemeHttps && origin.AbsolutePath == "/"
                && origin.Query.Length == 0 && origin.Fragment.Length == 0 && origin.UserInfo.Length == 0,
                "G1_ME_ORIGIN debe ser un origen HTTPS de loopback.");
            var token = Environment.GetEnvironmentVariable("G1_ME_ACCESS_TOKEN");
            var userId = Environment.GetEnvironmentVariable("G1_ME_USER_ID");
            Assert.False(string.IsNullOrWhiteSpace(token), "Falta G1_ME_ACCESS_TOKEN con un access token recién emitido.");
            Assert.False(string.IsNullOrWhiteSpace(userId), "Falta G1_ME_USER_ID con el usuario de prueba esperado.");

            var cancellationToken = TestContext.Current.CancellationToken;
            using var client = new HttpClient(new HttpClientHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
            })
            {
                BaseAddress = origin!,
                Timeout = TimeSpan.FromSeconds(10),
            };
            client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
            var bearer = new AuthenticationHeaderValue("Bearer", token);
            client.DefaultRequestHeaders.Authorization = bearer;

            using (var authenticated = await client.GetAsync(MePath, cancellationToken))
            {
                if (authenticated.StatusCode == HttpStatusCode.NotFound)
                {
                    Assert.Fail("T061 bloqueada: GET /api/v1/identity/me devolvió HTTP 404 con G1_ME_ORIGIN configurado. No se tomaron muestras.");
                }

                await ContractResponseAssertions.MatchesAsync(authenticated, MePath, "get", HttpStatusCode.OK, cancellationToken);
                await AssertCurrentIdentityAsync(authenticated, userId, cancellationToken);
            }

            client.DefaultRequestHeaders.Authorization = null;
            using (var anonymous = await client.GetAsync(MePath, cancellationToken))
            {
                await ContractResponseAssertions.MatchesAsync(anonymous, MePath, "get", HttpStatusCode.Unauthorized, cancellationToken);
            }

            client.DefaultRequestHeaders.Authorization = bearer;
            for (var index = 0; index < WarmupCount; index++)
            {
                using var warmup = await client.GetAsync(MePath, cancellationToken);
                await AssertCurrentIdentityAsync(warmup, userId, cancellationToken);
            }

            var samples = new double[SampleCount];
            for (var index = 0; index < samples.Length; index++)
            {
                var start = Stopwatch.GetTimestamp();
                using var response = await client.GetAsync(MePath, HttpCompletionOption.ResponseContentRead, cancellationToken);
                samples[index] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                await AssertCurrentIdentityAsync(response, userId, cancellationToken);
            }

            var p95Index = (int)Math.Ceiling(0.95 * samples.Length) - 1;
            var p95 = samples.Order().ElementAt(p95Index);
            var individualSamples = string.Join(", ", samples.Select(sample => sample.ToString("F3", CultureInfo.InvariantCulture)));
            output.WriteLine($"Muestras HTTP 200 (ms, orden de ejecución): {individualSamples}");
            var result = FormattableString.Invariant($"GET {MePath}: p95={p95:F3} ms; n={samples.Length}; calentamiento={WarmupCount}.");
            output.WriteLine(result);
            Assert.True(p95 < MaximumP95Milliseconds, $"{result} Se exige p95 < {MaximumP95Milliseconds} ms.");
        }

        private static async Task AssertCurrentIdentityAsync(
            HttpResponseMessage response,
            string userId,
            CancellationToken cancellationToken)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore == true, "GET /me debe devolver Cache-Control: no-store.");
            using var body = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(cancellationToken));
            Assert.Equal(userId, body.RootElement.GetProperty("userId").GetString());
        }
    }
}
