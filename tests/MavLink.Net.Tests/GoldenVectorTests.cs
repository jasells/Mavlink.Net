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

    [Theory]
    [MemberData(nameof(Dialects))]
    public void Conforms(string dialect)
        => DialectConformance.Check(Dialect(dialect)).ShouldBeEmpty();

    [Theory]
    [MemberData(nameof(Dialects))]
    public void MatchesPymavlink(string dialect)
    {
        var vectors = GoldenVectors.Load(dialect);

        vectors.Vectors.Count.ShouldBe(Dialect(dialect).Messages.Count * 4, "four cases per message");
        GoldenVectors.Check(vectors).ShouldBeEmpty();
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
