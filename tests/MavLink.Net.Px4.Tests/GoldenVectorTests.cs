using MavLink.Net;
using Development = MavLink.Net.Dialects.Development;

namespace UnitTests;

/// <summary>
/// The development dialect against <see cref="DialectConformance"/> and the pymavlink golden vectors.
/// </summary>
public sealed class GoldenVectorTests
{
    private static IMavlinkDialect Dialect => Development.DevelopmentDialect.Instance;

    public static IEnumerable<TheoryDataRow<string, string>> Messages => DialectMessages.Rows(Dialect);

    // ---- one result per message ----------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(Messages))]
    public void Conforms(string dialect, string message)
    {
        dialect.ShouldBe(Dialect.Name);
        DialectConformance.CheckMessage(Dialect, DialectMessages.Find(Dialect, message)).ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(Messages))]
    public void MatchesPymavlink(string dialect, string message)
    {
        MavlinkRegistry.RegisterDialect(Dialect);

        GoldenVectors.CheckMessage(GoldenVectors.Load(dialect), DialectMessages.Find(Dialect, message)).ShouldBeEmpty();
    }

    // ---- the dialect as a whole ----------------------------------------------------------------------

    [Fact]
    public void CommandsConform() => DialectConformance.CheckCommands(Dialect).ShouldBeEmpty();

    [Fact]
    public void VectorsCoverEveryMessage()
    {
        Dialect.Messages.ShouldNotBeEmpty();
        GoldenVectors.Load("development").Vectors.Count.ShouldBe(Dialect.Messages.Count * 4, "four cases per message");
    }

    [Fact]
    public void VectorsAreFromTheSameXmlAsTheCode()
        => GoldenVectors.CheckXmlHash(GoldenVectors.Load("development"), Dialect).ShouldBeNull();
}
