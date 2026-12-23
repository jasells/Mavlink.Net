using System.Reflection;
using System.Text.RegularExpressions;

namespace MavLink.Net.TestKit;

/// <summary>
/// Checks a dialect assembly's <c>MavlinkBuildInfo</c>, the class MavLink.Net.CodeGen writes next to the
/// generated code (<c>Generated/MavlinkBuildInfo.g.cs</c>).
/// </summary>
/// <remarks>
/// Each dialect assembly has its own <c>MavlinkBuildInfo</c> in its root namespace, so the caller passes its
/// members' values rather than this class reading them by reflection: a test that names the type also proves
/// it compiles against it. Versions are never hard-coded: CI stamps <c>PackageVersion</c> (e.g.
/// 0.4.0-alpha003) and <c>Version</c> (0.4.0.N) from BuildInfo.txt, local builds use 0.4.0-local and 0.4.0.
/// </remarks>
public static partial class BuildInfo
{
    /// <summary>
    /// Checks one assembly's <c>MavlinkBuildInfo</c>: public (<c>MavlinkBuildInfoPublic</c>), package version
    /// stamped and consistent with the assembly version, and well-formed hashes.
    /// </summary>
    /// <param name="buildInfo"> The <c>MavlinkBuildInfo</c> type. </param>
    /// <param name="packageVersion"> Its <c>PackageVersion</c>. </param>
    /// <param name="inputsHash"> Its <c>InputsHash</c>. </param>
    /// <param name="generatorHash"> Its <c>GeneratorHash</c>. </param>
    /// <param name="xmlHashes"> Its <c>XmlHashes</c>. </param>
    /// <param name="rootXml"> The dialect XML file the assembly is generated from, e.g. <c>common.xml</c>. </param>
    /// <returns> Failure messages; empty when everything checks out. </returns>
    public static IReadOnlyList<string> Check(Type buildInfo, string? packageVersion, string inputsHash,
                                              string generatorHash, IReadOnlyDictionary<string, string> xmlHashes,
                                              string rootXml)
    {
        var failures = new List<string>();
        var assembly = buildInfo.Assembly;
        var name = assembly.GetName().Name;

        if (!buildInfo.IsPublic)
        {
            failures.Add($"{buildInfo.FullName} is not public (MavlinkBuildInfoPublic in Directory.Build.props)");
        }

        if (string.IsNullOrEmpty(packageVersion))
        {
            failures.Add($"{name}: PackageVersion was not stamped");
        }
        else
        {
            var match = SemVer().Match(packageVersion);

            if (!match.Success)
            {
                failures.Add($"{name}: PackageVersion '{packageVersion}' is not a SemVer 2 version");
            }
            else
            {
                var version = assembly.GetName().Version!;
                var release = $"{version.Major}.{version.Minor}.{version.Build}";

                if (match.Groups["release"].Value != release)
                {
                    failures.Add($"{name}: PackageVersion '{packageVersion}' does not match the assembly version {version}");
                }
            }
        }

        var attribute = assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                                .FirstOrDefault(a => a.Key == "PackageVersion")?.Value;

        if (attribute != packageVersion)
        {
            failures.Add($"{name}: PackageVersion '{packageVersion}' differs from [AssemblyMetadata(\"PackageVersion\")] '{attribute}'");
        }

        if (!Sha256().IsMatch(inputsHash))
        {
            failures.Add($"{name}: InputsHash '{inputsHash}' is not a SHA-256");
        }

        if (!Sha256().IsMatch(generatorHash))
        {
            failures.Add($"{name}: GeneratorHash '{generatorHash}' is not a SHA-256");
        }

        if (!xmlHashes.ContainsKey(rootXml))
        {
            failures.Add($"{name}: XmlHashes has no {rootXml}");
        }

        failures.AddRange(xmlHashes.Where(h => !Sha256().IsMatch(h.Value))
                                   .Select(h => $"{name}: XmlHashes[{h.Key}] '{h.Value}' is not a SHA-256"));

        return failures;
    }

    [GeneratedRegex(@"^(?<release>\d+\.\d+\.\d+)(-[0-9A-Za-z.-]+)?(\+[0-9A-Za-z.-]+)?$")]
    private static partial Regex SemVer();

    [GeneratedRegex("^[0-9a-f]{64}$")]
    private static partial Regex Sha256();
}
