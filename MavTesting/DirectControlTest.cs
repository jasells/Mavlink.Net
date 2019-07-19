using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using MavLink.Net.Generated;
using MavLink.Net.Core;
using MavLink.Net.Extensions;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Reactive.Linq;
using System.Reactive.Concurrency;
using Stopwatch = System.Diagnostics.Stopwatch;
using MavLink.Net.Extensions.PX4;

namespace MavTesting
{
    public partial class DirectControlTest : Form
    {
        private ArduPilotController.ArmedStatusChangedHandler ArmedHandler;

        private System.IO.Ports.SerialErrorReceivedEventHandler portErrorhandler;

        private MavController myMavCtl;
        private MavLinkManager myLinkMan;//mamanges the MavLink port
        private Timer tTimer;
        private MAV_AUTOPILOT currentAP;

        public bool IsPX4 => currentAP == MAV_AUTOPILOT.PX4;

        public bool IsAPM => currentAP == MAV_AUTOPILOT.ARDUPILOTMEGA;

        private PX4Controller PX4 => myMavCtl as PX4Controller;

        private ArduPilotController APM => myMavCtl as ArduPilotController;


        public DirectControlTest()
        {
            InitializeComponent();

            pgdAttitude.PropertySort = PropertySort.Alphabetical;
            pgdHeartBeat.PropertySort = PropertySort.Alphabetical;
            pgdHud.PropertySort = PropertySort.Alphabetical;
            pgdStatus.PropertySort = PropertySort.Alphabetical;
            pgdGps.PropertySort = PropertySort.Alphabetical;

            myMavCtl = null;

            throttleControl1.ThrottleChanged += tbThrottle_ValueChanged;
            throttleControl1.ModeChanged += throttleControl1_ModeChanged;
            

            // defaults -
            tb_server_address.Text = "127.0.0.1";
            tb_port.Text = "11000";

            //StartMavLinkManager();
        }


        private void StartMavLinkManager()
        {
            if (myLinkMan != null)
                myLinkMan.Dispose();

            myLinkMan = new MavLinkManager();

            SetupEventHandlers();
        }

        System.IO.Stream uplinkStream;

        private async void StartMavLinkManager(string address, string port)
        {
            //**TODO: create socket,  close old one, etc  place in extensions?

            if (myLinkMan == null)
            myLinkMan = new MavLinkManager();

            //var sock = await new MavLink.Net.Extensions.TcpSikRadioClient().OpenSocketAsync("mavlink");
            ////var sock = await new MavLink.Net.Extensions.TcpSikRadioClient().OpenSocketAsync("aerocore");

            //var downlinkStream = uplinkStream = sock.GetStream();

            var mavClient = new MavLink.Net.Extensions.MavProxy.UdpClient();
            uplinkStream = mavClient.WriteStream;
            var downlinkStream = mavClient.OpenPort();

            //use default of SystemID = 1, Component = 1 (Component = 1 is Autopilot)
            //to hot-restart, we need to dispose of the decoder, and then the socket?
            //Should probably make a helper in the extensions lib to do this?
            myLinkMan.ObservePackets(new PacketDecoder( downlinkStream ));

            SetupEventHandlers();
        }

        /// <summary>
        /// Clean up any resources being used.
        /// </summary>
        /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();

