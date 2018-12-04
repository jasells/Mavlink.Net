using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;

namespace MAVLink
{
    /// <summary>
    /// Provides basic pakcet parsing impl for the MAVlink protocol and provides events for supported 
    /// message types that are received.
    /// http://www.qgroundcontrol.org/mavlink/start
    /// </summary>
    public class MavLinkManager: MAVLink.PacketFactory, IDisposable
    {
        /// <summary>
        /// standard bauds
        /// </summary>
        //public enum bauds { bps115200 = 115200, bps56700 = 56700, bps38400 = 38400, bps19200 = 19200, bps9600 = 9600 };

        /// <summary>
        /// Status of the state of the underlying port.
        /// </summary>
        //public bool IsOpen { get { return myPort.IsOpen; } }
        public bool IsOpen
        {
            get
            {
                if (myReadStream == null)
                    return false;
                else
                    return true;
            }
        } 

        public uint Badpackets { get { return badPackets; } }

        public uint TotalPAckets { get { return packetcount; } }

        /// <summary>
        /// 100% = no dropped packets.
        /// </summary>
        public float LinkQuality { get { return 100-(100f * badPackets / packetcount); } }

        /// <summary>
        /// 
        /// </summary>
        //public event System.IO.Ports.SerialErrorReceivedEventHandler PortError
        //{
        //    add { myPort.ErrorReceived += value; }
        //    remove { myPort.ErrorReceived -= value; }
        //}

        ///// <summary>
        ///// raises a serial port error, if caught internally
        ///// </summary>
        ///// <param name="e"></param>
        //protected void RaisePortError(System.IO.Ports.SerialErrorReceivedEventArgs e)
        //{
        //    if (myPort.ErrorReceived != null)
        //        myPort.ErrorReceived(this, e);
        //}

        #region Mavlink Message Rx events

        /// <summary>
        /// generic container for the MavLink msgs to be passed via events.
        /// </summary>
        /// <typeparam name="TMavlinkMessageStruct"></typeparam>
        public class MavlinkMsgEventArgs<TMavlinkMessageStruct> where TMavlinkMessageStruct: struct
        {
            //**TODO: may need to add a "valid" flag so we can still send msgs that didn't pass crc
            //check for some reason.  This seems to occur frequently, not sure if it is the algo, or
            //some msgs don't have crc???

            /// <summary>
            /// the raw struct of the specific msg type.
            /// </summary>
            public TMavlinkMessageStruct MavLinkMessage { get; protected set; }

            /// <summary>
            /// System Id of msg sender
            /// </summary>
            public byte SystemID { get { return Packet[2]; } }

            /// <summary>
            /// Component ID of the source of msg on sender
            /// </summary>
            public byte ComponentID { get { return Packet[3]; } }

            /// <summary>
            /// For tracking packet drops...
            /// </summary>
            public byte SequenceNum { get { return Packet[1]; } } 

            /// <summary>
            /// 
            /// </summary>
            /// <param name="myMsg"></param>
            /// <param name="sourceBuff"> DO NOT INCLUDE start-byte!</param>
            public MavlinkMsgEventArgs(TMavlinkMessageStruct myMsg, byte[] sourceBuff)
            {
                MavLinkMessage = myMsg;
                Packet = sourceBuff;
            }

            public byte[] Packet { get; protected set; }
        };
        
        /// <summary>
        /// genaeric event handler definition to as prototype for all MavLink messages
        /// </summary>
        /// <typeparam name="TMavlinkMessageType"></typeparam>
        /// <param name="msg"></param>
        public delegate void MavLinkMessageHandler<TMavlinkMessageType>(MavlinkMsgEventArgs<TMavlinkMessageType> msg) where TMavlinkMessageType : struct;

        /// <summary>
        /// raised when a mavlink_mission_ack_t message is received
        /// </summary>
        public event MavLinkMessageHandler<MAVLink.mavlink_mission_ack_t> MissionAckRx
        {
            add
            {
                myMissionAckRx += value;

                lock (MessageFactories)
                    if (!MessageFactories.ContainsKey((byte)MAVLINK_MSG_ID.COMMAND_ACK))
                        MessageFactories.Add((byte)MAVLINK_MSG_ID.COMMAND_ACK,
                                    new MavLinkStructFactory(this.RaiseMissionAck));

            }
            remove { lock (MessageFactories) { myMissionAckRx -= value; } }
        }
        private event MavLinkMessageHandler<mavlink_mission_ack_t> myMissionAckRx;

