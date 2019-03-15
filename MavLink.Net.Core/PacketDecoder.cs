using System;
using System.Collections.Generic;
using System.Text;
using System.Linq;
using System.Reactive.Linq;
using System.Threading.Tasks;
using System.IO;
using MavLink.Net.Generated;
using Debug = System.Diagnostics.Debug;

namespace MavLink.Net.Core
{
    public class PacketDecoder
    {
        //private static PacketDecoder defaultInstance;
        //public static PacketDecoder Default
        //{
        //    get
        //    {
        //        if (defaultInstance == null)
        //        {
        //            //create it
        //        }

        //        return defaultInstance;
        //    }
        //}


        public const byte MavStartByte = Constants.MAVLINK_STX_MAVLINK1;//0xFE;
        public const byte MavStartByte20 = Constants.MAVLINK_STX;
        public MavlinkWireVersion MavlinkWireVersion { get; private set; }
        public IObservable<Packet> PacketStream => packetStream;
        public int ReadTimeOut
        {
            //get { return myPort.ReadTimeout; }
            //set { myPort.ReadTimeout = value; }
            get { return myReadStream.ReadTimeout; }
            set { myReadStream.ReadTimeout = value; }
        }

        public uint Badpackets { get { return badPackets; } }

        public uint TotalPackets { get { return packetcount; } }

        /// <summary>
        /// 100% = no dropped packets. (This is bad impl...)
        /// </summary>
        //public float LinkQuality { get { return (100f * (10-Math.Min( badPacksInaRow, 10u))); } }

        public float LinkQuality { get { return 100 - (100f * badPackets / packetcount); } }



        private System.Reactive.Subjects.Subject<Packet> packetStream;
        private bool runRxT;
        private Stream myReadStream;
        private bool readThreadExited;
        private Task myReadTask;

        public PacketDecoder(System.IO.Stream rawStream)
        {
            runRxT = true;//set so thread keeps running.

            packetStream = new System.Reactive.Subjects.Subject<Packet>();

            myReadStream = rawStream;

            //create the Rx thread;
            ReadThreadFactory();
        }

        /// <summary>
        /// Cleans up resources/mem when this instance is no longer needed.
        /// </summary>
        public void Dispose()
        {
            Dispose(true);
        }

        protected virtual void Dispose(bool disposing)
        {
            runRxT = false;//safe to do, even from GC

            if (disposing)
            {
                //**TODO: meed to stop the read thread first.
                runRxT = false;

                Close();//try to close the port
                //MessageFactories.Clear();//remove event factories, allow mem to reclaim, and prevent rogue read thread.
            }
            else
            {
                //if called from Finalizer(GC), not safe to make calls to other managed types, so
                // just release the refs so GC can clean them up sooner (maybe).
                //myPort = null;
                myReadStream = null;

                //myReadThread = null;
                myReadTask = null;

                //MessageFactories = null;
            }
        }

        #region async decode init

        /// <summary>
        /// creates the Rx thread the same way every time.
        /// </summary>
        private void ReadThreadFactory()
        {
            readThreadExited = true;
            //default val, until the thread is started.

            //important to make sure the thread 
            //is cleaned up when with the owning process, in the worst case.
            //should still have a dispose method to handle clean up directly.
            //**TODO: pass cancellation token?
            myReadTask = new Task(() => RunReadThread(), TaskCreationOptions.AttachedToParent | TaskCreationOptions.LongRunning);
            myReadTask.Start();
        }

        ushort badPacksInaRow = 0;
        byte lastSeq;

