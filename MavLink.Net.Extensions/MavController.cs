using System;
using System.Collections.Generic;
using System.Reactive.Concurrency;
using System.Reactive.Linq;
using System.Reactive.Threading.Tasks;
using System.Threading;
using System.Threading.Tasks;
using MavLink.Net.Core;
using MavLink.Net.Generated;
using Debug = System.Diagnostics.Debug;

namespace MavLink.Net.Extensions
{
    /// <summary>
    /// Provides interface for controlling a MAV via MavLink data link.
    /// </summary>
    abstract public class MavController : IDisposable
    {
        /// <summary>
        /// indicates whether the controller is sending control signals to the UAV
        /// </summary>
        public bool HasCtl { get { return myHasCtl; } private set { myHasCtl = value; } }// = false;//by default, we don't have control
        private volatile bool myHasCtl;
        /// <summary>
        /// Alt (m) from the VfrHud msg.
        /// </summary>
        protected volatile float alt;

        /// <summary>
        /// Denotes the current system state.  Primay states are Standby and Active.
        /// Active denotes in flight or actively powered motors.
        /// </summary>
        public MAV_STATE SytemState { get { return mySysState; } }

        /// <summary>
        /// true if motors have been armed.
        /// </summary>
        public bool Armed { get; protected set; }
        public bool TMstreamEnabled { get; private set; }

        public byte SystemID { get { return rcSetVals.target_system; } }
        public byte ComponetID { get { return rcSetVals.target_component; } }

        private mavlink_rc_channels_override_t rcSetVals;
        private mavlink_heartbeat_t hb;
        //private Thread updateThread;
        //private Task updateTask;
        protected Timer sendRcTimer, hbTimer;
        protected System.Threading.Timer handshakeTimer, handshakeTimeout;
        private bool runUpdateThread;//, running = false;
        private volatile int sleepTime = 50;
        public MavLinkManager LinkManager { get { return myLinkMan; } }
        protected MavLinkManager myLinkMan;
        //protected ManualResetEvent sendBlocker;
        protected AutoResetEvent missionAckAre;
        protected System.IO.Stream myWriteStream;

        /// <summary>
        /// these values may be changed to vars instead of constants to allow different child class impls.
        /// need to be vars so we can do cal
        /// </summary>
        public const ushort RawMin = 1000;
        public const ushort RawMax = 2000;
        //used to send periodic Autopilot version reqs until timeout or response


        public ushort Chan1
        {
            get { return rcSetVals.chan1_raw; }
            set { lock (this) { rcSetVals.chan1_raw = value; } }
        }

        public ushort Chan2
        {
            get { return rcSetVals.chan2_raw; }
            set { lock (this) { rcSetVals.chan2_raw = value; } }
        }

        /// <summary>
        /// raw value
        /// </summary>
        public ushort Chan3
        {
            get { return rcSetVals.chan3_raw; }
            set { lock (this) { rcSetVals.chan3_raw = value; } }
        }

        /// <summary>
        /// 
        /// </summary>
        public ushort Chan4
        {
            get { return rcSetVals.chan4_raw; }
            set
            {
                if (value > RawMax) { value = RawMax; }

                lock (this) { rcSetVals.chan4_raw = value; }
            }
        }

        public ushort Chan5
        {
            get { return rcSetVals.chan5_raw; }
            set { lock (this) { rcSetVals.chan5_raw = value; } }
        }


        #region life cycle methods

