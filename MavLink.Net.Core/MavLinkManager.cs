using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;
using Mavlink.Net.Core;

namespace MAVLink
{
    /// <summary>
    /// Provides basic pakcet parsing impl for the MAVlink protocol and provides events for supported 
    /// message types that are received.
    /// http://www.qgroundcontrol.org/mavlink/start
    /// </summary>
    public class MavLinkManager: IDisposable
    {
        public const byte MavStartByte = MAVLink.Constants.MAVLINK_STX_MAVLINK1;//0xFE;
        public const byte MavStartByte20 = Constants.MAVLINK_STX;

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

        public MavlinkWireVersion MavlinkWireVersion
        {
            get => MavlinkWireVersion.Mavlink10;

            protected set
            {
                //Debug.WriteLine($"MavVersion: {value}");

                myVersion = value;

                if (myVersion == MavlinkWireVersion.Mavlink20)
                    myPayloadIndex = 9;//start-byte exclusive
                else
                    myPayloadIndex = 5;
            }
        }

        private MavlinkWireVersion myVersion = MavlinkWireVersion.Mavlink10;

        private volatile int myPayloadIndex = 5; //default starting index for payload for Mavlink1.0 (start-byte exclusive)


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
            public byte SystemID { get { return Packet[2 + Offset]; } }

            /// <summary>
            /// Component ID of the source of msg on sender
            /// </summary>
            public byte ComponentID { get { return Packet[3 + Offset]; } }

            /// <summary>
            /// For tracking packet drops...
            /// </summary>
            public byte SequenceNum { get { return Packet[1 + Offset]; } } 

            public MavlinkWireVersion Version
            {
                get => myVersion;

                internal set
                {
                    myVersion = value;

                    if (myVersion == MavlinkWireVersion.Mavlink10)
                        Offset = 0;
                    else
                        Offset = 3;
                }
            }
            private MavlinkWireVersion myVersion;

            protected volatile int Offset;

            /// <summary>
            /// 
            /// </summary>
            /// <param name="myMsg"></param>
            /// <param name="sourceBuff"> DO NOT INCLUDE start-byte!</param>
            public MavlinkMsgEventArgs(TMavlinkMessageStruct myMsg, byte[] sourceBuff, MavlinkWireVersion version)
            {
                MavLinkMessage = myMsg;
                Version = version;

                //make sure any place holder buffers given are long enough
                if(sourceBuff == null || sourceBuff.Length < Offset)
                {
                    var newBuf = new byte[sourceBuff.Length + Offset];
                    sourceBuff.CopyTo(newBuf, 0);
                    sourceBuff = newBuf;
                }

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

                    if (!MessageFactories.ContainsKey(MAVLINK_MSG_ID.COMMAND_ACK))
                        MessageFactories.TryAdd(MAVLINK_MSG_ID.COMMAND_ACK,
                                    new MavLinkStructFactory(this.RaiseMissionAck));

            }
            remove {  myMissionAckRx -= value; } 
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

                    if (!MessageFactories.ContainsKey(MAVLINK_MSG_ID.COMMAND_ACK))
                        MessageFactories.TryAdd(MAVLINK_MSG_ID.COMMAND_ACK,
                                    new MavLinkStructFactory(this.RaiseCmdAck));

            }
            remove {   myCmdAckRx -= value;  }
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

