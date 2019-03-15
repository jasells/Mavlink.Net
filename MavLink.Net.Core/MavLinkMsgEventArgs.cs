using MavLink.Net.Core;
using MavLink.Net.Core.Serializers;
using MavLink.Net.Generated;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace MavLink.Net.Core
{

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
        public TMavlinkMessageStruct MavLinkMessage { get => rawMsg; protected set => rawMsg = value; }
        protected TMavlinkMessageStruct rawMsg;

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

        /// <summary>
        /// 
        /// </summary>
        /// <param name="myMsg"></param>
        protected internal MavlinkMsgEventArgs(TMavlinkMessageStruct myMsg, MAVLINK_MSG_ID msgID, Packet pack)
            : this(myMsg, pack)
        {
            MessageID = msgID;
        }

        internal MavlinkMsgEventArgs(Packet p) : this(p.Deserialize<TMavlinkMessageStruct>(), p) { }

        public MavlinkMsgEventArgs(TMavlinkMessageStruct msg, Packet pack)
        {
            MavLinkMessage = msg;

            if (pack == null) return;

            MessageID = pack.MessageID;
            Version = pack.MavlinkVersion;
            SequenceNum = pack.Sequence;
            ComponentID = pack.ComponentID;
            SystemID = pack.SystemID;
            IncompatibilityFlags = pack.IncompatibilityFlags;
            CompatibilityFlags = pack.CompatibilityFlags;

            Signature = pack.SigBuffer?.DeserializeSignature(pack.MsgBuffer);
        }

        public SignatureBlock Signature { get; internal protected set; }

        public bool HasSignature { get => Signature != null; }
    };

    /// <summary>
    /// specific class that exposes/transforms the values in the raw struct, and can be passed by ref.
    /// Also allows use with System.Windows.Forms.PropertyGrid or other data binding display controls
    /// </summary>
    public class MissionAckEventArgs : MavlinkMsgEventArgs<mavlink_mission_ack_t>
    {
        /// <summary>
        /// default ctor that creates an empty msg
        /// </summary>
        public MissionAckEventArgs(MavlinkWireVersion version)
            : base(new mavlink_mission_ack_t(), MAVLINK_MSG_ID.MISSION_ACK, null)
        { }

        public MissionAckEventArgs(mavlink_mission_ack_t msg, Packet packet)
            : base(msg, packet)
        { }

        internal MissionAckEventArgs(Packet p) : base(p.Deserialize<mavlink_mission_ack_t>(), p) { }

        //private const float radToDeg = (float)(180 / Math.PI);

        /// <summary>
        /// Response of trying to set a mission waypoint
        /// </summary>
        public MAV_MISSION_RESULT Result { get { return (MAV_MISSION_RESULT)MavLinkMessage.type; } }

        public MAV_MISSION_TYPE MissionType { get => (MAV_MISSION_TYPE)MavLinkMessage.mission_type; set => rawMsg.mission_type = (byte)value; }

        /// <summary>
        /// For keeping track of if the error result is due to ACK timeout on GCS side,
        /// or if Result was actully Rx over the datalink
        /// </summary>
        public bool TimedOut { get; set; } = false;

        public override string ToString() => $"Mission Ack: {MissionType}, {Result}, {nameof(TimedOut)}: {TimedOut}";
    }

    /// <summary>
    /// sent MAV -> GCS for a particular MissionItem to be sent to MAV 
    /// </summary>
    public class MissionRequestEventArgs : MavlinkMsgEventArgs<mavlink_mission_request_int_t>
    {
        /// <summary>
        /// default ctor that creates an empty msg
        /// </summary>
        public MissionRequestEventArgs(MavlinkWireVersion version)
            : base(new mavlink_mission_request_int_t(), MAVLINK_MSG_ID.MISSION_REQUEST_INT, null)
        {
        }

        public MissionRequestEventArgs(mavlink_mission_request_int_t msg, Packet packet)
            : base(msg, packet)
        {
        }

        internal MissionRequestEventArgs(Packet p) : base(p.Deserialize<mavlink_mission_request_int_t>(), p) { }

        public MAV_MISSION_TYPE MissionType { get => (MAV_MISSION_TYPE)MavLinkMessage.mission_type; }

        /// <summary>
        /// the mission item # being requested by MAV
        /// </summary>
        public ushort MissionIndex => MavLinkMessage.seq;
    }

        /// <summary>
        /// specific class that exposes/transforms the values in the raw struct, and can be passed by ref.
        /// Also allows use with System.Windows.Forms.PropertyGrid or other data binding display controls
        /// </summary>
        public class ScaledIMUEventArgs : MavlinkMsgEventArgs<mavlink_scaled_imu_t>
    {
        /// <summary>
        /// default ctor that creates an empty msg
        /// </summary>
        public ScaledIMUEventArgs( )
            : base(new mavlink_scaled_imu_t(), MAVLINK_MSG_ID.SCALED_IMU, null )        { }

        public ScaledIMUEventArgs(mavlink_scaled_imu_t imu, Packet pack)
            : base(imu, pack)        { }

        internal ScaledIMUEventArgs(Packet p) : base(p.Deserialize<mavlink_scaled_imu_t>(), p) { }
        //private const float radToDeg = (float)(180 / Math.PI);


        /// <summary>
        /// mg's
        /// </summary>
        public short xAccel { get { return MavLinkMessage.xacc; } }

        /// <summary>
        /// mg's
        /// </summary>
        public short yAccel { get { return MavLinkMessage.yacc; } }

        /// <summary>
        /// mg's
        /// </summary>
        public short zAccel { get { return MavLinkMessage.zacc; } }

        /// <summary>
        /// mrad/sec angular vel
        /// </summary>
        public short xGyro { get { return MavLinkMessage.xgyro; } }

        /// <summary>
        /// mrad/sec angular vel
        /// </summary>
        public short yGyro { get { return MavLinkMessage.ygyro; } }

        /// <summary>
        /// mrad/sec angular vel
        /// </summary>
        public short zGyro { get { return MavLinkMessage.zgyro; } }
    }
    
    /// <summary>
    /// specific class that exposes/transforms the values in the raw struct, and can be passed by ref.
    /// Also allows use with System.Windows.Forms.PropertyGrid or other data binding display controls
    /// </summary>
    public class AttitudeEventArgs: MavlinkMsgEventArgs<mavlink_attitude_t>
    {
        /// <summary>
        /// default ctor that creates an empty msg
        /// </summary>
        public AttitudeEventArgs(MavlinkWireVersion version)
            : base(new mavlink_attitude_t(), MAVLINK_MSG_ID.ATTITUDE, null)
        { }

        public AttitudeEventArgs( Packet packet)
            : base(packet.Deserialize<mavlink_attitude_t>(), MAVLINK_MSG_ID.ATTITUDE, packet)
        {        }

        private const float radToDeg = (float)(180 / Math.PI);

        /// <summary>
        /// degrees
        /// </summary>
        virtual public float pitch { get { return MavLinkMessage.pitch * radToDeg; } }

        /// <summary>
        /// degrees
        /// </summary>
        virtual public float roll { get { return MavLinkMessage.roll * radToDeg; } }

        /// <summary>
        /// degrees
        /// </summary>
        virtual public float yaw { get { return MavLinkMessage.yaw * radToDeg; } }
    }

    /// <summary>
    /// packages the raw RC controller values.
    /// </summary>
    public class RcRawChanEventArgs : MavlinkMsgEventArgs<mavlink_rc_channels_raw_t>
    {
        /// <summary>
        /// default ctor that creates an empty msg
        /// </summary>
        public RcRawChanEventArgs(MavlinkWireVersion version)
            : base(new mavlink_rc_channels_raw_t(), MAVLINK_MSG_ID.RC_CHANNELS_RAW, null)
        { }

        public RcRawChanEventArgs(mavlink_rc_channels_raw_t rawChans, Packet packet)
            : base(rawChans, MAVLINK_MSG_ID.RC_CHANNELS_RAW, packet )
        { }

        internal RcRawChanEventArgs(Packet p) : base(p.Deserialize<mavlink_rc_channels_raw_t>(), p) { }

        /// <summary>
        /// microsecs 1000 to 2000 ushort.MaxValue == unused
        /// </summary>
        public ushort chan1_raw { get { return MavLinkMessage.chan1_raw; } }

        /// <summary>
        /// microsecs 1000 to 2000 ushort.MaxValue == unused
        /// </summary>
        public ushort chan2_raw { get { return MavLinkMessage.chan2_raw; } }

        /// <summary>
        /// microsecs 1000 to 2000 ushort.MaxValue == unused
        /// </summary>
        public ushort chan3_raw { get { return MavLinkMessage.chan3_raw; } }

        /// <summary>
        /// microsecs 1000 to 2000 ushort.MaxValue == unused
        /// </summary>
        public ushort chan4_raw { get { return MavLinkMessage.chan4_raw; } }

        /// <summary>
        /// microsecs 1000 to 2000 ushort.MaxValue == unused
        /// </summary>
        public ushort chan5_raw { get { return MavLinkMessage.chan5_raw; } }

        /// <summary>
        /// microsecs 1000 to 2000 ushort.MaxValue == unused
        /// </summary>
        public ushort chan6_raw { get { return MavLinkMessage.chan6_raw; } }

        /// <summary>
        /// microsecs 1000 to 2000 ushort.MaxValue == unused
        /// </summary>
        public ushort chan7_raw { get { return MavLinkMessage.chan7_raw; } }

        /// <summary>
        /// microsecs 1000 to 2000 ushort.MaxValue == unused
        /// </summary>
        public ushort chan8_raw { get { return MavLinkMessage.chan8_raw; } }

        /// <summary>
        /// ms since boot
        /// </summary>
        public uint time_boot_ms { get { return MavLinkMessage.time_boot_ms; } }
    }

    public class RcChanEventArgs : MavlinkMsgEventArgs<mavlink_rc_channels_t>
    {
        /// <summary>
        /// default ctor that creates an empty msg
        /// </summary>
        public RcChanEventArgs( )
            : base(new mavlink_rc_channels_t(), MAVLINK_MSG_ID.RC_CHANNELS, null)
        { }

        public RcChanEventArgs(mavlink_rc_channels_t chans, Packet packet)
            : base(chans, MAVLINK_MSG_ID.RC_CHANNELS, packet)
        { }

        internal RcChanEventArgs(Packet p) : base(p.Deserialize<mavlink_rc_channels_t>(), p) { }

        /// <summary>
        /// microsecs 1000 to 2000 ushort.MaxValue == unused
        /// </summary>
        public ushort chan1_raw { get { return MavLinkMessage.chan1_raw; } }

        /// <summary>
        /// microsecs 1000 to 2000 ushort.MaxValue == unused
        /// </summary>
        public ushort chan2_raw { get { return MavLinkMessage.chan2_raw; } }

        /// <summary>
        /// microsecs 1000 to 2000 ushort.MaxValue == unused
        /// </summary>
        public ushort chan3_raw { get { return MavLinkMessage.chan3_raw; } }

        /// <summary>
        /// microsecs 1000 to 2000 ushort.MaxValue == unused
        /// </summary>
        public ushort chan4_raw { get { return MavLinkMessage.chan4_raw; } }

        /// <summary>
        /// microsecs 1000 to 2000 ushort.MaxValue == unused
        /// </summary>
        public ushort chan5_raw { get { return MavLinkMessage.chan5_raw; } }

        /// <summary>
        /// microsecs 1000 to 2000 ushort.MaxValue == unused
        /// </summary>
        public ushort chan6_raw { get { return MavLinkMessage.chan6_raw; } }

        /// <summary>
        /// microsecs 1000 to 2000 ushort.MaxValue == unused
        /// </summary>
        public ushort chan7_raw { get { return MavLinkMessage.chan7_raw; } }

        /// <summary>
        /// microsecs 1000 to 2000 ushort.MaxValue == unused
        /// </summary>
        public ushort chan8_raw { get { return MavLinkMessage.chan8_raw; } }

        /// <summary>
        /// ms since boot
        /// </summary>
        public uint time_boot_ms { get { return MavLinkMessage.time_boot_ms; } }
    }



    /// <summary>
    /// specific class that exposes/transforms the values from the raw struct, and can be passed by ref.
    /// Also allows use with System.Windows.Forms.PropertyGrid or other data binding display controls
    /// </summary>
    public class CmdAckEventArgs : MavlinkMsgEventArgs<mavlink_command_ack_t>
    {
        public CmdAckEventArgs()
            : base(new mavlink_command_ack_t(), MAVLINK_MSG_ID.COMMAND_ACK, null)
        { }

        public CmdAckEventArgs(mavlink_command_ack_t ack, Packet packet)
            : base(ack, MAVLINK_MSG_ID.COMMAND_ACK, packet)
        { }

        internal CmdAckEventArgs(Packet p) : this(p.Deserialize<mavlink_command_ack_t>(), p) { }

        /// <summary>
        /// Result from a cmd in the ACK msg
        /// </summary>
        public MAV_RESULT Result { get { return (MAV_RESULT)MavLinkMessage.result; } }

        /// <summary>
        /// The originating command 
        /// </summary>
        public MAV_CMD Command { get { return (MAV_CMD)MavLinkMessage.command; } }
    }

    /// <summary>
    /// specific class that exposes/transforms the values from the raw struct, and can be passed by ref.
    /// Also allows use with System.Windows.Forms.PropertyGrid or other data binding display controls
    /// </summary>
    public class SystemStatusEventArgs : MavlinkMsgEventArgs<mavlink_sys_status_t>
    {
        public SystemStatusEventArgs( )
            : base(new mavlink_sys_status_t(), MAVLINK_MSG_ID.SYS_STATUS , null)
        { }

        public SystemStatusEventArgs(Packet packet)
            : base(packet.Deserialize<mavlink_sys_status_t>(), MAVLINK_MSG_ID.SYS_STATUS, packet)        { }

        /// <summary>
        /// %
        /// </summary>
        virtual public byte battery_remaining { get { return MavLinkMessage.battery_remaining; } }

        /// <summary>
        /// Volts
        /// </summary>
        virtual public float batteryVolts { get { return MavLinkMessage.voltage_battery / 1000.0f; } }

        /// <summary>
        /// Battery current, in milliamperes  -10: autopilot does not measure the current
        /// </summary>
        public int BattCurrent_mA { get { return MavLinkMessage.current_battery*10; } }

        /// <summary>
        /// Battery current, in Amps  -0.1: autopilot does not measure the current
        /// </summary>
        public float BattCurrent_A { get { return MavLinkMessage.current_battery / 100f; } }
    }

    /// <summary>
    /// general HeartBeat msg wrapper.  Child types can extend to provide custom impl
    /// for the custom_mode.
    /// </summary>
    public class HeartbeatEventArgs : MavlinkMsgEventArgs<mavlink_heartbeat_t>
    {

        //public HeartbeatEventArgs(MavlinkWireVersion version)
        //    : base(new mavlink_heartbeat_t(), MAVLINK_MSG_ID.HEARTBEAT, new byte[] { 0, 0, 0, 0 })
        //{
        //    ComponentID = 0;
        //}

        public HeartbeatEventArgs(mavlink_heartbeat_t hb, Packet pack)
            :base(hb, pack)
        { }

        internal HeartbeatEventArgs(Packet p) : base(p.Deserialize<mavlink_heartbeat_t>(), p) { }

        public uint custom_mode { get { return MavLinkMessage.custom_mode; } }

        public MAV_MODE_FLAG_DECODE_POSITION Mode { get { return (MAV_MODE_FLAG_DECODE_POSITION)MavLinkMessage.custom_mode; } }

        public MAV_TYPE type { get { return (MAV_TYPE)MavLinkMessage.type; } }

        public MAV_STATE system_status { get { return (MAV_STATE)MavLinkMessage.system_status; } }

        public MAV_MODE_FLAG system_Mode { get { return (MAV_MODE_FLAG)MavLinkMessage.base_mode; } }

        public byte mavlink_version { get { return MavLinkMessage.mavlink_version; } }

        public MAV_AUTOPILOT Autopilot => (MAV_AUTOPILOT)MavLinkMessage.autopilot;
    }

    

    /// <summary>
    /// holds the GPS data Rx from the UAS.
    /// </summary>
    public class GpsEventArgs : MavlinkMsgEventArgs<mavlink_gps_status_t>
    {
                
        public GpsEventArgs(MavlinkWireVersion version)
            : base(new mavlink_gps_status_t(), MAVLINK_MSG_ID.GPS_STATUS, null)
        { }

        public GpsEventArgs(Packet packet)
            :base(packet.Deserialize<mavlink_gps_status_t>(), MAVLINK_MSG_ID.GPS_STATUS, packet)
        { }

        public byte satellites_visible { get { return MavLinkMessage.satellites_visible; } }

        /// <summary>
        /// Signal/noise dB?
        /// </summary>
        public byte[] SatelliteSNR { get { return MavLinkMessage.satellite_snr; } }

        /// <summary>
        ///true : used, false not used
        /// </summary>
        public bool[] satellite_used
        {
            get
            {
//                int len = System.Runtime.InteropServices.Marshal.SizeOf(MavLinkMessage.satellite_used);
                int len = MavLinkMessage.satellite_used.Length;
                bool[] vals = new bool[len];
                //IntPtr ptr = System.Runtime.InteropServices.Marshal.AllocHGlobal(len); ; 

                for (int i = 0; i < len; ++i)
                    vals[i] = (MavLinkMessage.satellite_used[i]==0x01);

                //try
                //{
                //    vals = (bool[])System.Runtime.InteropServices.Marshal.PtrToStructure(ptr, vals.GetType());
                //    //System.Runtime.InteropServices.Marshal.Copy(MavLinkMessage
                //}
                //catch (Exception e)
                //{
                //    string es = e.ToString();
                //}
                //finally
                //{
                //    System.Runtime.InteropServices.Marshal.FreeHGlobal(ptr);
                //}

                return vals;
            }
        }
    }


    /// <summary>
    /// holds the GPS data Rx from the UAS.
    /// </summary>
    public class GpsRawIntEventArgs : MavlinkMsgEventArgs<mavlink_gps_raw_int_t>
    {
        /// <summary>
        /// MavLink specified fix-type for gps.
        /// </summary>
        //public enum GpsFixType : byte
        //{
        //    NoFix = 0,
        //    NoFix1 = 1,
        //    Fix2D = 2,
        //    Fix3D = 3
        //}


        public GpsRawIntEventArgs( )
            : base(new mavlink_gps_raw_int_t(), MAVLINK_MSG_ID.GPS_RAW_INT, null)
        {  } 

        public GpsRawIntEventArgs(mavlink_gps_raw_int_t gps, Packet packet)
            : base(gps, MAVLINK_MSG_ID.GPS_RAW_INT , packet)
        { }

        internal GpsRawIntEventArgs(Packet p) : this(p.Deserialize<mavlink_gps_raw_int_t>(), p) { }

        /// <summary>
        /// If unknown = 255
        /// </summary>
        public byte satellites_visible { get { return MavLinkMessage.satellites_visible; } }

        /// <summary>
        /// position fix quality
        /// </summary>
        public GPS_FIX_TYPE Fix { get { return (GPS_FIX_TYPE)MavLinkMessage.fix_type; } }

        /// <summary> Timestamp (microseconds since UNIX epoch or microseconds since system boot) </summary>
        public UInt64 time_usec { get { return MavLinkMessage.time_usec; } }
        /// <summary> Latitude (WGS84), in degrees </summary>
        public double lat { get { return this.MavLinkMessage.lat / (Math.Pow(10, 7)); } }
        /// <summary> Longitude (WGS84), in degrees  </summary>
        public double lon { get { return this.MavLinkMessage.lon / (Math.Pow(10, 7)); } }
        /// <summary> Altitude (WGS84), in meters (positive for up) </summary>
        public double alt { get { return this.MavLinkMessage.alt / (1000f); } }

        /// <summary> GPS HDOP horizontal dilution of position in cm (m*100). If unknown, set to: UINT16_MAX </summary>
        public UInt16 eph { get { return this.MavLinkMessage.eph; } }
        
        /// <summary> GPS VDOP vertical dilution of position in cm (m*100). If unknown, set to: UINT16_MAX </summary>
        public UInt16 epv { get { return this.MavLinkMessage.epv; } }

        /// <summary> GPS ground speed (m/s ). If unknown, set to: UINT16_MAX </summary>
        public float vel { get { return this.MavLinkMessage.vel/100f; } }

        /// <summary>
        /// True if vel != UInt16.MaxValue
        /// </summary>
        public bool velValid { get { return this.MavLinkMessage.vel != UInt16.MaxValue; } }

        /// <summary> Course over ground (NOT heading, but direction of movement) in degrees * 100, 0.0..359.99 degrees. If unknown, set to: UINT16_MAX </summary>
        public float cog { get { return this.MavLinkMessage.cog / (100f); } }

        /// <summary>
        /// True if cog != UInt16.MaxValue
        /// </summary>
        public bool cogValid { get { return this.MavLinkMessage.cog != UInt16.MaxValue;} }
    }

    /// <summary>
    /// holds the statustext data Rx from the UAS.
    /// </summary>
    public class StatusTextEventArgs : MavlinkMsgEventArgs<mavlink_statustext_t>
    {
        public StatusTextEventArgs( )
            : base(new mavlink_statustext_t(), MAVLINK_MSG_ID.STATUSTEXT, null )
        { }

        public StatusTextEventArgs(Packet packet)
            : base(packet.Deserialize< mavlink_statustext_t>(), MAVLINK_MSG_ID.STATUSTEXT, packet)
        { }

        /// <summary>
        /// MAV_SEVERITY reported
        /// </summary>
        public MAV_SEVERITY Severity { get { return (MAV_SEVERITY)MavLinkMessage.severity; } }

        /// <summary>
        /// ASCII text sent in the msg (removes any null chars '\0')
        /// </summary>
        public string StatusTxt
        {
            get { return ((UTF8Encoding.UTF8.GetString(MavLinkMessage.text, 0, MavLinkMessage.text.Length).Split('\0'))[0]); }
            set => rawMsg.text = UTF8Encoding.UTF8.GetBytes(value);
        }
    }


    /// <summary>
    /// holds the sensor offsets data Rx from the UAS.
    /// </summary>
    public class SensorOffsetsEventArgs : MavlinkMsgEventArgs<mavlink_sensor_offsets_t>
    {
        public SensorOffsetsEventArgs( )
            : base(new mavlink_sensor_offsets_t(), MAVLINK_MSG_ID.SENSOR_OFFSETS , null)
        { }

        public SensorOffsetsEventArgs(mavlink_sensor_offsets_t offsets, Packet packet)
            : base(offsets, MAVLINK_MSG_ID.SENSOR_OFFSETS, packet)
        { }

        /// <summary>
        /// mag offset reported from system (radians)
        /// </summary>
        public float mag_declination { get { return MavLinkMessage.mag_declination; } }

        /// <summary>
        /// raw pressure from barometer
        /// </summary>
        public int Pressure { get { return MavLinkMessage.raw_press; } }

        /// <summary>
        /// raw temp from barometer
        /// </summary>
        public int Temp { get { return MavLinkMessage.raw_temp; } }
    }

    /// <summary>
    /// holds the sensor offsets data Rx from the UAS.
    /// </summary>
    public class VfrHudEventArgs : MavlinkMsgEventArgs<mavlink_vfr_hud_t>
    {
        public VfrHudEventArgs( )
            : base(new mavlink_vfr_hud_t(), MAVLINK_MSG_ID.VFR_HUD, null )
        { }

        public VfrHudEventArgs( Packet packet)
            : base(packet.Deserialize< mavlink_vfr_hud_t>(), MAVLINK_MSG_ID.VFR_HUD, packet)
        { }

        /// <summary>
        /// airspeed m/s
        /// </summary>
        public float airspeed { get { return MavLinkMessage.airspeed; } }

        /// <summary>
        /// 0-100%
        /// </summary>
        public ushort throttle { get { return MavLinkMessage.throttle; } }

        /// <summary>
        /// heading 0-360 0=N Compass units, not mag
        /// </summary>
        public short heading { get { return MavLinkMessage.heading; } }
        
        /// <summary>
        /// ground speed m/s
        /// </summary>
        public float groundspeed { get { return MavLinkMessage.groundspeed; } }
        
        /// <summary>
        /// climbrate m/s
        /// </summary>
        public float climbRate { get { return MavLinkMessage.climb; } }

        /// <summary>
        /// current MSL altitude, in meters
        /// </summary>
        public float Alt { get { return MavLinkMessage.alt; } }
    }
}