        /// <summary>
        /// 
        /// </summary>
        /// <param name="linkManager"></param>
        /// <param name="SystemID"></param>
        /// <param name="ComponentID"></param>
        public MavController(System.IO.Stream writeStream, MavLinkManager linkManager, byte SystemID, byte ComponentID)
        {
            //create a synchronized stream to make sure we can write from multiple threads
            myWriteStream = System.IO.Stream.Synchronized(writeStream);

            runUpdateThread = HasCtl = false;////by default, we don't have control

            // init the timer, but not active
            // **TODO: may need to convert to a long-running thread?  use autoreset event for timer?
            sendRcTimer = new Timer(new TimerCallback(RcTimerTick), null, System.Threading.Timeout.Infinite, System.Threading.Timeout.Infinite);

            // init the HB right away
            hbTimer = new Timer(new TimerCallback(HbTimerTick), null, 1, 1000);

            rcSetVals = new mavlink_rc_channels_override_t();
            rcSetVals.target_component = ComponentID;
            rcSetVals.target_system = SystemID;

            hb.type = (byte)MAV_TYPE.GCS;
            hb.autopilot = (byte)MAV_AUTOPILOT.INVALID;

            myLinkMan = linkManager;

            myLinkMan.HeartBeatRx
                        .SubscribeOn(TaskPoolScheduler.Default.DisableOptimizations(typeof(ISchedulerLongRunning)))
                        .ObserveOn(TaskPoolScheduler.Default.DisableOptimizations(typeof(ISchedulerLongRunning)))
                        .Subscribe(h => mySysState = ((HeartbeatEventArgs)h).system_status);

            myLinkMan.ParameterRx
                .SubscribeOn(TaskPoolScheduler.Default.DisableOptimizations(typeof(ISchedulerLongRunning)))
                .ObserveOn(TaskPoolScheduler.Default.DisableOptimizations(typeof(ISchedulerLongRunning)))
                .Subscribe( (e) =>
                {
                    var p = (e as MavLink.Net.Core.Parameter);// new MavLink.Net.Core.Parameter(e.MavLinkMessage);
                    //var p = new MavLink.Net.Core.Parameter(e.MavLinkMessage);

                    if (p.Name.Contains("STAT_RUNTIME"))
                    {
                        float t = p.RawVal;
                    }

                    //see any params sent
                    Debug.WriteLine($"got Param { p.Name } index:[{ p.Index }] valType[{p.ParameterType}] rawval:[{p.RawVal}] nativeVal:[{p.Value}] paramCount:[{p.ParameterCount}]");
                });

            MavlinkVersionHandshake();

            //blocking by default
            missionAckAre = new AutoResetEvent(false);
        }

        public void Dispose()
        {
            //if (HasCtl)
            //{
            runUpdateThread = false;//allow the thread to exit
            ReleaseControlAsync();
            ReleaseTask.Wait();//wait for the task to complete.
            //}

            //stop/dispose of the timer
            sendRcTimer.Change(System.Threading.Timeout.Infinite, System.Threading.Timeout.Infinite);
            sendRcTimer.Dispose();
            sendRcTimer = null;

            hbTimer.Change(System.Threading.Timeout.Infinite, System.Threading.Timeout.Infinite);
            hbTimer.Dispose();

            myWriteStream?.Close();
            myWriteStream.Dispose();

            handshakeTimer?.Dispose();
            handshakeTimer = null;

            myLinkMan = null;//remove ref
        }

        #endregion


        #region MavlinkVersion handshake

        /// <summary>
        /// true if handshake process completed....
        /// </summary>
        protected bool mav20Supported = false;

        virtual protected void MavlinkVersionHandshake(int timeout = 1000)
        {
            myLinkMan.AutopilotVersionRx
                        .ObserveOn(TaskPoolScheduler.Default.DisableOptimizations(typeof(ISchedulerLongRunning)))
                        .Take(1)
                        .Subscribe( aver => AutopilotVersionRx(aver));

            //**TOOD: start asking for the autopilot version for MAVlink v1/2 negotiation
            //
            if (handshakeTimeout == null)
                handshakeTimeout = new Timer(StopVersionReq, null, timeout, Timeout.Infinite);//only call once

            if (handshakeTimer == null)
                handshakeTimer = new Timer((state) => RequestMavlink20(), null, 50, 300);
        }

        private void StopVersionReq(object state)
        {
            Debug.WriteLine("**************Ending Autopilot version request****************");
            handshakeTimer?.Dispose();
            handshakeTimer = null;

            //doesn't appear to be anything to timeout?

            ////make sure we fall back to 1.0 if handshake fails
            //if (!mav20Supported)
            //    myLinkMan.MavlinkWireVersion = Mavlink.Net.Core.MavlinkWireVersion.Mavlink10;
        }