                CleanUp();
            }
            base.Dispose(disposing);
        }
        private void CleanUp()
        {
            //NOTE: to re-enable DDS, change properties of the DDS code files back to compile
#if DDS
            if (pubfrm != null && !pubfrm.IsDisposed)
            {
                pubfrm.Close();
                pubfrm.Dispose();
            }
#endif
            if (myMavCtl != null)
                myMavCtl.Dispose();

            if (myLinkMan != null)
                myLinkMan.Dispose();
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            Cursor = Cursors.WaitCursor;
            base.OnClosing(e);

            CleanUp();
        }

        private Stopwatch hudFilter = new Stopwatch();
        private Stopwatch attFilter = new Stopwatch();

        private void SetupEventHandlers()
        {
            //portErrorhandler = new System.IO.Ports.SerialErrorReceivedEventHandler(this.PortErrorRx);
            //myLinkMan.PortError += portErrorhandler;

            //event handling assignments
            //hbHandler = new MavLinkManager.MavLinkMessageHandler<mavlink_heartbeat_t>(this.HeartBeatRx);
            //myLinkMan.HeartBeatRx += hbHandler;

            var hbRx = myLinkMan.HeartBeatRx
                                    .SubscribeOn(TaskPoolScheduler.Default)//.DisableOptimizations(typeof(ISchedulerLongRunning)))
                                    .ObserveOn(this)
                                    .Subscribe(hb => HeartBeatRx(hb));

            //systemStatusHandler = new MavLinkManager.MavLinkMessageHandler<mavlink_sys_status_t>(this.StatusHandler);
            //myLinkMan.SystemStatusRx += systemStatusHandler;
            myLinkMan.SystemStatusRx
                        .SubscribeOn(TaskPoolScheduler.Default)
                        .ObserveOn(this)
                        .Subscribe(status => StatusHandler(status));

            attFilter.Restart();
            
            //attitudeHandler = new MavLinkManager.MavLinkMessageHandler<mavlink_attitude_t>(this.AttitudeRx);
            myLinkMan.AttitudeRx
                        .Where(m => 
                        {
                            //++aCount;
                            bool val = false;
                            //filer @ ~5Hz
                            if (attFilter.ElapsedMilliseconds >= 200)
                            {
                                //attFilter.Stop();
                                //System.Diagnostics.Debug.WriteLine($"attitude rate: {aCount/attFilter.Elapsed.TotalSeconds}");
                                attFilter.Restart();
                                //aCount = 0;
                                val = true;
                            }

                            return val;
                        })
                        .SubscribeOn(this)
                        .ObserveOn(this)
                        .Subscribe(a => AttitudeRx(a));

            //gpsStatusHandler = new MavLinkManager.MavLinkMessageHandler<mavlink_gps_status_t>(this.GpsStatusRx);
            myLinkMan.GpsStatusRx
                        .SubscribeOn(TaskPoolScheduler.Default)
                        .ObserveOn(this)
                        .Subscribe(g => GpsStatusRx(g));

            //gpsRawHandler = new MavLinkManager.MavLinkMessageHandler<mavlink_gps_raw_int_t>(this.GpsRawRx);
            myLinkMan.GpsRawIntRx
                        .SubscribeOn(TaskPoolScheduler.Default)
                        .ObserveOn(this)
                        .Subscribe(gps => GpsRawRx(gps));

            //statusTxtHandler = new MavLinkManager.MavLinkMessageHandler<mavlink_statustext_t>(this.StatusTextRx);
            myLinkMan.StatusTextRx
                        .SubscribeOn(TaskPoolScheduler.Default)
                        .ObserveOn(this)
                        .Subscribe(txt => StatusTextRx(txt));

            //ackHandler = new MavLinkManager.MavLinkMessageHandler<mavlink_command_ack_t>(this.ackRx);
            //myLinkMan.CmdAckRx += ackHandler;
            myLinkMan.CmdAckRx
                .ObserveOn(this)
                .SubscribeOn(TaskPoolScheduler.Default)
                .Subscribe(ack => ackRx(ack));

            //sensorHandler = new MavLinkManager.MavLinkMessageHandler<mavlink_sensor_offsets_t>(this.SensorsRx);
            myLinkMan.SensorOffsetsRx
                .ObserveOn(this)
                .SubscribeOn(TaskPoolScheduler.Default)
                .Subscribe( offset => SensorsRx(offset));

            //RawRcChansHandler = new MavLinkManager.MavLinkMessageHandler<mavlink_rc_channels_raw_t>(this.RcChansRawRx);
            //myLinkMan.RcRawChanRx += RawRcChansHandler;


            myLinkMan.RcChanRx
                .ObserveOn(this)
                .SubscribeOn(TaskPoolScheduler.Default)
                .Subscribe(chans =>  RcChansHandler(chans));


            //ScaledImuHandler = new MavLinkManager.MavLinkMessageHandler<mavlink_scaled_imu_t>(this.ScaledImuRx);
            //myLinkMan.ScaledImuRx += ScaledImuHandler;


            //hudHandler = new MavLinkManager.MavLinkMessageHandler<mavlink_vfr_hud_t>(hudRx);
            //myLinkMan.VfrHUDevent += hudHandler;
            hudFilter.Restart();
            //int aCount = 0;
            myLinkMan.VfrHudRx
                        .Where(m =>
                        {
                            //++aCount;
                            bool val = false;
                            //filer @ ~5Hz
                            if (hudFilter.ElapsedMilliseconds >= 200)
                            {
                                //hudFilter.Stop();
                                //System.Diagnostics.Debug.WriteLine($"hud rate: {aCount/attFilter.Elapsed.TotalSeconds}");
                                hudFilter.Restart();
                                //aCount = 0;
                                val = true;
                            }

                            return val;
                        })
                        .ObserveOn(this)
                        .SubscribeOn(System.Reactive.Concurrency.TaskPoolScheduler.Default)
                        .Subscribe(msg => hudRx(msg));

            //MissionAckHandler = new MavLinkManager.MavLinkMessageHandler<mavlink_mission_ack_t>(MissionAckRx);
            myLinkMan.MissionAckRx.ObserveOn(this)
                        .SubscribeOn(System.Reactive.Concurrency.TaskPoolScheduler.Default)
                        .Subscribe(msg => MissionAckRx(msg));

            //ArmedHandler = new IrisController.ArmedStatusChangedHandler(ArmedStatusChanged);

            myLinkMan.LinkQualityRx
                        .ObserveOn(this)
                        .SubscribeOn(System.Reactive.Concurrency.TaskPoolScheduler.Default)
                        .Subscribe(quality =>
                        {
                            lblLinkStatus.Text = $"Link qual : {quality}";
                        });
        }


        void MissionAckRx(MavlinkMsgEventArgs<mavlink_mission_ack_t> msg)
        {
            //if (this.InvokeRequired)
            //    //BeginInvoke(MissionAckHandler, new object[] { msg });
            //else
                txtMsg.AppendText("waypoint ack: " + ((MissionAckEventArgs)msg).Result + $":{((MissionAckEventArgs)msg).MissionType}\r\n");
        }

        void PortErrorRx(object sender, System.IO.Ports.SerialErrorReceivedEventArgs e)
        {
            if (this.InvokeRequired)
                BeginInvoke(portErrorhandler, new object[] { sender, e });
            else
                txtMsg.AppendText("error: "+e.ToString()+"\r\n");
        }

