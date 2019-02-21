using System;
using System.Collections.Generic;
using System.Text;
using MavLink.Net.Core;
using MavLink.Net.Generated;

namespace MavLink.Net.Extensions.MissionProtocol
{
    internal static class MissionResultHelper
    {
        /// <summary>
        /// creates a MissionAck object with status provided for use in MavControllers/MissionProtocol impl
        /// </summary>
        /// <param name="result"></param>
        /// <param name="missionType"></param>
        /// <param name="timedOut"></param>
        /// <returns></returns>
        public static MissionAckEventArgs ToMissionAck(this MavLink.Net.Generated.MAV_MISSION_RESULT result,
                                                        MAV_MISSION_TYPE missionType,
                                                        bool timedOut = true)
        {
            var raw = new mavlink_mission_ack_t
            {
                mission_type = (byte) missionType,
                type = (byte)MAV_MISSION_RESULT.MAV_MISSION_ERROR
            };

            return new MissionAckEventArgs(raw, null) { TimedOut = timedOut };
        }
    }
}
