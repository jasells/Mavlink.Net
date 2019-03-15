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
    abstract public partial class MavController : IDisposable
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
        public bool Armed
        {
            get => myArmedState ;

            protected set
            {
                if (myArmedState != value)
                    ArmedStateChanged?.Invoke(this, myArmedState = value);
            }
        }
        private bool myArmedState = false;

        //**TODO: refactor needed: Armed prop belongs on linkman, not controller.  Controller base class needs
        //to move into Core so it can interact internally with linkMan for this (otherwise, linkman can't know what context of ack)?

        //possibly we need to refactor to NotifyPropchanged?

        public event EventHandler<bool> ArmedStateChanged;

        public IObservable<System.Reactive.EventPattern<bool>> ArmedStateChangeRx
        {
            get; private set;
        }

        public bool TMstreamEnabled { get; private set; }

        /// <summary>
        /// returns the version (1.0/2.0) currently negotiated for use over the wire/air between 
        /// the the two nodes  GCS/MAV
        /// </summary>
        public MavlinkWireVersion MavlinkWireVersion => myLinkMan.MavlinkWireVersion;

        public byte SystemID { get { return rcSetVals.target_system; } }
        public byte ComponentID { get { return rcSetVals.target_component; } }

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

        /// <summary>
        /// 0-100%  Maps to Chan3 in MavController
        /// </summary>
        virtual public ushort Throttle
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
        /// The mode from the mavlink_rc_channels_override_t msg or the mavlink_rc_channels_raw_t.
        /// Setting this mode will set the val of the mavlink_rc_channels_override_t mode channel
        /// when OverrideRC() is called.
        /// </summary>
        virtual public RcModes RcMode
        {
            get { return (RcModes)Chan5; }
            set { Chan5 = (ushort)value; }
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

                    //if (p.Name.Contains("STAT_RUNTIME"))
                    //{
                    //    float t = p.RawVal;
                    //}

                    //see any params sent
                    Debug.WriteLine($"got Param { p.Name } index:[{ p.Index }] valType[{p.ParameterType}] rawval:[{p.RawVal}] nativeVal:[{p.Value}] paramCount:[{p.ParameterCount}]");
                });

            MavlinkVersionHandshake();
                                 
            //wire up the Rx wrpper of the event
            ArmedStateChangeRx = Observable.FromEventPattern<bool>(h => this.ArmedStateChanged += h,
                                                                   h => this.ArmedStateChanged -= h);

            MissionRequestObserver = myLinkMan.MissionRequestRx
                                            .Where(req => req.MissionType == MAV_MISSION_TYPE.MISSION)
                                            .Subscribe(req =>
                                            {
                                                Debug.WriteLine($"mission item req: {req.MissionIndex}");

                                                SendMissionItemUpdate(req.MissionIndex);
                                            });
        }


        /// <summary>
        /// use the default name provided to requst the full parameter list from remote system
        /// </summary>
        /// <param name="name"></param>
        public void RequstParameter(string name = "all")
        {
            if(name == "all")
            {
                ListAllParameters();
            }
            else
            {
                throw new NotImplementedException();
            }
        }

        private void ListAllParameters()
        {
            var cmd = new mavlink_param_request_list_t
            {
                target_system = SystemID,
                target_component = ComponentID,//some GC use MAV_COMP_ID_ALL to force all params, even sub-systems
            };

            SendMsg( MAVLINK_MSG_ID.PARAM_REQUEST_LIST, cmd);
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
                handshakeTimeout = new Timer((state) => StopVersionReq(), null, timeout, Timeout.Infinite);//only call once

            if (handshakeTimer == null)
                handshakeTimer = new Timer((state) => RequestMavlink20(), null, 50, 300);
        }

        private void StopVersionReq()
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

                        StopVersionReq();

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

            SendMsg( MAVLINK_MSG_ID.COMMAND_INT, 
                    cmd, 
                    format: MavlinkWireVersion.Mavlink20);
        }

        /// <summary>
        /// requests Auto Pilot s/w version
        /// </summary>
        /// <param name="state"></param>
        public void RequestAutoPilotVersion()
        {
            //**TODO: Should I make a Send20, or set a flag?
            SendMsg(MAVLINK_MSG_ID.AUTOPILOT_VERSION_REQUEST, new mavlink_autopilot_version_request_t());
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="paramName">16 char or less string</param>
        /// <param name="val"></param>
        /// <param name="type"></param>
        public void SetParameter(string paramName, float val, MAV_PARAM_TYPE type)
        {
            if (paramName.Length > 16) throw new ArgumentOutOfRangeException($"{nameof(paramName)}", "must be < 16 chars");

            var pset = new mavlink_param_set_t
            {
                param_id = new byte[16],
                target_component = ComponentID,
                target_system = SystemID,
                param_type = (byte)type,
                param_value = val
            };

            System.Text.Encoding.UTF8.GetBytes(paramName).CopyTo(pset.param_id, 0);

            SendMsg( MAVLINK_MSG_ID.PARAM_SET, pset); //**TODO: set up a timeout for the ack, and re-send?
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
        /// 
        /// </summary>
        /// <param name="alt"></param>
        /// <returns></returns>
        abstract public Task<bool> LaunchAsync(uint alt = 3);


        //**TODO: refactor Launch so that there are 2x different methods:
        // 1) Launch to a waypoint (enter Auto mode, follow a mission) waypoint is param
        // 2) Launch into Loiter/Position Hold w/ alt input, using current position
        // 3) ?? Do #2, change to stabilize/alt hold after launch?  a.k.a. manual-assist launch?



        ///// <summary>
        ///// launches from ground to given alt (m)
        ///// </summary>
        ///// <param name="alt"></param>
        //public virtual void Launch(uint alt = 3)
        //{
        //    //<entry value="22" name="MAV_CMD_NAV_TAKEOFF">
        //    //        <description>Takeoff from ground / hand</description>
        //    //        <param index="1">Minimum pitch (if airspeed sensor present), desired pitch without sensor</param>
        //    //        <param index="2">Empty</param>
        //    //        <param index="3">Empty</param>
        //    //        <param index="4">Yaw angle (if magnetometer present), ignored without magnetometer</param>
        //    //        <param index="5">Latitude</param>
        //    //        <param index="6">Longitude</param>
        //    //        <param index="7">Altitude</param>
        //    //   </entry>
        //    mavlink_command_long_t cmd = new mavlink_command_long_t();
        //    cmd.command = (ushort)MAV_CMD.TAKEOFF;
        //    cmd.param7 = alt;

        //    Launch(cmd);
        //}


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

            SendMsg( MAVLINK_MSG_ID.COMMAND_LONG, cmd);
        }

        #region start TM stream
        /// <summary>
        /// sends a request to the UAV to start its telemetry stream.
        /// Depricated? https://mavlink.io/en/messages/common.html#MAV_DATA_STREAM
        /// </summary>
        /// <param name="id"></param>
        /// <param name="hzrate"></param>
        public void RequestDatastream(MAV_DATA_STREAM id = MAV_DATA_STREAM.ALL, int hzrate = 10)
        {
            RequestDatastream(id, hzrate, true);

            TMstreamEnabled = true;
        }

        virtual public void StopDatastream(MAV_DATA_STREAM id)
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
            SendMsg( MAVLINK_MSG_ID.REQUEST_DATA_STREAM, req, 2);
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
            SendMsg( MAVLINK_MSG_ID.HEARTBEAT, hb);//, format:myLinkMan.MavlinkWireVersion);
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

            SetMode(MAV_MODE.GUIDED_DISARMED);

            //set a Guided waypoint
            SendMsg( MAVLINK_MSG_ID.MISSION_ITEM, cmd);
        }

        //virtual public async Task<bool> UploadMissionWaypoint(float lat, float lon, float alt, ushort waypointIndex,
        //                    float minRadius = 1,
        //                    uint loiterTime = 0,
        //                    AutoContinueModes autoContinue = AutoContinueModes.Yes,
        //                    //MavLinkManager.MavLinkMessageHandler<mavlink_mission_ack_t> MissionAckCB = null,
        //                    MAV_FRAME frame = MAV_FRAME.GLOBAL_RELATIVE_ALT)
        //{
        //    //**TODO: chck input is non-0!
        //    if (lat == 0 || lon == 0)
        //        throw new ArgumentOutOfRangeException(
        //                                "must provide non-zero lat, lon");

        //    mavlink_mission_item_t cmd = new mavlink_mission_item_t();
        //    //MAV_CMD.;
        //    cmd.command = (byte)MAV_CMD.WAYPOINT;
        //    cmd.target_system = rcSetVals.target_system;
        //    cmd.target_component = rcSetVals.target_component;
        //    //AP Mission planner is in conflict with the mavlink_mission_item_t comments on param1/2
        //    //1/2 swapped.
        //    cmd.param2 = minRadius;//minimum radius (m)
        //    cmd.param1 = loiterTime;//secs to loiter
        //    cmd.seq = waypointIndex;
        //    cmd.current = 0;//don't know why this is set to 2!?
        //    cmd.autocontinue = (byte)autoContinue;
        //    cmd.x = lat;
        //    cmd.y = lon;
        //    cmd.z = alt;
        //    cmd.frame = (byte)frame;

        //    ////**TODO: need to sub to mission_ack?
        //    //if (MissionAckCB != null)
        //    //    myLinkMan.MissionAckRx += MissionAckCB;

        //    //not Rx-ing acks...
        //    //myLinkMan.MissionAckRx += MissionuploadAck;

        //    //reset flagto know if the ack was Rx, or it timed out.
        //    accepted = false;

        //    //set a Guided waypoint
        //    SendMsg( MAVLINK_MSG_ID.MISSION_ITEM, cmd);

        //    //wait for ack....
        //    //missionAckAre.WaitOne(4000);//timeout after 4 sec.

        //    return accepted;
        //}

        /// <summary>
        /// must call this before uploading mission waypnts.
        /// </summary>
        public void SendMissionWaypointCount(ushort count)
        {
            mavlink_mission_count_t cmd = new mavlink_mission_count_t();
            cmd.count = count;
            cmd.target_component = ComponentID;
            cmd.target_system = SystemID;

            SendMsg( MAVLINK_MSG_ID.MISSION_COUNT, cmd);
        }


        //protected volatile bool accepted = false;
        //private void MissionuploadAck(MavlinkMsgEventArgs<mavlink_mission_ack_t> msg)
        //{
        //    if (((MissionAckEventArgs)msg).Result == MAV_MISSION_RESULT.MAV_MISSION_ACCEPTED)
        //    {
        //        //myLinkMan.MissionAckRx -= MissionuploadAck;
        //        accepted = true;
        //    }
        //    //else give some feed back?

        //    missionAckAre.Set();//unblock the waiting thread
        //}

        /// <summary>
        /// Sends the MAV_CMD.COMPONENT_ARM_DISARM command to start the motors (ardu pilot only?)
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
            cmd.target_system = rcSetVals.target_system;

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

        public virtual Task<MAV_RESULT> ArmSystem(bool arm = true)
        {
            return ArmMotors(arm);
        }

        /// <summary>
        /// returns a task that completes when the ack to given command is Rx, or timeout.
        /// </summary>
        /// <param name="cmd"></param>
        /// <param name="timeout"></param>
        /// <returns></returns>
        protected Task<MAV_RESULT> CommandAck(MAV_CMD cmd, int timeout = 2000)
        {
            return myLinkMan.CmdAckRx
                            .ObserveOn(MavLink.Net.Core.Rx.SerialScheduler.DefaultScheduler)
                            .Where(ack => ack.Command == cmd)
                            .Take(1)
                            .ToTask(new CancellationTokenSource(timeout).Token)
                            .ContinueWith(t =>
                            {
                                if (!t.IsCanceled)//response rx
                                {
                                    return t.Result.Result;
                                }
                                else if(t.IsFaulted)
                                {
                                    throw t.Exception;
                                }
                                else //cancelled or timeout
                                {
                                    Debug.WriteLine($"{cmd} failed, task status: {t.Status} ");
                                    return MAV_RESULT.FAILED;
                                }
                            });
        }

        protected Task<MAV_RESULT> SetModeAck(int timeout = 2000) => CommandAck(MAV_CMD.SET_MODE, timeout);
        //{
        //    return myLinkMan.CmdAckRx
        //                    .ObserveOn(MavLink.Net.Core.Rx.SerialScheduler.DefaultScheduler)
        //                    .Where(ack => ack.Command == MAV_CMD.SET_MODE)
        //                    .Take(1)
        //                    .ToTask(new CancellationTokenSource(timeout).Token)
        //                    .ContinueWith(t =>
        //                    {
        //                        if (!t.IsCanceled)
        //                        {
        //                            return t.Result.Result;
        //                        }
        //                        else if (t.IsFaulted)
        //                        {
        //                            throw t.Exception;
        //                        }
        //                        else
        //                        {
        //                            return MAV_RESULT.FAILED;
        //                        }
        //                    });
        //}

        //protected async Task<MAV_RESULT> WaitForModeChangeAck()
        //{

        //}

        //**TODO: this needs major refactor!  need a single method, async, that takes desired state
        //arm/disarm  AND does safety checks! (esp for disarm)?

        //**TODO  also need set/config safet check settings!

        /// <summary>
        /// Sends the MAV_CMD.COMPONENT_ARM_DISARM command to start the motors (ardu pilot only?)
        /// </summary>
        public virtual async void DisarmMotors()
        {
            await ArmMotors(false).ConfigureAwait(false);

            //mavlink_command_long_t cmd = new mavlink_command_long_t();
            //cmd.command = (ushort)MAV_CMD.COMPONENT_ARM_DISARM;
            //cmd.param1 = BitConverter.GetBytes(false)[0];
            //cmd.target_component = (byte)MAV_COMPONENT.MAV_COMP_ID_SYSTEM_CONTROL;//250
            //cmd.target_system = rcSetVals.target_system;


            //SendMsg(MAVLINK_MSG_ID.COMMAND_LONG, cmd);

            //Armed = false;
        }

        /// <summary>
        /// Set the flight mode
        /// </summary>
        /// <param name="mode"></param>
        public virtual void SetMode(MAV_MODE mode)
        {
            mavlink_set_mode_t cmd = new mavlink_set_mode_t();
            cmd.base_mode = (byte)mode;//????**TODO
            cmd.target_system = rcSetVals.target_system;

            SendMsg( MAVLINK_MSG_ID.SET_MODE, cmd);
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

            SendMsg( MAVLINK_MSG_ID.COMMAND_LONG, cmd);
        }

        private void SendRcCmd()
        {
            mavlink_rc_channels_override_t sendVals;

            try
            {
                HasCtl = true;//signal the thread is running

                lock (this)
                    sendVals = rcSetVals;//get a copy to send

                SendMsg(MAVLINK_MSG_ID.RC_CHANNELS_OVERRIDE, sendVals);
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

        /// <summary>
        /// Sends a message per specified MAVLINK_MSG_ID.  Generics used to verify sending correct payload
        /// </summary>
        /// <typeparam name="TMavStruct"></typeparam>
        /// <param name="msgId"></param>
        /// <param name="payload"></param>
        public async void SendMsg<TMavStruct>( MAVLINK_MSG_ID msgId, TMavStruct payload, int sendCount = 1, int Hz = 20, MavlinkWireVersion format = MavlinkWireVersion.Mavlink10) where TMavStruct : struct
        {
            //**TODO: check MAVLINK_MSG_ID and TMavStruct match?

            if (myWriteStream == null) return;

            int sleep = (int)(1000 * 1f / Hz);

            //get the packet ( we need a local ref to the array for length)
            //**TODO: need to increment the msg sends for the sequence num.?
            //byte[] packet = GenerateMAVLinkPacket(msgId, payload, sequence++);

            byte[] packet;

            //if the dected version is 2.0, use it no matter what is specified in param?
            if (format != MavlinkWireVersion
                &&
                MavlinkWireVersion == MavlinkWireVersion.Mavlink20)
            {
                format = MavlinkWireVersion.Mavlink20;
            }

            if (format == MavlinkWireVersion.Mavlink10)
                packet = payload.GenPacket<TMavStruct>(msgId, sequence++);
            else
                packet = payload.GenPacket20<TMavStruct>(msgId, sequence++);


            for (int i = 0; i < sendCount; ++i, ++totalSends)
            {
                if (i > 0)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(sleep)).ConfigureAwait(false);
                    //assumes v 1.0
                    packet[2] = sequence++;
                }
                try
                {
                    //**TODO: fix this mess!

                    Debug.WriteLine($"sending {format} format msg: {msgId}");

                    //lock (this)//we can read and write @ same time... so lock on this for the send...//**TOOD: check might need some validation that we're ok
                    myWriteStream.Write(packet, 0, packet.Length);
                    myWriteStream.Flush();
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"{nameof(MavLinkManager)}.{nameof(SendMsg)} write error: " + ex);
                }
            }
        }
        private uint totalSends = 0x0;
        private volatile byte sequence = 0x0;
    }
}