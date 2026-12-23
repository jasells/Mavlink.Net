using MavLink.Net;
using MavLink.Net.Dialects.Common;
using MavLink.Net.Dialects.Minimal;
using MavLink.Net.Dialects.Standard;

namespace UnitTests;

/// <summary>
/// Core's built-in dialects against <see cref="DialectConformance"/> and the pymavlink golden vectors
/// (tests/vectors, regenerated with the code by MavLink.Net.CodeGen: MavlinkGenerateVectors).
/// </summary>
public sealed class GoldenVectorTests
{
    public static TheoryData<string> Dialects => ["minimal", "standard", "common"];

    private static IMavlinkDialect Dialect(string name) => name switch
    {
        "minimal" => MinimalDialect.Instance,
        "standard" => StandardDialect.Instance,
        "common" => CommonDialect.Instance,
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    public static IEnumerable<TheoryDataRow<string, string>> Messages => DialectMessages.Rows(Dialects.Select(d => Dialect(d.Data)));

    // ---- one result per message ----------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(Messages))]
    public void Conforms(string dialect, string message)
        => DialectConformance.CheckMessage(Dialect(dialect), DialectMessages.Find(Dialect(dialect), message)).ShouldBeEmpty();

    [Theory]
    [MemberData(nameof(Messages))]
    public void MatchesPymavlink(string dialect, string message)
        => GoldenVectors.CheckMessage(GoldenVectors.Load(dialect), DialectMessages.Find(Dialect(dialect), message)).ShouldBeEmpty();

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

    // ---- the checks themselves: a check that passes everything proves nothing ------------------------

    private static Vector Attitude(string vectorCase)
        => GoldenVectors.Load("common").Vectors.Single(v => v.Name == "ATTITUDE" && v.Case == vectorCase);

    [Fact]
    public void Check_CatchesACorruptedFrame()
    {
        var good = Attitude("random");
        var frame = (byte[])good.Frame.Clone();
        frame[12] ^= 0x01; // a payload byte: the CRC no longer matches

        var failures = GoldenVectors.Check(new VectorFile("common", "common.xml", "", "", [good with { Frame = frame }]));

        failures.ShouldHaveSingleItem().ShouldContain("frame read as");
    }

    [Fact]
    public void Check_CatchesAFieldThatDecodesDifferently()
    {
        var good = Attitude("random");

        // Rebuild the fields object with roll changed, as a vector from different code would have.
        var dict = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, System.Text.Json.JsonElement>>(good.Fields.GetRawText())!;
        dict["roll"] = System.Text.Json.JsonSerializer.SerializeToElement(dict["roll"].GetDouble() + 1);
        var changed = System.Text.Json.JsonSerializer.SerializeToElement(dict);

        var failures = GoldenVectors.Check(new VectorFile("common", "common.xml", "", "", [good with { Fields = changed }]));

        failures.ShouldContain(f => f.Contains("decoded field 'roll'"));
        failures.ShouldContain(f => f.Contains("encoded frame differs"));
    }

    [Fact]
    public void CheckXmlHash_CatchesStaleVectors()
    {
        var stale = GoldenVectors.Load("common") with { XmlHash = new string('0', 64) };

        GoldenVectors.CheckXmlHash(stale, CommonDialect.Instance).ShouldNotBeNull().ShouldContain("regenerate the vectors");
    }
}
