using MavLink.Net.Core;
using MavLink.Net.Generated;
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Reactive.Linq;
using System.Reactive.Concurrency;
using System.Reactive.Threading.Tasks;
using MavLink.Net.Extensions.MissionProtocol;
using System.Linq;
using MavLink.Net.Extensions.PX4;
using Debug = System.Diagnostics.Debug;

namespace MavLink.Net.Extensions
{
    public partial class PX4Controller : MavController
    {
        public PX4Controller(System.IO.Stream writeStream, MavLinkManager myLinkMan, byte SystemID, byte ComponentID, bool requestAllParams = true)
                : base(writeStream, myLinkMan, SystemID, ComponentID, requestAllParams)
        {

            myLinkMan.HeartBeatRx.SubscribeOn(TaskPoolScheduler.Default)
                      .ObserveOn(TaskPoolScheduler.Default)
                      .Where(hb => hb.Autopilot == MAV_AUTOPILOT.PX4)
                      .Take(1)
                      .ToTask()
                      .ContinueWith(t =>
                     {
                         if(!t.IsCanceled && t.IsCompleted)
                         {
                             myType = t.Result.type;
                         }
                     });

        }

        // set a default value...
        private MAV_TYPE myType = MAV_TYPE.GENERIC;

        #region telemtry reqst/config

        public override void StopDatastream(MAV_DATA_STREAM id)
        {
            RequestAttitude(-1);
            RequestHud(-1);
        }

        new public PX4Controller RequestDatastream(MAV_DATA_STREAM id = MAV_DATA_STREAM.ALL, int hz = 10)
        {
            //req raw sensors

            //Extended_Status

            //RC_Channels

            //RAW_CONTROLLER

            //Position
            RequestPosition(hz);

            //Attitude
            RequestAttitude(hz);

            RequestHud(hz);

            return this;
        }

        public PX4Controller RequestHud(int hz)
        {
            SetMessageRate(MAVLINK_MSG_ID.VFR_HUD, hz);
            return this;
        }

        public PX4Controller RequestAttitude(int hz)
        {
            SetMessageRate(MAVLINK_MSG_ID.ATTITUDE, hz);
            return this;
        }

        public PX4Controller RequestPosition(int hz)
        {
            SetMessageRate(MAVLINK_MSG_ID.GPS_RAW_INT, hz);
            return this;
        }

        public PX4Controller SetMessageRate(MAVLINK_MSG_ID msgId, int hz)
        {
            var cmd = new mavlink_message_interval_t
            {
                message_id = (ushort)msgId, //target message for which we are setting the rate
                interval_us = hz > 0 ? (int)(1000000.0f / hz): -1,
            };

            SendMsg( 
                    MAVLINK_MSG_ID.MESSAGE_INTERVAL, 
                    cmd) ;

            return this;
        }

        #endregion

        public void SetMode(PX4CustomModes mode)
        {
            var cmd = new mavlink_set_mode_t
            {
                target_system = SystemID,
                base_mode = (byte)MAV_MODE_FLAG.CUSTOM_MODE_ENABLED,//custom flag always set
                custom_mode = (uint)mode,
            };

            //**TODO: use the PX4CustomMode Enum as param here, then set flags as needed based on mode sent
            //will need to set flags based on armed state (to copy qGroundCtl, but armed flag is ignored?)
            //set MAV_Mode_FlAGS

            if (mode == PX4CustomModes.Manual)
                cmd.base_mode |= (byte)(MAV_MODE_FLAG.MANUAL_INPUT_ENABLED | MAV_MODE_FLAG.STABILIZE_ENABLED);

            //**TODO: should save the last mode set?  may need it to keep in sync when Arm called

            if (Armed)//PX4 'Arming' is arming the AP, not just the motors.... it turns on "nav-modes"
            {
                cmd.base_mode |= (byte)MAV_MODE_FLAG.SAFETY_ARMED;

                //we're in one of the auto-modes, set the flags that qGC sets, not sure they're needed....
                if (((PX4MainMode)((int)mode >> 24)) == PX4MainMode.AUTO)
                {
                    cmd.base_mode |= (byte)MAV_MODE_FLAG.AUTO_ENABLED 
                                    | (byte)MAV_MODE_FLAG.GUIDED_ENABLED 
                                    | (byte)MAV_MODE_FLAG.STABILIZE_ENABLED;
                }
            }
            else //set same flags as man mode?
            {
                cmd.base_mode |= (byte)(MAV_MODE_FLAG.MANUAL_INPUT_ENABLED | MAV_MODE_FLAG.STABILIZE_ENABLED);
            }

            SendMsg(MAVLINK_MSG_ID.SET_MODE, cmd);
        }

        /// <summary>
        /// Enables automated modes (mission, guided, etc)
        /// </summary>
        /// <param name="val"></param>
        public override async Task<MAV_RESULT> ArmSystem(bool val = true)
        {
            var cmdID = MAV_CMD.COMPONENT_ARM_DISARM;
            var cmd = new mavlink_command_long_t()
            {
                command = (ushort)cmdID,
                param1 = BitConverter.GetBytes(val)[0],
                target_component = (byte)MAV_COMPONENT.MAV_COMP_ID_AUTOPILOT1, // PX4 uses this component for ArmDisarm
                target_system = SystemID,
            };

            //check for response
            var ackResult = CommandAck(cmdID);

            SendMsg(MAVLINK_MSG_ID.COMMAND_LONG, cmd);

            var res = await ackResult.ConfigureAwait(false);

            //**TODO: need different armed state tracker, this one is used for motors?
            if (MAV_RESULT.ACCEPTED == res)
            {
                Armed = val;
            }

            return res;
        }

        /// <summary>
        /// this is a no-op method.  PX4 uses mission definition for lauching (use takeoff command on a MissionItem)
        /// </summary>
        /// <param name="alt"></param>
        /// <returns></returns>
        public override async Task<bool> LaunchAsync(uint alt = 3)
        {
            //PX4 doesn't need any "launch sequence".  Simply set mode to auto/mission?

            //**TODO: modify mission to automate the takeoff settings?

            return true;
        }
    }
}
