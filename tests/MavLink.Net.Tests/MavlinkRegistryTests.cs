using System.Runtime.InteropServices;
using MavLink.Net;

[assembly: MavlinkDialect(typeof(UnitTests.RegistryTestDialect))]

namespace UnitTests;

/// <summary>
/// A self-describing message, as split-layout generated code will emit. Id is in a range no upstream
/// dialect uses.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct SelfDescribedPing : IMavlinkMessage<SelfDescribedPing>
{
    public uint seq;
    public float value;

    public static uint MsgId => 42001;

    public static byte CrcExtra => 77;

    public static int PayloadLength => 8;

    public static int MinPayloadLength => 8;

    public static string Name => "TEST_SELF_DESCRIBED_PING";
}

/// <summary>A plain struct, known only once registered. Like a legacy generated message.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct LateMessage
{
    public uint a;
    public ushort b;

    public static readonly MavlinkMessageInfo Info = new(42002, "TEST_LATE", 13, 6, typeof(LateMessage)) { MinPayloadLength = 6 };
}

/// <summary>A message with a fixed-size array, so it is marshalled rather than blitted.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct ArrayMessage
{
    public ushort id;

    [MarshalAs(UnmanagedType.ByValArray, SizeConst = 10)]
    public byte[] text;

    public static readonly MavlinkMessageInfo Info = new(42003, "TEST_ARRAY", 99, 12, typeof(ArrayMessage)) { MinPayloadLength = 12 };
}

/// <summary>Structs used only as registry entries; never sent.</summary>
public struct RegistryEntryA;

/// <summary>Structs used only as registry entries; never sent.</summary>
public struct RegistryEntryB;

/// <summary>A dialect found by <see cref="MavlinkMessageTable.RegisterFromAssembly"/>.</summary>
public sealed class RegistryTestDialect : IMavlinkDialect
{
    public static RegistryTestDialect Instance { get; } = new();

    public string Name => "registry_test";

    public string Namespace => typeof(RegistryTestDialect).Namespace!;

    public IReadOnlyList<MavlinkMessageInfo> Messages { get; } =
    [
        new(42100, "TEST_A", 1, 4, typeof(RegistryEntryA)) { Dialect = "registry_test" },
        new(42101, "TEST_B", 2, 4, typeof(RegistryEntryB)) { Dialect = "registry_test" },
    ];

    public IReadOnlyList<MavlinkCommandInfo> Commands { get; } =
    [
        new(42100, "TEST_CMD", "registry_test", "A test command."),
    ];
}

/// <summary>An ad-hoc dialect for one test.</summary>
internal sealed record AdHocDialect(string Name, IReadOnlyList<MavlinkMessageInfo> Messages, IReadOnlyList<MavlinkCommandInfo> Commands)
    : IMavlinkDialect
{
    public string Namespace => "UnitTests";
}

/// <summary>
/// The runtime-registrable registry (Phase 1): registration, conflict policies, late registration
/// after first use, and self-describing messages that need no registration to be written.
/// </summary>
public sealed class MavlinkRegistryTests
{
    private static MavlinkMessageInfo Entry(uint id, string name, byte crc, Type type) => new(id, name, crc, 4, type);

    // ---- built-in dialect ------------------------------------------------------------------------

    [Fact]
    public void Default_HasTheBuiltInCommonDialect()
    {
        MavlinkRegistry.Dialects.ShouldContain(d => d.Name == "common");

        MavlinkRegistry.TryGet(0, out var heartbeat).ShouldBeTrue();
        heartbeat.Name.ShouldBe("HEARTBEAT");
        heartbeat.Dialect.ShouldBe("common");

        MavlinkRegistry.TryGet((uint)MAVLink.MAVLINK_MSG_ID.SYS_STATUS, out var sysStatus).ShouldBeTrue();
        sysStatus.MinPayloadLength.ShouldBeLessThan(sysStatus.PayloadLength, "SYS_STATUS has extension fields");

        MavlinkRegistry.TryGetCommand((ushort)MAVLink.MAV_CMD.WAYPOINT, out var waypoint).ShouldBeTrue();
        waypoint.Name.ShouldBe("WAYPOINT");
        waypoint.Description.ShouldNotBeNullOrEmpty();
    }

    // ---- isolated tables -------------------------------------------------------------------------

    [Fact]
    public void Register_Dialect_MakesItsMessagesAndCommandsVisible()
    {
        var table = new MavlinkMessageTable();

        table.Register(RegistryTestDialect.Instance).ShouldBeTrue();

        table.Count.ShouldBe(2);
        table.TryGet(42100, out var a).ShouldBeTrue();
        a.Name.ShouldBe("TEST_A");
        table.TryGetId(typeof(RegistryEntryB), out uint idB).ShouldBeTrue();
        idB.ShouldBe(42101u);
        table.TryGetCommand(42100, out var cmd).ShouldBeTrue();
        cmd.Name.ShouldBe("TEST_CMD");
        table.Dialects.ShouldHaveSingleItem().Name.ShouldBe("registry_test");
    }

