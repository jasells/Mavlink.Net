using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Runtime.InteropServices;
using MavLink.Net.Generated;

namespace MavLink.Net.Core
{
    public static class PacketFactory2
    {
        /// <summary>
        /// Creates a MavLink1.0 formatted packet
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="msg"></param>
        /// <param name="msgID"></param>
        /// <param name="sequence"></param>
        /// <returns></returns>
        public static byte[] GenPacket<T>(this T msg, MAVLINK_MSG_ID msgID, byte sequence) where T: struct
        {
            int len = Marshal.SizeOf(msg);
            byte[] data = new byte[len];
            IntPtr ptr = Marshal.AllocHGlobal(len);
            Marshal.StructureToPtr(msg, ptr, true);
            Marshal.Copy(ptr, data, 0, len);
            Marshal.FreeHGlobal(ptr);

            //calc header+payload len
            len = Constants.MAVLINK_CORE_HEADER_MAVLINK1_LEN + 1;//header + start byte

            byte[] packet = new byte[data.Length + len + 2];

            packet[0] = Constants.MAVLINK_STX_MAVLINK1;
            packet[1] = (byte)data.Length;
            packet[2] = (byte)sequence;

            //**JASells: this value to ID a GCS?
            packet[3] = 255; // this is always 255 - MYGCS
            packet[4] = (byte)MAV_COMPONENT.MAV_COMP_ID_MISSIONPLANNER;
            packet[5] = (byte)msgID;


            data.CopyTo(packet, len);
            int i = packet[1] + len;//packet length - crc bytes

            ushort checksum = packet.crc_calculate(i);
            //ushort checksum = crc_calculate(packet, i);

            //add the msg specific crc val to the packet crc calc...
            //checksum = crc_accumulate(Constants.MAVLINK_MESSAGE_CRCS[(int)messageType], checksum);
            //pre-computed crc's are now in the messageInfo obj's
            checksum = MavlinkCRC.crc_accumulate(Constants.MAVLINK_MESSAGE_INFOS.First(m => m.msgid == (uint)msgID).crc, checksum);


            //copy the crc bytes to the buffer
            packet[i] = (byte)(checksum & 0xFF); ///< High byte;
            ++i;
            packet[i] = (byte)(checksum >> 8); ///< Low byte;

            return packet;
        }

        /// <summary>
        /// Creates a formatted useing MavLink2.0 rules/formatting
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="msg"></param>
        /// <param name="msgID"></param>
        /// <param name="sequence"></param>
        /// <returns></returns>
        public static byte[] GenPacket20<T>(this T msg, MAVLINK_MSG_ID msgID, byte sequence)
        {
            int len = Marshal.SizeOf(msg);
            byte[] data = new byte[len];
            IntPtr ptr = Marshal.AllocHGlobal(len);
            Marshal.StructureToPtr(msg, ptr, true);
            Marshal.Copy(ptr, data, 0, len);
            Marshal.FreeHGlobal(ptr);

            //calc header+payload len
            len = Constants.MAVLINK_CORE_HEADER_LEN + 1;//header + start byte

            byte[] packet = new byte[data.Length + len + 2];

            packet[0] = Constants.MAVLINK_STX;
            packet[1] = (byte)data.Length;
            packet[2] = 0x0;//Incompatibility flags
            packet[3] = 0x0; //compatitibility flags
            packet[4] = sequence;

            //**JASells: this value to ID a GCS?
            packet[5] = 255; // this is always 255 - MYGCS
            packet[6] = (byte)MAV_COMPONENT.MAV_COMP_ID_MISSIONPLANNER;

            int mid = (int)msgID;

            packet[7] = (byte)mid;
            packet[8] = (byte)(mid >> 8);
            packet[9] = (byte)(mid >> 16);

            data.CopyTo(packet, len);
            int i = packet[1] + len;//packet length - crc bytes

            ushort checksum = packet.crc_calculate(i);
            //ushort checksum = crc_calculate(packet, i);

            //add the msg specific crc val to the packet crc calc...
            //checksum = crc_accumulate(Constants.MAVLINK_MESSAGE_CRCS[(int)messageType], checksum);
            //pre-computed crc's are now in the messageInfo obj's
            checksum = MavlinkCRC.crc_accumulate(Constants.MAVLINK_MESSAGE_INFOS.First(m => m.msgid == (uint)msgID).crc, checksum);


            //copy the crc bytes to the buffer
            packet[i] = (byte)(checksum & 0xFF); ///< High byte;
            ++i;
            packet[i] = (byte)(checksum >> 8); ///< Low byte;

            //**TODO: add signing

            return packet;
        }
    }
}
