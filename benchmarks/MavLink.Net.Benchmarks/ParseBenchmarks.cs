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
/// Compares the legacy stream/byte[] parser against the new span frame reader.
/// </summary>
/// <remarks>
/// Measured at two matched levels, because the two APIs do not naturally do the same work:
/// "frame only" stops at the header, "plus payload" materializes the typed struct. Comparing only
/// the first level would credit the span reader for decoding it has not done yet.
/// </remarks>
[MemoryDiagnoser]
public class ParseBenchmarks
{
    private static readonly IPAddress Sender = IPAddress.Loopback;

    private byte[] _frame = [];
    private MAVLink.MavlinkParse _parser = new();
    private MemoryStream _reusedStream = new();

    // Hoisted out of the measured path: it is not part of parsing, and BroadcastListener.Dispatch
    // takes the timestamp once per datagram, not once per frame. Left inline it cost ~20ns/op.
    private DateTime _now = DateTime.UtcNow;

    /// <summary>Gets or sets the message shape under test.</summary>
    [Params(FrameKind.Attitude, FrameKind.EstimatorStatus, FrameKind.PositionTarget)]
    public FrameKind Kind { get; set; }

    /// <summary>
    /// Builds a known-good frame with the package's own generator.
    /// </summary>
    [GlobalSetup]
    public void Setup()
    {
        _parser = new MAVLink.MavlinkParse();

        (MAVLink.MAVLINK_MSG_ID id, object payload) = Kind switch
        {
            FrameKind.Attitude => (MAVLink.MAVLINK_MSG_ID.ATTITUDE,
                (object)new MAVLink.mavlink_attitude_t
                {
                    time_boot_ms = 123456, roll = 0.25f, pitch = -0.5f, yaw = 1.75f,
                    rollspeed = 0.125f, pitchspeed = -0.0625f, yawspeed = 2.5f,
                }),
            FrameKind.EstimatorStatus => (MAVLink.MAVLINK_MSG_ID.ESTIMATOR_STATUS,
                new MAVLink.mavlink_estimator_status_t { time_usec = 987654321, vel_ratio = 0.5f, pos_horiz_ratio = 0.25f }),
            _ => (MAVLink.MAVLINK_MSG_ID.POSITION_TARGET_GLOBAL_INT,
                new MAVLink.mavlink_position_target_global_int_t { time_boot_ms = 4242, lat_int = 344944720, lon_int = -865160830, alt = 171.9f }),
        };

        _frame = new MAVLink.MavlinkParse().GenerateMAVLinkPacket20(id, payload, false, 1, 1, 7);
        _reusedStream = new MemoryStream(_frame, writable: false);
        _now = DateTime.UtcNow;
    }

    /// <summary>
    /// The legacy path as it is actually used: a fresh stream wrapper per datagram.
    /// </summary>
    [Benchmark(Baseline = true, Description = "Legacy ReadPacket (new MemoryStream)")]
    public uint Legacy_NewStream()
    {
        using var ms = new MemoryStream(_frame, writable: false);
        return _parser.ReadPacket(ms)!.msgid;
    }

    /// <summary>
    /// The legacy parser with the stream allocation factored out, to separate wrapper cost from
    /// parsing cost.
    /// </summary>
    [Benchmark(Description = "Legacy ReadPacket (reused stream)")]
    public uint Legacy_ReusedStream()
    {
        _reusedStream.Position = 0;
        return _parser.ReadPacket(_reusedStream)!.msgid;
    }

    /// <summary>
    /// The legacy path all the way to a typed payload struct.
    /// </summary>
    [Benchmark(Description = "Legacy ReadPacket + ToStructure")]
    public object Legacy_WithPayload()
    {
        using var ms = new MemoryStream(_frame, writable: false);
        var message = _parser.ReadPacket(ms)!;
        return message.data;
    }

    /// <summary>
    /// The new reader, stopping at the framed header.
    /// </summary>
    [Benchmark(Description = "Span TryRead")]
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
            FrameKind.Attitude => message.Payload<MAVLink.mavlink_attitude_t>().roll,
            FrameKind.EstimatorStatus => message.Payload<MAVLink.mavlink_estimator_status_t>().vel_ratio,
            _ => message.Payload<MAVLink.mavlink_position_target_global_int_t>().alt,
        };
    }
}