        /// <summary>
        /// Method that loops the read thread, reading packets as they arrive.
        /// </summary>
        private void RunReadThread()
        {
            badPackets = 0;
            packetcount = 0;
            int peak;
            readThreadExited = false;//flag that the thread has started, but not exited the loop
            bool validPacketFound = true;//start as true so we don't count initial sync

            while (runRxT && myReadStream != null)
            {
                try
                {
                    peak = ReadByte();

                    //check mav1.0
                    if (peak == MavStartByte)
                    {
                        validPacketFound = ReadMav10Packet();

                        if (validPacketFound) MavlinkWireVersion = MavlinkWireVersion.Mavlink10;
                    }
                    //else check Mav2.0 
                    else if (peak == MavStartByte20)
                    {
                        validPacketFound = ReadMav20Packet();

                        if (validPacketFound) MavlinkWireVersion = MavlinkWireVersion.Mavlink20;
                    }

                    if (!validPacketFound)
                    {
                        //++badPacksInaRow;
                        //++badPackets;
                        //Debug.WriteLine("bad packets: {0}, consecutive: {1}, total: {2}", badPackets, badPacksInaRow, totalBytesRx);
                    }
                    else
                    {
                        badPacksInaRow = 0;
                    }
                }

                catch (Exception ex)
                {
                    //a place to catch with debugger
                    string s = ex.ToString();
                    System.Diagnostics.Debug.WriteLine("error in parsing thread " + myReadTask.Id.ToString());
                    //+ Thread.CurrentThread.Name + ": " + s);

                    Debug.WriteLine($"stack trace: {ex}");
                    //try to re-open.
                    ResetStream();
                    //**TODO: raise an Rx error event...

                    //**TODO: resume? how do we resume?
                }
            }
            //before exit...
            //make sure that the flag is set in case of exit for exception.
            runRxT = false;
            readThreadExited = true;//so we know when the thread is finished
            System.Diagnostics.Debug.WriteLine("exiting stream reader thread: " + myReadTask.Id.ToString()); //Thread.CurrentThread.Name);
        }

        #endregion

        /// <summary>
        /// resets the port in a thread-safe manner.
        /// </summary>
        private void ResetStream()
        {
#if DEBUG_PRINT
            System.Diagnostics.Debug.WriteLine("Port reset.");
#endif
            lock (myReadStream)
            {
                myReadStream.Flush();
            }
        }

        /// <summary>
        /// Closes the underlying stream... but we can't really re-open it.... should we con't doing this?
        /// probably not since we don't 'own' the stream (other instances may be using it)
        /// </summary>
        private void Close()
        {
            StopAsyncRead();
            myReadStream?.Close();
            myReadStream?.Dispose();
        }


        /// <summary>
        /// Stops reading from the port, and the events that the worker thread raise.
        /// </summary>
        private void StopAsyncRead()
        {
            runRxT = false;// allow read thread to exit loop
            System.Diagnostics.Stopwatch sw = new System.Diagnostics.Stopwatch();
            sw.Start();

            myReadStream?.Close();

            sw.Stop();

            //reset to Mav1.0?
            this.MavlinkWireVersion = MavlinkWireVersion.Mavlink10;
        }

        #region parsing
        // some vars for dealing with fragmented data in source stream
        private int iFrag = 0;
        private int lenFrag = 0;
        private byte[] fragBuf = { };


        volatile private uint badPackets = 0;
        volatile protected uint packetcount = 0;
        volatile private uint totalBytesRx = 0;

        private bool ReadMav20Packet()
        {
            bool valid = false;
            var packet = Packet.Create();

            if (FinishMav20(packet))
            {
                valid = true;

                //Debug.WriteLine($"pub thread id: {System.Threading.Thread.CurrentThread.ManagedThreadId}");
#if DEBUG_PRINT
                Debug.WriteLine($"got msg (v2.0): {packet.MessageID}");
                Debug.WriteLine($"sequence #: {packet.Sequence}");
#endif
                var jump = packet.Sequence - lastSeq;
                if (jump > 1)
                    badPackets += (uint)--jump;
                else if (jump < 0)
                    badPackets += (uint)(byte.MaxValue + jump);

                ////Debug.WriteLine($"decode threadID: {System.Threading.Thread.CurrentThread.ManagedThreadId}");
                //if (packet.MessageID == MAVLINK_MSG_ID.SET_MODE)
                //    Debug.WriteLine($"{packet.MessageID}.{packet.Sequence}.OnNext complete");
                //else if (packet.MessageID == MAVLINK_MSG_ID.COMMAND_LONG || packet.MessageID == MAVLINK_MSG_ID.COMMAND_INT)
                //    Debug.WriteLine($"{packet.MessageID}.{packet.Sequence}.OnNext complete");
                //else if (packet.SystemID == 255 && packet.MessageID != MAVLINK_MSG_ID.HEARTBEAT)
                //    Debug.WriteLine($"{packet.MessageID}.{packet.Sequence}.OnNext complete");


                lastSeq = packet.Sequence;
                packetStream.OnNext(packet);

            }
            else //bad packet
            {
                valid = false;

                //if this is a bad packet, we can't use it's sequence #, as we don't know if buffer 
                //is really aligned.

                //badPacksInaRow = (ushort)Math.Abs( lastSeq - packet.Sequence);

                packet.MsgBuffer[0] = 0x0;//clear last start-byte
                //need to resync start of new packet in current buffer!
                fragBuf = packet.MsgBuffer.SkipWhile(b => b != MavStartByte20).ToArray();
                iFrag = 0;
                lenFrag = fragBuf.Length;
            }
            ++packetcount;

            return valid;
        }

