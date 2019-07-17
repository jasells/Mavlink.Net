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
using Debug = System.Diagnostics.Debug;
using System.Linq;
using MavLink.Net.Extensions.MissionProtocol;

namespace MavLink.Net.Extensions
{
    /// <summary>
    /// specifc impl for Iris quad copter controll
    /// </summary>
    public class ArduPilotController : MavController
    {
        public delegate void ArmedStatusChangedHandler(bool armed);
        public event ArmedStatusChangedHandler ArmedStatusChanged;

        public ArduPilotController(System.IO.Stream writeStream, MavLinkManager myLinkMan, byte SystemID, byte ComponentID, bool requestAllParams = true)
            : base(writeStream, myLinkMan, SystemID, ComponentID, requestAllParams)
        {
            //set the RC defaults here...
            Roll = (ushort)((RawMax - RawMin) / 2);
            Pitch = Roll;
            RcMode = RcModes.Loiter;
            Throttle = 0;

            //TestMission();

            //myLinkMan.CmdAckRx.ObserveOn(MavLink.Net.Core.Rx.SerialScheduler.DefaultScheduler)
            //                        .Where(ack => ack.Command == MAV_CMD.SET_MODE) // raw value = 11: this is undocumented?
            //                        .Subscribe(ack =>
            //                       {
            //                           Debug.WriteLine($"command ack rx: {ack.Command}");
            //                       });
        }

        

        ///// <summary>
        ///// 0-100%  Maps to Chan3 in MavController
        ///// </summary>
        //public ushort Throttle
        //{
        //    get
        //    {
        //        ushort val = 0;

        //        if (Chan3 >= RawMin)
        //            val = (ushort)((Chan3 - RawMin) / 10f);

        //        return val;
        //    }
        //    set
        //    {
        //        Chan3 = (ushort)((1f + value / 100f) * RawMin);
        //    }
        //}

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

        ///// <summary>
        ///// Pitch nose up/down
        ///// 0-1000 0 = up, 1000 = down, 500 = centered
        ///// </summary>
        //public ushort Pitch
        //{
        //    get
        //    {
        //        ushort val = 0;

        //        if (Chan2 >= RawMin)
        //            val = (ushort)((Chan2 - RawMin));

        //        return val;
        //    }
        //    set
        //    {
        //        if (value < 1001)
        //            Chan2 = (ushort)(value + RawMin);
        //        else
        //            Chan2 = RawMax;

        //    }
        //}

        ///// <summary>
        ///// Move left/right while maintaining current heading
        ///// 0-1000 0 = left, 1000 = right, 500 = centered
        ///// </summary>
        //public ushort Roll
        //{
        //    get
        //    {
        //        ushort val = 0;

        //        if (Chan1 >= RawMin)
        //            val = (ushort)((Chan1 - RawMin));

        //        return val;
        //    }
        //    set
        //    {
        //        if (value < 1001)
        //            Chan1 = (ushort)(value + RawMin);
        //        else
        //            Chan1 = RawMax;

        //    }
        //}

        ///// <summary>
        ///// Arms the motors for flight.  **TODO: move this to a new Iris specific class ** delete
        ///// </summary>
        
        //public void ArmIris()
        //{
        //    if (!Armed || Throttle == 0)
        //    {
        //        //handle some events so we know when to reset the control values?            
        //        //myLinkMan.StatusTextRx += myLinkMan_StatusTextRx;
        //        myLinkMan.StatusTextRx.Take(1)
        //                    .ObserveOn(TaskPoolScheduler.Default.DisableOptimizations(typeof(ISchedulerLongRunning)))
        //                    .ToTask()
        //                    .ContinueWith(t => myLinkMan_StatusTextRx(t.Result));
        //                    //.Subscribe(txt => myLinkMan_StatusTextRx(txt));

        //        if (!HasCtl)
        //            OverrideRC();

        //        //set the controls to "activate" the iris
        //        Yaw = RawMax;
        //        Throttle = 0;
        //    }
        //}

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
        [Obsolete("$this version of Launch() was written for old versions of ARduPilot and require RCoverride")]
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