    [Fact]
    public void Register_Identical_IsANoOp()
    {
        var table = new MavlinkMessageTable();
        table.Register(RegistryTestDialect.Instance);
        int version = table.Version;

        table.Register(RegistryTestDialect.Instance).ShouldBeFalse();
        table.Register(RegistryTestDialect.Instance.Messages[0]).ShouldBeFalse();

        table.Version.ShouldBe(version);
        table.Dialects.Count.ShouldBe(1);
    }

    [Fact]
    public void Register_IdenticalMessageFromAnotherDialect_IsNotAConflict()
    {
        var table = new MavlinkMessageTable();
        var shared = Entry(42200, "SHARED", 5, typeof(RegistryEntryA));

        table.Register(new AdHocDialect("first", [shared with { Dialect = "first" }], []));

        Should.NotThrow(() => table.Register(new AdHocDialect("second", [shared with { Dialect = "second" }], [])));
        table.TryGet(42200, out var kept).ShouldBeTrue();
        kept.Dialect.ShouldBe("first");
        table.Dialects.Count.ShouldBe(2);
    }

    [Fact]
    public void Register_Conflict_ThrowsAndAppliesNothing()
    {
        var table = new MavlinkMessageTable();
        table.Register(Entry(42300, "ORIGINAL", 1, typeof(RegistryEntryA)));
        int version = table.Version;

        // The first entry is new and fine; the second conflicts. All or nothing: neither lands.
        var dialect = new AdHocDialect(
            "conflicting",
            [Entry(42301, "NEW", 1, typeof(RegistryEntryB)), Entry(42300, "DIFFERENT", 2, typeof(RegistryEntryB))],
            []);

        Should.Throw<MavlinkRegistrationException>(() => table.Register(dialect))
              .Message.ShouldContain("42300");

        table.TryGet(42301, out _).ShouldBeFalse();
        table.Dialects.ShouldBeEmpty();
        table.Version.ShouldBe(version);
    }

    [Fact]
    public void Register_Conflict_KeepExisting_KeepsTheOriginal()
    {
        var table = new MavlinkMessageTable();
        table.Register(Entry(42310, "ORIGINAL", 1, typeof(RegistryEntryA)));

        table.Register(Entry(42310, "DIFFERENT", 2, typeof(RegistryEntryB)), MavlinkConflictPolicy.KeepExisting)
             .ShouldBeFalse();

        table.TryGet(42310, out var info).ShouldBeTrue();
        info.Name.ShouldBe("ORIGINAL");
        table.TryGetId(typeof(RegistryEntryB), out _).ShouldBeFalse();
    }

    [Fact]
    public void Register_Conflict_Replace_ReplacesAndRemapsTheType()
    {
        var table = new MavlinkMessageTable();
        table.Register(Entry(42320, "ORIGINAL", 1, typeof(RegistryEntryA)));

        table.Register(Entry(42320, "OVERRIDE", 2, typeof(RegistryEntryB)), MavlinkConflictPolicy.Replace)
             .ShouldBeTrue();

        table.TryGet(42320, out var info).ShouldBeTrue();
        info.Name.ShouldBe("OVERRIDE");
        info.CrcExtra.ShouldBe((byte)2);
        table.TryGetId(typeof(RegistryEntryB), out uint id).ShouldBeTrue();
        id.ShouldBe(42320u);
        table.TryGetId(typeof(RegistryEntryA), out _).ShouldBeFalse("the replaced struct no longer describes this id");
    }

    [Fact]
    public void Register_DuplicateIdWithinOneRegistration_Throws()
    {
        var table = new MavlinkMessageTable();
        var dialect = new AdHocDialect(
            "self_conflicting",
            [Entry(42330, "ONE", 1, typeof(RegistryEntryA)), Entry(42330, "TWO", 2, typeof(RegistryEntryB))],
            []);

        Should.Throw<MavlinkRegistrationException>(() => table.Register(dialect, MavlinkConflictPolicy.Replace));
        table.Count.ShouldBe(0);
    }

    [Fact]
    public void Register_CommandConflict_FollowsThePolicy()
    {
        var table = new MavlinkMessageTable();
        table.Register(new MavlinkCommandInfo(42400, "ORIGINAL", "x"));

        // Description is documentation, not identity.
        table.Register(new MavlinkCommandInfo(42400, "ORIGINAL", "y", "described")).ShouldBeFalse();

        Should.Throw<MavlinkRegistrationException>(() => table.Register(new MavlinkCommandInfo(42400, "OTHER", "y")));

        table.Register(new MavlinkCommandInfo(42400, "OTHER", "y"), MavlinkConflictPolicy.Replace).ShouldBeTrue();
        table.TryGetCommand(42400, out var cmd).ShouldBeTrue();
        cmd.Name.ShouldBe("OTHER");
    }

