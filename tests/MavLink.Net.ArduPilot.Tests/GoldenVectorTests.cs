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

    public static IEnumerable<TheoryDataRow<string, string>> Messages => DialectMessages.Rows(Dialects.Select(d => Dialect(d.Data)));

    // ---- one result per message ----------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(Messages))]
    public void Conforms(string dialect, string message)
        => DialectConformance.CheckMessage(Dialect(dialect), DialectMessages.Find(Dialect(dialect), message)).ShouldBeEmpty();

    [Theory]
    [MemberData(nameof(Messages))]
    public void MatchesPymavlink(string dialect, string message)
    {
        ArduPilotController.RegisterDialects();

        GoldenVectors.CheckMessage(GoldenVectors.Load(dialect), DialectMessages.Find(Dialect(dialect), message)).ShouldBeEmpty();
    }

    // ---- each dialect as a whole ---------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(Dialects))]
    public void CommandsConform(string dialect)
        => DialectConformance.CheckCommands(Dialect(dialect)).ShouldBeEmpty();

    [Theory]
    [MemberData(nameof(Dialects))]
    public void VectorsCoverEveryMessage(string dialect)
    {
        var messages = Dialect(dialect).Messages;

        messages.ShouldNotBeEmpty();
        GoldenVectors.Load(dialect).Vectors.Count.ShouldBe(messages.Count * 4, "four cases per message");
    }

    [Theory]
    [MemberData(nameof(Dialects))]
    public void VectorsAreFromTheSameXmlAsTheCode(string dialect)
        => GoldenVectors.CheckXmlHash(GoldenVectors.Load(dialect), Dialect(dialect)).ShouldBeNull();
}
