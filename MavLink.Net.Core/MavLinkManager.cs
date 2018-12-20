using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;
using MavLink.Net.Generated;
using MavLink.Net.Core.Serializers;

namespace MavLink.Net.Core
{
    /// <summary>
    /// Provides basic pakcet parsing impl for the MAVlink protocol and provides events for supported 
    /// message types that are received.
    /// http://www.qgroundcontrol.org/mavlink/start
    /// </summary>
    public class MavLinkManager: IDisposable
    {
        public const byte MavStartByte = Constants.MAVLINK_STX_MAVLINK1;//0xFE;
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
            get => myVersion;

            protected set
            {
                //Debug.WriteLine($"MavVersion: {value}");

                myVersion = value;

                //if (myVersion == MavlinkWireVersion.Mavlink20)
                //    myPayloadIndex = Constants.MAVLINK_CORE_HEADER_LEN+1;//start-byte inclusive
                //else
                //    myPayloadIndex = Constants.MAVLINK_CORE_HEADER_MAVLINK1_LEN+1;
            }
        }

        private MavlinkWireVersion myVersion = MavlinkWireVersion.Mavlink10;

        //private volatile int myPayloadIndex = Constants.MAVLINK_CORE_HEADER_MAVLINK1_LEN+1; //default starting index for payload for Mavlink1.0 (start-byte exclusive)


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
        public class MavlinkMsgEventArgs<TMavlinkMessageStruct> where TMavlinkMessageStruct : struct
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
            public byte SystemID { get; set; }

            /// <summary>
            /// Component ID of the source of msg on sender
            /// </summary>
            public byte ComponentID { get; set; }

            public MAVLINK_MSG_ID MessageID { get; internal protected set; }

            public IncompatibilityFlags IncompatibilityFlags { get; set; }

            public byte CompatibilityFlags { get; set; }

            /// <summary>
            /// For tracking packet drops...
            /// </summary>
            public byte SequenceNum { get; set; }

            public MavlinkWireVersion Version
            {
                get => myVersion;

                internal protected set
                {
                    myVersion = value;

                    //if (myVersion == MavlinkWireVersion.Mavlink10)
                    //    Offset = 01;
                    //else
                    //    Offset = 3;
                }
            }
            private MavlinkWireVersion myVersion;

            protected int Offset { get => (myVersion == MavlinkWireVersion.Mavlink20) ? 3 : 1; }

            /// <summary>
            /// 
            /// </summary>
            /// <param name="myMsg"></param>
            /// <param name="sourceBuff"> DO NOT INCLUDE start-byte!</param>
            public MavlinkMsgEventArgs(TMavlinkMessageStruct myMsg, MAVLINK_MSG_ID msgID, byte[] sourceBuff)
            {
                MavLinkMessage = myMsg;
                MessageID = msgID;
                
                //make sure any place holder buffers given are long enough
                if (sourceBuff == null || sourceBuff.Length < Offset)
                {
                    int val = sourceBuff != null? sourceBuff.Length: Constants.MAVLINK_CORE_HEADER_LEN;
                    var newBuf = new byte[ Offset + val];
                    sourceBuff?.CopyTo(newBuf, 0);
                    sourceBuff = newBuf;
                }

                Version = sourceBuff[0] != 0 ? (MavlinkWireVersion)sourceBuff[0] : MavlinkWireVersion.Mavlink10;

                if (Version == MavlinkWireVersion.Mavlink20)
                {
                    IncompatibilityFlags = (IncompatibilityFlags)sourceBuff[2];
                    CompatibilityFlags = sourceBuff[3];
                }

                SequenceNum = sourceBuff[1 + Offset];
                SystemID = sourceBuff[2 + Offset];
                ComponentID = sourceBuff[3 + Offset];
                //Packet = sourceBuff;
            }

            //if we get rid of this property, it will be easier to recycle buffers!
            //public byte[] Packet { get; protected set; }

            public SignatureBlock Signature { get; internal protected set; }

            public bool HasSignature { get => Signature != null; }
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
        public event MavLinkMessageHandler<mavlink_mission_ack_t> MissionAckRx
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
        public event MavLinkMessageHandler<mavlink_command_ack_t> CmdAckRx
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
        public event MavLinkMessageHandler<mavlink_heartbeat_t> HeartBeatRx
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

