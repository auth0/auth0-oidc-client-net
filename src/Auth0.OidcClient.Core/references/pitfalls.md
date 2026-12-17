# Common Pitfalls

## 1. Full solution build requires Windows

The solution includes Android, iOS, and MAUI projects that require mobile workloads only available on Windows CI (`windows-2022`). Running `msbuild Auth0.OidcClient.All.sln` on macOS/Linux will fail for mobile packages. Build Core only (`dotnet build src/Auth0.OidcClient.Core/…`) if you're on a non-Windows machine.

## 2. `nuget restore` before `msbuild`

Use `nuget restore Auth0.OidcClient.All.sln` (the legacy NuGet CLI), not `dotnet restore`, before calling `msbuild`. The solution uses `packages.config`-style restore for some legacy projects; `dotnet restore` does not handle these.

## 3. Version number in three places

Each releasable package has three version sources that must stay equal:

- `.version` in the package directory — bumped by ship (the release tool) on release.
- `SdkVersion.cs` (`internal static class SdkVersion { public const string Current = "x.y.z"; }`) in the package directory — listed in the package's `.shiprc` (`"SdkVersion.cs": []`), so ship rewrites it together with `.version`. This is the version reported in telemetry (the `auth0Client` parameter built in `Auth0ClientBase`). Never hand-edit it.
- `<version>` in `nuget/Auth0.OidcClient.<Name>.nuspec` — edited by hand in the release PR, together with the release notes.

The csproj `<Version>`/`<AssemblyVersion>` is not a version source and is not used for telemetry. `VersionSyncTests` in `test/Auth0.OidcClient.Core.UnitTests` fails CI if `.version`, `SdkVersion.cs`, the nuspec version or the `.shiprc` wiring disagree, if a package has no `SdkVersion.cs`, or if a platform `Auth0Client` has a `base(...)` call that does not pass `SdkVersion.Current` (the 2-argument constructor still compiles, so such a call would silently report Core's version). Add a new package to the package lists in that test.

Related gotchas:

- When a platform package passes `SdkVersion.Current` to the `Auth0ClientBase(options, platformName, platformVersion)` constructor, its nuspec `Auth0.OidcClient.Core` dependency must be raised by hand (in that package's release PR) to the first Core release that contains that overload; an older Core throws `MissingMethodException`. Release Core before or together with the platform packages. The older 2-argument constructor remains and reports Core's version.
- `Auth0.OidcClient.Android` and `Auth0.OidcClient.AndroidX` share `Auth0Client.cs` (AndroidX links Android's file) but each has its own `SdkVersion.cs`. AndroidX must never link Android's `SdkVersion.cs`.

## 4. `Auth0.OidcClient.Android` is deprecated

New Android integrations should use `Auth0.OidcClient.AndroidX`. The legacy `Auth0.OidcClient.Android` package relies on deprecated Android support libraries and cannot target .NET 6+. Don't add features to the Android package — direct them to AndroidX.

## 5. ID token validation is security-critical

`IdTokenValidator` performs issuer, audience, nonce, expiry, and (optionally) signature verification. Weakening or bypassing any check — even in tests — must go through review. Use `NoSignatureVerifier` only in unit tests, never in production code paths.

## 6. `Directory.Build.props` suppresses EOL workload warnings

The `CheckEolWorkloads=false` setting in `Directory.Build.props` intentionally suppresses end-of-life workload warnings in CI. Don't remove it — it prevents CI noise for legacy platform targets that are still supported.
