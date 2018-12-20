using MavLink.Net.Core;
using MavLink.Net.Generated;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace MavLink.Net.Extensions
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
        //public ArduMegaHB() : base() { }

        public ArduMegaHB(mavlink_heartbeat_t hb, byte[] buffer )
            : base(hb, buffer)
        { }

        //public ArduMegaHB(HeartbeatEventArgs hb) 
        //    : base(hb.Version)
        //{ }

        public ArduMegaHB(MavLinkManager.MavlinkMsgEventArgs<mavlink_heartbeat_t> hb)
            : base(hb.MavLinkMessage, null)
        {
            ComponentID = hb.ComponentID;
            SystemID = hb.SystemID;
            SequenceNum = hb.SequenceNum;
            Version = hb.Version;
            Signature = hb.Signature;
        }

        public void Update(MavLinkManager.MavlinkMsgEventArgs<mavlink_heartbeat_t> hb)
        {
            Update((HeartbeatEventArgs)hb);
        }

        public void Update(HeartbeatEventArgs hb)
        {
            MavLinkMessage = hb.MavLinkMessage;
            //Packet = hb.Packet;
            Signature = hb.Signature;
            Version = hb.Version;
            SequenceNum = hb.SequenceNum;
            ComponentID = hb.ComponentID;
            SystemID = hb.SystemID;
        }

        /// <summary>
        /// Specific modes for Ardu pilot AP's
        /// </summary>
        public ArduModes ArduMode { get { return (ArduModes)custom_mode; } }

    }

    public class RcRawChanUpdatableArgs : RcRawChanEventArgs
    {
        public RcRawChanUpdatableArgs(MavlinkWireVersion version) : base(version) { }

        public RcRawChanUpdatableArgs(mavlink_rc_channels_raw_t hb, byte[] buffer)
            : base(hb, buffer) { }

        public RcRawChanUpdatableArgs(RcRawChanEventArgs chans  ) 
            : base(chans.MavLinkMessage, null)
        {
            ComponentID = chans.ComponentID;
            SystemID = chans.SystemID;
            SequenceNum = chans.SequenceNum;
            Version = chans.Version;
            Signature = chans.Signature;
        }

        public RcRawChanUpdatableArgs(MavLinkManager.MavlinkMsgEventArgs<mavlink_rc_channels_raw_t> chans)
            : base(chans.MavLinkMessage, null)
        {
            ComponentID = chans.ComponentID;
            SystemID = chans.SystemID;
            SequenceNum = chans.SequenceNum;
            Version = chans.Version;
            Signature = chans.Signature;
        }

        public void Update(MavLinkManager.MavlinkMsgEventArgs<mavlink_rc_channels_raw_t> chans)
        {
            Update((RcRawChanEventArgs)chans);
        }

        public void Update(RcRawChanEventArgs chans)
        {
            //lock (this)//not sure this is needed....
            {
                MavLinkMessage = chans.MavLinkMessage;
                ComponentID = chans.ComponentID;
                SystemID = chans.SystemID;
                SequenceNum = chans.SequenceNum;
                Version = chans.Version;
                Signature = chans.Signature;
            }
        }
    }

    public class IrisRcChanUpdatableArgs : RcChanEventArgs
    {
        public IrisRcChanUpdatableArgs() 
            : this(new mavlink_rc_channels_t(), new byte[10]) { }

        public IrisRcChanUpdatableArgs(mavlink_rc_channels_t chans, byte[] buffer)
            : base(chans, buffer) { }

        public IrisRcChanUpdatableArgs(RcChanEventArgs chans)
            : base(chans.MavLinkMessage, null)
        {
            ComponentID = chans.ComponentID;
            SystemID = chans.SystemID;
            SequenceNum = chans.SequenceNum;
            Version = chans.Version;
            Signature = chans.Signature;
        }

        public IrisRcChanUpdatableArgs(MavLinkManager.MavlinkMsgEventArgs<mavlink_rc_channels_t> chans)
            : base(chans.MavLinkMessage, null)
        {
            ComponentID = chans.ComponentID;
            SystemID = chans.SystemID;
            SequenceNum = chans.SequenceNum;
            Version = chans.Version;
            Signature = chans.Signature;
        }

        public void Update(MavLinkManager.MavlinkMsgEventArgs<mavlink_rc_channels_t> chans)
        {
            Update((RcChanEventArgs)chans);
        }

        public void Update(RcChanEventArgs chans)
        {
            //lock (this)//not sure this is needed....
            {
                MavLinkMessage = chans.MavLinkMessage;
                ComponentID = chans.ComponentID;
                SystemID = chans.SystemID;
                SequenceNum = chans.SequenceNum;
                Version = chans.Version;
                Signature = chans.Signature;
            }
        }

        public ushort Throttle { get { return this.MavLinkMessage.chan3_raw; } }

        public ushort Yaw { get { return this.MavLinkMessage.chan4_raw; } }

        public ushort Pitch { get { return this.MavLinkMessage.chan2_raw; } }

        public ushort Roll { get { return this.MavLinkMessage.chan1_raw; } }

        public IrisController.RcModes Mode
        {
            get
            {
                IrisController.RcModes val =  IrisController.RcModes.Unknown;
                ushort rawVal = MavLinkMessage.chan5_raw;

                if (rawVal < ((ushort)IrisController.RcModes.Stabilize + 5))
                    return IrisController.RcModes.Stabilize;

                if (rawVal < ((ushort)IrisController.RcModes.Loiter + 5))
                    return IrisController.RcModes.Loiter;

                if (rawVal < ((ushort)IrisController.RcModes.Auto + 5))
                    return IrisController.RcModes.Auto;

                if (rawVal < ((ushort)IrisController.RcModes.Stabilize2 + 5))
                    return IrisController.RcModes.Stabilize2;

                if (rawVal < ((ushort)IrisController.RcModes.AltHold + 5))
                    return IrisController.RcModes.AltHold;

                if (rawVal < ((ushort)IrisController.RcModes.RTL + 5))
                    return IrisController.RcModes.RTL;

                return val;
            }
        }

        public ushort ModeRawVal { get { return MavLinkMessage.chan5_raw; } }

        public ushort RawChan6 { get { return MavLinkMessage.chan6_raw; } }
        public ushort RawChan7 { get { return MavLinkMessage.chan7_raw; } }
        public ushort RawChan8 { get { return MavLinkMessage.chan8_raw; } }

    }
}