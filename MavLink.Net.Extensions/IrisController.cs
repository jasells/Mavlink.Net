using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;

using MavLink.Net.Generated;
using System.Threading;
using MavLink.Net.Core;
using System.Reactive.Linq;
using System.Reactive.Threading.Tasks;
using System.Reactive.Concurrency;

namespace MavLink.Net.Extensions
{
    /// <summary>
    /// specifc impl for Iris quad copter controll
    /// </summary>
    public class IrisController : MavController
    {
        /// <summary>
        /// Flightmodes for RC override of Chan5
        /// </summary>
        public enum RcModes : ushort
        {
            Unknown = 0,

            Stabilize = 1147,

            /// <summary>
            /// Maintains altitude + GPS position
            /// </summary>
            Loiter = 1325,

            /// <summary>
            /// follows mission waypoints
            /// </summary>
            Auto = 1428,

            Stabilize2 = 1581,

            /// <summary>
            /// hold current alt
            /// </summary>
            AltHold = 1683,

            /// <summary>
            ///return to launch
            /// </summary>
            RTL = 1862

        }


        public delegate void ArmedStatusChangedHandler(bool armed);
        public event ArmedStatusChangedHandler ArmedStatusChanged;

        public IrisController(System.IO.Stream writeStream, MavLinkManager myLinkMan, byte SystemID, byte ComponentID)
            : base(writeStream, myLinkMan, SystemID, ComponentID)
        {
            //set the RC defaults here...
            Roll = (RawMax - RawMin) / 2;
            Pitch = Roll;
            RcMode = RcModes.Loiter;
            Throttle = 0;
        }

        /// <summary>
        /// 0-100%  Maps to Chan3 in MavController
        /// </summary>
        public ushort Throttle
        {
            get
            {
                ushort val = 0;

                if (Chan3 >= RawMin)
                    val = (ushort)((Chan3 - RawMin) / 10f);

                return val;
            }
            set
            {
                Chan3 = (ushort)((1f + value / 100f) * RawMin);
            }
        }

        /// <summary>
        /// turn nose left right (ccw, cc)
        /// 0-1000 0 = left, 1000 = right, 500 = centered
        /// </summary>
        public ushort Yaw
        {
            get
            {
                ushort val = 0;

                if (Chan4 >= RawMin)
                    val = (ushort)((Chan4 - RawMin));

                return val;
            }
            set
            {
                if (value < 1001)
                    Chan4 = (ushort)(value + RawMin);
                else
                    Chan4 = RawMax;

            }
        }

        /// <summary>
        /// Pitch nose up/down
        /// 0-1000 0 = up, 1000 = down, 500 = centered
        /// </summary>
        public ushort Pitch
        {
            get
            {
                ushort val = 0;

                if (Chan2 >= RawMin)
                    val = (ushort)((Chan2 - RawMin));

                return val;
            }
            set
            {
                if (value < 1001)
                    Chan2 = (ushort)(value + RawMin);
                else
                    Chan2 = RawMax;

            }
        }

        /// <summary>
        /// Move left/right while maintaining current heading
        /// 0-1000 0 = left, 1000 = right, 500 = centered
        /// </summary>
        public ushort Roll
        {
            get
            {
                ushort val = 0;

                if (Chan1 >= RawMin)
                    val = (ushort)((Chan1 - RawMin));

                return val;
            }
            set
            {
                if (value < 1001)
                    Chan1 = (ushort)(value + RawMin);
                else
                    Chan1 = RawMax;

            }
        }

        /// <summary>
        /// The mode from the mavlink_rc_channels_override_t msg or the mavlink_rc_channels_raw_t.
        /// Setting this mode will set the val of the mavlink_rc_channels_override_t mode channel
        /// when OverrideRC() is called.
        /// </summary>
        public RcModes RcMode
        {
            get { return (RcModes)Chan5; }
            set { Chan5 = (ushort)value;  }
        }

