using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

using Xunit;

namespace Auth0.OidcClient.Core.UnitTests
{
    /// <summary>
    /// Guards against version drift between the places that carry a package's version.
    /// </summary>
    /// <remarks>
    /// The release tool (ship) rewrites the old version with the new one in every file listed in each package's
    /// <c>.shiprc</c>. A <c>SdkVersion.cs</c> constant therefore has to (a) equal the package's <c>.version</c> and
    /// (b) be listed in <c>.shiprc</c> - otherwise the first release would silently leave it stale.
    /// </remarks>
    public class VersionSyncTests
    {
        private const string SolutionFileName = "Auth0.OidcClient.All.sln";
        private const string SdkVersionFileName = "SdkVersion.cs";

        private static readonly Regex SdkVersionConstant = new Regex(
            @"public\s+const\s+string\s+Current\s*=\s*""(?<version>[^""]*)""\s*;",
            RegexOptions.CultureInvariant);

        private static readonly string[] PackageNames =
        {
            "Core", "Android", "AndroidX", "iOS", "WPF", "WinForms", "UWP", "MAUI"
        };

        public static IEnumerable<object[]> Packages => PackageNames.Select(name => new object[] { name });

        [Theory]
        [MemberData(nameof(Packages))]
        public void Version_File_Should_Match_The_Nuspec_Version(string package)
        {
            var versionFile = VersionFilePath(package);
            var nuspecFile = NuspecPath(package);

            var version = ReadVersionFile(package);
            var nuspecVersion = ReadNuspecVersion(package);

            Assert.True(
                version == nuspecVersion,
                $"{package}: '{RelativePath(versionFile)}' is '{version}' but <version> in '{RelativePath(nuspecFile)}' is '{nuspecVersion}'.");
        }

        [Theory]
        [MemberData(nameof(Packages))]
        public void ShipRc_Should_List_The_Version_File(string package)
        {
            var files = ReadShipRcFiles(package);

            Assert.True(
                files.Contains(".version"),
                $"{package}: '{RelativePath(ShipRcPath(package))}' must list '.version' under \"files\" so ship bumps it on release. Found: [{string.Join(", ", files)}].");
        }

        [Theory]
        [MemberData(nameof(Packages))]
        public void SdkVersion_File_Should_Exist_Only_When_ShipRc_Lists_It(string package)
        {
            var sdkVersionFile = SdkVersionFilePath(package);
            var shipRcFile = ShipRcPath(package);

            var fileExists = File.Exists(sdkVersionFile);
            var listedInShipRc = ReadShipRcFiles(package).Contains(SdkVersionFileName);

            Assert.True(
                !fileExists || listedInShipRc,
                $"{package}: '{RelativePath(sdkVersionFile)}' exists but '{RelativePath(shipRcFile)}' does not list '{SdkVersionFileName}' under \"files\". " +
                "Ship would never update it on release, leaving a stale version in telemetry.");

            Assert.True(
                !listedInShipRc || fileExists,
                $"{package}: '{RelativePath(shipRcFile)}' lists '{SdkVersionFileName}' but '{RelativePath(sdkVersionFile)}' does not exist. " +
                "Ship would fail or skip it on release.");
        }

        [Theory]
        [MemberData(nameof(Packages))]
        public void SdkVersion_Constant_Should_Match_The_Version_File(string package)
        {
            var sdkVersionFile = SdkVersionFilePath(package);
            if (!File.Exists(sdkVersionFile))
                return; // Not every package carries a SdkVersion.cs; existence is verified separately.

            var text = File.ReadAllText(sdkVersionFile);
            var match = SdkVersionConstant.Match(text);
            Assert.True(
                match.Success,
                $"{package}: could not find 'public const string Current = \"...\";' in '{RelativePath(sdkVersionFile)}'.");

            var constant = match.Groups["version"].Value;
            var version = ReadVersionFile(package);

            Assert.True(
                constant == version,
                $"{package}: SdkVersion.Current in '{RelativePath(sdkVersionFile)}' is '{constant}' but '{RelativePath(VersionFilePath(package))}' is '{version}'. " +
                "Ship replaces the old version with the new one in each file listed in .shiprc, so they must start out equal.");

            // Ship does a plain find-and-replace, so the version must not also appear in a comment or elsewhere in the file.
            var occurrences = Regex.Matches(text, Regex.Escape(version)).Count;
            Assert.True(
                occurrences == 1,
                $"{package}: the version '{version}' appears {occurrences} times in '{RelativePath(sdkVersionFile)}' but must appear exactly once (in the constant), " +
                "because ship replaces every occurrence of the old version on release.");
        }

        private static string ReadVersionFile(string package)
        {
            var versionFile = VersionFilePath(package);
            Assert.True(File.Exists(versionFile), $"{package}: '{RelativePath(versionFile)}' does not exist.");

            var version = File.ReadAllText(versionFile).Trim();
            Assert.True(version.Length > 0, $"{package}: '{RelativePath(versionFile)}' is empty.");
            return version;
        }

        private static string ReadNuspecVersion(string package)
        {
            var nuspecFile = NuspecPath(package);
            Assert.True(File.Exists(nuspecFile), $"{package}: '{RelativePath(nuspecFile)}' does not exist.");

            var versionElement = XDocument.Load(nuspecFile).Root?.Element("metadata")?.Element("version");
            Assert.True(versionElement != null, $"{package}: '{RelativePath(nuspecFile)}' has no <metadata><version> element.");
            return versionElement.Value.Trim();
        }

        private static HashSet<string> ReadShipRcFiles(string package)
        {
            var shipRcFile = ShipRcPath(package);
            Assert.True(File.Exists(shipRcFile), $"{package}: '{RelativePath(shipRcFile)}' does not exist.");

            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(File.ReadAllText(shipRcFile));
            }
            catch (JsonException exception)
            {
                throw new Xunit.Sdk.XunitException($"{package}: '{RelativePath(shipRcFile)}' is not valid JSON: {exception.Message}");
            }

            using (document)
            {
                Assert.True(
                    document.RootElement.TryGetProperty("files", out var files) && files.ValueKind == JsonValueKind.Object,
                    $"{package}: '{RelativePath(shipRcFile)}' has no \"files\" object.");

                return new HashSet<string>(files.EnumerateObject().Select(property => property.Name), StringComparer.Ordinal);
            }
        }

        private static string PackageDirectory(string package) => Path.Combine(RepoRoot.Value, "src", $"Auth0.OidcClient.{package}");

        private static string VersionFilePath(string package) => Path.Combine(PackageDirectory(package), ".version");

        private static string ShipRcPath(string package) => Path.Combine(PackageDirectory(package), ".shiprc");

        private static string SdkVersionFilePath(string package) => Path.Combine(PackageDirectory(package), SdkVersionFileName);

        private static string NuspecPath(string package) => Path.Combine(RepoRoot.Value, "nuget", $"Auth0.OidcClient.{package}.nuspec");

        private static string RelativePath(string path) => path.Substring(RepoRoot.Value.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        private static readonly Lazy<string> RepoRoot = new Lazy<string>(FindRepoRoot);

        private static string FindRepoRoot()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory != null)
            {
                if (File.Exists(Path.Combine(directory.FullName, SolutionFileName)))
                    return directory.FullName.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

                directory = directory.Parent;
            }

            throw new InvalidOperationException($"Could not find '{SolutionFileName}' in any parent directory of '{AppContext.BaseDirectory}'.");
        }
    }
}