        protected override void RequestMavlink20()
        {
            //handshakeTimeout.Change(timeout, Timeout.Infinite);//reset the timeout

            //for arduPilot, the mavlink version is a param, per link (serial port).
            //we will request the param for the default (telem) port = 1

            RequestAutoPilotVersion();

            var pReq = new mavlink_param_request_read_t()
            {
                target_component = ComponentID,
                target_system = SystemID,
                param_id = new byte[16],
                param_index = -1, //force use of ID in AP
            };

            UTF8Encoding.UTF8.GetBytes("SERIAL1_PROTOCOL").CopyTo(pReq.param_id, 0);

            SendMsg( MAVLINK_MSG_ID.PARAM_REQUEST_READ, pReq);

            var ver = MavlinkWireVersion.Mavlink20;

            SetMavlinkVersion(ver);

            //read again
            //AP won't start sending MAV2.0 unless we do...
            SendMsg( MAVLINK_MSG_ID.PARAM_REQUEST_READ, pReq, format:ver);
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
                target_component = ComponentID,
                target_system = SystemID,
                param_type = (byte)MAV_PARAM_TYPE.UINT8,
                param_value = (version == MavlinkWireVersion.Mavlink20) ? 2.0f : 1.0f
            };

#if DEBUG_PRINT
            System.Diagnostics.Debug.WriteLine($"sending param: SERIAL{port}_PROTOCOL, value {PSet.param_value}");
#endif

            SendMsg( MAVLINK_MSG_ID.PARAM_SET, PSet);
        }

        /// <summary>
        /// Set the flight mode
        /// </summary>
        /// <param name="mode"></param>
        public void SetMode(ArduModes mode)
        {
            mavlink_set_mode_t cmd = new mavlink_set_mode_t();
            cmd.base_mode = (byte)MAV_MODE_FLAG.CUSTOM_MODE_ENABLED;//use custom mode
            cmd.custom_mode = (byte)mode;
            cmd.target_system = SystemID;

            SendMsg(MAVLINK_MSG_ID.SET_MODE, cmd);
        }

        /// <summary>
        /// sets the mode and waits for the ack asynchronously
        /// </summary>
        /// <param name="mode"></param>
        /// <param name="timeout"></param>
        /// <returns></returns>
        public Task<MAV_RESULT> SetModeAsync(ArduModes mode, int timeout = 2000)
        {
            var modeAck = SetModeAck(timeout);

            SetMode(mode);

            return modeAck;
        }

        

        public override async Task<bool> LaunchAsync(uint alt = 3)
        {
            //**TODO: do we need to provide more insight into which step failed via return type?

            //**Note: for this to work w/o RC override being sent, must diable RC safety check in params.

            //**TODO: check that current state is safe!?
            //**TODO: confirm mission has waypoint 0 = home && waypoint 1 == "takeoff" cmd set.


            bool launched = false;

            var modeAck = await SetModeAsync(ArduModes.Loiter).ConfigureAwait(false);

            // check correct mode state
            if (launched = modeAck != MAV_RESULT.ACCEPTED)
                return launched;

            var armResult = await ArmMotors().ConfigureAwait(false);

            launched = armResult == MAV_RESULT.ACCEPTED;

            if (launched)
            {
                // if reached here, then AP is ready to enter Auto mode
                //this delay is needed, or ArduP rejects the last mode change...
                await Task.Delay(100).ConfigureAwait(false);

                //confirm mode change again
                launched = (await SetModeAsync(ArduModes.Auto)) == MAV_RESULT.ACCEPTED;
            }

            return launched;
        }

        /// <summary>
        /// tells the remote ArduPilot to arm the motors (equivalent to pushing the physical btn)
        /// </summary>
        /// <param name="arm">true to arm, false to disarm</param>
        /// <returns></returns>
        public virtual async Task<MAV_RESULT> ArmMotors(bool arm = true, int timeout = 2000)
        {
            //**TODO: see if we can't make this abstract and genric arm, override in PX4/Ardupilot with specifics?
            MAV_CMD myCmdID = MAV_CMD.COMPONENT_ARM_DISARM;

            //**TODo: refactor this into Async so we can look for ack!
            var cmd = new mavlink_command_long_t();
            cmd.command = (ushort)myCmdID;
            cmd.param1 = BitConverter.GetBytes(arm)[0];
            cmd.target_component = (byte)MAV_COMPONENT.MAV_COMP_ID_SYSTEM_CONTROL;//250
            cmd.target_system = SystemID;

            //need timeout as param?
            var ackResult = CommandAck(myCmdID);

            SendMsg(MAVLINK_MSG_ID.COMMAND_LONG, cmd);

            var result = await ackResult.ConfigureAwait(false);

            if (MAV_RESULT.ACCEPTED == result)
            {
                Armed = arm ? true : false;
            }
            //else no state change

            return result;

            //**TODO: make a topic for Armed state updates?
        }

        /// <summary>
        /// tells the remote ArduPilot to arm the motors (equivalent to pushing the physical btn)<para/>
        /// This override simply calls <see cref="ArmMotors(bool, int)"/>
        /// </summary>
        /// <param name="arm">true = arm, false = disarm</param>
        /// <returns></returns>
        public override Task<MAV_RESULT> ArmSystem(bool arm = true)
        {
            return ArmMotors(true);
        }
    }
}