using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Text;
using System.Text.Json;
using System.Web;

using Duende.IdentityModel.OidcClient.Browser;
using Xunit;

namespace Auth0.OidcClient.Core.UnitTests
{
    public class Auth0ClientBaseTelemetryTests
    {
        private const string PlatformName = "unit-test-platform";

        [Fact]
        public async Task Should_Report_Sdk_Name_And_Platform_In_Telemetry()
        {
            var telemetry = await GetTelemetryAsync();

            Assert.Equal("oidc-net", telemetry.GetProperty("name").GetString());
            Assert.Equal(PlatformName, telemetry.GetProperty("env").GetProperty("platform").GetString());
        }

        [Fact]
        public async Task Should_Report_The_Assembly_Version_In_Telemetry()
        {
            var assemblyVersion = typeof(Auth0ClientBase).Assembly.GetName().Version;
            var expected = $"{assemblyVersion.Major}.{assemblyVersion.Minor}.{assemblyVersion.Build}";

            var telemetry = await GetTelemetryAsync();

            Assert.Equal(expected, telemetry.GetProperty("version").GetString());
        }

        // The release process bumps the .version file next to the project. The telemetry must follow it,
        // otherwise the SDK reports a version that was never released.
        [Fact]
        public async Task Should_Report_The_Version_From_The_Version_File_In_Telemetry()
        {
            var versionFile = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "Auth0.OidcClient.Core.version"))[0].Trim();
            var expected = versionFile.Split('-')[0]; // telemetry carries major.minor.patch, without any pre-release suffix

            var telemetry = await GetTelemetryAsync();

            Assert.Equal(expected, telemetry.GetProperty("version").GetString());
        }

        // Logout is the only flow that hands the final URL to the (stubbed) browser without any network access,
        // and it appends the same telemetry value as every other flow.
        private static async Task<JsonElement> GetTelemetryAsync()
        {
            var browser = new CapturingBrowser();
            var client = new TestAuth0Client(new Auth0ClientOptions
            {
                Domain = "tenant.auth0.com",
                ClientId = "client-id",
                Browser = browser
            });

            await client.LogoutAsync();

            var query = HttpUtility.ParseQueryString(new Uri(browser.StartUrl).Query);
            var json = Encoding.UTF8.GetString(Convert.FromBase64String(query["auth0Client"]));
            return JsonDocument.Parse(json).RootElement;
        }

        private class TestAuth0Client : Auth0ClientBase
        {
            public TestAuth0Client(Auth0ClientOptions options) : base(options, PlatformName)
            {
            }
        }

        private class CapturingBrowser : IBrowser
        {
            public string StartUrl { get; private set; }

            public Task<BrowserResult> InvokeAsync(BrowserOptions options, CancellationToken cancellationToken = default)
            {
                StartUrl = options.StartUrl;
                return Task.FromResult(new BrowserResult { ResultType = BrowserResultType.Success });
            }
        }
    }
}
