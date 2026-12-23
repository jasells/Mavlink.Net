using MavLink.Net;

namespace UnitTests;

/// <summary>
/// Core's <see cref="MavlinkBuildInfo"/>, written by MavLink.Net.CodeGen: public, package version stamped,
/// and generated from minimal, standard and common.
/// </summary>
public sealed class BuildInfoTests
{
    [Fact]
    public void IsPublicAndStamped()
        => BuildInfo.Check(typeof(MavlinkBuildInfo), MavlinkBuildInfo.PackageVersion, MavlinkBuildInfo.InputsHash,
                           MavlinkBuildInfo.GeneratorHash, MavlinkBuildInfo.XmlHashes, "common.xml")
                    .ShouldBeEmpty();

    [Fact]
    public void GeneratedFromCoreDialects()
        => MavlinkBuildInfo.XmlHashes.Keys.Order().ShouldBe(["common.xml", "minimal.xml", "standard.xml"]);
}
