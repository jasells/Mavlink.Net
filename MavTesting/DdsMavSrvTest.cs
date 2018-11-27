using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MavTesting
{
    public partial class DdsMavSrvTest : Form
    {
        //DDS.Adapters.DdsProxy myProx;
        DDS.Adapters.MavLink.MAVlinkService srv;
        MAVLink.MavLinkManager myLinkMan;
        MAVLink.Extensions.IrisController myController;

        //EventHandler<DDS.SUAS.BatteryStatusFrameStatus> battHandler;
        MAVLink.MavLinkManager.MavLinkMessageHandler<MAVLink.mavlink_sys_status_t> statusHandler;
        Timer statusTimer;

        public DdsMavSrvTest(MAVLink.Extensions.IrisController controller)
        {
            InitializeComponent();

            //battHandler = new EventHandler<DDS.SUAS.BatteryStatusFrameStatus>(myProx_DataRx);

            myLinkMan = controller.LinkManager;
            myController = controller;

            statusHandler = new MAVLink.MavLinkManager.MavLinkMessageHandler<MAVLink.mavlink_sys_status_t>(linkMan_SystemStatusRx);
            myLinkMan.SystemStatusRx += statusHandler;

            statusTimer = new Timer();
            statusTimer.Interval = 200;//5Hz
            statusTimer.Tick += statusTimer_Tick;
        }

        /// <summary>
        /// Clean up any resources being used.
        /// </summary>
        /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                statusTimer.Dispose();

                if (srv != null)
                    srv.Dispose();

                components.Dispose();

                DdsCleanup();
            }
            base.Dispose(disposing);
        }

        private void DdsCleanup()
        {
            srv.Dispose();
            srv = null;
        }

        void linkMan_SystemStatusRx(MAVLink.MavLinkManager.MavlinkMsgEventArgs<MAVLink.mavlink_sys_status_t> msg)
        {
            if (this.InvokeRequired)
                BeginInvoke(statusHandler, new object[] { msg });
            else
            {
                pgBatt.SelectedObject = (MAVLink.SystemStatusEventArgs)msg;
                pgBatt.Refresh();
            }
        }


        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            srv = new DDS.Adapters.MavLink.MAVlinkService(myController);

            txtAltOFfset.Text = srv.AltOffset.ToString();

            statusTimer.Start();//start timer now that the srvice is created.

            srv.SubDDS();

            srv.StartPublishing();

            srv.StartRemoteControl();// = true;

            //guiSub = new DDS.Adapters.Subscribers.UplinkSubscriber();

            //guiSub.DataRx += new EventHandler<DDS.SUAS.UplinkControlFrameCommand>(cotrolGuiHandler);
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            Cursor = Cursors.WaitCursor;
            base.OnClosing(e);

            DdsCleanup();
        }

        private void btnLaunch_Click(object sender, EventArgs e)
        {
            srv.StopDdsControl();// = false;
        }


        private void btnDDSCtlEnable_Click(object sender, EventArgs e)
        {
            if (!srv.AllowRemoteCtl)
            {
                //disable reset flight flag during flight/remote ctl.
                btnResetFlight.Enabled = false;
                srv.StartRemoteControl();
                btnDDSCtlEnable.Text = "stop DDS control";
            }
            else
            {
                btnResetFlight.Enabled = true;
                btnLaunch_Click(sender, e);
                btnDDSCtlEnable.Text = "allow DDS control";
            }
        }
        
        void statusTimer_Tick(object sender, EventArgs e)
        {
            if (!srv.AllowRemoteCtl)
                btnDDSCtlEnable.Text = "allow DDS control";
            else
                btnDDSCtlEnable.Text = "stop DDS control"; 
        }

        private void btnResetFlight_Click(object sender, EventArgs e)
        {
            //set the flag to false to allow for re-launch
            srv.InFlightFlag = false;
        }

        private void btnTest_Click(object sender, EventArgs e)
        {
            //srv.TakeOffToA();
            //srv.SendPreflightMission();
        }

        private void btnPlus_Click(object sender, EventArgs e)
        {
            ++srv.AltOffset;
            txtAltOFfset.Text = srv.AltOffset.ToString();
        }

        private void btnSub_Click(object sender, EventArgs e)
        {
            --srv.AltOffset;
            txtAltOFfset.Text = srv.AltOffset.ToString();
        }
    }
}