        /// <summary>
        /// Arms the motors for flight.
        /// </summary>
        public void ArmIris()
        {
            if (!Armed || Throttle == 0)
            {
                //handle some events so we know when to reset the control values?            
                //myLinkMan.StatusTextRx += myLinkMan_StatusTextRx;
                myLinkMan.StatusTextRx.Take(1)
                            .ObserveOn(TaskPoolScheduler.Default.DisableOptimizations(typeof(ISchedulerLongRunning)))
                            .ToTask()
                            .ContinueWith(t => myLinkMan_StatusTextRx(t.Result));
                            //.Subscribe(txt => myLinkMan_StatusTextRx(txt));

                if (!HasCtl)
                    OverrideRC();

                //set the controls to "activate" the iris
                Yaw = RawMax;
                Throttle = 0;
            }
        }

        /// <summary>
        /// gives control back to RC unit/disarms.
        /// </summary>
        public void ReleaseAndDisarm()
        {
            base.ReleaseControlAsync();

            //**TODO: need better state management here.... once armed, can't disarm...
            Armed = false;
        }

        void myLinkMan_StatusTextRx(MavlinkMsgEventArgs<mavlink_statustext_t> msg)
        {
            //when we see the barometer or xxx initialize msg we know the Iris motors are armed...
            //wish there was a better way.
            StatusTextEventArgs args = (StatusTextEventArgs)msg;

            System.Diagnostics.Debug.WriteLine("statustext: " + args.StatusTxt);

            if (args.StatusTxt.Contains("barometer"))
                Armed = true;
            else if (args.StatusTxt.ToLower().Contains("safety"))
                Armed = false;
            else if (args.StatusTxt.Contains("PreArm: Bad GPS Pos"))
            {
                Armed = false;
                RcMode = RcModes.Loiter;//reset to a "safe" mode.
            }

            //Strafe = 0;//release the control to the rc
            Chan4 = 0;//set raw val to zero to release it.

            if (ArmedStatusChanged != null)
                ArmedStatusChanged(Armed);

            //myLinkMan.StatusTextRx -= myLinkMan_StatusTextRx;//remove the handler
        }

        /// <summary>
        /// true if Iris is currently Auto-launching to a specfied alt.
        /// </summary>
        public bool Launching { get { return InLaunch; } }
        private volatile bool InLaunch = false;
        private float launchAlt;
        /// <summary>
        /// base launch method not implemented via mavlink for Iris.
        /// The method for Iris sets throttle to 65% until alt is reached.
        /// 
        /// OVerrideRC() is called!!!!!!!
        /// </summary>
        /// <param name="alt"></param>
        public async void Launch(uint alt = 3, ushort throttleVal = 65)
        {
            //**TODO: need to replace this with a GoTo from current location
            //to the given alt. (current lat/lon, change only alt)
            //This RC overrride stuff is too fragile... and unreliable.

            OverrideRC();//commit the override *** must happen first!

            launchAlt = alt;

            InLaunch = true;

            await Task.Delay(150);//give some time for cmd

            //if (VfrHandler == null)
            //{
            //    VfrHandler = myLinkMan_VfrHUDRx;
            //    myLinkMan.VfrHUDevent += VfrHandler;
            //}

            myLinkMan.VfrHudRx
                .TakeWhile(msg => msg.MavLinkMessage.alt < launchAlt)
                .ObserveOn(TaskPoolScheduler.Default.DisableOptimizations(typeof(ISchedulerLongRunning)))
                .ToTask()
                .ContinueWith(t => InLaunch = false);//launch is completed

            SetMode(ArduModes.Loiter);//for stability
            Yaw = 500;
            Roll = 500;
            Pitch = 500;

            Throttle = throttleVal;//**TODO: parameterize this?
        }

