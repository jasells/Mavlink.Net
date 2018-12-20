using MavLink.Net.Core;
using MavLink.Net.Generated;
using System;
using System.Collections.Generic;
using System.Text;

namespace MavLink.Net.Extensions
{
    public class ArduPilotVersion: MavLinkManager.MavlinkMsgEventArgs<mavlink_autopilot_version_t>
    {
        /// <summary>
        /// default ctor that creates an empty msg
        /// </summary>
        public ArduPilotVersion()
            : base(new mavlink_autopilot_version_t(), MAVLINK_MSG_ID.AUTOPILOT_VERSION, new byte[] { 0, 0, 0, 0 })
        { }

        public ArduPilotVersion(mavlink_autopilot_version_t ver, byte[] buffer)
            : base(ver, MAVLINK_MSG_ID.AUTOPILOT_VERSION, buffer)
        { }

        public ArduPilotVersion(MavLinkManager.MavlinkMsgEventArgs<mavlink_autopilot_version_t> ver)
            : this(ver.MavLinkMessage, null)
        {
            ComponentID = ver.ComponentID;
            SystemID = ver.SystemID;
            Version = ver.Version;
            SequenceNum = ver.SequenceNum;
            Signature = ver.Signature;
        }

        public byte Major { get => BitConverter.GetBytes(MavLinkMessage.flight_sw_version)[3]; }// >> 24; }// Packet [((Packet[0] == (byte)MavlinkWireVersion.Mavlink20 ? Constants.MAVLINK_CORE_HEADER_LEN : Constants.MAVLINK_CORE_HEADER_MAVLINK1_LEN) + 1) + 17]; }
        public byte Minor { get => BitConverter.GetBytes(MavLinkMessage.flight_sw_version)[2]; }//(MavLinkMessage.flight_sw_version >> 16) & 0xff; }//((Packet[0] == (byte)MavlinkWireVersion.Mavlink20 ? Constants.MAVLINK_CORE_HEADER_LEN : Constants.MAVLINK_CORE_HEADER_MAVLINK1_LEN) + 1) + 18]; }
        public byte Rev { get => BitConverter.GetBytes(MavLinkMessage.flight_sw_version)[1]; }//(MavLinkMessage.flight_sw_version >> 8) & 0xff; }//Packet[((Packet[0] == (byte)MavlinkWireVersion.Mavlink20 ? Constants.MAVLINK_CORE_HEADER_LEN : Constants.MAVLINK_CORE_HEADER_MAVLINK1_LEN) + 1) + 19]; }

        public override string ToString() => $"{Major}.{Minor}.{Rev}";
    }
}
