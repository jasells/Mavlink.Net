using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MAVLink;


namespace MAVLink.Extensions
{
    /// <summary>
    /// Provides interface for controlling a MAV via MavLink data link.
    /// </summary>
    public class MavController : IDisposable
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
        private Task updateTask;
        protected Timer sendTimer;
        private bool runUpdateThread;//, running = false;
        private int sleepTime = 50;
        public MavLinkManager LinkManager { get { return myLinkMan; } }
        protected MavLinkManager myLinkMan;
        protected ManualResetEvent sendBlocker;
        protected AutoResetEvent missionAckAre;
        protected System.IO.Stream myWriteStream;

        /// <summary>
        /// these values may be changed to vars instead of constants to allow different child class impls.
        /// need to be vars so we can do cal
        /// </summary>
        public const ushort RawMin = 1000;
        public const ushort RawMax = 2000;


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
            //create a synchronized stream to make sure we 
            myWriteStream = System.IO.Stream.Synchronized(writeStream);

            runUpdateThread = HasCtl = false;////by default, we don't have control
            sendBlocker = new ManualResetEvent(true);

            // not sure about this.  Apparently Timer changed
            sendTimer = new Timer(new TimerCallback(TimerTick), null, 0, 0);

            ThreadFactory();

            rcSetVals = new mavlink_rc_channels_override_t();
            rcSetVals.target_component = ComponentID;
            rcSetVals.target_system = SystemID;

            hb.type = (byte)MAV_TYPE.GCS;
            hb.autopilot = (byte)MAV_AUTOPILOT.INVALID;

            myLinkMan = linkManager;

            //set up event handler to get the alt.
            VfrHandler = myLinkMan_VfrHUDRx;
            myLinkMan.VfrHUDRx += VfrHandler;

            myLinkMan.HeartBeatRx += HeartBeatRx;

