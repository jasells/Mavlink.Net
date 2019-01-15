using System;
using System.Collections.Generic;
using System.Text;
using System.Collections.Concurrent;
using MavLink.Net.Generated;
using System.Threading.Tasks;
using System.Linq;

namespace MavLink.Net.Core
{
    public class Packet
    {
        readonly protected static ConcurrentStack<byte[]> SigBuffers = new ConcurrentStack<byte[]>();

        readonly protected static ConcurrentStack<Packet> PackStack = new ConcurrentStack<Packet>();

        internal protected readonly byte[] MsgBuffer;

        internal protected byte[] SigBuffer;

        public bool Released { get; private set; } = false;

        //read an int, starting 1-byte *before* the msgID in the buffer,
        //then shift one byte to get the 3-byte ID (assuming little-endian)
        /// <summary>
        /// The messageID of this packet
        /// </summary>
        public MAVLINK_MSG_ID MessageID
        {
            get
            {
                if (MavlinkVersion == MavlinkWireVersion.Mavlink20)
                    return (MAVLINK_MSG_ID)(BitConverter.ToUInt32(MsgBuffer, 6) >> 8);
                else
                    return (MAVLINK_MSG_ID)MsgBuffer[5];
            }
        }

        /// <summary>
        /// defaults to mavlink1.0 
        /// </summary>
        public MavlinkWireVersion MavlinkVersion => MsgBuffer[0] != 0 ? (MavlinkWireVersion)MsgBuffer[0] : MavlinkWireVersion.Mavlink10;

        public byte Sequence => MsgBuffer[1 + Offset];

        public byte SystemID => MsgBuffer[2 + Offset];

        public byte ComponentID => MsgBuffer[3 + Offset];

        protected int Offset => (MavlinkVersion == MavlinkWireVersion.Mavlink20) ? 3 : 1;

        public bool Truncated => StandardLength > MsgBuffer[1];

        /// <summary>
        /// length of un-trunctated packet (header + payload) given the <see cref="MavlinkVersion"/>, sync-byte and crc-bytes excluded (+3)
        /// </summary>
        public uint StandardLength => Constants.MAVLINK_MESSAGE_INFOS.FirstOrDefault(m => m.msgid == (uint)MessageID).length + (uint)((MavlinkVersion == MavlinkWireVersion.Mavlink20) ? Constants.MAVLINK_CORE_HEADER_LEN : Constants.MAVLINK_CORE_HEADER_MAVLINK1_LEN);

        /// <summary>
        /// returns a packet object containing all buffers required for buffering raw IO stream
        /// </summary>
        /// <returns></returns>
        static public Packet Create()
        {
            Packet inst;

            if (!PackStack.TryPop(out inst))
                inst = new Packet();
            else
                inst.Released = false;
       
            return inst;
        }

        internal void Release()
        {
            if (Released)
            {
                //System.Diagnostics.Debug.WriteLine("already released");
                return;
            }

            MsgBuffer.Initialize();

            if(PackStack.Count < 8) PackStack.Push(this);

            if (SigBuffer != null) SigBuffers.Push(SigBuffer);

            SigBuffer = null;

            Released = true;
        }

        //internal Task ReleaseAsync() => Task.Run(() => Release());

        private Packet()
        {
            MsgBuffer = new byte[Constants.MAVLINK_MAX_PACKET_LEN + Constants.MAVLINK_CORE_HEADER_LEN + 1];
        }

        public bool HasSignature
        {
            get
            {
                bool val = false;

                if (val = ((IncompatibilityFlags)MsgBuffer?[2]).HasFlag(IncompatibilityFlags.Signature))
                {
                    if(!SigBuffers.TryPop(out SigBuffer))
                        SigBuffer = new byte[Constants.MAVLINK_SIGNATURE_BLOCK_LEN];
                    else
                        SigBuffer.Initialize();
                }

                return val;
            }
        }

        public IncompatibilityFlags IncompatibilityFlags => (IncompatibilityFlags)(MavlinkVersion == MavlinkWireVersion.Mavlink20 ? MsgBuffer[2] : 0);

        public byte CompatibilityFlags => MavlinkVersion == MavlinkWireVersion.Mavlink20 ? MsgBuffer[3] : (byte)0x0;
    }
}
