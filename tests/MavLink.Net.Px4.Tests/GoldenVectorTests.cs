using MavLink.Net;
using Development = MavLink.Net.Dialects.Development;

namespace UnitTests;

/// <summary>
/// The development dialect against <see cref="DialectConformance"/> and the pymavlink golden vectors.
/// </summary>
public sealed class GoldenVectorTests
{
    private static IMavlinkDialect Dialect => Development.DevelopmentDialect.Instance;

    [Fact]
    public void Conforms() => DialectConformance.Check(Dialect).ShouldBeEmpty();

    [Fact]
    public void MatchesPymavlink()
    {
        MavlinkRegistry.RegisterDialect(Dialect);
        var vectors = GoldenVectors.Load("development");

        vectors.Vectors.Count.ShouldBe(Dialect.Messages.Count * 4, "four cases per message");
        GoldenVectors.Check(vectors).ShouldBeEmpty();
    }

    [Fact]
    public void VectorsAreFromTheSameXmlAsTheCode()
        => GoldenVectors.CheckXmlHash(GoldenVectors.Load("development"), Dialect).ShouldBeNull();
}
