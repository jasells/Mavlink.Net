using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace MavLink.Net.Extensions.MavProxy
{

    /// <summary>
    /// thread safe stream which allows simultaneous reads and writes from different threads.
    /// *NOT* seekable.
    /// </summary>
    public class FifoStream : Stream
    {
        private readonly MemoryStream innerStream;
        private long readPosition;
        private long writePosition;


        /// <summary>
        /// thread safe memory stream which allows simultaneous reads and writes from different threads.
        /// *NOT* seekable.
        /// </summary>
        public FifoStream()
        {
            innerStream = new MemoryStream();
        }

        public override bool CanRead { get { return true; } }

        public override bool CanSeek { get { return false; } }

        public override bool CanWrite { get { return true; } }

        public override void Flush()
        {
            //**TODO: could this be used to reset the positions (clear the buffer?)
            //IFF readPosition == writePosition?

            lock (innerStream)
            {
                innerStream.Flush();
            }
        }

        public override long Length
        {
            get
            {
                lock (innerStream)
                {
                    return innerStream.Length;
                }
            }
        }

        public override long Position
        {
            get { return innerStream.Position; }
            set { throw new NotSupportedException(); }
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            //System.Diagnostics.Debug.WriteLine($"{nameof(UdpStream)}.{nameof(Read)}() called.");
            //System.Diagnostics.Debug.WriteLine($"writePosition: {writePosition}");
            //System.Diagnostics.Debug.WriteLine($"readPosition: {readPosition}");
            //System.Diagnostics.Debug.WriteLine($"offset: {offset}, count: {count}");

            lock (innerStream)
            {
                innerStream.Position = readPosition;
                int red = innerStream.Read(buffer, offset, count);
                readPosition = innerStream.Position;

                if (readPosition == writePosition)
                    Flush();

                return red;
            }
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
            //System.Diagnostics.Debug.WriteLine($"{nameof(UdpStream)}.{nameof(Write)}() called.");
            //System.Diagnostics.Debug.WriteLine($"writePosition: {writePosition}");
            //System.Diagnostics.Debug.WriteLine($"readPosition: {readPosition}");

            lock (innerStream)
            {
                innerStream.Position = writePosition;
                innerStream.Write(buffer, offset, count);
                writePosition = innerStream.Position;
            }
        }

    }
}
