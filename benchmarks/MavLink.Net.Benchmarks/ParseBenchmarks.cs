using BenchmarkDotNet.Attributes;
using MavLink.Net;
using System.Net;

namespace MavLink.Net.Benchmarks;

/// <summary>
/// The message shapes we measure across, chosen to show how cost scales with payload size.
/// </summary>
public enum FrameKind
{
    /// <summary>ATTITUDE, 28 byte payload.</summary>
    Attitude,

    /// <summary>ESTIMATOR_STATUS, 42 byte payload.</summary>
    EstimatorStatus,

    /// <summary>POSITION_TARGET_GLOBAL_INT, 51 byte payload.</summary>
    PositionTarget,
}

/// <summary>
/// Measures the span frame reader per frame.
/// </summary>
/// <remarks>
/// Measured at two levels: "frame only" stops at the header, "plus payload" materializes the typed
/// struct, so the cost of the payload reinterpret is visible separately from framing.
/// </remarks>
[MemoryDiagnoser]
public class ParseBenchmarks
{
    private static readonly IPAddress Sender = IPAddress.Loopback;

    private byte[] _frame = [];

    // Hoisted out of the measured path: it is not part of parsing, and BroadcastListener.Dispatch
    // takes the timestamp once per datagram, not once per frame. Left inline it cost ~20ns/op.
    private DateTime _now = DateTime.UtcNow;

    /// <summary>Gets or sets the message shape under test.</summary>
    [Params(FrameKind.Attitude, FrameKind.EstimatorStatus, FrameKind.PositionTarget)]
    public FrameKind Kind { get; set; }

    /// <summary>
    /// Builds a known-good frame with the package's own writer.
    /// </summary>
    [GlobalSetup]
    public void Setup()
    {
        _frame = Kind switch
        {
            FrameKind.Attitude => BenchParse.Encode(new mavlink_attitude_t
            {
                time_boot_ms = 123456, roll = 0.25f, pitch = -0.5f, yaw = 1.75f,
                rollspeed = 0.125f, pitchspeed = -0.0625f, yawspeed = 2.5f,
            }),
            FrameKind.EstimatorStatus => BenchParse.Encode(
                new mavlink_estimator_status_t { time_usec = 987654321, vel_ratio = 0.5f, pos_horiz_ratio = 0.25f }),
            _ => BenchParse.Encode(
                new mavlink_position_target_global_int_t { time_boot_ms = 4242, lat_int = 344944720, lon_int = -865160830, alt = 171.9f }),
        };

        _now = DateTime.UtcNow;
    }

    /// <summary>
    /// The span reader, stopping at the framed header.
    /// </summary>
    [Benchmark(Baseline = true, Description = "Span TryRead")]
    public uint Span_FrameOnly()
    {
        MavlinkFrameReader.TryRead(_frame, Sender, _now, out var message, out _);
        return message.MsgId;
    }

    /// <summary>
    /// The new reader plus the typed payload reinterpret.
    /// </summary>
    [Benchmark(Description = "Span TryRead + Payload<T>")]
    public float Span_WithPayload()
    {
        MavlinkFrameReader.TryRead(_frame, Sender, _now, out var message, out _);

        return Kind switch
        {
            FrameKind.Attitude => message.Payload<mavlink_attitude_t>().roll,
            FrameKind.EstimatorStatus => message.Payload<mavlink_estimator_status_t>().vel_ratio,
            _ => message.Payload<mavlink_position_target_global_int_t>().alt,
        };
    }
}