            //blocking by default
            missionAckAre = new AutoResetEvent(false);
        }


        public void Dispose()
        {
            //unsubscribe event handlers
            myLinkMan.VfrHUDRx -= VfrHandler;
            myLinkMan.HeartBeatRx -= HeartBeatRx;

            //if (HasCtl)
            //{
            runUpdateThread = false;//allow the thread to exit
            ReleaseControlAsync();
            ReleaseTask.Wait();//wait for the task to complete.
            //}

            sendTimer.Dispose();

            myLinkMan = null;//remove ref
        }

        private void ThreadFactory()
        {
            updateTask = new Task(new Action(ThreadRunner));
            //updateThread = new Thread(new ThreadStart(ThreadRunner));
            //updateThread.Name = "MavController-worker";
            //updateThread.IsBackground = true;
        }

        #endregion


        private bool TakeControlCalled = false;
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
            sendBlocker.Set();

            if (!TakeControlCalled)
                //updateThread.Start();
                updateTask.Start();

            TakeControlCalled = true;

            //restart timer
            sendTimer.Change(0, sleepTime - 10);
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
            sendBlocker.Set();

            if (!TakeControlCalled)//only start thread if not started
                //updateThread.Start();
                updateTask.Start();

            TakeControlCalled = true;

            //restart timer
            sendTimer.Change(0, sleepTime - 10);
        }

        private MavLinkManager.MavLinkMessageHandler<mavlink_rc_channels_raw_t> RawRcChanHandler;
        private void SetupRcChanlSub()
        {
            if (RawRcChanHandler == null)
                RawRcChanHandler = RawRcChanUpdateRx;//assign function ptr

            myLinkMan.RcRawChanRx += RawRcChanHandler;//sub to event
        }

        private void RawRcChanUpdateRx(MavLinkManager.MavlinkMsgEventArgs<mavlink_rc_channels_raw_t> msg)
        {
            Chan1 = msg.MavLinkMessage.chan1_raw;
            Chan2 = msg.MavLinkMessage.chan2_raw;
            Chan3 = msg.MavLinkMessage.chan3_raw;
            Chan4 = msg.MavLinkMessage.chan4_raw;
            Chan5 = msg.MavLinkMessage.chan5_raw;
            //            Chan6 = msg.MavLinkMessage.chan6_raw;
            //un-subscribe?
            myLinkMan.RcRawChanRx -= RawRcChanHandler;
        }

        //private mavlink_rc_channels_raw_t myRcChanVals;//??
        private MavLinkManager.MavLinkMessageHandler<mavlink_vfr_hud_t> VfrHandler;
        private void myLinkMan_VfrHUDRx(MavLinkManager.MavlinkMsgEventArgs<mavlink_vfr_hud_t> msg)
        {
            alt = msg.MavLinkMessage.alt;
        }

        private volatile MAV_STATE mySysState;
        /// <summary>
        /// watches the system state
        /// </summary>
        /// <param name="msg"></param>
        private void HeartBeatRx(MavLinkManager.MavlinkMsgEventArgs<mavlink_heartbeat_t> msg)
        {
            mySysState = ((HeartbeatEventArgs)msg).system_status;
        }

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

        /// <summary>
        /// Forces an immediate update using the values vurrently set.
        /// </summary>
        public void DoAtomicUpdate()
        {
            sendBlocker.Set();//release the send thread's block to send one update, even if not scheduled to do so now.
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
        virtual protected void releaseOverride()
        {
            //RcRawChanEventArgs chan = ((RcRawChanEventArgs)pgdRcChans.SelectedObject);

            ////send all 0 vals except for the destination/target
            mavlink_rc_channels_override_t rcOverride = new mavlink_rc_channels_override_t();

            rcOverride.target_system = rcSetVals.target_system;
            rcOverride.target_component = rcSetVals.target_component;

            lock (this)
                rcSetVals = rcOverride;//reset the values.

            //Thread.Sleep(500);//give some time to send a few updates.
            Task.Delay(500);

            //last: stop thread?  **TODO: check if this is needed.  May not need to kill the thread, only 
            // suspend it, or block it until needed again?

            //stop the timer.
            //**TODO: sometimes get error inside of DIspose... here.
            sendTimer.Change(Timeout.Infinite, Timeout.Infinite);

            //stop sending updates.
            sendBlocker.Reset();

            HasCtl = false;

            //**TODO: need an event here to notify that the release is finished?
        }

        public void RebootMav()
        {
            ReleaseControlAsync();

            mavlink_command_long_t cmd = new mavlink_command_long_t();

            cmd.command = (byte)MAV_CMD.PREFLIGHT_REBOOT_SHUTDOWN;
            cmd.param1 = (float)RebootShutdown.Reboot;
            cmd.target_system = rcSetVals.target_system;//get the system ID to shutdown

            lock (myLinkMan)
                myLinkMan.SendMsg<mavlink_command_long_t>(myWriteStream, MAVLINK_MSG_ID.COMMAND_LONG, cmd);
        }

        #region start TM stream
        /// <summary>
        /// sends a request to the UAV to start its telemetry stream.
        /// </summary>
        /// <param name="id"></param>
        /// <param name="hzrate"></param>
        public void RequestDatastream(MAVLink.MAV_DATA_STREAM id, int hzrate)
        {
            RequestDatastream(id, hzrate, true);

            TMstreamEnabled = true;
        }

        public void StopDatastream(MAVLink.MAV_DATA_STREAM id)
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
        private void RequestDatastream(MAVLink.MAV_DATA_STREAM id, int hzrate, bool start)
        {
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
            lock (myLinkMan)
                myLinkMan.SendMsg<mavlink_request_data_stream_t>(myWriteStream, MAVLINK_MSG_ID.REQUEST_DATA_STREAM, req, 2);

        }
        #endregion 

        #region send loiter WP

        //public void 

        #endregion 


        //System.Diagnostics.Stopwatch mySW;
        void TimerTick(object state)
        {
            sendBlocker.Set();//signal sender to send
        }

        public event MavLinkManager.MavLinkMessageHandler<mavlink_mission_ack_t> MissionAck
        {
            add { myLinkMan.MissionAckRx += value; }
            remove { myLinkMan.MissionAckRx -= value; }
        }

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
                                    MavLinkManager.MavLinkMessageHandler<mavlink_mission_ack_t> MissionAckCB = null,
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

            //**TODO: need to sub to mission_ack?
            if (MissionAckCB != null)
                myLinkMan.MissionAckRx += MissionAckCB;

            SetMode(ArduModes.Guided);

            //set a Guided waypoint
            lock (myLinkMan)
                myLinkMan.SendMsg<mavlink_mission_item_t>(myWriteStream, MAVLINK_MSG_ID.MISSION_ITEM, cmd);
        }

        virtual public bool UploadMissionWaypoint(float lat, float lon, float alt, ushort waypointIndex,
                            float minRadius = 1,
                            uint loiterTime = 0,
                            AutoContinueModes autoContinue = AutoContinueModes.Yes,
                            MavLinkManager.MavLinkMessageHandler<mavlink_mission_ack_t> MissionAckCB = null,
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

            //**TODO: need to sub to mission_ack?
            if (MissionAckCB != null)
                myLinkMan.MissionAckRx += MissionAckCB;

            //not Rx-ing acks...
            //myLinkMan.MissionAckRx += MissionuploadAck;

            //reset flagto know if the ack was Rx, or it timed out.
            accepted = false;

            //set a Guided waypoint
            lock (myLinkMan)
                myLinkMan.SendMsg<mavlink_mission_item_t>(myWriteStream, MAVLINK_MSG_ID.MISSION_ITEM, cmd);

            //wait for ack....
            missionAckAre.WaitOne(4000);//timeout after 4 sec.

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

            lock (myLinkMan)
                myLinkMan.SendMsg<mavlink_mission_count_t>(myWriteStream, MAVLINK_MSG_ID.MISSION_COUNT, cmd);
        }

        /// <summary>
        /// sends a msg to mark the end of mission waypoint editing
        /// </summary>
        virtual public bool EndMissionWaypoints()
        {
            MAVLink.mavlink_mission_ack_t req = new MAVLink.mavlink_mission_ack_t();
            req.target_system = SystemID;
            req.target_component = ComponetID;
            req.type = (byte)MAV_MISSION_RESULT.ENUM_END;//tell the AV that this is end of waypoints

            lock (myLinkMan) myLinkMan.SendMsg<mavlink_mission_ack_t>(myWriteStream, MAVLINK_MSG_ID.MISSION_ACK, req);

            return true;
        }

        protected volatile bool accepted = false;
        private void MissionuploadAck(MavLinkManager.MavlinkMsgEventArgs<mavlink_mission_ack_t> msg)
        {
            if (((MissionAckventArgs)msg).Result == MAV_MISSION_RESULT.MAV_MISSION_ACCEPTED)
            {
                myLinkMan.MissionAckRx -= MissionuploadAck;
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

            lock (myLinkMan)
            {
                myLinkMan.SendMsg<mavlink_mission_clear_all_t>(myWriteStream, MAVLINK_MSG_ID.MISSION_CLEAR_ALL, cmd, 2);
            }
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

            lock (myLinkMan)
                myLinkMan.SendMsg<mavlink_command_long_t>(myWriteStream, MAVLINK_MSG_ID.COMMAND_LONG, cmd);

            Armed = true;
        }

        /// <summary>
        /// Set the flight mode
        /// </summary>
        /// <param name="mode"></param>
        public virtual void SetMode(MAVLink.ArduModes mode)
        {
            mavlink_set_mode_t cmd = new mavlink_set_mode_t();
            cmd.base_mode = (byte)1;//????**TODO
            cmd.custom_mode = (byte)mode;
            cmd.target_system = rcSetVals.target_system;

            lock (myLinkMan)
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

            lock (myLinkMan)
                myLinkMan.SendMsg<mavlink_command_long_t>(myWriteStream, MAVLINK_MSG_ID.COMMAND_LONG, cmd);
        }

        private void ThreadRunner()
        {
            System.Diagnostics.Stopwatch sw = new System.Diagnostics.Stopwatch();
            sw.Start();
            mavlink_rc_channels_override_t sendVals;

            try
            {
                while (runUpdateThread)
                {
                    HasCtl = true;//signal the thread is running

                    lock (this)
                        sendVals = rcSetVals;//get a copy to send

                    //send the msgs, then wait.
                    lock (myLinkMan)
                        myLinkMan.SendMsg<mavlink_rc_channels_override_t>(myWriteStream, MAVLINK_MSG_ID.RC_CHANNELS_OVERRIDE,
                                                                            sendVals);//, 2, sleepTime);

                    if (sw.ElapsedMilliseconds > 1000 - sleepTime)
                    {
                        lock (myLinkMan)
                            myLinkMan.SendMsg<mavlink_heartbeat_t>(myWriteStream, MAVLINK_MSG_ID.HEARTBEAT, hb);

                        sw.Reset();
                    }

                    //Thread.Sleep(sleepTime);

                    //HasCtl = false;//signal the thread is entering wait...
                    sendBlocker.WaitOne();//allow the TX thread to be "suspended"
                    sendBlocker.Reset();
                }
            }
            catch (Exception e)
            {
#if DEBUG
                System.Diagnostics.Debug.WriteLine("error sending control msgs: " + e.ToString());
#endif
            }
            finally
            {
                sw.Stop();
                HasCtl = false;
#if DEBUG
                //System.Diagnostics.Debug.WriteLine("exiting thread: " + "...unknownThread.CurrentThread.Name);
#endif
            }
        }
    }
}