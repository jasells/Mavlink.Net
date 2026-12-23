using ApBuildInfo = MavLink.Net.ArduPilot.MavlinkBuildInfo;
using CoreBuildInfo = MavLink.Net.MavlinkBuildInfo;

namespace UnitTests;

/// <summary>
/// ArduPilot's <c>MavlinkBuildInfo</c>. This project has no InternalsVisibleTo, so compiling at all proves
/// it is public. It must agree with Core's: one package version, one generator, the same common.xml.
/// </summary>
public sealed class BuildInfoTests
{
    [Fact]
    public void IsPublicAndStamped()
        => BuildInfo.Check(typeof(ApBuildInfo), ApBuildInfo.PackageVersion, ApBuildInfo.InputsHash,
                           ApBuildInfo.GeneratorHash, ApBuildInfo.XmlHashes, "ardupilotmega.xml")
                    .ShouldBeEmpty();

    [Fact]
    public void SamePackageVersionAsCore() => ApBuildInfo.PackageVersion.ShouldBe(CoreBuildInfo.PackageVersion);

    [Fact]
    public void SameGeneratorAsCore() => ApBuildInfo.GeneratorHash.ShouldBe(CoreBuildInfo.GeneratorHash);

    [Fact]
    public void SameCommonXmlAsCore() => ApBuildInfo.XmlHashes["common.xml"].ShouldBe(CoreBuildInfo.XmlHashes["common.xml"]);
}
