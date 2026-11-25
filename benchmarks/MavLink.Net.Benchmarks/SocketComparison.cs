using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace MavLink.Net.Benchmarks;

/// <summary>
/// The result of one loopback run.
/// </summary>
/// <param name="Name"> Which configuration was measured. </param>
/// <param name="Includes"> The cost components this configuration exercises. </param>
/// <param name="Sent"> Datagrams handed to the sending socket. </param>
/// <param name="Received"> Datagrams the listener took off the socket. </param>
/// <param name="Decoded"> Messages decoded, or null where the configuration does not parse. </param>
/// <param name="Elapsed"> Wall time from first send to quiescence. </param>
/// <param name="AllocatedBytes"> Process allocation delta over the run. </param>
/// <param name="Gen0"> Gen0 collections over the run. </param>
/// <param name="Gen1"> Gen1 collections over the run. </param>
/// <param name="SocketErrors"> Exceptions the listener raised. </param>
internal readonly record struct RunResult(
    string Name,
    string Includes,
    int Sent,
    int Received,
    int? Decoded,
    TimeSpan Elapsed,
    long AllocatedBytes,
    int Gen0,
    int Gen1,
    int SocketErrors)
{
    /// <summary>Gets bytes allocated per datagram received.</summary>
    public double AllocPerDatagram => Received == 0 ? 0 : (double)AllocatedBytes / Received;
}

/// <summary>
/// Varies receive loop and parser independently over UDP loopback, then attributes the allocation
/// cost to each component.
/// </summary>
/// <remarks>
/// A synthetic sender is used rather than live SITL so runs are reproducible and need neither WSL nor
/// the firewall rule. Each configuration binds its own port so a lingering socket from the previous
/// run cannot deliver into the next one.
/// </remarks>
internal static class SocketComparison
{
    private const int BasePort = 20777;
    private static readonly TimeSpan QuiescenceWindow = TimeSpan.FromMilliseconds(750);
    private static readonly TimeSpan RunTimeout = TimeSpan.FromSeconds(30);

    // Row names are referenced by the attribution maths, so they live in one place.
    private const string Floor = "pooled + span (replica)";
    private const string ByteArrayOnly = "byte[] loop, no parse";
    private const string ByteArraySpan = "byte[] + span parse";
    private const string PooledLegacy = "pooled + legacy parse";
    private const string ByteArrayLegacy = "byte[] + legacy parse";
    private const string Real = "BroadcastListener (real)";

    /// <summary>Display order: cheapest first, so the deltas read top to bottom.</summary>
    private static readonly string[] DisplayOrder =
        [Floor, ByteArrayOnly, ByteArraySpan, PooledLegacy, ByteArrayLegacy, Real];

    /// <summary>
    /// Runs every configuration and prints the comparison.
    /// </summary>
    /// <param name="datagramCount"> How many datagrams to send per run. </param>
    public static void Run(int datagramCount)
    {
        byte[][] frames = BuildFrames();

        Console.WriteLine($"Sending {datagramCount:N0} datagrams per run to 127.0.0.1 " +
                          $"({frames.Length} distinct frames, {frames.Min(f => f.Length)}-{frames.Max(f => f.Length)} bytes).");
        Console.WriteLine();

        (string Name, string Includes, Func<int, Action, IBenchListener> Factory)[] configs =
        [
            (ByteArrayOnly,   "socket, byte[]",         (p, cb) => new ByteArrayLoopListener(p, ParseMode.None, cb)),
            (ByteArrayLegacy, "socket, byte[], legacy", (p, cb) => new ByteArrayLoopListener(p, ParseMode.Legacy, cb)),
            (ByteArraySpan,   "socket, byte[], span",   (p, cb) => new ByteArrayLoopListener(p, ParseMode.Span, cb)),
            (PooledLegacy,    "socket, legacy",         (p, cb) => new PooledLoopListener(p, ParseMode.Legacy, cb)),
            (Floor,           "socket, span",           (p, cb) => new PooledLoopListener(p, ParseMode.Span, cb)),
            (Real,            "socket, span, Rx",       (p, cb) => new RealListenerAdapter(p, cb)),
        ];

        var results = new List<RunResult>();

        for (int i = 0; i < configs.Length; i++)
        {
            results.Add(Measure(configs[i].Name, configs[i].Includes, configs[i].Factory,
                                BasePort + i, frames, datagramCount));
        }

        Print(results);
    }

