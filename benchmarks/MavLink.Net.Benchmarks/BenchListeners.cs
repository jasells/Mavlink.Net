using MavLink.Net;
using System.Buffers;
using System.Net;
using System.Net.Sockets;

namespace MavLink.Net.Benchmarks;

/// <summary>
/// Which parser a benchmark listener runs over each datagram.
/// </summary>
internal enum ParseMode
{
    /// <summary>Deliver raw bytes only; do not parse.</summary>
    None,

    /// <summary>MemoryStream + MAVLink.MavlinkParse.ReadPacket.</summary>
    Legacy,

    /// <summary>MavlinkFrameReader.TryRead over the span.</summary>
    Span,
}

/// <summary>
/// The shape the harness measures, so loop and parser can be varied independently.
/// </summary>
internal interface IBenchListener : IDisposable
{
    /// <summary>Gets datagrams taken off the socket.</summary>
    int Received { get; }

    /// <summary>Gets messages decoded, or null when the configuration does not parse.</summary>
    int? Decoded { get; }

    /// <summary>Gets socket errors observed.</summary>
    int Errors { get; }

    /// <summary>Discards counts accumulated during warmup.</summary>
    void ResetCounters();
}

/// <summary>
/// Parsing helpers shared by the listener variants so both loops run identical parser code.
/// </summary>
internal static class BenchParse
{
    /// <summary>
    /// Walks every MAVLink frame in a datagram with the span reader.
    /// </summary>
    /// <returns> How many frames decoded cleanly. </returns>
    public static int Span(ReadOnlySpan<byte> datagram, IPAddress? source, DateTime receivedUtc)
    {
        int decoded = 0;
        var remaining = datagram;

        while (!remaining.IsEmpty)
        {
            var status = MavlinkFrameReader.TryRead(remaining, source, receivedUtc, out _, out int consumed);

            if (status == MavlinkFrameStatus.Incomplete)
            {
                break;
            }

            if (status == MavlinkFrameStatus.Ok)
            {
                decoded++;
            }

            remaining = remaining[consumed..];
        }

        return decoded;
    }

    /// <summary>
    /// Parses a datagram with the legacy stream parser.
    /// </summary>
    /// <remarks>
    /// The stream wraps the existing array in place rather than copying, so this measures the legacy
    /// parser rather than an avoidable extra allocation.
    /// </remarks>
    /// <returns> 1 when a packet was read, otherwise 0. </returns>
    public static int Legacy(byte[] buffer, int length, MAVLink.MavlinkParse parser)
    {
        using var stream = new MemoryStream(buffer, 0, length, writable: false);
        return parser.ReadPacket(stream) is null ? 0 : 1;
    }

    /// <summary>
    /// Creates a listening UDP socket configured the same way for every variant.
    /// </summary>
    public static Socket CreateSocket(int port)
    {
        var sock = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        sock.ExclusiveAddressUse = false;
        sock.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        sock.Bind(new IPEndPoint(IPAddress.Any, port));
        return sock;
    }
}

/// <summary>
/// The legacy receive style done correctly: one datagram per read, and a fresh byte[] per datagram.
/// </summary>
/// <remarks>
/// The per-datagram allocation is deliberate — it was the old pipeline's contract
/// (<c>Tuple&lt;byte[], IPAddress&gt;</c>) and is the thing being measured. The defects of the
/// original (a shrinking read size that threw WSAEMSGSIZE, and an <c>Available &gt;= 255</c> gate
/// that stranded the tail) are not reproduced: those were bugs, not design.
/// </remarks>
internal sealed class ByteArrayLoopListener : IBenchListener
{
    private readonly Socket _sock;
    private readonly ParseMode _mode;
    private readonly Action _onDatagram;
    private readonly CancellationTokenSource _canceller = new();
    private readonly MAVLink.MavlinkParse _parser = new();
    private int _received;
    private int _decoded;
    private int _errors;

    /// <summary>
    /// Initializes a new instance of the <see cref="ByteArrayLoopListener"/> class.
    /// </summary>
    public ByteArrayLoopListener(int port, ParseMode mode, Action onDatagram)
    {
        _mode = mode;
        _onDatagram = onDatagram;
        _sock = BenchParse.CreateSocket(port);

        Task.Run(() => Loop(_canceller.Token));
    }

    /// <inheritdoc/>
    public int Received => Volatile.Read(ref _received);

    /// <inheritdoc/>
    public int? Decoded => _mode == ParseMode.None ? null : Volatile.Read(ref _decoded);

    /// <inheritdoc/>
    public int Errors => Volatile.Read(ref _errors);

    /// <inheritdoc/>
    public void ResetCounters()
    {
        Interlocked.Exchange(ref _received, 0);
        Interlocked.Exchange(ref _decoded, 0);
        Interlocked.Exchange(ref _errors, 0);
    }

