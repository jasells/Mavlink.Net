using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using MavLink.Net;
using MavLink.Net.Dialects.Common;
using MavLink.Net.Dialects.Minimal;
using MavLink.Net.Dialects.Standard;

namespace UnitTests;

/// <summary>
/// Checks on the split-layout generated dialects built into core (minimal, standard, common). Driven
/// by the registry and reflection, so every message is covered without naming it. This is the seed of
/// the reusable <c>DialectConformance</c> helper planned for Phase 4.
/// </summary>
public sealed class GeneratedDialectTests
{
    private static readonly IMavlinkDialect[] BuiltIns =
        [MinimalDialect.Instance, StandardDialect.Instance, CommonDialect.Instance];

    public static TheoryData<string> DialectNames => new(BuiltIns.Select(d => d.Name));

    private static IMavlinkDialect Dialect(string name) => BuiltIns.Single(d => d.Name == name);

    private static bool ContainsReferences(Type type)
        => (bool)typeof(RuntimeHelpers)
            .GetMethod(nameof(RuntimeHelpers.IsReferenceOrContainsReferences))!
            .MakeGenericMethod(type)
            .Invoke(null, null)!;

    // ---- layout ----------------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(DialectNames))]
    public void EveryPayloadStruct_IsUnmanaged_AndExactlyItsWireLength(string dialect)
    {
        var failures = new List<string>();

        foreach (var message in Dialect(dialect).Messages)
        {
            var type = message.PayloadType;

            if (ContainsReferences(type))
            {
                failures.Add($"{type.Name} contains references");
            }

            int size = Marshal.SizeOf(type);
            if (size != message.PayloadLength)
            {
                failures.Add($"{type.Name} is {size} bytes, wire length {message.PayloadLength}");
            }

            if (message.MinPayloadLength <= 0 || message.MinPayloadLength > message.PayloadLength)
            {
                failures.Add($"{type.Name} min length {message.MinPayloadLength}, length {message.PayloadLength}");
            }
        }

        failures.ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(DialectNames))]
    public void EveryMessage_DescribesItself_ConsistentlyWithItsRegistration(string dialect)
    {
        foreach (var message in Dialect(dialect).Messages)
        {
            // MavlinkMessageInfo.Of<T>() reads the static IMavlinkMessage<T> members.
            var of = typeof(MavlinkMessageInfo).GetMethod(nameof(MavlinkMessageInfo.Of))!
                .MakeGenericMethod(message.PayloadType);
            var self = (MavlinkMessageInfo)of.Invoke(null, [dialect])!;

            self.IsSameMessageAs(message).ShouldBeTrue(message.Name);
            self.Dialect.ShouldBe(message.Dialect);
        }
    }

    // ---- accessors -------------------------------------------------------------------------------

    /// <summary>
    /// Every generated accessor -- array spans, text properties and their raw spans, checked enum views
    /// -- reads and writes exactly its own field. See <see cref="GeneratedAccessors"/>.
    /// </summary>
    [Theory]
    [MemberData(nameof(DialectNames))]
    public void EveryAccessor_ReadsAndWritesExactlyItsOwnField(string dialect)
    {
        var report = GeneratedAccessors.Check(Dialect(dialect));

        report.Failures.ShouldBeEmpty();
    }

    [Fact]
    public void AccessorCheck_CoversTheBuiltInDialects()
    {
        // Guards against the check above passing because it found nothing to check.
        BuiltIns.Sum(d => GeneratedAccessors.Check(d).Checked).ShouldBeGreaterThan(50);
    }

    // ---- registration ----------------------------------------------------------------------------

    [Fact]
    public void BuiltIns_AreRegistered_WithoutAnyCall()
    {
        MavlinkRegistry.Dialects.ShouldContain(MinimalDialect.Instance);
        MavlinkRegistry.Dialects.ShouldContain(StandardDialect.Instance);
        MavlinkRegistry.Dialects.ShouldContain(CommonDialect.Instance);
        MavlinkRegistry.Count.ShouldBeGreaterThanOrEqualTo(BuiltIns.Sum(d => d.Messages.Count));
    }

    [Theory]
    [MemberData(nameof(DialectNames))]
    public void RegisteringABuiltInAgain_IsANoOp(string dialect)
    {
        var table = MavlinkMessageTable.CreateWithBuiltIns();
        int version = table.Version;

        var result = table.RegisterDialect(Dialect(dialect));

        result.Added.ShouldBe(0);
        result.HasConflicts.ShouldBeFalse();
        table.Version.ShouldBe(version);
    }

    [Fact]
    public void GeneratedCode_DoesNotRegisterItself()
    {
        // Registration is explicit (call order is registration order), so no module initializer.
        var initializers = typeof(MinimalDialect).Assembly.GetTypes()
            .Where(t => t.Namespace?.StartsWith("MavLink.Net.Dialects.", StringComparison.Ordinal) == true)
            .SelectMany(t => t.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            .Where(m => m.IsDefined(typeof(ModuleInitializerAttribute)))
            .Select(m => $"{m.DeclaringType!.Name}.{m.Name}");

        initializers.ShouldBeEmpty();
    }

    // ---- split layout ----------------------------------------------------------------------------

    [Theory]
    [InlineData("minimal", "MavLink.Net.Dialects.Minimal")]
    [InlineData("standard", "MavLink.Net.Dialects.Standard")]
    [InlineData("common", "MavLink.Net.Dialects.Common")]
    public void EachDialect_LivesInItsOwnNamespace_AndListsOnlyItsOwnEntries(string dialect, string ns)
    {
        var d = Dialect(dialect);

        d.Namespace.ShouldBe(ns);
        d.Messages.ShouldNotBeEmpty();
        d.Messages.ShouldAllBe(m => m.Dialect == dialect && m.PayloadType.Namespace == ns);
        d.Commands.ShouldAllBe(c => c.Dialect == dialect);
    }

    [Fact]
    public void Includes_AreNotRepeated_InTheIncludingDialect()
    {
        var ids = BuiltIns.SelectMany(d => d.Messages).Select(m => m.MsgId).ToList();
        ids.Count.ShouldBe(ids.Distinct().Count());

        MinimalDialect.Instance.Messages.ShouldHaveSingleItem().Name.ShouldBe("HEARTBEAT");
        CommonDialect.Instance.Messages.ShouldNotContain(m => m.Name == "HEARTBEAT");
    }

    // ---- text fields -----------------------------------------------------------------------------

    [Fact]
    public void TextField_FullLength_HasNoTerminator_AndRoundTrips()
    {
        var p = new mavlink_param_value_t { param_id = "SIXTEEN_CHARS_ID" };

        p.param_id.ShouldBe("SIXTEEN_CHARS_ID");
        p.param_id_span.Length.ShouldBe(16);
        p.param_id_span[15].ShouldBe((byte)'D');
    }

    [Fact]
    public void TextField_Shorter_IsNulPadded()
    {
        var p = new mavlink_param_value_t { param_id = "SR0" };

        p.param_id_span[..4].ToArray().ShouldBe(new byte[] { (byte)'S', (byte)'R', (byte)'0', 0 });
        p.param_id_span[3..].ToArray().ShouldAllBe(b => b == 0);
    }

    [Fact]
    public void TextField_TooLong_IsTruncated_AtACharacterBoundary()
    {
        var p = new mavlink_param_value_t { param_id = "SEVENTEEN_CHARS_X" };
        p.param_id.ShouldBe("SEVENTEEN_CHARS_");

        // 15 ASCII bytes, then a 2-byte UTF-8 character that does not fit in the last byte.
        var s = new mavlink_param_value_t { param_id = new string('a', 15) + "é" };
        s.param_id.ShouldBe(new string('a', 15));
        s.param_id_span[15].ShouldBe((byte)0);
    }

    [Fact]
    public void TextField_SetNull_Clears()
    {
        var p = new mavlink_param_value_t { param_id = "SOMETHING" };

        p.param_id = null!;

        p.param_id.ShouldBe(string.Empty);
        p.param_id_span.ToArray().ShouldAllBe(b => b == 0);
    }

    [Fact]
    public void NumericArray_IsASpanOverTheStruct()
    {
        var hil = new mavlink_hil_actuator_controls_t();

        hil.controls.Length.ShouldBe(16);
        hil.controls[3] = 0.5f;

        hil.controls[3].ShouldBe(0.5f);
        hil.controls.ToArray().Count(c => c != 0).ShouldBe(1);
    }

    // ---- typed enums -----------------------------------------------------------------------------

    [Fact]
    public void EnumFields_AreTyped()
    {
        typeof(mavlink_heartbeat_t).GetField(nameof(mavlink_heartbeat_t.type))!.FieldType.ShouldBe(typeof(MAV_TYPE));
        typeof(mavlink_command_long_t).GetField(nameof(mavlink_command_long_t.command))!.FieldType.ShouldBe(typeof(MAV_CMD));
        typeof(mavlink_statustext_t).GetField(nameof(mavlink_statustext_t.severity))!.FieldType.ShouldBe(typeof(MAV_SEVERITY));
    }

    [Fact]
    public void EnumUnderlyingTypes_AreTheWidestFieldWidth_InTheDefiningFilesClosure()
    {
        // Common defines it and uses it in uint16_t and uint32_t fields.
        Enum.GetUnderlyingType(typeof(GIMBAL_DEVICE_CAP_FLAGS)).ShouldBe(typeof(uint));
        Enum.GetUnderlyingType(typeof(MAV_CMD)).ShouldBe(typeof(ushort));

        // Standard defines MAV_BOOL but no standard message uses it, so it gets the default width.
        // Uses in common (which includes standard) don't count: otherwise a package generating only
        // common could assume a width the separately generated standard type doesn't have -- the bug
        // that laid ardupilotmega's MOUNT_CONFIGURE out as 9 bytes for a 6-byte payload.
        Enum.GetUnderlyingType(typeof(MAV_BOOL)).ShouldBe(typeof(int));
    }

    [Fact]
    public void FieldNarrowerThanItsEnum_KeepsItsWireType_WithATypedAccessor()
    {
        // LANDING_TARGET.position_valid: uint8_t on the wire, enum MAV_BOOL (int).
        var type = typeof(mavlink_landing_target_t);
        type.GetField(nameof(mavlink_landing_target_t.position_valid))!.FieldType.ShouldBe(typeof(byte));
        type.GetProperty(nameof(mavlink_landing_target_t.position_valid_enum))!.PropertyType.ShouldBe(typeof(MAV_BOOL));

        var home = new mavlink_landing_target_t { position_valid_enum = MAV_BOOL.TRUE };
        home.position_valid.ShouldBe((byte)MAV_BOOL.TRUE);
        Should.Throw<OverflowException>(() => home.position_valid_enum = (MAV_BOOL)300);
    }

    [Fact]
    public void NarrowerEnumField_HasACheckedAccessor()
    {
        var info = new mavlink_gimbal_device_information_t
        {
            cap_flags_enum = GIMBAL_DEVICE_CAP_FLAGS.HAS_NEUTRAL,
        };

        info.cap_flags.ShouldBe((ushort)GIMBAL_DEVICE_CAP_FLAGS.HAS_NEUTRAL);
        info.cap_flags_enum.ShouldBe(GIMBAL_DEVICE_CAP_FLAGS.HAS_NEUTRAL);

        Should.Throw<OverflowException>(() => info.cap_flags_enum = (GIMBAL_DEVICE_CAP_FLAGS)0x10000);
    }

    [Fact]
    public void BitmaskEnums_AreFlags()
    {
        typeof(MAV_MODE_FLAG).IsDefined(typeof(FlagsAttribute)).ShouldBeTrue();
        typeof(MAV_TYPE).IsDefined(typeof(FlagsAttribute)).ShouldBeFalse();
    }

    [Fact]
    public void Descriptions_AndUnits_AreAttributes()
    {
        var alt = typeof(mavlink_global_position_int_t).GetField(nameof(mavlink_global_position_int_t.alt))!;

        alt.GetCustomAttribute<MavlinkUnitsAttribute>()!.Unit.ShouldBe("mm");
        alt.GetCustomAttribute<MavlinkDescriptionAttribute>()!.Text.ShouldNotBeNullOrEmpty();
    }
}