                    if (!MessageFactories.ContainsKey(MAVLINK_MSG_ID.HEARTBEAT))
                        MessageFactories.TryAdd(MAVLINK_MSG_ID.HEARTBEAT,
                                    new MavLinkStructFactory(this.RaiseHeartbeat));

            }
            remove {  myHeartBeatRx -= value;  }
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

                    if (!MessageFactories.ContainsKey(MAVLINK_MSG_ID.SYS_STATUS))
                        MessageFactories.TryAdd(MAVLINK_MSG_ID.SYS_STATUS,
                                    new MavLinkStructFactory(this.RaiseSysStatus));

            }
            remove {  mySystemStatusRx -= value;  }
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

                    if (!MessageFactories.ContainsKey(MAVLINK_MSG_ID.ATTITUDE))
                        MessageFactories.TryAdd(MAVLINK_MSG_ID.ATTITUDE,
                                    new MavLinkStructFactory(this.RaiseAttitude));

            }
            remove { myAttitudeRx -= value; } 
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

                    if (!MessageFactories.ContainsKey(MAVLINK_MSG_ID.GPS_STATUS))
                        MessageFactories.TryAdd(MAVLINK_MSG_ID.GPS_STATUS,
                                    new MavLinkStructFactory(this.RaiseGpsStatus));

            }
            remove {  myGpsStatusRx -= value;  }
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

                    if (!MessageFactories.ContainsKey(MAVLINK_MSG_ID.GPS_RAW_INT))
                        MessageFactories.TryAdd(MAVLINK_MSG_ID.GPS_RAW_INT,
                                    new MavLinkStructFactory(this.RaiseGpsRawInt));

            }
            remove {  myGpsRawIntRx -= value;  }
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

                    if (!MessageFactories.ContainsKey(MAVLINK_MSG_ID.STATUSTEXT))
                        MessageFactories.TryAdd(MAVLINK_MSG_ID.STATUSTEXT,
                                    new MavLinkStructFactory(this.RaiseStatusTxt));
            }
            remove {  myStatusTextRx -= value;  }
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

                    if (!MessageFactories.ContainsKey(MAVLINK_MSG_ID.SENSOR_OFFSETS))
                        MessageFactories.TryAdd(MAVLINK_MSG_ID.SENSOR_OFFSETS,
                                        new MavLinkStructFactory(this.RaiseSensorOffsets));
            }
            remove {  mySensorOffsetsRx -= value;  }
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

                    if (!MessageFactories.ContainsKey(MAVLINK_MSG_ID.VFR_HUD))
                        MessageFactories.TryAdd(MAVLINK_MSG_ID.VFR_HUD,
                                        new MavLinkStructFactory(this.RaiseVfrHud));
            }
            remove { myVfrHUDRx -= value; } 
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

                    if (!MessageFactories.ContainsKey(MAVLINK_MSG_ID.SCALED_IMU))
                        MessageFactories.TryAdd(MAVLINK_MSG_ID.SCALED_IMU,
                                    new MavLinkStructFactory(this.RaiseScaledImuRx));
            }
            remove {  myScaledImuRx -= value; } 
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

                    if (!MessageFactories.ContainsKey(MAVLINK_MSG_ID.RC_CHANNELS_RAW))
                        MessageFactories.TryAdd(MAVLINK_MSG_ID.RC_CHANNELS_RAW,
                                        new MavLinkStructFactory(this.RaiseRcRawChanRx));
            }
            remove { myRcRawChanRx -= value; } 
        }
        private event MavLinkMessageHandler<mavlink_rc_channels_raw_t> myRcRawChanRx;

        public event MavLinkMessageHandler<mavlink_autopilot_version_t> AutopilotVersionRx
        {
            add
            {
                myAutopilotVersionRx += value;

                    if (!MessageFactories.ContainsKey(MAVLINK_MSG_ID.AUTOPILOT_VERSION))
                        MessageFactories.TryAdd(MAVLINK_MSG_ID.AUTOPILOT_VERSION,
                                        new MavLinkStructFactory(this.RaiseAutoPilotVersion));
            }
            remove { myAutopilotVersionRx -= value; }
        }
        private event MavLinkMessageHandler<mavlink_autopilot_version_t> myAutopilotVersionRx;


        public event MavLinkMessageHandler<mavlink_param_value_t> ParameterRx
        {
            add
            {
                myParamRx += value;

                if (!MessageFactories.ContainsKey(MAVLINK_MSG_ID.PARAM_VALUE))
                    MessageFactories.TryAdd(MAVLINK_MSG_ID.PARAM_VALUE,
                                    new MavLinkStructFactory(this.RaiseParamRx));
            }
            remove { myParamRx -= value; }
        }

        private event MavLinkMessageHandler<mavlink_param_value_t> myParamRx;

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
        private System.Collections.Concurrent.ConcurrentDictionary<MAVLINK_MSG_ID, MavLinkStructFactory > MessageFactories;



        private System.IO.Stream myReadStream;

        //private Thread myReadThread;
        private Task myReadTask;
        #endregion


        #region life cycle methods
        /// <summary>
        /// Need to know where the data is coming from.
        /// </summary>
        /// <param name="srcePort"></param>
        public MavLinkManager()//string server_address = "192.0.0.1", int port = 11000)
        {
            MessageFactories = new System.Collections.Concurrent.ConcurrentDictionary<MAVLINK_MSG_ID, MavLinkStructFactory>();

            //**TODO: listen for autopilot version msg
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

        //**TODO: create a method for correct header size.... 1.0 vs. 2.0

        private void RaiseParamRx(byte[] buffer)
        {
            myParamRx?.Invoke(new MavLink.Net.Core.Parameter(
                                                ByteArrayToStructure<mavlink_param_value_t>(buffer, myPayloadIndex),
                                                buffer,
                                                myVersion));
        }

        private void RaiseAutoPilotVersion(byte[] buffer)
        {
            myAutopilotVersionRx?.Invoke(new MavlinkMsgEventArgs<mavlink_autopilot_version_t>(
                                                ByteArrayToStructure<mavlink_autopilot_version_t>(buffer, myPayloadIndex),
                                                buffer,
                                                myVersion));
        }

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
                                            ByteArrayToStructure<mavlink_mission_ack_t>(buffer, myPayloadIndex);

                myMissionAckRx(new MissionAckventArgs(MavStruct, buffer, myVersion));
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
                                            ByteArrayToStructure<mavlink_scaled_imu_t>(buffer, myPayloadIndex);

                myScaledImuRx(new ScaledIMUEventArgs(MavStruct, buffer, myVersion));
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
                                            ByteArrayToStructure<mavlink_rc_channels_raw_t>(buffer, myPayloadIndex);

                myRcRawChanRx(new RcRawChanEventArgs(MavStruct, buffer, myVersion));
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
                mavlink_vfr_hud_t MavStruct = ByteArrayToStructure<mavlink_vfr_hud_t>(buffer, myPayloadIndex);

                myVfrHUDRx(new VfrHudEventArgs(MavStruct, buffer, myVersion));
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
                                ByteArrayToStructure<mavlink_command_ack_t>(buffer, myPayloadIndex);

                myCmdAckRx(new CmdAckEventArgs(MavStruct, buffer, myVersion));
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
                                ByteArrayToStructure<mavlink_sensor_offsets_t>(buffer, myPayloadIndex);

                mySensorOffsetsRx(new SensorOffsetsEventArgs(MavStruct, buffer, myVersion));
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
                                ByteArrayToStructure<mavlink_attitude_t>(buffer, myPayloadIndex);

                myAttitudeRx(new AttitudeEventArgs(MavStruct, buffer, myVersion));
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
                                        ByteArrayToStructure<MAVLink.mavlink_heartbeat_t>(buffer, myPayloadIndex);

                var hb = new HeartbeatEventArgs(MavStruct, buffer, myVersion);
                myHeartBeatRx(hb);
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
                                            ByteArrayToStructure<mavlink_sys_status_t>(buffer, myPayloadIndex);

                mySystemStatusRx(new SystemStatusEventArgs(MavStruct, buffer, myVersion));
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
                                            ByteArrayToStructure<mavlink_gps_status_t>(buffer, myPayloadIndex);

                myGpsStatusRx(new GpsEventArgs(MavStruct, buffer, myVersion));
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
                                            ByteArrayToStructure<mavlink_gps_raw_int_t>(buffer, myPayloadIndex);

                myGpsRawIntRx(new GpsRawIntEventArgs(MavStruct, buffer, myVersion));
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
                                            ByteArrayToStructure<mavlink_statustext_t>(buffer, myPayloadIndex);

                myStatusTextRx(new StatusTextEventArgs(MavStruct, buffer, myVersion));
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

            //create the Rx thread;
            ReadThreadFactory();

            //set another timer to expire and stop the version request after ~few secs (assume that the AP is v 1.0 if no response)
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

            //reset to Mav1.0?
            this.MavlinkWireVersion = MavlinkWireVersion.Mavlink10;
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
            badPackets = 0;
            packetcount = 0;
            ushort badPacksInaRow = 0;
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
            //before exit...
            //make sure that the flag is set in case of exit for exception.
            runRxT = false;
            readThreadExited = true;//so we know when the thread is finished
            System.Diagnostics.Debug.WriteLine("exiting stream reader thread: " + myReadTask.Id.ToString()); //Thread.CurrentThread.Name);
        }

        private bool ReadMav20Packet()
        {
            bool valid = false;
            byte[] packetBuff;

            if (FinishMav20(out packetBuff))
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
                var msgbuff = packetBuff;
                Task.Run(() =>
                {
                    MavLinkStructFactory fact;
                    var msgID = (MAVLink.MAVLINK_MSG_ID)((packetBuff[8] << 16) + (packetBuff[7] << 8) + packetBuff[6]);

                    Debug.WriteLine($"got msg (v2.0): {msgID}");
                    MessageFactories.TryGetValue(msgID, out fact);
                    fact?.Invoke(msgbuff);
                });

                // could recycle buffs here (@ end of event task)
            }
            else //bad packet
            {
                valid = false;

                //need to resync start of new packet in current buffer!
                fragBuf = packetBuff.SkipWhile(b => b != MavStartByte20).ToArray();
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

        private bool FinishMav20(out byte[] packetBuff)
        {
            bool validPacket = false;
            int byteCount = 0;
            int payloadLen = ReadByte();//read the payload size
            int packSize;

            //create buffer the right size.
            //entire packet = headerSize + payload + 2 (crc is +2)
            packSize = payloadLen + Constants.MAVLINK_CORE_HEADER_LEN + 2;
            //**TODO: re-use buffer to reduce GC!  
            //**TODO: init one buffer big enough for any possible msg.

            packetBuff = new byte[packSize];//+ 1 for start byte

            //store the length val in the buffer
            packetBuff[0] = (byte)payloadLen;

            //read the rest of the packet
            byteCount = Read(packetBuff, 1, packSize - 1);
            totalBytesRx += (uint)byteCount;
            var msgID = (MAVLink.MAVLINK_MSG_ID)((packetBuff[8] << 16) + (packetBuff[7] << 8) + packetBuff[6]);

            try
            {
                validPacket = packetBuff.crc_validate(msgID, packSize - 2);
                //validPacket = crc_validate(packetBuff, packSize - 2);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"error validating mav1.0: {ex}");
                Debug.WriteLine($"msgID: {msgID}");
            }

            return validPacket;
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
                var msgbuff = packetBuff;

                Task.Run(() =>
                {
                    MavLinkStructFactory fact;
                    Debug.WriteLine($"got msg (v.1.0): {(MAVLINK_MSG_ID)msgbuff[4]}");
                    MessageFactories.TryGetValue((MAVLINK_MSG_ID)msgbuff[4], out fact);
                    fact?.Invoke(msgbuff);
                });

                //ignore these packets... they will come in MAV1.0 even if AP is using MAV2.0
                //will need to do somethign else for tracking the version if we want to handle these
                if (myVersion == MavlinkWireVersion.Mavlink20)
                {
                    if ((MAVLINK_MSG_ID)msgbuff[4] == MAVLINK_MSG_ID.RADIO
                        || (MAVLINK_MSG_ID)msgbuff[4] == MAVLINK_MSG_ID.RADIO_STATUS)
                    {
                        return false;
                    }
                }

                // could recycle buffs here (@ end of event task)
            }
            else //bad packet
            {
                valid = false;
                Debug.WriteLine($"bad msg: {(MAVLINK_MSG_ID)packetBuff[4]}");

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
            int payloadLen = ReadByte();//read the payload size
            int packSize;

            //create buffer the right size.
            //entire packet = headerSize + payload + 2 (crc is +2)
            packSize = payloadLen + Constants.MAVLINK_CORE_HEADER_MAVLINK1_LEN + 2;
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
                validPacket = packetBuff.crc_validate((MAVLINK_MSG_ID)packetBuff[4], packSize - 2);
                //validPacket = crc_validate(packetBuff, packSize - 2);
            }
            catch(Exception ex)
            {
                Debug.WriteLine($"error validating mav1.0: {ex}");
                Debug.WriteLine($"msgID: {(MAVLink.MAVLINK_MSG_ID)packetBuff[4]}");
            }

            return validPacket;
        }

        //bool crc_validate(byte[] pBuffer, int dataLength, int startIndex = 0)//, ushort expectedCrcVal)//, bool includeStartByte = false)
        //{
        //    var msgID = (MAVLink.MAVLINK_MSG_ID)pBuffer[4 + startIndex];

        //    if (!Enum.IsDefined(typeof(MAVLink.MAVLINK_MSG_ID), msgID))
        //        return false;


        //    //get the expected crc val.
        //    ushort expectedCrcVal = BitConverter.ToUInt16(pBuffer, dataLength);

        //    //maybe should just return false?
        //    if (dataLength > pBuffer.Length)
        //        throw new ArgumentOutOfRangeException("dataLength",
        //            "length of data is longer than the buffer.");

        //    if (dataLength < 1)
        //        return false;

        //    //get crc seed value

        //    ushort crcTmp = pBuffer.crc_calculate(dataLength, startIndex);
        //    //ushort crcTmp = crc_calculate(pBuffer, dataLength, startIndex);

        //    //**TODO: need to remove hard-coded '4' here, it is MAVlink1.0 header specific
        //    // include the 'secret' crc val for validation
        //    crcTmp = MavlinkCRC.crc_accumulate(MAVLink.Constants.MAVLINK_MESSAGE_INFOS.First(msg => msg.msgid == pBuffer[startIndex + 4]).crc, crcTmp);

        //    //I don't know what this bitmask is for... only checking lower byte?
        //    //crc bytes are reversed!!!!
        //    //if (pBuffer[dataLength] == (crcTmp & 0xff) && pBuffer[dataLength + 1] == (crcTmp >> 8))
        //    if (expectedCrcVal == crcTmp)
        //        return true;
        //    else
        //    {
        //        System.Diagnostics.Debug.WriteLine("crc fail.  calc: " + crcTmp + "  Rx: " + expectedCrcVal);

        //        return false;
        //    }
        //}

        private bool CheckSubscribers(MAVLINK_MSG_ID msgID)
        {
            //lock(MessageFactories)
            //    return MessageFactories.ContainsKey(msgID);

            return MessageFactories.ContainsKey(msgID);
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
        public async void SendMsg<TMavStruct>(System.IO.Stream writeStream, MAVLINK_MSG_ID msgId, TMavStruct payload, int sendCount = 1, int Hz = 20, MavlinkWireVersion format = MavlinkWireVersion.Mavlink10) where TMavStruct: struct
        {
            //**TODO: check MAVLINK_MSG_ID and TMavStruct match?

            if (writeStream == null) return;

            int sleep = (int)(1000 * 1f / Hz);

            //get the packet ( we need a local ref to the array for length)
            //**TODO: need to increment the msg sends for the sequence num.?
            //byte[] packet = GenerateMAVLinkPacket(msgId, payload, sequence++);

            byte[] packet;

            //if the dected version is 2.0, use it no matter what is specified in param?
            if (format != this.MavlinkWireVersion
                && this.MavlinkWireVersion == MavlinkWireVersion.Mavlink20)
            {
                format = MavlinkWireVersion.Mavlink20;
            }

            if (format == MavlinkWireVersion.Mavlink10)
                packet = payload.GenPacket<TMavStruct>(msgId, sequence++);
            else
                packet = payload.GenPacket20<TMavStruct>(msgId, sequence++);


            for (int i = 0; i < sendCount; ++i, ++totalSends)
            {
                if (i > 0)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(sleep)).ConfigureAwait(false);
                    //assumes v 1.0
                    packet[2] = sequence++;
                }
                try
                {
                    //**TODO: fix this mess!

                    Debug.WriteLine($"sending {format} format msg: {msgId}");

                    //lock (this)//we can read and write @ same time... so lock on this for the send...//**TOOD: check might need some validation that we're ok
                    writeStream.Write(packet, 0, packet.Length);
                    writeStream.Flush();
                }
                catch(Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"{nameof(MavLinkManager)}.{nameof(SendMsg)} write error: " + ex);
                }
            }
        }
        private uint totalSends = 0x0;
        private volatile byte sequence = 0x0;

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
    }
}