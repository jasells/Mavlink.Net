using CoreBuildInfo = MavLink.Net.MavlinkBuildInfo;
using DevBuildInfo = MavLink.Net.Dialects.Development.MavlinkBuildInfo;

namespace UnitTests;

/// <summary>
/// The development dialect's <c>MavlinkBuildInfo</c>. This project has no InternalsVisibleTo, so compiling at
/// all proves it is public. It must agree with Core's: one package version, one generator, the same common.xml.
/// </summary>
public sealed class BuildInfoTests
{
    [Fact]
    public void IsPublicAndStamped()
        => BuildInfo.Check(typeof(DevBuildInfo), DevBuildInfo.PackageVersion, DevBuildInfo.InputsHash,
                           DevBuildInfo.GeneratorHash, DevBuildInfo.XmlHashes, "development.xml")
                    .ShouldBeEmpty();

    [Fact]
    public void SamePackageVersionAsCore() => DevBuildInfo.PackageVersion.ShouldBe(CoreBuildInfo.PackageVersion);

    [Fact]
    public void SameGeneratorAsCore() => DevBuildInfo.GeneratorHash.ShouldBe(CoreBuildInfo.GeneratorHash);

    [Fact]
    public void SameCommonXmlAsCore() => DevBuildInfo.XmlHashes["common.xml"].ShouldBe(CoreBuildInfo.XmlHashes["common.xml"]);
}