    private void Loop(CancellationToken token)
    {
        // Sized to the protocol maximum so a read can never fail for being too small.
        var buffer = new byte[BroadcastListener.MaxDatagramLength];
        EndPoint sender = new IPEndPoint(IPAddress.Any, 0);

        while (!token.IsCancellationRequested)
        {
            int length;

            try
            {
                length = _sock.ReceiveFrom(buffer, 0, buffer.Length, SocketFlags.None, ref sender);
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            catch (SocketException ex) when (ex.SocketErrorCode is SocketError.Interrupted or SocketError.OperationAborted)
            {
                return;
            }
            catch (SocketException)
            {
                Interlocked.Increment(ref _errors);
                continue;
            }

            // The legacy contract: hand downstream its own array.
            byte[] datagram = buffer.AsSpan(0, length).ToArray();

            Interlocked.Increment(ref _received);
            _onDatagram();

            int decoded = _mode switch
            {
                ParseMode.Legacy => BenchParse.Legacy(datagram, datagram.Length, _parser),
                ParseMode.Span => BenchParse.Span(datagram, IPAddress.Loopback, DateTime.UtcNow),
                _ => 0,
            };

            if (decoded > 0)
            {
                Interlocked.Add(ref _decoded, decoded);
            }
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _canceller.Cancel();
        _sock.Close();
        _sock.Dispose();
        _canceller.Dispose();
    }
}

/// <summary>
/// A replica of <see cref="BroadcastListener"/>'s receive loop with the parser swapped out.
/// </summary>
/// <remarks>
/// Exists so the loop can be held constant while the parser varies, without growing a
/// parser-selection seam on the shipping type. Because it is a replica, the harness also runs the
/// real <see cref="BroadcastListener"/> and the two span-parse rows must agree; if they do not, this
/// replica is wrong and the comparison is void.
/// </remarks>
internal sealed class PooledLoopListener : IBenchListener
{
    private readonly Socket _sock;
    private readonly ParseMode _mode;
    private readonly Action _onDatagram;
    private readonly CancellationTokenSource _canceller = new();
    private readonly MAVLink.MavlinkParse _parser = new();
    private int _received;
    private int _decoded;
    private int _errors;

    /// <summary>
    /// Initializes a new instance of the <see cref="PooledLoopListener"/> class.
    /// </summary>
    public PooledLoopListener(int port, ParseMode mode, Action onDatagram)
    {
        _mode = mode;
        _onDatagram = onDatagram;
        _sock = BenchParse.CreateSocket(port);

        Task.Run(() => LoopAsync(_canceller.Token));
    }

    /// <inheritdoc/>
    public int Received => Volatile.Read(ref _received);

    /// <inheritdoc/>
    public int? Decoded => _mode == ParseMode.None ? null : Volatile.Read(ref _decoded);

    /// <inheritdoc/>
    public int Errors => Volatile.Read(ref _errors);

    /// <inheritdoc/>
    public void ResetCounters()
    {
        Interlocked.Exchange(ref _received, 0);
        Interlocked.Exchange(ref _decoded, 0);
        Interlocked.Exchange(ref _errors, 0);
    }

    private async Task LoopAsync(CancellationToken token)
    {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(BroadcastListener.MaxDatagramLength);
        EndPoint sender = new IPEndPoint(IPAddress.Any, 0);

        try
        {
            while (!token.IsCancellationRequested)
            {
                SocketReceiveFromResult result;

                try
                {
                    result = await _sock.ReceiveFromAsync(buffer, SocketFlags.None, sender, token)
                                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (ObjectDisposedException)
                {
                    return;
                }
                catch (SocketException)
                {
                    Interlocked.Increment(ref _errors);
                    return;
                }

                Interlocked.Increment(ref _received);
                _onDatagram();

                int decoded = _mode switch
                {
                    // Wraps the pooled buffer in place; no copy beyond what the loop already did.
                    ParseMode.Legacy => BenchParse.Legacy(buffer, result.ReceivedBytes, _parser),
                    ParseMode.Span => BenchParse.Span(
                        buffer.AsSpan(0, result.ReceivedBytes),
                        (result.RemoteEndPoint as IPEndPoint)?.Address,
                        DateTime.UtcNow),
                    _ => 0,
                };

                if (decoded > 0)
                {
                    Interlocked.Add(ref _decoded, decoded);
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _canceller.Cancel();
        _sock.Close();
        _sock.Dispose();
        _canceller.Dispose();
    }
}

/// <summary>
/// Wraps the real <see cref="BroadcastListener"/> so it can be measured alongside the variants.
/// </summary>
internal sealed class RealListenerAdapter : IBenchListener
{
    private readonly BroadcastListener _listener;
    private readonly IDisposable _rawSub;
    private readonly IDisposable _msgSub;
    private readonly IDisposable _errSub;
    private int _received;
    private int _decoded;
    private int _errors;

    /// <summary>
    /// Initializes a new instance of the <see cref="RealListenerAdapter"/> class.
    /// </summary>
    public RealListenerAdapter(int port, Action onDatagram)
    {
        _listener = new BroadcastListener(port);

        // Counted at the raw stage so this row is comparable with the variants above.
        _rawSub = _listener.PacketRx.Subscribe(_ =>
        {
            Interlocked.Increment(ref _received);
            onDatagram();
        });

        _msgSub = _listener.Messages.Subscribe(_ => Interlocked.Increment(ref _decoded));
        _errSub = _listener.SocketErrors.Subscribe(_ => Interlocked.Increment(ref _errors));
    }

    /// <inheritdoc/>
    public int Received => Volatile.Read(ref _received);

    /// <inheritdoc/>
    public int? Decoded => Volatile.Read(ref _decoded);

    /// <inheritdoc/>
    public int Errors => Volatile.Read(ref _errors);

    /// <inheritdoc/>
    public void ResetCounters()
    {
        Interlocked.Exchange(ref _received, 0);
        Interlocked.Exchange(ref _decoded, 0);
        Interlocked.Exchange(ref _errors, 0);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _rawSub.Dispose();
        _msgSub.Dispose();
        _errSub.Dispose();
        _listener.Dispose();
    }
}
