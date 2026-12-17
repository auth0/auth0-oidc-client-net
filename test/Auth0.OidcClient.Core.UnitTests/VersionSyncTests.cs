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
    /// <para>
    /// Every package must have its own <c>SdkVersion.cs</c>, and every platform <c>Auth0Client</c> must pass
    /// <c>SdkVersion.Current</c> to the <c>Auth0ClientBase</c> constructor. The two-argument constructor still exists
    /// (for third-party subclasses), so a platform package that drops back to it compiles fine and telemetry silently
    /// reports Core's version. Nothing but these tests would notice.
    /// </para>
    /// <para>
    /// New packages must be added to <see cref="PackageNames"/> (and, if they derive <c>Auth0ClientBase</c>, to
    /// <see cref="PackagesWithOwnAuth0Client"/>).
    /// </para>
    /// </remarks>
    public class VersionSyncTests
    {
        private const string SolutionFileName = "Auth0.OidcClient.All.sln";
        private const string SdkVersionFileName = "SdkVersion.cs";

        private static readonly Regex SdkVersionConstant = new Regex(
            @"public\s+const\s+string\s+Current\s*=\s*""(?<version>[^""]*)""\s*;",
            RegexOptions.CultureInvariant);

        // Matches "class Foo : Auth0ClientBase" and the constructor initializer ": base(" that follows it.
        private static readonly Regex DerivesFromAuth0ClientBase = new Regex(
            @"\bclass\s+\w+\s*:\s*Auth0ClientBase\b",
            RegexOptions.CultureInvariant);

        private static readonly Regex BaseInitializer = new Regex(
            @":\s*base\s*\(",
            RegexOptions.CultureInvariant);

        private static readonly string[] PackageNames =
        {
            "Core", "Android", "AndroidX", "iOS", "WPF", "WinForms", "UWP", "MAUI"
        };

        // Packages that contain a class deriving from Auth0ClientBase. AndroidX is not listed because it compiles
        // Android's Auth0Client.cs (linked source) instead of having its own; that file is checked under Android.
        private static readonly string[] PackagesWithOwnAuth0Client =
        {
            "Android", "iOS", "WPF", "WinForms", "UWP", "MAUI"
        };

        // Core is excluded: it defines Auth0ClientBase, it does not derive from it.
        private static readonly string[] PlatformPackageNames = PackageNames.Where(name => name != "Core").ToArray();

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
        public void SdkVersion_File_Should_Exist_And_Be_Listed_In_ShipRc(string package)
        {
            var sdkVersionFile = SdkVersionFilePath(package);
            var shipRcFile = ShipRcPath(package);

            // Core's file is also enforced by the compiler (Auth0ClientBase uses it), but the platform packages are not:
            // without their own file they would quietly report Core's version instead of their own.
            Assert.True(
                File.Exists(sdkVersionFile),
                $"{package}: '{RelativePath(sdkVersionFile)}' does not exist. Every package needs its own '{SdkVersionFileName}' " +
                "so telemetry reports that package's version instead of falling back to Core's.");

            Assert.True(
                ReadShipRcFiles(package).Contains(SdkVersionFileName),
                $"{package}: '{RelativePath(shipRcFile)}' does not list '{SdkVersionFileName}' under \"files\". " +
                "Ship would never update it on release, leaving a stale version in telemetry.");
        }

        [Theory]
        [MemberData(nameof(Packages))]
        public void SdkVersion_Constant_Should_Match_The_Version_File(string package)
        {
            var sdkVersionFile = SdkVersionFilePath(package);
            Assert.True(File.Exists(sdkVersionFile), $"{package}: '{RelativePath(sdkVersionFile)}' does not exist.");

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

        [Fact]
        public void Platform_Clients_Should_Pass_SdkVersion_Current_In_Every_Base_Constructor_Call()
        {
            var violations = new List<string>();
            var baseCallsPerPackage = PlatformPackageNames.ToDictionary(name => name, name => 0);

            foreach (var package in PlatformPackageNames)
            {
                foreach (var file in PackageSourceFiles(package))
                {
                    var text = File.ReadAllText(file);
                    if (!DerivesFromAuth0ClientBase.IsMatch(text))
                        continue;

                    foreach (Match initializer in BaseInitializer.Matches(text))
                    {
                        baseCallsPerPackage[package]++;

                        // The match ends on the opening parenthesis of "base(".
                        var arguments = ReadArguments(text, initializer.Index + initializer.Length - 1, file);
                        if (arguments.Count != 3 || arguments[2] != "SdkVersion.Current")
                            violations.Add($"{RelativePath(file)}:{LineNumber(text, initializer.Index)}: base({string.Join(", ", arguments)})");
                    }
                }
            }

            Assert.True(
                violations.Count == 0,
                "Every constructor of a class deriving from Auth0ClientBase in a platform package must call " +
                "base(options, \"<platform>\", SdkVersion.Current). The two-argument base constructor still exists, so a call without " +
                "SdkVersion.Current compiles but telemetry silently reports Core's version. Offending calls:" +
                Environment.NewLine + string.Join(Environment.NewLine, violations));

            // Guard against this check silently verifying nothing (for example after a rename or move).
            foreach (var package in PackagesWithOwnAuth0Client)
            {
                Assert.True(
                    baseCallsPerPackage[package] > 0,
                    $"{package}: found no 'class ... : Auth0ClientBase' constructor calling base(...) under '{RelativePath(PackageDirectory(package))}', " +
                    "so this check would pass without verifying anything. Update the check if the client was renamed or moved.");
            }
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

        // Source files of a package, ignoring build output.
        private static IEnumerable<string> PackageSourceFiles(string package)
        {
            var directory = PackageDirectory(package);
            return Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories)
                .Where(file => !file.Substring(directory.Length)
                    .Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    .Any(segment => segment == "obj" || segment == "bin"));
        }

        // Reads the top-level, comma-separated arguments of the call whose opening parenthesis is at openParenIndex.
        // Nested parentheses are balanced; string literals containing parentheses or commas are not supported, which is
        // fine for "base(options, \"wpf\", SdkVersion.Current)" and fails loudly otherwise.
        private static List<string> ReadArguments(string text, int openParenIndex, string file)
        {
            var arguments = new List<string>();
            var depth = 0;
            var start = openParenIndex + 1;

            for (var i = openParenIndex; i < text.Length; i++)
            {
                switch (text[i])
                {
                    case '(':
                        depth++;
                        break;
                    case ')':
                        depth--;
                        if (depth == 0)
                        {
                            arguments.Add(text.Substring(start, i - start).Trim());
                            return arguments;
                        }

                        break;
                    case ',' when depth == 1:
                        arguments.Add(text.Substring(start, i - start).Trim());
                        start = i + 1;
                        break;
                }
            }

            throw new Xunit.Sdk.XunitException($"'{RelativePath(file)}:{LineNumber(text, openParenIndex)}': could not find the closing parenthesis of 'base('.");
        }

        private static int LineNumber(string text, int index) => text.Take(index).Count(character => character == '\n') + 1;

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
