using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MAVLink;


namespace MavTesting
{
    /// <summary>
    /// Provides interface for controlling a AMV via MavLink data link.
    /// </summary>
    public class MavController:IDisposable
    {
        /// <summary>
        /// indicates whether the controller is sending control signals to the UAV
        /// </summary>
        public bool HasCtl { get { return myHasCtl; } private set { myHasCtl = value; } }// = false;//by default, we don't have control
        private volatile bool myHasCtl;

        public bool TMstreamEnabled { get; private set; }

        private mavlink_rc_channels_override_t rcSetVals;
        private mavlink_heartbeat_t hb;
        private Thread updateThread;
        protected Timer sendTimer;
        private bool runUpdateThread;//, running = false;
        private int sleepTime = 50;
        protected MavLinkManager myLinkMan;
        protected ManualResetEvent sendBlocker;

        /// <summary>
        /// these values may be changed to vars instead of constants to allow different child class impls.
        /// </summary>
        protected const ushort min = 1000;
        protected const ushort max = 2000;

        /// <summary>
        /// 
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
                if (value > max) { value = max; }

                lock (this) { rcSetVals.chan4_raw = value; }
            }
        }

        public ushort Chan5
        {
            get { return rcSetVals.chan5_raw; }
            set
            {
                lock (this) { rcSetVals.chan5_raw = value; }
            }
        }

        #region life cycle methods

        /// <summary>
        /// 
        /// </summary>
        /// <param name="linkManager"></param>
        /// <param name="SystemID"></param>
        /// <param name="ComponentID"></param>
        public MavController(MavLinkManager linkManager, byte SystemID, byte ComponentID)
        {
            runUpdateThread = HasCtl = false;////by default, we don't have control
            sendBlocker = new ManualResetEvent(true);
            sendTimer = new Timer(new TimerCallback(TimerTick));
            
            ThreadFactory();

            rcSetVals = new mavlink_rc_channels_override_t();
            rcSetVals.target_component = ComponentID;
            rcSetVals.target_system = SystemID;

            hb.type = (byte)MAV_TYPE.GCS;
            hb.autopilot = (byte)MAV_AUTOPILOT.INVALID;

            myLinkMan = linkManager;
        }


        public void Dispose()
        {
            //if (HasCtl)
            //{
                runUpdateThread = false;//allow the thread to exit
                ReleaseControl();
                ReleaseTask.Wait();//wait for the task to complete.
            //}

            myLinkMan = null;//remove ref
        }

        private void ThreadFactory()
        {
            updateThread = new Thread(new ThreadStart(ThreadRunner));
            updateThread.Name = "MavController-worker";
            updateThread.IsBackground = true;
        }

        #endregion


        private bool TakeControlCalled = false;
        /// <summary>
        /// Starts sending the RC override msg to the UAV
        /// </summary>
        /// <param name="updateRate">Hz</param>
        virtual public void TakeControl(ushort updateRate = 20)
        {
            sleepTime = (int)(1f/updateRate*1000);

            //take control of the MAV
            runUpdateThread = true;
            
            //allow the thread to run.
            sendBlocker.Set();
            
            if(!TakeControlCalled)
                updateThread.Start();

            TakeControlCalled = true;

            sendTimer.Change(0, sleepTime-10);
        }

        private Task ReleaseTask;
        virtual public void ReleaseControl()
        {
            //give control back to Mav 
            ReleaseTask = Task.Run(new Action(releaseOverride));

            //myT.Start();

            //don't wait?
        }

        /// <summary>
        /// sends the commands to release control back to the RC unit and stops the sending thread.
        /// </summary>
        void releaseOverride()
        {
            //RcRawChanEventArgs chan = ((RcRawChanEventArgs)pgdRcChans.SelectedObject);

            ////send all 0 vals except for the destination/target
            mavlink_rc_channels_override_t rcOverride = new mavlink_rc_channels_override_t();

            rcOverride.target_system = rcSetVals.target_system;
            rcOverride.target_component = rcSetVals.target_component;

            lock(this)
                rcSetVals = rcOverride;//reset the values.

            Thread.Sleep(200);//give some time to send a few updates.

            //last: stop thread?  **TODO: check if this is needed.  May not need to kill the thread, only 
            // suspend it, or block it until needed again?

            //stop the timer.
            sendTimer.Change(Timeout.Infinite, Timeout.Infinite);

            //stop sending updates.
            sendBlocker.Reset();

            HasCtl = false;
            ////wait for thread and then re-init
            //while (HasCtl)
            //    Thread.Sleep(1);

            //ThreadFactory();
        }

        public void RebootMav()
        {
            mavlink_command_long_t cmd = new mavlink_command_long_t();

            cmd.command = (byte)MAV_CMD.PREFLIGHT_REBOOT_SHUTDOWN;
            cmd.param1 = (float)RebootShutdown.Reboot;
            cmd.target_system = rcSetVals.target_system;//get the system ID to shutdown

            lock (myLinkMan)
                myLinkMan.SendMsg<mavlink_command_long_t>(MAVLINK_MSG_ID.COMMAND_LONG, cmd);
        }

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

            byte val =1;

            if (!start)
                val = 0;
            
            req.req_message_rate = (byte)hzrate;
            req.start_stop = val; // start
            req.req_stream_id = (byte)id; // id

            //**TODO: can we use a task here? or should we look @ making a send queue?
            lock (myLinkMan)
            myLinkMan.SendMsg<mavlink_request_data_stream_t>(MAVLINK_MSG_ID.REQUEST_DATA_STREAM, req, 2);
        }

        System.Diagnostics.Stopwatch mySW;
        void TimerTick(object state)
        {
            sendBlocker.Set();//signal sneder to send

            if(mySW == null)
            {
                mySW = new System.Diagnostics.Stopwatch();
                mySW.Start();
            }

            System.Diagnostics.Debug.WriteLine("sleep time: " + sleepTime);
            System.Diagnostics.Debug.WriteLine("timer tick: " + mySW.ElapsedMilliseconds);

            mySW.Reset();
            mySW.Start();
            //sendBlocker.Set();
            //sendBlocker.Reset();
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
                        myLinkMan.SendMsg<mavlink_rc_channels_override_t>(MAVLINK_MSG_ID.RC_CHANNELS_OVERRIDE,
                                                                            sendVals);//, 2, sleepTime);

                    if (sw.ElapsedMilliseconds > 1000 - sleepTime)
                    {
                        lock (myLinkMan)
                            myLinkMan.SendMsg<mavlink_heartbeat_t>(MAVLINK_MSG_ID.HEARTBEAT, hb);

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
                System.Diagnostics.Debug.WriteLine("exiting thread: "+ Thread.CurrentThread.Name);
#endif
            }
        }
    }
}