        protected virtual void RequestMavlink20()
        {
            //MavLinkManager.MavLinkMessageHandler<mavlink_command_ack_t> ack = null;

            //ack = new MavLinkManager.MavLinkMessageHandler<mavlink_command_ack_t>((e) =>
            //{
            //    if (e.MavLinkMessage.command == (ushort)MAV_CMD.REQUEST_PROTOCOL_VERSION)
            //    {
            //        mav20Supported = e.MavLinkMessage.result == (int)MAV_CMD_ACK.OK;
            //        //stop handling the ack CB
            //        myLinkMan.CmdAckRx -= ack;

            //        Debug.WriteLine($"got CMD_ACK : {(MAV_CMD)e.MavLinkMessage.command}, result: {(MAV_CMD_ACK)e.MavLinkMessage.result}");
            //    }
            //});

            myLinkMan.CmdAckRx
                .ObserveOn(TaskPoolScheduler.Default.DisableOptimizations(typeof(ISchedulerLongRunning)))
                .Where(m => m.MavLinkMessage.command == (ushort)MAV_CMD.REQUEST_PROTOCOL_VERSION)
                .Take(1)
                .ToTask().ContinueWith(t =>
                {
                    if (t.Status == TaskStatus.RanToCompletion)
                    {
                        var e = t.Result;

                        mav20Supported = e.MavLinkMessage.result == (int)MAV_CMD_ACK.OK;

                        Debug.WriteLine($"got CMD_ACK : {(MAV_CMD)e.MavLinkMessage.command}, result: {(MAV_CMD_ACK)e.MavLinkMessage.result}");
                    }
                    else
                    {
                        //try again?
                        //**TODO: revisit this! Appears to be a potential bug
                        RequestProtocolVersion();
                    }
                });

            RequestProtocolVersion();
        }

        virtual protected void AutopilotVersionRx(MavlinkMsgEventArgs<mavlink_autopilot_version_t> msg)
        {
            //stop requesting 
            //myLinkMan.AutopilotVersionRx -= AutopilotVersionRx;

            handshakeTimer?.Change(Timeout.Infinite, Timeout.Infinite);

            bool mav2 = false;

            Debug.WriteLine($"Rx {nameof(mavlink_autopilot_version_t)}");
            Debug.WriteLine($"Mavlink v2: {mav2 = msg.MavLinkMessage.capabilities.HasFlag(MAV_PROTOCOL_CAPABILITY.MAVLINK2)}");
            Debug.WriteLine($"Autopilot v: {msg.MavLinkMessage.flight_sw_version}");

            //if (mav2)
            //    myLinkMan.MavlinkWireVersion = Mavlink.Net.Core.MavlinkWireVersion.Mavlink20;
            //else
            //    myLinkMan.MavlinkWireVersion = Mavlink.Net.Core.MavlinkWireVersion.Mavlink10;

            if(mav2 )//&& myLinkMan.MavlinkWireVersion != Mavlink.Net.Core.MavlinkWireVersion.Mavlink20)//request format v2
            {
                RequestMavlink20();
            }
        }

        public void RequestProtocolVersion(MavlinkWireVersion format = MavlinkWireVersion.Mavlink20)
        {
            //send the protocol version cmd
            var cmd = new mavlink_command_int_t()
            {
                command = (ushort)MAV_CMD.REQUEST_PROTOCOL_VERSION,
                param1 = 1,
            };

            myLinkMan.SendMsg<mavlink_command_int_t>(myWriteStream, 
                                                    MAVLINK_MSG_ID.COMMAND_INT, 
                                                    cmd, 
                                                    format: MavlinkWireVersion.Mavlink20);
        }

        /// <summary>
        /// needs to go in controller
        /// </summary>
        /// <param name="state"></param>
        public void RequestAutoPilotVersion()
        {
            //**TODO: Should I make a Send20, or set a flag?
            myLinkMan.SendMsg<mavlink_autopilot_version_request_t>(myWriteStream,
                                                        MAVLINK_MSG_ID.AUTOPILOT_VERSION_REQUEST,
                                                        new mavlink_autopilot_version_request_t());
        }

