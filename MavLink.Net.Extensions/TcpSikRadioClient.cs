using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Debug = System.Diagnostics.Debug;

namespace MavLink.Net.Extensions
{
    public class TcpSikRadioClient
    {
        private volatile bool runBC;
        private int tcpPort;

        public async Task<System.Net.Sockets.TcpClient> OpenSocketAsync(string password = "mavlink", int port = 45054)
        {
            //start a listener
            var listen = RunListener(tcpPort = port + 10);

            // send out discovery BC
            BroadcastUdp(port, password);


            // 
            return await listen.ConfigureAwait(false);
        }

        private async Task<TcpClient> RunListener(int port)
        {
            var srv = new System.Net.Sockets.TcpListener(IPAddress.Any, port);
            //var cnc = new CancellationTokenSource();
            //var token = cnc.Token;
            TcpClient cli = null;

            try
            {
                srv.Start();// must call before listening!

                cli = await srv.AcceptTcpClientAsync().ConfigureAwait(false);
                srv.Stop();

            }
            catch (Exception ex)
            {
                Debug.WriteLine($"error trying to open sock: {ex}");
                Debug.WriteLine($"stack trace: {ex.StackTrace}");

                //cnc.Cancel();

                var inner = ex.InnerException as System.Net.Sockets.SocketException;
            }

            runBC = false;

            return cli;
        }

        private async Task BroadcastUdp(int port = 45054, string password = "mavlink")
        {
            runBC = true;

            var bc = new System.Net.Sockets.UdpClient(port);
            bc.Client.SetSocketOption(System.Net.Sockets.SocketOptionLevel.Socket, System.Net.Sockets.SocketOptionName.ReuseAddress, true);

            var bcEp = new IPEndPoint(IPAddress.Broadcast, port);

            try
            {
                bc.Client.EnableBroadcast = true;

                bc.Connect(bcEp);//send to broadcast address

                var b = BitConverter.GetBytes(tcpPort);
                var mems = new System.IO.MemoryStream();
                mems.Write(b, 0, b.Length);
                mems.Write(UTF8Encoding.UTF8.GetBytes(password), 0, password.Length);
                b = mems.GetBuffer();

                while (runBC)
                {
                    Debug.WriteLine($"sending broadcast on port {port}");
                    bc.Send(b, (int)mems.Length);
                    await Task.Delay(250).ConfigureAwait(false);
                }

            }
            catch (Exception ex)
            {
                Debug.WriteLine($"error in {nameof(TcpSikRadioClient)}.{nameof(BroadcastUdp)}(): {ex}");
            }

            bc.Close();
            bc.Dispose();
        }
    }
}