        /// <summary>
        /// raised when a CMD_ACK message is received
        /// </summary>
        public event MavLinkMessageHandler<MAVLink.mavlink_command_ack_t> CmdAckRx
        {
            add
            {
                myCmdAckRx += value;

                lock (MessageFactories)
                    if (!MessageFactories.ContainsKey((byte)MAVLINK_MSG_ID.COMMAND_ACK))
                        MessageFactories.Add((byte)MAVLINK_MSG_ID.COMMAND_ACK,
                                    new MavLinkStructFactory(this.RaiseCmdAck));

            }
            remove { lock (MessageFactories) { myCmdAckRx -= value; } }
        }
        private event MavLinkMessageHandler<mavlink_command_ack_t> myCmdAckRx;

        /// <summary>
        /// raised when a heartbeat message is received
        /// </summary>
        public event MavLinkMessageHandler<MAVLink.mavlink_heartbeat_t> HeartBeatRx
        {
            add
            {
                myHeartBeatRx += value;

                lock (MessageFactories)
                    if (!MessageFactories.ContainsKey((byte)MAVLINK_MSG_ID.HEARTBEAT))
                        MessageFactories.Add((byte)MAVLINK_MSG_ID.HEARTBEAT,
                                    new MavLinkStructFactory(this.RaiseHeartbeat));

            }
            remove { lock (MessageFactories) { myHeartBeatRx -= value; } }
        }
        private event MavLinkMessageHandler<mavlink_heartbeat_t> myHeartBeatRx;

        /// <summary>
        /// system status msg
        /// </summary>
        public event MavLinkMessageHandler<mavlink_sys_status_t> SystemStatusRx
        {
            add
            {
                mySystemStatusRx += value;

                lock (MessageFactories)
                    if (!MessageFactories.ContainsKey((byte)MAVLINK_MSG_ID.SYS_STATUS))
                        MessageFactories.Add((byte)MAVLINK_MSG_ID.SYS_STATUS,
                                    new MavLinkStructFactory(this.RaiseSysStatus));

            }
            remove { lock (MessageFactories) { mySystemStatusRx -= value; } }
        }
        private event MavLinkMessageHandler<mavlink_sys_status_t> mySystemStatusRx;

        /// <summary>
        /// Raised when Attitude msg received.
        /// //**TODO: make these events run on the thread that assigned the handler...
        /// </summary>
        public event MavLinkMessageHandler<mavlink_attitude_t> AttitudeRx
        {
            add
            {
                myAttitudeRx += value;

                lock (MessageFactories)
                    if (!MessageFactories.ContainsKey((byte)MAVLINK_MSG_ID.ATTITUDE))
                        MessageFactories.Add((byte)MAVLINK_MSG_ID.ATTITUDE,
                                    new MavLinkStructFactory(this.RaiseAttitude));

            }
            remove { lock (MessageFactories) { myAttitudeRx -= value; } }
        }
        private event MavLinkMessageHandler<mavlink_attitude_t> myAttitudeRx;

        /// <summary>
        /// Raised when mavlink_gps_status_t received
        /// </summary>
        public event MavLinkMessageHandler<mavlink_gps_status_t> GpsStatusRx
        {
            add
            {
                myGpsStatusRx += value;

                lock (MessageFactories)
                    if (!MessageFactories.ContainsKey((byte)MAVLINK_MSG_ID.GPS_STATUS))
                        MessageFactories.Add((byte)MAVLINK_MSG_ID.GPS_STATUS,
                                    new MavLinkStructFactory(this.RaiseGpsStatus));

            }
            remove { lock (MessageFactories) { myGpsStatusRx -= value; } }
        }
        private event MavLinkMessageHandler<mavlink_gps_status_t> myGpsStatusRx;

        /// <summary>
        /// Raised when mavlink_gps_raw_int_t received
        /// </summary>
        public event MavLinkMessageHandler<mavlink_gps_raw_int_t> GpsRawIntRx
        {
            add
            {
                myGpsRawIntRx += value;

                lock (MessageFactories)
                    if (!MessageFactories.ContainsKey((byte)MAVLINK_MSG_ID.GPS_RAW_INT))
                        MessageFactories.Add((byte)MAVLINK_MSG_ID.GPS_RAW_INT,
                                    new MavLinkStructFactory(this.RaiseGpsRawInt));

            }
            remove { lock (MessageFactories) { myGpsRawIntRx -= value; } }
        }
        private event MavLinkMessageHandler<mavlink_gps_raw_int_t> myGpsRawIntRx;

