using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace MavLink.Net.Extensions.MavProxy
{
    internal class UdpWriteStream: System.IO.Stream
    {

        public override bool CanRead { get { return true; } }

        public override bool CanSeek { get { return false; } }

        public override bool CanWrite { get { return true; } }

        public override void Flush()
        {
            //do nothing
        }

        public override long Length
        {
            get
            {
                throw new NotSupportedException();
            }
        }

        public override long Position
        {
            get { throw new NotSupportedException(); }
            set { throw new NotSupportedException(); }
        }

        private System.Net.Sockets.UdpClient udpClient;
        private System.Net.IPEndPoint myRemote;

        //internal UdpWriteStream(System.Net.Sockets.UdpClient socket, System.Net.IPEndPoint remote)
        //{
        //    udpClient = socket;
        //    myRemote = remote;
        //}

        internal System.Net.Sockets.UdpClient Client { get; set; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            throw new NotSupportedException();
        }

        public override void SetLength(long value)
        {
            throw new NotImplementedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            byte[] dgram = buffer ;

            if (count != buffer.Length)
            {
                var mems = new System.IO.MemoryStream();
                mems.Write(buffer, offset, count);
                dgram = mems.ToArray();
            }

            Client?.Send(dgram, dgram.Length);
        }

    }
}