        /// <summary>
        /// Iris needs it's own upload impl, since individual waypoints are not acked
        /// </summary>
        /// <param name="lat"></param>
        /// <param name="lon"></param>
        /// <param name="alt"></param>
        /// <param name="waypointIndex"></param>
        /// <param name="minRadius"></param>
        /// <param name="loiterTime"></param>
        /// <param name="autoContinue"></param>
        /// <param name="MissionAckCB"></param>
        /// <param name="frame"></param>
        /// <returns></returns>
        override public async Task<bool> UploadMissionWaypoint(float lat, float lon, float alt, ushort waypointIndex,
                            float minRadius = 1,
                            uint loiterTime = 0,
                            AutoContinueModes autoContinue = AutoContinueModes.Yes,
                            //MavLinkManager.MavLinkMessageHandler<mavlink_mission_ack_t> MissionAckCB = null,
                            MAV_FRAME frame = MAV_FRAME.GLOBAL_RELATIVE_ALT)
        {
            //**TODO: chck input is non-0!
            if (lat == 0 || lon == 0)
                throw new ArgumentOutOfRangeException(
                                        "must provide non-zero lat, lon");

            mavlink_mission_item_t cmd = new mavlink_mission_item_t();
            //MAV_CMD.;
            cmd.command = (byte)MAV_CMD.WAYPOINT;
            cmd.target_system = SystemID;
            cmd.target_component = ComponetID;
            //AP Mission planner is in conflict with the mavlink_mission_item_t comments on param1/2
            //1/2 swapped.
            cmd.param2 = minRadius;//minimum radius (m)
            cmd.param1 = loiterTime;//secs to loiter
            cmd.seq = waypointIndex;
            cmd.current = 0;//don't know why this is set to 2!?
            cmd.autocontinue = (byte)autoContinue;
            cmd.x = lat;
            cmd.y = lon;
            cmd.z = alt;
            cmd.frame = (byte)frame;

            ////**TODO: need to sub to mission_ack?
            //if (MissionAckCB != null)
            //    myLinkMan.MissionAckRx += MissionAckCB;

            //not Rx-ing acks...
            //myLinkMan.MissionAckRx += MissionuploadAck;

            //reset flagto know if the ack was Rx, or it timed out.
            //accepted = false;

            //set a Guided waypoint
            myLinkMan.SendMsg<mavlink_mission_item_t>(myWriteStream, MAVLINK_MSG_ID.MISSION_ITEM, cmd);

            //must just assume that it was accepted.
            return true;
        }

        /// <summary>
        /// Iris will send statusTxt msg when this msg rx'd, indicating that the whole flight plan is uploaded.
        /// </summary>
        public override async Task<bool> EndMissionWaypoints()
        {
            //**TODO: need an async version of this method
            // currently, we are only calling this from a task, so it is not blocking UX...
            // but it is public.

            accepted = false;
            //watch for flightplan rx msg (StatusTxt?)
            //myLinkMan.StatusTextRx += FlightPlanStatusTextRx;
            var ackT = myLinkMan.StatusTextRx
                            .Where(m => m.StatusTxt.Equals("flight plan received"))
                            .Take(1)
                            .ObserveOn(TaskPoolScheduler.Default.DisableOptimizations(typeof(ISchedulerLongRunning)))
                            .ToTask(new CancellationTokenSource(4100).Token)//set a timeout, see below
                            .ContinueWith(t =>
                            {
                                if(t.Status == TaskStatus.RanToCompletion
                                    && t.Result.StatusTxt.Equals("flight plan received"))
                                {
                                    accepted = true;
                                    missionAckAre.Set();
                                }
                            });

            base.EndMissionWaypoints();
            
            //wait for ack
            await ackT.ConfigureAwait(false);

            return accepted;
        }

        //private MavLinkManager.MavLinkMessageHandler<mavlink_vfr_hud_t> VfrHandler;
        //private void myLinkMan_VfrHUDRx(MavlinkMsgEventArgs<mavlink_vfr_hud_t> msg)
        //{
        //    if (InLaunch)
        //    {
        //        if (msg.MavLinkMessage.alt >= launchAlt)
        //        {
        //            //RcMode = RcModes.Loiter ;//set to loiter mode
        //            InLaunch = false;
        //            //Altitude = msg.MavLinkMessage.alt;
        //            myLinkMan.VfrHUDevent -= VfrHandler;//remove event handler
        //            VfrHandler = null;
        //            InLaunch = false;//launch sequence complete
        //            //raise Launch Complete event?
        //        }
        //        //else
        //        //    ;
        //    }
        //}

