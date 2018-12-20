using MavLink.Net.Generated;
using System;
using System.Collections.Generic;
using System.Text;

namespace MavLink.Net.Core.Serializers
{
    public static class SignatureDeserializer
    {
        public static SignatureBlock DeserializeSignature(this byte[] b, byte[] parentMessage)
        {
            return new SignatureBlock().Update(b, parentMessage);
        }

    }

    public class SignatureBlock: Serializer
    {
        public const int HashInputLen = 32 //SecretKey.Length 
                                         + Constants.MAVLINK_CORE_HEADER_LEN
                                         + 2 //crc bytes
                                         + 1 //linkid byte
                                         + 12; //timepstamp

        /// <summary>
        /// Ref time for MAvlink2.0 signature is Jan 1, 2015
        /// </summary>
        public static readonly DateTime SignatureRefTime = new DateTime(2015, 1, 1);

        /// <summary>
        /// 32-byte secret key
        /// </summary>
        public static byte[] SecretKey { get; set; } = new byte[32];

        //public static readonly Dictionary<byte, int> Keys = new Dictionary<byte, int>();

        public byte LinkID { get; protected set; }

        /// <summary>
        /// 10's of micro seconds since <see cref="SignatureRefTime"/> (Jan 1, 2015)
        /// </summary>
        public DateTime TimeStamp { get; protected set; }

        /// <summary>
        /// system id from relative packet
        /// </summary>
        public byte SystemID { get; set; }

        /// <summary>
        /// component id from relative packet
        /// </summary>
        public byte ComponentID { get; set; }

        /// <summary>
        /// SHA256 from concatenation of key + header + payload + CRC + linkID + timestamp
        /// </summary>
        public ulong Signature { get; protected set; }

        public ulong SignatureComputed { get; protected set; }

        public override ushort SerializedLength { get; protected set; } = Constants.MAVLINK_SIGNATURE_BLOCK_LEN;

        override public byte[] Serialize(byte[] destination = null) => throw new NotImplementedException();

        //public SignatureBlock(byte[] buffer = null)
        //{
        //    if (buffer != null)
        //        Update(buffer);
        //}

        internal SignatureBlock Update(byte[] b, byte[] msgBuffer)
        {
            myBuffer = b;

            LinkID = b[0];

            TimeStamp = SignatureRefTime.AddMilliseconds((BitConverter.ToUInt64(b, 1) << 16) / 100.0);

            //**TODO: compute SHA256 : concat key + header + payload + CRC + linkID + timestamp 
            //return first 48 bits
            Signature = BitConverter.ToUInt64(b, 5) >> 16;



            return this;
        }

        internal SignatureBlock ComputeSignature(byte[] msgBuffer)
        {
            ulong val = 0;

            var input = new byte[HashInputLen];
            int i = 0;
            SecretKey.CopyTo(input, i);

            //copy the header into the buffer
            Array.Copy(msgBuffer, 1, input, i+=32, Constants.MAVLINK_CORE_HEADER_LEN);

            //copy CRC
            Array.Copy(msgBuffer, msgBuffer.Length - 2, input, i+= Constants.MAVLINK_CORE_HEADER_LEN, 2);

            //copy linkID
            input[i += 2] = LinkID;

            //copy raw timestamp
            Array.Copy(myBuffer, 1, input, ++i, 6);

            SignatureComputed = BitConverter.ToUInt64(System.Security.Cryptography.SHA256.Create().ComputeHash(input), 0) >> 16;

            return this;
        }
    }

    public abstract class Serializer
    {
        protected byte[] myBuffer;

        //internal abstract dynamic Update(byte[] buffer = null);

        public abstract ushort SerializedLength { get; protected set; }

        public abstract byte[] Serialize(byte[] destination = null);

    }
}