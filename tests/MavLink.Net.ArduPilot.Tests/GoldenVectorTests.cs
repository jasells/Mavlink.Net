using MavLink.Net;
using MavLink.Net.ArduPilot;

namespace UnitTests;

/// <summary>
/// ardupilotmega and its five includes against <see cref="DialectConformance"/> and the pymavlink golden
/// vectors.
/// </summary>
public sealed class GoldenVectorTests
{
    public static TheoryData<string> Dialects => ["ardupilotmega", "uAvionix", "icarous", "loweheiser", "cubepilot", "csAirLink"];

    private static IMavlinkDialect Dialect(string name) => ArduPilotController.Dialects.Single(d => d.Name == name);

    [Theory]
    [MemberData(nameof(Dialects))]
    public void Conforms(string dialect)
        => DialectConformance.Check(Dialect(dialect)).ShouldBeEmpty();

    [Theory]
    [MemberData(nameof(Dialects))]
    public void MatchesPymavlink(string dialect)
    {
        ArduPilotController.RegisterDialects();
        var vectors = GoldenVectors.Load(dialect);

        vectors.Vectors.Count.ShouldBe(Dialect(dialect).Messages.Count * 4, "four cases per message");
        GoldenVectors.Check(vectors).ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(Dialects))]
    public void VectorsAreFromTheSameXmlAsTheCode(string dialect)
        => GoldenVectors.CheckXmlHash(GoldenVectors.Load(dialect), Dialect(dialect)).ShouldBeNull();
}
