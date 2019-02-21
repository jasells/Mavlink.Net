using System;
using System.Collections.Generic;
using System.Text;
using MavLink.Net.Core;
using MavLink.Net.Generated;

namespace MavLink.Net.Extensions.PX4
{
    public class PX4Heartbeat : HeartbeatEventArgs
    {
        public PX4Heartbeat(mavlink_heartbeat_t hb, Packet pack) : base(hb, pack)
        {        }

        public PX4Heartbeat(HeartbeatEventArgs hb) : base(hb.MavLinkMessage, null) { Update(hb); }

        /// <summary>
        /// breakout of <see cref="HeartbeatEventArgs.custom_mode"/> 
        /// </summary>
        public PX4MainMode MainMode { get => (PX4MainMode)(custom_mode >> 16 & 0xff); }

        /// <summary>
        /// breakout of <see cref="HeartbeatEventArgs.custom_mode"/> 
        /// </summary>
        public PX4SubModeAuto SubModeAuto { get => (PX4SubModeAuto)(custom_mode >> 24 & 0xff); }

        /// <summary>
        /// breakout of <see cref="HeartbeatEventArgs.custom_mode"/> 
        /// </summary>
        public PX4SubModePosCtl SubModePosCtl { get => (PX4SubModePosCtl)(custom_mode >> 24 & 0xff); }

        /// <summary>
        /// provides equivalent modes to qGroundControl
        /// </summary>
        public PX4CustomModes Px4Mode => (PX4CustomModes)custom_mode;

        public void Update(HeartbeatEventArgs hb)
        {
            MavLinkMessage = hb.MavLinkMessage;
            //Packet = hb.Packet;
            Signature = hb.Signature;
            Version = hb.Version;
            SequenceNum = hb.SequenceNum;
            ComponentID = hb.ComponentID;
            SystemID = hb.SystemID;
            IncompatibilityFlags = hb.IncompatibilityFlags;
            CompatibilityFlags = hb.CompatibilityFlags;
        }
    }
}
