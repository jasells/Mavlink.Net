using MavLink.Net.Generated;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace MavLink.Net.Core
{
    internal static class MavlinkCRC
    {
        public const ushort X25_INIT_CRC = 0xffff;
        public const ushort X25_VALIDATE_CRC = 0xf0b8;

        /// <summary>
        /// This method IS threadsafe.
        /// </summary>
        /// <param name="b"></param>
        /// <param name="crc"></param>
        /// <returns></returns>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public static ushort crc_accumulate(byte b, ushort crc)
        {
            //return mycrc.crc_accumulate(b, crc);

            unchecked
            {
                byte ch = (byte)(b ^ (byte)(crc & 0x00ff));
                ch = (byte)(ch ^ (ch << 4));
                return (ushort)((crc >> 8) ^ (ch << 8) ^ (ch << 3) ^ (ch >> 4));
            }
        }

        /// <summary>
        /// ASSUMES the header(also the start bit) is included in pBuffer.
        /// DOES NOT include the msg crc.  You must include that seperattely.
        /// This method IS threadsafe.
        /// </summary>
        /// <param name="pBuffer"></param>
        /// <param name="stopIndex"></param>
        /// <returns></returns>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public static ushort crc_calculate(this byte[] pBuffer, int stopIndex, int startIndex = 1)
        {
            if (stopIndex < 1)
                return MavlinkCRC.X25_INIT_CRC;

            // For a "message" of length bytes contained in the unsigned char array
            // pointed to by pBuffer, calculate the CRC
            // crcCalculate(unsigned char* pBuffer, int length, unsigned short* checkConst) < not needed

            ushort crcTmp = MavlinkCRC.X25_INIT_CRC;

            for (int i = startIndex; i < stopIndex; ++i)
            {
                crcTmp = crc_accumulate(pBuffer[i], crcTmp);
                //Console.WriteLine(crcTmp + " " + pBuffer[i] + " " + length);
            }

            return (crcTmp);
        }

        /// <summary>
        /// checks the packet integrity by calculating the crc and comparing to the expected crc
        /// (from the buffer/parameter)
        /// </summary>
        /// <param name="pBuffer"></param>
        /// <param name="startIndex">index of the buffer at which to begin</param>
        /// <param name="dataLength">length of data in buffer(excluding crc bytes)</param>
        /// <param name="expectedCrcVal"></param>
        /// <returns>false if lenth less than 1 </returns>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public static bool crc_validate(this byte[] pBuffer, MAVLINK_MSG_ID msgID, int dataLength, int startIndex = 0)//, ushort expectedCrcVal)//, bool includeStartByte = false)
        {
            if (!Enum.IsDefined(typeof(MAVLINK_MSG_ID), msgID))
                return false;

            //get the expected crc val.
            ushort expectedCrcVal = BitConverter.ToUInt16(pBuffer, dataLength + startIndex);

            //maybe should just return false?
            if (dataLength > pBuffer.Length)
                throw new ArgumentOutOfRangeException("dataLength",
                    "length of data is longer than the buffer.");

            if (dataLength < 1)
                return false;

            //get crc seed value

            ushort crcTmp = pBuffer.crc_calculate(dataLength + startIndex, startIndex);

            // include the 'secret' crc val for validation
            crcTmp = MavlinkCRC.crc_accumulate(Constants.MAVLINK_MESSAGE_INFOS.First(msg => msg.msgid == (uint)msgID).crc, crcTmp);

            if (expectedCrcVal == crcTmp)
                return true;
            else
            {
                System.Diagnostics.Debug.WriteLine("crc fail.  calc: " + crcTmp + "  Rx: " + expectedCrcVal + $" msgID: {msgID}");

                return false;
            }
        }
    }
}