        /// <summary>
        /// Raised when MAVLINK_MSG_ID.STATUSTEXT Rx
        /// </summary>
        public event MavLinkMessageHandler<mavlink_statustext_t> StatusTextRx
        {
            add
            {
                myStatusTextRx += value;

                lock (MessageFactories)
                    if (!MessageFactories.ContainsKey((byte)MAVLINK_MSG_ID.STATUSTEXT))
                        MessageFactories.Add((byte)MAVLINK_MSG_ID.STATUSTEXT,
                                    new MavLinkStructFactory(this.RaiseStatusTxt));
            }
            remove { lock (MessageFactories) { myStatusTextRx -= value; } }
        }
        private event MavLinkMessageHandler<mavlink_statustext_t> myStatusTextRx;
 
        
        /// <summary>
        /// Raised when MAVLINK_MSG_ID.SENSOR_OFFSETS Rx
        /// </summary>
        public event MavLinkMessageHandler<mavlink_sensor_offsets_t> SensorOffsetsRx
        {
            add
            {
                mySensorOffsetsRx += value;

                lock (MessageFactories)
                    if (!MessageFactories.ContainsKey((byte)MAVLINK_MSG_ID.SENSOR_OFFSETS))
                        MessageFactories.Add((byte)MAVLINK_MSG_ID.SENSOR_OFFSETS,
                                        new MavLinkStructFactory(this.RaiseSensorOffsets));
            }
            remove { lock (MessageFactories) { mySensorOffsetsRx -= value; } }
        }
        private event MavLinkMessageHandler<mavlink_sensor_offsets_t> mySensorOffsetsRx;

        /// <summary>
        /// Raised when MAVLINK_MSG_ID.SENSOR_OFFSETS Rx
        /// </summary>
        public event MavLinkMessageHandler<mavlink_vfr_hud_t> VfrHUDRx
        {
            add
            {
                myVfrHUDRx += value;

                lock (MessageFactories)
                    if (!MessageFactories.ContainsKey((byte)MAVLINK_MSG_ID.VFR_HUD))
                        MessageFactories.Add((byte)MAVLINK_MSG_ID.VFR_HUD,
                                        new MavLinkStructFactory(this.RaiseVfrHud));
            }
            remove { lock (MessageFactories) { myVfrHUDRx -= value; } }
        }
        private event MavLinkMessageHandler<mavlink_vfr_hud_t> myVfrHUDRx;

        /// <summary>
        /// Raised when MAVLINK_MSG_ID.SCALED_IMU received
        /// </summary>
        public event MavLinkMessageHandler<mavlink_scaled_imu_t> ScaledImuRx
        {
            add 
            {
                myScaledImuRx += value;

                lock (MessageFactories)
                    if (!MessageFactories.ContainsKey((byte)MAVLINK_MSG_ID.SCALED_IMU))
                        MessageFactories.Add((byte)MAVLINK_MSG_ID.SCALED_IMU,
                                    new MavLinkStructFactory(this.RaiseScaledImuRx));
            }
            remove { lock (MessageFactories) { myScaledImuRx -= value; } }
        }
        private event MavLinkMessageHandler<mavlink_scaled_imu_t> myScaledImuRx;

        /// <summary>
        /// Raised when rc raw channel info Rx
        /// </summary>
        public event MavLinkMessageHandler<mavlink_rc_channels_raw_t> RcRawChanRx
        {
            add
            {
                myRcRawChanRx += value;

                lock (MessageFactories)
                    if (!MessageFactories.ContainsKey((byte)MAVLINK_MSG_ID.RC_CHANNELS_RAW))
                        MessageFactories.Add((byte)MAVLINK_MSG_ID.RC_CHANNELS_RAW,
                                        new MavLinkStructFactory(this.RaiseRcRawChanRx));
            }
            remove { lock (MessageFactories) { myRcRawChanRx -= value; } }
        }
        private event MavLinkMessageHandler<mavlink_rc_channels_raw_t> myRcRawChanRx;

        #endregion

        #region private vars
        /// <summary>
        /// a general factory signature...
        /// </summary>
        /// <param name="buffer"></param>
        /// <param name="MavStruct"></param>
        private delegate void MavLinkStructFactory(byte[] buffer);//, out object MavStruct);

        /// <summary>
        /// Holds refs to the different event raising methods, and ensures that the MessageID
        /// received is valid/supported.
        /// </summary>
        private Dictionary<byte, MavLinkStructFactory > MessageFactories;

        //private System.IO.Ports.SerialPort myPort;
        private System.IO.Stream myReadStream;

        //private Thread myReadThread;
        private Task myReadTask;
        #endregion


        //private Task SetupSocketConnection(string server_address, int port)
        //{
        //    return Task.Run(async () =>
        //    {
        //        myReadStream = new Sockets.Plugin.TcpSocketClient();
        //        await myReadStream.ConnectAsync(server_address, 11000);
        //        //await socket_client.ConnectAsync("192.168.137.92", 11000));

        //        StartAsyncRead();
        //    });
        //}

        #region life cycle methods
        /// <summary>
        /// Need to know where the data is coming from.
        /// </summary>
        /// <param name="srcePort"></param>
        public MavLinkManager()//string server_address = "192.0.0.1", int port = 11000)
        {
            MessageFactories = new Dictionary<byte, MavLinkStructFactory>();
        }