    [Fact]
    public void RegisterFromAssembly_FindsDeclaredDialects()
    {
        var table = new MavlinkMessageTable();

        table.RegisterFromAssembly(typeof(MavlinkRegistryTests).Assembly).ShouldBe(1);

        table.Dialects.ShouldHaveSingleItem().ShouldBeSameAs(RegistryTestDialect.Instance);
        table.TryGet(42101, out _).ShouldBeTrue();
    }

    [Fact]
    public void Register_Generic_UsesTheTypesOwnMetadata()
    {
        var table = new MavlinkMessageTable();

        table.Register<SelfDescribedPing>().ShouldBeTrue();

        table.TryGet(SelfDescribedPing.MsgId, out var info).ShouldBeTrue();
        info.Name.ShouldBe(SelfDescribedPing.Name);
        info.CrcExtra.ShouldBe(SelfDescribedPing.CrcExtra);
        info.PayloadType.ShouldBe(typeof(SelfDescribedPing));
    }

    // ---- the process-wide registry, as the reader and writer use it -------------------------------

    [Fact]
    public void LateRegistration_AfterFirstUse_Resolves()
    {
        // The regression this phase fixes: the writer's per-type cache used to be computed once, so a
        // type used before its dialect registered stayed "unknown" for the life of the process.
        var payload = new LateMessage { a = 0xDEADBEEF, b = 7 };
        Span<byte> frame = stackalloc byte[MavlinkFrameWriter.MaxFrameLength];

        MavlinkFrameWriter.TryWrite(in payload, frame, 1, 1, 0, out _).ShouldBeFalse("not registered yet");

        MavlinkRegistry.Register(LateMessage.Info, MavlinkConflictPolicy.KeepExisting);

        MavlinkFrameWriter.TryWrite(in payload, frame, 1, 1, 0, out int written).ShouldBeTrue("registered after first use");

        MavlinkFrameReader.TryRead(frame[..written], null, DateTime.UtcNow, out var message, out _).ShouldBe(MavlinkFrameStatus.Ok);
        message.MsgId.ShouldBe(LateMessage.Info.MsgId);
        message.Payload<LateMessage>().ShouldBe(payload);
    }

    [Fact]
    public void SelfDescribedMessage_WritesWithoutRegistration_AndReadsOnceRegistered()
    {
        var payload = new SelfDescribedPing { seq = 3, value = 1.5f };
        Span<byte> frame = stackalloc byte[MavlinkFrameWriter.MaxFrameLength];

        // Writing needs only the type's own metadata.
        MavlinkFrameWriter.TryWrite(in payload, frame, 1, 1, 9, out int written).ShouldBeTrue();

        // Reading has only the id to go on, so it needs the registry.
        if (!MavlinkRegistry.TryGet(SelfDescribedPing.MsgId, out _))
        {
            MavlinkFrameReader.TryRead(frame[..written], null, DateTime.UtcNow, out _, out _).ShouldBe(MavlinkFrameStatus.UnknownMessageId);
        }

        MavlinkRegistry.Register<SelfDescribedPing>(MavlinkConflictPolicy.KeepExisting);

        MavlinkFrameReader.TryRead(frame[..written], null, DateTime.UtcNow, out var message, out _).ShouldBe(MavlinkFrameStatus.Ok);
        message.Sequence.ShouldBe((byte)9);
        message.Payload<SelfDescribedPing>().ShouldBe(payload);
    }

    [Fact]
    public void ArrayPayload_NullArray_WritesAsZeros_AndRoundTrips()
    {
        MavlinkRegistry.Register(ArrayMessage.Info, MavlinkConflictPolicy.KeepExisting);
        Span<byte> frame = stackalloc byte[MavlinkFrameWriter.MaxFrameLength];

        // default(T) leaves the ByValArray null, which a bare Marshal.StructureToPtr rejects.
        var empty = new ArrayMessage { id = 5 };
        MavlinkFrameWriter.TryWrite(in empty, frame, 1, 1, 0, out int written).ShouldBeTrue();
        MavlinkFrameReader.TryRead(frame[..written], null, DateTime.UtcNow, out var emptyMessage, out _).ShouldBe(MavlinkFrameStatus.Ok);
        var decodedEmpty = emptyMessage.Payload<ArrayMessage>();
        decodedEmpty.id.ShouldBe((ushort)5);
        decodedEmpty.text.ShouldBe(new byte[10]);

        // A short array is zero-padded to SizeConst; MAVLink 2 then trims the trailing zeros on the wire
        // and the reader zero-extends them again.
        var shortText = new ArrayMessage { id = 6, text = [1, 2, 3] };
        MavlinkFrameWriter.TryWrite(in shortText, frame, 1, 1, 0, out written).ShouldBeTrue();
        MavlinkFrameReader.TryRead(frame[..written], null, DateTime.UtcNow, out var shortMessage, out _).ShouldBe(MavlinkFrameStatus.Ok);
        shortMessage.WirePayloadLength.ShouldBe((byte)5, "2 bytes of id + 3 bytes of text, trailing zeros trimmed");
        shortMessage.Payload<ArrayMessage>().text.ShouldBe(new byte[] { 1, 2, 3, 0, 0, 0, 0, 0, 0, 0 });
    }
}
