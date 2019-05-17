using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace PacketDecoder
{
    class BlockingMemoryStream: System.IO.MemoryStream
    {
        private System.Threading.AutoResetEvent mutex = new System.Threading.AutoResetEvent(true);

        public override int ReadByte()
        {
            while(Position == Length)
            {
                Task.Delay(1).GetAwaiter(); // spin
            }

            mutex.WaitOne();
            mutex.Reset();
            int val = base.ReadByte();
            mutex.Set();
            return val;
        }

        public override void WriteByte(byte value)
        {
            mutex.WaitOne();
            mutex.Reset();
            base.WriteByte(value);
            mutex.Set();
        }
    }
}