        /// <summary>
        /// Finalizer, called by GC.  Probably not necessary.
        /// </summary>
        ~MavLinkManager()
        {
            Dispose(false);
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

                //while (!readThreadExited)
                //    //Thread.Sleep(1);//wait
                //    Task.Delay(TimeSpan.FromMilliseconds(1));

                Close();//try to close the port
                MessageFactories.Clear();//remove event factories, allow mem to reclaim, and prevent rogue read thread.
            }
            else
            {
                //if called from Finalizer(GC), not safe to make calls to other managed types, so
                // just release the refs so GC can clean them up sooner (maybe).
                //myPort = null;
                myReadStream = null;

                //myReadThread = null;
                myReadTask = null;

                MessageFactories = null;
            }
        }


        #endregion

        #region Message event Factories (raise Message events)

        /// <summary>
        /// 
        /// </summary>
        /// <param name="buffer"></param>
        private void RaiseMissionAck(byte[] buffer)
        {
            //raise the event
            if (this.myMissionAckRx != null)
            {
                //call the utility to "cast" the buff to the struct
                //must use start offset = 5 since we don't include the MavStartByte in the buffer.
                mavlink_mission_ack_t MavStruct =
                                            ByteArrayToStructure<mavlink_mission_ack_t>(buffer, 5);

                myMissionAckRx(new MissionAckventArgs(MavStruct, buffer));
            }
        }

        /// <summary>
        /// raises an event when MAVLINK_MSG_ID.ATTITUDE received
        /// </summary>
        /// <param name="buffer"></param>
        private void RaiseScaledImuRx(byte[] buffer)
        {
            //raise the event
            if (this.myScaledImuRx != null)
            {
                //call the utility to "cast" the buff to the struct
                //must use start offset = 5 since we don't include the MavStartByte in the buffer.
                mavlink_scaled_imu_t MavStruct =
                                            ByteArrayToStructure<mavlink_scaled_imu_t>(buffer, 5);

                myScaledImuRx(new ScaledIMUEventArgs(MavStruct, buffer));
            }
        }

        /// <summary>
        /// raises an event when MAVLINK_MSG_ID.ATTITUDE received
        /// </summary>
        /// <param name="buffer"></param>
        private void RaiseRcRawChanRx(byte[] buffer)
        {
            //raise the event
            if (this.myRcRawChanRx != null)
            {
                //call the utility to "cast" the buff to the struct
                //must use start offset = 5 since we don't include the MavStartByte in the buffer.
                mavlink_rc_channels_raw_t MavStruct = 
                                            ByteArrayToStructure<mavlink_rc_channels_raw_t>(buffer, 5);

                myRcRawChanRx(new RcRawChanEventArgs(MavStruct, buffer));
            }
        }

        /// <summary>
        /// raises an event when MAVLINK_MSG_ID.ATTITUDE received
        /// </summary>
        /// <param name="buffer"></param>
        private void RaiseVfrHud(byte[] buffer)
        {
            //raise the event
            if (this.myVfrHUDRx != null)
            {
                //call the utility to "cast" the buff to the struct
                //must use start offset = 5 since we don't include the MavStartByte in the buffer.
                mavlink_vfr_hud_t MavStruct = ByteArrayToStructure<mavlink_vfr_hud_t>(buffer, 5);

                myVfrHUDRx(new VfrHudEventArgs(MavStruct, buffer));
            }
        }

        /// <summary>
        /// raises an event when MAVLINK_MSG_ID.ATTITUDE received
        /// </summary>
        /// <param name="buffer"></param>
        private void RaiseCmdAck(byte[] buffer)
        {
            //raise the event
            if (this.myCmdAckRx != null)
            {
                //call the utility to "cast" the buff to the struct
                //must use start offset = 5 since we don't include the MavStartByte in the buffer.
                mavlink_command_ack_t MavStruct =
                                ByteArrayToStructure<mavlink_command_ack_t>(buffer, 5);

                myCmdAckRx(new CmdAckEventArgs(MavStruct, buffer));
            }
        }

        /// <summary>
        /// raises an event when MAVLINK_MSG_ID.ATTITUDE received
        /// </summary>
        /// <param name="buffer"></param>
        private void RaiseSensorOffsets(byte[] buffer)
        {
            //raise the event
            if (this.mySensorOffsetsRx != null)
            {
                //call the utility to "cast" the buff to the struct
                //must use start offset = 5 since we don't include the MavStartByte in the buffer.
                mavlink_sensor_offsets_t MavStruct =
                                ByteArrayToStructure<mavlink_sensor_offsets_t>(buffer, 5);

                mySensorOffsetsRx(new SensorOffsetsEventArgs(MavStruct, buffer));
            }
        }

