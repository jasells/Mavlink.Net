using System;
using System.Collections.Generic;
using System.Text;

namespace MavLink.Net.Core.Serializers
{
    public static class SignatureDeserializer
    {
        public static SignatureBlock DeserializeSignature(this byte[] b)
        {
            return new SignatureBlock();
        }
    }

    public class SignatureBlock: Serializer
    {
        public byte LinkID { get; protected set; }

        override public byte[] Serialize(byte[] destination = null) => throw new NotImplementedException();


        public SignatureBlock(byte[] buffer = null)
        {
            if (buffer != null)
            {
            }
        }

        internal SignatureBlock Update(byte[] b = null)
        {
            LinkID = b[0];


            return this;
        }
    }

    public abstract class Serializer
    {
        protected byte[] myBuffer;

        //internal abstract dynamic Update(byte[] buffer = null);

        public abstract byte[] Serialize(byte[] destination = null);

    }
}