using System;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace MavLink.Net.Extensions.MavProxy
{
    /// <summary>
    /// a .NET impl of a MavProxy UDP client
    /// </summary>
    public class UdpClient
    {
        private System.Net.Sockets.UdpClient mySock;
        private CancellationTokenSource myCancel;
        private Task myRxLoop;
        private bool connected = false;

        public System.IO.Stream ReadStream { get; private set; }
        public System.IO.Stream WriteStream { get; private set; }

        /// <summary>
        /// a .NET impl of a MavProxy UDP client
        /// </summary>
        public UdpClient()
        {
            ReadStream = new FifoStream();
            WriteStream = new UdpWriteStream();
        }

        /// <summary>
        ///  
        /// </summary>
        /// <param name="port">default port val for MAvProxy</param>
        /// <returns></returns>
        public System.IO.Stream OpenPort(int port = 14550)
        {
            Close();

            myCancel = new CancellationTokenSource();

            mySock = new System.Net.Sockets.UdpClient();
            mySock.Client.SetSocketOption(System.Net.Sockets.SocketOptionLevel.Socket, System.Net.Sockets.SocketOptionName.ReuseAddress, true);
            mySock.Client.Bind(new System.Net.IPEndPoint(System.Net.IPAddress.Any, port));

            myRxLoop = ReceiveDataAsync(myCancel.Token);

            return ReadStream;
        }

        private Task ReceiveDataAsync(CancellationToken token)
        {
            connected = false;

            var t = new Task(async () =>
            {
                while (!token.IsCancellationRequested)
                {
                    try
                    {
                        var res = await mySock.ReceiveAsync().ConfigureAwait(false);

                        if(!connected)
                        {
                            mySock.Connect(res.RemoteEndPoint);
                            connected = true;

                            (WriteStream as UdpWriteStream).Client = mySock;
                        }

                        //System.Diagnostics.Debug.WriteLine($"got a packet len {res.Buffer.Length} from {res.RemoteEndPoint}");

                        if (token.IsCancellationRequested) throw new TaskCanceledException();//quit

                        ReadStream.Write(res.Buffer, 0, res.Buffer.Length);

                        //System.Diagnostics.Debug.WriteLine($"stream len {ReadStream.Length} pos: {ReadStream.Position}");
                    }
                    catch (ObjectDisposedException disEx)
                    {
                        //socket closed while receiveAsync not returned
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"error {nameof(UdpClient.ReceiveDataAsync)}(): {ex}");
                    }
                }
            },
            token,
            TaskCreationOptions.AttachedToParent | TaskCreationOptions.LongRunning);

            t.Start();

            return t;
        }

        public void Close()
        {
            (WriteStream as UdpWriteStream).Client = null;

            myCancel?.Cancel();

            //need await lastRx?

            mySock?.Close();
        }
    }
}