        #endregion

        private volatile bool TakeControlCalled = false;
        /// <summary>
        /// Starts sending the RC override msg to the UAV
        /// </summary>
        /// <param name="updateRate">Hz</param>
        virtual public void OverrideRC(ushort updateRate = 20)
        {
            if (alt > 1.5)
                SetupRcChanlSub();

            sleepTime = (int)(1f / updateRate * 1000);

            //take control of the MAV
            runUpdateThread = true;

            //allow the thread to run.
            //sendBlocker.Set();

            //if (!TakeControlCalled)
            //    updateTask.Start();

            TakeControlCalled = true;

            //restart timer
            sendRcTimer?.Change(0, sleepTime);
        }

        public void OverrideChan3(ushort chanVal = 0, ushort updateRate = 20)
        {
            //SetMode(RequestedMode);

            //release all ctls back to RC controller.
            rcSetVals = new mavlink_rc_channels_override_t();
            rcSetVals.chan3_raw = chanVal;

            sleepTime = (int)(1f / updateRate * 1000);

            //take control of the MAV
            runUpdateThread = true;

            //allow the thread to run.
            //sendBlocker.Set();

            //if (!TakeControlCalled)//only start thread if not started
            //    //updateThread.Start();
            //    updateTask.Start();

            TakeControlCalled = true;

            //restart timer
            sendRcTimer?.Change(0, sleepTime);
        }

        //private MavLinkManager.MavLinkMessageHandler<mavlink_rc_channels_raw_t> RawRcChanHandler;
        private void SetupRcChanlSub()
        {
            //if (RawRcChanHandler == null)
            //    RawRcChanHandler = RawRcChanUpdateRx;//assign function ptr

            myLinkMan.RcRawChanRx
                        .ObserveOn(TaskPoolScheduler.Default.DisableOptimizations(typeof(ISchedulerLongRunning)))
                        .Take(1) //only look for a single update to init the vals
                        .Subscribe(msg => RawRcChanUpdateRx(msg));
        }

        private void RawRcChanUpdateRx(MavlinkMsgEventArgs<mavlink_rc_channels_raw_t> msg)
        {
            Chan1 = msg.MavLinkMessage.chan1_raw;
            Chan2 = msg.MavLinkMessage.chan2_raw;
            Chan3 = msg.MavLinkMessage.chan3_raw;
            Chan4 = msg.MavLinkMessage.chan4_raw;
            Chan5 = msg.MavLinkMessage.chan5_raw;
            //            Chan6 = msg.MavLinkMessage.chan6_raw;
        }

        //private mavlink_rc_channels_raw_t myRcChanVals;//??
        //private MavLinkManager.MavLinkMessageHandler<mavlink_vfr_hud_t> VfrHandler;
        private void myLinkMan_VfrHUDRx(MavlinkMsgEventArgs<mavlink_vfr_hud_t> msg)
        {
            alt = msg.MavLinkMessage.alt;
        }

        private volatile MAV_STATE mySysState;
        /// <summary>
        /// watches the system state
        /// </summary>
        /// <param name="msg"></param>
        //private void HeartBeatRx(MavlinkMsgEventArgs<mavlink_heartbeat_t> msg)
        //{
        //    mySysState = ((HeartbeatEventArgs)msg).system_status;
        //}




        /// <summary>
        /// launches from ground to give alt (m)
        /// </summary>
        /// <param name="alt"></param>
        public virtual void Launch(uint alt = 3)
        {
            //<entry value="22" name="MAV_CMD_NAV_TAKEOFF">
            //        <description>Takeoff from ground / hand</description>
            //        <param index="1">Minimum pitch (if airspeed sensor present), desired pitch without sensor</param>
            //        <param index="2">Empty</param>
            //        <param index="3">Empty</param>
            //        <param index="4">Yaw angle (if magnetometer present), ignored without magnetometer</param>
            //        <param index="5">Latitude</param>
            //        <param index="6">Longitude</param>
            //        <param index="7">Altitude</param>
            //   </entry>
            mavlink_command_long_t cmd = new mavlink_command_long_t();
            cmd.command = (ushort)MAV_CMD.TAKEOFF;
            cmd.param7 = alt;

            Launch(cmd);
        }