        /// <summary>
        /// Raised when rc raw channel info Rx
        /// </summary>
        public event MavLinkMessageHandler<mavlink_rc_channels_t> RcChanRx
        {
            add
            {
                myRcChanRx += value;

                if (!MessageFactories.ContainsKey(MAVLINK_MSG_ID.RC_CHANNELS))
                    MessageFactories.TryAdd(MAVLINK_MSG_ID.RC_CHANNELS,
                                    new MavLinkStructFactory(this.RaiseRcChanRx));
            }
            remove { myRcChanRx -= value; }
        }
        private event MavLinkMessageHandler<mavlink_rc_channels_t> myRcChanRx;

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
        private delegate void MavLinkStructFactory(byte[] buffer, byte[] rawSignature = null);//, out object MavStruct);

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

        private void RaiseParamRx(byte[] buffer, byte[] rawSignature)
        {
            myParamRx?.Invoke(new MavLink.Net.Core.Parameter(
                                ByteArrayToStructure<mavlink_param_value_t>(buffer, GetPayloadOffset(buffer[0])),
                                buffer)
            { Signature = rawSignature?.DeserializeSignature(buffer) });
        }

        private void RaiseAutoPilotVersion(byte[] buffer, byte[] rawSignature)
        {
            myAutopilotVersionRx?.Invoke(new MavlinkMsgEventArgs<mavlink_autopilot_version_t>(
                                            ByteArrayToStructure<mavlink_autopilot_version_t>(buffer, GetPayloadOffset(buffer[0])),
                                            MAVLINK_MSG_ID.AUTOPILOT_VERSION,
                                            buffer)
            { Signature = rawSignature?.DeserializeSignature(buffer) });
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="buffer"></param>
        private void RaiseMissionAck(byte[] buffer, byte[] rawSignature)
        {
            //raise the event
            if (this.myMissionAckRx != null)
            {
                //call the utility to "cast" the buff to the struct
                //must use start offset = 5 since we don't include the MavStartByte in the buffer.
                mavlink_mission_ack_t MavStruct =
                                            ByteArrayToStructure<mavlink_mission_ack_t>(buffer, GetPayloadOffset(buffer[0]));

                myMissionAckRx(new MissionAckventArgs(MavStruct, buffer) { Signature = rawSignature?.DeserializeSignature(buffer) });
            }
        }

        /// <summary>
        /// raises an event when MAVLINK_MSG_ID.ATTITUDE received
        /// </summary>
        /// <param name="buffer"></param>
        private void RaiseScaledImuRx(byte[] buffer, byte[] rawSignature)
        {
            //raise the event
            if (this.myScaledImuRx != null)
            {
                //call the utility to "cast" the buff to the struct
                //must use start offset = 5 since we don't include the MavStartByte in the buffer.
                mavlink_scaled_imu_t MavStruct =
                                            ByteArrayToStructure<mavlink_scaled_imu_t>(buffer, GetPayloadOffset(buffer[0]));

                myScaledImuRx(new ScaledIMUEventArgs(MavStruct, buffer) { Signature = rawSignature?.DeserializeSignature(buffer) });
            }
        }

        /// <summary>
        /// raises an event when MAVLINK_MSG_ID.ATTITUDE received
        /// </summary>
        /// <param name="buffer"></param>
        private void RaiseRcRawChanRx(byte[] buffer, byte[] rawSignature)
        {
            //raise the event
            if (this.myRcRawChanRx != null)
            {
                //call the utility to "cast" the buff to the struct
                //must use start offset = 5 since we don't include the MavStartByte in the buffer.
                mavlink_rc_channels_raw_t MavStruct = 
                                            ByteArrayToStructure<mavlink_rc_channels_raw_t>(buffer, GetPayloadOffset(buffer[0]));

                myRcRawChanRx(new RcRawChanEventArgs(MavStruct, buffer) { Signature = rawSignature?.DeserializeSignature(buffer) });
            }
        }

        private void RaiseRcChanRx(byte[] buffer, byte[] rawSignature)
        {
            myRcChanRx?.Invoke(new RcChanEventArgs(
                                    ByteArrayToStructure<mavlink_rc_channels_t>(buffer, GetPayloadOffset(buffer[0])),
                                    buffer)
            { Signature = rawSignature?.DeserializeSignature(buffer) });
        }

        /// <summary>
        /// raises an event when MAVLINK_MSG_ID.ATTITUDE received
        /// </summary>
        /// <param name="buffer"></param>
        private void RaiseVfrHud(byte[] buffer, byte[] rawSignature)
        {
            VfrHudEventArgs args;
            //raise the event
            myVfrHUDRx?.Invoke(args = new VfrHudEventArgs(
                                    ByteArrayToStructure<mavlink_vfr_hud_t>(buffer, GetPayloadOffset(buffer[0])),
                                    buffer)
            { Signature = rawSignature?.DeserializeSignature(buffer) });
        }

        /// <summary>
        /// raises an event when MAVLINK_MSG_ID.ATTITUDE received
        /// </summary>
        /// <param name="buffer"></param>
        private void RaiseCmdAck(byte[] buffer, byte[] rawSignature)
        {
            //raise the event
            if (this.myCmdAckRx != null)
            {
                //call the utility to "cast" the buff to the struct
                //must use start offset = 5 since we don't include the MavStartByte in the buffer.
                mavlink_command_ack_t MavStruct =
                                ByteArrayToStructure<mavlink_command_ack_t>(buffer, GetPayloadOffset(buffer[0]));

                myCmdAckRx(new CmdAckEventArgs(MavStruct, buffer) { Signature = rawSignature?.DeserializeSignature(buffer) });
            }
        }

        /// <summary>
        /// raises an event when MAVLINK_MSG_ID.ATTITUDE received
        /// </summary>
        /// <param name="buffer"></param>
        private void RaiseSensorOffsets(byte[] buffer, byte[] rawSignature)
        {
            //raise the event
            if (this.mySensorOffsetsRx != null)
            {
                //call the utility to "cast" the buff to the struct
                //must use start offset = 5 since we don't include the MavStartByte in the buffer.
                mavlink_sensor_offsets_t MavStruct =
                                ByteArrayToStructure<mavlink_sensor_offsets_t>(buffer, GetPayloadOffset(buffer[0]));

                mySensorOffsetsRx(new SensorOffsetsEventArgs(MavStruct, buffer) { Signature = rawSignature?.DeserializeSignature(buffer) });
            }
        }

        /// <summary>
        /// raises an event when MAVLINK_MSG_ID.ATTITUDE received
        /// </summary>
        /// <param name="buffer"></param>
        private void RaiseAttitude(byte[] buffer, byte[] rawSignature)
        {
            //raise the event
            if (this.myAttitudeRx != null)
            {
                //call the utility to "cast" the buff to the struct
                //must use start offset = 5 since we don't include the MavStartByte in the buffer.
                mavlink_attitude_t MavStruct =
                                ByteArrayToStructure<mavlink_attitude_t>(buffer, GetPayloadOffset(buffer[0]));

                myAttitudeRx(new AttitudeEventArgs(MavStruct, buffer) { Signature = rawSignature?.DeserializeSignature(buffer) });
            }
        }

        /// <summary>
        /// Creates a heartbeat struct, raises the event
        /// </summary>
        /// <param name="buffer"></param>
        /// <param name="MavStruct"></param>
        private void RaiseHeartbeat(byte[] buffer, byte[] rawSignature)//, out object MavStruct)
        {
            //raise the event
            myHeartBeatRx?.Invoke(new HeartbeatEventArgs(
                                        ByteArrayToStructure<mavlink_heartbeat_t>(buffer, GetPayloadOffset(buffer[0])),
                                        buffer)
                                    {
                                        Signature = rawSignature?.DeserializeSignature(buffer)
                                    });
        }

        /// <summary>
        /// Raisess the System Status event.
        /// </summary>
        /// <param name="buffer"></param>
        private void RaiseSysStatus(byte[] buffer, byte[] rawSignature)
        {
            //raise the event
            if (this.mySystemStatusRx != null)
            {
                //call the utility to "cast" the buff to the struct
                mavlink_sys_status_t MavStruct = 
                                            ByteArrayToStructure<mavlink_sys_status_t>(buffer, GetPayloadOffset(buffer[0]));

                mySystemStatusRx(new SystemStatusEventArgs(MavStruct, buffer) { Signature = rawSignature?.DeserializeSignature(buffer) });
            }
        }

        /// <summary>
        /// Raisess the System Status event.
        /// </summary>
        /// <param name="buffer"></param>
        private void RaiseGpsStatus(byte[] buffer, byte[] rawSignature)
        {
            //raise the event
            if (this.myGpsStatusRx != null)
            {
                //call the utility to "cast" the buff to the struct
                mavlink_gps_status_t MavStruct =
                                            ByteArrayToStructure<mavlink_gps_status_t>(buffer, GetPayloadOffset(buffer[0]));

                myGpsStatusRx(new GpsEventArgs(MavStruct, buffer) { Signature = rawSignature?.DeserializeSignature(buffer) });
            }
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="buffer"></param>
        private void RaiseGpsRawInt(byte[] buffer, byte[] rawSignature)
        {
            //raise the event
            if (this.myGpsRawIntRx != null)
            {
                //"cast" the buff to the struct
                mavlink_gps_raw_int_t MavStruct =
                                            ByteArrayToStructure<mavlink_gps_raw_int_t>(buffer, GetPayloadOffset(buffer[0]));

                myGpsRawIntRx(new GpsRawIntEventArgs(MavStruct, buffer) { Signature = rawSignature?.DeserializeSignature(buffer) });
            }
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="buffer"></param>
        private void RaiseStatusTxt(byte[] buffer, byte[] rawSignature)
        {
            //raise the event
            if (this.mySystemStatusRx != null)
            {
                //"cast" the buff to the struct
                mavlink_statustext_t MavStruct =
                                            ByteArrayToStructure<mavlink_statustext_t>(buffer, GetPayloadOffset(buffer[0]));

                myStatusTextRx(new StatusTextEventArgs(MavStruct, buffer) { Signature = rawSignature?.DeserializeSignature(buffer) });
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
        private bool runRxT;
        private bool readThreadExited;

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

        #endregion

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
            byte[] packetBuff;

            if (FinishMav20(out packetBuff))
            {
                ++packetcount;
                valid = true;

                var msgbuff = packetBuff;
                byte[] sig = null;

                //**TODO: check for signature block here
                if(((IncompatibilityFlags)msgbuff[2]).HasFlag(IncompatibilityFlags.Signature))
                {
                    sig = ReadSignature();
                }

                //*TODO: this needs to be in a grown-up thread to maintain msg sequence
                // and properly check timestamps of signed packets.  Use a concurrent queue to 
                // create a pipeline instead of doing read & validation/eventdispatch on a single thread.
                Task.Run(() =>
                {
                    MavLinkStructFactory fact;
                    //read an int, starting 1-byte *before* the msgID in the buffer,
                    //then shift one byte to get the 3-byte ID (assuming little-endian)
                    var msgID = (MAVLINK_MSG_ID)(BitConverter.ToUInt32(msgbuff, 6) >> 8);

#if DEBUG_PRINT
                    Debug.WriteLine($"got msg (v2.0): {msgID}");
                    Debug.WriteLine($"sequence #: {packetBuff[4]}");
#endif
                    //sig?.DeserializeSignature();
                    MessageFactories.TryGetValue(msgID, out fact);
                    fact?.Invoke(msgbuff, sig);
                });

                // could recycle buffs here (@ end of event task)
            }
            else //bad packet
            {
                valid = false;

                packetBuff[0] = 0x0;//clear last start-byte
                //need to resync start of new packet in current buffer!
                fragBuf = packetBuff.SkipWhile(b => b != MavStartByte20).ToArray();
                iFrag = 0;
                lenFrag = fragBuf.Length;
            }

            return valid;
        }

        private byte[] ReadSignature()
        {
            var sigBuf = new byte[Constants.MAVLINK_SIGNATURE_BLOCK_LEN];
            Read(sigBuf, 0, Constants.MAVLINK_SIGNATURE_BLOCK_LEN);
            return sigBuf;
        }

        private System.Collections.Concurrent.ConcurrentStack<byte[]> myHeaders = new System.Collections.Concurrent.ConcurrentStack<byte[]>();

        private bool FinishMav20(out byte[] packetBuff)
        {
            bool validPacket = false, truncated = false;
            int byteCount = 0;
            int payloadLen;// = ReadByte();//read the payload size
            int packSize, remaining;

            //**TODO: re-use buffer to reduce GC!  
            //**TODO: init one buffer big enough for any possible msg.?
            byte[] header;

            if (!myHeaders.TryPop(out header))
                header = new byte[Constants.MAVLINK_CORE_HEADER_LEN+1];

            //read reast of header (already read the payload len)
            byteCount += Read(header, 1, Constants.MAVLINK_CORE_HEADER_LEN);

            payloadLen = header[1];

            //read an int, starting 1-byte *before* the msgID in the buffer,
            //then shift one byte to get the 3-byte ID (assuming little-endian)
            var msgID = (MAVLINK_MSG_ID)(BitConverter.ToUInt32(header, 6) >> 8);

            //Debug.WriteLine($"got trunctated msg (v2.0): {msgID}");

            var info = Constants.MAVLINK_MESSAGE_INFOS.FirstOrDefault(m => m.msgid == (uint)msgID);

            //create buffer the right size.
            //entire packet = headerSize + payload + 2 (crc is +2)
            remaining = packSize = payloadLen + Constants.MAVLINK_CORE_HEADER_LEN + 2;

            //**TODO: check here for trailing zero's trunctation? (avoid a copy later)
            //must check for trunctated packets!  mavlink2.0 will drop trailing 0's....  grrr
            if (truncated = info.length > payloadLen)
            {
#if DEBUG_PRINT
                Debug.WriteLine($"got trunctated msg (v2.0): {msgID}, len: {msgbuff[1]}, expected: {info.length}");
#endif
                ////create a buffer the correct size
                packSize += (int)info.length - payloadLen;
            }

            packetBuff = new byte[packSize + 1];//+ 1 for start byte

            header.CopyTo(packetBuff, 0);
            myHeaders.Push(header);

            packetBuff[0] = Constants.MAVLINK_STX;

            //read the rest of the packet
            byteCount += Read(packetBuff, header.Length, payloadLen+2);
            totalBytesRx += (uint)byteCount;

            try
            {
                validPacket = packetBuff.crc_validate(msgID, remaining - 2, 1);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"error validating mav2.0: {ex}");
                Debug.WriteLine($"msgID: {msgID}");
            }

            if(truncated)
            {
                var crc = header.Length + payloadLen;
                //move crc bytes to end of buffer
                packetBuff[packetBuff.Length - 2] = packetBuff[crc];
                packetBuff[packetBuff.Length - 1] = packetBuff[crc + 1];
                packetBuff[crc] = 0x0;
                packetBuff[crc+1] = 0x0;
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

                var msgbuff = packetBuff;

                Task.Run(() =>
                {
                    MavLinkStructFactory fact;
#if DEBUG_PRINT
                    Debug.WriteLine($"got msg (v1.0): {(MAVLINK_MSG_ID)msgbuff[5]}");
                    Debug.WriteLine($"sequence #: {packetBuff[2]}");
#endif
                    MessageFactories.TryGetValue((MAVLINK_MSG_ID)msgbuff[5], out fact);
                    fact?.Invoke(msgbuff);
                });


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
                if (myVersion == MavlinkWireVersion.Mavlink20 
                    &&
                    ((MAVLINK_MSG_ID)msgbuff[5] == MAVLINK_MSG_ID.RADIO_STATUS)
                        || (MAVLINK_MSG_ID)msgbuff[5] == MAVLINK_MSG_ID.RADIO)
                {
                    return false;
                }

                // could recycle buffs here (@ end of event task)
            }
            else //bad packet
            {
                valid = false;
                Debug.WriteLine($"bad msg: {(MAVLINK_MSG_ID)packetBuff[5]}");

                //clear existing start-byte
                packetBuff[0] = 0x0;
                //need to resync start of new packet in current buffer!
                fragBuf = packetBuff.SkipWhile(b => b != MavStartByte).ToArray();
                iFrag = 0;
                lenFrag = fragBuf.Length;
            }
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

            packetBuff = new byte[packSize+1];//+ 1 for start byte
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
            catch(Exception ex)
            {
                Debug.WriteLine($"error validating mav1.0: {ex}");
                Debug.WriteLine($"msgID: {(MAVLINK_MSG_ID)packetBuff[5]}");
            }

            return validPacket;
        }
#endregion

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

            if(lenFrag != 0 && iFrag < lenFrag)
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
        static protected TMavlinkPacket ByteArrayToStructure<TMavlinkPacket>(byte[] bytearray, int startoffset = 6) where TMavlinkPacket : struct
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
        static protected void ByteArrayToStructure(byte[] buff, ref object obj, int offset)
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

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private static int GetPayloadOffset(byte version)
        {
            if (version == (byte)MavlinkWireVersion.Mavlink20)
                return Constants.MAVLINK_CORE_HEADER_LEN + 1;
            else
                return Constants.MAVLINK_CORE_HEADER_MAVLINK1_LEN + 1;
        }
    }
}