    /// <summary>
    /// Builds a representative mix of real MAVLink frames.
    /// </summary>
    private static byte[][] BuildFrames()
    {
        var parser = new MAVLink.MavlinkParse();
        var frames = new List<byte[]>();

        // Every field is set deliberately: MAVLink 2 truncates trailing zero bytes, so a
        // partially-filled struct produces unrealistically tiny frames.
        for (int seq = 0; seq < 8; seq++)
        {
            frames.Add(parser.GenerateMAVLinkPacket20(
                MAVLink.MAVLINK_MSG_ID.ATTITUDE,
                new MAVLink.mavlink_attitude_t
                {
                    time_boot_ms = (uint)(1000 + seq), roll = 0.1f + seq, pitch = 0.2f + seq, yaw = 0.3f + seq,
                    rollspeed = 0.4f + seq, pitchspeed = 0.5f + seq, yawspeed = 0.6f + seq,
                },
                false, 1, 1, seq));

            frames.Add(parser.GenerateMAVLinkPacket20(
                MAVLink.MAVLINK_MSG_ID.POSITION_TARGET_GLOBAL_INT,
                new MAVLink.mavlink_position_target_global_int_t
                {
                    time_boot_ms = (uint)(2000 + seq), lat_int = 344944720, lon_int = -865160830,
                    alt = 171.9f + seq, vx = 1.1f, vy = 2.2f, vz = 3.3f,
                    afx = 4.4f, afy = 5.5f, afz = 6.6f, yaw = 1.57f, yaw_rate = 0.25f,
                    type_mask = 0x0FFF, coordinate_frame = 6,
                },
                false, 1, 1, seq));
        }

        return [.. frames];
    }

    /// <summary>
    /// Measures one configuration.
    /// </summary>
    private static RunResult Measure(
        string name, string includes, Func<int, Action, IBenchListener> factory,
        int port, byte[][] frames, int datagramCount)
    {
        long lastTick = 0;

        using var listener = factory(port, () => Volatile.Write(ref lastTick, Stopwatch.GetTimestamp()));

        using var sender = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        sender.Connect(new IPEndPoint(IPAddress.Loopback, port));

        // Warm up: let the loop reach steady state and the JIT settle.
        for (int i = 0; i < 256; i++)
        {
            sender.Send(frames[i % frames.Length]);
        }

        Thread.Sleep(250);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        // Discard warmup counts so the numbers describe the measured burst only.
        listener.ResetCounters();

        long startAlloc = GC.GetTotalAllocatedBytes(precise: true);
        int startGen0 = GC.CollectionCount(0);
        int startGen1 = GC.CollectionCount(1);

        var stopwatch = Stopwatch.StartNew();
        Volatile.Write(ref lastTick, Stopwatch.GetTimestamp());

        for (int i = 0; i < datagramCount; i++)
        {
            sender.Send(frames[i % frames.Length]);
        }

        while (stopwatch.Elapsed < RunTimeout &&
               Stopwatch.GetElapsedTime(Volatile.Read(ref lastTick)) <= QuiescenceWindow)
        {
            Thread.Sleep(25);
        }

        stopwatch.Stop();

        long allocated = GC.GetTotalAllocatedBytes(precise: true) - startAlloc;
        int gen0 = GC.CollectionCount(0) - startGen0;
        int gen1 = GC.CollectionCount(1) - startGen1;

        // Decoded counts on the real listener arrive via the parser scheduler; let it drain.
        Thread.Sleep(500);

        return new RunResult(name, includes, datagramCount, listener.Received, listener.Decoded,
                             stopwatch.Elapsed - QuiescenceWindow, allocated, gen0, gen1, listener.Errors);
    }

    /// <summary>
    /// Prints the measurements, then attributes the allocation cost to each component.
    /// </summary>
    private static void Print(List<RunResult> results)
    {
        var byName = results.ToDictionary(r => r.Name);

        PrintMeasured(results, byName);

        // The attribution only holds if the components are independent. Bail rather than print
        // arithmetic we cannot stand behind.
        if (!byName.ContainsKey(Floor) || !byName.ContainsKey(ByteArraySpan) ||
            !byName.ContainsKey(PooledLegacy) || !byName.ContainsKey(Real))
        {
            return;
        }

        double floor = byName[Floor].AllocPerDatagram;
        double byteArray = byName[ByteArraySpan].AllocPerDatagram - floor;
        double legacy = byName[PooledLegacy].AllocPerDatagram - floor;
        double rx = byName[Real].AllocPerDatagram - floor;

        PrintAttribution(floor, byteArray, legacy, rx);
        PrintCrossCheck(byName, floor, byteArray, legacy);
        PrintAdditive(floor, legacy, rx, byName[Real].AllocPerDatagram);
    }

