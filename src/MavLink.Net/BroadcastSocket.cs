namespace MavLink.Net;



/// <summary>
/// Provides the implementation of the BroadcastSocket class.
/// <example>
/// interface IBroadcastSocket
/// static abstract Socket CreateListener(IPEndPoint localEp, bool exclusiveLocalPort = false);
/// </example>
/// </summary>
internal class BroadcastSocket
{
    /// <summary>
    /// Windows-only ioctl that stops a UDP socket from surfacing a stale ICMP port-unreachable as a
    /// ConnectionReset on the next receive.
    /// </summary>
    private const int SioUdpConnreset = unchecked((int)0x9800000C);

    /// <summary>
    /// Returns a bidirectional broadcast socket bound to <paramref name="localEp"/>.
    /// </summary>
    /// <remarks>
    /// The socket is deliberately left unconnected. Connecting a UDP socket to a broadcast address
    /// would stop it receiving entirely -- inbound broadcasts carry the sender's unicast source
    /// address, which never matches the connected peer -- so sends address their destination per
    /// call with <c>SendTo</c> instead.
    /// </remarks>
    /// <param name="localEp"> The local port and interface to use. </param>
    /// <param name="exclusiveLocalPort"> Allow reuse of the socket by other apps or not. </param>
    /// <returns> A socket. </returns>
    public static Socket CreateListener(IPEndPoint localEp, bool exclusiveLocalPort = true)
    {
        var sock = new Socket(localEp.AddressFamily, SocketType.Dgram, ProtocolType.Udp);

        sock.EnableBroadcast = true;
        sock.ExclusiveAddressUse = exclusiveLocalPort;

        // ExclusiveAddressUse alone is not enough to share the port on Windows; SO_REUSEADDR is the
        // half that actually lets a second listener (QGroundControl, etc.) bind alongside us.
        sock.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, !exclusiveLocalPort);

        DisableUdpConnectionReset(sock);

        sock.Bind(localEp);

        return sock;
    }

    /// <summary>
    /// Suppresses ConnectionReset on a UDP receive, which Windows otherwise raises when an earlier
    /// send drew an ICMP port-unreachable. Without this a listener can be knocked out by traffic it
    /// never asked for.
    /// </summary>
    /// <param name="sock"> The socket to configure. </param>
    private static void DisableUdpConnectionReset(Socket sock)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            sock.IOControl(SioUdpConnreset, [0, 0, 0, 0], null);
        }
        catch (SocketException)
        {
            // Not supported on every stack; the listener still works, it is just less robust.
        }
    }
}