        /// <summary>
        /// raises an event when MAVLINK_MSG_ID.ATTITUDE received
        /// </summary>
        /// <param name="buffer"></param>
        private void RaiseAttitude(byte[] buffer)
        {
            //raise the event
            if (this.myAttitudeRx != null)
            {
                //call the utility to "cast" the buff to the struct
                //must use start offset = 5 since we don't include the MavStartByte in the buffer.
                mavlink_attitude_t MavStruct =
                                ByteArrayToStructure<mavlink_attitude_t>(buffer, 5);

                myAttitudeRx(new AttitudeEventArgs(MavStruct, buffer));
            }
        }

        /// <summary>
        /// Creates a heartbeat struct, raises the event
        /// </summary>
        /// <param name="buffer"></param>
        /// <param name="MavStruct"></param>
        private void RaiseHeartbeat(byte[] buffer)//, out object MavStruct)
        {
            //raise the event
            if (this.myHeartBeatRx != null)
            {
                //call the utility to "cast" the buff to the struct
                //must use start offset = 5 since we don't include the MavStartByte in the buffer.
                MAVLink.mavlink_heartbeat_t MavStruct =
                                        ByteArrayToStructure<MAVLink.mavlink_heartbeat_t>(buffer, 5);

                myHeartBeatRx(new HeartbeatEventArgs(MavStruct, buffer));
            }
        }

        /// <summary>
        /// Raisess the System Status event.
        /// </summary>
        /// <param name="buffer"></param>
        private void RaiseSysStatus(byte[] buffer)
        {
            //raise the event
            if (this.mySystemStatusRx != null)
            {
                //call the utility to "cast" the buff to the struct
                MAVLink.mavlink_sys_status_t MavStruct = 
                                            ByteArrayToStructure<mavlink_sys_status_t>(buffer, 5);

                mySystemStatusRx(new SystemStatusEventArgs(MavStruct, buffer));
            }
        }