        /// <summary>
        /// Untested with anything other than 3DR IRis.  Iris doesn't support.
        /// </summary>
        /// <param name="cmd"></param>
        protected void Launch(mavlink_command_long_t cmd)
        {
            cmd.target_component = rcSetVals.target_component;
            cmd.target_system = rcSetVals.target_system;

            myLinkMan.SendMsg<mavlink_command_long_t>(myWriteStream, MAVLINK_MSG_ID.COMMAND_LONG, cmd);
        }


        private Task ReleaseTask;
        virtual public void ReleaseControlAsync()
        {
            //give control back to Mav 
            ReleaseTask = Task.Run(new Action(releaseOverride));

        }

        virtual public void ReleaseControl()
        {
            releaseOverride();
        }

        /// <summary>
        /// sends the commands to release control back to the RC unit and stops the sending thread.
        /// </summary>
        virtual protected async void releaseOverride()
        {
            //RcRawChanEventArgs chan = ((RcRawChanEventArgs)pgdRcChans.SelectedObject);

            ////send all 0 vals except for the destination/target
            mavlink_rc_channels_override_t rcOverride = new mavlink_rc_channels_override_t();

            rcOverride.target_system = rcSetVals.target_system;
            rcOverride.target_component = rcSetVals.target_component;

            lock (this) rcSetVals = rcOverride;//reset the values.

            sendRcTimer?.Change(0, sleepTime);//update immediately

            //await for a few updataes to send
            await Task.Delay(500).ContinueWith(t =>
            {
                sendRcTimer?.Change(Timeout.Infinite, Timeout.Infinite);
                TakeControlCalled = HasCtl = false;
            });
        }

        public void RebootMav()
        {
            ReleaseControlAsync();

            mavlink_command_long_t cmd = new mavlink_command_long_t();

            cmd.command = (byte)MAV_CMD.PREFLIGHT_REBOOT_SHUTDOWN;
            cmd.param1 = (float)RebootShutdown.Reboot;
            cmd.target_system = rcSetVals.target_system;//get the system ID to shutdown

            myLinkMan.SendMsg<mavlink_command_long_t>(myWriteStream, MAVLINK_MSG_ID.COMMAND_LONG, cmd);
        }

        #region start TM stream
        /// <summary>
        /// sends a request to the UAV to start its telemetry stream.
        /// </summary>
        /// <param name="id"></param>
        /// <param name="hzrate"></param>
        public void RequestDatastream(MAV_DATA_STREAM id, int hzrate)
        {
            RequestDatastream(id, hzrate, true);

            TMstreamEnabled = true;
        }

