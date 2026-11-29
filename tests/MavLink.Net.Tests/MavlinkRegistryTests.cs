using System.Runtime.InteropServices;
using MavLink.Net;

namespace UnitTests;

/// <summary>
/// A self-describing message, as split-layout generated code emits. Id is in a range no upstream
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

/// <summary>A plain struct, known only once registered.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct LateMessage
{
    public uint a;
    public ushort b;

    public static readonly MavlinkMessageInfo Info = new(42002, "TEST_LATE", 13, 6, typeof(LateMessage)) { MinPayloadLength = 6 };
}

/// <summary>A struct holding a reference, which can never be a payload.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct ManagedMessage
{
    public ushort id;
    public byte[] text;

    public static readonly MavlinkMessageInfo Info = new(42003, "TEST_MANAGED", 99, 12, typeof(ManagedMessage)) { MinPayloadLength = 12 };
}

/// <summary>Structs used only as registry entries; never sent.</summary>
public struct RegistryEntryA;

/// <summary>Structs used only as registry entries; never sent.</summary>
public struct RegistryEntryB;

/// <summary>Structs used only as registry entries; never sent.</summary>
public struct RegistryEntryC;

/// <summary>
/// A second generated copy of <see cref="SelfDescribedPing"/>: a different C# type with the same wire
/// definition, as when one dialect is generated into two assemblies.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct SelfDescribedPingCopy : IMavlinkMessage<SelfDescribedPingCopy>
{
    public uint seq;
    public float value;

    public static uint MsgId => 42001;

    public static byte CrcExtra => 77;

    public static int PayloadLength => 8;

    public static int MinPayloadLength => 8;

    public static string Name => "TEST_SELF_DESCRIBED_PING";
}

/// <summary>A small dialect, registered explicitly.</summary>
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

/// <summary>A command enum, as a generated dialect declares one.</summary>
public enum TestCommand : ushort
{
    [MavlinkDescription("Does the test thing.")]
    DO_TEST_THING = 42500,

    NEGATIVE_NEVER = 42501,
}

/// <summary>A command enum wider than MAV_CMD, with members that cannot be command ids.</summary>
public enum WideTestCommand : int
{
    NEGATIVE = -1,
    LARGEST = ushort.MaxValue,
    TOO_WIDE = 70_000,
}

/// <summary>
/// The runtime-registrable registry: explicit registration, last-registration-wins conflict handling
/// with reported results, late registration after first use, and self-describing messages that need
/// no registration to be written.
/// </summary>
public sealed class MavlinkRegistryTests
{
    private static MavlinkMessageInfo Entry(uint id, string name, byte crc, Type type) => new(id, name, crc, 4, type);

    // ---- built-in dialects -----------------------------------------------------------------------