        /// <summary>
        /// Raisess the System Status event.
        /// </summary>
        /// <param name="buffer"></param>
        private void RaiseGpsStatus(byte[] buffer)
        {
            //raise the event
            if (this.myGpsStatusRx != null)
            {
                //call the utility to "cast" the buff to the struct
                MAVLink.mavlink_gps_status_t MavStruct =
                                            ByteArrayToStructure<mavlink_gps_status_t>(buffer, 5);

                myGpsStatusRx(new GpsEventArgs(MavStruct, buffer));
            }
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="buffer"></param>
        private void RaiseGpsRawInt(byte[] buffer)
        {
            //raise the event
            if (this.myGpsRawIntRx != null)
            {
                //"cast" the buff to the struct
                MAVLink.mavlink_gps_raw_int_t MavStruct =
                                            ByteArrayToStructure<mavlink_gps_raw_int_t>(buffer, 5);

                myGpsRawIntRx(new GpsRawIntEventArgs(MavStruct, buffer));
            }
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="buffer"></param>
        private void RaiseStatusTxt(byte[] buffer)
        {
            //raise the event
            if (this.mySystemStatusRx != null)
            {
                //"cast" the buff to the struct
                MAVLink.mavlink_statustext_t MavStruct =
                                            ByteArrayToStructure<mavlink_statustext_t>(buffer, 5);

                myStatusTextRx(new StatusTextEventArgs(MavStruct, buffer));
            }
        }
        #endregion 
        
        /// <summary>
        /// Closes the underlying port
        /// </summary>
        public void Close()
        {
            StopAsyncRead();
            //myPort.Close();
            myReadStream?.Close();
            myReadStream?.Dispose();
        }

        /// <summary>
        /// number of milliseconds before a time-out occurs on the underlying port during 
        /// read operation.
        /// </summary>
        public int ReadTimeOut
        {
            //get { return myPort.ReadTimeout; }
            //set { myPort.ReadTimeout = value; }
            get { return myReadStream.ReadTimeout; }
            set { myReadStream.ReadTimeout = value; }
        }

        /// <summary>
        /// Reads from the port asyncronously.
        /// </summary>
        public void StartAsyncRead(System.IO.Stream telemetryStream)
        {
            runRxT = true;//set so thread keeps running.

            myReadStream = telemetryStream;

            //re-create the Rx thread;
            ReadThreadFactory();


            //myReadThread.Start();
            //myReadTask.Start();
        }

        /// <summary>
        /// Stops reading from the port, and the events that the worker thread raise.
        /// </summary>
        public void StopAsyncRead()
        {
            runRxT = false;// allow read thread to exit loop
            System.Diagnostics.Stopwatch sw = new System.Diagnostics.Stopwatch();
            sw.Start();

            myReadStream?.Close();

            sw.Stop();
        }

        #region Rx Threading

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

        // some vars for dealing with fragmented data in source stream
        private int iFrag = 0;
        private int lenFrag = 0;
        private byte[] fragBuf = { };


        private bool runRxT;
        private bool readThreadExited;
        volatile private uint badPackets = 0;
        volatile protected uint packetcount = 0;
        volatile private uint totalBytesRx = 0;

        /// <summary>
        /// Method that loops the read thread, reading packets as they arrive.
        /// </summary>
        private void RunReadThread()
        {
            //0xFE(254) is the start-packet flag for MAVlink.
            //const int packetFlag =  0xFE;
            badPackets = 0;
            packetcount = 0;
            //bool badPack = false;
            ushort badPacksInaRow = 0;
            int peak;
            //int packSize;
            //const int headerSize = 5;//place to change the header size, and we can use it for reading
            byte[] packetBuff = null;
            readThreadExited = false;//flag that the thread has started, but not exited the loop
            //int byteCount;
            bool msgHandled = false;
            bool validPacketFound = true;//start as true so we don't count initial sync
            int msgID = -1;

            //myPort.DiscardInBuffer();//clear the buffer
            //socket_client.ReadStream.Flush();

            //while (runRxT && myPort.IsOpen)
            while(runRxT && myReadStream!=null)
            {
                try
                {
                    peak = ReadByte();

                    //check mav1.0
                    if (peak == MavStartByte)
                    {
                        validPacketFound = ReadMav10Packet();

                        //**TODO: try/init 2.0 handshake here?
                    }
                    //else check Mav2.0 
                    else if (peak == MavStartByte20)
                    {
                        validPacketFound = ReadMav20Packet();
                    }

                    if (!validPacketFound)
                    {
                        ++badPacksInaRow;
                        ++badPackets;
                    }
                    else badPacksInaRow = 0;

                }

                catch (Exception ex)
                {
                    //a place to catch with debugger
                    string s = ex.ToString();
                    System.Diagnostics.Debug.WriteLine("error in parsing thread " + myReadTask.Id.ToString());
                    //+ Thread.CurrentThread.Name + ": " + s);

                    Debug.WriteLine($"stack trace: {ex}");
                    //try to re-open.
                    ResetPort();
                    //**TODO: raise an Rx error event...

                    //**TODO: resume? how do we resume?
                }
            }
            //finally
            //before exit...
            {
                //make sure that the flag is set in case of exit for exception.
                runRxT = false;
                //oldBufLen = 0;
                //oldBuff = new byte[oldBufLen];//reset the tmp buffer
                //oldi = oldBufLen;
                readThreadExited = true;//so we know when the thread is finished
                System.Diagnostics.Debug.WriteLine("exiting thread: " + myReadTask.Id.ToString()); //Thread.CurrentThread.Name);
            }
        }

        private bool ReadMav20Packet()
        {
            throw new NotImplementedException();
        }

        private bool ReadMav10Packet()
        {
            bool valid = false;
            byte[] packetBuff;

            if (FinishMav10(out packetBuff))
            {
                ++packetcount;
                valid = true;
                //raise msg events here. (we have a good packet)
#if DEBUG_PRINT
                            //lock (this)
                                System.Diagnostics.Debug.WriteLine("got msg : "
                                                + ((MAVLink.MAVLINK_MSG_ID)packetBuff[4]).ToString());
                            Debug.WriteLine($"sequence #: {packetBuff[1]}");
#endif
                if (MessageFactories.ContainsKey(packetBuff[4]))
                {
                    var msgbuff = packetBuff;
                    Task.Run(() => MessageFactories[msgbuff[4]](msgbuff));

                    // could recycle buffs here (@ end of event task)
                }
            }
            else //bad packet
            {
                valid = false;

                //need to resync start of new packet in current buffer!
                fragBuf = packetBuff.SkipWhile(b => b != MavStartByte).ToArray();
                iFrag = 0;
                lenFrag = fragBuf.Length;
#if DEBUG_PRINT
                            lock (this)//sync debug output
                            {
                                System.Diagnostics.Debug.WriteLine("bad packet count : " + badPackets);
                                System.Diagnostics.Debug.WriteLine("bad packet MSG ID : " + (MAVLink.MAVLINK_MSG_ID)packetBuff[4]);
                                System.Diagnostics.Debug.WriteLine("bad packet raw MSG ID : " + packetBuff[4]);
                            }
#endif
            }//end found start byte 
             //    }
             //}//release lock
#if DEBUG_PRINT
                        //else
                        //{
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
                        //}
#endif
            return valid;
        }

        private bool FinishMav10(out byte[] packetBuff)
        {
            bool validPacket = false;
            int byteCount = 0;
            const int headerSize = 5;//place to change the header size, and we can use it for reading
            int payloadLen = ReadByte();//read the payload size
            int packSize;

            //create buffer the right size.
            //entire packet = headerSize + payload + 2 (crc is +2)
            packSize = payloadLen + headerSize + 2;
            //**TODO: re-use buffer to reduce GC!  
            //**TODO: init one buffer big enough for any possible msg.

            //create buffer the right size.
            //entire packet = headerSize + payload + 2 (crc is +2)
            packSize = payloadLen + headerSize + 2;
            //**TODO: re-use buffer to reduce GC!  
            //**TODO: init one buffer big enough for any possible msg.

            packetBuff = new byte[packSize];//+ 1 for start byte

            //store the length val in the buffer
            packetBuff[0] = (byte)payloadLen;

            //read the rest of the packet
            byteCount = Read(packetBuff, 1, packSize - 1);
            totalBytesRx += (uint)byteCount;

            try
            {
                validPacket = crc_validate(packetBuff, packSize - 2);
            }
            catch(Exception ex)
            {
                Debug.WriteLine($"error validating mav1.0: {ex}");
                Debug.WriteLine($"msgID: {(MAVLink.MAVLINK_MSG_ID)packetBuff[4]}");
            }

            return validPacket;
        }

        private bool CheckSubscribers(byte[] packetBuff)
        {
            lock(MessageFactories)
                return MessageFactories.ContainsKey(packetBuff[4]);
        }

        /// <summary>
        /// resets the port in a thread-safe manner.
        /// </summary>
        private void ResetPort()
        {
#if DEBUG_PRINT
            System.Diagnostics.Debug.WriteLine("Port reset.");
#endif
            //lock (myPort)
            //{
            //    myPort.DiscardInBuffer();
            //    myPort.DiscardOutBuffer();
            //    myPort.Close();
            //    myPort.Open();
            //}
            lock(myReadStream)
            {
                myReadStream.Flush();
                //socket_client.WriteStream.Flush();
            }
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
                    System.Diagnostics.Debug.WriteLine("timeout reading stream "+ toex.ToString());
                }
            }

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

            if(lenFrag != 0 && iFrag < lenFrag)
            {
                peak = fragBuf[iFrag++];
            }
            else
            {
                peak = myReadStream.ReadByte();
            }

            return peak;
        }


