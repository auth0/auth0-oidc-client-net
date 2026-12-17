using System;
using System.Collections.Specialized;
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
        private const string PlatformVersion = "9.8.7";

        [Fact]
        public async Task Should_Report_Sdk_Name_And_Platform_In_Telemetry()
        {
            var telemetry = await GetTelemetryAsync();

            Assert.Equal("oidc-net", telemetry.GetProperty("name").GetString());
            Assert.Equal(PlatformName, telemetry.GetProperty("env").GetProperty("platform").GetString());
        }

        [Fact]
        public async Task Should_Report_The_Core_Version_When_No_Platform_Version_Is_Supplied()
        {
            var telemetry = await GetTelemetryAsync(options => new TestAuth0Client(options));

            Assert.Equal(SdkVersion.Current, telemetry.GetProperty("version").GetString());
        }

        [Fact]
        public async Task Should_Report_The_Supplied_Platform_Version_In_Telemetry()
        {
            var telemetry = await GetTelemetryAsync(options => new TestAuth0Client(options, PlatformVersion));

            Assert.Equal(PlatformVersion, telemetry.GetProperty("version").GetString());
            Assert.Equal("oidc-net", telemetry.GetProperty("name").GetString());
            Assert.Equal(PlatformName, telemetry.GetProperty("env").GetProperty("platform").GetString());
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public async Task Should_Fall_Back_To_The_Core_Version_When_Platform_Version_Is_Null_Or_Blank(string platformVersion)
        {
            var telemetry = await GetTelemetryAsync(options => new TestAuth0Client(options, platformVersion));

            Assert.Equal(SdkVersion.Current, telemetry.GetProperty("version").GetString());
        }

        [Fact]
        public async Task Should_Keep_The_Telemetry_Payload_Shape()
        {
            var json = await GetTelemetryJsonAsync(options => new TestAuth0Client(options, PlatformVersion));

            Assert.Equal($"{{\"name\":\"oidc-net\",\"version\":\"{PlatformVersion}\",\"env\":{{\"platform\":\"{PlatformName}\"}}}}", json);
        }

        [Fact]
        public async Task Should_Not_Send_Telemetry_When_Telemetry_Is_Disabled()
        {
            var query = await LogoutAndGetQueryAsync(
                options => new TestAuth0Client(options, PlatformVersion),
                enableTelemetry: false);

            Assert.Null(query["auth0Client"]);
        }

        private static async Task<JsonElement> GetTelemetryAsync(Func<Auth0ClientOptions, Auth0ClientBase> createClient = null)
        {
            var json = await GetTelemetryJsonAsync(createClient);
            return JsonDocument.Parse(json).RootElement;
        }

        private static async Task<string> GetTelemetryJsonAsync(Func<Auth0ClientOptions, Auth0ClientBase> createClient = null)
        {
            var query = await LogoutAndGetQueryAsync(createClient, enableTelemetry: true);
            return Encoding.UTF8.GetString(Convert.FromBase64String(query["auth0Client"]));
        }

        // Logout is the only flow that hands the final URL to the (stubbed) browser without any network access,
        // and it appends the same telemetry value as every other flow.
        private static async Task<NameValueCollection> LogoutAndGetQueryAsync(Func<Auth0ClientOptions, Auth0ClientBase> createClient, bool enableTelemetry)
        {
            var browser = new CapturingBrowser();
            var options = new Auth0ClientOptions
            {
                Domain = "tenant.auth0.com",
                ClientId = "client-id",
                Browser = browser,
                EnableTelemetry = enableTelemetry
            };
            var client = createClient != null ? createClient(options) : new TestAuth0Client(options);

            await client.LogoutAsync();

            return HttpUtility.ParseQueryString(new Uri(browser.StartUrl).Query);
        }

        private class TestAuth0Client : Auth0ClientBase
        {
            public TestAuth0Client(Auth0ClientOptions options) : base(options, PlatformName)
            {
            }

            public TestAuth0Client(Auth0ClientOptions options, string platformVersion) : base(options, PlatformName, platformVersion)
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
