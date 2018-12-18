using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using MavLinkNetGenerated;
using MavLinkNetGenerated.Extensions;
using MavLink.Net.Core;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MavTesting
{
    public partial class DirectControlTest : Form
    {
        private MavLinkManager.MavLinkMessageHandler<mavlink_heartbeat_t> hbHandler;
        private MavLinkManager.MavLinkMessageHandler<mavlink_sys_status_t> systemStatusHandler;
        private MavLinkManager.MavLinkMessageHandler<mavlink_attitude_t> attitudeHandler;
        private MavLinkManager.MavLinkMessageHandler<mavlink_gps_status_t> gpsStatusHandler;
        private MavLinkManager.MavLinkMessageHandler<mavlink_gps_raw_int_t> gpsRawHandler;
        private MavLinkManager.MavLinkMessageHandler<mavlink_statustext_t> statusTxtHandler;
        private MavLinkManager.MavLinkMessageHandler<mavlink_command_ack_t> ackHandler;
        private MavLinkManager.MavLinkMessageHandler<mavlink_sensor_offsets_t> sensorHandler;
        private MavLinkManager.MavLinkMessageHandler<mavlink_vfr_hud_t> hudHandler;
        private MavLinkManager.MavLinkMessageHandler<mavlink_rc_channels_raw_t> RawRcChansHandler;
        private MavLinkManager.MavLinkMessageHandler<mavlink_scaled_imu_t> ScaledImuHandler;
        private MavLinkManager.MavLinkMessageHandler<mavlink_mission_ack_t> MissionAckHandler;
        private IrisController.ArmedStatusChangedHandler ArmedHandler;

        private System.IO.Ports.SerialErrorReceivedEventHandler portErrorhandler;

        private IrisController myMavCtl;
        private MavLinkManager myLinkMan;//mamanges the MavLink port
        private Timer tTimer;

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
            
            //NOTE: to re-enable DDS, change properties of the DDS code files back to compile
#if DDS
            btnDDS.Enabled = true;
#else
            btnDDS.Enabled = false;
#endif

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

            if (myLinkMan != null)
                myLinkMan.Dispose();

            myLinkMan = new MavLinkManager();

            var sock = await new MavLink.Net.Extensions.TcpSikRadioClient().OpenSocketAsync();

            myLinkMan.StartAsyncRead(uplinkStream = sock.GetStream());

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

        private void SetupEventHandlers()
        {
            //portErrorhandler = new System.IO.Ports.SerialErrorReceivedEventHandler(this.PortErrorRx);
            //myLinkMan.PortError += portErrorhandler;

            //event handling assignments
            hbHandler = new MavLinkManager.MavLinkMessageHandler<MavLinkNetGenerated.mavlink_heartbeat_t>(this.HeartBeatRx);
            myLinkMan.HeartBeatRx += hbHandler;

            systemStatusHandler = new MavLinkManager.MavLinkMessageHandler<mavlink_sys_status_t>(this.StatusHandler);
            myLinkMan.SystemStatusRx += systemStatusHandler;

            attitudeHandler = new MavLinkManager.MavLinkMessageHandler<mavlink_attitude_t>(this.AttitudeRx);
            myLinkMan.AttitudeRx += attitudeHandler;

            gpsStatusHandler = new MavLinkManager.MavLinkMessageHandler<mavlink_gps_status_t>(this.GpsStatusRx);
            myLinkMan.GpsStatusRx += gpsStatusHandler;

            gpsRawHandler = new MavLinkManager.MavLinkMessageHandler<mavlink_gps_raw_int_t>(this.GpsRawRx);
            myLinkMan.GpsRawIntRx += gpsRawHandler;

            statusTxtHandler = new MavLinkManager.MavLinkMessageHandler<mavlink_statustext_t>(this.StatusTextRx);
            myLinkMan.StatusTextRx += statusTxtHandler;

            ackHandler = new MavLinkManager.MavLinkMessageHandler<mavlink_command_ack_t>(this.ackRx);
            myLinkMan.CmdAckRx += ackHandler;

            sensorHandler = new MavLinkManager.MavLinkMessageHandler<mavlink_sensor_offsets_t>(this.SensorsRx);
            myLinkMan.SensorOffsetsRx += sensorHandler;

            //RawRcChansHandler = new MavLinkManager.MavLinkMessageHandler<mavlink_rc_channels_raw_t>(this.RcChansRawRx);
            //myLinkMan.RcRawChanRx += RawRcChansHandler;


            myLinkMan.RcChanRx += RcChansHandler;


            ScaledImuHandler = new MavLinkManager.MavLinkMessageHandler<mavlink_scaled_imu_t>(this.ScaledImuRx);
            //myLinkMan.ScaledImuRx += ScaledImuHandler;


            hudHandler = new MavLinkManager.MavLinkMessageHandler<mavlink_vfr_hud_t>(hudRx);
            myLinkMan.VfrHUDRx += hudHandler;

            MissionAckHandler = new MavLinkManager.MavLinkMessageHandler<mavlink_mission_ack_t>(MissionAckRx);
            myLinkMan.MissionAckRx += MissionAckHandler;

            ArmedHandler = new IrisController.ArmedStatusChangedHandler(ArmedStatusChanged);
        }


        void MissionAckRx(MavLinkManager.MavlinkMsgEventArgs<mavlink_mission_ack_t> msg)
        {
            if (this.InvokeRequired)
                BeginInvoke(MissionAckHandler, new object[] { msg });
            else
                txtMsg.AppendText("waypoint ack: " + ((MissionAckventArgs)msg).Result + "\r\n");
        }

        void PortErrorRx(object sender, System.IO.Ports.SerialErrorReceivedEventArgs e)
        {
            if (this.InvokeRequired)
                BeginInvoke(portErrorhandler, new object[] { sender, e });
            else
                txtMsg.AppendText("error: "+e.ToString()+"\r\n");
        }

#region Mav event handlers


        void ScaledImuRx(MavLinkManager.MavlinkMsgEventArgs<mavlink_scaled_imu_t> msg)
        {
            if (this.InvokeRequired)
                BeginInvoke(ScaledImuHandler, new object[] { msg });
            else
            {
                pgdHud.SelectedObject = (ScaledIMUEventArgs)msg;
                pgdHud.Refresh();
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

                myMavCtl.ArmedStatusChanged -= ArmedHandler;
            }
        }

        //private RcRawChanUpdatableArgs rcVals;
        private IrisRcChanUpdatableArgs rcVals;
        //void RcChansRawRx(MavLinkManager.MavlinkMsgEventArgs<mavlink_rc_channels_raw_t> msg)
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

        private void RcChansHandler(MavLinkManager.MavlinkMsgEventArgs<mavlink_rc_channels_t> msg)
        {
            if (this.InvokeRequired)
                BeginInvoke(new MavLinkManager.MavLinkMessageHandler<mavlink_rc_channels_t>(RcChansHandler), new object[] { msg });
            else
            {
                if (rcVals != null)
                    rcVals.Update(msg);
                else
                {
                    //rcVals = new RcRawChanUpdatableArgs(msg);
                    rcVals = new IrisRcChanUpdatableArgs(msg);
                    pgdRcChans.SelectedObject = rcVals;
                }

                pgdRcChans.Refresh();
                //txtMsg.AppendText("CMD " + ack.Command + " ack rx with value: " + ack.Result + "\r\n");
            }
        }

        void hudRx(MavLinkManager.MavlinkMsgEventArgs<mavlink_vfr_hud_t> msg)
        {
            if (this.InvokeRequired)
                BeginInvoke(hudHandler, new object[] { msg });
            else
            {

                pgdHud.SelectedObject = (VfrHudEventArgs)msg;
                pgdHud.Refresh();
                //txtMsg.AppendText("CMD " + ack.Command + " ack rx with value: " + ack.Result + "\r\n");
            }
        }

        void SensorsRx(MavLinkManager.MavlinkMsgEventArgs<mavlink_sensor_offsets_t> msg)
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

        void ackRx(MavLinkManager.MavlinkMsgEventArgs<mavlink_command_ack_t> msg)
        {
            if (this.InvokeRequired)
                BeginInvoke(ackHandler, new object[] { msg });
            else
            {
                CmdAckEventArgs ack = ((CmdAckEventArgs)msg);
                
                txtMsg.AppendText("CMD "+ack.Command+" ack rx with value: "+ack.Result + "\r\n");
            }
        }

        void StatusTextRx(MavLinkManager.MavlinkMsgEventArgs<mavlink_statustext_t> msg)
        {
            if (this.InvokeRequired)
                BeginInvoke(statusTxtHandler, new object[] { msg });
            else
            {
                txtMsg.AppendText("Status msg Severity : "+((StatusTextEventArgs)msg).Severity + "\r\n");
                txtMsg.AppendText(((StatusTextEventArgs)msg).StatusTxt + "\r\n");
                //lock(myLinkMan)
                //System.Diagnostics.Debug.WriteLine("status txt : " + ((StatusTextEventArgs)msg).StatusTxt);
            }
        }

        void GpsStatusRx(MavLinkManager.MavlinkMsgEventArgs<mavlink_gps_status_t> msg)
        {
            if (this.InvokeRequired)
                BeginInvoke(gpsStatusHandler, new object[] { msg });
            else
            {
                System.Diagnostics.Debug.WriteLine("satellites used : " + ((GpsEventArgs)msg).satellite_used);
            }
        }


        void GpsRawRx(MavLinkManager.MavlinkMsgEventArgs<mavlink_gps_raw_int_t> msg)
        {
            if (this.InvokeRequired)
                BeginInvoke(gpsRawHandler, new object[] { msg });
            else
            {
                //System.Diagnostics.Debug.WriteLine("satellites used : " + ((GpsRawIntEventArgs)msg).satellite_used);
                pgdGps.SelectedObject = msg;
                pgdGps.Refresh();
            }
        }

        private void AttitudeRx(MavLinkManager.MavlinkMsgEventArgs<mavlink_attitude_t> msg)
        {
            if (this.InvokeRequired)
                BeginInvoke(attitudeHandler, new object[] { msg });
            else
            {
                pgdAttitude.SelectedObject = msg;
                pgdAttitude.Refresh();
            }
        }

        private void StatusHandler(MavLinkManager.MavlinkMsgEventArgs<mavlink_sys_status_t> msg)
        {
            if (this.InvokeRequired)
                BeginInvoke(systemStatusHandler, new object[] { msg });
            else
            {
                //**note: Iris low batt ~ 10.5 V ????
                pgdStatus.SelectedObject = msg;
                pgdStatus.Refresh();
            }
        }

        private void HeartBeatRx(MavLinkManager.MavlinkMsgEventArgs<mavlink_heartbeat_t> msg)
        {
            if (this.InvokeRequired)
                BeginInvoke(hbHandler, new object[] { msg });
            else
            {
                if (pgdHeartBeat.SelectedObject == null)
                    pgdHeartBeat.SelectedObject = msg = new ArduMegaHB(msg);

                else
                    ((ArduMegaHB)pgdHeartBeat.SelectedObject).Update(msg);
                
                //propertyGrid1.SelectedObject = msg;
                pgdHeartBeat.Refresh();

                if (myMavCtl == null && !DDSmode)
                {
                    myMavCtl = new IrisController(uplinkStream, myLinkMan, msg.SystemID, msg.ComponentID);

                    myLinkMan.AutopilotVersionRx += (e) =>
                    {
                        //var v = e.MavLinkMessage.flight_sw_version;
                        //System.Diagnostics.Debug.WriteLine($" ardupilot version: {v >> 24}.{(v >> 16) & 0xff}.{(v>>8) & 0xff}");
                        var apv = new MavLink.Net.Extensions.ArduPilotVersion(e.MavLinkMessage, e.Packet);
                        System.Diagnostics.Debug.WriteLine($" ardupilot version: {apv}");
                    };

                    Task.Run(() => myMavCtl.RequestAutoPilotVersion());
                }

                //txtMsg.AppendText("Link qual : "+myLinkMan.LinkQuality+"\r\n");
                lblLinkStatus.Text = "Link qual : " + myLinkMan.LinkQuality;
                SetCtlBtnText();//since the update may not happen instantly.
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


        void getDatastream(MavLinkNetGenerated.MAV_DATA_STREAM id, int hzrate)
        {
            if (pgdHeartBeat.SelectedObject == null || myMavCtl == null)
                return;

            myMavCtl.RequestDatastream(id, hzrate);
        }

        private void btnPortToggle_Click(object sender, EventArgs e)
        {
            if (myLinkMan.IsOpen)
            {
                myLinkMan.Close();
                btnPortToggle.Text = "Open Port";
            }
            else
            {
                //myLinkMan.StartAsyncRead();//**TODO: check double buffering on port?
                btnPortToggle.Text = "Close Port";
            }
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

        void throttleControl1_ModeChanged(ThrottleControl sender, IrisController.RcModes mode)
        {
            if (myMavCtl == null)
                return;
            //**TODO: clean this up.  Probably don't need to set both ways...
            if (myMavCtl.HasCtl)
                myMavCtl.RcMode = mode;

            switch (mode)
            {
                case IrisController.RcModes.Auto:
                    myMavCtl.SetMode(ArduModes.Auto);
                    break;
                case IrisController.RcModes.AltHold:
                    myMavCtl.SetMode(ArduModes.AltHold);
                    break;
                case IrisController.RcModes.Stabilize:
                case IrisController.RcModes.Stabilize2:
                    myMavCtl.SetMode(ArduModes.Stabilize);
                    break;
                case IrisController.RcModes.RTL:
                    myMavCtl.SetMode(ArduModes.RTL);
                    break;
                case IrisController.RcModes.Loiter:
                    myMavCtl.SetMode(ArduModes.Loiter);
                    break;
            }
        }

        DateTime armedTimeOut;
        //bool armed = false;
        private void btnArm_Click(object sender, EventArgs e)
        {
            ////cur = Cursor;
            ////Cursor = Cursors.WaitCursor;
            //UseWaitCursor = true;

            //if (myMavCtl != null)
            //{
            //    btnThrottleCtl.Enabled = false;
            //    btnArm.Enabled = false;

            //    myMavCtl.ArmedStatusChanged += ArmedHandler;

            //    armedTimeOut = DateTime.Now;
            //    //armed = false;
            //    myMavCtl.ArmIris();
            //}

            //if (myMavCtl != null && myMavCtl.Armed)
            //{
            //    UseWaitCursor = false;
            //    btnThrottleCtl.Enabled = true;
            //    btnArm.Enabled = true;
            //}
            myMavCtl.ArmMotors();
        }

        //private void btnSetMode_Click(object sender, EventArgs e)
        //{
        //    if(myMavCtl != null)
        //    {
        //        if (rdoStabilze.Checked)
        //            myMavCtl.Mode = IrisController.FlightMode.Stabilize;
        //        else if (rdoRTL.Checked)
        //            myMavCtl.Mode = IrisController.FlightMode.RTL;
        //        else if (rdoLtr.Checked)
        //            myMavCtl.Mode = IrisController.FlightMode.Loiter;
        //        else if (rdoAuto.Checked)
        //            myMavCtl.Mode = IrisController.FlightMode.Auto;
        //    }
        //}

        private bool DDSmode;
        //NOTE: to re-enable DDS, change properties of the DDS code files back to compile
#if DDS

        private DdsMavSrvTest pubfrm;
#endif
        private void btnDDS_Click(object sender, EventArgs e)
        {
#if DDS

            DDSmode = true;
            //if (myMavCtl != null)
            //    myMavCtl.Dispose();

            //pub the DDS service.
            if (pubfrm == null || pubfrm.IsDisposed)
            {
                if (myMavCtl == null)
                    return;//don't start dds until we're connected.

                pubfrm = new DdsMavSrvTest(myMavCtl);
                pubfrm.Show();
            }

            //DDScontrolTest ddsGui = new DDScontrolTest();
            //ddsGui.Show();

            //DdsSubTestForm ddsSubGui = new DdsSubTestForm();
            //ddsSubGui.Show();
#endif
        }

        private void btnForceRelease_Click(object sender, EventArgs e)
        {
            if(myMavCtl != null)
                myMavCtl.ReleaseControlAsync();
        }

        private void btnLaunch_Click(object sender, EventArgs e)
        {
            myMavCtl.Launch();
        }

        private void btn_connect_Click(object sender, EventArgs e)
        {
            //tb_server_address.Text = "192.168.0.1";
            //tb_port.Text = "11000";

            StartMavLinkManager(tb_server_address.Text, tb_port.Text);
        }
    }
}