        /// <summary>
        /// checks the packet integrity by calculating the crc and comparing to the expected crc
        /// (from the buffer/parameter)
        /// </summary>
        /// <param name="pBuffer"></param>
        /// <param name="startIndex"></param>
        /// <param name="dataLength">length of data in buffer(excluding crc bytes)</param>
        /// <param name="expectedCrcVal"></param>
        /// <returns>false if lenth less than 1 </returns>
        public bool crc_validate(byte[] pBuffer, int dataLength, int startIndex = 0 )//, ushort expectedCrcVal)//, bool includeStartByte = false)
        {
            var msgID = (MAVLink.MAVLINK_MSG_ID)pBuffer[4 + startIndex];

            if (!Enum.IsDefined(typeof(MAVLink.MAVLINK_MSG_ID), msgID))
                return false;


            //get the expected crc val.
            ushort expectedCrcVal = BitConverter.ToUInt16(pBuffer, dataLength);

            //maybe should just return false?
            if (dataLength > pBuffer.Length)
                throw new ArgumentOutOfRangeException("dataLength",
                    "length of data is longer than the buffer.");

            if (dataLength < 1)
                return false;

            //get crc seed value
            
            ushort crcTmp = pBuffer.crc_calculate(dataLength, startIndex);//crc_calculate(pBuffer, dataLength, startIndex);

            //pre-computed crc's are now in the messageInfo obj's
            ////include the specific msg crc in overall packet crc calc.
            //crcTmp = crc_accumulate(MAVLink.Constants.MAVLINK_MESSAGE_CRCS[pBuffer[startIndex + 4]],
            //                        crcTmp);

            //**TODO: need to remove hard-coded '4' here, it is MAVlink1.0 header specific
            crcTmp = crc_accumulate(MAVLink.Constants.MAVLINK_MESSAGE_INFOS.First(msg => msg.msgid == pBuffer[startIndex + 4]).crc, crcTmp);

            //I don't know what this bitmask is for... only checking lower byte?
            //crc bytes are reversed!!!!
            //if (pBuffer[dataLength] == (crcTmp & 0xff) && pBuffer[dataLength + 1] == (crcTmp >> 8))
            if (expectedCrcVal == crcTmp)
                return true;
            else
            {
                System.Diagnostics.Debug.WriteLine("crc fail.  calc: "+crcTmp+ "  Rx: "+expectedCrcVal);
                
                return false;
            }
        }