        private byte[] ReadSignature()
        {
            var sigBuf = new byte[Constants.MAVLINK_SIGNATURE_BLOCK_LEN];
            Read(sigBuf, 0, Constants.MAVLINK_SIGNATURE_BLOCK_LEN);
            return sigBuf;
        }

        private bool FinishMav20(Packet pack)
        {
            bool validPacket = false;
            int byteCount = 0;
            int payloadLen;
            int packSize, remaining;
            const int headerLength = Constants.MAVLINK_CORE_HEADER_LEN + 1;

            //get the buffer
            var packetBuff = pack.MsgBuffer;
            packetBuff[0] = Constants.MAVLINK_STX;//set the right version start-byte in buffer

            //read rest of header (already read the payload len)
            byteCount += Read(packetBuff, 1, Constants.MAVLINK_CORE_HEADER_LEN);

            payloadLen = packetBuff[1];

            var msgID = pack.MessageID;

            //Debug.WriteLine($"got trunctated msg (v2.0): {msgID}");

            var info = Constants.MAVLINK_MESSAGE_INFOS.FirstOrDefault(m => m.msgid == (uint)msgID);

            //create buffer the right size.
            //entire packet = headerSize + payload + 2 (crc is +2)
            remaining = packSize = payloadLen + Constants.MAVLINK_CORE_HEADER_LEN + 2;

            //            //**TODO: check here for trailing zero's trunctation? (avoid a copy later)
            //            //must check for trunctated packets!  mavlink2.0 will drop trailing 0's....  grrr
            //            if (pack.Truncated)//(info.length > payloadLen))
            //            {
            //#if DEBUG_PRINT
            //                Debug.WriteLine($"got trunctated msg (v2.0): {msgID}, len: {msgbuff[1]}, expected: {info.length}");
            //#endif
            //                ////create a buffer the correct size
            //                packSize += (int)info.length - payloadLen;
            //            }

            packetBuff[0] = Constants.MAVLINK_STX;

            //read the rest of the packet
            byteCount += Read(packetBuff, headerLength, payloadLen + 2);
            totalBytesRx += (uint)byteCount;

            try
            {
                validPacket = packetBuff.crc_validate(msgID, remaining - 2, 1);

                if (!validPacket)
                    Debug.WriteLine($"Seq: {pack.Sequence}");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"error validating mav2.0: {ex}");
                Debug.WriteLine($"msgID: {msgID}");
            }

            if (pack.Truncated)
            {
                int iCrc = headerLength + payloadLen;
                uint jCrc = pack.StandardLength + 1;
                byte tmp = packetBuff[iCrc];
                //move crc bytes to end of un-truncated buffer length
                packetBuff[jCrc + 1] = packetBuff[iCrc + 1];
                packetBuff[jCrc] = tmp;

                //clear moved crc bytes
                packetBuff[iCrc] = 0x0;

                if (jCrc - iCrc > 1) packetBuff[iCrc + 1] = 0x0;
            }

            //read the signature, if signed
            if (validPacket && pack.HasSignature) Read(pack.SigBuffer, 0, pack.SigBuffer.Length);

            return validPacket;
        }