#region Mav event handlers


        void ScaledImuRx(MavlinkMsgEventArgs<mavlink_scaled_imu_t> msg)
        {
            //if (this.InvokeRequired)
            //    //BeginInvoke(ScaledImuHandler, new object[] { msg });
            //else
            {
                pgdHud.SelectedObject = (ScaledIMUEventArgs)msg;
                pgdHud.Refresh();

                System.Diagnostics.Debug.WriteLine($" imu event sequence: {msg.SequenceNum}");

            }
        }


        void ArmedStatusChanged(bool armed)
        {
            if (this.InvokeRequired)
            {
                BeginInvoke(ArmedHandler, new object[] { armed });
            }
            else //if (armed)
            {
                UseWaitCursor = false;

                btnArm.Enabled = true;
                btnThrottleCtl.Enabled = true;

                var ctl = (myMavCtl as ArduPilotController);
                    
                if(ctl != null)
                    ctl.ArmedStatusChanged -= ArmedHandler;
            }
        }

        //private RcRawChanUpdatableArgs rcVals;
        private IrisRcChanUpdatableArgs rcVals;
        //void RcChansRawRx(MavlinkMsgEventArgs<mavlink_rc_channels_raw_t> msg)
        //{
        //    if (this.InvokeRequired)
        //        BeginInvoke(RawRcChansHandler, new object[] { msg });
        //    else
        //    {
        //        if (rcVals != null)
        //            rcVals.Update(msg);
        //        else
        //        {
        //            //rcVals = new RcRawChanUpdatableArgs(msg);
        //            rcVals = new IrisRcChanUpdatableArgs(msg);
        //            pgdRcChans.SelectedObject = rcVals;
        //        }

        //        pgdRcChans.Refresh();
        //        //txtMsg.AppendText("CMD " + ack.Command + " ack rx with value: " + ack.Result + "\r\n");
        //    }
        //}

        private void RcChansHandler(MavlinkMsgEventArgs<mavlink_rc_channels_t> msg)
        {
            //if (this.InvokeRequired)
            //    //BeginInvoke(new MavLinkManager.MavLinkMessageHandler<mavlink_rc_channels_t>(RcChansHandler), new object[] { msg });
            //else
            {
                if (rcVals != null)
                    rcVals.Update(msg);
                else
                {
                    //rcVals = new RcRawChanUpdatableArgs(msg);
                    rcVals = new IrisRcChanUpdatableArgs(msg);
                    pgdRcChans.SelectedObject = rcVals;
                }
                System.Diagnostics.Debug.WriteLine($" rc chan event sequence: {msg.SequenceNum}");

                pgdRcChans.Refresh();
                //txtMsg.AppendText("CMD " + ack.Command + " ack rx with value: " + ack.Result + "\r\n");
            }
        }

        void hudRx(MavlinkMsgEventArgs<mavlink_vfr_hud_t> msg)
        {
            //if (this.InvokeRequired)
            //    BeginInvoke(hudHandler, new object[] { msg });
            //else
            {
                var hud = msg as VfrHudEventArgs;
                if(hud == null)
                    System.Diagnostics.Debug.WriteLine($" hud event : bad cast!!!!!!!!!!!!!!!!");

                //lblLinkStatus.Text = "Link qual : " + myLinkMan.LinkQuality;

                pgdHud.SelectedObject = hud;
                pgdHud.Refresh();
                //txtMsg.AppendText("CMD " + ack.Command + " ack rx with value: " + ack.Result + "\r\n");
                System.Diagnostics.Debug.WriteLine($" hud event sequence: {msg.SequenceNum}");
            }
        }

        void SensorsRx(MavlinkMsgEventArgs<mavlink_sensor_offsets_t> msg)
        {
            if (this.InvokeRequired) ;
            //BeginInvoke(sensorHandler, new object[] { msg });
            else
            {
                //pgdSensors.SelectedObject = (SensorOffsetsEventArgs)msg;
                //pgdSensors.Refresh();
                //txtMsg.AppendText("CMD " + ack.Command + " ack rx with value: " + ack.Result + "\r\n");
            }
        }

        void ackRx(MavlinkMsgEventArgs<mavlink_command_ack_t> msg)
        {
            //if (this.InvokeRequired)
            //    BeginInvoke(ackHandler, new object[] { msg });
            //else
            {
                CmdAckEventArgs ack = ((CmdAckEventArgs)msg);

                string cmdStr = ((ushort)ack.Command == 11 ? MAVLINK_MSG_ID.SET_MODE.ToString() : ack.Command.ToString());
                txtMsg.AppendText($"CMD {cmdStr} ack rx with value: {ack.Result }\r\n");
                System.Diagnostics.Debug.WriteLine($" cmd event sequence: {msg.SequenceNum}");
            }
        }

        void StatusTextRx(MavlinkMsgEventArgs<mavlink_statustext_t> msg)
        {
            //if (this.InvokeRequired)
            //    BeginInvoke(statusTxtHandler, new object[] { msg });
            //else
            {
                txtMsg.AppendText("Status msg Severity : "+((StatusTextEventArgs)msg).Severity + "\r\n");
                txtMsg.AppendText(((StatusTextEventArgs)msg).StatusTxt + "\r\n");
                //lock(myLinkMan)
                //System.Diagnostics.Debug.WriteLine("status txt : " + ((StatusTextEventArgs)msg).StatusTxt);
            }
        }

        void GpsStatusRx(MavlinkMsgEventArgs<mavlink_gps_status_t> msg)
        {
            //if (this.InvokeRequired)
            //    BeginInvoke(gpsStatusHandler, new object[] { msg });
            //else
            {
                System.Diagnostics.Debug.WriteLine("satellites used : " + ((GpsEventArgs)msg).satellite_used);
            }
        }


        void GpsRawRx(MavlinkMsgEventArgs<mavlink_gps_raw_int_t> msg)
        {
            //if (this.InvokeRequired)
            //    BeginInvoke(gpsRawHandler, new object[] { msg });
            //else
            {
                //System.Diagnostics.Debug.WriteLine("satellites used : " + ((GpsRawIntEventArgs)msg).satellite_used);
                pgdGps.SelectedObject = msg;
                pgdGps.Refresh();
                System.Diagnostics.Debug.WriteLine($" gps event sequence: {msg.SequenceNum}");
            }
        }

        private void AttitudeRx(MavlinkMsgEventArgs<mavlink_attitude_t> msg)
        {
            //if (this.InvokeRequired)
            //    BeginInvoke(attitudeHandler, new object[] { msg });
            //else
            {
                pgdAttitude.SelectedObject = msg;
                pgdAttitude.Refresh();
                System.Diagnostics.Debug.WriteLine($" attitude event sequence: {msg.SequenceNum}");
            }
        }

        private void StatusHandler(MavlinkMsgEventArgs<mavlink_sys_status_t> msg)
        {
            //if (this.InvokeRequired)
            //    BeginInvoke(systemStatusHandler, new object[] { msg });
            //else
            {
                //**note: Iris low batt ~ 10.5 V ????
                pgdStatus.SelectedObject = msg;
                pgdStatus.Refresh();
            }
        }

        private void HeartBeatRx(HeartbeatEventArgs msg)
        {
            //if (this.InvokeRequired)
            //    BeginInvoke(hbHandler, new object[] { msg });
            //else
            {
                if (pgdHeartBeat.SelectedObject == null)
                {
                    if (msg.Autopilot == MAV_AUTOPILOT.ARDUPILOTMEGA)
                        pgdHeartBeat.SelectedObject = msg = new ArduMegaHB(msg);
                    else
                        pgdHeartBeat.SelectedObject = new MavLink.Net.Extensions.PX4.PX4Heartbeat(msg);
                }
                else if (msg.Autopilot == MAV_AUTOPILOT.ARDUPILOTMEGA)
                    ((ArduMegaHB)pgdHeartBeat.SelectedObject).Update(msg);
                else
                    (pgdHeartBeat.SelectedObject as MavLink.Net.Extensions.PX4.PX4Heartbeat)?.Update(msg);

                //msg.
                    //propertyGrid1.SelectedObject = msg;
                pgdHeartBeat.Refresh();

                //**TODO: create correct controller type.... PX4/ArduPilot
                if (myMavCtl == null)
                {
                    currentAP = msg.Autopilot;

                    if (IsAPM)
                        myMavCtl = new ArduPilotController(uplinkStream, myLinkMan, msg.SystemID, msg.ComponentID);
                    else if (IsPX4)
                        myMavCtl = new PX4Controller(uplinkStream, myLinkMan, msg.SystemID, msg.ComponentID)?.RequestDatastream(hz: 1);

                    myLinkMan.AutopilotVersionRx.ObserveOn(TaskPoolScheduler.Default)
                        .Subscribe((e) =>
                    {
                        //var v = e.MavLinkMessage.flight_sw_version;
                        //System.Diagnostics.Debug.WriteLine($" ardupilot version: {v >> 24}.{(v >> 16) & 0xff}.{(v>>8) & 0xff}");
                        var apv = new ArduPilotVersion(e);
                        System.Diagnostics.Debug.WriteLine($" ardupilot version: {apv}");
                    });

                    Task.Run(() => myMavCtl.RequestAutoPilotVersion());

                    //sub to ArmedState changes
                    myMavCtl.ArmedStateChangeRx
                            .ObserveOn(this)
                            .Subscribe(armedSateChange =>
                            {
                                if (armedSateChange.EventArgs)
                                    btnArm.Text = "Disarm Motors";
                                else
                                    btnArm.Text = "Arm Motors";
                            });
                }

                //txtMsg.AppendText("Link qual : "+myLinkMan.LinkQuality+"\r\n");
                //lblLinkStatus.Text = "Link qual : " + myLinkMan.LinkQuality;
                SetCtlBtnText();//since the update may not happen instantly.

                System.Diagnostics.Debug.WriteLine($" hb event sequence: {msg.SequenceNum}");//, thread: {System.Threading.Thread.CurrentThread.ManagedThreadId}");

            }
        }