        /// <summary>
        /// searches for the next start index in an existing buffer.
        /// </summary>
        /// <param name="buff"></param>
        /// <param name="startIndex"></param>
        /// <returns>-1 if not found</returns>
        private int FindNextStartIndex(byte[] buff, int startIndex)
        {
            //value to return
            int rval = -1;

            for(int i=startIndex; i<buff.Length; ++i)
                if (MavStartByte == buff[i])
                {
                    rval = i;
                    break;//Stop searching
                }

            return rval;
        }
        #endregion

        /// <summary>
        /// Sends a message per specified MAVLINK_MSG_ID.  Generics used to aid sending correct payload struct
        /// </summary>
        /// <typeparam name="TMavStruct"></typeparam>
        /// <param name="msgId"></param>
        /// <param name="payload"></param>
        public async void SendMsg<TMavStruct>(System.IO.Stream writeStream, MAVLINK_MSG_ID msgId, TMavStruct payload, int sendCount = 1, int Hz = 20) where TMavStruct: struct
        {
            //**TODO: check MAVLINK_MSG_ID and TMavStruct match?

            //if (!myPort.IsOpen) return;
            if (myReadStream == null) return;

            int sleep = (int)(1000 * 1f / Hz);

            //get the packet ( we need a local ref to the array for length)
            //**TODO: need to increment the msg sends for the sequence num.?
            byte[] packet = GenerateMAVLinkPacket(msgId, payload, sequence++);

            for (int i = 0; i < sendCount; ++i, ++totalSends)
            {
                if(i>0)
                    //Thread.Sleep(sleep);//only sleep if we're repeating, else return to caller
                    await Task.Delay(TimeSpan.FromMilliseconds(sleep)).ConfigureAwait(false);
                try
                {
                    //**TODO: fix this mess!

                    //lock (this)//we can read and write @ same time... so lock on this for the send...//**TOOD: check might need some validation that we're ok
                    await writeStream.WriteAsync(packet, 0, packet.Length);

                    //if(msgId != MAVLINK_MSG_ID.RC_CHANNELS_OVERRIDE)//packet[0] != 254 && packet[1] != 18)
                    //{
                    //    int x = 0;
                    //    x++;
                    //}
                }
                catch(Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine("MavLinkManage.SendMsg() serial write error: " + ex);
                    //myPort.Close();
                    //myPort.Open();
                }
            }
        }
        private uint totalSends = 0x0;
        private byte sequence = 0x0;

        /// <summary>
        /// Create a new mavlink packet object from a byte array as recieved over mavlink
        /// Endianess will be detetected using packet inspection
        /// </summary>
        /// <typeparam name="TMavlinkPacket">The type of mavlink packet to create</typeparam>
        /// <param name="bytearray">The bytes of the mavlink packet</param>
        /// <param name="startoffset">The position in the byte array where the packet starts</param>
        /// <returns>The newly created mavlink packet</returns>
        protected TMavlinkPacket ByteArrayToStructure<TMavlinkPacket>(byte[] bytearray, int startoffset = 6) where TMavlinkPacket : struct
        {
            object newPacket = new TMavlinkPacket();
            ByteArrayToStructure(bytearray, ref newPacket, startoffset);
            return (TMavlinkPacket)newPacket;
        }

        /// <summary>
        /// this is slightly faster than old impl (see commented code).
        /// Only one copy, the old one did 2x copies.
        /// </summary>
        /// <param name="buff"></param>
        /// <param name="obj"></param>
        /// <param name="offset"></param>
        protected void ByteArrayToStructure(byte[] buff, ref object obj, int offset)
        {
            int len = Marshal.SizeOf(obj);
            GCHandle bufHandle = GCHandle.Alloc(buff, GCHandleType.Pinned);//pin the buffer on heap
            //now we can get a ptr to it safely
            IntPtr i = Marshal.UnsafeAddrOfPinnedArrayElement(buff,  offset);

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

        //protected void ByteArrayToStructure(byte[] bytearray, ref object obj, int startoffset)
        //{
        //    int len = Marshal.SizeOf(obj);

        //    IntPtr i = Marshal.AllocHGlobal(len);//allocate unmanaged mem block

        //    try
        //    {
        //        // copy byte array to ptr
        //        Marshal.Copy(bytearray, startoffset, i, len);

        //        // create structure from ptr
        //        obj = Marshal.PtrToStructure(i, obj.GetType());
        //    }
        //    catch (Exception ex)
        //    {
        //        Console.WriteLine("ByteArrayToStructure FAIL " + ex.Message);
        //        Console.WriteLine("struct Type: " + obj.GetType().ToString());
        //        Console.WriteLine("trace : " + ex.StackTrace);
        //    }
        //    finally
        //    {
        //        //free the unmamanaged ptr/mem
        //        Marshal.FreeHGlobal(i);
        //    }
        //}
    }
}