    private static void PrintMeasured(List<RunResult> results, Dictionary<string, RunResult> byName)
    {
        Console.WriteLine("MEASURED");
        Console.WriteLine($"  {"configuration",-26} {"includes",-24} {"recv",9} {"dropped",17} " +
                          $"{"decoded",9} {"recv/sec*",11} {"alloc/dgram",13} {"gen0",6} {"gen1",6}");

        foreach (string name in DisplayOrder)
        {
            if (!byName.TryGetValue(name, out var r))
            {
                continue;
            }

            int dropped = r.Sent - r.Received;
            double dropPct = r.Sent == 0 ? 0 : 100.0 * dropped / r.Sent;
            double perSec = r.Elapsed.TotalSeconds <= 0 ? 0 : r.Received / r.Elapsed.TotalSeconds;
            string decoded = r.Decoded is { } d ? d.ToString("N0") : "n/a";

            Console.WriteLine($"  {r.Name,-26} {r.Includes,-24} {r.Received,9:N0} {dropped,8:N0} ({dropPct,4:F1}%) " +
                              $"{decoded,9} {perSec,11:N0} {r.AllocPerDatagram,13:F1} {r.Gen0,6} {r.Gen1,6}");
        }

        bool anyDropped = results.Any(r => r.Sent - r.Received > 0);

        Console.WriteLine();
        Console.WriteLine(anyDropped
            ? "  * some drops occurred; treat recv/sec as receive-limited for those rows."
            : "  * no configuration dropped, so every receiver kept up with the sender. This column");
        if (!anyDropped)
        {
            Console.WriteLine("    reflects send rate, not receive capacity - allocation is what this run discriminates.");
        }

        Console.WriteLine();
    }

    private static void PrintAttribution(double floor, double byteArray, double legacy, double rx)
    {
        Console.WriteLine("COST ATTRIBUTION (bytes per datagram, derived from the rows above)");
        Console.WriteLine($"  socket machinery + span parse .....  {floor,7:F1}   floor; span parse itself is free");
        Console.WriteLine($"  byte[] per datagram ...............  {byteArray,7:+0.0;-0.0}   [{ByteArraySpan}] - [{Floor}]");
        Console.WriteLine($"  legacy parser .....................  {legacy,7:+0.0;-0.0}   [{PooledLegacy}] - [{Floor}]");
        Console.WriteLine($"  Rx publishing .....................  {rx,7:+0.0;-0.0}   [{Real}] - [{Floor}]");
        Console.WriteLine();
    }

    private static void PrintCrossCheck(
        Dictionary<string, RunResult> byName, double floor, double byteArray, double legacy)
    {
        Console.WriteLine("CROSS-CHECK (does the model predict the rows it was NOT derived from?)");

        // Only rows excluded from the derivation above are genuine predictions.
        CheckRow(byName, ByteArrayOnly, floor + byteArray, $"{floor:F1} + {byteArray:F1}");
        CheckRow(byName, ByteArrayLegacy, floor + byteArray + legacy, $"{floor:F1} + {byteArray:F1} + {legacy:F1}");

        Console.WriteLine();
    }

    private static void CheckRow(
        Dictionary<string, RunResult> byName, string name, double predicted, string workings)
    {
        if (!byName.TryGetValue(name, out var r))
        {
            return;
        }

        double measured = r.AllocPerDatagram;
        double errorPct = measured == 0 ? 0 : 100.0 * Math.Abs(predicted - measured) / measured;

        // Beyond ~2% the components are not independent and the attribution is wrong.
        string verdict = errorPct <= 2.0 ? "ok" : $"MISMATCH ({errorPct:F1}% off)";

        Console.WriteLine($"  {name,-26} {workings,-26} = {predicted,7:F1}  vs measured {measured,7:F1}   {verdict}");
    }

    private static void PrintAdditive(double floor, double legacy, double rx, double realMeasured)
    {
        double hypothetical = floor + legacy + rx;
        double savedPct = hypothetical == 0 ? 0 : 100.0 * legacy / hypothetical;

        Console.WriteLine("ADDITIVE, NOT OFFSETTING");
        Console.WriteLine($"  legacy parser in today's pipeline would cost  " +
                          $"{floor:F1} + {legacy:F1} + {rx:F1} = {hypothetical,7:F1} B/datagram");
        Console.WriteLine($"  today's pipeline actually costs               " +
                          $"{floor:F1} + {rx:F1}{new string(' ', 8)} = {realMeasured,7:F1} B/datagram");
        Console.WriteLine($"  the span rewrite saved {legacy:F1} B/datagram ({savedPct:F0}%); " +
                          $"Rx publishing is unchanged by it.");
        Console.WriteLine();
    }
}
