using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using MavLink.Net;
using Development = MavLink.Net.Dialects.Development;

namespace UnitTests;

/// <summary>
/// MavLink.Net.Dialects.Development: the first dialect generated outside core, through the CodeGen
/// task with <c>Emit="root"</c>. Its include (common) comes from core, so typed fields must refer to
/// core's types, and registering it must not conflict with the built-ins.
/// </summary>
public sealed class DevelopmentDialectTests
{
    private static IMavlinkDialect Dialect => Development.DevelopmentDialect.Instance;

    [Fact]
    public void Dialect_ListsOnlyDevelopmentXml_InItsOwnNamespace()
    {
        Dialect.Name.ShouldBe("development");
        Dialect.Namespace.ShouldBe("MavLink.Net.Dialects.Development");
        Dialect.Messages.Count.ShouldBe(15);
        Dialect.Messages.ShouldAllBe(m => m.Dialect == "development" && m.PayloadType.Namespace == "MavLink.Net.Dialects.Development");
        Dialect.Commands.ShouldNotBeEmpty();
        Dialect.Commands.ShouldAllBe(c => c.Dialect == "development");
    }

    [Fact]
    public void Registering_AddsEverything_WithNoConflictWithTheBuiltIns()
    {
        var table = MavlinkMessageTable.CreateWithBuiltIns();

        var result = table.RegisterDialect(Dialect, MavlinkConflictPolicy.Throw);

        result.HasConflicts.ShouldBeFalse();
        result.Aliased.ShouldBe(0, "development generates no copy of common's messages");
        result.Added.ShouldBe(Dialect.Messages.Count + Dialect.Commands.Count);
        table.Dialects.ShouldContain(Dialect);
    }

    [Fact]
    public void TypedFields_ReferToCoresCommonTypes()
    {
        // Emit="root": the include's enums are core's, not a second copy in this assembly.
        typeof(Development.mavlink_target_relative_t)
            .GetField(nameof(Development.mavlink_target_relative_t.type))!
            .FieldType.ShouldBe(typeof(MavLink.Net.Dialects.Common.LANDING_TARGET_TYPE));

        typeof(Development.DevelopmentDialect).Assembly.GetTypes()
            .ShouldNotContain(t => t.Namespace == "MavLink.Net.Dialects.Common", "no copy of common was generated");
    }

    [Fact]
    public void EveryPayloadStruct_IsUnmanaged_AndExactlyItsWireLength()
    {
        foreach (var message in Dialect.Messages)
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
    [Fact]
    public void EveryAccessor_ReadsAndWritesExactlyItsOwnField()
    {
        var report = GeneratedAccessors.Check(Dialect);

        report.Failures.ShouldBeEmpty();
        report.Checked.ShouldBeGreaterThan(0, "development has array and text fields to check");
    }

    [Fact]
    public void CommandEnum_HoldsOnlyDevelopmentEntries()
    {
        // development.xml extends MAV_CMD; the generated enum here has only its own entries.
        Enum.GetValues<Development.MAV_CMD>().Length.ShouldBe(Dialect.Commands.Count);
        Enum.IsDefined(Development.MAV_CMD.EXTERNAL_ATTITUDE_ESTIMATE).ShouldBeTrue();
        Dialect.Commands.ShouldContain(c => c.Id == (ushort)Development.MAV_CMD.EXTERNAL_ATTITUDE_ESTIMATE);
    }

    [Fact]
    public void AMessage_RoundTrips_OnceRegistered()
    {
        MavlinkRegistry.RegisterDialect(Dialect, MavlinkConflictPolicy.Throw).HasConflicts.ShouldBeFalse();

        var sent = new Development.mavlink_velocity_limits_t
        {
            horizontal_speed_limit = 12.5f,
            vertical_speed_limit = 3.25f,
            yaw_rate_limit = 0.75f,
        };

        byte[] frame = Frames.Encode(in sent, sysId: 1, compId: 1);
        MavlinkFrameReader.TryRead(frame, null, DateTime.UtcNow, out var message, out _).ShouldBe(MavlinkFrameStatus.Ok);

        message.MsgId.ShouldBe(Development.mavlink_velocity_limits_t.MsgId);
        message.Payload<Development.mavlink_velocity_limits_t>().ShouldBe(sent);
    }
}
