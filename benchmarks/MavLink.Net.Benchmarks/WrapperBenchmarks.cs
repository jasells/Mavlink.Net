using BenchmarkDotNet.Attributes;
using MavLink.Net;
using System.Net;
using System.Runtime.CompilerServices;

namespace MavLink.Net.Benchmarks;

/// <summary>
/// Prices the three candidate shapes of the typed message wrapper against each other.
/// </summary>
/// <remarks>
/// <para>
/// The cost under test is <em>copying</em>, not decoding: the wrapper embeds a whole
/// <see cref="MavlinkMessageFrame"/> by value (a 255 byte inline payload buffer plus the header), and that
/// is copied at every hop of the Rx pipeline. A loop that constructs a wrapper and reads
/// <c>Payload</c> once gets inlined and scalar-replaced into nothing and shows no difference between
/// any of the three, so the pipeline case passes the wrapper across <c>NoInlining</c> boundaries --
/// which is what the JIT faces across a delegate call in <see cref="BroadcastListener"/>.
/// </para>
/// <para>
/// Two payload sizes, because the cache field grows with <c>sizeof(T)</c> while the frame it is
/// attached to does not.
/// </para>
/// </remarks>
/// <typeparam name="T"> The generated Pack=1 payload struct. </typeparam>
[MemoryDiagnoser]
[GenericTypeArguments(typeof(MAVLink.mavlink_attitude_t))]
[GenericTypeArguments(typeof(MAVLink.mavlink_position_target_global_int_t))]
public class WrapperBenchmarks<T>
    where T : unmanaged
{
    private MavlinkMessageFrame _frame;

    /// <summary>
    /// Builds a known-good frame with the package's own generator and decodes it once, so the
    /// benchmarks measure the wrapper and nothing upstream of it.
    /// </summary>
    [GlobalSetup]
    public void Setup()
    {
        (MAVLink.MAVLINK_MSG_ID id, object payload) = typeof(T) == typeof(MAVLink.mavlink_attitude_t)
            ? (MAVLink.MAVLINK_MSG_ID.ATTITUDE,
                (object)new MAVLink.mavlink_attitude_t
                {
                    time_boot_ms = 123456, roll = 0.25f, pitch = -0.5f, yaw = 1.75f,
                    rollspeed = 0.125f, pitchspeed = -0.0625f, yawspeed = 2.5f,
                })
            : (MAVLink.MAVLINK_MSG_ID.POSITION_TARGET_GLOBAL_INT,
                new MAVLink.mavlink_position_target_global_int_t
                {
                    time_boot_ms = 4242, lat_int = 344944720, lon_int = -865160830, alt = 171.9f,
                });

        byte[] bytes = new MAVLink.MavlinkParse().GenerateMAVLinkPacket20(id, payload, false, 1, 1, 7);
        MavlinkFrameReader.TryRead(bytes, IPAddress.Loopback, DateTime.UtcNow, out _frame, out _);
    }

    // --- one read: the common case, one subscriber touching Payload once -------------------------

    /// <summary>Wrap and read the payload once, readonly struct.</summary>
    [Benchmark(Baseline = true, Description = "readonly struct | read 1")]
    public float Readonly_Read1() => Reduce(new MsgReadonly<T>(_frame).Payload);

    /// <summary>Wrap and read the payload once, caching struct.</summary>
    [Benchmark(Description = "cached struct   | read 1")]
    public float Cached_Read1() => Reduce(new MsgCached<T>(_frame).Payload);

    /// <summary>Wrap and read the payload once, class.</summary>
    [Benchmark(Description = "class           | read 1")]
    public float Class_Read1() => Reduce(new MsgClass<T>(_frame).Payload);

    // --- three reads off one local: the only case memoization can win ----------------------------

    /// <summary>Wrap and read the payload three times, readonly struct.</summary>
    [Benchmark(Description = "readonly struct | read 3")]
    public float Readonly_Read3()
    {
        var m = new MsgReadonly<T>(_frame);
        return Reduce(m.Payload) + Reduce(m.Payload) + Reduce(m.Payload);
    }

    /// <summary>Wrap and read the payload three times, caching struct.</summary>
    [Benchmark(Description = "cached struct   | read 3")]
    public float Cached_Read3()
    {
        var m = new MsgCached<T>(_frame);
        return Reduce(m.Payload) + Reduce(m.Payload) + Reduce(m.Payload);
    }

    /// <summary>Wrap and read the payload three times, class.</summary>
    [Benchmark(Description = "class           | read 3")]
    public float Class_Read3()
    {
        var m = new MsgClass<T>(_frame);
        return Reduce(m.Payload) + Reduce(m.Payload) + Reduce(m.Payload);
    }

    // --- three pipeline hops then one read: what BroadcastListener actually does ------------------

    /// <summary>Wrap, pass through three call boundaries, then read, readonly struct.</summary>
    [Benchmark(Description = "readonly struct | 3 hops")]
    public float Readonly_Hops() => RoA(new MsgReadonly<T>(_frame));

    /// <summary>Wrap, pass through three call boundaries, then read, caching struct.</summary>
    [Benchmark(Description = "cached struct   | 3 hops")]
    public float Cached_Hops() => CaA(new MsgCached<T>(_frame));

    /// <summary>Wrap, pass through three call boundaries, then read, class.</summary>
    [Benchmark(Description = "class           | 3 hops")]
    public float Class_Hops() => ClA(new MsgClass<T>(_frame));

    // --- defensive copy: reaching the wrapper through an `in` parameter --------------------------

    /// <summary>Read the message id through an <c>in</c> parameter, readonly struct.</summary>
    [Benchmark(Description = "readonly struct | in param")]
    public uint Readonly_In() => RoIn(new MsgReadonly<T>(_frame));

    /// <summary>Read the message id through an <c>in</c> parameter, caching struct.</summary>
    [Benchmark(Description = "cached struct   | in param")]
    public uint Cached_In() => CaIn(new MsgCached<T>(_frame));

    // --- plumbing --------------------------------------------------------------------------------

    // NoInlining so the payload read cannot be folded away, and so each hop is a real copy of the
    // wrapper rather than something the JIT can keep in registers.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static float Reduce(T value) => Unsafe.As<T, float>(ref value);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static float RoA(MsgReadonly<T> m) => RoB(m);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static float RoB(MsgReadonly<T> m) => RoC(m);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static float RoC(MsgReadonly<T> m) => Reduce(m.Payload);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static float CaA(MsgCached<T> m) => CaB(m);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static float CaB(MsgCached<T> m) => CaC(m);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static float CaC(MsgCached<T> m) => Reduce(m.Payload);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static float ClA(MsgClass<T> m) => ClB(m);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static float ClB(MsgClass<T> m) => ClC(m);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static float ClC(MsgClass<T> m) => Reduce(m.Payload);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static uint RoIn(in MsgReadonly<T> m) => m.MsgId;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static uint CaIn(in MsgCached<T> m) => m.MsgId;
}