        private bool ReadMav10Packet()
        {
            bool valid = false;
            var packet = Packet.Create();

            if (FinishMav10(packet))
            {
                ++packetcount;
                valid = true;

#if DEBUG_PRINT
                Debug.WriteLine($"got msg (v1.0): {packet.MessageID}");
                Debug.WriteLine($"sequence #: {packet.Sequence}");
#endif
                packetStream.OnNext(packet);
                //Debug.WriteLine($"{packet.MessageID}.{packet.Sequence}.OnNext complete");

                //    if (packetBuff[3] == '3' && packetBuff[4] == 'D')
                //    {
                //        // this is a 3dr radio rssi packet
                //        System.Diagnostics.Debug.WriteLine("this is a 3dr radio rssi packet: "
                //                                        + packetBuff[4].ToString());
                //    }

                //    if (!Enum.IsDefined(typeof(MAVLink.MAVLINK_MSG_ID), packetBuff[4]))
                //    {
                //        //++badPackets;//undefined msg type!
                //        System.Diagnostics.Debug.WriteLine("unknown message type: "
                //                                        + packetBuff[4].ToString());
                //    }

                //ignore these packets... they will come in MAV1.0 even if AP is using MAV2.0
                //will need to do something else for tracking the version if we want to handle these
                //if (MavlinkWireVersion == MavlinkWireVersion.Mavlink20
                //    &&
                //    ((MAVLINK_MSG_ID)packet.MsgBuffer[5] == MAVLINK_MSG_ID.RADIO_STATUS)
                //        || (MAVLINK_MSG_ID)packet.MsgBuffer[5] == MAVLINK_MSG_ID.RADIO)
                //{
                //    return false;
                //}

                // could recycle buffs here (@ end of event task)
            }
            else //bad packet
            {
                valid = false;
                Debug.WriteLine($"bad msg: {(MAVLINK_MSG_ID)packet.MsgBuffer[5]}");

                //clear existing start-byte
                packet.MsgBuffer[0] = 0x0;
                //need to resync start of new packet in current buffer!
                fragBuf = packet.MsgBuffer.SkipWhile(b => b != MavStartByte).ToArray();
                iFrag = 0;
                lenFrag = fragBuf.Length;
            }
            return valid;
        }

        private bool FinishMav10(Packet pack)
        {
            bool validPacket = false;
            int byteCount = 0;
            int payloadLen = ReadByte();//read the payload size

            int packSize;

            //create buffer the right size.
            //entire packet = headerSize + payload + 2 (crc is +2)
            packSize = payloadLen + Constants.MAVLINK_CORE_HEADER_MAVLINK1_LEN + 2;
            //**TODO: re-use buffer to reduce GC!  
            //**TODO: init one buffer big enough for any possible msg.

            var packetBuff = pack.MsgBuffer;// new byte[packSize+1];//+ 1 for start byte
            packetBuff[0] = Constants.MAVLINK_STX_MAVLINK1;
            //store the length val in the buffer
            packetBuff[1] = (byte)payloadLen;

            //read the rest of the packet
            byteCount = Read(packetBuff, 2, packSize - 1);//-1: we already read the payloadLen.
            totalBytesRx += (uint)byteCount;

            try
            {
                validPacket = packetBuff.crc_validate((MAVLINK_MSG_ID)packetBuff[5], packSize - 2, 1);
                //validPacket = crc_validate(packetBuff, packSize - 2);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"error validating mav1.0: {ex}");
                Debug.WriteLine($"msgID: {(MAVLINK_MSG_ID)packetBuff[5]}");
            }

            return validPacket;
        }

        /// <summary>
        /// handles reading from temp buff and the port
        /// </summary>
        /// <param name="peak"></param>
        /// <param name="headerSize"></param>
        /// <param name="packetBuff"></param>
        /// <returns>number of bytes read</returns>
        private int Read(byte[] packetBuff, int startIndex, int dataLength)
        {
            int numBytes = 0;//count bytes read in this call
            int bytesToRead = dataLength;
            int i = startIndex;

            // check a partial buff here for re-sync, instead of the stream

            if (lenFrag != 0 && iFrag < lenFrag)
            {
                bytesToRead = lenFrag - iFrag;

                // make sure frag bffer is not > than destination packet buf
                if (bytesToRead > dataLength)
                    bytesToRead = dataLength;

                Array.Copy(fragBuf, iFrag, packetBuff, startIndex, bytesToRead);

                //update counters and indexes
                numBytes += bytesToRead;
                iFrag += numBytes;
            }

            //
            while (numBytes < dataLength && runRxT)
            {
                //make sure bytes to read is up to date
                bytesToRead = dataLength - numBytes;
                i = startIndex + numBytes;

                try
                {
                    numBytes += myReadStream.Read(packetBuff, i, bytesToRead);
                }
                catch (TimeoutException toex)//catch timeouts.
                {
                    string x = toex.ToString();
                    System.Diagnostics.Debug.WriteLine("timeout reading stream " + toex.ToString());
                }
            }

            totalBytesRx += (uint)numBytes;

            return numBytes;
        }

        /// <summary>
        /// handles reading from tmp buffer and port.
        /// </summary>
        /// <returns></returns>
        private int ReadByte()
        {
            int peak = -1;

            //check a partial buff here for re-sync, instead of the stream

            if (lenFrag != 0 && iFrag < lenFrag)
            {
                peak = fragBuf[iFrag++];
            }
            else
            {
                peak = myReadStream.ReadByte();
                ++totalBytesRx;
            }

            return peak;
        }
        #endregion
    }
}