#endregion


        private void button1_Click(object sender, EventArgs e)
        {
            if (myMavCtl !=null && myMavCtl.TMstreamEnabled)
            {
                button1.Text = "Start TM";
                myMavCtl.StopDatastream(MAV_DATA_STREAM.ALL);
            }
            else
            {
                button1.Text = "Stop TM";
                getDatastream(MAV_DATA_STREAM.ALL, 10);
            }
        }


        void getDatastream(MAV_DATA_STREAM id, int hzrate)
        {
            if (pgdHeartBeat.SelectedObject == null || myMavCtl == null)
                return;

            myMavCtl.RequestDatastream(id, hzrate);
        }

        private void btnPortToggle_Click(object sender, EventArgs e)
        {
            //if (myLinkMan.IsOpen)
            //{
            //    //myLinkMan.Close();
            //    btnPortToggle.Text = "Open Port";
            //}
            //else
            //{
            //    //myLinkMan.StartAsyncRead();//**TODO: check double buffering on port?
            //    btnPortToggle.Text = "Close Port";
            //}
        }

        private void rebootMav()
        {
            if(myMavCtl != null)
                myMavCtl.RebootMav();
        }

        private void btnReboot_Click(object sender, EventArgs e)
        {
            rebootMav();

            pgdHeartBeat.SelectedObject = null;
            pgdStatus.SelectedObject = null;
            pgdAttitude.SelectedObject = null;
            pgdGps.SelectedObject = null;

            //mavlink_command_long_t cmd = new mavlink_command_long_t();
            //cmd.command = 178;
            //cmd.param1 = 0;
            //cmd.target_component = 250;//??
            //cmd.target_system = rcSetVals.target_system;

            //lock (myLinkMan)
            //    myLinkMan.SendMsg<mavlink_command_long_t>(MAVLINK_MSG_ID.COMMAND_LONG, cmd);
        }


        //void chanOverride()
        //{

        //    RcRawChanEventArgs chan = ((RcRawChanEventArgs)pgdRcChans.SelectedObject);

        //    mavlink_rc_channels_override_t rcoverride = new mavlink_rc_channels_override_t();

        //    rcoverride.chan1_raw = chan.chan1_raw;//turn left /right
        //    rcoverride.chan2_raw = chan.chan2_raw;// fwd / rev
        //    rcoverride.chan3_raw = (ushort)(min + 100);//throttle
        //    rcoverride.chan4_raw = max;//strafe left/right
        //    rcoverride.chan5_raw = chan.chan5_raw;//STB/LTR/AUTO + STB RTL  not sure what combo, possibly bit-mask
        //    rcoverride.chan6_raw = chan.chan6_raw;
        //    rcoverride.chan7_raw = chan.chan7_raw;
        //    rcoverride.chan8_raw = chan.chan8_raw;

        //    rcoverride.target_system = chan.SystemID;
        //    rcoverride.target_component = chan.ComponentID;

        //    myLinkMan.SendMsg<mavlink_rc_channels_override_t>(MAVLINK_MSG_ID.RC_CHANNELS_OVERRIDE,
        //                                                     rcoverride, 60);
        //}

        private void button2_Click(object sender, EventArgs e)
        {
            if (myMavCtl == null)
                return;

            Cursor cur = this.Cursor;
            this.Cursor = Cursors.WaitCursor;

            SetCtlBtnText();

            //**TODO:
            //need to change opertational mode of the throttle clt 
            //it needs to get the live vals if it was auto launched/ or if alt > xxx?
            //so it doesn't set throttle to 0 if taking ctl in air...

            if (myMavCtl.HasCtl)
                myMavCtl.ReleaseControlAsync();
            else
                myMavCtl.OverrideRC();

            this.Cursor = cur;//restore the cursor.
        }

        void SetCtlBtnText()
        {
            DateTime now = DateTime.Now;

            if (myMavCtl!=null && !myMavCtl.Armed && (now - armedTimeOut).Seconds > 3 )
            {
                btnThrottleCtl.Enabled = true;//make sure we can release ctl...
                btnArm.Enabled = true;

                UseWaitCursor = false;
            }

            if (myMavCtl != null && !myMavCtl.HasCtl)
            {//return control to the RC unit
                btnThrottleCtl.Text = "Take Ctl";
            }
            else
                btnThrottleCtl.Text = "Release";
        }

        void tbThrottle_ValueChanged(object sender, EventArgs e)
        {
            //send control signals
            if (myMavCtl != null)// && myMavCtl.HasCtl)
                myMavCtl.Throttle = (ushort)throttleControl1.ThrottleValue;
        }

        async void throttleControl1_ModeChanged(ThrottleControl sender, RcModes mode)
        {
            if (myMavCtl == null)
                return;
            //**TODO: clean this up.  Probably don't need to set both ways...
            if (myMavCtl.HasCtl)
                myMavCtl.RcMode = mode;

            var arduCtl = myMavCtl as ArduPilotController;

            if (arduCtl != null)
            {
                await arduCtl.SetModeAsync(mode.ToArduMode());
            }
            else //assume PX4
            {
                //**TODO: fix this!!! create a ToPx4Mode()
                //myMavCtl.SetMode(mode.ToMavMode());
                //return;
                (myMavCtl as PX4Controller).SetMode(mode.ToPX4Mode());
            }
        }

        DateTime armedTimeOut;
        //bool armed = false;
        private async void btnArm_Click(object sender, EventArgs e)
        {

            //var cur = Cursor;
            //Cursor = Cursors.WaitCursor;
            UseWaitCursor = true;

            //if (!myMavCtl.Armed)
            //{
            //    await myMavCtl.ArmMotors();

            //    //btnArm.Text = "Disarm Motors";
            //}
            //else
            //{
            //    myMavCtl.DisarmMotors();
            //    //btnArm.Text = "Arm Motors";
            //}

            //await myMavCtl.ArmMotors(!myMavCtl.Armed);

            //**TODO: roll these into a single method API
            (myMavCtl as PX4Controller)?.ArmSystem();

            UseWaitCursor = false;
            //Cursor = cur;//reset the cursor
        }


        private void btnForceRelease_Click(object sender, EventArgs e)
        {
            if(myMavCtl != null)
                myMavCtl.ReleaseControlAsync();
        }

        private async void btnLaunch_Click(object sender, EventArgs e)
        {
            //figure out the launch seq

            await myMavCtl.LaunchAsync();

            //var ardu = (myMavCtl as ArduPilotController);

            //ardu.SetMode(ArduModes.Loiter);

            //myMavCtl.ArmMotors();

            //ardu.SetMode(ArduModes.Auto);
        }

        private void btn_connect_Click(object sender, EventArgs e)
        {
            //tb_server_address.Text = "192.168.0.1";
            //tb_port.Text = "11000";

            StartMavLinkManager(tb_server_address.Text, tb_port.Text);
        }

        private async void button2_Click_1(object sender, EventArgs e)
        {
            //var res = await myMavCtl.ClearMission();
            //return;


            //let's upload a mission
            var misn = new List<MavLink.Net.Core.MissionItem>();
            byte seq = 0;

            //home: need to get current position?
            ////misn.Add(new MissionItem(MavlinkWireVersion.Mavlink10)
            ////{
            ////    Altitude = 4,
            ////    //Command = MAV_CMD.TAKEOFF,
            ////    Lattitude = 34.8210964,
            ////    Longitude = -86.9060880,
            ////    MissionID = seq++,
            ////});
            ///

            //var upMission = await myMavCtl.RequestMissionList();

            //System.Diagnostics.Debug.WriteLine($"mission length: {upMission.Count()}");
            //return;

            //PX4
            misn.Add(new MissionItem(MavlinkWireVersion.Mavlink20)
            {
                Altitude = 4,
                Command = MAV_CMD.TAKEOFF,
                Lattitude = 34.6446479,
                Longitude = -86.6425180,
                MissionID = seq++,
                Continuation = AutoContinueModes.Yes,
            });

            misn.Add(new MissionItem(MavlinkWireVersion.Mavlink20)
            {
                Altitude = 4,
                Lattitude = 34.6440477,
                Longitude = -86.6427755,
                MissionID = seq++,
                Continuation = AutoContinueModes.Yes,
            });

            //misn.Add(new MissionItem(MavlinkWireVersion.Mavlink10)
            //{
            //    Altitude = 4,
            //    Lattitude = 34.6435181,
            //    Longitude = -86.6432047,
            //    MissionID = seq++,
            //    Continuation = AutoContinueModes.Yes,
            //});

            ////launch
            //misn.Add(new MissionItem(MavlinkWireVersion.Mavlink10)
            //{
            //    Altitude = 4,
            //    Command = MAV_CMD.TAKEOFF,
            //    Lattitude = 34.8210964,
            //    Longitude = -86.9060880,
            //    MissionID = seq++,
            //});

            //misn.Add(new MissionItem(MavlinkWireVersion.Mavlink10)
            //{
            //    Altitude = 4,
            //    Lattitude = 34.8207970,
            //    Longitude = -86.9060826,
            //    MissionID = seq++,
            //});

            //misn.Add(new MissionItem(MavlinkWireVersion.Mavlink10)
            //{
            //    Altitude = 4,
            //    Lattitude = 34.8206164,
            //    Longitude = -86.9065064,
            //    MissionID = seq++,
            //    Continuation = AutoContinueModes.Yes,
            //});

            //misn.Add(new MissionItem(MavlinkWireVersion.Mavlink10)
            //{
            //    Altitude = 4,
            //    Lattitude = 34.8210513,
            //    Longitude = -86.9062288,
            //    MissionID = seq++,
            //    Command = MAV_CMD.LAND,
            //});

            //var result = await myMavCtl.UpdateMission(misn.Where(item => item.MissionID > 1));

            var up = await myMavCtl.UploadMission(misn);

            System.Diagnostics.Debug.WriteLine($"mission upload result: {up.Result}");

           // myLinkMan.MissionReqInt.Stream.Subscribe(args =>
           //{
           //    var a = args.MessageID;
           //});
        }

        private void btnLand_Click(object sender, EventArgs e)
        {
            (myMavCtl as ArduPilotController)?.SetMode(ArduModes.Land);

            (myMavCtl as PX4Controller)?.NavTo(1);
            
            // **TODO: for PX4... maybe force land @ current location take GPS and push new mission?
            //(myMavCtl as PX4Controller)?.SetMode();
        }
    }
}