    [Fact]
    public void Default_HasTheBuiltInDialects_InIncludeOrder()
    {
        MavlinkRegistry.Dialects.Take(3).Select(d => d.Name).ShouldBe(["minimal", "standard", "common"]);

        MavlinkRegistry.TryGet(0, out var heartbeat).ShouldBeTrue();
        heartbeat.Name.ShouldBe("HEARTBEAT");
        heartbeat.Dialect.ShouldBe("minimal");
        heartbeat.PayloadType.ShouldBe(typeof(mavlink_heartbeat_t));

        MavlinkRegistry.TryGet(mavlink_sys_status_t.MsgId, out var sysStatus).ShouldBeTrue();
        sysStatus.Dialect.ShouldBe("common");
        sysStatus.MinPayloadLength.ShouldBeLessThan(sysStatus.PayloadLength, "SYS_STATUS has extension fields");

        MavlinkRegistry.TryGetCommand((ushort)MAV_CMD.WAYPOINT, out var waypoint).ShouldBeTrue();
        waypoint.Name.ShouldBe("WAYPOINT");
        waypoint.Description.ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public void CreateWithBuiltIns_GivesAnIndependentCopy()
    {
        var table = MavlinkMessageTable.CreateWithBuiltIns();

        table.Count.ShouldBe(MavlinkMessageTable.CreateWithBuiltIns().Count);
        table.RegisterDialect(RegistryTestDialect.Instance);

        table.TryGet(42100, out _).ShouldBeTrue();
        MavlinkMessageTable.CreateWithBuiltIns().TryGet(42100, out _).ShouldBeFalse();
    }

    // ---- isolated tables -------------------------------------------------------------------------

    [Fact]
    public void RegisterDialect_MakesItsMessagesAndCommandsVisible()
    {
        var table = new MavlinkMessageTable();

        var result = table.RegisterDialect(RegistryTestDialect.Instance);

        result.Added.ShouldBe(3);
        result.Unchanged.ShouldBe(0);
        result.HasConflicts.ShouldBeFalse();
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
    public void RegisterMessages_And_RegisterCommands_TakeADialectsLists()
    {
        var table = new MavlinkMessageTable();

        table.RegisterMessages(RegistryTestDialect.Instance.Messages).Added.ShouldBe(2);
        table.RegisterCommands(RegistryTestDialect.Instance.Commands).Added.ShouldBe(1);

        table.TryGet(42101, out _).ShouldBeTrue();
        table.TryGetCommand(42100, out _).ShouldBeTrue();
        table.Dialects.ShouldBeEmpty("only RegisterDialect lists a dialect");
    }

    [Fact]
    public void Register_Identical_IsANoOp()
    {
        var table = new MavlinkMessageTable();
        table.RegisterDialect(RegistryTestDialect.Instance);
        int version = table.Version;

        var again = table.RegisterDialect(RegistryTestDialect.Instance);
        again.Added.ShouldBe(0);
        again.Unchanged.ShouldBe(3);
        again.HasConflicts.ShouldBeFalse();
        table.RegisterMessage(RegistryTestDialect.Instance.Messages[0]).Unchanged.ShouldBe(1);

        table.Version.ShouldBe(version);
        table.Dialects.Count.ShouldBe(1);
    }

    [Fact]
    public void Register_IdenticalMessageFromAnotherDialect_IsNotAConflict()
    {
        var table = new MavlinkMessageTable();
        var shared = Entry(42200, "SHARED", 5, typeof(RegistryEntryA));

        table.RegisterDialect(new AdHocDialect("first", [shared with { Dialect = "first" }], []));
        var result = table.RegisterDialect(new AdHocDialect("second", [shared with { Dialect = "second" }], []));

        result.HasConflicts.ShouldBeFalse();
        table.TryGet(42200, out var kept).ShouldBeTrue();
        kept.Dialect.ShouldBe("first");
        table.Dialects.Count.ShouldBe(2);
    }

    // ---- aliases: same wire definition, different C# type ----------------------------------------------

    [Fact]
    public void Register_SameWireDefinition_FromAnotherType_IsAnAlias_NotAConflict()
    {
        var table = new MavlinkMessageTable();
        table.RegisterMessage(Entry(42350, "SAME", 7, typeof(RegistryEntryA)));
        int version = table.Version;

        var result = table.RegisterMessage(Entry(42350, "SAME", 7, typeof(RegistryEntryB)));

        result.HasConflicts.ShouldBeFalse();
        result.Aliased.ShouldBe(1);
        result.Added.ShouldBe(0);
        table.Version.ShouldNotBe(version, "the new type mapping is a change");

        table.TryGet(42350, out var info).ShouldBeTrue();
        info.PayloadType.ShouldBe(typeof(RegistryEntryA), "the first registration stays canonical");
        table.TryGetId(typeof(RegistryEntryA), out uint a).ShouldBeTrue();
        table.TryGetId(typeof(RegistryEntryB), out uint b).ShouldBeTrue();
        a.ShouldBe(42350u);
        b.ShouldBe(42350u);

        var again = table.RegisterMessage(Entry(42350, "SAME", 7, typeof(RegistryEntryB)));
        again.Aliased.ShouldBe(0);
        again.Unchanged.ShouldBe(1);
    }

    [Fact]
    public void Register_SameIdAndType_ButDifferentWire_IsStillAConflict()
    {
        var table = new MavlinkMessageTable();
        table.RegisterMessage(Entry(42351, "SAME", 7, typeof(RegistryEntryA)));

        // Same name and length, different CRC_EXTRA: frames of one fail the other's checksum.
        var result = table.RegisterMessage(Entry(42351, "SAME", 8, typeof(RegistryEntryB)));

        result.Aliased.ShouldBe(0);
        result.Conflicts.ShouldHaveSingleItem().Outcome.ShouldBe(MavlinkConflictOutcome.Replaced);
    }

    [Fact]
    public void Replacing_AnAliasedId_UnmapsEveryAlias()
    {
        var table = new MavlinkMessageTable();
        table.RegisterMessage(Entry(42352, "SAME", 7, typeof(RegistryEntryA)));
        table.RegisterMessage(Entry(42352, "SAME", 7, typeof(RegistryEntryB)));

        table.RegisterMessage(Entry(42352, "DIFFERENT", 9, typeof(RegistryEntryC))).HasConflicts.ShouldBeTrue();

        table.TryGetId(typeof(RegistryEntryA), out _).ShouldBeFalse();
        table.TryGetId(typeof(RegistryEntryB), out _).ShouldBeFalse();
        table.TryGetId(typeof(RegistryEntryC), out uint c).ShouldBeTrue();
        c.ShouldBe(42352u);
    }

    [Fact]
    public void TwoGeneratedCopies_DecodeEachOthersFrames()
    {
        // The frame reader uses the process-wide registry. Either copy may already be registered by
        // another test; the second registration must be an alias, never a conflict.
        MavlinkRegistry.RegisterMessage<SelfDescribedPing>(MavlinkConflictPolicy.Throw);
        MavlinkRegistry.RegisterMessage<SelfDescribedPingCopy>(MavlinkConflictPolicy.Throw).HasConflicts.ShouldBeFalse();
        MavlinkRegistry.TryGetId(typeof(SelfDescribedPing), out _).ShouldBeTrue();
        MavlinkRegistry.TryGetId(typeof(SelfDescribedPingCopy), out _).ShouldBeTrue();

        // Written as one copy...
        var sent = new SelfDescribedPingCopy { seq = 11, value = 2.5f };
        Span<byte> frame = stackalloc byte[MavlinkFrameWriter.MaxFrameLength];
        MavlinkFrameWriter.TryWrite(in sent, frame, 1, 1, 0, out int written).ShouldBeTrue();

        // ...and read as the other: same id, CRC_EXTRA and layout.
        MavlinkFrameReader.TryRead(frame[..written], null, DateTime.UtcNow, out var message, out _).ShouldBe(MavlinkFrameStatus.Ok);
        var received = message.Payload<SelfDescribedPing>();
        received.seq.ShouldBe(11u);
        received.value.ShouldBe(2.5f);
    }

    // ---- filtered dialect registration -------------------------------------------------------------

    [Fact]
    public void RegisterDialect_WithFilters_RegistersOnlyWhatPasses_AndListsTheDialect()
    {
        var table = new MavlinkMessageTable();

        var result = table.RegisterDialect(RegistryTestDialect.Instance, m => m.MsgId != 42101, c => c.Id != 42100);

        result.Added.ShouldBe(1);
        table.TryGet(42100, out _).ShouldBeTrue();
        table.TryGet(42101, out _).ShouldBeFalse();
        table.TryGetCommand(42100, out _).ShouldBeFalse();
        table.Dialects.ShouldHaveSingleItem().ShouldBeSameAs(RegistryTestDialect.Instance);
    }

    [Fact]
    public void RegisterDialect_WithMessageFilterOnly_KeepsAllCommands()
    {
        var table = new MavlinkMessageTable();

        table.RegisterDialect(RegistryTestDialect.Instance, m => m.MsgId == 42100);

        table.Count.ShouldBe(1);
        table.TryGetCommand(42100, out _).ShouldBeTrue();
    }

    [Fact]
    public void Register_Conflict_DefaultsToReplace_AndReportsIt()
    {
        var table = new MavlinkMessageTable();
        table.RegisterMessage(Entry(42320, "ORIGINAL", 1, typeof(RegistryEntryA)));

        var result = table.RegisterMessage(Entry(42320, "OVERRIDE", 2, typeof(RegistryEntryB)));

        result.Added.ShouldBe(1);
        var conflict = result.Conflicts.ShouldHaveSingleItem();
        conflict.Kind.ShouldBe(MavlinkRegistrationKind.Message);
        conflict.Id.ShouldBe(42320u);
        conflict.Outcome.ShouldBe(MavlinkConflictOutcome.Replaced);
        conflict.Existing.ShouldContain("ORIGINAL");
        conflict.Incoming.ShouldContain("OVERRIDE");

        table.TryGet(42320, out var info).ShouldBeTrue();
        info.Name.ShouldBe("OVERRIDE");
        info.CrcExtra.ShouldBe((byte)2);
        table.TryGetId(typeof(RegistryEntryB), out uint id).ShouldBeTrue();
        id.ShouldBe(42320u);
        table.TryGetId(typeof(RegistryEntryA), out _).ShouldBeFalse("the replaced struct no longer describes this id");
    }

    [Fact]
    public void Register_CallOrderDecidesTheWinner()
    {
        var first = new AdHocDialect("first", [Entry(42330, "FROM_FIRST", 1, typeof(RegistryEntryA))], []);
        var second = new AdHocDialect("second", [Entry(42330, "FROM_SECOND", 2, typeof(RegistryEntryB))], []);

        var forward = new MavlinkMessageTable();
        forward.RegisterDialect(first);
        forward.RegisterDialect(second);
        forward.TryGet(42330, out var a).ShouldBeTrue();
        a.Name.ShouldBe("FROM_SECOND");

        var backward = new MavlinkMessageTable();
        backward.RegisterDialect(second);
        backward.RegisterDialect(first);
        backward.TryGet(42330, out var b).ShouldBeTrue();
        b.Name.ShouldBe("FROM_FIRST");
    }

    [Fact]
    public void Register_Conflict_KeepExisting_KeepsTheOriginal_AndReportsIt()
    {
        var table = new MavlinkMessageTable();
        table.RegisterMessage(Entry(42310, "ORIGINAL", 1, typeof(RegistryEntryA)));
        int version = table.Version;

        var result = table.RegisterMessage(Entry(42310, "DIFFERENT", 2, typeof(RegistryEntryB)), MavlinkConflictPolicy.KeepExisting);

        result.Added.ShouldBe(0);
        result.Conflicts.ShouldHaveSingleItem().Outcome.ShouldBe(MavlinkConflictOutcome.KeptExisting);
        table.Version.ShouldBe(version);
        table.TryGet(42310, out var info).ShouldBeTrue();
        info.Name.ShouldBe("ORIGINAL");
        table.TryGetId(typeof(RegistryEntryB), out _).ShouldBeFalse();
    }

    [Fact]
    public void Register_Conflict_Throw_AppliesNothing()
    {
        var table = new MavlinkMessageTable();
        table.RegisterMessage(Entry(42300, "ORIGINAL", 1, typeof(RegistryEntryA)));
        int version = table.Version;

        // The first entry is new and fine; the second conflicts. All or nothing: neither lands.
        var dialect = new AdHocDialect(
            "conflicting",
            [Entry(42301, "NEW", 1, typeof(RegistryEntryB)), Entry(42300, "DIFFERENT", 2, typeof(RegistryEntryB))],
            []);

        Should.Throw<MavlinkRegistrationException>(() => table.RegisterDialect(dialect, MavlinkConflictPolicy.Throw))
              .Message.ShouldContain("42300");

        table.TryGet(42301, out _).ShouldBeFalse();
        table.Dialects.ShouldBeEmpty();
        table.Version.ShouldBe(version);
    }

    [Fact]
    public void Register_DuplicateIdWithinOneBatch_LastWins()
    {
        var table = new MavlinkMessageTable();

        var result = table.RegisterMessages(
            [Entry(42340, "ONE", 1, typeof(RegistryEntryA)), Entry(42340, "TWO", 2, typeof(RegistryEntryB))]);

        result.Conflicts.ShouldHaveSingleItem().Outcome.ShouldBe(MavlinkConflictOutcome.Replaced);
        table.TryGet(42340, out var info).ShouldBeTrue();
        info.Name.ShouldBe("TWO");
        table.Count.ShouldBe(1);
    }

    [Fact]
    public void RegisterCommand_Conflict_FollowsThePolicy()
    {
        var table = new MavlinkMessageTable();
        table.RegisterCommand(new MavlinkCommandInfo(42400, "ORIGINAL", "x"));

        // Description is documentation, not identity.
        table.RegisterCommand(new MavlinkCommandInfo(42400, "ORIGINAL", "y", "described")).Unchanged.ShouldBe(1);

        Should.Throw<MavlinkRegistrationException>(
            () => table.RegisterCommand(new MavlinkCommandInfo(42400, "OTHER", "y"), MavlinkConflictPolicy.Throw));

        var kept = table.RegisterCommand(new MavlinkCommandInfo(42400, "OTHER", "y"), MavlinkConflictPolicy.KeepExisting);
        kept.Conflicts.ShouldHaveSingleItem().Kind.ShouldBe(MavlinkRegistrationKind.Command);
        table.TryGetCommand(42400, out var stillOriginal).ShouldBeTrue();
        stillOriginal.Name.ShouldBe("ORIGINAL");

        var replaced = table.RegisterCommand(new MavlinkCommandInfo(42400, "OTHER", "y"));
        replaced.Conflicts.ShouldHaveSingleItem().Outcome.ShouldBe(MavlinkConflictOutcome.Replaced);
        table.TryGetCommand(42400, out var cmd).ShouldBeTrue();
        cmd.Name.ShouldBe("OTHER");
    }

    [Fact]
    public void RegisterCommand_FromEnum_UsesTheMember()
    {
        var table = new MavlinkMessageTable();
        table.RegisterDialect(new AdHocDialect("unit_tests", [], []));

        table.RegisterCommand(TestCommand.DO_TEST_THING).Added.ShouldBe(1);

        table.TryGetCommand(42500, out var cmd).ShouldBeTrue();
        cmd.Name.ShouldBe("DO_TEST_THING");
        cmd.Dialect.ShouldBe("unit_tests", "the registered dialect whose namespace holds the enum");
        cmd.Description.ShouldBe("Does the test thing.");
    }

    [Fact]
    public void RegisterCommand_FromEnum_WithoutADialect_UsesTheNamespace()
    {
        var table = new MavlinkMessageTable();

        table.RegisterCommand(TestCommand.NEGATIVE_NEVER);

        table.TryGetCommand(42501, out var cmd).ShouldBeTrue();
        cmd.Dialect.ShouldBe("unittests");
        cmd.Description.ShouldBeNull();
    }

    [Fact]
    public void RegisterCommand_FromEnum_RejectsUnnamedValues()
    {
        var table = new MavlinkMessageTable();

        Should.Throw<ArgumentOutOfRangeException>(() => table.RegisterCommand((TestCommand)1));
    }

    /// <summary>
    /// A MAV_CMD id is 16 bits. A named member of a wider or signed enum that does not fit is refused,
    /// not wrapped onto some other command's id.
    /// </summary>
    [Fact]
    public void RegisterCommand_FromEnum_RejectsValuesThatDoNotFitSixteenBits()
    {
        var table = new MavlinkMessageTable();

        Should.Throw<ArgumentOutOfRangeException>(() => table.RegisterCommand(WideTestCommand.NEGATIVE))
              .Message.ShouldContain("16 bits");
        Should.Throw<ArgumentOutOfRangeException>(() => table.RegisterCommand(WideTestCommand.TOO_WIDE))
              .Message.ShouldContain("16 bits");

        table.RegisterCommand(WideTestCommand.LARGEST).Added.ShouldBe(1);
        table.TryGetCommand(ushort.MaxValue, out var largest).ShouldBeTrue();
        largest.Name.ShouldBe(nameof(WideTestCommand.LARGEST));
        table.TryGetCommand(unchecked((ushort)70_000), out _).ShouldBeFalse("nothing was wrapped");
    }

    [Fact]
    public void RegisterMessage_Generic_UsesTheTypesOwnMetadata()
    {
        var table = new MavlinkMessageTable();

        table.RegisterMessage<SelfDescribedPing>().Added.ShouldBe(1);

        table.TryGet(SelfDescribedPing.MsgId, out var info).ShouldBeTrue();
        info.Name.ShouldBe(SelfDescribedPing.Name);
        info.CrcExtra.ShouldBe(SelfDescribedPing.CrcExtra);
        info.PayloadType.ShouldBe(typeof(SelfDescribedPing));
    }

    // ---- the process-wide registry, as the reader and writer use it -------------------------------

    [Fact]
    public void LateRegistration_AfterFirstUse_Resolves()
    {
        // The writer's per-type cache used to be computed once, so a type used before its dialect
        // registered stayed "unknown" for the life of the process.
        var payload = new LateMessage { a = 0xDEADBEEF, b = 7 };
        Span<byte> frame = stackalloc byte[MavlinkFrameWriter.MaxFrameLength];

        MavlinkFrameWriter.TryWrite(in payload, frame, 1, 1, 0, out _).ShouldBeFalse("not registered yet");

        MavlinkRegistry.RegisterMessage(LateMessage.Info, MavlinkConflictPolicy.KeepExisting);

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

        MavlinkRegistry.RegisterMessage<SelfDescribedPing>(MavlinkConflictPolicy.KeepExisting);

        MavlinkFrameReader.TryRead(frame[..written], null, DateTime.UtcNow, out var message, out _).ShouldBe(MavlinkFrameStatus.Ok);
        message.Sequence.ShouldBe((byte)9);
        message.Payload<SelfDescribedPing>().ShouldBe(payload);
    }

    [Fact]
    public void ManagedPayload_IsRejected()
    {
        MavlinkRegistry.RegisterMessage(ManagedMessage.Info, MavlinkConflictPolicy.KeepExisting);
        var payload = new ManagedMessage { id = 5 };
        byte[] frame = new byte[MavlinkFrameWriter.MaxFrameLength];

        // Registration is metadata only; the writer refuses to blit a struct that holds a reference.
        Should.Throw<NotSupportedException>(() => MavlinkFrameWriter.TryWrite(in payload, frame, 1, 1, 0, out _));
    }

    [Fact]
    public void TextField_RoundTrips_WithTrailingZerosTrimmed()
    {
        var sent = new mavlink_statustext_t { severity = MAV_SEVERITY.WARNING, text = "abc" };
        Span<byte> frame = stackalloc byte[MavlinkFrameWriter.MaxFrameLength];

        MavlinkFrameWriter.TryWrite(in sent, frame, 1, 1, 0, out int written).ShouldBeTrue();
        MavlinkFrameReader.TryRead(frame[..written], null, DateTime.UtcNow, out var message, out _).ShouldBe(MavlinkFrameStatus.Ok);

        message.WirePayloadLength.ShouldBe((byte)4, "1 byte of severity + 3 bytes of text, trailing zeros trimmed");
        var received = message.Payload<mavlink_statustext_t>();
        received.text.ShouldBe("abc");
        received.severity.ShouldBe(MAV_SEVERITY.WARNING);
        received.text_span[3].ShouldBe((byte)0);
    }
}