        /// <summary>
        /// **TOOD: need better impl.  requires both base and child imp to work properly...
        /// maybe privde a protected version or something that only overrides Chan#x?
        /// </summary>
        /// <param name="throttleSetting"></param>
        /// <param name="updateRate"></param>
        public void OverrideThrottle(ushort throttleSetting = 50, ushort updateRate = 20)
        {
            Throttle = throttleSetting;

            base.OverrideChan3(Chan3, updateRate);

            //set the throttle to correct, scaled val
            Throttle = throttleSetting;
        }

        /// <summary>
        /// Iris doesn't seem to impl the clear mission cmd, must set a blank mission.
        /// Please provide home point
        /// </summary>
        public async void ClearMission(float lat, float lon, float alt, ushort waypointIndex,
                            float minRadius = 1,
                            uint loiterTime = 0,
                            AutoContinueModes autoContinue = AutoContinueModes.Yes,
                            //MavLinkManager.MavLinkMessageHandler<mavlink_mission_ack_t> MissionAckCB = null,
                            MAV_FRAME frame = MAV_FRAME.GLOBAL_RELATIVE_ALT)
        {
            SendMissionWaypointCount(1);

            await Task.Delay(100).ContinueWith( t=>
            {
                UploadMissionWaypoint(lat,
                                        lon,
                                        0,
                                        0,
                                        1,
                                        10);
            });

            await Task.Delay(100).ContinueWith(t => EndMissionWaypoints());
        }

        protected override void RequestMavlink20()
        {
            //handshakeTimeout.Change(timeout, Timeout.Infinite);//reset the timeout

            //for arduPilot, the mavlink version is a param, per link (serial port).
            //we will request the param for the default (telem) port = 1

            RequestAutoPilotVersion();

            var pReq = new mavlink_param_request_read_t()
            {
                target_component = ComponetID,
                target_system = SystemID,
                param_id = new byte[16],
                param_index = -1, //force use of ID in AP
            };

            UTF8Encoding.UTF8.GetBytes("SERIAL1_PROTOCOL").CopyTo(pReq.param_id, 0);

            myLinkMan.SendMsg(myWriteStream, MAVLINK_MSG_ID.PARAM_REQUEST_READ, pReq);

            var ver = MavlinkWireVersion.Mavlink20;

            SetMavlinkVersion(ver);

            //read again
            //AP won't start sending MAV2.0 unless we do...
            myLinkMan.SendMsg(myWriteStream, MAVLINK_MSG_ID.PARAM_REQUEST_READ, pReq, format:ver);
        }

        /// <summary>
        /// ArduPilot uses explicit mavlink version parameters, per IO port
        /// </summary>
        /// <param name="version"></param>
        /// <param name="port">the port to which this parameter is mapped (default = 1 is telemetry UART )</param>
        /// <param name="paramID"></param>
        public void SetMavlinkVersion(MavlinkWireVersion version,
                                      byte port = 1)
        {
            //**note: this is a fixed size arry in the message, this particular param is exactly right len
            //var paramID = UTF8Encoding.UTF8.GetBytes($"SERIAL{port}_PROTOCOL");

            //try to set the param
            var PSet = new mavlink_param_set_t()
            {
                param_id = UTF8Encoding.UTF8.GetBytes($"SERIAL{port}_PROTOCOL"),
                target_component = ComponetID,
                target_system = SystemID,
                param_type = (byte)MAV_PARAM_TYPE.UINT8,
                param_value = (version == MavlinkWireVersion.Mavlink20) ? 2.0f : 1.0f
            };

#if DEBUG_PRINT
            System.Diagnostics.Debug.WriteLine($"sending param: SERIAL{port}_PROTOCOL, value {PSet.param_value}");
#endif

            myLinkMan.SendMsg(myWriteStream, MAVLINK_MSG_ID.PARAM_SET, PSet);
        }
    }
}