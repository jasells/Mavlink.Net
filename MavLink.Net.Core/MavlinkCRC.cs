using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace MAVLink
{
    public static class MavlinkCRC
    {
        private static CrcCalc mycrc = new CrcCalc();//singleton that contains the impl
        public const ushort X25_INIT_CRC = 0xffff;
        public const ushort X25_VALIDATE_CRC = 0xf0b8;

        /// <summary>
        /// This method IS threadsafe.
        /// </summary>
        /// <param name="b"></param>
        /// <param name="crc"></param>
        /// <returns></returns>
        public static ushort crc_accumulate(byte b, ushort crc)
        {
            //lock ensures thread safety
            lock (mycrc) { return mycrc.crc_accumulate(b, crc); }

            //unchecked
            //{
            //    byte ch = (byte)(b ^ (byte)(crc & 0x00ff));
            //    ch = (byte)(ch ^ (ch << 4));
            //    return (ushort)((crc >> 8) ^ (ch << 8) ^ (ch << 3) ^ (ch >> 4));
            //}
        }

        /// <summary>
        /// ASSUMES the header(also the start bit) is included in pBuffer.
        /// DOES NOT include the msg crc.  You must include that seperattely.
        /// This method IS threadsafe.
        /// </summary>
        /// <param name="pBuffer"></param>
        /// <param name="length"></param>
        /// <returns></returns>
        public static ushort crc_calculate(this byte[] pBuffer, int length, int startIndex = 1)
        {
            //make thread safe...
            lock (mycrc) { return mycrc.crc_calculate(pBuffer, length, startIndex); }

            //if (length < 1)
            //{
            //    return X25_INIT_CRC;
            //}
            //// For a "message" of length bytes contained in the unsigned char array
            //// pointed to by pBuffer, calculate the CRC
            //// crcCalculate(unsigned char* pBuffer, int length, unsigned short* checkConst) < not needed

            //ushort crcTmp;
            //int i;

            //crcTmp = X25_INIT_CRC;

            //for (i = 1; i < length; ++i) // skips header
            //{
            //    crcTmp = crc_accumulate(pBuffer[i], crcTmp);
            //    //Console.WriteLine(crcTmp + " " + pBuffer[i] + " " + length);
            //}

            //return (crcTmp);
        }
    }

    /// <summary>
    /// provides basic impl for crc calculations
    /// </summary>
    public class CrcCalc
    {
        public ushort crc_accumulate(byte b, ushort crc)
        {
            lock (this)
            {
                unchecked
                {
                    byte ch = (byte)(b ^ (byte)(crc & 0x00ff));
                    ch = (byte)(ch ^ (ch << 4));
                    return (ushort)((crc >> 8) ^ (ch << 8) ^ (ch << 3) ^ (ch >> 4));
                }
            }
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="pBuffer"></param>
        /// <param name="length"></param>
        /// <param name="startIndex">default val = 1 (to skip start-byte)</param>
        /// <returns></returns>
        public ushort crc_calculate(byte[] pBuffer, int length, int startIndex=1)
        {
            lock (this)
            {
                if (length < 1)
                    return MavlinkCRC.X25_INIT_CRC;

                // For a "message" of length bytes contained in the unsigned char array
                // pointed to by pBuffer, calculate the CRC
                // crcCalculate(unsigned char* pBuffer, int length, unsigned short* checkConst) < not needed

                ushort crcTmp = MavlinkCRC.X25_INIT_CRC;

                for (int i = startIndex; i < length; ++i) // skips header
                {
                    crcTmp = crc_accumulate(pBuffer[i], crcTmp);
                    //Console.WriteLine(crcTmp + " " + pBuffer[i] + " " + length);
                }

                return (crcTmp);
            }
        }
    }
}