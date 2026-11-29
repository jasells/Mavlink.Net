using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using MavLink.Net;
using MavLink.Net.ArduPilot;
// Aliases, not namespace imports: ardupilotmega also defines MAV_CMD.
using Apm = MavLink.Net.Dialects.Ardupilotmega;

namespace UnitTests;

/// <summary>
/// The six dialects MavLink.Net.ArduPilot generates: ardupilotmega and the non-core files it includes,
/// one <c>MavlinkDialect</c> item each with <c>Emit="root"</c>.
/// </summary>
public sealed class ArduPilotDialectTests
{
    public static TheoryData<string, int> ExpectedDialects => new()
    {
        { "ardupilotmega", 73 },
        { "uAvionix", 8 },
        { "icarous", 2 },
        { "loweheiser", 1 },
        { "cubepilot", 5 },
        { "csAirLink", 2 },
    };

    private static IMavlinkDialect Dialect(string name) => ArduPilotController.Dialects.Single(d => d.Name == name);

    [Theory]
    [MemberData(nameof(ExpectedDialects))]
    public void EachDialect_ListsOnlyItsOwnMessages_InItsOwnNamespace(string name, int messages)
    {
        var d = Dialect(name);

        d.Messages.Count.ShouldBe(messages);
        d.Namespace.ShouldStartWith("MavLink.Net.Dialects.");
        d.Messages.ShouldAllBe(m => m.Dialect == name && m.PayloadType.Namespace == d.Namespace);
    }

    [Fact]
    public void AllSix_RegisterOverTheBuiltIns_WithNoConflictsOrAliases()
    {
        var table = MavlinkMessageTable.CreateWithBuiltIns();

        foreach (var dialect in ArduPilotController.Dialects)
        {
            var result = table.RegisterDialect(dialect, MavlinkConflictPolicy.Throw);
            result.HasConflicts.ShouldBeFalse(dialect.Name);
            result.Aliased.ShouldBe(0, $"{dialect.Name}: no copy of an already-registered message");
        }

        table.Dialects.Count.ShouldBe(3 + 6);
    }

    [Fact]
    public void NoCopyOfCore_WasGenerated()
    {
        string[] core = ["MavLink.Net.Dialects.Common", "MavLink.Net.Dialects.Standard", "MavLink.Net.Dialects.Minimal"];

        typeof(ArduPilotController).Assembly.GetTypes()
            .Where(t => core.Contains(t.Namespace))
            .ShouldBeEmpty("Emit=\"root\": core's dialects come from MavLink.Net, not a copy here");
    }

    [Fact]
    public void EveryPayloadStruct_IsUnmanaged_AndExactlyItsWireLength()
    {
        foreach (var message in ArduPilotController.Dialects.SelectMany(d => d.Messages))
        {
            bool managed = (bool)typeof(RuntimeHelpers).GetMethod(nameof(RuntimeHelpers.IsReferenceOrContainsReferences))!
                .MakeGenericMethod(message.PayloadType).Invoke(null, null)!;

            managed.ShouldBeFalse(message.Name);
            Marshal.SizeOf(message.PayloadType).ShouldBe(message.PayloadLength, message.Name);
        }
    }

    /// <summary>
    /// Every generated accessor reads and writes exactly its own field. See <see cref="GeneratedAccessors"/>.
    /// </summary>
    [Theory]
    [MemberData(nameof(ExpectedDialects))]
    public void EveryAccessor_ReadsAndWritesExactlyItsOwnField(string name, int messages)
    {
        _ = messages;
        var report = GeneratedAccessors.Check(Dialect(name));

        report.Failures.ShouldBeEmpty();
    }

    [Fact]
    public void AccessorCheck_CoversTheArduPilotDialects()
    {
        ArduPilotController.Dialects.Sum(d => GeneratedAccessors.Check(d).Checked).ShouldBeGreaterThan(10);
    }

    [Fact]
    public void CommandEnum_HoldsOnlyArdupilotmegaEntries()
    {
        var apm = Dialect("ardupilotmega");

        Enum.GetValues<Apm.MAV_CMD>().Length.ShouldBe(apm.Commands.Count);
        apm.Commands.ShouldAllBe(c => c.Dialect == "ardupilotmega");
    }

    [Fact]
    public void AMessage_RoundTrips_OnceRegistered()
    {
        ArduPilotController.RegisterDialects();

        var sent = new Apm.mavlink_ahrs_t { accel_weight = 0.5f, renorm_val = 1.25f, error_rp = 0.125f };

        byte[] frame = Frames.Encode(in sent, sysId: 1, compId: 1);
        MavlinkFrameReader.TryRead(frame, null, DateTime.UtcNow, out var message, out _).ShouldBe(MavlinkFrameStatus.Ok);

        message.MsgId.ShouldBe(Apm.mavlink_ahrs_t.MsgId);
        message.Payload<Apm.mavlink_ahrs_t>().ShouldBe(sent);
    }
}
