using MavLink.Net.Generated;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using Debug = System.Diagnostics.Debug;

namespace MavLink.Net.Core
{
    internal static class PacketDeserializer
    {
        public static TMavStruct Deserialize<TMavStruct>(this Packet pack) 
            where TMavStruct : struct
        {
            return ByteArrayToStructure<TMavStruct>(pack.MsgBuffer, GetPayloadOffset(pack.MavlinkVersion));
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private static int GetPayloadOffset(MavlinkWireVersion version)
        {
            if (version == MavlinkWireVersion.Mavlink20)
                return Constants.MAVLINK_CORE_HEADER_LEN + 1;
            else
                return Constants.MAVLINK_CORE_HEADER_MAVLINK1_LEN + 1;
        }

        static TMavlinkPacket ByteArrayToStructure<TMavlinkPacket>(byte[] bytearray, int startoffset = 6) where TMavlinkPacket : struct
        {
            object newPacket = new TMavlinkPacket();
            ByteArrayToStructure(bytearray, ref newPacket, startoffset);
            return (TMavlinkPacket)newPacket;
        }

        static  void ByteArrayToStructure(byte[] buff, ref object obj, int offset)
        {
            int len = Marshal.SizeOf(obj);
            GCHandle bufHandle = GCHandle.Alloc(buff, GCHandleType.Pinned);//pin the buffer on heap
            //now we can get a ptr to it safely
            IntPtr i = Marshal.UnsafeAddrOfPinnedArrayElement(buff, offset);

            //IntPtr i = Marshal.AllocHGlobal(len);//allocate unmanaged mem block

            //Marshal.UnsafeAddrOfPinnedArrayElement(bytearray, startoffset);

            try
            {
                // copy byte array to ptr
                //Marshal.Copy(buff, offset, i, len);

                // copy data to structure from buffer
                obj = Marshal.PtrToStructure(i, obj.GetType());
            }
            catch (Exception ex)
            {
                //Console.WriteLine("ByteArrayToStructure FAIL " + ex.Message);
                //Console.WriteLine("struct Type: " + obj.GetType().ToString());
                //Console.WriteLine("trace : " + ex.StackTrace);
                Debug.WriteLine("ByteArrayToStructure FAIL " + ex.Message);
                Debug.WriteLine("struct Type: " + obj.GetType().ToString());
                Debug.WriteLine("trace : " + ex.StackTrace);
            }
            finally
            {
                //free the pinned buffer
                //Marshal.FreeHGlobal(i);
                bufHandle.Free();//unpin buffer
            }
        }
    }
}