        public void StopDatastream(MAV_DATA_STREAM id)
        {
            RequestDatastream(id, 1, false);

            TMstreamEnabled = false;
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="id"></param>
        /// <param name="hzrate"></param>
        /// <param name="startStop"></param>
        private void RequestDatastream(MAV_DATA_STREAM id, int hzrate, bool start)
        {
            //var interval = new mavlink_command_int_t()
            //{
            //    command = (ushort)MAV_CMD.SET_MESSAGE_INTERVAL,
            //    param1 = (int)id,
            //};
            mavlink_request_data_stream_t req = new mavlink_request_data_stream_t();
            req.target_system = rcSetVals.target_system;
            req.target_component = rcSetVals.target_component;

            byte val = 1;

            if (!start)
                val = 0;

            req.req_message_rate = (byte)hzrate;
            req.start_stop = val; // start
            req.req_stream_id = (byte)id; // id

            //**TODO: can we use a task here? or should we look @ making a send queue?
            myLinkMan.SendMsg(myWriteStream, MAVLINK_MSG_ID.REQUEST_DATA_STREAM, req, 2);
        }
        #endregion 

        #region send loiter WP

        //public void 

        #endregion 


        //System.Diagnostics.Stopwatch mySW;
        void RcTimerTick(object state)
        {
            // call send uplink cmd method
            if (TakeControlCalled) SendRcCmd();
        }

        private void HbTimerTick(object state)
        {
            myLinkMan.SendMsg<mavlink_heartbeat_t>(myWriteStream, MAVLINK_MSG_ID.HEARTBEAT, hb);//, format:myLinkMan.MavlinkWireVersion);
        }

        //public event MavLinkManager.MavLinkMessageHandler<mavlink_mission_ack_t> MissionAck
        //{
        //    add { myLinkMan.MissionAckRx += value; }
        //    remove { myLinkMan.MissionAckRx -= value; }
        //}

        //**TODO: should we auto-remove the CB when we get it?
        /// <summary>
        /// 
        /// </summary>
        /// <param name="lat"></param>
        /// <param name="lon"></param>
        /// <param name="alt"></param>
        /// <param name="MissionAckCB"></param>
        /// <param name="frame"></param>
        public virtual void GoToPoint(float lat, float lon, float alt,
                                    float minRadius = 1,
                                    uint loiterTime = 0,
                                    //MavLinkManager.MavLinkMessageHandler<mavlink_mission_ack_t> MissionAckCB = null,
                                    MAV_FRAME frame = MAV_FRAME.GLOBAL_RELATIVE_ALT)
        {
            //**TODO: chck input is non-0!
            if (lat == 0 || lon == 0 || alt == 0)
                throw new ArgumentOutOfRangeException(
                                        "must provide non-zero lat, lon, and alt");

            mavlink_mission_item_t cmd = new mavlink_mission_item_t();
            //MAV_CMD.;
            cmd.command = (byte)MAV_CMD.WAYPOINT;
            cmd.target_system = rcSetVals.target_system;
            cmd.target_component = rcSetVals.target_component;
            //AP Mission planner is in conflict with the mavlink_mission_item_t comments on param1/2
            //1/2 swapped.
            cmd.param2 = minRadius;//minimum radius (m)
            cmd.param1 = loiterTime;//secs to loiter
            //cmd.seq = 0;//set index = 0 every time
            cmd.current = 2;//BitConverter.GetBytes(true)[0];
            cmd.autocontinue = (byte)AutoContinueModes.Yes;
            cmd.x = lat;
            cmd.y = lon;
            cmd.z = alt;
            cmd.frame = (byte)frame;

            ////**TODO: need to sub to mission_ack?
            //if (MissionAckCB != null)
            //    myLinkMan.MissionAckRx += MissionAckCB;

            SetMode(ArduModes.Guided);

            //set a Guided waypoint
            myLinkMan.SendMsg<mavlink_mission_item_t>(myWriteStream, MAVLINK_MSG_ID.MISSION_ITEM, cmd);
        }

        virtual public async Task<bool> UploadMissionWaypoint(float lat, float lon, float alt, ushort waypointIndex,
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
            cmd.target_system = rcSetVals.target_system;
            cmd.target_component = rcSetVals.target_component;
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
            accepted = false;

            //set a Guided waypoint
            myLinkMan.SendMsg<mavlink_mission_item_t>(myWriteStream, MAVLINK_MSG_ID.MISSION_ITEM, cmd);

            //wait for ack....
            //missionAckAre.WaitOne(4000);//timeout after 4 sec.

            return accepted;
        }

        /// <summary>
        /// must call this before uploading mission waypnts.
        /// </summary>
        public void SendMissionWaypointCount(ushort count)
        {
            mavlink_mission_count_t cmd = new mavlink_mission_count_t();
            cmd.count = count;
            cmd.target_component = ComponetID;
            cmd.target_system = SystemID;

            myLinkMan.SendMsg<mavlink_mission_count_t>(myWriteStream, MAVLINK_MSG_ID.MISSION_COUNT, cmd);
        }

        /// <summary>
        /// sends a msg to mark the end of mission waypoint editing
        /// </summary>
        virtual public async Task<bool> EndMissionWaypoints()
        {
            //**TODO: need refactor.  not sure this was ever valid?  Appears not valid in MAV2.0, as no ENUM_END val

            var req = new mavlink_mission_ack_t();
            req.target_system = SystemID;
            req.target_component = ComponetID;
            req.type = (byte)MAV_MISSION_RESULT.MAV_MISSION_ACCEPTED;//tell the AV that this is end of waypoints

            myLinkMan.SendMsg<mavlink_mission_ack_t>(myWriteStream, MAVLINK_MSG_ID.MISSION_ACK, req);

            //           return true;

            //return false to indicate no-op, but avoid larger re-factor right now
            return await Task.FromResult(false);
        }

        protected volatile bool accepted = false;
        private void MissionuploadAck(MavlinkMsgEventArgs<mavlink_mission_ack_t> msg)
        {
            if (((MissionAckventArgs)msg).Result == MAV_MISSION_RESULT.MAV_MISSION_ACCEPTED)
            {
                //myLinkMan.MissionAckRx -= MissionuploadAck;
                accepted = true;
            }
            //else give some feed back?

            missionAckAre.Set();//unblock the waiting thread
        }

        public virtual void ClearMission()
        {
            mavlink_mission_clear_all_t cmd = new mavlink_mission_clear_all_t();
            cmd.target_component = ComponetID;
            cmd.target_system = SystemID;

            myLinkMan.SendMsg<mavlink_mission_clear_all_t>(myWriteStream, MAVLINK_MSG_ID.MISSION_CLEAR_ALL, cmd, 2);
        }

        /// <summary>
        /// Sends the MAV_CMD.COMPONENT_ARM_DISARM command to start the motors
        /// </summary>
        public virtual void ArmMotors()
        {
            mavlink_command_long_t cmd = new mavlink_command_long_t();
            cmd.command = (ushort)MAV_CMD.COMPONENT_ARM_DISARM;
            cmd.param1 = BitConverter.GetBytes(true)[0];
            cmd.target_component = 250;//??
            cmd.target_system = rcSetVals.target_system;


            myLinkMan.SendMsg<mavlink_command_long_t>(myWriteStream, MAVLINK_MSG_ID.COMMAND_LONG, cmd);

            Armed = true;
        }

        /// <summary>
        /// Set the flight mode
        /// </summary>
        /// <param name="mode"></param>
        public virtual void SetMode(ArduModes mode)
        {
            mavlink_set_mode_t cmd = new mavlink_set_mode_t();
            cmd.base_mode = (byte)1;//????**TODO
            cmd.custom_mode = (byte)mode;
            cmd.target_system = rcSetVals.target_system;


            myLinkMan.SendMsg<mavlink_set_mode_t>(myWriteStream, MAVLINK_MSG_ID.SET_MODE, cmd);
        }

        /// <summary>
        /// Set the "home" location (lat/lon)
        /// </summary>
        public void SetHome(bool useCurrent, mavlink_gps_raw_int_t gps)
        {
            if (useCurrent)
                SetHome();
        }

        public void SetHome()
        {
            //**Need more determinism?  did it work?  look for ack, and re-send on time-out?

            mavlink_command_long_t cmd = new mavlink_command_long_t();
            cmd.command = (ushort)MAV_CMD.DO_SET_HOME;
            cmd.param1 = BitConverter.GetBytes(true)[0];

            myLinkMan.SendMsg<mavlink_command_long_t>(myWriteStream, MAVLINK_MSG_ID.COMMAND_LONG, cmd);
        }

        private void SendRcCmd()
        {
            mavlink_rc_channels_override_t sendVals;

            try
            {
                HasCtl = true;//signal the thread is running

                lock (this)
                    sendVals = rcSetVals;//get a copy to send

                myLinkMan.SendMsg<mavlink_rc_channels_override_t>(myWriteStream, MAVLINK_MSG_ID.RC_CHANNELS_OVERRIDE,
                                                                        sendVals);
            }
            catch (Exception e)
            {
#if DEBUG
                System.Diagnostics.Debug.WriteLine("error sending control msgs: " + e.ToString());
#endif
            }
            finally
            {
                //HasCtl = false;
#if DEBUG
                //System.Diagnostics.Debug.WriteLine("exiting thread: " + "...unknownThread.CurrentThread.Name);
#endif
            }
        }
    }
}