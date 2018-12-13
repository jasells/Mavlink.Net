using Mavlink.Net.Core;
using MAVLink;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace MAVLink
{
    /// <summary> used with Cmd PREFLIGHT_REBOOT_SHUTDOWN and mavlink_command_long_t </summary>
    public enum RebootShutdown : byte
    {
        DoNothing = 0,
        Reboot = 1,
        Shutdown = 2
    };

    /// <summary> used with Cmd PREFLIGHT_SET_SENSOR_OFFSETS </summary>
    public enum SensorOffsetTargetComponentID : byte
    {
        accelerometer = 1,
        magnetometer = 2,
        barometer = 3,
        opticalFlow = 4
    };

    /// <summary> used with mavlink_mission_item_t </summary>
    public enum AutoContinueModes : byte
    {
        /// <summary>
        /// do nothing after the waypoint 
        /// </summary>
        No = 0,
        /// <summary>
        /// Go to next WP after this one (if loiter time set, then after ploiter time exp)
        /// </summary>
        Yes = 1,
        /// <summary>
        /// Guided mode: used to tell the MAV to go to this WP now??;
        /// the specified WP is not part of a "mission script"
        /// </summary>
        Guided = 2
    };

    /// <summary> Specific modes for Ardu pilot AP's  </summary>
    public enum ArduModes : uint
    {
        Stabilize = 0,
        Acro = 1,
        AltHold = 2,
        Auto = 3,
        Guided = 4,
        Loiter = 5,
        /// <summary> return to launch  </summary>
        RTL = 6,
        Circle = 7,
        Position = 8,
        Land = 9,
        OF_Loiter = 10,
        ToyA = 11,
        ToyM = 12,
        Sport = 13
    }

    /// <summary>
    /// specfic heartbeat impl for ArduMga AP's
    /// </summary>
    public class ArduMegaHB : HeartbeatEventArgs
    {
        public ArduMegaHB(MavlinkWireVersion version) : base(version) { }

        public ArduMegaHB(mavlink_heartbeat_t hb, byte[] buffer, MavlinkWireVersion version)
            : base(hb, buffer, version)
        { }

        public ArduMegaHB(HeartbeatEventArgs hb) 
            : base(hb.MavLinkMessage, hb.Packet, hb.Version)
        { }

        public ArduMegaHB(MavLinkManager.MavlinkMsgEventArgs<mavlink_heartbeat_t> hb)
            : base(hb.MavLinkMessage, hb.Packet, hb.Version)
        { }

        public void Update(MavLinkManager.MavlinkMsgEventArgs<mavlink_heartbeat_t> hb)
        {
            Update((HeartbeatEventArgs)hb);
        }

        public void Update(HeartbeatEventArgs hb)
        {
            MavLinkMessage = hb.MavLinkMessage;
            Packet = hb.Packet;
            Version = hb.Version;
        }

        /// <summary>
        /// Specific modes for Ardu pilot AP's
        /// </summary>
        public ArduModes ArduMode { get { return (ArduModes)custom_mode; } }

    }

    public class RcRawChanUpdatableArgs : RcRawChanEventArgs
    {
        public RcRawChanUpdatableArgs(MavlinkWireVersion version) : base(version) { }

        public RcRawChanUpdatableArgs(mavlink_rc_channels_raw_t hb, byte[] buffer, MavlinkWireVersion version)
            : base(hb, buffer, version) { }

        public RcRawChanUpdatableArgs(RcRawChanEventArgs chans, MavlinkWireVersion version) 
            : base(chans.MavLinkMessage, chans.Packet, version)
        { }

        public RcRawChanUpdatableArgs(MavLinkManager.MavlinkMsgEventArgs<mavlink_rc_channels_raw_t> chans, MavlinkWireVersion version)
            : base(chans.MavLinkMessage, chans.Packet, version)
        { }

        public void Update(MavLinkManager.MavlinkMsgEventArgs<mavlink_rc_channels_raw_t> chans)
        {
            Update((RcRawChanEventArgs)chans);
        }

        public void Update(RcRawChanEventArgs chans)
        {
            lock (this)//not sure this is needed....
            {
                MavLinkMessage = chans.MavLinkMessage;
                Packet = chans.Packet;
            }
        }
    }

    public class IrisRcChanUpdatableArgs : MavLinkManager.MavlinkMsgEventArgs<mavlink_rc_channels_raw_t>
    {
        public IrisRcChanUpdatableArgs(MavlinkWireVersion version) 
            : this(new mavlink_rc_channels_raw_t(), new byte[3], version) { }

        public IrisRcChanUpdatableArgs(mavlink_rc_channels_raw_t hb, byte[] buffer, MavlinkWireVersion version)
            : base(hb, buffer, version) { }

        public IrisRcChanUpdatableArgs(RcRawChanEventArgs chans, MavlinkWireVersion version)
            : base(chans.MavLinkMessage, chans.Packet, version)
        { }

        public IrisRcChanUpdatableArgs(MavLinkManager.MavlinkMsgEventArgs<mavlink_rc_channels_raw_t> chans)
            : base(chans.MavLinkMessage, chans.Packet, chans.Version)
        { }

        public void Update(MavLinkManager.MavlinkMsgEventArgs<mavlink_rc_channels_raw_t> chans)
        {
            Update((RcRawChanEventArgs)chans);
        }

        public void Update(RcRawChanEventArgs chans)
        {
            lock (this)//not sure this is needed....
            {
                MavLinkMessage = chans.MavLinkMessage;
                Packet = chans.Packet;
            }
        }

        public ushort Throttle { get { return this.MavLinkMessage.chan3_raw; } }

        public ushort Yaw { get { return this.MavLinkMessage.chan4_raw; } }

        public ushort Pitch { get { return this.MavLinkMessage.chan2_raw; } }

        public ushort Roll { get { return this.MavLinkMessage.chan1_raw; } }

        public MAVLink.Extensions.IrisController.RcModes Mode
        {
            get
            {
                MAVLink.Extensions.IrisController.RcModes val =
                                    Extensions.IrisController.RcModes.Unknown;
                ushort rawVal = MavLinkMessage.chan5_raw;

                if (rawVal < ((ushort)MAVLink.Extensions.IrisController.RcModes.Stabilize + 5))
                    return MAVLink.Extensions.IrisController.RcModes.Stabilize;

                if (rawVal < ((ushort)MAVLink.Extensions.IrisController.RcModes.Loiter + 5))
                    return MAVLink.Extensions.IrisController.RcModes.Loiter;

                if (rawVal < ((ushort)MAVLink.Extensions.IrisController.RcModes.Auto + 5))
                    return MAVLink.Extensions.IrisController.RcModes.Auto;

                if (rawVal < ((ushort)MAVLink.Extensions.IrisController.RcModes.Stabilize2 + 5))
                    return MAVLink.Extensions.IrisController.RcModes.Stabilize2;

                if (rawVal < ((ushort)MAVLink.Extensions.IrisController.RcModes.AltHold + 5))
                    return MAVLink.Extensions.IrisController.RcModes.AltHold;

                if (rawVal < ((ushort)MAVLink.Extensions.IrisController.RcModes.RTL + 5))
                    return MAVLink.Extensions.IrisController.RcModes.RTL;

                return val;
            }
        }

        public ushort ModeRawVal { get { return MavLinkMessage.chan5_raw; } }

        public ushort RawChan6 { get { return MavLinkMessage.chan6_raw; } }
        public ushort RawChan7 { get { return MavLinkMessage.chan7_raw; } }
        public ushort RawChan8 { get { return MavLinkMessage.chan8_raw; } }

    }
}